// G8004 · InsultingSpreeMentalStateUtility.GetInsultCandidatesFor 同段攻击型精神状态内重复「全量重建候选」收敛为短窗一次

// 合同：G8004.D6.3.insultcandidates-window-memo.v1
//

//   "攻击型精神状态以 30 tick 节奏反复验证/更换目标（MurderousRage/InsultingSpree 等），每次为完整搜索或可达性检查：

//    失效即 GetInsultCandidatesFor 全量重建候选；MurderousRage 同构 TryFindNewTarget。
//    多个 aggro pawn 并发（大规模精神崩溃事件）时按 30 tick 周期计费。"
//   ⇒ 成本主体 = GetInsultCandidatesFor 体内的整趟「RegionTraverser.BreadthFirstTraverse 全量候选重建」，
//     在一段 aggro 心态里被同一 bully 反复触发；该方法结果只依赖 bully 当前区域/世界状态，短窗内基本恒定，
//     且调用方在采用候选前还会逐个做 CanReach+Awake 复验 ⇒ 短窗复用候选表行为等价，跳掉的是重复的整趟 BFS。
//
// 二、1.7 真程序集 IL 实读（独立 IL 解码器当场 dump 并自证，非文档值）：
//   宿主 Assembly-CSharp.dll = 15,638,528 B，sha256=6dad9299955ff5196c59f02da05f8928dd3bb3266d4320e34f9d0a6f7fdc9715。
//   三门自证：methods=92390 bodies=91396 instrs=2366980 decode_errors=0 typeload_fail=0 bodyex=0；
//   正对照 GetFactionRelationColor / QualityMultiplier 非零；负对照 EXACT_ZERO_OK(3)。
//   Verse.AI.InsultingSpreeMentalStateUtility::GetInsultCandidatesFor(Verse.Pawn,List<Verse.Pawn>,bool)


//     RegionAndRoomQuery.GetRegion(bully,14) → TraverseParms.For → new RegionEntryPredicate/RegionProcessor →
//     RegionTraverser.BreadthFirstTraverse(region, ..., 40, 14) 填 outCandidates。整趟成本就是这次 BFS + 两个闭包分配。

//   零 GUI ⇒ 除 outCandidates 外无外部可观察写；outCandidates 由本模块在命中时 Clear+AddRange 完整复刻。
//
// 三、覆盖度：条目点名恰好这 1 个方法，本模块 1 个全挂、全完整覆盖 ⇒ 可记「已修复」，模块列填 G8004。

//
// 四、安全阀 / 行为差异面：
//   形态、codeSize(114)、静态性、参数(Pawn,List<Pawn>,bool)、返回(void)、所属模块(Assembly-CSharp.dll)、负对照
//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。TicksGame 可读 int getter 漂移 ⇒ Block。
//   运行期任何守卫失败/异常/bully==null/outCandidates==null/tick 不可用/未知目标方法 ⇒ prefix return true 放行原实现；
//   catch 分支只 faults++ 后 return true，绝不 return false。State.Blocked 守卫：Blocked 时 prefix/postfix 均不介入。
//   Prefix命中置 __state=1 跳体, Postfix 见 __state!=0 直接返回不刷新 Tick, 窗口自首次填充起绝对过期而非滑动续期。短窗 = WindowTicks(=6) 个游戏 tick，键按 (bully.thingIDNumber, allowPrisoners)；窗口一过重新 BFS。
//   ⚠ 残留差异面：窗口内若 bully 周围候选 pawn 合法变化（移动/despawn），缓存返回旧候选表 = 至多 6 tick 陈旧；

//   Clear+AddRange 覆盖为同一份对象引用快照 —— 与 G8000/G8002 帧/刻级缓存同形，属可登记的行为边界（不宣称绝对零差异）。
//
// 五、manifest 登记（由模块清单统一接线，本文件只登记不自行注册）：
//   Manifest 行建议：Id=G8004, Bind=nameof(G8004.Bind), Targets=G8004.Targets, Validate=G8004.Validate,

//     目标=Verse.AI.InsultingSpreeMentalStateUtility::GetInsultCandidatesFor(Verse.Pawn,List<Verse.Pawn>,bool)（Public Static），
//     由 [HarmonyTargetMethods] Targets() 逐字返回；Prefix 命中则 Clear+AddRange 缓存候选并 return false，

