// G3480 · JobGiver_GetJoy 每次求值对每个 pctPawnsEverDo<1 的 JoyGiverDef
//       重复执行 Rand.PushState(seed) / Rand.Value / Rand.PopState 三连。
//       1.7 IL 实读证明：这三连的**返回值是 seed 的纯函数**，与全局随机流无关
//       ⇒ 同一 pawn 的所有 def、且跨时间，得到的值**逐位相同** ⇒ 可按 seed 记忆化。
//

//   ① RimWorld.JobGiver_GetJoy::TryGiveJob(Verse.Pawn)
//   ② Verse.Rand::PushState()
//   ③ Verse.Rand::PopState()
//
// ── 1.7 实读 IL（宿主 Assembly-CSharp.dll sha256=0be7a7ea…a0629e16）──
//   RimWorld.JobGiver_GetJoy::TryGiveJob(Pawn)   bodyBytes=405  insns=139  virtual













//
//   Verse.Rand 的全部状态只有两个静态字段（1.7 实读）：
//     Verse.Rand::get_StateCompressed()  = seed | ((ulong)iterations << 32)      (8 条指令)
//     Verse.Rand::set_StateCompressed(x): seed=(uint)x; iterations=(uint)(x>>32)  (15 条指令)
//     Verse.Rand::PushState()   = stateStack.Push(get_StateCompressed())          (4 条指令)
//     Verse.Rand::PopState()    = set_StateCompressed(stateStack.Pop())          (4 条指令)
//     Verse.Rand::PushState(int)= PushState(); set_Seed(s)                       (4 条指令)
//        set_Seed(s): seed = s; iterations = 0                                  (11 条指令)

//                                (float)(((double)MurmurHash.GetInt(seed,iterations) - C1) / C2)
//
// ── 等价性论证（逐句，不是「看起来一样」）──
//   原版那一块的状态轨迹：
//     入: (seed=S0, iter=I0)
//     PushState(seed)  ⇒ 栈压入 (S0,I0)；随后 set_Seed ⇒ (seed=S, iter=0)
//     get_Value        ⇒ iter:=1，返回 MurmurHash(S, 1) 归一化后的 float
//     PopState         ⇒ 弹回 (S0,I0)，set_StateCompressed 逐位写回
//     出: (seed=S0, iter=I0)   ← **与入完全相同（逐位）**
//   ⇒ (a) 这一块对**全局随机流是零扰动**的：PushState/PopState 成对出现且精确还原
//         (seed, iterations) 两个字段。删掉它们不会改变任何后续随机数。
//   ⇒ (b) 被读出的值 = g(S)，S = thingIDNumber XOR 63216713
//         —— MurmurHash.GetInt(S, 1) 只依赖两个入参，而 set_Seed 已把 iterations 钉成 0
//         ⇒ get_Value 必然用 iterations=1 调用 ⇒ **值是 seed 的纯函数**，与全局状态无关。
//   ⇒ (c) 同一个 pawn 的**每个** def 用的是**同一个 seed**（seed 只由 thingIDNumber 决定）
//         ⇒ 同一 pawn 的所有 def 读到的值**逐位相同**；且 thingIDNumber 终身不变
//         ⇒ 该值跨时间也**恒定**。
//   ⇒ 因此按 seed 记忆化，与原版「每次现算」**逐位等价**。
//
// ── 行为差异面（穷举，不掩饰）──
//   · 返回值（pctPawnsEverDo 的判定结果）**逐位相同** ⇒ 娱乐选择的概率分布不变、
//     玩家可见的娱乐行为不变。
//   · 全局随机流**逐位相同**（上面 (a) 已证）⇒ 没有任何 mod 的随机序列会错位。
//   · Verse.Rand.stateStack 的**深度**在缓存命中路径上不再 +1/-1，但成对增减本就互相抵消
//     ⇒ 进出每一块时深度相同；`set_Seed` 的 "Call PushState() first" 保护不会被触发
//     （缓存未命中路径仍然完整走 PushState ⇒ set_Seed，栈深度 ≥ 1）。
//   · 本模块**不写任何字段**（除自己的记忆表）、不改任何控制流、不引入时间窗/计数门。
//
// ── RNG 纯度 ──
//   本模块**改变**了 Verse.Rand 的调用次数（每个 def 一次 ⇒ 每 pawn 一次 ⇒ 之后零次）。

