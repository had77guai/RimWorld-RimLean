using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using LudeonTK;

namespace RimLean
{
    // 模块：G9141
    
    
    //     4 个局部变量全是 DefaultInterpolatedStringHandler · 无异常区 · 返回 void
    //
    // 成本本体（逐指令实读）：四段同构
    
    
    
    
    
    
    // 本模块采用按值记忆化，且只做可证明等价的部分：缓存键覆盖值位型、标签与格式串引用、
    // 文化对象及其 NumberFormat 关键串快照；未命中时用与 AppendFormatted 同源的
    // IFormattable.ToString(format, CurrentCulture) 直算，异常时回落同一路径直算。
    // 部分覆盖：Dirty 分支的四次 ToString（仅 Dirty 时执行）不在本模块范围，不缓存。
    [LeanModule("G9141", "开发者噪声窗口滑杆标签记忆化", 2, HostGen.V17)]
    public static class G9141
    {
        public static ModuleState State;
        // 诊断探针：Slot=707（模块清单行号）；打点见本模块补丁与替身方法（Entered=入口 / Fallback=状态未启用放行原版 / Hit=生效 / Miss=条件不满足；异常路径不计）。
        private const int Slot = 707;

        public const string ContractId = "G9141.VC-RH-DEV_UI_STRING_FORMAT.devnoise-slider-labels.v1";

        public const string ContractDescription =
            "部分覆盖：消除 LudeonTK.Dialog_DevNoiseBase::DoSliderControls 每帧四次内插收尾产出的四个新 string——" +
            "把四段 handler 的 AppendFormatted + ToStringAndClear 换成按值记忆化的标签函数；" +
            "Dirty 分支的四次 ToString（仅 Dirty 时执行）不在覆盖内。严格等价依据：缓存键覆盖全部输入" +
            "（double 位型 / int 值、标签与格式串引用、文化对象与 NumberFormat 关键串快照），命中即同一纯函数结果；" +
            "-0.0 与 NaN 由位型键区分，文化或数值一变即用 ToString(format, CurrentCulture) 同源直算。" +
            "安全阀：转译两遍扫描，四段结构与收尾总数自校准不一致时不改动任何指令原样放行原生；" +
            "Validate 结构关系不符即不挂载；任何异常一律回落直算或原生指令流。";

        private static MethodInfo targetMethod;
        private static MethodInfo freqHelper, lacHelper, persHelper, octHelper;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;
        private static int rewrittenSites;

        // 每条滑杆一份有界缓存（单槽）：键 = (值, 标签引用, 格式引用, 文化快照)，值 = 上次算出的标签串。
        private sealed class Cache
        {
            public long Bits;
            public int IntValue;
            public string Literal;
            public string Format;
            public CultureInfo Culture;
            public string DecSep;
            public string GroupSep;
            public string NegSign;
            public string PosSign;
            public string NaNSymbol;
            public string PosInf;
            public string NegInf;
            public string Text;
        }

