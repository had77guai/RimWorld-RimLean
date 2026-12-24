// ============================================================================
// G9260 · 可互动组件检视串按状态指纹缓存（预配模块）
// 补丁目标：Assembly-CSharp RimWorld.CompInteractable.CompInspectStringExtra()

// 频率：ON_DEMAND（选中物检视面板刷新时读取）
// 手法族：② 严格有界缓存与版本戳 Memo；⑥ 协同（静态译文段一并被结果缓存吸收）
//





//     ThingComp.CompInspectStringExtra 开头调用恰 1 次（方法首个调用）；
//     末尾以 TaggedString.Resolve 收尾；ToStringTicksToPeriod 恰 1 次。

//     CompProperties_Interactable 的 onCooldownString 1、inspectString 2、
//     showMustBeActivatedByColonist 1、maintainProgress 1、
//     remainingSecondsInInspectString 1。无其它字段读取。

//   子类当前实现：CompFloorEtchingRambling、CompVoidNode、CompVoidStructure 均重写本方法，
//     分别在自有前缀段后/未激活时转调 base 本方法；VoidNode 激活、VoidStructure
//     激活或不可激活时在重写内直接返回，根本不进本方法（不受本模块影响，原样保留）。
//
// 机制：Prefix 先按「原方法各分支实际读取面」计算指纹快照并与该实例弱引用缓存比对：
//   全部相等则回填缓存串并跳过原体；未命中则放行原体，由 __state + Postfix 写缓存，
//   且 Postfix 先复算指纹，执行期间指纹变化则不写。指纹分量（按原分支条件读取）：
//   - Props 对象引用、onCooldownString 与 inspectString 引用、
//     showMustBeActivatedByColonist、maintainProgress、remainingSecondsInInspectString；
//   - OnCooldown 为真时才读 CanCooldown（虚派发，与原方法同条件、同次数）与
//     cooldownTicks 精确值；
//   - Active（虚派发，原方法最后一分支恒读）以及不激活且 maintainProgress 且
//     progress 大于 0 时：remainingSecondsInInspectString 为真才读 TicksToActivate
//     （虚派发）并取 FloorToInt(TicksToActivate*(1-progress)) 秒桶；
//     否则取 progress 精确浮点值；
//   - 当前语言（LanguageDatabase.activeLanguage 引用）与 Prefs.DevMode。

//   「时间/进度显示桶按最保守分段实现」收紧：同值必同显示串（确定性格式化），
//   逐字等价不依赖复刻 ToStringTicksToPeriod / ToStringDecimalIfSmall 的内部阈值。
//   base 段指纹分量：当前基类实现恒返回 null 且目标方法首调用恰为基类方法一次，
//   Validate 对这两条结构作机械断言后，base 分量是已证明的常量，Prefix 不再调 base
//   （避免子类重写时经虚派发递归进本方法）；宿主若改基类实现，Validate 当场拦截。
//

