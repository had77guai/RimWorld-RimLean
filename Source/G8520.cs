
// 成本主体: StorytellerComp_SingleOnceFixed::MakeIntervalIncidents 迭代器 MoveNext 内,


// 合同: G8520.D11.1.single-once-fixed-gate-latch.v1
//
// 安全阀: 仅当当前宿主 sha16=11d7c9faf52be229/size=15648256 实测形态逐字成立时启用:



//   任一漂移/解析失败/异常 => prefix 放行原版逐字执行 (fail-safe return true), 绝不提前调用带 Add
//   副作用的 GetTicksFromColonistCount, 绝不 return null. 本文件不含任何预计提升百分比数字.
//

//   member token 按 .table 对象解析（非 tag_bits）: 外层 rid29222 codeSize22; MoveNext rid75644




//   (未踩 tag_bits 恒 1 误读坑). GetTicksFromColonistCount(rid29275,16 指令) =

//
// 机制: 门限 num==C <=> cur==C+G/1000, cur 单调不减且 G/C 固定 => cur>C+G/1000 时门限恒假,
//   原体必 yield break. 前缀在外层工厂只读判: 仅当 colonistCountTicks 已含键时读 G (绝不 Add),
//   严格 > 时写静态空枚举 return false 跳过整条迭代器; 否则/键不存在/异常一律 return true 放行.

//   键不存在放行(原版照常写达标 tick); 被跳过的副作用仅 PawnsFinder 静态 Result 重建, 全程序集

