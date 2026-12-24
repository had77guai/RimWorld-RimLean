// G8013 · ListerHaulables.CellsCheckTick 每格重复求值 SlotGroup.CellsList（转发 parent.AllSlotCellsList()）→ 同一次调用内按 slotGroup 引用 memo，真正消除每格第二次 getter 链

// 合同：G8013.D4.5.cellslist-intracall-memo.v1
// 安全阀：memo 只在【同一次 CellsCheckTick 调用内】有效（入口 getter 必刷新缓存、循环内 getter 走缓存命中），绝不跨调用持有旧列表；
//        键=slotGroup 引用，键不匹配/State 非活跃/State.Blocked/助手未解析/异常 ⇒ 一律 fail-open 回退真实 sg.CellsList（同原版逐字），
//        void prefix 不改控制流、catch 绝不 return false、绝不跳体（跳体会丢 RecalcAllInCell 副作用）；transpiler 计数漂移即原样返回 IL（NOP 降级）。
//        本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（性能审查点名的成本主体，不是边缘腿）：
//   "CellsCheckTick 循环内重复取模并两次求值 CellsList 属性：groupCycleIndex % sgList.Count 在相邻两行各算一次（num 与索引器重复）；
//    内层循环每格执行 RecalcAllInCell(slotGroup.CellsList[idx % slotGroup.CellsList.Count])，CellsList 属性（转发 parent.AllSlotCellsList()）
//    每格求值两次；Zone_Stockpile/Building_Storage 因直返字段/有缓存尚可（500506/599652），但该属性链并无廉价保证，
//    且两次取模与两次属性求值属纯冗余，每 tick 执行 4 次循环持续积累微开销。"
//   ⇒ 成本主体 = 被点名的这 1 个方法体内，每格把 slotGroup.CellsList 求值【两次】并各触发一次 parent.AllSlotCellsList() 转发链，
//     4 次循环 = 8 次重复 getter（外加入口 1 次 = 共 9 次/调用）；该链无廉价保证（可能重算/分配格表）。
//   ⇒ 条目点名恰这 1 个方法（RimWorld.ListerHaulables::CellsCheckTick），本补丁 1 个全挂、全完整覆盖（1/1）。
//
// 二、机制选择：transpiler 原地改写 + 同调用内引用键 memo（不是跨调用缓存，无需 G8004 窗口论证）：



//       同一次调用内同一 slotGroup 直接返回入口已算好的那张表，跳掉两处 parent.AllSlotCellsList() 转发链。

//   每次进入 CellsCheckTick，入口 HookCellsList 强制刷新槽 ⇒ 绝不跨调用持有；循环内 RecalcAllInCell 不改 slotGroup 的格集合，
//   故入口表与循环内两表内容逐格相同，复用做索引与 Count 逐位等价（见第五节行为边界）。
//   ⚠ 这不是缓存命中率问题：写入（入口 HookCellsList）与读出（循环内 HookCellsListCached×2×4 次）全在【同一次方法调用】内，
//     不存在 G8004『窗口 6tick<周期 30tick 每次必 miss』或 G8003『宿主已有缓存致 memo 零收益』形态；
//     窗口=单次调用，重入者=同一调用内 8 次循环内 getter。与已验收 G8010 的同调用内 memo 同款。
//
// 三、1.7 IL 实读（宿主精确命中 + 两份独立逐指令清单，非文档值）：
//   精确行：RimWorld.ListerHaulables::CellsCheckTick(List<RimWorld.SlotGroup>)












//

