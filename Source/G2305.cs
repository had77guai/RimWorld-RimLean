
// 承载条目迁往：G2288

// ═════════════════════════════════════════════════════════════════════════

//   本模块**已退役，零挂载，不提供任何优化**。
//
//   退役理由（机制实质重复即合并）：
//   本模块与 G2288、G473 同挂在 Verse.ColoredText::Resolve(TaggedString) 的前缀上，消的是同一段成本：

//   「无上限、无淘汰机制」。三者写集**完全重叠**：都改宿主同一个 cache（要么 Clear、要么逐条 Remove）。
//   阈值严格有序：G473 = 2000 < G2288 = 4096 < 本模块 = 8192。最小阈值先生效
//   ⇒ 同时装上时 G473 最先触发整表 Clear，Count 归零，本模块的 8192 阈值**永不成立**
//   ⇒ 本模块静默空转，而仪表仍显示「已挂载」——这比二选一更坏。
//   保留 G2288：它用渐进逐条 Remove 把 Count 钳到 2048，**从不做整表 Clear**，
//   恰好避开本模块合同自己承认的那条代价（整表清空 ⇒ 下一批查命全部走未命中路径重解析）；
//   fail-closed 面也更小（无高频抖动、无反序列化压力）。

//   ① 已由 G2288 消除；②「未命中路径执行三组正则 + Colorize」仍未消，部分覆盖不得记已修复的口径照旧。
//
//   停用方式：`Targets()` 返 `new MethodBase[0]`（返回空数组即不安装）
//   ⇒ 运行期零挂载；`Validate()` 返退役原因 ⇒ 运行期表可见 `BLOCK: …已退役…`，不静默。

