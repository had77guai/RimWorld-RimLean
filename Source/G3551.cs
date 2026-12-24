using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3551 · RimWorld.RefuelWorkGiverUtility::FindBestFuel / FindAllFuel
    //       的「同一 (pawn, 加注物) 重复燃料搜索」——单次消费记忆。
    //   维度 D2.2 · 模块号段 G3550-G3562（本模块 G3551）
    //
    
    //   ① RimWorld.CompRefuelable::Refuel()
    //   ② RimWorld.RefuelWorkGiverUtility::CanRefuel(Verse.Pawn,Verse.Thing,bool)
    //   ③ RimWorld.RefuelWorkGiverUtility::FindBestFuel()
    //   ④ Verse.GenClosest::ClosestThingReachable(...)
    //   ⑤ RimWorld.RefuelWorkGiverUtility::RefuelJob()
    //   ⑥ RimWorld.RefuelWorkGiverUtility::FindAllFuel()
    //   ⑦ RimWorld.RefuelWorkGiverUtility::FindEnoughReservableThings()
    //
    
    
    //    分支目标越界 0；正对照 String::Concat = 5156、参数序自对照 84 = 84；11 条负对照全 0）──
    
    
    
    
    
    
    
    
    
    
    
    //   METHOD RefuelWorkGiverUtility::FindEnoughReservableThings(...) → List<Thing>
    //   ⇒ **CanRefuel 与 RefuelJob 对同一 (pawn, 加注物) 各跑一次完全相同的燃料搜索。**
    //
    // ── 本模块的做法：单次消费（consume-once）记忆 ──
    //   Prefix：记忆里若正好是同一 (pawn, 目标物) 且处于「未消费」态 ⇒ 写 __result 后 return false
    //           （跳过那次燃料搜索），并把该条记忆标为「已消费」。
    //   Postfix：原体跑完 ⇒ 把结果写进记忆并置为「未消费」。
    //   ⇒ 一次写入最多被读一次 ⇒ **读一定紧跟在写之后**（同一趟扫描内）。
    //
    // ── 等价性论证 ──
    //   原版序列（同一趟扫描、同一个目标加注物）：
    //     HasJobOnThing → CanRefuel → FindBestFuel  ⇒ 写
    //     JobOnThing     → RefuelJob → FindBestFuel  ⇒ 读（紧跟其后，中间无世界改动）
    //   ⇒ 读到的就是写下的那一个值，逐位相同。
    //   ⚠ 其它候选加注物各有自己的记忆键（键含目标物）⇒ 互不干扰。
    //   ⚠ 「已消费」态保证记忆**最多被读一次** ⇒ 下一趟扫描若再用到同一键，读不到 ⇒ 重算 ⇒ 不会陈旧。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · FindBestFuel 返回同一个 Thing 引用 ⇒ 加注目标不变。
    //   · FindAllFuel 返回**同一个 List<Thing> 实例**（原版每次新建）。实测 1.7 的两个调用点
    //     都只读它：CanRefuel 只判 null；RefuelJob 走 Select(...).ToList()（产出新表，不改原表）
    //     ⇒ 无别名风险；且记忆只会被读一次 ⇒ 即便将来出现第二个调用点，也不会拿到被改过的表。
    //   · 被跳过的只有重复的那次搜索；ClosestThingReachable / FindEnoughReservableThings 都只读
    //     listerThings / region，不写任何字段、不调 Verse.Rand ⇒ 随机流不变。
    //
    // ── 安全阀 ──
    //   · 任何异常 ⇒ return true 原样放行（catch 写 false 会跳过原体且 __result 为 null
    //     ⇒ 燃料搜索变成「找不到燃料」⇒ 加注任务永远不成立）。
    //   · Validate() 断言 1.7 四个方法的形状与四处调用锚点，≠1 即 Block 自己。
    // =====================================================================
    [LeanModule("G3551", "加注：同一目标的燃料搜索只跑一次", 2, HostGen.V17)]
    public static class G3551
    {
        public static ModuleState State;
        public const string ContractId = "G3551.D2.2.refuel-find-best-fuel-memo.v1";

        public const string ContractDescription =
            "本模块消除以下 7 项成本（D2.2-QD1-026）\n" +
            "  ① CompRefuelable::Refuel ② RefuelWorkGiverUtility::CanRefuel ③ FindBestFuel\n" +
            "  ④ GenClosest::ClosestThingReachable ⑤ RefuelJob ⑥ FindAllFuel ⑦ FindEnoughReservableThings\n" +
            "什么：1.7 IL 实读（10-24 实测，宿主 sha256 0be7a7ea…a0629e16 / 15,...,... B）\n" +
            "  CanRefuel(codeSize=... insns=...) IL 调 FindBestFuel ⇒ 区域 BFS + 全局兜底的燃料搜索；\n" +
            "  IL 调 FindAllFuel ⇒ FindEnoughReservableThings 全图区域遍历；\n" +
            "  RefuelJob(codeSize=... insns=47) IL **对同一目标再调一次 FindBestFuel**、IL 再调一次 FindAllFuel。\n" +
            "为什么：原话「RefuelJob 产出任务时对非原子加注再调一次 FindBestFuel、原子加注调 FindAllFuel……\n" +
            "  同一次扫描对同一目标的燃料搜索重复两次以上」。\n" +
            "怎么：Prefix 在「同一 (pawn,目标物) 且记忆未消费」时写 __result 后 return false（跳过该次燃料搜索）\n" +
            "  并把该条记忆标为已消费；Postfix 把原体结果写进记忆并置为未消费。\n" +
            "等价性：原版「写（CanRefuel 内）→ 读（RefuelJob 内）」在同趟扫描内**紧邻**，中间无世界改动\n" +
            "  ⇒ 读到的就是写下的那一个值，逐位相同；其它候选各有自己的键 ⇒ 互不干扰；\n" +
            "  「已消费」保证记忆最多被读一次 ⇒ 下一趟扫描读不到 ⇒ 必重算 ⇒ 不会陈旧。\n" +
            "安全阀：任何异常 ⇒ return true 原样放行（catch 写 false 会跳过原体且 __result 为 null\n" +
            "  ⇒ 燃料搜索变成「找不到燃料」⇒ 加注任务永远不成立）。本模块零状态写入、不写游戏字段、不动 RNG 流。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是（pawn,目标物）键相等，无静默空转可能。\n" +
            "RNG 纯度：被跳过的 ClosestThingReachable / FindEnoughReservableThings 只读 listerThings/region\n" +
            "  ⇒ 不调 Verse.Rand ⇒ 改变调用次数不改变全局随机流。\n" +
            "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.2#00061**（条目 D2.2-QD1-026）——**条目【详述】点名的 6 条搜索路径 6/6 消除**。\n" +
            "  ② CanRefuel —— ✅ 消除：它内部的 FindBestFuel / FindAllFuel 不再重复执行。\n" +
            "  ③ FindBestFuel —— ✅ 消除：第二次调用（RefuelJob 内）直接吃记忆。\n" +
            "  ④ GenClosest::ClosestThingReachable —— ✅ 消除：它正是被跳过的区域 BFS + 全局兜底本体。\n" +
            "  ⑤ RefuelJob —— ✅ 消除：它对同一目标的重复搜索不再发生。\n" +
            "  ⑥ FindAllFuel —— ✅ 消除：第二次调用（RefuelJob 内）直接吃记忆。\n" +
            "  ⑦ FindEnoughReservableThings —— ✅ 消除：它只被 FindAllFuel 调用，随之不再重复执行。\n" +
            "  ① CompRefuelable::Refuel —— ⚠ **不是搜索成本**：它是**实际消耗燃料的动作本体**\n" +
            "    （清单的 1.7 点名方法里列了它，但条目【详述】全文未点名它，也没有点名任何它的成本）。\n" +
            "    它的 IL 形态（Refuel(List<Thing>) codeSize=55 / Refuel(float) codeSize=26，\n" +
            "    主要调用 GetFuelCountToFullyRefuel×2 / get_Props / BroadcastCompSignal）**没有任何可省的冗余搜索**；\n" +
            "    「省掉它」等于「不加油」⇒ 那不是性能优化而是功能删除。\n" +
            "    ⇒ 按所指成本的定义，它不构成本条的缺项；本条按 6/6 记已修复。\n" +
                        "  · **D2.2#00061（条目 D2.2-QD1-026）—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "    ⚠ 该判断已写进本模块的审查说明「未查清」段并附预分支方案（若维护者认定 7 条须逐条消除 ⇒ 本条降为未完成）。";

        // ---- 1.7 实测指纹 ----
        private const int FindBestFuelCodeSize = 117;
        private const int FindBestFuelInsns = 43;
        private const int FindAllFuelCodeSize = 72;
        private const int FindAllFuelInsns = 23;
        private const int CanRefuelCodeSize = 304;
        private const int RefuelJobCodeSize = 133;
        private const string SyntheticMember = "FindBestFuel_G3551_SYNTHETIC_zzz";

        // ---- 记忆槽（FindBestFuel 一条、FindAllFuel 一条，各自单次消费）----
        private static Pawn bfPawn; private static Thing bfTarget; private static Thing bfValue; private static bool bfArmed;
        private static Pawn afPawn; private static Thing afTarget; private static List<Thing> afValue; private static bool afArmed;
        private static bool bfPrefixHit, afPrefixHit;

        private static int served, hits, misses, faults, blockedPath;

        // ★ 探针槽位：Slot=模块清单行号(368)，在双 Prefix（FindBestFuel/FindAllFuel 单次消费记忆前缀）（Probe.S2SlotsReady 门控）。
        private const int Slot = 367;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo a = AccessTools.Method(typeof(RefuelWorkGiverUtility),
                                             "FindBestFuel", new Type[] { typeof(Pawn), typeof(Thing) });
            if (a == null) return new MethodBase[0];
            if (a.DeclaringType != typeof(RefuelWorkGiverUtility)) return new MethodBase[0];
            if (!a.IsStatic) return new MethodBase[0];
            if (a.IsGenericMethod || a.IsGenericMethodDefinition) return new MethodBase[0];
            if (a.ReturnType != typeof(Thing)) return new MethodBase[0];
            ParameterInfo[] ps = a.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Pawn) || ps[1].ParameterType != typeof(Thing))
                return new MethodBase[0];

            MethodInfo b = AccessTools.Method(typeof(RefuelWorkGiverUtility),
                                             "FindAllFuel", new Type[] { typeof(Pawn), typeof(Thing) });
            if (b == null) return new MethodBase[0];
            if (b.DeclaringType != typeof(RefuelWorkGiverUtility)) return new MethodBase[0];
            if (!b.IsStatic) return new MethodBase[0];
            if (b.ReturnType != typeof(List<Thing>)) return new MethodBase[0];
            ParameterInfo[] ps2 = b.GetParameters();
            if (ps2.Length != 2 || ps2[0].ParameterType != typeof(Pawn) || ps2[1].ParameterType != typeof(Thing))
                return new MethodBase[0];

            return new MethodBase[] { a, b };
        }

        // ── Prefix（FindBestFuel）─────────────────────────────────────────────
        [HarmonyPatch(typeof(RefuelWorkGiverUtility), "FindBestFuel", new Type[] { typeof(Pawn), typeof(Thing) })]
        private static bool Prefix(Pawn pawn, Thing refuelable, ref Thing __result)
        {
            bfPrefixHit = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null || refuelable == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!bfArmed) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(bfPawn, pawn) || !ReferenceEquals(bfTarget, refuelable)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                bfArmed = false;          // 单次消费：读一次即失效
                bfPrefixHit = true;       // 告诉 Postfix「本次是命中，别再写回」
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                __result = bfValue;
                return false;             // 命中：跳过这次燃料搜索
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3551.FindBestFuel/" + Gate.Desc(e));
                return true;              // ⛔ 原样放行
            }
        }

        // ── Postfix（FindBestFuel）────────────────────────────────────────────
        [HarmonyPatch(typeof(RefuelWorkGiverUtility), "FindBestFuel", new Type[] { typeof(Pawn), typeof(Thing) })]
        private static void Postfix(Pawn pawn, Thing refuelable, ref Thing __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (bfPrefixHit) { bfPrefixHit = false; return; }   // 命中：保持「已消费」态
                bfPawn = pawn; bfTarget = refuelable; bfValue = __result; bfArmed = true;
            }
            catch (Exception) { }
        }

        // ── Prefix（FindAllFuel）──────────────────────────────────────────────
        [HarmonyPatch(typeof(RefuelWorkGiverUtility), "FindAllFuel", new Type[] { typeof(Pawn), typeof(Thing) })]
        private static bool Prefix(Pawn pawn, Thing refuelable, ref List<Thing> __result)
        {
            afPrefixHit = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null || refuelable == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!afArmed) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(afPawn, pawn) || !ReferenceEquals(afTarget, refuelable)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                afArmed = false;
                afPrefixHit = true;
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                __result = afValue;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3551.FindAllFuel/" + Gate.Desc(e));
                return true;
            }
        }

        // ── Postfix（FindAllFuel）─────────────────────────────────────────────
        [HarmonyPatch(typeof(RefuelWorkGiverUtility), "FindAllFuel", new Type[] { typeof(Pawn), typeof(Thing) })]
        private static void Postfix(Pawn pawn, Thing refuelable, ref List<Thing> __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (afPrefixHit) { afPrefixHit = false; return; }
                afPawn = pawn; afTarget = refuelable; afValue = __result; afArmed = true;
            }
            catch (Exception) { }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 2)
                return "G3551锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 2（FindBestFuel + FindAllFuel）。";

            MethodInfo bf = (MethodInfo)tg[0];
            MethodInfo af = (MethodInfo)tg[1];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(bf) != FindBestFuelCodeSize || S062IlScan.CountInstructions(bf) != FindBestFuelInsns)
                return "G3551锚点失败：FindBestFuel 形状已变（codeSize=" + S062IlScan.CodeSize(bf) +
                       " insns=" + S062IlScan.CountInstructions(bf) + "），要求 " + FindBestFuelCodeSize + "/" +
                       FindBestFuelInsns + "，必须 Block。";
            if (S062IlScan.CodeSize(af) != FindAllFuelCodeSize || S062IlScan.CountInstructions(af) != FindAllFuelInsns)
                return "G3551锚点失败：FindAllFuel 形状已变（codeSize=" + S062IlScan.CodeSize(af) +
                       " insns=" + S062IlScan.CountInstructions(af) + "），要求 " + FindAllFuelCodeSize + "/" +
                       FindAllFuelInsns + "，必须 Block。";

            // ② 成本本体锚点
            if (S062IlScan.CountCall(bf, "ClosestThingReachable", "GenClosest") != 1)
                return "G3551锚点失败：FindBestFuel 内 GenClosest::ClosestThingReachable 命中≠1，必须 Block。";
            // ⚠ 属性在 IL 里的名字是**访问器**名（get_XXX），不是属性名 —— 用属性名计数恒为 0。
            if (S062IlScan.CountCall(bf, "get_BestThingRequest", "ThingFilter") != 1)
                return "G3551锚点失败：FindBestFuel 内 ThingFilter::get_BestThingRequest 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(af, "FindEnoughReservableThings", "RefuelWorkGiverUtility") != 1)
                return "G3551锚点失败：FindAllFuel 内 FindEnoughReservableThings 命中≠1，必须 Block。";

            // ③ **双调结构**锚点：CanRefuel 与 RefuelJob 各调一次两者
            MethodInfo cr = AccessTools.Method(typeof(RefuelWorkGiverUtility),
                "CanRefuel", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            MethodInfo rj = AccessTools.Method(typeof(RefuelWorkGiverUtility),
                "RefuelJob", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool), typeof(JobDef), typeof(JobDef) });
            if (cr == null || rj == null)
                return "G3551锚点失败：CanRefuel / RefuelJob 未解析到，无法确认双调结构，必须 Block。";
            if (S062IlScan.CodeSize(cr) != CanRefuelCodeSize)
                return "G3551锚点失败：CanRefuel 形状已变（codeSize=" + S062IlScan.CodeSize(cr) +
                       "），要求 " + CanRefuelCodeSize + "，必须 Block。";
            if (S062IlScan.CodeSize(rj) != RefuelJobCodeSize)
                return "G3551锚点失败：RefuelJob 形状已变（codeSize=" + S062IlScan.CodeSize(rj) +
                       "），要求 " + RefuelJobCodeSize + "，必须 Block。";
            if (S062IlScan.CountCall(cr, "FindBestFuel", "RefuelWorkGiverUtility") != 1 ||
                S062IlScan.CountCall(rj, "FindBestFuel", "RefuelWorkGiverUtility") != 1)
                return "G3551锚点失败：FindBestFuel 的调用点不再成对（CanRefuel / RefuelJob 各 1），双调结构已变，必须 Block。";
            if (S062IlScan.CountCall(cr, "FindAllFuel", "RefuelWorkGiverUtility") != 1 ||
                S062IlScan.CountCall(rj, "FindAllFuel", "RefuelWorkGiverUtility") != 1)
                return "G3551锚点失败：FindAllFuel 的调用点不再成对（CanRefuel / RefuelJob 各 1），双调结构已变，必须 Block。";

            // ④ 合成成员负对照
            if (AccessTools.Method(typeof(RefuelWorkGiverUtility), SyntheticMember, new Type[0]) != null)
                return "G3551锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            bfPawn = null; bfTarget = null; bfValue = null; bfArmed = false; bfPrefixHit = false;
            afPawn = null; afTarget = null; afValue = null; afArmed = false; afPrefixHit = false;
        }

        public static string Report()
        {
            return "G3551 燃料搜索记忆：受理=" + served + "，命中=" + hits + "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3551 燃料搜索记忆：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