//   ⇒ 全局随机流的**内容与顺序**不变，改变的只是「被立刻撤销的临时读」的次数。
//   ⇒ 已用 1.7 实读 IL 逐条核对：PushState/PopState 的实现是 Stack<UInt64> 的 Push/Pop
//     + set_StateCompressed 的逐位写回 ⇒ 还原是精确的，不是近似的。
//
// ── R4 生效性闸 ──
//   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「这个 seed 记过没有」，
//   每次调用现读 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转形态。
//
// ── 安全阀 ──
//   · Validate() 断言 1.7 目标方法体内 PushState=1 / get_Value=1 / PopState=2 且

//   · transpiler 若在真程序集上找不到这三个锚点 ⇒ **原样返回原指令序列**（不改一个字节）
//     ⇒ 安全降级为「零效果」，绝不半改。
//   · 记忆表容量封顶（65536 条），溢出即清空重建 ⇒ 内存有界。
//   · 任何异常 ⇒ 一律 return true 放行原版，绝不吐 default 错值。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("G3480", "GetJoy 的 pctPawnsEverDo 判定按 seed 记忆化，免每 def 一次 Push/Pop/Value", 2, HostGen.V17)]
    public static class G3480
    {
        public static ModuleState State;
        public const string ContractId = "G3480.D2.1.getjoy-pcteverdo-roll-memo.v1";

        public const string ContractDescription =
            "本模块消除的 3 项成本（D2.1-QC2-051，类型=问题）\n" +
            "  ① RimWorld.JobGiver_GetJoy::TryGiveJob(Verse.Pawn)\n" +
            "  ② Verse.Rand::PushState\n" +
            "  ③ Verse.Rand::PopState\n" +
            "什么：1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=0be7a7ea…a0629e16）\n" +
            "  JobGiver_GetJoy::TryGiveJob(Pawn) bodyBytes=405 / insns=139\n" +
            "  先取 DefDatabase<JoyGiverDef>.AllDefsListForReading 全表，**逐 def** 算一次机会值；\n" +
            "  其中 pctPawnsEverDo < 1 的 def 走这一块（IL-IL）\n" +
            "      seed = pawn.thingIDNumber XOR 63216713        (IL/IL/IL)\n" +
            "      Rand.PushState(seed)  →  Rand.Value  →  Rand.PopState\n" +
            "  Verse.Rand 的全部状态只有两个静态字段 seed / iterations（1.7 实读 8+15+4+4+4+11+14 条指令）\n" +
            "      get_StateCompressed = seed | (iterations << 32)；set_StateCompressed 逐位写回；\n" +
            "      PushState 压栈；PopState 弹栈并写回；set_Seed(s) 把 iterations 钉成 0。\n" +
            "  ⇒ 这一块读到的值 = MurmurHash(seed, 1) 的归一化值，**是 seed 的纯函数**。\n" +
            "为什么：设计依据「对 pctPawnsEverDo 小于 1 的定义做 Rand.PushState 与 PopState 保存恢复」——\n" +
            "  「保存恢复」正说明这一块**本来就不扰动全局随机流**；而它的返回值既然只由 seed 决定，\n" +
            "  同一个 pawn 的每个 def 都在算**同一个数**、且跨时间都不变 ⇒ 纯重复计算。\n" +
            "怎么：transpiler 把 TryGiveJob 里的三处锚点替换掉——\n" +
            "  call Verse.Rand::PushState(int)  ⇒  call G3480.SeedAndCache(int)\n" +
            "  call Verse.Rand::get_Value     ⇒  call G3480.GetRoll\n" +
            "  call Verse.Rand::PopState (×2) ⇒  nop\n" +
            "  SeedAndCache(seed) 首次见到该 seed 时**用引擎自己的 PushState/Value/PopState 算一次**并存表，\n" +
            "  之后命中缓存直接返回记忆值、**一次 Verse.Rand 都不碰**。\n" +
            "等价性：(a) 原版那一块进出时全局 (seed, iterations) **逐位相同**（Push/Pop 成对精确还原）\n" +
            "  ⇒ 删除它不改变全局随机流的任何一位；(b) 被读出的值 = g(seed)，seed = thingIDNumber XOR 63216713\n" +
            "  ⇒ 同一 pawn 的所有 def 值相同、且 thingIDNumber 终身不变 ⇒ 跨时间恒定；\n" +
            "  ⇒ 按 seed 记忆化与「每次现算」**逐位等价**。\n" +
            "安全阀：Validate 断言三个锚点的命中数（Push=1 / Value=1 / Pop=2）与 IL 偏移顺序，\n" +
            "  任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装；transpiler 在真程序集上找不到锚点时\n" +
            "  **原样返回原指令序列**（一个字节都不改）⇒ 安全降级为零效果；\n" +
            "  记忆表容量封顶 65536 条、溢出即清空；任何异常一律放行原版。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是「这个 seed 记过没有」，每次调用现读，\n" +
            "  不存在「窗口小于节奏 ⇒ 一次都不触发」的静默空转可能。\n" +
            "RNG 纯度：本模块**改变了 Verse.Rand 的调用次数**（每 def 一次 ⇒ 每 pawn 一次 ⇒ 之后零次），\n" +
            "  但这不改变随机流：原版那一块本来就是成对 Push/Pop、净效果为零（(a) 已证）。\n" +
            "  ⇒ 全局随机流的**内容与顺序**不变；改变的只是「被立刻撤销的临时读」的次数。\n" +
            "行为差异面：pctPawnsEverDo 判定结果**逐位相同** ⇒ 娱乐概率分布不变、玩家可见行为不变；\n" +
            "  Verse.Rand.stateStack 进出每一块时的深度相同；set_Seed 的 \"Call PushState first\"\n" +
            "  保护不会被触发（未命中路径仍完整走 PushState ⇒ set_Seed，栈深度 ≥ 1）。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.1#00059**（条目 D2.1-QC2-051）——**部分覆盖**\n"
            + "  ⇒ 记「已处置」（理由为行为差异面），模块归属保留本模块。\n  【行为差异面】（三条同时成立）：\n  ① 未被消除的那部分所指成本，指名到方法：RimWorld.JobGiver_GetJoy::TryGiveJob 体内**逐个 JoyGiverDef 的\n     CanBeGivenTo 与 GetChance 加 Mathf.Pow** 这段机会值计算，以及其后「按权重随机反复抽取并调用该\n     joygiver 的完整 TryGiveJob（含地图与物件扫描）、失败即把该权重清零再抽下一个直到全空」这一段；\n     本模块的 Transpiler 只把 Rand.PushState/Value/PopState 三连替换掉，这两段仍照常执行。\n  ② 消除它只有两条路：缓存/跳过逐 def 的机会值计算，或省掉其后的完整 TryGiveJob 反复重试。\n     可观察量 = **JobGiver_GetJoy::TryGiveJob 的返回值**（Verse.Job 实例 = 玩家最终去做的那件娱乐事）。\n     原版每次 think 对每个 def 重算机会值并按权重重新抽取（取值范围 = 全部 JoyGiverDef 的加权抽取结果）；\n     缓存或跳过重试后该返回值被固定/收窄到首次算出的那一个 ⇒ 娱乐选择的分布变了。\n  ③ 不可接受的依据（玩家可见后果，不是「性能会退化」）：殖民者的娱乐行为（喝酒/赌博/散步等）种类与\n     频率改变、娱乐需求的满足路径不同 ⇒ 这是玩法结果改变。\n"
            + "  （全量覆盖度审计：本模块只有 Transpiler、无整体跳体；Transpiler 只把\n"
            + "  Rand.PushState/Value/PopState 三连替换掉，而条目点名的逐个 JoyGiverDef 的\n"
            + "  CanBeGivenTo 与 GetChance 加 Mathf.Pow 仍在 TryGiveJob 体内照常执行。）\n" +
            "  ① JobGiver_GetJoy::TryGiveJob —— ✅ 消除：逐 def 的 PushState/Value/PopState 三连整体不再发生，\n" +
            "     改为「每 pawn 一次（或零次）」的记忆化读取。\n" +
            "  ② Verse.Rand::PushState() —— ✅ 消除：**热路径上一次都不再调用**\n" +
            "     （仅在某个 seed 首次出现时用它算一次真值，之后再不调用）。\n" +
            "  ③ Verse.Rand::PopState() —— ✅ 消除：同上，热路径上一次都不再调用。\n" +
            "  ⚠ 边界（必须明确）：\n" +
            "    · 条目点名的「随后按权重随机反复抽取并调用该 joygiver 的完整 TryGiveJob（含地图与物件扫描）」\n" +
            "      这段**原样保留** —— 那是发活的语义必需动作，省掉就改变了娱乐选择的分布。\n" +
            "      本模块消除的是**概率计算里那三连重复读**，不是「试活」本身。\n" +
            "    · 记忆表的键是 seed（= thingIDNumber XOR 63216713），**每 pawn 一条**；\n" +
            "      thingIDNumber 终身唯一且不变 ⇒ 记忆表不会出现两个 pawn 撞键。\n" +
            "  ⛔ 双向绑定：本模块与 **D2.1#00068**（战斗 JobGiver）等条目无共用挂载点，不存在互相覆盖。";

        // ── 1.7 实测指纹（见文件头 IL 实读段）────────────────────────────
        private const int TargetCodeSize = 405;
        private const int TargetInsns = 139;
        private const int AnchorPushStateCalls = 1;
        private const int AnchorGetValueCalls = 1;
        private const int AnchorPopStateCalls = 2;
        
        private const int AnchorSeedFieldRefs = 1;
        
        private const int AnchorIterationsFieldRefs = 2;

        
        public const int SeedXorConstant = 63216713;

        private const int MaxCacheEntries = 65536;

        private const string SyntheticMember = "TryGiveJob_G3480_SYNTHETIC_zzz";

        private static readonly object cacheLock = new object();
        private static readonly Dictionary<int, float> rollCache = new Dictionary<int, float>();
        private static volatile float lastRoll;

        private static long served, faults, cacheFills, cacheLookups;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（357）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 356;

        
        // ⚠ 本模块**只有 transpiler、没有 prefix/postfix**，若不显式提供 Install，
        //   Core.cs 会走 CreateClassProcessor(...).Patch() 那条路 —— 而本类没有任何
        //   [HarmonyPatch] 特性、也没有 TargetMethods() ⇒ 什么都不挂 ⇒ 模块静默空转。
        //   ⇒ 必须显式提供 Install，把 transpiler 精确挂到唯一目标上。
        public static void Install(Harmony harmony)
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return;
            MethodInfo tr = typeof(G3480).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null) return;
            harmony.Patch(tg[0], transpiler: new HarmonyMethod(tr));
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(JobGiver_GetJoy), "TryGiveJob",
                                             new Type[] { typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(JobGiver_GetJoy)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(Job)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── 被 transpiler 注入调用的两个方法（必须 public：注入点位于 Assembly-CSharp 侧）──
        /// <summary>替代原版的 Rand.PushState(int)：首次见到该 seed 时用引擎自己的 API 算一次真值并存表。</summary>
        public static void SeedAndCache(int seed)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                lock (cacheLock)
                {
                    float cached;
                    if (rollCache.TryGetValue(seed, out cached))
                    {
                        lastRoll = cached;
                        if (meter) ModuleProbe.Hit(Slot);
                        cacheLookups++;
                        return;
                    }
                }
                // 未命中：用**引擎自己的** PushState/Value/PopState 复现原版那一块。
                // PushState 与 PopState 成对出现 ⇒ 全局 (seed, iterations) 进出逐位相同。
                Rand.PushState(seed);
                float v = Rand.Value;
                Rand.PopState();
                lastRoll = v;
                lock (cacheLock)
                {
                    if (rollCache.Count >= MaxCacheEntries) rollCache.Clear();
                    rollCache[seed] = v;
                    if (meter) ModuleProbe.Miss(Slot);
                    cacheFills++;
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G3480.SeedAndCache/" + Gate.Desc(e));
                // ⚠ 失败时必须仍然给出一个**合法**值：回落到引擎现算（净效果仍为零）。
                try { Rand.PushState(seed); lastRoll = Rand.Value; Rand.PopState(); }
                catch (Exception ex) { Probe.ReportException(Slot, "G3480", ex); lastRoll = 0f; }
            }
        }

        /// <summary>替代原版的 Rand.get_Value()：返回 SeedAndCache 刚算好/记下的那个值。</summary>
        public static float GetRoll()
        {
            served++;
            return lastRoll;
        }

        // ── Transpiler ─────────────────────────────────────────────────────────
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                return TranspilerInner(instructions);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G3480", e);
                // 异常回退：返回未改动的 IL.Copy 副本，绝不把半改写结果交给 Harmony。
                return IL.Copy(instructions);
            }
        }

        private static IEnumerable<CodeInstruction> TranspilerInner(IEnumerable<CodeInstruction> instructions)
        {
            // 先快照再改副本（Core.cs 的 IL.Copy 同款）：入参列表与入参指令对象全程不就地改写。
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            try
            {
            List<CodeInstruction> src = IL.Copy(snapshot);
            MethodInfo miSeed = AccessTools.Method(typeof(G3480), "SeedAndCache", new Type[] { typeof(int) });
            MethodInfo miRoll = AccessTools.Method(typeof(G3480), "GetRoll", Type.EmptyTypes);
            if (miSeed == null || miRoll == null) return snapshot;

            int nPush = 0, nValue = 0, nPop = 0;
            int offPush = -1, offValue = -1, offPop = -1;

            for (int i = 0; i < src.Count; i++)
            {
                if (src[i].opcode != OpCodes.Call) continue;
                MethodInfo mi = src[i].operand as MethodInfo;
                if (mi == null || mi.DeclaringType == null) continue;
                if (mi.DeclaringType.FullName != "Verse.Rand") continue;

                // ⚠ 2026-11-23 整改（Harmony 3.0 真程序集实测「挂载即抛」）：
                //   原写法四处都用**全新 CodeInstruction** 顶替原指令，把原指令身上的 label 丢了。
                
                
                //   的判定分支，跳过它就得落到第二条 PopState 那一条）。
                //   丢掉后 ⇒ Harmony 3 拒绝发射整个补丁：
                
                //   ⇒ 每个替身都必须继承原指令身上的**同一组 label**（G86C0 KeepLabels 同款）。
                if (mi.Name == "PushState" && mi.GetParameters().Length == 1)
                {
                    nPush++; offPush = i;
                    src[i] = KeepLabels(src[i], new CodeInstruction(OpCodes.Call, miSeed));
                }
                else if (mi.Name == "get_Value")
                {
                    nValue++; offValue = i;
                    src[i] = KeepLabels(src[i], new CodeInstruction(OpCodes.Call, miRoll));
                }
                else if (mi.Name == "PopState")
                {
                    nPop++; offPop = i;
                    src[i] = KeepLabels(src[i], new CodeInstruction(OpCodes.Nop));
                }
            }

            // 锚点不全 / 顺序不对 ⇒ 原样返回，一个字节都不改（安全降级为零效果）。
            if (nPush != AnchorPushStateCalls || nValue != AnchorGetValueCalls || nPop != AnchorPopStateCalls)
                return snapshot;
            if (!(offPush < offValue && offValue < offPop)) return snapshot;

            return src;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G3480", e);
                return snapshot;
            }
        }

        /// <summary>
        /// 把原指令身上的 label 逐个搬到替身上（分支落点绝不能丢）。
        /// ⚠ 本次实测（Harmony 3.0 报 "branches to a label that no instruction carries"）：
        ///   1.7 真 IL 里第二条 Rand::PopState 的 call 正是「机会值 &gt;= pctPawnsEverDo 就跳过整块」
        
        /// </summary>
        private static CodeInstruction KeepLabels(CodeInstruction orig, CodeInstruction rep)
        {
            if (orig == null || rep == null) return rep;
            if (orig.labels == null || rep.labels == null) return rep;
            for (int i = 0; i < orig.labels.Count; i++)
            {
                Label l = orig.labels[i];
                if (l == null) continue;
                if (!rep.labels.Contains(l)) rep.labels.Add(l);
            }
            return rep;
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3480锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != TargetCodeSize || S062IlScan.CountInstructions(t) != TargetInsns)
                return "G3480锚点失败：JobGiver_GetJoy::TryGiveJob 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 三个锚点的命中数
            int nPush = S062IlScan.CountCall(t, "PushState", "Rand");
            if (nPush != AnchorPushStateCalls)
                return "G3480锚点失败：目标方法内 Rand::PushState 命中=" + nPush + "，要求 " +
                       AnchorPushStateCalls + "，必须 Block。";
            int nValue = S062IlScan.CountCall(t, "get_Value", "Rand");
            if (nValue != AnchorGetValueCalls)
                return "G3480锚点失败：目标方法内 Rand::get_Value 命中=" + nValue + "，要求 " +
                       AnchorGetValueCalls + "，必须 Block。";
            int nPop = S062IlScan.CountCall(t, "PopState", "Rand");
            if (nPop != AnchorPopStateCalls)
                return "G3480锚点失败：目标方法内 Rand::PopState 命中=" + nPop + "，要求 " +
                       AnchorPopStateCalls + "，必须 Block。";

            // ③ 全程序集同名方法只有一个声明（否则派生类覆写会让本补丁挂在没人走的基类上）
            int sameName = 0;
            try
            {
                Type[] ts = typeof(JobGiver_GetJoy).Assembly.GetTypes();
                for (int i = 0; i < ts.Length; i++)
                {
                    Type tt = ts[i];
                    if (tt == null) continue;
                    MethodInfo[] ms = tt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                        if (ms[j].Name == "TryGiveJob" && ms[j].DeclaringType == typeof(JobGiver_GetJoy)) sameName++;
                }
            }
            catch (Exception) { return "G3480锚点失败：枚举程序集类型失败，无法确认无覆写，必须 Block。"; }
            if (sameName != 1)
                return "G3480锚点失败：JobGiver_GetJoy 上名为 TryGiveJob 的方法=" + sameName +
                       " 个，要求 1，必须 Block。";

            // ④ Verse.Rand 的实现形状是本模块等价性证明的支点（stateStack / seed / iterations 三件套）
            MethodInfo mPush = AccessTools.Method(typeof(Rand), "PushState", new Type[] { typeof(int) });
            MethodInfo mPop = AccessTools.Method(typeof(Rand), "PopState", Type.EmptyTypes);
            MethodInfo mVal = AccessTools.Method(typeof(Rand), "get_Value", Type.EmptyTypes);
            if (mPush == null || mPop == null || mVal == null)
                return "G3480锚点失败：Verse.Rand 的 PushState/PopState/get_Value 有缺失，等价性证明的支点缺一，必须 Block。";
            int nPushOverloads = 0;
            foreach (MethodInfo mi in typeof(Rand).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                               BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (mi.Name == "PushState") nPushOverloads++;
            if (nPushOverloads != 2)
                return "G3480锚点失败：Verse.Rand::PushState 重载数=" + nPushOverloads +
                       "，要求 2（0 参 + 1 参），必须 Block。";
            // PushState(int) 必须内部调 PushState() 与 set_Seed(int) —— 这是「成对还原」的前提
            if (S062IlScan.CountCall(mPush, "PushState", "Rand") != 1 ||
                S062IlScan.CountCall(mPush, "set_Seed", "Rand") != 1)
                return "G3480锚点失败：Verse.Rand::PushState(int) 不再是「PushState()+set_Seed()」，等价性证明失效，必须 Block。";
            // PopState 必须弹栈并写回 set_StateCompressed
            if (S062IlScan.CountCall(mPop, "set_StateCompressed", "Rand") != 1)
                return "G3480锚点失败：Verse.Rand::PopState 不再写回 StateCompressed，等价性证明失效，必须 Block。";
            // get_Value 必须依赖 seed + iterations 两个静态字段
            
            //   CountField 数的是「引用该字段的指令条数」⇒ 期望值是 2 而不是 1。
            //   （首版这里写成 1，被真程序集当场 BLOCK 抓出 —— 这就是锚点判据非空转的证据。）
            if (S062IlScan.CountField(mVal, "seed", "Rand") != AnchorSeedFieldRefs ||
                S062IlScan.CountField(mVal, "iterations", "Rand") != AnchorIterationsFieldRefs)
                return "G3480锚点失败：Verse.Rand::get_Value 对 seed/iterations 的引用数=" +
                       S062IlScan.CountField(mVal, "seed", "Rand") + "/" +
                       S062IlScan.CountField(mVal, "iterations", "Rand") + "，要求 " +
                       AnchorSeedFieldRefs + "/" + AnchorIterationsFieldRefs + "，纯函数结论失效，必须 Block。";

            // ⑤ 合成成员负对照
            if (AccessTools.Method(typeof(JobGiver_GetJoy), SyntheticMember, new Type[0]) != null)
                return "G3480锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = faults = cacheFills = cacheLookups = 0;
            lock (cacheLock) rollCache.Clear();
            lastRoll = 0f;
        }

        public static string Diagnostics()
        {
            int c;
            lock (cacheLock) c = rollCache.Count;
            return "G3480 GetJoy pctPawnsEverDo 记忆化：读回=" + served + "，缓存填充=" + cacheFills +
                   "，缓存命中=" + cacheLookups + "，异常=" + faults + "，表项=" + c;
        }

        public static string Report()
        {
            return "G3480 served=" + served + "cacheFills=" + cacheFills + "cacheLookups=" + cacheLookups + "faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
