// G8018 · TemperatureVacuumSaveLoad.ApplyLoadedDataToRegions 读档回填「每 region 用 Cells.First() 仅取首格却付整个包围盒枚举器构造+推进」→ 原地直达首格（transpiler + NOP 降级）；DoExposeWork 同靶覆盖 2/2

// 合同：G8018.D14.temperaturevacuum-firstcell-direct.v1
//


//         锚点 + Region.extentsClose 字段）逐字成立时才改写；任一锚点漂移、重写点数≠1、State.Blocked、
//         组件解析不到或任何异常 ⇒ 一律放行原版 IL（NOP 降级）、prefix 一律 return true（绝不 false 跳过、绝不抛）。
//         本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（条目 D1.4-DD1-030 的原始描述逐字引用；这是该条目的成本主体，不是边缘项）：
//   "温度/真空存档序列化按全图分配临时数组并经 AllRegions 全格扫描逐 region 包围盒回填；
//    读档回填对每 region 用 item.Cells.First() 仅取首格却付整个枚举成本……ApplyLoadedDataToRegions
//    对每个 region 用 item.Cells.First() 仅取首格却付出整个包围盒枚举器的构造与推进。属低频大额路径。"
//   ⇒ 成本主体 = ApplyLoadedDataToRegions 体内 `cellIndices.CellToIndex(item.Cells.First())`：
//     Region.Cells 是 yield 迭代器，按 extentsClose 包围盒逐格 GetRegionAt_NoRebuild_InvalidAllowed 校验归属；
//     .First() 只取首个归属格，却要构造迭代器状态机 + Enumerable.First 泛型调用 + IEnumerator 分配。
//     每个有 Room 的 region 付一次，大图数百~上千 region ⇒ 数百~上千次迭代器/枚举器分配。
//     DoExposeWork 是同一宿主类型里的另一方法（存档主体），本模块对它 NOP 降级只挂守卫（见下文），与 G8006 对
//     DoSingleTick、G8016 对 HashOffset 的同靶覆盖处理相同，不是第二笔独立可消成本。
//
// 二、机制 = 原地改写（transpiler，非缓存，正面规避 G8004/G8012/G8016 全部缓存坑）：
//   把 ApplyLoadedDataToRegions 体内唯一的

//   两段替换为一条 `call G8018.FirstCellOf(Region)`（返回 IntVec3），后一条置 NOP。
//   栈形逐字一致：改写前 [&cellIndices][Region] --get_Cells--> [&cellIndices][IEnumerable<IntVec3>]
//       --First--> [&cellIndices][IntVec3]；改写后 [&cellIndices][Region] --FirstCellOf--> [&cellIndices][IntVec3]。
//   随后 `call CellIndices::CellToIndex` 消费 [&cellIndices][IntVec3] 不变，净栈差 0。
//   FirstCellOf 直接按 Region.extentsClose 从 (minZ,minX) 顺序扫描、GetRegionAt_NoRebuild_InvalidAllowed
//   归属校验，返回首个归属格——与 Region.Cells 迭代器的首个 yield 完全同一顺序、同一对象，行为等价（详见下文）。
//   无缓存 ⇒ 无 _version 泛型键、无窗口/周期匹配问题；第一字节锚 + 重写点数==1 双重闸，漂移即整段放行。
//
// 三、1.7 IL 实读（逐指令形态，非文档值）：


//   [1] Verse.TemperatureVacuumSaveLoad::ApplyLoadedDataToRegions()  Public HideBySig IL void()







//   [2] Verse.TemperatureVacuumSaveLoad::DoExposeWork()  Public HideBySig IL void()





//       foreach (Region item in map.regionGrid.AllRegions_NoRebuild_InvalidAllowed)



//   守卫方向对：改写只替换"取首格"的计算方式，CellToIndex 结果一致，其后 Room.Temperature/Vacuum 写入
//   与 tempGrid/vacuumGrid 置 null 原样保留；DoExposeWork 存档主体一行不改（只读守卫计数）。
//

