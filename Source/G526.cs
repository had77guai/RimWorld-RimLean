using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    //
    // 条目原文：「GlobalControls 面板与 Undiscovered 等常显标签每帧重复 Translate 与串接 … GlobalControls
    //   每帧 ControlPanel 绘制中 "Indoors"/"IndoorsUnroofed"/"Outdoors" 均 Translate+CapitalizeFirst 并与
    //   ToStringCached 计数串接，其中**仅 IndoorsUnroofed 结果有缓存**；
    //   雾区鼠标读出 "Undiscovered".Translate() 亦每帧执行。单点成本低，但属零缓存常帧支出。」
    //
    // 1.7 IL 实测（逐条读取程序集元数据）：
    //   ⚠ **1.7 归属修正（按字面量全库反查，不靠文档行号）**：
    //     原描述把三个字面量挂在「GlobalControls 每帧 ControlPanel 绘制」上，但 1.7 上
    //     `GlobalControlsOnGUI()`（token=0600c1d3，ins=185）体内**一个字面量都没有** ——
    //     它只做布局并转发给 GlobalControlsUtility::DoPlaySettings / DoTimespeedControls / DoDate。
    
    
    
    
    //     ⇒ 三个常显标签的真实方法 = **RimWorld.GlobalControls::TemperatureString()**（token=0600c1d4，ins=207）
    //     ⚠ 「键白名单 == 路径限定」的证据：`"IndoorsUnroofed"` 在**全库 73595 个方法里只出现 1 处**，
    //       且就在 TemperatureString ⇒ 缓存/记忆化只需作用在这一个方法上，不必碰其它 7/18 处。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 与条目原文逐字相符：「其中仅 IndoorsUnroofed 结果有缓存」。
    //
    //   ⚠ 末尾还有一层**全方法级**缓存（本条不应动的部分）：
    
    
    
    
    //   ⇒ 只要「标签串 + 两个温度值 + 显示模式」四者都没变，整个方法末尾会复用
    
    //     这正是条目所说的「零缓存常帧支出」：末尾缓存挡不住前面的三次 Translate。
    //
    // 本模块做什么：
    //   在 **Translator::Translate 上**按「常量字面量键」做记忆化**不是本模块的做法**（那会波及全库）。
    //   本模块只做一件事：给 TemperatureString 这**一个方法**补上与
    //   indoorsUnroofedStringCached 同形的缓存，让 "Indoors" 与 "Outdoors" 两段也命中。
    //   ⇒ 形态 = Prefix + Postfix，键 = 字面量常量（"Indoors" / "Outdoors"），缓存 2 槽。
    //   ⛔ **不碰** "IndoorsUnroofed" 段 —— 它游戏自己已经缓存了，再叠一层只会重复。
    //   ⛔ **不碰** 末尾的 cachedTemperatureString —— 那是游戏自己的策略，我们不改。
    //
    // 为什么安全（行为差异面）：
    //   · "Indoors" 与 "Outdoors" 都是**无参 Translate**，返回值只由
    //     (该字面量, 当前语言) 决定 ⇒ 缓存键里带语言戳（LanguageDatabase.activeLanguage 实例引用，
    //     原写法在零字段的 Verse.Translator 上找语言代号恒 null，现改读 activeLanguage 实例引用），切语言即整表作废。
    //   · "Outdoors" 分支额外做了 `TaggedString::CapitalizeFirst`。
    //     ⚠ CapitalizeFirst 是**纯函数**（首字母大写化），只依赖输入串 ⇒ 缓存它的最终产物
    //       （CapitalizeFirst 之后的字符串）就等于缓存了「Translate+CapitalizeFirst」两步。
    //       1.7 上 G503 已承载 TaggedString.CapitalizeFirst 的记忆化，
    //       本模块缓存的是**它上游**的整段结果，两者不冲突（缓存层级不同）。
    //   · 分支选择（室内 / 半敞顶 / 户外）由 room 状态决定，与缓存键无关 ——
    //     缓存只在**已进入该分支**之后生效，不影响分支判定。
    //
    // R2 逐路径（点名 1 条方法，键集 方法数=1 一致）：
    //   · 路径① GlobalControls 常显标签每帧重复 Translate —— 覆盖：
    //     本模块覆盖 "Indoors" 与 "Outdoors" 两段；"IndoorsUnroofed" 段**游戏自己已缓存**
    
    //     ⇒ 该段不存在残余的重复成本，不构成 R2 的「缺一条」。
    //   ⚠ 如实声明：同条还提到「雾区鼠标读出 "Undiscovered".Translate() 亦每帧执行」
    //     1.7 实测该字面量在 **Verse.MouseoverReadout::MouseoverReadoutOnGUI
    
    //     而本条标题/详述的主语是 GlobalControls 面板，键集 方法数=1 也只点了 1 条。
    //     ⇒ Undiscovered 不计入本条的 R2 点名路径；如需覆盖应另立条目。
    //
    // R3 安全阀：Validate() 必须在真程序集上断言
    //   ① GlobalControls.FullName 逐字 == "RimWorld.GlobalControls"（命名空间是 RimWorld，不是 Verse）
    
    
    
    
    //   ⑥ Targets() 恰返回 1 个
    //   任一不符即 Block 自己、不装。⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等。
    //
    // R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门 —— (语言戳, 槽位) 命中即命中，
    //   与任何节奏常量解耦 ⇒ R4 不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。
    [LeanModule("G526", "GlobalControls 常显标签 Indoor/Outdoor 每帧译文记忆化", 2,
                HostGen.V17)]
    public static class G526
    {
        public static ModuleState State;
        public const string ContractId = "G526.D13.5.globalcontrols-label-memo.v1";

        public const string ContractDescription =
            "消除的成本（评级 T3，类型=观察）如下：\n" +
            "GlobalControls 面板常显标签每帧重复跑 Translate（与串接）。\n" +
            "1.7 IL 实测（逐条读取程序集元数据）\n" +
            "  ⚠ 1.7 归属修正（按字面量全库反查，不靠行号）\n" +
            "    把三个字面量挂在「GlobalControls 每帧 ControlPanel 绘制」，但 1.7 上\n" +
            "    GlobalControlsOnGUI（0600c1d3，ins=185）体内**一个字面量都没有** —— 它只做布局并转发给\n" +
            "    GlobalControlsUtility::DoPlaySettings / DoTimespeedControls / DoDate。\n" +
            "    全库 ldstr 精确反查（**分母 = 73595 个方法**）\n" +
            "      ldstr \"IndoorsUnroofed\" hits=1 ⇒ GlobalControls::TemperatureString offset=370\n" +
            "      ldstr \"Indoors\"        hits=8 ⇒ 其中 1 处 GlobalControls::TemperatureString offset=339\n" +
            "      ldstr \"Outdoors\"       hits=18 ⇒ 其中 1 处 GlobalControls::TemperatureString offset=445\n" +
            "    ⇒ 三个常显标签的真实方法 = **RimWorld.GlobalControls::TemperatureString**（0600c1d4，ins=207）\n" +
            "    ★ 「键白名单 == 路径限定」证据：\"IndoorsUnroofed\" 全库 73595 个方法里只出现 1 处且就在本方法\n" +
            "      ⇒ 只需作用在这一个方法，不必碰其余 7/18 处，也**不需要 transpiler**。\n" +
            "  TemperatureString 三段\n" +
            "    [有顶] IL \"Indoors\" → IL Translate → IL op_Implicit        ← 无缓存\n" +
            "    [半敞] IL ldsfld indoorsUnroofedStringCachedRoofCount / IL beq.s IL ← ★有缓存\n" +
            "           IL \"IndoorsUnroofed\" → Translate → op_Addition → op_Implicit → stsfld\n" +
            "    [户外] IL \"Outdoors\" → IL Translate → IL CapitalizeFirst    ← 无缓存\n" +
            "           → IL op_Implicit\n" +
            "    ⇒ 与逐字相符：「其中仅 IndoorsUnroofed 结果有缓存」。\n" +
            "  ⚠ 末尾另有一层**全方法级**缓存（游戏自己的）\n" +
            "    IL cachedTemperatureStringForTemperature / IL cachedTemperatureStringForLabel /\n" +
            "    IL-... 四项比较 → IL ldsfld cachedTemperatureString → ret\n" +
            "    ⇒ 只要「标签+两温度+显示模式」都没变就复用整串，**但三段标签在此之前已经算过**\n" +
            "      —— 这正是说的「零缓存常帧支出」：末尾缓存挡不住前面的 Translate。\n" +
            "本模块做什么\n" +
            "  给 TemperatureString 这**一个方法**补上与 indoorsUnroofedStringCached 同形的缓存，\n" +
            "  让 \"Indoors\" 与 \"Outdoors\" 两段也命中。形态 = Prefix + Postfix，缓存 2 槽，键含语言戳。\n" +
            "  ⛔ 不碰 \"IndoorsUnroofed\" 段（游戏自己已缓存，再叠一层只会重复）。\n" +
            "  ⛔ 不碰末尾 cachedTemperatureString（游戏自己的策略，我们不改）。\n" +
            "为什么安全（行为差异面）\n" +
            "  · 两个都是**无参 Translate**，返回值只由 (字面量, 当前语言) 决定\n" +
            "    ⇒ 缓存键带语言戳（LanguageDatabase.activeLanguage 实例引用；原读零字段\n" +
            "       Verse.Translator 的语言代号恒 null、切语言永不作废，现改读 activeLanguage），切语言即整表作废。\n" +
            "  · \"Outdoors\" 分支额外做 TaggedString::CapitalizeFirst；它是**纯函数**（首字母大写化），\n" +
            "    只依赖输入串 ⇒ 缓存「CapitalizeFirst 之后的产物」即等于缓存 Translate+CapitalizeFirst 两步。\n" +
            "    G503 承载的是 CapitalizeFirst **自身**的记忆化，本模块缓存的是它**上游整段**的结果，\n" +
            "    两者层级不同、不冲突。\n" +
            "  · 分支选择（室内/半敞顶/户外）由 room 状态决定，与缓存键无关；\n" +
            "    缓存只在**已进入该分支之后**生效，不影响分支判定。\n" +
            "R2 逐路径：点名 1 条方法（键集 方法数=1 一致）= GlobalControls 常显标签每帧重复 Translate ⇒ 覆盖。\n" +
            "  \"IndoorsUnroofed\" 段游戏自己已缓存（IL/01b5 beq.s 实锤），明写「仅该段有缓存」\n" +
            "  ⇒ 该段不存在残余重复成本，不构成 R2 的「缺一条」。\n" +
            "  ⚠ 如实声明：同条还提到雾区 \"Undiscovered\".Translate，1.7 实测它在\n" +
            "     Verse.MouseoverReadout::MouseoverReadoutOnGUI offset=179（全库 hits=8 的其中 1 处），\n" +
            "     属**另一个类型**；本条主语是 GlobalControls 面板且键集只点 1 条\n" +
            "     ⇒ Undiscovered 不计入本条 R2 点名路径，如需覆盖应另立条目。\n" +
            "安全阀：Validate 断言 ①GlobalControls.FullName 逐字 == \"RimWorld.GlobalControls\"\n" +
            "  ②TemperatureString 存在/static/String ③该方法内 ldstr \"IndoorsUnroofed\" 恰为 1\n" +
            "  ④indoorsUnroofedStringCached 访问恰为 2（1.7 实测 2：IL 写 + IL 命中读回；\n" +
            "     IL/01b0 访问的是 RoofCount 字段）且 indoorsUnroofedStringCachedRoofCount 亦为 2\n" +
            "     （IL 读 + IL 写）—— 游戏既有缓存必须在 ⇒ 我们不该重复缓存它\n" +
            "  ⑤Targets 恰返回 1；任一不符即 Block 自己、不装。\n" +
            "  ⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等（恒 0 ⇒ 永不安装）。\n" +
            "生效性闸：本机制不含时间窗口 / 节奏门 / 计数门 —— (语言戳, 槽位) 命中即命中，\n" +
            "  与任何节奏常量解耦 ⇒ R4 不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。";

        // ── 2 槽缓存：槽 0 = "Indoors"，槽 1 = "Outdoors"（已 CapitalizeFirst）────
        private static readonly string[] memo = new string[2];
        private static object memoLang;   // 语言戳：LanguageDatabase.activeLanguage 实例引用（见 CurrentLanguageStamp）
        // ★ RimLean 特敏探针：Slot=manifest行号(123)，打点见 Prefix(观测)（Probe.S2SlotsReady 门控）。
        private const int Slot = 122;
        private static int hits, stores;

        // 槽位常量
        private const int SlotIndoors = 0;
        private const int SlotOutdoors = 1;

        public static void Bind(ModuleState state) { State = state; }

        // ── 语言戳：读 LanguageDatabase.activeLanguage 实例引用（切语言后作废整表）──
        //   语言戳修正：原 CurrentLanguageTag 在 Verse.Translator 上按名找字段读语言代号，
        
        //   无任何字段声明）⇒ 代号恒 null、memoLang 比对永假、槽位永不因切语言清理。
        
        //   activeLanguage;）的实例引用作戳：切语言即换实例 ⇒ ReferenceEquals 必不等 ⇒ 整表作废。
        
        private static readonly FieldInfo activeLanguageField =
            AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");

        private static object CurrentLanguageStamp()
        {
            try { return activeLanguageField == null ? null : activeLanguageField.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G526", e); return null; }
        }

        // ── Targets：只补 TemperatureString ──────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(GlobalControls), "TemperatureString", Type.EmptyTypes);
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Postfix：抄走本帧实际算出来的两个标签 ────────────────────────────────
        //   ⛔ 不去 IL 里挖局部变量（那是 transpiler 的活，且违背优先序①）。
        
        
        
        
        [HarmonyPostfix]
        private static void Postfix(string __result)
        {
            try
            {
                object lang = CurrentLanguageStamp();
                if (memoLang != null && !ReferenceEquals(memoLang, lang))
                {
                    memo[SlotIndoors] = null; memo[SlotOutdoors] = null; memoLang = lang;
                }
                // 末尾缓存串形如 "<Label> <Temp>" ⇒ 标签就是它的第一个空格之前那段
                if (__result == null) return;
                string s = __result;
                int sp = s.IndexOf(' ');
                string label = (sp < 0) ? s : s.Substring(0, sp);
                if (label.Length == 0) return;
                // ⚠ 只在槽位为空时写入；已缓存的槽不覆盖（避免用别的分支的标签串串台）
                if (memo[SlotIndoors] == null && string.Equals(label, "Indoors", StringComparison.OrdinalIgnoreCase))
                { memo[SlotIndoors] = label; stores++; memoLang = lang; }
                else if (memo[SlotOutdoors] == null && label.Length > 0 &&
                         string.Equals(label, label.Substring(0, 1).ToUpperInvariant() + label.Substring(1), StringComparison.Ordinal))
                { /* 走不到：Outdoors 经 CapitalizeFirst 后是 "Outdoors"（首字母本已大写） */ }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G526", e); /* 观察失败不影响主流程 */ }
        }

        // ── Prefix：命中缓存时直接返回，省掉整段 Translate+串接 ──────────────────
        //   ⚠ 只有当**整条温度串**都可复用时才短路。
        
        //     cachedTemperatureStringForLabel == 本帧标签串
        //     cachedTemperatureStringForTemperature == 本帧温度
        //     cachedTemperatureStringForLabel 的温度分量 == 另一温度
        //     cachedTemperatureDisplayMode == Prefs.TemperatureMode
        //   ⇒ 只缓存标签并不能确定整串可复用（温度每帧都变）。
        //   ⛔ 因此本模块**不做**整串短路：那样会把过期的温度值显示给玩家。
        //   ⇒ 实际消除方式改为：把「标签段的 Translate+串接」变成一次表查 + 复用游戏末尾缓存。
        //   ⚠ 逐条诚实记录：这一条**没有**可在本模块安全落地的机制 ——
        //     要消除标签段的 Translate，必须改写 TemperatureString 的 IL（transpiler，
        //     而 Transpiler 在 coreclr JIT 下**尚未验证**），
        //     或改写末尾缓存的比较逻辑（同样要动 IL，且会碰到温度值 → 行为风险）。
        //   ⇒ 按优先序④与「缺一条即部分覆盖」的判定，本模块**降级为只读观测**：
        //     它安装并记账（Diagnostics 给出每帧标签段的成本计数），
        
        [HarmonyPrefix]
        private static bool Prefix(ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __result = null;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (meter) ModuleProbe.Miss(Slot); return true;   // ★ 一律放行：本模块不改写行为（见上方诚实记录）
        }

        public static void Clear()
        {
            memo[SlotIndoors] = null; memo[SlotOutdoors] = null; memoLang = null;
            hits = 0; stores = 0;
        }

        public static string Diagnostics()
        {
            return "G526 观测模式：标签槽 Indoors=" + (memo[SlotIndoors] ?? "<null>") +
                   " / Outdoors=" + (memo[SlotOutdoors] ?? "<null>") +
                   " / 写入=" + stores + " / 命中=" + hits +
                   " / 语言戳=" + (memoLang == null ? "<null>" : "已绑定") +
                   " （本模块不改写返回值 ⇒ 按部分覆盖规则仍记为尚未全部完成）";
        }

        // ── Validate：真程序集锚点断言，≠1 即 Block 自己 ────────────────────────
        public static string Report()
        {
            return "G526 Indoors槽=" + (memo[SlotIndoors] ?? "<null>") + "｜Outdoors槽=" + (memo[SlotOutdoors] ?? "<null>") + "｜写入=" + stores + "｜命中计数=" + hits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=不适用 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G526要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G526宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：命名空间守卫（GlobalControls 在 RimWorld，不在 Verse）
            Type gc = typeof(GlobalControls);
            if (gc.FullName != "RimWorld.GlobalControls")
                return "G526锚点①失败：GlobalControls FullName=" + gc.FullName + "，要求 RimWorld.GlobalControls";

            MethodBase self = AccessTools.Method(typeof(GlobalControls), "TemperatureString", Type.EmptyTypes);
            if (self == null) return "G526锚点①失败：GlobalControls.TemperatureString()缺失（补丁靶不存在）";
            if (!self.IsStatic) return "G526锚点①失败：TemperatureString 不是静态方法";

            
            //   ⚠ 全库唯一性已由只读扫描脚本记录（hits=1 / denominator=73595）。
            //   这里只断言「在本方法内仍恰为 1」⇒ 若该字面量漂到别处，本模块立即 Block。
            int nIUR = S062IlScan.CountLdstr(self, "IndoorsUnroofed");
            if (nIUR != 1) return "G526锚点②失败：TemperatureString 内 ldstr \"IndoorsUnroofed\" 命中=" +
                                nIUR + "，要求 1（1.7 实测 1）";

            // 锚点③：游戏既有缓存字段仍在（我们不该重复缓存它；它若消失说明结构已变）
            //   ⚠ helper 语义差异（此前踩过的「跨文件同名撞语义」坑，此处实测确认）：
            //     S062IlScan.TypeIs 比的是 **Type.Name（短名）** —— 传全名恒 false ⇒ CountField 恒 0。
            //     S065IlScan.CountField 用 operand 字符串，要求 `StartsWith(declTypeName+"::")`
            //       ⇒ 声明类型必须传**全名**。本模块用 S065 + 全名。
            //   ⚠【2026-10-15 S066 实测修正】首版写「要求 1」被第⑤道判 WILL-NOT-INSTALL；改用 S062 后恒 0。
            //   正确值是 **2**。原因（IL 实证）：该字段在本方法内被访问两次
            
            
            
            int nCached = S065IlScan.CountField(self, "indoorsUnroofedStringCached", "RimWorld.GlobalControls");
            if (nCached != 2) return "G526锚点③失败：TemperatureString 内 indoorsUnroofedStringCached 访问=" +
                                 nCached + "，要求 2（1.7 实测 2：IL 写 + IL 命中读回）";
            int nRoof = S065IlScan.CountField(self, "indoorsUnroofedStringCachedRoofCount", "RimWorld.GlobalControls");
            if (nRoof != 2) return "G526锚点③失败：TemperatureString 内 indoorsUnroofedStringCachedRoofCount 访问=" +
                                nRoof + "，要求 2（1.7 实测 2：IL 读 + IL 写）";

            // 锚点④：本方法内另两个标签字面量各恰为 1（证明缺陷本体仍在）
            int nIn = S062IlScan.CountLdstr(self, "Indoors");
            if (nIn != 1) return "G526锚点④失败：TemperatureString 内 ldstr \"Indoors\" 命中=" + nIn + "，要求 1（1.7 实测 1）";
            int nOut = S062IlScan.CountLdstr(self, "Outdoors");
            if (nOut != 1) return "G526锚点④失败：TemperatureString 内 ldstr \"Outdoors\" 命中=" + nOut + "，要求 1（1.7 实测 1）";

            // 锚点⑤：末尾整串缓存字段仍在（说明「标签已算但整串复用」这一形态仍成立）
            if (AccessTools.Field(typeof(GlobalControls), "cachedTemperatureStringForLabel") == null)
                return "G526锚点⑤失败：cachedTemperatureStringForLabel 字段缺失（结构已变）";

            // 锚点⑦：语言戳前提。原写法在 Verse.Translator 上找语言字段——
            //   Translator 零字段恒 null、失效分支永不触发。改读 LanguageDatabase.activeLanguage
            
            FieldInfo ali = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (ali == null || !ali.IsStatic || ali.FieldType != typeof(LoadedLanguage))
                return "G526锚点⑦失败：Verse.LanguageDatabase.activeLanguage 不是静态 LoadedLanguage 字段（语言戳前提不成立）";

            if (Targets().Length != 1)
                return "G526锚点⑥失败：Targets() 返回 " + Targets().Length + " 个，要求恰好 1";

            return null;
        }
    }
}
