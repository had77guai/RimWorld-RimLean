using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.AreaSource.Prune 每次 gather 对 areaToBits 的**全部键**
    // 逐个调 List<Area>.Contains 在 map.areaManager.AllAreas 上做线性查找，
    // 区域数 A 时呈 A² 级线性查杀，且与脏格数无关（每次 gather 的固定开销）。
    //
    
    
    //   AreaSource.Prune（67 条指令）
    
    
    
    
    
    
    
    
    //     第二个循环：NativeBitArray::Dispose + areaToBits.Remove + areaToDeltas.Remove
    
    
    //   Prune 的调用点恰 2 处（AreaSource::UpdateIncrementally / AreaSource::ComputeAll），
    //   两个都是每 gather 至多一次 ⇒ 本机制无频率副作用，只改单次内部的查杀方式。
    //
    // ⚠ 并发面（这是本模块设计上最要紧的一处）：PathFinderMapData.GatherData 用
    
    //   Parallel::ForEach(IReadOnlyList<IPathFinderDataSource>, Action<IPathFinderDataSource>)）
    //   ⇒ 不同地图的 AreaSource.UpdateIncrementally **可能落在不同线程池线程上并行执行**。
    //   故本模块**不使用任何裸静态可变状态**：哈希集按 **AreaSource 实例**挂在
    //   ConditionalWeakTable（弱键，地图销毁不泄漏），Prefix 建、同一实例的 Prune 消费，
    //   同一线程内前后脚 ⇒ 无竞态。
    //
    // 为什么换哈希不改变行为：
    //   List<T>.Contains 与 HashSet<T>.Contains 用的是**同一个** EqualityComparer<T>.Default。
    //   Area 未覆写 Equals/GetHashCode（逐条取证未发现覆写点）⇒ 两者都是引用相等，
    //   判定结果逐个键完全相同。Prune 只**读** AllAreas（不改），Prefix 建集到 Prune 结束之间
    //   AllAreas 不可能变化 ⇒ 哈希快照与列表快照等价。
    //   且哈希集是**每次 Prune 现建现弃**的短命对象，不跨调用持有 ⇒ 不存在与原版失同步的问题。
    //
    
    //   取证：Verse.AreaSource 1.7 = 6 个方法，方法体规范化哈希全部相同 ⇒ 断言全部落在未改动的方法体上）。
    //   本模块消除的是该条目两个成本主张中的**第二个**（Prune 的 O(A²) 线性查杀）。
    //   ⚠ **第一个主张未消除**：UpdateIncrementally 遇到 areaToBits 缺失的区域时，
    //     仍要从头遍历 cellCount 把 BoolGrid InnerGrid 逐位 Set 进新位图（ComputeAll 则是
    //     对所有区域做同样的全图拷贝）。这是原生/托管类型边界的结构性成本——
    //     位图内容必须与 BoolGrid 完全一致才能被 A* 读到，省掉它等于让寻路按陈旧区域成本走
    //     ⇒ 行为风险 HIGH，本模块不做。
    //   ⇒ 本条为**部分覆盖**：只消除了 Prune 的线性查杀，另一半所指成本仍未消除，不得记「已修复」。模块 G274 只负责 Prune 这一半（与模块 G253 对同一区域拷贝问题的判定一致）。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐字写明。
    // R4（生效性闸）：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是「该区域键是否在
    //   AllAreas 快照里」，与 tick/帧节奏、计数阈值都无关 ⇒ R4 不适用，特此写明「无窗口」，
    //   以免下游误套别片的节奏常量。
    [LeanModule("G274", "AreaSource.Prune 区域存活判定的 O(A^2) 线性查杀消除", 2, HostGen.V17), HarmonyPatch]
    public static class G274
    {
        public static ModuleState State;
        public const string ContractId = "G274.D3.1.areasource-prune-oa2.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.1-DD2-021，两个主张中的第二个）\n" +
            "Verse.AreaSource.Prune 每次 gather 对 areaToBits 的全部键逐个调 List<Area>.Contains 在\n" +
            "map.areaManager.AllAreas 上做线性查找，区域数 A 时呈 A² 级线性查杀，且与脏格数无关\n" +
            "（每次 gather 的固定遍历开销）。\n" +
            "1.7 IL 实读（按运行时操作码表逐指令解码，全程序集 90,... 个方法体 / 2,...,... 条指令；未知操作码 0、\n" +
            "边界越界 0、末偏移未精确落到 body 长度者 0、0xFE 前缀指令 29,... 条）\n" +
            "  AreaSource.Prune（67 条）：IL ldfld Map::areaManager / IL callvirt get_AllAreas\n" +
            "    / IL ldfld areaToBits / IL callvirt Dictionary::get_Keys\n" +
            "    / IL callvirt List<Area>::Contains(Area)  <= 恰 1 处，线性查杀，A² 的来源\n" +
            "    / IL brtrue.s 跳过 / IL List<Area>::Add -> tmpToPrune\n" +
            "    / 第二循环 NativeBitArray::Dispose + areaToBits.Remove + areaToDeltas.Remove\n" +
            "  Prune 调用点恰 2 处（AreaSource::UpdateIncrementally / AreaSource::ComputeAll），\n" +
            "  两者每 gather 至多一次 ⇒ 本机制不改变调用频率，只改单次内部查杀方式。\n" +
            "改什么\n" +
            "  · Prefix(AreaSource)：把 map.areaManager.AllAreas 建成 HashSet<Area> 快照，按实例挂。\n" +
            "  · Transpiler(Prune)：在 IL 的 ldloc.0 之前插入 ldarg.0（把 this 压栈），\n" +
            "    并把 IL 的 List<Area>::Contains 就地换成 G274.AreaSetContains(AreaSource,List<Area>,Area)。\n" +
            "    栈型严格等价：原为 [list, area] -> bool，改后为 [this, list, area] -> bool。\n" +
            "    brtrue.s 与其后的 tmpToPrune.Add / Dispose / Remove **一条指令未动**。\n" +
            "为什么换哈希不改变行为\n" +
            "  List<T>.Contains 与 HashSet<T>.Contains 用**同一个** EqualityComparer<T>.Default；\n" +
            "  Area 未覆写 Equals/GetHashCode ⇒ 两者都是引用相等 ⇒ 逐个键判定结果相同。\n" +
            "  Prune 只读 AllAreas 不修改它 ⇒ Prefix 建集到 Prune 结束期间快照有效。\n" +
            "并发面（本模块设计上最要紧的一处）\n" +
            "  GatherData 用 **Parallel.ForEach** 派发 13 个数据源（IL 实读 IL 与 IL 两处\n" +
            "  Parallel::ForEach）⇒ 不同地图的 AreaSource.UpdateIncrementally 可能落在不同线程池线程\n" +
            "  上并行执行。故本模块**不使用任何裸静态可变状态**：哈希集按 AreaSource 实例挂在\n" +
            "  ConditionalWeakTable（弱键，地图销毁不泄漏），Prefix 建、同一实例的 Prune 消费、\n" +
            "  同一线程内前后脚 ⇒ 无竞态。哈希集是每次 Prune 现建现弃的短命对象，不跨调用持有。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块消除的是 Prune 的 O(A²) 线性查杀。\n" +
            "  · 本条**另一半成本未被消除**：UpdateIncrementally 对新区域仍要从头遍历 cellCount 把\n" +
            "    BoolGrid InnerGrid 逐位 Set 进新 NativeBitArray（ComputeAll 则是对所有区域做同样的\n" +
            "    全图拷贝）。这是原生/托管类型边界的结构性成本——位图内容必须与 BoolGrid 完全一致\n" +
            "    才能被 A* 读到，省掉它等于让寻路按陈旧区域成本走 ⇒ 行为风险 HIGH，本模块不做。\n" +
            "  · 本模块也**不**减少 Prune 的遍历次数：它仍要遍历 areaToBits 的全部键（这是判定\n" +
            "    「哪些区域的位图该释放」的必要工作），只是把每次判定的代价从 O(A) 降到 O(1)。\n" +
            "  · 因此本条为**部分覆盖**，**不得**记「已修复」。⚠ 订正：本行原写「记『已解决』（D）」—— **该判据已被证伪并撤回**：落 D 的前提是「机制空间为空（改不动）」，而本条全图位网格拷贝那一半的机制空间**非空**（Area::get_InnerGrid 全程序集仅 3 个调用点、DataForArea 仅 1 个、宿主 BoolGrid 自带写集完备的脏标志、模块 G3503 已用同形态「物化 + 作废」通过审查）⇒ 与同面同判的相邻条目一致 ⇒ 条目结论**仍有部分未覆盖**。**本模块仍只覆盖 Prune 那半**。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态判据门\n" +
            "    （该区域键是否在 AllAreas 快照内）。\n" +
            "  · 超时熔断：无需超时。判据是一次哈希查询，无挂起状态。\n" +
            "  · 同宿主其他补丁不抢共享退避预算：本模块**不持有任何共享退避预算**。\n" +
            "  · 异常路径清理：Prefix 或查询出现任何异常 ⇒ 自我 Block 并**退回原版 List.Contains**\n" +
            "    （判定结果不变，只是慢一点），绝不在半建集状态下改变判定。\n" +
            "  · 生效形态限制：仅对 Verse.AreaSource.Prune 生效。\n" +
            "  · 锚点命中数不等于 1（List<Area>::Contains 变成 0 处或 2 处 / Prune 指令数变化）\n" +
            "    ⇒ Validate 直接 Block 本模块、transpiler 原样放行，成本复现（fail-closed）。\n" +
            "R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是「该区域键是否在 AllAreas\n" +
            "  快照里」，与 tick/帧节奏、计数阈值无关，R4 不适用。显式写明「无窗口」，以免下游误套\n" +
            "  别片的节奏常量。\n";

        private const int ExpectedPruneInstr = 67;
        private const int ExpectedUpdateInstr = 104;

        private static MethodBase Prune;
        private static MethodBase UpdateIncr;
        private static FieldInfo FMap;
        private static FieldInfo FAreaToBits;
        private static FieldInfo FAreaManager;
        private static MethodBase MListContainsArea;
        private static MethodBase AreaSetContainsFn;

        private static readonly ConditionalWeakTable<AreaSource, HashSet<Area>> Snapshots =
            new ConditionalWeakTable<AreaSource, HashSet<Area>>();

        // ★ RimLean 特敏探针：Slot=manifest行号（88）；打点见AreaSetContains（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 87;
        private static long prunes, lookups, hits, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Prefix：为本次 Prune 建一份 AllAreas 哈希快照 ─────────────────────────
        [HarmonyPrefix]
        private static void Prefix(AreaSource __instance)
        {
            if (!Gate.CanUse(State)) return;              // 运行时降级门：原样执行
            try
            {
                Map m = (Map)FMap.GetValue(__instance);
                if (m == null) return;
                AreaManager am = (AreaManager)FAreaManager.GetValue(m);
                if (am == null) return;
                List<Area> all = am.AllAreas;
                HashSet<Area> s = new HashSet<Area>();
                if (all != null)
                    for (int i = 0; i < all.Count; i++) s.Add(all[i]);
                Snapshots.Remove(__instance);
                Snapshots.Add(__instance, s);
                Interlocked.Increment(ref prunes);
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref faults);
                Snapshots.Remove(__instance);             // 拿不到快照 ⇒ 查询侧退回原版 List.Contains
                Gate.Block(State, "G274.建快照/" + Gate.Desc(e));
            }
        }

        // ── 替换体：站在 List<Area>.Contains 的位置上 ────────────────────────────
        public static bool AreaSetContains(AreaSource inst, List<Area> allAreas, Area a)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return allAreas != null && allAreas.Contains(a); }
            Interlocked.Increment(ref lookups);
            try
            {
                HashSet<Area> s;
                if (inst == null || !Snapshots.TryGetValue(inst, out s) || s == null || a == null)
                { if (meter) ModuleProbe.Miss(Slot); return allAreas != null && allAreas.Contains(a); }      // fail-closed：退回原版
                if (s.Contains(a)) { Interlocked.Increment(ref hits); if (meter) ModuleProbe.Hit(Slot); return true; }
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref fallbacks);
                Gate.Block(State, "G274.查集合/" + Gate.Desc(e));
                // fail-closed：判定结果必须与原版一致 ⇒ 退回原版线性 Contains。
                try { return allAreas != null && allAreas.Contains(a); } catch (Exception ex) { Probe.ReportException(Slot, "G274", ex); return false; }
            }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            Prune = AccessTools.Method(typeof(AreaSource), "Prune", new Type[0]);
            if (Prune != null) list.Add(Prune);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G274要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G274宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Prune = AccessTools.Method(typeof(AreaSource), "Prune", new Type[0]);
            if (Prune == null) return "G274原Verse.AreaSource.Prune()缺失（补丁靶不存在）";
            UpdateIncr = AccessTools.Method(typeof(AreaSource), "UpdateIncrementally",
                new Type[] { typeof(IEnumerable<PathRequest>), typeof(List<IntVec3>) });
            if (UpdateIncr == null) return "G274原AreaSource.UpdateIncrementally(IEnumerable<PathRequest>,List<IntVec3>)缺失（负对照宿主）";

            FMap = AccessTools.Field(typeof(AreaSource), "map");
            if (FMap == null) return "G274原AreaSource.map字段缺失（快照来源不存在）";
            FAreaToBits = AccessTools.Field(typeof(AreaSource), "areaToBits");
            if (FAreaToBits == null) return "G274原AreaSource.areaToBits字段缺失（被遍历的键集合不存在）";
            FAreaManager = AccessTools.Field(typeof(Map), "areaManager");
            if (FAreaManager == null) return "G274原Map.areaManager字段缺失（AllAreas 来源不存在）";
            if (AccessTools.Property(typeof(AreaManager), "AllAreas") == null)
                return "G274原Verse.AreaManager.AllAreas 属性缺失（快照来源不存在）";

            MListContainsArea = AccessTools.Method(typeof(List<Area>), "Contains", new Type[] { typeof(Area) });
            if (MListContainsArea == null) return "G274原List<Area>.Contains(Area)缺失（查杀锚点不存在）";
            AreaSetContainsFn = AccessTools.Method(typeof(G274), "AreaSetContains");
            if (AreaSetContainsFn == null || !AreaSetContainsFn.IsStatic)
                return "G274替换体AreaSetContains缺失或非静态（替换体必须为静态方法，Transpiler 降为 call 的前提）";

            // ★ 锚点：Prune 内 List<Area>.Contains 必须恰为 1。
            List<G240.Ins> pb; string why;
            if (!TryDecode(Prune, out pb, out why)) return "G274原AreaSource.Prune IL 解码失败：" + why;
            if (pb.Count != ExpectedPruneInstr)
                return "G274原AreaSource.Prune 指令条数=" + pb.Count + "，要求" + ExpectedPruneInstr;
            int nContains = CountCall(pb, MListContainsArea, OpCodes.Call) + CountCall(pb, MListContainsArea, OpCodes.Callvirt);
            if (nContains != 1)
                return "G274原AreaSource.Prune 内 List<Area>.Contains 命中数=" + nContains + "，要求1（线性查杀锚点）";
            
            int atContains = -1;
            ParameterInfo[] containsParams = MListContainsArea.GetParameters();
            for (int i = 0; i < pb.Count; i++)
            {
                if (pb[i].opcode != OpCodes.Callvirt && pb[i].opcode != OpCodes.Call) continue;
                MethodBase got = pb[i].operand as MethodBase;
                if (got == null || got.Name != MListContainsArea.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != MListContainsArea.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != containsParams.Length) continue;
                bool sameParams = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != containsParams[k].ParameterType.FullName) { sameParams = false; break; }
                if (sameParams) { atContains = i; break; }
            }
            if (atContains < 2)
                return "G274原AreaSource.Prune 内 List<Area>.Contains 前导指令不足（索引=" + atContains + "，要求至少有 2 条前导指令）";
            if (pb[atContains - 2].opcode != OpCodes.Ldloc_0 || pb[atContains - 1].opcode != OpCodes.Ldloc_2)
                return "G274原AreaSource.Prune 内 List<Area>.Contains 前导两条顺序不符：at-2=" + pb[atContains - 2].opcode.Name + "、at-1=" + pb[atContains - 1].opcode.Name + "，要求 at-2=Ldloc_0（AllAreas 列表）、at-1=Ldloc_2（当前键，宿主栈形 [list,area]）";
            int nContainsRd = CountCall(pb, MListContainsArea, OpCodes.Call);
            if (nContainsRd != 0)
                return "G274负对照失败：Prune 内 List<Area>.Contains 的 **call** 命中数=" + nContainsRd +
                       "，要求0（原版是 callvirt ⇒ 证明该计数器能返回 0）";
            int nKeys = CountCall(pb, AccessTools.Method(typeof(Dictionary<Area, Unity.Collections.NativeBitArray>), "get_Keys", new Type[0]),
                                  OpCodes.Call) + CountCall(pb, AccessTools.Method(typeof(Dictionary<Area, Unity.Collections.NativeBitArray>), "get_Keys", new Type[0]), OpCodes.Callvirt);
            if (nKeys != 1)
                return "G274原AreaSource.Prune 内 areaToBits.get_Keys 命中数=" + nKeys + "，要求1（被遍历键集合锚点）";
            int nDispose = CountCall(pb, AccessTools.Method(typeof(Unity.Collections.NativeBitArray), "Dispose", new Type[0]),
                                    OpCodes.Call) + CountCall(pb, AccessTools.Method(typeof(Unity.Collections.NativeBitArray), "Dispose", new Type[0]), OpCodes.Callvirt);
            if (nDispose != 1)
                return "G274原AreaSource.Prune 内 NativeBitArray.Dispose 命中数=" + nDispose + "，要求1（陈旧位图释放锚点）";

            // ★ 负对照：UpdateIncrementally 内 List<Area>.Contains 必为 0（证明同一计数器在另一方法上返回 0）。
            List<G240.Ins> ub;
            if (!TryDecode(UpdateIncr, out ub, out why)) return "G274负对照 UpdateIncrementally IL 解码失败：" + why;
            if (ub.Count != ExpectedUpdateInstr)
                return "G274负对照 UpdateIncrementally 指令条数=" + ub.Count + "，要求" + ExpectedUpdateInstr;
            int nContainsU = CountCall(ub, MListContainsArea, OpCodes.Call) + CountCall(ub, MListContainsArea, OpCodes.Callvirt);
            if (nContainsU != 0)
                return "G274负对照失败：UpdateIncrementally 内 List<Area>.Contains 命中数=" + nContainsU + "，要求0";

            return null;
        }

        // ── Transpiler：把 List<Area>.Contains 换成实例键控的哈希查询 ─────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (MListContainsArea == null || AreaSetContainsFn == null) return body;
            List<CodeInstruction> pristine = IL.Copy(body);   // 失败回退用未改副本，避免半改写流（operand 已换但 Insert 未成）
            try
            {
                int at = -1, hits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].operand != (object)MListContainsArea) continue;
                    if (body[i].opcode != OpCodes.Callvirt && body[i].opcode != OpCodes.Call) continue;
                    at = i; hits++;
                }
                if (hits != 1 || at < 2) { IL.One(State, hits); return body; }   // 命中数≠1 ⇒ 原样放行
                if (body[at - 1].opcode != OpCodes.Ldloc_2) { IL.One(State, 0); return body; }
                if (body[at - 2].opcode != OpCodes.Ldloc_0) { IL.One(State, 0); return body; }
                body[at].operand = AreaSetContainsFn;
                
                // 时 MonoMod/Harmony 导入非虚静态目标抛 MissingMethodException，Prune JIT 到该指令即炸。
                
                body[at].opcode = OpCodes.Call;
                body.Insert(at - 2, new CodeInstruction(OpCodes.Ldarg_0));       // [list,area] -> [this,list,area]
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G274.改写/" + Gate.Desc(e));
                return pristine;
            }
        }

        public static void Clear()
        {
            prunes = lookups = hits = fallbacks = faults = 0;
        }

        public static string Report()
        {
            return "G274 Prune执行=" + prunes + "｜哈希判定次数=" + lookups + "｜判为存活=" + hits + "｜fail-closed退回线性=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G274 Prune 执行=" + prunes + "｜哈希判定次数=" + lookups + "｜判为存活=" + hits +
                "｜fail-closed退回线性=" + fallbacks + "｜故障=" + faults +
                "｜Prune 指令条数指纹=" + ExpectedPruneInstr;
        }

        // ── IL 走步器（与 G240/G253 同一份实现）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;
            t[0x1F] = 2;
            t[0x22] = 5;
            t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G274", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G274", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }
    }
}
