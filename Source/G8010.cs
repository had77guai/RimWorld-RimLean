// G8010 · DamageWorker.ExplosionCellsToHit 的 O(n²) List.Contains 查重 -> 平行 HashSet O(1) 去重（transpiler + NOP 降级）

// 合同：G8010.D6.2.explosion-cells-dedup-noquadratic.v1
// D0 修复（类别5 Transpiler 浅拷贝别名污染）：Transpiler 先 IL.Copy 取未改快照、再在深拷贝副本上改写，
//   catch/降级一律返回未改快照；入参 CodeInstruction 对象全程不就地改写，杜绝半改写流交回 Harmony。
//
// 一、本模块消除的成本（原文摘录，这是被点名的成本主体，非边缘项）：
//   "ExplosionCellsToHit 收集开阔格后遍历 openCells 每格 4 邻判定墙格入 adjWallCells，
//     查重用 !openCells.Contains(intVec3) && !adjWallCells.Contains(intVec3) 线性扫描，
//     两容器均为 List 而非 HashSet；openCells 数百格时每格 4 邻×O(n) 比较合计可达数十万次
//     IntVec3 相等判断……不改变结果只烧 CPU，属起步路径的算法级浪费。
//     最坏 O(格数²)。List 版本非 HashSet，邻墙收集段在第二遍循环内。"



//
// 二、机制选择：transpiler 原地改写 + 平行 [ThreadStatic] HashSet（不是跨调用缓存，无需窗口论证）：


//   [List<IntVec3>, IntVec3] -> [bool/void]）。助手按引用相等把 openCells/adjWallCells 映射到一对平行 HashSet，
//   在同一次方法调用内 Clear 清集合、Add 同步加、Contains 走 O(1) 哈希查。
//   ⚠ 这不是缓存：HashMap 的写（HookClear 清 + HookAdd 填）与读（HookContains 查）全部发生在【同一次方法调用内】，
//     方法入口的两处 Clear 强制清槽，绝不跨调用持有值 ⇒ 不存在 G8004『缓存窗口 6tick < 调用周期 30tick ⇒ 每次必 miss』
//     或 G8003『宿主已有缓存致 memo 零收益』的失败模式；窗口 = 单次调用，重入者 = 同一次调用内的 2 个 Contains。
//   HookContains 异常/槽不匹配/State.Blocked ⇒ fail-open 回退原版 List.Contains（O(n) 但逐字等价），绝不复用错集合。
//
// 三、1.7 IL 实读（宿主程序集逐指令实读，非文档值；全程序集 92390 方法/91396 方法体/2366980 指令，


//   [1] Verse.DamageWorker::ExplosionCellsToHit(IntVec3,Map,float32,Nullable<IntVec3>×2,Nullable<FloatRange>)









//       逐指令普查：本方法内 List<IntVec3> 的 Clear=2 / Add=2 / Contains=2，其余 get_Item/get_Count 只读不动 ⇒ 改写锚点唯一。




//       只读 edificeGrid[cell]，无查重结构、无分配 ⇒ 无锚点，transpiler NOP 降级原样放行。

//


//   成本在其转发的 6 参体内、已整体消除 ⇒ 同 G8007『消费链上游挂载点即可』处理，不另挂。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例/返回值 IEnumerable<IntVec3> 与 Building/参数 6 参与 (IntVec3,Map)）、codeSize(617/13)、

