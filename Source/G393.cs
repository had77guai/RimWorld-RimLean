
// 承载条目迁往：G2301

// ═════════════════════════════════════════════════════════════════════════

//   本模块**已退役，零挂载，不提供任何优化**。
//
//   退役理由（机制实质重复 ⇒ 合并）：
//   本模块与 G2301 消的是**同一段成本** —— RimWorld.GenLabel.labelDictionary 触顶 2000 后
//   整表 Clear 造成的抖动面。写集**完全重叠**：两者最终都对该宿主私有静态字典做
//   「渐进淘汰到 1000」，连目标容量都相同。差别只在实现形态：
//   本模块 = [HarmonyTranspiler]，把 `Clear` 指令同宽换成自写的 EvictInsteadOfMassClear；

//   ⇒ 原版 Clear **永不执行**、原体其余部分一字未改。
//   保留 G2301：前缀形态**不重写任何宿主 IL**，不必承担转译器在本工程的全部形态风险
//   （G2320 是本工程唯一另一个转译器，也被标注为最脆弱的一处）；
//   且 G2301 让原体原封不动跑完，本模块则是改写宿主方法体本身。
//   两者并存时 G2301 先把 Count 压到 1000 ⇒ 本模块改写后的 Clear 也**永不执行**
//   ⇒ 本模块静默空转而计数器仍显示已挂载。

//   迁往后两条**终态均仍属部分覆盖、尚未全部完成**（两条均为部分覆盖，本模块原本也未据此计入成果）。
//
//   停用方式：`Targets()` 返 `new MethodBase[0]`（空数组 ⇒ 不装）
//   ⇒ 运行期零挂载；`Validate()` 返退役原因 ⇒ 运行期表可见 `BLOCK: …已退役…`，不静默。

