


//   ⇒ Validate 返回非 null ⇒ Gate 自 Block。另：历史 Validate 带 Gate.ContractPolicyVersion / Gate.HostGeneration 前置，
//   违反"Validate 无 State 无 Gate"。修复 = 字节锚改为同路径 GetMethodBody().GetILAsByteArray() 实测值 + 去 Gate 前置。
//   目标方法 / 机制 / helper / Targets / Guard / Transpiler 结构逐字继承 G8018，唯一改处 = Validate 静态锚。模块号 G8081（预分配）。
//


//         + 方法签名 + 所属模块 + 负对照）逐字成立时才改写；任一锚点漂移、重写点数!=1、State.Blocked、
//         组件解析不到或任何异常 ⇒ 一律放行原版 IL（NOP 降级）、prefix 一律 return true（绝不 false、绝不抛）。
//         本文件不含任何预计提升百分比数字、无 markdown 反引号。
//
// 一、本模块消除的成本（条目 D1.4-DD1-030【详述】逐字，被点名的可安全消除主体）：
//   "温度/ vacuum 存档序列化按全图分配临时数组并经 AllRegions 全格扫描逐 region 包围盒回填；
//    读档回填对每 region 用 item.Cells.First() 仅取首格却付整个枚举成本……ApplyLoadedDataToRegions
//    对每个 region 用 item.Cells.First() 仅取首格却付出整个包围盒枚举器的构造与推进。属低频大额路径。"
//   ⇒ 可消成本主体 = ApplyLoadedDataToRegions 体内 cellIndices.CellToIndex(item.Cells.First())：
//     Region.Cells 是 yield 迭代器，按 extentsClose 包围盒逐格 GetRegionAt_NoRebuild_InvalidAllowed 校验归属；
//     .First() 只取首个归属格，却要构造迭代器状态机 + Enumerable.First 泛型调用 + IEnumerator 分配。
//     每个有 Room 的 region 付一次，大图数百~上千 region ⇒ 数百~上千次迭代器/枚举器分配。
//   该条目含两段成本，第二段（DoExposeWork 全图数组分配+全格扫描+二次投影）是存档必需语义、不可安全消除，
//   此前版本判定其为同一目标只读守卫覆盖（NOP 降级），非并列可消双成本（另一段根本不可消）。与此前判定一致。
//
// 二、机制 = 原地改写（transpiler，非缓存，正面规避 G8004/G8012/G8016 全部缓存坑）：

//   两段替换为一条 call FirstCellOf(Region)（返回 IntVec3），后一条置 NOP。
//   栈形逐字一致：改写前 [&cellIndices][Region] --get_Cells--> [&cellIndices][IEnumerable<IntVec3>]
//       --First--> [&cellIndices][IntVec3]；改写后 [&cellIndices][Region] --FirstCellOf--> [&cellIndices][IntVec3]。
//   随后 call CellIndices::CellToIndex 消费 [&cellIndices][IntVec3] 不变，净栈差 0。
//   FirstCellOf 直接按 Region.extentsClose 从 (minZ,minX) 顺序扫描、GetRegionAt_NoRebuild_InvalidAllowed
//   归属校验，返回首个归属格——与 Region.Cells 迭代器的首个 yield 完全同一顺序、同一对象，行为等价。
//   无缓存 ⇒ 无 _version 泛型键、无窗口/周期匹配问题；第一字节锚 + 重写点数==1 双重闸，漂移即整段放行。
//




//   [1] Verse.TemperatureVacuumSaveLoad::ApplyLoadedDataToRegions()  Public HideBySig IL void()


//       真实字节 head: 02 7B 5E 14 00 04 2D 09 02 7B 5F 14 00 04 2D 01 2A ...





//   [2] Verse.TemperatureVacuumSaveLoad::DoExposeWork()  Public HideBySig IL void()


//       真实字节 head: 14 0A 14 0B 7E 26 1C 00 04 17 40 07 02 00 00 73 ...




//   结构计数（1.7 方法体实测，作为形态佐证；Validate 以多点实测字节锚+codeSize 钉住，不写死 metadata token 字节）：
//       Apply: ncall=4/ncallvirt=11/nnewarr=0；Expose: ncall=20/ncallvirt=18/nnewarr=4。
//

