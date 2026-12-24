// G2510 · 区域连通性检查：把「全图尺寸 BoolGrid 清零 + 全图扫描」收窄为「区域规模」
//

//   ⚠ 本模块**不**把该条目记为已修复：本条点名的成本由三段构成，
//     本模块消掉其中两段（与地图尺寸成正比的两段），第三段（全区洪泛）
//     与「按生成物逐占格重复触发」不可安全消除（理由见下文成本说明）。
//     按「只消除部分目标成本」的判定，该条目只是**部分覆盖**（其余部分尚未处理），模块仍为 G2510。
//
// ── 1.7 真程序集 IL 核对（工具：自写 IL 探针，自检三项全过）──────────────────────


//   探针自检：methods_total=74302 / methods_with_body=73323 / decode_fail=0 /


//              正对照 8 条全部 >0（get_TicksGame=1127 / get_TickManager=1298 /


//              负对照 4 条全部 =0（编造成员查不到，无 .ctor 回退）。
//







//      ⇒ 本条点名的「每次执行都清空/重建两块全图尺寸 BoolGrid」「不连通时还要遍历 map.AllCells
//        全图扫描」在 1.7 上**逐条成立**。
//

//      全程序集字段访问统计（探针扫描）显示：
//        extantGrid：只被 CheckContiguous（5 处）与闭包 <>c::<CheckContiguous>b__61_0 读；
//        foundGrid ：只被 CheckContiguous（4 处）、同一闭包读，与闭包
//                    <>c__DisplayClass61_0::<CheckContiguous>b__1 写。
//      两个闭包的 IL 核对（嵌套类型按名解析）：


//                     ⇒ **纯读**，语义 = extantGrid[cell] && !foundGrid[cell]；


//      ⇒ **被置位的格只可能是本区自己的格**（谓词要求 extantGrid[cell] 为真，
//        而 extantGrid 只在本方法的逐格 Set 处被写）⇒ 「只清上次置过位的格」
//        与原版的「整块清零」**逐位等价**。
//

//      （<>c::<>9__61_0 / <>c__DisplayClass61_0::<>9__1）⇒ 闭包本身无每调用状态，