        private static readonly Cache freqCache = new Cache();
        private static readonly Cache lacCache = new Cache();
        private static readonly Cache persCache = new Cache();
        private static readonly Cache octCache = new Cache();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Dialog_DevNoiseBase), "DoSliderControls", Type.EmptyTypes);
            const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic;
            freqHelper = typeof(G9141).GetMethod("Freq", F);
            lacHelper = typeof(G9141).GetMethod("Lac", F);
            persHelper = typeof(G9141).GetMethod("Pers", F);
            octHelper = typeof(G9141).GetMethod("Oct", F);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态 ①：显式 Install(Harmony) 手动挂 Transpiler，不依赖类处理器与目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            try
            {
                MethodInfo tr = typeof(G9141).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
                if (tr == null) { guardedFallbacks++; return; }
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9141", e);
                guardedFallbacks++; // 挂载失败即放行原生，不向上抛
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9141 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9141 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(Dialog_DevNoiseBase)) return "G9141 目标声明类型漂移";
            if (targetMethod.IsStatic) return "G9141 目标应为实例方法（mdStatic=False）";
            if (targetMethod.ReturnType != typeof(void)) return "G9141 目标返回类型应为 void";
            if (targetMethod.GetParameters().Length != 0) return "G9141 目标应无参数";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9141 目标没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9141 读不到 IL";
            // 自校准关系：从本方法体现场推导期望，不写死历史计数。
            int clear = CountCall(il, "ToStringAndClear");
            if (clear < 1) return "G9141 锚点漂移：方法体里没有 ToStringAndClear";
            if (CountCall(il, "AppendLiteral") != clear) return "G9141 锚点漂移：AppendLiteral 数与 ToStringAndClear 不等";
            if (CountCall(il, "AppendFormatted") != clear) return "G9141 锚点漂移：AppendFormatted 数与 ToStringAndClear 不等";
            if (CountCall(il, "SliderFieldDouble") + CountCall(il, "SliderFieldInt") != clear) return "G9141 锚点漂移：滑杆调用数与 ToStringAndClear 不等";
            if (CountField(il, "noise") != clear) return "G9141 锚点漂移：noise 读取数与 ToStringAndClear 不等";
            if (CountCall(il, "get_Frequency") != 1 || CountCall(il, "get_Lacunarity") != 1
                || CountCall(il, "get_Persistence") != 1 || CountCall(il, "get_OctaveCount") != 1)
                return "G9141 锚点漂移：四条滑杆取值点不是各一处";
            if (freqHelper == null || lacHelper == null || persHelper == null || octHelper == null)
                return "G9141 辅助方法缺失";
            MethodInfo tr = typeof(G9141).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9141 Transpiler 方法签名异常";
            return null;
        }

        // ── 只读 IL 走查（自校准判据用；不依赖 Harmony 解析器） ──────────────
        private static Dictionary<short, OpCode> opcodes;

        private static Dictionary<short, OpCode> OpcodeTable()
        {
            if (opcodes != null) return opcodes;
            opcodes = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode op = (OpCode)f.GetValue(null);
                opcodes[op.Value] = op;
            }
            return opcodes;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    return 4 + 4 * BitConverter.ToInt32(il, pos);
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }

        private delegate void Visitor(OpCode op, int operand);

        private static void Walk(byte[] il, Visitor visit)
        {
            Dictionary<short, OpCode> table = OpcodeTable();
            int pos = 0;
            while (pos < il.Length)
            {
                short key;
                if (il[pos] == 0xFE)
                {
                    if (pos + 1 >= il.Length) return;
                    key = (short)(0xFE00 | il[pos + 1]);
                    pos += 2;
                }
                else { key = il[pos]; pos += 1; }
                OpCode op;
                if (!table.TryGetValue(key, out op)) return;   // 表不认识即停，不猜
                int size = OperandSize(op, il, pos);
                if (size < 0 || size > il.Length - pos) return; // 截断即停，不猜
                int operand = (size == 4 && op.OperandType != OperandType.InlineSwitch) ? BitConverter.ToInt32(il, pos) : 0;
                visit(op, operand);
                pos += size;
            }
        }

        private static MethodBase ResolveMethodToken(int token)
        {
            if (targetMethod == null) return null;
            MethodBase mb = null;
            try { mb = targetMethod.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G9141", e); }
            if (mb == null)
            {
                try { mb = targetMethod.Module.ResolveMember(token) as MethodBase; } catch (Exception e) { Probe.ReportException(Slot, "G9141", e); }
            }
            return mb;
        }

        private static FieldInfo ResolveFieldToken(int token)
        {
            if (targetMethod == null) return null;
            FieldInfo fi = null;
            try { fi = targetMethod.Module.ResolveField(token); } catch (Exception e) { Probe.ReportException(Slot, "G9141", e); }
            if (fi == null)
            {
                try { fi = targetMethod.Module.ResolveMember(token) as FieldInfo; } catch (Exception e) { Probe.ReportException(Slot, "G9141", e); }
            }
            return fi;
        }

        private static int CountCall(byte[] il, string name)
        {
            int n = 0;
            Walk(il, delegate(OpCode op, int operand)
            {
                if (op != OpCodes.Call && op != OpCodes.Callvirt && op != OpCodes.Newobj) return;
                MethodBase mb = ResolveMethodToken(operand);
                if (mb != null && mb.Name == name) n++;
            });
            return n;
        }

        private static int CountField(byte[] il, string name)
        {
            int n = 0;
            Walk(il, delegate(OpCode op, int operand)
            {
                if (op != OpCodes.Ldfld && op != OpCodes.Ldflda && op != OpCodes.Stfld) return;
                FieldInfo fi = ResolveFieldToken(operand);
                if (fi != null && fi.Name == name) n++;
            });
            return n;
        }

        // ── 转译（两遍扫描：先全量匹配计数，结构不符时不触碰任何原指令直接放行） ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                if (targetMethod == null) return instructions;
                List<CodeInstruction> src = IL.Copy(instructions);
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null) return instructions;
                int expected = CountCall(body.GetILAsByteArray(), "ToStringAndClear");
                if (expected < 1) return instructions;
                // 第一遍：只记录匹配区间，不搬标签、不改原指令。
                List<int> starts = new List<int>();
                List<int> ends = new List<int>();
                List<MethodInfo> helpers = new List<MethodInfo>();
                List<bool> hasFormats = new List<bool>();
                int i = 0;
                while (i < src.Count)
                {
                    int end; MethodInfo helper; bool hasFormat;
                    if (MatchBlock(src, i, out end, out helper, out hasFormat))
                    {
                        starts.Add(i); ends.Add(end); helpers.Add(helper); hasFormats.Add(hasFormat);
                        i = end + 1;
                        continue;
                    }
                    i++;
                }
                if (starts.Count != expected) return instructions; // 结构不符 ⇒ 原样放行（未触碰原流）
                // 第二遍：全量匹配成立后才搬标签并改写。
                List<CodeInstruction> result = new List<CodeInstruction>(src.Count);
                int m = 0;
                int k = 0;
                while (k < src.Count)
                {
                    if (m < starts.Count && k == starts[m])
                    {
                        int start = starts[m];
                        int end = ends[m];
                        MethodInfo helper = helpers[m];
                        bool hasFormat = hasFormats[m];
                        CodeInstruction head = src[start + 4];          
                        for (int t = start; t <= end; t++)
                        {
                            if (t == start + 4) continue;
                            head.labels.AddRange(src[t].labels);
                            src[t].labels.Clear();
                        }
                        result.Add(head);
                        result.Add(src[start + 5]);                     
                        result.Add(src[start + 6]);                     
                        result.Add(src[start + 1]);                     
                        if (hasFormat) result.Add(src[start + 7]);       
                        result.Add(new CodeInstruction(OpCodes.Call, helper));
                        k = end + 1;
                        m++;
                        continue;
                    }
                    result.Add(src[k]);
                    k++;
                }
                rewrittenSites = starts.Count;
                return result;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9141", e);
                guardedFallbacks++;
                return instructions; // 回落原始枚举；第一遍失败时尚未触碰标签
            }
        }

        // 安全读取局部变量索引：operand 可能是 int（短形式指令）或 LocalBuilder（长形式指令）；
        // Harmony/反射两种 LocalBuilder 类型都按 LocalIndex 属性取值，其余一律 false（不再走 Convert.ToInt32 抛异常控制流）。
        private static bool TryLocalIndex(CodeInstruction ci, out int local)
        {
            local = -1;
            object op = ci == null ? null : ci.operand;
            if (op == null) return false;
            if (op is int i) { local = i; return true; }
            var lb = op as System.Reflection.Emit.LocalBuilder;
            if (lb != null) { local = lb.LocalIndex; return true; }
            Type opType = op.GetType();
            if (opType.Name == "LocalBuilder")
            {
                System.Reflection.PropertyInfo idxProp = opType.GetProperty("LocalIndex");
                if (idxProp != null && idxProp.GetValue(op) is int vi) { local = vi; return true; }
            }
            Probe.ReportException(Slot, "G9141", new InvalidCastException("TryLocalIndex: operand 非局部类型=" + opType.Name));
            return false;
        }

        private static bool SameLocal(CodeInstruction ci, int local)
        {
            int v;
            return TryLocalIndex(ci, out v) && v == local;
        }

        private static bool MatchBlock(List<CodeInstruction> c, int i, out int end, out MethodInfo helper, out bool hasFormat)
        {
            end = -1; helper = null; hasFormat = false;
            // 上界取到最末一条（ToStringAndClear 在带格式段为 i+10），防越界读。
            if (i + 10 >= c.Count) return false;
            if (c[i].opcode != OpCodes.Ldloca_S) return false;
            int local;
            if (!TryLocalIndex(c[i], out local)) return false;
            if (c[i + 1].opcode != OpCodes.Ldstr) return false;
            if (MemberName(c[i + 2]) != "AppendLiteral") return false;
            if (MemberDeclTypeName(c[i + 2]) != "DefaultInterpolatedStringHandler") return false;
            if (c[i + 3].opcode != OpCodes.Ldloca_S || !SameLocal(c[i + 3], local)) return false;
            if (c[i + 4].opcode != OpCodes.Ldarg_0) return false;
            if (c[i + 5].opcode != OpCodes.Ldfld || FieldName(c[i + 5]) != "noise") return false;
            if (c[i + 6].opcode != OpCodes.Callvirt) return false;
            if (MemberDeclTypeName(c[i + 6]) != "Perlin") return false;
            string getter = MemberName(c[i + 6]);
            int j = i + 7;
            if (c[j].opcode == OpCodes.Ldstr) { hasFormat = true; j++; }
            if (MemberName(c[j]) != "AppendFormatted") return false;
            if (MemberDeclTypeName(c[j]) != "DefaultInterpolatedStringHandler") return false;
            j++;
            if (c[j].opcode != OpCodes.Ldloca_S || !SameLocal(c[j], local)) return false;
            if (MemberName(c[j + 1]) != "ToStringAndClear") return false;
            if (MemberDeclTypeName(c[j + 1]) != "DefaultInterpolatedStringHandler") return false;
            // 格式串是 helper 形参：double 段必须带格式串，int 段必须不带，栈形才对得上。
            if (getter == "get_Frequency") { if (!hasFormat) return false; helper = freqHelper; }
            else if (getter == "get_Lacunarity") { if (!hasFormat) return false; helper = lacHelper; }
            else if (getter == "get_Persistence") { if (!hasFormat) return false; helper = persHelper; }
            else if (getter == "get_OctaveCount") { if (hasFormat) return false; helper = octHelper; }
            else return false;
            if (helper == null) return false;
            end = j + 1;
            return true;
        }

        private static string MemberName(CodeInstruction ci)
        {
            MethodBase mb = ci.operand as MethodBase;
            if (mb != null) return mb.Name;
            if (!(ci.operand is int)) return null;
            mb = ResolveMethodToken((int)ci.operand);
            return mb != null ? mb.Name : null;
        }

        private static string MemberDeclTypeName(CodeInstruction ci)
        {
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null)
            {
                if (!(ci.operand is int)) return null;
                mb = ResolveMethodToken((int)ci.operand);
            }
            if (mb == null || mb.DeclaringType == null) return null;
            return mb.DeclaringType.Name;
        }

        private static string FieldName(CodeInstruction ci)
        {
            FieldInfo fi = ci.operand as FieldInfo;
            if (fi != null) return fi.Name;
            if (!(ci.operand is int)) return null;
            fi = ResolveFieldToken((int)ci.operand);
            return fi != null ? fi.Name : null;
        }

        // ── 按值记忆化的标签 ───────────────────────────────────────────────
        // 键覆盖：值（double 按位型 / int 按值）、标签引用、格式引用、文化对象与
        // NumberFormat 关键串快照。任一不同即重算，绝不取旧串冒充新键的结果。
        private static bool CultureMatches(Cache cache, CultureInfo culture, NumberFormatInfo nf)
        {
            return ReferenceEquals(culture, cache.Culture)
                && string.Equals(nf.NumberDecimalSeparator, cache.DecSep, StringComparison.Ordinal)
                && string.Equals(nf.NumberGroupSeparator, cache.GroupSep, StringComparison.Ordinal)
                && string.Equals(nf.NegativeSign, cache.NegSign, StringComparison.Ordinal)
                && string.Equals(nf.PositiveSign, cache.PosSign, StringComparison.Ordinal)
                && string.Equals(nf.NaNSymbol, cache.NaNSymbol, StringComparison.Ordinal)
                && string.Equals(nf.PositiveInfinitySymbol, cache.PosInf, StringComparison.Ordinal)
                && string.Equals(nf.NegativeInfinitySymbol, cache.NegInf, StringComparison.Ordinal);
        }

        private static void StoreCulture(Cache cache, CultureInfo culture, NumberFormatInfo nf)
        {
            cache.Culture = culture;
            cache.DecSep = nf.NumberDecimalSeparator;
            cache.GroupSep = nf.NumberGroupSeparator;
            cache.NegSign = nf.NegativeSign;
            cache.PosSign = nf.PositiveSign;
            cache.NaNSymbol = nf.NaNSymbol;
            cache.PosInf = nf.PositiveInfinitySymbol;
            cache.NegInf = nf.NegativeInfinitySymbol;
        }

        private static string FormatDouble(Cache cache, double v, string literal, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                CultureInfo culture = CultureInfo.CurrentCulture;
                NumberFormatInfo nf = culture.NumberFormat;
                long bits = BitConverter.DoubleToInt64Bits(v);
                lock (cache)
                {
                    if (cache.Text != null && bits == cache.Bits
                        && ReferenceEquals(literal, cache.Literal) && ReferenceEquals(format, cache.Format)
                        && CultureMatches(cache, culture, nf))
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return cache.Text;
                    }
                    // 先算出文本再存键：格式化抛异常时不会留下“键已更新、文本还是旧的”坏缓存。
                    string text = literal + v.ToString(format, culture);
                    cache.Bits = bits;
                    cache.Literal = literal;
                    cache.Format = format;
                    StoreCulture(cache, culture, nf);
                    cache.Text = text;
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return text;
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9141", e);
                guardedFallbacks++;
                // 回落与原生 AppendFormatted 同源的直算；格式本身非法时同样向上传播，与原生一致。
                return literal + v.ToString(format, CultureInfo.CurrentCulture);
            }
        }

        private static string FormatInt(Cache cache, int v, string literal)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                CultureInfo culture = CultureInfo.CurrentCulture;
                NumberFormatInfo nf = culture.NumberFormat;
                lock (cache)
                {
                    if (cache.Text != null && v == cache.IntValue
                        && ReferenceEquals(literal, cache.Literal)
                        && CultureMatches(cache, culture, nf))
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return cache.Text;
                    }
                    string text = literal + v.ToString(culture);
                    cache.IntValue = v;
                    cache.Literal = literal;
                    cache.Format = null;
                    StoreCulture(cache, culture, nf);
                    cache.Text = text;
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return text;
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9141", e);
                guardedFallbacks++;
                return literal + v.ToString(CultureInfo.CurrentCulture);
            }
        }

        private static string Freq(double v, string literal, string format)
        {
            return FormatDouble(freqCache, v, literal, format);
        }

        private static string Lac(double v, string literal, string format)
        {
            return FormatDouble(lacCache, v, literal, format);
        }

        private static string Pers(double v, string literal, string format)
        {
            return FormatDouble(persCache, v, literal, format);
        }

        private static string Oct(int v, string literal)
        {
            return FormatInt(octCache, v, literal);
        }

        public static string Report()
        {
            return "G9141 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks + " sites=" + rewrittenSites;
        }
    }
}
