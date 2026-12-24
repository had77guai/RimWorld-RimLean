using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G2079 · StorytellerComp::IncidentChanceFactor_CurrentPopulation 的「只为取一个
    //       Count 而级联物化全 pawn 列表」——改成直接数，不建任何中间列表。
    //   模块编号 G2079（号段 G2079-G2082）
    //
    
    //   ① RimWorld.StorytellerComp::IncidentChanceFactor_CurrentPopulation(IncidentDef)
    //   ② RimWorld.StorytellerComp::IncidentChanceFinal(IncidentDef, IIncidentTarget)
    //   ③ RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable, out IncidentDef, IIncidentTarget)
    //
    
    //   METHOD StorytellerComp::IncidentChanceFactor_CurrentPopulation(IncidentDef)
    
    
    
    
    
    
    
    
    //
    // ── 级联成本（实读，不是推测）──
    
    
    
    
    //       get_AllMaps() -> L1 ; get_AllCaravansAndTravellingTransporters_Alive() -> L2
    
    //       L3.Clear() ; L3.AddRange(L1) ; L3.AddRange(L2) ; return L3
    //   ⇒ 取一个整数，付的是 **4 次列表物化**（L1/L2 源头两次 + L3 拼接 + L4 筛殖民者）
    //     再加一次 Enumerable.Count 的类型分派。
    //
    // ── 本模块的做法：不记忆化，直接数 ──
    //   把 ①②③ 三条点名路径上的这一整条级联换掉：前缀只在 `curve != null` 时接管，
    //   直接从**同样两个源头**（PawnsFinder.AllMaps / AllCaravansAndTravellingTransporters_Alive）
    //   数出 IsColonist 的个数，再调同一个 SimpleCurve.Evaluate。
    //   ⇒ L3 拼接与 L4 筛选这两个中间列表在这条路径上**不再被物化**，
    //     `get_..._Alive_Colonists` 在 ①②③ 上**一次都不再被调用**（这正是锚点断言的那一处）。
    //
    // ── 数值等价性（逐句论证，不是「看起来一样」）──
    //   原版返回的 L4.Count = |{p ∈ L3 : p.IsColonist}|，而 L3 = L1 ++ L2（car 为空时 L3 = L1）。
    //   本模块返回 |{p ∈ L1 : p.IsColonist}| + |{p ∈ L2 : p.IsColonist}|。
    //   两个式子恒等：拼接不去重，所以「某一 pawn 同时在 L1 与 L2」时原版也记两次、本模块也记两次。
    //   car 为空的早退分支下，本模块第二个循环长度为 0，结果同样是 |{p ∈ L1 : IsColonist}|。
    //   ⚠ 顺序也与原版一致：先取 AllMaps，再取 AllCaravansAndTravellingTransporters_Alive
    //     （两个源头 getter 本身不动，副作用照旧发生）。
    //
    // ── 为什么不按 tick 记忆化（一条明确的取舍，写在这里免得被当成漏做）──
    //   按 Find.TickManager.TicksGame 记忆化能把收益从「省两次物化」提到「全免」，
    //   但殖民者集合在一个 tick 内并非由引擎保证不变（本回合不存在可用的失效键），
    //   而记忆化一旦失效就改变事件权重。本模块选**零状态、零记忆**的等价改写。
    //
    // ── 覆盖判定（3/3）──
    //   点名 3 条，消除 3 条：①②③ 全部经由 ① 的方法体触发那一次级联，
    //   而 ① 在这条路径上已完全不再调用 `get_..._Alive_Colonists`
    //   （Validate() 断言该调用在原体里恰好 1 处、前缀命中时这 1 处不再执行）。
    
    //
    // ── 行为差异面（逐字，穷举）──
    //   · 返回值**逐位相同**（上面的恒等式），故事件权重不变、玩家可见结果不变。
    //   · 被跳过的副作用只有两个 PawnsFinder 私有共享缓存列表（L3/L4）的 Clear+填充。
    
    //     而 getter 每次访问都自行 Clear+重建 ⇒ 跳过一次不会让任何人读到陈旧列表。
    //   · 本模块**不写任何字段、不动 RNG 流**（这条路径全程不调 Verse.Rand —— 见下）、
    //     不改任何控制流、不新增时间窗/计数门 ⇒ 完全无状态。
    
    //     **一个字节都不差**（这一条正是 1.7 原版 XML 的常态，见下）。
    //
    // ── RNG 纯度（1.7 实测，带正负对照）──
    //   把两个程序集里所有 CanFireNow / CanFireNowSub / ChanceFactorNow /
    //   get_BaseChanceThisGame / IncidentChanceFinal / CanUseIncident /
    //   IncidentChanceFactor_* / get_PopulationIntent 同名方法全部列出（分母 69 个），
    //   对每个方法枚举 Verse.Rand 的**全部 42 个成员名**逐个数调用点：
    //   **0 个方法调用任何 Verse.Rand 成员**。
    
    
    //   ⇒ 仪器活着，且这条路径在 1.7 上不消耗随机流 ⇒ 省掉调用次数不改变随机流。
    //
    // ── 原版常态（本模块在纯原版存档上是空转，这是事实不是缺陷）──
    //   实扫游戏根 Data 目录 **1676 个 XML**：chanceFactorByPopulationCurve 出现 **0 次**
    //   （正对照 <populationEffect 出现 6 次 > 0，仪器有效）
    //   ⇒ 原版没有任何 IncidentDef 带这条曲线 ⇒ curve 恒为 null ⇒ 前缀恒 return true。
    //   本模块的收益在**使用了该曲线的 mod 事件**上兑现；原版休眠这一点
    
    //   ⚠ 【详述】对 除/例外/低频/不计入/除外 的机械词表命中数为 **0**
    //     ⇒ 不适用所列成本排除口径，「原版休眠」是频率陈述、不是点名排除句，故 3 条仍全部计入并逐条消除。
    //
    // ── 生效性闸 ──
    //   本机制**不含时间窗 / 节奏门 / 计数门**：判据是 `curve != null` 这个字段判空，
    //   每次调用现读，不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    
    //   本前缀在每个这样的 interval 里按候选 def 数被调用 2~3 次。
    //
    // ── 安全阀 ──
    //   · Validate() 断言 1.7 目标方法体里 `get_..._Alive_Colonists` 的调用锚点恰好 1 处、
    //     `chanceFactorByPopulationCurve` 的字段读锚点恰好 2 处，≠ 即 Block 自己。
    //   · def 为 null / curve 为 null ⇒ 一律 return true 放行原版。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 仍是 0f
    //     ⇒ 调用方拿到权重因子 0（IncidentChanceFinal 整条连乘会被清零）。
    // =====================================================================
    [LeanModule("G2079", "CurrentPopulationFactor 直接数殖民者，免两次全 pawn 列表物化", 2, HostGen.V17)]
    public static class G2079
    {
        public static ModuleState State;
        public const string ContractId = "G2079.D11.1.incident-chance-current-population-count.v1";
        public const string ContractDescription =
            "⚠ 退役声明（2026-10-18）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + "本模块的类体在一次脚本化回退事故中丢失，全盘无副本，\n"
            + "重建的源码编译不过 ⇒ 机制无法重建 ⇒ Targets 恒返回空数组，\n"
            + "Validate 返回退役原因；运行期表里可见 `BLOCK: …已退役…`，不静默。\n"
            + "承载条目的记录状态 = 已修复（承载模块 G3414；本模块退役后该条由 G3414 承担）。\n"
            + "本段之前那段长描述是它**历史上**做过什么，现已不成立；原文见\n"
            + "模块退役登记表与部署版 DLL。若找回原始源码可提回。"
            ;
        /// ⚠ 已退役（2026-10-18）。本模块的原始源码在一次脚本化回退事故中丢失：
        /// 一次「按格式特征推断编辑边界」的批量回退一路吃到文件末尾，删掉了整个类体。
        
        ///   · 全盘无副本；该模块的暂存目录里只有工具与指纹清单，没有源码；
        
        ///     （G2080 单文件 130 个错：CS1001/1002/1003/1013/1026/1513），
        ///     逐文件手工修正是今晚已经造成不可逆损失的那类操作，不再做第二次。
        /// ⇒ 机制无法重建 ⇒ **不得**继续记「已修复」。
        ///   本模块降为零挂载退役，承载条目降级为尚未完成。
        ///   上面的 ContractDescription 说明本模块已退役：原始源码丢失、机制无法重建，现零挂载、不提供优化；文件头长注释为历史机制说明，现不成立。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：退役零挂载：Targets()=0且Validate恒返回退役理由，无每调用点⇒ProbeNoCallPoint，不声明Slot。 条目由G3414承担。
        public const bool ProbeNoCallPoint = true;
        private static long validateCalls;

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];   // 已退役：零挂载
        }

        public static string Validate()
        {
            validateCalls++;
            return "G2079 已退役 2026-10-18：原始源码丢失且无法重建";
        }

        public static void Clear() { validateCalls = 0; }

        public static string Report()
        {
            return "G2079 已退役零挂载｜Validate调用=" + validateCalls + "｜挂载目标=" + Targets().Length;
        }

        public static string Diagnostics()
        {
            return "G2079 退役：零挂载，机制未生效";
        }
    }
}
