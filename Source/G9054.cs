using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // S1_P028 / G9054：RimWorld.GlobalControlsUtility::DoRealtimeClock(float,float,ref float)
    
    
    //
    
    
    //   ⚠ 锚点订正（2026-12-14 按当前 DLL 实读）：TargetCodeSize 旧值 240 → 新值 211；TargetLdindR4 旧值 1 → 新值 2。
    
    
    //   逐指令核对（本地解码原文）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //         using (new TextBlock(TextAnchor.MiddleRight))
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 整体接管 DoRealtimeClock：Rect 构造、两处 Prefs 读取、两处 DateTime.Now 实时读取、
    //   TextBlock 生命周期、Widgets.Label 调用与 curBaseY 递减全部按原次序重放；
    //   ① 把 " AM"/" PM" 这段翻译结果按语言缓存（语言切换即重建），不再每帧调 Translate；
    //   ② 把 DateTime.ToString(text) + text2 的拼接改为线程内复用 StringBuilder。
    //
    // -- 严格等价性论证（6 维零差异）--
    
    //      上下午判定仍是 DateTime.Now.Hour >= 12；文本仍由 DateTime.Now.ToString(text) 与 text2 顺序拼接。
    //   2. 缓存值来源：缓存串由与原体完全相同的表达式 $" {("AM".Translate())}" / $" {("PM".Translate())}" 生成，
    //      处理器类型参（TaggedString）与字面量（" "）同原体，故逐字符相同；只在 LanguageDatabase.activeLanguage 变更时重建。
    //   3. 时间实时性：DateTime.Now 仍是两次独立读取（不合并、不缓存时间值）。
    //   4. 随机数/存档：不调随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：只在 Unity 主线程（HUD OnGUI）执行；StringBuilder 为 [ThreadStatic]，静态缓存只存字符串、不持有宿主引用。
    //   6. 异常面：任何异常 catch 后 return true，交还原生执行；curBaseY 只在最后一步写入，回退时未被改动过。
    //
    
    
    
    //      String.Concat(a, "") 会直接返回 a（不分配），该分支本模块也走同一短路（text2.Length == 0 直接传 a），
    //      故收益只出现在 12 小时制分支；本模块不宣称另一种收益。
    //
    // -- 已知残差（如实声明）--
    //   宿主改版、目标缺失、任何异常 => fallbacks++ 并 return true，交还原生执行。
    //   语言若在同一 LoadedLanguage 实例上原地重载（不经 activeLanguage 变更），缓存不会自动失效；
    //   此时文本仍为上一语言，属已知残差（RimWorld 正常切语言会换实例）。
    [LeanModule("G9054", "HUD 实时时钟：缓存上下午译名并复用缓冲器", 1, HostGen.V17)]
    public static class G9054
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（653）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 652;

        public const string ContractId = "G9054.VC-RH-HUD_OVERLAY_STRING_FORMAT.realtime-clock-suffix-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.GlobalControlsUtility::DoRealtimeClock(float,float,ref float)@0x0600C219" +
            "（1.7 实测 codeSize=211 / 72 指令 / DateTime::get_Now 2 次 / Translate 2 个调用点 / String::Concat 1 次）。\n" +
            "消除的成本：每帧一次的 AM/PM 翻译查表，以及 DateTime.ToString + text2 的 String::Concat 中间串（12 小时制分支）。\n" +
            "做法：Prefix 整体接管 DoRealtimeClock，按原次序重放；上下午译名按 LanguageDatabase.activeLanguage 缓存、换语言即重建；拼接改用线程内复用 StringBuilder。\n" +
            "行为严格等价依据：Rect 实参与运算次序、格式串常量、Hour >= 12 判定、两处 DateTime.Now 独立读取、TextBlock 生命周期与 curBaseY 递减均逐字一致；缓存串由与原体相同的表达式生成。\n" +
            "安全阀：Gate 关闭、目标缺失、任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：HUD 每帧 OnGUI 绘制实时时钟（含游戏内 HUD 与世界界面）。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        
        private const int TargetCodeSize = 211;
        private const int TargetInsns = 72;
        private const int TargetNowCalls = 2;
        private const int TargetTranslateCalls = 2;
        private const int TargetModeReads = 2;
        private const int TargetToStringCalls = 1;
        private const int TargetConcatCalls = 1;
        private const int TargetLabelCalls = 1;
        private const int TargetTextBlockCtors = 1;
        private const int TargetDisposeCalls = 1;
        private const int TargetRectCtors = 1;
        
        private const int TargetLdindR4 = 2;
        private const int TargetStindR4 = 1;

        private static Type controlsType;
        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long bypassed;
        private static long fallbacks;
        private static long cachedSuffixHits;
        private static long cachedSuffixRebuilds;

        // 上下午译名缓存：只随 LanguageDatabase.activeLanguage 变更重建（不跨存档语义，纯派生文本）
        private static string cachedAm;
        private static string cachedPm;
        private static LoadedLanguage cachedLang;
        private static bool cachedValid;

        // 线程内复用；[ThreadStatic] 不能带初始化器，按需创建（Lazy 铁律）
        [ThreadStatic] private static StringBuilder threadSb;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                controlsType = AccessTools.TypeByName("RimWorld.GlobalControlsUtility");
                if (controlsType == null) return;
                // 不按方法名假定单一重载：逐个核签名与 STATIC 极性（1.7 实测唯一重载为 (float,float,ref float) 静态）
                MethodInfo[] cands = controlsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                for (int i = 0; i < cands.Length; i++)
                {
                    MethodInfo m = cands[i];
                    if (m.Name != "DoRealtimeClock") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 3 && ps[0].ParameterType == typeof(float) && ps[1].ParameterType == typeof(float)
                        && ps[2].ParameterType == typeof(float).MakeByRefType())
                    {
                        targetMethod = m;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9054 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9054), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        private static StringBuilder Acquire()
        {
            StringBuilder sb = threadSb;
            if (sb == null) { sb = new StringBuilder(128); threadSb = sb; }
            return sb;
        }

        // 与原体同一表达式生成，仅按语言缓存；返回串与原体逐字符相同
        private static string Suffix(bool isPm)
        {
            LoadedLanguage lang = LanguageDatabase.activeLanguage;
            if (!cachedValid || !ReferenceEquals(lang, cachedLang))
            {
                cachedAm = $" {("AM".Translate())}";
                cachedPm = $" {("PM".Translate())}";
                cachedLang = lang;
                cachedValid = true;
                cachedSuffixRebuilds++;
            }
            cachedSuffixHits++;
            return isPm ? cachedPm : cachedAm;
        }

        // =================================================================
        // Prefix：整体接管，按原次序重放，译名走缓存、拼接走复用缓冲器
        // =================================================================
        private static bool Prefix(float leftX, float width, ref float curBaseY)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Rect rect = new Rect(leftX - 20f, curBaseY - 26f, width + 20f - 7f, 26f);
                string text = (Prefs.TwelveHourClockMode ? "hh:mm" : "HH:mm");
                string text2 = "";
                if (Prefs.TwelveHourClockMode)
                {
                    text2 = Suffix(DateTime.Now.Hour >= 12);
                }
                string time = DateTime.Now.ToString(text);
                using (new TextBlock(TextAnchor.MiddleRight))
                {
                    if (text2.Length == 0)
                    {
                        Widgets.Label(rect, time);
                    }
                    else
                    {
                        StringBuilder sb = Acquire();
                        sb.Clear();
                        sb.Append(time).Append(text2);
                        Widgets.Label(rect, sb.ToString());
                    }
                }
                curBaseY -= 26f;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9054", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9054 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (controlsType == null)
                return "G9054 目标类型缺失：RimWorld.GlobalControlsUtility";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9054 目标方法缺失：DoRealtimeClock(float,float,ref float)";
            if (t.DeclaringType != controlsType)
                return "G9054 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9054 目标极性错误：DoRealtimeClock 1.7 实测为静态方法，不得按实例靶绑定 __instance";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float)
                || ps[2].ParameterType != typeof(float).MakeByRefType())
                return "G9054 目标签名异常：要求 (System.Single leftX, System.Single width, System.Single& curBaseY)";
            if (ps[0].Name != "leftX" || ps[1].Name != "width" || ps[2].Name != "curBaseY")
                return "G9054 目标形参名异常：" + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name + "，1.7 实测 leftX/width/curBaseY（按名绑定，防静默零挂载）";
            if (t.ReturnType != typeof(void))
                return "G9054 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            MethodInfo pre = typeof(G9054).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9054 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != typeof(float) || pp[1].ParameterType != typeof(float) ||
                pp[2].ParameterType != typeof(float).MakeByRefType())
                return "G9054 Prefix 签名异常：要求 bool Prefix(float leftX, float width, ref float curBaseY)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9054 锚点：DoRealtimeClock codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9054 锚点：DoRealtimeClock 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cNow = S062IlScan.CountCall(t, "get_Now", "DateTime");
            if (cNow != TargetNowCalls)
                return "G9054 锚点：内部 DateTime::get_Now=" + cNow + "，1.7 实测 " + TargetNowCalls + "（两处语义点不同，禁合并）";
            int cTr = S062IlScan.CountCall(t, "Translate", "Translator");
            if (cTr != TargetTranslateCalls)
                return "G9054 锚点：内部 Translate=" + cTr + "，1.7 实测 " + TargetTranslateCalls;
            int cMode = S062IlScan.CountCall(t, "get_TwelveHourClockMode", "Prefs");
            if (cMode != TargetModeReads)
                return "G9054 锚点：内部 TwelveHourClockMode 读取=" + cMode + "，1.7 实测 " + TargetModeReads;
            int cTs = S062IlScan.CountCall(t, "ToString", "DateTime");
            if (cTs != TargetToStringCalls)
                return "G9054 锚点：内部 DateTime::ToString=" + cTs + "，1.7 实测 " + TargetToStringCalls;
            int cCc = S062IlScan.CountCall(t, "Concat", "String");
            if (cCc != TargetConcatCalls)
                return "G9054 锚点：内部 String::Concat=" + cCc + "，1.7 实测 " + TargetConcatCalls;
            int cLb = S062IlScan.CountCall(t, "Label", "Widgets");
            if (cLb != TargetLabelCalls)
                return "G9054 锚点：内部 Widgets::Label=" + cLb + "，1.7 实测 " + TargetLabelCalls;
            int cTb = S062IlScan.CountCall(t, ".ctor", "TextBlock");
            if (cTb != TargetTextBlockCtors)
                return "G9054 锚点：内部 TextBlock 构造=" + cTb + "，1.7 实测 " + TargetTextBlockCtors;
            int cDi = S062IlScan.CountCall(t, "Dispose", "IDisposable");
            if (cDi != TargetDisposeCalls)
                return "G9054 锚点：内部 IDisposable::Dispose=" + cDi + "，1.7 实测 " + TargetDisposeCalls;
            int cRc = S062IlScan.CountCall(t, ".ctor", "Rect");
            if (cRc != TargetRectCtors)
                return "G9054 锚点：内部 Rect 构造=" + cRc + "，1.7 实测 " + TargetRectCtors;
            int cLd = S062IlScan.CountOp(t, "ldind.r4");
            if (cLd != TargetLdindR4)
                return "G9054 锚点：ldind.r4=" + cLd + "，1.7 实测 " + TargetLdindR4 + "（ref curBaseY 读取形态）";
            int cSt = S062IlScan.CountOp(t, "stind.r4");
            if (cSt != TargetStindR4)
                return "G9054 锚点：stind.r4=" + cSt + "，1.7 实测 " + TargetStindR4 + "（ref curBaseY 写回形态）";

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(controlsType, "DoRealtimeClockX") != null)
                return "G9054 负对照失守：编造方法 DoRealtimeClockX 竟然存在（判据空转）";
            if (AccessTools.TypeByName("RimWorld.GlobalControlsUtilityX") != null)
                return "G9054 负对照失守：编造类型 GlobalControlsUtilityX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            bypassed = 0;
            fallbacks = 0;
            cachedSuffixHits = 0;
            cachedSuffixRebuilds = 0;
        }

        public static string Report()
        {
            return "G9054 接管=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks
                + "｜译名缓存命中=" + cachedSuffixHits + "｜译名重建=" + cachedSuffixRebuilds;
        }
    }
}
