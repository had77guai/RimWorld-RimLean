// CoexistPolicy.cs — 模块自决共存策略与确定性裁决（T12-A · W5）
// 设计依据：DESIGN_SMART_COEXIST §4（模块自决契约 / 规则序列）、§5.1（锚点类型）、
//           §8.2（中文 reason 模板与词汇净化）、§8.3（CoexistStats）、§12.1–12.3（接口冻结与规则码总表）。
// 边界：本文件只做策略画像读取、位清洗与规则序列裁决；不读 IL、不打补丁、不触碰存档；
//       抛异常按 fail-closed 由门卫层（Gate.AdjudicateForeignPatch）以 BLOCK_PROFILER_THROW 收口。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;

namespace RimLean
{
    // =====================================================================================
    // §4.2 共存策略位（13 位，逐位语义与启用前置见 DESIGN §4.2）
    // =====================================================================================
    [Flags]
    public enum CoexistFlags : uint
    {
        None = 0,
        AcceptPureObserverPostfix               = 1u << 0,  // 接受：纯读 postfix（无任何写、无 EH catch、Status=Complete）
        AcceptReadOnlyProbeAny                  = 1u << 1,  // 接受：任意通道的纯读探针（prefix 须 CanSkipOriginal=false；finalizer 须纯读）
        AcceptOwnStatePostfix                   = 1u << 2,  // 接受：WritesOwnModPrivateStateOnly 的 postfix
        AcceptOwnStateWithVanillaCapturePostfix = 1u << 3,  // 接受：自有状态写 + 捕获原版引用；要求我方不改任何可观测状态
        AcceptReadOnlyPassThroughPrefix         = 1u << 4,  // 接受：恒 return true 的只读 prefix
        AcceptOwnStatePassThroughPrefix         = 1u << 5,  // 接受：恒 return true + 仅写自家私有状态的 prefix
        AcceptPureObserverFinalizer             = 1u << 6,  // 接受：纯读 finalizer（不返回异常、不写参数）
        AcceptNonOverlappingTranspiler         = 1u << 7,  // 接受：第三方 Transpiler（条件放行：窗口 B 局部锚点唯一匹配成立才算数）
        IgnoreWatchOnlyPassive                  = 1u << 8,  // 非 Targets 的 watch 面补丁一律忽略
        AllowResultPassThrough                  = 1u << 9,  // 允许对方读 __result 并据此写自身状态（我方会改结果时）
        AllowOtherWritesResult                  = 1u << 10, // 允许对方写 __result（仅当我方不写结果）
        AllowOtherSkipOriginal                   = 1u << 11, // 允许对方 prefix 跳过原体（仅当我方不依赖原版副作用）
        AllowOtherMutation                      = 1u << 12, // 允许对方修改原版状态（仅 ReadOnlyProbeOrNotice 可用）
    }

    // =====================================================================================
    // §4.3 优化原型（9 值）
    // =====================================================================================
    public enum OptimizationArchetype : byte
    {
        Unclassified = 0,
        ExactValueReplacement = 1,
        GuardHoistSkipOriginal = 2,
        PureMemoCache = 3,
        StateDirtyTrackedCache = 4,
        LocalTranspilerAnchor = 5,
        CollectionOrAlgorithmSwap = 6,
        ParallelOrBatch = 7,
        ReadOnlyProbeOrNotice = 8,
    }

    // =====================================================================================
    // §4.3 原型保守上界特征位（9 位）
    // =====================================================================================
    [Flags]
    public enum ArchetypeTraits : ushort
    {
        None = 0,
        ModuleWritesResult            = 1 << 0,
        ModuleWritesRefOutArgs         = 1 << 1,
        ModuleWritesVanillaState       = 1 << 2,
        ModuleMaySkipOriginal          = 1 << 3,
        ModuleRewritesIl               = 1 << 4,
        ModuleReadOnly                 = 1 << 5,
        ModuleAnchoredWhole            = 1 << 6,
        ModuleAnchoredLocal            = 1 << 7,
        ModuleDependsOnSideEffects     = 1 << 8,
    }

    // =====================================================================================
    // §4.4 裁决返回类型
    // =====================================================================================
    // 注：枚举名以 DESIGN §4.4 原文为准（DeferToDefault/Allow/Yield/Block）；
    //     任务书初稿所列 NotApplicable/Coexistable/Yieldable/Incompatible 为别称，未采用。
    public enum CoexistDecisionKind : byte
    {
        DeferToDefault = 0,
        Allow = 1,
        Yield = 2,
        Block = 3,
    }

    public struct CoexistDecision
    {
        public CoexistDecisionKind Kind;
        public string ReasonCode;          // 规则码（§12.2）
        public string ChineseDetail;       // Block 时的玩家可见中文行为原因（可空 ⇒ 引擎按画像自动生成）
        public bool RequiresLocalAnchorVerification; // Allow 时可选：条件放行（仅 AcceptNonOverlappingTranspiler 路径由引擎置位）

        public static CoexistDecision DeferToDefault
        {
            get { return new CoexistDecision { Kind = CoexistDecisionKind.DeferToDefault, ReasonCode = null, ChineseDetail = null, RequiresLocalAnchorVerification = false }; }
        }

        public static CoexistDecision Allow(string reasonCode)
        {
            return new CoexistDecision { Kind = CoexistDecisionKind.Allow, ReasonCode = reasonCode, ChineseDetail = null, RequiresLocalAnchorVerification = false };
        }

        public static CoexistDecision AllowConditional(string reasonCode)
        {
            return new CoexistDecision { Kind = CoexistDecisionKind.Allow, ReasonCode = reasonCode, ChineseDetail = null, RequiresLocalAnchorVerification = true };
        }

        public static CoexistDecision Yield(string reasonCode)
        {
            return new CoexistDecision { Kind = CoexistDecisionKind.Yield, ReasonCode = reasonCode, ChineseDetail = null, RequiresLocalAnchorVerification = false };
        }

        public static CoexistDecision Block(string reasonCode, string chineseDetail)
        {
            return new CoexistDecision { Kind = CoexistDecisionKind.Block, ReasonCode = reasonCode, ChineseDetail = chineseDetail, RequiresLocalAnchorVerification = false };
        }
    }

    // =====================================================================================
    // §5.1 局部指令锚点类型（SafeIlReader.MatchLocalAnchor 消费；定义权归 W5）
    // =====================================================================================
    public enum AnchorMatchMode : byte
    {
        Unique = 0,
        AtLeastOne = 1,
        WholeMethod = 2,
    }

    [Flags]
    public enum AnchorGuard : byte
    {
        None = 0,
        NoExternalBranchIntoWindow = 1 << 0,  // 窗口外→窗口内的分支只允许落在窗口首指令
        NoBranchOutOfWindow        = 1 << 1,  // 窗口内分支必须落在窗口内（或声明的出口常量）
        NoEhBoundaryCuttingWindow  = 1 << 2,  // 任何 EH 的 Try/Handler 边界不得切穿窗口
        RequireStackBalance        = 1 << 3,  // 窗口入口与出口的操作数栈深度差 == 声明值
        RequireNoHandlerTarget     = 1 << 4,  // 窗口首指令不得为 handler 入口
    }

