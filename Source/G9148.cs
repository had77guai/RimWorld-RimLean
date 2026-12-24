// ============================================================================
// G9148 · 模组上传确认行：译文查表与 "Tip" 拼接按语言复用

//   成本分组：对话框 OnGUI 翻译与布局 · 频率：HOT_FRAME（每帧热点）
//   ExactKey : Assembly-CSharp::RimWorld.Dialog_ConfirmModUpload::AssetPackOption(

//


//   形参：(1,'checkBoxPos' Vector2) (2,'inRect' Rect) (3,'value' ref bool)


//   IL 逐字节实读（调用点已解析）：
//     Widgets::Checkbox(checkBoxPos, ref value, 24f, disabled, false, null, null)

//                     checkBoxPos.y + 24f - Text.LineHeight / 2f,
//                     inRect.width / 2f, 24f)

//     Widgets.Label(rect, Translator.Translate(key))

//     TooltipHandler.TipRegion(new Rect(checkBoxPos.x, checkBoxPos.y, 34f, rect.width + 24f),
//                              Translator.Translate(key + "Tip"))
//


//     未命中再查 LanguageDatabase::defaultLanguage；随后 Prefs::DevMode 为真时把结果过
//     PseudoTranslated 并重建 TaggedString。本行每帧每行调它两次，其中第二次还先做
//     key + "Tip" 的 String::Concat（一次堆分配）。
//   · Text::get_LineHeight() 当前程序集 IL（12B / 4 条）= lineHeights[(int)fontInt]，本身就是一次

//     却要自担 lineHeights 被重建后的陈旧风险。本模块照原样调用它，不缓存。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 等价重放方法体并交回（return false），只把两次 Translate 换成有界缓存：