//   拼接顺序、颜色标签 Resolve 结果不变。原方法无 Rand、无集合写副作用，跳过原体
//   只少了重复的字符串构造与格式化（TaggedString 拼接、CapitalizeFirst、
//   Translate、时间/百分比格式化、插值处理器），不改变任何可观察状态。
//   缓存以 ConditionalWeakTable 随实例回收，只持不可变串与标量/引用，不入存档，
//   不延长宿主对象寿命；全部读写在调用方线程（检视面板主线程）。
//
// 安全阀：Prefix/Postfix 全程 try/catch，任何异常一律 return true 交还原方法执行。
// 安装形态：方法级 HarmonyPatch 目标特性 + HarmonyPrefix/HarmonyPostfix
//   （Core 在无 Install 时走 CreateClassProcessor 类处理器安装）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9260", "可互动组件检视串按状态指纹缓存", 2, HostGen.V17)]
    public static class G9260
    {
        public static ModuleState State;
        private const int Slot = 770;
        public const string ContractId = "G9260.CompInteractable.InspectStringMemo.v1";
        public const string ContractDescription =
            "承载可互动组件检视串的完整拼接：基类文本、冷却剩余时长、仅冷却未暂停提示、props 检视文本或须由殖民者激活提示、以及未激活时的激活进度或剩余秒数，全部经译文与首字母大写后逐字拼接到一条检视串。本模块以 ConditionalWeakTable 按实例弱引用保存上一次原方法产出的成品串，命中键为指纹快照：props 对象及两个文本字段引用、三个布尔字段、OnCooldown 与冷却时才读取的 CanCooldown 及冷却精确 tick、Active，以及进度分支才取的剩余秒数桶或进度精确值，外加当前语言引用与 DevMode。指纹全等即回填同一不可变字符串实例并跳过原体；任一分量变化即放行原体重算并由后置刷新缓存，后置还会复算指纹，执行期间变化则不写。基类段当前恒为空文本，结构由校验机械断言。安全阀：前后置全程捕获异常并回落原生执行。";

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static MethodInfo propsGetter;
        private static MethodInfo onCooldownGetter;
        private static MethodInfo canCooldownGetter;
        private static MethodInfo activeGetter;
        private static MethodInfo ticksToActivateGetter;
        private static FieldInfo cooldownField;
        private static FieldInfo progressField;
        private static FieldInfo onCooldownStringField;
        private static FieldInfo inspectStringField;
        private static FieldInfo showMustField;
        private static FieldInfo maintainField;
        private static FieldInfo remainingField;
        private static bool resolved;

        private static ConditionalWeakTable<CompInteractable, CachedInspect> cache;

        private static long hits;
        private static long misses;
        private static long writes;
        private static long guardedFallbacks;

        private sealed class CachedInspect
        {
            public string Text;
            public bool Valid;
            public LoadedLanguage Lang;
            public bool DevMode;
            public CompProperties_Interactable PropsRef;
            public string OnCooldownString;
            public string InspectString;
            public bool ShowMust;
            public bool Maintain;
            public bool Remaining;
            public bool OnCooldown;
            public bool CanCooldown;
            public int CooldownTicks;
            public bool Active;
            public bool HasProgress;
            public float Progress;
            public bool HasSeconds;
            public int Seconds;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompInteractable), "CompInspectStringExtra", Type.EmptyTypes, null);
                baseMethod = AccessTools.Method(typeof(ThingComp), "CompInspectStringExtra", Type.EmptyTypes, null);
                propsGetter = GetterOf(typeof(CompInteractable), "Props");
                onCooldownGetter = GetterOf(typeof(CompInteractable), "OnCooldown");
                canCooldownGetter = GetterOf(typeof(CompInteractable), "CanCooldown");
                activeGetter = GetterOf(typeof(CompInteractable), "Active");
                ticksToActivateGetter = GetterOf(typeof(CompInteractable), "TicksToActivate");
                cooldownField = typeof(CompInteractable).GetField("cooldownTicks", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                progressField = AccessTools.Field(typeof(CompInteractable), "progress");
                onCooldownStringField = AccessTools.Field(typeof(CompProperties_Interactable), "onCooldownString");
                inspectStringField = AccessTools.Field(typeof(CompProperties_Interactable), "inspectString");
                showMustField = AccessTools.Field(typeof(CompProperties_Interactable), "showMustBeActivatedByColonist");
                maintainField = AccessTools.Field(typeof(CompProperties_Interactable), "maintainProgress");
                remainingField = AccessTools.Field(typeof(CompProperties_Interactable), "remainingSecondsInInspectString");
                cache = new ConditionalWeakTable<CompInteractable, CachedInspect>();
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9260", e);
                targetMethod = null;
                baseMethod = null;
                propsGetter = null;
                onCooldownGetter = null;
                canCooldownGetter = null;
                activeGetter = null;
                ticksToActivateGetter = null;
                cooldownField = null;
                progressField = null;
                onCooldownStringField = null;
                inspectStringField = null;
                showMustField = null;
                maintainField = null;
                remainingField = null;
                cache = null;
            }
        }

        private static MethodInfo GetterOf(Type type, string property)
        {
            PropertyInfo p = AccessTools.Property(type, property);
            return p != null ? p.GetGetMethod(true) : null;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9260 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9260 目标方法缺失";
            if (targetMethod.IsStatic)
                return "G9260 目标方法应为实例方法（补丁须用 __instance）";
            if (!targetMethod.IsVirtual)
                return "G9260 目标方法应为虚方法";
            if (targetMethod.DeclaringType != typeof(CompInteractable))
                return "G9260 目标方法声明类型异常（实际=" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName) + "）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9260 目标方法返回类型不是 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9260 目标方法应无参数";
            if (baseMethod == null || baseMethod.IsStatic)
                return "G9260 基类检视串方法缺失或为静态";
            if (cooldownField == null || cooldownField.IsStatic || cooldownField.FieldType != typeof(int))
                return "G9260 cooldownTicks 字段缺失、为静态或非 int";
            if (progressField == null || progressField.IsStatic || progressField.FieldType != typeof(float))
                return "G9260 progress 字段缺失、为静态或非 float";
            if (propsGetter == null || onCooldownGetter == null || canCooldownGetter == null
                || activeGetter == null || ticksToActivateGetter == null)
                return "G9260 指纹相关属性 getter 缺失";
            if (propsGetter.IsStatic || onCooldownGetter.IsStatic || canCooldownGetter.IsStatic
                || activeGetter.IsStatic || ticksToActivateGetter.IsStatic)
                return "G9260 指纹相关 getter 应为实例方法";
            if (onCooldownStringField == null || inspectStringField == null || showMustField == null
                || maintainField == null || remainingField == null)
                return "G9260 props 指纹字段缺失";
            if (cache == null)
                return "G9260 缓存表初始化失败";
            MethodInfo prefix = typeof(G9260).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9260 Prefix 方法签名异常";
            MethodInfo postfix = typeof(G9260).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null)
                return "G9260 Postfix 方法签名异常";
            string baseShape = CheckBaseShape();
            if (baseShape != null) return baseShape;
            return CheckTargetShape();
        }

        
        // 这条结构不成立则指纹中的基类分量不再是常量，模块必须拦截而不是猜测。
        private static string CheckBaseShape()
        {
            MethodBody body;
            try { body = baseMethod.GetMethodBody(); }
            catch (Exception e) { return "G9260 读取基类方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9260 基类检视串方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != 2 || il[0] != (byte)OpCodes.Ldnull.Value || il[1] != (byte)OpCodes.Ret.Value)
                return "G9260 基类检视串方法不再恒返回空文本（IL 长度=" + (il == null ? -1 : il.Length)
                    + "，期望 2 字节 ldnull;ret=" + ((byte)OpCodes.Ldnull.Value).ToString("X2") + ((byte)OpCodes.Ret.Value).ToString("X2")
                    + "，实际首两字节=" + (il != null && il.Length > 0 ? il[0].ToString("X2") : "--") + (il != null && il.Length > 1 ? il[1].ToString("X2") : "--") + "）";
            return null;
        }

        // 目标方法自校准：逐字段白名单证明「原方法读到的实例状态恰为指纹分量集合」，
        // 并逐项断言当前结构计数。宿主改读任何新字段、新虚 getter 或增删关键调用，
        // 这里都会拦下，而不是用陈旧指纹放行。
        private static string CheckTargetShape()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { return "G9260 读取目标方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9260 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9260 目标方法 IL 为空";
            if (il.Length != 509)
                return "G9260 目标方法 IL 长度异常（" + il.Length + "，期望 509）";
            if (body.LocalVariables.Count != 3)
                return "G9260 目标方法局部变量数异常（" + body.LocalVariables.Count + "，期望 3）";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9260 运行时操作码表不可用";

            int baseToken = baseMethod.MetadataToken;
            int propsToken = propsGetter.MetadataToken;
            int onCooldownToken = onCooldownGetter.MetadataToken;
            int canCooldownToken = canCooldownGetter.MetadataToken;
            int activeToken = activeGetter.MetadataToken;
            int ticksToken = ticksToActivateGetter.MetadataToken;

            int pos = 0;
            int firstMethodToken = 0;
            int lastMethodToken = 0;
            int baseCalls = 0, propsCalls = 0, onCooldownCalls = 0;
            int canCooldownCalls = 0, activeCalls = 0, ticksCalls = 0;
            int callvirtTotal = 0, newobjs = 0, branches = 0;
            int cooldownLoads = 0, progressLoads = 0;
            int onCooldownStringLoads = 0, inspectStringLoads = 0, showMustLoads = 0;
            int maintainLoads = 0, remainingLoads = 0, ldfldTotal = 0;
            int periodCalls = 0, resolveCalls = 0;
            bool lastIsResolve = false;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9260 目标方法 IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9260 目标方法 IL 操作数越界 @" + start;

                if (op.OperandType == OperandType.InlineField)
                {
                    FieldInfo field = null;
                    try { field = targetMethod.Module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9260", e); field = null; }
                    if (field == null) return "G9260 目标方法字段无法解析 @" + start;
                    ldfldTotal++;
                    if (Same(field, cooldownField)) cooldownLoads++;
                    else if (Same(field, progressField)) progressLoads++;
                    else if (Same(field, onCooldownStringField)) onCooldownStringLoads++;
                    else if (Same(field, inspectStringField)) inspectStringLoads++;
                    else if (Same(field, showMustField)) showMustLoads++;
                    else if (Same(field, maintainField)) maintainLoads++;
                    else if (Same(field, remainingField)) remainingLoads++;
                    else
                        return "G9260 目标方法出现指纹未登记字段：" + (field.DeclaringType == null ? "?" : field.DeclaringType.FullName) + "." + field.Name;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandPos);
                    if (op == OpCodes.Newobj)
                    {
                        newobjs++;
                    }
                    else
                    {
                        if (firstMethodToken == 0) firstMethodToken = token;
                        lastMethodToken = token;
                        lastIsResolve = false;
                        if (token == baseToken) baseCalls++;
                        else if (token == propsToken) propsCalls++;
                        else if (token == onCooldownToken) onCooldownCalls++;
                        else if (op == OpCodes.Callvirt)
                        {
                            callvirtTotal++;
                            if (token == canCooldownToken) canCooldownCalls++;
                            else if (token == activeToken) activeCalls++;
                            else if (token == ticksToken) ticksCalls++;
                            else return "G9260 目标方法出现指纹未登记的虚调用（令牌=" + token.ToString("X8") + "）";
                        }
                        else
                        {
                            string calleeName = null;
                            try
                            {
                                MethodBase callee = targetMethod.Module.ResolveMethod(token);
                                calleeName = callee != null ? callee.Name : null;
                            }
                            catch (Exception e) { Probe.ReportException(Slot, "G9260", e); calleeName = null; }
                            if (calleeName == "ToStringTicksToPeriod") { periodCalls++; }
                            else if (calleeName == "Resolve") { resolveCalls++; lastIsResolve = true; }
                        }
                    }
                }

                if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch) branches++;
                pos = operandPos + size;
            }

            if (firstMethodToken != baseToken)
                return "G9260 目标方法首调用不是基类检视串方法";
            if (baseCalls != 1)
                return "G9260 目标方法基类调用数异常（" + baseCalls + "，期望 1）";
            if (onCooldownCalls != 1)
                return "G9260 目标方法 OnCooldown 调用数异常（" + onCooldownCalls + "，期望 1）";
            if (propsCalls != 6)
                return "G9260 目标方法 Props 调用数异常（" + propsCalls + "，期望 6）";
            if (callvirtTotal != 3 || canCooldownCalls != 1 || activeCalls != 1 || ticksCalls != 1)
                return "G9260 目标方法虚调用结构异常（总数=" + callvirtTotal + "，期望 CanCooldown/Active/TicksToActivate 各 1）";
            if (newobjs != 0)
                return "G9260 目标方法出现 newobj（" + newobjs + "，期望 0）";
            if (branches != 13)
                return "G9260 目标方法分支数异常（" + branches + "，期望 13）";
            if (periodCalls != 1)
                return "G9260 目标方法 ToStringTicksToPeriod 调用数异常（" + periodCalls + "，期望 1）";
            if (resolveCalls != 1 || !lastIsResolve)
                return "G9260 目标方法末尾 Resolve 调用异常（次数=" + resolveCalls + "）";
            if (cooldownLoads != 1 || progressLoads != 3 || ldfldTotal != 10)
                return "G9260 目标方法实例字段读取结构异常（冷却=" + cooldownLoads + "，进度=" + progressLoads + "，总数=" + ldfldTotal + "）";
            if (onCooldownStringLoads != 1 || inspectStringLoads != 2 || showMustLoads != 1 || maintainLoads != 1 || remainingLoads != 1)
                return "G9260 目标方法 props 字段读取结构异常（冷却串=" + onCooldownStringLoads + "，检视串=" + inspectStringLoads + "，须激活=" + showMustLoads + "，maintain=" + maintainLoads + "，remaining=" + remainingLoads + "）";
            if (lastMethodToken == 0)
                return "G9260 目标方法无任何调用";
            return null;
        }

        private static bool Same(FieldInfo a, FieldInfo b)
        {
            return a != null && b != null && a.Name == b.Name && a.DeclaringType == b.DeclaringType;
        }

        private static Dictionary<short, OpCode> opcodeMap;

        private static Dictionary<short, OpCode> OpcodeMap()
        {
            if (opcodeMap != null) return opcodeMap;
            try
            {
                Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    map[op.Value] = op;
                }
                opcodeMap = map;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9260", e);
                opcodeMap = null;
            }
            return opcodeMap;
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode op, Dictionary<short, OpCode> map)
        {
            op = default(OpCode);
            if (pos >= il.Length) return false;
            byte b = il[pos];
            if (b == 0xFE)
            {
                if (pos + 1 >= il.Length) return false;
                if (!map.TryGetValue((short)(0xFE00 | il[pos + 1]), out op)) return false;
                pos += 2;
                return true;
            }
            if (!map.TryGetValue((short)b, out op)) return false;
            pos += 1;
            return true;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || n > (il.Length - pos - 4) / 4) return -1;
                    return 4 + 4 * n;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        // 指纹快照：严格按原方法分支条件读取面填充（虚 getter 只在原分支会读时才读）。
        private static void FillSnapshot(CompInteractable instance, CachedInspect target)
        {
            CompProperties_Interactable props = instance.Props;
            target.Lang = LanguageDatabase.activeLanguage;
            target.DevMode = Prefs.DevMode;
            target.PropsRef = props;
            target.OnCooldown = instance.OnCooldown;
            target.CanCooldown = false;
            target.OnCooldownString = null;
            target.CooldownTicks = 0;
            if (target.OnCooldown)
            {
                target.CanCooldown = instance.CanCooldown;
                target.OnCooldownString = props.onCooldownString;
                target.CooldownTicks = (int)cooldownField.GetValue(instance);
            }
            target.InspectString = props.inspectString;
            target.ShowMust = props.showMustBeActivatedByColonist;
            target.Maintain = props.maintainProgress;
            target.Remaining = props.remainingSecondsInInspectString;
            target.Active = instance.Active;
            target.HasProgress = false;
            target.Progress = 0f;
            target.HasSeconds = false;
            target.Seconds = 0;
            if (!target.Active && target.Maintain && instance.progress > 0f)
            {
                if (target.Remaining)
                {
                    target.Seconds = Mathf.FloorToInt(instance.TicksToActivate * (1f - instance.progress));
                    target.HasSeconds = true;
                }
                else
                {
                    target.Progress = instance.progress;
                    target.HasProgress = true;
                }
            }
        }

        private static bool SameSnapshot(CachedInspect a, CachedInspect b)
        {
            return object.ReferenceEquals(a.Lang, b.Lang)
                && a.DevMode == b.DevMode
                && object.ReferenceEquals(a.PropsRef, b.PropsRef)
                && object.ReferenceEquals(a.OnCooldownString, b.OnCooldownString)
                && object.ReferenceEquals(a.InspectString, b.InspectString)
                && a.ShowMust == b.ShowMust
                && a.Maintain == b.Maintain
                && a.Remaining == b.Remaining
                && a.OnCooldown == b.OnCooldown
                && a.CanCooldown == b.CanCooldown
                && a.CooldownTicks == b.CooldownTicks
                && a.Active == b.Active
                && a.HasProgress == b.HasProgress
                && a.Progress == b.Progress
                && a.HasSeconds == b.HasSeconds
                && a.Seconds == b.Seconds;
        }

        private static void CopySnapshot(CachedInspect from, CachedInspect to)
        {
            to.Lang = from.Lang;
            to.DevMode = from.DevMode;
            to.PropsRef = from.PropsRef;
            to.OnCooldownString = from.OnCooldownString;
            to.InspectString = from.InspectString;
            to.ShowMust = from.ShowMust;
            to.Maintain = from.Maintain;
            to.Remaining = from.Remaining;
            to.OnCooldown = from.OnCooldown;
            to.CanCooldown = from.CanCooldown;
            to.CooldownTicks = from.CooldownTicks;
            to.Active = from.Active;
            to.HasProgress = from.HasProgress;
            to.Progress = from.Progress;
            to.HasSeconds = from.HasSeconds;
            to.Seconds = from.Seconds;
        }

        // 实例靶：必须用 __instance。命中写 __result 后 return false 跳原体；
        // __state 只在未命中、原体将执行时非空，Postfix 据此不误写命中回填的结果。
        [HarmonyPatch(typeof(CompInteractable), "CompInspectStringExtra")]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPrefix]
        private static bool Prefix(CompInteractable __instance, ref string __result, ref CachedInspect __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null || cache == null || cooldownField == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedInspect snap = new CachedInspect();
                FillSnapshot(__instance, snap);

                CachedInspect cached;
                bool found = cache.TryGetValue(__instance, out cached);
                if (found && cached != null && cached.Valid && SameSnapshot(cached, snap))
                {
                    __result = cached.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                CachedInspect entry = found && cached != null ? cached : new CachedInspect();
                CopySnapshot(snap, entry);
                entry.Valid = false;
                entry.Text = null;
                if (!found) cache.Add(__instance, entry);
                __state = entry;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9260", e);
                guardedFallbacks++;
                return true;
            }
        }

        [HarmonyPatch(typeof(CompInteractable), "CompInspectStringExtra")]
        [HarmonyPostfix]
        private static void Postfix(CompInteractable __instance, string __result, CachedInspect __state)
        {
            if (__state == null || __instance == null || __result == null) return;
            if (State == null || !State.Active) return;
            try
            {
                if (cooldownField == null) return;
                CachedInspect snap = new CachedInspect();
                FillSnapshot(__instance, snap);
                // 原方法执行期间指纹若有任何变化，本次结果不能挂在旧指纹下。
                if (!SameSnapshot(__state, snap)) return;
                __state.Text = __result;
                __state.Valid = true;
                writes++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9260", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9260 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
