// ============================================================================
// G9034 · Verse.AI.JobDriver::TryActuallyStartNextToil() 前置守卫早退剔除
//

// 频率/簇: WARM_TICK / VC-RH-AI_JOB_TOIL_TICK_AND_CLEANUP
//









//   ... preInitActions / initAction / Instant 完成模式 ...
//
// ── 本模块做什么：只在「本 driver 已不持有作业」时可证早退 ──────────────────
//   job 为空 ⇒ 上面那条守卫的第二个操作数恒真 ⇒ 原方法必然立即返回，
//   此前的 FullBodyBusy / CanStartNextToilInBusyStance 都是纯读属性，
//   之后的状态推进、Cleanup、EndJobWith 一次都不会执行。


//   本模块必须把该情形放行，绝不吞掉宿主原本会抛的异常。
//
// ── 部分覆盖自审（如实登记，不夸大）────────────────────────────────────
//   主要成本里占主导的是 toil 启动动作、清理与状态推进，那些是必要副作用，本模块一字未动；
//   也不缓存任何跨调用状态（无 ThreadStatic、不跨帧持有 Toil/Job 引用、不跨存档）。
//   已排除的两种更激进写法：
//     ① 把 CurJob 比较提到 FullBodyBusy 之前：常态路径要多读一次 CurJob，收益只在作业已过期时出现，
//        频率未知 ⇒ 在热路径上净增成本，不做；
//     ② 整体重写方法体以复用 CurToil 投影：该方法 199 条指令含多层异常分支与状态推进，
//        当前无完整 IL 可逐条对齐 ⇒ 无法论证六维零差异，不做。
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
    [LeanModule("G9034", "下一作业目标启动前置判空早退", 1, HostGen.V17), HarmonyPatch]
    public static class G9034
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（549）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 548;
        public const string ContractId = "G9034.AI.exec.jobdriver-start-next-toil-guard.v1";
        public const string ContractDescription =
            "承载 Verse.AI.JobDriver.TryActuallyStartNextToil（ExactKey 0x0600422F）的前置守卫早退："
            + "当本 driver 已不持有作业（job 为空）时，原方法读完 stance 忙碌态与当前作业后立即返回、"
            + "没有任何副作用；本模块在该情形直接跳过整段。其余情形一律交还原版，行为零差异："
            + "不移动随机数流、不发通知、不改宿主字段、不改变任何一次 toil 启动或清理的结果。"
            + "部分覆盖：toil 启动动作与状态推进属必要副作用，本模块不接管、也不缓存跨调用状态。"
            + "安全阀：字段缺失、IL 指纹漂移、未启用或任何异常时一律放行原方法并自停用。";

        private static MethodInfo targetMethod;
        private static FieldInfo pawnField, jobField;
        private static bool resolved;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不触碰运行态对象（存档中途启用安全）。
        private static long entries, skips, passes, faults;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(JobDriver), "TryActuallyStartNextToil", Type.EmptyTypes);
            pawnField = AccessTools.Field(typeof(JobDriver), "pawn");
            jobField = AccessTools.Field(typeof(JobDriver), "job");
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
            MethodInfo prefix = typeof(G9034).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9034 仅支持宿主代际 1.7（V17）";
            Resolve();
            if (targetMethod == null)
                return "G9034 目标方法 Verse.AI.JobDriver::TryActuallyStartNextToil() 缺失";
            if (pawnField == null) return "G9034 宿主字段 JobDriver.pawn 缺失";
            if (pawnField.IsStatic) return "G9034 宿主字段 JobDriver.pawn 极性不符：应为实例字段";
            if (pawnField.FieldType != typeof(Pawn)) return "G9034 宿主字段 JobDriver.pawn 类型漂移：" + pawnField.FieldType;
            if (jobField == null) return "G9034 宿主字段 JobDriver.job 缺失";
            if (jobField.IsStatic) return "G9034 宿主字段 JobDriver.job 极性不符：应为实例字段";
            if (jobField.FieldType != typeof(Job)) return "G9034 宿主字段 JobDriver.job 类型漂移：" + jobField.FieldType;

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9034 无法读取目标方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9034 无法读取目标 IL";
            if (il.Length != 605)
                return "G9034 目标方法体字节数=" + il.Length + "，期望 605（宿主已漂移，本模块自停用）";

            MethodInfo errorRecover = AccessTools.Method(typeof(JobUtility), "TryStartErrorRecoverJob",
                new[] { typeof(Pawn), typeof(string), typeof(Exception), typeof(JobDriver) });
            if (errorRecover == null)
                return "G9034 无法解析 Verse.AI.JobUtility.TryStartErrorRecoverJob(Pawn,string,Exception,JobDriver)";
            int recoverCalls = CallAnchor(targetMethod, errorRecover);
            if (recoverCalls != 2)
                return "G9034 TryStartErrorRecoverJob 调用数=" + recoverCalls + "，期望 2";

            MethodInfo prefix = typeof(G9034).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9034 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9034 Prefix 返回类型必须为 bool";
            ParameterInfo[] ps = prefix.GetParameters();
            bool hasPawn = false, hasJob = false;
            for (int i = 0; i < ps.Length; i++)
            {
                ParameterInfo p = ps[i];
                if (p.Name == "___pawn" && p.ParameterType == typeof(Pawn)) hasPawn = true;
                if (p.Name == "___job" && p.ParameterType == typeof(Job)) hasJob = true;
            }
            if (!hasPawn || !hasJob)
                return "G9034 Prefix 签名不完整（需 ___pawn / ___job）";
            return null;
        }

        // 运行期门：只在「job 为空」时可证原方法只做纯读后立即返回；其余一律交还原版。
        [HarmonyPrefix]
        private static bool Prefix(Pawn ___pawn, Job ___job)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                entries++;
                if (___job != null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Pawn pawn = ___pawn;
                
                // 这两种情形必须放行，让原版照旧抛自己的异常，本模块不吞。
                if (pawn == null || pawn.stances == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
                skips++;
                State.Hits++;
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

        public static void Clear() { entries = 0; skips = 0; passes = 0; faults = 0; }

        public static string Report()
        {
            return "G9034 进入=" + entries + "｜跳过守卫早退=" + skips + "｜放行原版=" + passes + "｜故障=" + faults;
        }
    }
}
