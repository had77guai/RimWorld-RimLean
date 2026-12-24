using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using Verse;

namespace RimLean
{
    // G9145 · S3_P020 · 原包 Pack_Hot_IsoInspectStr_01 [19/19]
    
    
    //   本模块只承载当前宿主上可严格等价消除的一面：每次调用新建 StringBuilder 及其内部数组扩容。
    //   不覆盖（如实登记，不得据此记已修复）：3 处插值 handler 的中间串、List<float> 分配、
    //   String::Concat 中间串、两处 AnimalPenBalanceCalculator 分配。
    [LeanModule("G9145", "调试检查器字符串缓冲跨帧复用", 2, HostGen.V17)]
    public static class G9145
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（790）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 789;
        public const string ContractId = "G9145.VC-RH-DEV_UI_STRING_FORMAT.debuginspector-sb-reuse.v1";
        public const string ContractDescription =
            "把 EditWindow_DebugInspector::CurrentDebugString 每次调用新建的 StringBuilder 换成线程内复用缓冲" +
            "（入口清零、容量保留），并在末尾 ToString 后归还深度。返回串由 ToString 新建、内容逐字等价，" +
            "缓冲不被外部持有。不覆盖：3 处插值 handler 中间串、List<float>、String::Concat、两处 AnimalPenBalanceCalculator。";

        private const BindingFlags BF = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MethodInfo targetMethod;
        private static MethodInfo miGetBuffer;
        private static MethodInfo miFinish;
        private static bool resolved;
        private static string resolveDiagnostic = "";

        private static long hits;
        private static long fallbacks;
        private static long rewrites;
        private static long faults;

