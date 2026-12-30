// G7601 · Verse.GenTicks.GetCameraUpdateRate 帧内重复镜头/地图状态判定收敛为每帧每物一次

// 合同：G7601.D5.7.getcameraupdaterate-frame-memo.v1
//

//   目标方法仅 Verse.GenTicks::GetCameraUpdateRate(Thing)。
//   该方法被 Verse.Thing::get_UpdateRateTicks（每 tick 分频判定入口）调用：
//   每次都重查 WorldRendererUtility.DrawingMap、Find.CurrentMap、Thing.MapHeld、Find.CameraDriver、
//   CameraDriver.InViewOf、CurrentZoom 并做算术，得到本 Thing 的更新速率间隔。
//   这些输入（当前地图/镜头视野/缩放）在同一渲染帧内对同一 Thing 恒定 ⇒ 结果帧内恒定。
//

//     本方法纯只读、纯计算，跳过方法体不产生外部可观察差异。
//
// 三、覆盖范围
//   本模块仅覆盖 GetCameraUpdateRate 一个方法，覆盖范围完整。

//   本模块采用帧级记忆形态——本方法纯只读/高频/帧内恒定，行为等价消除重复计算成立。

//
// 四、安全阀 / 行为差异面
//   形态、codeSize、参数类型、返回类型、静态性任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；
//   运行期任何守卫失败/异常 ⇒ prefix return true 放行原实现（fail-safe，宁可多查一次镜头绝不给错值）。
//   catch 分支绝不 return false。跨帧绝不缓存：帧号变即重算。
//   同帧内镜头移动/切图的窄窗口有一帧滞后（与 G7500/G2406/G2381/G2394 帧级缓存同形）。
// ★ T21 安全停用（任务选项二，实测后定）：宿主原体 GetCameraUpdateRate 仅数条字段读 + InViewOf 调用 + 算术
//   （codeSize=57、零分配、无循环无字典），现单槽实测为 21,222,841 次重算 / 0.010% 命中——
//   同帧同物重复调用近乎为零，任何定长多键查表 + 回填的成本不低于原版直算，拦截净负。
//   故 Validate() 在锚点全过后明确返回停用说明：安全停用、模块不装、Prefix/Postfix 不挂、热路径零开销，
//   不硬造多键缓存冒充优化。模块本体、Probe 槽位埋点（Slot=638）与 Report/Diagnostics 完整保留，
//   待宿主原体变贵或同帧重复形态变化后据埋点重设计再启用；Manifest 槽位不变。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G7601", "Verse.GenTicks.GetCameraUpdateRate 帧内重复镜头/地图状态判定收敛为每帧每物一次（帧级记忆+Thing引用键）", 2, HostGen.V17)]
    public static class G7601
    {
        public static ModuleState State;
        public const string ContractId = "G7601.D5.7.getcameraupdaterate-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除重复判定成本： " +
            "每 tick 分频判定经 Thing::get_UpdateRateTicks 调用 GenTicks::GetCameraUpdateRate(Thing)， " +
            "每次重查 WorldRendererUtility.DrawingMap/Find.CurrentMap/Thing.MapHeld/CameraDriver.InViewOf/CurrentZoom " +
            "并经算术得间隔；这些输入在同一渲染帧内对同一 Thing 恒定，判定结果帧内不变。 " +
            "目标方法 codeSize=57/23 指令、零写入零副作用，可用帧级记忆(帧号+Thing引用)行为等价消除。 " +
            "该重复判定在同一帧内只计算一次。";

        private static bool memoValid;
        private static int memoFrame;
        private static int memoValue;
        private static Thing memoThing;
        private static long hits, misses, faults;
        // ★ RimLean 探针：Slot=manifest行号(641)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 638;

        private static Type gtType;
        private static Type thingType;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        private const int TargetCodeSize = 57;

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
                gtType = AccessTools.TypeByName("Verse.GenTicks");
                thingType = AccessTools.TypeByName("Verse.Thing");
                if (gtType == null || thingType == null) return;
                mTarget = AccessTools.Method(gtType, "GetCameraUpdateRate", new Type[] { thingType }, null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception) { mTarget = null; }
        }

        // ★ T21：帧号改直读 Verse.RealTime.frameCount（同仓 G2381/G2329 既有直读写法，零反射零装箱；
        //   该字段是 UnityEngine.Time.frameCount 的逐帧镜像，同帧同值）。fFrameCount 仅供 Validate 冷路径锚点校验，热路径不再用。
        private static int FrameCount()
        {
            try { return RealTime.frameCount; }
            catch (Exception) { return -1; }
        }

        [HarmonyPrefix]
        private static bool Prefix(ref int __result, Thing thing, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (thing == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0 || frame != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(thing, memoThing)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot); hits++;
                __state = 1;
                __result = memoValue;
                return false;
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(ref int __result, Thing thing, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                if (thing == null) return;
                memoValue = __result;
                memoThing = thing;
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
            memoValue = 0;
            memoThing = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G7601要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G7601宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (gtType == null) return "G7601原 Verse.GenTicks 类型缺失";
            if (thingType == null) return "G7601原 Verse.Thing 类型缺失";
            if (mTarget == null) return "G7601原 GetCameraUpdateRate(Thing) 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G7601原 Verse.RealTime.frameCount 不再是 static int";
            if (!mTarget.IsStatic) return "G7601锚点①失败：目标方法不再是 static";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != thingType)
                return "G7601锚点①失败：参数不再是单个 Verse.Thing";
            if (mTarget.ReturnType != typeof(int)) return "G7601锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G7601锚点①失败：目标方法所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                int code = mTarget.GetMethodBody().GetILAsByteArray().Length;
                if (code != TargetCodeSize)
                    return "G7601锚点②失败：codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G7601锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(gtType, "GetCameraUpdateRate_NonexistentXYZ", Type.EmptyTypes, null) != null)
                return "G7601锚点③失败：负对照解析到了";
            // ★ T21 安全停用（非锚点失败）：原体极廉价且实测命中率 0.010%，拦截净负，明确停用不装（见文件头停用说明）。
            return "G7601安全停用：宿主 GetCameraUpdateRate 原体极廉价（仅数条字段读+InViewOf+算术、零分配，codeSize=57），" +
                   "实测 21,222,841 次重算/0.010% 命中，同帧同物重复近乎为零，帧级/多键缓存的拦截+查表+回填成本不低于直算、拦截净负；" +
                   "保留模块与 Slot=638 埋点待原体变贵后重设计（T21 阶段1 选项二），Manifest 槽位不变";
        }

        public static string Report()
        {
            return "G7601 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G7601 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + " 记忆值=" + memoValue;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }

        // ── manifest 登记（统一接线，本文件只写注释不落注册表）────────────────────────
        // 模块号：G7601；合同ID：G7601.D5.7.getcameraupdaterate-frame-memo.v1
        
        
        // Gate 接线点：GameRoot/Gate 初始化时调用 G7601.Validate()，非 null 则 Block 本模块；
        //             Targets() 交 Harmony TargetMethods，Clear() 于换图/重开时清帧级记忆。
        
    }
}
