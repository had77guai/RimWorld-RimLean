using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    // Module G9121: memoized caravan "days worth of food" label.
    //
    // Target: RimWorld.Planet.CaravanUIUtility.GetDaysWorthOfFoodLabel(ValueTuple<float,float>, bool),
    // a static label formatter that DrawCaravanInfo calls every frame.
    //
    // Cost eliminated: the per-frame Translator.Translate call and the string interpolation
    // inside the native body.
    //
    // Design: a bounded memo table keyed by the exact argument bits (two float bit patterns
    // plus the bool flag); a hit returns the byte-identical label string.
    //
    // Invalidation stamps: active language instance, default language instance, both
    // dataIsLoaded flags, DevMode, UI scale and current font; any change clears the table.
    //
    // Stamp members verified against the installed assembly: Verse.LanguageDatabase.activeLanguage /
    // defaultLanguage fields, Verse.LoadedLanguage.dataIsLoaded field, Prefs.DevMode and
    // Prefs.UIScale getters, Verse.Text.Font getter.
    //
    // Capacity: 512 entries; when full the table is cleared and rebuilt (the caravan UI panel
    // holds far fewer rows). A miss runs the native body; the postfix stores the result under
    // the stamp version captured on entry, so a concurrent invalidation cannot insert stale data.
    // Equivalence argument: the native method is a pure function of (tuple, flag) plus the
    // flags, DevMode, and (best-effort) UI scale and font. Misses run the native body and
    // store its result; hits only replay a previously produced string.
    // No RNG, no enumeration order and no save writes are involved. Interaction with G532
    // (Translator.Translate memo): none needed, both caches are keyed and invalidated on their own.
    //
    // Safety: any exception falls back to the native path; the cache is only touched under its lock.
    // A partially written table can never be observed: entries are inserted under the same lock
    // that readers take, and the stamp version check rejects entries produced before a clear.
    //
    //
    [LeanModule("G9121", "商队行军粮草天数标签记忆化", 2, HostGen.V17)]
    public static class G9121
    {
        public static ModuleState State;
        private const int Slot = 583;
        // ★ 运行读数探针：Slot=manifest 行号 584；读数形态：Entered 入口 / guard 未通过记 Fallback / Hit 生效 / Miss 未生效，异常不计。
        public const string ContractId = "G9121.caravan-food-days-label.v1";
        public const string ContractDescription =
            "ExactKey: Assembly-CSharp::RimWorld.Planet.CaravanUIUtility::GetDaysWorthOfFoodLabel(System.ValueTuple`2<float,float>,bool)。" +
            "消除成本: 随 DrawCaravanInfo 每帧重跑 Translator.Translate 与字符串插值; 本模块以 (入参浮点位模式, bool) 为键记忆化最终标签串, 命中直接返回逐字相同文本。" +
            "失效戳: 活动语言实例、默认语言实例、二者 dataIsLoaded、DevMode 任一变化即整表清空; UI 缩放与字体为附加失效戳轴, Validate 对二者(及 DevMode)硬拦解析失败/索引器/类型或静态极性漂移, 缺失即不挂载。" +
            "容量上限 512 条, 超限整表清空重建(有界面板条目量级远小于此)。miss 走原版路径并由 postfix 按入场版本戳存入; 任何异常回落原生。" +
            "Validate 自校准: 静态性、参数类型、返回类型、Prefix 签名, 及 IL 逐指令解码断言仍以静态 call 调用 Verse.Translator.Translate 且指令流恰好耗尽方法体字节。";

        private static MethodInfo targetMethod;
        private static FieldInfo activeLanguageField;
        private static FieldInfo defaultLanguageField;
        private static FieldInfo dataIsLoadedField;
        private static PropertyInfo devModeProp;
        private static PropertyInfo uiScaleProp;
        private static PropertyInfo fontProp;
        private static bool resolved;

        private const int MaxEntries = 512;

        private struct CacheKey : IEquatable<CacheKey>
        {
            private readonly int bits0;
            private readonly int bits1;
            private readonly bool flag;

            public CacheKey(float a, float b, bool f)
            {
                bits0 = BitConverter.SingleToInt32Bits(a);
                bits1 = BitConverter.SingleToInt32Bits(b);
                flag = f;
            }

            public bool Equals(CacheKey other)
            {
                return bits0 == other.bits0 && bits1 == other.bits1 && flag == other.flag;
            }

            public override bool Equals(object obj)
            {
                return obj is CacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = 17;
                    h = h * 31 + bits0;
                    h = h * 31 + bits1;
                    h = h * 31 + (flag ? 1 : 0);
                    return h;
                }
            }
        }

        private static readonly Dictionary<CacheKey, string> Cache = new Dictionary<CacheKey, string>(128);

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;
        private static long invalidations;

        private static int stampVersion;
        private static bool stampInit;
        private static object stampActive;
        private static object stampDefault;
        private static bool stampActiveLoaded;
        private static bool stampDefaultLoaded;
        private static bool stampDevMode;
        private static float stampUiScale;
        private static object stampFont;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(CaravanUIUtility), "GetDaysWorthOfFoodLabel",
                new Type[] { typeof(ValueTuple<float, float>), typeof(bool) });
            activeLanguageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            defaultLanguageField = AccessTools.Field(typeof(LanguageDatabase), "defaultLanguage");
            dataIsLoadedField = AccessTools.Field(typeof(LoadedLanguage), "dataIsLoaded");
            devModeProp = AccessTools.Property(typeof(Prefs), "DevMode");
            uiScaleProp = AccessTools.Property(typeof(Prefs), "UIScale");
            fontProp = AccessTools.Property(typeof(Text), "Font");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9121 host generation mismatch, expected V17";
            if (targetMethod == null)
                return "G9121 target method missing";
            if (!targetMethod.IsStatic)
                return "G9121 target method is not static";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(string))
                return "G9121 target return type mismatch";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(ValueTuple<float, float>) || ps[1].ParameterType != typeof(bool))
                return "G9121 target parameter types mismatch";
            
            
            if (activeLanguageField == null || !activeLanguageField.IsStatic)
                return "G9121 activeLanguage field unresolved";
            if (defaultLanguageField == null || !defaultLanguageField.IsStatic)
                return "G9121 defaultLanguage field unresolved";
            if (dataIsLoadedField == null || dataIsLoadedField.IsStatic)
                return "G9121 dataIsLoaded field unresolved";
            if (devModeProp == null || !devModeProp.GetIndexParameters().Length.Equals(0) ||
                devModeProp.PropertyType != typeof(bool) ||
                devModeProp.GetGetMethod() == null || !devModeProp.GetGetMethod().IsStatic)
                return "G9121 DevMode property unresolved, indexed, non-bool or non-static";
            
            
            if (uiScaleProp == null || uiScaleProp.GetIndexParameters().Length != 0 ||
                uiScaleProp.PropertyType != typeof(float) ||
                uiScaleProp.GetGetMethod() == null || !uiScaleProp.GetGetMethod().IsStatic)
                return "G9121 UIScale property unresolved, indexed, non-float or non-static";
            if (fontProp == null || fontProp.GetIndexParameters().Length != 0 ||
                fontProp.PropertyType != typeof(GameFont) ||
                fontProp.GetGetMethod() == null || !fontProp.GetGetMethod().IsStatic)
                return "G9121 Font property unresolved, indexed, wrong-type or non-static";
            MethodInfo mPre = typeof(G9121).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null)
                return "G9121 Prefix signature missing";
            MethodBody body = mi.GetMethodBody();
            if (body == null)
                return "G9121 target method body missing";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0)
                return "G9121 target IL empty";
            if (!IlCallsTranslate(mi, il))
                return "G9121 target IL no longer calls Translator.Translate";
            return null;
        }

        // Self-calibrating IL walk: operand widths come from the runtime authoritative
        // OpCodes table (never hand-copied literals), tokens are resolved through
        // Module.ResolveMethod (never compared as raw numbers), and the walk must
        // consume the body bytes exactly. Any decode failure returns false (fail-closed).
        private static bool IlCallsTranslate(MethodInfo target, byte[] il)
        {
            try
            {
                Dictionary<short, int> sizes = new Dictionary<short, int>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    OpCode oc = (OpCode)f.GetValue(null);
                    int sz;
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineNone: sz = 0; break;
                        case OperandType.ShortInlineBrTarget: sz = 1; break;
                        case OperandType.ShortInlineI: sz = 1; break;
                        case OperandType.ShortInlineVar: sz = 1; break;
                        case OperandType.InlineVar: sz = 2; break;
                        case OperandType.ShortInlineR: sz = 4; break;
                        case OperandType.InlineI: sz = 4; break;
                        case OperandType.InlineR: sz = 4; break;
                        case OperandType.InlineBrTarget: sz = 4; break;
                        case OperandType.InlineField: sz = 4; break;
                        case OperandType.InlineMethod: sz = 4; break;
                        case OperandType.InlineSig: sz = 4; break;
                        case OperandType.InlineString: sz = 4; break;
                        case OperandType.InlineTok: sz = 4; break;
                        case OperandType.InlineType: sz = 4; break;
                        case OperandType.InlineI8: sz = 8; break;
                        case OperandType.InlineSwitch: sz = -1; break;
                        default: return false;
                    }
                    sizes[(short)oc.Value] = sz;
                }
                bool found = false;
                int i = 0;
                while (i < il.Length)
                {
                    short op;
                    byte b = il[i++];
                    if (b == 0xFE)
                    {
                        if (i >= il.Length) return false;
                        op = (short)(0xFE00 | il[i++]);
                    }
                    else
                    {
                        op = (short)b;
                    }
                    int sz;
                    if (!sizes.TryGetValue(op, out sz)) return false;
                    if (sz < 0)
                    {
                        if (i + 4 > il.Length) return false;
                        uint n = BitConverter.ToUInt32(il, i);
                        long need = 4L + 4L * n;
                        if (i + need > il.Length) return false;
                        i += (int)need;
                        continue;
                    }
                    if (op == 0x28 || op == 0x6F || op == 0x73)
                    {
                        if (i + 4 > il.Length) return false;
                        int tok = BitConverter.ToInt32(il, i);
                        try
                        {
                            MethodBase mb = target.Module.ResolveMethod(tok);
                            if (mb != null && mb.Name == "Translate" && mb.IsStatic &&
                                mb.DeclaringType != null && mb.DeclaringType.FullName == "Verse.Translator") found = true;
                        }
                        catch (Exception e) {
                            Probe.ReportException(Slot, "G9121", e);
                        }
                    }
                    i += sz;
                    if (i > il.Length) return false;
                }
                return found && i == il.Length;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9121", e);
                return false;
            }
        }

        private static object StaticFieldValue(FieldInfo f)
        {
            try { return f == null ? null : f.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9121", e); return null; }
        }

        private static bool LoadedOf(object lang)
        {
            if (lang == null) return false;
            try { return dataIsLoadedField != null && dataIsLoadedField.GetValue(lang) is bool b && b; }
            catch (Exception e) { Probe.ReportException(Slot, "G9121", e); return false; }
        }

        private static bool DevModeNow()
        {
            try { return devModeProp != null && devModeProp.GetValue(null, null) is bool b && b; }
            catch (Exception e) { Probe.ReportException(Slot, "G9121", e); return false; }
        }

        private static float UiScaleNow()
        {
            try
            {
                object v = uiScaleProp == null ? null : uiScaleProp.GetValue(null, null);
                return v is float f ? f : 0f;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9121", e); return 0f; }
        }

        private static object FontNow()
        {
            try { return fontProp == null ? null : fontProp.GetValue(null, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9121", e); return null; }
        }

        
        private static void RefreshStampLocked()
        {
            object active = StaticFieldValue(activeLanguageField);
            object def = StaticFieldValue(defaultLanguageField);
            bool activeLoaded = LoadedOf(active);
            bool defLoaded = LoadedOf(def);
            bool dev = DevModeNow();
            float scale = UiScaleNow();
            object font = FontNow();
            bool changed = stampInit &&
                (!ReferenceEquals(stampActive, active) ||
                 !ReferenceEquals(stampDefault, def) ||
                 stampActiveLoaded != activeLoaded ||
                 stampDefaultLoaded != defLoaded ||
                 stampDevMode != dev ||
                 stampUiScale != scale ||
                 !object.Equals(stampFont, font));
            if (changed)
            {
                Cache.Clear();
                stampVersion++;
                invalidations++;
            }
            stampActive = active;
            stampDefault = def;
            stampActiveLoaded = activeLoaded;
            stampDefaultLoaded = defLoaded;
            stampDevMode = dev;
            stampUiScale = scale;
            stampFont = font;
            stampInit = true;
        }

        [HarmonyPatch(typeof(CaravanUIUtility), "GetDaysWorthOfFoodLabel",
            new Type[] { typeof(ValueTuple<float, float>), typeof(bool) })]
        [HarmonyPrefix]
        private static bool Prefix(ValueTuple<float, float> __0, bool __1, ref string __result, out int __state)
        {
            __state = -1;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                CacheKey key = new CacheKey(__0.Item1, __0.Item2, __1);
                lock (Cache)
                {
                    RefreshStampLocked();
                    __state = stampVersion;
                    string cached;
                    if (Cache.TryGetValue(key, out cached))
                    {
                        __result = cached;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9121", e);
                guardedFallbacks++;
                return true;
            }
        }

        [HarmonyPatch(typeof(CaravanUIUtility), "GetDaysWorthOfFoodLabel",
            new Type[] { typeof(ValueTuple<float, float>), typeof(bool) })]
        [HarmonyPostfix]
        private static void Postfix(ValueTuple<float, float> __0, bool __1, string __result, int __state)
        {
            if (__state < 0) return;
            if (State == null || !State.Active) return;
            try
            {
                CacheKey key = new CacheKey(__0.Item1, __0.Item2, __1);
                lock (Cache)
                {
                    RefreshStampLocked();
                    if (__state != stampVersion) return;
                    if (Cache.Count >= MaxEntries) Cache.Clear();
                    Cache[key] = __result;
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9121", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            int entries;
            lock (Cache) { entries = Cache.Count; }
            return "G9121 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks +
                " invalidations=" + invalidations + " entries=" + entries;
        }
    }
}