//   助手签名、负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block。
//   transpiler 必须 6 参体内 Clear/Add/Contains 恰好各 2 处才改写；任一计数漂移/State.Blocked/异常 ⇒ 返回原始指令
//   （NOP 降级/fail-open），绝不留半改写、绝不抛、绝不以假值短路跳过。
//   行为边界：HashSet 与 List 在 HookClear/HookAdd 中逐元素同步，Contains 结果逐字一致（同集合、同元素）；
//   不跨调用持有值；异常/错槽/Block ⇒ 原版 List.Contains。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8010", "DamageWorker.ExplosionCellsToHit O(n^2) List.Contains 查重 -> 平行 HashSet O(1) 去重（transpiler+NOP降级），GetEdifice 同靶覆盖", 2, HostGen.V17)]
    public static class G8010
    {
        public static ModuleState State;
        public const string ContractId = "G8010.D6.2.explosion-cells-dedup-noquadratic.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（444）；打点见 HookContains（Transpiler织入替换助手）（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 443;

        
        // 任一锚点漂移或 State.Blocked ⇒ 不改方法体（NOP 降级）或 Gate Block；异常一律 fail-open 返回原始 IL，绝不半途写坏方法体。
        public const string ContractDescription =
            "改什么：这部分成本的主体——DamageWorker.ExplosionCellsToHit 6 参重载在第二遍邻墙收集段用 !openCells.Contains(iv) && !adjWallCells.Contains(iv) 做线性查重，两容器均为 List<IntVec3>，最坏 O(格数²)、不改结果只烧 CPU；transpiler 把方法体内 2 处 Clear/2 处 Add/2 处 Contains 改为平行 [ThreadStatic] HashSet 同步助手（栈形逐字一致）。" +
            "好处：Clear 清集合、Add 逐元素同步、Contains 走 O(1) 哈希查，去重结果逐字一致；写与读全在同一次方法调用内，入口强制清槽，不跨调用持有值，无缓存窗口风险。" +
            "代价：每次 Add 需向对应平行 HashSet 同步一份元素，HashSet 集合本身复用；格数很小时同步开销可能抵消哈希收益，但结果与原版一致。" +
            "点名两方法 ExplosionCellsToHit(6参)=617B 与 GetEdifice(IntVec3,Map)=13B 全挂（2/2），后者无 List 查重锚点 ⇒ NOP 降级原样放行（承重格读取）。" +
            "安全网：Clear/Add/Contains 计数漂移/State.Blocked/异常 ⇒ 返回 IL.Copy 未改快照（fail-open）；HookContains 槽不匹配/未初始化回退原版 List.Contains，绝不复用错集合。";

        private const int CodeSizeECTH = 617;
        private const int CodeSizeGE = 13;

        private static Type dwType, guType;
        private static MethodInfo mECTH, mGE;
        private static FieldInfo openCellsField, adjCellsField;
        private static List<Verse.IntVec3> openCellsList, adjCellsList;
        private static MethodInfo hContains, hAdd, hClear;
        private static bool resolved;

        private static long rewrites, nops, faults, watchHits;

        // [ThreadStatic] 平行集合：仅服务同一次 6 参 ExplosionCellsToHit 调用内的查重，入口 Clear 清槽、Add 同步、Contains 查 O(1)。
        // 引用相等校验 + State.Blocked 守卫；异常/错槽 ⇒ 回退原版 List.Contains，绝不复用错集合。
        [ThreadStatic] private static HashSet<Verse.IntVec3> openSet;
        [ThreadStatic] private static HashSet<Verse.IntVec3> adjSet;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mECTH != null) list.Add(mECTH);
            if (mGE != null) list.Add(mGE);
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
                dwType = AccessTools.TypeByName("Verse.DamageWorker");
                guType = AccessTools.TypeByName("Verse.GridsUtility");
                if (dwType == null || guType == null) return;
                foreach (MethodInfo mi in dwType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (mi.Name != "ExplosionCellsToHit") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length == 6 && ps[1].ParameterType == typeof(Verse.Map)) { mECTH = mi; break; }
                }
                mGE = AccessTools.Method(guType, "GetEdifice", new Type[] { typeof(Verse.IntVec3), typeof(Verse.Map) }, null);
                openCellsField = AccessTools.Field(dwType, "openCells");
                adjCellsField = AccessTools.Field(dwType, "adjWallCells");
                if (openCellsField != null) openCellsList = openCellsField.GetValue(null) as List<Verse.IntVec3>;
                if (adjCellsField != null) adjCellsList = adjCellsField.GetValue(null) as List<Verse.IntVec3>;
                hContains = AccessTools.Method(typeof(G8010), "HookContains", new Type[] { typeof(List<Verse.IntVec3>), typeof(Verse.IntVec3) }, null);
                hAdd = AccessTools.Method(typeof(G8010), "HookAdd", new Type[] { typeof(List<Verse.IntVec3>), typeof(Verse.IntVec3) }, null);
                hClear = AccessTools.Method(typeof(G8010), "HookClear", new Type[] { typeof(List<Verse.IntVec3>) }, null);
            }
            catch (Exception) { mECTH = null; mGE = null; hContains = null; hAdd = null; hClear = null; }
        }

        // void 守卫：只读 State，不改控制流（本模块改写只改查重结构、不动拼装结果，prefix 跳过会丢返回值）；异常只记 fault，绝不短路跳过。
        [HarmonyPrefix]
        private static void Watch()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                watchHits++;
            }
            catch (Exception) { faults++; }
        }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        // Clear 助手：原版清空该 List，并同步清空对应平行集合（入口强制清槽，杜绝跨调用陈旧）。
        internal static void HookClear(List<Verse.IntVec3> list)
        {
            try
            {
                if (ReferenceEquals(list, openCellsList)) { openSet = openSet ?? new HashSet<Verse.IntVec3>(); openSet.Clear(); }
                else if (ReferenceEquals(list, adjCellsList)) { adjSet = adjSet ?? new HashSet<Verse.IntVec3>(); adjSet.Clear(); }
            }
            catch (Exception) { faults++; }
            list.Clear();
        }

        // Add 助手：先做原版 List.Add，再逐元素同步进对应平行集合（保序、同元素）。
        internal static void HookAdd(List<Verse.IntVec3> list, Verse.IntVec3 cell)
        {
            list.Add(cell);
            try
            {
                if (Blocked()) return;
                if (ReferenceEquals(list, openCellsList)) { if (openSet != null) openSet.Add(cell); }
                else if (ReferenceEquals(list, adjCellsList)) { if (adjSet != null) adjSet.Add(cell); }
            }
            catch (Exception) { faults++; }
        }

        // Contains 助手：O(1) 哈希查；错槽/未初始化/Block/异常 ⇒ fail-open 回退原版 List.Contains（O(n) 但逐字等价）。
        internal static bool HookContains(List<Verse.IntVec3> list, Verse.IntVec3 cell)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                bool blocked = Blocked();
                if (!blocked)
                {
                    if (ReferenceEquals(list, openCellsList) && openSet != null) { if (meter) ModuleProbe.Hit(Slot); return openSet.Contains(cell); }
                    if (ReferenceEquals(list, adjCellsList) && adjSet != null) { if (meter) ModuleProbe.Hit(Slot); return adjSet.Contains(cell); }
                    if (meter) ModuleProbe.Miss(Slot);
                }
                else if (meter) ModuleProbe.Fallback(Slot);
            }
            catch (Exception) { faults++; }
            return list.Contains(cell);
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // D0 类别5：IL.Copy 快照（未改副本）+ 副本改写；快照本身永不被改，失败返回快照。
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                var codes = IL.Copy(snapshot);
                if (State != null && State.Blocked) { nops++; return snapshot; }
                if (hContains == null || hAdd == null || hClear == null || openCellsList == null || adjCellsList == null) { nops++; return snapshot; }

                // 先扫描记录索引并验锚点计数；计数不全命中则 codes 未被改写，直接原样返回（NOP 降级）。
                var ci = new List<int>(); var ai = new List<int>(); var li = new List<int>();
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    Type dt = mi.DeclaringType;
                    if (dt == null || !dt.IsGenericType || dt.GetGenericTypeDefinition() != typeof(List<>)) continue;
                    if (dt.GetGenericArguments()[0] != typeof(Verse.IntVec3)) continue;
                    if (mi.Name == "Contains") ci.Add(i);
                    else if (mi.Name == "Add") ai.Add(i);
                    else if (mi.Name == "Clear") li.Add(i);
                }
                
                if (ci.Count != 2 || ai.Count != 2 || li.Count != 2) { nops++; return snapshot; }

                
                
                foreach (int i in li) { codes[i].opcode = OpCodes.Call; codes[i].operand = hClear; }
                foreach (int i in ai) { codes[i].opcode = OpCodes.Call; codes[i].operand = hAdd; }
                foreach (int i in ci) { codes[i].opcode = OpCodes.Call; codes[i].operand = hContains; }
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return snapshot; 
            }
        }

        public static void Clear()
        {
            rewrites = nops = faults = watchHits = 0;
            openSet = null;
            adjSet = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8010要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8010宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (dwType == null || guType == null) return "G8010原宿主类型(DamageWorker/GridsUtility)缺失";
            if (mECTH == null) return "G8010原 ExplosionCellsToHit(IntVec3,Map,float,Nullable×3) 解析不到";
            if (mGE == null) return "G8010原 GridsUtility::GetEdifice(IntVec3,Map) 解析不到";
            if (openCellsField == null || adjCellsField == null || openCellsList == null || adjCellsList == null)
                return "G8010锚点失败：openCells/adjWallCells 静态 List<IntVec3> 字段解析不到";
            if (hContains == null || hAdd == null || hClear == null) return "G8010锚点失败：助手 HookContains/Add/Clear 签名解析不到";
            if (mGE.IsStatic == false) return "G8010锚点失败：GetEdifice 不再是静态方法";
            if (mECTH.IsStatic) return "G8010锚点失败：ExplosionCellsToHit 不再是实例方法";
            if (mECTH.ReturnType != typeof(IEnumerable<Verse.IntVec3>)) return "G8010锚点失败：ExplosionCellsToHit 返回值不再是 IEnumerable<IntVec3>";
            if (mGE.ReturnType != typeof(Verse.Building) && mGE.ReturnType != typeof(Verse.Thing))
                return "G8010锚点失败：GetEdifice 返回值不再是 Building/Thing";
            if (mECTH.GetParameters().Length != 6) return "G8010锚点失败：ExplosionCellsToHit 不再是 6 参重载";
            if (mGE.GetParameters().Length != 2) return "G8010锚点失败：GetEdifice 不再是 (IntVec3,Map) 2 参";
            if (mECTH.Module == null || mECTH.Module.Name != "Assembly-CSharp.dll"
                || mGE.Module == null || mGE.Module.Name != "Assembly-CSharp.dll")
                return "G8010锚点失败：靶方法所属模块不是 Assembly-CSharp.dll";
            try
            {
                byte[] ecth = mECTH.GetMethodBody().GetILAsByteArray();
                if (ecth.Length != CodeSizeECTH)
                    return "G8010锚点②失败：ExplosionCellsToHit codeSize=" + ecth.Length + "，要求 " + CodeSizeECTH;
                if (ecth[0x05] != 0x6F || ecth[0x0F] != 0x6F)
                    return "G8010锚点②失败：IL/000F 不再是 callvirt（两处入口 Clear 漂移）";
                if (ecth[0x216] != 0x6F || ecth[0x224] != 0x6F)
                    return "G8010锚点②失败：IL/... 不再是 callvirt（两处 List.Contains 查重漂移）";
                if (ecth[0x232] != 0x6F)
                    return "G8010锚点②失败：IL 不再是 callvirt（adjWallCells.Add 漂移）";
                if (ecth[0x263] != 0x28)
                    return "G8010锚点②失败：IL 不再是 call（尾部 Concat 漂移）";
                byte[] ge = mGE.GetMethodBody().GetILAsByteArray();
                if (ge.Length != CodeSizeGE)
                    return "G8010锚点②失败：GetEdifice codeSize=" + ge.Length + "，要求 " + CodeSizeGE;
            }
            catch (Exception e) { return "G8010锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(dwType, "ExplosionCellsToHit_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8010锚点③失败：负对照解析到了";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8010 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 守卫命中=" + watchHits;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8010 改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜守卫命中=" + watchHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8010
// ContractId: G8010.D6.2.explosion-cells-dedup-noquadratic.v1
// Bind: RimLean.G8010.Bind(ModuleState)
// Targets: RimLean.G8010.Targets() / [HarmonyTargetMethods]



// Transpiler: RimLean.G8010.Transpiler(IEnumerable<CodeInstruction>) —— 6 参体内 Clear/Add/Contains 恰好各 2 处才改写，
//   2×Clear→G8010.HookClear / 2×Add→G8010.HookAdd / 2×Contains→G8010.HookContains（栈形逐字一致），平行 [ThreadStatic] HashSet O(1) 去重；
//   缺锚点/State.Blocked/异常 ⇒ 返回 IL.Copy 未改快照副本（NOP 降级/fail-open），绝不半改写、入参不被就地改写。
// Prefix: RimLean.G8010.Watch()（void 守卫，只读 State.Blocked/Active，不改控制流）
// Validate: RimLean.G8010.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8010.Clear()


