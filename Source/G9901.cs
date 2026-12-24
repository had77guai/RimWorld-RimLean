
//   -> Update 后缀裁剪至最近 CAP 条；保留老条目维持原版 GetExtraVelocityFromReleasingDragButton
//   的 0.05 分母下限（行为等价），消除长会话内存增长与中键释放时 O(N) 全表扫描被存量放大的面。
// 合同：G9901.D1.1.camera-drag-timestamps-cap.v1
// 安全阀：仅当 1.7 实测形态（两 Update 均 public 实例 void()/0 参、所属 Assembly-CSharp.dll、

//   任一锚点漂移 / State 非 Active / Blocked / 字段解析失败 / 任何异常 => fail-open 不裁剪、不改宿主任何数据。
//   Validate 只做签名静态校验、不引用运行时 State。本文件不含收益百分比数字。
//
// 一、目标成本（D1.1-DQ1-040 要点）：
//   CameraDriver 与 WorldCameraDriver 只要 AnythingPreventsCameraMotion 为假就每帧向各自独立的
//   dragTimeStamps Add 一个 DragTimeStamp(Vector2+float)，清空仅发生在 GetMouseButtonUp(2) 与
//   SetRootPosAndSize；不用中键的玩家长会话下无界增长；松开中键时对全表 O(N) 遍历产生 hitch；两驱动双份。
//
// 二、1.7 真 IL 实读（宿主 sha16=11d7c9faf52be22933 / 15,648,256B）：






//     仅 time >= Time.time-0.05 的条目累加 posDelta 并置分母 Max(loc0,Time.time-t)；


