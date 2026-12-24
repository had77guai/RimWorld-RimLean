// G8300 · StorytellerComp_RandomMain 类别回退 do-while 的「轮间不变量」记忆化

// 合同：G8300.D11.1.randommain-threatpoints-round-memo.v1
//

// 「StorytellerComp_RandomMain类别回退do-while循环每轮重掷类别（Props.categoryWeights.Where+RandomElementByWeight+
//   skipCategories线性Contains+每轮new List分配+LastThreatBigTick强制ThreatBig判定）并走完整DefaultThreatPointsNow+
//   UsableIncidentsInCategory+TrySelectRandomIncident链，某类别无可用事件时加入skip列表重来、最坏categoryWeights.Count轮
//   全价求值颗粒无收」
// 「MakeIntervalIncidents命中MTB后进入do-while（DCS:459283-459314）：每轮ChooseRandomCategory…→GenerateParms
//   （DefaultThreatPointsNow全价+randomPointsFactorRange，DCS:459326-459334/459328）→UsableIncidentsInCategory
//   （全def过滤+逐def CanFireNow，DCS:459304）→TrySelectRandomIncident（多遍权重枚举）；候选贫瘠时…每千tick完整走满多轮
//   「parms+全表过滤+权重求值」流水线且颗粒无收，是storyteller面单interval内最坏复杂度放大器（Randy型约5-8类别）」
//
// ⇒ do-while 的每一轮都用同一个 target 跑一遍 DefaultThreatPointsNow 的「全价求值」：
//   财富曲线求值 + 遍历全部玩家 pawn（逐 pawn 判 IsFreeColonist/IsAnimal/Faction/Downed/训练/战力/健康度/奴隶/年龄）
//   + 财富重算（World 目标还要遍历全部地图与商队）。这部分在轮与轮之间是逐位不变的常量：
//   轮与轮之间原版只做纯读（CanFireNow 是谓词、TrySelectRandomIncident 只掷骰），没有一次游戏 tick 推进、
//   没有一次世界写入 ⇒ 同一 target 的「确定性部分」在整轮 do-while 内逐位相同。
//   唯一逐轮变化的是 DefaultThreatPointsNow 尾部那次 IncidentPointsRandomFactorRange.RandomInRange() 的掷骰。
//
// ══ 二、机制（逐位等价的关键：RNG 流不动、确定性部分不动）══
// 1) 在 RandomMain 的迭代器状态机 MoveNext 里圈出「这一次 do-while」为作用域（ScopeEnter/ScopeExit），
//    作用域内宿主世界被证明是冻结的（无 tick 推进、无写入）。
// 2) 把 DefaultThreatPointsNow 体内的三处调用换成同宽的自有 helper：


//      add（= loc2 + loc3，紧邻 get_IncidentPointsRandomFactorRange 之前） → call G8300.SumPoints(float32,float32)
//    · 未命中缓存时三个 helper 原样调用宿主同名成员 ⇒ 结果与原版逐位相同。
//    · 命中缓存时：财富读返回占位 0f、pawn 枚举返回空序列、累加结果直接取缓存的确定性部分。
//      被跳过的三段（财富重算 / 全 pawn 列表重建 / 全 pawn 逐个求值）都不掷骰（逐条实读确认），
//      ⇒ 尾部那次 RandomInRange() 的掷骰次数与它在全局随机流中的位置完全不变。
//    · 而确定性部分（财富曲线 + pawn 累加）在作用域内逐位相同 ⇒ 每轮算出的 points 与原版逐位相同
//      ⇒ 选中哪个类别、哪个 def、points 多少，全部与原版一致。
// 3) 作用域的三个插桩点全部用稳定成员名锚定（不用任何编译生成字段名）：



//
// ══ 三、1.7 真 IL 实读（宿主 Assembly-CSharp.dll sha256 前16=11d7c9faf52be229 / 15,648,256 B，实测哈希由 Get-FileHash 取得）══

//       （其 opcode 表由 System.Reflection.Emit.OpCodes 反射生成 = CLR 权威表，226 条）。
//
// RimWorld.StorytellerUtility::DefaultThreatPointsNow(RimWorld.IIncidentTarget)











//   ⇒ 区间内零 Rand 调用（逐条实读：IsQuestLodger / IsFreeColonist / IsAnimal / OfPlayer / Downed /
//     CanAssignToTrain / AcceptanceReport / combatPower / ParentHolder / summaryHealth / IsSlaveOfColony /
//     RaceProps / ageTracker / SimpleCurve.Evaluate / Mathf.Lerp —— 无一掷骰）。
//
// RimWorld.StorytellerComp_RandomMain 的迭代器状态机 MoveNext（= MakeIntervalIncidents 的真实循环体）











//
// ══ 四、逐实现下钻：写点全集与被缓存表达式的全部实现 ══
// 本模块是纯读缓存，不写任何宿主字段：只写自己的静态槽（scopeDepth / cacheTarget / hasCached / cachedSum）。
// 被缓存的表达式只有一条：DefaultThreatPointsNow 内的「财富曲线 + 全 pawn 累加」。

