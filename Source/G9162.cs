// ============================================================================
// G9162 · RimWorld.BookUIUtility::DrawDangers(UnityEngine.Rect, ref float, Verse.Book)

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ

// ============================================================================


//          （概率 <=0 或 NaN 时整段跳过；patch 必须保留该门控）




//          ← DefaultInterpolatedStringHandler(4, 2)
//            AppendLiteral("- ")
//            AppendFormatted<TaggedString>(Translate("BookMentalBreak"))
//            AppendLiteral(": ")
//            AppendFormatted<TaggedString>(Translate("PerHour",
//                NamedArgument ← GenText::ToStringPercent(book.MentalBreakChancePerHour, "0.0")))
//            ToStringAndClear()


//     ToStringPercent 中间串；门控、两次 y 步进、两个控件绘制本体不可省。
//
// 【改造方案：门控 + 有界缓存 + 惰性只读 + 局部内存】
//   1) 门控照抄：chance > 0f 才进入，否则 return true 交还原方法（原版同样什么都不画）。
//   2) 译文串按「语言对象 + 开发者模式」纪元化缓存：纪元一变即整表清空，避免陈旧译文。

//      门控已排除 NaN 与 ±0，不存在「不同位型判等」；容量上限 512，超限清空重来（有界不增长）。
//   4) 缓存值只在未命中时惰性构造（含 DefaultInterpolatedStringHandler 原样拼接），
//      命中路径零 handler、零 ToStringPercent、零 Translate。
//   ⚠ 不采用 Transpiler：Prefix 复现「1 分支 + 2 次 y+=10f + 2 个控件调用」即可，
//     强改 54 条指令的 IL 维护成本远高于收益。
//
// 【严格等价性（6 维零差异）】
//   返回值：void 原样；ref float y 的浮点步进与原版逐次相同（同为 +10f 两次，顺序不变）。
//   渲染顺序：DrawSubheader → y+=10 → Label → y+=10 的控件序列、GUI 状态、Rect 全部保留，

//   RNG：原方法零 RNG，本方案零新增。
//   线程：Unity 主线程 OnGUI，缓存无跨线程写。

