using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // ★ 实例方法绑定：Prefix/Postfix 一律用 __instance 取 this，绝不用 __0（静态方法上位置参数序位不同，用 __0 在 0 参 getter 上会静默跳过、得到假通过）。
    
    [LeanModule("G9903", "D13.5 Hediff 标签链同帧记忆化(实例__instance)", 2, HostGen.V17)]
    public static class G9903
    {
        public static ModuleState State;
        private const int Slot = 522;
        public const string ContractId = "G9903.D13.5.hediff-label-framememo.v1";
        public const string ContractDescription =
            "消除目标成本:Hediff.Label/LabelCap/LabelInBrackets 每帧重复求值执行括号拼接+取阶段。\n" +
            "1.7当前版本IL实读(宿主2cb3c7a43d312f98/15648256B):" +
            "get_Label(virt,50/16)=get_LabelInBrackets x1+get_LabelBase x1+String::Concat x2;" +
            "get_LabelCap(NON-virt,18/6)=get_Label x1+CapitalizeFirst(string,Def)x1;" +
            "get_LabelInBrackets(virt,40/14)=get_CurStage x3+NullOrEmpty x1。\n" +
            "机理:检查面板/健康页在同一渲染帧的 Layout/Repaint 多趟内反复取同一 hediff 标签,而 hediff 状态(严重度/阶段)" +
            "只在 tick 里变、同一 frameCount 内恒定(G2302/G1906 同款帧级记忆,已被本项目接受)。\n" +
            "★键=(实例身份哈希|Verse.RealTime.frameCount|方法token),不调用任何 getter 构造键 => 命中时三条 getter 本体全部跳过," +
            "彻底消掉 G504 当年『为造键仍调用 get_LabelInBrackets(get_CurStage x3)』的部分覆盖缺口。\n" +
            "CapitalizeFirst(string) 成本本体由已装 G502 承载(2 参重载 miss 分支落 1 参) => 4/4 目标成员全覆盖。\n" +
            "安全阀:取不到 frameCount 或非静态int => Validate直接Block,模块不装;null结果不缓存;有界字典512到顶整清;" +
            "任何异常=>Gate.Block+原样放行。R4:门槛是『同帧第2次调用』,非时间窗/节奏常量。";
        private const int MaxEntries = 512;
        private static readonly Dictionary<string, string> memo = new Dictionary<string, string>();
        private static FieldInfo _frame;
        private static int hits, misses, faults, clears, skipped;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        private static int Frame()
        {
            try
            {
                if (_frame == null) _frame = AccessTools.Field(typeof(RealTime), "frameCount");
                if (_frame == null || _frame.FieldType != typeof(int) || !_frame.IsStatic) return int.MinValue;
                return (int)_frame.GetValue(null);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9903", e); return int.MinValue; }
        }

        private static bool Prefix(MethodBase __originalMethod, object __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int frame = Frame();
            if (frame == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }          // 帧钟不可用 => 宁可不跳体
            try
            {
                string k = RuntimeHelpers.GetHashCode(__instance).ToString("x8") + "|" + frame.ToString() + "|" + __originalMethod.MetadataToken.ToString("x8");
                string v;
                if (memo.TryGetValue(k, out v)) { __result = v; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9903.prefix/" + Gate.Desc(e)); return true; }
        }

        private static void Postfix(MethodBase __originalMethod, object __instance, string __result)
        {
            if (__instance == null || !Gate.CanUse(State)) return;
            int frame = Frame();
            if (frame == int.MinValue) return;
            try
            {
                if (__result == null) { skipped++; return; }
                string k = RuntimeHelpers.GetHashCode(__instance).ToString("x8") + "|" + frame.ToString() + "|" + __originalMethod.MetadataToken.ToString("x8");
                if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                memo[k] = __result;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9903.postfix/" + Gate.Desc(e)); }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            return "G9903 已退役（Targets()=0，不挂载；与 G504 重复消除 Hediff.get_Label 的重复求值（同一目标、同一机制）；G504 以 LabelBase+LabelInBrackets 内容键精确命中无哈希碰撞风险，保留 G504）";
        }

        public static void Clear() { hits = misses = faults = clears = skipped = 0; if (memo != null) memo.Clear(); }
        public static string Report()
        {
            return "G9903 hits=" + hits + " misses=" + misses + " skipped=" + skipped + " clears=" + clears + " faults=" + faults + " entries=" + (memo == null ? -1 : memo.Count) + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Diagnostics()
        {
            return "G9903 命中=" + hits + "｜未命中=" + misses + "｜不缓存空结果=" + skipped +
                   "｜整表清空=" + clears + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜上界=" + MaxEntries;
        }
    }
}
