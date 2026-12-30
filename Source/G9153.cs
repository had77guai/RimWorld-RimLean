using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;

namespace RimLean
{
    
    
    
    
    
    
    
    
    
    
    
    
    // 本模块用 ConditionalWeakTable<Ability, CachedLabel> 按实例缓存已构建字符串:
    
    
    [LeanModule("G9153", "技能充能标签字符串缓存", 2, HostGen.V17)]
    public static class G9153
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（741）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 738;
        public const string ContractId = "G9153.Ability.GizmoExtraLabelMemo.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.Ability::get_GizmoExtraLabel@0x06007DCB: 以 ConditionalWeakTable<Ability, CachedLabel> 按实例缓存已构建的充能标签串, 命中即返回缓存并跳过原生构建; 版本戳=(charges, maxCharges, 当前 CultureInfo 引用), maxCharges<=0(UsesCharges=false) 时一律回落原生返回 null 且不缓存; string 不可变、唯一调用方为瞬时 UI 读取, 不入 ExposeData; 任意异常回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo chargesField;
        private static FieldInfo maxChargesField;
        private static MethodInfo usesChargesGetter;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private sealed class CachedLabel
        {
            public string Text;
            public long Key;
            public CultureInfo Culture;

            public bool Matches(long key, CultureInfo culture)
            {
                return Text != null
                    && Key == key
                    && object.ReferenceEquals(Culture, culture);
            }
        }

        private static readonly ConditionalWeakTable<Ability, CachedLabel> Cache =
            new ConditionalWeakTable<Ability, CachedLabel>();

        private static readonly ConditionalWeakTable<Ability, CachedLabel>.CreateValueCallback CreateEntry =
            delegate { return new CachedLabel(); };

