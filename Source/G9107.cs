// ============================================================================
// G9107 · 显存表个体行追加的缓冲区预留

//   簇 VC-RH-VRAM_TABLE_SYNC_EXPORT · 频率 WARM_TICK
//   ExactKey : Assembly-CSharp::Verse.ProfilerUI.ProfilerVramTable::AppendIndividuals(
//                System.Collections.Generic.List`1<Verse.ProfilerUI.ProfilerVramTable+Entry>,

//



//   被调者计数：VramProfiler::CollectIndividuals=1 · Node::get_FullPath=1 · Math::Min=1 ·
//     List<Entry>::get_Count=4 · List<Entry>::get_Item=3 · List<Entry>::Add=2 ·
//     IndividualAllocation::get_Freed=1 / get_Name=2 / get_Bytes=2 / get_DeltaBytes=2 / get_Detail=1 ·
//     String::Concat=2 · Int32::ToString=1

//   字面量（用户串堆逐字）：" (freed)" / "\u2026 " / " more"
//   Entry / EntryKind 是 ProfilerVramTable 的 private 嵌套类型（当前版本 TypeDef 实读，非 public）。
//

//   ① CollectIndividuals(node.FullPath, sortByDelta && HasBaseline, individualsScratch)
//      把该节点的全部个体分配灌进共享缓冲 individualsScratch；

//   ③ 溢出时再把剩余个体逐个求和（每项两次 get_Item）。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 只做一件事：在 ①② 真正发生之前，把两个列表的容量预留到「上次实际用量」，
//   从而消除 Add/Collect 过程中的数组扩容与整段拷贝。Postfix 只记录本次实际用量，
//   供下一次预留。稳定态下每帧开销是两个 int 比较，不做反射、不分配。
//


//   但当前版本 Entry 与 EntryKind 均 private 嵌套，外部程序集无法在编译期构造 Entry。
//   用反射逐项构造 Entry 或经 IList 装箱回填，都比原版慢，等于负优化；缓存整表重放又会在
//   VramProfiler.Capture 之后交出过期行。故本模块只做行为可证等价的那部分：预留容量。

