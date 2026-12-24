using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    
    //
    
    //
    // ── 宿主程序集只读取证（自写读数器，只读 PE 原始字节，不加载不执行）──
    
    //   长度  ：15636480 B
    //   sha16 ：82387f78262461e5（自算值，与独立核对值一致）
    //   全程序集解码中断数 = 0（91631 个方法全部解码通过）
    //
    
    
    
    //   Verse.RegionGrid/<get_AllRegions_NoRebuild_InvalidAllowed>d__15::MoveNext()
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    //   ⇒ 宿主语义三条（本模块独立复算，与另一路独立读数逐项吻合）：
    
    
    //     ③ 宿主静态集 allRegionsYielded 在枚举开始被 Clear、产出后在恢复时 Add、迭代器 Dispose 时再 Clear。
    //
    //   宿主网格写入面（全程序集字段引用扫描，regionGrid 共 19 处引用）：
    //     写槽位者只有两个：RegionGrid::SetRegionAt（唯一调用方 RegionMaker::AddCell）
    //                    与 RegionGrid::UpdateClean（把 !valid 的 region 槽位置空）。
    //     整表替换者：RegionGrid::.ctor（建表）与 RegionGrid::Dispose（置空并置 disposed=true）。
    //     ⇒ 本模块对这两个写点各挂一个**只读**前缀做缓存失效 ⇒ 缓存不会返回过期 region 实例。
    // =====================================================================

    [LeanModule("G6997", "RegionGrid all-regions enumeration memoised per grid (no iterator allocation)", 2, HostGen.V17)]
    public static class G6997
    {
        public static ModuleState State;
        public const string ContractId = "G6997.D3.3.00048.all-regions-enumeration-memo.v2";

        public const string ContractDescription =
            "本模块消除『get_AllRegions 迭代器每次全网格扫描 + HashSet 去重』成本面（面 A）。\n" +
            "怎么：两个属性 getter 改为直接返回本模块的替代序列 ⇒ 宿主迭代器对象一次都不再分配；\n" +
            "  替代序列按 RegionGrid 在**当前 tick 内**缓存一份有序去重的 region 实例列表，\n" +
            "  后续枚举只走列表，不再逐格扫全网格（NumGridCells 次 regionGrid[i] 读 + 每格一次 HashSet 查）。\n" +
            "等价性关键（宿主 d__17 的 rebuild 段照抄，按宿主原始字节逐条复算）\n" +
            "  ① rebuild 段 = 「if (!upd.Enabled && upd.AnythingToRebuild) Log.Warning(逐字文本);\n" +
            "                 upd.TryRebuildDirtyRegionsAndRooms();」\n" +
            "     —— Warning 只在 **!Enabled && AnythingToRebuild** 时触发；TryRebuild **无条件**调用一次。\n" +
            "     宿主 IL 形状（IL get_Enabled / IL brtrue.s / IL get_AnythingToRebuild /\n" +
            "     IL brfalse.s / IL ldstr / IL Log::Warning / IL TryRebuild）由 Validate()\n" +
            "     的**宿主形状断言**逐位复核；形状不符 ⇒ 本模块整体不接管（回落原版迭代器），绝不自己编 warning。\n" +
            "  ② 缓存失效：宿主网格槽位的写入点只有 SetRegionAt 与 UpdateClean 两个（由全程序集字段引用扫描证明），\n" +
            "     本模块各挂一个只读前缀做失效 ⇒ 缓存不会返回过期 region 实例；不靠 Region::valid 过滤掩盖过期。\n" +
            "  ③ valid 过滤放在**产出时**（宿主是在扫描到该格时判），与宿主同侧；缓存命中时不再读网格。\n" +
            "不得改变：region 序列的成员、顺序、去重语义；rebuild 段的触发条件与时机；disposed 时的空序列。\n" +
            "登记（与宿主的已知差异，如实登记，不冒充等价）：\n" +
            "  · 宿主静态集 Verse.RegionGrid::allRegionsYielded：本模块**只读不写**。两个宿主迭代器被替换后，\n" +
            "    该静态集不再被每次枚举 Clear/Add，而是保留旧内容。全程序集扫描证明该字段共 10 处引用：\n" +
            "    .cctor 初始化、RegionGrid::Dispose 清空、两个迭代器各自的 Clear/Contains/Add 与 <>m__Finally1 清空；\n" +
            "    **除这两个迭代器外没有任何读取方** ⇒ 对宿主其余代码无可观测影响。\n" +
            "  · 嵌套/交错枚举：宿主靠共享静态集去重，两个同时存活的枚举会互相影响（外层可能跳过内层已产出的 region）；\n" +
            "    本模块用每网格一份的去重列表，**不会互相污染** ⇒ 属行为改变（宿主缺陷被修掉），不冒充等价。\n" +
            "  · 枚举期间网格被改写：宿主逐格实时读网格，本模块用本次枚举开始时的快照 ⇒ 跨帧的长跨度枚举会拿到旧实例。\n" +
            "安全阀：任一异常 ⇒ 一律不接管（原版迭代器照跑），绝不吐 default 序列。";

        public const string CoveredEntries =
            "【覆盖条目】D3.3#00048 —— 部分覆盖（面 A 消、面 B 不可消）：\n" +
            "  成本本体 = Verse.RegionGrid::get_AllRegions() 与 get_AllRegions_NoRebuild_InvalidAllowed()\n" +
            "    └ 各自的编译器生成迭代器 MoveNext（codeSize 341 / 256），每次枚举：\n" +
            "       newobj 迭代器 + NumGridCells 次 regionGrid[i] 读 + 每格一次 HashSet.Contains/Add。\n" +
            "  面 A（全网格 O(格数) 扫描 + static HashSet 去重 + 枚举器对象分配）：**已消除**\n" +
            "    · 枚举器对象：两个 getter 直接返回本模块序列 ⇒ 宿主 newobj 迭代器 0 次。\n" +
            "    · 全网格扫描：每 RegionGrid 每 tick 扫一次并缓存有序去重列表 ⇒ 后续枚举只走列表。\n" +
            "    · static HashSet 去重：模块用自有局部去重（构建列表时一次），**不写宿主 allRegionsYielded**\n" +
            "      ⇒ 宿主静态集的 Add/Contains 次数 = 0。\n" +
            "  面 B（每枚举一次付一次 TryRebuildDirtyRegionsAndRooms 前置 + 警告语义）：**不可消**\n" +
            "    宿主 d__17 每次枚举都无条件调一次 TryRebuildDirtyRegionsAndRooms（IL），警告条件是\n" +
            "    「!Enabled && AnythingToRebuild」（IL-IL）。这两点是**宿主语义**而不是可省的冗余：\n" +
            "    省掉即与宿主不等价（重建被跳过 ⇒ 枚举返回过期 region 集；警告条件改写 ⇒ 诊断语义反转）。\n" +
            "    ⇒ 本轮把它从「带缺陷的保留」修成「与宿主逐位等价的保留」，面 B 本身仍不落账。";

        public const string BehaviorRisk = "LOW";

        // ── 锚点句柄 ──
        private static MethodInfo mAllRegions, mAllRegionsNoRebuild, mSetRegionAt, mUpdateClean;
        private static FieldInfo fGridDisposed, fGridMap, fGridRegionGrid, fGridCurCleanIndex;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static string warningText;              // 宿主 rebuild 段 Log.Warning 的逐字文本
        private static bool warningResolved;
        private static MethodBase iterMoveNextAll, iterMoveNextNoRebuild;
        private static Type iterTypeAll, iterTypeNoRebuild;
        private static HostShape shape;                 // 宿主 IL 形状读数（形状不符 ⇒ 不接管）
        private static bool shapeResolved;

        // ── 1.7 实测指纹（自算；不符 ⇒ Validate 一律 Block）──
        private const int CodeSizeGetAllRegions = 15;
        private const int CodeSizeIterMoveNextAll = 341;
        private const int CodeSizeIterMoveNextNoRebuild = 256;
        private const int CodeSizeSetRegionAt = 26;
        private const int CodeSizeUpdateClean = 99;
        private const string SyntheticMember = "get_AllRegions_G6997_SYNTHETIC_zzz";

        /// <summary>宿主 d__17 的 IL 形状读数 + 判定结果。</summary>
        private sealed class HostShape
        {
            public bool Ok;
            public string Diagnostic = "";
            public string WarningText;
            public int EnabledCallOffset = -1;
            public int AnythingCallOffset = -1;
            public int WarningCallOffset = -1;
            public int RebuildCallOffset = -1;
            public int JoinOffset = -1;
        }

        private static readonly Dictionary<RegionGrid, List<Region>> Cache = new Dictionary<RegionGrid, List<Region>>();
        private static int cacheTick = int.MinValue;
        // ★ RimLean 特敏探针：Slot=manifest行号(406)，四槽真实分支见各补丁方法。
        private const int Slot = 405;
        private static long calls, hits, misses, faults, invalidations, rebuilds, warnings;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo UniqueMethod(Type t, string name, Type[] ps)
        {
            int n = 0; MethodInfo found = null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo mi = all[i];
                if (mi.Name != name) continue;
                ParameterInfo[] pars = mi.GetParameters();
                if (pars.Length != ps.Length) continue;
                bool ok = true;
                for (int j = 0; j < ps.Length; j++)
                    if (pars[j].ParameterType != ps[j]) { ok = false; break; }
                if (!ok) continue;
                n++; found = mi;
            }
            return n == 1 ? found : null;
        }

        /// <summary>
        /// 按**方法名**定位编译器生成的迭代器 MoveNext —— 绝不硬编码 d__ 序号。
        /// </summary>
        private static MethodBase FindIteratorMoveNext(string typeNamePrefix, out Type iterType)
        {
            iterType = null;
            MethodBase found = null;
            Type[] nested = typeof(RegionGrid).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++)
            {
                Type t = nested[i];
                if (!t.Name.StartsWith(typeNamePrefix, StringComparison.Ordinal)) continue;
                MethodInfo mn = t.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, Type.EmptyTypes, null);
                if (mn == null) continue;
                if (found != null) return null;   // 同名前缀命中 2 个 ⇒ 歧义 ⇒ 判失败
                found = mn; iterType = t;
            }
            return found;
        }

        public static MethodBase[] Targets()
        {
            mAllRegions = UniqueMethod(typeof(RegionGrid), "get_AllRegions", new Type[0]);
            mAllRegionsNoRebuild = UniqueMethod(typeof(RegionGrid), "get_AllRegions_NoRebuild_InvalidAllowed", new Type[0]);
            mSetRegionAt = UniqueMethod(typeof(RegionGrid), "SetRegionAt", new Type[] { typeof(IntVec3), typeof(Region) });
            mUpdateClean = UniqueMethod(typeof(RegionGrid), "UpdateClean", new Type[0]);
            var list = new List<MethodBase>();
            if (mAllRegions != null) list.Add(mAllRegions);
            if (mAllRegionsNoRebuild != null) list.Add(mAllRegionsNoRebuild);
            if (mSetRegionAt != null) list.Add(mSetRegionAt);
            if (mUpdateClean != null) list.Add(mUpdateClean);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGridDisposed = AccessTools.Field(typeof(RegionGrid), "disposed");
                fGridMap = AccessTools.Field(typeof(RegionGrid), "map");
                // ⚠ 宿主迭代器 MoveNext 读的是 Verse.RegionGrid::regionGrid（私有字段，Region[]）。
                //   get_DirectGrid 在 C# 侧是索引器（不能显式调用访问器），故此处一律反射取私有字段，
                //   读的正是宿主同一个数组 ⇒ 序列逐项相同。
                fGridRegionGrid = AccessTools.Field(typeof(RegionGrid), "regionGrid");
                fGridCurCleanIndex = AccessTools.Field(typeof(RegionGrid), "curCleanIndex");
                if (fGridDisposed == null || fGridDisposed.FieldType != typeof(bool))
                { resolveDiagnostic = "Verse.RegionGrid::disposed 字段缺失"; resolved = 2; return false; }
                if (fGridMap == null || fGridMap.FieldType != typeof(Map))
                { resolveDiagnostic = "Verse.RegionGrid::map 字段缺失"; resolved = 2; return false; }
                if (fGridRegionGrid == null || fGridRegionGrid.FieldType != typeof(Region[]))
                { resolveDiagnostic = "Verse.RegionGrid::regionGrid 字段缺失或类型不是 Verse.Region[]"; resolved = 2; return false; }
                if (fGridCurCleanIndex == null || fGridCurCleanIndex.FieldType != typeof(int))
                { resolveDiagnostic = "Verse.RegionGrid::curCleanIndex 字段缺失或类型不是 Int32"; resolved = 2; return false; }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        // ── 宿主 IL 形状读数（fail-closed 闸门）────────────────────────────────
        //   只在下列全部成立时，本模块才接管：
        //     ① d__17 里 get_Enabled → get_AnythingToRebuild → Log::Warning → TryRebuild 的先后次序成立；
        
        
        //     ④ 两条跳转**汇到同一处**，且该处位于 Warning 之后、TryRebuild 之前或即 TryRebuild；
        //     ⑤ 汇合点到 TryRebuild 之间没有条件跳转 ⇒ TryRebuild 在两条路径上都会执行（无条件）。
        //   任何一条不成立 ⇒ shape.Ok=false ⇒ 本模块整体不接管（回落原版迭代器）。
        private static bool IsConditionalBranch(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.ShortInlineBrTarget:
                case OperandType.InlineBrTarget:
                    string n = op.Name;
                    return n == "br" || n == "br.s" || n.StartsWith("brfalse", StringComparison.Ordinal) ||
                           n.StartsWith("brtrue", StringComparison.Ordinal) || n.StartsWith("beq", StringComparison.Ordinal) ||
                           n.StartsWith("bge", StringComparison.Ordinal) || n.StartsWith("bgt", StringComparison.Ordinal) ||
                           n.StartsWith("ble", StringComparison.Ordinal) || n.StartsWith("blt", StringComparison.Ordinal) ||
                           n.StartsWith("bne", StringComparison.Ordinal);
            }
            return false;
        }

        private static int BranchTarget(byte[] raw, List<S062IlScan.Ins> ins, int idx)
        {
            S062IlScan.Ins c = ins[idx];
            int next = (idx + 1 < ins.Count) ? ins[idx + 1].Offset : raw.Length;
            int opSize = (c.Op.Size == 2) ? 2 : 1;
            if (c.Op.OperandType == OperandType.ShortInlineBrTarget)
            {
                int d = raw[c.Offset + opSize];
                if (d > 127) d -= 256;
                return next + d;
            }
            if (c.Op.OperandType == OperandType.InlineBrTarget)
            {
                int d = BitConverter.ToInt32(raw, c.Offset + opSize);
                return next + d;
            }
            return -1;
        }

        private static HostShape ReadHostShape(MethodBase moveNext)
        {
            HostShape s = new HostShape();
            if (moveNext == null) { s.Diagnostic = "MoveNext 为 null"; return s; }
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(moveNext, out ins, out err) || ins == null)
            { s.Diagnostic = "宿主迭代器 IL 解码失败：" + err; return s; }
            byte[] raw;
            try { MethodBody body = moveNext.GetMethodBody(); raw = body == null ? null : body.GetILAsByteArray(); }
            catch (Exception ex) { s.Diagnostic = "读宿主 IL 失败：" + ex.GetType().Name; return s; }
            if (raw == null) { s.Diagnostic = "宿主迭代器 IL 为空"; return s; }

            int iEnabled = -1, iAnything = -1, iWarning = -1, iRebuild = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodBase mb = ins[i].Operand as MethodBase;
                if (mb == null) continue;
                string dn = mb.DeclaringType == null ? "" : mb.DeclaringType.FullName;
                if (mb.Name == "get_Enabled" && dn == "Verse.RegionAndRoomUpdater") iEnabled = i;
                else if (mb.Name == "get_AnythingToRebuild" && dn == "Verse.RegionAndRoomUpdater") iAnything = i;
                else if (mb.Name == "Warning" && dn == "Verse.Log") iWarning = i;
                else if (mb.Name == "TryRebuildDirtyRegionsAndRooms" && dn == "Verse.RegionAndRoomUpdater") iRebuild = i;
            }
            if (iEnabled < 0 || iAnything < 0 || iWarning < 0 || iRebuild < 0)
            { s.Diagnostic = "宿主 d__17 形状不齐：缺 get_Enabled/get_AnythingToRebuild/Warning/TryRebuild 之一"; return s; }
            if (!(iEnabled < iAnything && iAnything < iWarning && iWarning < iRebuild))
            { s.Diagnostic = "宿主 d__17 次序与实现不符（期望 Enabled→Anything→Warning→TryRebuild）"; return s; }

            
            if (iWarning == 0 || ins[iWarning - 1].Op.Name != "ldstr")
            { s.Diagnostic = "宿主 Warning 调用前不是 ldstr，警告文本取不到"; return s; }
            s.WarningText = ins[iWarning - 1].Operand as string;
            if (string.IsNullOrEmpty(s.WarningText))
            { s.Diagnostic = "宿主 Warning 文本为空"; return s; }

            
            if (iEnabled + 1 >= ins.Count || ins[iEnabled + 1].Op.Name != "brtrue" && ins[iEnabled + 1].Op.Name != "brtrue.s")
            { s.Diagnostic = "宿主 get_Enabled 之后不是 brtrue（Warning 条件极性不符）"; return s; }
            if (iAnything + 1 >= ins.Count || ins[iAnything + 1].Op.Name != "brfalse" && ins[iAnything + 1].Op.Name != "brfalse.s")
            { s.Diagnostic = "宿主 get_AnythingToRebuild 之后不是 brfalse（Warning 条件极性不符）"; return s; }

            int t1 = BranchTarget(raw, ins, iEnabled + 1);
            int t2 = BranchTarget(raw, ins, iAnything + 1);
            if (t1 < 0 || t2 < 0) { s.Diagnostic = "宿主分支目标不可读"; return s; }
            if (t1 != t2) { s.Diagnostic = "宿主两条分支未汇合（t1≠t2），重建段语义不可判"; return s; }
            int warnOff = ins[iWarning].Offset;
            int rebOff = ins[iRebuild].Offset;
            if (t1 <= warnOff) { s.Diagnostic = "宿主汇合点不在 Warning 之后，Warning 条件不可判"; return s; }
            if (t1 > rebOff) { s.Diagnostic = "宿主汇合点在 TryRebuild 之后，重建段不是无条件"; return s; }

            // 汇合点与 TryRebuild 之间不得有条件跳转（否则重建可能被跳过）
            int joinIdx = -1;
            for (int i = 0; i < ins.Count; i++) if (ins[i].Offset == t1) { joinIdx = i; break; }
            if (joinIdx < 0) { s.Diagnostic = "宿主汇合点不在指令表内"; return s; }
            for (int i = joinIdx; i < iRebuild; i++)
                if (IsConditionalBranch(ins[i].Op))
                { s.Diagnostic = "宿主汇合点到 TryRebuild 之间存在条件跳转，重建非无条件"; return s; }

            s.EnabledCallOffset = ins[iEnabled].Offset;
            s.AnythingCallOffset = ins[iAnything].Offset;
            s.WarningCallOffset = warnOff;
            s.RebuildCallOffset = rebOff;
            s.JoinOffset = t1;
            s.Ok = true;
            s.Diagnostic = "形状成立：Warning 条件 = !Enabled && AnythingToRebuild；TryRebuild 无条件";
            return s;
        }

        private static bool EnsureShape()
        {
            if (shapeResolved) return shape != null && shape.Ok;
            shapeResolved = true;
            shape = ReadHostShape(iterMoveNextAll);
            warningText = shape != null ? shape.WarningText : null;
            warningResolved = warningText != null;
            if (!warningResolved && shape != null) resolveDiagnostic = shape.Diagnostic;
            return warningResolved;
        }

        private static int CurrentTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G6997", e); return int.MinValue; }
        }

        private static Map MapOf(RegionGrid grid)
        {
            if (grid == null || fGridMap == null) return null;
            try { return fGridMap.GetValue(grid) as Map; }
            catch (Exception e) { Probe.ReportException(Slot, "G6997", e); return null; }
        }

        private static bool IsDisposed(RegionGrid grid)
        {
            if (grid == null || fGridDisposed == null) return false;
            try { return (bool)fGridDisposed.GetValue(grid); }
            catch (Exception e) { Probe.ReportException(Slot, "G6997", e); return false; }
        }

        /// <summary>缓存失效：宿主网格槽位被写 ⇒ 旧的 region 实例列表不得再复用。</summary>
        private static void Invalidate(RegionGrid grid)
        {
            if (grid == null) return;
            invalidations++;
            try { if (Cache.Count > 0) Cache.Remove(grid); }
            catch (Exception e) { Probe.ReportException(Slot, "G6997", e); }
        }

        /// <summary>
        /// 宿主 RegionGrid::UpdateClean 每帧清 16 格：把 !valid 的 region 所在槽位置 null。
        /// 只有当它**即将访问**的 16 格里确实存在「非 null 且 !valid」的 region 时，它才会写槽位；
        /// 此时才让缓存失效。检查范围取 curCleanIndex 起的 16 格（按数组长度回绕）——
        /// 该范围覆盖宿主本帧会访问的全部槽位（宿主越界时把 curCleanIndex 归零，落在同一覆盖集内）。
        /// </summary>
        private static bool MayCleanSlot(RegionGrid grid)
        {
            if (grid == null || fGridRegionGrid == null || fGridCurCleanIndex == null) return false;
            try
            {
                Region[] arr = fGridRegionGrid.GetValue(grid) as Region[];
                if (arr == null || arr.Length == 0) return false;
                int start = (int)fGridCurCleanIndex.GetValue(grid);
                if (start < 0 || start >= arr.Length) return false;
                for (int k = 0; k < 16; k++)
                {
                    int idx = start + k;
                    if (idx >= arr.Length) idx -= arr.Length;
                    Region r = arr[idx];
                    if (r != null && !r.valid) return true;
                }
                return false;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6997", e); return false; }
        }

        /// <summary>
        
        /// 同一套 null 过滤、同一套「首次出现即产出」的去重语义；
        /// valid 过滤放在产出时做（宿主是在扫描到该格时判），且**仅 rebuild 变体**查 valid。
        /// </summary>
        private static List<Region> BuildList(RegionGrid grid)
        {
            var list = new List<Region>();
            if (grid == null) return list;
            Map map = MapOf(grid);
            if (map == null) return list;
            Region[] direct = fGridRegionGrid.GetValue(grid) as Region[];
            if (direct == null) return list;
            int count = map.cellIndices.NumGridCells;
            var seen = new HashSet<Region>();
            for (int i = 0; i < count; i++)
            {
                Region r = direct[i];                    
                if (r == null) continue;                
                if (!seen.Add(r)) continue;              
                list.Add(r);
            }
            return list;
        }

        private static List<Region> GetList(RegionGrid grid)
        {
            int t = CurrentTick();
            if (t == int.MinValue) return BuildList(grid);   // 无 tick ⇒ 不缓存，逐次扫（与宿主同）
            if (t != cacheTick) { Cache.Clear(); cacheTick = t; }
            List<Region> l;
            if (Cache.TryGetValue(grid, out l)) { hits++; return l; }
            misses++;
            l = BuildList(grid);
            Cache[grid] = l;
            return l;
        }

        // ── 替代序列：把原版的「迭代器第一次 MoveNext 才做的一切」原样搬到第一次 MoveNext ──
        private sealed class RegionSequence : IEnumerable<Region>
        {
            private readonly RegionGrid _grid;
            private readonly bool _rebuild;
            public RegionSequence(RegionGrid grid, bool rebuild) { _grid = grid; _rebuild = rebuild; }
            public IEnumerator<Region> GetEnumerator() { return new RegionEnumerator(_grid, _rebuild); }
            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        private sealed class RegionEnumerator : IEnumerator<Region>
        {
            private readonly RegionGrid _grid;
            private readonly bool _rebuild;
            private List<Region> _list;
            private int _index = -1;
            private Region _current;
            private bool _started;

            public RegionEnumerator(RegionGrid grid, bool rebuild) { _grid = grid; _rebuild = rebuild; }

            public Region Current { get { return _current; } }
            object IEnumerator.Current { get { return _current; } }
            public void Reset() { throw new NotSupportedException(); }
            public void Dispose() { }

            public bool MoveNext()
            {
                try
                {
                    if (!_started)
                    {
                        _started = true;
                        
                        if (IsDisposed(_grid)) { _current = null; return false; }
                        if (_rebuild)
                        {
                            
                            Map map = MapOf(_grid);
                            RegionAndRoomUpdater upd = map == null ? null : map.regionAndRoomUpdater;
                            if (upd != null)
                            {
                                
                                
                                bool enabled = upd.Enabled;
                                bool anything = upd.AnythingToRebuild;
                                if (!enabled && anything)
                                {
                                    Log.Warning(warningText);        
                                    warnings++;
                                }
                                upd.TryRebuildDirtyRegionsAndRooms(); 
                                rebuilds++;
                                // 本次调用可能改写 region 实例（重建）⇒ 缓存不得复用旧列表。
                                if (anything) Invalidate(_grid);
                            }
                        }
                        _list = GetList(_grid);
                        if (_list == null) _list = new List<Region>();
                    }
                    _index++;
                    while (_index < _list.Count)
                    {
                        Region r = _list[_index++];
                        if (_rebuild && !r.valid) continue;   
                        _current = r;
                        return true;
                    }
                    _current = null;
                    return false;
                }
                catch (Exception e)
                {
                    // 诊断留痕；异常仍按宿主语义抛出（宿主同一段代码同样会抛），不静默改成空序列。
                    faults++;
                    Gate.Block(State, "G6997.全区域枚举推进/" + Gate.Desc(e));
                    throw;
                }
            }
        }

        [HarmonyPatch(typeof(RegionGrid), "get_AllRegions", new Type[0])]
        private static bool Prefix_GetAllRegions(RegionGrid __instance, ref IEnumerable<Region> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureShape()) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 宿主形状不符 ⇒ 整体不接管（回落原版）
                __result = new RegionSequence(__instance, true);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6997.全区域序列替代/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行（宿主迭代器照跑）
            }
        }

        [HarmonyPatch(typeof(RegionGrid), "get_AllRegions_NoRebuild_InvalidAllowed", new Type[0])]
        private static bool Prefix_GetAllRegionsNoRebuild(RegionGrid __instance, ref IEnumerable<Region> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureShape()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = new RegionSequence(__instance, false);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6997.全区域序列替代(免重建)/" + Gate.Desc(e));
                return true;
            }
        }

        /// <summary>
        /// 宿主网格槽位写入点之一（全程序集证明：唯一调用方是 Verse.RegionMaker::AddCell）。
        /// 槽位被写 ⇒ 旧的 region 实例列表可能已过期 ⇒ 缓存失效（只读前缀，不改宿主任何字段）。
        /// </summary>
        [HarmonyPatch(typeof(RegionGrid), "SetRegionAt", new Type[] { typeof(IntVec3), typeof(Region) })]
        private static void Prefix_SetRegionAt(RegionGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            Invalidate(__instance);
        }

        /// <summary>
        /// 宿主网格槽位写入点之二：UpdateClean 每帧把 !valid 的 region 所在槽位置 null。
        /// 只在它**本帧真会写槽位**时才让缓存失效（避免每帧都废掉缓存）。
        /// </summary>
        [HarmonyPatch(typeof(RegionGrid), "UpdateClean", new Type[0])]
        private static void Prefix_UpdateClean(RegionGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            if (MayCleanSlot(__instance)) Invalidate(__instance);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6997要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6997仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 4) return "G6997锚点失败：Targets()=" + tg.Length + "，要求 4（两个 getter + SetRegionAt + UpdateClean）。";
            if (mAllRegions == null) return "G6997锚点失败：Verse.RegionGrid::get_AllRegions() 匹配数≠1。";
            if (mAllRegionsNoRebuild == null) return "G6997锚点失败：Verse.RegionGrid::get_AllRegions_NoRebuild_InvalidAllowed() 匹配数≠1。";
            if (mSetRegionAt == null) return "G6997锚点失败：Verse.RegionGrid::SetRegionAt(IntVec3,Region) 匹配数≠1。";
            if (mUpdateClean == null) return "G6997锚点失败：Verse.RegionGrid::UpdateClean() 匹配数≠1。";
            if (mAllRegions.ReturnType != typeof(IEnumerable<Region>)
                || mAllRegionsNoRebuild.ReturnType != typeof(IEnumerable<Region>))
                return "G6997锚点失败：两个 getter 的返回类型必须是 IEnumerable<Verse.Region>。";
            if (S062IlScan.CodeSize(mAllRegions) != CodeSizeGetAllRegions
                || S062IlScan.CodeSize(mAllRegionsNoRebuild) != CodeSizeGetAllRegions)
                return "G6997锚点失败：两个 getter 的 codeSize≠" + CodeSizeGetAllRegions + "，必须 Block。";
            // 缓存失效所依赖的两个宿主写点：codeSize 变了就说明宿主形态变了 ⇒ 必须 Block
            if (S062IlScan.CodeSize(mSetRegionAt) != CodeSizeSetRegionAt)
                return "G6997锚点失败：Verse.RegionGrid::SetRegionAt codeSize≠" + CodeSizeSetRegionAt + "，缓存失效前提不成立，必须 Block。";
            if (S062IlScan.CodeSize(mUpdateClean) != CodeSizeUpdateClean)
                return "G6997锚点失败：Verse.RegionGrid::UpdateClean codeSize≠" + CodeSizeUpdateClean + "，缓存失效前提不成立，必须 Block。";
            // ★ 按方法名反射定位编译器生成迭代器（不硬编码 d__ 序号）+ codeSize 断言
            iterMoveNextAll = FindIteratorMoveNext("<get_AllRegions>", out iterTypeAll);
            if (iterMoveNextAll == null)
                return "G6997锚点失败：按方法名定位 <get_AllRegions>d__*::MoveNext 失败或命中不唯一（不得硬编码 d__ 序号），必须 Block。";
            iterMoveNextNoRebuild = FindIteratorMoveNext("<get_AllRegions_NoRebuild_InvalidAllowed>", out iterTypeNoRebuild);
            if (iterMoveNextNoRebuild == null)
                return "G6997锚点失败：按方法名定位 <get_AllRegions_NoRebuild_InvalidAllowed>d__*::MoveNext 失败或命中不唯一，必须 Block。";
            if (iterTypeAll == null || iterTypeAll.DeclaringType != typeof(RegionGrid))
                return "G6997锚点失败：<get_AllRegions> 迭代器不是 Verse.RegionGrid 的嵌套类型，必须 Block。";
            if (iterTypeNoRebuild == null || iterTypeNoRebuild.DeclaringType != typeof(RegionGrid))
                return "G6997锚点失败：<get_AllRegions_NoRebuild_InvalidAllowed> 迭代器不是 Verse.RegionGrid 的嵌套类型，必须 Block。";
            int csA = S062IlScan.CodeSize(iterMoveNextAll);
            int csB = S062IlScan.CodeSize(iterMoveNextNoRebuild);
            if (csA != CodeSizeIterMoveNextAll)
                return "G6997锚点失败：<get_AllRegions> 迭代器 MoveNext codeSize=" + csA + "，要求 " +
                       CodeSizeIterMoveNextAll + "（1.7 实测 341），必须 Block。";
            if (csB != CodeSizeIterMoveNextNoRebuild)
                return "G6997锚点失败：<get_AllRegions_NoRebuild_InvalidAllowed> 迭代器 MoveNext codeSize=" + csB + "，要求 " +
                       CodeSizeIterMoveNextNoRebuild + "（1.7 实测 256），必须 Block。";
            // rebuild 变体必须恰有 1 次 Log::Warning（提取文本的前提）；免重建变体必须 0 次。
            if (S062IlScan.CountCall(iterMoveNextAll, "Warning", "Log") != 1)
                return "G6997锚点失败：<get_AllRegions> 迭代器内 Log::Warning 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(iterMoveNextNoRebuild, "Warning", "Log") != 0)
                return "G6997锚点失败：<get_AllRegions_NoRebuild_InvalidAllowed> 迭代器内 Log::Warning 命中≠0（宿主该变体无 rebuild 段），必须 Block。";
            if (S062IlScan.CountCall(iterMoveNextAll, "TryRebuildDirtyRegionsAndRooms", "RegionAndRoomUpdater") != 1)
                return "G6997锚点失败：<get_AllRegions> 迭代器内 TryRebuildDirtyRegionsAndRooms 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(iterMoveNextNoRebuild, "TryRebuildDirtyRegionsAndRooms", "RegionAndRoomUpdater") != 0)
                return "G6997锚点失败：<get_AllRegions_NoRebuild_InvalidAllowed> 迭代器内 TryRebuildDirtyRegionsAndRooms 命中≠0，必须 Block。";
            // ★★ 宿主形状断言：Warning 条件（!Enabled && AnythingToRebuild）与 TryRebuild 无条件 ——
            //    形状不符 ⇒ 本模块**不接管**（运行期 EnsureShape 同样闸住），绝不按猜的条件发警告。
            shape = ReadHostShape(iterMoveNextAll);
            shapeResolved = true;
            if (shape == null || !shape.Ok)
                return "G6997锚点失败：宿主 d__17 的 Warning/TryRebuild 形状与实现不符（" +
                       (shape == null ? "读不到" : shape.Diagnostic) + "），必须 Block。";
            warningText = shape.WarningText;
            warningResolved = warningText != null;
            if (!warningResolved) return "G6997锚点失败：宿主 Warning 文本取不到，必须 Block。";
            // 负对照：编造字段名在宿主 d__17 里必须命中 0 次（证明匹配判据可信，不是恒真）
            if (S062IlScan.CountField(iterMoveNextAll, "FabricatedFieldG6997", "RegionGrid") != 0)
                return "G6997锚点失败：解码器负对照异常（RegionGrid::FabricatedFieldG6997 命中≠0），必须 Block。";
            if (!EnsureResolved())
                return "G6997锚点失败：宿主成员缺失（RegionGrid::disposed / map / regionGrid / curCleanIndex），" + resolveDiagnostic + "，必须 Block。";
            if (AccessTools.Method(typeof(RegionGrid), SyntheticMember, new Type[0]) != null)
                return "G6997锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        public static string Report()
        {
            return "G6997 全区域枚举替代: 入口=" + calls + "｜缓存命中=" + hits + "｜重建=" + misses + "｜宿主重建=" + rebuilds + "｜警告=" + warnings + "｜失效=" + invalidations + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Cache.Clear();
            cacheTick = int.MinValue;
            calls = hits = misses = faults = invalidations = rebuilds = warnings = 0;
        }

        public static string Diagnostics()
        {
            return "G6997 全区域枚举替代：入口=" + calls + "，缓存命中=" + hits + "，重建=" + misses +
                   "，宿主重建调用=" + rebuilds + "，警告=" + warnings + "，缓存失效=" + invalidations +
                   "，异常=" + faults + "，表=" + Cache.Count + "，resolved=" + resolved +
                   "，宿主形状=" + (shape == null ? "未读" : (shape.Ok ? "成立" : shape.Diagnostic)) +
                   "，warning文本已取=" + (warningText != null) + "，diag=" + resolveDiagnostic;
        }

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G6997);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(RegionGrid), "get_AllRegions", new Type[0]);
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_GetAllRegions", BF)));
            MethodBase t1 = AccessTools.Method(typeof(RegionGrid), "get_AllRegions_NoRebuild_InvalidAllowed", new Type[0]);
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("Prefix_GetAllRegionsNoRebuild", BF)));
            MethodBase t2 = AccessTools.Method(typeof(RegionGrid), "SetRegionAt", new Type[] { typeof(IntVec3), typeof(Region) });
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("Prefix_SetRegionAt", BF)));
            MethodBase t3 = AccessTools.Method(typeof(RegionGrid), "UpdateClean", new Type[0]);
            if (t3 != null) harmony.Patch(t3, prefix: new HarmonyMethod(self.GetMethod("Prefix_UpdateClean", BF)));
        }
    }
}
