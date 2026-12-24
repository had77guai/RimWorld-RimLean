// G7500 · ThingOwnerUtility.ContentsSuspended 帧内重复 ParentHolder 链上溯判定收敛为每帧一次

// 合同：G7500.D1.3.contentssuspended-frame-memo.v1
//
// 一、本模块消除的成本（L93 逐字引用）
//   "ContentsSuspended 在每次 holder 递归前沿 ParentHolder 链逐级上溯做类型匹配，结果从不缓存——
//    深嵌套容器每 tick 重复走同一父链"：DoTick 递归内容物前调 ThingOwnerUtility.ContentsSuspended，
//   实现沿 ParentHolder 逐级 while 上溯，每级 is Building_CryptosleepCasket 与 ISuspendableThingHolder
//   模式匹配（命中即停）；深嵌套结构每物每刻重复走同一 O(深度) 上溯，"判定结果在同一嵌套拓扑下不变却无缓存"。
//
// 二、1.7 IL 实读（v17live.bodies.tsv 精确命中 + 临时文件/S084/s084_il_dump.txt 逐指令，





//
// 三、覆盖度
//   条目只涉及 1 个方法 ContentsSuspended，本模块完整覆盖 ⇒ 本条由 G7500 覆盖。

//
// 四、R3 安全阀 / 行为差异面
//   形态、codeSize、参数类型、返回类型、静态性任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；
//   运行期任何守卫失败/异常 ⇒ prefix return true 放行原实现（fail-safe，宁可多上溯一次绝不给错值）。
//   catch 分支绝不 return false。跨帧绝不缓存：帧号变即重算。
//   同帧内 holder.ParentHolder 被改动的窄窗口有一帧滞后（与 G2406/G2381/G2394/G7400 帧级缓存同形）。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G7500", "ThingOwnerUtility.ContentsSuspended 帧内重复 ParentHolder 链上溯判定收敛为每帧一次（帧级记忆+holder引用键）", 2, HostGen.V17)]
    public static class G7500
    {
        public static ModuleState State;
        public const string ContractId = "G7500.D1.3.contentssuspended-frame-memo.v1";

        public static string ContractDescription =
            "消除的成本（D1.3-DD-041）： " +
            "DoTick 递归内容物前每刻调用 ThingOwnerUtility.ContentsSuspended(IThingHolder)， " +
            "该方法沿 ParentHolder 逐级 while 上溯并逐级 isinst 类型匹配，深嵌套容器每物每刻重复走同一 O(深度) 链， " +
            "判定结果在拓扑不变时恒定。1.7 IL 实读 codeSize=43/21 指令、零写入零副作用，可帧级缓存。 " +
            "单方法完整覆盖 ⇒ 本条由本模块覆盖。";

        private static bool memoValid;
        private static int memoFrame;
        private static bool memoValue;
        private static object memoHolder;
        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(435)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 434;

        private static Type touType;
        private static Type ithType;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        private const int TargetCodeSize = 43;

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
                touType = AccessTools.TypeByName("Verse.ThingOwnerUtility");
                ithType = AccessTools.TypeByName("Verse.IThingHolder");
                if (touType == null || ithType == null) return;
                mTarget = AccessTools.Method(touType, "ContentsSuspended", new Type[] { ithType }, null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception) { mTarget = null; }
        }

        private static int FrameCount()
        {
            try { return fFrameCount != null ? (int)fFrameCount.GetValue(null) : -1; }
            catch (Exception) { return -1; }
        }

        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, IThingHolder holder, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0 || frame != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(holder, memoHolder)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot); hits++;
                __state = 1;
                __result = memoValue;
                return false;
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(ref bool __result, IThingHolder holder, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                memoValue = __result;
                memoHolder = holder;
                memoFrame = FrameCount();
                memoValid = memoFrame >= 0;
                misses++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            memoValid = false;
            memoFrame = -1;
            memoValue = false;
            memoHolder = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G7500要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G7500宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (touType == null) return "G7500原 Verse.ThingOwnerUtility 类型缺失";
            if (ithType == null) return "G7500原 Verse.IThingHolder 类型缺失";
            if (mTarget == null) return "G7500原 ContentsSuspended(IThingHolder) 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G7500原 Verse.RealTime.frameCount 不再是 static int";
            if (!mTarget.IsStatic) return "G7500锚点①失败：靶方法不再是 static";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != ithType)
                return "G7500锚点①失败：参数不再是单个 IThingHolder";
            if (mTarget.ReturnType != typeof(bool)) return "G7500锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G7500锚点①失败：靶方法所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                int code = mTarget.GetMethodBody().GetILAsByteArray().Length;
                if (code != TargetCodeSize)
                    return "G7500锚点②失败：codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G7500锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(touType, "ContentsSuspended_NonexistentXYZ", Type.EmptyTypes, null) != null)
                return "G7500锚点③失败：负对照解析到了";
            return null;
        }

        public static string Report()
        {
            return "G7500 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G7500 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + " 记忆值=" + memoValue;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
