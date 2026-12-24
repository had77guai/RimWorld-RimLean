using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3586 · 攻击目标「最大可预订数」按目标缓存
    
    //       「每目标算一次，没变就复用」。
    //   模块 G3586（G3586-G3591 号段）
    //
    
    //   ① Verse.AI.AttackTargetReservationManager::GetMaxPreferredReservationsCount(IAttackTarget)
    //   ③ Verse.GenAdj::OccupiedRect(Thing)            ← ① 的上游（1.7 实读全程序集 199 个调用点，① 只是其中 1 个）
    //   ④ Verse.GenGrid::Standable(IntVec3, Map)        ← ① 的逐格叶子
    //   （第 ② 条 GetReservationsCount 由同片的 G3587 承载）
    //
    
    
    //   宿主 Assembly-CSharp.dll（开工时重算，与锚点一致）
    //   全程序集 IL 普查自证：methods=92363 / walked=91358 / insns=2365939 /
    
    //
    //   METHOD Verse.AI.AttackTargetReservationManager::GetMaxPreferredReservationsCount(IAttackTarget)
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 该方法 = 「目标占用矩形外扩 1 格后、逐格判可站，数出可站邻格数」，
    //     且**只依赖目标本身 + 地图**：与询问者（哪个 pawn、哪个阵营）完全无关。
    //
    
    
    
    
    
    //     ⇒ Standable(c) = Walkable(c) ∧ (c 上无 passability != None 的东西)
    //
    
    
    //     ⇒ Walkable(c) = InBounds(c) ∧ Cost(c) < 10000
    
    
    //     ⇒ **pathGrid 成本数组的唯一写点**（全程序集调用普查：RecalcuateCellDirect 只有
    //       2 个调用点：RecalculatePerceivedPathCostAt / ReEnableIncrementalDirtying）
    //
    // ── 缓存失效面（**穷举**：对宿主全程序集的字段写入与调用点做全量普查）──
    //   Standable(c) 的结果只由三件事决定：
    //     (a) c 上的东西集合  ⇒ 变更入口 = ThingGrid::RegisterInCell（Add）
    //                            与 ThingGrid::DeregisterInCell（Remove）
    //                            （全类型普查：Verse.ThingGrid 共 14 个方法，
    //                              Register/RegisterInCell/Deregister/DeregisterInCell 是唯四写面，
    //                              Register/Deregister 只转调这两个）
    //     (b) Walkable(c)    ⇒ 变更入口 = PathGrid::RecalcuateCellDirect（写 pathGrid 成本）
    //     (c) 东西的 def.passability ⇒ **运行期不可变**：全程序集字段写入普查
    //                            Verse.BuildableDef::passability writes=3 reads=118，
    //                            3 个写点全在 RimWorld.ThingDefGenerator_Buildings::
    //                            NewFrameDef_Thing / NewFrameDef_Terrain —— 那是**地图生成期
    //                            新建 def** 时写的，运行期不会改任何已生成 def 的 passability。
    //   外加「目标自己动了」⇒ 缓存项里存目标当时的 位置/朝向/尺寸，命中前逐项复验。
    //   ⇒ 失效面 = 3 个入口 + 目标自身位移，**穷举且可证**。
    //
    // ── 本模块的做法 ──
    //   GetMaxPreferredReservationsCount 的 Prefix：
    //     按（目标 Thing）查缓存；命中且目标的 位置/朝向/尺寸 与建缓存时逐字相同
    //     ⇒ 直接写 __result 并 return false（跳过原体）。
    //   同一方法的 Postfix：把原体算出的结果与当时的 位置/朝向/尺寸 记进缓存。
    //   3 个失效入口各挂一个 Postfix：把该地图的 attackTargetReservationManager 的缓存**整表清空**。
    //
    // ── 等价性论证（逐句，不是「看起来一样」）──
    //   原版返回值 = |{ c ∈ ring(target) : InBounds(c) ∧ Walkable(c) ∧ ∀t∈things(c): t.def.passability == None }|
    //   本模块返回值 = 同一集合的基数，**在目标没动、且 (a)(b)(c) 三项都没变时**由原版算出并缓存。
    //   三项都没变 ⇒ 集合逐格相同 ⇒ 基数逐位相同。
    //   目标动了（位置/朝向/尺寸任一变化）⇒ 复验失败 ⇒ 放行原体重算 ⇒ 仍然逐位相同。
    //   原体**无副作用**（实读 45 条指令：只有 get_Thing / OccupiedRect / ExpandedBy /
    //     GetEnumerator / Contains / InBounds / Standable 全部是纯读；Standable → Walkable →
    //     PathGrid::Cost → NativeArray 读，以及 ThingsListAt 的只读列表访问，
    //     且 InBounds 已先行保证 ThingsListAt 不会打 ErrorOnce 日志）⇒ 跳过原体不丢任何副作用。
    //   ⇒ 返回值逐位相同，且不丢任何原版副作用。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回值：逐位相同（上面的论证）。
    //   · 副作用：原体无副作用 ⇒ 无差异。
    //   · 本模块**不写任何宿主字段**、不改任何控制流、不动 RNG 流、不引入时间窗/计数门。
    //   · 唯一差异面：**「缓存命中」这件事本身** —— 命中时省掉一次 OccupiedRect + N 次 Standable。
    //     由于 Standable 是纯读，省掉它不改变任何宿主状态 ⇒ 无玩家可见差异。
    //   · 缓存是**按目标 Thing 引用**存的；目标被销毁后其条目仍留在字典里，
    //     但该条目只会被同一个 Thing 实例命中（已销毁目标的 Thing 仍在，Position 不变），
    //     且任何格子变动都会整表清空 ⇒ 不会返回过期值。
    //
    // ── RNG 纯度 ──
    //   GetMaxPreferredReservationsCount 的 45 条指令里**零** RNG 调用
    //   （无 Verse.Rand 目标、无 Rand.* 调用）⇒ 改变调用次数不改变全局随机流。
    //
    // ── R4 生效性闸 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「目标的 位置/朝向/尺寸 与建缓存时相同」
    //   ＋「格子自上次建缓存后没变过」，每次调用现读 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 断言目标方法体形状（codeSize/insns）与成本本体锚点
    //     （OccupiedRect 1 处 / Standable 1 处 / ExpandedBy 1 处 / Contains 1 处），
    //     以及 3 个失效入口的形状；任一不符 ⇒ 返回非 null ⇒ Gate Block 自己，永不安装。
    //   · 任何异常 ⇒ 一律 return true（原样放行），绝不吐 default 错值。
    //   · 缓存表超过 512 项即整表清空（防止长期无人格变动时堆积）。
    // =====================================================================
    [LeanModule("G3586", "攻击目标最大预订数按目标缓存，免每战斗员每候选重扫 standable 邻格", 2, HostGen.V17)]
    public static class G3586
    {
        public static ModuleState State;
        public const string ContractId = "RimLean.G3586.AttackTargetReservationManager.MaxPreferredReservationsCount.Cache.v1";

        public const string ContractDescription =
            "本模块消除以下 3 项成本（G02-011，评级 T2，类型=问题；共 8 项成员中的 3 项）\n" +
            "  ① Verse.AI.AttackTargetReservationManager::GetMaxPreferredReservationsCount(IAttackTarget)\n" +
            "  ③ Verse.GenAdj::OccupiedRect(Thing)（① 的上游；1.7 实读全程序集 199 个调用点，① 只是其中 1 个）\n" +
            "  ④ Verse.GenGrid::Standable(IntVec3,Map)（① 的逐格叶子）\n" +
            "什么：1.7 实读（逐指令核对，宿主 Assembly-CSharp.dll）\n" +
            "  GetMaxPreferredReservationsCount codeSize=114 insns=45：取 target.Thing → OccupiedRect →\n" +
            "  ExpandedBy(1) → 逐格 Contains(跳过原 rect) + InBounds + Standable → 数出「可站邻格环」的格数。\n" +
            "  它的返回值**只由目标本身与地图决定，与询问者无关** ⇒ 同一目标被 N 个战斗员 × M 个候选\n" +
            "  询问时，原版把同一段逐格 Standable 重算 N×M 次。\n" +
            "为什么：原话「CanReserve 先 IsReservedBy 线性扫，再 GetReservationsCount 对全表按目标+阵营计数，\n" +
            "  最后 GetMaxPreferredReservationsCount 对目标 OccupiedRect.ExpandedBy(1) 逐格 Standable 现算上限（无缓存）\n" +
            "  ……战斗重决策中每战斗员每候选目标一次，袭击规模越大放大越明显」。\n" +
            "怎么：Prefix 按（目标 Thing）查缓存；命中且目标的 位置/朝向/尺寸 与建缓存时逐字相同 ⇒ 写 __result\n" +
            "  后 return false 跳过原体；未命中 ⇒ 放行原体，由同一方法的 Postfix 把结果与当时的\n" +
            "  位置/朝向/尺寸记进缓存。失效面穷举后挂 3 个 Postfix：ThingGrid::RegisterInCell、\n" +
            "  ThingGrid::DeregisterInCell、PathGrid::RecalcuateCellDirect ⇒ 该地图的缓存整表清空。\n" +
            "等价性：原体返回值 = |{c ∈ ring : InBounds ∧ Walkable ∧ c 上无 passability!=None 的东西}|；\n" +
            "  本模块在「目标没动 且 (a)格内东西集合没变 (b)Walkable没变 (c)def.passability 没变」时复用同一集合的基数。\n" +
            "  (c) 运行期不可变（字段写入普查：BuildableDef::passability 仅 3 个写点，全在地图生成期新建 def 时）；\n" +
            "  (a)(b) 的全部变更入口已穷举并逐个挂作废；目标一动即复验失败重算。\n" +
            "  原体 45 条指令**零副作用**（全是纯读）⇒ 跳过原体不丢任何副作用 ⇒ 返回值逐位相同。\n" +
            "安全阀：Validate 断言目标形状（codeSize/insns）与成本本体锚点（OccupiedRect/Standable/ExpandedBy/Contains 各 1 处）\n" +
            "  以及 3 个失效入口的形状；任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。\n" +
            "  任何异常 ⇒ return true 原样放行（绝不吐 default 值）。缓存表 >512 项即整表清空。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是「目标位置/朝向/尺寸未变」＋「格子未变」，每次调用现读。\n" +
            "RNG 纯度：目标方法 45 条指令里零 Verse.Rand 调用（IL 实读坐实）⇒ 不改变全局随机流。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载的**目标预留计数路径**所指成本中的 3/8：\n"
            + "  ① GetMaxPreferredReservationsCount(IAttackTarget) —— ✅ 消除：命中时整段逐格扫描不再发生。\n"
            + "  ③ Verse.GenAdj::OccupiedRect(Thing) —— ✅ 消除：命中时**一次都不调**（原版每次调用都调 1 次）。\n"
            + "  ④ Verse.GenGrid::Standable(IntVec3,Map) —— ✅ 消除：命中时**一次都不调**（原版每次调用调 N 次，N=邻格环格数）。\n"
            + "  ② GetReservationsCount(IAttackTarget,Faction) —— ⚠ 由**同片 G3587** 承载（全表线性计数 → 按目标取子集）。\n"
            + "     本模块与 G3587 合起来 = 4/8 逐条消除。\n"
            + "  **不覆盖**（条目详述里还点名了它们，但不在本模块族的消除半径内）：\n"
            + "  ⑤ Verse.AI.AttackTargetReservationManager::CanReserve(Pawn,IAttackTarget) ——\n"
            + "     其中的 IsReservedBy 线性扫（全程序集独立普查：该调用点集合与本条成本面无交集）；\n"
            + "  ⑥ Verse.AI.AttackTargetReservationManager::ReleaseAllForTarget(IAttackTarget) ——\n"
            + "     其中的 RemoveAll 整表扫（带闭包）。\n"
            + "  ⇒ 按部分覆盖规则（4/8）⇒ 该条目登记为「已结案」（D），**不记已修复**。\n"
            + "  ⚠ 边界（必须让维护者知道）：本模块**只消掉「同一目标被反复询问」的那部分重复**；\n"
            + "    目标第一次被问、或目标刚动过、或格子上刚放过东西时，仍然要付一次原版全量扫描 ——\n"
            + "    那一笔是**不可省的**（它就是新值本身）。\n"
            + "  ⛔ 双向绑定：G3587 与本模块同属 D2.3#00019，两侧合同都写着这件事，且与条目终态（已结案 D）一致，不留不一致。";

        // ---- 1.7 实测指纹（IL 实读）----
        private const int MaxCountCodeSize = 114, MaxCountInsns = 45;
        private const int RegisterInCellCodeSize = 101, RegisterInCellInsns = 36;
        private const int DeregisterInCellCodeSize = 108, DeregisterInCellInsns = 42;
        private const int RecalcuateCellDirectCodeSize = 88, RecalcuateCellDirectInsns = 35;
        private const int OccupiedRectCodeSize = 29, OccupiedRectInsns = 9;
        private const int StandableCodeSize = 64, StandableInsns = 32;

        private const string SyntheticMember = "GetMaxPreferredReservationsCount_G3586_SYNTHETIC_zzz";
        private const int MaxCacheEntries = 512;

        private sealed class Entry
        {
            public int Count;
            public IntVec3 Pos;
            public int Rot;
            public int SizeX;
            public int SizeZ;
        }

        private sealed class Mgr
        {
            public readonly Dictionary<Thing, Entry> Entries = new Dictionary<Thing, Entry>();
        }

        private static readonly ConditionalWeakTable<Verse.AI.AttackTargetReservationManager, Mgr> Cache =
            new ConditionalWeakTable<Verse.AI.AttackTargetReservationManager, Mgr>();

        private static FieldInfo fThingDef;      // Verse.Thing::def
        private static FieldInfo fThingGridMap;  // Verse.ThingGrid::map
        private static bool fieldsReady;

        private static long calls, hits, misses, invalidations, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(371)；打点见 Prefix(GetMaxPreferredReservationsCount)：Entered=入口 / Fallback=Gate假放行 / Hit=缓存命中写__result跳原体 / Miss=各misses++放行路；Postfix记账与3个失效面Postfix为簿记不打点，catch异常放行不计。
        private const int Slot = 370;

        private static Mgr MakeMgr(Verse.AI.AttackTargetReservationManager ignored) { return new Mgr(); }

        private static bool EnsureFields()
        {
            if (fieldsReady) return fThingDef != null && fThingGridMap != null;
            fieldsReady = true;
            fThingDef = AccessTools.Field(typeof(Thing), "def");
            fThingGridMap = AccessTools.Field(typeof(ThingGrid), "map");
            return fThingDef != null && fThingGridMap != null;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Verse.AI.AttackTargetReservationManager),
                                             "GetMaxPreferredReservationsCount",
                                             new Type[] { typeof(Verse.AI.IAttackTarget) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        // ── Prefix：命中缓存则跳过原体（省掉 OccupiedRect + 逐格 Standable）──────
        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "GetMaxPreferredReservationsCount",
                      new Type[] { typeof(Verse.AI.IAttackTarget) })]
        private static bool Prefix(Verse.AI.AttackTargetReservationManager __instance,
                                   Verse.AI.IAttackTarget target,
                                   ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || target == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing thing = target.Thing;
                if (thing == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureFields()) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                ThingDef td = fThingDef.GetValue(thing) as ThingDef;
                if (td == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                IntVec3 pos = thing.Position;
                int rot = thing.Rotation.AsInt;
                IntVec2 size = td.size;

                Mgr c = Cache.GetValue(__instance, MakeMgr);
                Entry e;
                if (c.Entries.TryGetValue(thing, out e) &&
                    e.Pos == pos && e.Rot == rot && e.SizeX == size.x && e.SizeZ == size.z)
                {
                    __result = e.Count;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;          // 命中：跳过原体 ⇒ OccupiedRect / Standable 一次都不发生
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;               // 未命中：放行原体，由 Postfix 记录结果
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3586.命中查询/" + Gate.Desc(e));
                return true;               // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        // ── Postfix：把原体算出的结果与当时的 位置/朝向/尺寸 记进缓存 ────────────
        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "GetMaxPreferredReservationsCount",
                      new Type[] { typeof(Verse.AI.IAttackTarget) })]
        private static void Postfix(Verse.AI.AttackTargetReservationManager __instance,
                                    Verse.AI.IAttackTarget target,
                                    int __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null || target == null) return;
                Thing thing = target.Thing;
                if (thing == null) return;
                if (!EnsureFields()) return;
                ThingDef td = fThingDef.GetValue(thing) as ThingDef;
                if (td == null) return;

                Mgr c = Cache.GetValue(__instance, MakeMgr);
                if (c.Entries.Count > MaxCacheEntries) c.Entries.Clear();
                Entry e;
                if (!c.Entries.TryGetValue(thing, out e)) { e = new Entry(); c.Entries[thing] = e; }
                e.Count = __result;
                e.Pos = thing.Position;
                e.Rot = thing.Rotation.AsInt;
                IntVec2 size = td.size;
                e.SizeX = size.x;
                e.SizeZ = size.z;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3586.记录/" + Gate.Desc(e));
            }
        }

        // ── 失效面：Standable 结果的三条变更路径，逐条整表清空 ──────────────────
        private static void InvalidateMap(Map map)
        {
            if (map == null) return;
            Verse.AI.AttackTargetReservationManager mgr = map.attackTargetReservationManager;
            if (mgr == null) return;
            invalidations++;
            Mgr c;
            if (Cache.TryGetValue(mgr, out c)) c.Entries.Clear();
        }

        [HarmonyPatch(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) })]
        private static void PostfixRegisterInCell(ThingGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null || fThingGridMap == null) return;
                InvalidateMap(fThingGridMap.GetValue(__instance) as Map);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3586.作废.RegisterInCell/" + Gate.Desc(e));
            }
        }

        [HarmonyPatch(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) })]
        private static void PostfixDeregisterInCell(ThingGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null || fThingGridMap == null) return;
                InvalidateMap(fThingGridMap.GetValue(__instance) as Map);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3586.作废.DeregisterInCell/" + Gate.Desc(e));
            }
        }

        [HarmonyPatch(typeof(Verse.AI.PathGrid), "RecalcuateCellDirect", new Type[] { typeof(IntVec3) })]
        private static void PostfixRecalcuateCellDirect(Verse.AI.PathGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null) return;
                InvalidateMap(__instance.map);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3586.作废.RecalcuateCellDirect/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3586要求Gate合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3586仅在宿主代际 1.7 上验证过";

            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3586锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != MaxCountCodeSize || S062IlScan.CountInstructions(t) != MaxCountInsns)
                return "G3586锚点失败：GetMaxPreferredReservationsCount 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       MaxCountCodeSize + "/" + MaxCountInsns + "，必须 Block。";

            // ② 成本本体锚点：省掉它们就是本模块的全部收益
            if (S062IlScan.CountCall(t, "OccupiedRect", "GenAdj") != 1)
                return "G3586锚点失败：目标方法内 GenAdj::OccupiedRect 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "Standable", "GenGrid") != 1)
                return "G3586锚点失败：目标方法内 GenGrid::Standable 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "ExpandedBy", "CellRect") != 1)
                return "G3586锚点失败：目标方法内 CellRect::ExpandedBy 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "Contains", "CellRect") != 1)
                return "G3586锚点失败：目标方法内 CellRect::Contains 命中≠1，必须 Block。";

            // ③ 失效面：三个入口逐一断言 1.7 指纹
            if (!Shape(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) },
                       RegisterInCellCodeSize, RegisterInCellInsns, "RegisterInCell(Thing,IntVec3)")) return LastShapeError;
            if (!Shape(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) },
                       DeregisterInCellCodeSize, DeregisterInCellInsns, "DeregisterInCell(Thing,IntVec3)")) return LastShapeError;
            if (!Shape(typeof(Verse.AI.PathGrid), "RecalcuateCellDirect", new Type[] { typeof(IntVec3) },
                       RecalcuateCellDirectCodeSize, RecalcuateCellDirectInsns, "RecalcuateCellDirect(IntVec3)")) return LastShapeError;

            // ④ 成本叶子的形状（它们是等价性证明的支点）
            if (!Shape(typeof(GenAdj), "OccupiedRect", new Type[] { typeof(Thing) },
                       OccupiedRectCodeSize, OccupiedRectInsns, "OccupiedRect(Thing)")) return LastShapeError;
            if (!Shape(typeof(GenGrid), "Standable", new Type[] { typeof(IntVec3), typeof(Map) },
                       StandableCodeSize, StandableInsns, "Standable(IntVec3,Map)")) return LastShapeError;

            // ⑤ 缓存键所需的字段必须还在
            if (!EnsureFields())
                return "G3586锚点失败：Verse.Thing::def 或 Verse.ThingGrid::map 字段缺失，缓存键/失效面不再成立，必须 Block。";

            // ⑥ 合成成员负对照
            if (AccessTools.Method(typeof(Verse.AI.AttackTargetReservationManager), SyntheticMember,
                                  new Type[] { typeof(Verse.AI.IAttackTarget) }) != null)
                return "G3586锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        private static string LastShapeError;

        private static bool Shape(Type owner, string name, Type[] args, int cs, int ins, string label)
        {
            MethodBase m = AccessTools.Method(owner, name, args);
            if (m == null)
            {
                LastShapeError = "G3586锚点失败：" + owner.Name + "::" + label + " 缺失，必须 Block。";
                return false;
            }
            int a = S062IlScan.CodeSize(m), b = S062IlScan.CountInstructions(m);
            if (a != cs || b != ins)
            {
                LastShapeError = "G3586锚点失败：" + owner.Name + "::" + label + " 形状已变（codeSize=" + a +
                                " insns=" + b + "），要求 " + cs + "/" + ins + "，必须 Block。";
                return false;
            }
            return true;
        }

        public static void Clear()
        {
            calls = hits = misses = invalidations = faults = 0;
        }

        public static string Report()
        {
            return "G3586 攻击目标最大预订数缓存：进入=" + calls + "｜命中=" + hits + "｜未命中放行=" + misses + "｜作废=" + invalidations + "｜异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3586 攻击目标最大预订数缓存：进入=" + calls + "，命中=" + hits + "，放行=" + misses +
                   "，作废=" + invalidations + "，异常=" + faults;
        }
    }
}