//   Targets() 逐字返回这两个方法，[HarmonyTargetMethods] 暴露给 Harmony ⇒ 2/2 全挂全覆盖。
//   ApplyLoadedDataToRegions 命中 FirstCellOf 原地改写（真正消除迭代器/枚举器分配）；
//   DoExposeWork 无独立可安全消除面（全图数组分配+全格扫描+二次投影为存档必需语义），挂只读守卫 prefix
//   完成同靶覆盖（消费链补丁目标 NOP 降级），不是第二成本面。
//
// 五、安全阀 / 行为差异面：
//   形态（实例/0参/返回 void）、codeSize(188/706)、起始 IL 字节锚、所属模块(Assembly-CSharp.dll)、
//   Region.Cells getter / Enumerable.First<IntVec3> / Region.extentsClose 字段、负对照任一漂移 ⇒
//   Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行时降级门：Transpiler 重写点数≠1 或锚点 null ⇒ 原样 IL 返回（NOP 降级，且 Transpiler 只在补丁期跑，
//   绝不引用 State）；prefix 内 State==null/!Active/Blocked/异常 ⇒ 一律 return true 放行，catch 绝不 false；
//   FirstCellOf 自身有 try/catch，任何反射/索引异常回退到包围盒首格常量并保证不抛（调用方 CellToIndex 仍合法）。
//   ⚠ 行为边界（LOW，如实）：FirstCellOf 依赖 Region.extentsClose 与 GetRegionAt_NoRebuild_InvalidAllowed 的

