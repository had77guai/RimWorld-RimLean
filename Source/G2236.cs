using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.TerrainGrid::TopTerrainAt(IntVec3) 把**同一次数组取值做两遍**，
    // 并且在两遍之间**把 CellToIndex 也重算了一次**。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 自实现解码器，锚点⑥⑦为正负对照）：
    
    
    //                       / call CellIndices::CellToIndex(IntVec3)->Int32   ← 第 1 次换算
    
    
    
    
    
    //                       / call CellIndices::CellToIndex(IntVec3)->Int32   ← 第 2 次换算
    
    
    
    
    //     两次取值之间原体没有写任何字段，因此第 2 遍是纯粹的重复计算。
    //
    // TopTerrainAt 对同一格重复计算 CellToIndex 两次。
    //   IntVec3 重载的 IL 实读逐项确认该重复计算。
    //
    
    
    //   一个 Targets() 返回两个重载会让同一个 Prefix 同时吃到 IntVec3 与 int 两种实参，
    //   要么被迫用 `object`/`__args` 收参（**每次调用多一次装箱**，而本条正是全游戏引用最密的
    //   高频原语，boxing 会把省下的两次乘加直接吃掉还倒亏），要么依赖「Harmony 对未匹配前缀参数
    //   填默认值」这一未在本工程实测过的行为。两个都不做。
    //   ⇒ Int32 重载的 2 次重复取值不在本模块覆盖范围内。
    //
    // 机制：**纯 prefix，命中时写 __result 并 return false（跳过原体）**。
    //   正确形状：`return false` = 跳过原方法体、采用 __result。
    //   - 命中（已把两次取值并成一次）⇒ __result = grid[idx] ?? TerrainDefOf.Soil; **return false**
    
    // ⚠ 越界**故意不接管**：原体在 topGrid[idx] 上抛 IndexOutOfRangeException；本模块同样在
    //   越界时 return true，让**原体自己抛**，异常类型/消息/抛出位置与原版完全一致。
    // ⛔ catch 里绝不写 __result 后 return false：那会把该次调用永久钉成 default(TerrainDef)=null，
    //   而 null 在本方法里等价于 Soil —— 等于一次异常就把该格地形永久改成泥土。
    //
    // 等价性论证（为什么这是零行为差异）：
    //   原体在两次取值之间**没有写任何字段、没有调用任何有副作用的方法**
    
    
    //   本模块取同一 (topGrid, idx) 一次并施加同一 null→Soil 兜底 ⇒ 逐位同值。
    //   唯一可能分歧是「两次取值之间有别的线程把 topGrid 字段换掉」，
    //   而本宿主逐格维护是单线程的，且即便发生，本模块给出的是**更新**的那一份值。
    //
    // 为什么是 prefix 而不是 postfix：
    //   ① 目标是「省掉原体里的重复计算」，只能靠跳过原体达成 ⇒ 必须是 prefix（postfix 无法跳体）。
    //      在「能 prefix 就不 transpiler」这一档内，本模块不写任何 transpiler。
    //   ② 精确锚点：只挂一个方法、只吃一个 IntVec3 参数，Validate 逐条断言形态。
    //   ③ 本靶 Verse.TerrainGrid::TopTerrainAt(IntVec3) 不与任何既有兼容补丁的挂载目标重叠。
    //
    // 与 G1483 的区别：
    //   G1483 用 `AccessTools.Method(typeof(TerrainGrid), "SetTerrain", null)` 取写侧 SetTerrain 的 FieldInfo 作失效锚点，
    //   与本模块读侧 TopTerrainAt 的重复取值问题不是同一路径、不是同一机制（G1483 在 GlowGrid::VisualGlowAt 内去重），不构成重复覆盖。
    //
    // 覆盖范围：成本只发生在「读某一格顶层地形」这一条路径上。
    // 逐路径核对：涉及 2 个相关方法，本模块逐条说明——
    //   ①Verse.TerrainGrid::TopTerrainAt() —— **已消除**（IntVec3 重载的 2 次 CellToIndex +
    //     2 次数组取值并成 1+1）。
    //   ②Verse.TerrainGrid::ResetGrids() —— **未消除**。该方法的成本是
    //     "五张 NumGridCells 长度 TerrainDef[]/ColorDef[] 常驻内存总账（400² 图约 6.4MB 引用堆）"，
    //     那要靠改存储布局（五数组合并 / 惰性分配）才消得掉，属于换设计而非省指令；
    //     且它是一次性构造期成本，不是每次访问付的钱。
    //   ⇒ 本模块只覆盖 2 条相关路径中的 1 条（TopTerrainAt），ResetGrids 的常驻内存成本不在覆盖范围内。
    //   ⚠ ResetGrids 余量（五张数组的常驻内存）若要消除只能改存储布局：
    //     消它只能改存储布局 ⇒ Verse.TerrainGrid::topGrid/underGrid/foundationGrid/tempGrid/colorGrid
    //     五字段类型不再是 TerrainDef[]/ColorDef[]，且 TopTerrainAt 的 null→Soil 兜底会变成
    //     「索引无效→Soil」⇒ 玩家可见：未铺地面格子的顶层地形与 overlay 颜色改变
    //     ⇒ 该改动会改变玩家可见的地形与颜色，且超出严格等价范围，故不在本模块范围内。
    // 安全阀见 ContractDescription 末段。
    // 生效条件：本模块**不引入任何时间窗 / 节奏门 / 计数门**，不存在「窗口 < 节奏导致永不触发」
    //   的风险。代价来自「同一次查询把同一个数组元素取两遍」这一恒定结构，与 tick 节奏完全解耦，
    //   被调一次省一次，生效不依赖任何节奏常量。
    [LeanModule("G2236", "TerrainGrid.TopTerrainAt(IntVec3) 同一格重复取值合并：2 次 CellToIndex + 2 次数组读取并成各 1 次", 2, HostGen.V17), HarmonyPatch]
    public static class G2236
    {
        public static ModuleState State;
        private const int Slot = 260;
        public const string ContractId = "G2236.D4.2.topterrainat-single-read.v1";

        public const string ContractDescription =
            "本模块消除 TopTerrainAt 重复取值成本的一部分\n" +
            "Verse.TerrainGrid::TopTerrainAt(IntVec3) 对**同一个数组的同一个下标取了两遍值**，\n" +
            "并且两遍之间**把 CellToIndex 也重算了一次**。\n" +
            "1.7 IL 实读：\n" +
            "  TopTerrainAt(IntVec3) codeSize=57 instructions=20\n" +
            "    IL: ldfld topGrid / ldfld map / ldflda cellIndices / ldarg.1\n" +
            "                      / call CellIndices::CellToIndex  ← 第 1 次换算\n" +
            "                      / ldelem.ref                ← 第 1 次取值\n" +
            "    IL: brtrue.s / ldsfld TerrainDefOf::Soil / ret\n" +
            "    IL: ldfld topGrid（又读一遍字段）/ …\n" +
            "                      / call CellIndices::CellToIndex  ← 第 2 次换算\n" +
            "                      / ldelem.ref                ← 第 2 次取值\n" +
            "  ⇒ 体内 ldfld topGrid 恰 2、ldelem.ref 恰 2、call CellToIndex 恰 2；\n" +
            "    两次取的是同一实例同一下标，期间原体未写任何字段 ⇒ 第 2 遍纯重复。\n" +
            "  TopTerrainAt 对同一格重复计算 CellToIndex 两次，与 IL 实读一致。\n" +
            "改什么：只在 Prefix 里做**一次** CellToIndex + **一次**数组取值 + 同一个 null→Soil 兜底，\n" +
            "     写进 __result 后 return false（跳过原体）。守卫/越界/字段缺失/catch 一律 return true。\n" +
            "     越界故意不接管：让原体自己抛 IndexOutOfRangeException，异常形态与原版逐字一致。\n" +
            "好处：全游戏引用最密的网格读接口（寻路/植物生长/肥力/温度/放牧都走它）每次访问\n" +
            "     少一次整数乘加、少一次字段读、少一次带边界检查的数组取数。\n" +
            "行为差异面：**无**。本模块是纯粹的重复计算消除——\n" +
            "     原体两次取值之间没有任何写操作，取的是同一 (数组实例, 下标)，\n" +
            "     故两次结果必等；本模块取一次并施加同一兜底，逐位同值。\n" +
            "     不改任何字段、不写日志、不缓存跨帧状态、不改变任何调用频率或顺序。\n" +
            "     （唯一理论分歧是「两次取值之间有别的线程替换 topGrid 字段」，\n" +
            "       而本宿主逐格维护为单线程；即便发生，本模块给的是更新后的那一份值。）\n" +
            "覆盖声明：涉及 2 条相关路径，本模块**只覆盖 TopTerrainAt 一条**。\n" +
            "     ResetGrids 涉及的是「五张 NumGridCells 数组的常驻内存总账」，\n" +
            "     消它要改存储布局（合并/惰性分配）= 换设计，不是省指令；\n" +
            "     且它是构造期一次性成本，不在每次访问路径上。\n" +
            "     ResetGrids 的常驻内存成本不在本模块覆盖范围内：改存储布局会改变地形与颜色，\n" +
            "       并把 null→Soil 兜底变成「索引无效→Soil」，超出严格等价范围，故不做。\n" +
            "       行为差异面：改存储布局会让 topGrid/underGrid/foundationGrid/tempGrid/colorGrid\n" +
            "       五字段类型不再是 TerrainDef[]/ColorDef[]，并把 TopTerrainAt 的 null→Soil\n" +
            "       兜底变成「索引无效→Soil」⇒ 玩家可见：未铺地面格子的顶层地形与 overlay 颜色改变。\n" +
            "     同理 TopTerrainAt(Int32) 重载（体内无 CellToIndex，只有 2 次重复取值）**未覆盖**，\n" +
            "     故意不与本模块共用一个 Prefix：那需要 object/__args 收参（每次调用多一次装箱），\n" +
            "     本条正是高频原语，boxing 会倒亏，故 Int32 重载不在本模块范围内。\n" +
            "安全阀：\n" +
            "  1. 锚点①：Verse.TerrainGrid 上「恰收 1 个 IntVec3、返回 TerrainDef、名为 TopTerrainAt」\n" +
            "     的方法必须恰好 1 个；且必须是实例方法。\n" +
            "  2. 锚点②：字段 topGrid 必须存在且类型 TerrainDef[]；字段 map 必须存在且类型 Verse.Map。\n" +
            "  3. 锚点③：该方法 codeSize 必须恰为 57、指令数恰为 20（形态变了即 Block）。\n" +
            "  4. 锚点④：体内 ldfld topGrid 恰 2、ldelem.ref 恰 2、call CellIndices::CellToIndex 恰 2\n" +
            "     （★ 这三个数就是缺陷本体；任何一个变化 ⇒ 原版已自行合并 ⇒ 无重复可消 ⇒ Block）。\n" +
            "  5. 锚点⑤：体内 ldelem.ref 之后必须紧跟 brtrue，且体内 ldsfld TerrainDefOf::Soil 恰 1\n" +
            "     （证明「null 兜底回 Soil」这条语义还在，锚点不许只看指令总数）。\n" +
            "  6. 锚点⑥（解码器正对照）：同体内 ldflda Verse.Map::cellIndices 必须**读得出**\n" +
            "     （1.7 实测恰为 2；读不出即判解码器缺陷，不作判负），\n" +
            "     且 ldfld TerrainGrid::map 恰为 2。\n" +
            "     期望值必须取实测形态而非理想形态，写错即由本锚点 Block。\n" +
            "  7. 锚点⑦（解码器负对照）：编造名 FabricatedMethodG2236 / FabricatedFieldG2236\n" +
            "     命中必须精确为 0。\n" +
            "  8. 锚点⑧：RimWorld.TerrainDefOf::Soil 字段必须取得到且类型为 Verse.TerrainDef\n" +
            "     （默认值来源不许靠文案硬写）。⚠ 只读 FieldInfo，**绝不 GetValue(null)**：\n" +
            "     取值会触发 TerrainDefOf 静态构造、连带初始化整棵 Def 树，\n" +
            "     在只加载两个游戏程序集的独立验证进程里会抛 FileLoadException。\n" +
            "  9. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**，绝不吞异常、绝不改判定结果。";

        private static FieldInfo fTopGrid;
        private static FieldInfo fMap;
        // ⚠ 性能权衡：热路径 Prefix 每次调用两次 FieldInfo.GetValue 反射（数十 ns × 2）会反超所省收益；
        
        //   ⇒ 改用强类型直读委托后，命中路径零反射、零装箱。
        private static Func<TerrainGrid, TerrainDef[]> topGridGet;
        private static Func<TerrainGrid, Map> mapGet;
        private static MethodBase Target;
        private static string targetsFault;
        private static long merged, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 这里**不写** catch { return new MethodBase[0]; }，也**不写** AccessTools.TypeByName。
        //   TypeByName 字符串版在宿主程序集尚未加载时返回 null ⇒「解析失败」与「1.7 上没这个成员」无法区分
        
        //   Validate() 跑得晚（程序集已加载）所以照样 PASS —— 这正是它能完整骗过整套验证的原因。
        //   ⇒ 一律 typeof 强引用，异常必须记下来并暴露在 Diagnostics()。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type tTerrainGrid = typeof(TerrainGrid);
                if (tTerrainGrid == null) { targetsFault = "typeof(Verse.TerrainGrid) 为 null"; return new MethodBase[0]; }

                MethodInfo hit = null;
                MethodInfo[] ms = tTerrainGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                         | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "TopTerrainAt") continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(IntVec3)) continue;
                    if (ms[i].ReturnType != typeof(TerrainDef)) continue;
                    hit = ms[i];
                }
                Target = hit;
                if (Target == null)
                    targetsFault = "Verse.TerrainGrid 上没有「1 参 IntVec3 → TerrainDef」的 TopTerrainAt";
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            // 2026-12-21 增补：除 IntVec3 重载外，追加 Int32 重载为第二靶（只吃 transpiler，不吃 Prefix）。
            MethodInfo hitInt = FindIntOverload();
            if (Target == null) return new MethodBase[0];
            if (hitInt == null) return new MethodBase[] { Target };
            return new MethodBase[] { Target, hitInt };
        }

        private static MethodInfo FindIntOverload()
        {
            try
            {
                MethodInfo[] ms = typeof(TerrainGrid).GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                         | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "TopTerrainAt") continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(int)) continue;
                    if (ms[i].ReturnType != typeof(TerrainDef)) continue;
                    return ms[i];
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2236", e); }
            return null;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            // 2026-12-21：外层类只挂 IntVec3 重载（Prefix 只绑定 IntVec3 c）；
            // Int32 重载由内嵌类 IntOverloadCse 单独挂 transpiler（Targets() 仍返回双靶供 Gate/ProbeAll 记账）。
            Targets();
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        // ── Validate：八项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2236要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2236宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tTerrainGrid = typeof(TerrainGrid);
            if (tTerrainGrid == null) return "G2236 Verse.TerrainGrid 类型解析不到";

            // 锚点①
            int sameName = 0;
            MethodInfo hit = null;
            MethodInfo[] ms = tTerrainGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                     | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "TopTerrainAt") continue;
                sameName++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(IntVec3) && ms[i].ReturnType == typeof(TerrainDef))
                    hit = ms[i];
            }
            if (sameName != 2)
                return "G2236锚点①失败：TerrainGrid 上名为 TopTerrainAt 的方法数=" + sameName +
                       "，要求恰好 2（IntVec3 重载 + Int32 重载）；多了少了都说明形态变了";
            if (hit == null) return "G2236锚点①失败：TopTerrainAt(IntVec3)→TerrainDef 签名缺失";
            if (hit.IsStatic) return "G2236锚点①失败：TopTerrainAt(IntVec3) 变成静态方法了（形态变了）";

            // 锚点②
            FieldInfo fTop = AccessTools.Field(tTerrainGrid, "topGrid");
            if (fTop == null) return "G2236锚点②失败：TerrainGrid::topGrid 字段取不到";
            if (fTop.FieldType != typeof(TerrainDef[]))
                return "G2236锚点②失败：topGrid 类型=" + fTop.FieldType.FullName + "，要求 TerrainDef[]";
            FieldInfo fMapF = AccessTools.Field(tTerrainGrid, "map");
            if (fMapF == null) return "G2236锚点②失败：TerrainGrid::map 字段取不到";
            if (fMapF.FieldType != typeof(Map))
                return "G2236锚点②失败：map 类型=" + fMapF.FieldType.FullName + "，要求 Verse.Map";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(hit, out body, out why)) return "G2236原 TopTerrainAt(IntVec3) IL 解码失败：" + why;

            // 锚点③
            if (body.Count != 20)
                return "G2236锚点③失败：TopTerrainAt(IntVec3) 指令数=" + body.Count + "，要求 20（1.7 实测形态已变）";
            if (CountILBytes(hit) != 57)
                return "G2236锚点③失败：TopTerrainAt(IntVec3) codeSize=" + CountILBytes(hit) + "，要求 57";

            // 锚点④：★ 缺陷本体 —— 字段读 2 次 / 数组取值 2 次 / 换算 2 次。
            int topLoads = CountFieldAccess(body, "Verse.TerrainGrid", "topGrid");
            int elems = 0, cellToIdx = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode == OpCodes.Ldelem_Ref) elems++;
                if (body[i].opcode == OpCodes.Call)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (mb != null && mb.Name == "CellToIndex") cellToIdx++;
                }
            }
            if (topLoads != 2)
                return "G2236锚点④失败：体内 topGrid 读取数=" + topLoads + "，要求 2（1.7 实测形态已变）";
            if (elems != 2)
                return "G2236锚点④失败：体内 ldelem.ref 数=" + elems + "，要求 2 —— 原版若已自行合并则无重复可消，拒绝安装";
            if (cellToIdx != 2)
                return "G2236锚点④失败：体内 CellToIndex 调用数=" + cellToIdx + "，要求 2 —— 原版若已自行合并则无重复可消，拒绝安装";

            // 锚点⑤：null 兜底语义必须还在。
            if (CountLdsfld(body, "RimWorld.TerrainDefOf", "Soil") != 1)
                return "G2236锚点⑤失败：体内 TerrainDefOf::Soil 静态字段读取数≠1（null→Soil 兜底语义已变）";

            // 锚点⑥：解码器正对照 —— 同体内 cellIndices 的取址必须能被读出来。
            
            //   cellIndices 与 topGrid / CellToIndex 一样，也参与了「算两遍」这件事。
            //   初版实现误把它写成 1，被 Validate 当场 Block（这正是锚点该干的事：
            //   它挡住的是**我把期望值写成理想形态而不是实测形态**这种错）。
            //   ⇒ 这里断言「读得出且恰为 2」：读不出（=0）判解码器缺陷，形态变了也 Block。
            int ciAddr = CountFieldAccess(body, "Verse.Map", "cellIndices");
            if (ciAddr == 0)
                return "G2236锚点⑥（正对照）失败：Map::cellIndices 在方法体内读数为 " + ciAddr +
                       " —— 判定为解码器缺陷，不作 IL 判负";
            if (ciAddr != 2)
                return "G2236锚点⑥失败：Map::cellIndices 在方法体内读数为 " + ciAddr +
                       "，要求 2（1.7 实测 IL / IL 各一次；变了说明形态已变）";
            int mapLoads = CountFieldAccess(body, "Verse.TerrainGrid", "map");
            if (mapLoads != 2)
                return "G2236锚点⑥失败：TerrainGrid::map 在方法体内读数为 " + mapLoads + "，要求 2";

            // 锚点⑦：解码器负对照 —— 编造名必须精确 0。
            if (CountMethodName(body, "FabricatedMethodG2236") != 0)
                return "G2236锚点⑦（负对照）异常：FabricatedMethodG2236 命中≠0，匹配判据不可信";
            if (CountFieldAccess(body, "Verse.TerrainGrid", "FabricatedFieldG2236") != 0)
                return "G2236锚点⑦（负对照）异常：FabricatedFieldG2236 命中≠0，匹配判据不可信";

            // 锚点⑧：默认值来源不许靠文案硬写。
            // ⚠ 这里**只读 FieldInfo，绝不 GetValue(null)**：
            //   取值会触发 RimWorld.TerrainDefOf 的静态构造 ⇒ 连带初始化整棵 Def 树
            //   ⇒ 在「只加载两个游戏程序集」的独立验证进程里会抛
            //   FileLoadException（Microsoft.Extensions.ObjectPool.dll 版本不匹配）。
            //   初版实现就踩了这个：G2236 在独立验证进程里直接 THREW。改为只核字段存在性与类型。
            FieldInfo fSoil = AccessTools.Field(typeof(TerrainDefOf), "Soil");
            if (fSoil == null) return "G2236锚点⑧失败：RimWorld.TerrainDefOf::Soil 取不到";
            if (fSoil.FieldType != typeof(TerrainDef))
                return "G2236锚点⑧失败：TerrainDefOf::Soil 类型=" + fSoil.FieldType.FullName + "，要求 Verse.TerrainDef";

            // ── 锚点⑨（2026-12-21 试验段）：TopTerrainAt(Int32) 重载 —— transpiler CSE 靶的形状钉定 ──
            MethodInfo hitInt = FindIntOverload();
            if (hitInt == null) return "G2236锚点⑨失败：TerrainGrid 上 TopTerrainAt(Int32)→TerrainDef 重载缺失";
            if (hitInt.IsStatic) return "G2236锚点⑨失败：TopTerrainAt(Int32) 变成静态方法了（形态变了）";
            List<DecodedInsn> bodyInt; string whyInt;
            if (!TryDecode(hitInt, out bodyInt, out whyInt)) return "G2236锚点⑨：TopTerrainAt(Int32) IL 解码失败：" + whyInt;
            if (bodyInt.Count != 12) return "G2236锚点⑨失败：TopTerrainAt(Int32) 指令数=" + bodyInt.Count + "，要求 12";
            if (CountILBytes(hitInt) != 25) return "G2236锚点⑨失败：TopTerrainAt(Int32) codeSize=" + CountILBytes(hitInt) + "，要求 25";
            if (CountFieldAccess(bodyInt, "Verse.TerrainGrid", "topGrid") != 2)
                return "G2236锚点⑨失败：TopTerrainAt(Int32) 体内 topGrid 读取数≠2（重复取值形态已变，拒绝安装 transpiler）";
            int elemsInt = 0;
            for (int i = 0; i < bodyInt.Count; i++) if (bodyInt[i].opcode == OpCodes.Ldelem_Ref) elemsInt++;
            if (elemsInt != 2) return "G2236锚点⑨失败：TopTerrainAt(Int32) 体内 ldelem.ref 数=" + elemsInt + "，要求 2";
            if (CountLdsfld(bodyInt, "RimWorld.TerrainDefOf", "Soil") != 1)
                return "G2236锚点⑨失败：TopTerrainAt(Int32) 体内 TerrainDefOf::Soil 读取数≠1（null→Soil 兜底语义已变）";

            return null;
        }

        // ── prefix ────────────────────────────────────────────────────────────
        // ⚠ 极性（coreclr + 工坊 Harmony 真程序集实测）：
        //   Prefix 返回 false = 跳过原方法体并采用 __result；返回 true = 继续执行原体。
        //   ⇒ 命中 ⇒ 写 __result + return false；守卫/未命中/越界/catch ⇒ 一律 return true。
        // 一次性编译 topGrid / map 两个字段的强类型直读委托；字段缺失/类型漂移/编译异常 ⇒ false（调用方放行原体）。
        private static bool BuildAccessors()
        {
            if (topGridGet != null && mapGet != null) return true;
            try
            {
                FieldInfo ft = fTopGrid, fm = fMap;
                if (ft == null || fm == null)
                {
                    ft = fTopGrid = AccessTools.Field(typeof(TerrainGrid), "topGrid");
                    fm = fMap = AccessTools.Field(typeof(TerrainGrid), "map");
                    if (ft == null || fm == null) { targetsFault = "topGrid / map 字段解析不到"; return false; }
                }
                if (ft.FieldType != typeof(TerrainDef[]) || fm.FieldType != typeof(Map)) return false;
                if (topGridGet == null)
                {
                    DynamicMethod dm = new DynamicMethod("G2236_TopGridGet", typeof(TerrainDef[]),
                        new Type[] { typeof(TerrainGrid) }, typeof(TerrainGrid), true);
                    ILGenerator ig = dm.GetILGenerator();
                    ig.Emit(OpCodes.Ldarg_0);
                    ig.Emit(OpCodes.Ldfld, ft);
                    ig.Emit(OpCodes.Ret);
                    topGridGet = (Func<TerrainGrid, TerrainDef[]>)dm.CreateDelegate(typeof(Func<TerrainGrid, TerrainDef[]>));
                }
                if (mapGet == null)
                {
                    DynamicMethod dm = new DynamicMethod("G2236_MapGet", typeof(Map),
                        new Type[] { typeof(TerrainGrid) }, typeof(TerrainGrid), true);
                    ILGenerator ig = dm.GetILGenerator();
                    ig.Emit(OpCodes.Ldarg_0);
                    ig.Emit(OpCodes.Ldfld, fm);
                    ig.Emit(OpCodes.Ret);
                    mapGet = (Func<TerrainGrid, Map>)dm.CreateDelegate(typeof(Func<TerrainGrid, Map>));
                }
                return topGridGet != null && mapGet != null;
            }
            catch (Exception e)
            {
                faults++;
                topGridGet = null; mapGet = null;
                targetsFault = "字段直读委托编译失败: " + e.GetType().Name;
                return false;
            }
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(object __instance, IntVec3 c, ref TerrainDef __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (topGridGet == null || mapGet == null)
                {
                    if (!BuildAccessors()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }

                TerrainGrid tg = (TerrainGrid)__instance;
                TerrainDef[] grid = topGridGet(tg);
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = mapGet(tg);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                CellIndices ci = map.cellIndices;
                
                //   CellIndices 是结构体字段，故这里没有也不该有 null 检查 —— 加了反而是 CS0019。
                int idx = ci.CellToIndex(c);
                
                if ((uint)idx >= (uint)grid.Length) { if (meter) ModuleProbe.Miss(Slot); return true; }

                TerrainDef v = grid[idx];
                __result = (v != null) ? v : TerrainDefOf.Soil;
                merged++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 里绝不写 __result 再 return false：那会把该格永久钉成 null == Soil。
                try { Gate.Block(State, "G2236.topterrainat-merge/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        // ── 2026-12-21 试验段（可回滚）──────────────────────────────────────────────────────
        // 设计：Prefix 原样只挂 IntVec3 重载（不经 Targets 双靶吃到 Int32 实参，避免参数名不匹配/装箱倒亏）；
        //       Int32 重载由内嵌 [HarmonyPatch] 类 IntOverloadCse 单独挂 [HarmonyTranspiler]（原地 CSE）：
        
        // 回滚：删除本 Install、IntOverloadCse、FindIntOverload、Targets 第二靶与 Validate 锚点⑨即回到未加此段时的行为。
        public static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(G2236)).Patch();
            harmony.CreateClassProcessor(typeof(IntOverloadCse)).Patch();
        }

        [HarmonyPatch]
        private static class IntOverloadCse
        {
            [HarmonyTargetMethod]
            private static MethodBase TargetMethod() { return FindIntOverload(); }

            private static bool IsTopGridLdfld(CodeInstruction c)
            {
                return c.opcode == OpCodes.Ldfld && c.operand is FieldInfo && ((FieldInfo)c.operand).Name == "topGrid";
            }

            private static bool IsSoilLdsfld(CodeInstruction c)
            {
                return c.opcode == OpCodes.Ldsfld && c.operand is FieldInfo && ((FieldInfo)c.operand).Name == "Soil";
            }

            [HarmonyTranspiler]
            private static IEnumerable<CodeInstruction> CseTopTerrainAtInt(
                IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase method)
            {
                List<CodeInstruction> snapshot;
                try { snapshot = instructions.ToList(); }
                catch (Exception e) { Probe.ReportException(Slot, "G2236", e); return instructions; }

                try
                {
                    if (method == null) return snapshot;
                    MethodInfo mi = method as MethodInfo;
                    if (mi == null || mi.ReturnType != typeof(TerrainDef)) return snapshot;
                    ParameterInfo[] ps = method.GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(int)) return snapshot;
                    if (snapshot.Count != 12) return snapshot;

                    if (snapshot[0].opcode != OpCodes.Ldarg_0) return snapshot;
                    if (!IsTopGridLdfld(snapshot[1])) return snapshot;
                    if (snapshot[2].opcode != OpCodes.Ldarg_1) return snapshot;
                    if (snapshot[3].opcode != OpCodes.Ldelem_Ref) return snapshot;
                    if (snapshot[4].opcode != OpCodes.Brtrue_S) return snapshot;
                    if (!IsSoilLdsfld(snapshot[5])) return snapshot;
                    if (snapshot[6].opcode != OpCodes.Ret) return snapshot;
                    if (snapshot[7].opcode != OpCodes.Ldarg_0) return snapshot;
                    if (!IsTopGridLdfld(snapshot[8])) return snapshot;
                    if (snapshot[9].opcode != OpCodes.Ldarg_1) return snapshot;
                    if (snapshot[10].opcode != OpCodes.Ldelem_Ref) return snapshot;
                    if (snapshot[11].opcode != OpCodes.Ret) return snapshot;

                    Label nonNullLabel = (Label)snapshot[4].operand;
                    // 丢弃/替换指令不得携带异常块；brtrue 目标必须落在保留指令上，否则原样放行。
                    for (int k = 8; k <= 11; k++)
                    {
                        if (snapshot[k].blocks != null && snapshot[k].blocks.Count > 0) return snapshot;
                    }
                    if (!snapshot[7].labels.Contains(nonNullLabel)) return snapshot;

                    LocalBuilder local = generator.DeclareLocal(typeof(TerrainDef));
                    List<Label> relocated = snapshot[7].labels.ToList();
                    snapshot[7].labels.Clear();

                    var output = new List<CodeInstruction>();
                    output.Add(snapshot[0]);
                    output.Add(snapshot[1]);
                    output.Add(snapshot[2]);
                    output.Add(snapshot[3]);
                    
                    
                    output.Add(new CodeInstruction(OpCodes.Dup));
                    output.Add(new CodeInstruction(OpCodes.Stloc, local));
                    output.Add(snapshot[4]);
                    output.Add(snapshot[5]);
                    output.Add(snapshot[6]);
                    var loadLocal = new CodeInstruction(OpCodes.Ldloc, local);
                    loadLocal.labels.Add(nonNullLabel);
                    for (int i = 0; i < relocated.Count; i++) loadLocal.labels.Add(relocated[i]);
                    output.Add(loadLocal);
                    output.Add(new CodeInstruction(OpCodes.Ret));
                    return output;
                }
                catch (Exception e)
                {
                    Probe.ReportException(Slot, "G2236", e);
                    return snapshot;
                }
            }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(TerrainGrid), typeof(CellIndices));
        }

        public static void Clear() { merged = bypassed = faults = 0; fTopGrid = null; fMap = null; targetsFault = null; topGridGet = null; mapGet = null; }

        public static string Report()
        {
            return "G2236 已合并=" + merged + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2236 已合并(省一次取值+一次换算)次数=" + merged +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        private static int CountILBytes(MethodBase mb)
        {
            if (mb == null) return -1;
            MethodBody b = mb.GetMethodBody();
            if (b == null) return -1;
            byte[] ilb = b.GetILAsByteArray();
            return ilb == null ? -1 : ilb.Length;
        }

        private static int CountFieldAccess(List<DecodedInsn> body, string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
            }
            return n;
        }

        private static int CountLdsfld(List<DecodedInsn> body, string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
            }
            return n;
        }

        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Call && body[i].opcode != OpCodes.Callvirt
                    && body[i].opcode != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }

        // ── IL 走步器（沿用 G2168 / G2179 / G2180 / G2184 的约定）：
        
        //    （Value 用 (ushort) 掩码消掉 Int16 符号扩展；未知 OperandType 直接抛）────────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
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

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2236", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2236", e); }

            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];

                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int slot = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start]);
                int len = StepTable[slot];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }

                DecodedInsn ci = new DecodedInsn(oc);
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                int opnd = opndRaw;
                switch (ot)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度: " + i + " != " + ilb.Length; return false; }
            result = list;
            return true;
        }
    }
}
