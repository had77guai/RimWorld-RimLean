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
    // G9641 — TryInteractRandomly 候选预检结果在权重横扫内复用
    
    // 合同首句：本模块只复用同一次 TryInteractRandomly 内已通过的空 def 候选预检，
    // 消除每个 InteractionDef 权重 λ 中重复的携带/生成/距离/视线/常态状态检查。
    //
    // 1.7 真 IL（证据\il-1.7.txt；宿主 sha256 11d7c9…6124 / 15,648,256 B）：
    
    //     通过后才进入 TryRandomElementByWeight；权重 λ 内再次 CanInteractNowWith(p,def)。
    
    //     IsGoodPositionForInteraction(LOS)、CanInitiateInteraction、CanReceiveInteraction。
    //   IsInteractionBlocked 真 IL 证明 MentalStateDef==null 时 def 不参与 hediff/Lord 分支。
    //
    // 机制：
    //   · TryInteractRandomly 最外层进入开轮、Finalizer 关轮并清空；
    //   · 空 def 预检由原版执行，Postfix 仅在结果为 true 时记录 (tracker,recipient)；
    //   · 同轮后续非空 def 调用，若双方当前仍无精神状态，直接返回该预检 true；
    //   · 有精神状态、预检失败、形状异常或任何例外均放行原版，保留 def 例外名单语义。
    //
    // 覆盖边界：
    //   · 完整覆盖 #00006 的“def 无关检查在 λ 内重复”主体；hediff 全扫另由 G9640 收敛；
    //   · 不消名单复制/洗牌（#00008）、权重函数自身重原语（#00034）、RNG 或候选顺序；
    //   · TryInteractWith 成功后同轮不再重复预检，但原版 lastInteractionTime 此刻尚未写入。
    //
    // 行为差异面（MEDIUM）：
    //   · 若 mod 在权重 λ 内就地改变位置/携带/生成状态而不改精神状态，同轮后续 def 会沿用预检；
    //   · 原版 1.7 权重函数不写这些状态；关卡/人物事件在一轮外发生，下轮重新预检；
    //   · 不写宿主字段、不改 RNG 消耗、不改变权重λ调用次数与候选顺序。
    // =====================================================================
    [LeanModule("G9641", "TryInteractRandomly 空def候选预检在同轮权重横扫复用", 2, HostGen.V17), HarmonyPatch]
    public static class G9641
    {
        public static ModuleState State;
        public const string ContractId = "G9641.D7.5.random-interaction-precheck-reuse.v1";

        public const string ContractDescription =
            "本模块只复用同一次 TryInteractRandomly 内已通过的空 def 候选预检，消除每个 InteractionDef 权重 λ 中重复的携带/生成/距离/视线/常态状态检查。\n" +
            "覆盖 的 def 无关检查重复主体；hediff 全扫由 G9640 收敛，名单复制/洗牌与权重函数重原语未覆盖。\n" +
            "机制：TryInteractRandomly 最外层 Prefix/Finalizer 开闭轮；CanInteractNowWith(p,null) 原版执行后 Postfix 记 true；同轮非空 def 且双方仍无精神状态时 Prefix 直接回放 true。\n" +
            "安全：State/Gate 不通过、预检失败、精神状态出现、反射/参数异常均 return true；Validate 钉 TryInteractRandomly 524/170、CanInteractNowWith 77/35、关键调用与负对照。\n" +
            "残余：mod 若在同轮权重 λ 内改变位置/携带/生成状态，后续 def 可能沿用旧预检；原版 1.7 无此写入。不写宿主字段、不改 RNG/候选顺序/权重调用次数。";

        private struct Key : IEquatable<Key>
        {
            public readonly Pawn_InteractionsTracker Tracker;
            public readonly Pawn Recipient;
            public Key(Pawn_InteractionsTracker tracker, Pawn recipient) { Tracker = tracker; Recipient = recipient; }
            public bool Equals(Key other)
            {
                return ReferenceEquals(Tracker, other.Tracker) && ReferenceEquals(Recipient, other.Recipient);
            }
            public override bool Equals(object obj) { return obj is Key && Equals((Key)obj); }
            public override int GetHashCode()
            {
                return (RuntimeHelpers.GetHashCode(Tracker) * 397) ^ RuntimeHelpers.GetHashCode(Recipient);
            }
        }

        private static readonly Dictionary<Key, bool> Prechecks = new Dictionary<Key, bool>();
        private static MethodInfo mRandom, mCan;
        private static FieldInfo fPawn;
        private static bool resolved;
        private static int depth;
        private static long calls, hits, misses, faults, rounds;
        // ★ RimLean 特敏探针：Slot=515（manifest行号），真实分支打点见 CanPrefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 513;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mRandom != null) list.Add(mRandom);
            if (mCan != null) list.Add(mCan);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mRandom = AccessTools.Method(typeof(Pawn_InteractionsTracker), "TryInteractRandomly", Type.EmptyTypes);
                mCan = AccessTools.Method(typeof(Pawn_InteractionsTracker), "CanInteractNowWith",
                    new Type[] { typeof(Pawn), typeof(InteractionDef) });
                
                // 源码直引会在跨程序集编译下报 CS1061，必须反射。
                fPawn = AccessTools.Field(typeof(Pawn_InteractionsTracker), "pawn");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9641", e);
                mRandom = null;
                mCan = null;
                fPawn = null;
            }
        }

        private static HarmonyMethod Patch(string name)
        {
            MethodInfo m = typeof(G9641).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) throw new MissingMethodException("G9641." + name);
            return new HarmonyMethod(m);
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new ArgumentNullException("harmony");
            if (mRandom == null || mCan == null) throw new MissingMethodException("G9641 target missing");
            harmony.Patch(mRandom, prefix: Patch(nameof(RandomPrefix)), finalizer: Patch(nameof(RandomFinalizer)));
            harmony.Patch(mCan, prefix: Patch(nameof(CanPrefix)), postfix: Patch(nameof(CanPostfix)));
        }

        [HarmonyPrefix]
        private static void RandomPrefix(out bool __state)
        {
            __state = false;
            if (!Gate.CanUse(State)) return;
            __state = true;
            if (depth++ == 0)
            {
                Prechecks.Clear();
                rounds++;
            }
        }

        [HarmonyFinalizer]
        private static void RandomFinalizer(bool __state)
        {
            if (!__state) return;
            if (depth > 0 && --depth == 0) Prechecks.Clear();
        }

        [HarmonyPrefix]
        private static bool CanPrefix(Pawn_InteractionsTracker __instance, Pawn __0, InteractionDef __1,
            ref bool __result, out bool __state)
        {
            __state = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State) || depth <= 0 || __instance == null || __0 == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Pawn initiator = fPawn == null ? null : fPawn.GetValue(__instance) as Pawn;
                if (initiator == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__1 == null)
                {
                    __state = true; // 原版空 def 预检；Postfix 决定是否记入
                    if (meter) ModuleProbe.Miss(Slot);
                    misses++;
                    return true;
                }

                Key key = new Key(__instance, __0);
                bool accepted;
                if (Prechecks.TryGetValue(key, out accepted) && accepted &&
                    initiator.MentalStateDef == null && __0.MentalStateDef == null)
                {
                    __result = true;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    if (State != null) State.Hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9641.CanPrefix/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void CanPostfix(Pawn_InteractionsTracker __instance, Pawn __0, InteractionDef __1,
            bool __result, bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State) || !__state || __1 != null || !__result || __exception != null || depth <= 0) return;
            if (!Gate.CanUse(State) || __instance == null || __0 == null) return;
            try
            {
                Pawn initiator = fPawn == null ? null : fPawn.GetValue(__instance) as Pawn;
                if (initiator != null && initiator.MentalStateDef == null && __0.MentalStateDef == null)
                    Prechecks[new Key(__instance, __0)] = true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9641.CanPostfix/" + Gate.Desc(e));
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9641要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9641只在1.7实测锚点下取证";
            if (mRandom == null || mCan == null) return "G9641目标解析失败";
            if (mRandom.DeclaringType != typeof(Pawn_InteractionsTracker) || mRandom.IsStatic ||
                mRandom.ReturnType != typeof(bool) || mRandom.GetParameters().Length != 0)
                return "G9641 TryInteractRandomly 签名漂移";
            if (S062IlScan.CodeSize(mRandom) != 524 || S062IlScan.CountInstructions(mRandom) != 170)
                return "G9641 TryInteractRandomly codeSize/指令数漂移，要求524/170";
            if (S062IlScan.CountCall(mRandom, "CanInteractNowWith", "Pawn_InteractionsTracker") != 2 ||
                S062IlScan.CountCall(mRandom, "TryRandomElementByWeight", "GenCollection") != 1)
                return "G9641 随机交互预检/权重锚漂移";
            if (mCan.DeclaringType != typeof(Pawn_InteractionsTracker) || mCan.IsStatic || mCan.ReturnType != typeof(bool))
                return "G9641 CanInteractNowWith 签名漂移";
            ParameterInfo[] ps = mCan.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Pawn) || ps[1].ParameterType != typeof(InteractionDef))
                return "G9641 CanInteractNowWith 参数漂移";
            if (S062IlScan.CodeSize(mCan) != 77 || S062IlScan.CountInstructions(mCan) != 35)
                return "G9641 CanInteractNowWith codeSize/指令数漂移，要求77/35";
            if (fPawn == null || fPawn.IsStatic || fPawn.FieldType != typeof(Pawn))
                return "G9641 tracker.pawn 字段形状漂移";
            if (S062IlScan.CountCall(mCan, "IsGoodPositionForInteraction", "SocialInteractionUtility") != 1 ||
                S062IlScan.CountCall(mCan, "CanInitiateInteraction", "SocialInteractionUtility") != 1 ||
                S062IlScan.CountCall(mCan, "CanReceiveInteraction", "SocialInteractionUtility") != 1)
                return "G9641 CanInteractNowWith 关键调用漂移";
            if (AccessTools.Method(typeof(Pawn_InteractionsTracker), "TryInteractRandomly_G9641_SYNTHETIC", Type.EmptyTypes) != null ||
                AccessTools.Method(typeof(Pawn_InteractionsTracker), "CanInteractNowWith_G9641_SYNTHETIC",
                    new Type[] { typeof(Pawn), typeof(InteractionDef) }) != null)
                return "G9641负对照失守";
            return null;
        }

        public static string Report()
        {
            return "G9641 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults + " rounds=" + rounds + " depth=" + depth + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Prechecks.Clear();
            depth = 0;
            calls = hits = misses = faults = rounds = 0;
        }

        public static string Diagnostics()
        {
            return "G9641 calls=" + calls + " hits=" + hits + " misses=" + misses +
                   " faults=" + faults + " rounds=" + rounds + " depth=" + depth;
        }
    }
}

// ── manifest 尾注（统一接线；不改现有源码/正式清单）────────────────────────
// Id: G9641
// ContractId: G9641.D7.5.random-interaction-precheck-reuse.v1
// Bind: RimLean.G9641.Bind(ModuleState)
// Targets: Pawn_InteractionsTracker::TryInteractRandomly() / CanInteractNowWith(Pawn,InteractionDef)
// Install: 显式逐靶；Random Prefix+Finalizer 开闭轮，Can Prefix+Postfix 记/放预检
// RuntimeGate: Gate.CanUse(State)；异常/Blocked/精神状态出现 => return true
// Validate: 524/170 + 77/35 + CanInteractNowWith×2 + TryRandomElementByWeight + 位置/发起/接收调用 + 负对照

// Clear: RimLean.G9641.Clear()
