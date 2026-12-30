using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    
    // 方法体(2456B/744 指令)以 StringBuilder 多段 AppendLine 拼装 trait 标签、描述、技能增益、
    
    // 与 CapitalizeFirst 并做多次列表枚举。本模块以 ConditionalWeakTable 按 Trait 实例缓存已构建终串:
    // 入口前算版本戳快照, 命中置 __result 并 return false 跳过原体; 未命中放行原体,
    // 由 Postfix 以入口快照存入缓存(快照在原体改 suppressedReasons 等内部状态前取得)。
    
    
    // 任意异常回落原生执行。CapitalizeFirst 的记忆化由既有的同类模块承担, 本模块重建时至多调用一次, 不重复计收益。
    [LeanModule("G9283", "特质提示串版本戳记忆", 2, HostGen.V17)]
    public static class G9283
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（557）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=版本戳全等命中交串 / Miss=放行原版含键不可算；异常 catch 路不计）。
        private const int Slot = 554;
        public const string ContractId = "G9283.Trait.TipStringMemo.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.Trait::TipString(Verse.Pawn)@0x06008B61: 以 ConditionalWeakTable<Trait, CachedTip> 按 trait 实例缓存已构建提示串并提前返回; 版本戳=(pawn 引用与姓名字段, CurrentData 引用, def 引用与 degree, trait 三个来源字段引用, description/label 三串引用, skillGains/适应性/属性偏移与倍率/需求开关/冥想聚焦的内容身份哈希, 永久性心情枚举结果身份哈希, 疼痛因子与偏移位模式, 当前语言引用, DevMode, Royalty/Ideology/Biotech 三门控位), 任一变化即回落原生构建; 命中时不执行原体的 suppressedReasons 重建(同指纹下内容与缓存构建时一致), 其余原版副作用面无写入; string 不可变且调用方均为瞬时 UI 读取, 不入存档; 任意异常回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo traitDefField;
        private static FieldInfo traitDegreeField;
        private static FieldInfo sourceGeneField;
        private static FieldInfo suppressedByTraitField;
        private static FieldInfo suppressedByGeneField;
        private static MethodInfo miGetPermaThoughts;
        private static MethodInfo pawnNameGetter;
        private static FieldInfo pawnGenderField;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private sealed class TipKey
        {
            public Pawn PawnRef;
            public object PawnNameRef;
            public object PawnGender;
            public TraitDegreeData DataRef;
            public TraitDef DefRef;
            public int Degree;
            public object SourceGeneRef;
            public object SuppressedByTraitRef;
            public object SuppressedByGeneRef;
            public string DescriptionRef;
            public string LabelRef;
            public string LabelMaleRef;
            public string LabelFemaleRef;
            public int SkillHash;
            public int AptitudeHash;
            public int StatOffsetHash;
            public int StatFactorHash;
            public int NeedsHash;
            public int PermaHash;
            public long PainFactorBits;
            public long PainOffsetBits;
            public LoadedLanguage Language;
            public bool DevMode;
            public bool RoyaltyActive;
            public bool IdeologyActive;
            public bool BiotechActive;
        }

        private sealed class CachedTip
        {
            public string Text;
            public Pawn PawnRef;
            public object PawnNameRef;
            public object PawnGender;
            public TraitDegreeData DataRef;
            public TraitDef DefRef;
            public int Degree;
            public object SourceGeneRef;
            public object SuppressedByTraitRef;
            public object SuppressedByGeneRef;
            public string DescriptionRef;
            public string LabelRef;
            public string LabelMaleRef;
            public string LabelFemaleRef;
            public int SkillHash;
            public int AptitudeHash;
            public int StatOffsetHash;
            public int StatFactorHash;
            public int NeedsHash;
            public int PermaHash;
            public long PainFactorBits;
            public long PainOffsetBits;
            public LoadedLanguage Language;
            public bool DevMode;
            public bool RoyaltyActive;
            public bool IdeologyActive;
            public bool BiotechActive;

            public bool Matches(TipKey k)
            {
                return Text != null
                    && PawnRef == k.PawnRef
                    && object.ReferenceEquals(PawnNameRef, k.PawnNameRef)
                    && object.Equals(PawnGender, k.PawnGender)
                    && DataRef == k.DataRef
                    && DefRef == k.DefRef
                    && Degree == k.Degree
                    && object.ReferenceEquals(SourceGeneRef, k.SourceGeneRef)
                    && object.ReferenceEquals(SuppressedByTraitRef, k.SuppressedByTraitRef)
                    && object.ReferenceEquals(SuppressedByGeneRef, k.SuppressedByGeneRef)
                    && object.ReferenceEquals(DescriptionRef, k.DescriptionRef)
                    && object.ReferenceEquals(LabelRef, k.LabelRef)
                    && object.ReferenceEquals(LabelMaleRef, k.LabelMaleRef)
                    && object.ReferenceEquals(LabelFemaleRef, k.LabelFemaleRef)
                    && SkillHash == k.SkillHash
                    && AptitudeHash == k.AptitudeHash
                    && StatOffsetHash == k.StatOffsetHash
                    && StatFactorHash == k.StatFactorHash
                    && NeedsHash == k.NeedsHash
                    && PermaHash == k.PermaHash
                    && PainFactorBits == k.PainFactorBits
                    && PainOffsetBits == k.PainOffsetBits
                    && Language == k.Language
                    && DevMode == k.DevMode
                    && RoyaltyActive == k.RoyaltyActive
                    && IdeologyActive == k.IdeologyActive
                    && BiotechActive == k.BiotechActive;
            }

            public void Store(TipKey k, string text)
            {
                Text = text;
                PawnRef = k.PawnRef;
                PawnNameRef = k.PawnNameRef;
                PawnGender = k.PawnGender;
                DataRef = k.DataRef;
                DefRef = k.DefRef;
                Degree = k.Degree;
                SourceGeneRef = k.SourceGeneRef;
                SuppressedByTraitRef = k.SuppressedByTraitRef;
                SuppressedByGeneRef = k.SuppressedByGeneRef;
                DescriptionRef = k.DescriptionRef;
                LabelRef = k.LabelRef;
                LabelMaleRef = k.LabelMaleRef;
                LabelFemaleRef = k.LabelFemaleRef;
                SkillHash = k.SkillHash;
                AptitudeHash = k.AptitudeHash;
                StatOffsetHash = k.StatOffsetHash;
                StatFactorHash = k.StatFactorHash;
                NeedsHash = k.NeedsHash;
                PermaHash = k.PermaHash;
                PainFactorBits = k.PainFactorBits;
                PainOffsetBits = k.PainOffsetBits;
                Language = k.Language;
                DevMode = k.DevMode;
                RoyaltyActive = k.RoyaltyActive;
                IdeologyActive = k.IdeologyActive;
                BiotechActive = k.BiotechActive;
            }
        }

        private static readonly ConditionalWeakTable<Trait, CachedTip> Cache =
            new ConditionalWeakTable<Trait, CachedTip>();

        private static readonly ConditionalWeakTable<Trait, CachedTip>.CreateValueCallback CreateEntry =
            delegate { return new CachedTip(); };

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Trait), "TipString", new[] { typeof(Pawn) });
            traitDefField = AccessTools.Field(typeof(Trait), "def");
            traitDegreeField = AccessTools.Field(typeof(Trait), "degree");
            sourceGeneField = AccessTools.Field(typeof(Trait), "sourceGene");
            suppressedByTraitField = AccessTools.Field(typeof(Trait), "suppressedByTrait");
            suppressedByGeneField = AccessTools.Field(typeof(Trait), "suppressedByGene");
            miGetPermaThoughts = AccessTools.Method(typeof(Trait), "GetPermaThoughts");
            pawnNameGetter = AccessTools.PropertyGetter(typeof(Pawn), "Name");
            pawnGenderField = AccessTools.Field(typeof(Pawn), "gender");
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
                return "G9283 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9283 目标方法缺失";
            if (targetMethod.IsStatic || targetMethod.ReturnType != typeof(string)
                || targetMethod.GetParameters().Length != 1
                || targetMethod.GetParameters()[0].ParameterType != typeof(Pawn)
                || targetMethod.DeclaringType != typeof(Trait))
                return "G9283 TipString 签名漂移";
            if (traitDefField == null || traitDefField.IsStatic
                || traitDefField.FieldType != typeof(TraitDef))
                return "G9283 trait.def 字段异常";
            if (traitDegreeField == null || traitDegreeField.IsStatic
                || traitDegreeField.FieldType != typeof(int))
                return "G9283 trait.degree 字段异常";
            if (sourceGeneField == null || sourceGeneField.IsStatic
                || suppressedByTraitField == null || suppressedByTraitField.IsStatic
                || suppressedByGeneField == null || suppressedByGeneField.IsStatic)
                return "G9283 trait 来源字段缺失或静态性异常";
            if (miGetPermaThoughts == null || miGetPermaThoughts.IsStatic)
                return "G9283 GetPermaThoughts 方法缺失或静态性异常";
            if (pawnNameGetter == null || pawnNameGetter.IsStatic)
                return "G9283 pawn.Name 读取器缺失";
            if (pawnGenderField == null || pawnGenderField.IsStatic)
                return "G9283 pawn.gender 字段缺失或静态性异常";
            FieldInfo langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (langField == null || !langField.IsStatic)
                return "G9283 activeLanguage 静态字段缺失";
            MethodInfo devGetter = AccessTools.PropertyGetter(typeof(Prefs), "DevMode");
            if (devGetter == null || !devGetter.IsStatic)
                return "G9283 Prefs.DevMode 读取器缺失";
            MethodInfo mPre = typeof(G9283).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null)
                return "G9283 Prefix 方法签名异常";
            MethodInfo mPost = typeof(G9283).GetMethod("Postfix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPost == null)
                return "G9283 Postfix 方法签名异常";
            if (!CheckIlAnchors())
                return "G9283 IL 锚点漂移";
            return null;
        }

        // 自校准 IL 锚点: 现场扫描目标方法体字节并解析调用目标名,
        // 核验宿主当前方法体里六个核心调用均存在(次序与计数由方法体本身决定, 不硬编码历史读数),
        // 并以 Gate 归一化指纹的 codeSize 与方法体原始字节长度互校。
        private static bool CheckIlAnchors()
        {
            try
            {
                if (targetMethod == null) return false;
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;
                int codeSize;
                string normSha16;
                string err;
                if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out err))
                    return false;
                if (codeSize != il.Length) return false;
                bool hasCurrentData = false, hasPerma = false, hasCap = false;
                bool hasAppend = false, hasResolve = false, hasAdjusted = false;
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
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MethodBase mb = _member as MethodBase;
                if (mb == null) continue;
                string n = mb.Name;
                Type dt = mb.DeclaringType;
                if (n == "get_CurrentData" && dt == typeof(Trait)) hasCurrentData = true;
                else if (n == "GetPermaThoughts" && dt == typeof(Trait)) hasPerma = true;
                else if (n == "CapitalizeFirst") hasCap = true;
                else if (n == "AppendLine") hasAppend = true;
                else if (n == "Resolve") hasResolve = true;
                else if (n == "AdjustedFor") hasAdjusted = true;
            }
                return hasCurrentData && hasPerma && hasCap && hasAppend && hasResolve && hasAdjusted;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9283", e);
                return false;
            }
        }

        private static int RefHash(object o)
        {
            return o == null ? 0 : RuntimeHelpers.GetHashCode(o);
        }

        private static long FloatBits(float f)
        {
            return BitConverter.DoubleToInt64Bits((double)f);
        }

        private static int SkillGainHash(List<SkillGain> list)
        {
            unchecked
            {
                int h = 17;
                if (list == null) return h;
                h = h * 31 + list.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    SkillGain g = list[i];
                    h = h * 31 + RefHash(g.skill);
                    h = h * 31 + g.amount;
                }
                return h;
            }
        }

        private static int AptitudeHash(List<Aptitude> list)
        {
            unchecked
            {
                int h = 17;
                if (list == null) return h;
                h = h * 31 + list.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    Aptitude a = list[i];
                    h = h * 31 + RefHash(a.skill);
                    h = h * 31 + a.level;
                }
                return h;
            }
        }

        private static int StatHash(List<StatModifier> list)
        {
            unchecked
            {
                int h = 17;
                if (list == null) return h;
                h = h * 31 + list.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    StatModifier m = list[i];
                    long bits = FloatBits(m.value);
                    h = h * 31 + RefHash(m.stat);
                    h = h * 31 + (int)(bits ^ (bits >> 32));
                }
                return h;
            }
        }

        private static int RefListHash<T>(List<T> list) where T : class
        {
            unchecked
            {
                int h = 17;
                if (list == null) return h;
                h = h * 31 + list.Count;
                for (int i = 0; i < list.Count; i++)
                    h = h * 31 + RefHash(list[i]);
                return h;
            }
        }

        
        // 原方法每调返回新迭代器, 双枚举(存在性与逐行输出)以同一枚举结果比对。
        private static int PermaThoughtsHash(Trait inst)
        {
            unchecked
            {
                int h = 17;
                object seq = miGetPermaThoughts.Invoke(inst, null);
                IEnumerable en = seq as IEnumerable;
                if (en == null) return h;
                int count = 0;
                foreach (object item in en)
                {
                    count++;
                    h = h * 31 + RefHash(item);
                }
                return h * 31 + count;
            }
        }

        // 按原版分支的输入面计算版本戳快照; pawn 或数据为空时返回 null 回落原版保持原行为。
        private static TipKey ComputeKey(Trait inst, Pawn pawn)
        {
            if (inst == null || pawn == null) return null;
            TraitDegreeData data = inst.CurrentData;
            if (data == null) return null;
            TipKey key = new TipKey();
            key.PawnRef = pawn;
            key.PawnNameRef = pawnNameGetter.Invoke(pawn, null);
            key.PawnGender = pawnGenderField.GetValue(pawn);
            key.DataRef = data;
            key.DefRef = traitDefField.GetValue(inst) as TraitDef;
            key.Degree = (int)traitDegreeField.GetValue(inst);
            key.SourceGeneRef = sourceGeneField.GetValue(inst);
            key.SuppressedByTraitRef = suppressedByTraitField.GetValue(inst);
            key.SuppressedByGeneRef = suppressedByGeneField.GetValue(inst);
            key.DescriptionRef = data.description;
            key.LabelRef = data.label;
            key.LabelMaleRef = data.labelMale;
            key.LabelFemaleRef = data.labelFemale;
            key.SkillHash = SkillGainHash(data.skillGains);
            key.AptitudeHash = AptitudeHash(data.aptitudes);
            key.StatOffsetHash = StatHash(data.statOffsets);
            key.StatFactorHash = StatHash(data.statFactors);
            unchecked
            {
                int nh = RefListHash(data.enablesNeeds);
                nh = nh * 31 + RefListHash(data.disablesNeeds);
                nh = nh * 31 + RefListHash(data.allowedMeditationFocusTypes);
                key.NeedsHash = nh;
            }
            key.PermaHash = PermaThoughtsHash(inst);
            key.PainFactorBits = FloatBits(data.painFactor);
            key.PainOffsetBits = FloatBits(data.painOffset);
            key.Language = LanguageDatabase.activeLanguage;
            key.DevMode = Prefs.DevMode;
            key.RoyaltyActive = ModsConfig.RoyaltyActive;
            key.IdeologyActive = ModsConfig.IdeologyActive;
            key.BiotechActive = ModsConfig.BiotechActive;
            return key;
        }

        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                if (harmony == null || targetMethod == null) return;
                MethodInfo pre = typeof(G9283).GetMethod("Prefix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo post = typeof(G9283).GetMethod("Postfix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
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
                Probe.ReportException(Slot, "G9283", e);
                guardedFallbacks++;
            }
        }

        private static bool Prefix(Trait __instance, Pawn __0, ref string __result, ref object __state)
        {
            __state = null;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                TipKey key = ComputeKey(__instance, __0);
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedTip entry = Cache.GetValue(__instance, CreateEntry);
                if (entry.Matches(key))
                {
                    __result = entry.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                __state = key;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9283", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(Trait __instance, string __result, object __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state == null || __result == null) return;
            try
            {
                TipKey key = __state as TipKey;
                if (key == null) return;
                CachedTip entry = Cache.GetValue(__instance, CreateEntry);
                entry.Store(key, __result);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9283", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9283 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }

}
