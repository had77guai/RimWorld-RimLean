// G7400 · DeepResourceGrid.AnyActiveDeepScannersOnMap 帧内重复全建筑扫描收敛为每帧一次

// 合同：G7400.D4.2.deepscanner-frame-memo.v1
//
// 一、本模块消除的成本
//   DeepResourcesOnGUI 在选中深钻/深扫描仪期间每 OnGUI 帧（每帧多次布局事件）调用
//   AnyActiveDeepScannersOnMap；该方法每次全量遍历 map.listerBuildings.allBuildingsColonist，
//   逐个 TryGetComp<CompDeepScanner> 并查 ShouldShowDeepResourceOverlay，返回 bool。
//   该结果对同帧所有调用完全相同，只用于决定是否绘制深资源 overlay。
//
// 二、1.7 IL 实读（该方法 IL 转储，codeSize=81/31 指令，本体零写入零副作用，可帧级缓存）：




//
// 三、覆盖度（诚实声明）
//   涉及 3 个方法：DeepResourcesOnGUI / AnyActiveDeepScannersOnMap / RenderMouseAttachments。
//   本模块只消除 AnyActiveDeepScannersOnMap 一段；另两个未覆盖 ⇒ 覆盖不完整，模块编号 G7400。

//
// 四、安全阀 / 行为差异面
//   形态、codeSize、字段链、帧号面任一解析失败 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；
//   运行期任何守卫不过或抛异常 ⇒ prefix return true 放行原实现（fail-safe，宁可多扫一次绝不给错值）。
//   catch 分支绝不 return false。跨帧绝不缓存：帧号变即重算。
//   同帧建筑列表 Count 不变但首尾被换的窄窗口有一帧滞后（与既有帧级缓存 G2406/G2381/G2394 同形）。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G7400", "DeepResourceGrid.AnyActiveDeepScannersOnMap 帧内重复全建筑 TryGetComp 扫描收敛为每帧一次（帧级记忆+建筑表指纹作废）", 2, HostGen.V17)]
    public static class G7400
    {
        public static ModuleState State;
        public const string ContractId = "G7400.D4.2.deepscanner-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除成本中的一段（对应 D4.2-DD1-035）： " +
            "DeepResourcesOnGUI 在选中深钻/深扫描仪期间每 OnGUI 帧调用 AnyActiveDeepScannersOnMap， " +
            "该方法每次全量遍历 map.listerBuildings.allBuildingsColonist，逐个 TryGetComp<CompDeepScanner> " +
            "并查 ShouldShowDeepResourceOverlay 返回 bool；该结果对同帧所有调用相同。 " +
            "1.7 IL 实读 codeSize=81/31 指令，本体零写入零副作用，可帧级缓存。 " +
            "按覆盖度判定，3 个方法只消除 1 个 ⇒ 覆盖不完整。";

        private static bool memoValid;
        private static int memoFrame;
        private static bool memoValue;
        private static object memoGrid;
        private static int memoCount;
        private static object memoFirst;
        private static object memoLast;

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(434)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 431;

        private static Type gridType;
        private static MethodInfo mTarget;
        private static FieldInfo fMap, fLister, fBuildings, fFrameCount;
        private static bool resolved;

        private const int TargetCodeSize = 81;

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
                gridType = AccessTools.TypeByName("Verse.DeepResourceGrid");
                if (gridType == null) return;
                mTarget = AccessTools.Method(gridType, "AnyActiveDeepScannersOnMap", Type.EmptyTypes, null);
                fMap = AccessTools.Field(gridType, "map");
                Type mapT = AccessTools.TypeByName("Verse.Map");
                if (mapT != null) fLister = AccessTools.Field(mapT, "listerBuildings");
                Type lbT = AccessTools.TypeByName("Verse.ListerBuildings");
                if (lbT != null) fBuildings = AccessTools.Field(lbT, "allBuildingsColonist");
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mTarget = null;
            }
        }

        private static System.Collections.IList GetBuildings(object grid)
        {
            if (grid == null || fMap == null || fLister == null || fBuildings == null) return null;
            object map = fMap.GetValue(grid);
            if (map == null) return null;
            object lb = fLister.GetValue(map);
            if (lb == null) return null;
            return fBuildings.GetValue(lb) as System.Collections.IList;
        }

        private static int FrameCount()
        {
            try { return fFrameCount != null ? (int)fFrameCount.GetValue(null) : -1; }
            catch (Exception) { return -1; }
        }

        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, object __instance, out int __state)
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
                if (!ReferenceEquals(__instance, memoGrid)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                System.Collections.IList list = GetBuildings(__instance);
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = list.Count;
                if (count != memoCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (count > 0)
                {
                    if (!ReferenceEquals(list[0], memoFirst)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (!ReferenceEquals(list[count - 1], memoLast)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                if (meter) ModuleProbe.Hit(Slot); hits++;
                __state = 1;
                __result = memoValue;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(ref bool __result, object __instance, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                System.Collections.IList list = GetBuildings(__instance);
                memoValue = __result;
                memoGrid = __instance;
                memoCount = (list == null) ? -1 : list.Count;
                memoFirst = (list == null || memoCount <= 0) ? null : list[0];
                memoLast = (list == null || memoCount <= 0) ? null : list[memoCount - 1];
                memoFrame = FrameCount();
                memoValid = memoFrame >= 0;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        public static void Clear()
        {
            memoValid = false;
            memoFrame = -1;
            memoValue = false;
            memoGrid = null;
            memoCount = -1;
            memoFirst = null;
            memoLast = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G7400要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G7400宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (gridType == null) return "G7400原 Verse.DeepResourceGrid 类型缺失";
            if (mTarget == null) return "G7400原 AnyActiveDeepScannersOnMap 解析不到";
            if (fMap == null || fLister == null || fBuildings == null)
                return "G7400失效判据字段链解析不全：map=" + (fMap != null) + " lister=" + (fLister != null) + " buildings=" + (fBuildings != null);
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G7400原 Verse.RealTime.frameCount 不再是 static int";
            if (mTarget.DeclaringType != gridType) return "G7400锚点①失败：DeclaringType=" + mTarget.DeclaringType.FullName;
            if (mTarget.IsStatic) return "G7400锚点①失败：靶方法变成 static";
            if (mTarget.GetParameters().Length != 0) return "G7400锚点①失败：靶方法不再是零参";
            if (mTarget.ReturnType != typeof(bool)) return "G7400锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G7400锚点①失败：靶方法所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                int code = mTarget.GetMethodBody().GetILAsByteArray().Length;
                if (code != TargetCodeSize)
                    return "G7400锚点②失败：codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G7400锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(gridType, "AnyActiveDeepScannersOnMap_NonexistentXYZ", Type.EmptyTypes, null) != null)
                return "G7400锚点③失败：负对照解析到了";
            return null;
        }

        public static string Report()
        {
            return "G7400 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G7400 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + " 记忆值=" + memoValue + " 建筑数=" + memoCount;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