        // 版本戳打包: 高 32 位 charges, 低 32 位 maxCharges。maxCharges>0 时必然非零, 0 留作未设戳标记。
        private static long PackKey(int charges, int max)
        {
            return ((long)charges << 32) | (uint)max;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Ability), "get_GizmoExtraLabel", Type.EmptyTypes);
            chargesField = AccessTools.Field(typeof(Ability), "charges");
            maxChargesField = AccessTools.Field(typeof(Ability), "maxCharges");
            usesChargesGetter = AccessTools.PropertyGetter(typeof(Ability), "UsesCharges");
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
                return "G9153 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9153 目标方法缺失";
            if (targetMethod.IsStatic || targetMethod.DeclaringType != typeof(Ability)
                || targetMethod.ReturnType != typeof(string) || targetMethod.GetParameters().Length != 0)
                return "G9153 get_GizmoExtraLabel 签名漂移";
            if (chargesField == null || chargesField.IsStatic || chargesField.FieldType != typeof(int))
                return "G9153 charges 字段异常";
            if (maxChargesField == null || maxChargesField.IsStatic || maxChargesField.FieldType != typeof(int))
                return "G9153 maxCharges 字段异常";
            if (usesChargesGetter == null || usesChargesGetter.IsStatic
                || usesChargesGetter.ReturnType != typeof(bool) || usesChargesGetter.GetParameters().Length != 0)
                return "G9153 UsesCharges 取值器异常";

            MethodInfo mPre = typeof(G9153).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null || mPre.ReturnType != typeof(bool))
                return "G9153 Prefix 方法签名异常";
            ParameterInfo[] preParams = mPre.GetParameters();
            if (preParams.Length != 3
                || preParams[0].ParameterType != typeof(Ability) || preParams[0].Name != "__instance"
                || preParams[1].ParameterType != typeof(string).MakeByRefType() || preParams[1].Name != "__result"
                || preParams[2].ParameterType != typeof(long).MakeByRefType() || preParams[2].Name != "__state")
                return "G9153 Prefix 参数绑定异常";

            MethodInfo mPost = typeof(G9153).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPost == null || mPost.ReturnType != typeof(void))
                return "G9153 Postfix 方法签名异常";
            ParameterInfo[] postParams = mPost.GetParameters();
            if (postParams.Length != 3
                || postParams[0].ParameterType != typeof(Ability) || postParams[0].Name != "__instance"
                || postParams[1].ParameterType != typeof(string) || postParams[1].Name != "__result"
                || postParams[2].ParameterType != typeof(long) || postParams[2].Name != "__state")
                return "G9153 Postfix 参数绑定异常";

            if (!CheckIlAnchors())
                return "G9153 IL 锚点漂移";
            return null;
        }

        
        
        // 方法体本身: 取值点数(泛型 AppendFormatted 调用数) == 被读字段数(charges +
        
        
        
        
        
        
        
        private static bool CheckIlAnchors()
        {
            try
            {
                if (targetMethod == null || chargesField == null || maxChargesField == null || usesChargesGetter == null)
                    return false;
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;
                Dictionary<short, OpCode> map = OpcodeMap();
                if (map == null) return false;

                int usesCalls = 0, chargesLoads = 0, maxLoads = 0, literals = 0;
                int ctorCalls = 0, appendLiteralCalls = 0, clearCalls = 0, genericCalls = 0;
                int idxUses = -1, idxCharges = -1, idxLiteral = -1, idxMax = -1, idxClear = -1;
                List<OpCode> ops = new List<OpCode>();

                int pos = 0;
                while (pos < il.Length)
                {
                    OpCode op;
                    if (!ReadOpcode(il, ref pos, out op, map)) return false;
                    int operandPos = pos;
                    int size = OperandSize(op, il, operandPos);
                    if (size < 0 || operandPos + size > il.Length) return false;
                    int insnIndex = ops.Count;
                    ops.Add(op);
                    int token = size == 4 ? BitConverter.ToInt32(il, operandPos) : 0;

                    if (op.OperandType == OperandType.InlineMethod)
                    {
                        if (((token >> 24) & 0xFF) == 0x2B)
                        {
                            genericCalls++;
                            MethodBase gm = ResolveMethodSafe(token);
                            if (gm != null && gm.Name != "AppendFormatted") return false;
                        }
                        else
                        {
                            MethodBase mb = ResolveMethodSafe(token);
                            if (mb == null) return false;
                            string n = mb.Name;
                            if (n == usesChargesGetter.Name && mb.DeclaringType == typeof(Ability))
                            { usesCalls++; if (idxUses < 0) idxUses = insnIndex; }
                            else if (n == ".ctor") { ctorCalls++; }
                            else if (n == "AppendLiteral") { appendLiteralCalls++; }
                            else if (n == "ToStringAndClear") { clearCalls++; if (idxClear < 0) idxClear = insnIndex; }
                            else return false;
                        }
                    }
                    else if (op.OperandType == OperandType.InlineField)
                    {
                        FieldInfo fi = ResolveFieldSafe(token);
                        if (fi == null) return false;
                        if (fi.Name == chargesField.Name && fi.DeclaringType == typeof(Ability))
                        { chargesLoads++; if (idxCharges < 0) idxCharges = insnIndex; }
                        else if (fi.Name == maxChargesField.Name && fi.DeclaringType == typeof(Ability))
                        { maxLoads++; if (idxMax < 0) idxMax = insnIndex; }
                        else return false;
                    }
                    else if (op.OperandType == OperandType.InlineString)
                    {
                        string s = null;
                        try { s = targetMethod.Module.ResolveString(token); } catch (Exception e) { Probe.ReportException(Slot, "G9153", e); s = null; }
                        if (s != null) { literals++; if (idxLiteral < 0) idxLiteral = insnIndex; }
                    }
                    pos = operandPos + size;
                }
                if (pos != il.Length) return false;

                if (usesCalls != 1 || ctorCalls != 1 || appendLiteralCalls != 1 || clearCalls != 1) return false;
                if (chargesLoads != 1 || maxLoads != 1 || literals != 1) return false;
                if (genericCalls != chargesLoads + maxLoads) return false;
                if (!(idxUses < idxCharges && idxCharges < idxLiteral && idxLiteral < idxMax && idxMax < idxClear))
                    return false;
                if (idxUses < 0 || idxUses + 3 >= ops.Count) return false;
                if (!(ops[idxUses + 1] == OpCodes.Brtrue_S && ops[idxUses + 2] == OpCodes.Ldnull && ops[idxUses + 3] == OpCodes.Ret))
                    return false;
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9153", e);
                return false;
            }
        }

        private static MethodBase ResolveMethodSafe(int token)
        {
            try
            {
                MethodBase mb = targetMethod.Module.ResolveMethod(token);
                if (mb != null) return mb;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9153", e); }
            try
            {
                MethodBase mb2 = targetMethod.Module.ResolveMethod(token, null, null);
                if (mb2 != null) return mb2;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9153", e); }
            try
            {
                MemberInfo mi = targetMethod.Module.ResolveMember(token);
                return mi as MethodBase;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9153", e); return null; }
        }

        private static FieldInfo ResolveFieldSafe(int token)
        {
            try
            {
                FieldInfo fi = targetMethod.Module.ResolveField(token);
                if (fi != null) return fi;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9153", e); }
            try { return targetMethod.Module.ResolveField(token, null, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9153", e); return null; }
        }

        private static Dictionary<short, OpCode> opcodeMap;

        private static Dictionary<short, OpCode> OpcodeMap()
        {
            if (opcodeMap != null) return opcodeMap;
            try
            {
                Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    map[op.Value] = op;
                }
                opcodeMap = map;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9153", e); opcodeMap = null; }
            return opcodeMap;
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode op, Dictionary<short, OpCode> map)
        {
            op = default(OpCode);
            if (pos >= il.Length) return false;
            byte b = il[pos];
            if (b == 0xFE)
            {
                if (pos + 1 >= il.Length) return false;
                if (!map.TryGetValue((short)(0xFE00 | il[pos + 1]), out op)) return false;
                pos += 2;
                return true;
            }
            if (!map.TryGetValue((short)b, out op)) return false;
            pos += 1;
            return true;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || n > (il.Length - pos - 4) / 4) return -1;
                    return 4 + 4 * n;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                if (harmony == null || targetMethod == null) return;
                MethodInfo pre = typeof(G9153).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo post = typeof(G9153).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (pre == null || post == null)
                {
                    guardedFallbacks++;
                    return;
                }
                harmony.Patch(targetMethod,
                    prefix: new HarmonyMethod(pre),
                    postfix: new HarmonyMethod(post));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9153", e);
                guardedFallbacks++;
            }
        }

        private static bool Prefix(Ability __instance, ref string __result, ref long __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = 0L;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (__instance == null || chargesField == null || maxChargesField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int max = (int)maxChargesField.GetValue(__instance);
                // UsesCharges == maxCharges > 0; false 时原生直接返回 null, 本模块不介入也不缓存 null。
                if (max <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int charges = (int)chargesField.GetValue(__instance);
                long key = PackKey(charges, max);
                CultureInfo culture = CultureInfo.CurrentCulture;
                CachedLabel entry;
                if (Cache.TryGetValue(__instance, out entry) && entry.Matches(key, culture))
                {
                    __result = entry.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __state = key;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9153", e);
                guardedFallbacks++;
                __state = 0L;
                return true;
            }
        }

        private static void Postfix(Ability __instance, string __result, long __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state == 0L || __result == null || __instance == null) return;
            try
            {
                int max = (int)maxChargesField.GetValue(__instance);
                int charges = (int)chargesField.GetValue(__instance);
                // 字段在调用期间被改动时键已失效, 不写入错键(宁可下一次 miss)。
                if (PackKey(charges, max) != __state) return;
                CachedLabel entry = Cache.GetValue(__instance, CreateEntry);
                entry.Text = __result;
                entry.Key = __state;
                entry.Culture = CultureInfo.CurrentCulture;
                misses++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9153", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9153 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks;
        }
    }
}