    public sealed class LocalAnchor
    {
        public string AnchorId;              // "R09.SkillRecord.Interval#A1"
        public string ModuleId;
        public string MethodKey;             // 模块版本ID:token|方法全名（防跨代错配）
        public int WindowOffsetHint;         // 历史偏移（仅诊断，不参与匹配）
        public byte[] NormalizedPattern;     // §5.1.1 归一化编码
        public int PatternInstrCount;
        public AnchorMatchMode Mode = AnchorMatchMode.Unique;
        public AnchorGuard Guards = AnchorGuard.NoExternalBranchIntoWindow
            | AnchorGuard.NoBranchOutOfWindow
            | AnchorGuard.NoEhBoundaryCuttingWindow
            | AnchorGuard.RequireStackBalance
            | AnchorGuard.RequireNoHandlerTarget;
        public sbyte RequiredStackDelta = 0; // RequireStackBalance 时的声明栈差
        public int MinMatch = 1;
    }

    public struct AnchorMatchResult
    {
        public bool Matched;
        public int MatchCount;
        public int FirstOffset;
        public int LastOffset;
        public string FailReason;            // "" | NO_MATCH | MULTI_MATCH | BRANCH_INTO_WINDOW | BRANCH_OUT_OF_WINDOW | EH_CUTS_WINDOW | HANDLER_ENTRY | STACK_DELTA | IL_UNREADABLE
    }

    // =====================================================================================
    // §4.1 模块策略画像（GetProfile 产物）
    // =====================================================================================
    public sealed class CoexistProfile
    {
        public string ModuleId;
        public OptimizationArchetype Archetype;
        public CoexistFlags Flags;
        public bool HasCustomHook;
        public bool LocalAnchorEligible;
        internal MethodInfo HookMethod; // 反射命中的 AssessForeignPatch（内部使用，不进玩家文案）
    }

    /// <summary>集中注册表条目（T12-B 批量填表；T12-A 为空表 + 登记结构）。</summary>
    public sealed class ArchetypeEntry
    {
        public OptimizationArchetype Archetype;
        public CoexistFlags Flags;

        public ArchetypeEntry() { }

        public ArchetypeEntry(OptimizationArchetype archetype, CoexistFlags flags)
        {
            Archetype = archetype;
            Flags = flags;
        }
    }

    public sealed class CoexistVerdict
    {
        public CoexistDecisionKind Kind;
        public string ReasonCode;          // 允许：ALLOW_*；拦截：BLOCK_*；让渡：YIELD_*
        public string GateTrail;           // 有序规则轨迹，例：B1✓ B2✓ D1✓ E.P4✓ → ALLOW_OWNSTATE_POSTFIX
        public string ChineseDetail;       // 玩家可见（仅 Block/Yield 有值）
        public bool Conditional;           // true ⇒ 窗口 B 需 VerifyLocalAnchor 通过
        public ForeignPatchProfile Profile;
        public OptimizationArchetype Archetype;
        public string PolicyVersion;       // "coexist-v1"（进日志/诊断）
    }

    // =====================================================================================
    // §12.2 规则码总表（常量单一事实源；模板项在运行期回填 <code>）
    // =====================================================================================
    public static class CoexistCodes
    {
        // ALLOW_* 11 个（含模板项 1）
        public const string ALLOW_SUITE_HANDSHAKE = "ALLOW_SUITE_HANDSHAKE";
        public const string ALLOW_OBSERVER_POSTFIX = "ALLOW_OBSERVER_POSTFIX";
        public const string ALLOW_OBSERVER_FINALIZER = "ALLOW_OBSERVER_FINALIZER";
        public const string ALLOW_READONLY_PREFIX_PASSTHROUGH = "ALLOW_READONLY_PREFIX_PASSTHROUGH";
        public const string ALLOW_OWNSTATE_POSTFIX = "ALLOW_OWNSTATE_POSTFIX";
        public const string ALLOW_OWNSTATE_PREFIX_PASSTHROUGH = "ALLOW_OWNSTATE_PREFIX_PASSTHROUGH";
        public const string ALLOW_OWNSTATE_CAPTURE_POSTFIX = "ALLOW_OWNSTATE_CAPTURE_POSTFIX";
        public const string ALLOW_RESULT_WRITER = "ALLOW_RESULT_WRITER";
        public const string ALLOW_TRANSPILER_VERIFY_LOCAL_ANCHOR = "ALLOW_TRANSPILER_VERIFY_LOCAL_ANCHOR";
        public const string ALLOW_WATCH_ONLY_IGNORED = "ALLOW_WATCH_ONLY_IGNORED";
        public const string ALLOW_CUSTOM_TEMPLATE = "ALLOW_CUSTOM:{0}";

        // BLOCK_* 28 个（含模板项 2）
        public const string BLOCK_DISABLED = "BLOCK_DISABLED";
        public const string BLOCK_UNCLASSIFIED = "BLOCK_UNCLASSIFIED";
        public const string BLOCK_DYNAMIC_ASSEMBLY = "BLOCK_DYNAMIC_ASSEMBLY";
        public const string BLOCK_OPAQUE_ANALYSIS = "BLOCK_OPAQUE_ANALYSIS";
        public const string BLOCK_OPAQUE_CALL = "BLOCK_OPAQUE_CALL";
        public const string BLOCK_REFLECTION_HARMONY = "BLOCK_REFLECTION_HARMONY";
        public const string BLOCK_SAVE_IDENTITY = "BLOCK_SAVE_IDENTITY";
        public const string BLOCK_WRITES_REF_OUT_ARGS = "BLOCK_WRITES_REF_OUT_ARGS";
        public const string BLOCK_WRITES_TARGET_FIELDS = "BLOCK_WRITES_TARGET_FIELDS";
        public const string BLOCK_WRITES_VANILLA_FIELDS = "BLOCK_WRITES_VANILLA_FIELDS";
        public const string BLOCK_CALLS_VANILLA_MUTATOR = "BLOCK_CALLS_VANILLA_MUTATOR";
        public const string BLOCK_COLLECTION_MUTATION = "BLOCK_COLLECTION_MUTATION";
        public const string BLOCK_CALLS_RNG = "BLOCK_CALLS_RNG";
        public const string BLOCK_EH_CATCH = "BLOCK_EH_CATCH";
        public const string BLOCK_DOUBLE_WRITE_RESULT = "BLOCK_DOUBLE_WRITE_RESULT";
        public const string BLOCK_WRITES_RESULT = "BLOCK_WRITES_RESULT";
        public const string BLOCK_SKIP_ORIGINAL = "BLOCK_SKIP_ORIGINAL";
        public const string BLOCK_RESULT_PASS_THROUGH = "BLOCK_RESULT_PASS_THROUGH";
        public const string BLOCK_CAPTURE_VANILLA_REF = "BLOCK_CAPTURE_VANILLA_REF";
        public const string BLOCK_PREFIX_NOT_ACCEPTED = "BLOCK_PREFIX_NOT_ACCEPTED";
        public const string BLOCK_POSTFIX_NOT_ACCEPTED = "BLOCK_POSTFIX_NOT_ACCEPTED";
        public const string BLOCK_FINALIZER_NOT_ACCEPTED = "BLOCK_FINALIZER_NOT_ACCEPTED";
        public const string BLOCK_TRANSPILER_ANCHOR = "BLOCK_TRANSPILER_ANCHOR";
        public const string BLOCK_CUSTOM_THROW = "BLOCK_CUSTOM_THROW";
        public const string BLOCK_CUSTOM_REDLINE = "BLOCK_CUSTOM_REDLINE";
        public const string BLOCK_PROFILER_THROW = "BLOCK_PROFILER_THROW";
        public const string BLOCK_POLICY_BUDGET = "BLOCK_POLICY_BUDGET";
        public const string BLOCK_CUSTOM_TEMPLATE = "BLOCK_CUSTOM:{0}";

