using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「DeepResourceGrid.ThingDefAt 每次查询走 DefDatabase.GetByShortHash 字典反查而非缓存 def 引用」
    //
    // 合同首句（逐字，禁写「预计提升 X%」）：
    
    //   DefDatabase.GetByShortHash 字典反查』成本面。
    //
    // ── 1.7 宿主现场（只读 IL 实读；Assembly-CSharp.dll 1.7，2026-11-14）──
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 宿主语义 = 「哈希 + 字典查找」；**未命中不抛异常，返回 null**（本模块的 null 语义据此逐字复刻）。
    //
    
    
    
    //     （GetCellBool 路径上的 IndexToCell→CountAt→CellToIndex 往返已由 G2237 模块并成一次直取，
    
    //
    // ── 全程序集字段实读（defGrid / countGrid 的全部触达面）──
    //   defGrid 只被 5 个方法触碰：.ctor（建表）/ ThingDefAt（读）/ SetAt（读+写）/
    //     <ExposeData>b__10_0（读）/ <ExposeData>b__10_1（写，读档回填）。
    //   ⇒ 写侧只有 SetAt 与读档 lambda；本模块不读档 lambda 下手（见「不得改变项」）。
    //   ThingDefAt 的调用者实测 4 个：DeepResourceGrid::GetCellExtraColor（overlay 重绘热路径）、
    //     DeepResourceGrid::RenderMouseAttachments（每帧鼠标绘制）、DeepDrillUtility::GetNextResource、
    //     LudeonTK.EditWindow_DebugInspector::CurrentDebugString。
    //   SetAt 的调用者实测 2 个：CompDeepDrill::TryProducePortion、CompDeepScanner::DoFind（资源被发现时写入，频率极低）。
    //
    // ── 消除手段 ──
    //   把「每次查询一次 Dictionary<ushort,ThingDef>.TryGetValue」换成「每次查询一次数组直读」：
    //     静态 memo 表 s_def[65536]（ushort 全空间直寻）+ s_ready[65536]（是否已解析标记）。
    //   · 首次遇到某 shortHash：走**宿主原路** DefDatabase<ThingDef>.GetByShortHash(h)，
    //     把返回值（含 null）原样记入 memo 表 ⇒ 语义与宿主逐字一致（含「未命中返回 null」）。
    //   · 之后每次查询：一次 s_ready[h] 判 + 一次 s_def[h] 取 ⇒ O(1) 数组直读，**不再触碰宿主字典**。
    //   · memo 表失效闸：每次解析前比对 DefDatabase<ThingDef>.DefCount 与上次读数；不等 ⇒ 整表作废。
    //     defsByShortHash 是 InitOnly 字典且 def 新增/删除必改 DefCount ⇒ 哈希冲突下的映射变化被这一闸完整覆盖。
    //   · 写点预热：DeepResourceGrid::SetAt 后缀把该 def 的 shortHash 提前解析进 memo 表
    //     ⇒ 首次解析被前移到写点（写点在关键路径之外），读侧自此不再触碰宿主字典。
    //
    // ── 不得改变项 ──
    //   (1) ThingDefAt 的返回值与宿主逐字相同（含「哈希未命中 ⇒ null」）；
    //   (2) defGrid / countGrid / map / drawer 四个宿主字段一字不改；
    //   (3) 读侧不写任何宿主状态（只读本模块自有 memo 表）；
    //   (4) SetAt 的写侧行为一字不改（后缀只读 def.shortHash，不写宿主任何字段）；
    //   (5) 读档路径（<ExposeData>b__10_1 直写 defGrid）不挂任何补丁 ⇒ memo 表按 DefCount 闸与
    //       「按 shortHash 解析」两条规则自愈，不需要读档失效钩子。
    //
    // ── 残留差异面（behavior_risk = LOW，如实登记）──
    //   (a) memo 表常驻 65536×(8+1) ≈ 576 KB（进程级，首次查询时惰性分配，一次）。
    //   (b) 若某 def 在本进程运行期被新注册/删除且其 shortHash 与已缓存键冲突，
    //       DefCount 闸会作废整表并按新字典重建 ⇒ 不会出现陈旧映射。
    //   (c) 本模块挂 Verse.DeepResourceGrid::SetAt（与 G7003 模块挂载同一方法）⇒ 须 Core.cs 共存豁免（见 report）。
    //   (d) coreclr JIT 下 transpiler 的运行期行为无人验证 ⇒ 运行期生效须由真加载器实际加载验证。
    // =====================================================================
    [LeanModule("G7009", "DeepResourceGrid.ThingDefAt 字典反查消除（shortHash→def 静态 memo 表直寻，每 shortHash 只解析一次）", 2, HostGen.V17)]
    public static class G7009
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(416)，打点见 ResolveDef（Transpiler 替换体；ResolveDef 内无 Gate 守卫 ⇒ Fallback 不适用；Probe.S2SlotsReady 门控）。
        private const int Slot = 415;
        public const string ContractId = "G7009.D1.5.00051.deepresource-thingdefat-shorthash-memo.v1";

        public const string ContractDescription =
            "本模块消除『DeepResourceGrid.ThingDefAt 每次查询走 DefDatabase.GetByShortHash 字典反查』成本面。\n" +
            "How：把每次查询一次的 Dictionary<ushort,ThingDef>.TryGetValue 换成一次数组直读——\n" +
            "  静态 memo 表（65536 项 shortHash→ThingDef 直寻 + 已解析标记）；首次遇到某 shortHash 时走**宿主原路**\n" +
            "  DefDatabase<ThingDef>.GetByShortHash，并把返回值（含 null）原样记入 ⇒ 语义与宿主逐字一致\n" +
            "  （宿主 TryGetValue 未命中走 initobj 返回 default ⇒ 引用型即 null，本模块逐字复刻该 null 语义）。\n" +
            "  memo 表失效闸：每次解析前比对 DefDatabase<ThingDef>.DefCount，不等即整表作废\n" +
            "  （defsByShortHash 是 InitOnly 字典，def 新增/删除必改 DefCount ⇒ 哈希冲突下的映射变化被完整覆盖）。\n" +
            "  写点预热：DeepResourceGrid::SetAt 后缀把该 def 的 shortHash 提前解析进 memo 表\n" +
            "  （SetAt 的调用者实测仅 CompDeepDrill::TryProducePortion / CompDeepScanner::DoFind，频率极低）\n" +
            "  ⇒ 首次解析前移到写点，读侧自此不再触碰宿主字典。\n" +
            "Why 等价：memo 表存的正是宿主 GetByShortHash 那一次调用的原样返回值\n" +
            "  ⇒ 对同一（DefDatabase 状态, shortHash）逐字相同；DefCount 闸保证 DefDatabase 状态变化时不会读到陈旧映射。\n" +
            "不得改变：ThingDefAt 返回值（含未命中⇒null）、defGrid/countGrid/map/drawer 四字段、读侧不写宿主状态、\n" +
            "  SetAt 写侧行为（后缀只读 def.shortHash）、读档路径不挂任何补丁。\n" +
            "残留差异（behavior_risk = LOW）：memo 表常驻约 576 KB（进程级，首次查询惰性分配一次）；\n" +
            "  运行期 def 增删由 DefCount 闸整表作废覆盖；与 G7003 模块同挂 DeepResourceGrid::SetAt ⇒ 须共存豁免；\n" +
            "  JIT 未实机验证。\n" +
            "边界： D1.5 施工分片-A2 的产物；未编译、未部署、未入账（编译与四道验证由上层统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00051（= DD23）—— 覆盖范围：\n" +
            "  成本本体 = Verse.DeepResourceGrid::ThingDefAt(IntVec3) 体内对\n" +
            "  DefDatabase<ThingDef>::GetByShortHash(uint16) 的**每次查询一次**调用\n" +
            "  （ThingDefAt codeSize=30 / insns=10；GetByShortHash codeSize=27 / insns=11）。\n" +
            "  消除：该调用在读侧**归零**（改为一次 memo 表数组直读）⇒ 字典查找面由「每格每帧」降为「每 shortHash 一次」。\n" +
            "【点名方法第 2 个 · 不作为改写目标的依据】Verse.DeepResourceGrid::CountAt(IntVec3)（codeSize=25 / insns=9）：\n" +
            "  体内只有 countGrid 的一次 ldelem.u2 直读，**无任何字典/哈希反查** ⇒ 该方法本身不承载本条目点名的成本；\n" +
            "  且 GetCellBool 路径上的 IndexToCell→CountAt→CellToIndex 往返已由 G2237 模块并成一次直取\n" +
            "  （G2237 的锚点⑦ 即以 CountAt codeSize==25 作配套锚点）⇒ 本模块不把 CountAt 列为改写目标。";

        public const string BehaviorRisk = "LOW";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsThingDefAt = 30;
        private const int InsThingDefAt = 10;
        private const int CsSetAt = 168;
        private const int InsSetAt = 70;
        private const int CsGetByShortHash = 27;
        private const int InsGetByShortHash = 11;
        private const string SyntheticMember = "ThingDefAt_G7009_SYNTHETIC_zzz";

        private static MethodInfo mThingDefAt, mSetAt, mGetByShortHash, miResolveDef;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long hits, misses, warms, invalidations, rewrites, faults;

        // ── memo 表（ushort 全空间直寻；惰性分配，进程级一次性）──
        private static readonly object s_tableLock = new object();
        private static ThingDef[] s_def = null;
        private static bool[] s_ready = null;
        private static int s_defCount = -1;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实补丁目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mThingDefAt = AccessTools.Method(typeof(DeepResourceGrid), "ThingDefAt", new Type[] { typeof(IntVec3) });
            mSetAt = AccessTools.Method(typeof(DeepResourceGrid), "SetAt", new Type[] { typeof(IntVec3), typeof(ThingDef), typeof(int) });
            if (mThingDefAt != null) list.Add(mThingDefAt);
            if (mSetAt != null) list.Add(mSetAt);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                mGetByShortHash = AccessTools.Method(typeof(DefDatabase<ThingDef>), "GetByShortHash", new Type[] { typeof(ushort) });
                miResolveDef = AccessTools.Method(typeof(G7009), "ResolveDef", new Type[] { typeof(ushort) });
                if (mGetByShortHash == null || miResolveDef == null)
                {
                    resolveDiagnostic = "成员缺失（DefDatabase<ThingDef>.GetByShortHash / G7009.ResolveDef）";
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        private static void EnsureTable()
        {
            if (s_def != null && s_ready != null) return;
            lock (s_tableLock)
            {
                if (s_def != null && s_ready != null) return;
                s_def = new ThingDef[65536];
                s_ready = new bool[65536];
                s_defCount = -1;
            }
        }

        // ── 解析入口（被 Transpiler 换进宿主体内；栈布局与宿主 GetByShortHash 逐字相同）──
        public static ThingDef ResolveDef(ushort hash)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                EnsureTable();
                int stamp = DefDatabase<ThingDef>.DefCount;
                if (stamp != s_defCount)
                {
                    s_defCount = stamp;
                    Array.Clear(s_ready, 0, s_ready.Length);
                    invalidations++;
                }
                if (s_ready[hash]) { hits++; if (meter) ModuleProbe.Hit(Slot); return s_def[hash]; }
                ThingDef d = DefDatabase<ThingDef>.GetByShortHash(hash);
                s_def[hash] = d;
                s_ready[hash] = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return d;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7009.解析/" + Gate.Desc(e));
                throw;   // ★ 与宿主同：宿主此处抛异常，本模块原样外抛，不吞不改
            }
        }

        // ── Transpiler：把 ThingDefAt 体内那一条 GetByShortHash 调用换成 memo 表直读 ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            //   锚点不符返回未改副本, catch 返回重新快照的未改副本, 与入参零别名。
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (!EnsureResolved() || miResolveDef == null) return body;
            try
            {
                int hit = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (IsGetByShortHash(body[i].operand as MethodBase)) hit++;
                }
                // 判据：体内恰有 1 条 GetByShortHash 调用
                //   （ThingDefAt 恰 1 ⇒ 改写；SetAt 体内 0 ⇒ 原样放行 ⇒ 类级转译器对其余目标零副作用）
                if (hit != 1) return body;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IsGetByShortHash(body[i].operand as MethodBase)) continue;
                    body[i].opcode = OpCodes.Call;        // 原为静态 call ⇒ 仍为静态 call，栈布局不变
                    body[i].operand = miResolveDef;
                    rewrites++;
                    break;
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7009.改写/" + Gate.Desc(e));
                return IL.Copy(instructions);   // 失败返回未改副本, 绝不返回半改写流
            }
            return body;
        }

        private static bool IsGetByShortHash(MethodBase mb)
        {
            if (mb == null || mb.Name != "GetByShortHash") return false;
            Type dt = mb.DeclaringType;
            if (dt == null || dt != typeof(DefDatabase<ThingDef>)) return false;
            ParameterInfo[] ps = mb.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(ushort);
        }

        // ── 目标载体（ThingDefAt 后缀）────────────────────────────────────────
        //   ⚠ 本方法**不做任何写操作、不读任何宿主状态**：它唯一的作用是让类级 Transpiler
        //     绑定到 Verse.DeepResourceGrid::ThingDefAt —— Harmony 的转译器必须挂在某个已声明的
        //     目标上才会被调用（G7006 模块的类级转译器用的是同一形态）。
        
        [HarmonyPatch(typeof(DeepResourceGrid), "ThingDefAt", new Type[] { typeof(IntVec3) })]
        private static void Postfix_ThingDefAt()
        {
        }

        // ── 写点预热（SetAt 后缀）：把该 def 的 shortHash 提前解析进 memo 表 ──
        [HarmonyPatch(typeof(DeepResourceGrid), "SetAt", new Type[] { typeof(IntVec3), typeof(ThingDef), typeof(int) })]
        private static void Postfix_SetAt(object __instance, object[] __args)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__args == null || __args.Length < 2) return;
                ThingDef def = __args[1] as ThingDef;
                if (def == null) return;
                ResolveDef(def.shortHash);
                warms++;
            }
            catch (Exception e)
            {
                // ★ 预热失败只降级本模块，**不得**让宿主 SetAt 的行为改变（此处吞掉异常）
                faults++;
                if (State != null) Gate.Block(State, "G7009.写点预热/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言；任一不符即 Block（不装 ⇒ 原版原样）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7009要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7009仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 2)
                return "G7009 anchor fail: Targets()=" + tg.Length + "，要求2（ThingDefAt / SetAt）";
            if (!EnsureResolved()) return "G7009 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mThingDefAt) != CsThingDefAt)
                return "G7009 anchor fail: ThingDefAt codeSize=" + S062IlScan.CodeSize(mThingDefAt) + "，要求" + CsThingDefAt + "，Block.";
            if (S062IlScan.CountInstructions(mThingDefAt) != InsThingDefAt)
                return "G7009 anchor fail: ThingDefAt 指令数=" + S062IlScan.CountInstructions(mThingDefAt) + "，要求" + InsThingDefAt + "，Block.";
            if (S062IlScan.CodeSize(mSetAt) != CsSetAt)
                return "G7009 anchor fail: SetAt codeSize=" + S062IlScan.CodeSize(mSetAt) + "，要求" + CsSetAt + "，Block.";
            if (S062IlScan.CountInstructions(mSetAt) != InsSetAt)
                return "G7009 anchor fail: SetAt 指令数=" + S062IlScan.CountInstructions(mSetAt) + "，要求" + InsSetAt + "，Block.";

            
            if (S062IlScan.CountCall(mThingDefAt, "GetByShortHash", "DefDatabase") != 1)
                return "G7009 anchor fail: ThingDefAt 体内 GetByShortHash 调用数≠1，Block.";
            if (S062IlScan.CountField(mThingDefAt, "defGrid", "DeepResourceGrid") != 1)
                return "G7009 anchor fail: ThingDefAt 体内 defGrid 读取数≠1，Block.";
            if (S062IlScan.CountOp(mThingDefAt, "ldelem.u2") != 1)
                return "G7009 anchor fail: ThingDefAt 体内 ldelem.u2≠1，Block.";

            
            if (S062IlScan.CodeSize(mGetByShortHash) != CsGetByShortHash)
                return "G7009 anchor fail: GetByShortHash codeSize=" + S062IlScan.CodeSize(mGetByShortHash) + "，要求" + CsGetByShortHash + "，Block.";
            if (S062IlScan.CountInstructions(mGetByShortHash) != InsGetByShortHash)
                return "G7009 anchor fail: GetByShortHash 指令数=" + S062IlScan.CountInstructions(mGetByShortHash) + "，要求" + InsGetByShortHash + "，Block.";
            if (S062IlScan.CountCall(mGetByShortHash, "TryGetValue", "Dictionary") != 1)
                return "G7009 anchor fail: GetByShortHash 体内 TryGetValue≠1，Block.";
            if (S062IlScan.CountOp(mGetByShortHash, "initobj") != 1)
                return "G7009 anchor fail: GetByShortHash 体内 initobj≠1（未命中返回默认值那一条没了），Block.";

            
            if (S062IlScan.CountField(mSetAt, "defGrid", "DeepResourceGrid") != 2)
                return "G7009 anchor fail: SetAt 体内 defGrid 触达数≠2（读+写），Block.";
            if (S062IlScan.CountOp(mSetAt, "stelem.i2") != 2)
                return "G7009 anchor fail: SetAt 体内 stelem.i2≠2，Block.";

            // 负对照：编造成员名必须解析不到。
            if (AccessTools.Method(typeof(DeepResourceGrid), SyntheticMember, new Type[0]) != null)
                return "G7009 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            hits = misses = warms = invalidations = rewrites = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G7009 memo命中=" + hits + "｜memo首次解析=" + misses + "｜写点预热=" + warms +
                   "｜整表作废=" + invalidations + "｜改写=" + rewrites + "｜故障=" + faults +
                   "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7009 memo命中=" + hits + "｜首次解析=" + misses + "｜写点预热=" + warms +
                   "｜整表作废=" + invalidations + "｜改写=" + rewrites + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        // 【需上层登记】（施工分片不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7009", typeof(G7009), nameof(G7009.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7009.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存豁免要求（本模块与 G7003 模块同挂 DeepResourceGrid::SetAt）：
        
        //       "Verse.DeepResourceGrid::SetAt(Verse.IntVec3,Verse.ThingDef,int32)" }, "<共存依据>"),
        //     共存依据：G7003 在该方法上只有 Postfix（读 CellBoolDrawer 状态并把脏格上报到自有簿记），
        //       G7009 在该方法上只有 Postfix（读 def.shortHash 并写入本模块自有静态 memo 表）；
        //       两模块写集互不相交（前者只写自有脏格簿记，后者只写自有 memo 表），两种安装先后都成立。
        //  4) behavior_risk = LOW（见 BehaviorRisk 常量）。

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7009);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(DeepResourceGrid), "ThingDefAt", new Type[] { typeof(IntVec3) });
            if (t0 != null) harmony.Patch(t0, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingDefAt", BF)), transpiler: new HarmonyMethod(self.GetMethod("Transpiler", BF)));
            MethodBase t1 = AccessTools.Method(typeof(DeepResourceGrid), "SetAt", new Type[] { typeof(IntVec3), typeof(ThingDef), typeof(int) });
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_SetAt", BF)));
        }
    }
}
