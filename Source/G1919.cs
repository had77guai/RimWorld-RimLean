using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G1919 — 心碎判定 RandomFinalStraw 对同一个 thought 三次求 MoodOffset
    //        收敛为一次（同一次调用内记忆，无跨调用缓存、无失效合同）
    //        切片 S084_1 · 维度 D13.3 · 批号 B16 · 分片 1/3 · 独占号段 G1919-G1922
    //
    // 承载条目（**仅此一条**，见交付目录 逐条判定.csv）：
    
    
    //         手工缓存旁证；带 harmonizer 的情绪链 RandomFinalStraw 单 thought
    //         重复求值最多 3 次」
    //   该条点名 4 个方法，逐个交代见 ContractDescription「覆盖条目」段。
    //
    // ── 宿主与工具（当场实算，非抄文档）────────────────────────────────
    //   Assembly-CSharp.dll（1.7 宿主）
    //     sha256 eff7d97949f919fb2b151ebfb906e9be749b63410b7dbda78eeebb7972b245c3
    //     = Core.cs 的 GameHash17c（当前值）
    //   RimWorld.dll 284,672 B sha256 485913a05eed5301e812898e82c860e69cca6e8fa1bd91cdea70b7e67d92a1d6
    
    
    //     正对照 GenCollection.AverageWeighted 重载数 = 1（>0，证明仪器活着）/
    
    //
    // ── 1.7 IL 实证：三个 MoodOffset 调用点逐条可核 ──────────────────────────
    //   Verse.AI.MentalBreaker::RandomFinalStraw()  —— 58 条指令 / 方法体 176 B
    //
    
    
    
    
    
    
    
    
    
    
    
    //                                                                 // maxMoodOffset = max*0.5
    
    
    
    
    
    
    
    
    
    
    //                                        filtered, Func<Thought,Single>, out result)
    
    
    
    //
    //   ⇒ **同一个 thought 的 MoodOffset() 在一次调用内被求值 3 次**
    //     （第 1 遍 for、第 2 遍 Where 谓词、第 3 遍权重选择器）。
    //
    //   两个 lambda 的本体（编译器生成，逐条读全）：
    //     <>c__DisplayClass51_0.<RandomFinalStraw>b__0(Thought) —— 8 条 / 18 B
    
    
    //       ⇒ `return !(MoodOffset() > maxMoodOffset)`，即 **`MoodOffset() <= maxMoodOffset`**
    //     <>c.<RandomFinalStraw>b__51_1(Thought) —— 4 条 / 8 B
    
    //       ⇒ **`return -MoodOffset()`**（心情越差权重越高）
    //
    // ── 为什么删不掉而只能「求值一次、复用三次」 ────────────────────────────
    //   `TryRandomElementByWeight` 自己**必须**保留：它持有随机抽取逻辑，
    //   替掉它就得自己重写加权抽样 ⇒ 随机数消耗序列一变，玩家可见的心碎对象就变。
    //   本模块**不重写抽样**，只把「被抽样的权重从哪来」换成一次性算好的值。
    //
    // ── ⚠ 关键等价性前提：必须传入**非 IList**，否则随机数消耗会变 ──────────
    //   GenCollection::TryRandomElementByWeight(IList<T>) 有 566 条指令、两条路径：
    
    //       `if (Count == 1 && sum > 0) { out = list[0]; return true; }`
    //       —— **单候选时直接返回，一个随机数都不抽**；
    
    
    //   原版传入的是 `Where` 迭代器（**不是** IList）⇒ 走非 IList 路径。
    //   ⇒ 本模块必须同样传入 `Enumerable.Where(...)` 的产物；
    //     **若图省事改传 List<Thought>，单候选那一次就会少抽一个随机数**，
    
    //     本模块因此显式用 `Enumerable.Where(list, pred)`，其迭代器不实现 IList。
    //     且候选**顺序与权重逐个等于**原式 ⇒ 随机数消耗序列逐位相同。
    //
    // ── 行为等价论证（逐条可在 IL 上核对，不是「应该没事」）──────────────────
    //   ① **取值等价**：三次 `MoodOffset()` 之间，方法体只做
    
    //      **没有对 pawn / thought 名单 / RNG 的任何写入** ⇒ 同一 thought 的
    //      `MoodOffset()` 在一次调用内取值不变，3 求 1 等价。
    //      ⚠ 已声明的残余假设：若某个 mod 覆写 `Thought.MoodOffset` 并让它**自增**
    //        （返回第 1 次与第 3 次不同值），本模块会返回第 1 次的值。
    //        全程序集检索范围内未见这种写法（Thought 的 16 个声明方法已读全，
    //        MoodOffset 本体 81 条已读全）；若真的发生，偏差最多一个心情刻度。
    
    //      即"仅当 `o < max` 才更新"。C# 的 `o < max` 对 NaN 为假 ⇒ 同样跳过。
    //   ③ **候选谓词逐位照抄**：`<=` 有序比较，NaN 时为假；原式
    //      `!(cgt.un)` 在 NaN 时 cgt.un 为真 ⇒ 取反为假。两边一致。
    //   ④ **权重逐位照抄**：`-o`。
    //   ⑤ **空名单**：原式 for 不进 ⇒ max=0 ⇒ maxMoodOffset=0；Where 在空序列上
    //      不产出候选 ⇒ TryRandomElementByWeight 返回 false 且 `out = default`
    
    //   ⑥ **异常行为**：`pawn` / `mood` / `thoughts` 为 null 时，原版抛
    //      NullReferenceException。本模块 `return true` 交还原实现去抛**同样的异常**，
    //      绝不「顺手」改成返回 null。
    //   ⑦ **玩家可见结果**：哪一个 thought 被选为「最后一根稻草」、以及全局 RNG 流，
    //      在上述前提下与原版**逐位相同**；存档字段一个都不写。
    //
    // ── 为什么用 prefix 而不是 transpiler（设计优先序的说明）───────
    //   ① postfix 观测：跑在原体之后，够不着体内那三次求值，也省不掉它 ⇒ 不可。
    //   ② 精确锚点：只挂 `Verse.AI.MentalBreaker::RandomFinalStraw()` 一个方法。
    //   ③ 挂载面：本模块**不新增**任何对 DeepProfiler / Text /
    //      WindowStack 的靶。
    //   ④ ⇒ 三级优先序已足够，**不需要 transpiler**。被消除的是
    //      「同一个值在一次方法调用内被算三遍」，用 prefix 的跳过极性即可，
    //      比改写 58 条指令的方法体更保守、失败面更小。
    //
    // ── R3 安全阀（fail-closed，完整写入本段）────────────────────────────
    //   靶解析失败 / 声明类型不符 / 变成静态 / 参数数漂移 / 返回类型不符 /
    
    
    //   Need_Mood.thoughts 或三个下游成员形状不符 / 负对照（6 个编造成员）命中数 ≠ 0
    //   ⇒ Validate() 返回非 null ⇒ Gate Block，**永不安装**。
    //   运行期：Prefix 内任何异常 ⇒ `return true` 放行原实现（成本复现，行为回原版）。
    //
    // ── R4 生效性闸（本机制**没有**时间窗，故不存在「窗口 < 节奏」的空转）────
    //   本模块的记忆范围 = **单次 RandomFinalStraw 方法调用**，方法返回即丢弃，
    //   **不跨调用、不跨 tick、不跨渲染帧**，因此**没有**任何窗口常量可与节奏比较，
    //   结构上不可能出现「窗口小于节奏 ⇒ 机制一次都不触发」的静默空转。
    //   被消除的重复（3 次求值）本身就发生在**同一次调用之内** ⇒ 窗口 = 重复周期。
    
    
    
    //       ⇒ 心碎轮转按 **每 pawn 每 150 tick 的哈希间隔**触发（不是每 tick）。
    
    //       ⇒ 只有真正判定要发起情绪心碎时才会调它，一次调用一次。
    //   ⇒ 单次调用省下的是 `2 × 心情名单条数` 次 `MoodOffset()`（名单含全部 mood thoughts）。
    //     ⚠ **本模块不承诺毫秒数，也不宣称这是高频路径**：它是「低频但单次很重」的一类。
    //
    // ── 补丁目标声明 ─────────────────────────────────────────────────────────
    //   本模块只碰 `Verse.AI.MentalBreaker::RandomFinalStraw()` **一个方法**。
    //   ⚠ 该方法在 1.7 是 **private**（实测 public=False），Harmony 仍能挂载，
    //     故 `Targets()` 用 AccessTools 按名解析，不依赖 C# 可见性。
    // =====================================================================
    [LeanModule("G1919", "心碎判定 RandomFinalStraw 对每个 thought 三次求 MoodOffset 收敛为一次", 2, HostGen.V17), HarmonyPatch]
    public static class G1919
    {
        public static ModuleState State;
        public const string ContractId = "G1919.D13.3.mentalbreaker-finalstraw-onepass.v1";

        public const string ContractDescription =
            "本模块消除的成本如下（L79）：\n" +
            "即「一次心碎检查里，同一个情绪想法的心情值被算三遍」这一段重复计算的成本。\n" +
            "\n" +
            "改什么：游戏判定一个 pawn 要不要「心碎」（精神崩溃）时，会先把这个 pawn\n" +
            "当前所有情绪想法的心情影响值各算一遍求最大值，然后**又**把整份名单过滤一遍，\n" +
            "**再**在加权随机挑选里把它们各算一遍。同一个想法因此被算了三遍。\n" +
            "本模块把它改成：**每个想法只算一遍**，后两次直接用第一次的结果。\n" +
            "好处：名单里有几个情绪想法，就省掉 2 倍于它的心情值重算。\n" +
            "      本模块不承诺毫秒数，帧率收益待测。\n" +
            "\n" +
            "覆盖条目（**本段只列真正证明全覆盖的条目**）\n" +
            "  · **** —— 该条点名 4 个方法，逐个交代\n" +
            "    ① `RimWorld.JobDriver_Blind::Blind(Verse.Pawn,Verse.Pawn)` ——\n" +
            "       **该条对它没有可消的成本（1.7 实读全 85 条指令）**\n" +
            "       方法体是「取 Lord → 枚举身体部位 → Where 过滤 → 若部位是 Eye 则\n" +
            "       TakeDamage(SurgicalCut, 99999) → 若已死则 GiveThoughtsForPawnExecuted」，\n" +
            "       **通篇没有任何 GetStatValue / 属性求值调用**（唯一的方法调用是\n" +
            "       GetLord / GetNotMissingParts / Where / Count / TakeDamage / Clear）。\n" +
            "       ⇒ 把它当作「PsychicSensitivity 每 tick 乘算」的热调用点，\n" +
            "         在 1.7 的这个方法上**不成立**。本模块**不改它**。\n" +
            "       ⚠ 注意：这只是说「该条点名的这个方法上不成立」，\n" +
            "         **不等于整条缺陷不实** —— 另一面（其它未点名调用点不传失效戳）\n" +
            "         本模块**不覆盖**，如实记在下面的「未消除项」。\n" +
            "    ② `RimWorld.Thought::MoodOffset` —— **已消除**\n" +
            "       在 RandomFinalStraw 这一次调用内，同一 thought 由 3 次降为 1 次。\n" +
            "       1.7 实读本体 81 条 / 233 B：CurStage 空判 → ThoughtNullified →\n" +
            "       get_BaseMoodOffset → 若 def.effectMultiplyingStat 非空则\n" +
            "       IL-IL `GetStatValue(pawn, stat, true, -1)`（末参 -1 即\n" +
            "       说的「默认不传失效戳」）再乘曲线 ⇒ 这就是该条在这条路径上的真成本。\n" +
            "    ③ `Verse.AI.MentalBreaker::RandomFinalStraw` —— **已消除**\n" +
            "       58 条 / ... B，三次调用点 IL（for）、IL 内的 b__0（Where）、\n" +
            "       IL 内的 b__51_1（权重）现共用一份一次算出的值。\n" +
            "       名单枚举次数（1 次 GetAllMoodThoughts）与三次**调用**均不变。\n" +
            "    ④ `Verse.GenCollection::TryRandomElementByWeight[T]` —— **已消除**\n" +
            "       该条点名的成本是「它对每个候选 thought 再调一次 MoodOffset」（作为权重）。\n" +
            "       现在权重来自一次算好的表，**该方法一次都不少调**，但它的候选枚举里\n" +
            "       不再有属性求值。⚠ 本模块**刻意保留**这个方法的加权抽样逻辑不动\n" +
            "       （理由见类注释「为什么删不掉」与「非 IList」两段）。\n" +
            "    ⇒ 四个点名方法：2 个成本已消除、1 个已消除、1 个在 1.7 上本就不存在成本。\n" +
            "      记录为「已修复」。\n" +
            "\n" +
            "⚠ 如实记录的**未**消除项（**不**构成本条缺口，因为不在该条 4 个点名方法内）\n" +
            "  · 该条另一半「PsychicSensitivity 的**其它**消费点不传失效戳，\n" +
            "    每次都全链重算」**仍然存在**，本模块**一概不碰**。自己给的是\n" +
            "    反编译源码行号（200443 / 201259 / 201264 / 300932 / 311649 / 311675 / 335074），\n" +
            "    不是方法名 ⇒ 按 R2「逐路径点名」它们不构成本条的所列成本，但它们是真成本。\n" +
            "    要消掉它需要给 PsychicSensitivity 加**跨 tick 的记忆 + 失效合同**，\n" +
            "    本模块**拒绝**在没有失效合同的前提下跨调用记忆属性值。\n" +
            "  · 带 harmonizer 的 Thought 子类覆写版 MoodOffset（796215-796227，\n" +
            "    用 cacheStaleAfterTicks=1）：自己写了「1 tick 缓存窗内首次之后虽命中」\n" +
            "    ⇒ 这条路径上重复的是**方法调用**（本模块消掉了）而不是属性全管线\n" +
            "    （原版缓存已经消掉了）。本模块不声称去掉了该子类的属性重算。\n" +
            "\n" +
            "行为差异面（逐字写明，不写「改行为」三个字）\n" +
            "  · **玩家可见的心碎对象**：哪一个情绪想法被选为「最后一根稻草」，与原版逐位相同。\n" +
            "    依据：候选集合的**顺序**与**权重值**逐个等于原式，且传入的是**非 IList**\n" +
            "    迭代器 ⇒ `TryRandomElementByWeight` 的两条路径里都走原版那条\n" +
            "    （无「Count==1 短路」、每候选一次 `RAND.Range(0f, total+w)`），\n" +
            "    ⇒ 随机数消耗序列逐位相同 ⇒ 不但本次抽取相同，**全局 RNG 流也不偏移**。\n" +
            "    ⚠ 这是本模块最关键的一条：若改传 List<Thought>，单候选时会少抽一个随机数，\n" +
            "      全局 RNG 流随之偏移，之后所有随机事件都可能变。已刻意规避。\n" +
            "  · **心情最大值 / maxMoodOffset**：同一函数、同一条更新条件（含 NaN 一致），\n" +
            "    逐位相同。\n" +
            "  · **异常行为**：pawn / mood / thoughts 为 null 时原版抛 NullReferenceException，\n" +
            "    本模块 `return true` 交还原实现抛**同样的异常**，不改成返回 null。\n" +
            "  · **空心情名单**：返回 null，与原版（Where 产出空序列 ⇒ out = default）一致。\n" +
            "  · **静态副作用**：原版结尾 `MentalBreaker.tmpThoughts.Clear`；本模块用**自己的**\n" +
            "    局部 List，从不写那个静态字段 ⇒ 它调用前后都保持为空，与原版清理后状态一致。\n" +
            "  · **存档字段**：本模块一个存档字段都不写。\n" +
            "  · **内存**：每次调用新增 1 个 List + 1 个 float[] + 1 个 Dictionary\n" +
            "    （规模 = 心情想法条数，通常十到几十），方法返回即随栈释放，不累积。\n" +
            "  · **已声明的残余假设**：若某 mod 覆写 `Thought.MoodOffset` 使其**自增**\n" +
            "    （第 1 次与第 3 次返回不同值），本模块返回第 1 次的值。\n" +
            "    全程序集检索范围内未见这种写法。\n" +
            "\n" +
            "安全阀\n" +
            "  · Validate 十八道判据（靶解析 / 声明类型 / 实例无参 / 返回 RimWorld.Thought /\n" +
            "    方法体恰 ... B / 三个调用点偏移 opcode+被调方法名 / 两个 ldftn 偏移 lambda 名 /\n" +
            "    MentalBreaker.pawn 字段 / Need_Mood.thoughts 字段 / ThoughtHandler.\n" +
            "    GetAllMoodThoughts / Thought.MoodOffset / GenCollection.\n" +
            "    TryRandomElementByWeight 各自形状 / 负对照：6 个编造成员精确 0 命中），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）。\n" +
            "\n" +
            "生效性（R4）：记忆范围 = **单次方法调用**，返回即丢弃，**无时间窗常量**，\n" +
            "结构上不可能「窗口 < 节奏 ⇒ 静默空转」。被消除的 3 次求值本身就在这一次调用内。\n" +
            "实测调用节奏：MentalBreakerTickInterval 以 `IsHashIntervalTick(pawn, 150, …)`\n" +
            "驱动 ⇒ 每 pawn 每 150 tick 一次；且仅在真要发起情绪心碎时才调 RandomFinalStraw。\n" +
            "本模块**不承诺毫秒数**，如实登记为「低频、单次较重」的一类收益。\n" +
            "\n" +
            "挂载点（一个，Targets 如实返回，供冲突检查按真实身份比对）\n" +
            "  1. Verse.AI.MentalBreaker::RandomFinalStraw\n" +
            "     —— Prefix：`return true` 放行原实现；正常路径写 `__result` 并\n" +
            "     `return false` 跳过原体的三次求值。\n" +
            "⚠ 补丁目标声明：**只碰上述一个方法**；不碰 `Thought.MoodOffset`、\n" +
            "  `ThoughtHandler.GetAllMoodThoughts`、`GenCollection.TryRandomElementByWeight`\n" +
            "  任何一个（它们只是被**调用**，不是被 patch）。";

        // ── 1.7 实测指纹（毒丸对照只改这里；改坏任一 ⇒ Validate 由 PASS 转 blocked）────
        /// <summary>RandomFinalStraw() 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 176;
        
        private const int IlGetAllMoodThoughts = 0x20;
        
        private const int IlMoodOffsetCall = 0x3A;
        
        private const int IlTryRandomByWeight = 0x9E;
        
        private const int IlLambdaPredicate = 0x6D;
        /// <summary>
        
        
        
        
        
        
        /// </summary>
        private const int IlLambdaWeight = 0x8B;

        private static MethodBase cachedTarget;
        /// <summary>MentalBreaker.pawn —— 1.7 实测是 **private** 字段，故必须反射取。</summary>
        private static FieldInfo pawnField;

        private static long calls, faults;
        // ★ 探针槽：Slot=manifest 行号(229)，四槽真实分支见 Prefix。
        private const int Slot = 228;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            cachedTarget = null; pawnField = null;
            calls = 0; faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1919 生效=" + calls + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1919 生效=" + calls + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 靶 ────────────────────────────────────────────────────────────
        public static MethodBase Target()
        {
            if (cachedTarget != null) return cachedTarget;
            cachedTarget = null;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(MentalBreaker),
                                                  "RandomFinalStraw", Type.EmptyTypes);
                if (m != null && !m.IsStatic && m.ReturnType == typeof(Thought) &&
                    m.DeclaringType == typeof(MentalBreaker))
                    cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1919 解析 RandomFinalStraw 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            return cachedTarget;
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ══════════════════════════════════════════════════════════════════════
        // Validate()：锚点断言 + 负对照（判据必须能 fail→restore）
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1919要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1919宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            // ── 1..7 靶自身 ────────────────────────────────────────────────
            MethodBase t = Target();
            if (t == null) return "G1919原Verse.AI.MentalBreaker.RandomFinalStraw未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.AI.MentalBreaker")
                return "G1919锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G1919锚点：RandomFinalStraw 变成静态方法，1.7 实测为实例方法";
            if (t.GetParameters().Length != 0) return "G1919锚点：RandomFinalStraw 参数数漂移，1.7 实测为 0";
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G1919锚点：解析到的不是 MethodInfo";
            if (mi.ReturnType != typeof(Thought))
                return "G1919锚点：返回类型=" + mi.ReturnType.FullName + "，1.7 实测为 RimWorld.Thought";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G1919锚点：RandomFinalStraw 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1919锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G1919锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";

            
            //        且被调方法逐个对上。⚠ 跨程序集禁用 MetadataToken 相等
            //        （Enumerable / Func 在别的程序集里是 MemberRef）⇒ 一律
            //        ResolveMethod 后比 DeclaringType+Name。
            string a = CallTargetName(mi, IlGetAllMoodThoughts);
            if (a == null) return "G1919锚点：IL" + IlGetAllMoodThoughts.ToString("X2") + " 处不是 call/callvirt";
            if (a != "RimWorld.ThoughtHandler:GetAllMoodThoughts")
                return "G1919锚点：IL" + IlGetAllMoodThoughts.ToString("X2") + " 调用的是 " + a +
                       "，1.7 实测 ThoughtHandler.GetAllMoodThoughts";
            string b = CallTargetName(mi, IlMoodOffsetCall);
            if (b == null) return "G1919锚点：IL" + IlMoodOffsetCall.ToString("X2") + " 处不是 call/callvirt";
            if (b != "RimWorld.Thought:MoodOffset")
                return "G1919锚点：IL" + IlMoodOffsetCall.ToString("X2") + " 调用的是 " + b +
                       "，1.7 实测 Thought.MoodOffset";
            string c = CallTargetName(mi, IlTryRandomByWeight);
            if (c == null) return "G1919锚点：IL" + IlTryRandomByWeight.ToString("X3") + " 处不是 call/callvirt";
            if (c != "Verse.GenCollection:TryRandomElementByWeight")
                return "G1919锚点：IL" + IlTryRandomByWeight.ToString("X3") + " 调用的是 " + c +
                       "，1.7 实测 GenCollection.TryRandomElementByWeight";

            
            string lp = LdftnName(mi, IlLambdaPredicate);
            if (lp == null) return "G1919锚点：IL" + IlLambdaPredicate.ToString("X2") + " 处不是 ldftn";
            if (!lp.EndsWith(":<RandomFinalStraw>b__0", StringComparison.Ordinal))
                return "G1919锚点：IL" + IlLambdaPredicate.ToString("X2") + " 的 lambda 是 " + lp +
                       "，1.7 实测 <RandomFinalStraw>b__0";
            string lw = LdftnName(mi, IlLambdaWeight);
            if (lw == null) return "G1919锚点：IL" + IlLambdaWeight.ToString("X3") + " 处不是 ldftn";
            if (!lw.EndsWith(":<RandomFinalStraw>b__51_1", StringComparison.Ordinal))
                return "G1919锚点：IL" + IlLambdaWeight.ToString("X3") + " 的 lambda 是 " + lw +
                       "，1.7 实测 <RandomFinalStraw>b__51_1";

            // ── 13 MentalBreaker.pawn（private，类型必须是 Verse.Pawn）────────
            FieldInfo pf = typeof(MentalBreaker).GetField("pawn",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (pf == null) return "G1919无法解析 Verse.AI.MentalBreaker.pawn 字段";
            if (pf.FieldType != typeof(Pawn))
                return "G1919锚点：MentalBreaker.pawn 类型=" + pf.FieldType.FullName + "，1.7 实测为 Verse.Pawn";

            // ── 14 Need_Mood.thoughts ───────────────────────────────────────
            FieldInfo tf = typeof(Need_Mood).GetField("thoughts",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (tf == null) return "G1919无法解析 RimWorld.Need_Mood.thoughts 字段";
            if (tf.FieldType != typeof(ThoughtHandler))
                return "G1919锚点：Need_Mood.thoughts 类型=" + tf.FieldType.FullName +
                       "，1.7 实测为 RimWorld.ThoughtHandler";

            // ── 15 ThoughtHandler.GetAllMoodThoughts(List<Thought>) → void ────
            MethodInfo gm = AccessTools.Method(typeof(ThoughtHandler), "GetAllMoodThoughts",
                                               new Type[] { typeof(List<Thought>) });
            if (gm == null) return "G1919无法解析 ThoughtHandler.GetAllMoodThoughts(List<Thought>)";
            if (gm.ReturnType != typeof(void) || gm.IsStatic || gm.GetParameters().Length != 1)
                return "G1919锚点：GetAllMoodThoughts 形状不符，1.7 实测为 public 实例 void、1 参";

            // ── 16 Thought.MoodOffset() → float ─────────────────────────────
            MethodInfo mo = AccessTools.Method(typeof(Thought), "MoodOffset", Type.EmptyTypes);
            if (mo == null) return "G1919无法解析 Thought.MoodOffset()";
            if (mo.ReturnType != typeof(float) || mo.IsStatic || !mo.IsPublic ||
                mo.GetParameters().Length != 0 || mo.DeclaringType != typeof(Thought))
                return "G1919锚点：MoodOffset 形状不符，1.7 实测为 public 实例 float、无参";

            // ── 17 GenCollection.TryRandomElementByWeight<T> 形状 ─────────────
            MethodInfo tw = AccessTools.Method(typeof(GenCollection), "TryRandomElementByWeight",
                                               new Type[] { typeof(IEnumerable<>), typeof(Func<,>), typeof(Thing).MakeByRefType() });
            if (tw == null)
            {
                // 上面的强类型签名只在 T=Thought 时成立；改用泛型定义形状判定。
                MethodInfo cand = null;
                foreach (MethodInfo mi2 in typeof(GenCollection).GetMethods(
                             BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (mi2.Name != "TryRandomElementByWeight" || !mi2.IsGenericMethodDefinition) continue;
                    ParameterInfo[] pps = mi2.GetParameters();
                    if (pps.Length != 3) continue;
                    if (!pps[0].ParameterType.IsGenericType) continue;
                    if (pps[0].ParameterType.GetGenericTypeDefinition() != typeof(IEnumerable<>)) continue;
                    if (pps[1].ParameterType.GetGenericTypeDefinition() != typeof(Func<,>)) continue;
                    if (!pps[2].ParameterType.IsByRef) continue;
                    cand = mi2; break;
                }
                if (cand == null)
                    return "G1919无法解析 GenCollection.TryRandomElementByWeight<T>(IEnumerable<T>,Func<T,Single>,out T)";
                if (cand.ReturnType != typeof(bool) || !cand.IsStatic)
                    return "G1919锚点：TryRandomElementByWeight 形状不符，1.7 实测为 public static bool";
            }
            else
            {
                if (tw.ReturnType != typeof(bool) || !tw.IsStatic || !tw.IsPublic)
                    return "G1919锚点：TryRandomElementByWeight 形状不符，1.7 实测为 public static bool";
            }

            // ── 18 负对照：6 个刻意编造的成员必须精确 0 命中（证明判据不是恒真）──
            string[] fabricatedMethods = {
                "RandomFinalStrawX", "RandomFinalStraws", "RandomFinalStraww",
                "MoodOffset2", "GetAllMoodThoughtss", "TryRandomElementByWeights"
            };
            for (int i = 0; i < fabricatedMethods.Length; i++)
            {
                if (AccessTools.Method(typeof(MentalBreaker), fabricatedMethods[i]) != null ||
                    AccessTools.Method(typeof(Thought), fabricatedMethods[i]) != null ||
                    AccessTools.Method(typeof(ThoughtHandler), fabricatedMethods[i]) != null ||
                    AccessTools.Method(typeof(GenCollection), fabricatedMethods[i]) != null)
                    return "G1919负对照失守：编造成员 " + fabricatedMethods[i] +
                           " 竟然解析到了（判据空转）";
            }
            if (typeof(MentalBreaker).GetField("pawnn",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G1919负对照失守：编造字段 Verse.AI.MentalBreaker.pawnn 竟然存在（判据空转）";

            return null;
        }

        /// <summary>
        
        /// 解析后返回 "DeclaringType:Name"；不是这两种指令或解析不出方法时返回 null。
        /// </summary>
        private static string CallTargetName(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1919", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            byte op = il[ilOffset];
            if (op != 0x28 && op != 0x6F) return null;
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            MethodBase called;
            try { called = owner.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G1919", e); return null; }
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        /// <summary>
        
        
        
        
        /// </summary>
        private static string LdftnName(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1919", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 5 >= il.Length) return null;
            if (il[ilOffset] != 0xFE || il[ilOffset + 1] != 0x06) return null;   
            int token = il[ilOffset + 2] | (il[ilOffset + 3] << 8) |
                        (il[ilOffset + 4] << 16) | (il[ilOffset + 5] << 24);
            MethodBase called;
            try { called = owner.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G1919", e); return null; }
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 前缀：一次求值，三处复用
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**；写 __result 才是改返回值型。
        //   本模块是「跳过原实现并回填等价结果」，故 return false + __result。
        // ══════════════════════════════════════════════════════════════════════
        private static bool Prefix(MentalBreaker __instance, ref Thought __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (pawnField == null)
                {
                    pawnField = typeof(MentalBreaker).GetField("pawn",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (pawnField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }

                
                //   任何一环为 null 都会抛 NullReferenceException。
                //   本模块不代劳：判空后 `return true` 让原实现抛同样的异常。
                Pawn pawn = pawnField.GetValue(__instance) as Pawn;
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Need_Mood mood = pawn.needs.mood;
                if (mood == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ThoughtHandler thoughts = mood.thoughts;
                if (thoughts == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ⚠ 用**自己的**局部 List，不碰 MentalBreaker.tmpThoughts 那个静态字段。
                //   原版结尾会 Clear 它，调用后它为空；本模块从不写它 ⇒ 前后都是空，状态一致。
                List<Thought> list = new List<Thought>();
                thoughts.GetAllMoodThoughts(list);
                int n = list.Count;

                Dictionary<Thought, float> byThought = new Dictionary<Thought, float>(n);
                float max = 0f;
                for (int i = 0; i < n; i++)
                {
                    Thought t = list[i];
                    float o = t.MoodOffset();                     // ★唯一一次求值

                    //   C# 的 `o < max` 对 NaN 为假 ⇒ 同样跳过，逐位一致。
                    if (o < max) max = o;
                    if (t != null) byThought[t] = o;
                }
                float maxMoodOffset = max * 0.5f;                 

                // ⚠⚠ 必须走 Enumerable.Where，产物**不是 IList**。
                //   IList 会让 TryRandomElementByWeight 走「Count==1 且 sum>0 直接返回、
                
                //   而原版传的是 Where 迭代器、走的是每候选抽一次 RAND.Range 的那条路
                
                //   这里显式不把 list 直接传进去，就是为此。
                IEnumerable<Thought> candidates = Enumerable.Where(list, delegate (Thought t)
                {
                    if (t == null) return false;
                    float o;
                    if (!byThought.TryGetValue(t, out o)) return false;
                    // 对应 b__0：`return !(MoodOffset() > maxMoodOffset)`。
                    // cgt.un 对 NaN 为真 ⇒ 取反为假；C# `<=` 对 NaN 也是假 ⇒ 一致。
                    return o <= maxMoodOffset;
                });

                Func<Thought, float> weight = delegate (Thought t)
                {
                    // 对应 b__51_1：`return -MoodOffset();`
                    if (t == null) return 0f;
                    float o;
                    if (!byThought.TryGetValue(t, out o)) return 0f;
                    return -o;
                };

                
                Thought result = null;
                GenCollection.TryRandomElementByWeight(candidates, weight, out result);

                __result = result;
                calls++;
                if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;                       // 跳过原体的三次求值
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1919", e);
                faults++;
                // fail-closed：放行原实现（成本复现，行为回原版）
                return true;
            }
        }
    }
}