        // YIELD_* 1 个（模板项）
        public const string YIELD_CUSTOM_TEMPLATE = "YIELD_CUSTOM:{0}";

        // 窗口 B 专用（非 ④ 级，均落 BlockCode=COEXIST_BLOCK）
        public const string LOCAL_ANCHOR_BROKEN = "LOCAL_ANCHOR_BROKEN";
        public const string SNAPSHOT_MISSING = "SNAPSHOT_MISSING";
        public const string FOREIGN_TRANSPILER_PRESENT = "FOREIGN_TRANSPILER_PRESENT";
    }

    // =====================================================================================
    // §8.3 计数（全部 Interlocked；int 计数 + long 耗时分桶；W2/W7 直接 ref 增量）
    // =====================================================================================
    internal static class CoexistStats
    {
        public static int ProfileRequests;
        public static int ProfileCacheHits;
        public static int ProfileCacheMisses;
        public static int ProfileTruncated;
        public static int ProfileOpaque;
        public static int CoexistAllow;
        public static int CoexistYield;
        public static int CoexistBlock;
        public static int PolicySanitized;
        public static int ProfileCacheFlush;
        public static int PristineFromDisk;
        public static int PristineFallbackInProc;
        public static int PristineMismatch;
        public static int LocalAnchorVerified;
        public static int LocalAnchorFailed;
        public static int OwnGeneratedUnverified;
        public static int CustomHookThrows;

        public static long ProfileMs;
        public static long PristineMs;
        public static long BaselineMs;
        public static long AdjudicateMs;

        public static void Increment(ref int field)
        {
            Interlocked.Increment(ref field);
        }

        public static void AddProfileMs(long ms) { Interlocked.Add(ref ProfileMs, ms); }
        public static void AddPristineMs(long ms) { Interlocked.Add(ref PristineMs, ms); }
        public static void AddBaselineMs(long ms) { Interlocked.Add(ref BaselineMs, ms); }
        public static void AddAdjudicateMs(long ms) { Interlocked.Add(ref AdjudicateMs, ms); }

        public static void ResetAll()
        {
            ProfileRequests = 0;
            ProfileCacheHits = 0;
            ProfileCacheMisses = 0;
            ProfileTruncated = 0;
            ProfileOpaque = 0;
            CoexistAllow = 0;
            CoexistYield = 0;
            CoexistBlock = 0;
            PolicySanitized = 0;
            ProfileCacheFlush = 0;
            PristineFromDisk = 0;
            PristineFallbackInProc = 0;
            PristineMismatch = 0;
            LocalAnchorVerified = 0;
            LocalAnchorFailed = 0;
            OwnGeneratedUnverified = 0;
            CustomHookThrows = 0;
            ProfileMs = 0;
            PristineMs = 0;
            BaselineMs = 0;
            AdjudicateMs = 0;
        }
    }

    // =====================================================================================
    // CoexistPolicy 主策略类
    // =====================================================================================
    public static class CoexistPolicy
    {
        public const string PolicyVersion = "coexist-v1";

        /// <summary>集中注册表（T12-B 生成；T12-A 初始为空表）。键 = ModuleState.Id（Ordinal）。</summary>
        public static readonly Dictionary<string, ArchetypeEntry> Registry =
            new Dictionary<string, ArchetypeEntry>(StringComparer.Ordinal);

        private static readonly object ProfileCacheSync = new object();
        private static readonly Dictionary<string, CoexistProfile> ProfileCache =
            new Dictionary<string, CoexistProfile>(StringComparer.Ordinal);

        // -----------------------------------------------------------------------------
        // §4.1 画像读取（按 s.Id 缓存，进程内一次）
        // -----------------------------------------------------------------------------
        public static CoexistProfile GetProfile(ModuleState s)
        {
            Interlocked.Increment(ref CoexistStats.ProfileRequests);
            string key = s != null ? (s.Id ?? string.Empty) : string.Empty;
            lock (ProfileCacheSync)
            {
                CoexistProfile cached;
                if (ProfileCache.TryGetValue(key, out cached))
                {
                    Interlocked.Increment(ref CoexistStats.ProfileCacheHits);
                    return cached;
                }
                Interlocked.Increment(ref CoexistStats.ProfileCacheMisses);
                CoexistProfile prof = BuildProfile(s);
                ProfileCache[key] = prof;
                return prof;
            }
        }

        private static CoexistProfile BuildProfile(ModuleState s)
        {
            Type cls = s != null ? s.PatchClass : null;
            OptimizationArchetype archetype = OptimizationArchetype.Unclassified;
            ArchetypeEntry registryEntry = null;

            FieldInfo archField = cls != null
                ? cls.GetField("CoexistArchetype", BindingFlags.Public | BindingFlags.Static)
                : null;
            if (archField != null && archField.FieldType == typeof(OptimizationArchetype))
            {
                try { archetype = (OptimizationArchetype)archField.GetValue(null); }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "coexist.profile.archetype"); archetype = OptimizationArchetype.Unclassified; }
            }
            else if (s != null && s.Id != null && Registry.TryGetValue(s.Id, out registryEntry))
            {
                archetype = registryEntry.Archetype;
            }

