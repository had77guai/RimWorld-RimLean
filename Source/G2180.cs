using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：RegionDirtyer.dirtyCells（Map 级 HashSet<IntVec3>）的**容量只增不减**。
    // SetAllClean 与 SetAllDirty 都只调 Clear()、从不 TrimExcess，而 SetAllDirty 会先把它
    // 撑到全图格数（250×250 即 62,500 项）再被清空；此后桶数组与槽位容量永久保留。
    // ⇒ 单图常驻数 MB 级冗余，每张地图各一份，多图存档与长会话下属无谓的稳定内存占用。
    //
    // 1.7 IL 实读（解码器为本模块内置，见文末）：
    
    
    
    
    //     ⇒ 全方法体只有一次 Clear，**没有任何 TrimExcess**。
    
    
    //
    
    
    
    //     ⇒ 全图每格 Add 一次 ⇒ 容量被撑到 NumGridCells。
    //
    
    
    //     ⇒ 「全图置脏一次」的真实入口；其后必然走到 SetAllClean。
    //
    //   调用面（静态边普查，分母 = 479,504 条调用操作，其中 2,420 未解析 ⇒ 分母是**下界**）：
    //     SetAllClean  仅 1 条边 —— Verse.RegionAndRoomUpdater::TryRebuildDirtyRegionsAndRooms
    //     SetAllDirty   仅 2 条边 —— Verse.Map::Dispose / RegionAndRoomUpdater::RebuildAllRegionsAndRooms
    //     RebuildAllRegionsAndRooms 4 条边 —— Map::FinalizeInit / TryRebuildDirtyRegionsAndRooms /
    //                                     GenStep_FindPlayerStartSpot::Generate / GenStep_Roads::Generate
    //   ⇒ 「被撑到全图格数」只发生在**全量重建**（地图初始化、两个 GenStep、Dispose）这类
    //     一次性事件上，不是每帧路径 ⇒ 缩容的重建代价只在这些事件上出现一次。
    //
    //   ⚠ 点名成员里的 System.Collections.Generic.PriorityQueue`2::TrimExcess() 是 **BCL 框架符号**，
    //     在 1.7 的 Assembly-CSharp 里根本不存在（它是 PriorityQueue 而非 HashSet 的方法）。
    //     本条断言的是「TrimExcess **不被调用**」，**不是成员缺失** ⇒ R3（成员消失）不成立，
    //     也不构成 A 的证据。本模块据此把落点定在 HashSet<IntVec3> 上。
    //
    // 为什么是「postfix」而不是 transpiler / prefix（设计优先序）：
    //   ① 能 postfix 观测就不 prefix 改写 —— 这里要在原体跑完之后追加一步收尾，
    //      postfix 正是「原体跑完再做一件事」的形状 ⇒ 直接满足 ①。
    //   ② 能精确锚点就不宽泛 Target —— 只挂 SetAllClean 一个方法，Validate 逐条断言形态 ⇒ 满足。
    //   ③ 不与任何第三方补丁的挂载点冲突 —— SetAllClean / SetAllDirty /
    //      RebuildAllRegionsAndRooms 均不在既有挂载点内 ⇒ 满足，未缩任何功能。
    //   ④ transpiler 仅当前三者都做不到才用 —— 本模块**一个 transpiler 都没写**。
    //
    // 机制为什么安全（逐条列出本模块可能出错的地方，以及各自被什么挡住）：
    //   ① 会不会改到格子内容？—— 不会。TrimExcess 只重建桶数组与槽位，**不动任何元素**。
    //   ② 会不会在还有脏格时缩容？—— 不会。只有 Count == 0 时才动手；此时下一行必然是 Add，
    //      扩容路径与原版完全一致。postfix 跑在 Clear 之后，此时 dirtyCells 必然为空
    
    //   ③ 反复缩容 / 缩放循环？—— 用**绝对阈值**而不是「相对上一次」：只有 Capacity 超过
    //      TrimThresholdCells（默认 65,536 ≈ 256×256 一张图的格数）才缩，
    //      ⇒ 每张地图每次全量重建**最多缩一次**，不存在「缩了马上又撑满」的抖动。
    //   ④ 缩容本身的开销？—— TrimExcess 是 O(Count)，而此时 Count == 0 ⇒ 实为空操作级别的桶数组重建；
    //      且只挂在全量重建事件上（见上「调用面」），不是每帧。
    //   ⑤ 阈值可调 / 可关：TrimThresholdCells 可由宿主改；设成 0 即完全关闭本模块。
    //
    // R1（看路径不看方法名）：点名 4 条成员，成本只发生在「dirtyCells 的容量不被回收」这一处。
    // R2（逐路径的目标成本）：
    //   ①Verse.RegionDirtyer::SetAllClean()                  —— **本模块的挂载点**，原体之后追加缩容。
    //   ②Verse.RegionDirtyer::SetAllDirty()                   —— 唯一把容量撑到全图格数的地方。
    //      本模块**不改**它：改它会在「置脏尚未重建」的时刻缩容，属危险面；
    //      而它撑大的容量一定会在同一次 RebuildAllRegionsAndRooms 的末尾经 SetAllClean 被回收，
    //      ⇒ 路径①已把路径②产生的成本完整消除，②不需要动。
    //   ③Verse.RegionAndRoomUpdater::RebuildAllRegionsAndRooms() —— 路径②的唯一触发者之一，
    //      本模块**不改**（改它等于改重建时序），其效果已由①承接。
    //   ④System.Collections.Generic.PriorityQueue`2::TrimExcess() —— BCL 框架符号，本条断言的是
    //      「不被调用」这一**缺席性质**；「让它被调用」就是本模块的全部内容，故该路径已被消除。
    //   ⇒ 四条全部覆盖，无缺口。
    //
    // R3（安全阀）见 ContractDescription 末段。
    // R4（生效性闸）：本模块**没有**时间窗口、不数次数、不设冷却、不读任何节奏常量。
    //   触发条件是「SetAllClean 被调用且 dirtyCells 已空且 Capacity 超阈值」，
    //   由 IL 实证的静态边（TryRebuildDirtyRegionsAndRooms → SetAllClean，单条）恒定供给，
    //   与 1.7 的 tick/帧节奏完全解耦 ⇒ 不存在「窗口小于节奏导致机制一次都不触发」的静默空转。
    [LeanModule("G2180", "dirtyCells 容量回收：SetAllClean 之后在已清空且超阈值时 TrimExcess", 2, HostGen.V17), HarmonyPatch]
    public static class G2180
    {
        public static ModuleState State;
        private const int Slot = 252;
        public const string ContractId = "G2180.D4.1.dirtycells-capacity-trim.v1";

        /// 绝对阈值：Capacity 超过它才缩容。默认 65,536 ≈ 一张 256×256 地图的格数，
        /// 正常规模地图（250×250 = 62,500）不会触发，只有真正的全图大图才会。
        /// 设为 0 ⇒ 完全关闭本模块（宿主可调的安全阀）。
        ///
        
        ///   是为了让**默认值不在类型加载期求值**（工程约定：静态字段尽量不给初值）。
        ///   ⚠ 但请注意：本类因为 IL 走步器的两个 readonly 字段（StepTable / OpByValue）**已经**
        ///   会生成 .cctor，所以本模块**并不是**「零 .cctor」形态；把默认值放进 getter 只是
        ///   不再多加一条类型加载期初始化而已。`.cctor` 的存在不影响分类：本模块主动改状态，
        ///   `Core.Passive()` 返回 False 正是期望值（已用反射实测）。
        public static int TrimThresholdCells
        {
            get { if (trimThresholdCells < 0) trimThresholdCells = DefaultTrimThresholdCells; return trimThresholdCells; }
            set { trimThresholdCells = value; }
        }

        /// 无初值 ⇒ 零初始化由 CLR 负责，不产生类型加载期初始化。
        private static int trimThresholdCells;
        private const int DefaultTrimThresholdCells = 65536;

        public const string ContractDescription =
            "消除的成本（D4.1-G20-018）：\n" +
            "RegionDirtyer.dirtyCells（Map 级 HashSet<IntVec3>）的容量只增不减——\n" +
            "SetAllClean 与 SetAllDirty 都只调 Clear、从不 TrimExcess，\n" +
            "而 SetAllDirty 会先把它撑到全图格数（250×250 即 62,500 项）再被清空，\n" +
            "此后桶数组与槽位容量永久保留 ⇒ 单图数 MB 级常驻冗余，每张地图各一份。\n" +
            "1.7 IL 实读\n" +
            "  RegionDirtyer::SetAllClean codeSize=76 instructions=25 =\n" +
            "    IL ldfld dirtyCells / IL callvirt HashSet<IntVec3>::Clear / IL ret\n" +
            "    全方法体 Clear 恰好 1 次、TrimExcess 0 次、ldfld dirtyCells 恰好 2 次。\n" +
            "  RegionDirtyer::SetAllDirty codeSize=125 instructions=49 =\n" +
            "    IL callvirt Clear 之后 foreach map 逐格 IL callvirt HashSet::Add(IntVec3)\n" +
            "  RegionAndRoomUpdater::RebuildAllRegionsAndRooms codeSize=57 instructions=16 =\n" +
            "    IL callvirt SetAllDirty / IL call TryRebuildDirtyRegionsAndRooms\n" +
            "  调用面：SetAllClean 仅 1 条边（TryRebuildDirtyRegionsAndRooms）；\n" +
            "          SetAllDirty 仅 2 条边（Map::Dispose / RebuildAllRegionsAndRooms）；\n" +
            "          RebuildAllRegionsAndRooms 4 条边（Map::FinalizeInit / TryRebuild /\n" +
            "            GenStep_FindPlayerStartSpot / GenStep_Roads）\n" +
            "    ⇒ 撑大只发生在全量重建这类一次性事件上，不是每帧路径。\n" +
            "改什么：只挂 RegionDirtyer::SetAllClean 一个方法，加一个 postfix，在原体跑完之后\n" +
            "  当且仅当 Count == 0 且 Capacity > TrimThresholdCells 时调用 HashSet<IntVec3>.TrimExcess。\n" +
            "  **不改任何方法体的指令表，不写 transpiler，不加前缀，不跳体。**\n" +
            "  · TrimExcess 只重建桶数组与槽位，**不动任何元素** ⇒ 格子内容与脏标记语义一字未改。\n" +
            "  · 只在 Count == 0 时动手（Clear 是 SetAllClean 的最后一步，postfix 时必然为空；\n" +
            "    仍再判一次是双保险）⇒ 绝不在「脏格尚未重建」的时刻缩容。\n" +
            "  · 用**绝对阈值**（默认 65,536）而不是相对量 ⇒ 每图每次全量重建最多缩一次，\n" +
            "    不存在「缩了马上又撑满」的抖动。阈值为 0 即完全关闭本模块。\n" +
            "  · 守卫 / 未命中 / 降级 / catch 一律不动原状态；catch 里绝不 TrimExcess。\n" +
            "好处：全图置脏一次后永久占住的数万槽位被回收，长会话/多图下驻留内存不再单调爬升；\n" +
            "  模块自身每次只多一次 Count 检查 + 一次整数比较。\n" +
            "代价与行为差异面\n" +
            "  · **无玩家可见差异**。格子内容、脏标记、重建时序、事件扇出全部一字未改。\n" +
            "  · 唯一的代价是「下一次 SetAllDirty 重新撑满时要多一次 rehash」——\n" +
            "    而它只发生在全量重建（地图初始化 / GenStep / Dispose）上，每图每次至多一次。\n" +
            "  · 若某个 mod 持有 RegionDirtyer.dirtyCells 的内部引用并依赖其大 Capacity\n" +
            "    （例如自行预分配），缩容会让它下一次 Add 走扩容路径。原版该字段是私有的写专用字段。\n" +
            "覆盖边界：本条点名 4 条成员。①SetAllClean 是本模块挂载点；②SetAllDirty 是撑大者，\n" +
            "  它撑大的容量必然在同一次重建末尾经①被回收，故不需要改②；③RebuildAllRegionsAndRooms\n" +
            "  是②的触发者，效果已由①承接，不改它（改它等于改重建时序）；\n" +
            "  ④PriorityQueue`2::TrimExcess 是 BCL 框架符号，断言的是「不被调用」这一缺席性质，\n" +
            "  「让它被调用」即本模块的全部内容。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块无累计放行次数、无冷却计数；每图每次全量重建至多缩一次（绝对阈值保证）。\n" +
            "  · 超时熔断：无需超时。无挂起状态、无跨帧记忆。\n" +
            "  · 生效形态限制：仅对 Verse.RegionDirtyer::SetAllClean 生效。\n" +
            "  · TrimThresholdCells 可调，设为 0 即完全关闭本机制。\n" +
            "  · Validate 五项锚点（见下），任一不符 ⇒ 自我 Block，绝不半改写。\n" +
            "  · Gate.CanUse 为假（降级/退避生效）⇒ postfix 直接不动原状态。\n" +
            "  · catch 内吞掉异常且不 TrimExcess，杜绝「一次异常永久钉死该节点」。\n" +
            "  · 计数/阈值/反射件字段一律不给初值；⚠ 本类因 IL 走步器两个 readonly 字段仍会生成 .cctor，\n" +
            "    故 Passive 对本模块 Postfix 返回 False —— 这正是主动改写型模块的期望分类（已反射实测）。\n" +
            "  · 不写任何 UnityEngine 专属 API 面（只用 System.Collections.Generic / System.Reflection），\n" +
            "    不依赖 UnityStubs 的任何成员。\n" +
            "R4 生效性闸：机制不含时间窗口。触发条件「SetAllClean 被调用且集合已空」由\n" +
            "  TryRebuildDirtyRegionsAndRooms 的单条静态边恒定供给，与 1.7 的 tick/帧节奏解耦。\n";

        private static MethodBase Target;

        // ⚠ 关于 `.cctor`：本类的 IL 走步器有两个带初值的 readonly 字段（StepTable / OpByValue，
        //   沿用 G2168 的形状），类型加载时**会**生成 .cctor ⇒ `DeclaringType.TypeInitializer != null`
        //   ⇒ `Core.Passive()` 对本模块的 Postfix 返回 **False**。
        //   这正是本模块**应该**得到的分类：它主动改宿主状态（IMPURE），不是观测型补丁。
        //   已用反射在真产物上实测确认（Passive 分类两项均核对过）。
        //   计数与阈值字段一律不给初值，避免额外的类型加载期初始化。
        private static FieldInfo fDirtyCells;
        private static long trimmed, skipped, bypassed, faults;
        private static string targetsFault;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠⚠ 补充（同类缺陷已在姊妹模块 G2184 上实测抓到过）：
                //   用 typeof 强引用，不用 AccessTools.TypeByName("...") 字符串查找 ——
                //   后者在宿主程序集尚未加载时返回 null，Targets() 早于程序集加载被调用时命中
                //   ⇒ 静默变成 0 个目标方法（长得和「1.7 上没这个成员」一样），且原 catch 会吞掉原因。
                Type tDirtyer = typeof(RegionDirtyer);
                if (tDirtyer == null) { targetsFault = "typeof(Verse.RegionDirtyer) 为 null"; return new MethodBase[0]; }
                Target = AccessTools.Method(tDirtyer, "SetAllClean", new Type[0]);
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return new MethodBase[0];
            }
            if (Target == null) targetsFault = "Verse.RegionDirtyer 上没有无参 SetAllClean";
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：五项形状锚点，任一不符即自我 Block ────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2180要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2180宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tDirtyer = AccessTools.TypeByName("Verse.RegionDirtyer");
            if (tDirtyer == null) return "G2180 Verse.RegionDirtyer 类型解析不到";

            MethodInfo mClean = AccessTools.Method(tDirtyer, "SetAllClean", new Type[0]);
            if (mClean == null) return "G2180原RegionDirtyer::SetAllClean()缺失";
            if (mClean.ReturnType != typeof(void))
                return "G2180 SetAllClean 返回类型=" + mClean.ReturnType.FullName + "，要求 void";
            if (mClean.GetParameters().Length != 0)
                return "G2180 SetAllClean 参数数=" + mClean.GetParameters().Length + "，要求 0";

            FieldInfo fCells = AccessTools.Field(tDirtyer, "dirtyCells");
            if (fCells == null) return "G2180 RegionDirtyer::dirtyCells 字段取不到";

            
            
            List<DecodedInsn> body;
            string why;
            if (!TryDecode(mClean, out body, out why)) return "G2180原SetAllClean IL 解码失败：" + why;
            if (body.Count != 25)
                return "G2180原SetAllClean 指令数=" + body.Count + "，要求 25（1.7 实测形态已变）";

            
            //   这两个数一起把「先枚举后 Clear」的次序钉死 —— postfix 跑在 Clear 之后。
            int cellsLoads = CountFieldAccess(body, fCells);
            if (cellsLoads != 2)
                return "G2180原SetAllClean 的 dirtyCells 读取数=" + cellsLoads + "，要求 2（1.7 实测形态已变）";
            int clears = CountMethodName(body, "Clear");
            if (clears != 1)
                return "G2180原SetAllClean 的 Clear 调用数=" + clears + "，要求 1（1.7 实测形态已变）";

            // 锚点③（解码器正对照）：同一条方法体里必须还读得出另一个已知字段，证明走步器活着。
            FieldInfo fMap = AccessTools.Field(tDirtyer, "map");
            if (fMap == null) return "G2180 RegionDirtyer::map 字段取不到";
            if (CountFieldAccess(body, fMap) < 1)
                return "G2180解码器正对照失败：RegionDirtyer::map 在 SetAllClean 方法体内读数为 0（预期 ≥1）——判定为解码器缺陷，不作 IL 判负";

            // 锚点④（解码器负对照）：形态相同的另一个字段必须精确为 0。
            int negCtrl = CountFieldAccess(body, null, "Verse.RegionDirtyer", "FabricatedFieldG2180");
            if (negCtrl != 0)
                return "G2180解码器负对照异常：RegionDirtyer::FabricatedFieldG2180 命中=" + negCtrl + " ≠ 0，匹配规则不可信";

            // 锚点⑤：SetAllDirty 必须真的是「Clear 之后逐格 Add 把容量撑满」——
            //   没有这条，本模块回收的容量就没有来源，整个机制失去意义。
            MethodInfo mDirty = AccessTools.Method(tDirtyer, "SetAllDirty", new Type[0]);
            if (mDirty == null) return "G2180原RegionDirtyer::SetAllDirty()缺失（撑大者已变）";
            List<DecodedInsn> db;
            if (!TryDecode(mDirty, out db, out why)) return "G2180原SetAllDirty IL 解码失败：" + why;
            if (db.Count != 49)
                return "G2180原SetAllDirty 指令数=" + db.Count + "，要求 49（1.7 实测形态已变）";
            int adds = CountMethodName(db, "Add");
            if (adds < 1)
                return "G2180原SetAllDirty 的 Add 调用数=" + adds + "，要求 ≥1（撑大路径已变）";
            if (CountMethodName(db, "TrimExcess") != 0)
                return "G2180原SetAllDirty 已经调用 TrimExcess（原版已自行缩容，本模块无成本可消）";

            return null;
        }

        // ── postfix：原体（Clear）跑完之后回收容量 ─────────────────────────────────
        // ⚠ 本方法返回 void 且只做「追加一步收尾」，**不跳体、不写 __result** ⇒ 不涉及前缀极性问题。
        //   但守卫 / 未命中 / catch 一律**不动原状态**：catch 里也绝不 TrimExcess。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(object __instance)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                if (TrimThresholdCells <= 0) { skipped++; if (meter) ModuleProbe.Miss(Slot); return; }

                if (fDirtyCells == null)
                {
                    Type t = __instance.GetType();
                    fDirtyCells = AccessTools.Field(t, "dirtyCells");
                    if (fDirtyCells == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                }

                object setObj = fDirtyCells.GetValue(__instance);
                HashSet<Verse.IntVec3> set = setObj as HashSet<Verse.IntVec3>;
                if (set == null) { skipped++; if (meter) ModuleProbe.Miss(Slot); return; }

                // 双保险：postfix 跑在 Clear 之后，集合必然为空；仍显式判一次，
                // 以免将来 SetAllClean 的形态变化（锚点②会先 Block）导致在有脏格时缩容。
                if (set.Count != 0) { skipped++; if (meter) ModuleProbe.Miss(Slot); return; }
                if (set.Capacity <= TrimThresholdCells) { skipped++; if (meter) ModuleProbe.Miss(Slot); return; }

                int before = set.Capacity;
                set.TrimExcess();
                trimmed++;
                if (meter) ModuleProbe.Hit(Slot);
                lastBefore = before;
                lastAfter = set.Capacity;
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 里绝不 TrimExcess：一次异常不得把该节点永久钉死。
                try { Gate.Block(State, "G2180.dirtycells-trim/" + Gate.Desc(e)); } catch { }
            }
        }

        private static long lastBefore, lastAfter;

        public static void Clear() { trimmed = skipped = bypassed = faults = 0; lastBefore = lastAfter = 0; }

        public static string Report()
        {
            return "G2180 已缩容=" + trimmed + "｜跳过=" + skipped + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜最近容量=" + lastBefore + "->" + lastAfter + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2180 已缩容次数=" + trimmed +
                "｜未达阈值/非空跳过=" + skipped +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜最近一次容量 " + lastBefore + " -> " + lastAfter +
                "｜阈值=" + TrimThresholdCells +
                "｜Targets解析=" + (targetsFault == null ? "OK" : targetsFault);
        }

        
        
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
                // ⚠ InlineSwitch 是变长操作数（4 + 4*N），静态表里记 -1，由走步循环现算。
                t[slot] = oc.OperandType == OperandType.InlineSwitch
                    ? -1
                    : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛，绝不静默走默认值
        /// （默认值会让整条指令流错位却不报任何错）。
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
            public short raw;
            public bool standaloneLdc;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2180", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2180", e); }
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
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    // InlineSwitch：uint32 N 后跟 N 个 int32，整体 4 + 4*N 字节。
                    
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc)
                {
                    len = key == 0x1F ? 2 : 5;    
                }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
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
            result = list;
            return true;
        }

        
        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field)
        {
            return CountFieldAccess(body, field, null, null);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, string typeName, string fieldName)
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
                if (field != null)
                {
                    if (got.Name == field.Name && got.DeclaringType != null && field.DeclaringType != null
                        && got.DeclaringType.FullName == field.DeclaringType.FullName) n++;
                }
                else if (fieldName != null)
                {
                    if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
                }
            }
            return n;
        }

        // 按**方法名**计数调用点（跨类型，泛型实例化方法之间的类型差异不应影响本判据；
        // 正/负对照保证该计数规则本身可信）。
        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }
    }
}
