using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9152", "难度自定义面板译文与频率标签有界缓存", 2, HostGen.V17)]
    public static class G9152
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（591）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 590;

        public const string ContractId = "G9152.StorytellerUI.DrawCustomLeft.translate-memo.v1";
        public const string ContractDescription =
            "部分覆盖。靶：Assembly-CSharp::RimWorld.StorytellerUI::DrawCustomLeft(Verse.Listing_Standard,RimWorld.Difficulty)@0x0600C04A（静态、void）。手法：Transpiler 只把方法体内 Translator::Translate(string) 与 Dialog_AnomalySettings::GetFrequencyLabel(float) 两类 callee 的单条 call 指令原地改成本模块的有界缓存助手（同签名替换，栈行为不变）；其余指令（含全部 DrawCustom* 控件调用、difficulty 字段 ref 写入、sectionHeight out 写入）逐条原样保留。未覆盖（放行原生、不硬凑）：IL-IL 的 ToStringPercent/NamedArgument/三参 Translate 格式化串簇、ModsConfig 的 DLC Active 标志读取（O(1) 静态读，缓存为反优化）。等价性：缓存键含 activeLanguage 对象身份与 DevMode，任一变化即整表清空；miss 路径逐字调用原生 callee；缓存只存不可变 TaggedString/string，不持有 difficulty 或 ModsConfig 引用；语言字典若在同身份下被原地改写存在返旧值残余风险，已如实登记。任何异常或调用点数自检不符，一律交还原指令列表。净收益未基准测量，不宣称已证实收益。";

        private const int CacheCap = 64;

        private static MethodInfo targetMethod;
        private static MethodInfo translateString;
        private static MethodInfo getFrequencyLabel;
        private static MethodInfo cachedTranslateMethod;
        private static MethodInfo cachedFrequencyMethod;
        private static bool resolved;

        private static readonly Dictionary<TranslationKey, TaggedString> translationCache = new Dictionary<TranslationKey, TaggedString>(CacheCap);
        private static readonly Dictionary<int, string> frequencyCache = new Dictionary<int, string>(CacheCap);
        private static object stampLanguage;
        private static bool stampDevMode;
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private struct TranslationKey : IEquatable<TranslationKey>
        {
            public readonly string Key;
            public readonly object Language;
            public readonly bool DevMode;

            public TranslationKey(string key, object language, bool devMode)
            {
                Key = key;
                Language = language;
                DevMode = devMode;
            }

            public bool Equals(TranslationKey other)
            {
                return DevMode == other.DevMode
                    && ReferenceEquals(Language, other.Language)
                    && string.Equals(Key, other.Key, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is TranslationKey && Equals((TranslationKey)obj);
            }

            public override int GetHashCode()
            {
                int h = Key == null ? 0 : StringComparer.Ordinal.GetHashCode(Key);
                h = (h * 397) ^ (Language == null ? 0 : RuntimeHelpers.GetHashCode(Language));
                return (h * 397) ^ (DevMode ? 1 : 0);
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            // 锚点窄化理由：方法名 DrawCustomLeft 当前唯一只是碰巧，同名重载一出现即失效，故必须带精确参数类型 (Listing_Standard, Difficulty) 解析；SameMethod 再以 Module+MetadataToken 精确比对被调者，杜绝同名异签误改。
            targetMethod = AccessTools.Method(typeof(StorytellerUI), "DrawCustomLeft", new[] { typeof(Listing_Standard), typeof(Difficulty) });
            translateString = AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) });
            getFrequencyLabel = AccessTools.Method(typeof(Dialog_AnomalySettings), "GetFrequencyLabel", new[] { typeof(float) });
            cachedTranslateMethod = AccessTools.Method(typeof(G9152), nameof(CachedTranslate), new[] { typeof(string) });
            cachedFrequencyMethod = AccessTools.Method(typeof(G9152), nameof(CachedFrequencyLabel), new[] { typeof(float) });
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
                return "G9152 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9152 目标方法缺失";
            if (!targetMethod.IsStatic)
                return "G9152 目标方法不是静态（本包靶必须静态）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9152 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(void))
                return "G9152 目标返回类型不是 void";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Listing_Standard) || ps[1].ParameterType != typeof(Difficulty))
                return "G9152 目标形参签名异常";
            if (translateString == null || !translateString.IsStatic || translateString.ReturnType != typeof(TaggedString))
                return "G9152 Translate(string) 解析失败";
            if (getFrequencyLabel == null || !getFrequencyLabel.IsStatic || getFrequencyLabel.ReturnType != typeof(string))
                return "G9152 GetFrequencyLabel(float) 解析失败";
            if (cachedTranslateMethod == null || !cachedTranslateMethod.IsStatic)
                return "G9152 CachedTranslate 助手缺失";
            if (cachedFrequencyMethod == null || !cachedFrequencyMethod.IsStatic)
                return "G9152 CachedFrequencyLabel 助手缺失";
            MethodInfo tr = typeof(G9152).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9152 Transpiler 签名异常";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(typeof(G9152), nameof(Transpiler)));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            try
            {
                original = new List<CodeInstruction>(instructions);

                
                int expectedTranslate = 0;
                int expectedFrequency = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    if (ci.opcode != OpCodes.Call) continue;
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (callee == null) continue;
                    if (SameMethod(callee, translateString)) expectedTranslate++;
                    else if (SameMethod(callee, getFrequencyLabel)) expectedFrequency++;
                }

                if (expectedTranslate == 0 && expectedFrequency == 0) return original;

                List<CodeInstruction> output = new List<CodeInstruction>(original.Count);
                int rewrittenTranslate = 0;
                int rewrittenFrequency = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    if (ci.opcode == OpCodes.Call)
                    {
                        MethodInfo callee = ci.operand as MethodInfo;
                        if (callee != null && SameMethod(callee, translateString))
                        {
                            output.Add(Clone(ci, cachedTranslateMethod));
                            rewrittenTranslate++;
                            continue;
                        }
                        if (callee != null && SameMethod(callee, getFrequencyLabel))
                        {
                            output.Add(Clone(ci, cachedFrequencyMethod));
                            rewrittenFrequency++;
                            continue;
                        }
                    }
                    output.Add(ci);
                }

                if (rewrittenTranslate != expectedTranslate || rewrittenFrequency != expectedFrequency)
                {
                    guardedFallbacks++;
                    return original;
                }
                return output;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9152", e);
                guardedFallbacks++;
                return original ?? instructions;
            }
        }

        private static CodeInstruction Clone(CodeInstruction src, MethodInfo replacement)
        {
            CodeInstruction dst = new CodeInstruction(OpCodes.Call, replacement);
            dst.labels.AddRange(src.labels);
            dst.blocks.AddRange(src.blocks);
            return dst;
        }

        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            return a.Module == b.Module && a.MetadataToken == b.MetadataToken;
        }

        private static void RefreshStamp(object language, bool devMode)
        {
            if (ReferenceEquals(language, stampLanguage) && devMode == stampDevMode) return;
            translationCache.Clear();
            frequencyCache.Clear();
            stampLanguage = language;
            stampDevMode = devMode;
        }

        private static TaggedString CachedTranslate(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            object language = LanguageDatabase.activeLanguage;
            bool devMode = Prefs.DevMode;
            if (language == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
            RefreshStamp(language, devMode);
            TranslationKey k = new TranslationKey(key, language, devMode);
            TaggedString cached;
            if (translationCache.TryGetValue(k, out cached))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cached;
            }
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            TaggedString fresh = Translator.Translate(key);
            if (translationCache.Count >= CacheCap) translationCache.Clear();
            translationCache[k] = fresh;
            return fresh;
        }

        private static string CachedFrequencyLabel(float value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            object language = LanguageDatabase.activeLanguage;
            bool devMode = Prefs.DevMode;
            if (language == null) { if (meter) ModuleProbe.Miss(Slot); return Dialog_AnomalySettings.GetFrequencyLabel(value); }
            RefreshStamp(language, devMode);
            int bits = BitConverter.SingleToInt32Bits(value);
            string cached;
            if (frequencyCache.TryGetValue(bits, out cached))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cached;
            }
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            string fresh = Dialog_AnomalySettings.GetFrequencyLabel(value);
            if (frequencyCache.Count >= CacheCap) frequencyCache.Clear();
            frequencyCache[bits] = fresh;
            return fresh;
        }

        public static string Report()
        {
            return "G9152 hits=" + hits + " misses=" + misses + " translate=" + translationCache.Count
                + " frequency=" + frequencyCache.Count + " fallbacks=" + guardedFallbacks;
        }
    }
}
