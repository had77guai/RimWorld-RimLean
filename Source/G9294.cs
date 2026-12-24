// ============================================================================
// G9294 · RimWorld.QuestGen.QuestNode_Raid::GenerateIncidentParms(Map, float, Faction, Slate, QuestPart_Incident)
//   ExactKey : Assembly-CSharp::RimWorld.QuestGen.QuestNode_Raid::GenerateIncidentParms(

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD

// ============================================================================


//   SlateRef<T>::GetValue 在本方法体内共 17 次，其中同一 SlateRef 实例被重复求值的成对出现：



//   每对之间无 Slate 写入（方法体只有 Slate::Get 与静态 QuestGen.slate 读取），只读查询可合并。
//   单次使用的 SlateRef（inSignalLeave / tag / canTimeoutOrFlee / walkInSpot / dropSpot）无重复，不动。
//
// 【改造 · 手法族 2（缓存）+ 7（局部内存）】
//   Prefix 全量接管方法体：上述 6 个 SlateRef 各求值一次并复用；其余顺序、写入面、RNG 调用逐条照原版。

//     故照原版由编译器生成捕获实例，只做取值去重。
//   ⚠ 手法族 8（Transpiler）不采用：采用 Prefix 全量接管，语义面可逐条与原 IL 对照。
//
// 【严格等价性（6 维）】

//   ② 装配顺序：forced → target → points → faction → pawnGroupMakerSeed → inSignalEnd → questTag →
//      canTimeoutOrFlee → pawnKind/pawnCount → raidArrivalMode → 标题 → 正文 → 三处 Resolve → spawnCenter。

//   ④ 线程：主线程（Gate.CanUse 内含 MainThread 判定）。
//   ⑤ 引用身份：IncidentParms 每次新建返回，闭包捕获的仍是同一个实例，不池化不改身份。
//   ⑥ 字段与存档：不新增宿主字段、不写存档，只在本次调用内缓存。
//
// 【安全阀】
//   State 未启用 / 非主线程 / __instance 或 slate 为 null ⇒ return true 交还原生；
//   Rand.Int 抽取之前的异常 ⇒ return true 交还原生；
//   一旦抽取 Rand.Int 即置 committed，此后任何异常（含两处 AddTextRequest 注册后、

//   Rand.Int 二次消耗且文本请求被重复注册，与原版单次执行不可观测等价。
//   阈值取在首个不可逆消耗（Rand.Int）而非首个 AddTextRequest，覆盖范围更严。
// ============================================================================

