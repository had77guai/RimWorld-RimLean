// ============================================================================
// G9105 · 商队移动速度求和去掉泛型数学分派


//   ExactKey: Assembly-CSharp::RimWorld.Planet.CaravanTicksPerMoveUtility::

//


//   形参（Param 表逐字）：pawns(List<Pawn>) · massUsage(float) · massCapacity(float)
//                        · isShuttle(bool) · explanation(StringBuilder)



//   静态草稿表 caravanAnimalSpeedFactors：本方法内 12 处访问
//     （全程序集消费者普查：只有本方法读写它，另仅 .cctor 里 1 处初始化，无第三方消费者）



//


//     本机 System.Linq.dll 实读：



//         命中则 Sum(span) 再除以 span.Length；未命中才走 GetEnumerator + 装箱的慢路径。

//         source.GetType() == typeof(List<TSource>) ？ 是则 CollectionsMarshal.AsSpan(...) ⇒ 返回 true。
//     ⇒ 本调用点的实参正是 List<float>（静态草稿表的精确类型，无子类），快路径必然命中，

//   ✔ 仍然成立的成本（同一份实读）：

//       bitcast 到 long/int 走向量化），float 累加成 double 走标量泛型循环：
//       INumberBase<double>::get_Zero → 逐元素 INumberBase<double>::CreateChecked<float>
//       → IAdditionOperators<double,double,double>::op_CheckedAddition；
//       收尾再 CreateChecked<double>(int) 与 IDivisionOperators::op_Division。
//     即：每一次求平均值都要付「span 适配的两次类型比较」+「逐元素的泛型数学分派」。
//   · 另一处 Any 也不是成本，本模块不动它（如实声明，不凑数）：实测实读
//     GenCollection.Any<T>(List<T>) 的方法体只有

//     也就是 list.Count > 0，本身不分配、不建委托、不建枚举器。
//
// ── 机制（转译器：一处栈形状守恒的原地替换）──────────────────────────────────
//     call System.Linq.Enumerable::Average  ->  call G9105.AverageDirect(List<float>)
//   栈效果完全相同（弹出 1 个 List<float>、压入 1 个 float）；不增删指令、不搬 Label、
//   不改任何跳转目标，原控制流与两处回边原样保留。
//
// ── 严格等价性论证（对照的就是当前程序集那条 span 快路径，不是记忆里的旧实现）─────────────
//   1 累加起点：快路径的 Sum 从 INumberBase<double>.Zero（+0.0）起累，不是从首元素起。

//   2 计数与除法：快路径除以 CreateChecked<double>(span.Length)，本模块除以 (double)Count，
//     两者都是「int 长度转 double 后做 double 除法」，最后一次 conv.r4 也一致 ⇒ 逐位相同。
//   3 长度取值：循环前取一次 Count，循环体内只读元素、不调任何用户代码，列表不可能在循环中变化
//     （单线程主线程），与 span 快路径的「长度快照」语义一致。

//   5 其余指令逐条未改：分支、回边、字符串常量、字段读写次序全部原样。
//   6 主线程执行；无 Rand 调用点；不写存档、不写宿主字段；不新增跨调用状态。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 只去掉求平均值这一处的 span 适配与泛型数学分派；其余业务调用与全部分支一字未动
//     （部分覆盖，不夸大，也不声称消除了任何堆分配）。
//   · 模块未启用时 AverageDirect 直接转调原方法，行为与原版完全一致。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一 / 声明类型 / 静态极性 / 返回类型 / 五个形参逐字 /