//     · 失效源按当前版本 Translate 的依赖面写全：LanguageDatabase.activeLanguage（语言数据本体，
//       切语言即换对象）、Prefs.DevMode（伪翻译分支）。两者任一变化 ⇒ 两张表整体清空。
//     · "Tip" 拼接并入缓存：以同一个 key 为键另存 Translate(key + "Tip")，命中路径不再分配
//       拼接串。两张表各上限 256，超限整体清空（有界、不增长）。
//     · 缓存未就绪（activeLanguage 尚未装载）时直接直算，不入缓存。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 同一绘制序列、同一 Rect 坐标、同一 GUI.color 两侧赋值、同一 Label/TipRegion 重载；
//     Checkbox 仍是同一个调用，ref value 的就地改写语义原样保留（缓存绝不覆盖它）。
//   · 译文只在「语言与 DevMode 未变」时复用，而 Translate 当前只依赖这两项 + key。
//   · 只读宿主静态状态，不写任何宿主字段、不碰 Rand、不加锁；仅主线程（IMGUI）。
//   · 任何异常一律 return true，交还原生执行。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一且为静态方法 / 形参名与类型逐字 / 返回 void /
//   当前程序集 IL 结构自校准（Checkbox=Label=TipRegion=1、Translate=2、Concat=1、LineHeight=1、
//   Rect 构造 2、GUI.set_color 2 且 gray+white 恰好等量、TipSignal 隐式转换 1）/
//   Prefix 形参名与宿主逐字一致。任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9148", "上传确认行译文与拼接复用", 1, HostGen.V17)]
    public static class G9148
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（738）；打点见本模块的补丁与替代方法（Entered=入口 / Fallback=guard 放行原版 / Hit=生效 / Miss=尝试未命中；异常路径不计）。
        private const int Slot = 737;

        public const string ContractId = "G9148.Dialog_ConfirmModUpload.asset-pack-option.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Dialog_ConfirmModUpload::AssetPackOption("
            + "UnityEngine.Vector2,UnityEngine.Rect,ref bool,string,bool)。\n"
            + "消除的成本路径：每帧每行两次 Translator::Translate 查表（含一次 key + \"Tip\" 的 String::Concat 分配）。\n"
            + "本模块以 Prefix 等价重放方法体（return false），把两次查表换成按 (key, activeLanguage, DevMode) 的有界缓存，"
            + "拼接串同样并入缓存；Text.LineHeight 当前已是数组读、按证据不缓存。\n"
            + "严格等价依据：同一绘制序列与同一 Rect / GUI.color 两侧赋值、同一重载；ref value 仍由原 Checkbox 就地改写、缓存不覆盖；"
            + "语言或 DevMode 变化即整表清空；只读宿主状态、零 RNG、零存档写入。\n"
            + "安全阀：形参名与类型逐字核、当前版本 IL 结构自校准、Prefix 签名核；任一不符即不挂载；缓存有界 ...、超限整体清空。\n"
            + "触发生效条件：HOT_FRAME，模组上传确认窗口打开期间每行每帧。";

        private const int CacheLimit = 256;

        private static MethodInfo targetMethod;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> labelCache;
        private static Dictionary<string, TaggedString> tipCache;
        private static object cacheLanguage;
        private static object cacheDefaultLanguage;
        private static bool cacheDevMode;

        private static long calls;
        private static long hits;
        private static long misses;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Dialog_ConfirmModUpload), "AssetPackOption",
                    new Type[] { typeof(Vector2), typeof(Rect), typeof(bool).MakeByRefType(), typeof(string), typeof(bool) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9148", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 的安装序：模块有 Install(Harmony) 就调用它 ⇒ 本模块不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9148).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9148 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9148 目标未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(Dialog_ConfirmModUpload))
                return "G9148 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9148 锚点不是方法";
            // 当前程序集 mdStatic=True：静态方法，不得照搬实例方法的 __instance 绑定。
            if (!mi.IsStatic)
                return "G9148 锚点应为静态方法（当前 mdStatic=True），不得按实例方法用 __instance";
            if (mi.ReturnType != typeof(void))
                return "G9148 锚点返回类型异常：" + mi.ReturnType.FullName;

            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 5)
                return "G9148 锚点形参数=" + hostParams.Length + "，要求5（重载或签名已变）";
            string[] wantNames = new string[] { "checkBoxPos", "inRect", "value", "key", "disabled" };
            Type[] wantTypes = new Type[]
            {
                typeof(Vector2), typeof(Rect), typeof(bool).MakeByRefType(), typeof(string), typeof(bool)
            };
            for (int i = 0; i < 5; i++)
            {
                if (hostParams[i].Name != wantNames[i])
                    return "G9148 锚点形参" + i + "名=" + hostParams[i].Name + "，期望 " + wantNames[i];
                if (hostParams[i].ParameterType != wantTypes[i])
                    return "G9148 锚点形参" + i + "类型=" + hostParams[i].ParameterType + "，期望 " + wantTypes[i];
            }

            // ── 当前程序集 IL 结构自校准（不钉历史计数，全部从方法体本身读出后判关系是否仍成立）──
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9148 锚点方法体解码失败：" + err;

            int checkbox = S062IlScan.CountCall(t, "Checkbox", "Widgets");
            int label = S062IlScan.CountCall(t, "Label", "Widgets");
            int tipRegion = S062IlScan.CountCall(t, "TipRegion", "TooltipHandler");
            int translate = S062IlScan.CountCall(t, "Translate", "Translator");
            int concat = S062IlScan.CountCall(t, "Concat", "String");
            int lineHeight = S062IlScan.CountCall(t, "get_LineHeight", "Text");
            int implicitTip = S062IlScan.CountCall(t, "op_Implicit", "TipSignal");
            
            
            
            int rectCtors = S062IlScan.CountCall(t, ".ctor", "Rect");
            int rectWidth = S062IlScan.CountCall(t, "get_width", "Rect");
            int setColor = S062IlScan.CountCall(t, "set_color", "GUI");
            int gray = S062IlScan.CountCall(t, "get_gray", "Color");
            int white = S062IlScan.CountCall(t, "get_white", "Color");
            if (checkbox < 0 || label < 0 || tipRegion < 0 || translate < 0 || concat < 0
                || lineHeight < 0 || implicitTip < 0 || rectCtors < 0 || rectWidth < 0
                || setColor < 0 || gray < 0 || white < 0)
                return "G9148 锚点方法体部分指令解析失败（计数返回 -1）";

            // 关系式（自校准）：两次查表恰好供 Label 与 TipRegion 各一次；拼接与隐式转换恰好各随 TipRegion；
            //   LineHeight 恰好被一次矩形高度使用；两个 Rect 构造 = 标签矩形 + tooltip 矩形；
            //   GUI.color 的两侧赋值恰好是 gray + white 各一次。
            if (checkbox != 1)
                return "G9148 锚点 Checkbox 调用数=" + checkbox + "，要求1（绘制本体已变）";
            if (label != 1 || tipRegion != 1)
                return "G9148 锚点 Label=" + label + " TipRegion=" + tipRegion + "，要求各1";
            if (translate != label + tipRegion)
                return "G9148 锚点 Translate=" + translate + "，要求等于 Label+TipRegion=" + (label + tipRegion);
            if (concat != tipRegion || implicitTip != tipRegion)
                return "G9148 锚点 Concat=" + concat + " op_Implicit=" + implicitTip + "，要求各等于 TipRegion=" + tipRegion;
            if (lineHeight != 1)
                return "G9148 锚点 Text.LineHeight 读取数=" + lineHeight + "，要求1";
            if (rectCtors != tipRegion + 1 || rectWidth != tipRegion + 1)
                return "G9148 锚点 Rect 构造=" + rectCtors + " width 读取=" + rectWidth + "，要求各为 TipRegion+1=" + (tipRegion + 1);
            if (gray + white != setColor || gray != 1 || white != 1)
                return "G9148 锚点 GUI.set_color=" + setColor + " gray=" + gray + " white=" + white + "，要求 gray+white==set_color 且各1";

            // ── Prefix 签名 + 形参名机械闸（补丁框架按名字绑定，名字不符会静默挂 0 个）──
            MethodInfo pre = typeof(G9148).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9148 Prefix 方法签名异常（要求 static bool Prefix(...)）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != hostParams.Length)
                return "G9148 Prefix 形参数=" + pp.Length + "，与宿主 " + hostParams.Length + " 不符";
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name != hostParams[i].Name)
                    return "G9148 Prefix 形参" + i + "名=" + pp[i].Name + "，与宿主 " + hostParams[i].Name + " 不符（会静默挂 0 个）";
                if (pp[i].ParameterType != hostParams[i].ParameterType)
                    return "G9148 Prefix 形参" + i + "类型=" + pp[i].ParameterType + "，与宿主 " + hostParams[i].ParameterType + " 不符";
            }
            return null;
        }

        
        private static bool Prefix(Vector2 checkBoxPos, Rect inRect, ref bool value, string key, bool disabled)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            TaggedString labelText;
            TaggedString tipText;
            try
            {
                if (key == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                labelText = TranslateCached(key);
                tipText = TranslateTipCached(key);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9148", e);
                fallbacks++;
                return true;
            }
            // 绘制段：与原方法逐条同序同参。此处不吞异常（原方法在同样的宿主状态下也会抛）。
            Widgets.Checkbox(checkBoxPos, ref value, 24f, disabled, false, null, null);
            Rect rect = new Rect(checkBoxPos.x + 24f + 10f, checkBoxPos.y + 24f - Text.LineHeight / 2f,
                inRect.width / 2f, 24f);
            if (disabled) GUI.color = Color.gray;
            Widgets.Label(rect, labelText);
            GUI.color = Color.white;
            TooltipHandler.TipRegion(new Rect(checkBoxPos.x, checkBoxPos.y, 34f, rect.width + 24f), (TipSignal)tipText);
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        private static TaggedString TranslateCached(string key)
        {
            EnsureCacheFresh();
            if (labelCache == null) return Translator.Translate(key);
            TaggedString v;
            if (labelCache.TryGetValue(key, out v)) { hits++; return v; }
            misses++;
            v = Translator.Translate(key);
            if (labelCache.Count >= CacheLimit) labelCache.Clear();
            labelCache[key] = v;
            return v;
        }

        private static TaggedString TranslateTipCached(string key)
        {
            EnsureCacheFresh();
            if (tipCache == null) return Translator.Translate(key + "Tip");
            TaggedString v;
            if (tipCache.TryGetValue(key, out v)) { hits++; return v; }
            misses++;
            v = Translator.Translate(key + "Tip");
            if (tipCache.Count >= CacheLimit) tipCache.Clear();
            tipCache[key] = v;
            return v;
        }

        // 失效源：当前版本 Translate 只依赖 key、语言数据（activeLanguage/defaultLanguage）与 Prefs.DevMode。
        // 语言数据未就绪时不入缓存（直算），避免把「尚未装载」的结果永久缓存。
        private static void EnsureCacheFresh()
        {
            object lang = LanguageDatabase.activeLanguage;
            object defLang = LanguageDatabase.defaultLanguage;
            bool dev = Prefs.DevMode;
            if (lang == null)
            {
                // 活动语言缺失：清掉旧表，本轮直算，不写入缓存。
                if (labelCache != null) { labelCache.Clear(); tipCache.Clear(); }
                cacheLanguage = null; cacheDefaultLanguage = null; cacheDevMode = dev;
                return;
            }
            if (labelCache != null && object.ReferenceEquals(lang, cacheLanguage)
                && object.ReferenceEquals(defLang, cacheDefaultLanguage) && dev == cacheDevMode) return;
            if (labelCache == null)
            {
                labelCache = new Dictionary<string, TaggedString>();
                tipCache = new Dictionary<string, TaggedString>();
            }
            else
            {
                labelCache.Clear();
                tipCache.Clear();
            }
            cacheLanguage = lang;
            cacheDefaultLanguage = defLang;
            cacheDevMode = dev;
        }

        public static void Clear()
        {
            labelCache = null;
            tipCache = null;
            cacheLanguage = null;
            cacheDefaultLanguage = null;
            cacheDevMode = false;
            calls = hits = misses = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9148 进入=" + calls + "｜缓存命中=" + hits + "｜未命中=" + misses
                 + "｜回落原生=" + fallbacks;
        }
    }
}
