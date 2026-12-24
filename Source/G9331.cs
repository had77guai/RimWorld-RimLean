
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;
using Waylith.Rendering;

namespace RimLean
{
    
    
    
    
    [LeanModule("G9331", "运行时着色器空终止编码消除中间字符串", 3, HostGen.V17), HarmonyPatch]
    public static class G9331
    {
        public static ModuleState State;
        public const string ContractId = "G9331.Rendering.RuntimeShaderCompiler.ToNullTerminatedUtf8.v1";
        public const string ContractDescription =
            "消除 RuntimeShaderCompiler.ToNullTerminatedUtf8(string) 每次调用的中间字符串分配。" +
            "原体：Encoding.UTF8.GetBytes(string.Concat(value, 单字符尾零串))。" +
            "新体：数组按 GetByteCount(value)+1 定长新建，GetBytes 直写，末字节为 0；与旧路径逐字节等价" +
            "（含 null 时守卫返回单字节零数组、空串、内嵌零字符、孤代理项替换回退，两路径同语义）。" +
            "安全阀：整法体六指令锚不全等则 Transpiler 原样返回原指令；helper 异常或模块未激活回退原算法。" +
            "覆盖同类型 3 个调用者（编译配置/查档/RefString 转换）的全部调用点。";

        private static MethodInfo targetMethod;
        private static MethodInfo getUtf8Method;
        private static MethodInfo concatMethod;
        private static MethodInfo getBytesMethod;
        private static MethodInfo helperMethod;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;
        // ★ RimLean 特敏探针：Slot=637（manifest行号），真实分支打点见 FastToNullTerminatedUtf8（Probe.S2SlotsReady 门控）。
        private const int Slot = 637;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(RuntimeShaderCompiler), "ToNullTerminatedUtf8", new Type[] { typeof(string) });
            getUtf8Method = AccessTools.PropertyGetter(typeof(Encoding), "UTF8");
            concatMethod = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string) });
            getBytesMethod = AccessTools.Method(typeof(Encoding), "GetBytes", new Type[] { typeof(string) });
            helperMethod = AccessTools.Method(typeof(G9331), "FastToNullTerminatedUtf8", new Type[] { typeof(string) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9331 仅支持 RimWorld 1.7（HostGen.V17）";
            if (targetMethod == null) return "G9331 目标方法 Waylith.Rendering.RuntimeShaderCompiler.ToNullTerminatedUtf8(string) 缺失";
            if (!targetMethod.IsStatic) return "G9331 目标方法静态极性不符（实测 private static）";
            if (targetMethod.ReturnType != typeof(byte[])) return "G9331 目标方法返回类型不符（实测 byte[]）";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(string)) return "G9331 目标方法签名不符（实测 (string)）";
            if (getUtf8Method == null || concatMethod == null || getBytesMethod == null)
                return "G9331 锚点被调者解析失败（Encoding.UTF8 / String.Concat(string,string) / Encoding.GetBytes(string)）";
            if (helperMethod == null || helperMethod.ReturnType != typeof(byte[]))
                return "G9331 替换目标 FastToNullTerminatedUtf8(string)->byte[] 缺失";
            MethodInfo tr = typeof(G9331).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || !Attribute.IsDefined(tr, typeof(HarmonyTranspiler), false))
                return "G9331 Transpiler 方法缺失或无 [HarmonyTranspiler]";
            string why;
            if (!TryCheckWholeBodyAnchor(targetMethod, out why)) return "G9331 " + why;
            return null;
        }

        // ---- Validate 自校准 IL 解码（OpCodes 反射表定宽，变长/截断 fail-closed） ----
        private static Dictionary<int, OpCode> opcodeByKey;
        private static Dictionary<int, int> operandWidthByKey;

        private static void BuildOpcodeTables()
        {
            if (opcodeByKey != null) return;
            opcodeByKey = new Dictionary<int, OpCode>();
            operandWidthByKey = new Dictionary<int, int>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int key = oc.Size == 2 ? (0xFE00 | (oc.Value & 0xFF)) : (oc.Value & 0xFF);
                opcodeByKey[key] = oc;
                operandWidthByKey[key] = WidthOf(oc.OperandType);
            }
        }

        private static int WidthOf(OperandType t)
        {
            switch (t)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR:
                case OperandType.InlineI:
                case OperandType.InlineString:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return -1;
            }
        }

        private static bool TryDecode(MethodBase mb, out List<OpCode> ops, out List<int> toks, out string why)
        {
            ops = null; toks = null; why = null;
            BuildOpcodeTables();
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { why = "IL 解码失败：方法体不可读"; return false; }
            ops = new List<OpCode>(); toks = new List<int>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int key; int opSize;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { why = "IL 解码失败：双字节操作码截断 @" + start; return false; }
                    key = 0xFE00 | il[i + 1]; opSize = 2;
                }
                else { key = il[i]; opSize = 1; }
                OpCode oc;
                if (!opcodeByKey.TryGetValue(key, out oc)) { why = "IL 解码失败：未知操作码 @" + start; return false; }
                int w = operandWidthByKey[key];
                if (w < 0 || start + opSize + w > il.Length) { why = "IL 解码失败：操作数越界 @" + start; return false; }
                int tok = 0;
                if (w == 4) tok = BitConverter.ToInt32(il, start + opSize);
                ops.Add(oc); toks.Add(tok);
                i = start + opSize + w;
            }
            if (i != il.Length) { why = "IL 解码失败：宽度自校准不符"; return false; }
            return true;
        }

        private static bool SameMethod(MethodBase mb, int token, MethodInfo want)
        {
            if (want == null || token == 0) return false;
            try
            {
                MethodBase m = mb.Module.ResolveMethod(token, null, null);
                return m != null && m.Equals(want);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9331", e); return false; }
        }

        private static bool TryCheckWholeBodyAnchor(MethodBase mb, out string why)
        {
            why = null;
            List<OpCode> ops; List<int> toks; string werr;
            if (!TryDecode(mb, out ops, out toks, out werr)) { why = werr; return false; }
            if (ops.Count != 6) { why = "原方法体指令数=" + ops.Count + "，与整法体锚（6 条）不符，方法体已变，须重新取证"; return false; }
            if (ops[0] != OpCodes.Call || !SameMethod(mb, toks[0], getUtf8Method)) { why = "锚[0]不符（期望 call Encoding.get_UTF8）"; return false; }
            if (ops[1] != OpCodes.Ldarg_0) { why = "锚[1]不符（期望 ldarg.0）"; return false; }
            if (ops[2] != OpCodes.Ldstr) { why = "锚[2]不符（期望 ldstr 尾零串）"; return false; }
            string s;
            try { s = mb.Module.ResolveString(toks[2]); } catch (Exception e) { Probe.ReportException(Slot, "G9331", e); why = "锚[2] ldstr 解析失败"; return false; }
            if (s == null || s.Length != 1 || s[0] != '\0') { why = "锚[2] ldstr 不是单字符 U+0000"; return false; }
            if (ops[3] != OpCodes.Call || !SameMethod(mb, toks[3], concatMethod)) { why = "锚[3]不符（期望 call String.Concat(string,string)）"; return false; }
            if (ops[4] != OpCodes.Callvirt || !SameMethod(mb, toks[4], getBytesMethod)) { why = "锚[4]不符（期望 callvirt Encoding.GetBytes(string)）"; return false; }
            if (ops[5] != OpCodes.Ret) { why = "锚[5]不符（期望 ret）"; return false; }
            return true;
        }

        // ---- Transpiler：整法体替换，锚不符原样返回（模板 B 三律：整块 try/catch、无 yield break、无 new Label） ----
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                if (helperMethod == null) return instructions;
                if (State != null && State.Blocked) return instructions;
                List<CodeInstruction> list = instructions == null ? null : new List<CodeInstruction>(instructions);
                if (list == null || !IsWholeBodyAnchor(list)) return instructions;
                CodeInstruction first = new CodeInstruction(OpCodes.Ldarg_0);
                if (list[0].labels != null && list[0].labels.Count > 0) first.labels.AddRange(list[0].labels);
                return new List<CodeInstruction> { first, new CodeInstruction(OpCodes.Call, helperMethod) };
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9331", e);
                guardedFallbacks++;
                return instructions;
            }
        }

        private static bool IsWholeBodyAnchor(List<CodeInstruction> list)
        {
            if (list.Count != 6) return false;
            if (list[0].opcode != OpCodes.Call || !object.Equals(list[0].operand, getUtf8Method)) return false;
            if (list[1].opcode != OpCodes.Ldarg_0) return false;
            string s = list[2].operand as string;
            if (list[2].opcode != OpCodes.Ldstr || s == null || s.Length != 1 || s[0] != '\0') return false;
            if (list[3].opcode != OpCodes.Call || !object.Equals(list[3].operand, concatMethod)) return false;
            if (list[4].opcode != OpCodes.Callvirt || !object.Equals(list[4].operand, getBytesMethod)) return false;
            if (list[5].opcode != OpCodes.Ret) return false;
            return true;
        }

        // ---- 替换体：null 守卫 + 定长直写；异常/未激活回退原算法（字节级同物） ----
        public static byte[] FastToNullTerminatedUtf8(string value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return OriginalAlgorithm(value); }
                if (meter) ModuleProbe.Hit(Slot);
                if (value == null) { hits++; return new byte[1]; }
                Encoding enc = Encoding.UTF8;
                byte[] buf = new byte[enc.GetByteCount(value) + 1];
                enc.GetBytes(value, 0, value.Length, buf, 0);
                hits++;
                return buf;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9331", e);
                guardedFallbacks++;
                return OriginalAlgorithm(value);
            }
        }

        private static byte[] OriginalAlgorithm(string value)
        {
            return Encoding.UTF8.GetBytes(string.Concat(value, "\0"));
        }

        public static string Report()
        {
            return "G9331 hits=" + hits + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