//      删行会让其后所有行整体前移 ⇒ 掩码静默错位）。
// ═════════════════════════════════════════════════════════════════════════
//
// ── 退役前的合同原文**逐字**保存在下方 `ContractHistory` 常量里（机制已不成立，仅作历史机制说明）。
//
using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G393", "GenLabel 标签缓存触顶由整体清空改为有界逐出（已退役 2026-10-19）", 2, HostGen.V17)]
    public static class G393
    {
        public static ModuleState State;
        public const string ContractId = "G393.D13.1.genlabel-watermarked-eviction.v1";

        /// <summary>退役原因（单一真源，供 Validate / Diagnostics / Report 共用）。</summary>
        public const string RetirementReason =             "退役理由（机制实质重复 ⇒ 合并）：\n"
            +             "本模块与 G2301 消的是**同一段成本** —— RimWorld.GenLabel.labelDictionary 触顶 2000 后\n"
            +             "整表 Clear 造成的抖动面。写集**完全重叠**：两者最终都对该宿主私有静态字典做\n"
            +             "「渐进淘汰到 ...」，连目标容量都相同。差别只在实现形态：\n"
            +             "本模块 = [HarmonyTranspiler]，把 `Clear` 指令同宽换成自写的 EvictInsteadOfMassClear；\n"
            +             "G2301 = 前缀，先把 Count 降到 1000，使原体那条 `Count <= 2000` 恒真\n"
            +             "⇒ 原版 Clear **永不执行**、原体其余部分一字未改。\n"
            +             "保留 G2301：前缀形态**不重写任何宿主 IL**，不必承担转译器在本工程的全部形态风险\n"
            +             "（G2320 是本工程唯一另一个转译器，也被标注为最脆弱的一处）；\n"
            +             "且 G2301 让原体原封不动跑完，本模块则是改写宿主方法体本身。\n"
            +             "两者并存时 G2301 先把 Count 压到 1000 ⇒ 本模块改写后的 Clear 也**永不执行**\n"
            +             "⇒ 本模块静默空转而计数器仍显示已挂载。\n"
            +             "承载成本归属改记 G2301：D13.1#00108 与 D9.4#00135 两条点名同一段触顶清空成本，\n"
            +             "迁往后两条**终态均仍属部分覆盖、尚未全部完成**（两条均为部分覆盖，本模块原本也未据此计入成果）。";

        public const string ContractDescription =
            "⚠ 退役声明（2026-10-19）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + RetirementReason + "\n"
            + "停用方式：`Targets` 返回空数组（空数组 ⇒ 不装），\n"
            + "`Validate` 返回本退役原因 ⇒ 运行期表可见 `BLOCK: …已退役…`，**不静默**。\n"
            + "⛔ 文件未删未移未改名；⛔ manifest 行保留不删（slot 下标 = manifest 行号，删行会静默错位）。\n"
            + "本文件的 ContractHistory 是退役前机制论证的**逐字存档**，描述的机制**现在不成立**，\n"
            + "仅作说明，不构成运行期行为。\n";

        /// <summary>退役前的合同原文，逐字存档。⚠ 机制已不成立，仅作历史机制说明。</summary>
        public const string ContractHistory =             "本模块消除 D13.1#00108（原编号 D13.1-097）点名的成本：\n"
            +             "⚠ 跨维度同一成本追加登记（2026-10-17 补充，复核时查出）：D9.4#00135\n"
            +             "点名的是同一段 GenLabel.labelDictionary 触顶清空 ⇒ 本模块消的正是它。\n"
            +             "该条**仍按部分覆盖处理、尚未全部完成**（复核时核的是「机制实质重复」而非「所列成本是否全部覆盖」）；\n"
            +             "此处只登记**成本归属**，不改终态。提回已修复须先过全覆盖判定。\n"
            +             "依据：IL 实读 + 运行期实测 G393 PASS(null)/ALLOW + manifest 已登记。\n"
            +             "RimWorld.GenLabel 的 labelDictionary 在 Count>2000 时整体 Clear，\n"
            +             "该批未命中随即全部重走 NewThingLabel 的多级字符串拼接 ⇒ 一次集中字符串分配尖峰。\n"
            +             "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B），该策略原样存在且恰有 2 处：\n"
            +             "  GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean)  74 条指令\n"
            +             "    IL callvirt get_Count / IL ldc.i4 ... / IL ble.s -> IL\n"
            +             "    IL callvirt Dictionary::Clear        ← ★补丁点\n"
            +             "  GenLabel::ThingLabel(BuildableDef,ThingDef,Int32)  33 条指令\n"
            +             "    IL callvirt get_Count / IL ldc.i4 ... / IL ble.s -> IL\n"
            +             "    IL callvirt Dictionary::Clear        ← ★补丁点\n"
            +             "改什么：callvirt Clear(5 字节, 弹1推0) -> call G393.EvictInsteadOfMassClear(IDictionary)(5 字节, 弹1推0)\n"
            +             "  栈形逐槽相同 ⇒ 所有分支偏移与异常子句原样保留，不需要改块结构。\n"
            +             "为什么不改变可观测结果：\n"
            +             "  · 缓存是纯记忆化：命中返回旧串，未命中走 NewThingLabel 重算；\n"
            +             "    NewThingLabel 的入参里没有 labelDictionary ⇒ 命中与否拿到**同一个字符串**；\n"
            +             "  · 内存上限不变：`Count > 2000` 是原版守卫、一字未改，峰值仍是 2000 条；\n"
            +             "    只是触顶时从「清到 0」变成「逐出到 1000」⇒ 稳态 miss 率约减半且不再全量抖动。\n"
            +             "  · GenLabel.ClearCache()（mod 对外清缓存 API）**不被触碰**，由负对照断言。\n"
            +             "安全阀：\n"
            +             "  1. 锚点：两处补丁点各自的 6 指令序列\n"
            +             "     [ldsfld labelDictionary][callvirt get_Count][ldc.i4 2000][ble.s]\n"
            +             "     [ldsfld labelDictionary][callvirt Clear]\n"
            +             "     必须**各恰为 1**；任一 ≠1 ⇒ 该方法原样返回、该方法不改写。\n"
            +             "  2. 完整性断言：RimWorld.GenLabel 全类型内 ldc.i4 2000 恰为 2 ⇒ 确认没有漏网的第三处。\n"
            +             "  3. 负对照：GenLabel.ClearCache() 内 callvirt Clear 恰 1 处、且 ldc.i4 2000 为 0\n"
            +             "     ⇒ 证明本判据不会把 mod 对外的「全清」API 也改掉（它没有 2000 守卫）。\n"
            +             "  4. 门未开（Gate.CanUse 假）⇒ 原样返回方法体，一个字节都不改。\n"
            +             "  5. 逐出过程自身抛异常 ⇒ Gate.Block 并放弃逐出（缓存保持原状，不影响正确性）。\n"
            +             "  6. 逐出只发生在原版守卫 Count>2000 已判真的分支内 ⇒ 平时零开销。";

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针槽位：已退役零挂载：Targets() 空数组且 Validate 恒返回退役理由，无任何补丁方法 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        // ⚠ 已退役。零挂载 ⇒ 运行期零补丁。
        //   ⛔ 这里**不能**留任何带 Harmony 属性的补丁方法（理由见文件头）。
        public static MethodBase[] Targets()
        {
            return new MethodBase[0];   // 已退役：零挂载
        }

        public static void Install(Harmony harmony)
        {
            // 已退役：绝不挂任何补丁。
        }

        public static string Validate()
        {
            return RetirementReason;
        }

        public static void Clear() { }

        public static string Diagnostics()
        {
            return "G393 退役：零挂载，机制未生效；承载条目已迁往 G2301";
        }

        public static string Report()
        {
            return RetirementReason;
        }
    }
}