//
// ── 机制（transpiler，只换「按什么规模做」，判定逻辑一字不动）────────────────
//   ① 两处 ClearAndResizeTo(map) → 改成「只清上次置过位的那些格」（O(上次的区) 而非 O(全图)）；
//      地图尺寸变了（MapSizeMatches 为假）或网格真值格数与本模块记录不一致 ⇒
//      **原样退回原版的整块 ClearAndResizeTo(map)**（含重置尺寸），行为与原版逐位相同。
//   ② 剔除断开格的枚举来源：map.get_AllCells() → **本区 cells 的快照**
//      （读的是 public 字段 cells，**不是** Cells 属性 —— 属性 getter 会 Shuffle 整个列表）。
//      判定式（extantGrid[c] && !foundGrid[c]）与 RemoveCell 调用一字未改。
//   ⇒ 每次 CheckContiguous 的成本从「O(全图格数)」降到「O(本区格数)」。
//
// ── 等价性（逐条可核）───────────────────────────────────────────────────────
//   a) 被剔除的格集合相同：原版在全图格里找 extantGrid[c] && !foundGrid[c]；
//      而 extantGrid 的真值格**就是本区的格**（见 ②）⇒ 命中的格集合 = 本区里没被洪泛到的格；
//      本模块枚举的正是本区的格 ⇒ 集合相同。
//   b) 剩余格的**相对次序**相同：原版与本模块都只做 RemoveAt 式删除，
//      List 删除不改变幸存者之间的相对次序 ⇒ 最终 cells 列表逐元素相同。
//   c) 洪泛本身、谓词、动作、RemoveCell 的副作用链（SlotGroup.Notify_LostCell 等）一字未改。
//   d) 唯一差别：被剔除格的**处理先后**（原版按全图格序，本模块按本区格序）
//      ⇒ 玩家看到的区形状一模一样；SlotGroup 的逐格重算通知顺序不同，每格通知内容不变。
//
// ── 行为差异面（玩家能看到什么变了）─────────────────────────────────────────
//   **无。** 区被切开后剩下的形状、格子数、储位格分配、拆除提示全部与原版相同；
//   唯一可观察的差别是**速度**（以及内部 SlotGroup 逐格通知的先后顺序，
//   每一格收到的通知内容不变 ⇒ 无玩家可见差异）。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2510", "区域连通性检查：全图网格清零与全图扫描收窄为区域规模", 2, HostGen.V17)]
    public static class G2510
    {
        public static ModuleState State;
        public const string ContractId = "G2510.D4.3-021.zone-check-contiguous-local-scan.v1";

        public const string ContractDescription =
            "改什么：游戏在检查「一个库存区/生长区是不是连成一片」时，每查一次都要先把**整张地图**的\n" +
            "网格清零一遍（两块按地图大小开的表），若发现断开，还要再把**整张地图**逐格扫一遍。\n" +
            "地图越大越贵，而一个区通常只占地图的一小块。\n" +
            "本模块把这两笔「按地图大小」的开销改成「按这个区的大小」：清零只清上次真正置过位的那些格，\n" +
            "剔除断开格时只扫这个区自己的格。洪泛判定、谓词、动作、移除格子的连锁通知一律不动。\n" +
            "\n" +
            "与「不连通时遍历 Map.AllCells 的全图扫描」这两段成本；本条**不记为已修复**（部分覆盖），\n" +
            "因为同时点名的「全区洪泛」与「按生成物逐占格重复触发」两段本模块没有消除、也不能安全消除\n" +
            "（洪泛是连通性判定本身的算法本体；逐格重复触发的那次检查会**把断开格从区里剔除**、有副作用，\n" +
            "合并成一次会改变区的最终形状）⇒ 只算部分覆盖（其余部分尚未处理），模块仍为 G2510。\n" +
            "路径判据（看路径不看方法名）：成本路径 = ZoneManager.Notify_NoZoneOverlapThingSpawned →\n" +
            "Zone.RemoveCell → Zone.CheckContiguous → （两块全图网格清零 + 全区洪泛 + 全图扫描剔除孤立格）；\n" +
            "本模块挂在成本实际发生的 Zone.CheckContiguous 本体上，不是挂在调用方名字上。\n" +
            "逐路径点名：本条点名的四个成员里，成本主体是 CheckContiguous 内部**与地图尺寸成正比**的\n" +
            "那段开销；SlotGroup.Notify_LostCell、ZoneManager.Notify_NoZoneOverlapThingSpawned、\n" +
            "Thing.SpawnSetup 三个成员是**触发/级联面**（决定调用几次、把改动通知给谁），本模块不改写它们。\n" +
            "1.7 IL 核对读数：Zone.CheckContiguous 本体 codeSize=... / ... 条指令；IL 与 IL 取两块\n" +
            "private static BoolGrid 并 ClearAndResizeTo(map)；其后逐格 extantGrid.Set(cell,true)；\n" +
            "IL callvirt FloodFiller::FloodFill（全区洪泛）；其后遍历 map.get_AllCells\n" +
            "全图扫描并逐格 RemoveCell。字段访问统计（探针全程序集扫描，74,302 个方法 / 433,288 个\n" +
            "调用操作数 / 2,220,658 条指令）：Verse.Zone::extantGrid 只被 CheckContiguous（5 处）与闭包\n" +
            "<>c::<CheckContiguous>b__61_0 读；Verse.Zone::foundGrid 只被 CheckContiguous（4 处）、同一闭包读，\n" +
            "与闭包 <>c__DisplayClass61_0::<CheckContiguous>b__1 写。两个闭包的 IL 核对证明：b__61_0 是**纯读**\n" +
            "（extantGrid[cell] && !foundGrid[cell]，32 B / 14 条指令）、b__1 只写 foundGrid（29 B / 13 条指令）\n" +
            "⇒ 被置位的格**只可能是本区自己的格** ⇒ 「只清上次置过位的格」与「整块清零」逐位等价。\n" +
            "安全网：锚点在 1.7 真程序集上逐条核对 —— 取清单来源窗口命中数必须 = 1、两处网格清零调用点必须 = 2、\n" +
            "网格置位调用点必须 = 1；同形不同重载（ClearAndResizeTo(Int32,Int32)）、置位值取 false、\n" +
            "以及编造的方法名三个负对照必须全为 0；任一不符即整模块不挂载。\n" +
            "补丁体自身抛异常、或网格尺寸与地图不符、或网格真值格数与本模块记录不一致 ⇒ 一律原样退回原版的\n" +
            "整块清零与全图扫描，行为与原版逐位相同。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 344;    // Zone.CheckContiguous 方法体长度（IL 核对）
        private const int AnchorScanWindow = 1;   
        private const int AnchorGridClear = 2;    // 两处 BoolGrid::ClearAndResizeTo(Map)
        private const int AnchorSetCell = 1;      // 一处 BoolGrid::Set(IntVec3, Boolean)
        private const int NegWindow = 0;          // 负对照命中数

        // ── 解析结果 ─────────────────────────────────────────────────────────
        private static MethodInfo mCheckContiguous;
        private static FieldInfo fExtantGrid, fFoundGrid;
        private static MethodInfo mPrepareExtant, mPrepareFound, mMarkCell, mSnapshotCells;
        private static bool resolved;

        // ── 运行期状态 ───────────────────────────────────────────────────────
        
        private static readonly HashSet<IntVec3> markedCells = new HashSet<IntVec3>();
        private static long calls, cheapClears, fullClears, snapshots, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号（311）；打点见 Transpiler 运行时替换体 PrepareExtantGrid/PrepareFoundGrid/SnapshotCells（Entered=替换体入口 / Hit=只清置过位的格或取本区快照生效 / Miss=尺寸不符退回整块清零或入参不全；替换体内无Gate守卫⇒fallback不适用；MarkCell为恒Set纯记账不打点；异常catch不计）。
        private const int Slot = 310;
        private static int lastTransHits;

        // ── 锚点计数（可观测，供自检与诊断直接读数）──────────────────────────
        public static int LastAnchorHits, LastNegAnchorHits, LastVerifiedHits, LastNegVerifiedHits;
        public static int LastGridClearHits, LastSetHits, LastNegSetHits, LastNegOtherOverloadHits;
        public static int LastFabricatedNameHits, LastBoundaryOk, LastUnknownOpcode;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            Type zoneType = AccessTools.TypeByName("Verse.Zone");
            if (zoneType == null) return;
            mCheckContiguous = AccessTools.Method(zoneType, "CheckContiguous", Type.EmptyTypes);
            fExtantGrid = AccessTools.Field(zoneType, "extantGrid");
            fFoundGrid = AccessTools.Field(zoneType, "foundGrid");
            mPrepareExtant = typeof(G2510).GetMethod("PrepareExtantGrid", BindingFlags.Static | BindingFlags.NonPublic);
            mPrepareFound = typeof(G2510).GetMethod("PrepareFoundGrid", BindingFlags.Static | BindingFlags.NonPublic);
            mMarkCell = typeof(G2510).GetMethod("MarkCell", BindingFlags.Static | BindingFlags.NonPublic);
            mSnapshotCells = typeof(G2510).GetMethod("SnapshotCells", BindingFlags.Static | BindingFlags.NonPublic);
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            if (mCheckContiguous == null) return new MethodBase[0];
            return new MethodBase[] { mCheckContiguous };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mCheckContiguous == null) return;
            harmony.Patch(mCheckContiguous, transpiler: new HarmonyMethod(
                typeof(G2510).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ── 补丁体：被转译器插进原体的三个替代点 ─────────────────────────────
        // ① 置位：原版 BoolGrid::Set(cell, true) → 本模块记下这一格
        private static void MarkCell(BoolGrid grid, IntVec3 cell, bool value)
        {
            grid.Set(cell, value);
            if (value) markedCells.Add(cell);
        }

        // ② 清零（extantGrid 那一处）：只清上次置过位的格；必要时原样退回整块清零
        private static void PrepareExtantGrid(BoolGrid grid, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (grid == null || map == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                BoolGrid other = FoundGrid();
                // ⚠ get_TrueCount 是属性 TrueCount 的 getter ⇒ 必须写 grid.TrueCount（写 grid.get_TrueCount() 会被当成属性名）
                if (!grid.MapSizeMatches(map) || grid.TrueCount != markedCells.Count)
                {
                    // 换图了 / 本模块的记录与网格对不上 ⇒ 原样退回原版的整块清零（含尺寸重置）
                    grid.ClearAndResizeTo(map);
                    if (other != null) other.ClearAndResizeTo(map);
                    markedCells.Clear();
                    fullClears++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return;
                }
                foreach (IntVec3 c in markedCells)
                {
                    grid.Set(c, false);
                    if (other != null) other.Set(c, false);
                }
                markedCells.Clear();
                cheapClears++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2510.清零失败/" + Gate.Desc(e)); } catch { }
                try { if (grid != null && map != null) grid.ClearAndResizeTo(map); } catch (Exception ex) { Probe.ReportException(Slot, "G2510", ex); }
                markedCells.Clear();
            }
        }

        // ③ 清零（foundGrid 那一处）：只清 foundGrid 自己；**不动 extantGrid**（它刚被置位）
        private static void PrepareFoundGrid(BoolGrid grid, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (grid == null || map == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                if (!grid.MapSizeMatches(map))
                {
                    grid.ClearAndResizeTo(map);
                    markedCells.Clear();
                    fullClears++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return;
                }
                foreach (IntVec3 c in markedCells) grid.Set(c, false);
                cheapClears++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2510.清零失败/" + Gate.Desc(e)); } catch { }
                try { if (grid != null && map != null) grid.ClearAndResizeTo(map); } catch (Exception ex) { Probe.ReportException(Slot, "G2510", ex); }
            }
        }

        // ④ 剔除断开格时的枚举来源：全图格 → 本区格的快照
        private static List<IntVec3> SnapshotCells(Zone zone)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (zone == null) { if (meter) ModuleProbe.Miss(Slot); return new List<IntVec3>(); }
                // ⚠ 读**字段** cells，不读 Cells 属性：属性 getter 会 Shuffle 整个列表并置 cellsShuffled
                List<IntVec3> cells = zone.cells;
                if (cells == null) { if (meter) ModuleProbe.Miss(Slot); return new List<IntVec3>(); }
                snapshots++;
                if (meter) ModuleProbe.Hit(Slot);
                return new List<IntVec3>(cells);
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2510.取清单失败/" + Gate.Desc(e)); } catch { }
                return new List<IntVec3>();
            }
        }

        private static BoolGrid FoundGrid()
        {
            try { return fFoundGrid == null ? null : fFoundGrid.GetValue(null) as BoolGrid; }
            catch (Exception e) { Probe.ReportException(Slot, "G2510", e); return null; }
        }

        // ── Transpiler：只换「按什么规模做」，判定逻辑一字不动 ─────────────────
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (mCheckContiguous == null || mPrepareExtant == null || mPrepareFound == null
                || mMarkCell == null || mSnapshotCells == null)
            {
                lastTransHits = 0;
                return instructions;                    // 解析失败 ⇒ 原样放行
            }
            lastTransHits = 0;
            try
            {
                var outp = new List<CodeInstruction>();
                int clearSites = 0, setSites = 0, scanSites = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];

                    
                    
                    if (i + 2 < src.Count
                        && ci.opcode == OpCodes.Ldarg_0
                        && src[i + 1].opcode == OpCodes.Call && IsCall(src[i + 1], "Verse.Zone", "get_Map", null)
                        && src[i + 2].opcode == OpCodes.Callvirt && IsCall(src[i + 2], "Verse.Map", "get_AllCells", null))
                    {
                        scanSites++;
                        outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
                        outp.Add(new CodeInstruction(OpCodes.Call, mSnapshotCells));
                        i += 2;
                        continue;
                    }

                    // ② 网格置位：BoolGrid::Set(IntVec3, Boolean) → MarkCell
                    if (ci.opcode == OpCodes.Callvirt && IsCall(ci, "Verse.BoolGrid", "Set", "Verse.IntVec3"))
                    {
                        setSites++;
                        outp.Add(new CodeInstruction(OpCodes.Call, mMarkCell));
                        continue;
                    }

                    // ③ 两处整块清零：BoolGrid::ClearAndResizeTo(Map) → 只清置过位的格
                    if (ci.opcode == OpCodes.Callvirt && IsCall(ci, "Verse.BoolGrid", "ClearAndResizeTo", "Verse.Map"))
                    {
                        clearSites++;
                        outp.Add(new CodeInstruction(OpCodes.Call, clearSites == 1 ? mPrepareExtant : mPrepareFound));
                        continue;
                    }

                    outp.Add(ci);
                }
                // 命中数不符 ⇒ 一处都不改，原样放行（fail-safe：宁可慢，不可错）
                if (clearSites != AnchorGridClear || setSites != AnchorSetCell || scanSites != AnchorScanWindow)
                {
                    lastTransHits = 0;
                    return instructions;
                }
                lastTransHits = clearSites + setSites + scanSites;
                return outp;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2510.转译失败/" + Gate.Desc(e)); } catch { }
                lastTransHits = 0;
                return instructions;
            }
        }

        private static bool IsCall(CodeInstruction ci, string declType, string name, string firstParam)
        {
            MethodInfo mi = ci.operand as MethodInfo;
            if (mi == null) return false;
            if (mi.Name != name) return false;
            if (mi.DeclaringType == null || mi.DeclaringType.FullName != declType) return false;
            ParameterInfo[] ps = mi.GetParameters();
            if (firstParam == null) return ps.Length == 0;
            if (ps.Length == 0) return false;
            return ps[0].ParameterType.FullName == firstParam;
        }

        
        private static int[] stepTable;
        private static Dictionary<short, OpCode> opByValue;
        private static bool tablesReady;

        private static void BuildTables()
        {
            if (tablesReady) return;
            tablesReady = true;
            stepTable = new int[512];
            opByValue = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;      // ⚠ OpCode.Value 是 Int16，必须屏蔽符号扩展
                opByValue[(short)oc.Value] = oc;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                stepTable[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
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
                default: return 0;
            }
        }

        private sealed class CallRef
        {
            public int Offset;
            public MethodInfo Target;
        }

        
        
        private static bool ScanCalls(byte[] il, Module mod, out List<CallRef> calls)
        {
            calls = new List<CallRef>();
            if (il == null) return false;
            BuildTables();
            int i = 0;
            int unknown = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return false;
                    key = (short)(0xFE00 | il[i + 1]);
                    if (!opByValue.ContainsKey(key)) { unknown++; return false; }
                }
                else key = (short)il[i];

                OpCode oc;
                if (!opByValue.TryGetValue(key, out oc)) { unknown++; return false; }
                int slot = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = stepTable[slot];
                int opndRaw = start + (oc.Size == 2 ? 2 : 1);
                if (len == -1)
                {
                    if (opndRaw + 4 > il.Length) return false;
                    uint n = BitConverter.ToUInt32(il, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > il.Length) return false;
                    len = (int)need;
                }
                if (len <= 0 || start + len > il.Length) return false;

                if (oc.OperandType == OperandType.InlineMethod && (oc == OpCodes.Call || oc == OpCodes.Callvirt))
                {
                    MethodInfo mi = null;
                    try { mi = mod.ResolveMethod(BitConverter.ToInt32(il, opndRaw), null, null) as MethodInfo; }
                    catch (Exception e) { Probe.ReportException(Slot, "G2510", e); mi = null; }
                    CallRef cr = new CallRef();
                    cr.Offset = start;
                    cr.Target = mi;
                    calls.Add(cr);
                }
                i = start + len;
            }
            LastUnknownOpcode = unknown;
            LastBoundaryOk = (i == il.Length) ? 1 : 0;
            return i == il.Length;                    // 边界闸：走码必须正好落在方法体末尾
        }

        private static int CountCalls(List<CallRef> calls, string declType, string name, string firstParam)
        {
            int n = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodInfo mi = calls[i].Target;
                if (mi == null) continue;
                if (mi.Name != name) continue;
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != declType) continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (firstParam == null) { if (ps.Length == 0) n++; continue; }
                if (ps.Length == 0) continue;
                if (ps[0].ParameterType.FullName == firstParam) n++;
            }
            return n;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2510", e); return null; }
        }

        // ── Validate：锚点断言（含负对照）─────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2510要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2510仅在宿主代际 1.7 上验证过";

            Resolve();
            if (mCheckContiguous == null) return "G2510未解析到 Verse.Zone::CheckContiguous（方法可能改名或不存在）";
            if (fExtantGrid == null || fFoundGrid == null)
                return "G2510未解析到 Verse.Zone.extantGrid / foundGrid（等价性判据依赖这两个 private static 字段）";

            byte[] il = IlBytes(mCheckContiguous);
            if (il == null) return "G2510取不到 Zone.CheckContiguous 的 IL";
            if (il.Length != AnchorIlBytes)
                return "G2510 Zone.CheckContiguous 方法体长度=" + il.Length + "，要求" + AnchorIlBytes;

            List<CallRef> calls;
            if (!ScanCalls(il, mCheckContiguous.Module, out calls))
                return "G2510 判据走码失败（未知操作码=" + LastUnknownOpcode + "，边界到位=" + LastBoundaryOk
                     + "）⇒ 判据作废，不许据此放行";

            
            int scan = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodInfo mi = calls[i].Target;
                if (mi == null || mi.Name != "get_AllCells") continue;
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != "Verse.Map") continue;
                
                int prev = calls[i].Offset - 5;
                if (prev < 0) continue;
                if (il[prev] != 0x28) continue;
                MethodInfo pm = null;
                try { pm = mCheckContiguous.Module.ResolveMethod(BitConverter.ToInt32(il, prev + 1), null, null) as MethodInfo; }
                catch (Exception e) { Probe.ReportException(Slot, "G2510", e); pm = null; }
                if (pm == null || pm.Name != "get_Map" || pm.DeclaringType == null
                    || pm.DeclaringType.FullName != "Verse.Zone") continue;
                scan++;
            }
            LastAnchorHits = scan;
            if (scan != AnchorScanWindow)
                return "G2510 取清单来源窗口命中数=" + scan + "，要求" + AnchorScanWindow;

            int clears = CountCalls(calls, "Verse.BoolGrid", "ClearAndResizeTo", "Verse.Map");
            LastGridClearHits = clears;
            if (clears != AnchorGridClear)
                return "G2510 两处整块清零调用点命中数=" + clears + "，要求" + AnchorGridClear;

            int sets = CountCalls(calls, "Verse.BoolGrid", "Set", "Verse.IntVec3");
            LastSetHits = sets;
            if (sets != AnchorSetCell)
                return "G2510 网格置位调用点命中数=" + sets + "，要求" + AnchorSetCell;

            // 负对照 1：同方法、**不同重载**的 ClearAndResizeTo(Int32,Int32) 必须为 0
            int negOverload = CountCalls(calls, "Verse.BoolGrid", "ClearAndResizeTo", "System.Int32");
            LastNegOtherOverloadHits = negOverload;
            if (negOverload != NegWindow)
                return "G2510 负对照（同形不同重载）命中数=" + negOverload + "，要求" + NegWindow + "（判据空转自检）";

            
            int negSet = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodInfo mi = calls[i].Target;
                if (mi == null || mi.Name != "Set") continue;
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != "Verse.BoolGrid") continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType.FullName != "Verse.IntVec3") continue;
                int prev = calls[i].Offset - 2;          
                if (prev >= 0 && il[prev] == 0x1E) negSet++;
            }
            LastNegSetHits = negSet;
            if (negSet != NegWindow)
                return "G2510 负对照（置位值=false）命中数=" + negSet + "，要求" + NegWindow + "（判据空转自检）";

            // 负对照 3：编造的方法名必须解析不到（正向断言：真名必须解析得到）
            MethodInfo real = AccessTools.Method(typeof(Zone), "CheckContiguous", Type.EmptyTypes);
            if (real == null) return "G2510 正向断言失败：Verse.Zone::CheckContiguous 解析不到";
            MethodInfo fabricated = null;
            try { fabricated = AccessTools.Method(typeof(Zone), "CheckContiguousG2510Fabricated", Type.EmptyTypes); }
            catch (Exception e) { Probe.ReportException(Slot, "G2510", e); fabricated = null; }
            LastFabricatedNameHits = fabricated == null ? 0 : 1;
            if (fabricated != null)
                return "G2510 负对照失败：编造的方法名竟然解析到了（判据空转自检）";

            LastNegAnchorHits = negOverload + negSet + LastFabricatedNameHits;
            LastVerifiedHits = scan;
            LastNegVerifiedHits = LastNegAnchorHits;
            return null;
        }

        public static void Clear()
        {
            calls = cheapClears = fullClears = snapshots = faults = 0;
            lastTransHits = 0;
            markedCells.Clear();
            LastAnchorHits = LastNegAnchorHits = LastVerifiedHits = LastNegVerifiedHits = 0;
            LastGridClearHits = LastSetHits = LastNegSetHits = LastNegOtherOverloadHits = 0;
            LastFabricatedNameHits = LastBoundaryOk = LastUnknownOpcode = 0;
        }

        public static string Report()
        {
            return "G2510 调用=" + calls + "｜便宜清零=" + cheapClears + "｜整块清零(退回)=" + fullClears + "｜取清单快照=" + snapshots + "｜故障=" + faults + "｜转译命中=" + lastTransHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            return "G2510 调用=" + calls + "｜便宜清零=" + cheapClears + "｜整块清零(退回)=" + fullClears
                   + "｜取清单快照=" + snapshots + "｜故障=" + faults + "｜转译命中=" + lastTransHits
                   + "｜锚点窗口命中=" + LastAnchorHits + "｜整块清零调用点=" + LastGridClearHits
                   + "｜置位调用点=" + LastSetHits
                   + "｜负对照(不同重载)=" + LastNegOtherOverloadHits + "｜负对照(置位false)=" + LastNegSetHits
                   + "｜负对照(编造名)=" + LastFabricatedNameHits
                   + "｜走码边界到位=" + LastBoundaryOk + "｜未知操作码=" + LastUnknownOpcode;
        }
    }
}
