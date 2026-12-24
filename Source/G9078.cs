// ============================================================================
// G9078 · 火焰图标尺重建 RebuildRuler(float)：NiceStep 是纯函数，结果按输入记忆，
//          省去每次重建都重算一遍 Log10 + Floor + Pow
//   S1_P042（Tier_S1_Fast）· 批次 Batch_06 [101/174] · 频率 HOT_FRAME


//

//   Verse.ProfilerUI.ProfilerFlamechartWidget::RebuildRuler(float)







//       Quad(RulerTickColor, x, 0, x+1, height)；




//       Label(new Rect(x+3, 0, 90, 18), lbl.Item3, RulerTextColor, (TextAnchor)3, (GameFont)0)；


//   当前 1.7 程序集实测 297 / 103 / 1 / 11 / 2，逐项吻合。
//   关键纯度实读：ProfilerPanZoomView::get_Start / get_Span 均为 7 字节

//   可见性实读：view / height / rulerLabels 为 private 字段；Quad / TimeToX / NiceStep /
//     AppendRulerTime 为 private 方法；ProfilerPanZoomView 类型为 NotPublic(internal)；

//


//   但当前实现结构决定「整体接管」只会更慢，证据如下：
//     ① 唯一可省的计算是 3 次纯 getter（每刻度 view.Start ×2、view.Span ×1）与 TimeToX 内
//        的 PlotWidth(width)（= width - 126f，4 条指令，循环不变量）。
//     ② 要把 view.Start/Span 提升成局部变量，必须持有 ProfilerPanZoomView 实例——该类型是
//        internal，本程序集无法声明，只能经反射 Invoke 或委托逐次取值，开销大于省下的内联字段读。
//     ③ 接管后 Quad / TimeToX / AppendRulerTime / NiceStep 全是 private，只能经委托调用；
//        每刻度新增 2 次委托调用，而省下的是被 JIT 内联的字段读 => 净负收益。


//        零堆分配；未命中路径唯一的堆分配是 Scratch.ToString()，它是缓存值本身，不可消除。
//   因此本模块只做**可证明等价且确有收益**的那一处：把纯函数 NiceStep 的重复求值记忆化。
//   NiceStep 每次重建被调用一次，而 Paint 在 IMGUI 的每个事件（Layout / Repaint / 输入事件）
//   都会重建一次标尺，同一 Span 下反复算 Log10/Floor/Pow 纯属重复。
//
// ---- 机制 ------------------------------------------------------------------
//   转译器把方法体内**唯一**的 call NiceStep(float) 换成 call G9078.NiceStepMemo(float)。
//   NiceStepMemo 单值记忆：输入与上次逐位相等（float == 语义，NaN 恒不命中）直接返回上次结果，
//   否则调用原 NiceStep（缓存委托）并记下。无字典、无分配、无跨帧状态。
//
// ---- 严格等价性论证 ---------------------------------------------------------

