
// 安全阀：本模块只把 LookInt 每次 GetMethod + MakeGenericMethod + object[3] + Invoke 的纯元数据分发，
//   替换为按 (方法名, 类型身份) 缓存的一次编译委托；业务调用、参数值与 ref 写回不改。
//   委托异常按 MethodBase.Invoke 的同类 TargetInvocationException 包装一次，并移除该缓存项；后续跑原体。
// 1.7 真 IL 实读（宿主 Assembly-CSharp.dll，sha256=11d7c9faf52be22933da840d906b1af7b48f7ea574a886c045b1fb12bd366124）。





// 机制：单一 [HarmonyPrefix]。缓存编译委托内部以 ref 局部调用原私有泛型方法的精确闭合实例，
//   不分配 object[3]，不再做反射 Invoke。首次解析/编译失败、Gate 关闭、类型为空、任何缓存故障
//   ⇒ return true 跑原体；委托异常包装一次并移除该缓存键，避免失败调用重跑造成副作用翻倍。
// 修订记录（类别 2、4）：被闭合三方法均为 void，委托体改为 Assign(local) -> Call(closed,ref local) -> Convert(local,object) 尾表达式；
//   原 Convert(Call(void),object) 必抛 InvalidOperationException 且从不回读 ref 写回的 local。Validate 已补三方法解析+试编译硬断言。


