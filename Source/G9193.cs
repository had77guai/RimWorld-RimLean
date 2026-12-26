// ============================================================================


// ----------------------------------------------------------------------------



//     形参名 requester/root/rootField/defaultField (本模块不按形参名绑定, 只按类型面).

//   XmlHelper 全类只有 2 个方法 (TryParseSingleDefault RID1597 + ParseElements RID1598).





//   DirectXmlCrossRefLoader.RegisterObjectWantsCrossRef 注册 (Def 字段时) 或
//   FieldInfo.SetValue(ParseHelper.FromString(...)) 赋值, 顺序与时机全在原方法体内.
//   另有 Object::GetType() 调用只为取 Type.Name 打错误日志, 与查找无关, 不动.
// 被调方: Type.GetField 是纯查找 (同 Type+字段名+flags 必同结果, 含不存在时返回
//   null、歧义时抛 AmbiguousMatchException), 不写任何对象状态; SetValue 与
//   crossref 注册才是写操作面, 本模块一字不改其顺序.
// ----------------------------------------------------------------------------

//   GetType() 本身、FieldInfo.SetValue 实际赋值、crossref 注册、ParseHelper
//   解析与错误日志全部保留原样原序. 缓存键只用调用栈上已求值出的 (Type,字段名),
//   命中路径不再调用 GetField (不以待消除成本本体造键).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9193", "字段反射查找记忆化", 2, HostGen.V17)]
    public static class G9193
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(759)，四槽打点见CachedGetField（Transpiler 注入的运行时被调体）（Probe.S2SlotsReady 门控）。
        private const int Slot = 758;

        public const string ContractId = "G9193.S2P030.xml-field-lookup-cache.v1";
        public const string ContractDescription =
            "改什么: Verse.XmlHelper::ParseElements 在 XML 解析期反复对同一请求者"
            + "类型做 Type.GetField(string,BindingFlags) 反射字段查找 (rootField 与每个子元素名各一次),"
            + "每次都付字符串字段表搜索. 本模块只把体内 3 处该调用换成同栈形缓存包装.\n"
            + "怎么改: Transpiler 只把 callvirt Type.GetField 换成 call CachedGetField(Type,string,BindingFlags), "
            + "三参压栈顺序与返回 FieldInfo 完全不变, 其余指令对象原地保留 "
            + "(SetValue、RegisterObjectWantsCrossRef、FromString、TryParseSingleDefault 调用序不动).\n"
            + "严格等价: 仅 flags 等于 Instance|Public|NonPublic 时查缓存, 键为 (Type 身份, 字段名), "
            + "字段不存在时缓存的 null 与原方法返 null 同义, 歧义异常不缓存直接外抛; "
            + "其余 flags 或 type/name 为 null 一律直调原 Type.GetField, 异常形态与原方法一致.\n"
            + "安全阀: 目标或包装方法解析不到、体内查找点与 1.7 宿主结构不符、任何转译异常 => 交还原指令列表回落原生; "
            + "缓存为线程静态有界表, 到顶整表清空, 只持有 Type 与 FieldInfo 不持有请求者对象.";

        private const int MaxEntries = 1024;
        private static readonly BindingFlags FieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MethodInfo targetMethod;
        private static MethodInfo cachedGetFieldMethod;
        private static string targetsFault;
        private static bool resolved;

        
        private struct FieldKey : IEquatable<FieldKey>
        {
            private readonly Type type;
            private readonly string name;

            public FieldKey(Type t, string n)
            {
                type = t;
                name = n;
            }

            public bool Equals(FieldKey other)
            {
                return Equals(type, other.type) && string.Equals(name, other.name, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is FieldKey && Equals((FieldKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = type == null ? 0 : RuntimeHelpers.GetHashCode(type);
                    h = (h * 397) ^ (name == null ? 0 : name.GetHashCode());
                    return h;
                }
            }
        }

        [ThreadStatic]
        private static Dictionary<FieldKey, FieldInfo> fieldCache;

        private static long hits;
        private static long misses;
        private static long fallbacks;
        private static long bypasses;
        private static long clears;

        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;

        public static void Bind(ModuleState s) { State = s; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                cachedGetFieldMethod = typeof(G9193).GetMethod(
                    "CachedGetField", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            }
            catch (Exception)
            {
                cachedGetFieldMethod = null;
            }
            // 不按方法名假定单一重载: 逐个核静态性与完整形参面.
            
            MethodInfo[] ms = typeof(XmlHelper).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int sameName = 0;
            int exact = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "ParseElements") continue;
                sameName++;
                if (!m.IsStatic) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 4) continue;
                if (ps[0].ParameterType != typeof(object)) continue;
                if (ps[1].ParameterType.FullName != "System.Xml.XmlNode") continue;
                if (ps[2].ParameterType != typeof(string)) continue;
                if (ps[3].ParameterType != typeof(string)) continue;
                if (m.ReturnType != typeof(void)) continue;
                hit = m;
                exact++;
            }
            if (exact == 1) targetMethod = hit;
            else targetsFault = "按静态精确形参签名匹配到 " + exact + " 个 ParseElements (同名重载共 " + sameName + " 个), 要求恰好 1 个";
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态: 显式 Install 由 Core 调用, 不依赖类上目标特性.
        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                MethodInfo tr = typeof(G9193).GetMethod(
                    "Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (harmony == null || targetMethod == null || cachedGetFieldMethod == null || tr == null)
                {
                    fallbacks++;
                    return;
                }
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9193安装失败/" + Gate.Desc(e));
            }
        }

        // 转译: 只换 GetField 调用点的 opcode 与被调者. 先 IL.Copy 快照再改副本,
        // 失败/计数不符返回未改快照, 禁止就地改写入参指令对象 (与 Core IL.Copy 同一约束).
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return instructions;
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G9193", e); return instructions; }
            try
            {
                Resolve();
                MethodInfo cached = cachedGetFieldMethod;
                if (cached == null) return snapshot;
                List<CodeInstruction> list = IL.Copy(snapshot);
                int n = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (SameGetFieldCall(list[i])) n++;
                }
                if (n != 3)
                {
                    fallbacks++;
                    Gate.Block(State, "G9193转译计数=" + n + ", 1.7 宿主结构要求 3, 返回未改快照");
                    return snapshot;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    if (!SameGetFieldCall(list[i])) continue;
                    list[i].opcode = OpCodes.Call;
                    list[i].operand = cached;
                }
                return list;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9193转译失败/" + Gate.Desc(e));
                return snapshot;
            }
        }

        private static bool SameGetFieldCall(CodeInstruction c)
        {
            if (c == null || c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null || mi.IsStatic) return false;
            if (mi.Name != "GetField" || mi.DeclaringType != typeof(Type)) return false;
            if (mi.ReturnType != typeof(FieldInfo)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 2
                && ps[0].ParameterType == typeof(string)
                && ps[1].ParameterType == typeof(BindingFlags);
        }

        // 同签名的缓存包装: 与原 Type.GetField(Type 显式首参) 栈形一致.
        private static FieldInfo CachedGetField(Type type, string name, BindingFlags flags)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                bypasses++;
                return type.GetField(name, flags);
            }
            if (type == null || name == null || flags != FieldFlags)
            {
                if (meter) ModuleProbe.Miss(Slot);
                bypasses++;
                return type.GetField(name, flags);
            }
            FieldKey key = new FieldKey(type, name);
            Dictionary<FieldKey, FieldInfo> table = fieldCache;
            try
            {
                if (table == null)
                {
                    table = new Dictionary<FieldKey, FieldInfo>(256);
                    fieldCache = table;
                }
                FieldInfo found;
                if (table.TryGetValue(key, out found))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return found;
                }
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9193字段查找缓存/" + Gate.Desc(e));
                bypasses++;
                return type.GetField(name, flags);
            }
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            FieldInfo fresh = type.GetField(name, flags);
            try
            {
                if (!table.ContainsKey(key) && table.Count >= MaxEntries)
                {
                    table.Clear();
                    clears++;
                }
                table[key] = fresh;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9193字段查找缓存写入/" + Gate.Desc(e));
            }
            return fresh;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            fallbacks = 0;
            bypasses = 0;
            clears = 0;
            Dictionary<FieldKey, FieldInfo> table = fieldCache;
            if (table != null) table.Clear();
        }

        public static string Report()
        {
            Dictionary<FieldKey, FieldInfo> table = fieldCache;
            return "G9193 hits=" + hits + " misses=" + misses + " fallbacks=" + fallbacks
                + " bypass=" + bypasses + " clears=" + clears
                + " entries=" + (table == null ? 0 : table.Count) + " cap=" + MaxEntries;
        }

        public static string Diagnostics() { return Report(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9193 要求合同政策 v4 以上";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9193 宿主代际=" + Gate.HostGenerationName + ", 本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9193 目标方法缺失: " + (targetsFault == null
                    ? "Verse.XmlHelper::ParseElements(object,XmlNode,string,string) 解析失败"
                    : targetsFault);
            if (!targetMethod.IsStatic)
                return "G9193 锚点失败: 目标方法不是静态的 (当前宿主实读 mdStatic=True)";
            if (targetMethod.ReturnType != typeof(void))
                return "G9193 锚点失败: 返回类型实为 " + targetMethod.ReturnType.Name + ", 要求 void";

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 4
                || ps[0].ParameterType != typeof(object)
                || ps[1].ParameterType.FullName != "System.Xml.XmlNode"
                || ps[2].ParameterType != typeof(string)
                || ps[3].ParameterType != typeof(string))
                return "G9193 锚点失败: 形参签名不符 (要求 object, System.Xml.XmlNode, string, string)";

            if (cachedGetFieldMethod == null || !cachedGetFieldMethod.IsStatic
                || cachedGetFieldMethod.ReturnType != typeof(FieldInfo))
                return "G9193 锚点失败: 缓存包装 CachedGetField 签名异常";
            ParameterInfo[] mine = cachedGetFieldMethod.GetParameters();
            if (mine.Length != 3
                || mine[0].ParameterType != typeof(Type)
                || mine[1].ParameterType != typeof(string)
                || mine[2].ParameterType != typeof(BindingFlags))
                return "G9193 锚点失败: 缓存包装形参须为 (Type,string,BindingFlags) 才与原 GetField 栈兼容";

            // 谓词自检硬断言: Transpiler 白名单必须认宿主实例 GetField, 否则计数恒 0 静默空转而 Validate 假绿.
            MethodInfo hostGetField = typeof(Type).GetMethod(
                "GetField", new Type[] { typeof(string), typeof(BindingFlags) });
            if (hostGetField == null || hostGetField.IsStatic)
                return "G9193 锚点失败: 宿主 Type.GetField(string,BindingFlags) 非实例两参形态, 谓词判据存疑";
            if (!SameGetFieldCall(new CodeInstruction(OpCodes.Callvirt, hostGetField)))
                return "G9193 锚点失败: SameGetFieldCall 对宿主 callvirt GetField 返回 false (极性/签名漂移, 补丁将静默空转)";
            if (SameGetFieldCall(new CodeInstruction(OpCodes.Call, hostGetField)))
                return "G9193 锚点失败: SameGetFieldCall 误认 call 形态的 GetField (须为 callvirt 实例调用)";
            if (SameGetFieldCall(new CodeInstruction(OpCodes.Callvirt, cachedGetFieldMethod)))
                return "G9193 锚点失败: SameGetFieldCall 误认 CachedGetField 本体 (目标与包装不得同形)";

            MethodInfo tr = typeof(G9193).GetMethod(
                "Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9193 锚点失败: Transpiler 方法签名异常";

            IlSummary sum = AnalyzeBody(targetMethod);
            if (sum == null || !sum.Calibrated)
                return "G9193 锚点失败: 方法体 IL 解码未自校准 (consumed 与 codeSize 不等或未知操作码)";
            if (sum.GetFieldCount != 3)
                return "G9193 锚点失败: 体内 Type.GetField 调用数=" + sum.GetFieldCount + ", 1.7 宿主结构要求 3";
            if (sum.PatternCount != sum.GetFieldCount)
                return "G9193 锚点失败: GetField 栈形模式数=" + sum.PatternCount
                    + " 与 GetField 调用数=" + sum.GetFieldCount + " 不等 (每处须为 GetType 后接 flags 常量再 GetField)";
            if (sum.RegisterCount < 1)
                return "G9193 锚点失败: 体内未见 RegisterObjectWantsCrossRef 调用, 目标方法身份存疑";
            if (sum.SyntheticCount != 0)
                return "G9193 锚点失败: 负对照计数=" + sum.SyntheticCount + ", 要求 0 (计数器空转即整锚失效)";
            return null;
        }

        private sealed class IlSummary
        {
            public bool Calibrated;
            public int GetFieldCount;
            public int PatternCount;
            public int RegisterCount;
            public int SyntheticCount;
        }

        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value & 0xFFFF;
                if (v < 0x100) one[v] = op;
                else if ((v >> 8) == 0xFE) two[v & 0xFF] = op;
            }
            twoByteOps = two;
            oneByteOps = one;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }

        private static bool IsGetFieldCallee(MethodBase callee)
        {
            MethodInfo mi = callee as MethodInfo;
            if (mi == null || mi.IsStatic || mi.Name != "GetField" || mi.DeclaringType != typeof(Type)) return false;
            if (mi.ReturnType != typeof(FieldInfo)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 2
                && ps[0].ParameterType == typeof(string)
                && ps[1].ParameterType == typeof(BindingFlags);
        }

        private static bool IsGetTypeCallee(MethodBase callee)
        {
            MethodInfo mi = callee as MethodInfo;
            if (mi == null || mi.Name != "GetType" || mi.DeclaringType != typeof(object)) return false;
            return mi.GetParameters().Length == 0 && mi.ReturnType == typeof(Type);
        }

        private static bool IsRegisterCallee(MethodBase callee)
        {
            if (callee == null || callee.Name != "RegisterObjectWantsCrossRef") return false;
            return callee.DeclaringType == typeof(DirectXmlCrossRefLoader);
        }

        // 解码目标方法体并现场数锚点: 不拿裸 token 数值比跨程序集成员,
        // 调用者一律经 Module.ResolveMethod 解析后按声明类型+名+形参比对.
        private static IlSummary AnalyzeBody(MethodBase host)
        {
            if (host == null) return null;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return null; }
            if (body == null) return null;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return null;
            EnsureOpcodeTable();
            OpCode[] ops = new OpCode[il.Length];
            int[] intOps = new int[il.Length];
            MethodBase[] callees = new MethodBase[il.Length];
            bool[] hasInt = new bool[il.Length];
            int nIns = 0;
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                byte b = il[i++];
                if (b == 0xFE)
                {
                    if (i >= il.Length) return null;
                    op = twoByteOps[il[i++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) return null;
                int here = nIns;
                ops[here] = op;
                if (op.OperandType == OperandType.ShortInlineI)
                {
                    if (i >= il.Length) return null;
                    intOps[here] = (sbyte)il[i];
                    hasInt[here] = true;
                }
                else if (op.OperandType == OperandType.InlineI)
                {
                    if (i + 4 > il.Length) return null;
                    intOps[here] = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    hasInt[here] = true;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    if (i + 4 > il.Length) return null;
                    if (op == OpCodes.Call || op == OpCodes.Callvirt)
                    {
                        int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                        try { callees[here] = host.Module.ResolveMethod(tok, null, null); }
                        catch (Exception) { callees[here] = null; }
                    }
                }
                else if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return null;
                    int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    i += 4 + 4 * cnt;
                    nIns++;
                    continue;
                }
                i += OperandSize(op);
                nIns++;
            }
            if (i != il.Length) return null;
            IlSummary sum = new IlSummary();
            sum.Calibrated = true;
            int wantFlags = (int)FieldFlags;
            for (int k = 0; k < nIns; k++)
            {
                MethodBase callee = callees[k];
                if (callee != null && callee.Name == "G9193_SYNTHETIC_GETFIELD") sum.SyntheticCount++;
                if (callee != null && IsRegisterCallee(callee)) sum.RegisterCount++;
                if (callee == null || !IsGetFieldCallee(callee)) continue;
                if (ops[k] != OpCodes.Callvirt) continue;
                sum.GetFieldCount++;
                bool isFlags = k >= 1 && hasInt[k - 1] && intOps[k - 1] == wantFlags
                    && (ops[k - 1] == OpCodes.Ldc_I4 || ops[k - 1] == OpCodes.Ldc_I4_S);
                bool fedByGetType = false;
                if (k >= 3 && callees[k - 3] != null && IsGetTypeCallee(callees[k - 3]) && ops[k - 3] == OpCodes.Callvirt) fedByGetType = true;
                if (k >= 4 && callees[k - 4] != null && IsGetTypeCallee(callees[k - 4]) && ops[k - 4] == OpCodes.Callvirt) fedByGetType = true;
                if (isFlags && fedByGetType) sum.PatternCount++;
            }
            return sum;
        }
    }
}
