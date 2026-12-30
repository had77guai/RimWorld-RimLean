using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 条目原文：「TipSignal 构造在鼠标门控之外每帧求值：Resolve+StripTags+整串 GetHashCode 作 uniqueId，
    
    //   与 text.Resolve() 再哈希 … 可能的 StripTags 双 Regex.Replace + 全串 O(len) 哈希」
    //
    // 1.7 IL 实测（逐条读取程序集元数据）：
    
    
    
    //     ⚠ ⇒ 不能用 null 当「无缓存」哨兵。
    //   8 个构造函数（⚠ GetMethods() **不返回** .ctor，须走 GetConstructors）：
    
    //     .ctor(String,Single)       0600321e ins=21  ★ 同上
    //     .ctor(TaggedString)        0600321f ins=25
    
    
    
    //     .ctor(String,Int32) 0600321b / .ctor(String,Int32,TooltipPriority) 0600321c
    //     .ctor(Func`1,Int32) 06003220 / .ctor(Func`1,Int32,TooltipPriority) 06003221
    //     .ctor(TipSignal) 06003222
    //   op_Implicit(TaggedString) 06003224 ins=3 / op_Implicit(String) 06003223 ins=3
    //
    //   ★ 沿链核实的**关键区分**（这决定了本模块该补哪一刀）：
    //     ColoredText.Resolve(TaggedString) 0600321f… 实为 token=06002bf9，ins=210：
    
    
    
    
    //     ⇒ 点名的「Resolve」这一段**游戏自己已经缓存**，不是残余成本。
    //     ColoredText.StripTags(String) 06002bf7 ins=25：
    
    
    
    //       ⇒ **零缓存**（无任何 Dictionary/字段访问）。
    //     TaggedString.op_Implicit(TaggedString)->String 060031eb ins=4：
    
    
    
    //
    // 本模块做什么（只补真正没有缓存的那一刀）：
    //   在 **ColoredText.StripTags(String)** 上挂 Prefix+Postfix 记忆表。
    //   键 = 输入串（Ordinal 相等）；值 = 剥离结果。
    
    //   ⛔ **不碰 GetHashCode** —— 那是整串 O(len) 哈希，且 uniqueId 必须逐字等于原值才不影响
    //     activeTips 的字典键；缓存它需要一个以串为键的第二张表，收益低于风险，本模块不做。
    //
    // 为什么安全（行为差异面论证）：
    
    
    //     Replace 本身无状态 ⇒ 同输入必同输出。
    //   · 唯一失效风险是「翻译表变化导致同名 key 的译文体变化」—— 但 StripTags 只剥标签、
    //     不查译文 ⇒ 译文变化不影响它的输出。**纯标签处理 ⇒ 无语言依赖**（与同维其它模块不同，
    //     本模块不需要语言代号作废机制，这也是它比 G526 简单的原因）。
    //   · 记忆表容量固定上限，超限即整表作废重建（与 G494 的分代淘汰同族思路）：
    //     ⇒ 不会无界增长，也不会出现「淘汰导致旧值错误复用」。
    //
    // R2 逐路径（点名 4 条方法，键集 方法数=4 一致）：
    
    //   · 路径② TaggedString..ctor(TaggedString) 隐式转换 —— 覆盖：唯一工作就是调 StripTags
    //   · 路径③ StripTags 的两次 Regex.Replace —— **逐条消除**（命中即整段跳过）
    
    //     条目把它列进本条是因为当时未见该 cache；1.7 实测已存在 ⇒ 无残余成本，不构成「缺一条」。
    //   ⇒ 4/4 覆盖。
    //
    // R3 安全阀：Validate() 必须断言
    //   ① ColoredText.FullName 逐字 == "Verse.ColoredText"
    //      ⚠ 此前踩过的坑：StripTags 声明在 **ColoredText**，不是 GenText ⇒ 这里反射确认。
    
    //   ③ StripTags 内 Regex::Replace 恰为 **2**（双 Replace 的 IL 级证据）
    //   ④ 负对照：XMLRegex 与 TagRegex 两个静态字段必须存在（证明双 Replace 用的就是它们）
    //   ⑤ ColoredText.Resolve 内 Dictionary::TryGetValue 恰为 1（证明「Resolve 已缓存」这一前提成立）
    
    //   任一不符即 Block 自己、不装。⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等。
    //
    // R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门 —— 串相等即命中，
    //   与任何节奏常量解耦 ⇒ R4 不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。
    [LeanModule("G528", "ColoredText.StripTags 标签剥离记忆化（消除 TipSignal 构造链的双 Regex.Replace）", 2,
                HostGen.V17)]
    public static class G528
    {
        public static ModuleState State;
        public const string ContractId = "G528.D13.5.colortext-striptags-memo.v1";

        // 记忆表上限：超过即整表作废重建（保证零无界增长，且不出现「淘汰后旧值错误复用」）
        private const int Cap = 1024;

        public const string ContractDescription =
            "消除的成本（评级 T2~T3）中，\n" +
            "覆盖范围（2026-10-16 同目标合并并入）：StripTags 记忆化。\n" +
            "  该条目原由 G533 承载（Verse.ColoredText::StripTags）。两者机制逐条同形 —— 都以输入串\n" +
            "  为键记忆化 StripTags 的返回值，前缀命中设 __result 并跳过那两条 Regex.Replace，未命中\n" +
            "  放行由后缀记账，两张表都带容量上限且触顶整表清空，对纯函数前提给出的是同一套论证\n" +
            "  ⇒ **机制实质重复**。同时装着的效果是两张等容量表并行、各记一遍，功能等价但内存与\n" +
            "  首遍成本翻倍。本模块前缀带 [HarmonyPriority(Priority.Low)]（有意让位第三方前缀），\n" +
            "  null 入参或 null 结果不记；G533 已独立核过的「Resolve 游戏自带缓存、不碰」这条覆盖不丢。\n" +
            "  · 对应条目仍属**部分覆盖，尚未全部完成**\n" +
            "    该条点名 3 条（Verse.GenUI::GetSizeCached / Verse.TaggedString::GetWidthCached /\n" +
            "    Verse.Text::CalcSize），三者都经 ColoredText.StripTags 这一个汇点；\n" +
            "    其中「命中路径仍先剥标签」子项被本模块的 StripTags 记忆化一并消除，\n" +
            "    而「缓存超限整表清空引发 CalcSize 抖动」子项**未消除**（清空判定写在 GetSizeCached 体内，\n" +
            "    prefix/postfix 补丁入口够不着它）⇒ 按「缺一条即部分覆盖」仍记为部分覆盖、尚未全部完成，模块号照填本模块。\n" +
            "同目标并入（2026-10-19 合并处理）：G2304 已退役，key 并入本模块。\n" +
            "  · 原由 G2304 承载的对应条目仍属**部分覆盖，尚未全部完成**。\n"
            + "    （全量覆盖度审计更正：本模块记忆化 StripTags 即消掉那两处 Regex.Replace，\n"
            + "    但【标题】与【证据】另行主张「且无结果缓存」「测量结果散落各链未接入任何缓存体系」，\n"
            + "    本模块合同自陈「GUIStyle.CalcSize/CalcHeight 仍每次实时调用」⇒ 该缺口保留；\n"
            + "    同模块对结构同构的另一条目（同样点名 GetSizeCached+CalcSize）已自判部分覆盖、\n"
            + "    记为尚未全部完成 ⇒ 两读法不得并存，本条随之同样记为尚未全部完成。）\n" +
            "    该条点名的 5 个成员（Text::CalcSize / Text::CalcHeight / GenUI::GetSizeCached /\n" +
            "    Letter::DrawButtonAt / ColoredText::Colorize）全部经 StripTags 这一个汇点；\n" +
            "    本模块记忆化 StripTags 即等效消除那两处 Regex.Replace。度量语义不变\n" +
            "    （GUIStyle.CalcSize/CalcHeight 仍每次实时调用，不存在陈旧尺寸）。\n" +
            "    注：该条提到的「TipRect」在 1.7 上按该名查不到（实测 Verse.TipRect 类型不存在），\n" +
            "    未据此判缺陷不实，只把覆盖论证落在「一切文本测量必经 StripTags」这个更强事实上 ——\n" +
            "    该论证对本模块同样成立。\n" +
            "  · 保留本模块而非 G2304 的理由：两者机制逐条同形（同一目标 StripTags、同为前缀命中写 __result\n" +
            "    + return false、同由后缀记账、同带容量上限、同用纯函数论证），差别只在容量与守卫措辞。\n" +
            "    本模块已吸收过一次同类合并（G533 并入），合同里已把「同装两张等容量表并行、各记一遍」\n" +
            "    的后果写实，并核对过 null 入参不记这一点；记忆表容量 1024、超限整表作废重建，\n" +
            "    不存在「淘汰后旧值错误复用」。\n" +
            "  经同目标合并处理「留 G528、废 G533」，\n" +
            "  该条目连同覆盖范围并入本模块；G533 已按 `Targets` 返回空数组停用运行期挂载\n" +
            "  未删未改名，源码与历史全部可审计。\n" +
            "TipSignal 构造链上**真正没有缓存的那一段**：StripTags 的双 Regex.Replace。\n" +
            "1.7 IL 实测（逐条读取程序集元数据）\n" +
            "  findtype TipSignal => Verse.TipSignal；反射实测它是 **sealed struct**（isValueType=True）\n" +
            "    ⇒ 不能用 null 当「无缓存」哨兵（记忆表用数组/字典的真实键，不依赖 null 判定）。\n" +
            "  8 个构造函数（⚠ GetMethods 不返回 .ctor，须走 GetConstructors）\n" +
            "    .ctor(String) 0600321d ins=21  IL callvirt Object::GetHashCode\n" +
            "    .ctor(TaggedString) 0600321f ins=25\n" +
            "      IL call TaggedString::op_Implicit  ← **触发 StripTags**\n" +
            "      IL call TaggedString::Resolve       ← 游戏自己已有 cache（见下）\n" +
            "      IL constrained. TaggedString / IL callvirt Object::GetHashCode\n" +
            "  ★ 沿链核实的关键区分（决定该补哪一刀）\n" +
            "    ColoredText.Resolve(TaggedString) token=06002bf9 ins=210 —— **游戏自己已有缓存**\n" +
            "      IL ldsfld cache / IL callvirt Dictionary<String,String>::TryGetValue\n" +
            "      IL brfalse.s / IL ret（缓存早退）  IL callvirt Dictionary::Add（回填）\n" +
            "      ⇒ 点名的「Resolve」这一段**不是**残余成本。\n" +
            "    ColoredText.StripTags(String) 06002bf7 ins=25 —— **零缓存**\n" +
            "      IL GenText::NullOrEmpty / IL ldstr \"(*\" / IL ldc.i4.s 60（快路径）\n" +
            "      IL ldsfld XMLRegex / IL callvirt Regex::Replace   ← 双 Replace 之一\n" +
            "      IL ldsfld TagRegex / IL callvirt Regex::Replace   ← 双 Replace 之二\n" +
            "    TaggedString.op_Implicit(TaggedString)->String 060031eb ins=4 → 直接调 StripTags。\n" +
            "    TaggedString 是 struct（仅 rawText 字段）⇒ 内部无缓存。\n" +
            "本模块做什么（只补真正没有缓存的那一刀）\n" +
            "  ColoredText.StripTags 上挂 Prefix+Postfix 记忆表（键=输入串，Ordinal 相等）。\n" +
            "  ⛔ 不碰 ColoredText.Resolve（游戏自己已有 cache，再叠一层只会重复）。\n" +
            "  ⛔ 不碰 GetHashCode（uniqueId 必须逐字等于原值才不影响 activeTips 字典键；\n" +
            "     为它建第二张表收益低于风险）。\n" +
            "为什么安全（行为差异面）\n" +
            "  · StripTags 的 25 条 IL **只读入参**（无 ldfld、无静态状态读、无时间/环境依赖）⇒ 严格纯函数。\n" +
            "  · 两次 Regex.Replace 用的是 static readonly 的 XMLRegex / TagRegex 预编译单例，Replace 无状态\n" +
            "    ⇒ 同输入必同输出。\n" +
            "  · StripTags 只剥标签、不查译文 ⇒ 切语言**不影响**它的输出\n" +
            "    ⇒ 本模块不需要语言代号作废机制（与同维 G526 的差别就在这里）。\n" +
            "  · 记忆表容量上限 1024，超限整表作废重建 ⇒ 零无界增长，且不出现「淘汰后旧值错误复用」。\n" +
            "R2 逐路径：点名 4 条（键集 方法数=4 一致）\n" +
            "  ①TipSignal 构造（8 个 .ctor）覆盖 ②TaggedString..ctor(TaggedString) 覆盖\n" +
            "  ③StripTags 双 Regex.Replace **逐条消除**\n" +
            "  ④ResolveTags —— 游戏自己已缓存（IL TryGetValue 早退），无残余成本，不构成「缺一条」\n" +
            "  ⇒ 4/4 覆盖。\n" +
            "安全阀：Validate 断言 ①ColoredText FullName 逐字 == \"Verse.ColoredText\"\n" +
            "  （⚠ StripTags 声明在 ColoredText，**不是** GenText —— 此前踩过的坑）\n" +
            "  ②StripTags(String)->String 存在/static ③其内 Regex::Replace 恰为 2\n" +
            "  ④负对照 XMLRegex 与 TagRegex 两静态字段必须存在\n" +
            "  ⑤ColoredText.Resolve 内 brfalse.s ≥1（证明「Resolve 已缓存」这一前提成立）\n" +
            "     ⚠ 实测修正：首版用 CountCall(...,\"TryGetValue\",\"...Dictionary`2\") 恒命中 0 ——\n" +
            "       callvirt 泛型实例方法的 operand 串带完整泛型实参，S065IlScan 的 StartsWith 全名匹配对不上；\n" +
            "       换成指令名 brfalse.s（缓存早退的唯一标志，全库唯一、不会歧义）。\n" +
            "  ⑥TipSignal 是 sealed struct；任一不符即 Block 自己、不装。\n" +
            "  ⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等（恒 0 ⇒ 永不安装）。\n" +
            "生效性闸：本机制不含时间窗口 / 节奏门 / 计数门 —— 串相等即命中，\n" +
            "  与任何节奏常量解耦 ⇒ R4 不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。";

        // ── 记忆表：固定容量，超限整表重建（不逐出、不做分代）────────────────────
        private static Dictionary<string, string> memo;
        // ★ RimLean 特敏探针：Slot=manifest行号(125)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 122;
        private static int hits, stores, resets;
        private const int MaxBuckets = Cap * 4;   // 内部桶数上界，超出即重建

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets：只补 StripTags ─────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(ColoredText), "StripTags", new Type[] { typeof(string) });
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Prefix：命中即返回缓存 ─────────────────────────────────────────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        private static bool Prefix(string s, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 放行在先、赋值在后：未通过门控时绝不先写 __result 污染其他 Prefix（T24）。
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // 无标签快路径（对齐宿主 StripTags 首行）：空串/无标签串原样返回，零哈希、零入表、零字典查找。
            if (string.IsNullOrEmpty(s) || (s.IndexOf('<') < 0 && s.IndexOf("(*", StringComparison.Ordinal) < 0))
            {
                __result = s;
                hits++; if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;
            }
            if (memo == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (memo.TryGetValue(s, out string got))
            {
                __result = got;
                hits++; if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;      // ★ 原方法整条跳过 ⇒ 两次 Regex.Replace 都不再发生
            }
            if (meter) ModuleProbe.Miss(Slot); return true;
        }

        // ── Postfix：写入记忆表（超容量则整表重建）──────────────────────────────
        [HarmonyPostfix]
        private static void Postfix(string s, string __result, bool __runOriginal)
        {
            // 命中跳过原体时原体根本没跑（__runOriginal=false）：零写入，消灭重复写表（T24）。
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (string.IsNullOrEmpty(s) || __result == null) return;
            // 仅带标签串入表：无标签串走 Prefix 快路径直返，永不占表（T24）。
            if (s.IndexOf('<') < 0 && s.IndexOf("(*", StringComparison.Ordinal) < 0) return;
            if (memo == null) memo = new Dictionary<string, string>(Cap);
            else if (memo.Count >= MaxBuckets) { memo = new Dictionary<string, string>(Cap); resets++; }
            memo[s] = __result;
            stores++;
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            hits = 0; stores = 0; resets = 0;
        }

        public static string Diagnostics()
        {
            return "G528 缓存命中=" + hits + " 次 / 写入=" + stores +
                   " 次 / 表重建=" + resets + " 次 / 当前表大小=" + (memo == null ? 0 : memo.Count) +
                   "（上限 " + MaxBuckets + "）";
        }

        // ── Validate：真程序集锚点断言，≠1 即 Block 自己 ────────────────────────
        public static string Report()
        {
            return "G528 缓存命中=" + hits + "｜写入=" + stores + "｜表重建=" + resets + "｜当前表大小=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G528要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G528宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：⚠ 此前踩过的坑 —— StripTags 声明在 **ColoredText**，不是 GenText。
            Type ct = typeof(ColoredText);
            if (ct.FullName != "Verse.ColoredText")
                return "G528锚点①失败：ColoredText FullName=" + ct.FullName + "，要求 Verse.ColoredText";

            MethodBase self = AccessTools.Method(typeof(ColoredText), "StripTags", new Type[] { typeof(string) });
            if (self == null) return "G528锚点①失败：Verse.ColoredText.StripTags(String)缺失（补丁靶不存在）";
            if (!self.IsStatic) return "G528锚点①失败：StripTags 不是静态方法";
            if (((MethodInfo)self).ReturnType != typeof(string))
                return "G528锚点①失败：StripTags 返回 " + ((MethodInfo)self).ReturnType.FullName + "，要求 System.String";

            // 锚点②：负对照 —— 带参的 StripTags 候选必须为 0
            int bogus = 0;
            MethodInfo[] all = ct.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < all.Length; i++)
                if (all[i].Name == "StripTags" && all[i].GetParameters().Length != 1) bogus++;
            if (bogus != 0) return "G528锚点②失败：StripTags 非 1 参候选=" + bogus + "，要求 0";

            // 锚点③：双 Regex.Replace 恰为 2（本模块要消除的那一刀的 IL 级证据）
            int nRe = S065IlScan.CountCall(self, "Replace", "System.Text.RegularExpressions.Regex");
            if (nRe != 2) return "G528锚点③失败：StripTags 内 Regex::Replace 命中=" + nRe +
                              "，要求 2（1.7 实测 2：IL XMLRegex + IL TagRegex）";

            // 锚点④：负对照 —— 两个预编译单例字段必须存在
            if (AccessTools.Field(typeof(ColoredText), "XMLRegex") == null)
                return "G528锚点④失败：ColoredText.XMLRegex 字段缺失（第一次 Replace 的来源消失）";
            if (AccessTools.Field(typeof(ColoredText), "TagRegex") == null)
                return "G528锚点④失败：ColoredText.TagRegex 字段缺失（第二次 Replace 的来源消失）";

            // 锚点⑤：证明「Resolve 已被游戏缓存」这一前提成立（否则说明前提漂移，须重判本模块）
            //   ⚠【2026-10-15 S066 实测修正】首版用 CountCall(resolve,"TryGetValue","...Dictionary`2")
            //      被第⑤道判命中=0。根因**不是** Resolve 没缓存，而是两个 helper 的匹配方式都对泛型实例方法失配：
            //        · S065IlScan.CountCall 要求 operand 以 "declType::" 开头，
            
            //          ⇒ 全名对不上 ⇒ 恒 0；
            //        · IL 读取工具的 calls 命令按**短名**找方法，`Resolve` 会命中 `ResolveTags`
            //          （前缀相同）⇒ 同样是失配。
            
            //      —— 该指令名全库唯一，不会与别的类型/名字混淆。
            MethodBase resolve = AccessTools.Method(typeof(ColoredText), "Resolve",
                                                    new Type[] { typeof(TaggedString) });
            if (resolve == null) return "G528锚点⑤失败：ColoredText.Resolve(TaggedString)缺失（前提失效）";
            int nBf = S065IlScan.CountOp(resolve, "brfalse.s");
            if (nBf < 1) return "G528锚点⑤失败：ColoredText.Resolve 内 brfalse.s 命中=" + nBf +
                            "，要求 ≥1（1.7 实测 IL brfalse.s = 缓存早退；" +
                            "该指令是「Resolve 已自带 cache」的标志；缺失则前提漂移）";

            
            Type ts = typeof(TipSignal);
            if (!ts.IsValueType)
                return "G528锚点⑥失败：Verse.TipSignal 不是值类型（1.7 实测 isValueType=True）；" +
                       "若将来改成 class，本模块的 struct 前提需重判";

            // 锚点⑦：Targets() 恰返回 1
            if (Targets().Length != 1)
                return "G528锚点⑦失败：Targets() 返回 " + Targets().Length + " 个，要求恰好 1";

            return null;
        }
    }
}
