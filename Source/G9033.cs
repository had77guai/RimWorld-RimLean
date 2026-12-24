// ============================================================================
// G9033 · Verse.AI.JobDriver::CheckCurrentToilEndOrFail() 空转剔除
//

// 频率/簇: WARM_TICK / VC-RH-AI_JOB_TOIL_TICK_AND_CLEANUP
//
// ── 当前 IL 实读（Assembly-CSharp.dll 1.7，已逐条读过全部 510 字节）──────────
















//
// ── 本模块做什么：严格等价的可证空转门（前缀只短路，不接管任何有副作用的路径）──
//   仅当「globalFailConditions 为空或无元素」且「CurToil 为 null 或其 endConditions 为空或无元素」时，

//   依据（逐条对 IL 核对，不是按源码推断）：

//     · 唯一被调用的是 get_CurToil（只读投影，Validate 里钉死它在方法体里只出现 1 次）；

//   ⇒ 直接给出 __result=false 并跳过原方法，可观测状态差集合为空。
//   其余任何情形（任一列表非空）一律 return true 交还原版，一个字节都不改。
//
// ── 部分覆盖自审（如实登记，不夸大）────────────────────────────────────

//   主要成本里占主导的结束条件委托调用本身就是判定语义、属必要工作，本模块一字未动；
//   也不缓存任何跨调用状态（无 ThreadStatic、不跨帧持有 Job/Toil 引用、不跨存档）。
//
// ── 安全阀 ───────────────────────────────────────────────────────────
//   未启用 / 字段缺失 / 类型漂移 / 任何异常 ⇒ 一律 return true 交还原版；
//   Validate() 在字段缺失或 IL 指纹漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("G9033", "作业目标结束条件检查空转剔除", 1, HostGen.V17), HarmonyPatch]
    public static class G9033
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（548）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 547;
        public const string ContractId = "G9033.AI.exec.jobdriver-check-toil-end.v1";
        public const string ContractDescription =
            "承载 Verse.AI.JobDriver.CheckCurrentToilEndOrFail（ExactKey 0x06004232）的『无事可判』空转："
            + "当全局失败条件与当前 toil 的结束条件都为空时，原方法只读取一次 CurToil 并返回 false，"
            + "没有任何写入、事件或外部调用；本模块在该情形直接给出 false 并跳过原方法。"
            + "其余情形（任一列表非空）一律交还原版，行为零差异：不移动随机数流、不发通知、"
            + "不改宿主字段、不改变任何一次工作结束判定的结果。"
            + "安全阀：字段缺失、IL 指纹漂移、未启用或任何异常时一律放行原方法并自停用。";

        private static MethodInfo targetMethod;
        private static MethodInfo curToilGetter;
        private static FieldInfo globalFailConditionsField;
        // 受保护成员用强类型委托取值：建不出来就 Block，绝不装一个每次调用都走反射的补丁。
        private static Func<JobDriver, Toil> curToilFn;
        private static bool resolved;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不触碰运行态对象（存档中途启用安全）。
        private static long entries, skips, passes, faults;

        private const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(JobDriver), "CheckCurrentToilEndOrFail", Type.EmptyTypes);
            curToilGetter = AccessTools.PropertyGetter(typeof(JobDriver), "CurToil");
            globalFailConditionsField = AccessTools.Field(typeof(JobDriver), "globalFailConditions");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：靶由 Resolve 在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9033).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9033 仅支持宿主代际 1.7（V17）";
            Resolve();
            if (targetMethod == null)
                return "G9033 目标方法 Verse.AI.JobDriver::CheckCurrentToilEndOrFail() 缺失";
            if (globalFailConditionsField == null)
                return "G9033 宿主字段 JobDriver.globalFailConditions 缺失";
            if (globalFailConditionsField.IsStatic)
                return "G9033 宿主字段 JobDriver.globalFailConditions 极性不符：应为实例字段";
            if (globalFailConditionsField.FieldType != typeof(List<Func<JobCondition>>))
                return "G9033 宿主字段 JobDriver.globalFailConditions 类型漂移：" + globalFailConditionsField.FieldType;

            FieldInfo pawnField = AccessTools.Field(typeof(JobDriver), "pawn");
            if (pawnField == null) return "G9033 宿主字段 JobDriver.pawn 缺失";
            if (pawnField.IsStatic) return "G9033 宿主字段 JobDriver.pawn 极性不符：应为实例字段";
            FieldInfo jobField = AccessTools.Field(typeof(JobDriver), "job");
            if (jobField == null) return "G9033 宿主字段 JobDriver.job 缺失";
            if (jobField.IsStatic) return "G9033 宿主字段 JobDriver.job 极性不符：应为实例字段";
            FieldInfo toilIndexField = AccessTools.Field(typeof(JobDriver), "curToilIndex");
            if (toilIndexField == null) return "G9033 宿主字段 JobDriver.curToilIndex 缺失";
            if (toilIndexField.IsStatic) return "G9033 宿主字段 JobDriver.curToilIndex 极性不符：应为实例字段";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9033 无法读取目标方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9033 无法读取目标 IL";
            if (il.Length != 510)
                return "G9033 目标方法体字节数=" + il.Length + "，期望 510（宿主已漂移，本模块自停用）";

            int failCondReads = FieldAnchor(targetMethod, globalFailConditionsField, 0x7B);
            if (failCondReads != 3)
                return "G9033 globalFailConditions 读取数=" + failCondReads + "，期望 3";
            int pawnReads = FieldAnchor(targetMethod, pawnField, 0x7B);
            if (pawnReads != 6)
                return "G9033 pawn 读取数=" + pawnReads + "，期望 6";
            int jobReads = FieldAnchor(targetMethod, jobField, 0x7B);
            if (jobReads != 2)
                return "G9033 job 读取数=" + jobReads + "，期望 2";
            int indexReads = FieldAnchor(targetMethod, toilIndexField, 0x7B);
            if (indexReads != 1)
                return "G9033 curToilIndex 读取数=" + indexReads + "，期望 1";

            if (curToilGetter == null) return "G9033 无法解析 JobDriver.get_CurToil()";
            int curToilCalls = CallAnchor(targetMethod, curToilGetter);
            if (curToilCalls != 1)
                return "G9033 CurToil 读取次数=" + curToilCalls + "，期望 1";

            // CurToil 是受保护成员：直接调用编不过；强类型委托是唯一不引入每次调用反射开销的取值方式。
            Func<JobDriver, Toil> getter = null;
            try { getter = (Func<JobDriver, Toil>)Delegate.CreateDelegate(typeof(Func<JobDriver, Toil>), curToilGetter); }
            catch (Exception e) { Probe.ReportException(Slot, "G9033", e); getter = null; }
            if (getter == null)
                return "G9033 对受保护成员建立强类型委托失败（JobDriver.get_CurToil）";
            curToilFn = getter;

            MethodInfo prefix = typeof(G9033).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9033 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9033 Prefix 返回类型必须为 bool";
            ParameterInfo[] ps = prefix.GetParameters();
            bool hasInstance = false, hasFailConditions = false, hasResult = false;
            for (int i = 0; i < ps.Length; i++)
            {
                ParameterInfo p = ps[i];
                if (p.Name == "__instance" && p.ParameterType == typeof(JobDriver)) hasInstance = true;
                if (p.Name == "___globalFailConditions" && p.ParameterType == typeof(List<Func<JobCondition>>)) hasFailConditions = true;
                if (p.Name == "__result" && p.ParameterType == typeof(bool).MakeByRefType()) hasResult = true;
            }
            if (!hasInstance || !hasFailConditions || !hasResult)
                return "G9033 Prefix 签名不完整（需 __instance / ___globalFailConditions / ref __result）";
            return null;
        }

        // 运行期门：只在「两个条件列表都为空」时可证原方法无事可做，其余一律交还原版。
        [HarmonyPrefix]
        private static bool Prefix(JobDriver __instance, List<Func<JobCondition>> ___globalFailConditions, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                entries++;
                if (__instance == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Func<JobCondition>> failConditions = ___globalFailConditions;
                if (failConditions != null && failConditions.Count != 0) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Func<JobDriver, Toil> getter = curToilFn;
                if (getter == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 取不到受保护成员 ⇒ 无法证明，交还原版
                Toil curToil = getter(__instance);
                if (curToil != null)
                {
                    List<Func<JobCondition>> endConditions = curToil.endConditions;
                    if (endConditions != null && endConditions.Count != 0) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                // 到达这里：原版只会读一次 CurToil 然后返回 false，无任何可观测副作用。
                skips++;
                State.Hits++;
                __result = false;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;   // fail-safe：任何异常都交还原版，不做半截替换
            }
        }

        // 调用记号锚点：只认「opcode 后紧跟 4 字节 token」的指令，按 token 精确比对。
        
        // 数值永不相等 ⇒ 必须先判同程序集，否则锚点恒 0 造成假 Block。
        private static int CallAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            if (callee.DeclaringType == null || host.DeclaringType == null ||
                callee.DeclaringType.Assembly != host.DeclaringType.Assembly) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                byte op = il[i - 1];
                if (op != 0x28 && op != 0x6F && op != 0x73) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        // 字段记号锚点：只认给定字段访问 opcode 后紧跟的 4 字节 FieldDef token。
        // 宿主类型自身的字段编码为 FieldDef，token 可数；别的类型的字段是 MemberRef，不可数。
        private static int FieldAnchor(MethodBase host, FieldInfo field, int fieldOpcode)
        {
            if (host == null || field == null || field.DeclaringType == null || host.DeclaringType == null) return -1;
            if (field.DeclaringType != host.DeclaringType) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = field.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                if (il[i - 1] != fieldOpcode) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        public static void Clear() { entries = 0; skips = 0; passes = 0; faults = 0; }

        public static string Report()
        {
            return "G9033 进入=" + entries + "｜跳过空转=" + skips + "｜放行原版=" + passes + "｜故障=" + faults;
        }
    }
}