        [ThreadStatic] private static StringBuilder shared;
        [ThreadStatic] private static int depth;
        [ThreadStatic] private static int depthFrame;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(EditWindow_DebugInspector), "CurrentDebugString", Type.EmptyTypes);
                miGetBuffer = AccessTools.Method(typeof(G9145), "GetBuffer", Type.EmptyTypes);
                miFinish = AccessTools.Method(typeof(G9145), "Finish", new Type[] { typeof(StringBuilder) });
                if (targetMethod == null || miGetBuffer == null || miFinish == null)
                    resolveDiagnostic = "成员缺失（EditWindow_DebugInspector.CurrentDebugString / G9145.GetBuffer / G9145.Finish）";
            }
            catch (Exception e)
            {
                resolveDiagnostic = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // ── 复用缓冲：入口清零；重入时不再共享；跨帧残留按帧号自愈 ──
        public static StringBuilder GetBuffer()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int frame = UnityEngine.Time.frameCount;
            if (depth != 0 && depthFrame != frame) depth = 0;
            if (depth == 0)
            {
                if (shared == null) shared = new StringBuilder(8192);
                else shared.Length = 0;              // 保留 Capacity，只清内容
                depth = 1;
                depthFrame = frame;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return shared;
            }
            depth++;
            fallbacks++; if (meter) ModuleProbe.Miss(Slot);                            // 重入兜底：不共享，语义仍正确
            return new StringBuilder();
        }

        public static string Finish(StringBuilder sb)
        {
            string s = sb.ToString();
            if (depth > 0) depth--;
            return s;
        }

        // ── Transpiler：只做两处「原位改 opcode/operand」，不增删指令 ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            List<CodeInstruction> body = new List<CodeInstruction>(instructions);
            if (State != null && State.Blocked) return body;
            Resolve();
            if (targetMethod == null || miGetBuffer == null || miFinish == null) return body;
            if (__originalMethod != targetMethod) return body;
            try
            {
                int ctorIdx = -1;
                int ctorHits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Newobj) continue;
                    MethodBase callee = body[i].operand as MethodBase;
                    if (callee == null || callee.Name != ".ctor") continue;
                    if (callee.DeclaringType != typeof(StringBuilder)) continue;
                    ctorHits++;
                    ctorIdx = i;
                }
                if (ctorHits != 1) return body;

                int n = body.Count;
                if (n < 3) return body;
                if (body[n - 1].opcode != OpCodes.Ret) return body;
                if (body[n - 2].opcode != OpCodes.Callvirt) return body;
                if (body[n - 3].opcode != OpCodes.Ldloc_0) return body;
                MethodBase tail = body[n - 2].operand as MethodBase;
                if (tail == null || tail.Name != "ToString") return body;
                if (body[ctorIdx].labels != null && body[ctorIdx].labels.Count != 0) return body;
                // 尾部替换点不得携带异常块，否则锚点形状已被第三方改写 ⇒ 原样放行。
                if ((body[ctorIdx].blocks != null && body[ctorIdx].blocks.Count > 0)
                    || (body[n - 2].blocks != null && body[n - 2].blocks.Count > 0)) return body;

                body[ctorIdx].opcode = OpCodes.Call;
                body[ctorIdx].operand = miGetBuffer;
                body[n - 2].opcode = OpCodes.Call;
                body[n - 2].operand = miFinish;
                rewrites++;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G9145.改写/" + Gate.Desc(e));
            }
            return body;
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "G9145 仅在宿主代际 1.7 上验证过";
            Resolve();
            if (targetMethod == null) return "G9145 anchor fail: 目标方法缺失（" + resolveDiagnostic + ")";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9145 anchor fail: 目标不是 MethodInfo";
            if (mi.IsStatic) return "G9145 anchor fail: 目标为实例方法，锚点要求非静态";
            if (mi.ReturnType != typeof(string)) return "G9145 anchor fail: 返回类型=" + mi.ReturnType.Name + "，要求 string";
            if (mi.GetParameters().Length != 0) return "G9145 anchor fail: 参数数=" + mi.GetParameters().Length + "，要求 0";

            int same = 0;
            foreach (MethodInfo cand in typeof(EditWindow_DebugInspector).GetMethods(BF))
                if (cand.Name == "CurrentDebugString" && cand.GetParameters().Length == 0) same++;
            if (same != 1) return "G9145 anchor fail: 类内同名同参方法=" + same + "，要求 1";

            if (S062IlScan.CodeSize(targetMethod) <= 0) return "G9145 anchor fail: codeSize 不可读";
            int sbCtor = S062IlScan.CountCall(targetMethod, ".ctor", "StringBuilder");
            int appLine = S062IlScan.CountCall(targetMethod, "AppendLine", "StringBuilder");
            int app = S062IlScan.CountCall(targetMethod, "Append", "StringBuilder");
            int ld0 = S062IlScan.CountOp(targetMethod, "ldloc.0");
            int rets = S062IlScan.CountOp(targetMethod, "ret");
            int endf = S062IlScan.CountOp(targetMethod, "endfinally");
            if (sbCtor < 0 || appLine < 0 || app < 0 || ld0 < 0 || rets < 0 || endf < 0) return "G9145 anchor fail: IL 解码失败（方法体不可读）";
            if (sbCtor != 1) return "G9145 anchor fail: StringBuilder 构造点=" + sbCtor + "，要求 1";
            if (ld0 != appLine + app + 1) return "G9145 anchor fail: ldloc.0=" + ld0 + " != AppendLine+Append+1=" + (appLine + app + 1) + "（局部 0 已不只用于 sb）";
            if (rets != 1) return "G9145 anchor fail: ret=" + rets + "，尾锚假定单一返回点";

            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(targetMethod, out ins, out err)) return "G9145 anchor fail: IL 解码失败 " + err;
            int n = ins.Count;
            if (n < 3) return "G9145 anchor fail: 指令数过少";
            if (ins[n - 1].Op.Name != "ret") return "G9145 anchor fail: 末条不是 ret";
            if (ins[n - 2].Op.Name != "callvirt") return "G9145 anchor fail: 倒数第二条不是 callvirt";
            if (ins[n - 3].Op.Name != "ldloc.0") return "G9145 anchor fail: 倒数第三条不是 ldloc.0";
            MethodBase tailCallee = ins[n - 2].Operand as MethodBase;
            if (tailCallee == null || tailCallee.Name != "ToString") return "G9145 anchor fail: 尾部 callvirt 不是 ToString";

            MethodBody mb = mi.GetMethodBody();
            int eh = mb == null ? -1 : mb.ExceptionHandlingClauses.Count;
            if (eh != endf) return "G9145 anchor fail: 异常区=" + eh + " != endfinally=" + endf + "（结构漂移）";

            if (AccessTools.Method(typeof(EditWindow_DebugInspector), "CurrentDebugString_SYNTHETIC_G9145") != null) return "G9145 anchor fail: 编造成员名居然解析到了（判据空转）";

            MethodInfo mTr = typeof(G9145).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (mTr == null) return "G9145 Transpiler 方法签名异常";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = rewrites = faults = 0;
        }

        public static string Report()
        {
            return "G9145 复用命中=" + hits + "｜重入兜底=" + fallbacks + "｜改写=" + rewrites +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo mTr = typeof(G9145).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (mTr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(mTr));
        }
    }
}
