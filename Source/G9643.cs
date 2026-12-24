using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet; 
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9643 — PawnsForSocialInfo 的 AddUnique O(n²) 改 HashSet 保序去重
    
    // 合同首句：本模块只把 PawnsForSocialInfo 内逐候选 List.Contains 去重改为
    // 等价的 HashSet 引用去重，保留共享静态结果表、候选顺序、筛选条件与 OpinionOf 调用。
    //
    // 1.7 真 IL（证据\il-1.7.txt；宿主 sha256 11d7c9…6124 / 15,648,256 B）：
    
    //     MapHeld.mapPawns.AllPawns 或 Caravan.PawnsListForReading；
    //     逐项 Humanlike/非自身/ShouldShowPawnRelations/双向OpinionOf后 AddUnique。
    
    
    //
    // 机制：
    //   · Prefix 完全复刻原筛选顺序，只把去重结构换成 HashSet<Pawn>；
    //   · source.Count<8 时仍用 result.Contains，避免小名单的 HashSet 分配；
    
    //   · 双向 OpinionOf 的短路顺序与原版一致。
    //
    // 覆盖边界：
    //   · #00049 的 AddUnique 线性查重成本完整消除；共享静态表是有意保留的中性结构；
    //   · #00026 仅受益于 Recache 的候选去重子项，OpinionOf/RelatedPawns/排序未覆盖；
    //   · 不改仪式 LovedOneParticipating 的后续 OpinionOf 与排序。
    //
    // 行为差异面（LOW/MEDIUM）：
    //   · HashSet 与 List.Contains 都使用 Pawn 默认相等；原版 Pawn 未覆写 Equals，按引用；
    //   · mod 若覆写 Pawn.Equals/GetHashCode 导致语义不同，Validate 无法识别，列为残余；
    //   · 不写除原版共享结果表外的宿主字段，不改 RNG/日志/信件/存档。
    // =====================================================================
    [LeanModule("G9643", "PawnsForSocialInfo AddUnique O(n²) 改HashSet保序去重", 2, HostGen.V17), HarmonyPatch]
    public static class G9643
    {
        public static ModuleState State;
        public const string ContractId = "G9643.D7.5.pawns-for-social-info-hashset.v1";

        public const string ContractDescription =
            "本模块只把 PawnsForSocialInfo 内逐候选 List.Contains 去重改为等价的 HashSet 引用去重，保留共享静态结果表、候选顺序、筛选条件与 OpinionOf 调用。\n" +
            "覆盖 的 AddUnique 线性查重成本； 仅部分受益。\n" +
            "机制：Prefix 复刻 Map/Caravan 来源、Humanlike/非自身/ShouldShow/双向OpinionOf短路顺序；source.Count>=8时HashSet去重，小名单保留Contains；结果仍写回同一静态List。\n" +
            "安全：State/Gate不通过、反射句柄缺失、参数异常或任何例外均return true；Validate钉158/63、AddUnique 17/8、ShouldShow签名、静态结果表与负对照。\n" +
            "残余：依赖Pawn默认Equals/GetHashCode为引用语义；不写除共享结果表外宿主字段、不改RNG/日志/信件/存档。";

        private static MethodInfo mTarget, mShouldShow;
        private static FieldInfo fResult;
        private static Func<Pawn, Pawn, bool> shouldShow;
        private static bool resolved, resolveFailed;
        private static long calls, hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=516（manifest行号），真实分支打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 516;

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
            if (resolveFailed) return;
            try
            {
                mTarget = AccessTools.Method(typeof(SocialCardUtility), "PawnsForSocialInfo", new Type[] { typeof(Pawn) });
                mShouldShow = AccessTools.Method(typeof(SocialCardUtility), "ShouldShowPawnRelations", new Type[] { typeof(Pawn), typeof(Pawn) });
                fResult = AccessTools.Field(typeof(SocialCardUtility), "pawnsForSocialInfoTmp");
                if (mTarget == null || mShouldShow == null || fResult == null || fResult.FieldType != typeof(List<Pawn>))
                {
                    resolveFailed = true;
                    return;
                }
                shouldShow = (Func<Pawn, Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, Pawn, bool>), mShouldShow);
                resolved = true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9643", e);
                resolveFailed = true;
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn __0, ref List<Pawn> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__0 == null || !resolved) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                List<Pawn> result = (List<Pawn>)fResult.GetValue(null);
                if (result == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                result.Clear();

                List<Pawn> source;
                Map map = __0.MapHeld;
                if (map != null)
                {
                    source = map.mapPawns.AllPawns;
                }
                else if (CaravanUtility.IsCaravanMember(__0))
                {
                    Caravan caravan = CaravanUtility.GetCaravan(__0);
                    source = caravan == null ? null : caravan.PawnsListForReading;
                }
                else
                {
                    source = null;
                }
                if (source == null)
                {
                    __result = result;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }

                HashSet<Pawn> seen = source.Count >= 8 ? new HashSet<Pawn>() : null;
                for (int i = 0; i < source.Count; i++)
                {
                    Pawn p = source[i];
                    if (p == null || !p.RaceProps.Humanlike || ReferenceEquals(p, __0) || !shouldShow(p, __0))
                        continue;
                    int a = __0.relations.OpinionOf(p);
                    if (a == 0)
                    {
                        int b = p.relations.OpinionOf(__0);
                        if (b == 0) continue;
                    }
                    bool duplicate = seen != null ? !seen.Add(p) : result.Contains(p);
                    if (!duplicate) result.Add(p);
                }
                __result = result;
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                if (State != null) State.Hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9643.PawnsForSocialInfo/" + Gate.Desc(e));
                return true;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9643要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9643只在1.7实测锚点下取证";
            if (!resolved) return "G9643目标/ShouldShow/共享结果表解析失败";
            if (!mTarget.IsStatic || mTarget.ReturnType != typeof(List<Pawn>) || mTarget.GetParameters().Length != 1 ||
                mTarget.GetParameters()[0].ParameterType != typeof(Pawn))
                return "G9643 PawnsForSocialInfo 签名漂移";
            if (S062IlScan.CodeSize(mTarget) != 158 || S062IlScan.CountInstructions(mTarget) != 63)
                return "G9643 PawnsForSocialInfo 指纹漂移，要求158/63";
            if (S062IlScan.CountCall(mTarget, "AddUnique", "GenCollection") != 1 ||
                S062IlScan.CountCall(mTarget, "OpinionOf", "Pawn_RelationsTracker") != 2 ||
                S062IlScan.CountCall(mTarget, "ShouldShowPawnRelations", "SocialCardUtility") != 1)
                return "G9643 去重/OpinionOf/筛选锚漂移";
            if (!mShouldShow.IsStatic || mShouldShow.ReturnType != typeof(bool) || shouldShow == null)
                return "G9643 ShouldShowPawnRelations 委托形状漂移";
            if (fResult == null || !fResult.IsStatic || fResult.FieldType != typeof(List<Pawn>))
                return "G9643 pawnsForSocialInfoTmp 形状漂移";
            if (AccessTools.Method(typeof(SocialCardUtility), "PawnsForSocialInfo_G9643_SYNTHETIC", new Type[] { typeof(Pawn) }) != null)
                return "G9643负对照失守";
            return null;
        }

        public static string Report()
        {
            return "G9643 calls=" + calls + " served=" + hits + " misses=" + misses + " faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear() { calls = hits = misses = faults = 0; }

        public static string Diagnostics()
        {
            return "G9643 calls=" + calls + " served=" + hits + " misses=" + misses + " faults=" + faults;
        }
    }
}

// ── manifest 尾注（统一接线；不改现有源码/正式清单）────────────────────────
// Id: G9643
// ContractId: G9643.D7.5.pawns-for-social-info-hashset.v1
// Bind: RimLean.G9643.Bind(ModuleState)
// Targets: RimWorld.SocialCardUtility::PawnsForSocialInfo(Pawn)

// Prefix: 复刻原筛选与双向OpinionOf短路；HashSet保序去重；仍返回同一静态List
// RuntimeGate: Gate.CanUse(State)；异常/Blocked/句柄缺失 => return true
// Validate: 签名+158/63+AddUnique×1+OpinionOf×2+ShouldShow×1+静态结果表+负对照

// Clear: RimLean.G9643.Clear()
