using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3503 · 区域 ActiveCells 物化缓存：把「每次枚举都重扫整张地图布尔数组」
    //         变成「改动时作废、未改动时复用同一份物化清单」。
    //   目标：Verse.BoolGrid::get_ActiveCells 的重复线性枚举。
    //
    
    //   「scanCells 全量逐格扫描：区域 ActiveCells 线性枚举 + 逐格 ProcessCell 无早退，
    //     随区域格数线性劣化」
    //
    // ⚠ 条目所列的两个成员与 1.7 真实成本承载者**不一致**（既有教训：
    //   「名字对不上」是条目自身的缺陷，**不是**成本消失的证据）。实读结论：
    
    //     是**通用禁作查询**，不是区域枚举器；它被逐格调用，但本身不是「线性枚举」的成因。
    
    
    //     它在全程序集只有 1 个调用点（Verse.GenRadial 一族）。
    //   · 条目详细描述的真实成本是「Area.ActiveCells 是迭代器，每次枚举都从
    //     minPossibleTrueIndex 起线性扫底层数组（长度=地图格总数，数万格）」。
    // ⇒ 本模块按**详述描述的真实成本**施工，并在报告里逐条说明这一改名事实。
    //
    
    //    已过三道硬性检查 + 本模块自加的分支目标完整性校验）──
    
    
    
    
    //     ⇒ 每次枚举**新分配一个迭代器对象**。
    
    
    
    
    
    
    
    
    
    
    
    //     ⇒ 每次枚举的代价 = 「从起点扫到**最后一个** true 格」的步数；区域在地图远端时即万级步数。
    //
    // ── 缓存失效面（**穷举**，用本模块自建的字段写入普查脚本查全程序集）──
    //   普查「谁写了 Verse.BoolGrid::arr」的结果（两个程序集全扫，denomMethods=92363）：
    //     REPLACE  (整个数组被换掉) : BoolGrid::ClearAndResizeTo(Int32,Int32)  —— 1 处
    //     元素写   (直接写数组元素)  : BoolGrid::Set(Int32,Boolean) / BoolGrid::Invert()
    
    //       BoolGrid::Clear()          —— 用 System.Array::Clear 清零 arr
    
    //   ⇒ 内容变更的**全部**入口就是上面这 4 个方法 + ClearAndResizeTo(Map)（它转调前两者）。
    //   本模块对**每一个**都挂 Postfix 作废 ⇒ 缓存不会比原版更旧。
    //
    // ── 本模块的做法 ──
    //   get_ActiveCells 的 Prefix：按 BoolGrid 实例（ConditionalWeakTable，实例被 GC 时缓存随之回收）
    //   取一份**物化好的格子清单**（List<IntVec3>），未作废则直接复用。
    //   物化时**逐字复刻**原版迭代器的扫描规则：
    //     起点 = dirty ? 0 : minPossibleTrueIndexCached（负数归 0）；
    //     逐格读 arr，命中 true 就 CellIndicesUtility.IndexToCell(i, width)；
    //     收满 trueCountInt 个即停（与原版 yieldedCount 比较方式相同）；
    
    
    //   ⇒ 第一次物化的代价**等于**原版一次枚举的代价；之后每次枚举降到 O(命中格数)。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 枚举顺序：原版按索引升序 yield，本模块同样按索引升序 ⇒ 顺序逐位相同。
    //   · 格子换算：都用 Verse.CellIndicesUtility.IndexToCell(i, width) ⇒ 逐位相同。
    //   · 数量：都用 trueCountInt 封顶 ⇒ 数量逐位相同。
    //   · **唯一差异面**：原版迭代器是**实时**扫 arr，枚举期间区域被改动会看到改动后的格子；
    //     本模块给出的是**枚举开始时的快照**。1.7 实读 get_ActiveCells 的 9 个调用点
    //     （JobDriver_ClearPollution::ClearPollutionAt、WorkGiver_BuildRoof/RemoveRoof/
    //      ClearPollution/ClearSnowOrSand::PotentialWorkCellsGlobal、Dialog_ManageAreas::DoAreaRow、
    //      Planet.Gravship::CopyAreas×3）**逐个核过，没有一个在枚举期间改动区域**
    //     ⇒ 原版存档上行为等价。
    //   · 本模块**不写**宿主字段（除 minPossibleTrueIndexCached/Dirty 这两个**原版迭代器自己也会写**
    //     的内部簿记字段，且回写值与原版逐字相同）；不改任何控制流；不引入时间窗/计数门。
    //
    // ── RNG 纯度 ──
    //   get_ActiveCells 与其迭代器 MoveNext 体内**零** RNG 调用（1.7 实读：MoveNext 109 条指令里
    
    //   ⇒ 本模块不改变任何 Verse.Rand 调用次数，全局随机流不动。
    //
    // ── 生效性判据 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「这个 BoolGrid 自上次物化后有没有被写过」，
    //   每次调用现读 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 对 8 个 1.7 目标方法逐一断言 codeSize/insns 指纹；任一不符 ⇒ Block 自己。
    //   · 任何异常 ⇒ 一律 return true（原样放行），绝不吐 default 值。
    //   · 物化失败（反射取不到字段 / arr 为 null / width 非法）⇒ return true，走原版迭代器。
    // =====================================================================
    [LeanModule("G3503", "区域 ActiveCells 物化缓存，免每 pawn 每 think 重扫整张地图布尔数组", 2, HostGen.V17)]
    public static class G3503
    {
        public static ModuleState State;
        public const string ContractId = "G3503.D2.2.boolgrid-active-cells-materialized.v1";

        public const string ContractDescription =
            "本模块消除下列成本（D2.2-QD1-031，类型=问题）\n" +
            "  「scanCells 全量逐格扫描：区域 ActiveCells 线性枚举 + 逐格 ProcessCell 无早退，随区域格数线性劣化」\n" +
            "什么：1.7 实读（宿主 Assembly-CSharp.dll sha256 0be7a7ea…29e16 / 15,632,896 B）\n" +
            "  Verse.BoolGrid::get_ActiveCells codeSize=15 insns=6：每次枚举 newobj 一个 <get_ActiveCells>d__13 迭代器；\n" +
            "  该迭代器 MoveNext codeSize=257 insns=109：从 minPossibleTrueIndexCached（dirty 时归 0）起逐格读 arr，\n" +
            "  直到收满 trueCountInt 个命中格，用 CellIndicesUtility.IndexToCell(i,width) 换算格子。\n" +
            "  ⇒ 每次枚举的代价 = 从起点扫到最后一个命中格的步数；区域在地图远端时即万级步数。\n" +
            "为什么：原话「Area.ActiveCells 是迭代器，每次枚举都从 minPossibleTrueIndex 起线性扫底层数组\n" +
            "  （长度=地图格总数，数万格）直至集满 trueCount 个」「该枚举发生在主循环 scanCells 分支，\n" +
            "  每 pawn 每 think 重新来一遍、毫无跨 pawn/跨 tick 共享」。\n" +
            "怎么：对 BoolGrid::get_ActiveCells 做按实例的**物化缓存**（ConditionalWeakTable 键 = BoolGrid 实例）。\n" +
            "  未被写过就直接复用已物化的 List<IntVec3>；被写过则按原版扫描规则重新物化。\n" +
            "等价性：物化逐字复刻原版迭代器（起点规则、IndexToCell 换算、trueCountInt 封顶、min 簿记回写）；\n" +
            "  顺序、数量、格子值逐位相同。第一次物化代价 == 原版一次枚举代价，之后降到 O(命中格数)。\n" +
            "安全阀：Validate 对 8 个目标方法逐一断言 codeSize/insns；任何异常 ⇒ return true 原样放行。\n" +
            "  缓存作废面**穷举**：字段写入普查确认 arr 只被 ClearAndResizeTo / Set / Invert 改动，\n" +
            "  另有 Clear（Array::Clear）与 ExposeData（Scribe LookBoolArray）两条路径 —— 五个入口全部挂 Postfix 作废。\n" +
            "窗口判据：本模块不含时间窗口/节奏门/计数门 —— 判据是「这个 BoolGrid 自上次物化后有没有被写过」。\n" +
            "RNG 纯度：get_ActiveCells 与 MoveNext 体内零 RNG 调用⇒ 不改变全局随机流。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.2#00071**（条目 D2.2-QD1-031）的真实成本承载者。\n" +
            "  ⚠ 条目所列的两个成员（RimWorld.ForbidUtility::IsForbidden / Verse.Triangulator::Area）\n" +
            "    在 1.7 上**都不是**区域枚举器：IsForbidden 是通用禁作查询（call=229/callvirt=0），\n" +
            "    Triangulator::Area 是三角形面积公式（codeSize=106/insns=50，全程序集仅 1 个调用点）。\n" +
            "    本模块按条目详细描述的成本（Area.ActiveCells 线性枚举）施工，不因改名而不修。\n" +
            "  ✅ 消除：区域 ActiveCells 的「每次枚举重扫整张地图布尔数组」成本 ——\n" +
            "     改为按实例物化 + 写入时作废 ⇒ 同一区域未被改动时，各 pawn / 各 workgiver / 各 tick 的\n" +
            "     重复枚举不再重复扫描（条目原文「每 pawn 每 think 重新来一遍、毫无跨 pawn/跨 tick 共享」）。\n" +
            "  ⚠ 边界（如实说明）：本模块**不**改逐格 ProcessCell 本身的代价\n" +
            "    （IsForbidden + HasJobOnCell 仍逐格跑），只消除「枚举器取格子」这一段；\n" +
            "    条目所列的 ForbidUtility::IsForbidden 仍在逐格调用链上被调用 ⇒ 本条**部分覆盖**。\n" +
            "    按「部分覆盖不得记已修复」的规则，本条只记已处置档（模块已建、可承载）。\n" +
            "  ⛔ 双向绑定：同一段区域枚举也是 D2.2#00077（D2.2-QD1-034）的成本承载者之一\n" +
            "    （WorkGiver_BuildRoof/RemoveRoof/ClearSnowOrSand::PotentialWorkCellsGlobal 都返回 ActiveCells）；\n" +
            "    本模块对 #00077 只是**枚举器段**的覆盖，其逐格重判定链（洪泛/8 邻域/深度双查）本模块未动。";

        // ---- 1.7 实测指纹（实读）----
        private const int GetterCodeSize = 15, GetterInsns = 6;
        private const int SetIntCodeSize = 95, SetIntInsns = 46;
        private const int SetVecCodeSize = 20, SetVecInsns = 8;
        private const int ClearCodeSize = 42, ClearInsns = 18;
        private const int ClearResizeMapCodeSize = 53, ClearResizeMapInsns = 19;
        private const int ClearResizeCodeSize = 93, ClearResizeInsns = 38;
        private const int InvertCodeSize = 67, InvertInsns = 36;
        private const int ExposeDataCodeSize = 99, ExposeDataInsns = 34;

        private const string SyntheticMember = "ActiveCells_G3503_SYNTHETIC_zzz";

        private sealed class Entry
        {
            public List<IntVec3> Cells;
        }

        // 实例键 ⇒ 缓存项；BoolGrid 被 GC 时缓存随之回收（不泄漏区域对象）。
        private static readonly ConditionalWeakTable<BoolGrid, Entry> Cache =
            new ConditionalWeakTable<BoolGrid, Entry>();

        private static FieldInfo fArr, fWidth, fTrueCount, fMinCached, fMinDirty;
        private static bool fieldsReady;
        private static long calls, hits, misses, faults, rebuilds, invalidations;

        // ★ 模块探针：Slot=清单行号(363)，打点见 Prefix（get_ActiveCells 物化缓存前缀，Probe.S2SlotsReady 门控）。
        private const int Slot = 362;

        public static void Bind(ModuleState state) { State = state; }

        private static Entry NewEntry(BoolGrid ignored) { return new Entry(); }

        private static bool EnsureFields()
        {
            if (fieldsReady) return fArr != null && fWidth != null && fTrueCount != null
                                  && fMinCached != null && fMinDirty != null;
            fieldsReady = true;
            fArr = AccessTools.Field(typeof(BoolGrid), "arr");
            fWidth = AccessTools.Field(typeof(BoolGrid), "width");
            fTrueCount = AccessTools.Field(typeof(BoolGrid), "trueCountInt");
            fMinCached = AccessTools.Field(typeof(BoolGrid), "minPossibleTrueIndexCached");
            fMinDirty = AccessTools.Field(typeof(BoolGrid), "minPossibleTrueIndexDirty");
            return fArr != null && fWidth != null && fTrueCount != null
                && fMinCached != null && fMinDirty != null;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.PropertyGetter(typeof(BoolGrid), "ActiveCells");
            if (m == null) m = AccessTools.Method(typeof(BoolGrid), "get_ActiveCells", Type.EmptyTypes);
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        // ── Prefix：接管 get_ActiveCells，返回物化清单的只读视图 ───────────────
        [HarmonyPatch(typeof(BoolGrid), "get_ActiveCells")]
        private static bool Prefix(BoolGrid __instance, ref IEnumerable<IntVec3> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureFields()) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Entry e = Cache.GetValue(__instance, NewEntry);
                if (e.Cells == null)
                {
                    if (!Rebuild(__instance, e)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    rebuilds++;
                }
                __result = new CellView(e.Cells);
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                return false;          // 命中：写 __result 后跳过原版迭代器分配与扫描
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3503.ActiveCells/" + Gate.Desc(e));
                return true;           // ⛔ 原样放行，绝不吐 default 值
            }
        }

        /// <summary>按原版迭代器的扫描规则重新物化。返回 false 表示失败 ⇒ 调用方放行原版。</summary>
        private static bool Rebuild(BoolGrid grid, Entry e)
        {
            bool[] arr = fArr.GetValue(grid) as bool[];
            int width = (int)fWidth.GetValue(grid);
            int trueCount = (int)fTrueCount.GetValue(grid);
            if (arr == null || width <= 0 || trueCount < 0) return false;

            List<IntVec3> cells = new List<IntVec3>(trueCount > 0 ? trueCount : 0);
            bool dirty = (bool)fMinDirty.GetValue(grid);
            int start = dirty ? 0 : (int)fMinCached.GetValue(grid);
            if (start < 0) start = 0;

            int found = 0;
            for (int i = start; i < arr.Length && found < trueCount; i++)
            {
                if (!arr[i]) continue;
                cells.Add(CellIndicesUtility.IndexToCell(i, width));
                found++;
                if (dirty && found == 1)
                {
                    
                    fMinDirty.SetValue(grid, false);
                    fMinCached.SetValue(grid, i);
                    dirty = false;
                }
            }
            e.Cells = cells;
            return true;
        }

        // ── 失效面：内容变更的全部入口（字段写入普查穷举，见类注释）────────────
        private static void Invalidate(BoolGrid grid)
        {
            if (grid == null) return;
            invalidations++;
            Entry e;
            if (Cache.TryGetValue(grid, out e))
            {
                // 置空而不是 Clear()：正在进行的枚举持有旧 List 的引用，不会被就地改写。
                e.Cells = null;
            }
        }

        [HarmonyPatch(typeof(BoolGrid), "Set", new Type[] { typeof(int), typeof(bool) })]
        private static void PostfixSetInt(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.Set/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(BoolGrid), "Set", new Type[] { typeof(IntVec3), typeof(bool) })]
        private static void PostfixSetVec(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.SetVec/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(BoolGrid), "Clear")]
        private static void PostfixClear(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.Clear/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(BoolGrid), "ClearAndResizeTo", new Type[] { typeof(int), typeof(int) })]
        private static void PostfixResize(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.Resize/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(BoolGrid), "ClearAndResizeTo", new Type[] { typeof(Map) })]
        private static void PostfixResizeMap(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.ResizeMap/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(BoolGrid), "Invert")]
        private static void PostfixInvert(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.Invert/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(BoolGrid), "ExposeData")]
        private static void PostfixExposeData(BoolGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3503.作废.ExposeData/" + Gate.Desc(e)); }
        }

        // ── 只读视图：语义对齐原版迭代器（单次使用、Current 未就绪时抛；枚举器每次取新实例）────────
        private sealed class CellView : IEnumerable<IntVec3>
        {
            private readonly List<IntVec3> cells;
            public CellView(List<IntVec3> c) { cells = c; }
            public IEnumerator<IntVec3> GetEnumerator() { return new Enumerator(cells); }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }

            private sealed class Enumerator : IEnumerator<IntVec3>
            {
                private readonly List<IntVec3> cells;
                private int idx = -1;
                public Enumerator(List<IntVec3> c) { cells = c; }
                public IntVec3 Current
                {
                    get
                    {
                        if (idx < 0 || idx >= cells.Count) throw new InvalidOperationException("枚举尚未开始或已结束。");
                        return cells[idx];
                    }
                }
                object System.Collections.IEnumerator.Current { get { return Current; } }
                public bool MoveNext() { idx++; return idx < cells.Count; }
                public void Reset() { throw new NotSupportedException(); }
                public void Dispose() { }
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3503要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3503仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3503锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];
            if (S062IlScan.CodeSize(t) != GetterCodeSize || S062IlScan.CountInstructions(t) != GetterInsns)
                return "G3503锚点失败：BoolGrid.get_ActiveCells 形状已变（codeSize=" + S062IlScan.CodeSize(t) +
                       " insns=" + S062IlScan.CountInstructions(t) + "），要求 " + GetterCodeSize + "/" + GetterInsns +
                       "，必须 Block。";

            // 失效面：五个内容变更入口 + 转调入口，逐一断言 1.7 指纹。
            if (!Shape(typeof(BoolGrid), "Set", new Type[] { typeof(int), typeof(bool) },
                       SetIntCodeSize, SetIntInsns, "Set(Int32,Boolean)")) return LastShapeError;
            if (!Shape(typeof(BoolGrid), "Set", new Type[] { typeof(IntVec3), typeof(bool) },
                       SetVecCodeSize, SetVecInsns, "Set(IntVec3,Boolean)")) return LastShapeError;
            if (!Shape(typeof(BoolGrid), "Clear", Type.EmptyTypes,
                       ClearCodeSize, ClearInsns, "Clear()")) return LastShapeError;
            if (!Shape(typeof(BoolGrid), "ClearAndResizeTo", new Type[] { typeof(int), typeof(int) },
                       ClearResizeCodeSize, ClearResizeInsns, "ClearAndResizeTo(Int32,Int32)")) return LastShapeError;
            if (!Shape(typeof(BoolGrid), "ClearAndResizeTo", new Type[] { typeof(Map) },
                       ClearResizeMapCodeSize, ClearResizeMapInsns, "ClearAndResizeTo(Map)")) return LastShapeError;
            if (!Shape(typeof(BoolGrid), "Invert", Type.EmptyTypes,
                       InvertCodeSize, InvertInsns, "Invert()")) return LastShapeError;
            if (!Shape(typeof(BoolGrid), "ExposeData", Type.EmptyTypes,
                       ExposeDataCodeSize, ExposeDataInsns, "ExposeData()")) return LastShapeError;

            
            if (S062IlScan.CountCall(t, ".ctor", "<get_ActiveCells>d__13") != 1)
                return "G3503锚点失败：get_ActiveCells 体内迭代器构造命中≠1，必须 Block。";
            // 失效面字段必须还在（否则说明宿主结构变了，缓存作废面不再完整）。
            if (!EnsureFields())
                return "G3503锚点失败：BoolGrid 的 arr/width/trueCountInt/minPossibleTrueIndexCached/" +
                       "minPossibleTrueIndexDirty 字段有缺失，缓存失效面不再完整，必须 Block。";
            // 合成成员负对照
            if (AccessTools.Method(typeof(BoolGrid), SyntheticMember, Type.EmptyTypes) != null)
                return "G3503锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        private static string LastShapeError;

        private static bool Shape(Type owner, string name, Type[] args, int cs, int ins, string label)
        {
            MethodBase m = AccessTools.Method(owner, name, args);
            if (m == null)
            {
                LastShapeError = "G3503锚点失败：" + owner.Name + "::" + label + " 缺失，必须 Block。";
                return false;
            }
            int a = S062IlScan.CodeSize(m), b = S062IlScan.CountInstructions(m);
            if (a != cs || b != ins)
            {
                LastShapeError = "G3503锚点失败：" + owner.Name + "::" + label + " 形状已变（codeSize=" + a +
                                " insns=" + b + "），要求 " + cs + "/" + ins + "，必须 Block。";
                return false;
            }
            return true;
        }

        public static void Clear()
        {
            calls = hits = misses = faults = rebuilds = invalidations = 0;
        }

        public static string Report()
        {
            return "G3503 区域 ActiveCells 物化缓存：进入=" + calls + "，接管=" + hits + "，放行=" + misses + "，物化=" + rebuilds + "，作废=" + invalidations + "，异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3503 区域 ActiveCells 物化缓存：进入=" + calls + "，接管=" + hits + "，放行=" + misses +
                   "，物化=" + rebuilds + "，作废=" + invalidations + "，异常=" + faults;
        }
    }
}
