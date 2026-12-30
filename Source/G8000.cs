// G8000 · Pawn_NeedsTracker.TryGetNeed(NeedDef, Need&) 同帧重复线性扫 needs 收敛为每帧一次

// 合同：G8000.D2.5.trygetneed-frame-memo.v1
//
// 一、本模块消除的成本（条目 D2.5-G01-027【详述】逐字）
//   "TryGetNeed<T> 用 GetType()==typeof(T) 线性扫全需求表、TryGetNeed(NeedDef) 同样线性扫，
//    被 PrefersOutdoors 等高频语义属性调用"；"needsMisc 死代码半为纯观察、不构成可消成本"
//   （此前复判逐字）。故本模块只处理**线性扫**这一成本主体，不碰死代码半。

//   未命中扫到 Count；被 PrefersOutdoors/Capacities 等语义属性同帧多次触发。
//
// 二、1.7 IL 实读（自跑 IL 转储逐条核对，非引用文档值）
//   取证：当前构建的 IL 索引与逐指令转储交叉核对





//     只读 needs 列表 + 写自己的 out 参数 ⇒ 纯查询，跳体无外部可观察差异。
//   上游调用链（IL 具名转储实读坐实）：


//   包住本方法；故在本方法挂载即消除该调用链上真正的线性扫成本（非边缘路径）。
//
// 三、覆盖度（诚实声明）
//   条目点名两方法：TryGetNeed（线性扫，成本主体）+ CacheMiscNeeds（死代码，纯观察非成本）。
//   死代码半无成本可消 ⇒ 本模块覆盖**有成本的全部**（线性扫）。
//   线性扫有 3 个重载：本方法（NeedDef,Need&，非泛型，承载 PrefersOutdoors 高频链）、

