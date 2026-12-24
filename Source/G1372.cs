using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**MapDrawer.MapMeshDrawerUpdate_First 每帧的第二遍「等范围重扫」
    // 是结构性死代码** —— 进入第二遍时全网格 dirtyFlags 必为 0，每个 Section.TryUpdate
    // 都在首行早退返回 false，第二遍永远产生不出任何有效功。
    //
    // ── 方法体结构 ──
    
    //
    
    //
    
    //
    //   ⇒ 第一遍结束时，每个「原本脏」的节的 dirtyFlags 都被 TryUpdate 无条件置 0，
    //     原本不脏的节本来就是 0 ⇒ **全网格 dirtyFlags 必为 0**。
    
    
    //
    //   ⚠ 本模块**不**依赖这条静态推理来保证正确性：Prefix 在第一遍跑完后**实测**
    //     扫描第二遍将访问的每个节的 dirtyFlags，只有「全为 0」才跳过第二遍；
    //     任一非 0 就逐条忠实重放第二遍。⇒ 正确性是运行期自证的，不依赖任何外部假设。
    //
    //   ⚠ 静态佐证（不作为正确性前提，仅记录）：全程序集调用点扫描（分母 73,270 方法，
    //     两个重载按方法名超集匹配）得 MapMeshDirty 的调用方共 56 个方法，
    //     **无一属于 SectionLayer / MapDrawLayer 家族** ⇒ 层重建过程中无法把节重新弄脏。
    //     同族交叉核对：MapDrawLayer::Regenerate 的调用方 31 个，全为地图网格流水线方法。
    //
    // ── 机制（设计优先序：①postfix 不可行（成本已付完才轮到它）②精确锚点 ③已避开
    //     其它第三方补丁的挂载面 ④transpiler 根本不用）──
    //   挂 **Prefix** 于 MapMeshDrawerUpdate_First()：把「全局层循环 + 第一遍 + 第二遍」
    //   用托管代码逐条等价复刻，**只在第二遍可证明为空转时**不执行它，然后 return false。
    //   ⇒ 完全不改写指令流（无分支标签/异常子句边界/局部槽三类风险），
    //     也不依赖未经验证的 Transpiler。
    //
    // ── 守卫扫描的成本 ──
    //   第二遍本身的每节成本 ≈ 15 条指令 + **两次不可内联调用**（Section[,]::Get 与 TryUpdate）。
    //   本模块的守卫（每节一次数组索引 + 一次 dirtyFlags 读取 + 比较）≈ 4 条指令、无调用。
    //   ⇒ 净消除的是第二遍成本的约 **3/4**，不是 100%；当第一遍的数组界与 SectionCount
    //     不一致时守卫退化为独立一遍扫描（此时净收益约 2/3）。两者都在合同里写明。
    //
    // ── 补丁目标（只看成本发生的路径）──
    //   本模块针对的正是「稳态帧里那段恒定空转的第二次全节扫描」这条路径。
    //
    
    //   · Verse.MapDrawer::MapMeshDrawerUpdate_First()  ✔ 补丁靶：第二遍空转扫描被消除
    //   · Verse.Section::TryUpdate()                    ✔ 是「第二遍必空转」的**前提证据**
    //                                                     （首行早退 + 返回前无条件清零），
    //                                                     本模块正是按这两条实测性质作判定
    //   · Verse.Map::MapUpdate()                        ✔ 调用点/门控证据：
    
    
    //   · Verse.MapDrawer::DrawMapMesh()                每帧全节 Overlaps 判定循环结构与第二遍扫描重复，
    //                                                     但该循环的两个分支都有实际绘制派工，
    //                                                     不能视为浪费，不在本模块的消除范围内。
    //
    // ── 安全阀 ── 逐条写进 ContractDescription。
    // ── 生效性闸 ── 本机制**不含时间窗口 / 节奏门 / 计数门**：判定是每次调用内部
    //   对 dirtyFlags 的一次 O(节数) 读取，与任何 tick 常量完全解耦，
    //   不存在「窗口 < 节奏 ⇒ 静默空转」。
    [LeanModule("G1372", "MapMeshDrawerUpdate_First 去掉恒空的第二遍全节重扫：dirtyFlags 实测全零才跳过", 2,
        HostGen.V17)]
    public static class G1372
    {
        public static ModuleState State;
        public const string ContractId = "G1372.D8.1.mapdrawer-second-pass-deadcode.v1";

        public const string ContractDescription =
            "本模块消除以下空转扫描成本\n" +
            "Verse.MapDrawer::MapMeshDrawerUpdate_First 每帧的第二遍「等范围重扫」是结构性死代码。\n" +
            "MapMeshDrawerUpdate_First 的方法体结构如下：\n" +
            "  MapMeshDrawerUpdate_First  codeSize=278 instr=126\n" +
            "    全局层循环门（globalDirtyFlags != 0）；随后逐个 global[i] 重算 Dirty 并 Regenerate\n" +
            "    第一遍：按数组真实界 GetUpperBound/GetLowerBound 双层循环调 Section.TryUpdate，无 break\n" +
            "    有重建即 ret；第二遍：按 SectionCount.x/z 从 0 起的同形循环，遇第一个 true 即 ret\n" +
            "  Section.TryUpdate  codeSize=382 instr=149\n" +
            "    dirtyFlags==0 时首行即 ldc.i4.0/ret（**无任何副作用**）\n" +
            "    返回前**无条件** dirtyFlags=0\n" +
            "  ⇒ 第一遍结束后全网格 dirtyFlags 必为 0，第二遍的每个 TryUpdate 必然首行早退返回 false，\n" +
            "    第二遍的 flag 永为假、ret 不可达 ⇒ 纯冗余扫描。\n" +
            "改什么：挂 Prefix，把「全局层循环 + 第一遍 + 第二遍」用托管代码逐条等价复刻；\n" +
            "  第一遍跑完后**实测扫描**第二遍将访问的每个节的 dirtyFlags，全为 0 才不执行第二遍。\n" +
            "  任一非 0 ⇒ 逐条忠实重放第二遍。\n" +
            "为什么这样设计：跳过一段循环需要新增分支标签 ⇒ 改写指令流才有风险面；\n" +
            "  Prefix 路线完全不改写指令流 ⇒ 无分支标签/异常子句/局部槽风险，也不依赖 coreclr 下未验证的 Transpiler。\n" +
            "正确性是运行期自证的：跳过条件 == 原版第二遍必然空转的充要条件，不依赖任何外部静态推理。\n" +
            "静态佐证（不作正确性前提）：全程序集 MapMeshDirty 调用点扫描（分母 73,270）得 56 个调用方法，\n" +
            "  无一属于 SectionLayer / MapDrawLayer 家族 ⇒ 层重建无法把节重新弄脏。\n" +
            "守卫成本：第二遍每节约 15 条指令 + 2 次不可内联调用；守卫每节约 4 条指令、无调用\n" +
            "  ⇒ 净消除第二遍成本的约 3/4（非 100%）；第一遍界与 SectionCount 不一致时退化为独立扫描（净约 2/3）。\n" +
            "\n" +
            "行为差异面（逐条）\n" +
            "  ① 有脏节重建的帧：第一遍与全局层循环逐条等价复刻 ⇒ 网格行为与原版完全一致。\n" +
            "  ② 无脏节的稳态帧：第一遍全部早退；守卫读到全零 ⇒ 原版第二遍此时同样全部早退、flag 恒假、\n" +
            "     ret 不可达 ⇒ 跳过它**不产生任何可观测差异**。\n" +
            "  ③ 守卫发现任一节非零 ⇒ 逐条忠实重放第二遍（含「遇第一个 true 即 ret」的提前返回语义）。\n" +
            "  ④ sections[i,j] 为 null：复刻代码与原版一样会在该下标上抛 NullReferenceException ⇒ 差异方向为「同样抛」。\n" +
            "  ⑤ **不缩小任何功能**：原版第二遍本就不产生任何有效功；网格重建、失效、绘制路径一字未改。\n" +
            "  ⑥ 本模块**不触碰** globalDirtyFlags 的语义（仍只 |= 不清零）， 相关的全局层生命周期问题原样保留。\n" +
            "安全阀\n" +
            "  · 退避上限：无。本模块不持有集合，只读既有字段。\n" +
            "  · 超时熔断：守卫是一次 O(节数) 的数组索引 + ulong 读取，与 tick 常量解耦。\n" +
            "  · 生效形态限制：仅对 Verse.MapDrawer.MapMeshDrawerUpdate_First 生效（单一补丁目标）。\n" +
            "  · 锚点必须精确命中：指令条数/码长/TryUpdate 调用点数/Section[,]::Get 调用点数/\n" +
            "    SectionCount 取用点数/GetUpperBound 与 GetLowerBound 取用点数/globalDirtyFlags 读取数/\n" +
            "    MapDrawLayer.Regenerate 调用点数 逐项锁死，\n" +
            "    且 Section.TryUpdate 的 dirtyFlags 读 2 写 1 / Overlaps 1 / get_CellRect 1 逐项锁死，\n" +
            "    任一不符即 Validate 返回原因 ⇒ Block 绝不安装（fail-closed）。\n" +
            "  · 运行期任何异常 ⇒ return true 放行原方法，成本复现，并 Gate.Block 记一次。\n" +
            "  · 复刻异常的安全性：TryUpdate 返回前无条件清零 dirtyFlags ⇒ 部分复刻后回落到原方法时，\n" +
            "    第一遍对已处理节全部早退，不会重复重建。\n" +
            "生效性闸：本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。";

        // ── 方法体结构指纹 ──
        private const int UpdateInstr = 126, UpdateCode = 278;
        private const int TryUpdateInstr = 149, TryUpdateCode = 382;
        // MapMeshDrawerUpdate_First 的结构指纹
        private const int ExpTryUpdateCalls = 2;      
        private const int ExpSectionGetCalls = 2;     // 两遍各一次 call Section[,]::Get
        private const int ExpSectionCountReads = 2;   // 两遍的循环上界各一次 get_SectionCount
        private const int ExpViewRectReads = 1;       // get_ViewRect 一次，两遍共用
        private const int ExpUpperBoundReads = 2;     // 第一遍取 0/1 两维上界
        private const int ExpLowerBoundReads = 2;     // 第一遍：0 维下界 1 处 + 1 维下界 1 处（后者在外层循环体内，仅 1 个调用点）
        private const int ExpGlobalDirtyReads = 2;    
        private const int ExpGlobalRegenerateCalls = 1;
        // Section.TryUpdate 的结构指纹
        private const int ExpDirtyFlagReads = 2;      
        private const int ExpDirtyFlagWrites = 1;     
        private const int ExpOverlapsCalls = 1;
        private const int ExpCellRectCalls = 1;

        private static MethodBase MUpdate = null;

        // 反射面（Validate 解析一次，运行期复用）
        private static FieldInfo FGlobalDirtyFlags, FGlobal, FSections;
        private static PropertyInfo PSectionCount, PViewRect;
        private static Func<MapDrawer, IntVec2> delSectionCount;
        private static Func<MapDrawer, CellRect> delViewRect;
        // ⚠ 本工程的引用程序集（游戏根 System.*.dll + /nostdlib+）**不暴露** `Delegate.CreateDelegate(Type, FieldInfo)`
        //   这个重载（编译期 CS1503 实测；运行期按签名 GetMethod 同样返回 null —— 该重载本就不存在）。
        //   ⇒ 三个私有**字段**只能用 FieldInfo.GetValue 读。
        //   sections / global 是构造期一次性赋值 ⇒ 逐实例缓存，避免每帧重复取。
        //   globalDirtyFlags 每帧都被 MapMeshDirty |= 改写 ⇒ **必须每次现读**，不缓存。
        private static MapDrawer lastDrawer;
        private static Section[,] lastSections;
        private static List<MapDrawLayer> lastGlobal;

        private static long frames, earlyRet, pass2Skipped, pass2Run, guardSep, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 高敏探针（示范写法·退役零挂载型）：Targets()=0、Validate 恒返退役理由，无每调用点 ⇒ ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;

        public static MethodBase[] Targets()
        {
            
            //   本模块已停用：Targets() 返回空数组，运行期不挂载任何补丁。
            //   停用原因：同一段空转扫描已由其他模块覆盖；本模块的前缀会跳过整个原方法体，
            //   与该模块共存会使对方的改写不生效。
            //   Validate() 不依赖本方法，本方法的空返回不影响锚点判据。
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 锚点判据（fail-closed）──────────────────────────────────────────────
        // 返回 null = 通过；返回非 null = Block（绝不安装）。
        public static string Validate()
        {
            return "G1372已退役（Targets()=0，不挂载）";
        }

        public static string Report()
        {
            return "G1372 已退役零挂载｜帧=" + frames + "｜早退=" + earlyRet + "｜跳过二遍=" + pass2Skipped + "｜重放二遍=" + pass2Run + "｜故障=" + faults;
        }

        // 锚点本体
        private static string AnchorsOk(MethodBase mb, out string why)
        {
            why = null;
            List<Ins> body;
            if (!TryDecode(mb, out body, out why)) return "IL 解码失败；";
            bool isUpdate = (mb == MUpdate);
            int instr = isUpdate ? UpdateInstr : TryUpdateInstr;
            int code = isUpdate ? UpdateCode : TryUpdateCode;
            if (body.Count != instr)
                return "指令条数=" + body.Count + "，要求" + instr + "（1.7 实测值；不符说明方法体已变）；";
            int codeSize = 0;
            for (int i = 0; i < body.Count; i++) codeSize += StepOf(body[i].opcode);
            if (codeSize != code)
                return "码长=" + codeSize + "，要求" + code + "（1.7 实测值）；";

            if (isUpdate)
            {
                int n = CountCall(body, "TryUpdate", "Verse.Section");
                if (n != ExpTryUpdateCalls)
                    return "Section::TryUpdate 调用点数=" + n + "，要求" + ExpTryUpdateCalls +
                           "（两遍各一次；遍数变了本模块的第二遍判定即失效）；";
                n = CountSectionArrayGet(body);
                if (n != ExpSectionGetCalls)
                    return "Section[,]::Get 调用点数=" + n + "，要求" + ExpSectionGetCalls + "；";
                n = CountProp(body, "get_SectionCount", "Verse.MapDrawer");
                if (n != ExpSectionCountReads)
                    return "get_SectionCount 取用点数=" + n + "，要求" + ExpSectionCountReads + "；";
                n = CountProp(body, "get_ViewRect", "Verse.MapDrawer");
                if (n != ExpViewRectReads)
                    return "get_ViewRect 取用点数=" + n + "，要求" + ExpViewRectReads + "；";
                n = CountCall(body, "GetUpperBound", "System.Array");
                if (n != ExpUpperBoundReads)
                    return "Array::GetUpperBound 调用数=" + n + "，要求" + ExpUpperBoundReads + "（第一遍的两维上界）；";
                n = CountCall(body, "GetLowerBound", "System.Array");
                if (n != ExpLowerBoundReads)
                    return "Array::GetLowerBound 调用点数=" + n + "，要求" + ExpLowerBoundReads + "（第一遍的两维下界）；";
                n = CountFieldRead(body, "globalDirtyFlags", "Verse.MapDrawer");
                if (n != ExpGlobalDirtyReads)
                    return "MapDrawer::globalDirtyFlags 读取数=" + n + "，要求" + ExpGlobalDirtyReads + "；";
                n = CountCall(body, "Regenerate", "Verse.MapDrawLayer");
                if (n != ExpGlobalRegenerateCalls)
                    return "MapDrawLayer::Regenerate 调用点数=" + n + "，要求" + ExpGlobalRegenerateCalls +
                           "（全局层循环的再生成本体）；";
            }
            else
            {
                int n = CountFieldRead(body, "dirtyFlags", "Verse.Section");
                if (n != ExpDirtyFlagReads)
                    return "Section::dirtyFlags 读取数=" + n + "，要求" + ExpDirtyFlagReads +
                           "（首行早退判据 + 位与）；";
                n = CountFieldStore(body, "dirtyFlags", "Verse.Section");
                if (n != ExpDirtyFlagWrites)
                    return "Section::dirtyFlags 写次数=" + n + "，要求" + ExpDirtyFlagWrites +
                           "（**必须恰好一处且为无条件清零**；多了少了都可能让第二遍不是死代码）；";
                n = CountCall(body, "Overlaps", "Verse.CellRect");
                if (n != ExpOverlapsCalls)
                    return "CellRect::Overlaps 调用数=" + n + "，要求" + ExpOverlapsCalls + "；";
                n = CountCall(body, "get_CellRect", "Verse.Section");
                if (n != ExpCellRectCalls)
                    return "Section::get_CellRect 调用数=" + n + "，要求" + ExpCellRectCalls + "；";
            }
            return null;
        }

        private static string ResolveSurface()
        {
            Type tDrawer = AccessTools.TypeByName("Verse.MapDrawer");
            if (tDrawer == null) return "G1372 Verse.MapDrawer 类型缺失";
            FGlobalDirtyFlags = AccessTools.Field(tDrawer, "globalDirtyFlags");
            FGlobal = AccessTools.Field(tDrawer, "global");
            FSections = AccessTools.Field(tDrawer, "sections");
            if (FGlobalDirtyFlags == null) return "G1372 MapDrawer.globalDirtyFlags 字段缺失";
            if (FGlobal == null) return "G1372 MapDrawer.global 字段缺失";
            if (FSections == null) return "G1372 MapDrawer.sections 字段缺失";

            // ⚠ SectionCount / ViewRect 的 getter 是 **非公开**（实测 public=False），
            //   AccessTools.PropertyGetter 只会去找公开访问器 ⇒ 必须带 NonPublic 标志自己取。
            const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            PSectionCount = tDrawer.GetProperty("SectionCount", All);
            PViewRect = tDrawer.GetProperty("ViewRect", All);
            if (PSectionCount == null || PSectionCount.GetGetMethod(true) == null)
                return "G1372 MapDrawer.SectionCount 访问器缺失";
            if (PViewRect == null || PViewRect.GetGetMethod(true) == null)
                return "G1372 MapDrawer.ViewRect 访问器缺失";

            MethodInfo mGetSectionCount = PSectionCount.GetGetMethod(true);
            MethodInfo mGetViewRect = PViewRect.GetGetMethod(true);
            delSectionCount = (Func<MapDrawer, IntVec2>)Delegate.CreateDelegate(
                typeof(Func<MapDrawer, IntVec2>), mGetSectionCount);
            delViewRect = (Func<MapDrawer, CellRect>)Delegate.CreateDelegate(
                typeof(Func<MapDrawer, CellRect>), mGetViewRect);
            if (delSectionCount == null || delViewRect == null)
                return "G1372 访问器委托解析失败";

            // 字段面自检：三个字段必须真能读到、且类型与委托签名一致（读不到即 fail-closed）
            if (FGlobalDirtyFlags.FieldType != typeof(ulong)) return "G1372 globalDirtyFlags 字段类型异常";
            if (FGlobal.FieldType != typeof(List<MapDrawLayer>)) return "G1372 global 字段类型异常";
            if (!FSections.FieldType.IsArray || FSections.FieldType.GetArrayRank() != 2)
                return "G1372 sections 字段类型不是二维数组";
            if (FSections.FieldType.GetElementType().FullName != "Verse.Section")
                return "G1372 sections 字段元素类型不是 Verse.Section";
            if (PSectionCount.PropertyType != typeof(IntVec2)) return "G1372 SectionCount 属性类型异常";
            if (PViewRect.PropertyType != typeof(CellRect)) return "G1372 ViewRect 属性类型异常";
            return null;
        }

        // ── Prefix：逐条等价复刻全局层循环 + 第一遍，第二遍按实测守卫决定是否重放 ──
        
        //   本方法已停用，不作为 Harmony 补丁方法挂载，仅保留实现供参考。
        public static bool Retired_Prefix(object __instance)
        {
            try
            {
                if (FGlobalDirtyFlags == null) return true;
                MapDrawer self = (MapDrawer)__instance;

                
                ulong gdf = (ulong)FGlobalDirtyFlags.GetValue(self);
                if (gdf != 0)
                {
                    List<MapDrawLayer> g = GetGlobal(self);
                    int n = g.Count;
                    for (int i = 0; i < n; i++)
                    {
                        MapDrawLayer l = g[i];
                        if (l == null) continue;                  // 原版会在此 NRE；此处不额外制造异常源
                        l.Dirty = l.Dirty || ((gdf & l.relevantChangeTypes) != 0);
                        if (l.Dirty) l.Regenerate();
                    }
                }

                Section[,] secs = GetSections(self);
                if (secs == null) return true;                   // 非预期形状 ⇒ 交回原方法
                IntVec2 sc = delSectionCount(self);
                CellRect view = delViewRect(self);
                frames++;

                
                int ub0 = secs.GetUpperBound(0);
                int ub1 = secs.GetUpperBound(1);
                int lb0 = secs.GetLowerBound(0);
                // 第一遍的界与第二遍用的 SectionCount 是否一致 —— 一致时守卫可折进第一遍（零额外成本）
                bool rangesMatch = (lb0 == 0 && ub0 == sc.x - 1 &&
                                    secs.GetLowerBound(1) == 0 && ub1 == sc.z - 1);
                bool anyRebuilt = false, anyStillDirty = false;
                for (int i = lb0; i <= ub0; i++)
                {
                    int lb1 = secs.GetLowerBound(1);
                    for (int j = lb1; j <= ub1; j++)
                    {
                        Section s = secs[i, j];
                        if (s.TryUpdate(view)) anyRebuilt = true;
                        if (rangesMatch && s.dirtyFlags != 0) anyStillDirty = true;
                    }
                }

                if (anyRebuilt) { earlyRet++; return false; }   

                
                bool clean;
                if (rangesMatch) clean = !anyStillDirty;
                else { clean = GuardScan(secs, sc); guardSep++; }

                if (clean) { pass2Skipped++; return false; }     // 守卫实测全零 ⇒ 第二遍必空转

                for (int i = 0; i < sc.x; i++)
                    for (int j = 0; j < sc.z; j++)
                        if (secs[i, j].TryUpdate(view)) { pass2Run++; return false; }   
                pass2Run++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                if (faults == 1) Gate.Block(State, "G1372.前缀异常/" + Gate.Desc(e));
                return true;                                    // fail-open：放行原方法，成本复现
            }
        }

        // 构造期一次性字段的逐实例缓存（globalDirtyFlags 不缓存，见字段声明处注释）
        private static Section[,] GetSections(MapDrawer d)
        {
            if (!ReferenceEquals(d, lastDrawer))
            {
                lastDrawer = d;
                lastSections = (Section[,])FSections.GetValue(d);
                lastGlobal = (List<MapDrawLayer>)FGlobal.GetValue(d);
            }
            return lastSections;
        }

        private static List<MapDrawLayer> GetGlobal(MapDrawer d)
        {
            if (!ReferenceEquals(d, lastDrawer)) GetSections(d);
            return lastGlobal;
        }

        // 独立守卫：第一遍的界与 SectionCount 不一致时使用
        private static bool GuardScan(Section[,] secs, IntVec2 sc)
        {
            for (int i = 0; i < sc.x; i++)
                for (int j = 0; j < sc.z; j++)
                {
                    Section s = secs[i, j];
                    if (s == null || s.dirtyFlags != 0) return false;
                }
            return true;
        }

        public static void Clear() { frames = earlyRet = pass2Skipped = pass2Run = guardSep = faults = 0; }

        public static string Diagnostics()
        {
            return "G1372 进入=" + frames +
                "｜第一遍有重建即返=" + earlyRet +
                "｜第二遍跳过(守卫全零)=" + pass2Skipped +
                "｜第二遍忠实重放=" + pass2Run +
                "｜守卫独立扫描=" + guardSep +
                "｜故障=" + faults +
                "｜宿主指纹 UpdateFirst(" + UpdateCode + "/" + UpdateInstr + ") TryUpdate(" + TryUpdateCode + "/" + TryUpdateInstr + ")";
        }

        // ── IL 走步器（与 G1348 同形；含 ShortInlineR/InlineR 的正确步长）──────────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.ShortInlineR: o = 4; break;   
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;       
                case OperandType.InlineSwitch: o = 4; break;  // 4 + 4N（表内为头部长度）
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)((ushort)oc.Value & 0xFFFF)] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType && !mb.DeclaringType.IsGenericTypeDefinition) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod && !mb.IsGenericMethodDefinition) ma = mb.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0) { err = "步进表空洞 0x" + key.ToString("X4") + " @" + start; return false; }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(il, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || end > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)end - start;
                            break;
                        }
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != 方法体 " + il.Length; return false; }
            result = list;
            return true;
        }

        private static int CountCall(List<Ins> body, string methodName, string declaringTypeFullName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }

        // ⚠ 二维数组类型的 FullName 带 `[,]`（反射归一化后形如 `Verse.Section[*]`），
        //   **不是** `Verse.Section` ⇒ 不能按 DeclaringType.FullName 直接比。
        //   按 "Verse.Section" 直接比较会得到 0。
        //   正解：判定「声明类型是数组 && 元素类型是 Verse.Section && 是双索引 Get」。
        private static int CountSectionArrayGet(List<Ins> body)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodInfo got = c.operand as MethodInfo;
                if (got == null || got.Name != "Get") continue;
                ParameterInfo[] ps = got.GetParameters();
                if (ps.Length != 2) continue;
                if (ps[0].ParameterType != typeof(int) || ps[1].ParameterType != typeof(int)) continue;
                Type dt = got.DeclaringType;
                if (dt == null || !dt.IsArray || dt.GetArrayRank() != 2) continue;
                Type el = dt.GetElementType();
                if (el == null || el.FullName != "Verse.Section") continue;
                n++;
            }
            return n;
        }

        private static int CountProp(List<Ins> body, string getterName, string declaringTypeFullName)        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != getterName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountFieldRead(List<Ins> body, string fieldName, string declaringTypeFullName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Ldfld && c.opcode != OpCodes.Ldflda) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountFieldStore(List<Ins> body, string fieldName, string declaringTypeFullName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Stfld && c.opcode != OpCodes.Stsfld) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }
    }
}
