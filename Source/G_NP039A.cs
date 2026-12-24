#pragma warning disable 0169, 0414, 0649

// 合同：G_NP039A.D8.6.shoulddrawrotated-memo.v1






// 全覆盖机制：prefix 命中实例级缓存即写 __result 并 return false（3 getter 全消）；


//   Graphic::data 仅 Init 写入；GraphicData::drawRotated 为 def 级字段。未初始化(data==null)实例不缓存。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G_NP039A", "D8.6#00061 ShouldDrawRotated 实例级恒定记忆化（覆盖 MeshAt/WestFlipped/Print/AngleFromRot/ResolveIcon 全部消费点）", 4, HostGen.V17)]
    public static class G_NP039A
    {
        public static ModuleState State;
        private const int Slot = 528;
        public const string ContractId = "G_NP039A.D8.6.shoulddrawrotated-memo.v1";
        public static string ContractDescription =
            "消除这部分成本：Graphic_Multi.ShouldDrawRotated 每次访问重复读 MatEast/MatNorth/MatWest " +
            "并做两次引用相等比较，绘制路径反复求值。三个 virtual 实现（Verse.Graphic 2B 常量 false / " +
            "Verse.Graphic_Multi 62B 材质比较 / Verse.Graphic_Single 25B 仅 data 判定）一起挂 prefix+postfix，" +
            "命中写 __result 并 return false 跳整个 getter——一次覆盖 MeshAt/get_WestFlipped/Print/AngleFromRot/ResolveIcon 全部点名消费点。\n" +
            "值恒定前提：全程序集 IL 扫描（72707 方法体）证明 Graphic_Multi::mats 只在 .ctor(stfld newarr Material[4]) " +
            "与 Init(IL/03a6/03be stelem.ref) 写入，TryInsertIntoAtlas(IL ldfld) 只读不写；" +
            "Graphic::data 只在 Init 写入，drawRotated 为 def 级字段。data==null 的未初始化实例一律回原版且不缓存。\n" +
            "缓存键 = 实例引用本身（ConditionalWeakTable，弱键无泄漏）；无时间窗/节奏门。";

        private sealed class Val { public bool B; }
        private static readonly ConditionalWeakTable<Graphic, Val> Cache = new ConditionalWeakTable<Graphic, Val>();
        private static readonly object Sync = new object();

        private static MethodInfo mBase, mMulti, mSingle;
        private static bool resolved;
        private static FieldInfo fData, fMats;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type g = typeof(Graphic);
            Type gm = AccessTools.TypeByName("Verse.Graphic_Multi");
            Type gs = AccessTools.TypeByName("Verse.Graphic_Single");
            if (g != null) mBase = AccessTools.Method(g, "get_ShouldDrawRotated", Type.EmptyTypes, null);
            if (gm != null) mMulti = AccessTools.Method(gm, "get_ShouldDrawRotated", Type.EmptyTypes, null);
            if (gs != null) mSingle = AccessTools.Method(gs, "get_ShouldDrawRotated", Type.EmptyTypes, null);
            fData = AccessTools.Field(g, "data");
            if (gm != null) fMats = AccessTools.Field(gm, "mats");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mBase != null) list.Add(mBase);
            if (mMulti != null) list.Add(mMulti);
            if (mSingle != null) list.Add(mSingle);
            return list.ToArray();
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G_NP039A 要求合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17) return "G_NP039A 宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测";
            if (mBase == null || mMulti == null || mSingle == null) return "G_NP039A 三个 getter 实现有解析不到";
            if (fData == null || fMats == null) return "G_NP039A 锚点字段 data/mats 解析不到";
            try {
                int cb = mBase.GetMethodBody().GetILAsByteArray().Length;
                int cm = mMulti.GetMethodBody().GetILAsByteArray().Length;
                int cs = mSingle.GetMethodBody().GetILAsByteArray().Length;
                if (cb != 2 || cm != 62 || cs != 25)
                    return "G_NP039A 锚点失败：codeSize=" + cb + "/" + cm + "/" + cs + "，要求 2/62/25";
            } catch (Exception e) { return "G_NP039A 锚点失败：取不到方法体 " + Gate.Desc(e); }
            string[] fakes = { "Verse.Graphic_Multi::get_ShouldDrawRotatedZZZ", "Verse.Graphic::dataZZZ" };
            for (int i = 0; i < fakes.Length; i++) {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft != null && (AccessTools.Method(ft, fakes[i].Substring(sep + 2), Type.EmptyTypes, null) != null ||
                    AccessTools.Field(ft, fakes[i].Substring(sep + 2)) != null))
                    return "G_NP039A 负对照失败：" + fakes[i] + " 解析到了";
            }
            return null;
        }

        private static bool Primed(Graphic g)
        {
            if (g == null) return false;
            try { return fData != null && fData.GetValue(g) != null; }
            catch (Exception) { return false; }
        }

        public static bool Prefix(Graphic __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Primed(__instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 未初始化/取不到 data：原版处理，不缓存
            try {
                Val v;
                if (Cache.TryGetValue(__instance, out v)) { __result = v.B; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (meter) ModuleProbe.Miss(Slot);
            } catch (Exception) { }
            return true;
        }

        public static void Postfix(Graphic __instance, ref bool __result)
        {
            if (State == null || !State.Active) return;
            if (!Primed(__instance)) return;
            try {
                lock (Sync) {
                    Val v;
                    if (Cache.TryGetValue(__instance, out v)) v.B = __result;
                    else Cache.Add(__instance, new Val { B = __result });
                }
            } catch (Exception) { }
        }

        public static string Report()
        {
            return "G_NP039A ｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static void Bind(ModuleState state) { State = state; }
    }
}