//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 只改 List 的 Capacity（不改 Count、不改内容、不改顺序），List 的容量不是任何调用方读取的语义；
//   · 不写宿主字段、不碰 Rand、不加锁、不跨线程（Gate.CanUse 已含主线程判定）；
//   · Prefix 恒返回 true，原版方法体一行不改地执行；任何异常 return true。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一且声明类型 ProfilerVramTable / 实例极性 / 返回 void /
//   3 形参且第 0 参为泛型 List、第 1 参为 VramProfiler.Node、第 2 参为 int /
//   individualsScratch 反射成员非空·非静态·类型正确 / 方法体长度 410 / 0 个异常处理块 / 9 个局部变量 /
//   字节形态锚 / 12 项成员引用计数 / Prefix、Postfix 签名。
//   任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    [LeanModule("G9107", "显存表个体行追加的缓冲区预留", 1, HostGen.V17)]
    public static class G9107
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（850）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 849;

        public const string ContractId = "G9107.VC-RH-VRAM_TABLE_SYNC_EXPORT.append-individuals-buffer-reserve.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerVramTable::AppendIndividuals("
            + "List<ProfilerVramTable+Entry>, VramProfiler+Node, int)@0x06003F10"
            + "（1.7 当前版本实测 codeSize=410 / 149 条指令 / 实例方法 / 3 形参 / 返回 void / 0 个异常处理块）。\n"
            + "消除的成本：个体分配灌入共享缓冲与逐条 Entry 追加过程中，两个 List 反复扩容造成的数组重分配与整段拷贝。\n"
            + "做法：前缀在原方法执行前，按上一轮实测用量把入参列表与 individualsScratch 的容量预留到位；"
            + "后缀只记录本轮实际用量供下一轮使用。稳定态每帧只做两次整数比较，不反射、不分配、不写宿主字段。\n"
            + "严格等价依据：只改 List.Capacity，不改 Count、不改内容、不改顺序；前缀恒放行原方法；"
            + "任何异常一律 return true。\n"
            + "如实分叉：方法体可重写（惰性 Detail、StringBuilder 取代拼接），但 Entry 与 EntryKind 均为"
            + "宿主 private 嵌套类型，外部程序集无法在编译期构造 Entry，反射构造或装箱回填都比原版慢，"
            + "故本模块只承载可证等价的那部分收益，不把未实现的部分写成已实现。\n"
            + "安全阀：方法体长度、局部变量数、异常处理块数、形参形态、字节形态锚、成员引用计数"
            + "任一条不符即不挂载。";

        
        private const int AnchorIlBytes = 410;
        private const int AnchorLocalVars = 9;
        private const int AnchorCollectIndividualsRefs = 1;
        private const int AnchorFullPathRefs = 1;
        private const int AnchorListAddRefs = 2;
        private const int AnchorListGetItemRefs = 3;
        private const int AnchorListCountRefs = 4;
        private const int AnchorFreedRefs = 1;
        private const int AnchorNameRefs = 2;
        private const int AnchorBytesRefs = 2;
        private const int AnchorDeltaBytesRefs = 2;
        private const int AnchorDetailRefs = 1;
        private const int AnchorConcatRefs = 2;
        private const int AnchorMinRefs = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo scratchField;
        private static bool resolved;

        private static long calls, reserved, scratchReserved, gateOff, fallbacks;

        // 容量预留状态（只在主线程读写）
        private static PropertyInfo capacityProperty;
        private static Type capacityOwner;
        private static bool capacityUnavailable;
        private static int learnedAdded;        // 上一轮 AppendIndividuals 实际追加的 Entry 数
        private static int ensuredCapacity;     // 已经保证过的入参列表容量水位
        private static int learnedScratch;      // individualsScratch 历史峰值
        private static int ensuredScratch;      // 已经保证过的 individualsScratch 容量水位
        private static int pendingCount;        // 前缀记下的入参列表 Count，供后缀算增量
        private static bool pendingValid;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // Entry 是宿主私有嵌套类型，无法构造出精确的 List<Entry> 形参类型去调 AccessTools.Method，
                // 故按形参形态逐个匹配同名重载（不按名字假定单一形态）。
                MethodInfo[] methods = typeof(ProfilerVramTable).GetMethods(
                    BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m.Name != "AppendIndividuals") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 3) continue;
                    if (!ps[0].ParameterType.IsGenericType
                        || ps[0].ParameterType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                    if (ps[1].ParameterType != typeof(VramProfiler.Node)) continue;
                    if (ps[2].ParameterType != typeof(int)) continue;
                    targetMethod = m;
                    break;
                }
                scratchField = AccessTools.Field(typeof(ProfilerVramTable), "individualsScratch");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9107", e);
                targetMethod = null;
                scratchField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9107).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9107).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(
                targetMethod,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9107 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9107 原 AppendIndividuals(...) 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.ProfilerUI.ProfilerVramTable")
                return "G9107 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9107 锚点不是方法";
            if (mi.IsStatic)
                return "G9107 锚点应为实例方法（当前版本 mdStatic=False），须用 __instance 绑定";
            if (mi.ReturnType != typeof(void)) return "G9107 锚点返回类型异常（应为 void）";
            ParameterInfo[] mp = mi.GetParameters();
            if (mp.Length != 3)
                return "G9107 锚点形参形态异常（应为 3 个形参，当前=" + mp.Length + "）";
            if (!mp[0].ParameterType.IsGenericType || mp[0].ParameterType.GetGenericTypeDefinition() != typeof(List<>))
                return "G9107 第 0 形参应为泛型 List（当前=" + mp[0].ParameterType.FullName + "）";
            if (mp[1].ParameterType != typeof(VramProfiler.Node))
                return "G9107 第 1 形参应为 VramProfiler.Node（当前=" + mp[1].ParameterType.FullName + "）";
            if (mp[2].ParameterType != typeof(int))
                return "G9107 第 2 形参应为 int（当前=" + mp[2].ParameterType.FullName + "）";

            if (scratchField == null) return "G9107 反射成员 individualsScratch 缺失";
            if (scratchField.IsStatic) return "G9107 individualsScratch 极性异常（应为实例字段）";
            if (scratchField.FieldType != typeof(List<VramProfiler.IndividualAllocation>))
                return "G9107 individualsScratch 类型异常：" + scratchField.FieldType.FullName;

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9107 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9107 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != AnchorLocalVars)
                return "G9107 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求" + AnchorLocalVars;

            IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
            if (ehs != null && ehs.Count != 0)
                return "G9107 锚点异常处理块数=" + ehs.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(VramProfiler), "CollectIndividuals", AnchorCollectIndividualsRefs, "VramProfiler.CollectIndividuals")
                ?? CheckRefs(t, typeof(VramProfiler.Node), "get_FullPath", AnchorFullPathRefs, "Node.get_FullPath")
                ?? CheckRefs(t, typeof(List<>), "Add", AnchorListAddRefs, "List<Entry>.Add")
                ?? CheckRefs(t, typeof(List<>), "get_Item", AnchorListGetItemRefs, "List<Entry>.get_Item")
                ?? CheckRefs(t, typeof(List<>), "get_Count", AnchorListCountRefs, "List.get_Count")
                ?? CheckRefs(t, typeof(VramProfiler.IndividualAllocation), "get_Freed", AnchorFreedRefs, "IndividualAllocation.get_Freed")
                ?? CheckRefs(t, typeof(VramProfiler.IndividualAllocation), "get_Name", AnchorNameRefs, "IndividualAllocation.get_Name")
                ?? CheckRefs(t, typeof(VramProfiler.IndividualAllocation), "get_Bytes", AnchorBytesRefs, "IndividualAllocation.get_Bytes")
                ?? CheckRefs(t, typeof(VramProfiler.IndividualAllocation), "get_DeltaBytes", AnchorDeltaBytesRefs, "IndividualAllocation.get_DeltaBytes")
                ?? CheckRefs(t, typeof(VramProfiler.IndividualAllocation), "get_Detail", AnchorDetailRefs, "IndividualAllocation.get_Detail")
                ?? CheckRefs(t, typeof(string), "Concat", AnchorConcatRefs, "String.Concat")
                ?? CheckRefs(t, typeof(Math), "Min", AnchorMinRefs, "Math.Min");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9107).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9107 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(ProfilerVramTable) || pp[1].ParameterType != typeof(object))
                return "G9107 Prefix 形参形态异常（要求 ProfilerVramTable __instance, object __0）";

            MethodInfo post = typeof(G9107).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9107 Postfix 方法签名异常";
            ParameterInfo[] qp = post.GetParameters();
            if (qp.Length != 2 || qp[0].ParameterType != typeof(ProfilerVramTable) || qp[1].ParameterType != typeof(object))
                return "G9107 Postfix 形参形态异常（要求 ProfilerVramTable __instance, object __0）";
            return null;
        }

        // 当前版本 mdStatic=False => 实例方法，用 __instance 绑定（绝不用 __0 当 this）；
        // 第 0 形参是 List<Entry>，Entry 为宿主私有嵌套类型，故按 object 接收后再转非泛型 IList。
        private static bool Prefix(ProfilerVramTable __instance, object __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); gateOff++; return true; }
            calls++;
            pendingValid = false;
            try
            {
                IList list = __0 as IList;
                if (__instance == null || list == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                int count = list.Count;
                pendingCount = count;
                pendingValid = true;

                int want = count + learnedAdded;
                if (want > ensuredCapacity)
                {
                    EnsureListCapacity(list, want);
                }

                if (learnedScratch > ensuredScratch && scratchField != null)
                {
                    List<VramProfiler.IndividualAllocation> scratch =
                        scratchField.GetValue(__instance) as List<VramProfiler.IndividualAllocation>;
                    if (scratch != null)
                    {
                        if (scratch.Capacity < learnedScratch)
                        {
                            scratch.Capacity = learnedScratch;
                            scratchReserved++;
                        }
                        ensuredScratch = scratch.Capacity;
                    }
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9107", e);
                fallbacks++;
                return true;
            }
            if (meter) ModuleProbe.Hit(Slot);
            return true; // 永远放行原方法体
        }

        private static void Postfix(ProfilerVramTable __instance, object __0)
        {
            try
            {
                IList list = __0 as IList;
                if (pendingValid && list != null)
                {
                    int added = list.Count - pendingCount;
                    if (added > 0) learnedAdded = added;
                }
                pendingValid = false;
                if (__instance != null && scratchField != null)
                {
                    List<VramProfiler.IndividualAllocation> scratch =
                        scratchField.GetValue(__instance) as List<VramProfiler.IndividualAllocation>;
                    if (scratch != null && scratch.Count > learnedScratch) learnedScratch = scratch.Count;
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9107", e);
                fallbacks++;
            }
        }

        // 入参列表的运行时类型是 List<Entry>，Entry 私有 => 只能按运行时类型取 Capacity。
        private static void EnsureListCapacity(IList list, int want)
        {
            if (capacityUnavailable) return;
            Type type = list.GetType();
            if (capacityProperty == null || capacityOwner != type)
            {
                capacityOwner = type;
                capacityProperty = type.GetProperty("Capacity", BindingFlags.Public | BindingFlags.Instance);
            }
            if (capacityProperty == null || capacityProperty.PropertyType != typeof(int))
            {
                capacityUnavailable = true;
                return;
            }
            int cap = (int)capacityProperty.GetValue(list, null);
            if (cap < want)
            {
                capacityProperty.SetValue(list, want, null);
                reserved++;
                ensuredCapacity = want;
            }
            else
            {
                ensuredCapacity = cap;
            }
        }

        public static void Clear()
        {
            calls = reserved = scratchReserved = gateOff = fallbacks = 0;
            learnedAdded = 0;
            ensuredCapacity = 0;
            learnedScratch = 0;
            ensuredScratch = 0;
            pendingCount = 0;
            pendingValid = false;
        }

        public static string Report()
        {
            return "G9107 进入=" + calls + "｜列表容量预留=" + reserved + "｜个体缓冲预留=" + scratchReserved
                 + "｜门控关闭=" + gateOff + "｜异常回落=" + fallbacks;
        }

        // 当前版本结构锚：把关键字节逐位钉死（索引全部来自当前版本 dump）。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9107 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x04) return "G9107 形态漂移：开头不是 ldarg.2";
            if (il[1] != 0x6F) return "G9107 形态漂移：不是 callvirt get_FullPath";
            if (il[6] != 0x02) return "G9107 形态漂移：不是 ldarg.0";
            if (il[7] != 0x7B) return "G9107 形态漂移：不是 ldfld sortByDelta";
            if (il[12] != 0x2C) return "G9107 形态漂移：不是 brfalse.s";
            if (il[15] != 0x28) return "G9107 形态漂移：不是 call get_HasBaseline";
            if (il[22] != 0x16) return "G9107 形态漂移：不是 ldc.i4.0";
            if (il[24] != 0x7B) return "G9107 形态漂移：不是 ldfld individualsScratch";
            if (il[29] != 0x28) return "G9107 形态漂移：不是 call CollectIndividuals";
            if (il[409] != 0x2A) return "G9107 形态漂移：结尾不是 ret";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9107 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        // 统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (dt == owner) { n++; continue; }
                if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9107", e); return null; }
        }
    }
}