using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9294", "任务节点：袭击参数装配的只读取值去重", 1, HostGen.V17)]
    public static class G9294
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(621)；打点见Prefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 620;

        public const string ContractId = "G9294.QuestGen.QuestNode_Raid.GenerateIncidentParms.dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.QuestGen.QuestNode_Raid::GenerateIncidentParms(" +
            "Verse.Map,float,RimWorld.Faction,RimWorld.QuestGen.Slate,RimWorld.QuestPart_Incident)@0x0600DB9B。" +
            "消除开销路径：同一 SlateRef<T> 在同一方法体内被 GetValue 两次（条件判空一次、实际取用一次），" +
            "六对共 12 次可降为 6 次，两次之间无 Slate 写入。本模块用 Harmony Prefix 接管方法体，" +
            "按原版逐条顺序装配 IncidentParms，仅把重复的只读 lookup 降为一次。" +
            "行为严格等价依据：1.7 IL 实读（754B，18 分支 / 5 newobj / 46 call），" +
            "Rand::Int 仅用于 pawnGroupMakerSeed 且位置不变，两处 delegate(string) 闭包按原样保留（消费时机未证），" +
            "IncidentParms 每次新建返回不池化。" +
            "安全阀：State 未启用、非主线程或入参为 null 一律 return true；Rand.Int 抽取前的异常 return true 回落原生执行，抽取后置已提交标记、此后异常一律重抛以防 RNG 二次消耗与文本请求重复注册。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        
        private const int TargetCodeSize = 754;
        private const int TargetSlateRefReads = 17;  // 方法体内全部 SlateRef::GetValue
        private const int TargetRandInt = 1;
        private const int TargetRoundToInt = 1;
        private const int TargetAddTextRequest = 2;
        private const int TargetRootLiterals = 4;
        private const int TargetWorkerCalls = 3;      // ResolveRaidStrategy / ArriveMode / AgeRestriction

        private static MethodInfo targetMethod;
        private static string resolveError;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long committedRethrows;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = typeof(QuestNode_Raid).GetMethod("GenerateIncidentParms",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null,
                    new[] { typeof(Map), typeof(float), typeof(Faction), typeof(Slate), typeof(QuestPart_Incident) },
                    null);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一目标方法；
        // 本类不带 [HarmonyPatch] 目标特性，故绝不能省略 Install。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo m = targetMethod;
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9294).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9294 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9294 仅支持 RimWorld 1.7";

            MethodInfo m = targetMethod;
            if (m == null) return "G9294 目标方法缺失 QuestNode_Raid::GenerateIncidentParms(...)";
            if (m.DeclaringType != typeof(QuestNode_Raid)) return "G9294 目标声明类型异常";
            if (m.IsStatic) return "G9294 目标为静态方法（1.7 实测为实例方法，绑定形态会整体错位）";
            if (m.ReturnType != typeof(IncidentParms)) return "G9294 目标返回类型非 IncidentParms";
            Type[] expected = { typeof(Map), typeof(float), typeof(Faction), typeof(Slate), typeof(QuestPart_Incident) };
            ParameterInfo[] hp = m.GetParameters();
            if (hp.Length != expected.Length) return "G9294 目标形参个数异常：" + hp.Length;
            for (int i = 0; i < expected.Length; i++)
                if (hp[i].ParameterType != expected[i]) return "G9294 目标形参类型不符：" + hp[i].Name + "(" + hp[i].ParameterType + ")";

            MethodInfo pre = typeof(G9294).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9294 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool)) return "G9294 Prefix 必须返回 bool";
            // 形参名机械闸：补丁框架对普通形参只按名字绑定，名字或类型不符即整组静默挂 0 个。
            ParameterInfo[] pp = pre.GetParameters();
            for (int i = 0; i < hp.Length; i++)
            {
                bool bound = false;
                for (int j = 0; j < pp.Length; j++)
                    if (pp[j].Name == hp[i].Name && pp[j].ParameterType == hp[i].ParameterType) { bound = true; break; }
                if (!bound) return "G9294 Prefix 形参绑定不符：" + hp[i].Name + "(" + hp[i].ParameterType + ") 无同名同型形参";
            }

            int cs = S062IlScan.CodeSize(m);
            if (cs != TargetCodeSize) return "G9294 锚点:GenerateIncidentParms codeSize=" + cs + "，1.7 实测 " + TargetCodeSize;
            int reads = S062IlScan.CountCall(m, "GetValue", "SlateRef");
            if (reads != TargetSlateRefReads) return "G9294 锚点:SlateRef::GetValue=" + reads + "，1.7 实测 " + TargetSlateRefReads;
            int addr = S062IlScan.CountOp(m, "ldflda");
            if (addr != reads) return "G9294 锚点:ldflda=" + addr + " 与 SlateRef::GetValue=" + reads + " 不等（取值点结构已漂移）";
            int ri = S062IlScan.CountCall(m, "get_Int", "Rand");
            if (ri != TargetRandInt) return "G9294 锚点:Rand::Int=" + ri + "，1.7 实测 " + TargetRandInt + "（RNG 保序是等价前提）";
            int rt = S062IlScan.CountCall(m, "RoundToInt", "Mathf");
            if (rt != TargetRoundToInt) return "G9294 锚点:Mathf::RoundToInt=" + rt + "，1.7 实测 " + TargetRoundToInt;
            int at = S062IlScan.CountCall(m, "AddTextRequest", "QuestGen");
            if (at != TargetAddTextRequest) return "G9294 锚点:QuestGen::AddTextRequest=" + at + "，1.7 实测 " + TargetAddTextRequest;
            int roots = S062IlScan.CountLdstr(m, "root");
            if (roots != TargetRootLiterals) return "G9294 锚点:ldstr \"root\"=" + roots + "，1.7 实测 " + TargetRootLiterals;
            int wc = S062IlScan.CountCall(m, "ResolveRaidStrategy", "IncidentWorker_Raid")
                   + S062IlScan.CountCall(m, "ResolveRaidArriveMode", "IncidentWorker_Raid")
                   + S062IlScan.CountCall(m, "ResolveRaidAgeRestriction", "IncidentWorker_Raid");
            if (wc != TargetWorkerCalls) return "G9294 锚点:IncidentWorker_Raid::ResolveRaid*=" + wc + "，1.7 实测 " + TargetWorkerCalls;
            int rets = S062IlScan.CountOp(m, "ret");
            if (rets != 1) return "G9294 锚点:ret=" + rets + "，1.7 实测 1（唯一出口是等价前提）";

            if (AccessTools.Method(typeof(QuestNode_Raid), "GenerateIncidentParmsX", expected) != null)
                return "G9294 负对照失守：编造方法 GenerateIncidentParmsX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(QuestNode_Raid), "raidPawnKindX") != null)
                return "G9294 负对照失守：编造字段竟然存在（判据空转）";
            return null;
        }

        // 补丁实现：Prefix 全量接管（返回 false = 不再执行原方法体）。
        private static bool Prefix(QuestNode_Raid __instance, Map map, float points, Faction faction,
                                   Slate slate, QuestPart_Incident questPart, ref IncidentParms __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null || slate == null || faction == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool committed = false; // 置位点：Rand.Int 抽取之前；置位后异常禁止回退原版重放
            try
            {
                IncidentParms parms = new IncidentParms();
                parms.forced = true;
                parms.target = map;
                parms.points = UnityEngine.Mathf.Max(points, faction.def.MinPointsToGeneratePawnGroup(PawnGroupKindDefOf.Combat, null));
                parms.faction = faction;
                committed = true; // Rand.Int 即消耗随机数，且其后 AddTextRequest 为已发生的外部注册
                parms.pawnGroupMakerSeed = Rand.Int;
                parms.inSignalEnd = QuestGenUtility.HardcodedSignalWithQuestID(__instance.inSignalLeave.GetValue(slate));
                parms.questTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID(__instance.tag.GetValue(slate));
                parms.canTimeoutOrFlee = map.CanEverExit
                    ? __instance.canTimeoutOrFlee.GetValue(slate).GetValueOrDefault(true)
                    : false;

                PawnKindDef raidPawnKind = __instance.raidPawnKind.GetValue(slate);
                if (raidPawnKind != null)
                {
                    parms.pawnKind = raidPawnKind;
                    parms.pawnCount = UnityEngine.Mathf.Max(1, UnityEngine.Mathf.RoundToInt(parms.points / raidPawnKind.combatPower));
                }
                PawnsArrivalModeDef arrivalMode = __instance.arrivalMode.GetValue(slate);
                if (arrivalMode != null) parms.raidArrivalMode = arrivalMode;

                // 信函标题：原版在 298 取一次、363 再取一次；318/350 同理。
                // 短路语义照原版：标题非空时根本不去求值规则包。
                string label = __instance.customLetterLabel.GetValue(slate);
                Verse.Grammar.RulePack labelRules = null;
                bool labelRulesLoaded = false;
                bool labelEmpty = GenText.NullOrEmpty(label);
                if (labelEmpty)
                {
                    labelRules = __instance.customLetterLabelRules.GetValue(slate);
                    labelRulesLoaded = true;
                }
                if (!labelEmpty || labelRules != null)
                {
                    if (!labelRulesLoaded) labelRules = __instance.customLetterLabelRules.GetValue(slate);
                    QuestGen.AddTextRequest("root", delegate (string x) { parms.customLetterLabel = x; },
                        QuestGenUtility.MergeRules(labelRules, label, "root"));
                }

                // 信函正文：同构。
                string text = __instance.customLetterText.GetValue(slate);
                Verse.Grammar.RulePack textRules = null;
                bool textRulesLoaded = false;
                bool textEmpty = GenText.NullOrEmpty(text);
                if (textEmpty)
                {
                    textRules = __instance.customLetterTextRules.GetValue(slate);
                    textRulesLoaded = true;
                }
                if (!textEmpty || textRules != null)
                {
                    if (!textRulesLoaded) textRules = __instance.customLetterTextRules.GetValue(slate);
                    QuestGen.AddTextRequest("root", delegate (string x) { parms.customLetterText = x; },
                        QuestGenUtility.MergeRules(textRules, text, "root"));
                }

                IncidentWorker_Raid worker = (IncidentWorker_Raid)questPart.incident.Worker;
                worker.ResolveRaidStrategy(parms, PawnGroupKindDefOf.Combat);
                worker.ResolveRaidArriveMode(parms);
                worker.ResolveRaidAgeRestriction(parms);

                if (parms.raidArrivalMode.walkIn)
                {
                    IntVec3? walkIn = __instance.walkInSpot.GetValue(slate);
                    if (walkIn.HasValue) parms.spawnCenter = walkIn.Value;
                    else
                    {
                        IntVec3? fallback = QuestGen.slate.Get<IntVec3?>("walkInSpot", default(IntVec3?), false);
                        parms.spawnCenter = fallback.HasValue ? fallback.Value : IntVec3.Invalid;
                    }
                }
                else
                {
                    IntVec3? drop = __instance.dropSpot.GetValue(slate);
                    if (drop.HasValue) parms.spawnCenter = drop.Value;
                    else
                    {
                        IntVec3? fallback = QuestGen.slate.Get<IntVec3?>("dropSpot", default(IntVec3?), false);
                        parms.spawnCenter = fallback.HasValue ? fallback.Value : IntVec3.Invalid;
                    }
                }

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = parms;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9294", e);
                if (committed) { committedRethrows++; throw; } // RNG/注册已发生：重抛，禁止回退重放
                guardedFallbacks++;
                return true; // Fail-safe：仅 Rand.Int 抽取前的异常回落原生执行
            }
        }

        public static string Report()
        {
            return "G9294 hits=" + hits + " fallbacks=" + guardedFallbacks + " rethrows=" + committedRethrows
                 + " active=" + (State != null && State.Active) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