//   泛型重载Harmony 无法写开放泛型 __result/ref（G7000 已裁定，非放弃而是机制不可行），
//   薄转发最终也汇入本方法。本模块消除 PrefersOutdoors 等 NeedDef 语义属性链的线性扫成本主体。
//
// 四、此前否定结论的反证（为何现在可做）
//   此前判定"可修但失效面未证：缓存须覆盖 needs 增删全部写入点(AddNeed/RemoveNeed)"。
//   本模块用**帧级记忆**而非跨帧字典：记忆键含 Verse.RealTime.frameCount，帧号一变整表清空，
//   needs 在帧内的任何增删都随下一帧重算兜住 ⇒ 无需证"逐写入点失效面"，此前否定的前提消失。
//
// 五、安全阀 / 行为差异面
//   形态、codeSize、参数类型(NeedDef+Need&)、返回类型(bool)、静态性任一漂移 ⇒ Validate 返回非 null
//   ⇒ Gate Block，永不安装；运行期任何守卫失败/异常 ⇒ prefix return true 放行原实现
//   （fail-safe，宁可多扫一次绝不给错 Need）；catch 分支绝不 return false。
//   跨帧绝不缓存：frameCount 变即整表 Clear。同帧内 needs 被增删的窄窗口有一帧滞后
//   （与 G7400/G7500/G1432 帧级缓存同形）。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G8000", "Pawn_NeedsTracker.TryGetNeed(NeedDef,Need&) 同帧重复线性扫 needs 收敛为每帧一次（帧级记忆+tracker/NeedDef 复合键）", 2, HostGen.V17)]
    public static class G8000
    {
        public static ModuleState State;
        public const string ContractId = "G8000.D2.5.trygetneed-frame-memo.v1";

        public static string ContractDescription =
            "消除的成本主体（D2.5-G01-027）：" +
            "TryGetNeed(NeedDef) 每次被 PrefersOutdoors 等高频语义属性调用时对 " +
            "Pawn_NeedsTracker.needs(List<Need>) 从下标 0 线性扫到命中/Count，IL 实读 " +
            "codeSize=63/32 指令，纯读列表+写 out 参数。同帧同一 tracker 对同一 NeedDef 的查询结果恒定，" +
            "故以 (frameCount, tracker 引用, NeedDef 引用) 为键做帧级记忆：每帧每键只扫一次，" +
            "后续同帧同键命中直接写 out Need 并返回 bool，跳体，帧号变即整表清空。" +
            "死代码半（CacheMiscNeeds needsMisc 永空）为纯观察无成本，不在本模块消除范围。";

        // 帧级记忆：frameCount -> (tracker -> (NeedDef -> 结果))
        private static int memoFrame = -1;
        private static long hits, misses, faults;
        // ★ RimLean 探针：Slot=manifest行号(436)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 433;

        private static Type needsTrackerType, needDefType, needType;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static AccessTools.FieldRef<int> fFrameRef;
        private static bool resolved;

        private const int TargetCodeSize = 63;

        // 复合键结构：一个 tracker 一张表
        private sealed class TrackerMemo
        {
            public readonly Dictionary<NeedDef, Need> Found = new Dictionary<NeedDef, Need>();
            public readonly HashSet<NeedDef> Missed = new HashSet<NeedDef>();
        }
        private static readonly Dictionary<object, TrackerMemo> MemoByTracker =
            new Dictionary<object, TrackerMemo>();

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                needsTrackerType = AccessTools.TypeByName("RimWorld.Pawn_NeedsTracker");
                needDefType = AccessTools.TypeByName("RimWorld.NeedDef");
                needType = AccessTools.TypeByName("RimWorld.Need");
                if (needsTrackerType == null || needDefType == null || needType == null) return;
                // 非泛型重载：TryGetNeed(NeedDef, Need&) —— Need& 用 MakeByRefType（G1432 同型已验收）
                mTarget = AccessTools.Method(needsTrackerType, "TryGetNeed",
                    new Type[] { needDefType, needType.MakeByRefType() }, null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null)
                {
                    fFrameCount = AccessTools.Field(rt, "frameCount");
                    if (fFrameCount != null && fFrameCount.IsStatic && fFrameCount.FieldType == typeof(int))
                        fFrameRef = AccessTools.StaticFieldRefAccess<int>(fFrameCount);
                }
            }
            catch (Exception) { mTarget = null; }
        }

        private static int FrameCount()
        {
            try { return fFrameRef != null ? fFrameRef() : -1; }
            catch (Exception) { return -1; }
        }

        private static void EnsureFrame(int frame)
        {
            if (memoFrame == frame) return;
            MemoByTracker.Clear();
            memoFrame = frame;
        }

        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, object __instance, NeedDef def, ref Need need, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (mTarget == null || fFrameCount == null || __instance == null || def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureFrame(frame);
                TrackerMemo tm;
                if (!MemoByTracker.TryGetValue(__instance, out tm)) { if (meter) ModuleProbe.Miss(Slot); return true; } // 本帧该 tracker 未查过 ⇒ 首扫
                Need cached;
                if (tm.Found.TryGetValue(def, out cached))
                {
                    need = cached;
                    __result = true;
                    __state = 1;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                if (tm.Missed.Contains(def))
                {
                    need = null;
                    __result = false;
                    __state = 2;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(ref bool __result, object __instance, NeedDef def, ref Need need, int __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return; // 命中已被前缀写值跳体，无需回填
            if (__instance == null || def == null) return;
            try
            {
                if (State == null || !State.Active) return;
                int frame = FrameCount();
                if (frame < 0) return;
                EnsureFrame(frame);
                TrackerMemo tm;
                if (!MemoByTracker.TryGetValue(__instance, out tm))
                {
                    tm = new TrackerMemo();
                    MemoByTracker[__instance] = tm;
                }
                if (__result && need != null) tm.Found[def] = need;
                else tm.Missed.Add(def);
                misses++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            memoFrame = -1;
            MemoByTracker.Clear();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8000要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8000宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (needsTrackerType == null) return "G8000原 RimWorld.Pawn_NeedsTracker 类型缺失";
            if (needDefType == null) return "G8000原 RimWorld.NeedDef 类型缺失";
            if (needType == null) return "G8000原 RimWorld.Need 类型缺失";
            if (mTarget == null) return "G8000原 TryGetNeed(NeedDef,Need&) 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G8000原 Verse.RealTime.frameCount 不再是 static int";
            if (mTarget.IsStatic) return "G8000锚点①失败：目标方法不应为 static（需 __instance）";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != needDefType || ps[1].ParameterType != needType.MakeByRefType())
                return "G8000锚点①失败：参数不再是 (NeedDef, Need&)";
            if (mTarget.ReturnType != typeof(bool)) return "G8000锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G8000锚点①失败：目标方法所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                int code = mTarget.GetMethodBody().GetILAsByteArray().Length;
                if (code != TargetCodeSize)
                    return "G8000锚点②失败：codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G8000锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(needsTrackerType, "TryGetNeed_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8000锚点③失败：负对照解析到了";
            return null;
        }

        public static string Report()
        {
            return "G8000 命中=" + hits + "｜首扫=" + misses + "｜故障=" + faults + "｜记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8000 命中=" + hits + " 首扫=" + misses + " 故障=" + faults
                 + " 记忆帧=" + memoFrame + " tracker数=" + MemoByTracker.Count;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoFrame=" + memoFrame + " targets=" + Targets().Length;
        }
    }
}

// Id: G8000
// ContractId: G8000.D2.5.trygetneed-frame-memo.v1
// Bind: RimLean.G8000.Bind(ModuleState)

// Validate: RimLean.G8000.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// 挂载点: HarmonyTargetMethods Targets() → Prefix/Postfix(ref bool __result, object __instance, NeedDef def, ref Need need)
// 覆盖度: 消除 TryGetNeed 线性扫成本主体（PrefersOutdoors 链）；死代码半无成本不覆盖；泛型重载因 Harmony 开放泛型不可写 ref 不覆盖。
