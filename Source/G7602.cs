// G7602 · MassUtility.GearAndInventoryMass 帧内重复 GearMass+InventoryMass 全量遍历收敛为每帧每 pawn 一次

// 合同：G7602.D13.3.gearinventorymass-frame-memo.v1
//
// 一、本模块消除的成本（条目详述逐字摘要）
//   "Mass 虽为 cacheable=true 但消费面几乎不传失效戳：商队/搬运 UI 批量 Mass 循环逐件全量重算+缓存写，
//    物品为 pawn 时再叠 5 段 parts 与库存遍历"：GearAndInventoryMass(Pawn) 每次调用都完整重算
//    GearMass（apparel+equipment 逐件 GetStatValue）与 InventoryMass（库存逐件遍历），
//    一帧内批量 UI 对同一批 pawn 反复求值，装备/库存在该帧内不变 ⇒ 结果同一帧内恒定却无缓存。
//
// 二、1.7 IL 实读（IL 索引精确命中 + 逐指令反汇编核对）




//     输入仅 Pawn 引用，输出只依赖该 pawn 的 apparel/equipment/inventory（帧内不变），
//     跳体无外部可观察差异。调用者 UnboundedEncumbrancePercent / EncumbrancePercent /
//     IsOverEncumbered / StatPart_GearAndInventoryMass 均在同帧反复求值同一 pawn。
//
// 三、覆盖度（覆盖声明）
//   条目点名仅 1 个方法 GearAndInventoryMass，本模块完整覆盖 ⇒ 可记「已修复」，模块归属 G7602。

//
// 四、安全阀 / 行为差异面
//   形态、codeSize、静态性、参数类型、返回类型任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；
//   负对照解析到不存在的哨兵方法 ⇒ 同样 Block。
//   运行期任何守卫失败/异常 ⇒ prefix return true 放行原实现（fail-safe，宁可多算一次绝不给错值）；
//   catch 分支绝不 return false。跨帧绝不缓存：帧号变即整表清空重算。
//   同帧内 pawn 装备/库存被改动的窄窗口有一帧滞后（与 G7500/G2406/G2381 帧级缓存同形）。
//   本方法批量调用面是「每帧多个不同 pawn」，故用 (帧号 + pawn 引用) 复合键的多槽表，
//   每帧至少命中 2 次才净收益；pawn 引用用引用相等（RuntimeHelpers.GetHashCode + ReferenceEquals）。
//
// 五、manifest 登记（统一接线，本文件只登记不自行注册）
//   Manifest 行建议：Id=G7602, Bind=nameof(G7602.Bind), Targets=G7602.Targets, Validate=G7602.Validate,

//     挂载点=RimWorld.MassUtility::GearAndInventoryMass(Verse.Pawn)（唯一挂载点，无其他模块占用已核）。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G7602", "MassUtility.GearAndInventoryMass 帧内重复 GearMass+InventoryMass 全量遍历收敛为每帧每 pawn 一次（帧级记忆+帧号/pawn引用复合键）", 2, HostGen.V17)]
    public static class G7602
    {
        public static ModuleState State;
        public const string ContractId = "G7602.D13.3.gearinventorymass-frame-memo.v1";

        public static string ContractDescription =
            "消除的成本： " +
            "每帧批量 Mass 循环对同一批 pawn 反复调用 MassUtility.GearAndInventoryMass(Pawn)， " +
            "每次都完整重算 GearMass（apparel+equipment 逐件 GetStatValue）与 InventoryMass（库存逐件遍历）， " +
            "装备/库存在该帧内不变 ⇒ 结果同一帧内恒定却无缓存。 " +
            "1.7 IL 实读 codeSize=14/6 指令、Public Static、float32(Pawn)、零写入零副作用， " +
            "可用 (帧号+pawn引用) 复合键做帧级记忆，行为等价消除。单方法完整覆盖 ⇒ 本条可记已修复。";

        private sealed class PawnRefComparer : IEqualityComparer<Pawn>
        {
            public static readonly PawnRefComparer Instance = new PawnRefComparer();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return p == null ? 0 : RuntimeHelpers.GetHashCode(p); }
        }

        private struct MemoSlot
        {
            public int frame;
            public float value;
            public int hits;
        }

        private static Dictionary<Pawn, MemoSlot> memo;
        private static int memoFrame = -1;
        private static long hits, misses, faults, evictions;
        // ★ RimLean 探针：Slot=manifest行号(688)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 685;
        private const int TargetCodeSize = 14;
        private const int MaxMemoPawns = 512;

        private static Type muType;
        private static Type pawnType;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static bool resolved;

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
                muType = AccessTools.TypeByName("RimWorld.MassUtility");
                pawnType = AccessTools.TypeByName("Verse.Pawn");
                if (muType == null || pawnType == null) return;
                mTarget = AccessTools.Method(muType, "GearAndInventoryMass", new Type[] { pawnType }, null);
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

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<Pawn, MemoSlot>(PawnRefComparer.Instance);
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, ref float __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                int frame = FrameCount();
                if (frame < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (frame != memoFrame)
                {
                    memo.Clear();
                    memoFrame = frame;
                }
                MemoSlot slot;
                if (memo.TryGetValue(pawn, out slot) && slot.frame == frame)
                {
                    slot.hits++;
                    memo[pawn] = slot;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    __state = 1;
                    __result = slot.value;
                    return false;
                }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, ref float __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                if (pawn == null) return;
                EnsureMemo();
                int frame = FrameCount();
                if (frame < 0) return;
                if (frame != memoFrame)
                {
                    memo.Clear();
                    memoFrame = frame;
                }
                if (memo.Count >= MaxMemoPawns)
                {
                    memo.Clear();
                    evictions++;
                }
                MemoSlot slot;
                slot.frame = frame;
                slot.value = __result;
                slot.hits = 0;
                memo[pawn] = slot;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            memoFrame = -1;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G7602要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G7602宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (muType == null) return "G7602原 RimWorld.MassUtility 类型缺失";
            if (pawnType == null) return "G7602原 Verse.Pawn 类型缺失";
            if (mTarget == null) return "G7602原 GearAndInventoryMass(Verse.Pawn) 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G7602原 Verse.RealTime.frameCount 不再是 static int";
            if (!mTarget.IsStatic) return "G7602锚点①失败：目标方法不再是 static";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != pawnType)
                return "G7602锚点①失败：参数不再是单个 Verse.Pawn";
            if (mTarget.ReturnType != typeof(float)) return "G7602锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G7602锚点①失败：目标方法所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                int code = mTarget.GetMethodBody().GetILAsByteArray().Length;
                if (code != TargetCodeSize)
                    return "G7602锚点②失败：codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G7602锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(muType, "GearAndInventoryMass_NonexistentXYZ", Type.EmptyTypes, null) != null)
                return "G7602锚点③失败：负对照解析到了";
            if (memo == null) memo = new Dictionary<Pawn, MemoSlot>(PawnRefComparer.Instance);
            return null;
        }

        public static string Report()
        {
            return "G7602 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜淘汰=" + evictions + "｜记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G7602 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 淘汰=" + evictions + " 记忆帧=" + memoFrame
                 + " 记忆尺寸=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }
    }
}