using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9220", "Scribe_Universal.LookInt 按类型缓存闭包泛型分发委托，消除每次反射与参数数组", 2, HostGen.V17)]
    public static class G9220
    {
        public static ModuleState State;
        private const int Slot = 506;
        public const string ContractId = "G9220.D12.3.lookint-closed-dispatch-cache.v1";

        public const string ContractDescription =
            "安全阀：本模块消除 LookInt 每次调用" +
            "GetMethod + MakeGenericMethod + 反射 Invoke + object[3] 装箱参数数组成本；" +
            "仅当 Verse.Scribe_Universal::LookInt(object&,string,LookMode,Type) 的 1.7 真 IL " +
            "codeSize=135、63 条指令、EH=0，且 GetMethod/MakeGenericMethod/Invoke 各命中 1 时才启用。" +
            "Prefix 复刻 object→string 与 LookMode.Value 归一化，按 (方法名,Type) 缓存 Expression 编译委托，" +
            "委托内以 ref 局部调用原私有泛型方法的精确闭合实例并写回 obj；不缓存任何 obj/label/世界状态。" +
            "Gate.CanUse 假、type 为空、解析或编译失败、缓存异常均 return true 跑原体；" +
            "委托执行异常按原 Invoke 包装为 TargetInvocationException 一次、移除缓存项且绝不重跑。" +
            "Targets 为空或 Validate 失败即由既有 Gate 阻断。" +
            "未编译、未部署、未声明预计提升百分比。";

        private const int VanillaCodeSize = 135;
        private const int VanillaInstructions = 63;
        private const string SyntheticName = "LookInt_G9220_SYNTHETIC_ZZZ";

        private static readonly MethodInfo Target = AccessTools.Method(
            typeof(Scribe_Universal), "LookInt",
            new Type[] { typeof(object).MakeByRefType(), typeof(string), typeof(LookMode), typeof(Type) });

        private static readonly object Sync = new object();
        private static readonly Dictionary<DispatchKey, Func<object, string, LookMode, object>> Cache =
            new Dictionary<DispatchKey, Func<object, string, LookMode, object>>();

        private static long hits, misses, fallbacks, faults;

        private readonly struct DispatchKey : IEquatable<DispatchKey>
        {
            internal readonly string MethodName;
            internal readonly Type ElementType;

            internal DispatchKey(string methodName, Type elementType)
            {
                MethodName = methodName;
                ElementType = elementType;
            }

            public bool Equals(DispatchKey other)
            {
                return string.Equals(MethodName, other.MethodName, StringComparison.Ordinal) &&
                       ElementType == other.ElementType;
            }

            public override bool Equals(object obj)
            {
                return obj is DispatchKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((MethodName == null ? 0 : MethodName.GetHashCode()) * 397) ^
                           (ElementType == null ? 0 : ElementType.GetHashCode());
                }
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        [HarmonyPrefix]
        public static bool PrefixLookInt(ref object obj, string label, LookMode lookMode, Type type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Func<object, string, LookMode, object> invoke;
            DispatchKey key;
            try
            {
                if (!Gate.CanUse(State)) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                // 原体在 type==null 时于 MakeGenericMethod 抛 ArgumentNullException；跑原体保留该行为。
                if (type == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (type == typeof(object))
                {
                    type = typeof(string);
                    lookMode = LookMode.Value;
                }

                string methodName;
                if (lookMode == LookMode.Def) methodName = "LookInternalDef";
                else if (lookMode == LookMode.Reference) methodName = "LookInternalReference";
                else methodName = "LookInternalMisc";

                key = new DispatchKey(methodName, type);
                lock (Sync)
                {
                    if (!Cache.TryGetValue(key, out invoke))
                    {
                        misses++;
                        invoke = BuildDelegate(methodName, type);
                        if (invoke != null) Cache[key] = invoke;
                    }
                }
            }
            catch (Exception)
            {
                faults++;
                fallbacks++;
                return true;
            }

            if (invoke == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

            try
            {
                obj = invoke(obj, label, lookMode);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception ex)
            {
                // MethodBase.Invoke wraps target exceptions. Match that outward type once, never rerun
                // the original after a partially executed ref call; disable only this dispatch key.
                lock (Sync) { Cache.Remove(key); }
                faults++;
                throw new TargetInvocationException(ex);
            }
        }

        private static Func<object, string, LookMode, object> BuildDelegate(string methodName, Type type)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo open = typeof(Scribe_Universal).GetMethod(methodName, flags);
            if (open == null || !open.IsStatic || !open.IsGenericMethodDefinition) return null;
            Type[] genericArguments = open.GetGenericArguments();
            if (genericArguments.Length != 1) return null;
            if (open.ReturnType != typeof(void)) return null;
            ParameterInfo[] parameters = open.GetParameters();
            if (parameters.Length != 3 || !parameters[0].ParameterType.IsByRef ||
                parameters[0].ParameterType.GetElementType() != genericArguments[0] ||
                parameters[1].ParameterType != typeof(string) || parameters[2].ParameterType != typeof(LookMode))
                return null;

            MethodInfo closed = open.MakeGenericMethod(type);
            var value = Expression.Parameter(typeof(object), "value");
            var label = Expression.Parameter(typeof(string), "label");
            var mode = Expression.Parameter(typeof(LookMode), "lookMode");
            var local = Expression.Variable(type, "typedValue");
            // 被闭合方法返回 void：Call 只能作语句，最后回读被 ref 改写过的 local 并装箱为尾表达式。
            // 原 Convert(Call(...), object) 对 void 必抛 InvalidOperationException，且从不回读 local。
            var body = Expression.Block(
                new ParameterExpression[] { local },
                Expression.Assign(local, Expression.Convert(value, type)),
                Expression.Call(closed, local, label, mode),
                Expression.Convert(local, typeof(object)));
            return Expression.Lambda<Func<object, string, LookMode, object>>(body, value, label, mode).Compile();
        }

        public static void Clear()
        {
            lock (Sync) { Cache.Clear(); }
            hits = misses = fallbacks = faults = 0;
        }

        public static string Report()
        {
            lock (Sync)
            {
                return "G9220 命中=" + hits + " 构建=" + misses + " 回退=" + fallbacks
                       + " 故障=" + faults + " 缓存条目=" + Cache.Count
                       + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                       + " 未命中=" + ModuleProbe.MissCount(Slot) + " 槽回退=" + ModuleProbe.FallbackCount(Slot) + "]";
            }
        }

        public static string Diagnostics()
        {
            lock (Sync)
            {
                return "G9220 命中=" + hits + " 构建=" + misses + " 回退=" + fallbacks +
                       " 故障=" + faults + " 缓存条目=" + Cache.Count;
            }
        }

        // Validate：签名 + 真 IL 大小/指令数 + 三个反射锚点各一次 + 负对照。
        public static string Validate()
        {
            if (Target == null) return "G9220 Verse.Scribe_Universal::LookInt 解析不到";
            if (Target.DeclaringType != typeof(Scribe_Universal)) return "G9220声明类型漂移";
            if (!Target.IsStatic) return "G9220靶不是静态方法";
            ParameterInfo[] ps = Target.GetParameters();
            if (ps.Length != 4 || !ps[0].ParameterType.IsByRef || ps[0].ParameterType.GetElementType() != typeof(object) ||
                ps[1].ParameterType != typeof(string) || ps[2].ParameterType != typeof(LookMode) ||
                ps[3].ParameterType != typeof(Type) || Target.ReturnType != typeof(void))
                return "G9220靶签名漂移";
            if (AccessTools.Method(typeof(Scribe_Universal), SyntheticName, Type.EmptyTypes, null) != null)
                return "G9220负对照失败：合成方法名竞然解析到";

            MethodBody body = Target.GetMethodBody();
            if (body == null) return "G9220方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != VanillaCodeSize)
                return "G9220 codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + VanillaCodeSize;
            if (body.ExceptionHandlingClauses.Count != 0) return "G9220 EH 漂移";
            if (body.LocalVariables.Count != 2) return "G9220 locals 漂移";

            List<Instruction> decoded = Decode(il);
            if (decoded == null || decoded.Count != VanillaInstructions)
                return "G9220指令解码失败或指令数≠" + VanillaInstructions;
            if (CountCall(decoded, "GetMethod", "System.Type") != 1) return "G9220 Type.GetMethod 命中≠1";
            if (CountCall(decoded, "MakeGenericMethod", "System.Reflection.MethodInfo") != 1)
                return "G9220 MakeGenericMethod 命中≠1";
            if (CountCall(decoded, "Invoke", "System.Reflection.MethodBase") != 1)
                return "G9220 MethodBase.Invoke 命中≠1";
            // 三个被闭合分发方法：静态性/泛型/ref 首参/void 返回逐一硬断言，并各试编译一次委托（不调用）。
            
            string[] dispatchNames = new string[] { "LookInternalMisc", "LookInternalDef", "LookInternalReference" };
            Type[] dispatchProbes = new Type[] { typeof(string), typeof(ThingDef), typeof(Pawn) };
            for (int d = 0; d < dispatchNames.Length; d++)
            {
                MethodInfo dispatch = typeof(Scribe_Universal).GetMethod(dispatchNames[d],
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (dispatch == null) return "G9220 " + dispatchNames[d] + " 解析不到";
                if (dispatch.DeclaringType != typeof(Scribe_Universal) || !dispatch.IsStatic ||
                    !dispatch.IsGenericMethodDefinition)
                    return "G9220 " + dispatchNames[d] + " 声明/静态/泛型定义漂移";
                Type[] dispatchGeneric = dispatch.GetGenericArguments();
                if (dispatchGeneric.Length != 1) return "G9220 " + dispatchNames[d] + " 泛型参数数≠1";
                ParameterInfo[] dispatchParams = dispatch.GetParameters();
                if (dispatchParams.Length != 3 || !dispatchParams[0].ParameterType.IsByRef ||
                    dispatchParams[0].ParameterType.GetElementType() != dispatchGeneric[0] ||
                    dispatchParams[1].ParameterType != typeof(string) ||
                    dispatchParams[2].ParameterType != typeof(LookMode))
                    return "G9220 " + dispatchNames[d] + " 签名漂移";
                if (dispatch.ReturnType != typeof(void))
                    return "G9220 " + dispatchNames[d] + " 返回类型漂移，要求 void";
                try
                {
                    if (BuildDelegate(dispatchNames[d], dispatchProbes[d]) == null)
                        return "G9220 " + dispatchNames[d] + " 委托试建返回 null";
                }
                catch (Exception ex)
                {
                    return "G9220 " + dispatchNames[d] + " 委托试编译失败：" + ex.GetType().Name;
                }
            }
            return null;
        }

        private sealed class Instruction
        {
            internal OpCode Opcode;
            internal MethodBase Operand;
        }

        private static int CountCall(List<Instruction> body, string name, string declaringType)
        {
            int count = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Instruction ci = body[i];
                if (ci.Opcode != OpCodes.Call && ci.Opcode != OpCodes.Callvirt) continue;
                MethodBase m = ci.Operand;
                if (m != null && m.Name == name && m.DeclaringType != null &&
                    m.DeclaringType.FullName == declaringType) count++;
            }
            return count;
        }

        private static Dictionary<short, OpCode> BuildOpcodeTable()
        {
            var table = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)f.GetValue(null);
                short key = op.Size == 2 ? (short)(0xFE00 | ((ushort)op.Value & 0xFF)) : (short)((ushort)op.Value & 0xFF);
                table[key] = op;
            }
            return table;
        }

        private static readonly Dictionary<short, OpCode> OpcodeTable = BuildOpcodeTable();

        private static int OperandLength(OperandType type, byte[] il, int at)
        {
            switch (type)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    return n < 0 ? -1 : 4 + 4 * n;
                default: return -1;
            }
        }

        private static List<Instruction> Decode(byte[] il)
        {
            var result = new List<Instruction>();
            int i = 0;
            while (i < il.Length)
            {
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return null;
                    key = (short)(0xFE00 | il[i + 1]);
                    i += 2;
                }
                else key = (short)il[i++];

                OpCode op;
                if (!OpcodeTable.TryGetValue(key, out op)) return null;
                int len = OperandLength(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return null;
                MethodBase operand = null;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    try { operand = Target.Module.ResolveMethod(BitConverter.ToInt32(il, i)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9220", e); return null; }
                }
                i += len;
                result.Add(new Instruction { Opcode = op, Operand = operand });
            }
            return result;
        }
    }
}


// Id: G9220（号段 G9220–G9279 的首个模块；新建前 Source 下无 G9220.cs）
// ContractId: G9220.D12.3.lookint-closed-dispatch-cache.v1
// Bind: RimLean.G9220.Bind(ModuleState)
// Targets: RimLean.G9220.Targets() / [HarmonyTargetMethods]



//   -> Gate.CanUse 假/type==null/缓存构建失败/异常 ⇒ return true；缓存委托执行业务调用成功 ⇒ return false
//   -> 缓存键仅含方法名与 Type；不缓存 obj/label/LookMode 值；委托异常包装 TargetInvocationException、
//      移除该键且不重跑，后续该键回退原体
// Validate: RimLean.G9220.Validate() —— 签名/codeSize/指令数/EH/locals/GetMethod/MakeGenericMethod/Invoke/负对照
// Clear/Diagnostics: RimLean.G9220.Clear() / Diagnostics()