//     局部变量数 / 异常处理块数 / Transpiler 签名；另带负对照。
//   任一条不符 ⇒ 整模块不挂载（fail-closed）。转译器整体 try/catch：锚点不符即整段放行（绝不半改）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9105", "商队移动速度求和去掉泛型数学分派", 1, HostGen.V17)]
    public static class G9105
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=模块清单行号（580）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 579;

        public const string ContractId = "G9105.VC-RH-TRANSPORT_GRAVSHIP_CARAVAN_NAV.average-direct-sum.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.Planet.CaravanTicksPerMoveUtility::"
            + "GetTicksPerMove(List<Pawn>,float,float,bool,StringBuilder)@0x0600E28C"
            + "（1.7 实测：静态方法 / codeSize=1014 / 319 条指令 / 2 个异常处理块）。"
            + "成本依据（实测实读，非转述）：求骑乘动物速度平均值时，运行时先做 span 适配的两次类型比较，"
            + "再走泛型数学循环（逐元素 CreateChecked + op_CheckedAddition）与 IDivisionOperators 除法；"
            + "实测该路径对 List<float> 命中 span 快路径，不装箱、不建枚举器。"
            + "做法：转译器做一处栈形状守恒的原地替换，把求平均值换成直接累加"
            + "（同一起点 +0.0、同一顺序、同 double、同样的 long 语义、同一次窄化转换）。"
            + "行为严格等价依据：累加起点与顺序逐条对齐快路径；长度快照语义一致；null 与空序列一律转调"
            + "原方法，异常类型与报文由原实现产生；其余指令逐条未改；主线程、无 Rand、不写存档。"
            + "安全阀：模块未启用、成员缺失、Validate 未过、转译锚点不符或任何异常 => 走原生路径。"
            + "触发条件：商队每 tick 计算移动耗时（WARM_TICK）。";

        // ── 实测锚点常数（2026-12-14 对 Assembly-CSharp.dll 只读实算）──────────
        private const int TargetCodeSize = 1014;
        private const int TargetInsns = 319;
        private const int TargetLocals = 16;
        private const int TargetEhClauses = 2;
        private const int TargetRet = 3;
        private const int TargetCalls = 67;
        private const int TargetCallvirts = 30;
        private const int TargetLdsflds = 14;
        private const int TargetScratchFieldAccesses = 12;
        private const int TargetAnyCalls = 1;
        private const int TargetAverageCalls = 1;
        private const int TargetAnyCallOffset = 11;
        private const int TargetAverageCallOffset = 295;

        private static Type utilityType;
        private static MethodInfo targetMethod;
        private static MethodInfo averageDirectMethod;
        private static bool resolved;

        // ── 真实运行时读数（Report）──
        private static long transpiled;
        private static long transpileFallbacks;
        private static long averageDirect;
        private static long averageFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open
            try
            {
                utilityType = AccessTools.TypeByName("RimWorld.Planet.CaravanTicksPerMoveUtility");
                if (utilityType == null) return;
                targetMethod = AccessTools.Method(utilityType, "GetTicksPerMove",
                    new[] { typeof(List<Pawn>), typeof(float), typeof(float), typeof(bool), typeof(StringBuilder) });
                averageDirectMethod = AccessTools.Method(typeof(G9105), "AverageDirect", new[] { typeof(List<float>) });
            }
            catch (Exception ex)
            {
                utilityType = null;
                targetMethod = null;
                averageDirectMethod = null;
                if (State != null) State.Reason = "G9105 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁（本类不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo trans = AccessTools.Method(typeof(G9105), "Transpiler", null, null);
            if (trans == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(trans));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9105 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (utilityType == null)
                return "G9105 目标类型缺失：RimWorld.Planet.CaravanTicksPerMoveUtility";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9105 目标方法缺失：GetTicksPerMove(List<Pawn>,float,float,bool,StringBuilder)";
            if (t.DeclaringType != utilityType)
                return "G9105 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 实测 mdStatic=True：静态靶，本模块不注入 __instance / __0，但极性必须核对。
            if (!t.IsStatic)
                return "G9105 目标极性错误：实测 GetTicksPerMove 为静态方法（mdStatic=True）";
            if (t.ReturnType != typeof(int))
                return "G9105 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Int32";
            ParameterInfo[] tp = t.GetParameters();
            if (tp.Length != 5
                || tp[0].ParameterType != typeof(List<Pawn>) || tp[0].Name != "pawns"
                || tp[1].ParameterType != typeof(float) || tp[1].Name != "massUsage"
                || tp[2].ParameterType != typeof(float) || tp[2].Name != "massCapacity"
                || tp[3].ParameterType != typeof(bool) || tp[3].Name != "isShuttle"
                || tp[4].ParameterType != typeof(StringBuilder) || tp[4].Name != "explanation")
                return "G9105 目标形参形态异常：实测 (List<Pawn> pawns, float massUsage, float massCapacity, bool isShuttle, StringBuilder explanation)";

            if (averageDirectMethod == null)
                return "G9105 辅助方法缺失：AverageDirect(List<float>)";
            if (!averageDirectMethod.IsStatic || averageDirectMethod.ReturnType != typeof(float))
                return "G9105 AverageDirect 形态异常：要求 static float AverageDirect(List<float>)";
            ParameterInfo[] ap = averageDirectMethod.GetParameters();
            if (ap.Length != 1 || ap[0].ParameterType != typeof(List<float>))
                return "G9105 AverageDirect 形参形态异常：要求单个 List<float>";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9105 锚点：GetTicksPerMove codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9105 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int nRet = S062IlScan.CountOp(t, "ret");
            if (nRet != TargetRet)
                return "G9105 锚点：ret=" + nRet + "，1.7 实测 " + TargetRet;
            int nCall = S062IlScan.CountOp(t, "call");
            if (nCall != TargetCalls)
                return "G9105 锚点：call=" + nCall + "，1.7 实测 " + TargetCalls;
            int nCallvirt = S062IlScan.CountOp(t, "callvirt");
            if (nCallvirt != TargetCallvirts)
                return "G9105 锚点：callvirt=" + nCallvirt + "，1.7 实测 " + TargetCallvirts;
            int nLdsfld = S062IlScan.CountOp(t, "ldsfld");
            if (nLdsfld != TargetLdsflds)
                return "G9105 锚点：ldsfld=" + nLdsfld + "，1.7 实测 " + TargetLdsflds;
            int nScratch = S062IlScan.CountField(t, "caravanAnimalSpeedFactors", "CaravanTicksPerMoveUtility");
            if (nScratch != TargetScratchFieldAccesses)
                return "G9105 锚点：静态草稿表访问=" + nScratch + "，1.7 实测 " + TargetScratchFieldAccesses;
            int nAvg = S062IlScan.CountCall(t, "Average", "Enumerable");
            if (nAvg != TargetAverageCalls)
                return "G9105 锚点：Enumerable::Average=" + nAvg + "，1.7 实测 " + TargetAverageCalls;
            int nAny = S062IlScan.CountCall(t, "Any", "GenCollection");
            if (nAny != TargetAnyCalls)
                return "G9105 锚点：GenCollection::Any=" + nAny + "，1.7 实测 " + TargetAnyCalls;

            
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9105 锚点：IL 解码失败（" + derr + "）";
            int anyAt = -1;
            int avgAt = -1;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase callee = decoded[i].Operand as MethodBase;
                if (callee == null || !decoded[i].Op.Equals(OpCodes.Call)) continue;
                if (callee.Name == "Any" && S062IlScan.TypeIs(callee.DeclaringType, "GenCollection")) anyAt = decoded[i].Offset;
                if (IsEnumerableAverageFloat(callee)) avgAt = decoded[i].Offset;
            }
            if (anyAt != TargetAnyCallOffset)
                return "G9105 锚点：Any 调用点偏移=" + anyAt + "，1.7 实测 " + TargetAnyCallOffset;
            if (avgAt != TargetAverageCallOffset)
                return "G9105 锚点：Average 调用点偏移=" + avgAt + "，1.7 实测 " + TargetAverageCallOffset;

            MethodBody body = t.GetMethodBody();
            if (body == null)
                return "G9105 锚点：目标方法无 IL 方法体";
            if (body.LocalVariables == null || body.LocalVariables.Count != TargetLocals)
                return "G9105 锚点：局部变量数=" + (body.LocalVariables == null ? -1 : body.LocalVariables.Count) + "，1.7 实测 " + TargetLocals;
            if (body.ExceptionHandlingClauses == null || body.ExceptionHandlingClauses.Count != TargetEhClauses)
                return "G9105 锚点：异常处理块数=" + (body.ExceptionHandlingClauses == null ? -1 : body.ExceptionHandlingClauses.Count) + "，1.7 实测 " + TargetEhClauses;

            // ── 负对照：判据必须能失败，否则是恒真判据 ──
            if (AccessTools.Method(utilityType, "GetTicksPerMoveX",
                    new[] { typeof(List<Pawn>), typeof(float), typeof(float), typeof(bool), typeof(StringBuilder) }) != null)
                return "G9105 负对照失守：编造方法 GetTicksPerMoveX 竟然存在（判据空转）";
            if (AccessTools.Method(typeof(G9105), "AverageDirectX", new[] { typeof(List<float>) }) != null)
                return "G9105 负对照失守：编造辅助方法 AverageDirectX 竟然存在（判据空转）";

            // ── Transpiler 签名 ──
            MethodInfo tr = AccessTools.Method(typeof(G9105), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic)
                return "G9105 Transpiler 方法缺失或非静态";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9105 Transpiler 返回类型必须为 IEnumerable<CodeInstruction>";
            ParameterInfo[] trp = tr.GetParameters();
            if (trp.Length != 1 || trp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9105 Transpiler 必须接收单个 IEnumerable<CodeInstruction> 参数";
            return null;
        }

        // =================================================================
        // 转译器：一处原地替换，锚点不符则整段放行（绝不半改）。
        // =================================================================
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (averageDirectMethod == null)
                {
                    transpileFallbacks++;
                    return original;
                }
                List<CodeInstruction> result = new List<CodeInstruction>(original.Count);
                int swaps = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    MethodBase callee = ci.operand as MethodBase;
                    if (callee != null && ci.opcode == OpCodes.Call && IsEnumerableAverageFloat(callee))
                    {
                        CodeInstruction rep = new CodeInstruction(OpCodes.Call, averageDirectMethod);
                        rep.labels.AddRange(ci.labels);
                        rep.blocks.AddRange(ci.blocks);
                        result.Add(rep);
                        swaps++;
                        continue;
                    }
                    result.Add(ci);
                }
                if (swaps != TargetAverageCalls)
                {
                    transpileFallbacks++;
                    return original;   // 锚点不符：整段放行
                }
                transpiled++;
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9105", e);
                transpileFallbacks++;
                return original;
            }
        }

        private static bool IsEnumerableAverageFloat(MethodBase m)
        {
            if (m == null) return false;
            if (m.Name != "Average") return false;
            if (m.DeclaringType != typeof(Enumerable)) return false;
            MethodInfo mi = m as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(float)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(IEnumerable<float>);
        }

        /// <summary>
        /// 与当前程序集 System.Linq.Enumerable.Average(IEnumerable&lt;float&gt;) 的 span 快路径逐位等价：
        
        /// 同一次 (float) 窄化转换；只是不再经 span 适配与泛型数学接口分派。
        /// </summary>
        public static float AverageDirect(List<float> values)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (values == null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                averageFallbacks++;
                return Enumerable.Average(values);   // 原实现的 ArgumentNullException 原样抛出
            }
            int n = values.Count;
            if (n == 0)
            {
                if (meter) ModuleProbe.Miss(Slot);
                averageFallbacks++;
                return Enumerable.Average(values);   // 原实现的空序列异常原样抛出
            }
            if (!Gate.CanUse(State))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                averageFallbacks++;
                return Enumerable.Average(values);   // 模块未启用：完全走原生
            }
            double sum = 0.0;   // 与 INumberBase<double>.Zero 同值
            for (int i = 0; i < n; i++) sum += values[i];
            if (meter) ModuleProbe.Hit(Slot);
            averageDirect++;
            return (float)(sum / (double)n);
        }

        public static void Clear()
        {
            transpiled = 0;
            transpileFallbacks = 0;
            averageDirect = 0;
            averageFallbacks = 0;
        }

        public static string Report()
        {
            return "G9105 转译成功=" + transpiled + "｜转译放行=" + transpileFallbacks
                 + "｜直接累加=" + averageDirect + "｜回退原生=" + averageFallbacks
                 + "｜靶数=" + Targets().Length;
        }
    }
}
