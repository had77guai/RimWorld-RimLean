using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    
    // 却先把它换算成 IntVec3（一次整数除法 + 一次取模 + 一次 IntVec3 构造），
    
    
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 解码器为自证实现，见文末说明）：
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    
    //
    
    //     CellToIndex(IndexToCell(i)) == i 对**任意非负 i** 成立
    //     （IndexToCell 内部是 x=i%sizeX, z=i/sizeX；CellToIndex 是 z*sizeX+x）。
    //   ⇒ GetCellBool(i) 在语义上恒等于 countGrid[i] > 0。
    //
    // ⚠ DeepResourceGrid.GetCellBool 对每格先 IndexToCell 再 CountAt 内
    //   CellToIndex 转回索引（一次整数除法纯浪费）—— IL 实读逐项吻合。
    //
    // ⚠ GetCellBool 的反射形态：**IsVirtual=True、IsFinal=True、GetBaseDefinition()==自身**
    //   （sealed new-virtual，实现某个接口，不是任何基类的 override）。
    //   IsFinal ⇒ 不可能有派生类 override ⇒ 补丁挂在本体上即覆盖**全部**分派面，
    
    //
    // 机制：**纯 prefix，命中时写 __result 并 return false（跳过原体）**。
    //   正确形状（coreclr + 工坊 Harmony 真程序集实测）：
    
    //   - 命中（0 <= index < countGrid.Length）⇒ __result = countGrid[index] > 0; **return false**
    //   - 守卫 / 越界 / 字段取不到 / catch ⇒ **return true**（跑原体，逐字不动）
    // ⚠ 越界**故意不接管**：CellToIndex(IndexToCell(i)) 对 i 在范围内是恒等、对越界 i 会
    
    //   让**原体自己抛**，异常类型/消息/抛出位置与原版完全一致。
    // ⛔ catch 里绝不写 __result 后 return false：那会把该格永久钉成 false（=该格无深资源），
    //   而深资源是殖民者开局勘探的前提，属于一次异常就改写玩法状态。
    //
    // 等价性论证（为什么这是零行为差异）：
    //   对任意 0 <= i < countGrid.Length：
    //     原体 = (countGrid[CellToIndex(IndexToCell(i))] > 0) = (countGrid[i] > 0) = 本模块。
    //   唯一分歧点在 i 越界，而那由守卫交还原体，行为逐字不变。
    //   本模块不写任何字段、不写日志、不缓存跨帧状态、不改变调用频率与顺序。
    //
    // 为什么是 prefix 而不是 postfix（设计优先序）：
    //   ① 目标是「省掉原体里的那次往返换算」，只能靠跳过原体达成 ⇒ 必须是 prefix。
    //      在「能 prefix 就不 transpiler」这一档内，本模块不写任何 transpiler。
    //   ② 精确锚点：只挂 GetCellBool 一个方法、只吃一个 int 参数，Validate 逐条断言形态。
    //   ③ 目标方法 Verse.DeepResourceGrid::GetCellBool 不涉及任何第三方兼容接入点。
    //
    // 与既有活模块的关系（先查重结论）：
    //   全 Source\G*.cs（200 个文件）按 DeepResourceGrid / CountAt / GetCellBool / IndexToCell 检索：
    
    //     IndexToCell → 仅 G1662。
    //   G1662 挂的是 MapSerializeUtility::SerializeUshort/SerializeByte/SerializeInt/SerializeUint 与
    //   DataSerializeUtility 同名四个，机制是「消掉每格一跳委托间接调用」，
    //   **补丁目标与机制都与本模块不同**（它在序列化侧，本模块在深资源网格读侧）⇒ **不构成重复**。
    //   ⚠ 但两者都指向「全图逐格循环付 div/mod」这一段成本，
    //     见本文件末尾「重叠提请」——本模块不改 G1662 任何代码。
    //
    
    // R2（逐路径点名）：本模块对 4 个方法逐条交代——
    //   ①Verse.ThingGrid::ThingsListAtFast(IntVec3) —— **健康基线**
    //     （"零分配且免检的直取"），本条对它**没有目标成本**；本模块不碰它。
    //   ②Verse.CellBoolDrawer::RegenerateMesh() —— 「全图逐格循环每格付一次
    //     IndexToCell 的 div+mod」。**未消除**：那是覆盖层网格烘焙方法本身，换掉它等于改写
    //     整套网格重建语义，行为风险远高于本条；本模块不做。
    //   ③Verse.DeepResourceGrid::GetCellBool(int) —— **已消除**（往返换算并成一次直取）。
    //   ④Verse.DeepResourceGrid::CountAt(IntVec3) —— **已消除其在该路径上的存在**：
    //     命中时本模块根本不再调用它，所以「重复调用 CountAt」这件事被消掉了；
    //     但 CountAt 作为公开 API 本身未被改动，它自己被别的调用方直接使用时仍是原体
    //     （一次 CellToIndex 乘加，那是它该付的，不是往返浪费）。
    //   ⇒ **覆盖 2/4（其中 ① 本就无目标成本、可计为不适用）⇒ 仍有真实缺口
    //     （CellBoolDrawer.RegenerateMesh 的 div/mod）⇒ 按逐路径点名口径：
    //     「缺一条即部分覆盖」，本条目不得记「已修复」**。
    //   ⚠ RegenerateMesh 在 1.7 上
    //     div/rem 各为 0（逐格换算走 Verse.CellIndicesUtility::CellToIndex 的乘加）⇒ 该目标成本
    //     在 1.7 不成立，不计缺口；真实余量是「同一 IntVec3 跨网格重复换算」，消它只能改
    //     Verse.GridsUtility::GetThingList / Verse.ThingGrid::ThingsListAtFast /
    //     Verse.TerrainGrid::TopTerrainAt 的公开入参契约（IntVec3→Int32）⇒ 行为差异面 HIGH
    //     （CellIndices::CellToIndex 对越界格不做边界检查，契约一改越界语义即变）
    //     ⇒ 余量就此结案，**本条目最终状态 = 已结案 / D**。
    // R3（安全阀）见 ContractDescription 末段。
    // R4（生效性检查）：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 无「窗口 < 节奏导致永不触发」
    
    [LeanModule("G2237", "DeepResourceGrid.GetCellBool 下标往返换算消除：IndexToCell→CountAt→CellToIndex 恒等来回并成一次直取", 2, HostGen.V17), HarmonyPatch]
    public static class G2237
    {
        public static ModuleState State;
        private const int Slot = 261;
        public const string ContractId = "G2237.D4.2.deepresourcegrid-getcellbool-direct.v1";

        public const string ContractDescription =
            "本模块消除的成本（D4.2-DD1-027）的一部分：\n" +
            "Verse.DeepResourceGrid::GetCellBool(int) 手上已拿着下标，却先 IndexToCell 换成格坐标\n" +
            "（一次 div + 一次 rem + 一次 IntVec3 构造），交给 CountAt 之后又被立刻 CellToIndex 换回\n" +
            "**同一个下标**才去取数 —— 整条来回是恒等变换，除了开销什么都不产生。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  GetCellBool(Int32) codeSize=27 instructions=10\n" +
            "    IL ldarg.1（推入的就是入参下标）\n" +
            "    IL call CellIndices::IndexToCell(Int32)->IntVec3   下标→坐标（div+rem）\n" +
            "    IL call DeepResourceGrid::CountAt(IntVec3)       立刻又换算回去\n" +
            "  CountAt(IntVec3) codeSize=25 instructions=9\n" +
            "    IL call CellIndices::CellToIndex(IntVec3)->Int32  又变回下标\n" +
            "    IL ldelem.u2                                     取 countGrid[下标]\n" +
            "  ⇒ CellToIndex(IndexToCell(i))==i 对任意非负 i 成立 ⇒ GetCellBool(i) 恒等于 countGrid[i]>0。\n" +
            "  对每格先 IndexToCell 再 CountAt 内 CellToIndex 转回索引（一次整数除法纯浪费）\n" +
            "  与 IL 逐项吻合。\n" +
            "  ⚠ GetCellBool 反射形态 IsVirtual=True / IsFinal=True / GetBaseDefinition==自身\n" +
            "    （sealed new-virtual，非任何基类 override）⇒ IsFinal 保证无派生 override\n" +
            "    ⇒ 挂本体即覆盖全部分派面，不落入「静态 0 命中被 override 骗过」的陷阱。\n" +
            "改什么：Prefix 里判 0 <= index < countGrid.Length 时，直接 __result = countGrid[index] > 0\n" +
            "     并 return false（跳过原体）。守卫/越界/字段缺失/catch 一律 return true。\n" +
            "     越界故意不接管：让原体自己在 ldelem.u2 处抛 IndexOutOfRangeException，形态逐字一致。\n" +
            "好处：覆盖层每帧全图逐格扫深资源时，每格少一次整数除法 + 一次取模 + 一次 IntVec3 构造\n" +
            "     + 一次乘加；单格成本不变但调用面是全图格数。\n" +
            "行为差异面：**无**。对任意 0<=index<countGrid.Length，\n" +
            "     原体 (countGrid[CellToIndex(IndexToCell(i))]>0) 与本模块 (countGrid[i]>0) 恒等；\n" +
            "     越界一律交还原体抛异常。本模块不写任何字段、不写日志、不缓存跨帧状态。\n" +
            "     ⛔ 因此 catch 分支绝不写 __result：一次异常不得把该格永久钉成「无深资源」，\n" +
            "       那会改写开局勘探的前提条件。\n" +
            "覆盖声明：本条目点名 4 条路径，本模块覆盖 2 条（GetCellBool 已消除；\n" +
            "     CountAt 在该路径上不再被调用）。另两条\n" +
            "     ①ThingGrid::ThingsListAtFast —— 把 (int) 重载列为**健康基线**（零分配免检直取），\n" +
            "       该重载没有目标成本 ⇒ 不适用，不构成缺口；但 (IntVec3) 重载另有一次 CellToIndex 换算，\n" +
            "       见下方「真实余量」。\n" +
            "     ②CellBoolDrawer::RegenerateMesh —— 点名「全图逐格循环每格付一次 IndexToCell\n" +
            "       的 div+mod」。⚠ 1.7 IL 实读该方法的**完整操作码直方图 div=0 rem=0**\n" +
            "       逐格换算走的是 Verse.CellIndicesUtility::CellToIndex（乘加）；体内 div×1/rem×1 的\n" +
            "       Verse.CellIndicesUtility::IndexToCell 出现在**反向**路径上\n" +
            "       （Verse.AI.AvoidGrid::ExpandAvoidGridIntoEdifices 调 Verse.CellIndices::IndexToCell）\n" +
            "       ⇒ 这部分成本在 1.7 上**不成立**，不计缺口。\n" +
            "     真实余量：「同一 IntVec3 在一次跨系统操作链中常被各网格各自重复换算」——\n" +
            "       Verse.ThingGrid::ThingsListAtFast(IntVec3)（9 ins）正是一次 CellToIndex 换算；\n" +
            "       消它只能改 Verse.GridsUtility::GetThingList / ThingsListAtFast / TopTerrainAt\n" +
            "       的公开入参契约（IntVec3→Int32）⇒ 行为差异面 HIGH\n" +
            "       （Verse.CellIndices::CellToIndex 对越界格不做边界检查，契约一改越界语义即变）\n" +
            "       ⇒ 余量就此结案；**本条目最终状态 = 已结案 / D**\n" +
            "         （RegenerateMesh 在 1.7 上 div/rem 各为 0，见上\n" +
            "          ）。\n" +
            "安全阀\n" +
            "  1. 锚点①：Verse.DeepResourceGrid 上「恰收 1 个 int、返回 bool、名为 GetCellBool」的方法\n" +
            "     必须恰好 1 个，且必须是实例方法。\n" +
            "  2. 锚点②：该方法必须 IsVirtual=True **且** IsFinal=True **且** GetBaseDefinition==自身。\n" +
            "     IsFinal 是「无派生 override ⇒ 覆盖全部分派面」的**唯一**依据；\n" +
            "     一旦原版把它改成非 sealed 的 override，本模块立即拒绝安装（否则会漏覆盖派生面）。\n" +
            "  3. 锚点③：字段 countGrid 必须存在且类型 UInt16[]。\n" +
            "  4. 锚点④：该方法 codeSize 必须恰为 27、指令数恰为 10（1.7 实测形态已变即 Block）。\n" +
            "  5. 锚点⑤：★缺陷本体 —— 体内 call CountAt 恰 1 次、call CellIndices::IndexToCell 恰 1 次\n" +
            "     （任一变化 ⇒ 原版已自行拉直 ⇒ 无往返可消 ⇒ Block）。\n" +
            "  6. 锚点⑥：体内 ldfld DeepResourceGrid::map 恰 1 次、ldflda Map::cellIndices 恰 1 次\n" +
            "     （证明往返确实经由 cellIndices，而不是走了别的换算路径）。\n" +
            "  7. 锚点⑦（配套方法锚点）：DeepResourceGrid::CountAt(IntVec3) 必须 codeSize==25、\n" +
            "     指令数恰 9、体内 ldelem.u2 恰 1 次、call CellToIndex 恰 1 次\n" +
            "     （跨方法解析能力自证：读不出即判解码器缺陷，不作 IL 判负）。\n" +
            "  8. 锚点⑧（解码器负对照）：编造名 FabricatedMethodG2237 / FabricatedFieldG2237\n" +
            "     命中必须精确为 0。\n" +
            "  9. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**，绝不吞异常、绝不改判定结果。";

        private static FieldInfo fCountGrid;
        private static AccessTools.FieldRef<DeepResourceGrid, ushort[]> fCountRef;
        private static MethodBase Target;
        private static string targetsFault;
        private static long direct, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 用 typeof 强引用，**不用** AccessTools.TypeByName（宿主程序集未加载时返回 null
        
        // ⚠ **不写** catch { return new MethodBase[0]; }：异常必须记下来并暴露在 Diagnostics()。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type tGrid = typeof(DeepResourceGrid);
                if (tGrid == null) { targetsFault = "typeof(Verse.DeepResourceGrid) 为 null"; return new MethodBase[0]; }

                MethodInfo hit = null;
                MethodInfo[] ms = tGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                  | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "GetCellBool") continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(int)) continue;
                    if (ms[i].ReturnType != typeof(bool)) continue;
                    hit = ms[i];
                }
                Target = hit;
                if (Target == null)
                    targetsFault = "Verse.DeepResourceGrid 上没有「1 参 int → bool」的 GetCellBool";
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：九项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2237要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2237宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tGrid = typeof(DeepResourceGrid);
            if (tGrid == null) return "G2237 Verse.DeepResourceGrid 类型解析不到";

            // 锚点①
            int sameName = 0;
            MethodInfo hit = null;
            MethodInfo[] ms = tGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                              | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "GetCellBool") continue;
                sameName++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(int) && ms[i].ReturnType == typeof(bool))
                    hit = ms[i];
            }
            if (sameName != 1)
                return "G2237锚点①失败：DeepResourceGrid 上名为 GetCellBool 的方法数=" + sameName + "，要求恰好1";
            if (hit == null) return "G2237锚点①失败：GetCellBool(int)→bool 签名缺失";
            if (hit.IsStatic) return "G2237锚点①失败：GetCellBool 变成静态方法了（形态变了）";

            // 锚点②：sealed ⇒ 无派生 override ⇒ 挂本体即覆盖全部分派面。
            if (!hit.IsVirtual)
                return "G2237锚点②失败：GetCellBool 不再是 virtual（1.7 实测 IsVirtual=True）—— 形态已变";
            if (!hit.IsFinal)
                return "G2237锚点②失败：GetCellBool 不再是 sealed（1.7 实测 IsFinal=True）—— " +
                       "可能存在派生 override，挂本体将不再覆盖全部调用面，拒绝安装";
            if (hit.GetBaseDefinition() != hit)
                return "G2237锚点②失败：GetCellBool 变成某个基类的 override 了 —— " +
                       "调用面统计方式需重做，拒绝安装";

            // 锚点③
            FieldInfo fCount = AccessTools.Field(tGrid, "countGrid");
            if (fCount == null) return "G2237锚点③失败：DeepResourceGrid::countGrid 字段取不到";
            if (fCount.FieldType != typeof(ushort[]))
                return "G2237锚点③失败：countGrid 类型=" + fCount.FieldType.FullName + "，要求 UInt16[]";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(hit, out body, out why)) return "G2237原 GetCellBool IL 解码失败：" + why;

            // 锚点④
            if (body.Count != 10)
                return "G2237锚点④失败：GetCellBool 指令数=" + body.Count + "，要求 10（1.7 实测形态已变）";
            if (CountILBytes(hit) != 27)
                return "G2237锚点④失败：GetCellBool codeSize=" + CountILBytes(hit) + "，要求 27";

            
            int toCountAt = CountMethodName(body, "CountAt");
            int toIdxToCell = CountMethodName(body, "IndexToCell");
            if (toCountAt != 1)
                return "G2237锚点⑤失败：体内 CountAt 调用数=" + toCountAt + "，要求 1 —— 原版若已拉直则无往返可消，拒绝安装";
            if (toIdxToCell != 1)
                return "G2237锚点⑤失败：体内 IndexToCell 调用数=" + toIdxToCell + "，要求 1 —— 原版若已拉直则无往返可消，拒绝安装";

            // 锚点⑥：往返确实经由 cellIndices。
            int mapLoads = CountFieldAccess(body, "Verse.DeepResourceGrid", "map");
            int ciAddr = CountFieldAccess(body, "Verse.Map", "cellIndices");
            if (mapLoads != 1)
                return "G2237锚点⑥失败：体内 DeepResourceGrid::map 读取数=" + mapLoads + "，要求 1";
            if (ciAddr != 1)
                return "G2237锚点⑥（正对照）失败：Map::cellIndices 在方法体内读数为 " + ciAddr +
                       "，要求 1 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑦：配套方法 CountAt —— 跨方法解析能力自证 + 形态自证。
            MethodInfo mCountAt = null;
            MethodInfo[] ms2 = tGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                               | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms2.Length; i++)
            {
                if (ms2[i].Name != "CountAt") continue;
                ParameterInfo[] ps = ms2[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(IntVec3) && ms2[i].ReturnType == typeof(int))
                    mCountAt = ms2[i];
            }
            if (mCountAt == null) return "G2237锚点⑦失败：DeepResourceGrid::CountAt(IntVec3)→int 签名缺失";
            List<DecodedInsn> body2;
            if (!TryDecode(mCountAt, out body2, out why)) return "G2237原 CountAt IL 解码失败：" + why;
            if (body2.Count != 9)
                return "G2237锚点⑦失败：CountAt 指令数=" + body2.Count + "，要求 9";
            if (CountILBytes(mCountAt) != 25)
                return "G2237锚点⑦失败：CountAt codeSize=" + CountILBytes(mCountAt) + "，要求 25";
            if (CountLdelem(body2) != 1)
                return "G2237锚点⑦失败：CountAt 体内数组取数（ldelem.*）数≠1 —— 解码器读不出数组取数，作废";
            if (CountMethodName(body2, "CellToIndex") != 1)
                return "G2237锚点⑦失败：CountAt 体内 CellToIndex 调用数≠1（形态已变）";

            // 锚点⑧：解码器负对照 —— 编造名必须精确 0。
            if (CountMethodName(body, "FabricatedMethodG2237") != 0)
                return "G2237锚点⑧（负对照）异常：FabricatedMethodG2237 命中≠0，匹配方式不可信";
            if (CountFieldAccess(body, "Verse.DeepResourceGrid", "FabricatedFieldG2237") != 0)
                return "G2237锚点⑧（负对照）异常：FabricatedFieldG2237 命中≠0，匹配方式不可信";

            return null;
        }

        // ── prefix ────────────────────────────────────────────────────────────
        // ⚠ 极性（coreclr + 工坊 Harmony 真程序集实测）：
        
        //   ⇒ 命中 ⇒ 写 __result + return false；守卫/未命中/越界/catch ⇒ 一律 return true。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(object __instance, int index, ref bool __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                FieldInfo fc = fCountGrid;
                if (fc == null)
                {
                    fc = fCountGrid = AccessTools.Field(typeof(DeepResourceGrid), "countGrid");
                    if (fc == null) { targetsFault = "DeepResourceGrid::countGrid 字段解析不到"; if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                if (fCountRef == null)
                {
                    try { fCountRef = AccessTools.FieldRefAccess<DeepResourceGrid, ushort[]>(fc); }
                    catch (Exception e) { Probe.ReportException(Slot, "G2237", e); fCountRef = null; }
                }

                ushort[] grid = fCountRef != null
                    ? fCountRef((DeepResourceGrid)__instance)
                    : (ushort[])fc.GetValue(__instance);
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                
                
                if ((uint)index >= (uint)grid.Length) { if (meter) ModuleProbe.Miss(Slot); return true; }

                __result = grid[index] > 0;
                direct++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 里绝不写 __result：那会把该格永久钉成「无深资源」，改写开局勘探前提。
                try { Gate.Block(State, "G2237.deepresourcegrid-direct/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(DeepResourceGrid), typeof(CellIndices));
        }

        public static void Clear() { direct = bypassed = faults = 0; targetsFault = null; }

        public static string Report()
        {
            return "G2237 已直取=" + direct + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2237 已直取(省一次下标往返)次数=" + direct +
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

        private static int CountLdelem(List<DecodedInsn> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o == OpCodes.Ldelem || o == OpCodes.Ldelem_I1 || o == OpCodes.Ldelem_I2
                    || o == OpCodes.Ldelem_I4 || o == OpCodes.Ldelem_I8 || o == OpCodes.Ldelem_R4
                    || o == OpCodes.Ldelem_R8 || o == OpCodes.Ldelem_Ref || o == OpCodes.Ldelem_U1
                    || o == OpCodes.Ldelem_U2 || o == OpCodes.Ldelem_U4) n++;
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

        // ── IL 走步器（沿用 G2168 / G2179 / G2180 / G2184 / G2236 约定 ─────────
        
        //    Value 用 (ushort) 掩码消掉 Int16 符号扩展；未知 OperandType 直接抛）────────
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2237", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2237", e); }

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
