using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9640 — IsInteractionBlocked 无精神状态分支的 hediff 全表扫描记忆化
    
    // 合同首句：本模块只消除无精神状态 pawn 每次 IsInteractionBlocked 都重复
    // 扫描 health.hediffSet.hediffs 的成本，不改变精神状态分支、Lord 判定或交互结果。
    //
    // 1.7 真 IL（证据\il-1.7.txt；宿主 sha256 11d7c9…6124 / 15,648,256 B）：
    //   PawnUtility::IsInteractionBlocked(Pawn,InteractionDef,bool,bool)
    
    //     MentalStateDef==null 时进入 hediff 分支，
    //     对 List<Hediff> 逐项读 Hediff.def.blocksSocialInteraction，命中即 true；
    //     否则 GetLord + Lord.BlocksSocialInteraction。def/null 标志在该分支不参与。
    //   因此缓存键只需 pawn + hediffs 列表引用 + List._version；Lord 每次仍实时求值。
    //   缓存载体用 ConditionalWeakTable（取舍：优先弱表而非定长淘汰表）：键 Pawn 被回收时
    //   条目连同所持 List<Hediff> 一并释放，长局大量临时 Pawn 不再强引用驻留；弱表无计数
    //   接口、无清空入口，报告口径记为 cache=weak，Clear() 以整表重建代替逐项清除。
    //
    // 覆盖边界：
    //   · #00005 的每 tick CurrentSocialMode 链只消 hediff 全扫，不声称整条已修复；
    //   · #00006 的 def 无关 hediff 重扫由本模块收敛，距离/视线复算由 G9641 处理；
    //   · 精神状态非空时完全放行原版，保留 def 例外名单语义。
    //
    // 行为差异面（MEDIUM）：
    //   · List._version 捕获增删；若 mod 就地替换 Hediff.def 而不改列表版本，可能晚扫；
    //   · Lord 查询与 BlocksSocialInteraction 不缓存，LordJob 变化仍即时可见；
    //   · 不写宿主字段、不动 Rand、Log、Letter、存档。
    // =====================================================================
    [LeanModule("G9640", "IsInteractionBlocked 无精神状态 hediff 全表扫描按列表版本记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G9640
    {
        public static ModuleState State;
        public const string ContractId = "G9640.D7.5.isinteractionblocked-hediff-memo.v1";

        public const string ContractDescription =
            "本模块只消除无精神状态 pawn 每次 IsInteractionBlocked 都重复扫描 health.hediffSet.hediffs 的成本，不改变精神状态分支、Lord 判定或交互结果。\n" +
            "覆盖 的 hediff 全扫子项与 的 def 无关 hediff 重扫；距离/视线复算由 G9641 处理。\n" +
            "机制：Prefix 仅在 MentalStateDef==null 时接管；键=pawn+hediffs列表引用+List._version；首次扫描原版同谓词，后续直接复用 blocksSocialInteraction 聚合值，GetLord/Lord.BlocksSocialInteraction 仍每次实时调用。\n" +
            "安全：Gate.CanUse 假、State 非活跃、参数/列表形状异常或任何异常均 return true 放行原版；Validate 钉 codeSize=139/70指令/0EH、MentalStateDef/GetLord/BlocksSocialInteraction 调用与 List._version，带负对照。\n" +
            "残余：mod 就地替换 Hediff.def 且不改列表版本时可能晚扫；不写宿主字段、不动 RNG/日志/信件/存档。终态：部分覆盖候选，不自行落账。";

        private sealed class CacheEntry
        {
            public List<Hediff> List;
            public int Version;
            public bool Blocked;
        }

        private static ConditionalWeakTable<Pawn, CacheEntry> Cache = new ConditionalWeakTable<Pawn, CacheEntry>();
        private static FieldInfo fListVersion;
        private static MethodInfo mTarget;
        private static bool resolved;
        private static long calls, hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=511（manifest行号），真实分支打点见 Prefix（Probe.S2SlotsReady 门控）。原缓存条目嵌套类型同名 Slot 已改名 CacheEntry 避让探针常量。
        private const int Slot = 509;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget == null ? new MethodBase[0] : new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mTarget = AccessTools.Method(typeof(PawnUtility), "IsInteractionBlocked",
                    new Type[] { typeof(Pawn), typeof(InteractionDef), typeof(bool), typeof(bool) });
                fListVersion = AccessTools.Field(typeof(List<Hediff>), "_version");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9640", e);
                mTarget = null;
                fListVersion = null;
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn __0, InteractionDef __1, bool __2, bool __3, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__0 == null || __0.health == null || __0.health.hediffSet == null || fListVersion == null)
                    { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0.MentalStateDef != null) { if (meter) ModuleProbe.Fallback(Slot); return true; } // def 例外名单分支完全留给原版
                List<Hediff> hediffs = __0.health.hediffSet.hediffs;
                if (hediffs == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int version = (int)fListVersion.GetValue(hediffs);

                CacheEntry slot;
                if (Cache.TryGetValue(__0, out slot) && ReferenceEquals(slot.List, hediffs) && slot.Version == version)
                {
                    __result = slot.Blocked || LordBlocks(__0);
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    if (State != null) State.Hits++;
                    return false;
                }

                bool blocked = false;
                for (int i = 0; i < hediffs.Count; i++)
                {
                    Hediff h = hediffs[i];
                    if (h != null && h.def != null && h.def.blocksSocialInteraction)
                    {
                        blocked = true;
                        break;
                    }
                }
                CacheEntry fresh = Cache.GetValue(__0, delegate (Pawn k) { return new CacheEntry { List = hediffs, Version = version, Blocked = blocked }; });
                if (!ReferenceEquals(fresh.List, hediffs) || fresh.Version != version)
                {
                    fresh.List = hediffs;
                    fresh.Version = version;
                    fresh.Blocked = blocked;
                }
                __result = blocked || LordBlocks(__0);
                if (meter) ModuleProbe.Hit(Slot);
                misses++;
                if (State != null) State.Misses++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9640.IsInteractionBlocked/" + Gate.Desc(e));
                return true;
            }
        }

        private static bool LordBlocks(Pawn pawn)
        {
            Verse.AI.Group.Lord lord = Verse.AI.Group.LordUtility.GetLord(pawn);
            return lord != null && lord.BlocksSocialInteraction(pawn);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9640要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9640宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7实测锚点下取证";
            if (mTarget == null) return "G9640无法解析 IsInteractionBlocked(Pawn,InteractionDef,bool,bool)";
            if (!mTarget.IsStatic || mTarget.ReturnType != typeof(bool)) return "G9640目标静态/返回形状漂移";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 4 || ps[0].ParameterType != typeof(Pawn) || ps[1].ParameterType != typeof(InteractionDef) ||
                ps[2].ParameterType != typeof(bool) || ps[3].ParameterType != typeof(bool))
                return "G9640目标参数形状漂移";
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G9640目标不在 Assembly-CSharp.dll";
            if (S062IlScan.CodeSize(mTarget) != 139 || S062IlScan.CountInstructions(mTarget) != 70)
                return "G9640 codeSize/指令数漂移，要求139/70";
            if (mTarget.GetMethodBody().ExceptionHandlingClauses.Count != 0)
                return "G9640 EH数量漂移，要求0";
            if (S062IlScan.CountCall(mTarget, "get_MentalStateDef", "Pawn") != 1)
                return "G9640 MentalStateDef 锚漂移";
            if (S062IlScan.CountCall(mTarget, "GetLord", "LordUtility") != 1 ||
                S062IlScan.CountCall(mTarget, "BlocksSocialInteraction", "Lord") != 1)
                return "G9640 Lord 锚漂移";
            if (fListVersion == null || fListVersion.IsStatic || fListVersion.FieldType != typeof(int))
                return "G9640 List<Hediff>._version 形状漂移";
            if (AccessTools.Field(typeof(HediffSet), "hediffs") == null)
                return "G9640 HediffSet.hediffs 缺失";
            if (AccessTools.Method(typeof(PawnUtility), "IsInteractionBlocked_G9640_SYNTHETIC",
                    new Type[] { typeof(Pawn), typeof(InteractionDef), typeof(bool), typeof(bool) }) != null)
                return "G9640负对照失守";
            return null;
        }

        public static string Report()
        {
            return "G9640 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults + " cache=weak" + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            // ConditionalWeakTable 无清空入口：整表丢弃重建，旧条目随键 Pawn 一并可回收。
            Cache = new ConditionalWeakTable<Pawn, CacheEntry>();
            calls = hits = misses = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G9640 calls=" + calls + " hits=" + hits + " misses=" + misses +
                   " faults=" + faults + " cache=weak";
        }
    }
}

// ── manifest 尾注（统一接线；不改现有源码/正式清单）────────────────────────
// Id: G9640
// ContractId: G9640.D7.5.isinteractionblocked-hediff-memo.v1
// Bind: RimLean.G9640.Bind(ModuleState)
// Targets: RimWorld.PawnUtility::IsInteractionBlocked(Pawn,InteractionDef,bool,bool)

// Prefix: MentalStateDef==null 时以 pawn+hediffs引用+List._version 记忆 blocksSocialInteraction；
//   GetLord/Lord.BlocksSocialInteraction 仍实时；异常/Blocked/形状漂移 => true 放行
// Validate: 签名+模块+codeSize/指令数/EH+MentalStateDef/GetLord/Lord调用+_version+负对照
// RuntimeGate: Gate.CanUse(State)；catch Gate.Block 后 return true

// Clear: RimLean.G9640.Clear()