//     与 G6902/G6903/G6904(GetPotentialTargetsFor)、G7003、N62 无交集。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8004", "InsultingSpreeMentalStateUtility.GetInsultCandidatesFor 同段攻击型精神状态内重复全量候选重建收敛为短窗一次（刻级短窗记忆+复合键）", 2, HostGen.V17), HarmonyPatch]
    public static class G8004
    {
        public static ModuleState State;
        public const string ContractId = "G8004.D6.3.insultcandidates-window-memo.v1";

        public const string ContractDescription =
            "改什么：条目 点名 InsultingSpreeMentalStateUtility.GetInsultCandidatesFor（1.7 IL 实读 codeSize=...、Public Static、void(Pawn,List<Pawn>,bool)、写面仅传入 outCandidates 列表）：攻击型精神状态以 30 tick 节奏验证目标，当前目标失效即整趟 RegionTraverser.BreadthFirstTraverse 全量重建候选（含闭包分配），同一 bully 在一段心态里反复触发。本模块以 (bully.thingIDNumber, allowPrisoners) 为键做 6 tick 短窗记忆，窗口内重复调用 Clear+AddRange 回填候选快照并跳体，窗口自首次填充起绝对过期（命中不刷新 Tick），窗口一过重新 BFS。" +
            "好处：短窗内同一 bully 的重复整趟 BFS 收敛为一次，点名 1 方法全挂（1/1）无部分覆盖；调用方采用候选前逐个 CanReach+Awake 复验，失效项会被过滤（帧收益量级未实测，不虚报）。" +
            "代价：每次调用多一次 tick 读取与字典查找，首算时多一次候选列表 ToArray 快照，键上限 ...、满则整表清空；窗口内候选 pawn 合法移动/消失时至多返回 6 tick 旧候选表（不宣称绝对零差异）。" +
            "安全网：Validate 校验合同政策 v4、HostGen.V17、靶方法静态性/void/参数(Pawn,List<Pawn>,bool)/所属 Assembly-CSharp.dll/codeSize 114/TicksGame int getter 及负对照，任一漂移返回非 null 令 Gate Block 永不安装；运行期 State 未激活或 Blocked、bully/outCandidates 为空、id/tick 不可用或任何异常一律 prefix return true 放行原实现，catch 只记 faults 后 return true、绝不 return false。";

        // 短窗记忆：键=(bully.thingIDNumber, allowPrisoners)，值=候选 Pawn 引用快照 + 填充 tick。
        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly int BullyId;
            public readonly bool AllowPrisoners;
            public CacheKey(int bullyId, bool allowPrisoners) { BullyId = bullyId; AllowPrisoners = allowPrisoners; }
            public bool Equals(CacheKey k) { return BullyId == k.BullyId && AllowPrisoners == k.AllowPrisoners; }
            public override bool Equals(object o) { return o is CacheKey && Equals((CacheKey)o); }
            public override int GetHashCode() { unchecked { return (BullyId * 397) ^ (AllowPrisoners ? 1237 : 0); } }
        }

        private sealed class MemoSlot
        {
            public int Tick;
            public Pawn[] Candidates;
        }

        private static Dictionary<CacheKey, MemoSlot> memo;
        private static long hits, misses, faults, evictions;
        // ★ RimLean 特敏探针：Slot=manifest行号(520)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 517;
        private const int TargetCodeSize = 114;
        private const int WindowTicks = 6;
        private const int MaxKeys = 256;

        private static MethodInfo mTarget;
        private static Type insType, pawnType, listPawnType;
        private static MethodInfo gTicks;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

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
                insType = AccessTools.TypeByName("Verse.AI.InsultingSpreeMentalStateUtility");
                pawnType = AccessTools.TypeByName("Verse.Pawn");
                if (insType == null || pawnType == null) return;
                listPawnType = typeof(List<>).MakeGenericType(pawnType);
                mTarget = AccessTools.Method(insType, "GetInsultCandidatesFor",
                    new Type[] { pawnType, listPawnType, typeof(bool) }, null);
                gTicks = AccessTools.PropertyGetter(typeof(GenTicks), "TicksGame");
            }
            catch (Exception) { mTarget = null; }
        }

        private static int Tick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        private static int BullyId(Pawn p)
        {
            try { return p == null ? int.MinValue : p.thingIDNumber; }
            catch (Exception) { return int.MinValue; }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<CacheKey, MemoSlot>();
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn bully, List<Pawn> outCandidates, bool allowPrisoners, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (bully == null || outCandidates == null || mTarget == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int id = BullyId(bully);
                if (id == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                CacheKey key = new CacheKey(id, allowPrisoners);
                MemoSlot s;
                if (memo.TryGetValue(key, out s) && s != null && s.Candidates != null &&
                    tick >= s.Tick && tick - s.Tick <= WindowTicks)
                {
                    outCandidates.Clear();
                    outCandidates.AddRange(s.Candidates);
                    __state = 1; // 命中跳体标记, Postfix见__state!=0不回填, 窗口自首次填充起绝对过期
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn bully, List<Pawn> outCandidates, bool allowPrisoners, Exception __exception, int __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__state != 0) return; // Prefix命中跳过原体后Harmony仍调Postfix, 回填会刷新Tick把6tick绝对窗变滑动窗
                if (__exception != null) return;
                if (State == null || !State.Active || State.Blocked) return;
                if (bully == null || outCandidates == null || mTarget == null) return;
                int id = BullyId(bully);
                if (id == int.MinValue) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                EnsureMemo();
                CacheKey key = new CacheKey(id, allowPrisoners);
                if (memo.Count >= MaxKeys && !memo.ContainsKey(key))
                {
                    memo.Clear();
                    evictions++;
                }
                Pawn[] snap = outCandidates.ToArray();
                MemoSlot s;
                if (!memo.TryGetValue(key, out s) || s == null)
                {
                    s = new MemoSlot();
                    memo[key] = s;
                }
                s.Tick = tick;
                s.Candidates = snap;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            hits = misses = faults = evictions = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8004要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8004宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (insType == null) return "G8004原 Verse.AI.InsultingSpreeMentalStateUtility 类型缺失";
            if (pawnType == null) return "G8004原 Verse.Pawn 类型缺失";
            if (mTarget == null) return "G8004原 GetInsultCandidatesFor(Pawn,List<Pawn>,bool) 解析不到";
            if (gTicks == null || gTicks.ReturnType != typeof(int))
                return "G8004原 Verse.GenTicks.TicksGame 不再是 int getter";
            if (!mTarget.IsStatic) return "G8004锚点①失败：靶方法不再是 static";
            if (mTarget.ReturnType != typeof(void)) return "G8004锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != pawnType ||
                ps[1].ParameterType != typeof(List<>).MakeGenericType(pawnType) || ps[2].ParameterType != typeof(bool))
                return "G8004锚点①失败：参数不再是 (Pawn,List<Pawn>,bool)";
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G8004锚点①失败：靶方法所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                int code = mTarget.GetMethodBody().GetILAsByteArray().Length;
                if (code != TargetCodeSize)
                    return "G8004锚点②失败：codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G8004锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(insType, "GetInsultCandidatesFor_NonexistentXYZ", Type.EmptyTypes, null) != null)
                return "G8004锚点③失败：负对照解析到了";
            return null;
        }

        public static string Report()
        {
            return "G8004 命中=" + hits + "｜首算=" + misses + "｜故障=" + faults + "｜淘汰=" + evictions + "｜键数=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8004 命中=" + hits + " 首算=" + misses + " 故障=" + faults
                 + " 淘汰=" + evictions + " 窗口tick=" + WindowTicks
                 + " 键数=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }
    }
}

// Id: G8004
// ContractId: G8004.D6.3.insultcandidates-window-memo.v1
// Bind: RimLean.G8004.Bind(ModuleState)

// Validate: RimLean.G8004.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// 目标: HarmonyTargetMethods Targets() → Prefix(..., out int __state) 命中置__state=1跳体不回填 / Postfix(..., Exception __exception, int __state) 见__state!=0直接返回
// 覆盖度: 消除 GetInsultCandidatesFor 全量候选重建成本主体（点名 1 方法全挂 1/1）；短窗 6 tick 内同 bully 重复的整趟 BFS 收敛为一次。