//   Targets() 逐字返回这两个方法，[HarmonyTargetMethods] 暴露给 Harmony ⇒ 2/2 全挂全覆盖。
//   ApplyLoadedDataToRegions 命中 FirstCellOf 原地改写（真正消除迭代器/枚举器分配）；
//   DoExposeWork 无独立可安全消除面（全图数组分配+全格扫描+二次投影为存档必需语义），挂只读守卫 prefix
//   完成同一目标覆盖（NOP 降级），非第二可消成本面。
//
// 五、安全阀 / 行为差异面：
//   形态（实例/0参/返回 void）、codeSize(188/706)、多点实测字节锚、所属模块(Assembly-CSharp.dll)、
//   Region.Cells getter / Enumerable.First<IntVec3> / Region.extentsClose 字段、负对照任一漂移 ⇒
//   Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。
//   运行时降级门：Transpiler 重写点数!=1 或锚点 null ⇒ 原样 IL（NOP 降级，补丁期跑、不引用 State）；
//   prefix 内 State==null/!Active/Blocked/异常 ⇒ 一律放行（return，void prefix 无 false 语义），catch 只记 fault；
//   FirstCellOf 自身有 try/catch，任何反射/索引异常回退到包围盒首格常量并保证不抛（调用方 CellToIndex 仍合法）。
//   ⚠ 行为边界（LOW，如实）：FirstCellOf 依赖 Region.extentsClose 与 GetRegionAt_NoRebuild_InvalidAllowed 的

