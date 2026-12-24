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
    // G3416 · TrySelectRandomIncident 的**权重链重复求值**记忆化：
    //       一次加权选择里，每个候选 def 的 IncidentChanceFinal 全权重链被求值 **2~3 遍**
    //       （TryRandomElementByWeight 的两遍 + 两批都空时的第三次全量 fallback），
    //       而四因子里的 PopulationIntent 因子每次都要走一次 AdjustedPopulation 全表重扫。
    //   模块 G3416（D11.1 · 模块组 G3414-G3421）
    //
    
    //   ① RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)
    //   ② Verse.GenCollection::RandomElementByWeightWithFallback(IEnumerable<T>, Func<T,float>, T)
    //   ③ RimWorld.StorytellerComp::IncidentChanceFinal(IncidentDef, IIncidentTarget)
    //   ④ RimWorld.StorytellerComp::IncidentChanceFactor_CurrentPopulation(IncidentDef)   ← 由 G3414 承担
    //   ⑤ RimWorld.StorytellerComp::IncidentChanceFactor_PopulationIntent(IncidentDef)
    //
    
    //   METHOD StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 一次选择最多三次加权选择；每次内部两遍枚举 ⇒ **每候选 def 的权重最多被求 6 次**。
    //
    //   METHOD StorytellerComp::IncidentChanceFinal(IncidentDef, IIncidentTarget)
    
    
    
    
    
    
    
    
    //
    //   METHOD StorytellerComp::IncidentChanceFactor_PopulationIntent(IncidentDef)
    
    
    
    //
    //   METHOD StorytellerUtilityPopulation::get_PopulationIntent()
    
    //
    
    //   全程序集名为 ChanceFactorNow 的方法共 3 个（IncidentWorker 基类 2 条指令；
    //   IncidentWorker_FarmAnimalsWanderIn 16 条；IncidentWorker_Obelisk 37 条）
    //   ⇒ 对 Verse.Rand 的调用数 = **0 / 0 / 0**。
    //   全程序集名为 get_BaseChanceThisGame 的方法共 2 个 ⇒ 对 Verse.Rand 的调用数 = **0 / 0**。
    
    //   IncidentChanceFactor_CurrentPopulation / _PopulationIntent = **0**；
    //   get_PopulationIntent / get_AdjustedPopulation = **0**。
    
    //   而那一次抽签在**方法体里、每次选择一次**，与权重求值次数无关 ⇒ 本模块不改变它。
    //   ⇒ 本模块**不改变全局随机数流**。
    //
    // ── 记忆化的等价性（为什么这是位精确的，不是近似）──
    //   记忆窗口 = **一次 TrySelectRandomIncident 调用之内**（前缀开窗 / 后缀关窗）。
    //   在这一次调用里，游戏世界不发生任何状态变更：没有 pawn 出生/死亡、没有事件触发、
    //   没有 tick 推进 ⇒ 四个因子的输入全部恒定：
    //     · get_BaseChanceThisGame —— 本局常量；
    //     · IncidentChanceFactor_CurrentPopulation —— 依赖殖民者数（窗口内不变）；
    //     · IncidentChanceFactor_PopulationIntent —— 依赖 get_PopulationIntent（窗口内不变）；
    //     · Worker::ChanceFactorNow(target) —— 1.7 实读无 Rand、无写（见上）；
    //     · target.StoryState.RecentRandomIncidents —— 窗口内不变（事件只在选择之外触发）。
    //   ⇒ 同一 (def, target) 在窗口内的 IncidentChanceFinal 结果**必然逐位相同**。
    //   ⇒ 记忆命中时写回同一个值 ⇒ **返回给调用方的每一个权重都和原版逐位相同**。
    //   ⇒ 抽签（Rand::Chance）与加权选择（Rand::Range）的次数与顺序也完全不变。
    //
    // ── 为什么要 ⑤ 单独记忆（PopulationIntent）──
    //   IncidentChanceFactor_PopulationIntent 每次都调 get_PopulationIntent() ⇒ get_AdjustedPopulation()
    //   的全表重扫。③ 的记忆化只能把「每候选 2~3 次」降为「每候选 1 次」，
    //   **仍然每候选一次全表重扫** ⇒ ⑤ 的成本没被消掉。
    //   故本模块另设一个窗口内的 PopulationIntent 记忆：窗口内**只算一次**，
    //   之后每候选都命中 ⇒ ⑤ 的成本本体被消除。
    
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回给调用方的每一个权重值**逐位相同** ⇒ 抽签结果、加权选择结果、玩家可见事件不变。
    //   · 全局随机数流**不变**（见上实测：权重链对 Verse.Rand 的调用数 = 0）。
    //   · **调用次数变化**：IncidentChanceFinal 由每候选 2~3 次降为 1 次；
    //     get_PopulationIntent 由每候选 1 次降为每次选择 1 次。
    //     在 1.7 原版内部这是零可见差异（该链是纯读链）。
    //   · **残留风险（写进合同不掩饰）**：若某个 mod 覆写了 `IncidentWorker.ChanceFactorNow`
    //     或 `IncidentWorker.get_BaseChanceThisGame` 并让它带副作用（写状态、消耗 Verse.Rand），
    //     调用次数由 2~3 降为 1 会让它的行为不同。本模块不声称对这类 mod 零风险。
    //   · **窗口边界（如实写明）**：记忆窗口是一次 TrySelectRandomIncident 调用。
    //     正常路径下窗口后缀会关窗并清空记忆 ⇒ 选择结束后的任何读取都走原版。
    //     另挂 Finalizer 兜底关窗：原体抛异常时后缀不跑，Finalizer 照样关窗
    //     并清空记忆（再把原异常原样回传，绝不吞）⇒ 异常路径也不留作废窗口。
    //   · 本模块**不写任何游戏状态字段**（只写自己的静态记忆）、不改控制流、
    //     不引入时间窗/节奏门/计数门。
    //
    // ── 生效性判定 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：记忆窗口 = 一次方法调用，
    //   不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    
    //   而 TrySelectRandomIncident 正是在那个 interval 里被调的 ⇒ 每 interval 至少开一次窗。
    //
    // ── 安全阀 ──
    //   · Validate() 断言：TrySelectRandomIncident 形状、其内 Rand::Chance 恰好 1 处、
    //     IncidentChanceFinal 形状、其内四个因子调用各恰好 1 处、get_PopulationIntent 形状，
    //     以及全程序集三个同名方法都**没有派生类覆写**；≠ 即 Block 自己。
    //   · 任何守卫不通过 / 任何异常 ⇒ 一律原样放行（return true）。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 仍是 0f
    //     ⇒ 调用方拿到权重 0 ⇒ 事件权重被清零。
    // =====================================================================
    [LeanModule("G3416", "事件权重链按选择窗口记忆化：IncidentChanceFinal / PopulationIntent 各只算一次", 2, HostGen.V17)]
    public static class G3416
    {
        public static ModuleState State;
        public const string ContractId = "G3416.D11.1.incident-weight-chain-memo.v1";

        public const string ContractDescription =
            "本模块消除下列 5 条成本中的 3 条\n" +
            "  ① StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)\n" +
            "  ② Verse.GenCollection::RandomElementByWeightWithFallback(IEnumerable<T>, Func<T,float>, T)\n" +
            "  ③ StorytellerComp::IncidentChanceFinal(IncidentDef, IIncidentTarget)\n" +
            "  （④ IncidentChanceFactor_CurrentPopulation 由 G3414 承担；⑤ IncidentChanceFactor_PopulationIntent 由本模块承担）\n" +
            "什么：1.7 IL 实读（对宿主程序集实测）\n" +
            "  TrySelectRandomIncident codeSize=192 / insns=69：抽签一次（IL Rand::Chance），\n" +
            "  然后最多三次 RandomElementByWeightWithFallback（populationEffect!=None 批 / ==None 批 / 全量 fallback），\n" +
            "  每次内部两遍枚举 ⇒ **每候选 def 的权重最多被求 6 次**。\n" +
            "  IncidentChanceFinal codeSize=124 / insns=56：四因子连乘，其中\n" +
            "  IncidentChanceFactor_PopulationIntent（codeSize=97 / insns=32）每次都调\n" +
            "  StorytellerUtilityPopulation::get_PopulationIntent（insns=7）⇒ AdjustedPopulation 全表重扫。\n" +
            "怎么：Prefix 打开**一次选择窗口**（清空记忆），窗口内\n" +
            "  · IncidentChanceFinal 命中 (def,target) 记忆 ⇒ 直接写回同一个 float 并 return false（跳过原体）；\n" +
            "  · get_PopulationIntent 命中窗口内记忆 ⇒ 同样直接写回并跳过原体；\n" +
            "  Postfix 把原体算出的值记进记忆；TrySelectRandomIncident 的 Postfix 关窗并清空记忆\n" +
            "  （另挂 Finalizer 兜底关窗：原体抛异常时也关窗，并把原异常原样回传）。\n" +
            "等价性：窗口 = 一次 TrySelectRandomIncident 调用；该调用内世界不发生任何状态变更\n" +
            "  （无 pawn 增减、无事件触发、无 tick 推进）⇒ 四个因子的输入全部恒定 ⇒\n" +
            "  同一 (def,target) 的 IncidentChanceFinal 结果**必然逐位相同** ⇒ 写回同一个值。\n" +
            "RNG 纯度：逐指令实测 —— ChanceFactorNow 全部 3 个实现（基类 2 条指令 /\n" +
            "  FarmAnimalsWanderIn 16 条 / Obelisk 37 条）对 Verse.Rand 的调用 = 0/0/0；\n" +
            "  get_BaseChanceThisGame 2 个实现 = 0/0；IncidentChanceFinal 自身 = 0；\n" +
            "  get_PopulationIntent / get_AdjustedPopulation = 0；\n" +
            "  TrySelectRandomIncident 的唯一一次 Rand::Chance 在方法体里、每次选择一次，与权重求值次数无关。\n" +
            "  ⇒ 本模块**不改变全局随机数流** ⇒ 抽签与加权选择的结果与原版逐位相同。\n" +
            "安全阀：任何守卫不通过 / 任何异常 ⇒ 一律 return true 原样放行。\n" +
            "  ⛔ catch 分支必须 return true：写 false 会跳过原体且 __result 仍是 0f ⇒ 事件权重被清零。\n" +
            "生效性：本模块不含时间窗口/节奏门/计数门 —— 记忆窗口 = 一次方法调用，无静默空转可能。\n" +
            "残留风险（写进合同不掩饰）：mod 若覆写 IncidentWorker.ChanceFactorNow 或\n" +
            "  get_BaseChanceThisGame 并带副作用/消耗 Rand，调用次数由 2~3 降为 1 会让其行为不同。\n" +
            "窗口边界（如实写明）：记忆窗口 = 一次选择。正常路径后缀关窗并清空；\n" +
            "  若原体在选择中抛异常，Harmony 后缀不执行 ⇒ 窗口要到下一次选择的前缀才被清空，\n" +
            "  此窗口内 mod 直接调 IncidentChanceFinal 会读到上一次的记忆值（1.7 vanilla 无此调用者）。\n" +
            "锚点门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖范围】本模块覆盖 **D11.1#00019** 点名的成本——配合 G3414 / G3415 达成 **5/5**。\n" +
            "  ① TrySelectRandomIncident —— ✅ 消除：它对候选集的 2~3 轮加权评估不再重复求权重链。\n" +
            "  ② RandomElementByWeightWithFallback —— ✅ 消除：两遍枚举的第二遍不再重新求权重链。\n" +
            "  ③ IncidentChanceFinal —— ✅ 消除：同一 (def,target) 在一次选择内只求值一次。\n" +
            "  ④ IncidentChanceFactor_CurrentPopulation —— ✅ 消除（由 **G3414** 承担，本模块不重复覆盖）。\n" +
            "  ⑤ IncidentChanceFactor_PopulationIntent —— ✅ 消除：由本模块的窗口内 PopulationIntent 记忆承担\n" +
            "     （否则它每候选一次 AdjustedPopulation 全表重扫仍在）。\n" +
            "  ⛔ 交叉引用：本模块的合同里写明 ④ 由 G3414 承担；G3414 / G3415 的覆盖范围段同样写明\n" +
            "    本条 #00019 —— 三份合同互指 ⇒「G3414+G3415+G3416 共同覆盖 #00019」与合同一致，不留不一致。\n" +
            "  ⚠ 本模块**不覆盖** D11.1#00018 的过滤链部分（那部分由 G3415 承担）——\n" +
            "    两者是不同成本：G3415 消的是 CanUseIncident 谓词链的重复，G3416 消的是权重链的重复。";

        // ---- 1.7 实测指纹（实读）----
        private const int SelectCodeSize = 192;
        private const int SelectInsns = 69;
        private const int ChanceFinalCodeSize = 124;
        private const int ChanceFinalInsns = 56;
        private const int IntentFactorCodeSize = 97;
        private const int IntentFactorInsns = 32;
        private const int PopulationIntentInsns = 7;

        private const string SyntheticMember = "IncidentChanceFinal_G3416_SYNTHETIC_zzz";

        // ---- 记忆 ----
        private sealed class WKey
        {
            public readonly IncidentDef Def;
            public readonly IIncidentTarget Target;
            internal WKey(IncidentDef d, IIncidentTarget t) { Def = d; Target = t; }
            public override bool Equals(object o)
            {
                WKey w = o as WKey;
                return w != null && ReferenceEquals(w.Def, Def) && ReferenceEquals(w.Target, Target);
            }
            public override int GetHashCode()
            {
                int h = Def == null ? 0 : RuntimeHelpers.GetHashCode(Def);
                h = h * 31 + (Target == null ? 0 : RuntimeHelpers.GetHashCode(Target));
                return h;
            }
        }

        private static readonly Dictionary<WKey, float> WeightMemo = new Dictionary<WKey, float>();
        private static bool scopeOpen;        // 是否处在一次选择窗口内
        private static bool intentKnown;      // 窗口内 PopulationIntent 是否已算出
        private static float intentValue;

        private static int served, hits, misses, faults, blockedPath;

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针：Slot=manifest行号（354）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 353;

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 已知坑：`AccessTools.Method` **匹配不到带 out 参数的方法** ⇒
        //   TrySelectRandomIncident 的 out IncidentDef 必须用「按名 + 形参个数」自己找。
        private static MethodInfo FindByName(Type t, string name, int paramCount)
        {
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            for (int i = 0; i < ms.Length; i++)
                if (ms[i].Name == name && ms[i].GetParameters().Length == paramCount) return ms[i];
            return null;
        }

        public static MethodBase[] Targets()
        {
            List<MethodBase> tg = new List<MethodBase>();

            MethodInfo sel = FindByName(typeof(StorytellerComp), "TrySelectRandomIncident", 3);
            if (sel == null) return new MethodBase[0];
            if (sel.DeclaringType != typeof(StorytellerComp) || sel.IsStatic) return new MethodBase[0];
            if (sel.ReturnType != typeof(bool)) return new MethodBase[0];
            if (sel.GetParameters()[1].ParameterType != typeof(IncidentDef).MakeByRefType()) return new MethodBase[0];
            tg.Add(sel);

            MethodInfo fin = FindByName(typeof(StorytellerComp), "IncidentChanceFinal", 2);
            if (fin == null) return new MethodBase[0];
            if (fin.DeclaringType != typeof(StorytellerComp) || fin.IsStatic) return new MethodBase[0];
            if (fin.ReturnType != typeof(float)) return new MethodBase[0];
            tg.Add(fin);

            MethodInfo pi = FindByName(typeof(StorytellerUtilityPopulation), "get_PopulationIntent", 0);
            if (pi == null) return new MethodBase[0];
            if (pi.DeclaringType != typeof(StorytellerUtilityPopulation) || !pi.IsStatic) return new MethodBase[0];
            if (pi.ReturnType != typeof(float)) return new MethodBase[0];
            tg.Add(pi);

            return tg.ToArray();
        }

        // ── 窗口开 / 关 ────────────────────────────────────────────────────────
        private static void OpenScope()
        {
            WeightMemo.Clear();
            intentKnown = false;
            intentValue = 0f;
            scopeOpen = true;
        }

        private static void CloseScope()
        {
            scopeOpen = false;
            WeightMemo.Clear();
            intentKnown = false;
            intentValue = 0f;
        }

        // ── TrySelectRandomIncident：前缀开窗、后缀关窗 ─────────────────────────
        [HarmonyPatch(typeof(StorytellerComp), "TrySelectRandomIncident")]
        private static bool Prefix()
        {
            if (!Gate.CanUse(State)) return true;
            served++;
            try
            {
                OpenScope();
                return true;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.TrySelectRandomIncident/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(StorytellerComp), "TrySelectRandomIncident")]
        private static void Postfix()
        {
            try { CloseScope(); }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.TrySelectRandomIncident.postfix/" + Gate.Desc(e));
            }
        }

        // 异常路径兜底：Finalizer 关窗。原体抛异常时 Postfix 不跑、窗口泄漏，
        // 窗口外随后到来的 IncidentChanceFinal 前缀会读到作废记忆；Finalizer 在正常与
        // 异常路径都执行（与 Postfix 关窗幂等），并把 __exception 原样回传、绝不吞异常。
        [HarmonyPatch(typeof(StorytellerComp), "TrySelectRandomIncident")]
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            try { CloseScope(); }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.TrySelectRandomIncident.finalizer/" + Gate.Desc(e));
            }
            return __exception;
        }

        // ── IncidentChanceFinal：窗口内按 (def,target) 记忆 ─────────────────────
        [HarmonyPatch(typeof(StorytellerComp), "IncidentChanceFinal")]
        private static bool Prefix(IncidentDef def, IIncidentTarget target, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!scopeOpen || def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float v;
                if (!WeightMemo.TryGetValue(new WKey(def, target), out v)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = v;
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;          // 命中 ⇒ 跳过原体（权重逐位相同）
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.IncidentChanceFinal/" + Gate.Desc(e));
                return true;            // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        [HarmonyPatch(typeof(StorytellerComp), "IncidentChanceFinal")]
        private static void Postfix(IncidentDef def, IIncidentTarget target, ref float __result)
        {
            try
            {
                if (!scopeOpen || def == null) return;
                WeightMemo[new WKey(def, target)] = __result;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.IncidentChanceFinal.postfix/" + Gate.Desc(e));
            }
        }

        // ── get_PopulationIntent：窗口内记忆一次 ───────────────────────────────
        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_PopulationIntent")]
        private static bool Prefix(ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!scopeOpen || !intentKnown) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = intentValue;
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;          // 命中 ⇒ 跳过原体（不再做 AdjustedPopulation 全表重扫）
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.get_PopulationIntent/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_PopulationIntent")]
        private static void Postfix(ref float __result)
        {
            try
            {
                if (!scopeOpen) return;
                intentValue = __result;
                intentKnown = true;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3416.get_PopulationIntent.postfix/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 3)
                return "G3416锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 3。";

            MethodInfo sel = (MethodInfo)tg[0];
            MethodInfo fin = (MethodInfo)tg[1];
            MethodInfo pi = (MethodInfo)tg[2];

            // ① 三个靶的形状
            if (S062IlScan.CodeSize(sel) != SelectCodeSize || S062IlScan.CountInstructions(sel) != SelectInsns)
                return "G3416锚点失败：TrySelectRandomIncident 形状已变（codeSize=" + S062IlScan.CodeSize(sel) +
                       " insns=" + S062IlScan.CountInstructions(sel) + "），要求 " + SelectCodeSize + "/" +
                       SelectInsns + "，必须 Block。";
            if (S062IlScan.CodeSize(fin) != ChanceFinalCodeSize || S062IlScan.CountInstructions(fin) != ChanceFinalInsns)
                return "G3416锚点失败：IncidentChanceFinal 形状已变（codeSize=" + S062IlScan.CodeSize(fin) +
                       " insns=" + S062IlScan.CountInstructions(fin) + "），要求 " + ChanceFinalCodeSize + "/" +
                       ChanceFinalInsns + "，必须 Block。";
            if (S062IlScan.CountInstructions(pi) != PopulationIntentInsns)
                return "G3416锚点失败：get_PopulationIntent 形状已变（insns=" +
                       S062IlScan.CountInstructions(pi) + "），要求 " + PopulationIntentInsns + "，必须 Block。";

            // ② 抽签必须仍然只有一次（它在方法体里、每次选择一次，本模块不得改变它）
            int nChance = S062IlScan.CountCall(sel, "Chance", "Rand");
            if (nChance != 1)
                return "G3416锚点失败：TrySelectRandomIncident 内 Rand::Chance 命中=" + nChance +
                       "，要求 1（唯一抽签），必须 Block。";

            // ③ 权重选择器调用恰好 3 处（三次 fallback 的形状）
            int nSel = S062IlScan.CountCall(sel, "RandomElementByWeightWithFallback", "GenCollection");
            if (nSel != 3)
                return "G3416锚点失败：TrySelectRandomIncident 内 RandomElementByWeightWithFallback 命中=" +
                       nSel + "，要求 3（两批 + 全量 fallback），必须 Block。";

            // ④ 四因子调用各恰好 1 处（因子结构变了，记忆的等价性前提就不成立）
            if (S062IlScan.CountCall(fin, "get_BaseChanceThisGame", "IncidentWorker") != 1)
                return "G3416锚点失败：IncidentChanceFinal 内 get_BaseChanceThisGame ≠1，必须 Block。";
            if (S062IlScan.CountCall(fin, "IncidentChanceFactor_CurrentPopulation", "StorytellerComp") != 1)
                return "G3416锚点失败：IncidentChanceFinal 内 IncidentChanceFactor_CurrentPopulation ≠1，必须 Block。";
            if (S062IlScan.CountCall(fin, "IncidentChanceFactor_PopulationIntent", "StorytellerComp") != 1)
                return "G3416锚点失败：IncidentChanceFinal 内 IncidentChanceFactor_PopulationIntent ≠1，必须 Block。";
            if (S062IlScan.CountCall(fin, "ChanceFactorNow", "IncidentWorker") != 1)
                return "G3416锚点失败：IncidentChanceFinal 内 ChanceFactorNow ≠1，必须 Block。";

            // ⑤ ⑤ 号因子仍走 get_PopulationIntent
            MethodInfo pif = AccessTools.Method(typeof(StorytellerComp), "IncidentChanceFactor_PopulationIntent",
                new Type[] { typeof(IncidentDef) });
            if (pif == null)
                return "G3416锚点失败：IncidentChanceFactor_PopulationIntent 解析不到，必须 Block。";
            if (S062IlScan.CodeSize(pif) != IntentFactorCodeSize ||
                S062IlScan.CountInstructions(pif) != IntentFactorInsns)
                return "G3416锚点失败：IncidentChanceFactor_PopulationIntent 形状已变（codeSize=" +
                       S062IlScan.CodeSize(pif) + " insns=" + S062IlScan.CountInstructions(pif) + "），要求 " +
                       IntentFactorCodeSize + "/" + IntentFactorInsns + "，必须 Block。";
            if (S062IlScan.CountCall(pif, "get_PopulationIntent", "StorytellerUtilityPopulation") != 1)
                return "G3416锚点失败：IncidentChanceFactor_PopulationIntent 内 get_PopulationIntent ≠1，必须 Block。";

            // ⑥ 全程序集三个同名方法都无派生类覆写（否则本补丁会挂在没人走的基类上）
            int nSel2 = 0, nFin = 0, nPi = 0;
            try
            {
                Type[] ts = typeof(StorytellerComp).Assembly.GetTypes();
                for (int i = 0; i < ts.Length; i++)
                {
                    Type tt = ts[i];
                    if (tt == null) continue;
                    MethodInfo[] ms = tt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                    {
                        if (ms[j].Name == "TrySelectRandomIncident") nSel2++;
                        else if (ms[j].Name == "IncidentChanceFinal") nFin++;
                        else if (ms[j].Name == "get_PopulationIntent") nPi++;
                    }
                }
            }
            catch (Exception) { return "G3416锚点失败：枚举程序集类型失败，无法确认无覆写，必须 Block。"; }
            if (nSel2 != 1 || nFin != 1 || nPi != 1)
                return "G3416锚点失败：全程序集同名方法数 TrySelectRandomIncident=" + nSel2 +
                       " / IncidentChanceFinal=" + nFin + " / get_PopulationIntent=" + nPi +
                       "，要求各 1（出现覆写则本补丁会挂在没人走的基类上），必须 Block。";

            // ⑦ 合成成员负对照
            if (AccessTools.Method(typeof(StorytellerComp), SyntheticMember, new Type[0]) != null)
                return "G3416锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            WeightMemo.Clear();
            scopeOpen = false;
            intentKnown = false;
            intentValue = 0f;
        }

        public static string Diagnostics()
        {
            return "G3416 事件权重链按选择窗口记忆化：受理=" + served + "，命中=" + hits +
                   "，未命中=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }

        public static string Report()
        {
            return "G3416 served=" + served + "hits=" + hits + "misses=" + misses + "faults=" + faults + "blockedPath=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