//   只调 MathF.Log10、Mathf.Floor、Mathf.Pow 三个数学方法，全部输入输出走栈。
//   纯函数 => 同一输入必然得到同一输出，返回记忆值与重算逐位相同（含 -0.0 与 NaN：
//   -0.0 == 0.0 且 NiceStep 对两者都返回同一小正常量；NaN 比较恒 false，永不命中，仍走原算法）。
//   调用次数与顺序不变（仍是每刻度循环前一次），主线程、无 Rand、无存档写入。
//   安全阀：锚点不唯一、指令带标签或异常块边界、State 已 Blocked、委托未就绪或转译器抛异常时，
//   一律原样放行指令流；记忆化函数内委托为空（不可达）时直接返回入参，绝不抛异常。
//
// ---- 覆盖边界（不夸大）-----------------------------------------------------
//   只消除 NiceStep 的重复求值；标尺循环、rulerLabels 缓存、Quad/Label 绘制与文本格式化一字未改。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9078", "火焰图标尺步长：纯函数 NiceStep 结果记忆，省去重复的 Log10/Floor/Pow", 1, HostGen.V17)]
    public static class G9078
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=manifest行号（835）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 834;

        public const string ContractId =
            "G9078.VC-RH-PROFILER_FLAMECHART_TEXT_FORMAT.nicestep-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::RebuildRuler(float)@0x06003D53"
            + "（1.7 当前程序集实测：实例方法 / codeSize 297 / 103 条指令 / 分支 6 / 回边 1 / calls 11 / newobj 2 / 返回 void）。"
            + "消除的成本：每次重建标尺都要重算一次 NiceStep(view.Span/1000/8)，而 NiceStep 内部是 MathF.Log10 + Mathf.Floor + Mathf.Pow；"
            + "Paint 在 IMGUI 每个事件都会重建标尺，同一 Span 下这是重复求值。"
            + "做法：转译器把方法体内唯一的 call NiceStep(float) 换成 call G9078.NiceStepMemo(float)，单值记忆纯函数结果。"
            + "行为严格等价依据：NiceStep 当前 IL 无字段访问、无 newobj/callvirt/写操作，只调三个数学方法，是纯函数，"
            + "同输入必同输出（NaN 不命中仍走原算法）；调用次数与顺序不变，主线程、无 Rand、无存档写入。"
            + "安全阀：锚点不唯一、指令带标签或异常块边界、State 已 Blocked、委托未就绪或抛异常时原样放行指令流。"
            + "未覆盖（不夸大）：标尺循环、rulerLabels 缓存、Quad/Label 绘制与文本格式化保持原样；"
            + "原始优化方案所述「栈缓冲替代临时串」的成本前提经 IL 实读不成立（该串是缓存值，newobj 2 处均为值类型构造器、零堆分配）。"
            + "触发条件：火焰图窗口每帧重建标尺时。";

        // ── 1.7 当前程序集实测锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 297;
        private const int TargetInsns = 103;
        private const int TargetNiceStepCalls = 1;
        private const int TargetTimeToXCalls = 1;
        private const int TargetQuadCalls = 1;
        private const int TargetLabelCalls = 1;
        private const int TargetAppendRulerTimeCalls = 1;
        private const int TargetStartGets = 2;
        private const int TargetSpanGets = 2;
        private const int TargetViewReads = 4;
        private const int TargetHeightReads = 1;
        private const int TargetRulerLabelsReads = 1;
        private const int TargetScratchReads = 3;
        private const int TargetBranchOps = 6;
        private const int TargetRetOps = 1;
        private const int NiceStepCodeSize = 93;
        private const int NiceStepInsns = 34;

        // ── 记忆（键 = NiceStep 的唯一输入）──
        private static float memoIn;
        private static float memoOut;
        private static bool memoValid;

        // ── 真实运行时读数（Report）──
        private static long memoHits;
        private static long rewrites;
        private static long passthru;
        private static long guardedFallbacks;

        private static Type widgetType;
        private static MethodInfo targetMethod;
        private static MethodInfo niceStepMethod;
        private static Func<float, float> niceStep;
        private static bool resolved;

        /// <summary>
        /// 纯函数记忆：NiceStep 当前 IL 已证纯（无字段、无写、只数学）。命中直接返回上次结果。
        /// </summary>
        public static float NiceStepMemo(float v)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (memoValid && memoIn == v)
            {
                memoHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return memoOut;
            }
            Func<float, float> f = niceStep;
            if (f == null) { if (meter) ModuleProbe.Miss(Slot); return v; } // 不可达：安装前已校验委托非空；此分支只为绝不抛异常
            float o = f(v);
            memoIn = v;
            memoOut = o;
            memoValid = true;
            if (meter) ModuleProbe.Miss(Slot);
            return o;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径重试反射
            try
            {
                widgetType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
                if (widgetType == null) return;
                targetMethod = AccessTools.Method(widgetType, "RebuildRuler", new Type[] { typeof(float) }, null);
                niceStepMethod = AccessTools.Method(widgetType, "NiceStep", new Type[] { typeof(float) }, null);
                if (niceStepMethod != null)
                    niceStep = (Func<float, float>)Delegate.CreateDelegate(typeof(Func<float, float>), niceStepMethod);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                niceStepMethod = null;
                niceStep = null;
                if (State != null) State.Reason = "G9078 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || niceStep == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9078), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) }, null);
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // =================================================================
        // Transpiler：只把唯一的 call NiceStep(float) 换成记忆化调用。
        //   锚点必须恰好命中 1 次、且该指令不带标签/异常块边界，否则原样放行。
        // =================================================================
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null;
            try
            {
                orig = new List<CodeInstruction>(instructions);
                Resolve();
                if (State != null && State.Blocked) { passthru++; return orig; }
                MethodInfo memo = AccessTools.Method(typeof(G9078), "NiceStepMemo", new Type[] { typeof(float) }, null);
                if (niceStepMethod == null || memo == null || niceStep == null) { passthru++; return orig; }

                int at = -1;
                int found = 0;
                for (int i = 0; i < orig.Count; i++)
                {
                    if (orig[i].opcode != OpCodes.Call) continue;
                    MethodBase mb = orig[i].operand as MethodBase;
                    if (mb == null || !SameMethod(mb, niceStepMethod)) continue;
                    found++;
                    at = i;
                }
                if (found != 1 || at < 0) { passthru++; return orig; }
                if (HasLabelsOrBlocks(orig[at])) { passthru++; return orig; }

                List<CodeInstruction> body = new List<CodeInstruction>(orig);
                CodeInstruction repl = new CodeInstruction(OpCodes.Call, memo);
                repl.labels.AddRange(orig[at].labels);
                repl.blocks.AddRange(orig[at].blocks);
                body[at] = repl;
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9078", e);
                guardedFallbacks++;
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions;
            }
        }

        // 按名字 + 声明类型名 + 逐形参类型比对：IL 里的被调者可能是 MemberRef，
        // 其 MetadataToken 与 MethodInfo 的 MethodDef token 不在同一编号空间，绝不比裸数值。
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            Type da = a.DeclaringType;
            Type db = b.DeclaringType;
            if (da == null || db == null) return false;
            if (da.Name != db.Name) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        private static bool HasLabelsOrBlocks(CodeInstruction c)
        {
            if (c == null) return true;
            if (c.labels != null && c.labels.Count > 0) return true;
            if (c.blocks != null && c.blocks.Count > 0) return true;
            return false;
        }

        private static bool IsPureMath(MethodBase m)
        {
            if (m == null) return false;
            Type dt = m.DeclaringType;
            if (dt == null) return false;
            bool known = dt.Name == "MathF" || dt.Name == "Mathf";
            if (!known) return false;
            string n = m.Name;
            return n == "Log10" || n == "Floor" || n == "Pow";
        }

        // 按「方法名 + 声明类型名 + 逐形参类型」精确计数：不按裸方法名，避免同名重载误计。
        private static int CountCallExact(List<S062IlScan.Ins> ins, string name, string declTypeName, Type[] paramTypes)
        {
            if (ins == null) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodBase mb = ins[i].Operand as MethodBase;
                if (mb == null || mb.Name != name) continue;
                if (!S062IlScan.TypeIs(mb.DeclaringType, declTypeName)) continue;
                ParameterInfo[] ps = mb.GetParameters();
                if (ps.Length != paramTypes.Length) continue;
                bool ok = true;
                for (int k = 0; k < ps.Length; k++)
                    if (ps[k].ParameterType != paramTypes[k]) { ok = false; break; }
                if (ok) n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9078 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (widgetType == null)
                return "G9078 目标类型缺失：Verse.ProfilerUI.ProfilerFlamechartWidget";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9078 目标方法缺失：ProfilerFlamechartWidget::RebuildRuler(float)";
            if (t.DeclaringType != widgetType)
                return "G9078 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9078 目标极性错误：当前程序集实测 RebuildRuler 为实例方法（mdStatic=False），必须用 __instance";
            if (t.ReturnType != typeof(void))
                return "G9078 目标返回类型异常：" + t.ReturnType.FullName + "，当前程序集实测 void";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(float))
                return "G9078 目标签名异常：要求 (float)";

            MethodInfo ns = niceStepMethod;
            if (ns == null)
                return "G9078 反射成员缺失：ProfilerFlamechartWidget::NiceStep(float)";
            if (!ns.IsStatic)
                return "G9078 NiceStep 极性错误：当前程序集实测为静态方法";
            if (ns.ReturnType != typeof(float) || ns.GetParameters().Length != 1
                || ns.GetParameters()[0].ParameterType != typeof(float))
                return "G9078 NiceStep 签名异常：要求 static float NiceStep(float)";
            if (niceStep == null)
                return "G9078 NiceStep 委托未建成（Delegate.CreateDelegate 失败）";
            MethodInfo memo = AccessTools.Method(typeof(G9078), "NiceStepMemo", new Type[] { typeof(float) }, null);
            if (memo == null || !memo.IsPublic || !memo.IsStatic || memo.ReturnType != typeof(float))
                return "G9078 NiceStepMemo 签名异常：要求 public static float NiceStepMemo(float)";
            MethodInfo tr = AccessTools.Method(typeof(G9078), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) }, null);
            if (tr == null || !tr.IsStatic)
                return "G9078 Transpiler 方法签名异常";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9078 锚点：RebuildRuler codeSize=" + cs + "，1.7 实测 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9078 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9078 锚点：RebuildRuler IL 解码失败（" + derr + "）";
            if (decoded.Count != TargetInsns)
                return "G9078 锚点：解码后指令数=" + decoded.Count + "，1.7 实测 " + TargetInsns;
            // 正锚点按精确签名匹配，不按裸方法名：当前程序集内 NiceStep 只有 (float) 一个重载。
            int cNs = CountCallExact(decoded, "NiceStep", "ProfilerFlamechartWidget", new Type[] { typeof(float) });
            if (cNs != TargetNiceStepCalls)
                return "G9078 锚点：NiceStep(float)=" + cNs + "，1.7 实测 " + TargetNiceStepCalls;
            int cTtx = S062IlScan.CountCall(t, "TimeToX", "ProfilerFlamechartWidget");
            if (cTtx != TargetTimeToXCalls)
                return "G9078 锚点：TimeToX=" + cTtx + "，1.7 实测 " + TargetTimeToXCalls;
            int cQuad = S062IlScan.CountCall(t, "Quad", "ProfilerFlamechartWidget");
            if (cQuad != TargetQuadCalls)
                return "G9078 锚点：Quad=" + cQuad + "，1.7 实测 " + TargetQuadCalls;
            int cLabel = S062IlScan.CountCall(t, "Label", "ProfilerGui");
            if (cLabel != TargetLabelCalls)
                return "G9078 锚点：ProfilerGui::Label=" + cLabel + "，1.7 实测 " + TargetLabelCalls;
            int cArt = S062IlScan.CountCall(t, "AppendRulerTime", "ProfilerFlamechartWidget");
            if (cArt != TargetAppendRulerTimeCalls)
                return "G9078 锚点：AppendRulerTime=" + cArt + "，1.7 实测 " + TargetAppendRulerTimeCalls;
            int cStart = S062IlScan.CountCall(t, "get_Start", "ProfilerPanZoomView");
            if (cStart != TargetStartGets)
                return "G9078 锚点：get_Start=" + cStart + "，1.7 实测 " + TargetStartGets;
            int cSpan = S062IlScan.CountCall(t, "get_Span", "ProfilerPanZoomView");
            if (cSpan != TargetSpanGets)
                return "G9078 锚点：get_Span=" + cSpan + "，1.7 实测 " + TargetSpanGets;
            int fView = S062IlScan.CountField(t, "view", "ProfilerFlamechartWidget");
            if (fView != TargetViewReads)
                return "G9078 锚点：view 访问=" + fView + "，1.7 实测 " + TargetViewReads;
            int fHeight = S062IlScan.CountField(t, "height", "ProfilerFlamechartWidget");
            if (fHeight != TargetHeightReads)
                return "G9078 锚点：height 访问=" + fHeight + "，1.7 实测 " + TargetHeightReads;
            int fLabels = S062IlScan.CountField(t, "rulerLabels", "ProfilerFlamechartWidget");
            if (fLabels != TargetRulerLabelsReads)
                return "G9078 锚点：rulerLabels 访问=" + fLabels + "，1.7 实测 " + TargetRulerLabelsReads;
            int fScratch = S062IlScan.CountField(t, "Scratch", "ProfilerGui");
            if (fScratch != TargetScratchReads)
                return "G9078 锚点：Scratch 访问=" + fScratch + "，1.7 实测 " + TargetScratchReads;
            int oBr = S062IlScan.CountOp(t, "br") + S062IlScan.CountOp(t, "bge")
                    + S062IlScan.CountOp(t, "brfalse.s") + S062IlScan.CountOp(t, "bne.un.s")
                    + S062IlScan.CountOp(t, "beq.s") + S062IlScan.CountOp(t, "blt");
            if (oBr != TargetBranchOps)
                return "G9078 锚点：分支总数=" + oBr + "，1.7 实测 " + TargetBranchOps;
            int oRet = S062IlScan.CountOp(t, "ret");
            if (oRet != TargetRetOps)
                return "G9078 锚点：ret=" + oRet + "，1.7 实测 " + TargetRetOps;

            // ── 结构锚点：NiceStep 的调用位置与前后文逐条走读 ──
            if (decoded[0].Op != OpCodes.Ldarg_0 || decoded[1].Op != OpCodes.Ldfld)
                return "G9078 锚点：开头不是 ldarg.0 / ldfld view";
            int nsAt = -1;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase mb = decoded[i].Operand as MethodBase;
                if (mb != null && mb.Name == "NiceStep" && S062IlScan.TypeIs(mb.DeclaringType, "ProfilerFlamechartWidget"))
                {
                    nsAt = i;
                    break;
                }
            }
            if (nsAt < 5)
                return "G9078 锚点：NiceStep 位置异常（下标 " + nsAt + "）";
            if (decoded[nsAt].Op != OpCodes.Call)
                return "G9078 锚点：NiceStep 不是 call";
            if (decoded[nsAt + 1].Op != OpCodes.Stloc_0)
                return "G9078 锚点：NiceStep 之后不是 stloc.0（步长局部变量已变）";
            if (decoded[nsAt - 1].Op != OpCodes.Div || decoded[nsAt - 2].Op != OpCodes.Ldc_R4)
                return "G9078 锚点：NiceStep 之前不是 ldc.r4 / div（步长公式已变）";
            
            
            
            //   依据：当前程序集实读 RebuildRuler 前 12 条（code_size 297 / 103 条不变）：
            
            
            
            if (decoded[nsAt - 3].Op != OpCodes.Conv_R4 || decoded[nsAt - 4].Op != OpCodes.Div
                || decoded[nsAt - 5].Op != OpCodes.Ldc_R8)
                return "G9078 锚点：NiceStep 之前不是 ldc.r8 / div / conv.r4 / ldc.r4 / div（双精度除法序已变）";
            if (decoded[decoded.Count - 1].Op != OpCodes.Ret)
                return "G9078 锚点：末条不是 ret";
            if (decoded[decoded.Count - 2].Op != OpCodes.Blt || decoded[decoded.Count - 3].Op != OpCodes.Ldc_I4_S)
                return "G9078 锚点：循环尾不是 ldc.i4.s 24 / blt";
            if (decoded[decoded.Count - 4].Op != OpCodes.Ldloc_1)
                return "G9078 锚点：循环尾不是以 ldloc.1 结尾";

            // ── 纯函数前提：NiceStep 自身 IL 必须无字段、无写、只调数学方法 ──
            int ncs = S062IlScan.CodeSize(ns);
            if (ncs != NiceStepCodeSize)
                return "G9078 锚点：NiceStep codeSize=" + ncs + "，1.7 实测 " + NiceStepCodeSize;
            List<S062IlScan.Ins> nsIns;
            string nserr;
            if (!S062IlScan.TryDecode(ns, out nsIns, out nserr))
                return "G9078 锚点：NiceStep IL 解码失败（" + nserr + "）";
            if (nsIns.Count != NiceStepInsns)
                return "G9078 锚点：NiceStep 指令数=" + nsIns.Count + "，1.7 实测 " + NiceStepInsns;
            for (int i = 0; i < nsIns.Count; i++)
            {
                if (nsIns[i].Operand is FieldInfo)
                    return "G9078 锚点：NiceStep 出现字段访问，纯函数前提不成立，不得记忆化";
                OpCode op = nsIns[i].Op;
                if (op == OpCodes.Newobj || op == OpCodes.Callvirt || op == OpCodes.Stfld
                    || op == OpCodes.Stsfld || op == OpCodes.Ldstr || op == OpCodes.Box)
                    return "G9078 锚点：NiceStep 出现非纯指令 " + op.Name + "，纯函数前提不成立";
                if (op == OpCodes.Call && !IsPureMath(nsIns[i].Operand as MethodBase))
                {
                    MethodBase callee = nsIns[i].Operand as MethodBase;
                    return "G9078 锚点：NiceStep 调用了非数学方法 "
                         + (callee == null ? "(null)" : callee.DeclaringType.Name + "::" + callee.Name)
                         + "，纯函数前提不成立";
                }
            }

            // ── 负对照：判据必须能 fail，否则是恒真校验 ──
            if (AccessTools.Method(widgetType, "RebuildRulerX", new Type[] { typeof(float) }, null) != null)
                return "G9078 负对照失守：编造方法 RebuildRulerX 竟然存在（判据空转）";
            
            //   旧值：以「编造一个不存在的 NiceStep 重载」当负对照（先 AccessTools.Method，后 Type.GetMethod([int])）。
            //        两次都被校验判失守。
            //   新值：放弃宿主元数据式负对照，改为对**本模块自己的计数逻辑**做变异测试（见下）。
            
            //        故 [int] 查表返回非空不是「宿主有 NiceStep(int)」，而是查表器自身宽松
            //        （.NET 默认 Binder 允许 int->float 这类基元拓宽；AccessTools.Method 亦会回落到同名方法）。
            //        => 用「查表非空」当负对照，测的是查表器的宽松度，不是本模块判据，必须换掉。
            //
            //   正对照：上面 cNs 已断言精确签名 NiceStep(float) 恰好命中 1 个调用点；这里再断言查表本身唯一。
            MethodInfo posLookup = widgetType.GetMethod("NiceStep",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null, new Type[] { typeof(float) }, null);
            if (posLookup == null || posLookup.Module != ns.Module || posLookup.MetadataToken != ns.MetadataToken)
                return "G9078 正对照失守：NiceStep(float) 查表未解析到唯一目标方法";
            //   负对照（变异测试）：同一 CountCallExact，每次只改坏一个维度，必须全部归零。
            int mutParam = CountCallExact(decoded, "NiceStep", "ProfilerFlamechartWidget", new Type[] { typeof(double) });
            if (mutParam != 0)
                return "G9078 负对照失守：变异形参 NiceStep(double) 命中 " + mutParam + "（判据不区分形参类型）";
            int mutName = CountCallExact(decoded, "NiceStepX", "ProfilerFlamechartWidget", new Type[] { typeof(float) });
            if (mutName != 0)
                return "G9078 负对照失守：变异方法名 NiceStepX 命中 " + mutName + "（判据不区分方法名）";
            int mutType = CountCallExact(decoded, "NiceStep", "ProfilerGui", new Type[] { typeof(float) });
            if (mutType != 0)
                return "G9078 负对照失守：变异声明类型 ProfilerGui 命中 " + mutType + "（判据不区分声明类型）";
            int mutArity = CountCallExact(decoded, "NiceStep", "ProfilerFlamechartWidget", new Type[] { typeof(float), typeof(float) });
            if (mutArity != 0)
                return "G9078 负对照失守：变异元数 NiceStep(float,float) 命中 " + mutArity + "（判据不区分形参个数）";
            return null;
        }

        public static void Clear()
        {
            memoHits = 0;
            rewrites = 0;
            passthru = 0;
            guardedFallbacks = 0;
            memoValid = false;
        }

        public static string Report()
        {
            return "G9078 记忆命中=" + memoHits + "｜重写=" + rewrites + "｜放行=" + passthru
                 + "｜故障回落=" + guardedFallbacks + "｜目标数=" + Targets().Length;
        }
    }
}