//     故分母与累加集合与原版逐字一致、速度输出不变；长会话存量被钉死在 512，O(N) 扫描恒定有界。
//
// 三、覆盖度（诚实声明）：目标成本 = 双驱动各自 dragTimeStamps 的无界增长 + 释放时全表 O(N)；
//   Targets() 逐字挂 Verse.CameraDriver::Update() 与 RimWorld.Planet.WorldCameraDriver::Update()（2/2 全覆盖）。
//   两方法体内 Add 是每帧主因、Clear 仅在松开中键，后缀裁剪直接消除该增长结构本身（非边缘路径）。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9901", "双相机驱动 dragTimeStamps 每帧 Append 无界增长 -> Update 后缀裁剪至最近窗口上限（保留老条目维持原版速度分母，行为等价）", 2, HostGen.V17)]
    public static class G9901
    {
        public static ModuleState State;
        public const string ContractId = "G9901.D1.1.camera-drag-timestamps-cap.v1";
        public static string ContractDescription =
            "本模块消除 D1.1-DQ1-040 目标成本：CameraDriver 与 WorldCameraDriver " +
            "只要 AnythingPreventsCameraMotion 为假就每帧向各自 dragTimeStamps 追加 DragTimeStamp，" +
            "清空仅发生在松开中键与 SetRootPosAndSize，导致不用中键的玩家长会话下无界增长，" +
            "松开中键时 GetExtraVelocityFromReleasingDragButton 对全表 O(N) 遍历产生 hitch。机制=Update 后缀把 " +
            "dragTimeStamps 裁剪到最近 CAP 条：保留老条目以维持原版 0.05 分母下限，posDelta 累加集合与速度输出逐字不变；" +
            "存量恒定为 CAP，全表扫描从随会话增长变为有界。两驱动 Update 均挂载（2/2）；" +
            "State 非 Active / Blocked / 字段缺失 / 任一异常一律 fail-open 不裁剪、不改宿主数据。";

        private const int CAP = 512;
        private const int Slot = 536;
        private const string FieldName = "dragTimeStamps";
        private const int CodeSizeCameraUpdate = 989;
        private const int CodeSizeWorldCameraUpdate = 912;

        private static Type tCamera, tWorldCamera;
        private static MethodInfo mCameraUpdate, mWorldUpdate;
        private static FieldInfo fCameraStamps, fWorldStamps;
        private static bool resolved;
        private static long trims, trimmed, faults;

        public static void Bind(ModuleState s) { State = s; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tCamera = AccessTools.TypeByName("Verse.CameraDriver");
                tWorldCamera = AccessTools.TypeByName("RimWorld.Planet.WorldCameraDriver");
                if (tCamera == null || tWorldCamera == null) return;
                mCameraUpdate = AccessTools.Method(tCamera, "Update", Type.EmptyTypes, null);
                mWorldUpdate = AccessTools.Method(tWorldCamera, "Update", Type.EmptyTypes, null);
                fCameraStamps = AccessTools.Field(tCamera, FieldName);
                fWorldStamps = AccessTools.Field(tWorldCamera, FieldName);
            }
            catch (Exception)
            {
                mCameraUpdate = null; mWorldUpdate = null;
                fCameraStamps = null; fWorldStamps = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCameraUpdate != null) list.Add(mCameraUpdate);
            if (mWorldUpdate != null) list.Add(mWorldUpdate);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mCameraUpdate != null)
                harmony.Patch(mCameraUpdate, postfix: P(nameof(CameraPostfix)));
            if (mWorldUpdate != null)
                harmony.Patch(mWorldUpdate, postfix: P(nameof(WorldPostfix)));
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G9901).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
        }

        private static void Trim(object instance, FieldInfo field)
        {
            bool meter = Probe.S2SlotsReady;
            if (instance == null || field == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            IList list = field.GetValue(instance) as IList;
            if (list == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            int excess = list.Count - CAP;
            if (excess <= 0) { if (meter) ModuleProbe.Miss(Slot); return; }
            for (int i = 0; i < excess; i++) list.RemoveAt(0);
            trims++;
            if (meter) ModuleProbe.Hit(Slot);
            trimmed += excess;
        }

        [HarmonyPostfix]
        private static void CameraPostfix(Verse.CameraDriver __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return; }
                Trim(__instance, fCameraStamps);
            }
            catch (Exception) { faults++; }
        }

        [HarmonyPostfix]
        private static void WorldPostfix(object __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return; }
                Trim(__instance, fWorldStamps);
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            trims = trimmed = faults = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9901要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9901宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tCamera == null || tWorldCamera == null)
                return "G9901原宿主类型(Verse.CameraDriver/RimWorld.Planet.WorldCameraDriver)缺失";
            if (mCameraUpdate == null || mWorldUpdate == null)
                return "G9901原 Update() 解析不到";
            if (fCameraStamps == null || fWorldStamps == null)
                return "G9901锚点失败：dragTimeStamps 字段解析不到";
            if (mCameraUpdate.IsStatic || mWorldUpdate.IsStatic)
                return "G9901锚点失败：Update() 不再是实例方法";
            if (mCameraUpdate.ReturnType != typeof(void) || mWorldUpdate.ReturnType != typeof(void))
                return "G9901锚点失败：Update() 返回值不再是 void";
            if (mCameraUpdate.GetParameters().Length != 0 || mWorldUpdate.GetParameters().Length != 0)
                return "G9901锚点失败：Update() 不再是 0 参";
            if (!typeof(IList).IsAssignableFrom(fCameraStamps.FieldType)
                || !typeof(IList).IsAssignableFrom(fWorldStamps.FieldType))
                return "G9901锚点失败：dragTimeStamps 不再实现 IList";
            if (mCameraUpdate.Module == null || mCameraUpdate.Module.Name != "Assembly-CSharp.dll"
                || mWorldUpdate.Module == null || mWorldUpdate.Module.Name != "Assembly-CSharp.dll")
                return "G9901锚点失败：目标方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] cb = mCameraUpdate.GetMethodBody().GetILAsByteArray();
                byte[] wb = mWorldUpdate.GetMethodBody().GetILAsByteArray();
                if (cb.Length != CodeSizeCameraUpdate)
                    return "G9901锚点②失败：CameraDriver::Update codeSize=" + cb.Length + "，要求 " + CodeSizeCameraUpdate;
                if (wb.Length != CodeSizeWorldCameraUpdate)
                    return "G9901锚点②失败：WorldCameraDriver::Update codeSize=" + wb.Length + "，要求 " + CodeSizeWorldCameraUpdate;
            }
            catch (Exception e) { return "G9901锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(tCamera, "Update_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G9901锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Report()
        {
            return "G9901 trims=" + trims + " trimmed=" + trimmed + " faults=" + faults + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Diagnostics()
        {
            return "G9901 裁剪次数=" + trims + " 移除条目=" + trimmed + " 故障=" + faults
                 + " 上限=" + CAP + " 目标数=" + Targets().Length;
        }

        public static string Stats()
        {
            return "trims=" + trims + " trimmed=" + trimmed + " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}

// Id: G9901
// ContractId: G9901.D1.1.camera-drag-timestamps-cap.v1
// Bind: RimLean.G9901.Bind(ModuleState)
// Targets: RimLean.G9901.Targets() / [HarmonyTargetMethods]


// Postfix: RimLean.G9901.CameraPostfix(Verse.CameraDriver __instance) / WorldPostfix(object __instance)
//   -> 各自 dragTimeStamps(List<T>) RemoveAt(0) 至 CAP=512；State 非 Active/Blocked/异常 fail-open 不裁剪。
// Validate: RimLean.G9901.Validate() (漂移返回非 null => Gate Block)
// HostGen: V17
// Clear: RimLean.G9901.Clear()
// 覆盖度: 消除目标成本的双驱动 dragTimeStamps 无界增长 + 释放时全表 O(N) 被存量放大的面（2/2）。