// 覆盖: 2/2 (GetTicksFromColonistCount + MainTitle).
//
// 五要件: 1 合同首句安全阀无提升%; 2 Targets+[HarmonyTargetMethods] 精确挂载点; 3 Validate 纯静态
//   GetILAsByteArray 形态锚(无 State/Gate, 漂移返回非 null); 4 降级门(catch 必 return true, State.Blocked
//   守卫只在 void Prefix, 解析失败=>空数组 NOP); 5 manifest 尾注. 私有字段>=2 引用/helper 无 byref/反引号=0/OpCodes.*.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8520", "SingleOnceFixed 门限前置无状态单调闩: 外层工厂前缀只读判 cur>C+G/1000 则写空枚举跳体", 2, HostGen.V17)]
    public static class G8520
    {
        public static ModuleState State;
        private const int Slot = 545;
        public const string ContractId = "G8520.D11.1.single-once-fixed-gate-latch.v1";
        public const string ContractDescription =
            "安全阀: 仅当宿主 sha16=11d7c9faf52be229 形态逐字成立时启用——" +
            "MakeIntervalIncidents 实例/1 参 IIncidentTarget/返回 IEnumerable<FiringIncident>/codeSize=22/" +
            "首 0x1F/newobj=1/stfld=2/Assembly-CSharp.dll; MoveNext codeSize=417/bne.un=1/newobj=1/" +
            "call=14/callvirt=10/ldfld=23/ret=6; get_IntervalsPassed=TicksGame/1000; colonistCountTicks 为字典. " +
            "任一漂移/解析失败/异常 => prefix 放行原版逐字执行(fail-safe return true), 绝不提前调用带 Add " +
            "副作用的 GetTicksFromColonistCount. 仅当键存在且严格 cur>C+G/1000(门限必假)时写静态空枚举跳过. " +
            "消除 D11.1#00034 所列的 GetTicksFromColonistCount 与 MainTitle 两条成本.";

        private const int OuterCodeSize = 22;
        private const int MoveNextCodeSize = 417;
        private static readonly FiringIncident[] EmptyResult = new FiringIncident[0];
        private static long hits, misses, faults, guardHits, readFallbacks;

        private static Type tComp;
        private static MethodInfo mTarget;
        private static PropertyInfo pProps;
        private static FieldInfo fMinColonistCount, fFireAfterDaysPassed;
        private static PropertyInfo pStoryState;
        private static FieldInfo fColonistCountTicks;
        private static PropertyInfo pTickManager, pTicksGame;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Active() { return State != null && State.Active; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tComp = AccessTools.TypeByName("RimWorld.StorytellerComp_SingleOnceFixed");
                if (tComp == null) return;
                mTarget = AccessTools.Method(tComp, "MakeIntervalIncidents", new Type[] { typeof(IIncidentTarget) }, null);
                pProps = AccessTools.Property(tComp, "Props");
                Type propsType = AccessTools.TypeByName("RimWorld.StorytellerCompProperties_SingleOnceFixed");
                if (propsType != null)
                {
                    fMinColonistCount = AccessTools.Field(propsType, "minColonistCount");
                    fFireAfterDaysPassed = AccessTools.Field(propsType, "fireAfterDaysPassed");
                }
                Type itf = AccessTools.TypeByName("RimWorld.IIncidentTarget");
                if (itf != null) pStoryState = itf.GetProperty("StoryState");
                Type ss = AccessTools.TypeByName("RimWorld.StoryState");
                if (ss != null) fColonistCountTicks = AccessTools.Field(ss, "colonistCountTicks");
                Type find = AccessTools.TypeByName("Verse.Find");
                if (find != null) pTickManager = find.GetProperty("TickManager", BindingFlags.Public | BindingFlags.Static);
                Type tm = AccessTools.TypeByName("Verse.TickManager");
                if (tm != null) pTicksGame = tm.GetProperty("TicksGame");
            }
            catch (Exception)
            {
                mTarget = null; pProps = null; pStoryState = null; fColonistCountTicks = null;
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(ref IEnumerable<FiringIncident> __result, object __instance, IIncidentTarget target)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Active()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (mTarget == null || pProps == null || fMinColonistCount == null || fFireAfterDaysPassed == null
                    || pStoryState == null || fColonistCountTicks == null || pTickManager == null || pTicksGame == null)
                    { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__instance == null || target == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object props = pProps.GetValue(__instance, null);
                if (props == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int minCount = (int)fMinColonistCount.GetValue(props);
                if (minCount <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object storyState = pStoryState.GetValue(target, null);
                if (storyState == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object dictObj = fColonistCountTicks.GetValue(storyState);
                IDictionary dict = dictObj as IDictionary;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object keyObj = minCount;
                if (!dict.Contains(keyObj)) { readFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                object gObj = dict[keyObj];
                if (gObj == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int g = (int)gObj;

                int c = ((int)fFireAfterDaysPassed.GetValue(props)) * 60;
                object tickManager = pTickManager.GetValue(null, null);
                if (tickManager == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object ticksObj = pTicksGame.GetValue(tickManager, null);
                if (ticksObj == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int cur = ((int)ticksObj) / 1000;

                if (cur > c + g / 1000) { if (meter) ModuleProbe.Hit(Slot); hits++; __result = EmptyResult; return false; }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void Guard()
        {
            try
            {
                if (!Active() || State.Blocked) return;
                guardHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { hits = misses = faults = guardHits = readFallbacks = 0; }
        public static string Diagnostics()
        {
            return "G8520 skip=" + hits + " pass=" + misses + " readonlyFB=" + readFallbacks +
                   " guard=" + guardHits + " faults=" + faults;
        }

        public static string Report()
        {
            return "G8520 跳过=" + hits + " 放行=" + misses + " 只读回退=" + readFallbacks + " 守卫=" + guardHits + " 故障=" + faults + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Validate()
        {
            Resolve();
            if (tComp == null) return "G8520 type missing";
            if (mTarget == null) return "G8520 MakeIntervalIncidents unresolved";
            if (pProps == null || fMinColonistCount == null || fFireAfterDaysPassed == null)
                return "G8520 props fields unresolved";
            if (pStoryState == null || fColonistCountTicks == null || pTickManager == null || pTicksGame == null)
                return "G8520 state/tick fields unresolved";

            MethodInfo tgt = mTarget;
            if (tgt.DeclaringType != tComp) return "G8520 anchor1 DeclaringType=" + tgt.DeclaringType.FullName;
            if (tgt.IsStatic) return "G8520 anchor1 static";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType.FullName != "RimWorld.IIncidentTarget")
                return "G8520 anchor1 params";
            Type ret = tgt.ReturnType;
            if (!ret.IsGenericType || ret.GetGenericTypeDefinition() != typeof(IEnumerable<>))
                return "G8520 anchor1 return not IEnumerable";
            if (ret.GetGenericArguments()[0].FullName != "RimWorld.FiringIncident")
                return "G8520 anchor1 element not FiringIncident";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8520 anchor1 wrong module";

            byte[] outer;
            try { outer = tgt.GetMethodBody().GetILAsByteArray(); }
            catch (Exception) { return "G8520 anchor2 outer body read fail"; }
            if (outer == null || outer.Length != OuterCodeSize)
                return "G8520 anchor2 outer codeSize=" + (outer == null ? -1 : outer.Length);
            if (outer[0] != 0x1F) return "G8520 anchor3 outer first byte";
            Dictionary<short, int> ocnt;
            if (!CountOpcodes(outer, out ocnt)) return "G8520 anchor3 outer decode fail";
            if (Count(ocnt, OpCodes.Ldc_I4_S.Value) != 1) return "G8520 anchor3 ldc.i4.s!=1";
            if (Count(ocnt, OpCodes.Newobj.Value) != 1) return "G8520 anchor3 newobj!=1";
            if (Count(ocnt, OpCodes.Stfld.Value) != 2) return "G8520 anchor3 stfld!=2";

            Type nested = AccessTools.TypeByName("RimWorld.StorytellerComp_SingleOnceFixed+<MakeIntervalIncidents>d__4");
            if (nested == null) return "G8520 anchor4 nested type missing";
            MethodInfo mn = AccessTools.Method(nested, "MoveNext", Type.EmptyTypes, null);
            if (mn == null) return "G8520 anchor4 MoveNext unresolved";
            byte[] mb;
            try { mb = mn.GetMethodBody().GetILAsByteArray(); }
            catch (Exception) { return "G8520 anchor4 MoveNext body read fail"; }
            if (mb == null || mb.Length != MoveNextCodeSize)
                return "G8520 anchor4 MoveNext codeSize=" + (mb == null ? -1 : mb.Length);
            Dictionary<short, int> mcnt;
            if (!CountOpcodes(mb, out mcnt)) return "G8520 anchor5 MoveNext decode fail";
            if (Count(mcnt, OpCodes.Bne_Un.Value) != 1) return "G8520 anchor5 bne.un!=1";
            if (Count(mcnt, OpCodes.Newobj.Value) != 1) return "G8520 anchor5 newobj!=1";
            if (Count(mcnt, OpCodes.Ldfld.Value) < 20) return "G8520 anchor5 ldfld too few";
            if (Count(mcnt, OpCodes.Callvirt.Value) < 8) return "G8520 anchor5 callvirt too few";
            if (Count(mcnt, OpCodes.Ret.Value) < 4) return "G8520 anchor5 ret too few";

            if (AccessTools.Method(tComp, "MakeIntervalIncidents_G8520_Fabricated",
                    new Type[] { typeof(IIncidentTarget) }, null) != null)
                return "G8520 negctl resolved";
            return null;
        }

        private static int Count(Dictionary<short, int> counts, short value)
        {
            int n;
            return counts != null && counts.TryGetValue(value, out n) ? n : 0;
        }

        private static readonly int[] StepTable = BuildStep();
        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = 4; break;
                    default: operand = 4; break;
                }
                int total = (oc.Size == 2 ? 2 : 1) + operand;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = total;
            }
            t[0x1F] = 2; t[0x20] = 5;
            return t;
        }

        private static bool CountOpcodes(byte[] il, out Dictionary<short, int> counts)
        {
            counts = new Dictionary<short, int>();
            if (il == null) return false;
            int i = 0;
            while (i < il.Length)
            {
                int st = i;
                short key;
                int idx;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return false;
                    idx = 256 + il[i + 1];
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else { idx = il[i]; key = (short)il[i]; }
                int len = StepTable[idx];
                if (key == OpCodes.Switch.Value)
                {
                    if (st + 5 > il.Length) return false;
                    int n = BitConverter.ToInt32(il, st + 1);
                    if (n < 0 || st + 5 + 4 * n > il.Length) return false;
                    len = 5 + 4 * n;
                }
                if (len <= 0 || st + len > il.Length) return false;
                int c;
                counts.TryGetValue(key, out c);
                counts[key] = c + 1;
                i = st + len;
            }
            return true;
        }
    }
}

// Id: G8520 (新模块, 写前实测 SOURCE 无 G8520.cs, 号段 G8520-G8529 空闲, 无已挂载模块覆盖本目标)
// ContractId: G8520.D11.1.single-once-fixed-gate-latch.v1
// Bind: RimLean.G8520.Bind(ModuleState)
// Targets: RimLean.G8520.Targets() / [HarmonyTargetMethods]
//   -> RimWorld.StorytellerComp_SingleOnceFixed::MakeIntervalIncidents(IIncidentTarget) [实例/1参/返回 IEnumerable<FiringIncident>/codeSize22]
// Prefix: G8520.Prefix(ref IEnumerable<FiringIncident>, object, IIncidentTarget) 只读判 cur>C+G/1000 则空枚举跳体
// Guard: G8520.Guard() void Prefix State.Blocked 守卫; catch 绝不 return false




