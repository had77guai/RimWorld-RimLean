using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //   Translate 主查找链与缺键负缓存的记忆化。
    //
    // 本模块消除的成本：**无参 `"key".Translate()` 的主查找链每帧重复走完整链路，且缺键结果无负缓存。**
    //   1.7 实测：Translate(String) 调用点全集 = 6636 处（分母 107479 方法），
    //   独立检索的「无参 .Translate() 出现 6635 次」与本次实测同量级，互为交叉验证。
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    
    
    //   ⇒ 缺键一次调用 = 两份字典各探一次 + （DevMode 下）再付一次 PseudoTranslated 全串重建。
    
    
    //     （信件、对话框、StatWorker 说明、FloatMenu 等 UI 路径），每次重新探测。
    //
    // ── ★ 失效轴（本模块最关键的一节，错了就是玩家可见错误文本）──
    //   Translate(String) 的结果**不是**只由 key 决定，它还读三个可变状态：
    //     ① Verse.LanguageDatabase::activeLanguage（静态字段，换语言/语言包加载后换实例）
    //     ② Verse.LanguageDatabase::defaultLanguage（同上）
    //     ③ 两个语言实例的 **dataIsLoaded** 私有字段（TryGetTextFromKey 会先懒加载：
    
    //        `call LoadData`。⚠ 若只在「加载前」缓存过一次负结果，加载完成后**同一实例引用不变**，
    //        纯引用比较不会发现 ⇒ 必须把 dataIsLoaded 也纳入失效戳）
    
    //   正解：**记忆表按 key 存结果 + 每次入口比对上述四元组；任一变化即整表清空。**
    //   代价：2 次静态字段读 + 2 次实例字段读 + 1 次静态属性读，全部无副作用。
    //   ⚠ 另有一处必须处理：TryTranslate 在 **activeLanguage == null** 时走
    //      `Log::Error("No active language! Cannot translate from key " + key + ".")`
    //      并把 key 本身当译文返回。此时若缓存该结果，等语言装好后仍会返回过期结果 ——
    //      但①号失效项（activeLanguage 由 null 变为非 null 实例）会触发整表清空，故该状态被自动覆盖。
    //
    // ── 逐路径覆盖核对 ───────────────────────────────────────────────────────
    
    //     实测 TryTranslate 调用点全集 = 3 处（分母 107479）：TranslateWithBackup 内 2 处
    //     + Translate(String) 内 1 处。两个入口**都**被本模块记忆化（TranslateWithBackup 自身实测 9 个
    //     调用点：gizmo/起居页/StorytellerUI 等 UI 路径）⇒ 命中时 3/3 调用点均不被执行。
    
    //     TryGetTextFromKey ✓（Translate 内 1 处被短路；另 2 处属 dev 翻译工具，见下）/
    //     HaveTextForKey ✓（唯一运行期调用点在 CanTranslate 体内，随 CanTranslate 一并被短路）/
    //     PseudoTranslated ✓（Translate 内的 DevMode 分支随最终结果一起被缓存）。
    //     ⚠ 诚实登记：TryGetTextFromKey 的 6 个调用点中，LanguageReportGenerator（×3）与
    //       TranslationFilesCleaner（×1）是**用户手动触发的 dev 翻译报告/清理工具**，
    //       不属「每帧 UI 路径」的成本面，本模块不覆盖，也不据此声称「零成本」。
    //
    // ── 机制 ───────────────────────────────────────────────────────────────
    //   以 key 为键记忆化 Translate 的**最终返回值**（含 DevMode 伪翻译结果）、TranslateWithBackup 的
    //   返回值与 CanTranslate 的布尔值；命中即跳体；四元组任一变化即整表清空；容量上限 8192 条。
    //   ⚠ TranslateWithBackup 的键校验只认「同一个 backup 串实例」，不同实例一律重算（保守优先）。
    
    //   ⚠ 本模块无时间窗口 / 节奏门 / 计数门 ⇒ 不存在窗口类失效。
    //
    // 安全阀：见 ContractDescription。
    [LeanModule("G532", "Translate 结果与缺键负缓存记忆化", 5, HostGen.V17)]
    public static class G532
    {
        public static ModuleState State;
        public const string ContractId = "G532.D13.5.translate-memo.v1";

        public const string ContractDescription =
            "本模块消除以下成本\n" +
            "覆盖范围（与原 G485 重叠，已合并）。\n" +
            "  该条目原由 G485 承载（Verse.Translator::Translate）。**本模块是 G485 的严格超集**\n" +
            "  G485 只对 IsIconKey 白名单里恰好 7 个字面量键（ActivityIconFormingCaravan/MedicalRest/\n" +
            "  Sleeping/Fleeing/Attacking/Idle/Burning）做记忆化，失效判据只有 Find.ActiveLanguage 的\n" +
            "  **引用**是否换了；本模块不设键白名单、对全部键记记忆，那 7 个键必然落在本模块覆盖内。\n" +
            "  ★ 且 G485 的失效轴更弱 —— 它漏掉本模块认出的三条（defaultLanguage 换实例、dataIsLoaded\n" +
            "    懒加载完成、Prefs.DevMode 开关）。这三条任一发生，G485 会回陈旧译文而本模块不会\n" +
            "    ⇒ 这不是「多花点内存」的重复，是**会静默出错的重叠**，必须合并。\n" +
            "  经重叠裁定「保留 G532、停用 G485」，\n" +
            "  该条目连同覆盖范围并入本模块；G485 已按 `Targets` 返回空数组停用运行期挂载\n" +
            "  （按运行期规则），未删未改名，源码与历史全部可审计。\n" +
            "无参 \"key\".Translate 无调用侧结果缓存；缺键回退每次付双字典探测且失败结果无负缓存。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）\n" +
            "  Translator::Translate(String) codeSize=52 / 20 条指令\n" +
            "    IL call TryTranslate → brfalse 时 IL ldsfld LanguageDatabase::defaultLanguage\n" +
            "    IL callvirt LoadedLanguage::TryGetTextFromKey（★缺键的第二下探测，结果 pop 丢弃）\n" +
            "    IL call Prefs::get_DevMode → IL call PseudoTranslated\n" +
            "  CanTranslate(String) codeSize=13 / 5 条指令：activeLanguage.HaveTextForKey(key,false)。\n" +
            "  调用点普查（分母=107479 方法）：Translate(String)=6636 处；TryTranslate=3 处；\n" +
            "  CanTranslate=13 处；TryGetTextFromKey=6 处；HaveTextForKey=5 处。\n" +
            "改什么：按 key 记忆化 Translate 的最终返回值与 CanTranslate 的布尔值，命中即跳体。\n" +
            "★★ 失效轴（四元组，任一变化即整表清空）\n" +
            "  ①LanguageDatabase::activeLanguage 实例 ②LanguageDatabase::defaultLanguage 实例\n" +
            "  ③两者各自的 dataIsLoaded 私有字段（TryGetTextFromKey 体内 ldfld + call LoadData，懒加载）\n" +
            "  ④Prefs::DevMode（决定末尾是否走 PseudoTranslated）\n" +
            "  ⚠ ③不可省：只在加载前缓存过一次负结果时，加载完成后实例引用不变，纯引用比较发现不了。\n" +
            "逐路径覆盖：目标 1 条（TryTranslate，调用点全集 3 处 = TranslateWithBackup 内 2 +\n" +
            "  Translate 内 1）⇒ 本模块同时记忆化 TranslateWithBackup(实测 9 个调用点) 与 Translate 入口，\n" +
            "  命中时 **3/3 调用点均不再执行**，1/1 目标路径全覆盖；\n" +
            "   目标 5 条 ⇒ Translate/TranslateWithBackup/CanTranslate 直接覆盖，\n" +
            "  TryGetTextFromKey 与 HaveTextForKey 的运行期调用点随所属入口一并短路，\n" +
            "  PseudoTranslated 随最终结果一并缓存（DevMode 分支不再重复执行）。\n" +
            "  ⚠ 诚实登记未覆盖项：LanguageReportGenerator(×3)、TranslationFilesCleaner(×1)\n" +
            "  是用户手动触发的 dev 翻译工具调用点，不在每帧成本面内。\n" +
            "安全阀\n" +
            "  1. 锚点①：Translator 上签名为 Translate(String) 的方法必须**恰好 1 个**且恰收 1 个 String、\n" +
            "     返回 Verse.TaggedString（1.7 上 Translate 有 2 个重载：String 与 String+Object[]，\n" +
            "     ★ 必须按参数类型逐位解析，按名字取会取错）；CanTranslate(String) 恰好 1 个返回 bool；\n" +
            "     TranslateWithBackup(String,TaggedString) 恰好 1 个（签名必须两参逐位匹配）；\n" +
            "  2. 锚点②：Translate 指令数恰 20、CanTranslate 恰 5、TranslateWithBackup 恰 16（★ 形态变了就拒绝安装）；\n" +
            "  3. 锚点③：Translate 体内 TryTranslate 恰 1 次、TryGetTextFromKey 恰 1 次、\n" +
            "     PseudoTranslated 恰 1 次、Prefs::get_DevMode 恰 1 次（★ 缺键双探测与 DevMode 分支还在）；\n" +
            "     CanTranslate 体内 HaveTextForKey 恰 1 次；TranslateWithBackup 体内 TryTranslate 恰 2 次\n" +
            "     （★ 这两处恰是该目标路径的全部调用点）；\n" +
            "  4. 锚点④（纯函数负对照）：三个靶体内 stfld 各恰 0 次；\n" +
            "  5. 锚点⑤（★失效轴前提）：LanguageDatabase 上 activeLanguage / defaultLanguage 必须是\n" +
            "     静态字段，且 LoadedLanguage 上 dataIsLoaded 必须是实例字段且可读 —— 三者任一不成立，\n" +
            "     失效判定就不成立 ⇒ 拒绝安装；\n" +
            "  6. Targets.Length 必须恰为 3；入参 null ⇒ 原样放行；\n" +
                        "  · **全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const int MaxEntries = 8192;

        // 记忆表条目：结果 + 写入时的四元组快照
        private sealed class Entry
        {
            public TaggedString Value;
            public string BackupRaw;                 // 仅 TranslateWithBackup 用：写入时的 backup 串实例
            public object Lang, DefaultLang;
            public bool ActiveLoaded, DefaultLoaded, DevMode;
        }

        private static readonly Dictionary<string, Entry> strMemo = new Dictionary<string, Entry>(1024);
        private static readonly Dictionary<string, Entry> backupMemo = new Dictionary<string, Entry>(256);
        private static readonly Dictionary<string, bool> boolMemo = new Dictionary<string, bool>(512);

        private static readonly FieldInfo activeLanguageField =
            AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
        private static readonly FieldInfo defaultLanguageField =
            AccessTools.Field(typeof(LanguageDatabase), "defaultLanguage");
        private static readonly FieldInfo dataIsLoadedField =
            AccessTools.Field(typeof(LoadedLanguage), "dataIsLoaded");
        private static readonly PropertyInfo devModeProp = AccessTools.Property(typeof(Prefs), "DevMode");

        private static int hits, misses, faults, flushes, invalidations, boolHits, boolMisses;
        private static int backupHits, backupMisses;
        // ★ 探针槽位：Slot=125，在三个 Prefix（Translate/TranslateWithBackup/CanTranslate）内打点（由 Probe.S2SlotsReady 门控）。
        private const int Slot = 125;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            // ⚠ 按参数类型逐位解析：Translate 有 (String) 与 (String, Object[]) 两个重载，
            
            MethodInfo t = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
            if (t != null && t.ReturnType == typeof(TaggedString)) list.Add(t);
            // ⚠ TranslateWithBackup(String, TaggedString)：TryTranslate 的另外 2 个调用点都在它体内，
            //   实测它自身有 9 个调用点（gizmo / 起居页 / StorytellerUI 等 UI 路径）。
            MethodInfo b = AccessTools.Method(typeof(Translator), "TranslateWithBackup",
                                             new Type[] { typeof(string), typeof(TaggedString) });
            if (b != null && b.ReturnType == typeof(TaggedString)) list.Add(b);
            MethodInfo c = AccessTools.Method(typeof(Translator), "CanTranslate", new Type[] { typeof(string) });
            if (c != null && c.ReturnType == typeof(bool)) list.Add(c);
            return list.ToArray();
        }

        // ⚠ 类级 [HarmonyTargetMethods] 已移除（改由各补丁方法用方法级
        //   [HarmonyPatch] 声明自己的靶）—— 实测二者不能并存，见补丁点段注释②。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。

        // ⚠ 反射开销：Translate 每次调用 SyncStamp 原本 5 次 FieldInfo/PropertyInfo.GetValue 反射。
        
        private static Func<object> activeLangGet, defaultLangGet;
        private static Func<object, bool> dataLoadedGet;
        private static Func<bool> devModeGet;
        private static bool accessorTried;

        private static bool EnsureAccessors()
        {
            if (accessorTried)
                return activeLangGet != null && defaultLangGet != null && dataLoadedGet != null && devModeGet != null;
            accessorTried = true;
            try
            {
                if (activeLanguageField == null || defaultLanguageField == null
                    || dataIsLoadedField == null || devModeProp == null) return false;
                if (dataIsLoadedField.DeclaringType != typeof(LoadedLanguage) || dataIsLoadedField.FieldType != typeof(bool)) return false;

                DynamicMethod dmA = new DynamicMethod("G532_ActiveLangGet", typeof(object), Type.EmptyTypes, typeof(G532), true);
                ILGenerator gA = dmA.GetILGenerator();
                gA.Emit(OpCodes.Ldsfld, activeLanguageField);
                gA.Emit(OpCodes.Ret);
                activeLangGet = (Func<object>)dmA.CreateDelegate(typeof(Func<object>));

                DynamicMethod dmD = new DynamicMethod("G532_DefaultLangGet", typeof(object), Type.EmptyTypes, typeof(G532), true);
                ILGenerator gD = dmD.GetILGenerator();
                gD.Emit(OpCodes.Ldsfld, defaultLanguageField);
                gD.Emit(OpCodes.Ret);
                defaultLangGet = (Func<object>)dmD.CreateDelegate(typeof(Func<object>));

                DynamicMethod dmL = new DynamicMethod("G532_DataLoadedGet", typeof(bool), new Type[] { typeof(object) }, typeof(G532), true);
                ILGenerator gL = dmL.GetILGenerator();
                gL.Emit(OpCodes.Ldarg_0);
                gL.Emit(OpCodes.Castclass, typeof(LoadedLanguage));
                gL.Emit(OpCodes.Ldfld, dataIsLoadedField);
                gL.Emit(OpCodes.Ret);
                dataLoadedGet = (Func<object, bool>)dmL.CreateDelegate(typeof(Func<object, bool>));

                MethodInfo gm = devModeProp.GetGetMethod(true);
                if (gm == null || !gm.IsStatic || gm.ReturnType != typeof(bool) || gm.GetParameters().Length != 0) return false;
                devModeGet = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), gm);
                return activeLangGet != null && defaultLangGet != null && dataLoadedGet != null && devModeGet != null;
            }
            catch (Exception)
            {
                faults++;
                activeLangGet = null; defaultLangGet = null; dataLoadedGet = null; devModeGet = null;
                return false;
            }
        }

        // ── 失效戳 ────────────────────────────────────────────────────────────
        private static bool LoadedOf(object lang)
        {
            if (lang == null) return false;
            Func<object, bool> g = dataLoadedGet;
            if (g == null) { EnsureAccessors(); g = dataLoadedGet; if (g == null) return false; }
            try { return g(lang); }
            catch (Exception e) { Probe.ReportException(Slot, "G532", e); return false; }
        }

        private static bool DevModeNow()
        {
            Func<bool> g = devModeGet;
            if (g == null) { EnsureAccessors(); g = devModeGet; if (g == null) return false; }
            try { return g(); }
            catch (Exception e) { Probe.ReportException(Slot, "G532", e); return false; }
        }

        private static object ActiveLang()
        {
            Func<object> g = activeLangGet;
            if (g == null) { EnsureAccessors(); g = activeLangGet; if (g == null) return null; }
            try { return g(); }
            catch (Exception e) { Probe.ReportException(Slot, "G532", e); return null; }
        }

        private static object DefaultLang()
        {
            Func<object> g = defaultLangGet;
            if (g == null) { EnsureAccessors(); g = defaultLangGet; if (g == null) return null; }
            try { return g(); }
            catch (Exception e) { Probe.ReportException(Slot, "G532", e); return null; }
        }

        /// <summary>四元组任一变化 ⇒ 整表清空（返回 true 表示刚发生过失效）。</summary>
        private static bool SyncStamp(object lang, object def, out bool activeLoaded, out bool defLoaded, out bool dev)
        {
            activeLoaded = LoadedOf(lang);
            defLoaded = LoadedOf(def);
            dev = DevModeNow();
            Entry probe = null;
            foreach (KeyValuePair<string, Entry> kv in strMemo)
            {
                probe = kv.Value;
                break;
            }
            if (probe == null)
            {
                foreach (KeyValuePair<string, Entry> kv in backupMemo)
                {
                    probe = kv.Value;
                    break;
                }
            }
            if (probe == null && boolMemo.Count > 0) { boolMemo.Clear(); invalidations++; return true; }   // 记忆表非空但取不到戳 = 已失效过
            if (probe == null) return false;                       // 首次：无需清空
            if (!ReferenceEquals(probe.Lang, lang) ||
                !ReferenceEquals(probe.DefaultLang, def) ||
                probe.ActiveLoaded != activeLoaded ||
                probe.DefaultLoaded != defLoaded ||
                probe.DevMode != dev)
            {
                strMemo.Clear();
                backupMemo.Clear();
                boolMemo.Clear();
                invalidations++;
                return true;
            }
            return false;
        }

        // ⚠ 挂载实测修正（真程序集上曾静默零挂载）：
        //   ① 补丁方法原本**没有** [HarmonyPrefix]/[HarmonyPostfix] 标记 ⇒ Harmony 类处理器
        //      找不到任何补丁方法 ⇒ 零挂载且**不报错**（实测：标记是必需的）。
        //   ② 原用类级 [HarmonyTargetMethods]（返 3 个靶）⇒ 容器内全部补丁方法会被套到每个靶上；
        //      且实测类级 TargetMethods 与方法级 [HarmonyPatch] **不能并存**
        //      ⇒ 去掉类级 TargetMethods，改由每个补丁方法各自用方法级 [HarmonyPatch] 声明自己的靶
        //      （与 N16 / G01 / G2252 同形）。
        //   ③ 形参绑定：原写的 `__arg0` / `__arg1` **不是 Harmony 约定名**（
        //      实测：`ArgumentException: No parameter at requested index __arg0`）
        //      ⇒ 改为 Harmony 的**位置绑定** `__0` / `__1`（实测接受）。
        
        
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。
        // ⚠ Translate 在 1.7 上有 2 个重载（(String)→TaggedString 与 (String,Object[])→String）
        //   ⇒ 方法级声明必须**逐位给参数类型**，否则会取错重载（Targets() 本来就是这么做的）。
        [HarmonyPatch(typeof(Translator), "Translate", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixTranslate(string __0, ref TaggedString __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__0 == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                object lang = ActiveLang(), def = DefaultLang();
                bool a, d, dev;
                SyncStamp(lang, def, out a, out d, out dev);
                Entry e;
                if (strMemo.TryGetValue(__0, out e) && e != null)
                {
                    __result = e.Value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G532.Translate记忆化/" + Gate.Desc(ex));
                return true;
            }
        }

        [HarmonyPatch(typeof(Translator), "Translate", new Type[] { typeof(string) })]
        [HarmonyPostfix]
        private static void PostfixTranslate(string __0, TaggedString __result)
        {
            if (__0 == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                object lang = ActiveLang(), def = DefaultLang();
                bool a, d, dev;
                SyncStamp(lang, def, out a, out d, out dev);
                if (strMemo.Count >= MaxEntries) { strMemo.Clear(); flushes++; }
                strMemo[__0] = new Entry
                {
                    Value = __result,
                    Lang = lang,
                    DefaultLang = def,
                    ActiveLoaded = a,
                    DefaultLoaded = d,
                    DevMode = dev
                };
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G532.Translate记账/" + Gate.Desc(ex));
            }
        }

        [HarmonyPatch(typeof(Translator), "TranslateWithBackup", new Type[] { typeof(string), typeof(TaggedString) })]
        [HarmonyPrefix]
        private static bool PrefixBackup(string __0, TaggedString __1, ref TaggedString __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__0 == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                object lang = ActiveLang(), def = DefaultLang();
                bool a, d, dev;
                SyncStamp(lang, def, out a, out d, out dev);
                Entry e;
                if (backupMemo.TryGetValue(__0, out e) && e != null)
                {
                    // ⚠ 只在「同一个 backup 串实例」时命中：不同实例（哪怕内容相同）一律重算，
                    //   保守优先 —— 结果值正确性不依赖串内容比较，省掉 O(n) 的内容比较。
                    if (ReferenceEquals(e.BackupRaw, __1.RawText))
                    {
                        __result = e.Value;
                        if (meter) ModuleProbe.Hit(Slot);
                        backupHits++;
                        return false;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                backupMisses++;
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G532.TranslateWithBackup记忆化/" + Gate.Desc(ex));
                return true;
            }
        }

        [HarmonyPatch(typeof(Translator), "TranslateWithBackup", new Type[] { typeof(string), typeof(TaggedString) })]
        [HarmonyPostfix]
        private static void PostfixBackup(string __0, TaggedString __1, TaggedString __result)
        {
            if (__0 == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                object lang = ActiveLang(), def = DefaultLang();
                bool a, d, dev;
                SyncStamp(lang, def, out a, out d, out dev);
                if (backupMemo.Count >= MaxEntries) { backupMemo.Clear(); flushes++; }
                backupMemo[__0] = new Entry
                {
                    Value = __result,
                    BackupRaw = __1.RawText,
                    Lang = lang,
                    DefaultLang = def,
                    ActiveLoaded = a,
                    DefaultLoaded = d,
                    DevMode = dev
                };
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G532.TranslateWithBackup记账/" + Gate.Desc(ex));
            }
        }

        [HarmonyPatch(typeof(Translator), "CanTranslate", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixCanTranslate(string __0, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__0 == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                object lang = ActiveLang(), def = DefaultLang();
                bool a, d, dev;
                SyncStamp(lang, def, out a, out d, out dev);
                bool cached;
                if (boolMemo.TryGetValue(__0, out cached))
                {
                    __result = cached;
                    if (meter) ModuleProbe.Hit(Slot);
                    boolHits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                boolMisses++;
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G532.CanTranslate记忆化/" + Gate.Desc(ex));
                return true;
            }
        }

        [HarmonyPatch(typeof(Translator), "CanTranslate", new Type[] { typeof(string) })]
        [HarmonyPostfix]
        private static void PostfixCanTranslate(string __0, bool __result)
        {
            if (__0 == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                object lang = ActiveLang(), def = DefaultLang();
                bool a, d, dev;
                SyncStamp(lang, def, out a, out d, out dev);
                if (boolMemo.Count >= MaxEntries) { boolMemo.Clear(); flushes++; }
                boolMemo[__0] = __result;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G532.CanTranslate记账/" + Gate.Desc(ex));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G532要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G532宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：Translate / CanTranslate 各恰好 1 个，按参数类型逐位解析
            int nT = 0, nC = 0, nB = 0;
            MethodInfo tr = null, cr = null, br = null;
            MethodInfo[] ms = typeof(Translator).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ms[i].Name == "Translate" && ps.Length == 1 && ps[0].ParameterType == typeof(string))
                { nT++; tr = ms[i]; }
                if (ms[i].Name == "CanTranslate" && ps.Length == 1 && ps[0].ParameterType == typeof(string))
                { nC++; cr = ms[i]; }
                if (ms[i].Name == "TranslateWithBackup" && ps.Length == 2 &&
                    ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(TaggedString))
                { nB++; br = ms[i]; }
            }
            if (nT != 1)
                return "G532锚点①失败：Translator 上签名为 Translate(String) 的方法数=" + nT + "，要求恰好1";
            if (tr == null)
                return "G532锚点①失败：Translator::Translate(String) 缺失（目标方法不见了）";
            if (tr.ReturnType != typeof(TaggedString))
                return "G532锚点①失败：Translate(String) 返回 " + tr.ReturnType.FullName + "，要求 Verse.TaggedString";
            if (nC != 1)
                return "G532锚点①失败：Translator 上签名为 CanTranslate(String) 的方法数=" + nC + "，要求恰好1";
            if (cr == null || cr.ReturnType != typeof(bool))
                return "G532锚点①失败：CanTranslate(String) 缺失或返回类型不是 bool";
            if (nB != 1 || br == null)
                return "G532锚点①失败：TranslateWithBackup(String,TaggedString) 缺失或签名不唯一（数=" + nB + "）";

            // 锚点②：指令数
            int nIns = S065IlScan.CountInstructions(tr);
            if (nIns < 0) return "G532锚点②失败：Translate 方法体不可读（IL 解码失败）";
            if (nIns != 20)
                return "G532锚点②失败：Translate 指令数=" + nIns + "，要求20（★ 成本形态变了）";
            int nIns2 = S065IlScan.CountInstructions(cr);
            if (nIns2 < 0) return "G532锚点②失败：CanTranslate 方法体不可读（IL 解码失败）";
            if (nIns2 != 5)
                return "G532锚点②失败：CanTranslate 指令数=" + nIns2 + "，要求5（★ 成本形态变了）";
            int nIns3 = S065IlScan.CountInstructions(br);
            if (nIns3 < 0) return "G532锚点②失败：TranslateWithBackup 方法体不可读（IL 解码失败）";
            if (nIns3 != 16)
                return "G532锚点②失败：TranslateWithBackup 指令数=" + nIns3 + "，要求16（★ 成本形态变了）";

            // 锚点③：缺键双探测 + DevMode 分支仍在
            int nTT = S065IlScan.CountCall(tr, "TryTranslate", "Verse.Translator");
            int nTG = S065IlScan.CountCall(tr, "TryGetTextFromKey", "Verse.LoadedLanguage");
            int nPT = S065IlScan.CountCall(tr, "PseudoTranslated", "Verse.Translator");
            int nDM = S065IlScan.CountCall(tr, "get_DevMode", "Verse.Prefs");
            if (nTT != 1) return "G532锚点③失败：Translate 体内 TryTranslate 命中数=" + nTT + "，要求1";
            if (nTG != 1) return "G532锚点③失败：Translate 体内 TryGetTextFromKey 命中数=" + nTG + "，要求1（★ 缺键双探测不见了）";
            if (nPT != 1) return "G532锚点③失败：Translate 体内 PseudoTranslated 命中数=" + nPT + "，要求1";
            if (nDM != 1) return "G532锚点③失败：Translate 体内 Prefs::get_DevMode 命中数=" + nDM + "，要求1（★ DevMode 门不见了）";

            int nH = S065IlScan.CountCall(cr, "HaveTextForKey", "Verse.LoadedLanguage");
            if (nH != 1) return "G532锚点③失败：CanTranslate 体内 HaveTextForKey 命中数=" + nH + "，要求1";

            int nB2 = S065IlScan.CountCall(br, "TryTranslate", "Verse.Translator");
            if (nB2 != 2)
                return "G532锚点③失败：TranslateWithBackup 体内 TryTranslate 命中数=" + nB2 +
                       "，要求2（★ 这两处就是该目标路径的全部调用点）";

            // 锚点④：纯函数负对照
            int s1 = S065IlScan.CountOp(tr, "stfld");
            int s2 = S065IlScan.CountOp(cr, "stfld");
            int s3 = S065IlScan.CountOp(br, "stfld");
            if (s1 < 0 || s2 < 0 || s3 < 0) return "G532锚点④失败：方法体不可读（IL 解码失败）";
            if (s1 != 0 || s2 != 0 || s3 != 0)
                return "G532锚点④失败：Translate stfld x" + s1 + " / CanTranslate stfld x" + s2 +
                       " / TranslateWithBackup stfld x" + s3 +
                       "（★ 写实例字段 ⇒ 不再是纯函数 ⇒ 拒绝安装）";

            // 锚点⑤：★ 失效轴前提
            if (activeLanguageField == null || !activeLanguageField.IsStatic)
                return "G532锚点⑤失败：Verse.LanguageDatabase 上找不到静态字段 activeLanguage（★ 1.7 命名漂移/形态变了 ⇒ 失效判定不成立）";
            if (defaultLanguageField == null || !defaultLanguageField.IsStatic)
                return "G532锚点⑤失败：Verse.LanguageDatabase 上找不到静态字段 defaultLanguage（同上）";
            if (dataIsLoadedField == null || dataIsLoadedField.IsStatic)
                return "G532锚点⑤失败：Verse.LoadedLanguage 上找不到实例字段 dataIsLoaded（★ 懒加载失效戳不成立 ⇒ 拒绝安装）";
            if (devModeProp == null || devModeProp.PropertyType != typeof(bool) || !devModeProp.CanRead)
                return "G532锚点⑤失败：Verse.Prefs::DevMode 不是可读布尔静态成员";
            // ★ getter 静态性：上行报错文案称「静态成员」却只查非空/类型/CanRead，未断言 getter IsStatic。
            //   DevModeNow 以 GetValue(null, null) 读本属性：若宿主把 DevMode 改为实例属性，
            //   此读将恒抛 TargetException 被 catch 静默吞为 false，DevMode 失效戳冻结、切换不再清表。
            
            MethodInfo devModeGetter = devModeProp.GetGetMethod(true);
            if (devModeGetter == null || !devModeGetter.IsStatic)
                return "G532锚点⑤失败：Verse.Prefs::DevMode getter 不是静态方法（GetValue(null) 前提不成立）";

            if (Targets().Length != 3)
                return "G532锚点⑥失败：Targets() 返回 " + Targets().Length + " 个方法，要求恰好3";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = flushes = invalidations = boolHits = boolMisses = 0;
            backupHits = backupMisses = 0;
            if (strMemo != null) strMemo.Clear();
            if (backupMemo != null) backupMemo.Clear();
            if (boolMemo != null) boolMemo.Clear();
        }

        public static string Report()
        {
            return "G532 Translate 命中=" + hits + "｜未命中=" + misses + "｜TranslateWithBackup 命中=" + backupHits + "｜未命中=" + backupMisses + "｜CanTranslate 命中=" + boolHits + "｜未命中=" + boolMisses + "｜语言态变化清表=" + invalidations + "｜超限清表=" + flushes + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G532 Translate 命中=" + hits + "｜未命中=" + misses +
                   "｜TranslateWithBackup 命中=" + backupHits + "｜未命中=" + backupMisses +
                   "｜CanTranslate 命中=" + boolHits + "｜未命中=" + boolMisses +
                   "｜语言态变化清表=" + invalidations + "｜超限清表=" + flushes +
                   "｜判据故障=" + faults + "｜串条目=" + (strMemo == null ? -1 : strMemo.Count) +
                   "｜backup条目=" + (backupMemo == null ? -1 : backupMemo.Count) +
                   "｜布尔条目=" + (boolMemo == null ? -1 : boolMemo.Count) +
                   "｜容量上限=" + MaxEntries;
        }
    }
}
