// ============================================================================
// G9155 · 基因资源滑块标签的版本戳缓存

// 频率：HOT_FRAME（选中基因资源 gizmo 时，滑块 GizmoOnGUI 每帧读 BarLabel 绘制）
// 手法族：② 严格有界缓存与版本戳 Memo（Prefix 版本戳短路 + Postfix 刷新）
//





//     局部变量 1 个（DefaultInterpolatedStringHandler）。
//   逐指令实读（操作数已解引用）：





//   => 调用 7 次（handler .ctor 1 + 两个 getter 各 1 + AppendFormatted<int> 2 + AppendLiteral 1 +


//     多态分派到本 override。全程序集仅 3 处 get_BarLabel 定义（Gizmo_Slider 基类、本 override、
//     无关的 Gizmo_SetFuelLevel），GeneGizmo_Resource 的其它子类没有覆盖它。
//
// 【完备失效源】 原方法读到的外部状态只有两项：
//   1. Gene_Resource::get_ValueForDisplay()（= PostProcessValue(cur)）；
//   2. Gene_Resource::get_MaxForDisplay()（= PostProcessValue(max)）。
//   语言、Prefs、Rand、Def 数据都不参与（被调者里无 Translate / 无 Rand / 无 DefDatabase 读取）。

//
// 【严格等价性】

//   像素渲染：滑块标签文本完全相同，绘制路径不变。
//   RNG：原方法不触碰随机数，本模块也不使用随机数。
//   线程时序：OnGUI 主线程读取；缓存只在主线程读写，无锁、无异步、无线程切换。
//   对象身份与跨帧持有：ConditionalWeakTable 以 gene 实例为键、随实例被 GC 回收；

//   存档语义：不写宿主任何字段、不新增可序列化类型，不参与存档。
//
// 【安全阀】Prefix/Postfix 全程 try/catch：任何异常都不写缓存并 return true 交还原生执行。
// 【安装形态】[HarmonyPatch] 目标特性 + [HarmonyPrefix]/[HarmonyPostfix]（Core 无 Install 时走
//   CreateClassProcessor(PatchClass).Patch()）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;

namespace RimLean
{
    [LeanModule("G9155", "基因资源滑块标签按版本戳缓存", 2, HostGen.V17)]
    public static class G9155
    {
        public static ModuleState State;
        private const int Slot = 666;

        public const string ContractId = "G9155.GeneGizmo.BarLabelMemo.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.GeneGizmo_Resource::get_BarLabel@0x0600D1F0（实例 protected override、" +
            "0 形参、返回 string、codeSize 65）。原版每次读取都用 DefaultInterpolatedStringHandler 重建 " +
            "\"{gene.ValueForDisplay} / {gene.MaxForDisplay}\"：一次 handler 构造、两次 AppendFormatted<int> 整数格式化、" +
            "一次 AppendLiteral 与一次 ToStringAndClear 落串。本模块以（ValueForDisplay, MaxForDisplay）两个 int 为版本戳，" +
            "按 gene 实例弱引用缓存上一次原生产出的 string：版本戳相同即回填同一引用并跳过原体，任一分量变化即回退原生重建、" +
            "由 Postfix 刷新缓存。严格等价依据：原方法读到的全部外部状态只有这两个 getter，string 不可变、命中串即原生串本身。" +
            "安全阀：Prefix/Postfix 全程 try/catch，任何异常回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo geneField;
        private static MethodInfo valueGetter;
        private static MethodInfo maxGetter;
        private static bool resolved;

        // 1:1 随 gene 实例存活：键弱引用、值随实例回收，条目数有界（每个存活 gene 至多一份）。
        private static ConditionalWeakTable<Gene_Resource, CachedBar> cache;

        private static long hits;
        private static long misses;
        private static long writes;
        private static long guardedFallbacks;

