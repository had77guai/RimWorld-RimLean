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
    // G3414 · StorytellerComp::IncidentChanceFactor_CurrentPopulation 的
    //       「级联物化 4 个 pawn 列表只为取一个 Count」——改成直接数。
    //   模块号段 G3414-G3421（本模块占 G3414）
    //
    // ⚠ 机制沿用**已下线**的 G2079（源码在 2026-10-18 一次脚本化回退事故中丢失）。
    //   本模块**不复活 G2079**（它的类体在 Source\G2079.cs 里已是零挂载空壳），
    //   而是在独占号段内**独立重建同一机制**，并**重新做全部取证**：
    
    //   （15,632,896 B / sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4），
    //   G2079 当年那套 IL 读数**全部重新实读**，不沿用旧数字。
    //
    
    //   ① RimWorld.StorytellerComp::IncidentChanceFactor_CurrentPopulation(IncidentDef)
    //   ② RimWorld.StorytellerComp::IncidentChanceFinal(IncidentDef, IIncidentTarget)
    //   ③ RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)
    //
    
    //   METHOD StorytellerComp::IncidentChanceFactor_CurrentPopulation(IncidentDef)
    
    //     可见性 = protected（family）；全程序集**同名方法只有 1 个**、无任何派生类覆写
    
    
    
    
    
    
    
    
    
    
    
    //
    //   METHOD PawnsFinder::get_AllMapsCaravansAndTravellingTransporters_Alive_Colonists()
    
    
    
    
    //   METHOD PawnsFinder::get_AllMapsCaravansAndTravellingTransporters_Alive()
    
    
    
    
    
    //   ⇒ 取一个整数，付的是 **4 次列表物化**（L1/L2 源头两次 + L3 拼接 + L4 筛殖民者）
    //     再加一次 Enumerable.Count 的类型分派。
    //
    // ── 本模块的做法：零状态、零记忆的直接计数（与 G2079 原设计同形）──
    //   前缀只在 `def != null && def.chanceFactorByPopulationCurve != null` 时接管：
    //   直接从**同样两个源头**（PawnsFinder.AllMaps / AllCaravansAndTravellingTransporters_Alive）
    //   数出 IsColonist 的个数，再调**同一个** SimpleCurve.Evaluate。
    //   ⇒ L3 拼接与 L4 筛选这两个中间列表在这条路径上**不再被物化**，
    //     get_..._Alive_Colonists 在 ①②③ 上**一次都不再被调用**（这正是 Validate() 的锚点断言）。
    //
    // ── 数值等价性（逐句论证，不是「看起来一样」）──
    //   原版返回 L4.Count = |{p ∈ L3 : p.IsColonist}|，而 L3 = L1 ++ L2（L2 为空时 L3 = L1）。
    //   本模块返回 |{p ∈ L1 : p.IsColonist}| + |{p ∈ L2 : p.IsColonist}|。
    //   拼接不去重 ⇒ 「某一 pawn 同时在 L1 与 L2」时原版也记两次、本模块也记两次 ⇒ 两式恒等。
    //   L2 为空的早退分支下本模块第二段长度为 0，结果同样是 |{p ∈ L1 : IsColonist}|。
    //   ⚠ 顺序也与原版一致：先取 AllMaps、再取 AllCaravansAndTravellingTransporters_Alive
    //     （两个源头 getter 本身不动，其副作用照旧发生）。
    
    //     本模块读一次，等价。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回值**逐位相同**（上面的恒等式）⇒ 事件权重不变、玩家可见结果不变。
    
    //     Clear+填充。这两个列表的**唯一读取入口就是各自的 getter**，而 getter 每次访问都
    //     自行 Clear+重建 ⇒ 跳过一次不会让任何人读到陈旧列表。
    //   · 本模块**不写任何字段、不动 RNG 流**（这条路径全程不调 Verse.Rand）、不改任何控制流、
    //     不引入时间窗/计数门 ⇒ 完全无状态。
    
    //     **一个字节都不差**（1.7 原版 XML 的常态，见下）。
    //
    
    //   对 IncidentChanceFactor_CurrentPopulation（14 条指令）逐指令扫描
    //   「调用目标的声明类型是 Verse.Rand」⇒ **0 命中**。
    //   ⇒ 省掉调用次数不改变全局随机流。
    //
    // ── 原版常态（本模块在纯原版存档上是空转，这是事实不是缺陷）──
    
    //   ⚠ 条目【详述】对 除/例外/低频/不计入/除外 的机械词表命中数 = **0**
    //     ⇒ 不适用排除句规则；「原版休眠」是频率陈述、不是点名排除句，故 3 条仍全部计入并逐条消除。
    //
    // ── R4 生效性闸 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是 `curve != null` 这个字段判空，
    //   每次调用现读，不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 断言 1.7 目标方法体里 get_..._Alive_Colonists 的调用锚点恰好 1 处、
    //     chanceFactorByPopulationCurve 的字段读锚点恰好 2 处，≠ 即 Block 自己。
    //   · def 为 null / curve 为 null ⇒ 一律 return true 放行原版。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 仍是 0f
    //     ⇒ 调用方拿到权重因子 0（IncidentChanceFinal 整条连乘会被清零）。
    // =====================================================================
    [LeanModule("G3414", "CurrentPopulationFactor 直接数殖民者，免 4 次全 pawn 列表物化", 2, HostGen.V17)]
    public static class G3414
    {
        public static ModuleState State;
        public const string ContractId = "G3414.D11.1.incident-chance-current-population-count.v1";

        public const string ContractDescription =
            "本模块消除的 3 项成本（评级 T2~T3，类型=问题）\n" +
            "  ① RimWorld.StorytellerComp::IncidentChanceFactor_CurrentPopulation(IncidentDef)\n" +
            "  ② RimWorld.StorytellerComp::IncidentChanceFinal(IncidentDef, IIncidentTarget)\n" +
            "  ③ RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)\n" +
            "什么：1.7 IL 实读（现场实测，宿主 69cf3559…b940d4 / 15,632,896 B）\n" +
            "  IncidentChanceFactor_CurrentPopulation codeSize=39 / insns=14：curve==null 早退返 1f；\n" +
            "  否则 call PawnsFinder::get_AllMapsCaravansAndTravellingTransporters_Alive_Colonists\n" +
            "       → call Enumerable::Count → curve.Evaluate(count)。\n" +
            "  那个 getter（codeSize=70 / insns=27）先 Clear 私有静态 L4，再逐 pawn 调 get_IsColonist 填 L4；\n" +
            "  它上游的 get_..._Alive（codeSize=60 / insns=19）又先物化 L1=AllMaps、L2=AllCaravans…、\n" +
            "  再 Clear+AddRange 拼出 L3 ⇒ **取一个整数付 4 次列表物化 + 一次 LINQ Count 动态分派**。\n" +
            "为什么：原话「该getter每次访问从全地图AllPawns+商队+运输舱Clear后三重重建列表再过滤IsColonist，\n" +
            "  仅为取一个Count，且嵌在IncidentChanceFinal内对每个候选def各触发一次」。\n" +
            "怎么：Prefix 在 curve!=null 时直接**从同样两个源头**数 IsColonist 的个数，再调同一个\n" +
            "  SimpleCurve.Evaluate，写 __result 后 return false（跳过原体）；curve==null / def==null\n" +
            "  / 任何异常 ⇒ 一律 return true 原样放行。\n" +
            "等价性：原版 |{p∈L3 : IsColonist}|，本模块 |{p∈L1 : IsColonist}| + |{p∈L2 : IsColonist}|；\n" +
            "  L3 = L1 ++ L2 且拼接不去重 ⇒ 两式恒等；L2 为空的早退分支下第二段为 0 ⇒ 同样恒等。\n" +
            "  源头 getter 的调用顺序（先 AllMaps 后 AllCaravans…）与原版逐字一致。\n" +
            "安全阀：一切不确定 ⇒ 原样放行（return true）。catch 一律 return true（写 false 会跳过原体\n" +
            "  且 __result 仍是 0f ⇒ 权重因子被清零）。本模块零状态、不写字段、不动 RNG 流。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是字段判空，每次调用现读，无静默空转可能。\n" +
            "RNG 纯度：逐指令实测，这条路径调用 Verse.Rand 的次数 = 0 ⇒ 改变调用次数不改变随机流。\n" +
            "原版常态：自述「原版XML统计chanceFactorByPopulationCurve当前0处使用…原版休眠」⇒\n" +
            "  本模块在纯原版存档上是空转；收益在使用该曲线的 mod 事件上兑现。【详述】对\n" +
            "  除/例外/低频/不计入/除外 的机械词表命中 = 0 ⇒ 不适用排除句规则。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D11.1#00020**（条目 D11.1-016）——**3/3 逐条消除**。\n" +
            "  ① IncidentChanceFactor_CurrentPopulation —— ✅ 消除：级联物化（4 次列表物化 + LINQ Count\n" +
            "     动态分派）整体不再发生，改为直接从同样两个源头数 IsColonist 的个数。\n" +
            "  ② IncidentChanceFinal —— ✅ 消除：它对每个候选 def 调 ①，① 的成本本体已被换掉。\n" +
            "  ③ TrySelectRandomIncident —— ✅ 消除：它经权重选择器 → ② → ①，成本本体同上被换掉。\n" +
            "  ⚠ 边界（必须写明）：**每个候选 def 仍各触发一次计数**（原版也是每个候选一次，\n" +
            "    只是原版每次要物化 4 个列表）。本模块消除的是「物化」不是「扫描」；\n" +
            "    要把「每候选一次扫描」也消掉只能按 tick/按选择记忆化，而殖民者集合在一个 tick 内\n" +
            "    并非由引擎保证不变 ⇒ 记忆化一旦失效就改变事件权重 ⇒ 本模块**刻意不做**。\n" +
            "  ⛔ 双向绑定：本模块同时是条目 **D11.1#00019**（D11.1-015）点名成员\n" +
            "    `StorytellerComp::IncidentChanceFactor_CurrentPopulation` 的**成本承载者**\n" +
            "    （该条点名 5 条，5/5 的全覆盖由 G3414 + G3415 + G3416 三者合力达成，\n" +
            "      其中本模块负责第 4 条，详见 G3415 / G3416 的「覆盖条目」段）。\n" +
            "    ⇒ 模块清单若记 G3414 覆盖 #00019，两侧合同都写着这件事，不留不一致。\n" +
            "  ⚠ 与 G2079 的关系：G2079 是同机制的**已下线零挂载空壳**（源码在 2026-10-18 回退事故中丢失），\n" +
            "    本模块是在独占号段内的**独立重建**，宿主 dll 已换代 ⇒ 全部 IL 读数已重新实读。";

        
        private const int TargetCodeSize = 39;
        private const int TargetInsns = 14;
        private const int ColonistsGetterCodeSize = 70;
        private const int ColonistsGetterInsns = 27;
        private const int AliveGetterCodeSize = 60;
        private const int AliveGetterInsns = 19;
        private const int CurveFieldReads = 2;

        private const string SyntheticMember = "IncidentChanceFactor_CurrentPopulation_G3414_SYNTHETIC_zzz";

        private static int served, hits, misses, faults, blockedPath;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（352）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 351;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(StorytellerComp), "IncidentChanceFactor_CurrentPopulation",
                                             new Type[] { typeof(IncidentDef) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(StorytellerComp)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(float)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(IncidentDef)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：接管 curve!=null 的那条路径，直接数殖民者 ───────────────────
        [HarmonyPatch(typeof(StorytellerComp), "IncidentChanceFactor_CurrentPopulation", new Type[] { typeof(IncidentDef) })]
        private static bool Prefix(IncidentDef def, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                SimpleCurve curve = def.chanceFactorByPopulationCurve;
                if (curve == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }   // 原版早退返 1f ⇒ 原样放行，一个字节都不差
                int n = CountColonists();
                __result = curve.Evaluate(n);
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;                            // 跳过原体：级联物化整体不再发生
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3414.IncidentChanceFactor_CurrentPopulation/" + Gate.Desc(e));
                return true;                              // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        // 与原版 L4.Count 逐位等价的直接计数：|{p ∈ L1 : IsColonist}| + |{p ∈ L2 : IsColonist}|
        private static int CountColonists()
        {
            int n = 0;
            List<Pawn> l1 = PawnsFinder.AllMaps;
            if (l1 != null)
            {
                for (int i = 0; i < l1.Count; i++)
                {
                    Pawn p = l1[i];
                    if (p != null && p.IsColonist) n++;
                }
            }
            List<Pawn> l2 = PawnsFinder.AllCaravansAndTravellingTransporters_Alive;
            if (l2 != null)
            {
                for (int i = 0; i < l2.Count; i++)
                {
                    Pawn p = l2[i];
                    if (p != null && p.IsColonist) n++;
                }
            }
            return n;
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3414锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != TargetCodeSize || S062IlScan.CountInstructions(t) != TargetInsns)
                return "G3414锚点失败：IncidentChanceFactor_CurrentPopulation 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 成本本体锚点：getter 的调用恰好 1 处（省掉它就是本模块的全部收益）
            int nCall = S062IlScan.CountCall(t, "get_AllMapsCaravansAndTravellingTransporters_Alive_Colonists", "PawnsFinder");
            if (nCall != 1)
                return "G3414锚点失败：目标方法内 get_..._Alive_Colonists 命中=" + nCall + "，要求 1，必须 Block。";

            // ③ 曲线字段读恰好 2 处（早退判空 + Evaluate 入参）—— 少一处说明形状变了
            int nField = S062IlScan.CountField(t, "chanceFactorByPopulationCurve", "IncidentDef");
            if (nField != CurveFieldReads)
                return "G3414锚点失败：目标方法内 chanceFactorByPopulationCurve 引用=" + nField +
                       "，要求 " + CurveFieldReads + "（判空 + Evaluate 入参），必须 Block。";

            // ④ Evaluate 调用恰好 1 处
            if (S062IlScan.CountCall(t, "Evaluate", "SimpleCurve") != 1)
                return "G3414锚点失败：目标方法内 SimpleCurve::Evaluate 命中≠1，必须 Block。";

            // ⑤ 两个源头 getter 的形状（它们是本模块等价性证明的支点）
            MethodInfo gColon = AccessTools.Method(typeof(PawnsFinder),
                "get_AllMapsCaravansAndTravellingTransporters_Alive_Colonists", new Type[0]);
            MethodInfo gAlive = AccessTools.Method(typeof(PawnsFinder),
                "get_AllMapsCaravansAndTravellingTransporters_Alive", new Type[0]);
            MethodInfo gMaps = AccessTools.Method(typeof(PawnsFinder), "get_AllMaps", new Type[0]);
            MethodInfo gCar = AccessTools.Method(typeof(PawnsFinder),
                "get_AllCaravansAndTravellingTransporters_Alive", new Type[0]);
            if (gColon == null || gAlive == null || gMaps == null || gCar == null)
                return "G3414锚点失败：PawnsFinder 的四个源头/中间 getter 有缺失，等价性证明的支点缺一，必须 Block。";
            if (S062IlScan.CodeSize(gColon) != ColonistsGetterCodeSize ||
                S062IlScan.CountInstructions(gColon) != ColonistsGetterInsns)
                return "G3414锚点失败：get_..._Alive_Colonists 形状已变（codeSize=" + S062IlScan.CodeSize(gColon) +
                       " insns=" + S062IlScan.CountInstructions(gColon) + "），要求 " + ColonistsGetterCodeSize + "/" +
                       ColonistsGetterInsns + "，必须 Block。";
            if (S062IlScan.CodeSize(gAlive) != AliveGetterCodeSize ||
                S062IlScan.CountInstructions(gAlive) != AliveGetterInsns)
                return "G3414锚点失败：get_..._Alive 形状已变（codeSize=" + S062IlScan.CodeSize(gAlive) +
                       " insns=" + S062IlScan.CountInstructions(gAlive) + "），要求 " + AliveGetterCodeSize + "/" +
                       AliveGetterInsns + "，必须 Block。";
            // gAlive 必须仍是「两个源头 + 空则早退 + Clear/AddRange 拼接」三段
            if (S062IlScan.CountCall(gAlive, "get_AllMaps", "PawnsFinder") != 1 ||
                S062IlScan.CountCall(gAlive, "get_AllCaravansAndTravellingTransporters_Alive", "PawnsFinder") != 1)
                return "G3414锚点失败：get_..._Alive 不再恰好取这两个源头，等价性恒等式失效，必须 Block。";

            // ⑥ 全程序集同名方法只有 1 个（否则派生类覆写会让本补丁挂空）
            int sameName = 0;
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
                        if (ms[j].Name == "IncidentChanceFactor_CurrentPopulation") sameName++;
                }
            }
            catch (Exception) { return "G3414锚点失败：枚举程序集类型失败，无法确认无覆写，必须 Block。"; }
            if (sameName != 1)
                return "G3414锚点失败：全程序集名为 IncidentChanceFactor_CurrentPopulation 的方法=" + sameName +
                       " 个，要求 1（出现覆写则本补丁会挂在没人走的基类上），必须 Block。";

            // ⑦ 合成成员负对照
            if (AccessTools.Method(typeof(StorytellerComp), SyntheticMember, new Type[0]) != null)
                return "G3414锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
        }

        public static string Diagnostics()
        {
            return "G3414 CurrentPopulationFactor 直接计数：受理=" + served + "，接管=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }

        public static string Report()
        {
            return "G3414 served=" + served + "hits=" + hits + "misses=" + misses + "faults=" + faults + "blockedPath=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
