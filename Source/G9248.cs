using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // 目标：RimWorld.Building_OutfitStand::GetInspectString()
    
    // 做法：廉价状态指纹先短路；指纹全等才取 base 原文二次确认；两者全等即回填缓存并跳过整个方法体。
    // 等价性：缓存命中要求（存储组引用、可改名标签、成员数、内容物指纹、界面语言、开发模式）+ base 原文逐项相等。
    [LeanModule("G9248", "装备架检视文字按状态记忆化", 1, HostGen.V17), HarmonyPatch]
    public static class G9248
    {
        public static ModuleState State;
        private const int Slot = 766;
        public const string ContractId = "G9248.OutfitStandInspectString.Memo.v1";
        public const string ContractDescription =
            "改什么：装备架每帧重算检视面板文字时，先比一组廉价状态指纹（存储组引用、可改名标签、成员数、内容物指纹、界面语言、开发模式）；" +
            "指纹全等才取 base 原文做二次确认，两者全等即回填上次结果、跳过整个方法体。\n" +
            "好处：命中时省掉 base 之后的全部工作（插值处理器、多次字符串拼接、两次首字母大写、两次成员计数、以及对内容物的整段枚举拼串）；" +
            "缓存按实例弱引用绑定、随对象回收，不跨存档保留。\n" +
            "代价：每个被检视过的装备架保留一条对象级缓存条目（随实例回收）；状态每变化一次会多付一次 base 调用用于确认，" +
            "廉价指纹不等时立即返回、不调 base，故状态频繁变化时只有一次指纹计算的固定开销。\n" +
            "安全网：指纹只读状态、不写任何游戏状态；异常、成员解析失败或模块未启用一律回落原生执行；" +
            "语言与开发模式参与指纹，变化必然失配重算，不会返回过期文字。";

        
        private const int ExpectedCodeSize = 289;
        private const int ExpectedInsnCount = 89;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static FieldInfo storageGroupField;
        private static FieldInfo innerContainerField;
        private static MethodInfo getRenamableLabelMi;
        private static MethodInfo getMemberCountMi;
        private static MethodInfo getCountMi;
        private static MethodInfo getAtMi;
        private static object[] atArgs;
        private static Func<StorageGroup, string> getRenamableLabel;
        private static Func<StorageGroup, int> getMemberCount;
        private static Func<ThingWithComps, string> baseGetter;
        private static Dictionary<int, OpCode> opcodeMap;
        private static bool resolved;
        private static string resolveFault;

        private static long hits;
        private static long certainMisses;
        private static long confirmMisses;
        private static long stores;
        private static long entries;
        private static long fallbacks;


        private static readonly ConditionalWeakTable<Building_OutfitStand, Entry> cache =
            new ConditionalWeakTable<Building_OutfitStand, Entry>();

        // 前缀 → 后缀的逐调用交接：Armed=false 表示本次命中短路或未交接，后缀必须立刻返回，
        // 不再读状态（Harmony 在前缀短路时仍会调用后缀，不设这道标志会把短路收益抵消掉）。
        private struct Pending
        {
            public Key K;
            public bool Armed;
        }

        private struct Key
        {
            public object group;
            public string label;
            public int members;
            public int contents;
            public object lang;
            public bool dev;

            public bool SameAs(Key o)
            {
                return ReferenceEquals(group, o.group)
                       && string.Equals(label, o.label)
                       && members == o.members
                       && contents == o.contents
                       && ReferenceEquals(lang, o.lang)
                       && dev == o.dev;
            }
        }

        private sealed class Entry
        {
            public Key key;
            public string baseText;
            public bool seenBase;
            public string text;
            public bool valid;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            opcodeMap = BuildOpcodeMap();
            targetMethod = AccessTools.Method(typeof(Building_OutfitStand), "GetInspectString", Type.EmptyTypes);
            if (targetMethod == null)
            {
                resolveFault = "找不到 Building_OutfitStand::GetInspectString()";
                return;
            }
            storageGroupField = AccessTools.Field(typeof(Building_OutfitStand), "storageGroup");
            
            // （public 实例字段 ThingOwner<T>；ThingOwner 的 Count/GetAt 均为抽象虚成员，经基类反射调用可正确分派）。
            innerContainerField = AccessTools.Field(typeof(Building_OutfitStand), "innerContainer");
            getRenamableLabelMi = AccessTools.PropertyGetter(typeof(StorageGroup), "RenamableLabel");
            getMemberCountMi = AccessTools.PropertyGetter(typeof(StorageGroup), "MemberCount");
            // 内容物只走 Count + GetAt(int)：这两个成员在泛型与非泛型 ThingOwner 上都存在，不依赖具体声明形态。
            getCountMi = AccessTools.PropertyGetter(typeof(ThingOwner), "Count");
            getAtMi = AccessTools.Method(typeof(ThingOwner), "GetAt", new Type[] { typeof(int) });
            atArgs = new object[1];

            
            int insnCount;
            List<MethodBase> calls;
            string err = Decode(targetMethod, out insnCount, out calls);
            if (err == null)
            {
                for (int i = 0; i < calls.Count; i++)
                {
                    MethodBase c = calls[i];
                    if (c != null && c.Name == "GetInspectString" && c.DeclaringType == typeof(ThingWithComps))
                    {
                        baseMethod = c as MethodInfo;
                        break;
                    }
                }
            }
            if (baseMethod == null) resolveFault = "目标方法体内找不到 ThingWithComps::GetInspectString 的无虚调用";

            try
            {
                if (getRenamableLabelMi != null)
                    getRenamableLabel = (Func<StorageGroup, string>)Delegate.CreateDelegate(typeof(Func<StorageGroup, string>), getRenamableLabelMi);
                if (getMemberCountMi != null)
                    getMemberCount = (Func<StorageGroup, int>)Delegate.CreateDelegate(typeof(Func<StorageGroup, int>), getMemberCountMi);
                // base 串走非虚 Call：委托会虚分派回本补丁目标自身造成无限递归（同 G9246/G9247 范式）。
                if (baseMethod != null && baseMethod.IsVirtual)
                {
                    DynamicMethod dm = new DynamicMethod("G9248_BaseInspect", typeof(string),
                        new Type[] { typeof(ThingWithComps) }, typeof(G9248).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, baseMethod);
                    il.Emit(OpCodes.Ret);
                    baseGetter = (Func<ThingWithComps, string>)dm.CreateDelegate(typeof(Func<ThingWithComps, string>));
                }
            }
            catch (Exception ex)
            {
                resolveFault = "委托绑定失败：" + ex.GetType().Name;
            }
        }

        private static Dictionary<int, OpCode> BuildOpcodeMap()
        {
            Dictionary<int, OpCode> map = new Dictionary<int, OpCode>(256);
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                map[(ushort)op.Value] = op;
            }
            return map;
        }

        // 操作数宽度一律取自运行时权威 OpCodes 表的 OperandType，不手搓宽度表。
        private static int OperandSize(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        private static string Decode(MethodBase m, out int insnCount, out List<MethodBase> calls)
        {
            insnCount = 0;
            calls = new List<MethodBase>();
            MethodBody body = m.GetMethodBody();
            if (body == null) return "目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "取不到 IL 字节";
            Module module = m.Module;
            int pos = 0;
            while (pos < il.Length)
            {
                int b = il[pos];
                int key = b == 0xFE ? 0xFE00 | il[pos + 1] : b;
                OpCode op;
                if (!opcodeMap.TryGetValue(key, out op))
                    return "IL 偏移 " + pos + " 处遇到未知操作码 0x" + key.ToString("X");
                int size = op.Size;
                int operand = OperandSize(op.OperandType, il, pos + size);
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, pos + size);
                    try { calls.Add(module.ResolveMethod(token)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9248", e); calls.Add(null); }
                }
                pos += size + operand;
                insnCount++;
            }
            return null;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9248 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9248 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(Building_OutfitStand)) return "G9248 目标方法不是本类型的重写";
            if (targetMethod.IsStatic) return "G9248 目标方法应为实例方法（实例方法须用 __instance 绑定）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(string)) return "G9248 目标方法返回类型异常";
            if (mi.GetParameters().Length != 0) return "G9248 目标方法应为无参";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9248 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9248 取不到 IL 字节";
            if (il.Length != ExpectedCodeSize)
                return "G9248 宿主方法体大小已漂移：" + il.Length + "（当前基线 " + ExpectedCodeSize + "），请对当前程序集重算锚点";

            int insnCount;
            List<MethodBase> calls;
            string err = Decode(targetMethod, out insnCount, out calls);
            if (err != null) return "G9248 " + err;
            if (insnCount != ExpectedInsnCount)
                return "G9248 宿主指令数已漂移：" + insnCount + "（当前基线 " + ExpectedInsnCount + "）";

            int baseCalls = 0;
            int translateCalls = 0;
            int concatCalls = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodBase c = calls[i];
                if (c == null) continue;
                string n = c.Name;
                if (n == "GetInspectString") baseCalls++;
                else if (n == "Translate") translateCalls++;
                else if (n == "Concat") concatCalls++;
            }
            if (baseCalls != 1) return "G9248 期望恰好 1 处 base.GetInspectString 调用，实得 " + baseCalls;
            if (translateCalls < 1) return "G9248 未检出 Translate 调用，宿主语义已变";
            if (concatCalls < 2) return "G9248 未检出足够多的 Concat 调用，宿主语义已变";

            if (storageGroupField == null) return "G9248 反射成员缺失：storageGroup";
            if (innerContainerField == null) return "G9248 反射成员缺失：innerContainer";
            if (getRenamableLabelMi == null || getRenamableLabelMi.IsStatic) return "G9248 RenamableLabel 取值器缺失或不是实例成员";
            if (getMemberCountMi == null || getMemberCountMi.IsStatic) return "G9248 MemberCount 取值器缺失或不是实例成员";
            if (getCountMi == null || getCountMi.IsStatic) return "G9248 内容物计数取值器缺失或不是实例成员";
            if (getCountMi.ReturnType != typeof(int)) return "G9248 内容物计数取值器返回类型已变：" + getCountMi.ReturnType.Name;
            if (getAtMi == null || getAtMi.IsStatic) return "G9248 内容物按下标取值器缺失或不是实例成员";
            if (!typeof(Thing).IsAssignableFrom(getAtMi.ReturnType)) return "G9248 内容物按下标取值器返回类型已变：" + getAtMi.ReturnType.Name;
            if (getRenamableLabel == null || getMemberCount == null) return "G9248 属性取值委托未绑定";
            if (baseGetter == null) return "G9248 base 取值委托未绑定";
            if (resolveFault != null) return "G9248 " + resolveFault;

            MethodInfo mPre = typeof(G9248).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9248 Prefix 方法签名异常";
            MethodInfo mPost = typeof(G9248).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9248 Postfix 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9248 hits=" + hits + " certainMiss=" + certainMisses + " confirmMiss=" + confirmMisses
                   + " stores=" + stores + " entries=" + entries + " fallbacks=" + fallbacks;
        }

        private static int ContentsHash(Building_OutfitStand inst)
        {
            object ownerObj = innerContainerField.GetValue(inst);
            if (ownerObj == null) return 0;
            int count = (int)getCountMi.Invoke(ownerObj, null);
            int h = count * 397;
            for (int i = 0; i < count; i++)
            {
                atArgs[0] = i;
                Thing th = getAtMi.Invoke(ownerObj, atArgs) as Thing;
                if (th == null) continue;
                h = h * 31 + RuntimeHelpers.GetHashCode(th);
                h = h * 31 + th.stackCount;
                h = h * 31 + th.HitPoints;
                h = h * 31 + RuntimeHelpers.GetHashCode(th.def);
            }
            return h;
        }

        [HarmonyPrefix]
        private static bool Prefix(Building_OutfitStand __instance, ref string __result, out Pending __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Pending);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (resolveFault != null || baseGetter == null || storageGroupField == null
                    || innerContainerField == null || getRenamableLabel == null || getMemberCount == null || getCountMi == null || getAtMi == null)
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                Key k = default(Key);
                k.group = storageGroupField.GetValue(__instance);
                k.label = k.group == null ? null : getRenamableLabel((StorageGroup)k.group);
                k.members = k.group == null ? 0 : getMemberCount((StorageGroup)k.group);
                k.contents = ContentsHash(__instance);
                k.lang = LanguageDatabase.activeLanguage;
                k.dev = Prefs.DevMode;

                Entry e;
                if (!cache.TryGetValue(__instance, out e) || !e.valid) { certainMisses++; __state.K = k; __state.Armed = true; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!e.key.SameAs(k)) { certainMisses++; __state.K = k; __state.Armed = true; if (meter) ModuleProbe.Miss(Slot); return true; }
                string baseText = baseGetter(__instance);
                if (e.seenBase && string.Equals(e.baseText, baseText))
                {
                    __result = e.text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                e.baseText = baseText;
                e.seenBase = true;
                __state.K = k;
                __state.Armed = true;
                confirmMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9248", e);
                fallbacks++;
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Building_OutfitStand __instance, string __result, Pending __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            
            // 命中短路（Armed=false）时 Harmony 仍会调本后缀 ⇒ 先看交接标志，未交接绝不写缓存。
            try
            {
                if (!__state.Armed) return;
                if (State == null || !State.Active) return;
                Entry e;
                if (!cache.TryGetValue(__instance, out e))
                {
                    e = new Entry();
                    cache.Add(__instance, e);
                    entries++;
                }
                if (!e.key.SameAs(__state.K))
                {
                    e.seenBase = false;
                    e.baseText = null;
                }
                e.key = __state.K;
                e.text = __result;
                e.valid = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9248", e);
                fallbacks++;
            }
        }
    }
}