//   存档：不触碰 Scribe。
//   异常：缓存构造阶段抛异常 ⇒ 尚未绘制任何控件 ⇒ return true 交还原方法（与原版行为一致）；
//         绘制阶段抛异常 ⇒ 不重跑（否则会重复绘制并二次推进 y），原样抛出。
//   ⚠ DrawSubheader 是 BookUIUtility 的私有静态成员，本模块在独立程序集里点不到它，
//     故经 Delegate.CreateDelegate 建一次强类型委托复用；建不出来即 Validate 失败（fail-closed）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9162", "书本信息面板危险提示改有界缓存拼接", 1, HostGen.V17)]
    public static class G9162
    {
        public static ModuleState State;
        private const int Slot = 669;
        public const string ContractId = "G9162.BookUIUtility.DrawDangersCache.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.BookUIUtility::DrawDangers(UnityEngine.Rect,ref float,Verse.Book)@0x0600D27F；" +
            "Prefix 在原版门控 book.MentalBreakChancePerHour>0 内复现整段绘制：DrawSubheader 译文串与 Widgets.Label 插值串按" +
            "（语言对象 + 开发者模式纪元, 概率 float 精确值）做有界缓存（上限 512，超限清空），两次 y+=10f 与两个控件调用逐字保留；" +
            "门控不成立时交还原方法（原版同样不绘制）；缓存构造阶段异常才回落，绘制阶段异常原样抛出以保持终态一致。" +
            "仅在宿主 IL 长度 170 且代际为 V17 时安装。";

        // 私有被调者的强类型委托（Delegates 是密封引用类型，建一次复用，调用零装箱零数组分配）。
        private delegate void DrawSubheaderDelegate(Rect rect, ref float y, string title);

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo labelMethod;
        private static DrawSubheaderDelegate drawSubheader;
        private static string resolveError;
        private static bool resolved;

        private const int LabelCacheCap = 512;

        // 惰性缓存：静态初始化器只建空容器，不读 Find.* / DefDatabase / Current.Game（存档中途启用安全）。
        private static readonly Dictionary<float, string> labelCache = new Dictionary<float, string>(256);
        private static string subheaderText;
        private static object cacheLanguage;
        private static bool cacheDevMode;
        private static bool cachePrimed;

        private static long hits;
        private static long guardedFallbacks;
        private static long cacheMisses;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(BookUIUtility), "DrawDangers",
                    new[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(Book) });
                labelMethod = AccessTools.Method(
                    typeof(Widgets), "Label",
                    new[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(string), typeof(TipSignal) });
                MethodInfo sub = AccessTools.Method(
                    typeof(BookUIUtility), "DrawSubheader",
                    new[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(string) });
                if (sub != null)
                {
                    drawSubheader = Delegate.CreateDelegate(typeof(DrawSubheaderDelegate), sub) as DrawSubheaderDelegate;
                }
                prefixMethod = typeof(G9162).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 运行时安装入口（必需）：本类不带 [HarmonyPatch] 目标特性，属性驱动路径会抛
        //   HarmonyException「Patching exception in method null」⇒ 必须显式提供 Install(Harmony)。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9162 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9162 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9162 目标方法缺失 BookUIUtility::DrawDangers(Rect, ref float, Book)";
            if (!targetMethod.IsStatic) return "G9162 目标方法必须是静态方法（当前为实例方法，绑定形态会整体错位）";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 3) return "G9162 目标形参个数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(Rect)) return "G9162 首参类型不符：" + hp[0].ParameterType;
            if (hp[1].ParameterType != typeof(float).MakeByRefType()) return "G9162 次参类型不符：" + hp[1].ParameterType;
            if (hp[2].ParameterType != typeof(Book)) return "G9162 三参类型不符：" + hp[2].ParameterType;
            if (hp[0].Name != "rect" || hp[1].Name != "y" || hp[2].Name != "book")
                return "G9162 目标形参名漂移：" + hp[0].Name + "," + hp[1].Name + "," + hp[2].Name;
            if (drawSubheader == null) return "G9162 私有被调者 DrawSubheader(Rect, ref float, string) 绑定失败";
            if (labelMethod == null) return "G9162 Widgets::Label(Rect, ref float, string, TipSignal) 重载缺失";
            if (prefixMethod == null) return "G9162 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9162 Prefix 必须返回 bool";
            ParameterInfo[] pp = prefixMethod.GetParameters();
            // 形参名机械闸：补丁框架对普通形参只按名字绑定，名字或类型不符即整组静默挂 0 个。
            for (int i = 0; i < hp.Length; i++)
            {
                bool bound = false;
                for (int j = 0; j < pp.Length; j++)
                {
                    if (pp[j].Name == hp[i].Name && pp[j].ParameterType == hp[i].ParameterType) { bound = true; break; }
                }
                if (!bound) return "G9162 Prefix 形参绑定不符：" + hp[i].Name + "(" + hp[i].ParameterType + ") 无同名同型形参";
            }
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9162 目标 IL 读取失败：" + err;
            if (codeSize != 170) return "G9162 目标 IL 长度漂移：期望 170，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        // 纪元同步：语言对象或开发者模式变化即整表作废，保证缓存串永不过期。
        private static void SyncEpoch()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            if (!cachePrimed || !ReferenceEquals(lang, cacheLanguage) || dev != cacheDevMode)
            {
                labelCache.Clear();
                subheaderText = null;
                cacheLanguage = lang;
                cacheDevMode = dev;
                cachePrimed = true;
            }
        }

        // 与原版逐字等价的插值构造（只在未命中时执行）。
        private static string BuildLabel(float chance)
        {
            DefaultInterpolatedStringHandler handler = new DefaultInterpolatedStringHandler(4, 2);
            handler.AppendLiteral("- ");
            handler.AppendFormatted(Translator.Translate("BookMentalBreak"));
            handler.AppendLiteral(": ");
            handler.AppendFormatted(TranslatorFormattedStringExtensions.Translate(
                "PerHour", (NamedArgument)GenText.ToStringPercent(chance, "0.0")));
            return handler.ToStringAndClear();
        }

        private static bool Prefix(Rect rect, ref float y, Book book)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (book == null || drawSubheader == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            float chance = book.MentalBreakChancePerHour;
            
            if (!(chance > 0f)) { if (meter) ModuleProbe.Miss(Slot); return true; }
            string sub;
            string label;
            try
            {
                SyncEpoch();
                sub = subheaderText;
                if (sub == null)
                {
                    sub = Translator.Translate("Dangers");
                    subheaderText = sub;
                }
                if (!labelCache.TryGetValue(chance, out label))
                {
                    cacheMisses++;
                    if (labelCache.Count >= LabelCacheCap) labelCache.Clear();
                    label = BuildLabel(chance);
                    labelCache[chance] = label;
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9162", e);
                guardedFallbacks++;
                return true; // 尚未绘制任何控件，回落安全
            }
            drawSubheader(rect, ref y, sub);
            y += 10f;
            Widgets.Label(rect, ref y, label, default(TipSignal));
            y += 10f;
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        public static string Report()
        {
            return "G9162 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " misses=" + cacheMisses + " cached=" + labelCache.Count
                 + " active=" + (State != null && State.Active);
        }
    }
}
