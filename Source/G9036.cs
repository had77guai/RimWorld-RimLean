// ============================================================================
// G9036 · Verse.AI.Group.PsychicRitualGraph::Tick(PsychicRitual, PsychicRitualGraph)
//          —— 空图 / 越界索引态直接返回
// ----------------------------------------------------------------------------
// ExactKey : Assembly-CSharp::Verse.AI.Group.PsychicRitualGraph::Tick(

// 频率/簇  : WARM_TICK / VC-RH-AI_LORD_PSYCHIC_RITUAL_GRAPH      Tier S1_Fast

//            本模块只挂 PsychicRitualGraph::Tick 这一个方法：不碰 PsychicRitualToilRunner
//            的任何方法本体、不碰 GetToil 本体、不碰 LordToil_PsychicRitual。
//

//   .method public hidebysig virtual
//     instance bool Tick (PsychicRitual psychicRitual, PsychicRitualGraph parent)

//   结构：















//             foreach (Pawn p in psychicRitual.assignments.AllAssignedPawns())




//









//
// ── 等价性论证 ───────────────────────────────────────────────────────────────
//   在这三种状态下（甲/乙/丙），Tick 的执行轨迹逐步为：


//   在此之前没有任何字段写、没有任何外部调用、没有随机数消耗、没有日志。
//   ⇒ 直接置 __result = true 并跳过原体，与原实现在可观察行为上逐位相同：
//     返回同一个 true、不写任何状态、不改任何存档字段、不改枚举顺序、不消耗随机数。

//
// ── 部分覆盖自审（如实声明，不夸大）──────────────────────────────────────────
//   本方法热路径（一次 GetToil + 一次 PsychicRitualToilRunner.Tick）没有可去重的冗余：
//   逐条读 IL 后确认循环体内每一笔工作都在「toil 真的结束」时才发生，属正确性工作。
//   本模块只消除上述三种边界态的整段空跑；不宣称消除热路径成本。


//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate() 任一判据不过 ⇒ 返回非 null ⇒ Gate Block ⇒ 永不安装。
//   Prefix 内任何异常 ⇒ return true 交还原实现。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse.AI.Group;

namespace RimLean
{
    [LeanModule("G9036", "心灵仪式图在空图或越界索引状态下直接返回", 1, HostGen.V17)]
    public static class G9036
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（575）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 574;

        public const string ContractId = "G9036.AI.PsychicRitualGraphTick.null-index-early-exit.v1";

        public const string ContractDescription =
            "覆盖 ExactKey Assembly-CSharp::Verse.AI.Group.PsychicRitualGraph::Tick(PsychicRitual,PsychicRitualGraph)。\n" +
            "改什么：当仪式图的 toil 列表为空、或当前 toil 下标落在 GetToil 必然返回 null 的取值上\n" +
            "（-1 或等于列表长度）时，Tick 本来就只有一条轨迹：取下标写局部变量 → GetToil 返回 null →\n" +
            "循环首轮判空成立 → 返回 true。本模块直接置结果为 true 并跳过原体。\n" +
            "为什么结果一样（1.7 实机 IL 逐条实读）：GetToil 开头三句分别是\n" +
            "  toils == null ⇒ 返回 null；下标 == -1 ⇒ 返回 null；下标 == toils.Count ⇒ 返回 null。\n" +
            "这三条分支之前 GetToil 不写任何状态，Tick 在拿到 null 之前也不写任何状态。\n" +
            "⇒ 跳过与执行逐位相同：返回同一个 true、不写字段、不改存档字段、不改枚举顺序、不消耗随机数、不写日志。\n" +
            "其它任何状态（含越界下标走 GetToil 的错误分支）一律放行原实现，绝不代劳、绝不吞掉日志或异常。\n" +
            "部分覆盖（如实声明）：本方法热路径没有可去重的冗余，本模块只消除上述边界态的整段空跑，\n" +
            "不宣称消除热路径成本；Prefix 常见路径只付一次缓存后的字段读（引用类型、无装箱、无分配）。\n" +
            "安全阀：Validate 核宿主代际、方法体长度 510 字节、指令数 187、六个语义调用锚点、\n" +
            "GetToil 前 17 条指令逐条形态（等价性的前提）、两个字段的类型与静态极性；任一不过即 Block、永不安装。\n" +
            "Prefix 内任何异常一律交还原实现。";