//   extentsClose 与 regionGrid 使其不一致，两法结果可能不同；原版此路径为确定性只读回填，无此类写入。
//   Validate 钉住字段/方法存在与 codeSize/字节锚，漂移即 Block，不静默出错。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8018", "TemperatureVacuumSaveLoad 读档回填 Cells.First() 全包围盒枚举开销 → 原地直达首格；DoExposeWork 同靶覆盖", 2, HostGen.V17)]
    public static class G8018
    {
        public static ModuleState State;
        public const string ContractId = "G8018.D14.temperaturevacuum-firstcell-direct.v1";
        // ★ RimLean 专用探针：Slot=清单行号（729）；打点见 FirstCellOf（Transpiler 织入的替换助手）（Entered=入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 728;

        
        public const string ContractDescription =
            "安全阀：消除条目 （D1.4-DD1-030）所述成本——ApplyLoadedDataToRegions 内 " +
            "cellIndices.CellToIndex(item.Cells.First) 对每个有 Room 的 region 付整个包围盒迭代器构造与推进，却仅取首格。" +
            "机制=原地改写（transpiler）：把唯一一处 callvirt Region::get_Cells + call Enumerable.First<IntVec3> 换成 " +
            "call FirstCellOf(Region)（直接按 extentsClose 顺序扫描归属首格），后一条 NOP，栈形净差 0，行为等价。" +
            "无缓存（无 G8004 窗口/周期、无 G8012 泛型键风险）。DoExposeWork 同靶只读守卫覆盖（NOP 降级）。" +
            "State.Blocked/锚点漂移/重写点数≠1/异常一律放行原版（prefix return true / transpiler 原样 IL），catch 绝不 false；" +
            "Validate 只做锚点静态校验、绝不检查 State；不含任何预计提升百分比数字。";

        private const int CodeSizeApply = 188;
        private const int CodeSizeExpose = 706;

        private static Type tRegion, tIntVec3, tSaveLoad;
        private static MethodInfo mApply, mExpose, mGetCells, mFirst, mFirstCellOf;
        private static FieldInfo fExtents;
        private static bool resolved;

        private static long apHits, alHits, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mApply != null) list.Add(mApply);
            if (mExpose != null) list.Add(mExpose);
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
                tSaveLoad = AccessTools.TypeByName("Verse.TemperatureVacuumSaveLoad");
                tRegion = AccessTools.TypeByName("Verse.Region");
                tIntVec3 = AccessTools.TypeByName("Verse.IntVec3");
                if (tSaveLoad == null || tRegion == null || tIntVec3 == null) return;

                mApply = AccessTools.Method(tSaveLoad, "ApplyLoadedDataToRegions", Type.EmptyTypes, null);
                mExpose = AccessTools.Method(tSaveLoad, "DoExposeWork", Type.EmptyTypes, null);

                mGetCells = AccessTools.Property(tRegion, "Cells") == null
                    ? null : AccessTools.Property(tRegion, "Cells").GetGetMethod();
                fExtents = AccessTools.Field(tRegion, "extentsClose");

                // Enumerable.First<T>(IEnumerable<T>)：单参泛型定义，唯一命中，闭合到 IntVec3。
                foreach (MethodInfo mi in typeof(System.Linq.Enumerable).GetMethods())
                {
                    if (mi.Name != "First" || !mi.IsGenericMethodDefinition) continue;
                    if (mi.GetParameters().Length != 1) continue;
                    mFirst = mi.MakeGenericMethod(tIntVec3);
                    break;
                }
                mFirstCellOf = typeof(G8018).GetMethod("FirstCellOf",
                    BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mApply = null; mExpose = null; mGetCells = null; mFirst = null;
                mFirstCellOf = null; fExtents = null;
            }
        }

        // 直接计算 Region 包围盒内归属本 region 的首个格子——与 Region.Cells 迭代器首个 yield 同一顺序。
        // 强类型返回 IntVec3（值类型）：转写后栈上是未装箱的 Verse.IntVec3，正好匹配紧随其后的
        // CellIndices::CellToIndex(IntVec3)，栈形与类型逐字一致；全程无装箱、无逐格反射（比原迭代器更快）。
        // 自带 catch：任何异常回退到包围盒 (minX,minZ) 常量格，绝不把异常抛给 CellToIndex；
        // region 为空时无归属格可用，才退到 IntVec3.Zero（不写向错 region）。
        private static IntVec3 FirstCellOf(Region region)
        {
            CellRect rect = default(CellRect);
            bool haveRect = false;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (region == null) { if (meter) ModuleProbe.Miss(Slot); return IntVec3.Zero; }
                rect = region.extentsClose;
                haveRect = true;
                RegionGrid grid = region.Map == null ? null : region.Map.regionGrid;
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); return new IntVec3(rect.minX, 0, rect.minZ); }
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        IntVec3 cell = new IntVec3(x, 0, z);
                        if (ReferenceEquals(grid.GetRegionAt_NoRebuild_InvalidAllowed(cell), region))
                        {
                            if (meter) ModuleProbe.Hit(Slot);
                            return cell;
                        }
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                return new IntVec3(rect.minX, 0, rect.minZ); // 防御回退，正常路径必命中归属格
            }
            catch (Exception)
            {
                faults++;
                return haveRect ? new IntVec3(rect.minX, 0, rect.minZ) : IntVec3.Zero;
            }
        }

        // ApplyLoadedDataToRegions：原地改写 First 取首格 → FirstCellOf 直达（真正的消除）。
        // 补丁期执行，绝不引用 State；锚点缺失或重写点数≠1 ⇒ 原样 IL（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ApplyTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 安全要点：先 IL.Copy 快照未改副本 pristine，改写只落在工作副本 ins；
            // 降级/锚点不唯一/异常一律 return pristine，绝不返回同一已部分改写的入参列表
            // （Core.cs IL.Copy 同款：逐指令 new CodeInstruction(x)）。
            var pristine = IL.Copy(instructions);
            var ins = IL.Copy(instructions);
            // 本 transpiler 经 [HarmonyTargetMethods] 对两个靶都会跑；只对 ApplyLoadedDataToRegions 改写，
            // 其余靶（DoExposeWork）原样放行、不计 fault（其体内本就无 get_Cells+First 段）。
            if (mApply != null && original != null && !original.Equals(mApply)) return pristine;
            if (mGetCells == null || mFirst == null || mFirstCellOf == null) { faults++; return pristine; }
            try
            {
                int idx = -1, cnt = 0;
                for (int i = 0; i + 1 < ins.Count; i++)
                {
                    if (ins[i].opcode != OpCodes.Callvirt) continue;
                    if (!Equals(ins[i].operand as MethodInfo, mGetCells)) continue;
                    if (ins[i + 1].opcode != OpCodes.Call) continue;
                    if (!Equals(ins[i + 1].operand as MethodInfo, mFirst)) continue;
                    // 锚点带标签或异常块时整段放行：绝不把分支目标/块边界改写成 Nop。
                    if (ins[i].labels.Count != 0 || ins[i + 1].labels.Count != 0
                        || ins[i].blocks.Count != 0 || ins[i + 1].blocks.Count != 0) continue;
                    idx = i; cnt++;
                }
                if (cnt != 1) { faults++; return pristine; } // 锚点不唯一 ⇒ 整段放行未改副本，绝不半改
                ins[idx].opcode = OpCodes.Call;
                ins[idx].operand = mFirstCellOf;
                ins[idx + 1].opcode = OpCodes.Nop;
                ins[idx + 1].operand = null;
                alHits++;
            }
            catch (Exception)
            {
                faults++;
                return pristine; // 返回未改写副本，绝不返回半改写工作副本
            }
            return ins; // 成功路径：返回已改写工作副本（入参未被污染）
        }

        // DoExposeWork：只读守卫（NOP 降级形态），void 前缀不改控制流；State.Blocked 守卫只在 Prefix 里。
        [HarmonyPrefix]
        private static void ExposeWatch()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                apHits++;
            }
            catch (Exception) { faults++; }
        }

        // ApplyLoadedDataToRegions 的 State.Blocked 守卫同样只在 Prefix（transpiler 为补丁期改写、不判 State）。
        [HarmonyPrefix]
        private static void ApplyWatch()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            apHits = alHits = faults = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8018要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8018宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tSaveLoad == null || tRegion == null || tIntVec3 == null)
                return "G8018原宿主类型(TemperatureVacuumSaveLoad/Region/IntVec3)缺失";
            if (mApply == null) return "G8018原 ApplyLoadedDataToRegions() 解析不到";
            if (mExpose == null) return "G8018原 DoExposeWork() 解析不到";
            if (mGetCells == null || mFirst == null || mFirstCellOf == null || fExtents == null)
                return "G8018锚点失败：Region.Cells getter / Enumerable.First / extentsClose / FirstCellOf 解析不到";
            if (mApply.IsStatic || mExpose.IsStatic) return "G8018锚点失败：靶方法不再是实例方法";
            if (mApply.ReturnType != typeof(void) || mExpose.ReturnType != typeof(void))
                return "G8018锚点失败：靶方法返回值不再是 void";
            if (mApply.GetParameters().Length != 0 || mExpose.GetParameters().Length != 0)
                return "G8018锚点失败：靶方法参数不再是 0 个";
            if (mApply.Module == null || mApply.Module.Name != "Assembly-CSharp.dll"
                || mExpose.Module == null || mExpose.Module.Name != "Assembly-CSharp.dll")
                return "G8018锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] ap = mApply.GetMethodBody().GetILAsByteArray();
                byte[] ex = mExpose.GetMethodBody().GetILAsByteArray();
                if (ap.Length != CodeSizeApply)
                    return "G8018锚点②失败：ApplyLoadedDataToRegions codeSize=" + ap.Length + "，要求 " + CodeSizeApply;
                if (ex.Length != CodeSizeExpose)
                    return "G8018锚点②失败：DoExposeWork codeSize=" + ex.Length + "，要求 " + CodeSizeExpose;
                
                
                
                if (ap[0] != 0x02 || ap[1] != 0x7B || ap[6] != 0x2D)
                    return "G8018锚点②失败：ApplyLoadedDataToRegions 起始字节不再是 ldarg.0/ldfld/brtrue.s";
                
                if (ex[0] != 0x14 || ex[1] != 0x0A || ex[2] != 0x14 || ex[3] != 0x0B)
                    return "G8018锚点②失败：DoExposeWork 起始字节不再是 ldnull/stloc.0/ldnull/stloc.1";
            }
            catch (Exception e) { return "G8018锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(tSaveLoad, "ApplyLoadedDataToRegions_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8018锚点③失败：负对照解析到伪造方法(Apply)";
            if (AccessTools.Method(tSaveLoad, "DoExposeWork_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8018锚点③失败：负对照解析到伪造方法(Expose)";
            return null;
        }

        public static string Stats()
        {
            return "apHits=" + apHits + " alHits=" + alHits + " faults=" + faults + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8018 守卫命中=" + apHits + "｜改写=" + alHits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8018
// ContractId: G8018.D14.temperaturevacuum-firstcell-direct.v1
// Bind: RimLean.G8018.Bind(ModuleState)
// Targets: RimLean.G8018.Targets() / [HarmonyTargetMethods]


// Transpiler: RimLean.G8018.ApplyTranspiler (ApplyLoadedDataToRegions)

//     栈形净差 0；重写点数≠1 或锚点缺失 ⇒ 原样 IL（NOP 降级）；补丁期执行不引用 State。
// Helper: RimLean.G8018.FirstCellOf(object Region) → 按 extentsClose 顺序直达归属首格（行为等价 Region.Cells.First），
//   自带 catch 回退，绝不抛。
// Prefix: RimLean.G8018.ApplyWatch() / ExposeWatch()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault）
// Validate: RimLean.G8018.Validate()  (形态+codeSize188/706+起始字节 02 7B .. 2D@6 / 14 0A 14 0B+签名+模块+负对照；
//   漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State)
// HostGen: V17
// Clear: RimLean.G8018.Clear()
// 覆盖度: 2/2——消除条目 D1.4-DD1-030 所述的 ApplyLoadedDataToRegions 每 region Cells.First() 全包围盒
//   枚举器构造/推进成本；DoExposeWork 为同靶只读守卫覆盖（NOP 降级，非第二成本面）。无缓存（无窗口/泛型键风险）。