//   ⛔ manifest 行保留不删（slot 下标 = manifest 行号；删行会让其后所有行整体前移 ⇒ 掩码静默错位）。
// ═════════════════════════════════════════════════════════════════════════
//
// ── 退役前的合同原文**逐字**保存在下方 `ContractHistory` 常量里（机制已不成立，仅作历史说明）。
//
using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2305", "ColoredText.Resolve 缓存无界增长（整表清空@8192）（已退役 2026-10-19）", 2, HostGen.V17)]
    public static class G2305
    {
        public static ModuleState State;
        public const string ContractId = "G2305.D9.6.coloredtext-resolve-cache-cap.v1";

        /// <summary>退役原因（单一真源，供 Validate / Diagnostics / Report 共用）。</summary>
        public const string RetirementReason =             "退役理由（机制实质重复即合并）：\n"
            +             "本模块与 G2288、G473 同挂在 Verse.ColoredText::Resolve(TaggedString) 的前缀上，消的是同一段成本 ——\n"
            +             "该成本即 Verse.ColoredText.cache 这个私有静态 Dictionary\n"
            +             "「无上限、无淘汰机制」。三者写集**完全重叠**：都改宿主同一个 cache（要么 Clear、要么逐条 Remove）。\n"
            +             "阈值严格有序：G473 = 2000 < G2288 = 4096 < 本模块 = 8192。最小阈值先生效\n"
            +             "⇒ 同时装上时 G473 最先触发整表 Clear，Count 归零，本模块的 8192 阈值**永不成立**\n"
            +             "⇒ 本模块静默空转，而仪表仍显示「已挂载」——这比二选一更坏。\n"
            +             "保留 G2288：它用渐进逐条 Remove 把 Count 钳到 2048，**从不做整表 Clear**，\n"
            +             "恰好避开本模块合同自己承认的那条代价（整表清空 ⇒ 下一批查命全部走未命中路径重解析）；\n"
            +             "fail-closed 面也更小（无高频抖动、无反序列化压力）。\n"
            +             "承载条目所指缓存无界增长问题迁往 G2288，**终态仍为「尚未完全覆盖」** —— G2288 只消 ①，\n"
            +             "②「未命中路径执行三组正则 + Colorize」仍未消，部分覆盖不得记已修复的口径照旧。";

        public const string ContractDescription =
            "⚠ 退役声明（与同靶模块机制重复）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + RetirementReason + "\n"
            + "停用方式：`Targets` 返回空数组（返回空数组即不安装），\n"
            + "`Validate` 返回本退役原因 ⇒ 运行期表可见 `BLOCK: …已退役…`，**不静默**。\n"
            + "⛔ 文件未删未移未改名；⛔ manifest 行保留不删（slot 下标 = manifest 行号，删行会静默错位）。\n"
            + "本文件的 ContractHistory 是退役前机制论证的**逐字存档**，描述的机制**现在不成立**，\n"
            + "只作历史说明，不是运行期合同。\n";

        /// <summary>退役前的合同原文，逐字存档。⚠ 机制已不成立，仅作历史说明。</summary>
        public const string ContractHistory =             "本模块消除的目标成本中的**第 ① 条**：\n"
            +             "  「ColoredText.Resolve 以全文为键的 Dictionary 缓存，cache 声明无淘汰机制 —— 只在极少数\n"
            +             "    事件（如外交关系变更）时全清，长会话中消息/信件/tooltip 文本大量入库使字典无界增长」。\n"
            +             "\n"
            +             "【覆盖条目】**⚠ 部分承载，条目记尚未完全覆盖。**\n"
            +             "  · 承载的部分 = 目标成本 ①「`cache` 无淘汰机制 ⇒ 无界增长」。\n"
            +             "  · **缺的那条路径 = ②「未命中路径执行三组正则依次 Replace + Colorize，\n"
            +             "    每次生成颜色标签新串」（1.7 IL 实测：DateTimeRegexes 列表循环、\n"
            +             "    CurrencyRegex、ColonistCountRegex，每组前各有一次\n"
            +             "    Colorize 分配）。**本模块未消除该路径。**\n"
            +             "    理由：那是**未命中路径的固有成本**——只要还保留缓存，真未命中时必然付；\n"
            +             "    唯一「消除」办法是取消缓存，而那会把成本 ① 原样放回。\n"
            +             "  ⇒ 按逐路径点名、缺一条即属部分覆盖的口径，**本条目不得记「已修复」**。\n"
            +             "  ⇒ 该条目终态应记 **尚未完全覆盖**；`模块` 列可填 `G2305`（承载了 ①），\n"
            +             "    但**不得**据本模块声称该条目已修复。\n"
            +             "\n"
            +             "【机制】Verse.ColoredText::Resolve(TaggedString) 上挂一个**只做容量治理**的前缀：\n"
            +             "  进入方法体前读一次宿主私有静态 `cache` 的 Count；\n"
            +             "  Count > 8192 ⇒ 调宿主自己的 `ColoredText::ClearCache()`。\n"
            +             "  ⛔ **前缀永远 return true** —— 不跳体、不写 __result、不改任何返回值。\n"
            +             "     本模块是「同族里唯一一个连跳体路径都没有的模块」：\n"
            +             "     因此不存在「前缀极性写反」这一类风险面（本模块从不跳原方法体，故无此风险形状）。\n"
            +             "\n"
            +             "【为什么不自己 new 一个字典去动】`cache` 是 Verse.ColoredText 的**私有静态**字段\n"
            +             "  （实测 static / initonly=False / public=False）。本模块**只读它的 Count**，\n"
            +             "  清空一律走宿主公开的 `ClearCache()`，⛔ 不反射写字段、不 new 对象顶替\n"
            +             "  ⇒ 即使某天宿主把 `cache` 整个重新赋成新字典，本模块也仍然正确（每次重新读字段）。\n"
            +             "\n"
            +             "【R3 安全阀】① State 未激活 / 非主线程 ⇒ 直接 return true；\n"
            +             "  ② `cache` 字段取不到 / 取到的不是 Dictionary<String,String> ⇒ return true（不治理，放行）；\n"
            +             "  ③ `ClearCache()` 反射不到 ⇒ return true（不治理，放行）；\n"
            +             "  ④ catch 一律 return true —— 本前缀**从不跳体**，catch 分支无「不写 __result」的风险。\n"
            +             "\n"
            +             "【R4 生效性核对】本机制**不含时间窗 / 节奏门 / 计数门**：判定是「Count 是否超上限」，\n"
            +             "  与帧率、tick 节奏完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 一次不触发」的静默空转。\n"
            +             "  ⚠ 上限 8192 是**容量阈值**不是节奏门：它在任意长会话里都会真的被越过\n"
            +             "  （条目所指场景：长会话 + 大量消息/信件/tooltip 文本入库），不需要等特定节奏。\n"
            +             "\n"
            +             "【行为差异面】**仅一处，且是有意为之**：\n"
            +             "  原版在长会话里 cache 会一直增长到「进程生命周期内见过的全部不同文本条数」；\n"
            +             "  本模块让它在 8192 条后被清空。玩家可观察差异 =\n"
            +             "  **驻留内存下降**（这正是被点名要治的），**渲染出的文字内容一字不变**。\n"
            +             "  ⚠ 未命中后重新走三组正则的结果与首次完全相同（Resolve 对 RawText 是确定性的纯函数，\n"
            +             "     宿主自己在外交关系变更时也是直接 ClearCache 后重算，从未依赖过旧条目），\n"
            +             "     所以「清空」不引入任何内容差异 —— 这也是本模块敢复用宿主 ClearCache 的依据。\n";

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 特敏探针：退役零挂载，无每调用补丁路径（Targets 空数组、Validate 恒退役、Install 空）。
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
            return "G2305 退役：零挂载，机制未生效；承载条目已迁往 G2288";
        }

        public static string Report()
        {
            return RetirementReason;
        }
    }
}
