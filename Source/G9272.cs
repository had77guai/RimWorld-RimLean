using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // ExactKey: Assembly-CSharp::RimWorld.Ability::get_Tooltip()
    
    
    
    
    
    //   再枚举 get_EffectComps, 逐项 ExtraTooltipPart(), 非空则 Concat 追加。
    // AbilityDef.GetTooltip(Pawn) 当前实现实读: 先查 def 私有缓存 cachedTooltip/cachedTooltipPawn
    // (pawn 引用变化才重建: LabelCap+level+description+StatSummary(pawn)), 之后若 pawn!=null 且
    // RoyaltyActive 且 IsPsycast 且 level>0, 还可能追加一段由 pawn 称号/派系/Faction 状态决定的
    // "PsycastIsIllegal" 后缀 —— 该分支输入(当前称号 seniority、目标派系、GetLabelCapFor(pawn)、
    
    // bail 回原生(不命中、不存储), 保证严格等价; 其余路径用下面的完整快照判等。
    // 本模块用 ConditionalWeakTable<Ability, CachedState> 按实例缓存已构建终串: 快照逐项比较
    // (def/pawn 引用, level, cooldownPerCharge, description, label, def 私有缓存串与缓存 pawn,
    // charges, maxCharges, def.comps 元素引用, EffectComps 元素引用与各自 ExtraTooltipPart() 结果,
    // activeLanguage, Prefs.DevMode, CurrentCulture)。严禁以 GetTooltip 结果串作指纹(结构性假绿):
    // 快照中的 cachedTooltip 只读私有字段当前值(不调用 GetTooltip), 且其后还有 pawn/charges/language
    
    [LeanModule("G9272", "技能悬停提示字符串缓存", 2, HostGen.V17)]
    public static class G9272
    {
        public static ModuleState State;
        // ★ 模块探针：Slot=774，四槽打点见 Prefix（受 Probe.S2SlotsReady 门控）。
        private const int Slot = 772;
        public const string ContractId = "G9272.Ability.TooltipMemo.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.Ability::get_Tooltip: 以 ConditionalWeakTable<Ability, CachedState> 按实例缓存已构建终串, 版本戳=(def/pawn 引用, level, cooldownPerCharge, description, label, def.cachedTooltip 与 cachedTooltipPawn, charges, maxCharges, def.comps 与 EffectComps 元素引用及各自 ExtraTooltipPart 结果, activeLanguage, Prefs.DevMode, CurrentCulture), 任一变化回落原生; level>0 的 psycast 非法后缀分支输入未枚举一律 bail 原生; string 不可变、调用方为瞬时 UI 读取、不入 ExposeData; 任意异常回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo defField;
        private static FieldInfo pawnField;
        private static FieldInfo chargesField;
        private static FieldInfo maxChargesField;
        private static FieldInfo cooldownField;
        private static FieldInfo cachedTooltipField;
        private static FieldInfo cachedTooltipPawnField;
        private static MethodInfo usesChargesGetter;
        private static MethodInfo effectCompsGetter;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;
        private static long bails;

        private sealed class Snapshot
        {
            public AbilityDef Def;
            public Pawn Pawn;
            public int Level;
            public bool CooldownPerCharge;
            public string Description;
            public string Label;
            public string CachedTooltip;
            public Pawn CachedTooltipPawn;
            public int Charges;
            public int MaxCharges;
            public LoadedLanguage Language;
            public bool DevMode;
            public CultureInfo Culture;
            public object[] DefCompRefs;
            public CompAbilityEffect[] EffectRefs;
            public string[] EffectParts;

            public bool Matches(Snapshot o, bool ignoreCached)
            {
                if (o == null) return false;
                if (!object.ReferenceEquals(Def, o.Def)) return false;
                if (!object.ReferenceEquals(Pawn, o.Pawn)) return false;
                if (Level != o.Level || CooldownPerCharge != o.CooldownPerCharge) return false;
                if (!string.Equals(Description, o.Description, StringComparison.Ordinal)) return false;
                if (!string.Equals(Label, o.Label, StringComparison.Ordinal)) return false;
                if (!ignoreCached)
                {
                    if (!string.Equals(CachedTooltip, o.CachedTooltip, StringComparison.Ordinal)) return false;
                    if (!object.ReferenceEquals(CachedTooltipPawn, o.CachedTooltipPawn)) return false;
                }
                if (Charges != o.Charges || MaxCharges != o.MaxCharges) return false;
                if (!object.ReferenceEquals(Language, o.Language)) return false;
                if (DevMode != o.DevMode) return false;
                if (!object.ReferenceEquals(Culture, o.Culture)) return false;
                if (!RefsEqual(DefCompRefs, o.DefCompRefs)) return false;
                if (!EffectRefsEqual(o)) return false;
                return true;
            }

            private static bool RefsEqual(object[] a, object[] b)
            {
                if (a == null || b == null) return a == b;
                if (a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++)
                    if (!object.ReferenceEquals(a[i], b[i])) return false;
                return true;
            }

            private bool EffectRefsEqual(Snapshot o)
            {
                if (EffectRefs == null || o.EffectRefs == null) return EffectRefs == o.EffectRefs;
                if (EffectRefs.Length != o.EffectRefs.Length) return false;
                for (int i = 0; i < EffectRefs.Length; i++)
                {
                    if (!object.ReferenceEquals(EffectRefs[i], o.EffectRefs[i])) return false;
                    if (!string.Equals(EffectParts[i], o.EffectParts[i], StringComparison.Ordinal)) return false;
                }
                return true;
            }
        }

        private sealed class CachedState
        {
            public string Text;
            public Snapshot Snap;
        }

        private static readonly ConditionalWeakTable<Ability, CachedState> Cache =
            new ConditionalWeakTable<Ability, CachedState>();

        private static readonly ConditionalWeakTable<Ability, CachedState>.CreateValueCallback CreateEntry =
            delegate { return new CachedState(); };

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Ability), "get_Tooltip", Type.EmptyTypes);
            defField = AccessTools.Field(typeof(Ability), "def");
            pawnField = AccessTools.Field(typeof(Ability), "pawn");
            chargesField = AccessTools.Field(typeof(Ability), "charges");
            maxChargesField = AccessTools.Field(typeof(Ability), "maxCharges");
            cooldownField = AccessTools.Field(typeof(AbilityDef), "cooldownPerCharge");
            cachedTooltipField = AccessTools.Field(typeof(AbilityDef), "cachedTooltip");
            cachedTooltipPawnField = AccessTools.Field(typeof(AbilityDef), "cachedTooltipPawn");
            usesChargesGetter = AccessTools.PropertyGetter(typeof(Ability), "UsesCharges");
            effectCompsGetter = AccessTools.PropertyGetter(typeof(Ability), "EffectComps");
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
                return "G9272 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9272 目标方法缺失";
            if (targetMethod.IsStatic || targetMethod.DeclaringType != typeof(Ability)
                || targetMethod.ReturnType != typeof(string) || targetMethod.GetParameters().Length != 0)
                return "G9272 get_Tooltip 签名漂移";
            if (defField == null || defField.IsStatic || defField.FieldType != typeof(AbilityDef))
                return "G9272 def 字段异常";
            if (pawnField == null || pawnField.IsStatic || pawnField.FieldType != typeof(Pawn))
                return "G9272 pawn 字段异常";
            if (chargesField == null || chargesField.IsStatic || chargesField.FieldType != typeof(int))
                return "G9272 charges 字段异常";
            if (maxChargesField == null || maxChargesField.IsStatic || maxChargesField.FieldType != typeof(int))
                return "G9272 maxCharges 字段异常";
            if (cooldownField == null || cooldownField.IsStatic || cooldownField.FieldType != typeof(bool)
                || cooldownField.DeclaringType != typeof(AbilityDef))
                return "G9272 cooldownPerCharge 字段异常";
            if (cachedTooltipField == null || cachedTooltipField.IsStatic || cachedTooltipField.FieldType != typeof(string)
                || cachedTooltipField.DeclaringType != typeof(AbilityDef))
                return "G9272 cachedTooltip 字段异常";
            if (cachedTooltipPawnField == null || cachedTooltipPawnField.IsStatic || cachedTooltipPawnField.FieldType != typeof(Pawn)
                || cachedTooltipPawnField.DeclaringType != typeof(AbilityDef))
                return "G9272 cachedTooltipPawn 字段异常";
            if (usesChargesGetter == null || usesChargesGetter.IsStatic
                || usesChargesGetter.ReturnType != typeof(bool) || usesChargesGetter.GetParameters().Length != 0)
                return "G9272 UsesCharges 取值器异常";
            if (effectCompsGetter == null || effectCompsGetter.IsStatic
                || effectCompsGetter.ReturnType != typeof(List<CompAbilityEffect>) || effectCompsGetter.GetParameters().Length != 0)
                return "G9272 EffectComps 取值器异常";

            MethodInfo mPre = typeof(G9272).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null || mPre.ReturnType != typeof(bool))
                return "G9272 Prefix 方法签名异常";
            ParameterInfo[] preParams = mPre.GetParameters();
            if (preParams.Length != 3
                || preParams[0].ParameterType != typeof(Ability) || preParams[0].Name != "__instance"
                || preParams[1].ParameterType != typeof(string).MakeByRefType() || preParams[1].Name != "__result"
                || preParams[2].ParameterType != typeof(object).MakeByRefType() || preParams[2].Name != "__state")
                return "G9272 Prefix 参数绑定异常";

            MethodInfo mPost = typeof(G9272).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPost == null || mPost.ReturnType != typeof(void))
                return "G9272 Postfix 方法签名异常";
            ParameterInfo[] postParams = mPost.GetParameters();
            if (postParams.Length != 4
                || postParams[0].ParameterType != typeof(Ability) || postParams[0].Name != "__instance"
                || postParams[1].ParameterType != typeof(string) || postParams[1].Name != "__result"
                || postParams[2].ParameterType != typeof(object) || postParams[2].Name != "__state" || postParams[3].ParameterType != typeof(bool) || postParams[3].Name != "__runOriginal")
                return "G9272 Postfix 参数绑定异常";

            if (!CheckIlAnchors())
                return "G9272 IL 锚点漂移";
            return null;
        }

        // 自校准 IL 锚点: 现场扫描目标方法体字节, 按解析出的被调者/字段名字核验结构关系,
        
        
        
        
        
        
        //   ExtraTooltipPart 与 NullOrEmpty 各恰 1 次。
        private static bool CheckIlAnchors()
        {
            try
            {
                if (targetMethod == null || chargesField == null || maxChargesField == null
                    || defField == null || pawnField == null || cooldownField == null || usesChargesGetter == null)
                    return false;
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;

                int getTooltipCalls = 0, usesCalls = 0, translateCalls = 0, handlerCtors = 0;
                int extraCalls = 0, nullOrEmptyCalls = 0, effectGetterCalls = 0, genericCalls = 0;
                int defLoads = 0, pawnLoads = 0, chargesLoads = 0, maxLoads = 0, cooldownLoads = 0;
                int posPawn = -1, posGetTooltip = -1, posUses = -1, posCooldown = -1, posTranslate = -1;
                int posEffect = -1, posExtra = -1, posNullOrEmpty = -1;

            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = targetMethod.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (targetMethod.IsGenericMethod) _methodArgs = targetMethod.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(targetMethod, null, out _body) || _body == null || _body.Instructions == null) return false;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                ushort op = _ins.OpCode;
                if (op != 0x28 && op != 0x6F && op != 0x7B) continue;
                int token = _ins.Token;
                int i = _ins.Offset;
                if (op == 0x28 || op == 0x6F)
                {
                    if (((token >> 24) & 0xFF) == 0x2B)
                    {
                        genericCalls++;
                        continue;
                    }
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                    MethodBase mb = _member as MethodBase;
                    if (mb == null) continue;
                    string n = mb.Name;
                    if (n == "GetTooltip") { getTooltipCalls++; if (posGetTooltip < 0) posGetTooltip = i; }
                    else if (n == usesChargesGetter.Name) { usesCalls++; if (posUses < 0) posUses = i; }
                    else if (n == "Translate") { translateCalls++; if (posTranslate < 0) posTranslate = i; }
                    else if (n == "ExtraTooltipPart") { extraCalls++; if (posExtra < 0) posExtra = i; }
                    else if (n == "NullOrEmpty") { nullOrEmptyCalls++; if (posNullOrEmpty < 0) posNullOrEmpty = i; }
                    else if (n == "get_EffectComps") { effectGetterCalls++; if (posEffect < 0) posEffect = i; }
                    else if (n == ".ctor")
                    {
                        Type dt = mb.DeclaringType;
                        if (dt != null && dt.Name == "DefaultInterpolatedStringHandler") handlerCtors++;
                    }
                }
                else if (op == 0x7B)
                {
                    MemberInfo _memberF; string _errF;
                    if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _memberF, out _errF)) continue;
                    FieldInfo fi = _memberF as FieldInfo;
                    if (fi == null) continue;
                    if (fi.Name == defField.Name && fi.DeclaringType == typeof(Ability)) defLoads++;
                    else if (fi.Name == pawnField.Name && fi.DeclaringType == typeof(Ability)) { pawnLoads++; if (posPawn < 0) posPawn = i; }
                    else if (fi.Name == chargesField.Name && fi.DeclaringType == typeof(Ability)) chargesLoads++;
                    else if (fi.Name == maxChargesField.Name && fi.DeclaringType == typeof(Ability)) maxLoads++;
                    else if (fi.Name == cooldownField.Name && fi.DeclaringType == typeof(AbilityDef)) { cooldownLoads++; if (posCooldown < 0) posCooldown = i; }
                }
            }
                if (getTooltipCalls != 1 || usesCalls != 1 || extraCalls != 1 || nullOrEmptyCalls != 1) return false;
                if (defLoads < 1 || pawnLoads != 1 || cooldownLoads != 1) return false;
                if (chargesLoads < 1 || chargesLoads != maxLoads) return false;
                if (translateCalls < 1 || translateCalls != handlerCtors) return false;
                if (genericCalls != chargesLoads + maxLoads) return false;
                if (effectGetterCalls < 1) return false;
                if (!(posPawn < posGetTooltip && posGetTooltip < posUses)) return false;
                if (!(posUses < posCooldown && posCooldown < posTranslate)) return false;
                if (!(posEffect < posExtra && posExtra < posNullOrEmpty)) return false;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9272", e);
                return false;
            }
        }

        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                if (harmony == null || targetMethod == null) return;
                MethodInfo pre = typeof(G9272).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo post = typeof(G9272).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (pre == null || post == null)
                {
                    guardedFallbacks++;
                    return;
                }
                harmony.Patch(targetMethod,
                    prefix: new HarmonyMethod(pre),
                    postfix: new HarmonyMethod(post));
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9272", e);
                guardedFallbacks++;
            }
        }

        private static Snapshot Capture(Ability inst)
        {
            AbilityDef def = defField.GetValue(inst) as AbilityDef;
            if (def == null) return null;
            Pawn pawn = pawnField.GetValue(inst) as Pawn;
            // psycast 非法后缀分支: 输入含 pawn 称号/派系/GetLabelCapFor(pawn)/pawn.Named,
            // 不逐项复制其逻辑, level>0 且为 psycast 且有 pawn 时一律 bail 原生。
            if (pawn != null && def.level > 0 && def.IsPsycast) return null;

            Snapshot s = new Snapshot();
            s.Def = def;
            s.Pawn = pawn;
            s.Level = def.level;
            s.CooldownPerCharge = def.cooldownPerCharge;
            s.Description = def.description;
            s.Label = def.label;
            s.CachedTooltip = cachedTooltipField.GetValue(def) as string;
            s.CachedTooltipPawn = cachedTooltipPawnField.GetValue(def) as Pawn;
            s.Charges = (int)chargesField.GetValue(inst);
            s.MaxCharges = (int)maxChargesField.GetValue(inst);
            s.Language = LanguageDatabase.activeLanguage;
            s.DevMode = Prefs.DevMode;
            s.Culture = CultureInfo.CurrentCulture;

            List<AbilityCompProperties> comps = def.comps;
            if (comps == null)
            {
                s.DefCompRefs = null;
            }
            else
            {
                s.DefCompRefs = new object[comps.Count];
                for (int i = 0; i < comps.Count; i++) s.DefCompRefs[i] = comps[i];
            }

            IList list = effectCompsGetter.Invoke(inst, null) as IList;
            if (list == null)
            {
                s.EffectRefs = null;
                s.EffectParts = null;
            }
            else
            {
                s.EffectRefs = new CompAbilityEffect[list.Count];
                s.EffectParts = new string[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    CompAbilityEffect comp = list[i] as CompAbilityEffect;
                    if (comp == null) return null;
                    s.EffectRefs[i] = comp;
                    s.EffectParts[i] = comp.ExtraTooltipPart();
                }
            }
            return s;
        }

        private static bool Prefix(Ability __instance, ref string __result, ref object __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (__instance == null || defField == null || pawnField == null
                    || chargesField == null || maxChargesField == null
                    || cachedTooltipField == null || cachedTooltipPawnField == null || effectCompsGetter == null)
                    return true;
                AbilityDef def = defField.GetValue(__instance) as AbilityDef;
                if (def == null) return true;
                Pawn pawn = pawnField.GetValue(__instance) as Pawn;
                if (pawn != null && def.level > 0 && def.IsPsycast)
                {
                    bails++;
                    return true;
                }
                Snapshot snap = Capture(__instance);
                if (snap == null) return true;
                CachedState entry;
                if (Cache.TryGetValue(__instance, out entry) && entry.Text != null && entry.Snap != null
                    && entry.Snap.Matches(snap, false))
                {
                    __result = entry.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __state = snap;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9272", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(Ability __instance, string __result, object __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state == null || __result == null || __instance == null) return;
            try
            {
                Resolve();
                Snapshot pre = __state as Snapshot;
                if (pre == null) return;
                Snapshot post = Capture(__instance);
                if (post == null) return;
                
                // 不一致则不存储, 下次自然 miss。存储终态快照, 使原生建缓存后仍可命中。
                if (!pre.Matches(post, true)) return;
                CachedState entry = Cache.GetValue(__instance, CreateEntry);
                entry.Text = __result;
                entry.Snap = post;
                misses++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9272", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9272 hits=" + hits + " misses=" + misses + " bails=" + bails + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
