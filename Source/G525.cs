using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 成本条目原文：「MouseoverReadout 积雪/积沙读出行每帧重建含带参翻译的多段拼接串，
    //   与同函数地形/真空行的缓存策略不一致 … 但积雪行（源码 266308-266317 行）与积沙行
    //   （源码 266325-266335 行）在 Repaint 帧每次重执行 "Snow".Translate()+GetSnowDescription
    //   （**内部 5 分支各自 Translate**）+ "WalkSpeed".Translate(GenPath.SpeedPercentString(...))
    //   （带参全管线）多段字符串拼接链 … 同文件内已有缓存先例却未覆盖此二行。」
    //
    // 1.7 IL 实测（独立解码校验）：
    
    //   MouseoverReadoutOnGUI() token=060031be（该类型声明方法共 3 个）
    //
    //   ★ 游戏自己写的缓存先例（本模块沿用同一策略，不发明新形态）：
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    //
    //   ★ 本模块的两个补丁目标 —— 实测证明它们是**纯函数、枚举入参**：
    //     GetSnowDescription(WeatherBuildupCategory) -> String  token=06001821 ins=25 end=114
    
    
    
    //     GetSandDescription(WeatherBuildupCategory) -> String  token=06001822 ins=25 end=114
    //       完全同构，5 个字面量为 SandNone/SandDusting/SandThin/SandMedium/SandThick
    //     反射实测 WeatherBuildupCategory 是 enum，取值恰 5 个：
    
    
    //
    // 本模块做什么：
    //   在 GetSnowDescription / GetSandDescription 上各挂 **Postfix + 记忆表**：
    //     · Prefix：入参枚举已在表里 ⇒ 直接返回表中译文并 **跳过原方法**（5 次 Translate 全免）
    //     · Postfix：把本次译文写进表（仅当该枚举槽首次出现）
    //   记忆表是固定 5 槽的数组（按枚举值索引），**不是无界字典** ⇒ 零增长、零 GC 压力。
    //
    // 为什么这是零行为风险的（逐条论证）：
    
    
    //   · 返回值只由 (方法, 入参枚举) 决定 ⇒ 表命中时返回的字符串与原方法**逐字相同**。
    //   · 唯一的失效风险是「翻译表在会话中被换掉」（切语言）。
    //     本模块的处理：**表快照记录写入时的语言对象**，切语言后对象引用变化 ⇒ 整表作废重建。
    //     语言身份取 Verse.LanguageDatabase.activeLanguage（LoadedLanguage 对象引用，见锚点⑦）。
    
    //     Translator 零声明字段（defaultLanguage/activeLanguage 均在 LanguageDatabase 上：
    
    //     切语言永不作废、旧语种译文永不自愈。改为比对 activeLanguage 对象引用（同仓 G505 已验证形态）。
    //     ⇒ 切语言后不会读到旧译文。
    //   · 兜底分支 "Unknown snow"/"Unknown sand"（无 Translate）也被如实缓存，无副作用。
    //
    // 逐路径覆盖（成本条目点名 3 条方法，键集 方法数=3 一致）：
    //   · 路径① MouseoverReadoutOnGUI 积雪行 —— 覆盖：其内 GetSnowDescription 调用被记忆化接管，
    //     5 次 Translate 不再发生（该行的其余无参 Translate 与带参 Translate 属条目另两条路径，见下）
    //   · 路径② MouseoverReadoutOnGUI 积沙行 —— 覆盖：同上，GetSandDescription 侧
    //   · 路径③ WeatherBuildupUtility.GetSnowDescription / GetSandDescription 的 5 分支 Translate
    //     —— **逐条消除**：本模块的两个补丁目标就是它们本身，命中即整段跳过。
    //   ⚠ 如实说明部分覆盖：本模块**只**消除路径③ 与路径①②中由它派生的那部分。
    //     雪/沙行自身的 `"Snow".Translate()`、`"WalkSpeed".Translate(SpeedPercentString(..))`
    //     与 6 次 `op_Addition`、1 次 `op_Implicit` **仍在**（它们不在本条的 3 条点名路径里，
    //     条目把它们算在「每帧多段拼接」描述中，未列为独立点名方法）。
    //     ⇒ 按「缺一条即部分覆盖」，本条若要求 ①② 的整行重建也消失，则本模块为**部分覆盖**。
    //
    // 安全阀：Validate() 必须在真程序集上断言
    //   ① 两个类型 FullName 逐字正确（Verse.WeatherBuildupUtility / Verse.MouseoverReadout）
    
    //   ③ 每个方法内 Translator::Translate 调用恰为 **5**（5 个分支；兜底无 Translate）
    //      —— 这条同时证明「5 分支」断言仍成立，且防止将来分支数变化时误用 5 槽表。
    //   ④ 负对照：WeatherBuildupCategory 枚举取值恰为 5 个（表大小必须等于枚举值域）
    //   ⑤ MouseoverReadoutOnGUI 仍调这两个方法各 1（证明路径①② 的调用点还在）
    //   ⑥ Targets() 恰好 2 个
    //   ⑦ 【新增】语言身份可读：Verse.LanguageDatabase.activeLanguage 必须存在、为静态字段、
    //      类型为 Verse.LoadedLanguage 且可读取——取不到 ⇒ Block 自己不装（宁可不装，不能返回旧语种译文）
    //   任一不符即 Block 自己、不装。⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等。
    //
    // 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门 —— 枚举槽命中即命中，
    //   与任何节奏常量解耦 ⇒ 该闸不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。
    [LeanModule("G525", "WeatherBuildupCategory 雪/沙描述 5 分支翻译记忆化", 2,
                HostGen.V17)]
    public static class G525
    {
        public static ModuleState State;
        public const string ContractId = "G525.D13.5.buildup-description-memo.v1";

        // 1.7 实测：WeatherBuildupCategory = None/Dusting/Thin/Medium/Thick，取值 0..4
        private const int Slots = 5;

        public const string ContractDescription =
            "本模块**部分**覆盖性能条目点名的成本\n"
            + "（覆盖度审计：部分覆盖 ⇒ 模块归属仍保留在本模块）中，\n" +
            "由 GetSnowDescription / GetSandDescription 的「内部 5 分支各自 Translate」派生出来的那部分。\n" +
            "1.7 IL 实测（独立解码校验）\n" +
            "  findtype MouseoverReadout => Verse.MouseoverReadout（1.7 无命名漂移）\n" +
            "  MouseoverReadoutOnGUI token=060031be\n" +
            "  ★ 游戏自己写的缓存先例（本模块沿用同一策略）\n" +
            "    cachedVacuum：IL ldfld cachedVacuum → IL Mathf::Approximately\n" +
            "                 → IL brtrue.s 跳过整段 → IL stfld cachedVacuumString\n" +
            "    cachedTerrainString：同构（IL/IL 比较，IL stfld）\n" +
            "  ★ 无缓存的雪行 IL-... 每帧固定跑，其中\n" +
            "    IL WeatherBuildupUtility::GetSnowDescription  ← 本模块的补丁目标\n" +
            "    沙行 IL GetSandDescription                      ← 本模块的补丁目标\n" +
            "  ★ 两个补丁目标实测为**纯函数、枚举入参**\n" +
            "    GetSnowDescription(WeatherBuildupCategory)->String token=06001821 ins=25 end=114\n" +
            "      IL switch（5 路）→ 每路 ldstr \"SnowNone\"/\"SnowDusting\"/\"SnowThin\"/\"SnowMedium\"/\n" +
            "      \"SnowThick\" → call Translator::Translate → TaggedString::op_Implicit\n" +
            "      兜底 IL ldstr \"Unknown snow\"（无 Translate）\n" +
            "    GetSandDescription 同构，字面量为 SandNone/SandDusting/SandThin/SandMedium/SandThick\n" +
            "    反射实测 WeatherBuildupCategory 枚举取值恰 5 个：None=0 Dusting=1 Thin=2 Medium=3 Thick=4\n" +
            "    ⇒ switch 的 5 路与枚举的 5 值一一对应，返回值只由入参决定。\n" +
            "本模块做什么\n" +
            "  两个方法各挂 Prefix（命中即返回缓存并跳过原方法 ⇒ 5 次 Translate 全免）\n" +
            "  + Postfix（首次写入该枚举槽）。记忆表是**固定 5 槽数组**，不是无界字典\n" +
            "  ⇒ 零增长、零 GC 压力。\n" +
            "为什么零行为风险\n" +
            "  · 两个方法 IL 25 条指令里**没有任何除入参外的数据读取**（无 ldfld、无静态读、无时间/地图访问）\n" +
            "    ⇒ 严格纯函数；表命中时返回值与原方法逐字相同。\n" +
            "  · 返回值只由 (方法, 入参枚举) 决定 ⇒ 同槽必同串。\n" +
            "  · 唯一失效风险是「会话中切语言后读到旧译文」——表快照记录写入时的语言对象引用\n" +
            "    (Verse.LanguageDatabase.activeLanguage, LoadedLanguage)，引用变化则整表作废重建\n" +
            "    ⇒ 不会读到旧译文。【修复】原实现误查 Verse.Translator 声明字段(宿主实测零字段)\n" +
            "    ⇒ 代号恒 null、切语言永不作废；已改读 LanguageDatabase.activeLanguage 并加锚点⑦硬拦。\n" +
            "  · 兜底分支 \"Unknown snow\"/\"Unknown sand\"（无 Translate）也如实缓存，无副作用。\n" +
            "逐路径覆盖：点名 3 条 = ①MouseoverReadoutOnGUI 积雪行 ②积沙行\n" +
            "  ③GetSnowDescription/GetSandDescription 的 5 分支 Translate。\n" +
            "  ③ 由本模块两个补丁目标**逐条消除**（命中即整段跳过）；\n" +
            "  ①② 中由它派生的那部分随之消失。\n" +
            "  ⚠ 如实声明部分覆盖：雪/沙行自身的 \"Snow\".Translate、\n" +
            "     \"WalkSpeed\".Translate(SpeedPercentString(..))、6 次 op_Addition、1 次 op_Implicit 仍在。\n" +
            "安全阀：Validate 必须断言 ①两类型 FullName 逐字正确\n" +
            "  ②两方法签名逐字为 (WeatherBuildupCategory)->String 且 static\n" +
            "  ③每方法内 Translator::Translate 恰为 5（分支数，防将来分支变化时误用 5 槽表）\n" +
            "  ④负对照：枚举取值恰 5 个（表大小必须等于值域）\n" +
            "  ⑤OnGUI 仍调这两个方法各 1（路径①②调用点还在）；⑥Targets 恰好 2；\n" +
            "  ⑦语言身份可读：LanguageDatabase.activeLanguage 存在/静态/类型 LoadedLanguage/可读，\n" +
            "    任一不符即 Block 自己、不装（宁可不装，不能返回旧语种译文）。\n" +
            "  ⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等（恒 0 ⇒ 永不安装）。\n" +
            "生效性闸：本机制不含时间窗口 / 节奏门 / 计数门 —— 枚举槽命中即命中，\n" +
            "  与任何节奏常量解耦 ⇒ 该闸不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。";

        // ── 记忆表：固定 5 槽（按 WeatherBuildupCategory 值索引）────────────────
        //   每槽记录：是否已填 / 写入时的语言对象快照 / 译文。
        //   ⚠ 语言快照 = Verse.LanguageDatabase.activeLanguage 的 LoadedLanguage 对象引用，
        //     用来在切语言后作废整表，避免读到旧译文（同仓 G505 已验证形态）。
        
        //   零声明字段 ⇒ 恒 null、切语言失效永不触发。defaultLanguage/activeLanguage 均在
        
        private static readonly FieldInfo activeLangField =
            AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
        private static readonly bool[] snowFilled = new bool[Slots];
        private static readonly bool[] sandFilled = new bool[Slots];
        private static readonly string[] snowText = new string[Slots];
        private static readonly string[] sandText = new string[Slots];
        private static object snowLangRef, sandLangRef;
        // ★ RimLean 性能探针：Slot=121（模块清单行号），计数点见 PrefixSnow/PrefixSand（Probe.S2SlotsReady 门控）。
        private const int Slot = 119;
        private static int hits, stores;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets：两个纯函数方法 ─────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo a = AccessTools.Method(typeof(WeatherBuildupUtility), "GetSnowDescription",
                                             new Type[] { typeof(WeatherBuildupCategory) });
            MethodInfo b = AccessTools.Method(typeof(WeatherBuildupUtility), "GetSandDescription",
                                             new Type[] { typeof(WeatherBuildupCategory) });
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 当前语言对象（切语言后用于作废整表）──────────────────────────────────
        //   【修复】宿主实测：Verse.Translator 零声明字段，原按名查找恒无命中恒返回 null；
        //   defaultLanguage/activeLanguage 实际声明在 Verse.LanguageDatabase 上（均 STATIC
        
        //   （切语言时 LanguageDatabase.Clear 置 activeLanguage=null、重载后赋新 LoadedLanguage
        //   对象，引用必变）。字段缺失时 Validate 锚点⑦硬拦不安装；运行期取不到返回 null，
        //   由 SyncLanguage/Postfix 的 null 分支保守处理（不存缓存 / 作废已存），不返回旧语种译文。
        private static object ActiveLanguage()
        {
            try { return activeLangField == null ? null : activeLangField.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G525", e); return null; }
        }

        // 与快照引用比对：变了（或变为 null）⇒ 整表作废；快照为 null 时只认领当前语言、不作废
        
        private static void SyncLanguage(ref object snapshot, bool[] filled)
        {
            object cur = ActiveLanguage();
            if (snapshot == null) { snapshot = cur; return; }
            if (!object.ReferenceEquals(snapshot, cur))
            {
                Array.Clear(filled, 0, Slots);
                snapshot = cur;
            }
        }

        
        // 读不到不影响运行期判定（判定只比引用），仅回退为占位字样。
        private static string LanguageSnapshotText(object snapshot)
        {
            if (snapshot == null) return "<null>";
            try
            {
                FieldInfo fn = AccessTools.Field(snapshot.GetType(), "folderName");
                object v = fn == null ? null : fn.GetValue(snapshot);
                return v == null ? "<已绑定>" : v.ToString();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G525", e); return "<已绑定>"; }
        }

        // ── Prefix：雪 ─────────────────────────────────────────────────────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        private static bool PrefixSnow(WeatherBuildupCategory category, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = null;
            int i = (int)category;
            if (i < 0 || i >= Slots) { if (meter) ModuleProbe.Miss(Slot); return true; }            // 越界枚举 ⇒ 原样（防御将来新增值）
            SyncLanguage(ref snowLangRef, snowFilled);   // 切语言 ⇒ 整表作废
            if (!snowFilled[i]) { if (meter) ModuleProbe.Miss(Slot); return true; }
            __result = snowText[i];
            hits++; if (meter) ModuleProbe.Hit(Slot);
            if (State != null) State.Hits++;
            return false;
        }

        // ── Postfix：雪 ────────────────────────────────────────────────────────
        [HarmonyPostfix]
        private static void PostfixSnow(WeatherBuildupCategory category, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            int i = (int)category;
            if (i < 0 || i >= Slots) return;
            if (__result == null) return;
            if (!snowFilled[i])
            {
                object langAtStore = ActiveLanguage();
                if (langAtStore == null) return;   // 语言未就绪(加载中) ⇒ 不存，下次重走原体
                snowFilled[i] = true; snowText[i] = __result; stores++; snowLangRef = langAtStore;
            }
        }

        // ── Prefix：沙 ─────────────────────────────────────────────────────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        private static bool PrefixSand(WeatherBuildupCategory category, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = null;
            int i = (int)category;
            if (i < 0 || i >= Slots) { if (meter) ModuleProbe.Miss(Slot); return true; }
            SyncLanguage(ref sandLangRef, sandFilled);   // 切语言 ⇒ 整表作废
            if (!sandFilled[i]) { if (meter) ModuleProbe.Miss(Slot); return true; }
            __result = sandText[i];
            hits++; if (meter) ModuleProbe.Hit(Slot);
            if (State != null) State.Hits++;
            return false;
        }

        // ── Postfix：沙 ────────────────────────────────────────────────────────
        [HarmonyPostfix]
        private static void PostfixSand(WeatherBuildupCategory category, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            int i = (int)category;
            if (i < 0 || i >= Slots) return;
            if (__result == null) return;
            if (!sandFilled[i])
            {
                object langAtStore = ActiveLanguage();
                if (langAtStore == null) return;   // 语言未就绪(加载中) ⇒ 不存，下次重走原体
                sandFilled[i] = true; sandText[i] = __result; stores++; sandLangRef = langAtStore;
            }
        }

        public static void Clear()
        {
            Array.Clear(snowFilled, 0, Slots); Array.Clear(sandFilled, 0, Slots);
            snowLangRef = null; sandLangRef = null; hits = 0; stores = 0;
        }

        public static string Diagnostics()
        {
            int sf = 0, sd = 0;
            for (int i = 0; i < Slots; i++) { if (snowFilled[i]) sf++; if (sandFilled[i]) sd++; }
            return "G525 缓存命中=" + hits + " 次 / 写入=" + stores +
                   " 次 / 雪槽=" + sf + "/" + Slots + " / 沙槽=" + sd + "/" + Slots +
                   " / 雪语言快照=" + LanguageSnapshotText(snowLangRef) + " / 沙语言快照=" + LanguageSnapshotText(sandLangRef);
        }

        // ── Validate：真程序集锚点断言，≠1 即 Block 自己 ────────────────────────
        public static string Report()
        {
            return "G525 缓存命中=" + hits + "｜写入=" + stores + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G525要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G525宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：1.7 命名漂移守卫 —— 两个类型的 FullName 必须逐字正确
            Type wbu = typeof(WeatherBuildupUtility);
            if (wbu.FullName != "Verse.WeatherBuildupUtility")
                return "G525锚点①失败：WeatherBuildupUtility FullName=" + wbu.FullName + "，要求 Verse.WeatherBuildupUtility";
            Type mr = typeof(MouseoverReadout);
            if (mr.FullName != "Verse.MouseoverReadout")
                return "G525锚点①失败：MouseoverReadout FullName=" + mr.FullName + "，要求 Verse.MouseoverReadout";

            
            MethodInfo snow = AccessTools.Method(typeof(WeatherBuildupUtility), "GetSnowDescription",
                                                new Type[] { typeof(WeatherBuildupCategory) });
            if (snow == null) return "G525锚点②失败：GetSnowDescription(WeatherBuildupCategory)缺失（补丁目标不存在）";
            if (!snow.IsStatic) return "G525锚点②失败：GetSnowDescription 不是静态方法";
            if (snow.ReturnType != typeof(string))
                return "G525锚点②失败：GetSnowDescription 返回 " + snow.ReturnType.FullName + "，要求 System.String";
            MethodInfo sand = AccessTools.Method(typeof(WeatherBuildupUtility), "GetSandDescription",
                                                new Type[] { typeof(WeatherBuildupCategory) });
            if (sand == null) return "G525锚点②失败：GetSandDescription(WeatherBuildupCategory)缺失（补丁目标不存在）";
            if (!sand.IsStatic) return "G525锚点②失败：GetSandDescription 不是静态方法";
            if (sand.ReturnType != typeof(string))
                return "G525锚点②失败：GetSandDescription 返回 " + sand.ReturnType.FullName + "，要求 System.String";

            // 锚点③：每个方法内 Translator::Translate 恰为 5
            //   （条目断言「内部 5 分支各自 Translate」的 IL 级证据；同时防将来分支数变化）
            int tSnow = S065IlScan.CountCall(snow, "Translate", "Verse.Translator");
            if (tSnow != Slots) return "G525锚点③失败：GetSnowDescription 内 Translator::Translate 命中=" +
                                      tSnow + "，要求 " + Slots + "（1.7 实测 5，兜底分支无 Translate）";
            int tSand = S065IlScan.CountCall(sand, "Translate", "Verse.Translator");
            if (tSand != Slots) return "G525锚点③失败：GetSandDescription 内 Translator::Translate 命中=" +
                                      tSand + "，要求 " + Slots + "（1.7 实测 5，兜底分支无 Translate）";

            // 锚点④：负对照 —— 枚举取值域必须恰为 Slots（表大小 = 值域；不等即结构已变）
            int nEnum = 0;
            foreach (object v in Enum.GetValues(typeof(WeatherBuildupCategory))) nEnum++;
            if (nEnum != Slots)
                return "G525锚点④失败：WeatherBuildupCategory 取值数=" + nEnum + "，要求 " + Slots +
                       "（表大小必须等于枚举值域，否则 Prefix 会错配分支）";

            // 锚点⑤：OnGUI 仍调这两个方法各 1（证明路径①② 的调用点还在）
            MethodBase onGui = AccessTools.Method(typeof(MouseoverReadout), "MouseoverReadoutOnGUI", Type.EmptyTypes);
            if (onGui == null) return "G525锚点⑤失败：MouseoverReadoutOnGUI()缺失（路径①②的载体不存在）";
            int c1 = S065IlScan.CountCall(onGui, "GetSnowDescription", "Verse.WeatherBuildupUtility");
            if (c1 != 1) return "G525锚点⑤失败：OnGUI -> GetSnowDescription 命中=" + c1 + "，要求 1（1.7 实测 1）";
            int c2 = S065IlScan.CountCall(onGui, "GetSandDescription", "Verse.WeatherBuildupUtility");
            if (c2 != 1) return "G525锚点⑤失败：OnGUI -> GetSandDescription 命中=" + c2 + "，要求 1（1.7 实测 1）";

            // 锚点⑥：Targets() 必须恰好 2 个
            if (Targets().Length != 2)
                return "G525锚点⑥失败：Targets() 返回 " + Targets().Length + " 个，要求恰好 2";

            // 锚点⑦（★ 语言身份可读，修复新增）：切语言失效的唯一依据必须是可读的
            //   Verse.LanguageDatabase.activeLanguage 静态字段（LoadedLanguage 对象引用）。
            //   原实现误查 Verse.Translator 声明字段——宿主实测 Translator 零声明字段
            
            //   语言代号恒 null ⇒ 切语言永不作废、旧语种译文永不自愈，且原 Validate 未拦此面（假绿）。
            //   故此处逐项硬拦：类型全名 / 字段存在 / 静态形态 / 字段类型 / 可读取，任一不符即 Block 不装。
            if (typeof(LanguageDatabase).FullName != "Verse.LanguageDatabase")
                return "G525锚点⑦失败：LanguageDatabase FullName=" + typeof(LanguageDatabase).FullName + "，要求 Verse.LanguageDatabase";
            if (activeLangField == null)
                return "G525锚点⑦失败：Verse.LanguageDatabase 上没有名为 activeLanguage 的静态字段" + "（语言身份不可判定 ⇒ 切语言后会返回旧语种译文 ⇒ 拒绝安装）";
            if (!activeLangField.IsStatic)
                return "G525锚点⑦失败：activeLanguage 不是静态字段（每实例一份 ⇒ 无法当语言身份）";
            if (activeLangField.FieldType != typeof(LoadedLanguage))
                return "G525锚点⑦失败：LanguageDatabase::activeLanguage 字段类型为 " + activeLangField.FieldType.FullName + "，要求 Verse.LoadedLanguage";
            try { activeLangField.GetValue(null); }
            catch (Exception ex)
            {
                return "G525锚点⑦失败：activeLanguage 读取抛异常 " + ex.GetType().Name + "（语言身份不可读 ⇒ 拒绝安装）";
            }

            return null;
        }
    }
}