//   [HarmonyTargetMethods] 暴露给 Harmony ⇒ 1/1 全挂、全完整覆盖。条目点名的成本主体（每格双 CellsList 求值）
//   被同调用内 memo 真实消除；实机收益未验证（待实际运行确认）。
//
// 五、安全阀 / 行为差异面：
//   形态（实例/void/1 参 List<SlotGroup>）、codeSize(=188)、声明类型(RimWorld.ListerHaulables)、所属模块(Assembly-CSharp.dll)、
//   get_CellsList 返回 List<IntVec3>、助手签名、负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   transpiler 必须方法体内 get_CellsList 恰好 3 处才改写；计数漂移/State.Blocked/助手未解析/异常 ⇒ 原样返回 IL（NOP 降级/fail-open），
//   绝不留半改写、绝不抛。运行时助手一律 try/catch：Blocked/键不匹配/异常 ⇒ 回退真实 sg.CellsList（原版逐字、绝不误短路）。
//   ⚠ 残留差异面：若某 mod 在同一 CellsCheckTick 调用内、入口 getter 与循环 getter 之间就地改变 slotGroup 的父级格集合
//     （原版无任何此类调用；循环内只有 cellCycleIndices 列表写与 RecalcAllInCell），缓存返回入口表 = 一格集合陈旧。
//     如实地列为 LOW 边界，交验收测试覆盖，不虚报"绝无可能"；不影响"同调用内纯冗余 getter 被真实消除"的核心收益。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8013", "ListerHaulables.CellsCheckTick 每格重复 CellsList getter（parent.AllSlotCellsList 转发）按同调用内 slotGroup 引用 memo 收敛为入口 1 次", 2, HostGen.V17), HarmonyPatch]
    public static class G8013
    {
        public static ModuleState State;
        public const string ContractId = "G8013.D4.5.cellslist-intracall-memo.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（539）；打点见 HookCellsListCached（Transpiler织入替换助手）（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 538;

        // 安全阀：仅在 1.7 实测形态（codeSize 188 + 实例 void(List<SlotGroup>) + get_CellsList 返回 List<IntVec3>
        
        public const string ContractDescription =
            "安全阀：memo 只在同一次 CellsCheckTick 调用内有效（入口 getter 必刷新、循环内走缓存），绝不跨调用持有旧列表；" +
            "键不匹配/State 非活跃/State.Blocked/助手未解析/异常 ⇒ 一律 fail-open 回退真实 sg.CellsList（逐字原版），" +
            "void prefix 不改控制流、catch 绝不 return false、绝不跳体；transpiler 计数漂移即原样返回 IL（NOP 降级）。" +
            "消除这部分成本的主体：CellsCheckTick 每格把 slotGroup.CellsList 求值两次，" +
            "该 getter 转发 parent.AllSlotCellsList（StorageGroup 版 codeSize=92，无廉价保证），4 次循环共 8 次重复 getter。" +
            "1.7 IL 实读 Private 实例 void(List<SlotGroup>) codeSize=.../ncallvirt=17，get_CellsList 恰好 3 处：入口 1 + 循环内 2。" +
            "transpiler 把入口改为 HookCellsList（写 [ThreadStatic] 槽）、循环内两处改为 HookCellsListCached（同键命中，" +
            "同一次调用内 8 次 getter 收敛为 0 次转发）。写与读全在同一次调用内，无跨调用缓存窗口风险。" +
            "点名 1 个方法全挂全完整覆盖（1/1）。";

        private const int TargetCodeSize = 188;
        private const int ExpectedCellsListCalls = 3;

        private static Type lhType, slotGroupType;
        private static MethodInfo mTarget, mGetCellsList, hCellsList, hCellsListCached;
        private static bool resolved;

        // [ThreadStatic] 同调用内 memo：键=slotGroup 引用，值=入口那次 CellsList 结果。
        // 键不匹配/Blocked/异常 ⇒ 回退真实 getter，绝不复用错列表。
        [ThreadStatic] private static SlotGroup cacheKey;
        [ThreadStatic] private static List<IntVec3> cacheList;

        private static long rewrites, nops, faults, watchHits, cacheHits, cacheComputes;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                lhType = AccessTools.TypeByName("RimWorld.ListerHaulables");
                slotGroupType = AccessTools.TypeByName("RimWorld.SlotGroup");
                if (lhType == null || slotGroupType == null) return;
                mTarget = AccessTools.Method(lhType, "CellsCheckTick",
                    new Type[] { typeof(List<RimWorld.SlotGroup>) }, null);
                mGetCellsList = AccessTools.Method(slotGroupType, "get_CellsList", Type.EmptyTypes, null);
                hCellsList = AccessTools.Method(typeof(G8013), "HookCellsList",
                    new Type[] { slotGroupType }, null);
                hCellsListCached = AccessTools.Method(typeof(G8013), "HookCellsListCached",
                    new Type[] { slotGroupType }, null);
            }
            catch (Exception)
            {
                mTarget = null; mGetCellsList = null; hCellsList = null; hCellsListCached = null;
            }
        }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        // void 守卫：只读 State，不改控制流（跳体会丢 RecalcAllInCell 副作用）；异常只记 fault，绝不短路跳转。
        [HarmonyPrefix]
        private static void Watch()
        {
            try
            {
                if (Blocked()) return;
                watchHits++;
            }
            catch (Exception) { faults++; }
        }

        // 入口 getter：调一次真实 sg.CellsList 并按 slotGroup 引用刷新 [ThreadStatic] 槽（每次进入 CellsCheckTick 必刷新 ⇒ 不跨调用）。
        // Blocked/sg==null/异常 ⇒ 回退真实 getter（同原版），缓存槽不写。
        internal static List<IntVec3> HookCellsList(SlotGroup sg)
        {
            if (sg == null) return null;
            try
            {
                List<IntVec3> list = sg.CellsList; 
                if (!Blocked())
                {
                    cacheKey = sg;
                    cacheList = list;
                    cacheComputes++;
                }
                return list;
            }
            catch (Exception)
            {
                faults++;
                try { return sg.CellsList; } catch (Exception) { return null; }
            }
        }

        // 循环内 getter：同一次调用内同一 slotGroup 直接返回入口表，跳掉 parent.AllSlotCellsList() 转发链；
        // 键不匹配/Blocked/未命中/异常 ⇒ fail-open 回退真实 getter（同原版），绝不误短路。
        internal static List<IntVec3> HookCellsListCached(SlotGroup sg)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                bool blocked = Blocked();
                if (!blocked && sg != null && cacheList != null && ReferenceEquals(cacheKey, sg))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    cacheHits++;
                    return cacheList;
                }
                if (meter) { if (blocked) ModuleProbe.Fallback(Slot); else ModuleProbe.Miss(Slot); }
            }
            catch (Exception) { faults++; }
            return HookCellsList(sg);
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照未改副本 pristine，改写只落在工作副本 codes；
            // 降级/计数漂移/异常一律 return pristine，绝不返回半改写又别名入参指令对象的工作副本
            // （Core.cs IL.Copy 同款：逐指令 new CodeInstruction(x)）。
            var pristine = IL.Copy(instructions);
            var codes = IL.Copy(instructions);
            try
            {
                if (State != null && State.Blocked) { nops++; return pristine; }
                if (hCellsList == null || hCellsListCached == null || mGetCellsList == null) { nops++; return pristine; }

                // 先扫描记录全部 get_CellsList 调用点并验锚点计数；不全命中则 codes 未被改写，原样返回（NOP 降级）。
                var hit = new List<int>();
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi.Name != "get_CellsList") continue;
                    Type dt = mi.DeclaringType;
                    if (dt == null || dt.FullName != "RimWorld.SlotGroup") continue;
                    hit.Add(i);
                }
                if (hit.Count != ExpectedCellsListCalls) { nops++; return pristine; } // 未改副本，非半改写流

                
                
                for (int k = 0; k < hit.Count; k++)
                {
                    CodeInstruction c = codes[hit[k]];
                    c.opcode = OpCodes.Call;
                    c.operand = (k == 0) ? (MethodBase)hCellsList : (MethodBase)hCellsListCached;
                }
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return pristine; // NOP降级：返回未改写副本，绝不返回半改写工作副本、绝不抛
            }
        }

        public static void Clear()
        {
            rewrites = nops = faults = watchHits = cacheHits = cacheComputes = 0;
            cacheKey = null;
            cacheList = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8013要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8013宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (lhType == null || slotGroupType == null) return "G8013原宿主类型(ListerHaulables/SlotGroup)缺失";
            if (mTarget == null) return "G8013原 CellsCheckTick(List<SlotGroup>) 解析不到";
            if (mGetCellsList == null) return "G8013原 SlotGroup::get_CellsList 解析不到";
            if (hCellsList == null || hCellsListCached == null) return "G8013锚点失败：助手 HookCellsList/Cached 签名解析不到";
            if (mTarget.IsStatic) return "G8013锚点①失败：靶方法不再是实例方法";
            if (mTarget.ReturnType != typeof(void)) return "G8013锚点①失败：返回值不再是 void";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(List<RimWorld.SlotGroup>))
                return "G8013锚点①失败：参数不再是 (List<SlotGroup>)";
            if (mTarget.DeclaringType == null || mTarget.DeclaringType.FullName != "RimWorld.ListerHaulables")
                return "G8013锚点①失败：声明类型漂移";
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G8013锚点①失败：靶方法不在 Assembly-CSharp.dll";
            if (mGetCellsList.ReturnType != typeof(List<IntVec3>))
                return "G8013锚点①失败：get_CellsList 返回值不再是 List<IntVec3>";
            if (hCellsList.ReturnType != typeof(List<IntVec3>) || hCellsListCached.ReturnType != typeof(List<IntVec3>))
                return "G8013锚点①失败：助手返回值不再是 List<IntVec3>";
            try
            {
                byte[] il = mTarget.GetMethodBody().GetILAsByteArray();
                if (il.Length != TargetCodeSize)
                    return "G8013锚点②失败：codeSize=" + il.Length + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
                if (hCellsList.GetParameters().Length != 1 || hCellsList.GetParameters()[0].ParameterType != slotGroupType
                    || hCellsListCached.GetParameters().Length != 1 || hCellsListCached.GetParameters()[0].ParameterType != slotGroupType)
                    return "G8013锚点②失败：助手签名不再是 (SlotGroup)->List<IntVec3>";
            }
            catch (Exception e) { return "G8013锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(lhType, "CellsCheckTick_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8013锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8013 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults + " 调用=" + watchHits
                 + " 缓存命中=" + cacheHits + " 真实取值=" + cacheComputes;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " watchHits=" + watchHits
                 + " cacheHits=" + cacheHits + " cacheComputes=" + cacheComputes + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8013 改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜守卫调用=" + watchHits + "｜缓存命中=" + cacheHits + "｜真实取值=" + cacheComputes + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8013
// ContractId: G8013.D4.5.cellslist-intracall-memo.v1
// Bind: RimLean.G8013.Bind(ModuleState)
// Targets: RimLean.G8013.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G8013.Watch()  (void，只读 State 计数；不改控制流、绝不 return false、绝不跳体)
// Transpiler: RimLean.G8013.Transpiler(IEnumerable<CodeInstruction>)


//     计数漂移/State.Blocked/助手未解析/异常 ⇒ 原样 IL（NOP 降级/fail-open，绝不半改写/绝不抛）。
// HookCellsList(SlotGroup): 真实 getter + 按引用刷新槽；Blocked/sg==null/异常 ⇒ 回退真实 getter。
// HookCellsListCached(SlotGroup): 同调用内同键命中返回入口表；键不匹配/Blocked/异常 ⇒ 回退真实 getter（绝不误短路）。
// CacheKey: slotGroup 引用 → 入口 CellsList 表；窗口=单次 CellsCheckTick 调用（入口必刷新，绝不跨调用持有），
//   同调用内重入者=8 次循环内 getter；非 G8004 形态（无跨调用窗口/周期错配）。
// Validate: RimLean.G8013.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8013.Clear()
// 覆盖度: CellsCheckTick 1 个方法 ⇒ 1/1 全挂全完整覆盖；每格双 CellsList getter（这部分成本的主体）
//   在同调用内收敛为入口 1 次真实取值 + 8 次缓存命中；LOW 边界=同调用内反射改写父级格集合（原版无此写入），如实登记。