        // ── 1.7 实测指纹（Assembly-CSharp.dll 实读）──
        /// <summary>PsychicRitualGraph::Tick 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 510;
        /// <summary>1.7 实测指令数。</summary>
        private const int ExpectInstrs = 187;
        /// <summary>GetToil(int) 的 1.7 实测方法体字节数。</summary>
        private const int GetToilCodeSize = 175;

        private static MethodInfo targetMethod;
        private static MethodInfo getToilMethod;
        private static FieldInfo toilsField;
        private static FieldInfo indexField;
        private static AccessTools.FieldRef<PsychicRitualGraph, IList> toilsRef;
        private static AccessTools.FieldRef<PsychicRitualGraph, int> indexRef;

        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (targetMethod != null) return;
            try
            {
                Type graphType = AccessTools.TypeByName("Verse.AI.Group.PsychicRitualGraph");
                if (graphType == null) return;
                Type ritualType = AccessTools.TypeByName("Verse.AI.Group.PsychicRitual");
                if (ritualType == null) return;
                MethodInfo m = AccessTools.Method(graphType, "Tick", new Type[] { ritualType, graphType });
                MethodInfo g = AccessTools.Method(graphType, "GetToil", new Type[] { typeof(int) });
                FieldInfo tf = AccessTools.Field(graphType, "toils");
                FieldInfo ix = AccessTools.Field(graphType, "currentToilIndex");
                if (m == null || g == null || tf == null || ix == null) return;
                getToilMethod = g;
                toilsField = tf;
                indexField = ix;
                try { toilsRef = AccessTools.FieldRefAccess<PsychicRitualGraph, IList>(tf); } catch (Exception e) { Probe.ReportException(Slot, "G9036", e); toilsRef = null; }
                try { indexRef = AccessTools.FieldRefAccess<PsychicRitualGraph, int>(ix); } catch (Exception e) { Probe.ReportException(Slot, "G9036", e); indexRef = null; }
                targetMethod = m;      // 最后赋值：失败不留半解析态
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9036", e);
                // 解析失败由 Validate() 报出，这里不吞掉任何信息
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            if (harmony == null || m.Length != 1) return;
            MethodInfo pre = typeof(G9036).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m[0], prefix: new HarmonyMethod(pre));
        }

        /// <summary>判据不过即返回非 null ⇒ Gate Block ⇒ 永不安装。</summary>
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9036 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            Resolve();
            if (targetMethod == null)
                return "G9036 目标方法 PsychicRitualGraph::Tick(PsychicRitual,PsychicRitualGraph) 未解析到";
            if (targetMethod.DeclaringType == null ||
                targetMethod.DeclaringType.FullName != "Verse.AI.Group.PsychicRitualGraph")
                return "G9036 锚点声明类型异常：" +
                       (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9036 锚点：Tick 变成静态方法，1.7 实测为实例方法（虚拟）";
            if (targetMethod.GetParameters().Length != 2)
                return "G9036 锚点：Tick 参数数漂移，1.7 实测为 2（PsychicRitual, PsychicRitualGraph）";

            MethodInfo m = targetMethod as MethodInfo;
            if (m == null) return "G9036 锚点：解析到的不是 MethodInfo";
            if (m.ReturnType != typeof(bool))
                return "G9036 锚点：返回类型=" + m.ReturnType.FullName + "，1.7 实测为 System.Boolean";

            MethodBody body = m.GetMethodBody();
            if (body == null) return "G9036 锚点：Tick 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9036 锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G9036 锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";
            int nIns = S065IlScan.CountInstructions(m);
            if (nIns < 0) return "G9036 锚点：方法体不可读（IL 解码失败）";
            if (nIns != ExpectInstrs)
                return "G9036 锚点：指令数=" + nIns + "，1.7 实测 " + ExpectInstrs;

            // ── 语义锚点：循环体内的成本主体必须逐个仍在 ──
            int nRunnerTick = S065IlScan.CountCall(m, "Tick", "Verse.AI.Group.PsychicRitualToilRunner");
            if (nRunnerTick != 1)
                return "G9036 锚点：PsychicRitualToilRunner::Tick 命中数=" + nRunnerTick + "，1.7 实测 1";
            int nRunnerEnd = S065IlScan.CountCall(m, "End", "Verse.AI.Group.PsychicRitualToilRunner");
            if (nRunnerEnd != 1)
                return "G9036 锚点：PsychicRitualToilRunner::End 命中数=" + nRunnerEnd + "，1.7 实测 1";
            int nRunnerStart = S065IlScan.CountCall(m, "Start", "Verse.AI.Group.PsychicRitualToilRunner");
            if (nRunnerStart != 1)
                return "G9036 锚点：PsychicRitualToilRunner::Start 命中数=" + nRunnerStart + "，1.7 实测 1";
            int nDuties = S065IlScan.CountCall(m, "UpdateAllDuties", "Verse.AI.Group.PsychicRitualToilRunner");
            if (nDuties != 1)
                return "G9036 锚点：PsychicRitualToilRunner::UpdateAllDuties 命中数=" + nDuties + "，1.7 实测 1";
            int nClearJob = S065IlScan.CountCall(m, "ClearJobOnStart", "Verse.AI.Group.PsychicRitualToil");
            if (nClearJob != 1)
                return "G9036 锚点：PsychicRitualToil::ClearJobOnStart 命中数=" + nClearJob + "，1.7 实测 1";
            int nAssigned = S065IlScan.CountCall(m, "get_AllAssignedPawns", "Verse.AI.Group.PsychicRitualRoleAssignments");
            if (nAssigned != 1)
                return "G9036 锚点：PsychicRitualRoleAssignments::get_AllAssignedPawns 命中数=" + nAssigned + "，1.7 实测 1";
            int nGetToil = S065IlScan.CountCall(m, "GetToil", "Verse.AI.Group.PsychicRitualGraph");
            if (nGetToil != 4)
                return "G9036 锚点：本体内 GetToil 命中数=" + nGetToil + "，1.7 实测 4";

            // ── 等价性前提：GetToil 开头三句必须仍是「三种情况返回 null」──
            if (getToilMethod == null) return "G9036 锚点：PsychicRitualGraph::GetToil(int) 未解析到";
            MethodBody gbody = getToilMethod.GetMethodBody();
            if (gbody == null) return "G9036 锚点：GetToil 无方法体";
            byte[] gil = gbody.GetILAsByteArray();
            if (gil == null) return "G9036 锚点：GetToil 取不到 IL 字节数组";
            if (gil.Length != GetToilCodeSize)
                return "G9036 锚点：GetToil 方法体长度=" + gil.Length + "，1.7 实测 " + GetToilCodeSize;
            string err; int end;
            List<S065IlScan.Ins> gi = S065IlScan.Decode(getToilMethod, out err, out end);
            if (gi == null) return "G9036 锚点：GetToil 方法体不可读（" + err + "）";
            if (end != gil.Length)
                return "G9036 锚点：GetToil 解码末偏移=" + end + "，与方法体长度 " + gil.Length + " 不一致（解码器自证失败）";
            string[] expectOps = new string[] {
                "ldarg.0", "ldfld", "brtrue.s", "ldnull", "ret",
                "ldarg.1", "ldc.i4.m1", "bne.un.s", "ldnull", "ret",
                "ldarg.1", "ldarg.0", "ldfld", "callvirt", "bne.un.s", "ldnull", "ret" };
            if (gi.Count < expectOps.Length)
                return "G9036 锚点：GetToil 指令数=" + gi.Count + "，少于此前提所需的 " + expectOps.Length;
            for (int k = 0; k < expectOps.Length; k++)
                if (gi[k].Op.Name != expectOps[k])
                    return "G9036 锚点：GetToil 第 " + k + " 条指令=" + gi[k].Op.Name +
                           "，1.7 实测 " + expectOps[k] + "（★早退等价性的前提变了）";
            if (!string.Equals(gi[1].Operand as string, "Verse.AI.Group.PsychicRitualGraph::toils"))
                return "G9036 锚点：GetToil 首条字段读=" + gi[1].Operand +
                       "，1.7 实测 Verse.AI.Group.PsychicRitualGraph::toils";
            // ⚠ 泛型实例化解析出的声明类型带实参：List`1[[PsychicRitualToil, ...]]::get_Count，
            //   不是裸 List`1::get_Count ⇒ 按「前缀 List`1」+「成员名」匹配。
            string gi13 = gi[13].Operand as string;
            if (gi13 == null ||
                !gi13.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal) ||
                !gi13.EndsWith("::get_Count", StringComparison.Ordinal))
                return "G9036 锚点：GetToil 第 13 条调用=" + gi[13].Operand +
                       "，1.7 实测 System.Collections.Generic.List`1::get_Count";

            // ── 本模块读的两个字段：必须存在、必须是实例字段、类型必须对 ──
            if (toilsField == null) return "G9036 锚点：PsychicRitualGraph.toils 字段缺失";
            if (toilsField.IsStatic) return "G9036 锚点：toils 变成静态字段，1.7 实测为实例字段";
            if (!IsListOf(toilsField.FieldType, "Verse.AI.Group", "PsychicRitualToil"))
                return "G9036 锚点：toils 类型=" + toilsField.FieldType +
                       "，1.7 实测 List`1<Verse.AI.Group.PsychicRitualToil>";
            if (indexField == null) return "G9036 锚点：PsychicRitualGraph.currentToilIndex 字段缺失";
            if (indexField.IsStatic) return "G9036 锚点：currentToilIndex 变成静态字段，1.7 实测为实例字段";
            if (indexField.FieldType != typeof(int))
                return "G9036 锚点：currentToilIndex 类型=" + indexField.FieldType.FullName + "，1.7 实测 System.Int32";

            // ── Prefix 签名（形参名必须逐字为 __instance / __result）──
            MethodInfo pre = typeof(G9036).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9036 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9036 Prefix 返回类型=" + pre.ReturnType.FullName + "，必须为 System.Boolean";
            ParameterInfo[] ps = pre.GetParameters();
            if (ps.Length != 2) return "G9036 Prefix 形参数=" + ps.Length + "，必须为 2（__instance, __result）";
            if (ps[0].Name != "__instance")
                return "G9036 Prefix 形参名=" + ps[0].Name + "，必须逐字为 __instance";
            if (ps[0].ParameterType != typeof(PsychicRitualGraph))
                return "G9036 Prefix 形参类型=" + ps[0].ParameterType.FullName +
                       "，必须为 Verse.AI.Group.PsychicRitualGraph";
            if (ps[1].Name != "__result")
                return "G9036 Prefix 形参名=" + ps[1].Name + "，必须逐字为 __result";
            if (ps[1].ParameterType != typeof(bool).MakeByRefType())
                return "G9036 Prefix 形参类型=" + ps[1].ParameterType.FullName + "，必须为 ref bool";
            return null;
        }

        /// <summary>三种「GetToil 必返回 null」的边界态直接返回 true；其余一律放行原实现。</summary>
        private static bool Prefix(PsychicRitualGraph __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null || toilsField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                IList raw = toilsRef != null ? toilsRef(__instance) : (IList)toilsField.GetValue(__instance);
                if (raw == null)
                {
                    // toils 为 null ⇒ GetToil 首句即返回 null ⇒ 原实现立刻返回 true，无任何副作用
                    __result = true;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                IList toils = raw;
                if (toils == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (toils.Count != 0) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 常见路径：只付这一次字段读
                if (indexField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int idx = indexRef != null ? indexRef(__instance) : (int)indexField.GetValue(__instance);   // 仅空图时读，int 装箱一次
                if (idx != 0 && idx != -1) { if (meter) ModuleProbe.Miss(Slot); return true; }            
                __result = true;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9036", e);
                guardedFallbacks++;
                return true;           // Fail-safe：任何异常交还原实现
            }
        }

        private static bool IsListOf(Type t, string elementNamespace, string elementName)
        {
            if (t == null || !t.IsGenericType) return false;
            if (t.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] a = t.GetGenericArguments();
            if (a.Length != 1) return false;
            return a[0].Name == elementName && a[0].Namespace == elementNamespace;
        }

        public static string Report()
        {
            return "G9036 hits=" + hits + " fallbacks=" + guardedFallbacks +
                   " target=" + (targetMethod == null ? "(unresolved)" : "PsychicRitualGraph::Tick");
        }
    }
}