//   · 它的全部输入 = target（Map / World / Caravan / Gravship 四种实现，只读，本模块不改写 target 的选取）。
//   · 写点全集 = 本模块静态槽 + 无。宿主写点 = 零。
//   · 缓存键覆盖全部影响面 = 作用域（一次 do-while）＋ target 引用（ReferenceEquals 比对）。
//     影响这个表达式的输入只有 target 的世界状态（财富 + pawn 集合）；作用域内二者被证明冻结 ⇒ 键充分。
//
// ══ 五、如实声明「未消除的部分」══
// 本模块只消掉 6 条点名路径里 DefaultThreatPointsNow 一条的轮间重复求值：
//   · ChooseRandomCategory 的 Where/闭包/线性 Contains/ThreatBig 强制判定：属 G1638 的既有覆盖面，本模块不碰（避免同靶第二套机制）。
//   · RandomElementByWeight：G1638 已把 ChooseRandomCategory 改走 IList 快路径；TrySelectRandomIncident 侧的
//     RandomElementByWeightWithFallback 由 G3416 承担。
//   · UsableIncidentsInCategory 两个重载：其「同一序列被枚举两遍」由 G3415 承担；每轮一次全 def 扫描本身不可消除
//     （每轮类别不同 ⇒ 过滤结果逐轮不同，缓存会失真）。
//   · TrySelectRandomIncident：其「权重链 2~3 遍重复求值」由 G3416 承担；其 PopulationIntent 读由 G8211 承担
//     （注意 G8211 当前未登记进 manifest / 未进 build-17.rsp，本模块不依赖它）。
//   · 本模块不改任何「哪个类别 / 哪个 def 被选中」的判定 ⇒ 事件分布零变化。
//
// ══ 六、兼容性 ══
//   · 原版 1.7 + 全 DLC：只改一个方法体内的三处 call 目标与另一个方法体里的三处 void 调用插入，不改签名、
//     不改可见性、不改控制流骨架、不写宿主字段 ⇒ 行为等价面为「不可观测差异 = 0」。
//   · 第三方 Mod 兼容：与本模块两个靶（DefaultThreatPointsNow 与 RandomMain 迭代器状态机）无同靶重叠。
//   · 自家模块：无任何已装模块挂这两个靶（G1638 挂 ChooseRandomCategory、G1650 挂 GlobalPointsMin、
//     G3415 挂 StorytellerComp::UsableIncidentsInCategory）⇒ 不需要新登记 CoexistExemption。
//
// ══ 七、R4 生效性闸 ══
//   本机制不含任何时间窗口 / 节奏门 / 计数门：作用域 = 一次 do-while 执行本身。
//   正常路径每次 do-while 都 ScopeEnter/ScopeExit 收口；循环体内抛异常时两处 ScopeExit 都不执行，
//   故 ScopeEnter 无条件失效残留缓存并归一深度、ScopeExit 改递减且总是清缓存，防陈旧缓存跨作用域复用（D0 类别6 修复）。
//   命中缓存当且仅当同一作用域内发生第 2 次及以后的
//   DefaultThreatPointsNow 调用（即点名的「某类别无可用事件 ⇒ 加 skip 列表重来」路径）。
//   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G8300", "RandomMain 类别回退 do-while：DefaultThreatPointsNow 的轮间确定性部分只算一次", 2, HostGen.V17)]
        public static class G8300
        {
            public static ModuleState State;
            private const int Slot = 492;
            public const string ContractId = "G8300.D11.1.randommain-threatpoints-round-memo.v1";

            public const string ContractDescription =
                "安全阀：Validate 在真 1.7 程序集上纯静态解码 DefaultThreatPointsNow（codeSize=614 / 195 条）与\n" +
                "  StorytellerComp_RandomMain 迭代器状态机 MoveNext（codeSize=402 / 141 条），逐条断言形态锚\n" +
                "  ① DefaultThreatPointsNow 内 get_PlayerWealthForStoryteller / get_PlayerPawnsForStoryteller 各恰好 1 处、\n" +
                "    get_IncidentPointsRandomFactorRange 恰好 1 处、且其前两条必须是 ldarg.0 + add（= 确定性部分的累加点）、\n" +
                "    三处改写点全部落在 try/finally 保护区之外（区间内 leave=1 / endfinally=1）、\n" +
                "    且区间内零 Rand 调用（唯一一次掷骰是 FloatRange::get_RandomInRange，命中数必须恰为 1）；\n" +
                "  ② MoveNext 内 newobj List<IncidentCategoryDef> 恰好 1 处、\n" +
                "    newobj FiringIncident 恰好 1 处、末条 ret 之前必须是 ldc.i4.0、MoveNext 零 EH 块、\n" +
                "    且回边 blt 的落点必须落在 newobj List 之后（保证 ScopeEnter 每轮只执行一次）；\n" +
                "  负对照：编造成员名 G8300_NOT_A_MEMBER_zzz 的命中数必须精确为 0；解码器 call 目标解析数必须 > 0。\n" +
                "  任一不符 ⇒ Validate 返回非 null ⇒ Gate Block、永不安装；转译器任何异常 ⇒ faults++ 且原样放行（绝不 return null）。\n" +
                "  打补丁期只判「宿主形态」，不查 State.Active / Gate.CanUse（Harmony 在 Patch 期调转译器，那时 Active 默认 false、\n" +
                "  CanUse 还要求主线程与审计代际 ⇒ 查了就恒放行 ⇒ 装成零效果的空补丁）。\n" +
                "本模块消除 D11.1 点名的 6 条路径中\n" +
                "  DefaultThreatPointsNow 一条在 do-while 轮间的重复全价求值\n" +
                "  逐字「每轮…GenerateParms（DefaultThreatPointsNow全价+randomPointsFactorRange，DCS:459326-459334/459328）…\n" +
                "  某类别无可用事件时加入skip列表重来、最坏categoryWeights.Count轮全价求值颗粒无收」\n" +
                "  ⇒ 每一轮都重跑一次「财富曲线求值 + 遍历全部玩家 pawn 逐个求值（+ World 目标的全部地图/商队财富重算）」。\n" +
                "  这段是轮间逐位不变的常量（轮间只做纯读 + 一次掷骰，无 tick 推进、无世界写入），\n" +
                "  唯一逐轮变化的是尾部 IncidentPointsRandomFactorRange.RandomInRange 那一次掷骰。\n" +
                "  机制：在 RandomMain 迭代器状态机 MoveNext 里圈出「这一次 do-while」为作用域（三个稳定成员名锚点），\n" +
                "  把 DefaultThreatPointsNow 体内三处调用换成同宽 helper（get_PlayerWealthForStoryteller → WealthForThreatPoints、\n" +
                "  get_PlayerPawnsForStoryteller → PawnsForThreatPoints、紧邻 get_IncidentPointsRandomFactorRange 的 add → SumPoints）；\n" +
                "  作用域内第 2 次及以后调用时，财富读与 pawn 枚举整段跳过、累加直接取缓存的确定性部分。\n" +
                "  逐位等价的关键：被跳过的三段（财富重算 / pawn 列表重建 / 全 pawn 逐个求值）逐条实读确认零掷骰，\n" +
                "  ⇒ 尾部 RandomInRange 的掷骰次数与全局随机流位置完全不变；确定性部分在作用域内逐位相同\n" +
                "  ⇒ 每轮算出的 points、选中的类别与 def 与原版逐位相同，事件分布零变化。\n" +
                "\n" +
                "  本模块覆盖其中 DefaultThreatPointsNow 一条的轮间重复求值。\n" +
                "    其余 5 条点名路径的覆盖归属（本模块不重复建设、不新建第二套机制）\n" +
                "      ChooseRandomCategory + RandomElementByWeight → G1638（既有覆盖面，本模块不碰该靶）；\n" +
                "      UsableIncidentsInCategory 两个重载的「同一序列枚举两遍」→ G3415；\n" +
                "      TrySelectRandomIncident 的「权重链 2~3 遍重复求值」→ G3416。\n" +
                "    每轮一次的全 def 扫描本身不可消除（每轮类别不同 ⇒ 过滤结果逐轮不同，缓存必失真）——如实记为固有残留。\n" +
                "补丁目标（transpiler，2 个靶）\n" +
                "  ① RimWorld.StorytellerUtility::DefaultThreatPointsNow(RimWorld.IIncidentTarget)（三处同宽 call 改写）；\n" +
                "  ② RimWorld.StorytellerComp_RandomMain 的迭代器状态机 MoveNext（三个 void 调用插入，不改控制流）。\n" +
                "  状态机类型不按名字取：按「实现 IEnumerable<FiringIncident> 且有 MoveNext 的嵌套类型」结构化解析，\n" +
                "    不用任何编译生成字段名/类型名做锚。";

            // ── 1.7 IL 实读指纹（实测，非抄文档）──
            private const int DtpnCodeSize = 614, DtpnInstrs = 195;
            private const int MoveCodeSize = 402, MoveInstrs = 141;
            private const string FakeMember = "G8300_NOT_A_MEMBER_zzz";
            private const string TargetType = "RimWorld.IIncidentTarget";
            private const string RandomMainType = "RimWorld.StorytellerComp_RandomMain";
            private const string CompType = "RimWorld.StorytellerComp";

            // ── 运行期作用域与缓存（只写自己这几个静态槽，宿主字段零写入）──
            private static int scopeDepth;
            private static IIncidentTarget cacheTarget;
            private static bool hasCached;
            private static float cachedSum;
            private static readonly Pawn[] EmptyPawns = new Pawn[0];

            private static long applied, appliedTp, appliedScope, skipped, faults, scopeEnters, scopeExits, cacheHits, sums;

            private static Type tRandomMain;
            private static MethodInfo mThreatPoints, mMoveNext;
            private static bool resolved;

            public static void Bind(ModuleState state) { State = state; }
            public static void Clear() { scopeDepth = 0; cacheTarget = null; hasCached = false; cachedSum = 0f; }

            // ══ 作用域插桩 ══
            public static void ScopeEnter()
            {
                scopeEnters++;
                // 无条件失效旧缓存并归一深度：上一作用域若在循环体内抛异常，ScopeExit 不执行，
                // scopeDepth/hasCached 会残留；下次进入必须按全新作用域重算，绝不复用残留缓存。
                
                scopeDepth = 1;
                cacheTarget = null; hasCached = false; cachedSum = 0f;
            }

            public static void ScopeExit()
            {
                scopeExits++;
                // 任何一次 Exit 都终结缓存有效性（成功路径两处 Exit 串行重复清缓存无副作用）。
                if (scopeDepth > 0) scopeDepth--;   // 递减收口：深度残留由下一次 ScopeEnter 无条件归一，缓存则在此恒清
                cacheTarget = null;
                hasCached = false;
                cachedSum = 0f;
            }

            // ══ DefaultThreatPointsNow 的三个同宽替身 ══
            public static float WealthForThreatPoints(IIncidentTarget target)
            {
                if (scopeDepth > 0)
                {
                    if (!ReferenceEquals(cacheTarget, target)) { cacheTarget = target; hasCached = false; }
                    if (hasCached)
                    {
                        // 命中：确定性部分已缓存 ⇒ 财富读与 pawn 遍历整段跳过。
                        // 被跳过的两段逐条实读确认零掷骰 ⇒ 全局随机流位置不变。
                        cacheHits++;
                        return 0f;             // 占位：loc1 只在「被跳过的 pawn 遍历」与「被替换的累加」里用到
                    }
                }
                return target.PlayerWealthForStoryteller;
            }

            public static IEnumerable<Pawn> PawnsForThreatPoints(IIncidentTarget target)
            {
                if (scopeDepth > 0 && hasCached && ReferenceEquals(cacheTarget, target))
                {
                    cacheHits++;
                    return EmptyPawns;           // 空序列 ⇒ foreach 体零次执行 ⇒ 逐 pawn 求值整段跳过
                }
                return target.PlayerPawnsForStoryteller;
            }

            public static float SumPoints(float a, float b)
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                sums++;
                float s = a + b;
                if (scopeDepth > 0)
                {
                    if (hasCached) { if (meter) ModuleProbe.Hit(Slot); return cachedSum; }   // 命中：返回缓存的确定性部分（本轮 a/b 是占位值，不用）
                    cachedSum = s; hasCached = true; if (meter) ModuleProbe.Miss(Slot);     // 未命中：记下确定性部分，供同一作用域的后续轮次复用
                }
                if (meter && scopeDepth <= 0) ModuleProbe.Miss(Slot);
                return s;
            }

            // ══ 目标解析 ══
            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                tRandomMain = AccessTools.TypeByName(RandomMainType);
                mThreatPoints = AccessTools.Method(typeof(StorytellerUtility), "DefaultThreatPointsNow",
                    new Type[] { typeof(IIncidentTarget) });
                if (tRandomMain == null) return;
                // 状态机类型：按结构解析（实现 IEnumerable<FiringIncident> 且有实例 MoveNext 的嵌套类型），
                // 不用编译生成类型名/字段名做锚 ⇒ 编译器换版本也不至于认错靶。
                MethodInfo found = null;
                int hits = 0;
                Type[] nested = tRandomMain.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < nested.Length; i++)
                {
                    Type nt = nested[i];
                    if (!typeof(IEnumerable<FiringIncident>).IsAssignableFrom(nt)) continue;
                    MethodInfo mv = nt.GetMethod("MoveNext", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (mv == null) continue;
                    found = mv; hits++;
                }
                if (hits == 1) mMoveNext = found;
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                List<MethodBase> t = new List<MethodBase>(2);
                if (mThreatPoints != null) t.Add(mThreatPoints);
                if (mMoveNext != null) t.Add(mMoveNext);
                return t.ToArray();
            }

            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            // ══ 转译器 ══
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
            {
                Resolve();
                List<CodeInstruction> snapshot;
                List<CodeInstruction> src;
                try { snapshot = IL.Copy(instructions); src = IL.Copy(snapshot); }
                catch (Exception e) { Probe.ReportException(Slot, "G8300", e); faults++; return instructions; }   // 复制本身失败时入参未被改写，仅此退路返回原枚举
                try
                {
                    int nCalls = 0, nFake = 0;
                    int nWealth = 0, nPawns = 0, nRange = 0;
                    int nChoose = 0, nTrySelect = 0, nListNew = 0, nFireNew = 0;
                    for (int i = 0; i < src.Count; i++)
                    {
                        var mi = src[i].operand as MethodBase;
                        if (mi == null) continue;
                        if (src[i].opcode != OpCodes.Call && src[i].opcode != OpCodes.Callvirt && src[i].opcode != OpCodes.Newobj) continue;
                        nCalls++;
                        string dt = mi.DeclaringType == null ? "" : mi.DeclaringType.FullName;
                        if (mi.Name == FakeMember) { nFake++; continue; }
                        if (mi.Name == "get_PlayerWealthForStoryteller" && dt == TargetType) nWealth++;
                        else if (mi.Name == "get_PlayerPawnsForStoryteller" && dt == TargetType) nPawns++;
                        else if (mi.Name == "get_IncidentPointsRandomFactorRange" && dt == TargetType) nRange++;
                        else if (mi.Name == "ChooseRandomCategory" && dt == RandomMainType) nChoose++;
                        else if (mi.Name == "TrySelectRandomIncident" && dt == CompType) nTrySelect++;
                        else if (mi.Name == ".ctor" && mi.DeclaringType != null && mi.DeclaringType.IsGenericType
                                 && mi.DeclaringType.GetGenericTypeDefinition().FullName == "System.Collections.Generic.List`1"
                                 && mi.DeclaringType.GetGenericArguments().Length == 1
                                 && mi.DeclaringType.GetGenericArguments()[0].Name == "IncidentCategoryDef") nListNew++;
                        else if (mi.Name == ".ctor" && dt == "RimWorld.FiringIncident") nFireNew++;
                    }
                    if (nCalls == 0) { skipped++; return snapshot; }
                    if (nFake != 0) { faults++; return snapshot; }

                    // 两个靶的形态互斥：DTPN 侧有 3 个 IIncidentTarget 取值调用且无 ChooseRandomCategory；
                    
                    if (nWealth == 1 && nPawns == 1 && nRange == 1 && nChoose == 0 && nTrySelect == 0)
                        return RewriteThreatPoints(src);
                    if (nChoose == 1 && nTrySelect == 1 && nListNew == 1 && nFireNew == 1 && nWealth == 0 && nRange == 0)
                        return RewriteScope(src);

                    skipped++;
                    return snapshot;
                }
                catch (Exception e)
                {
                    Probe.ReportException(Slot, "G8300", e);
                    faults++;                 // fail-closed：原样放行，不注入半成品指令流；绝不 return null
                    return snapshot;
                }
            }

            // ── 改写①：DefaultThreatPointsNow 的三处同宽 call 改写 ──
            private static IEnumerable<CodeInstruction> RewriteThreatPoints(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> snapshot = IL.Copy(instructions);
                try
                {
                List<CodeInstruction> src = IL.Copy(snapshot);
                int iWealth = -1, iPawns = -1, iRange = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    var mi = src[i].operand as MethodBase;
                    if (mi == null || mi.DeclaringType == null) continue;
                    if (mi.DeclaringType.FullName != TargetType) continue;
                    if (mi.Name == "get_PlayerWealthForStoryteller") iWealth = i;
                    else if (mi.Name == "get_PlayerPawnsForStoryteller") iPawns = i;
                    else if (mi.Name == "get_IncidentPointsRandomFactorRange") iRange = i;
                }
                if (iWealth < 0 || iPawns < 0 || iRange < 0) { skipped++; return snapshot; }
                
                if (iRange < 2) { skipped++; return snapshot; }
                if (src[iRange - 1].opcode != OpCodes.Ldarg_0) { skipped++; return snapshot; }
                if (src[iRange - 2].opcode != OpCodes.Add) { skipped++; return snapshot; }
                int iSum = iRange - 2;
                if (!(iWealth < iPawns && iPawns < iSum)) { skipped++; return snapshot; }

                MethodInfo mW = AccessTools.Method(typeof(G8300), "WealthForThreatPoints");
                MethodInfo mP = AccessTools.Method(typeof(G8300), "PawnsForThreatPoints");
                MethodInfo mS = AccessTools.Method(typeof(G8300), "SumPoints");
                if (mW == null || mP == null || mS == null) { skipped++; return snapshot; }

                var outp = new List<CodeInstruction>(src.Count);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == iWealth)
                    {
                        var r = new CodeInstruction(OpCodes.Call, mW);
                        KeepLabels(src[i], r);            // 替身必须继承原指令的 labels
                        outp.Add(r);
                    }
                    else if (i == iPawns)
                    {
                        var r = new CodeInstruction(OpCodes.Call, mP);
                        KeepLabels(src[i], r);
                        outp.Add(r);
                    }
                    else if (i == iSum)
                    {
                        var r = new CodeInstruction(OpCodes.Call, mS);
                        KeepLabels(src[i], r);
                        outp.Add(r);
                    }
                    else outp.Add(src[i]);
                }
                applied++; appliedTp++;
                return outp;
                }
                catch (Exception e)
                {
                    Probe.ReportException(Slot, "G8300", e);
                    return snapshot;
                }
            }

            // ── 改写②：MoveNext 的三个 void 插桩（不改控制流骨架）──
            private static IEnumerable<CodeInstruction> RewriteScope(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> snapshot = IL.Copy(instructions);
                try
                {
                List<CodeInstruction> src = IL.Copy(snapshot);
                int iList = -1, iFire = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    var mi = src[i].operand as MethodBase;
                    if (mi == null || mi.DeclaringType == null) continue;
                    if (mi.Name != ".ctor") continue;
                    if (mi.DeclaringType.IsGenericType
                        && mi.DeclaringType.GetGenericTypeDefinition().FullName == "System.Collections.Generic.List`1"
                        && mi.DeclaringType.GetGenericArguments().Length == 1
                        && mi.DeclaringType.GetGenericArguments()[0].Name == "IncidentCategoryDef") iList = i;
                    else if (mi.DeclaringType.FullName == "RimWorld.FiringIncident") iFire = i;
                }
                if (iList < 0 || iFire < 0) { skipped++; return snapshot; }

                int iLastRet = -1;
                for (int i = src.Count - 1; i >= 0; i--)
                    if (src[i].opcode == OpCodes.Ret) { iLastRet = i; break; }
                if (iLastRet < 1) { skipped++; return snapshot; }
                if (src[iLastRet - 1].opcode != OpCodes.Ldc_I4_0) { skipped++; return snapshot; }
                int iExit2 = iLastRet - 1;
                if (!(iList < iFire && iFire < iExit2)) { skipped++; return snapshot; }

                // 插桩点不得是分支目标或异常块边界：其标签/块必须随原指令保留，
                // 锚点一旦带标签或块就整段原样放行，绝不半改写。
                if (src[iList].labels.Count != 0 || src[iFire].labels.Count != 0 || src[iExit2].labels.Count != 0
                    || src[iList].blocks.Count != 0 || src[iFire].blocks.Count != 0 || src[iExit2].blocks.Count != 0)
                { skipped++; return snapshot; }

                MethodInfo mEnter = AccessTools.Method(typeof(G8300), "ScopeEnter");
                MethodInfo mExit = AccessTools.Method(typeof(G8300), "ScopeExit");
                if (mEnter == null || mExit == null) { skipped++; return snapshot; }

                var outp = new List<CodeInstruction>(src.Count + 3);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == iList) outp.Add(new CodeInstruction(OpCodes.Call, mEnter));   // void 调用，栈中性
                    if (i == iFire) outp.Add(new CodeInstruction(OpCodes.Call, mExit));    // void 调用，栈中性
                    if (i == iExit2) outp.Add(new CodeInstruction(OpCodes.Call, mExit));   // void 调用，栈中性
                    outp.Add(src[i]);
                }
                applied++; appliedScope++;
                return outp;
                }
                catch (Exception e)
                {
                    Probe.ReportException(Slot, "G8300", e);
                    return snapshot;
                }
            }

            private static void KeepLabels(CodeInstruction from, CodeInstruction to)
            {
                if (from == null || to == null) return;
                var ls = from.labels;
                if (ls == null) return;
                foreach (var l in ls) to.labels.Add(l);
            }

            public static string Stats()
            {
                return "applied=" + applied + " (tp=" + appliedTp + ",scope=" + appliedScope + ") skipped=" + skipped + " faults=" + faults
                     + " scopeEnter=" + scopeEnters + " scopeExit=" + scopeExits
                     + " cacheHits=" + cacheHits + " sums=" + sums
                     + " targets=" + Targets().Length;
            }

            public static string Report()
            {
                return "G8300 应用=" + applied + " 威胁点改写=" + appliedTp + " 作用域改写=" + appliedScope + " 跳过=" + skipped + " 故障=" + faults + " 作用域进入=" + scopeEnters + " 作用域退出=" + scopeExits + " 缓存命中=" + cacheHits + " 累加=" + sums + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot);
            }

            public static string Diagnostics() { return Stats(); }

            // ══ 锚点判据（纯静态）══
            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8300要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8300宿主代际=" + Gate.HostGenerationName
                         + "，DefaultThreatPointsNow 与 RandomMain 状态机的 IL 形态仅按 1.7（11d7c9faf52be229）取证";
                if (tRandomMain == null) return "G8300原 " + RandomMainType + " 类型缺失";
                if (mThreatPoints == null) return "G8300原 DefaultThreatPointsNow(IIncidentTarget) 缺失";
                if (mMoveNext == null) return "G8300原 StorytellerComp_RandomMain 迭代器状态机 MoveNext 未唯一解析（结构化解析命中数≠1）";
                if (mMoveNext.DeclaringType == null) return "G8300原 MoveNext 无声明类型";
                if (AccessTools.Method(typeof(G8300), "ScopeEnter") == null || AccessTools.Method(typeof(G8300), "ScopeExit") == null
                    || AccessTools.Method(typeof(G8300), "WealthForThreatPoints") == null || AccessTools.Method(typeof(G8300), "PawnsForThreatPoints") == null
                    || AccessTools.Method(typeof(G8300), "SumPoints") == null)
                    return "G8300自有 helper 解析不全（ScopeEnter/ScopeExit/WealthForThreatPoints/PawnsForThreatPoints/SumPoints）⇒ 转译期会静默跳过，拒绝安装";
                if (!typeof(IEnumerable<FiringIncident>).IsAssignableFrom(mMoveNext.DeclaringType))
                    return "G8300原 MoveNext 的声明类型不实现 IEnumerable<FiringIncident> ⇒ 结构化解析认错靶";

                BuildOpTable();
                if (OpTable == null || OpTable.Count < 200)
                    return "G8300解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

                // ── 靶①：DefaultThreatPointsNow ──
                List<CodeInstruction> bd; string wd;
                if (!TryDecode(mThreatPoints, out bd, out wd)) return "G8300原 DefaultThreatPointsNow IL 解码失败：" + wd;
                if (bd.Count != DtpnInstrs) return "G8300原 DefaultThreatPointsNow 指令数=" + bd.Count + "，要求" + DtpnInstrs + "（1.7 实测指纹）";
                if (CodeSize(mThreatPoints) != DtpnCodeSize) return "G8300原 DefaultThreatPointsNow codeSize=" + CodeSize(mThreatPoints) + "，要求" + DtpnCodeSize;

                int nCalls = 0, nFake = 0, nWealth = 0, nPawns = 0, nRange = 0, nAdd = 0, nRand = 0, nLeave = 0, nEndFinally = 0;
                int iWealth = -1, iPawns = -1, iRange = -1;
                for (int i = 0; i < bd.Count; i++)
                {
                    if (bd[i].opcode == OpCodes.Add) nAdd++;
                    if (bd[i].opcode == OpCodes.Leave_S || bd[i].opcode == OpCodes.Leave) nLeave++;
                    if (bd[i].opcode == OpCodes.Endfinally) nEndFinally++;
                    var mi = bd[i].operand as MethodBase;
                    if (mi == null) continue;
                    if (bd[i].opcode != OpCodes.Call && bd[i].opcode != OpCodes.Callvirt && bd[i].opcode != OpCodes.Newobj) continue;
                    nCalls++;
                    string dt = mi.DeclaringType == null ? "" : mi.DeclaringType.FullName;
                    if (mi.Name == FakeMember) { nFake++; continue; }
                    if (mi.Name == "get_PlayerWealthForStoryteller" && dt == TargetType) { nWealth++; iWealth = i; }
                    else if (mi.Name == "get_PlayerPawnsForStoryteller" && dt == TargetType) { nPawns++; iPawns = i; }
                    else if (mi.Name == "get_IncidentPointsRandomFactorRange" && dt == TargetType) { nRange++; iRange = i; }
                    else if (mi.Name == "get_RandomInRange" && dt == "Verse.FloatRange") nRand++;
                }
                if (nCalls == 0) return "G8300解码器自证失败：DefaultThreatPointsNow 的 call 目标解析数为 0 ⇒ 不作 IL 判负";
                if (nFake != 0) return "G8300负对照失败：编造成员名命中数=" + nFake + "，要求0 ⇒ 解码器不可信";
                if (nWealth != 1) return "G8300原 DefaultThreatPointsNow 的 get_PlayerWealthForStoryteller 命中数=" + nWealth + "，要求1";
                if (nPawns != 1) return "G8300原 DefaultThreatPointsNow 的 get_PlayerPawnsForStoryteller 命中数=" + nPawns + "，要求1";
                if (nRange != 1) return "G8300原 DefaultThreatPointsNow 的 get_IncidentPointsRandomFactorRange 命中数=" + nRange + "，要求1";
                if (nRand != 1) return "G8300原 DefaultThreatPointsNow 的 FloatRange::get_RandomInRange 命中数=" + nRand + "，要求1（唯一一次掷骰）";
                if (nAdd != 2) return "G8300原 DefaultThreatPointsNow 的 add 命中数=" + nAdd + "，要求2（loc3+=pawn 与 loc2+loc3）";
                if (nLeave != 1 || nEndFinally != 1) return "G8300原 DefaultThreatPointsNow 的 EH 形态已变（leave=" + nLeave + " endfinally=" + nEndFinally + "，要求 1/1）";
                if (iRange < 2) return "G8300原 DefaultThreatPointsNow 未定位到 get_IncidentPointsRandomFactorRange";
                if (bd[iRange - 1].opcode != OpCodes.Ldarg_0) return "G8300原 DefaultThreatPointsNow 的 get_IncidentPointsRandomFactorRange 前一条不是 ldarg.0";
                if (bd[iRange - 2].opcode != OpCodes.Add) return "G8300原 DefaultThreatPointsNow 的累加点（add）位置已变";
                if (!(iWealth < iPawns && iPawns < iRange - 2)) return "G8300原 DefaultThreatPointsNow 的三处改写点顺序已变";
                
                int iLeave = -1;
                for (int i = 0; i < bd.Count; i++) if (bd[i].opcode == OpCodes.Leave_S || bd[i].opcode == OpCodes.Leave) { iLeave = i; break; }
                if (iLeave < 0) return "G8300原 DefaultThreatPointsNow 未找到 leave ⇒ 保护区边界无法判定";
                if (iWealth > iLeave || iPawns > iLeave) return "G8300原 DefaultThreatPointsNow 的取值调用落进保护区 ⇒ 改写会动到 EH 结构，拒绝安装";
                if (iRange - 2 < iLeave) return "G8300原 DefaultThreatPointsNow 的累加点落进保护区 ⇒ 拒绝安装";

                // ── 靶②：RandomMain 迭代器状态机 MoveNext ──
                List<CodeInstruction> bm; string wm;
                if (!TryDecode(mMoveNext, out bm, out wm)) return "G8300原 MoveNext IL 解码失败：" + wm;
                if (bm.Count != MoveInstrs) return "G8300原 MoveNext 指令数=" + bm.Count + "，要求" + MoveInstrs + "（1.7 实测指纹）";
                if (CodeSize(mMoveNext) != MoveCodeSize) return "G8300原 MoveNext codeSize=" + CodeSize(mMoveNext) + "，要求" + MoveCodeSize;

                int nChoose = 0, nTrySelect = 0, nGenParms = 0, nUsable = 0, nList = 0, nFire = 0, nEH = 0, nFake2 = 0;
                int iList = -1, iFire = -1, iLastRet = -1, iBlt = -1;
                for (int i = 0; i < bm.Count; i++)
                {
                    if (bm[i].opcode == OpCodes.Leave_S || bm[i].opcode == OpCodes.Leave || bm[i].opcode == OpCodes.Endfinally) nEH++;
                    if (bm[i].opcode == OpCodes.Ret) iLastRet = i;
                    if (bm[i].opcode == OpCodes.Blt) iBlt = i;
                    var mi = bm[i].operand as MethodBase;
                    if (mi == null || mi.DeclaringType == null) continue;
                    string dt = mi.DeclaringType.FullName;
                    if (bm[i].opcode != OpCodes.Call && bm[i].opcode != OpCodes.Callvirt && bm[i].opcode != OpCodes.Newobj) continue;
                    if (mi.Name == FakeMember) { nFake2++; continue; }
                    if (mi.Name == "ChooseRandomCategory" && dt == RandomMainType) nChoose++;
                    else if (mi.Name == "TrySelectRandomIncident" && dt == CompType) nTrySelect++;
                    else if (mi.Name == "GenerateParms" && dt == CompType) nGenParms++;
                    else if (mi.Name == "UsableIncidentsInCategory" && dt == CompType) nUsable++;
                    else if (mi.Name == ".ctor" && mi.DeclaringType.IsGenericType
                             && mi.DeclaringType.GetGenericTypeDefinition().FullName == "System.Collections.Generic.List`1"
                             && mi.DeclaringType.GetGenericArguments().Length == 1
                             && mi.DeclaringType.GetGenericArguments()[0].Name == "IncidentCategoryDef") { nList++; iList = i; }
                    else if (mi.Name == ".ctor" && dt == "RimWorld.FiringIncident") { nFire++; iFire = i; }
                }
                if (nFake2 != 0) return "G8300负对照失败（MoveNext）：编造成员名命中数=" + nFake2 + "，要求0";
                if (nChoose != 1) return "G8300原 MoveNext 的 ChooseRandomCategory 命中数=" + nChoose + "，要求1";
                if (nTrySelect != 1) return "G8300原 MoveNext 的 TrySelectRandomIncident 命中数=" + nTrySelect + "，要求1";
                if (nGenParms != 1) return "G8300原 MoveNext 的 GenerateParms 命中数=" + nGenParms + "，要求1";
                if (nUsable != 1) return "G8300原 MoveNext 的 UsableIncidentsInCategory 命中数=" + nUsable + "，要求1";
                if (nList != 1) return "G8300原 MoveNext 的 newobj List<IncidentCategoryDef> 命中数=" + nList + "，要求1";
                if (nFire != 1) return "G8300原 MoveNext 的 newobj FiringIncident 命中数=" + nFire + "，要求1";
                if (nEH != 0) return "G8300原 MoveNext 含 EH 块（leave/endfinally 计数=" + nEH + "，要求0）⇒ 插桩安全性未证，拒绝安装";
                if (iLastRet < 1) return "G8300原 MoveNext 未找到末条 ret";
                if (bm[iLastRet - 1].opcode != OpCodes.Ldc_I4_0) return "G8300原 MoveNext 末条 ret 之前不是 ldc.i4.0 ⇒ 收口锚点已变";
                if (!(iList < iFire && iFire < iLastRet - 1)) return "G8300原 MoveNext 的三个插桩点顺序已变";
                
                if (iBlt < 0) return "G8300原 MoveNext 未找到回边 blt";
                int bltTarget = bm[iBlt].operand is int ? (int)bm[iBlt].operand : -1;
                int iListOff = OffsetOf(bm, iList);
                if (bltTarget < 0 || iListOff < 0) return "G8300原 MoveNext 的回边落点无法判定";
                if (bltTarget <= iListOff) return "G8300原 MoveNext 的回边落点不在 newobj List 之后 ⇒ ScopeEnter 会每轮重复执行，拒绝安装";

                return null;   // PASS
            }

            private static int OffsetOf(List<CodeInstruction> body, int index)
            {
                if (index < 0 || index >= body.Count) return -1;
                int off = 0;
                for (int i = 0; i < index; i++) off += SizeOf(body[i]);
                return off;
            }

            private static int SizeOf(CodeInstruction ci)
            {
                if (ci == null) return 0;
                switch (ci.opcode.OperandType)
                {
                    case OperandType.InlineNone: return 1;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: return 2;
                    case OperandType.InlineVar: return 3;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI: return 5;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: return 9;
                    default: return 1;
                }
            }

            private static int CodeSize(MethodBase m)
            {
                try { var b = m.GetMethodBody(); if (b == null) return -1; var x = b.GetILAsByteArray(); return x == null ? -1 : x.Length; }
                catch (Exception e) { Probe.ReportException(Slot, "G8300", e); return -1; }
            }

            // ── 自证解码器（opcode 表由 System.Reflection.Emit.OpCodes 现场生成 = CLR 权威表）──
            private static Dictionary<short, OpCode> OpTable;
            private static void BuildOpTable()
            {
                OpTable = new Dictionary<short, OpCode>();
                foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    var oc = (OpCode)f.GetValue(null);
                    OpTable[(short)(oc.Value & 0xFFFF)] = oc;   
                }
            }

            private static int OperandSize(OperandType k, byte[] il, int pos)
            {
                switch (k)
                {
                    case OperandType.InlineNone: return 0;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: return 1;
                    case OperandType.InlineVar: return 2;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI: return 4;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: return 8;
                    case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                    default: return 0;
                }
            }

            private static bool TryDecode(MethodBase m, out List<CodeInstruction> body, out string why)
            {
                body = new List<CodeInstruction>(); why = "";
                byte[] ilb;
                try { ilb = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray(); }
                catch (Exception e) { why = e.GetType().Name; return false; }
                if (ilb == null) { why = "NOBODY"; return false; }
                var mod = m.Module;
                int pos = 0;
                while (pos < ilb.Length)
                {
                    byte b = ilb[pos++];
                    short v = b;
                    if (b == 0xFE) { if (pos >= ilb.Length) { why = "FE_TRUNC"; return false; } v = (short)(0xFE00 | ilb[pos++]); }
                    OpCode oc;
                    if (!OpTable.TryGetValue(v, out oc)) { why = "UNKNOWN_0x" + v.ToString("X4"); return false; }
                    int sz = OperandSize(oc.OperandType, ilb, pos);
                    int opnd = pos, next = pos + sz;
                    if (next > ilb.Length) { why = "OOB"; return false; }
                    var ci = new CodeInstruction(oc);
                    try
                    {
                        switch (oc.OperandType)
                        {
                            case OperandType.InlineMethod: ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineField: ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineType: ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineString: ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineTok: ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                            case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                            case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                            case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                            case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                            case OperandType.ShortInlineVar: ci.operand = ilb[opnd]; break;
                            case OperandType.InlineBrTarget: ci.operand = opnd + 4 + BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineBrTarget: ci.operand = opnd + 1 + (sbyte)ilb[opnd]; break;
                            case OperandType.InlineSwitch:
                                {
                                    int n = BitConverter.ToInt32(ilb, opnd);
                                    var tgs = new int[n]; int q = opnd + 4, bse = opnd + 4;
                                    for (int i = 0; i < n; i++) { tgs[i] = bse + BitConverter.ToInt32(ilb, q); q += 4; }
                                    ci.operand = tgs; break;
                                }
                        }
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G8300", e); ci.operand = null; }
                    body.Add(ci);
                    pos = next;
                }
                if (pos != ilb.Length) { why = "END_MISMATCH " + pos + "/" + ilb.Length; return false; }
                return true;
            }
        }
    }
