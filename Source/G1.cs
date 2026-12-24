using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G1", "细粒度计量", 2, HostGen.V17), HarmonyPatch]
    public static class G1
    {
        public static ModuleState State;
        public const string ContractId = "G1.S2-2.fine-grained-meter.v1";
        public const string ContractDescription = "细粒度计量聚合器：对 M01..M08 的 9 个目标统一做 inclusive 计时并按帧发布；只计时、不改变被计量方法的行为。";
        private struct Sample { public long Start; public int Index; public bool Valid; }
        private static readonly Dictionary<MethodBase, int> Index = new Dictionary<MethodBase, int>();
        private static MethodBase[] knownMethods;
        private static readonly long[] Calls = new long[9], Duration = new long[9];
        public static readonly string[] Rows = new string[9];
        private static readonly StringBuilder TextBuffer = new StringBuilder(4096);
        private static Game game;
        private static long started;
        private static int oldTick, frames;
        private static double frameSeconds;
        public static double ActualTps, FrameMeanMs, OriginalMeanTickMs;
        public static void Bind(ModuleState s)
        {
            State = s;
            var methods = Targets();
            knownMethods = methods;
            for (int i = 0; i < methods.Length; i++) { Index[methods[i]] = i; Rows[i] = "未测"; }
            Gate.UiUpdate += Frame;
            Gate.PublishMetrics += Publish;
        }
        public static MethodBase[] Targets()
        {
            return M01.Targets().Concat(M02.Targets()).Concat(M03.Targets()).Concat(M04.Targets())
                .Concat(M05.Targets()).Concat(M06.Targets()).Concat(M07.Targets()).Concat(M08.Targets()).ToArray();
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 52;
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(MethodBase __originalMethod, out Sample __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            __state = default(Sample);
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot); return; }
            int index;
            if (!Index.TryGetValue(__originalMethod, out index))
            { if (meter) ModuleProbe.Miss(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            __state = new Sample { Start = Stopwatch.GetTimestamp(), Index = index, Valid = true };
        }
        [HarmonyFinalizer, HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Exception __exception, Sample __state)
        {
            if (__state.Valid)
            {
                Duration[__state.Index] += Stopwatch.GetTimestamp() - __state.Start;
                Calls[__state.Index]++;
            }
            return __exception;
        }
        private static bool Needed() { return RimLeanMod.Config != null &&
            (RimLeanMod.Config.Hud || (State != null && State.Wanted)); }
        private static void Frame()
        {
            if (!Needed()) { started = 0; frames = 0; frameSeconds = 0; return; }
            if (!ReferenceEquals(game, Current.Game) || started == 0)
            {
                game = Current.Game;
                oldTick = game == null || Find.TickManager == null ? 0 : Find.TickManager.TicksGame;
                started = Stopwatch.GetTimestamp(); frames = 0; frameSeconds = 0;
            }
            frames++;
            frameSeconds += Time.unscaledDeltaTime;
        }
        private static void Publish()
        {
            if (!Needed() || started == 0) { Gate.Summary = "计量未启用"; return; }
            long now = Stopwatch.GetTimestamp();
            double elapsed = (now - started) / (double)Stopwatch.Frequency;
            int tick = Current.Game == null || Find.TickManager == null ? 0 : Find.TickManager.TicksGame;
            ActualTps = elapsed > 0 && tick >= oldTick ? (tick - oldTick) / elapsed : 0;
            FrameMeanMs = frames == 0 ? 0 : frameSeconds * 1000 / frames;
            OriginalMeanTickMs = Current.Game == null || Find.TickManager == null ? 0 : Find.TickManager.MeanTickTime;
            TextBuffer.Clear();
            TextBuffer.AppendFormat(CultureInfo.InvariantCulture, "TPS {0:F1} | 帧均值 {1:F2}ms | 原平滑tick {2:F3}ms\n", ActualTps, FrameMeanMs, OriginalMeanTickMs);
            var methods = knownMethods;
            for (int i = 0; i < Rows.Length; i++)
            {
                Rows[i] = methods[i].DeclaringType.Name + "." + methods[i].Name + "：" +
                    (State.Active ? (Duration[i] * 1000.0 / Stopwatch.Frequency).ToString("F3", CultureInfo.InvariantCulture) +
                        "ms / " + Calls[i] + "次 inclusive" : "细粒度未启用或已禁用");
                TextBuffer.AppendLine(Rows[i]); Calls[i] = 0; Duration[i] = 0;
            }
            TextBuffer.Append("模块净收益：待同检查点配对A/B；以上时长不能相加当作节省");
            Gate.Summary = TextBuffer.ToString();
            started = now; oldTick = tick; frames = 0; frameSeconds = 0;
        }
        
        // Targets() 是 M01..M08 的并集；运行时逐条解析到 9 个宿主且互不相同：
        //   ThingGrid::DeregisterInCell(Thing,IntVec3)、PathFinder::ForceCompleteScheduledJobs()、
        //   ThingListGroupHelper::Includes(ThingRequestGroup,ThingDef)、ShootLeanUtility::CellCanSeeCell(IntVec3,IntVec3,Map)、
        
        
        
        // ⇒ 目标数必须与 Rows.Length 相等：少一个 Publish 越界，多一个 Bind 越界。
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "G1仅在宿主代际 1.7 上验证过";
            MethodBase[] methods;
            try { methods = Targets(); }
            catch (Exception e) { return "G1目标解析抛异常：" + Gate.Desc(e); }
            if (methods == null) return "G1目标清单为 null";
            if (methods.Length != Rows.Length) return "G1目标数=" + methods.Length + "，要求" + Rows.Length + "（Calls/Duration/Rows 定长）";
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i] == null) return "G1第" + i + "个目标解析不到（M01..M08 有一个宿主成员缺失）";
                for (int j = 0; j < i; j++)
                    if (Equals(methods[i], methods[j])) return "G1目标重复：" + methods[i].DeclaringType + "." + methods[i].Name;
            }
            if (typeof(G1).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic) == null) return "G1 Prefix(MethodBase,out Sample) 缺失";
            if (typeof(G1).GetMethod("Finalizer", BindingFlags.Static | BindingFlags.NonPublic) == null) return "G1 Finalizer(Exception,Sample) 缺失";
            return null;
        }
        public static string Report()
        {
            long totalCalls = 0, totalDuration = 0;
            for (int i = 0; i < Calls.Length; i++) { totalCalls += Calls[i]; totalDuration += Duration[i]; }
            return "G1 调用合计=" + totalCalls + "｜耗时合计=" + totalDuration + "｜帧=" + frames + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear() { Array.Clear(Calls, 0, Calls.Length); Array.Clear(Duration, 0, Duration.Length); started = 0; }
    }
}