            CoexistFlags flags;
            FieldInfo acceptField = cls != null
                ? cls.GetField("CoexistAccept", BindingFlags.Public | BindingFlags.Static)
                : null;
            if (acceptField != null && acceptField.FieldType == typeof(CoexistFlags))
            {
                CoexistFlags declared;
                try { declared = (CoexistFlags)acceptField.GetValue(null); }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "coexist.profile.accept"); declared = CoexistFlags.None; }
                flags = SanitizeFlags(archetype, declared);
            }
            else if (registryEntry != null)
            {
                flags = SanitizeFlags(archetype, registryEntry.Flags);
            }
            else
            {
                flags = DefaultFlagsFor(archetype);
            }

            MethodInfo hook = cls != null
                ? cls.GetMethod("AssessForeignPatch", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(MethodBase), typeof(ForeignPatchProfile), typeof(bool) }, null)
                : null;
            bool hasCustomHook = hook != null && hook.ReturnType == typeof(CoexistDecision);

            ArchetypeTraits traits = Traits(archetype);
            bool localAnchorEligible = (traits & ArchetypeTraits.ModuleAnchoredLocal) != 0
                && (traits & ArchetypeTraits.ModuleAnchoredWhole) == 0;

            return new CoexistProfile
            {
                ModuleId = s != null ? (s.Id ?? string.Empty) : string.Empty,
                Archetype = archetype,
                Flags = flags,
                HasCustomHook = hasCustomHook,
                LocalAnchorEligible = localAnchorEligible,
                HookMethod = hook,
            };
        }

        // -----------------------------------------------------------------------------
        // §4.3 默认策略位 / 特征位表
        // -----------------------------------------------------------------------------
        public static CoexistFlags DefaultFlagsFor(OptimizationArchetype a)
        {
            switch (a)
            {
                case OptimizationArchetype.ExactValueReplacement:
                case OptimizationArchetype.GuardHoistSkipOriginal:
                case OptimizationArchetype.PureMemoCache:
                case OptimizationArchetype.StateDirtyTrackedCache:
                    return CoexistFlags.AcceptPureObserverPostfix
                        | CoexistFlags.AcceptReadOnlyProbeAny
                        | CoexistFlags.AcceptOwnStatePostfix
                        | CoexistFlags.AcceptPureObserverFinalizer
                        | CoexistFlags.AcceptReadOnlyPassThroughPrefix
                        | CoexistFlags.AcceptOwnStatePassThroughPrefix
                        | CoexistFlags.IgnoreWatchOnlyPassive
                        | CoexistFlags.AllowResultPassThrough;

                case OptimizationArchetype.LocalTranspilerAnchor:
                    return CoexistFlags.AcceptPureObserverPostfix
                        | CoexistFlags.AcceptReadOnlyProbeAny
                        | CoexistFlags.AcceptOwnStatePostfix
                        | CoexistFlags.AcceptPureObserverFinalizer
                        | CoexistFlags.AcceptReadOnlyPassThroughPrefix
                        | CoexistFlags.AcceptOwnStatePassThroughPrefix
                        | CoexistFlags.AcceptNonOverlappingTranspiler
                        | CoexistFlags.IgnoreWatchOnlyPassive
                        | CoexistFlags.AllowResultPassThrough;

                case OptimizationArchetype.CollectionOrAlgorithmSwap:
                case OptimizationArchetype.ParallelOrBatch:
                    return CoexistFlags.AcceptPureObserverPostfix
                        | CoexistFlags.AcceptReadOnlyProbeAny
                        | CoexistFlags.AcceptPureObserverFinalizer
                        | CoexistFlags.IgnoreWatchOnlyPassive;

                case OptimizationArchetype.ReadOnlyProbeOrNotice:
                    return CoexistFlags.AcceptPureObserverPostfix
                        | CoexistFlags.AcceptReadOnlyProbeAny
                        | CoexistFlags.AcceptOwnStatePostfix
                        | CoexistFlags.AcceptOwnStateWithVanillaCapturePostfix
                        | CoexistFlags.AcceptPureObserverFinalizer
                        | CoexistFlags.AcceptReadOnlyPassThroughPrefix
                        | CoexistFlags.AcceptOwnStatePassThroughPrefix
                        | CoexistFlags.IgnoreWatchOnlyPassive
                        | CoexistFlags.AllowResultPassThrough;

                default:
                    return CoexistFlags.None;
            }
        }

        public static ArchetypeTraits Traits(OptimizationArchetype a)
        {
            switch (a)
            {
                case OptimizationArchetype.ExactValueReplacement:
                    return ArchetypeTraits.ModuleWritesResult
                        | ArchetypeTraits.ModuleRewritesIl
                        | ArchetypeTraits.ModuleAnchoredWhole
                        | ArchetypeTraits.ModuleAnchoredLocal
                        | ArchetypeTraits.ModuleDependsOnSideEffects;

                case OptimizationArchetype.GuardHoistSkipOriginal:
                    return ArchetypeTraits.ModuleWritesVanillaState
                        | ArchetypeTraits.ModuleMaySkipOriginal
                        | ArchetypeTraits.ModuleRewritesIl
                        | ArchetypeTraits.ModuleAnchoredWhole
                        | ArchetypeTraits.ModuleAnchoredLocal
                        | ArchetypeTraits.ModuleDependsOnSideEffects;

                case OptimizationArchetype.PureMemoCache:
                    return ArchetypeTraits.ModuleWritesResult
                        | ArchetypeTraits.ModuleAnchoredWhole
                        | ArchetypeTraits.ModuleDependsOnSideEffects;

                case OptimizationArchetype.StateDirtyTrackedCache:
                    return ArchetypeTraits.ModuleWritesResult
                        | ArchetypeTraits.ModuleRewritesIl
                        | ArchetypeTraits.ModuleAnchoredWhole
                        | ArchetypeTraits.ModuleDependsOnSideEffects;

                case OptimizationArchetype.LocalTranspilerAnchor:
                    return ArchetypeTraits.ModuleRewritesIl
                        | ArchetypeTraits.ModuleAnchoredLocal
                        | ArchetypeTraits.ModuleDependsOnSideEffects;

                case OptimizationArchetype.CollectionOrAlgorithmSwap:
                case OptimizationArchetype.ParallelOrBatch:
                    return ArchetypeTraits.ModuleWritesResult
                        | ArchetypeTraits.ModuleWritesVanillaState
                        | ArchetypeTraits.ModuleRewritesIl
                        | ArchetypeTraits.ModuleAnchoredWhole
                        | ArchetypeTraits.ModuleDependsOnSideEffects;

                case OptimizationArchetype.ReadOnlyProbeOrNotice:
                    return ArchetypeTraits.ModuleReadOnly
                        | ArchetypeTraits.ModuleAnchoredWhole;

                default:
                    return ArchetypeTraits.ModuleWritesResult
                        | ArchetypeTraits.ModuleWritesRefOutArgs
                        | ArchetypeTraits.ModuleWritesVanillaState
                        | ArchetypeTraits.ModuleMaySkipOriginal
                        | ArchetypeTraits.ModuleRewritesIl
                        | ArchetypeTraits.ModuleReadOnly
                        | ArchetypeTraits.ModuleAnchoredWhole
                        | ArchetypeTraits.ModuleAnchoredLocal
                        | ArchetypeTraits.ModuleDependsOnSideEffects;
            }
        }

        // -----------------------------------------------------------------------------
        // §4.2 位清洗（冻结时生效，永不因外部输入放宽；剥除记 PolicySanitized）
        // -----------------------------------------------------------------------------
        public static CoexistFlags SanitizeFlags(OptimizationArchetype archetype, CoexistFlags declared)
        {
            ArchetypeTraits traits = Traits(archetype);
            CoexistFlags result = declared;

            if ((result & CoexistFlags.AcceptOwnStateWithVanillaCapturePostfix) != 0)
            {
                if ((traits & ArchetypeTraits.ModuleWritesResult) != 0
                    || (traits & ArchetypeTraits.ModuleWritesVanillaState) != 0)
                {
                    result &= ~CoexistFlags.AcceptOwnStateWithVanillaCapturePostfix;
                    Sanitized();
                }
            }

            if ((result & CoexistFlags.AcceptNonOverlappingTranspiler) != 0)
            {
                bool eligible = (traits & ArchetypeTraits.ModuleAnchoredLocal) != 0
                    && (traits & ArchetypeTraits.ModuleAnchoredWhole) == 0;
                if (!eligible)
                {
                    result &= ~CoexistFlags.AcceptNonOverlappingTranspiler;
                    Sanitized();
                }
            }

            if ((result & CoexistFlags.AllowOtherWritesResult) != 0)
            {
                if ((traits & ArchetypeTraits.ModuleWritesResult) != 0
                    || (traits & ArchetypeTraits.ModuleDependsOnSideEffects) != 0)
                {
                    result &= ~CoexistFlags.AllowOtherWritesResult;
                    Sanitized();
                }
            }

            if ((result & CoexistFlags.AllowOtherSkipOriginal) != 0)
            {
                if ((traits & ArchetypeTraits.ModuleDependsOnSideEffects) != 0)
                {
                    result &= ~CoexistFlags.AllowOtherSkipOriginal;
                    Sanitized();
                }
            }

            if ((result & CoexistFlags.AllowOtherMutation) != 0)
            {
                if (archetype != OptimizationArchetype.ReadOnlyProbeOrNotice)
                {
                    result &= ~CoexistFlags.AllowOtherMutation;
                    Sanitized();
                }
            }

            return result;
        }

        private static void Sanitized()
        {
            Interlocked.Increment(ref CoexistStats.PolicySanitized);
        }

        // -----------------------------------------------------------------------------
        // §4.5 确定性规则序列裁决
        // -----------------------------------------------------------------------------
        public static CoexistVerdict Adjudicate(ModuleState s, MethodBase target, Patch patch, PatchChannel ch, ForeignPatchProfile p, bool isWatchOnly)
        {
            CoexistProfile prof = GetProfile(s);
            CoexistFlags flags = prof.Flags;
            ArchetypeTraits traits = Traits(prof.Archetype);
            StringBuilder trail = new StringBuilder();

            // 0. 开关 / 通道 / 未声明策略
            if (!Gate.CoexistAdjudication)
            {
                return Finish(BlockVerdict(CoexistCodes.BLOCK_DISABLED, "共存裁决开关已关闭", prof, p, trail.ToString(), false));
            }

            // ② 级私有握手套件（非画像；优先于 ④ 级模板规则）
            if (Gate.IsHandshakeSuitePatch(patch))
            {
                trail.Append("②✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_SUITE_HANDSHAKE, prof, p, trail.ToString(), false));
            }

            if (ch == PatchChannel.Unknown)
            {
                trail.Append("0✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_OPAQUE_ANALYSIS, "补丁通道未知", prof, p, trail.ToString(), false));
            }
            if (prof.Archetype == OptimizationArchetype.Unclassified && !prof.HasCustomHook)
            {
                trail.Append("0✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_UNCLASSIFIED, null, prof, p, trail.ToString(), false));
            }

            // A1. 观测面（P102-B-CP-01：早期放行前须证明纯观测；不满足则落入 B/D 门继续判定）
            if (isWatchOnly && HasFlag(flags, CoexistFlags.IgnoreWatchOnlyPassive))
            {
                if (IsProvenPureObserver(p, ch))
                {
                    trail.Append("A1✓");
                    return Finish(AllowVerdict(CoexistCodes.ALLOW_WATCH_ONLY_IGNORED, prof, p, trail.ToString(), false));
                }
                trail.Append("A1✗");
            }

            // B1. 动态 / 自有发码程序集
            if (p.IsDynamic || p.IsOwnGeneratedAssembly)
            {
                if (p.IsOwnGeneratedAssembly && !p.IsDynamic) Interlocked.Increment(ref CoexistStats.OwnGeneratedUnverified);
                trail.Append("B1✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_DYNAMIC_ASSEMBLY, null, prof, p, trail.ToString(), false));
            }

            // B2. 分析未完成
            if (p.Status != AnalysisStatus.Complete)
            {
                if (p.Status == AnalysisStatus.Truncated) Interlocked.Increment(ref CoexistStats.ProfileTruncated);
                else Interlocked.Increment(ref CoexistStats.ProfileOpaque);
                trail.Append("B2✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_OPAQUE_ANALYSIS, null, prof, p, trail.ToString(), false));
            }

            // B3. 不透明调用 / 预算超限 / 未解析 token
            if (p.HasOpaqueCall || p.CalleeBudgetExceeded || p.HasUnresolvedTokens)
            {
                trail.Append("B3✓");
                string code = p.CallsHarmonyOrReflection
                    ? CoexistCodes.BLOCK_REFLECTION_HARMONY
                    : CoexistCodes.BLOCK_OPAQUE_CALL;
                return Finish(BlockVerdict(code, null, prof, p, trail.ToString(), false));
            }

            // B4. 补丁方法自身被补丁
            if (p.IsItselfPatched)
            {
                trail.Append("B4✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_OPAQUE_ANALYSIS, null, prof, p, trail.ToString(), false));
            }

            // C1. 自定义钩子（优先于模板规则，但不越过 D 组红线）
            if (prof.HasCustomHook)
            {
                CoexistDecision decision = InvokeCustomHook(prof, target, p, isWatchOnly, out string hookError);
                if (hookError != null)
                {
                    trail.Append("C1✓");
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_CUSTOM_THROW, hookError, prof, p, trail.ToString(), false));
                }
                trail.Append("C1✓");
                if (decision.Kind == CoexistDecisionKind.Block)
                {
                    string code = string.IsNullOrEmpty(decision.ReasonCode) ? CoexistCodes.BLOCK_CUSTOM_REDLINE : decision.ReasonCode;
                    return Finish(BlockVerdict(code, decision.ChineseDetail, prof, p, trail.ToString(), false));
                }
                if (decision.Kind == CoexistDecisionKind.Yield)
                {
                    string code = string.IsNullOrEmpty(decision.ReasonCode)
                        ? string.Format(CoexistCodes.YIELD_CUSTOM_TEMPLATE, "custom")
                        : decision.ReasonCode;
                    return Finish(YieldVerdict(code, decision.ChineseDetail, prof, p, trail.ToString()));
                }
                if (decision.Kind == CoexistDecisionKind.Allow)
                {
                    if (RedlineViolated(flags, traits, prof.Archetype, p, ch))
                    {
                        return Finish(BlockVerdict(CoexistCodes.BLOCK_CUSTOM_REDLINE, null, prof, p, trail.ToString(), false));
                    }
                    bool conditional = decision.RequiresLocalAnchorVerification
                        && (traits & ArchetypeTraits.ModuleAnchoredLocal) != 0;
                    string code = string.IsNullOrEmpty(decision.ReasonCode)
                        ? string.Format(CoexistCodes.ALLOW_CUSTOM_TEMPLATE, "custom")
                        : decision.ReasonCode;
                    return Finish(AllowVerdict(code, prof, p, trail.ToString(), conditional));
                }
                // DeferToDefault：落到 D/E 模板规则
            }

            // D-1. 反射 / Harmony 接口（全通道独立拦截）
            if (p.CallsHarmonyOrReflection)
            {
                trail.Append("D-1✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_REFLECTION_HARMONY, null, prof, p, trail.ToString(), false));
            }

            // D0. 写目标接收者来源不可定
            if (p.HasUnattributedWrite)
            {
                trail.Append("D0✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_OPAQUE_ANALYSIS, null, prof, p, trail.ToString(), false));
            }

            // D1. 写 ref/out 形参
            if (p.WritesRefOrOutArgs)
            {
                trail.Append("D1✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_WRITES_REF_OUT_ARGS, null, prof, p, trail.ToString(), false));
            }

            // D2a. 存档身份字段（独立红线，先于 D2）
            if (p.WritesSaveIdentity)
            {
                trail.Append("D2a✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_SAVE_IDENTITY, null, prof, p, trail.ToString(), false));
            }

            // D2. 原版状态写
            if (p.WritesVanillaExternalFields || p.WritesTargetFields || p.CallsVanillaMutators)
            {
                if (!HasFlag(flags, CoexistFlags.AllowOtherMutation)
                    || prof.Archetype != OptimizationArchetype.ReadOnlyProbeOrNotice)
                {
                    string code = p.WritesTargetFields
                        ? CoexistCodes.BLOCK_WRITES_TARGET_FIELDS
                        : (p.WritesVanillaExternalFields
                            ? CoexistCodes.BLOCK_WRITES_VANILLA_FIELDS
                            : CoexistCodes.BLOCK_CALLS_VANILLA_MUTATOR);
                    trail.Append("D2✓");
                    return Finish(BlockVerdict(code, null, prof, p, trail.ToString(), false));
                }
            }

            // D3. 集合 / 数组写
            if (p.TouchesCollectionMutation)
            {
                trail.Append("D3✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_COLLECTION_MUTATION, null, prof, p, trail.ToString(), false));
            }

            // D3b. 消耗随机数流
            if (p.CallsRng)
            {
                trail.Append("D3b✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_CALLS_RNG, null, prof, p, trail.ToString(), false));
            }

            // D4. 异常捕获分支
            if (p.HasCatchOrFilterOrFaultEh)
            {
                bool allowEh = ch == PatchChannel.Postfix
                    && p.WritesOwnModPrivateStateOnly
                    && !p.CanSkipOriginal
                    && !p.WritesResult;
                if (!allowEh)
                {
                    trail.Append("D4✓");
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_EH_CATCH, null, prof, p, trail.ToString(), false));
                }
            }

            // D5. 读 __result 且我方写结果且未放行透传
            if (p.ReadsResult
                && (traits & ArchetypeTraits.ModuleWritesResult) != 0
                && !HasFlag(flags, CoexistFlags.AllowResultPassThrough))
            {
                trail.Append("D5✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_RESULT_PASS_THROUGH, null, prof, p, trail.ToString(), false));
            }

            // D6. 可跳过原体且未放行
            if (p.CanSkipOriginal && !HasFlag(flags, CoexistFlags.AllowOtherSkipOriginal))
            {
                trail.Append("D6✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_SKIP_ORIGINAL, null, prof, p, trail.ToString(), false));
            }

            // E. 分通道
            switch (ch)
            {
                case PatchChannel.Prefix:
                    return AdjudicatePrefix(p, prof, flags, traits, trail);
                case PatchChannel.Postfix:
                    return AdjudicatePostfix(p, prof, flags, traits, trail);
                case PatchChannel.Finalizer:
                    return AdjudicateFinalizer(p, prof, flags, trail);
                case PatchChannel.Transpiler:
                    return AdjudicateTranspiler(p, prof, flags, trail);
                default:
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_OPAQUE_ANALYSIS, "补丁通道未知", prof, p, trail.ToString(), false));
            }
        }

        private static CoexistVerdict AdjudicatePrefix(ForeignPatchProfile p, CoexistProfile prof, CoexistFlags flags,
            ArchetypeTraits traits, StringBuilder trail)
        {
            // P1. 写 __result
            if (p.WritesResult)
            {
                if ((traits & ArchetypeTraits.ModuleWritesResult) != 0)
                {
                    trail.Append("P1✓");
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_DOUBLE_WRITE_RESULT, null, prof, p, trail.ToString(), false));
                }
                if (!HasFlag(flags, CoexistFlags.AllowOtherWritesResult))
                {
                    trail.Append("P1✓");
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_WRITES_RESULT, null, prof, p, trail.ToString(), false));
                }
                trail.Append("P1✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_RESULT_WRITER, prof, p, trail.ToString(), false));
            }

            // P2. 仅写自家私有状态
            if (p.WritesOwnModPrivateStateOnly)
            {
                if (HasFlag(flags, CoexistFlags.AcceptOwnStatePassThroughPrefix))
                {
                    trail.Append("P2✓");
                    return Finish(AllowVerdict(CoexistCodes.ALLOW_OWNSTATE_PREFIX_PASSTHROUGH, prof, p, trail.ToString(), false));
                }
                trail.Append("P2✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_PREFIX_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
            }

            // P3. 捕获原版引用
            if (p.CapturesVanillaReference)
            {
                trail.Append("P3✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_CAPTURE_VANILLA_REF, null, prof, p, trail.ToString(), false));
            }

            // P4. 其它写
            if (HasAnyWrite(p) || p.HasUnattributedWrite)
            {
                trail.Append("P4✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_PREFIX_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
            }

            // P5. 纯读且 CanSkipOriginal=false（D6 已过）
            if (HasFlag(flags, CoexistFlags.AcceptReadOnlyPassThroughPrefix)
                || HasFlag(flags, CoexistFlags.AcceptReadOnlyProbeAny))
            {
                trail.Append("P5✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_READONLY_PREFIX_PASSTHROUGH, prof, p, trail.ToString(), false));
            }
            trail.Append("P5✓");
            return Finish(BlockVerdict(CoexistCodes.BLOCK_PREFIX_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
        }

        private static CoexistVerdict AdjudicatePostfix(ForeignPatchProfile p, CoexistProfile prof, CoexistFlags flags,
            ArchetypeTraits traits, StringBuilder trail)
        {
            // Q1. 写 __result
            if (p.WritesResult)
            {
                if ((traits & ArchetypeTraits.ModuleWritesResult) != 0)
                {
                    trail.Append("Q1✓");
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_DOUBLE_WRITE_RESULT, null, prof, p, trail.ToString(), false));
                }
                if (!HasFlag(flags, CoexistFlags.AllowOtherWritesResult))
                {
                    trail.Append("Q1✓");
                    return Finish(BlockVerdict(CoexistCodes.BLOCK_WRITES_RESULT, null, prof, p, trail.ToString(), false));
                }
                trail.Append("Q1✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_RESULT_WRITER, prof, p, trail.ToString(), false));
            }

            // Q2. 仅写自家私有状态
            if (p.WritesOwnModPrivateStateOnly)
            {
                if (HasFlag(flags, CoexistFlags.AcceptOwnStatePostfix))
                {
                    trail.Append("Q2✓");
                    return Finish(AllowVerdict(CoexistCodes.ALLOW_OWNSTATE_POSTFIX, prof, p, trail.ToString(), false));
                }
                trail.Append("Q2✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_POSTFIX_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
            }

            // Q3. 捕获原版引用
            if (p.CapturesVanillaReference)
            {
                if (HasFlag(flags, CoexistFlags.AcceptOwnStateWithVanillaCapturePostfix) && p.WritesOwnState)
                {
                    trail.Append("Q3✓");
                    return Finish(AllowVerdict(CoexistCodes.ALLOW_OWNSTATE_CAPTURE_POSTFIX, prof, p, trail.ToString(), false));
                }
                trail.Append("Q3✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_CAPTURE_VANILLA_REF, null, prof, p, trail.ToString(), false));
            }

            // Q4. 其它写
            if (HasAnyWrite(p) || p.HasUnattributedWrite)
            {
                trail.Append("Q4✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_POSTFIX_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
            }

            // Q5. 纯读
            if (HasFlag(flags, CoexistFlags.AcceptPureObserverPostfix)
                || HasFlag(flags, CoexistFlags.AcceptReadOnlyProbeAny))
            {
                trail.Append("Q5✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_OBSERVER_POSTFIX, prof, p, trail.ToString(), false));
            }
            trail.Append("Q5✓");
            return Finish(BlockVerdict(CoexistCodes.BLOCK_POSTFIX_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
        }

        private static CoexistVerdict AdjudicateFinalizer(ForeignPatchProfile p, CoexistProfile prof, CoexistFlags flags,
            StringBuilder trail)
        {
            // R1. 任何写 / 捕获 / 未归属写均不接受
            if (p.WritesResult || p.WritesOwnState || p.CapturesVanillaReference || HasAnyWrite(p) || p.HasUnattributedWrite)
            {
                trail.Append("R1✓");
                return Finish(BlockVerdict(CoexistCodes.BLOCK_FINALIZER_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
            }

            // R2. 纯读 finalizer
            if (HasFlag(flags, CoexistFlags.AcceptPureObserverFinalizer)
                || HasFlag(flags, CoexistFlags.AcceptReadOnlyProbeAny))
            {
                trail.Append("R2✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_OBSERVER_FINALIZER, prof, p, trail.ToString(), false));
            }

            // R3. 兜底拒绝
            trail.Append("R3✓");
            return Finish(BlockVerdict(CoexistCodes.BLOCK_FINALIZER_NOT_ACCEPTED, null, prof, p, trail.ToString(), false));
        }

        private static CoexistVerdict AdjudicateTranspiler(ForeignPatchProfile p, CoexistProfile prof, CoexistFlags flags, StringBuilder trail)
        {
            // T1. 条件放行（窗口 B 局部锚点唯一匹配成立才算数）
            if (HasFlag(flags, CoexistFlags.AcceptNonOverlappingTranspiler))
            {
                trail.Append("T1✓");
                return Finish(AllowVerdict(CoexistCodes.ALLOW_TRANSPILER_VERIFY_LOCAL_ANCHOR, prof, p, trail.ToString(), true));
            }

            // T2. 整方法 / 非局部锚点模块不接受第三方 Transpiler
            trail.Append("T2✓");
            return Finish(BlockVerdict(CoexistCodes.BLOCK_TRANSPILER_ANCHOR, null, prof, p, trail.ToString(), false));
        }

        // -----------------------------------------------------------------------------
        // 自定义钩子反射调用（异常 fail-closed：记 CustomHookThrows 后交 BLOCK_CUSTOM_THROW）
        // -----------------------------------------------------------------------------
        private static CoexistDecision InvokeCustomHook(CoexistProfile prof, MethodBase target, ForeignPatchProfile p,
            bool isWatchOnly, out string error)
        {
            error = null;
            MethodInfo hook = prof.HookMethod;
            if (hook == null)
            {
                error = "hook_missing";
                return CoexistDecision.DeferToDefault;
            }
            try
            {
                object result = hook.Invoke(null, new object[] { target, p, isWatchOnly });
                if (result is CoexistDecision decision) return decision;
                error = "hook_return_type";
                return CoexistDecision.DeferToDefault;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "coexist.custom_hook");
                Interlocked.Increment(ref CoexistStats.CustomHookThrows);
                error = e.GetType().Name;
                return CoexistDecision.DeferToDefault;
            }
        }

        // -----------------------------------------------------------------------------
        // 自定义 Allow 红线复核（等价于 D-1/D0–D6 的结论预判，DESIGN §4.5）
        // -----------------------------------------------------------------------------
        private static bool RedlineViolated(CoexistFlags flags, ArchetypeTraits traits, OptimizationArchetype archetype,
            ForeignPatchProfile p, PatchChannel ch)
        {
            if (p.CallsHarmonyOrReflection || p.HasUnattributedWrite || p.WritesSaveIdentity || p.CallsRng
                || p.WritesRefOrOutArgs)
            {
                return true;
            }

            if (p.HasCatchOrFilterOrFaultEh)
            {
                bool ehOk = ch == PatchChannel.Postfix
                    && p.WritesOwnModPrivateStateOnly
                    && !p.CanSkipOriginal
                    && !p.WritesResult;
                if (!ehOk) return true;
            }

            if ((p.WritesVanillaExternalFields || p.WritesTargetFields || p.CallsVanillaMutators)
                && !(HasFlag(flags, CoexistFlags.AllowOtherMutation)
                    && archetype == OptimizationArchetype.ReadOnlyProbeOrNotice))
            {
                return true;
            }

            if (p.TouchesCollectionMutation) return true;

            if (p.CanSkipOriginal && !HasFlag(flags, CoexistFlags.AllowOtherSkipOriginal)) return true;

            if (p.CapturesVanillaReference
                && !(HasFlag(flags, CoexistFlags.AcceptOwnStateWithVanillaCapturePostfix) && p.WritesOwnState))
            {
                return true;
            }

            if (p.WritesResult
                && ((traits & ArchetypeTraits.ModuleWritesResult) != 0
                    || !HasFlag(flags, CoexistFlags.AllowOtherWritesResult)))
            {
                return true;
            }

            if (ch == PatchChannel.Transpiler
                && !((traits & ArchetypeTraits.ModuleAnchoredLocal) != 0
                    && (traits & ArchetypeTraits.ModuleAnchoredWhole) == 0))
            {
                return true;
            }

            return false;
        }

        // -----------------------------------------------------------------------------
        // §8.2 玩家可见中文 reason（模板 + 词汇净化）
        // -----------------------------------------------------------------------------
        // R18-NB02：Yield 提示行为短语（与 BuildBlockReason 同源，取首条）。
        internal static string FirstBehaviorPhrase(ForeignPatchProfile p, CoexistVerdict verdict)
        {
            OptimizationArchetype archetype = verdict != null ? verdict.Archetype : OptimizationArchetype.Unclassified;
            List<string> phrases = CollectBehaviorPhrases(p, p != null ? p.Channel : PatchChannel.Unknown, archetype);
            return phrases.Count > 0 ? phrases[0] : "与本模块作用重叠";
        }

        public static string BuildBlockReason(ModuleState s, ForeignPatchProfile p, CoexistVerdict verdict)
        {
            string cls = p != null && !string.IsNullOrEmpty(p.PatchClassFullName) ? p.PatchClassFullName : "<未知补丁类>";
            string method = p != null && !string.IsNullOrEmpty(p.PatchMethodFullName)
                ? ShortMethodName(p.PatchMethodFullName)
                : "<未知方法>";
            string asm = p != null && !string.IsNullOrEmpty(p.DeclaringAssemblyName) ? p.DeclaringAssemblyName : "<未知程序集>";
            PatchChannel channel = p != null ? p.Channel : PatchChannel.Unknown;
            string channelCn = ChannelCn(channel);

            OptimizationArchetype archetype = verdict != null ? verdict.Archetype : OptimizationArchetype.Unclassified;
            string policySummary = archetype == OptimizationArchetype.Unclassified
                ? "未声明策略"
                : "策略 " + ArchetypeCn(archetype);

            List<string> phrases = CollectBehaviorPhrases(p, channel, archetype);
            string phrase = phrases.Count == 0
                ? "的行为与本模块的作用冲突"
                : string.Join("；", phrases.ToArray());

            string code = verdict != null && !string.IsNullOrEmpty(verdict.ReasonCode) ? verdict.ReasonCode : string.Empty;

            string reason = "第三方补丁 " + cls + "::" + method + "（" + asm + "，" + channelCn + "）" + phrase
                + "；与本模块（" + policySummary + "）不能安全共存（" + code + "）。"
                + "已自动停用本模块以保护存档与结果一致；关闭冲突 Mod 后重启即可恢复。";

            return Purify(reason);
        }

        private static List<string> CollectBehaviorPhrases(ForeignPatchProfile p, PatchChannel ch, OptimizationArchetype archetype)
        {
            List<string> phrases = new List<string>();
            if (p == null) return phrases;

            if (p.Status != AnalysisStatus.Complete || p.HasOpaqueCall || p.HasUnresolvedTokens || p.CalleeBudgetExceeded)
            {
                phrases.Add("的代码无法完整分析（可能使用了反射、动态生成或过深的调用），无法确认它做了什么");
            }
            if (p.IsDynamic)
            {
                phrases.Add("是运行时动态生成的补丁，无法确认其内容");
            }
            if (ch == PatchChannel.Transpiler)
            {
                phrases.Insert(0, "会改写方法内的指令（包括本模块依赖的指令段）");
            }
            if (p.CanSkipOriginal) phrases.Add("会跳过原方法，原版逻辑可能不再执行");
            if (p.WritesResult) phrases.Add("会改写方法返回值");
            if (p.WritesRefOrOutArgs) phrases.Add("会改写方法的引用/输出参数");
            if (p.WritesTargetFields) phrases.Add("会修改原版对象的字段");
            if (p.WritesVanillaExternalFields) phrases.Add("会修改原版静态数据");
            if (p.CallsVanillaMutators) phrases.Add("会调用原版写操作方法");
            if (p.TouchesCollectionMutation) phrases.Add("会改动原版集合/数组");
            if (p.CallsHarmonyOrReflection) phrases.Add("会通过反射或 Harmony 接口间接修改游戏状态");
            if (p.WritesSaveIdentity) phrases.Add("会改写存档身份字段");
            if (p.HasCatchOrFilterOrFaultEh) phrases.Add("含有异常捕获分支");
            if (p.CapturesVanillaReference) phrases.Add("会把原版对象引用存入自己的缓存");
            if (p.CallsRng) phrases.Add("会消耗随机数流");
            if (archetype == OptimizationArchetype.Unclassified)
            {
                phrases.Add("本模块尚未声明共存策略，按最保守方式处理");
            }

            // 取前 1–2 条（Transpiler 短语已在最前）
            if (phrases.Count > 2) phrases.RemoveRange(2, phrases.Count - 2);
            return phrases;
        }

        // -----------------------------------------------------------------------------
        // 原型中文名（§8.2；内部英文枚举名只进诊断不进玩家文案）
        // -----------------------------------------------------------------------------
        public static string ArchetypeCn(OptimizationArchetype a)
        {
            switch (a)
            {
                case OptimizationArchetype.ExactValueReplacement: return "精确值替换";
                case OptimizationArchetype.GuardHoistSkipOriginal: return "守卫跳过重算";
                case OptimizationArchetype.PureMemoCache: return "纯结果缓存";
                case OptimizationArchetype.StateDirtyTrackedCache: return "脏标记缓存";
                case OptimizationArchetype.LocalTranspilerAnchor: return "局部锚点转译";
                case OptimizationArchetype.CollectionOrAlgorithmSwap: return "集合/算法替换";
                case OptimizationArchetype.ParallelOrBatch: return "并行/批处理";
                case OptimizationArchetype.ReadOnlyProbeOrNotice: return "只读观测提示";
                default: return "未声明策略";
            }
        }

        /// <summary>清空画像缓存（由 ApplyConfiguration / 重置路径调用）。</summary>
        public static void ResetCache()
        {
            lock (ProfileCacheSync)
            {
                ProfileCache.Clear();
            }
            Interlocked.Increment(ref CoexistStats.ProfileCacheFlush);
        }

        // -----------------------------------------------------------------------------
        // 内部辅助
        // -----------------------------------------------------------------------------
        private static bool HasFlag(CoexistFlags flags, CoexistFlags bit)
        {
            return (flags & bit) != 0;
        }

        /// <summary>P102-B-CP-01：A1 早期放行专用纯观测证明（全部取现行画像字段，fail-closed）。
        /// 任一维度不成立即返回 false，由调用方继续走 B/D 门，不在此处直接拦截。</summary>
        private static bool IsProvenPureObserver(ForeignPatchProfile p, PatchChannel ch)
        {
            if (p == null || ch == PatchChannel.Transpiler || ch == PatchChannel.Unknown) return false;
            // 分析完整且非动态/不透明（与 B1–B4 同口径）
            if (p.Status != AnalysisStatus.Complete) return false;
            if (p.IsDynamic || p.IsOwnGeneratedAssembly || p.IsItselfPatched) return false;
            if (p.HasOpaqueCall || p.CalleeBudgetExceeded || p.HasUnresolvedTokens) return false;
            if (p.CallsHarmonyOrReflection || p.HasUnattributedWrite) return false;
            // 无写（含结果、ref/out、原版状态、自身状态、集合变更、未归属写）
            if (HasAnyWrite(p) || p.WritesSaveIdentity || p.CapturesVanillaReference) return false;
            if (p.CallsVanillaMutators || p.CallsRng) return false;
            // 无跳原、无结果篡改、无异常改写
            if (p.CanSkipOriginal || p.WritesResult || p.WritesRefOrOutArgs) return false;
            if (p.HasCatchOrFilterOrFaultEh || p.HasBranchIntoHandler) return false;
            return true;
        }

        /// <summary>HasAnyWrite 本地等价实现（DESIGN §4.5 末段；单一事实源归 ForeignPatchProfile，W4 应对齐同口径）。</summary>
        private static bool HasAnyWrite(ForeignPatchProfile p)
        {
            return p.WritesResult
                || p.WritesRefOrOutArgs
                || p.WritesTargetFields
                || p.WritesVanillaExternalFields
                || p.WritesOwnState
                || p.TouchesCollectionMutation
                || p.CallsVanillaMutators
                || p.HasUnattributedWrite;
        }

        private static CoexistVerdict AllowVerdict(string code, CoexistProfile prof, ForeignPatchProfile p, string trail, bool conditional)
        {
            return new CoexistVerdict
            {
                Kind = CoexistDecisionKind.Allow,
                ReasonCode = code,
                GateTrail = trail,
                ChineseDetail = null,
                Conditional = conditional,
                Profile = p,
                Archetype = prof != null ? prof.Archetype : OptimizationArchetype.Unclassified,
                PolicyVersion = PolicyVersion,
            };
        }

        private static CoexistVerdict BlockVerdict(string code, string chineseDetail, CoexistProfile prof, ForeignPatchProfile p, string trail, bool conditional)
        {
            return new CoexistVerdict
            {
                Kind = CoexistDecisionKind.Block,
                ReasonCode = code,
                GateTrail = trail,
                ChineseDetail = chineseDetail,
                Conditional = conditional,
                Profile = p,
                Archetype = prof != null ? prof.Archetype : OptimizationArchetype.Unclassified,
                PolicyVersion = PolicyVersion,
            };
        }

        private static CoexistVerdict YieldVerdict(string code, string chineseDetail, CoexistProfile prof, ForeignPatchProfile p, string trail)
        {
            return new CoexistVerdict
            {
                Kind = CoexistDecisionKind.Yield,
                ReasonCode = code,
                GateTrail = trail,
                ChineseDetail = chineseDetail,
                Conditional = false,
                Profile = p,
                Archetype = prof != null ? prof.Archetype : OptimizationArchetype.Unclassified,
                PolicyVersion = PolicyVersion,
            };
        }

        private static CoexistVerdict Finish(CoexistVerdict verdict)
        {
            if (verdict.Kind == CoexistDecisionKind.Allow) Interlocked.Increment(ref CoexistStats.CoexistAllow);
            else if (verdict.Kind == CoexistDecisionKind.Yield) Interlocked.Increment(ref CoexistStats.CoexistYield);
            else Interlocked.Increment(ref CoexistStats.CoexistBlock);
            return verdict;
        }

        internal static string ChannelCn(PatchChannel channel) // R17-B01：internal 供 Core §8.2 放行日志复用同一通道中文名
        {
            switch (channel)
            {
                case PatchChannel.Prefix: return "前缀";
                case PatchChannel.Postfix: return "后缀";
                case PatchChannel.Transpiler: return "指令改写";
                case PatchChannel.Finalizer: return "终处理器";
                default: return "未知通道";
            }
        }

        internal static string ShortMethodName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return fullName;
            int dot = fullName.LastIndexOf('.');
            return dot >= 0 ? fullName.Substring(dot + 1) : fullName;
        }

        /// <summary>词汇净化：玩家可见字符串内剔除 DESIGN §8.2 禁用内部词汇（大小写不敏感）。</summary>
        private static string Purify(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string[] forbidden =
            {
                "画像", "红线", "载荷", "席位", "审计", "账本", "任务书",
                "T11", "T12", "P0-", "P1-", "G9005", "canary",
            };
            foreach (string word in forbidden)
            {
                if (word.Length == 0) continue;
                int idx = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                while (idx >= 0)
                {
                    text = text.Remove(idx, word.Length);
                    idx = text.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase);
                }
            }
            return text;
        }
    }
}
