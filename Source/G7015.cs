using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G7015 · PathGrid 每格代价摘要缓存（寻路每节点串行读消除）
    
    //
    
    //      sha16 82387f78262461e5；已用 Python PE/CLI 解析器逐指令实读，
    //      出处：本机 IL 实读记录----
    //
    //   Verse.AI.PathGrid::CalculatedCostAt(IntVec3,Boolean,IntVec3,Nullable<Int32>)
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //       parent != null ⇒ 该邻格不计；x!=0 或 z!=0 ⇒ cost += 150；否则 cost += 1000
    //
    // ---- 机制：per-cell 代价摘要缓存 ----
    //   把「逐物循环」里**只与本格内容有关**的部分预先算成摘要：
    //     首个不可通行物（两种判定：全体 / 非 forcePassableByFlyingPawns）
    //     首个栅栏物 / 全物 pathCost 最大值 / 非 pathCostIgnoreRepeater 物的 pathCost 最大值
    //     Building_Door 候选清单（FreePassage 运行时再判）/ 首个 RimWorld.Fire（parent/x/z 运行时再判）
    //   摘要只在该格内容变化时失效（RegisterInCell / DeregisterInCell 后缀），
    //   ⇒ 同一格的代价被反复求值时（3 张 PathGrid × 每 context、每次寻路请求、每次脏格重算）
    //     不再每次重扫格内清单，也不再为 9 个邻格各扫一遍。
    //   **仍为现读的**：地形（TerrainAt）、雪/沙类别（GetCategory）、门对判定（GetEdifice(prevCell)）、
    //     ContainsPathCostIgnoreRepeater(prevCell)、以及门的 FreePassage / 火的 parent/x/z
    //     —— 这几项依赖 prevCell 或会被外部改写，不能进摘要。
    //
    // ---- 与初始设计输入的差异（如实声明）----
    //   初版方案把 TerrainAt 与雪沙类别也并入摘要。本模块**不**这么做：
    //     TerrainGrid 的写入口不止 SetTerrain（还有 SetUnderTerrain / RemoveTopLayer /
    //     RemoveFoundation / SetFoundation / RemoveGravshipTerrainUnsafe …），
    //     SnowGrid 也有多条写入口；摘要若缓存地形/雪沙，漏掉任一写入口就会给出**陈旧路径代价**
    //     ⇒ 属正确性缺陷。故地形与雪沙类别**保持现读**（它们本身是 O(1) 数组读，不是成本本体），
    //     被消除的是「格内清单全表遍历」与「9 邻格逐格全表遍历」这两段。
    //   ⇒ 与该方案相比，本模块的**摘要字段更少**（更易保证失效正确），
    //     但**消除面也更窄**：地形/雪沙的重复读没有被缓存化。
    // =====================================================================
    [LeanModule("G7015", "PathGrid 每格代价摘要缓存：消除寻路每节点的格内清单全表扫描与 9 邻格火扫描", 2, HostGen.V17), HarmonyPatch]
    public static class G7015
    {
        public static ModuleState State;
        public const string ContractId = "G7015.D1.5.pathgrid-percell-cost-summary.v1";

        public const string ContractDescription =
            "消除的成本（DD35）如下：\n"
            + "Verse.AI.PathGrid::CalculatedCostAt（IL 实读 codeSize=... / ... 条指令）在**每个 A* 展开节点**\n"
            + "对本格的格内清单做**全表遍历**（IL 中的 ThingsListAt 调用与随后的逐物循环），\n"
            + "并在 perceivedStatic 时再对 **9 个邻格**各做一次**全表遍历**（IL ThingsListAtFast）找火；\n"
            + "它是 ThingGrid 查询的最大单一消费方（原话）。\n"
            + "本模块为每格建一份**代价摘要**（首个不可通行物 / 首个栅栏物 / 全物 pathCost 最大值 /\n"
            + "非 pathCostIgnoreRepeater 物的 pathCost 最大值 / 门候选 / 首个火），\n"
            + "摘要**只在该格内容变化时**（ThingGrid::RegisterInCell / DeregisterInCell 后缀）失效，\n"
            + "于是同一格被反复求代价时（3 张 PathGrid × 每 context、每次寻路请求、每次脏格重算）\n"
            + "不再重扫格内清单，也不再为 9 个邻格各扫一遍。\n"
            + "保留现读（不缓存）：地形 TerrainAt、雪/沙类别 GetCategory、门对判定 GetEdifice(prevCell)、\n"
            + "ContainsPathCostIgnoreRepeater(prevCell)、门的 FreePassage、火的 parent（及其邻格偏移 x/z）\n"
            + "—— 这几项依赖 prevCell 或会被外部改写，缓存它们会给陈旧路径代价。\n"
            + "行为差异面（如实列出）\n"
            + "  **无。** 摘要只由格内清单内容推导，且在该格内容变化时即刻失效；\n"
            + "  所有依赖 prevCell 的判定与所有会被外部改写的字段一律**现读**；\n"
            + "  返回值逐位等于原版（IL 逐条对齐：地形门 10000 / 基价 / 逐物 max(pathCost) / 门 +45 /\n"
            + "  雪沙 max / 火 +1000 或 +150）。唯一可观察差异是**耗时**，不是行为。\n"
            + "  若 Validate 任何一项不符 ⇒ 本模块 Block，永不安装，完全等同原版。\n"
            + "  若运行时抛异常 ⇒ catch 后 return true 回原体（放行原版逐指令计算）。\n"
            + "安全阀\n"
            + "  1. 锚点①：typeof(PathGrid) 上 CalculatedCostAt(IntVec3,Boolean,IntVec3,Nullable<int>) 恰好 1 个；\n"
            + "  2. 锚点②：该方法体长度恰为 634 B（1.7 实测形态），且体内\n"
            + "     ThingsListAt 调用恰 1 次、ThingsListAtFast 调用恰 1 次（成本结构仍在）；\n"
            + "  3. 锚点③：PathGrid::map / PathGrid::def 字段存在；def 的 flying / fencePassable 字段存在；\n"
            + "  4. 锚点④：PathGrid::IsPathCostIgnoreRepeater(ThingDef) 与 ContainsPathCostIgnoreRepeater(IntVec3) 存在；\n"
            + "  5. 锚点⑤：PathGrid::AdjacentCellsAndInside 静态字段存在且长度恰为 9；\n"
            + "  6. 锚点⑥：Map::snowGrid / Map::sandGrid 字段存在，SnowGrid::GetCategory / SandGrid::GetCategory 存在；\n"
            + "  7. 锚点⑦：火判定块形态 —— 体内 isinst Fire 恰 1 次；对 parent 字段的 ldfld 恰 1 次，\n"
            + "     且该字段必须声明在 **Verse.AttachableThing**（Fire 的直接基类；Fire 自身没有 parent 字段）；\n"
            + "  8. 锚点⑧：邻格偏移语义 —— 体内对 Verse.IntVec3::x / ::z 的 ... 各恰 1 次（读的是\n"
            + "     **邻格偏移向量** AdjacentCellsAndInside[k] 的 x/z，不是火对象上的字段；Fire 本体没有 x/z），\n"
            + "     且「该邻格无火」与「该邻格有火但火有父物」两条分支的**分支目标必须相同**（同归该邻格不计）；\n"
            + "  9. 锚点⑨：perceivedStatic 门控 —— 体内必须存在「ldarg.2（=perceivedStatic）紧跟一条 brfalse，\n"
            + "     且目标落在方法末尾的 ret 之前」，否则非静态寻路路径会被多算火代价；\n"
            + " 10. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**原版。";

        // ── 1.7 实测常量 ────────────────────────────────────────────────────
        private const int CostCodeSize = 634;
        private const int NeighborCount = 9;

        private static FieldInfo fPathMap;        // PathGrid::map
        private static FieldInfo fPathDef;        // PathGrid::def
        private static FieldInfo fMapSnow;        // Map::snowGrid
        private static FieldInfo fMapSand;        // Map::sandGrid
        private static FieldInfo fAdjacent;       // PathGrid::AdjacentCellsAndInside
        private static MethodInfo mIsRepeater;     // PathGrid::IsPathCostIgnoreRepeater(ThingDef)
        private static MethodInfo mContainsRepeater; // PathGrid::ContainsPathCostIgnoreRepeater(IntVec3)
        private static MethodInfo mSnowCategory;   // SnowGrid::GetCategory(IntVec3)
        private static MethodInfo mSandCategory;   // SandGrid::GetCategory(IntVec3)
        private static MethodInfo mMovementAddOn;   // WeatherBuildupUtility::MovementTicksAddOn(WeatherBuildupCategory)
        private static FieldInfo fFireParent;      // Verse.AttachableThing::parent（Fire 继承而来；1.7 的 Fire 本体无此字段）
        private static FieldInfo fIntVecX;         
        private static FieldInfo fIntVecZ;         

        // ⚠ 全限定名：ConditionalWeakTable 在 System.Runtime.CompilerServices（G7000.cs 走 using；
        //   本文件用全限定名，避免与任何同名类型/using 撞名 —— 首次串行编译曾在此报 CS0246）。
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<int, CellSummary>> SummaryTable =
            new System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<int, CellSummary>>();

        private static long hits, misses, invalidated, bypassed, faults;
        private static string targetsFault;

        // 飞行路径简化补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool FortifiedPresent = DetectFortified();

        private static bool DetectFortified()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G7015", e); asmName = null; }
                    if (asmName == "Fortified" || asmName == "AOBA.Framework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G7015", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "Patch_PathGrid_CalculatedCostAt_Floating") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        private const int Slot = 411;
        public static void Bind(ModuleState state) { State = state; }

        private sealed class CellSummary
        {
            public Thing firstImpassable;         // 首个 def.passability == Impassable
            public Thing firstImpassableNotForce; // 首个不可通行且非 forcePassableByFlyingPawns
            public Thing firstFence;              // 首个 def.building != null && def.building.isFence
            public int maxPathCostAll;            // 全部物的 def.pathCost 最大值
            public int maxPathCostNonRepeater;    // 非 pathCostIgnoreRepeater 物的最大值
            public readonly List<Thing> Doors = new List<Thing>();
            public Thing firstFire;               // 首个 RimWorld.Fire
        }

        // ── Targets ──────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            targetsFault = null;
            try
            {
                MethodInfo cost = AccessTools.Method(typeof(PathGrid), "CalculatedCostAt",
                    new Type[] { typeof(IntVec3), typeof(bool), typeof(IntVec3), typeof(int?) });
                if (cost == null) { targetsFault = "PathGrid 上没有 CalculatedCostAt(IntVec3,Boolean,IntVec3,Nullable<int>)"; return new MethodBase[0]; }
                MethodInfo reg = FindOne(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
                MethodInfo dereg = FindOne(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
                if (reg == null || dereg == null) { targetsFault = "ThingGrid::RegisterInCell/DeregisterInCell 解析不全"; return new MethodBase[0]; }
                return new MethodBase[] { cost, reg, dereg };
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return new MethodBase[0];
            }
        }

        private static MethodInfo FindOne(Type t, string name, Type[] args)
        {
            MethodInfo hit = null;
            foreach (MethodInfo mi in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                 | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != name) continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != args.Length) continue;
                bool ok = true;
                for (int i = 0; i < args.Length; i++) if (ps[i].ParameterType != args[i]) { ok = false; break; }
                if (ok) hit = mi;
            }
            return hit;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodInfo cost = AccessTools.Method(typeof(PathGrid), "CalculatedCostAt",
                new Type[] { typeof(IntVec3), typeof(bool), typeof(IntVec3), typeof(int?) });
            MethodInfo reg = FindOne(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            MethodInfo dereg = FindOne(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            if (cost != null)
            {
                MethodInfo p = AccessTools.Method(typeof(G7015), "PrefixCalculatedCostAt");
                if (p != null) harmony.Patch(cost, prefix: new HarmonyMethod(p));
            }
            if (reg != null)
            {
                MethodInfo q = AccessTools.Method(typeof(G7015), "PostfixRegisterInCell");
                if (q != null) harmony.Patch(reg, postfix: new HarmonyMethod(q));
            }
            if (dereg != null)
            {
                MethodInfo q = AccessTools.Method(typeof(G7015), "PostfixDeregisterInCell");
                if (q != null) harmony.Patch(dereg, postfix: new HarmonyMethod(q));
            }
        }

        // ── Validate：八项形状锚点，任一不符即自我 Block ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7015要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G7015宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            int same = 0;
            MethodInfo cost = null;
            foreach (MethodInfo mi in typeof(PathGrid).GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                     | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "CalculatedCostAt") continue;
                same++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 4 && ps[0].ParameterType == typeof(IntVec3) && ps[1].ParameterType == typeof(bool)
                    && ps[2].ParameterType == typeof(IntVec3) && ps[3].ParameterType == typeof(int?)) cost = mi;
            }
            if (same != 1) return "G7015锚点①失败：PathGrid 上名为 CalculatedCostAt 的方法数=" + same + "，要求恰好 1";
            if (cost == null) return "G7015锚点①失败：CalculatedCostAt(IntVec3,Boolean,IntVec3,Nullable<int>) 签名缺失";

            byte[] il = GetIl(cost);
            if (il == null) return "G7015锚点②失败：CalculatedCostAt 方法体取不到";
            if (il.Length != CostCodeSize)
                return "G7015锚点②失败：CalculatedCostAt 方法体长度=" + il.Length + "，要求 " + CostCodeSize + "（1.7 实测形态已变）";
            int nList = CountCallsTo(il, cost.Module, "Verse.ThingGrid", "ThingsListAt");
            if (nList != 1)
                return "G7015锚点②失败：体内 ThingGrid::ThingsListAt 调用数=" + nList + "，要求 1（成本结构已变）";
            int nFast = CountCallsTo(il, cost.Module, "Verse.ThingGrid", "ThingsListAtFast");
            if (nFast != 1)
                return "G7015锚点②失败：体内 ThingGrid::ThingsListAtFast 调用数=" + nFast + "，要求 1（成本结构已变）";

            fPathMap = AccessTools.Field(typeof(PathGrid), "map");
            fPathDef = AccessTools.Field(typeof(PathGrid), "def");
            if (fPathMap == null) return "G7015锚点③失败：PathGrid::map 字段取不到";
            if (fPathDef == null) return "G7015锚点③失败：PathGrid::def 字段取不到";

            mIsRepeater = AccessTools.Method(typeof(PathGrid), "IsPathCostIgnoreRepeater", new Type[] { typeof(ThingDef) });
            if (mIsRepeater == null) return "G7015锚点④失败：PathGrid::IsPathCostIgnoreRepeater(ThingDef) 取不到";
            mContainsRepeater = AccessTools.Method(typeof(PathGrid), "ContainsPathCostIgnoreRepeater", new Type[] { typeof(IntVec3) });
            if (mContainsRepeater == null) return "G7015锚点④失败：PathGrid::ContainsPathCostIgnoreRepeater(IntVec3) 取不到";

            
            //   **不是** PathGrid 的字段 ⇒ 必须按声明类型取，否则取到 null 会把整模块 Block 掉。
            Type genAdj = AccessTools.TypeByName("Verse.GenAdj");
            if (genAdj == null) return "G7015锚点⑤失败：Verse.GenAdj 类型取不到";
            fAdjacent = AccessTools.Field(genAdj, "AdjacentCellsAndInside");
            if (fAdjacent == null) return "G7015锚点⑤失败：Verse.GenAdj::AdjacentCellsAndInside 取不到";
            object adj = fAdjacent.GetValue(null);
            Array arr = adj as Array;
            if (arr == null || arr.Length != NeighborCount)
                return "G7015锚点⑤失败：AdjacentCellsAndInside 长度=" + (arr == null ? -1 : arr.Length) + "，要求 " + NeighborCount;

            fMapSnow = AccessTools.Field(typeof(Map), "snowGrid");
            fMapSand = AccessTools.Field(typeof(Map), "sandGrid");
            if (fMapSnow == null) return "G7015锚点⑥失败：Map::snowGrid 字段取不到";
            if (fMapSand == null) return "G7015锚点⑥失败：Map::sandGrid 字段取不到";
            // 雪/沙网格的类型名用 AccessTools.TypeByName 取（不直接写类型名 ⇒ 不依赖其可访问性）
            Type snowType = AccessTools.TypeByName("Verse.SnowGrid");
            Type sandType = AccessTools.TypeByName("Verse.SandGrid");
            if (snowType == null) return "G7015锚点⑥失败：Verse.SnowGrid 类型取不到";
            if (sandType == null) return "G7015锚点⑥失败：Verse.SandGrid 类型取不到";
            mSnowCategory = AccessTools.Method(snowType, "GetCategory", new Type[] { typeof(IntVec3) });
            mSandCategory = AccessTools.Method(sandType, "GetCategory", new Type[] { typeof(IntVec3) });
            if (mSnowCategory == null) return "G7015锚点⑥失败：SnowGrid::GetCategory(IntVec3) 取不到";
            if (mSandCategory == null) return "G7015锚点⑥失败：SandGrid::GetCategory(IntVec3) 取不到";
            
            //   int32 MovementTicksAddOn(valuetype Verse.WeatherBuildupCategory)），
            //   不是 Int32 ⇒ 用 typeof(int) 查在本宿主上恒取不到（真加载器已实测报此项）。
            mMovementAddOn = AccessTools.Method(typeof(WeatherBuildupUtility), "MovementTicksAddOn",
                new Type[] { typeof(WeatherBuildupCategory) });
            if (mMovementAddOn == null) return "G7015锚点⑥失败：WeatherBuildupUtility::MovementTicksAddOn(WeatherBuildupCategory) 取不到";

            
            
            
            
            //                                                  **不是**火对象上的字段（1.7 的 RimWorld.Fire 没有 x / z）
            List<Insn> body = Decode(il);
            if (body == null || body.Count == 0) return "G7015锚点⑦失败：CalculatedCostAt 方法体解码为空";
            // parent 取自 Verse.AttachableThing 基类**直取**（1.7 实测：RimWorld.Fire extends Verse.AttachableThing，
            // 且 parent 声明在该基类上，Fire 自身没有 parent 字段）⇒ 不用继承链查找，避免歧义。
            Type attachable = AccessTools.TypeByName("Verse.AttachableThing");
            if (attachable != null) fFireParent = DeclaredField(attachable, "parent");
            if (fFireParent == null) fFireParent = FindFieldInHierarchy(typeof(Fire), "parent");
            if (fFireParent == null) return "G7015锚点⑦失败：Verse.AttachableThing 上找不到 parent 字段";
            if (fFireParent.DeclaringType == null || fFireParent.DeclaringType.FullName != "Verse.AttachableThing")
                return "G7015锚点⑦失败：parent 字段声明类型="
                    + (fFireParent.DeclaringType == null ? "(null)" : fFireParent.DeclaringType.FullName)
                    + "，要求 Verse.AttachableThing";
            fIntVecX = FindFieldInHierarchy(typeof(IntVec3), "x");
            fIntVecZ = FindFieldInHierarchy(typeof(IntVec3), "z");
            if (fIntVecX == null) return "G7015锚点⑧失败：Verse.IntVec3 上找不到 x 字段";
            if (fIntVecZ == null) return "G7015锚点⑧失败：Verse.IntVec3 上找不到 z 字段";
            int nFireIsInst = CountIsInst(body, cost.Module, typeof(Fire));
            if (nFireIsInst != 1)
                return "G7015锚点⑦失败：体内 isinst Fire 计数=" + nFireIsInst + "，要求 1（火判定形态已变）";
            int nParentLoad = CountFieldLoad(body, cost.Module, fFireParent);
            if (nParentLoad != 1)
                return "G7015锚点⑦失败：体内 ldfld parent 计数=" + nParentLoad + "，要求 1（父物判定形态已变）";
            int nVecX = CountFieldLoad(body, cost.Module, fIntVecX);
            int nVecZ = CountFieldLoad(body, cost.Module, fIntVecZ);
            if (nVecX != 1 || nVecZ != 1)
                return "G7015锚点⑧失败：体内 ldfld IntVec3::x / ::z 计数=" + nVecX + " / " + nVecZ + "，要求各 1（+1000/+150 的选择依据已变）";
            string why;
            if (!FireBranchesShareTarget(body, cost.Module, typeof(Fire), fFireParent, out why))
                return "G7015锚点⑧失败：火判定分支形状不符：" + why;
            if (!HasPerceivedStaticGate(body))
                return "G7015锚点⑨失败：未找到 perceivedStatic 门控（ldarg.2 → brfalse → 方法末尾 ret）";

            return null;
        }

        
        private sealed class Insn
        {
            public int Offset;
            public int Op;
            public int Token;
            public int BranchTarget;
        }

        private static List<Insn> Decode(byte[] il)
        {
            List<Insn> list = new List<Insn>();
            if (il == null) return list;
            int i = 0;
            while (i < il.Length)
            {
                byte op = il[i];
                Insn ins = new Insn();
                ins.Offset = i;
                ins.Op = op;
                int extra = OperandBytes(op);
                if (op == 0x45) { int cnt = BitConverter.ToInt32(il, i + 1); extra = 4 + 4 * cnt; }
                if (op >= 0x2B && op <= 0x37) ins.BranchTarget = i + 2 + (sbyte)il[i + 1];
                else if (op >= 0x38 && op <= 0x44) ins.BranchTarget = i + 5 + BitConverter.ToInt32(il, i + 1);
                else if (op == 0x28 || op == 0x6F || op == 0x73 || op == 0x74 || op == 0x75
                         || op == 0x7B || op == 0x7C || op == 0x7D || op == 0x7E || op == 0x80)
                    ins.Token = BitConverter.ToInt32(il, i + 1);
                list.Add(ins);
                i += 1 + extra;
            }
            return list;
        }

        /// 只看该类型**自身**声明的字段（基类直取用）。
        private static FieldInfo DeclaredField(Type t, string name)
        {
            if (t == null) return null;
            return t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic
                              | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        }

        
        ///   必须存在一条分支 b，满足
        
        
        
        
        
        /// 判否反例（能挡住宿主换代）：
        
        
        ///   (iii) 门控被挪到方法体中间，或改跳到别的收尾块 ⇒ 目标不在最后两条指令区间 ⇒ 判否；
        
        private static bool HasPerceivedStaticGate(List<Insn> body)
        {
            if (body == null || body.Count < 2) return false;
            int lastRet = -1;
            for (int i = 0; i < body.Count; i++) if (body[i].Op == 0x2A) lastRet = i;
            if (lastRet < 1) return false;
            int retOff = body[lastRet].Offset;
            int preOff = body[lastRet - 1].Offset;
            for (int i = 1; i < body.Count; i++)
            {
                if (body[i].Op != 0x2C && body[i].Op != 0x39) continue;   
                if (body[i].BranchTarget != retOff && body[i].BranchTarget != preOff) continue;
                if (body[i - 1].Op == 0x04) return true;                   
            }
            return false;
        }

        /// 沿继承链找字段（parent 声明在 Verse.AttachableThing，GetField 默认按声明类型取、不查非公开继承成员）。
        private static FieldInfo FindFieldInHierarchy(Type t, string name)
        {
            for (Type cur = t; cur != null; cur = cur.BaseType)
            {
                FieldInfo fi = cur.GetField(name, BindingFlags.Public | BindingFlags.NonPublic
                                          | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (fi != null) return fi;
            }
            return null;
        }

        private static int CountIsInst(List<Insn> body, Module mod, Type t)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != 0x75) continue;
                try
                {
                    Type rt = mod.ResolveType(body[i].Token);
                    if (rt != null && rt.FullName == t.FullName) n++;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
            }
            return n;
        }

        private static int CountFieldLoad(List<Insn> body, Module mod, FieldInfo f)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != 0x7B) continue;
                try
                {
                    FieldInfo rf = mod.ResolveField(body[i].Token);
                    if (rf != null && rf.Name == f.Name && rf.DeclaringType != null
                        && rf.DeclaringType.FullName == f.DeclaringType.FullName) n++;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
            }
            return n;
        }

        /// 断言：「该邻格无火」与「该邻格有火但火有父物」两条路径必须**跳到同一目标**（同归该邻格不计）。
        private static bool FireBranchesShareTarget(List<Insn> body, Module mod, Type fireType,
                                                    FieldInfo parentField, out string why)
        {
            why = "";
            int isInstIdx = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != 0x75) continue;
                try
                {
                    Type rt = mod.ResolveType(body[i].Token);
                    if (rt != null && rt.FullName == fireType.FullName) { isInstIdx = i; break; }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
            }
            if (isInstIdx < 0) { why = "未找到 isinst Fire"; return false; }
            int noFireIdx = -1;
            for (int i = isInstIdx + 1; i < body.Count; i++)
            {
                if (body[i].Op == 0x75) break;              
                if (body[i].Op == 0x2C) { noFireIdx = i; break; }
            }
            if (noFireIdx < 0) { why = "未找到「无火」分支(brfalse.s)"; return false; }
            int parentIdx = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != 0x7B) continue;
                try
                {
                    FieldInfo rf = mod.ResolveField(body[i].Token);
                    if (rf != null && rf.Name == parentField.Name && rf.DeclaringType != null
                        && rf.DeclaringType.FullName == parentField.DeclaringType.FullName) { parentIdx = i; break; }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
            }
            if (parentIdx < 0) { why = "未找到 parent 的 ldfld"; return false; }
            int parentBranchIdx = -1;
            for (int i = parentIdx + 1; i < body.Count && i <= parentIdx + 3; i++)
                if (body[i].Op == 0x2D) { parentBranchIdx = i; break; }
            if (parentBranchIdx < 0) { why = "未找到「火有父」分支(brtrue.s)"; return false; }
            if (body[noFireIdx].BranchTarget != body[parentBranchIdx].BranchTarget)
            {
                why = "「无火」分支目标 IL_" + body[noFireIdx].BranchTarget.ToString("X4")
                    + " 与「火有父」分支目标 IL_" + body[parentBranchIdx].BranchTarget.ToString("X4") + " 不同";
                return false;
            }
            return true;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try { MethodBody b = m.GetMethodBody(); return b == null ? null : b.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G7015", e); return null; }
        }

        /// 数「调用了某类型某方法」的次数（按解码出的真实被调方法判定，不按名字猜）。
        private static int CountCallsTo(byte[] il, Module mod, string typeFullName, string name)
        {
            if (il == null || mod == null) return -1;
            int n = 0, i = 0;
            while (i < il.Length)
            {
                byte op = il[i];
                if (op == 0x28 || op == 0x6F || op == 0x73)
                {
                    if (i + 5 <= il.Length)
                    {
                        int tok = BitConverter.ToInt32(il, i + 1);
                        try
                        {
                            MethodBase r = mod.ResolveMethod(tok, null, null);
                            if (r != null && r.Name == name && r.DeclaringType != null
                                && r.DeclaringType.FullName == typeFullName) n++;
                        }
                        catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
                    }
                    i += 5; continue;
                }
                i += 1 + OperandBytes(op);
            }
            return n;
        }

        private static int OperandBytes(byte op)
        {
            if (op >= 0x0E && op <= 0x13) return 1;
            if (op == 0x1F) return 1;
            if (op >= 0x2B && op <= 0x37) return 1;
            if (op == 0xDE) return 1;
            if (op == 0x21 || op == 0x23) return 8;
            if (op == 0x20 || op == 0x22) return 4;
            if (op >= 0x27 && op <= 0x29) return 4;
            if (op >= 0x38 && op <= 0x44) return 4;
            if (op >= 0x6F && op <= 0x75) return 4;
            if (op == 0x79) return 4;
            if (op >= 0x7B && op <= 0x81) return 4;
            if (op == 0x8C || op == 0x8D || op == 0x8F) return 4;
            if (op >= 0xA3 && op <= 0xA5) return 4;
            if (op == 0xC2 || op == 0xC6 || op == 0xD0 || op == 0xDD) return 4;
            return 0;
        }

        // ── prefix：逐位复刻 CalculatedCostAt（IL 逐条对齐）──────────────────
        [HarmonyPrefix]
        private static bool PrefixCalculatedCostAt(PathGrid __instance, ref int __result, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __args == null || __args.Length < 4) { if (meter) ModuleProbe.Miss(Slot); return true; }
                IntVec3 c = (IntVec3)__args[0];
                bool perceivedStatic = (bool)__args[1];
                IntVec3 prevCell = (IntVec3)__args[2];
                object rawOverride = __args[3];
                int? overrideCost = rawOverride == null ? (int?)null : (int?)rawOverride;

                Map map = fPathMap.GetValue(__instance) as Map;
                PathGridDef def = fPathDef.GetValue(__instance) as PathGridDef;
                if (map == null || def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 飞行路径简化补丁在场时，飞行格代价交还原版（由该补丁自行处理飞行通行判定）。
                if (FortifiedPresent && def.flying) { if (meter) ModuleProbe.Miss(Slot); return true; }

                
                TerrainDef terrain = map.terrainGrid.TerrainAt(c);
                if (terrain == null) { __result = 10000; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if ((int)terrain.passability == 2 && !(def.flying && terrain.forcePassableByFlyingPawns))
                { __result = 10000; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                
                int cost;
                if (overrideCost.HasValue) cost = overrideCost.Value;
                else if (!def.flying) cost = terrain.pathCost;
                else cost = 0;

                
                CellSummary sum = GetSummary(map, c);
                if (sum == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing imp = def.flying ? sum.firstImpassableNotForce : sum.firstImpassable;
                if (imp != null) { __result = 10000; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (!def.fencePassable && sum.firstFence != null) { __result = 10000; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                bool excludeRepeaters = prevCell.IsValid && ContainsRepeater(__instance, prevCell);
                int maxPath = excludeRepeaters ? sum.maxPathCostNonRepeater : sum.maxPathCostAll;
                if (maxPath > cost) cost = maxPath;

                
                bool doorFlag = false;
                if (prevCell.IsValid && sum.Doors.Count > 0)
                {
                    Building_Door prevDoor = GridsUtility.GetEdifice(prevCell, map) as Building_Door;
                    if (prevDoor != null)
                    {
                        for (int i = 0; i < sum.Doors.Count; i++)
                        {
                            Building_Door d = sum.Doors[i] as Building_Door;
                            if (d == null) continue;
                            if (!d.FreePassage && !prevDoor.FreePassage) { doorFlag = true; break; }
                        }
                    }
                }

                
                object snow = fMapSnow.GetValue(map);
                if (snow == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // GetCategory 的返回类型就是 Verse.WeatherBuildupCategory（1.7 实测签名）⇒ 直接把枚举实例传下去，
                // 不能先转成 int（参数类型不匹配 ⇒ Invoke 抛异常 ⇒ 前缀回原体，整模块收益归零）。
                object snowCat = mSnowCategory.Invoke(snow, new object[] { c });
                if (snowCat == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!(snowCat is WeatherBuildupCategory)) snowCat = (WeatherBuildupCategory)Convert.ToInt32(snowCat);
                int snowAdd = Convert.ToInt32(mMovementAddOn.Invoke(null, new object[] { snowCat }));
                if (snowAdd > cost) cost = snowAdd;
                if (ModsConfig.OdysseyActive)
                {
                    object sand = fMapSand.GetValue(map);
                    if (sand == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    object sandCat = mSandCategory.Invoke(sand, new object[] { c });
                    if (sandCat == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (!(sandCat is WeatherBuildupCategory)) sandCat = (WeatherBuildupCategory)Convert.ToInt32(sandCat);
                    int sandAdd = Convert.ToInt32(mMovementAddOn.Invoke(null, new object[] { sandCat }));
                    if (sandAdd > cost) cost = sandAdd;
                }

                
                if (doorFlag) cost += 45;

                
                if (perceivedStatic)
                {
                    Array adj = fAdjacent.GetValue(null) as Array;
                    if (adj == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    for (int k = 0; k < adj.Length; k++)
                    {
                        object offObj = adj.GetValue(k);
                        if (offObj == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                        IntVec3 offset = (IntVec3)offObj;
                        IntVec3 nb = offset + c;
                        if (!GenGrid.InBounds(nb, map)) continue;
                        CellSummary ns = GetSummary(map, nb);
                        if (ns == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                        Fire f = ns.firstFire as Fire;
                        if (f == null) continue;                                 // 该邻格无火
                        if (fFireParent.GetValue(f) != null) continue;          // 火有父物 ⇒ 该邻格不计
                        
                        
                        int ox = Convert.ToInt32(fIntVecX.GetValue(offset));
                        int oz = Convert.ToInt32(fIntVecZ.GetValue(offset));
                        if (ox != 0 || oz != 0) cost += 150; else cost += 1000;
                    }
                }

                __result = cost;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7015.pathgrid-cost/" + Gate.Desc(e)); } catch { }
                return true;    // ⛔ 一律回原体：绝不给出半算的路径代价
            }
        }

        private static bool ContainsRepeater(PathGrid grid, IntVec3 prevCell)
        {
            object r = mContainsRepeater.Invoke(grid, new object[] { prevCell });
            return r is bool && (bool)r;
        }

        // ── 摘要：取 / 建 / 失效 ─────────────────────────────────────────────
        private static CellSummary GetSummary(Map map, IntVec3 c)
        {
            ThingGrid grid = map.thingGrid;
            if (grid == null) return null;
            List<Thing>[] cells = AccessTools.Field(typeof(ThingGrid), "thingGrid").GetValue(grid) as List<Thing>[];
            if (cells == null) return null;
            if (!GenGrid.InBounds(c, map)) return null;
            int ind = map.cellIndices.CellToIndex(c);
            if (ind < 0 || ind >= cells.Length) return null;
            List<Thing> list = cells[ind];
            if (list == null) return null;
            Dictionary<int, CellSummary> table = SummaryTable.GetValue(map, MakeTable);
            CellSummary sum;
            if (table.TryGetValue(ind, out sum)) { hits++; return sum; }
            sum = BuildSummary(list);
            table[ind] = sum;
            misses++;
            return sum;
        }

        private static Dictionary<int, CellSummary> MakeTable(object key)
        {
            return new Dictionary<int, CellSummary>();
        }

        private static CellSummary BuildSummary(List<Thing> list)
        {
            CellSummary sum = new CellSummary();
            for (int i = 0; i < list.Count; i++)
            {
                Thing t = list[i];
                if (t == null) continue;
                ThingDef d = t.def;
                if (d == null) continue;
                if ((int)d.passability == 2)
                {
                    if (sum.firstImpassable == null) sum.firstImpassable = t;
                    if (!d.forcePassableByFlyingPawns && sum.firstImpassableNotForce == null)
                        sum.firstImpassableNotForce = t;
                }
                if (d.building != null && d.building.isFence && sum.firstFence == null) sum.firstFence = t;
                if (d.pathCost > sum.maxPathCostAll) sum.maxPathCostAll = d.pathCost;
                bool repeater = IsRepeater(d);
                if (!repeater && d.pathCost > sum.maxPathCostNonRepeater) sum.maxPathCostNonRepeater = d.pathCost;
                if (t is Building_Door) sum.Doors.Add(t);
                if (sum.firstFire == null && t is Fire) sum.firstFire = t;
            }
            return sum;
        }

        private static bool IsRepeater(ThingDef d)
        {
            try { object r = mIsRepeater.Invoke(null, new object[] { d }); return r is bool && (bool)r; }
            catch (Exception e) { Probe.ReportException(Slot, "G7015", e); return false; }
        }

        [HarmonyPostfix]
        private static void PostfixRegisterInCell(ThingGrid __instance, object[] __args)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance, __args); } catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
        }

        [HarmonyPostfix]
        private static void PostfixDeregisterInCell(ThingGrid __instance, object[] __args)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance, __args); } catch (Exception e) { Probe.ReportException(Slot, "G7015", e); }
        }

        private static void Invalidate(ThingGrid grid, object[] args)
        {
            if (grid == null || args == null || args.Length < 2) return;
            IntVec3 c = (IntVec3)args[1];
            Map map = AccessTools.Field(typeof(ThingGrid), "map").GetValue(grid) as Map;
            if (map == null) return;
            int ind = map.cellIndices.CellToIndex(c);
            if (ind < 0) return;
            Dictionary<int, CellSummary> table = SummaryTable.GetValue(map, MakeTable);
            if (table != null && table.Remove(ind)) invalidated++;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(ThingGrid), typeof(PathGrid));
        }

        public static string Report()
        {
            return "G7015 摘要命中=" + hits + "｜摘要重建=" + misses + "｜摘要失效=" + invalidated + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            hits = misses = invalidated = bypassed = faults = 0;
            targetsFault = null;
        }

        public static string Diagnostics()
        {
            return "G7015 摘要命中=" + hits
                + "｜摘要重建=" + misses
                + "｜摘要失效=" + invalidated
                + "｜降级放行=" + bypassed
                + "｜故障=" + faults
                + "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }
    }
}
