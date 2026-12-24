using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    [LeanModule("G9902", "D13.5 格式化工具族结果记忆化(含切语言失效)", 2, HostGen.V17)]
    public static class G9902
    {
        public static ModuleState State;
        private const int Slot = 521;
        public const string ContractId = "G9902.D13.5.formatter-memo.v1";
        public const string ContractDescription =
            "消除目标成本:5个静态格式化工具每帧重复数值转换+翻译查找+串接无缓存。\n" +
            "1.7当前版本IL实读(宿主2cb3c7a43d312f98/15648256B):ToStringTicksToPeriod(int,bool*5)含Translator::Translate/FormattedStringExtensions::Translate;" +
            "ToStringMoney(f,format)含Translate;ToStringPercent(f)含ToStringDecimalIfSmall+Concat;" +
            "ToStringPercent(f,format)含Single::ToString+Concat;ToStringDecimalIfSmall(f)含Math::Round/Double::ToString。\n" +
            "机理:五者均为(全部入参,当前语言,当前区域性)的纯函数(体内无字段写入/无随机/无宿主副作用)。\n" +
            "以(方法token|所有入参|区域变量名)为键记忆化,命中即__result=缓存并return false跳过整段本体。\n" +
            "切语言失效:每次入口比对LanguageDatabase.activeLanguage引用,一变即整表清空(G505同款);取不到字段则放行不缓存。\n" +
            "有界字典2048到顶整表清空。null结果不缓存。任何异常=>Gate.Block+原样放行。\n" +
            "R2逐条覆盖5/5:Targets()恰返回5方法,目标成本本体全部在命中路径被跳过。";
        private const int MaxEntries = 2048;
        private static readonly Dictionary<string, string> memo = new Dictionary<string, string>();
        private static object lastLang = null;
        private static int hits, misses, faults, clears, langClears;
        private static FieldInfo _lang;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            var l = new List<MethodBase>();
            MethodBase m;
            m = AccessTools.Method(typeof(GenDate), "ToStringTicksToPeriod", new Type[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }); if (m != null) l.Add(m);
            m = AccessTools.Method(typeof(GenText), "ToStringMoney", new Type[] { typeof(float), typeof(string) }); if (m != null) l.Add(m);
            m = AccessTools.Method(typeof(GenText), "ToStringPercent", new Type[] { typeof(float) }); if (m != null) l.Add(m);
            m = AccessTools.Method(typeof(GenText), "ToStringPercent", new Type[] { typeof(float), typeof(string) }); if (m != null) l.Add(m);
            m = AccessTools.Method(typeof(GenText), "ToStringDecimalIfSmall", new Type[] { typeof(float) }); if (m != null) l.Add(m);
            return l.ToArray();
        }

        private static object Lang()
        {
            try
            {
                if (_lang == null) _lang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                return _lang == null ? null : _lang.GetValue(null);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9902", e); return null; }
        }

        private static string Key(MethodBase mb, object[] args)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(mb.MetadataToken.ToString("x8")).Append('|').Append(CultureInfo.CurrentCulture.Name).Append('|');
            if (args != null)
                for (int i = 0; i < args.Length; i++)
                {
                    object a = args[i];
                    sb.Append(a == null ? "<null>" : (a is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : a.ToString()));
                    sb.Append((char)2);
                }
            return sb.ToString();
        }

        private static void SyncLang()
        {
            object cur = Lang();
            if (!ReferenceEquals(cur, lastLang)) { memo.Clear(); clears++; langClears++; lastLang = cur; }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool Prefix(MethodBase __originalMethod, object[] __args, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                SyncLang();
                if (Lang() == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                string k = Key(__originalMethod, __args);
                string v;
                if (memo.TryGetValue(k, out v)) { __result = v; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9902.prefix/" + Gate.Desc(e)); return true; }
        }

        private static void Postfix(MethodBase __originalMethod, object[] __args, string __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__result == null) return;
                string k = Key(__originalMethod, __args);
                if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                memo[k] = __result;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9902.postfix/" + Gate.Desc(e)); }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9902要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9902宿主代际=" + Gate.HostGenerationName + "不在登记内";
            if (AccessTools.Field(typeof(LanguageDatabase), "activeLanguage") == null)
                return "G9902锚点失败:LanguageDatabase.activeLanguage缺失(切语言失效前提)";
            MethodBase[] ts = Targets();
            if (ts.Length != 5) return "G9902锚点失败:Targets数=" + ts.Length + "要求恰好5";
            for (int i = 0; i < ts.Length; i++)
            {
                if (ts[i] == null) return "G9902锚点失败:第" + i + "个目标方法解析为null";
                if (!ts[i].IsStatic) return "G9902锚点失败:" + ts[i].Name + "非静态方法";
                if (((MethodInfo)ts[i]).ReturnType != typeof(string)) return "G9902锚点失败:" + ts[i].Name + "返回类型非String";
            }
            return null;
        }

        public static void Clear() { hits = misses = faults = clears = langClears = 0; if (memo != null) memo.Clear(); lastLang = null; }
        public static string Report()
        {
            return "G9902 hits=" + hits + " misses=" + misses + " faults=" + faults + " clears=" + clears + " langClears=" + langClears + " entries=" + (memo == null ? -1 : memo.Count) + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Diagnostics()
        {
            return "G9902 命中=" + hits + "｜未命中=" + misses + "｜整表清空=" + clears + "｜其中切语言清空=" + langClears +
                   "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜上界=" + MaxEntries;
        }
    }
}
