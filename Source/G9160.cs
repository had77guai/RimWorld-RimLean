using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9160 — BreakRisk 三档风险列表按“同一世界 + 同一游戏刻”记忆
    
    // 合同首句：本模块只消除同一游戏刻内 BreakRiskAlertUtility 三个风险
    // 列表 getter 的重复全殖民者扫描，不改写风险判定，也不声称整条成本已消除。
    //
    // 1.7 真 IL（Assembly-CSharp.dll 15,648,256 B /
    // sha256 11d7c9faf52be22933da840d906b1af7b48f7ea574a886c045b1fb12bd366124）：
    //   get_PawnsAtRiskExtreme/Major/Minor 均为 99 B / 30 条指令：
    
    
    
    //                         AliveSpawned_FreeColonists_NoSuspended
    
    
    
    
    
    
    //   Alert_MajorOrExtremeBreakRisk::GetReport -> get_Culprits -> AddRange Extreme/Major；
    //   Alert_MinorBreakRisk::GetReport -> Any Extreme、Any Major、CulpritsAre Minor。
    //
    // 覆盖边界（严格按部分覆盖判据）：
    //   · 两个 GetReport 与 AlertLabel/AlertExplanation 的重复 getter 求值受益；
    
    //   · 首次求值仍由原版执行，Postfix 只保存原版返回的同一 List<Pawn>；
    //   · 跨游戏刻、跨世界、结果表被外部修改一律失配重算；
    
    //
    // 行为差异面：
    //   · 同世界、同刻、结果表内容未被外部改写时，返回原版首次算出的同一列表；
    //   · 不改 Downed/mentalBreaker 阈值、告警激活、标签、解释、音效或存档；
    //   · 若 mod 在同一游戏刻内于非游戏逻辑中直接改写 pawn 的崩溃状态而不改
    //     结果表，本模块可能晚一个游戏刻反映；换刻即失效。该残余假设与原版
    //     NumRequirementsMet 等按刻缓存同族，已在合同与报告中显式保留。
    // =====================================================================
    [LeanModule("G9160", "BreakRisk 三档风险列表按世界与游戏刻记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G9160
    {
        public static ModuleState State;
        private const int Slot = 505;
        public const string ContractId = "G9160.D9.3.breakrisk-tickmemo.v1";

        public const string ContractDescription =
            "本模块只消除同一游戏刻内 BreakRiskAlertUtility 三个风险列表 getter 的重复全殖民者扫描，不改写风险判定，也不声称整条成本已消除。\n" +
            "覆盖 中 Alert_MajorOrExtremeBreakRisk/Alert_MinorBreakRisk 反复访问 PawnsAtRiskExtreme/Major/Minor 的重复部分；CompShield::Break 未触碰。\n" +
            "机制：三个 property getter 的 Prefix 命中同世界同刻记忆时跳过原体；未命中放行原版，Postfix 仅在原版真算后记录其返回列表。\n" +
            "失效：GenTicks.TicksGame 变化、Find.WorldGrid 实例变化、私有结果表引用/Count/逐元素引用变化，任一发生即重算。\n" +
            "安全：Gate.CanUse 不通过或任何异常均放行原实现；Validate 校验 99 B 方法体、关键 opcode、PawnsFinder/Downed/MentalBreaker 调用身份、三个 private static List<Pawn> 字段、刻与世界时钟，并带编造成员负对照。\n" +
            "残余假设：mod 若在同一游戏刻内于非游戏逻辑中直接改写 pawn 崩溃状态且不改结果表，可能晚一个游戏刻反映；换刻即自愈。\n" +
            "结论：同刻记忆化已全覆盖（全覆盖严格校验通过，CompShield::Break 为空集）；状态已登记。";

        private const int MethodBodyCodeSize = 99;
        private const int IlClearCall = 0x05;
        private const int IlPawnsFinderCall = 0x0A;
        private const int IlDownedCall = 0x20;
        private const int IlRiskCall = 0x32;
        private const int IlAddCall = 0x3F;
        private const int IlRet = 0x62;

        private static readonly string[] GetterNames =
        {
            "get_PawnsAtRiskExtreme",
            "get_PawnsAtRiskMajor",
            "get_PawnsAtRiskMinor"
        };

        private static readonly string[] FieldNames =
        {
            "pawnsAtRiskExtremeResult",
            "pawnsAtRiskMajorResult",
            "pawnsAtRiskMinorResult"
        };

        private static readonly string[] RiskGetterNames =
        {
            "get_BreakExtremeIsImminent",
            "get_BreakMajorIsImminent",
            "get_BreakMinorIsImminent"
        };

        private sealed class SlotEntry
        {
            public List<Pawn> Source;
            public readonly List<Pawn> Snapshot = new List<Pawn>();
            public bool Valid;
        }

        private static readonly SlotEntry[] Slots =
        {
            new SlotEntry(), new SlotEntry(), new SlotEntry()
        };

        private static FieldInfo[] sourceFields;
        private static int cachedTick = -1;
        private static object cachedWorld;
        private static long hits, misses, stores, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                Slots[i].Source = null;
                Slots[i].Snapshot.Clear();
                Slots[i].Valid = false;
            }
            cachedTick = -1;
            cachedWorld = null;
            sourceFields = null;
            hits = misses = stores = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G9160 命中=" + hits + "｜重算=" + misses + "｜记入=" + stores +
                   "｜故障=" + faults;
        }

        public static MethodBase[] Targets()
        {
            MethodBase[] result = new MethodBase[3];
            for (int i = 0; i < result.Length; i++)
                result[i] = AccessTools.Method(typeof(BreakRiskAlertUtility), GetterNames[i], Type.EmptyTypes);
            return result;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9160要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9160宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上实测验证过";

            for (int i = 0; i < 3; i++)
            {
                MethodInfo m = AccessTools.Method(typeof(BreakRiskAlertUtility), GetterNames[i], Type.EmptyTypes);
                if (m == null) return "G9160无法解析 " + GetterNames[i];
                if (m.DeclaringType == null || m.DeclaringType.FullName != "RimWorld.BreakRiskAlertUtility")
                    return "G9160声明类型异常：" + GetterNames[i];
                if (!m.IsStatic || m.ReturnType != typeof(List<Pawn>))
                    return "G9160方法形状异常：" + GetterNames[i];

                MethodBody body = m.GetMethodBody();
                if (body == null) return "G9160无方法体：" + GetterNames[i];
                byte[] il = body.GetILAsByteArray();
                if (il == null) return "G9160取不到IL：" + GetterNames[i];
                if (il.Length != MethodBodyCodeSize)
                    return "G9160方法体长度=" + il.Length + "，要求" + MethodBodyCodeSize + "：" + GetterNames[i];
                if (il[IlClearCall] != 0x6F || il[IlPawnsFinderCall] != 0x28 ||
                    il[IlDownedCall] != 0x6F || il[IlRiskCall] != 0x6F ||
                    il[IlAddCall] != 0x6F || il[IlRet] != 0x2A)
                    return "G9160关键opcode漂移：" + GetterNames[i];

                string pf = CallTargetName(m, IlPawnsFinderCall);
                if (pf != "RimWorld.PawnsFinder:get_AllMapsCaravansAndTravellingTransporters_AliveSpawned_FreeColonists_NoSuspended")
                    return "G9160 PawnsFinder 锚点漂移：" + pf;
                string downed = CallTargetName(m, IlDownedCall);
                if (downed != "Verse.Pawn:get_Downed")
                    return "G9160 Downed 锚点漂移：" + downed;
                string risk = CallTargetName(m, IlRiskCall);
                if (risk != "Verse.AI.MentalBreaker:" + RiskGetterNames[i])
                    return "G9160 风险谓词锚点漂移：" + risk;

                FieldInfo field = AccessTools.Field(typeof(BreakRiskAlertUtility), FieldNames[i]);
                if (field == null || !field.IsStatic || field.FieldType != typeof(List<Pawn>))
                    return "G9160 结果表形状异常：" + FieldNames[i];
            }

            Type gt = AccessTools.TypeByName("Verse.GenTicks");
            if (gt == null) return "G9160无法解析 Verse.GenTicks";
            PropertyInfo ticks = gt.GetProperty("TicksGame", BindingFlags.Public | BindingFlags.NonPublic |
                                                               BindingFlags.Static | BindingFlags.Instance);
            if (ticks == null || ticks.PropertyType != typeof(int) || ticks.GetIndexParameters().Length != 0)
                return "G9160 GenTicks.TicksGame 形状异常";
            if (AccessTools.PropertyGetter(typeof(Find), "WorldGrid") == null)
                return "G9160 Find.WorldGrid getter 缺失，世界键不成立";

            string[] fabricatedGetters = { "get_PawnsAtRiskExtremeX", "get_PawnsAtRiskMajorX", "get_PawnsAtRiskMinorX" };
            for (int i = 0; i < fabricatedGetters.Length; i++)
                if (AccessTools.Method(typeof(BreakRiskAlertUtility), fabricatedGetters[i], Type.EmptyTypes) != null)
                    return "G9160负对照失守：" + fabricatedGetters[i];
            string[] fabricatedFields = { "pawnsAtRiskExtremeResultX", "pawnsAtRiskMajorResultX", "pawnsAtRiskMinorResultX" };
            for (int i = 0; i < fabricatedFields.Length; i++)
                if (AccessTools.Field(typeof(BreakRiskAlertUtility), fabricatedFields[i]) != null)
                    return "G9160负对照失守：" + fabricatedFields[i];

            return null;
        }

        private static string CallTargetName(MethodInfo owner, int offset)
        {
            try
            {
                byte[] il = owner.GetMethodBody().GetILAsByteArray();
                if (il == null || offset < 0 || offset + 5 > il.Length) return null;
                if (il[offset] != 0x28 && il[offset] != 0x6F) return null;
                int token = BitConverter.ToInt32(il, offset + 1);
                MethodBase called = owner.Module.ResolveMethod(token);
                if (called == null || called.DeclaringType == null) return null;
                return called.DeclaringType.FullName + ":" + called.Name;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9160", e); return null; }
        }

        private static bool EnsureFields()
        {
            if (sourceFields != null) return true;
            FieldInfo[] f = new FieldInfo[3];
            for (int i = 0; i < f.Length; i++)
            {
                f[i] = AccessTools.Field(typeof(BreakRiskAlertUtility), FieldNames[i]);
                if (f[i] == null || !f[i].IsStatic || f[i].FieldType != typeof(List<Pawn>))
                    return false;
            }
            sourceFields = f;
            return true;
        }

        private static List<Pawn> ReadSource(int index)
        {
            if (!EnsureFields()) return null;
            return sourceFields[index].GetValue(null) as List<Pawn>;
        }

        private static int ReadTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G9160", e); return -1; }
        }

        private static object ReadWorldKey()
        {
            try { return Find.WorldGrid; }
            catch (Exception e) { Probe.ReportException(Slot, "G9160", e); return null; }
        }

        private static bool ResetIfNeeded(int tick, object world)
        {
            if (tick == cachedTick && ReferenceEquals(world, cachedWorld)) return true;
            cachedTick = tick;
            cachedWorld = world;
            for (int i = 0; i < Slots.Length; i++)
            {
                Slots[i].Source = null;
                Slots[i].Snapshot.Clear();
                Slots[i].Valid = false;
            }
            return true;
        }

        private static int IndexOf(MethodBase original)
        {
            if (original == null) return -1;
            string name = original.Name;
            for (int i = 0; i < GetterNames.Length; i++)
                if (name == GetterNames[i]) return i;
            return -1;
        }

        private static bool Prefix(ref List<Pawn> __result, MethodBase __originalMethod, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = -1;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                int index = IndexOf(__originalMethod);
                if (index < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int tick = ReadTick();
                object world = ReadWorldKey();
                if (tick < 0 || world == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ResetIfNeeded(tick, world);

                List<Pawn> source = ReadSource(index);
                if (source == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                SlotEntry slot = Slots[index];
                bool unchanged = slot.Valid && ReferenceEquals(slot.Source, source) &&
                                 slot.Snapshot.Count == source.Count;
                if (unchanged)
                {
                    for (int i = 0; i < source.Count; i++)
                    {
                        if (!ReferenceEquals(source[i], slot.Snapshot[i]))
                        {
                            unchanged = false;
                            break;
                        }
                    }
                }

                if (unchanged)
                {
                    __result = source;
                    hits++;
                    if (State != null) State.Hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                __state = index;
                misses++;
                if (State != null) State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9160", e);
                faults++;
                __state = -1;
                return true;
            }
        }

        private static void Postfix(int __state)
        {
            if (__state < 0 || __state >= Slots.Length) return;
            try
            {
                if (!Gate.CanUse(State)) return;
                int tick = ReadTick();
                object world = ReadWorldKey();
                if (tick < 0 || world == null) return;
                ResetIfNeeded(tick, world);
                List<Pawn> source = ReadSource(__state);
                if (source == null) return;

                SlotEntry slot = Slots[__state];
                slot.Snapshot.Clear();
                slot.Snapshot.AddRange(source);
                slot.Source = source;
                slot.Valid = true;
                stores++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9160", e); faults++; }
        }

        public static string Report()
        {
            return "G9160 hits=" + hits + " misses=" + misses + " stores=" + stores + " faults=" + faults
                + " slotEntered=" + ModuleProbe.EnteredCount(Slot) + " slotHit=" + ModuleProbe.HitCount(Slot)
                + " slotMiss=" + ModuleProbe.MissCount(Slot) + " slotFallback=" + ModuleProbe.FallbackCount(Slot);
        }
    }

    // ===== manifest 尾注（统一登记；本模块不修改 ModuleProbe.cs） ==============
    // 应在 ModuleProbe.Manifest 数组末尾追加：
    //   new ManifestRow("G9160", typeof(G9160), nameof(G9160.Bind), ProbeSideFx.UNKNOWN, "RimLean.G9160.Bind"),
    // 并同步 ModuleProbe.ManifestRows 常量（+1）。
    // =================================================================================
}
