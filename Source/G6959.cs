using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   成本锚：D1.2 #L35（物理行，逐字读 + ascii()/repr 自证）
    //   【标题/详述逐字】成本本体 = "注销 flush 时 BucketOf(t).Remove(t) 的 List 线性查找
    //     （O(注销数×桶内条目数) 尖峰）"。标题分号后 "RemoveAllFromMap/RemoveWhere 低频全桶清扫"
    //     及详述 "仅地图废弃/迁移等低频事件触发…记录备查" 明确排除出热路径成本本体。
    //   ⇒ 核查「注销走 List.Remove 线性查找 + 批量销毁同 tick 退化 O(n²) 是否同一成本面」
    //     逐字裁定：**是同一成本面**，O(n²) 是同一 List.Remove 在 k 个注销下的规模放大，
    //     不是并列第二独立成本本体；RemoveAllFromMap/RemoveWhere 属加载/卸载一次性备查。
    //
    //   1.7 宿主现场 IL（宿主 sha16 d55aa8e47fa3c546）:
    
    //       逐 t: BucketOf(t) -> List<Thing>::Remove(t); i++; 再 thingsToDeregister.Clear()
    //     Verse.TickList::BucketOf(Thing t) = Math.Abs(t.GetHashCode()) % TickInterval 取 thingLists[idx]
    //     Verse.TickList 字段真名: thingLists / thingsToRegister / thingsToDeregister（List<Thing>）
    //     补丁实参名（1.7 真名）: RegisterThing(t) / DeregisterThing(t) /
    //       BucketOf(t) / RemoveWhere(predicate) / Tick() 无参。
    //
    //   机制（[HarmonyPrefix] 批量注销，fail-open）:
    //     Prefix 挂 TickList::Tick()。当待注销队列 k 达到阈值时：
    //       ① 以 HashSet<Thing> 收集待注销集；② 若 thingsToRegister 与其有交集 ⇒ 整体放行原版
    
    //        Remove 若遇"同 t 先注册后注销"会与顺序陷阱冲突 ⇒ 无交集才批量，有交集降级不优化）；
    //       ③ 无交集时按 BucketOf(t) 分桶，每桶一次 RemoveAll(set.Contains)（保序、按引用相等），
    //        整体把 O(k×桶规模) 降为 O(k + 桶规模之和)；④ 清空 thingsToDeregister，
    //        使原版注销循环 0 次迭代、注册 flush 与 DoTick 照常执行（return true 放行原版）。
    //   零行为变化论证：无交集 ⇒ 注册 flush 不引入任何待注销 t ⇒ 提前 Remove 与原版"注册后
    //     Remove"作用于同一批桶内元素；List.Remove 与 RemoveAll 均保序、均按引用相等；桶最终
    
    //   ⚠ 形态张力如实登记：Prefix 提前写宿主字段 thingsToDeregister.Clear()（同类 G6943/G6950
    
    //     提前 Clear 与"原版末尾 Clear"净效果一致（空列表 Clear 幂等），属手段非行为变化；
    //     该形态是否可接受由等价性审查判定。缓存/失效：本方案无跨调用缓存，每次实时读当前
    
    //   ⚠ 残留差异面（behavior_risk = MEDIUM）：BucketOf 为私有方法，用 AccessTools 反射
    //     Invoke；若 1.7 宿主换代后 BucketOf 语义漂移，Validate 锚点（Targets/字段/方法）不符
    //     即 Block。任何异常 / State off / 字段探测失败 / 桶为 null 一律 return true 放行原版。
    //
    //   能失败的检验：构造同 tick 大量注销（>500 投射物/弹头销毁）场景，测 TickList.Tick()
    //     开头 flush 段耗时：补丁后应从 O(注销数×桶内条目数) 降为约 O(注销数+桶规模)，且每
    //     tick 被 tick 的 thing 集合与顺序与原版逐帧一致。若仍随桶规模线性增长、或 tick 集合
    //     出现增删/顺序差异（尤其注册∩注销非空场景）⇒ 检验失败、本方案不成立。
    
    //     BucketOf；G1507 仅含 RemoveWhere 字面（不同挂载点、世界池取值器），非同挂载目标。Core.cs
    //     共存表无本挂载点。⇒ 无既有覆盖、无同挂载目标、无重复覆盖冲突。
    //   形态：namespace RimLean / [LeanModule("G6959",...,HostGen.V17), HarmonyPatch] /
    //     Bind(ModuleState) / 纯 [HarmonyPrefix] / 探针槽位为私有常量 Slot /
    //     Validate() 主动 Block 是正确防崩设计。
    //     静态审查通过 ≠ 运行验证；编译、安装与运行验证由整体构建流程统一执行。
    // =====================================================================
    [LeanModule("G6959", "TickList same-tick deregistration batch flush (O(k+N) fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6959
    {
        public static ModuleState State;
        public const string ContractId = "G6959.D1.2.00035.ticklist-dereg-batch.v1";
        public const string ContractDescription =
            "What: D1.2 #L35 verbatim: TickList.Tick flush deregisters each t via\n" +
            "  BucketOf(t).Remove(t), a List linear scan; k deregistrations in one tick cost O(k x bucketSize).\n" +
            "  The RemoveAllFromMap/RemoveWhere full-bucket sweep is explicitly low-frequency load/unload\n" +
            "  (record only), NOT a second runtime cost plane. 1.7 IL read: Tick() IL is the\n" +
            "  per-t BucketOf+Remove loop; registration flush IL runs BEFORE it.\n" +
            "How: ONE [HarmonyPrefix] on TickList::Tick(). For k >= threshold, build HashSet<Thing> of the\n" +
            "  dereg queue; if thingsToRegister intersects it, pass through untouched (avoids the\n" +
            "  register-then-deregister ordering trap). Otherwise group by BucketOf(t) and do ONE\n" +
            "  RemoveAll(set.Contains) per bucket (preserves order, reference equality), then clear the\n" +
            "  dereg queue so the original dereg loop runs 0 iterations; return true so registration flush\n" +
            "  and the DoTick loop run exactly as vanilla. O(k x bucketSize) -> O(k + totalBucketSize).\n" +
            "Equivalence: with no register/deregister intersection the registration flush introduces none\n" +
            "  of the deregistered things, so early removal hits the identical bucket contents; List.Remove\n" +
            "  and RemoveAll are both order-preserving and reference-equal; the ticked thing set/order is\n" +
            "  frame-identical. Registered residual surface (MEDIUM): clearing the host field early is\n" +
            "  semantically identical to vanilla's own IL Clear (idempotent on empty), but is a host\n" +
            "  field write unlike the zero-write cache shape of G6943/G6950 -> subject to the gate.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / fields+methods present / Prefix sig);\n" +
            "  any mismatch => Block; any exception / State off / probe miss / null bucket => passthrough.\n" +
            "Boundary: standalone candidate; no deployment or runtime activation.\n";
        public const string CoveredEntries =
            "Covers D1.2#00035 (#L35), one row. Named cost\n" +
            "  is the single BucketOf(t).Remove(t) List linear scan; the same-tick O(n^2) blowup is its\n" +
            "  scale amplification, NOT a second plane. Batching removes the full named body. Coexist:\n" +
            "  precise method-level grep of the source tree for TickList::Tick/DeregisterThing/BucketOf = 0\n" +
            "  real Harmony hits; G1507 RemoveWhere is a different patch target (world pool). No conflict.\n";
        public const string BehaviorRisk = "MEDIUM";

        private const int BatchThreshold = 16;

        private static FieldInfo fReg, fDereg, fLists;
        private static MethodInfo mBucketOf;
        private static FieldInfo fVersion;
        private static bool resolved, resolveFailed;

        private static long calls, batches, skipped, passthroughs, faults, removed;
        // ★ RimLean 专用探针：Slot=模块清单行号(394)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 393;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(TickList), "Tick", Type.EmptyTypes);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(TickList)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool EnsureResolved()
        {
            if (resolved) return true;
            if (resolveFailed) return false;
            try
            {
                fReg = AccessTools.Field(typeof(TickList), "thingsToRegister");
                fDereg = AccessTools.Field(typeof(TickList), "thingsToDeregister");
                fLists = AccessTools.Field(typeof(TickList), "thingLists");
                mBucketOf = AccessTools.Method(typeof(TickList), "BucketOf", new Type[] { typeof(Thing) });
                fVersion = AccessTools.Field(typeof(List<Thing>), "_version");
                resolved = (fReg != null && fDereg != null && fLists != null && mBucketOf != null);
                if (!resolved) resolveFailed = true;
                return resolved;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6959", e); resolveFailed = true; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6959 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6959 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6959 anchor fail: Targets()=" + tg.Length + ", require 1.";
            if (!EnsureResolved())
                return "G6959 anchor fail: host members (thingsToRegister/thingsToDeregister/thingLists/BucketOf) not all present, Block.";
            MethodInfo pre = typeof(G6959).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6959 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 1 || pps[0].ParameterType != typeof(TickList))
                return "G6959 anchor fail: Prefix not (TickList)->bool.";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(TickList __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Thing> dereg = fDereg.GetValue(__instance) as List<Thing>;
                List<Thing> reg = fReg.GetValue(__instance) as List<Thing>;
                if (dereg == null || reg == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int k = dereg.Count;
                if (k < BatchThreshold) { passthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }

                HashSet<Thing> dset = new HashSet<Thing>();
                for (int i = 0; i < k; i++) dset.Add(dereg[i]);
                // Register-then-deregister ordering trap: bail out to vanilla untouched.
                for (int i = 0; i < reg.Count; i++)
                    if (dset.Contains(reg[i])) { passthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // Group by the REAL host BucketOf (private method, reflected) so we touch
                // exactly the buckets vanilla would have touched.
                Dictionary<List<Thing>, HashSet<Thing>> byBucket =
                    new Dictionary<List<Thing>, HashSet<Thing>>();
                for (int i = 0; i < k; i++)
                {
                    Thing t = dereg[i];
                    List<Thing> b = mBucketOf.Invoke(__instance, new object[] { t }) as List<Thing>;
                    if (b == null) { passthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }  // no mutation done yet -> safe
                    HashSet<Thing> s;
                    if (!byBucket.TryGetValue(b, out s)) { s = new HashSet<Thing>(); byBucket[b] = s; }
                    s.Add(t);
                }
                foreach (KeyValuePair<List<Thing>, HashSet<Thing>> kv in byBucket)
                {
                    HashSet<Thing> s = kv.Value;
                    removed += kv.Key.RemoveAll(x => s.Contains(x));
                }
                dereg.Clear();   
                batches++;
                if (meter) ModuleProbe.Hit(Slot);
                return true;     // registration flush + (empty) dereg loop + DoTick run as vanilla
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6959.TickListDeregBatch/" + Gate.Desc(e));
                return true;     // fail-open: never break vanilla on any exception
            }
        }

        public static void Clear()
        {
            calls = batches = skipped = passthroughs = faults = removed = 0;
        }

        public static string Report()
        {
            return "G6959 TickList批量注销: 调用=" + calls + "｜批量=" + batches + "｜放行=" + passthroughs + "｜已移除=" + removed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6959 TickList dereg batch: calls=" + calls + ", batches=" + batches +
                   ", passthroughs=" + passthroughs + ", removed=" + removed + ", faults=" + faults;
        }
    }
}
