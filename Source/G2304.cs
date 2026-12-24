
// 承载条目迁往：G528

// ═════════════════════════════════════════════════════════════════════════

//   本模块**已退役，零挂载，不提供任何优化**。
//
//   退役理由（机制实质重复即合并）：
//   本模块与 G528 挂在**同一方法** Verse.ColoredText::StripTags(String) 上，机制**逐条同形**：
//   都是前缀命中时写 __result 并 return false 跳过那两条 Regex.Replace；前缀未命中时
//   return true 放行原体；都由后缀把本次结果写回记忆表；两张表都带容量上限且触顶整表作废；
//   对「StripTags 是纯函数」这一前提给出的是同一套论证。
//   写集重叠（都只写各自记忆表，都只读宿主 StripTags 的结果）。
//   差别只在容量与守卫措辞，**不改变机制形态** ⇒ 属机制实质重复，不是可共存的两条正交路径。
//   保留 G528：它已吸收过一次同类合并（原 G533 并入 G528），合同里已把「同装两张等容量表并行、
//   各记一遍」的后果写实，并核对过 null 入参不记这一点；G528 的记忆表容量 1024、
//   超限整表作废重建，不存在「淘汰后旧值错误复用」。

//   （Text::CalcSize / Text::CalcHeight / GenUI::GetSizeCached / Letter::DrawButtonAt /
//   Colorize）全部经 StripTags 这一个汇点，G528 记忆化 StripTags 即等效消除那两处正则替换；
//   度量语义不变（GUIStyle.CalcSize/CalcHeight 仍每次实时调用，不存在陈旧尺寸）。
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
    [LeanModule("G2304", "Text 测量路径 StripTags 结果记忆化（已退役 2026-10-19）", 2, HostGen.V17)]
    public static class G2304
    {
        public static ModuleState State;
        public const string ContractId = "G2304.D9.6.coloredtext-striptags-bounded-cache.v1";

        /// <summary>退役原因（单一真源，供 Validate / Diagnostics / Report 共用）。</summary>
        public const string RetirementReason =             "退役理由（机制实质重复即合并）：\n"
            +             "本模块与 G528 挂在**同一方法** Verse.ColoredText::StripTags(String) 上，机制**逐条同形**：\n"
            +             "都是前缀命中时写 __result 并 return false 跳过那两条 Regex.Replace；前缀未命中时\n"
            +             "return true 放行原体；都由后缀把本次结果写回记忆表；两张表都带容量上限且触顶整表作废；\n"
            +             "对「StripTags 是纯函数」这一前提给出的是同一套论证。\n"
            +             "写集重叠（都只写各自记忆表，都只读宿主 StripTags 的结果）。\n"
            +             "差别只在容量与守卫措辞，**不改变机制形态** ⇒ 属机制实质重复，不是可共存的两条正交路径。\n"
            +             "保留 G528：它已吸收过一次同类合并（原 G533 并入 G528），合同里已把「同装两张等容量表并行、\n"
            +             "各记一遍」的后果写实，并核对过 null 入参不记这一点；G528 的记忆表容量 1024、\n"
            +             "超限整表作废重建，不存在「淘汰后旧值错误复用」。\n"
            +             "承载条目所指文本测量问题迁往 G528，**该条记录终态为「尚未完全覆盖」**（全量覆盖度复核：部分覆盖 ⇒ 不记「已修复」；G528 只记忆化 StripTags，该条所指的「测量结果无任何缓存」缺口仍在）—— 该条所指的 5 个成员\n"
            +             "（Text::CalcSize / Text::CalcHeight / GenUI::GetSizeCached / Letter::DrawButtonAt /\n"
            +             "Colorize）全部经 StripTags 这一个汇点，G528 记忆化 StripTags 即等效消除那两处正则替换；\n"
            +             "度量语义不变（GUIStyle.CalcSize/CalcHeight 仍每次实时调用，不存在陈旧尺寸）。";

        public const string ContractDescription =
            "⚠ 退役声明（与同靶模块机制重复）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + RetirementReason + "\n"
            + "停用方式：`Targets` 返回空数组（返回空数组即不安装），\n"
            + "`Validate` 返回本退役原因 ⇒ 运行期表可见 `BLOCK: …已退役…`，**不静默**。\n"
            + "⛔ 文件未删未移未改名；⛔ manifest 行保留不删（slot 下标 = manifest 行号，删行会静默错位）。\n"
            + "本文件的 ContractHistory 是退役前机制论证的**逐字存档**，描述的机制**现在不成立**，\n"
            + "只作历史说明，不是运行期合同。\n";

        /// <summary>退役前的合同原文，逐字存档。⚠ 机制已不成立，仅作历史说明。</summary>
        public const string ContractHistory =             "本模块消除的这一部分成本：\n"
            +             "  「Text.CalcSize/CalcHeight 对含 '<' 的文本每次调用先 StripTags()（双正则替换生成新字符串）\n"
            +             "    再调 GUIStyle.CalcSize，无任何结果缓存；Colorize 生成的 <color=#> 标签使信件标签文本\n"
            +             "    必然含 '<'，即信件/tooltip 测量路径全部走正则替换慢路径」。\n"
            +             "\n"
            +             "【覆盖条目】文本测量正则替换问题。**仅此一条**。\n"
            +             "  同类其余条目由其余模块分别判定，**不在本模块合同内**，\n"
            +             "  不得据本模块声称那三条已修复。\n"
            +             "\n"
            +             "【逐处成本对照 · 5 个相关方法逐个交代】\n"
            +             "  ① Verse.Text::CalcSize(String)          —— 体内 IL 调 StripTags ⇒ **已消**（经汇点）\n"
            +             "  ② Verse.Text::CalcHeight(String,Single) —— 体内 IL 调 StripTags ⇒ **已消**（经汇点）\n"
            +             "  ③ Verse.GenUI::GetSizeCached(String)    —— 体内 IL 调 StripTags，**且早于**\n"
            +             "     IL 的 TryGetValue ⇒ 连它自己的缓存命中路径都在付两次正则替换 ⇒ **已消**\n"
            +             "  ④ Verse.Letter::DrawButtonAt(Single)    —— 体内 IL 调 Text::CalcSize ⇒ **已消**（经汇点）\n"
            +             "  ⑤ Verse.ColoredText::Colorize(...)      —— ⚠ 它是**致因**不是成本点：条目说明用它的\n"
            +             "     「生成 <color=#> 标签」来解释「为什么信件文本必然含 '<'」。1.7 IL 实读 Colorize 两个重载\n"
            +             "     （TaggedString 版 14 字节 / String 版 18 字节，后者为 String.Format + ToHtmlStringRGBA）\n"
            +             "     **均不含任何正则**。本模块不去碰它：Colorize 造标签这件事本身不是被点名的成本，\n"
            +             "     而「带 '<' 的文本每次测量付两次正则替换」才是，且已被本模块在汇点处整体消除。\n"
            +             "\n"
            +             "【目标成本的三链全覆盖论证】所指第二条成本是「信件标签、tooltip TipRect、\n"
            +             "  悬停文本三链均未接入缓存」。这三条链**没有一条**能绕过 CalcSize/CalcHeight/GetSizeCached\n"
            +             "  直接量文本（1.7 IL：DrawButtonAt→CalcSize 已直读；TipRect 类名在 1.7 上不存在，\n"
            +             "  故以「一切文本测量最终都落到 GUIStyle.CalcSize/CalcHeight」为准），\n"
            +             "  而三者落到的 StripTags 已被本模块缓存 ⇒ **三链的正则成本同时归零**，无遗漏路径。\n"
            +             "  ⚠ TipRect 在 1.7 上按该名查不到\n"
            +             "  （实测 Verse.TipRect 类型不存在）；并不据此否定该链，只把该链的覆盖\n"
            +             "  论证落在「所有文本测量必经 StripTags」这个更强的事实上。\n"
            +             "\n"
            +             "【机制】Harmony 前缀 + 后缀的有界结果缓存，挂在 Verse.ColoredText::StripTags(String)：\n"
            +             "  · 前缀命中 ⇒ __result = 缓存值 ; return false（跳过两次正则替换）。\n"
            +             "  · 前缀未命中 ⇒ return true（原体照跑，两次 Regex.Replace 正常执行）。\n"
            +             "  · 后缀 ⇒ 把本次 __result 写回缓存。\n"
            +             "  ⛔ 不改度量语义：GUIStyle.CalcSize/CalcHeight **仍每次实时调用**，\n"
            +             "     只有「剥标签」换成查表 ⇒ 字体/分辨率变化时尺寸照常跟随，不存在陈旧尺寸。\n"
            +             "\n"
            +             "【R3 安全阀】① State 未激活 / 非主线程 ⇒ return true 原样放行；\n"
            +             "  ② 入参 s 为 null ⇒ return true（null 语义不猜，直接放行）；\n"
            +             "  ③ 缓存计数/清理任一步抛异常 ⇒ catch 一律 return true（**绝不**在 catch 里\n"
            +             "     return false —— 那样会跳体又不写 __result，调用方拿到 default(string)=null）。\n"
            +             "\n"
            +             "【R4 生效性核对】本机制**不含时间窗 / 节奏门 / 计数门**：判定是「键在不在字典里」，\n"
            +             "  与帧率、tick 节奏完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 一次不触发」的静默空转。\n"
            +             "\n"
            +             "【容量与淘汰】上限 2000 条（**照抄同族先例** Verse.GenUI::GetSizeCached 自己的\n"
            +             "  labelWidthCache：Count 超上限即 Clear()，见其 IL 中的上限判断）。\n"
            +             "  超限整表清空而非逐条淘汰 ⇒ O(1) 且与原版 GetSizeCached 的行为形状一致；\n"
            +             "  代价是一次命中率回落（与原版清 labelWidthCache 时完全同型，不引入新行为面）。\n"
            +             "\n"
            +             "【行为差异面】设计上为零。StripTags 是纯函数（出参只由入参 s 与两个 readonly 正则决定），\n"
            +             "  缓存返回的值与原版逐字相同；唯一可观察差别是「同一 s 的第二次及以后调用不再新建\n"
            +             "  两个中间字符串」——那是本模块要消除的成本本身，不是语义差异。\n"
            +             "  ⚠ 若目标程序集上 XMLRegex/TagRegex 不再是 static+initonly（1.7 后续换代改了形状），\n"
            +             "     Validate() 锚点⑤ 会判失败并 Block 本模块，缓存不会带着陈旧正则跑。\n";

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
            return "G2304 退役：零挂载，机制未生效；承载条目已迁往 G528";
        }

        public static string Report()
        {
            return RetirementReason;
        }
    }
}