        private sealed class CachedBar
        {
            public string Text;
            public int Value;
            public int Max;
            public bool Valid;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(GeneGizmo_Resource), "get_BarLabel", Type.EmptyTypes, null);
                geneField = AccessTools.Field(typeof(GeneGizmo_Resource), "gene");
                PropertyInfo valueProperty = AccessTools.Property(typeof(Gene_Resource), "ValueForDisplay");
                PropertyInfo maxProperty = AccessTools.Property(typeof(Gene_Resource), "MaxForDisplay");
                valueGetter = valueProperty != null ? valueProperty.GetGetMethod(false) : null;
                maxGetter = maxProperty != null ? maxProperty.GetGetMethod(false) : null;
                cache = new ConditionalWeakTable<Gene_Resource, CachedBar>();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9155", e);
                targetMethod = null;
                geneField = null;
                valueGetter = null;
                maxGetter = null;
                cache = null;
            }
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
                return "G9155 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9155 目标方法缺失";
            if (targetMethod.IsStatic)
                return "G9155 目标方法应为实例方法（补丁须用 __instance）";
            if (!targetMethod.IsVirtual)
                return "G9155 目标方法应为虚方法（override getter）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9155 目标方法返回类型不是 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9155 目标方法应无参数";
            if (geneField == null || geneField.IsStatic)
                return "G9155 gene 字段缺失或为静态";
            if (geneField.FieldType != typeof(Gene_Resource))
                return "G9155 gene 字段类型不是 Gene_Resource（实际=" + (geneField.FieldType == null ? "null" : geneField.FieldType.FullName) + "）";
            if (valueGetter == null || maxGetter == null)
                return "G9155 版本戳 getter 缺失";
            if (valueGetter.IsStatic || maxGetter.IsStatic)
                return "G9155 版本戳 getter 应为实例方法";
            if (valueGetter.ReturnType != typeof(int) || maxGetter.ReturnType != typeof(int))
                return "G9155 版本戳 getter 返回类型不是 int";
            MethodInfo prefix = typeof(G9155).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9155 Prefix 方法签名异常";
            MethodInfo postfix = typeof(G9155).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null)
                return "G9155 Postfix 方法签名异常";
            return CheckTargetShape();
        }

        
        
        // 宿主一旦换写法（多读一个字段、多调一个方法、引入条件分支），这里就 Block 而不是静默给陈旧串。
        private static string CheckTargetShape()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { return "G9155 读取目标方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9155 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9155 目标方法 IL 为空";
            if (body.LocalVariables.Count != 1)
                return "G9155 目标方法局部变量数异常（" + body.LocalVariables.Count + "，期望 1 个插值处理器）";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9155 运行时操作码表不可用";

            int pos = 0;
            int geneLoads = 0, valueCalls = 0, maxCalls = 0, handlerCtor = 0, appendLiteral = 0;
            int appendFormatted = 0, toStringClear = 0, newobjs = 0, branches = 0;
            string handlerName = null;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9155 目标方法 IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9155 目标方法 IL 操作数越界 @" + start;

                if (op.OperandType == OperandType.InlineField)
                {
                    FieldInfo field = null;
                    try { field = targetMethod.Module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9155", e); field = null; }
                    if (field == null) return "G9155 目标方法字段无法解析 @" + start;
                    if (!Same(field, geneField))
                        return "G9155 目标方法出现未登记字段：" + (field.DeclaringType == null ? "?" : field.DeclaringType.FullName) + "." + field.Name;
                    geneLoads++;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    if (op == OpCodes.Newobj)
                    {
                        newobjs++;
                        return "G9155 目标方法出现 newobj（期望 0）";
                    }
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9155", e); callee = null; }
                    if (callee == null) return "G9155 目标方法被调者无法解析 @" + start;
                    if (Same(callee, valueGetter)) valueCalls++;
                    else if (Same(callee, maxGetter)) maxCalls++;
                    else if (callee.Name == ".ctor")
                    {
                        handlerCtor++;
                        handlerName = callee.DeclaringType == null ? null : callee.DeclaringType.Name;
                    }
                    else if (callee.Name == "AppendLiteral" || callee.Name == "AppendFormatted" || callee.Name == "ToStringAndClear")
                    {
                        if (handlerName != null && callee.DeclaringType != null && callee.DeclaringType.Name != handlerName)
                            return "G9155 目标方法插值处理器类型不一致：" + callee.DeclaringType.Name + " vs " + handlerName;
                        if (callee.Name == "AppendLiteral") appendLiteral++;
                        else if (callee.Name == "AppendFormatted") appendFormatted++;
                        else toStringClear++;
                    }
                    else
                        return "G9155 目标方法出现未登记的被调者：" + (callee.DeclaringType == null ? "?" : callee.DeclaringType.FullName) + "." + callee.Name;
                }

                if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch) branches++;
                pos = operandPos + size;
            }

            if (geneLoads != 2)
                return "G9155 目标方法 gene 字段读取数异常（" + geneLoads + "，期望 2：版本戳两分量各一次）";
            if (valueCalls != 1)
                return "G9155 目标方法 ValueForDisplay 调用数异常（" + valueCalls + "，期望 1）";
            if (maxCalls != 1)
                return "G9155 目标方法 MaxForDisplay 调用数异常（" + maxCalls + "，期望 1）";
            if (handlerCtor != 1)
                return "G9155 目标方法插值处理器构造数异常（" + handlerCtor + "，期望 1）";
            if (appendLiteral != 1)
                return "G9155 目标方法 AppendLiteral 调用数异常（" + appendLiteral + "，期望 1）";
            if (appendFormatted != 2)
                return "G9155 目标方法 AppendFormatted 调用数异常（" + appendFormatted + "，期望 2）";
            if (toStringClear != 1)
                return "G9155 目标方法 ToStringAndClear 调用数异常（" + toStringClear + "，期望 1）";
            if (newobjs != 0)
                return "G9155 目标方法出现 newobj（" + newobjs + "，期望 0）";
            if (branches != 0)
                return "G9155 目标方法出现分支（" + branches + "，期望 0：直线表达式）";
            if (handlerName != "DefaultInterpolatedStringHandler")
                return "G9155 目标方法插值处理器类型异常：" + (handlerName == null ? "null" : handlerName);
            return null;
        }

        private static bool Same(MethodBase a, MethodBase b)
        {
            return a != null && b != null && a.Name == b.Name && a.DeclaringType == b.DeclaringType
                && a.GetParameters().Length == b.GetParameters().Length;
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
            catch (Exception e) {
                Probe.ReportException(Slot, "G9155", e);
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

        // 实例靶：必须用 __instance。__state 只在「未命中、原体将要执行」时非空，
        // Postfix 因此不会把别的 Prefix 短路出来的结果当成自己的缓存写入。
        [HarmonyPatch(typeof(GeneGizmo_Resource), "get_BarLabel")]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPrefix]
        private static bool Prefix(GeneGizmo_Resource __instance, ref string __result, ref CachedBar __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null || cache == null || geneField == null || valueGetter == null || maxGetter == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Gene_Resource gene = geneField.GetValue(__instance) as Gene_Resource;
                if (gene == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int value = (int)valueGetter.Invoke(gene, null);
                int max = (int)maxGetter.Invoke(gene, null);

                CachedBar cached;
                if (cache.TryGetValue(gene, out cached) && cached != null && cached.Valid
                    && cached.Value == value && cached.Max == max)
                {
                    __result = cached.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                CachedBar entry = cached != null ? cached : new CachedBar();
                entry.Valid = false;
                entry.Value = value;
                entry.Max = max;
                if (cached == null) cache.Add(gene, entry);
                __state = entry;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9155", e);
                guardedFallbacks++;
                return true;
            }
        }

        [HarmonyPatch(typeof(GeneGizmo_Resource), "get_BarLabel")]
        [HarmonyPostfix]
        private static void Postfix(GeneGizmo_Resource __instance, string __result, CachedBar __state)
        {
            if (__state == null || __instance == null || __result == null) return;
            if (State == null || !State.Active) return;
            try
            {
                if (geneField == null || valueGetter == null || maxGetter == null) return;
                Gene_Resource gene = geneField.GetValue(__instance) as Gene_Resource;
                if (gene == null) return;
                // 版本戳在原生执行期间若有任何变化，本次结果就不能挂在这个键下。
                if ((int)valueGetter.Invoke(gene, null) != __state.Value
                    || (int)maxGetter.Invoke(gene, null) != __state.Max) return;
                __state.Text = __result;
                __state.Valid = true;
                writes++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9155", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9155 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