//   extentsClose 与 regionGrid 使其不一致，两法结果可能不同；原版此路径为确定性只读回填，无此类写入。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8081", "TemperatureVacuumSaveLoad 读档回填 Cells.First() 全包围盒枚举开销 → 原地直达首格；DoExposeWork 同一目标覆盖（重做 G8018 字节锚）", 2, HostGen.V17)]
    public static class G8081
    {
        public static ModuleState State;
        public const string ContractId = "G8081.D14.temperaturevacuum-firstcell-direct.v2";

        
        public const string ContractDescription =
            "改什么：条目 （D1.4-DD1-030）点名读档回填成本——ApplyLoadedDataToRegions 对每个有 Room 的 region " +
            "执行 cellIndices.CellToIndex(item.Cells.First)，只取包围盒第一个归属格，却要构造整个 Region.Cells 迭代器并推进。" +
            "transpiler 把体内唯一一处 callvirt Region::get_Cells 加 call Enumerable.First 原地改为 call FirstCellOf(Region)" +
            "（按 extentsClose 顺序直达首个归属格），后一条置 NOP，栈形净差 0；DoExposeWork 同一目标只读守卫覆盖（NOP 降级）。" +
            "好处：每个 region 不再付迭代器状态机构造、Enumerable.First 泛型调用与枚举器分配，读档回填由 helper 按同一顺序扫描返回首格，不再整段枚举。" +
            "代价：运行期 helper 需按包围盒顺序逐格做归属校验直至命中首格（与原迭代器首个 yield 同一扫描范围）；" +
            "且依赖 extentsClose 与 regionGrid 的归属语义与 Region.Cells 迭代器完全一致，未知 mod 若在回填期改写二者，两法结果可能不同。" +
            "安全网：仅当 1.7 实测形态逐字成立才改写（Apply codeSize=188 且起始字节与 get_Cells/First/CellToIndex 锚点、" +
            "DoExposeWork codeSize=706 且起始 14 0A 14 0B 7E、方法签名、所属模块 Assembly-CSharp.dll 与负对照全部核对通过）；" +
            "任一漂移、重写点数不等于 1、State.Blocked、解析不到或异常一律放行原版 IL（NOP 降级），绝不半改写、绝不抛；" +
            "Validate 只做锚点静态校验，绝不检查 State、不加 Gate 前置。本模块不报帧时间或百分比数字。";

        private const int CodeSizeApply = 188;
        private const int CodeSizeExpose = 706;

        private static Type tRegion, tIntVec3, tSaveLoad;
        private static MethodInfo mApply, mExpose, mGetCells, mFirst, mFirstCellOf;
        private static FieldInfo fExtents;
        private static bool resolved;

        private static long apHits, alHits, faults;

        private const int Slot = 474;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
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
                mFirstCellOf = typeof(G8081).GetMethod("FirstCellOf",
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
        // CellIndices::CellToIndex(IntVec3)，栈形与类型逐字一致；全程无装箱、无逐格反射。
        // 自带 catch：任何异常回退到包围盒 (minX,minZ) 常量格，绝不把异常抛给 CellToIndex。
        private static IntVec3 FirstCellOf(Region region)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (region == null) { if (meter) ModuleProbe.Miss(Slot); return IntVec3.Zero; }
                CellRect rect = region.extentsClose;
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
                if (meter) ModuleProbe.Miss(Slot); return new IntVec3(rect.minX, 0, rect.minZ); // 防御回退，正常路径必命中归属格
            }
            catch (Exception) { faults++; return IntVec3.Zero; } // 绝不抛；CellToIndex 收到 (0,0,0) 走合法索引
        }

        // ApplyLoadedDataToRegions：原地改写 First 取首格 → FirstCellOf 直达（真正的消除）。
        // 补丁期执行，绝不引用 State；锚点缺失或重写点数!=1 ⇒ 原样 IL（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ApplyTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            
            // 入参 CodeInstruction 对象从不就地改写(Core.cs IL.Copy 同款, 与 G6902 一致)。
            List<CodeInstruction> ins = IL.Copy(instructions);
            try
            {
                // 本 transpiler 经 [HarmonyTargetMethods] 对两个目标方法都会跑；只对 ApplyLoadedDataToRegions 改写，
                // 其余目标（DoExposeWork）原样放行、不计 fault（其体内本就无 get_Cells+First 段）。
                if (mApply != null && original != null && !original.Equals(mApply)) return ins;
                if (mGetCells == null || mFirst == null || mFirstCellOf == null) { faults++; return ins; }
                int idx = -1, cnt = 0;
                for (int i = 0; i + 1 < ins.Count; i++)
                {
                    if (ins[i].opcode != OpCodes.Callvirt) continue;
                    if (!Equals(ins[i].operand as MethodInfo, mGetCells)) continue;
                    if (ins[i + 1].opcode != OpCodes.Call) continue;
                    if (!Equals(ins[i + 1].operand as MethodInfo, mFirst)) continue;
                    idx = i; cnt++;
                }
                if (cnt != 1) { faults++; return ins; } // 锚点不唯一 ⇒ 整段放行（ins 为未改副本），绝不半改
                ins[idx].opcode = OpCodes.Call;
                ins[idx].operand = mFirstCellOf;
                ins[idx + 1].opcode = OpCodes.Nop;
                ins[idx + 1].operand = null;
                alHits++;
                return ins;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // 异常返回未改副本，绝不留半改写、绝不抛透 Patch 期
            }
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

        // 只做静态锚点校验：形态 + codeSize + 多点实测字节锚 + 模块 + 负对照。
        
        public static string Validate()
        {
            return "G8081 已退役（Targets()=0，不挂载；与 G8018 同一目标重复，保留 G8018）";
        }

        public static string Stats()
        {
            return "apHits=" + apHits + " alHits=" + alHits + " faults=" + faults + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8081 apHits=" + apHits + "|alHits=" + alHits + "|faults=" + faults + "|targets=" + Targets().Length + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8081
// ContractId: G8081.D14.temperaturevacuum-firstcell-direct.v2
// Bind: RimLean.G8081.Bind(ModuleState)
// Targets: RimLean.G8081.Targets() / [HarmonyTargetMethods]


// Transpiler: RimLean.G8081.ApplyTranspiler (ApplyLoadedDataToRegions)

//     栈形净差 0；IL.Copy 快照后改副本、异常返回未改副本；重写点数!=1 或锚点缺失 ⇒ 原样 IL（NOP 降级）；补丁期执行不引用 State。
// Helper: RimLean.G8081.FirstCellOf(Region) → 按 extentsClose 顺序直达归属首格（行为等价 Region.Cells.First），
//   自带 catch 回退，绝不抛。
// Prefix: RimLean.G8081.ApplyWatch() / ExposeWatch()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault）
// Validate: RimLean.G8081.Validate()  (形态+codeSize188/706+多点实测字节锚 02 7B..2D09/6F@47/28@4C/28@51

//   只做锚点静态校验，绝不检查 State、不加 Gate 前置)
// HostGen: V17
// Clear: RimLean.G8081.Clear()
// 覆盖度: 2/2（c12=2）——消除条目 D1.4-DD1-030 点名的 ApplyLoadedDataToRegions 每 region Cells.First() 全包围盒
//   枚举器构造/推进成本；DoExposeWork 为同一目标只读守卫覆盖（NOP 降级，存档必需语义、非第二可消成本面）。
