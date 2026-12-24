using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    //        ⇒ 取全部来源的最大值；本模块处理逐格扫描成本）。
    //
    // 本模块消除的成本：**ThoughtWorker_Pyrophobia::NearFire 对火畏/恐火 pawn 做半径 19.9 的
    //   逐格扫描，且 LOS 判据排在火格判据之前** —— 即使该地图上一个火点都没有，
    //   每个「在界内且未被雾遮」的格仍要付一次完整 Bresenham 视线射线。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15622656 B / v1.7.9784.3272）──
    //   RimWorld.ThoughtWorker_Pyrophobia::NearFire(Verse.Pawn)
    
    
    
    
    
    
    
    //     ⇒ 判定式 = InBounds ∧ ¬Fogged ∧ LOS ∧ ContainsStaticFire；LOS 在前、火在后。
    
    
    
    //   ⇒ 火判据只扫一格的物表（通常 0~2 项），比 LOS 便宜两个数量级。
    //
    // ── ★ 等价性论证（实测，非推断）──────────────────────────────────────────
    //   NearFire 返回 true 的**必要条件**是存在某格 c 使 ContainsStaticFire(c, map) 为真。
    //   ContainsStaticFire 为真 ⇒ thingGrid.ThingsListAt(c) 里有 parent==null 的 RimWorld.Fire
    //   ⇒ 该 Fire 是**已生成(spawned)且落在该地图上**的 Thing
    //   ⇒ 它必然出现在该地图的 listerThings.ThingsOfDef(ThingDefOf.Fire) 索引里
    
    
    //   ⇒ 若 ThingsOfDef(Fire).Count == 0，则**任何格**的 ContainsStaticFire 必为 false，
    //     循环不可能提前 return true ⇒ NearFire 必为 false。
    //   而原方法体（IL 全 55 条）只含 get_MapHeld/get_PositionHeld/get_Position、InBounds、Fogged、
    //   LineOfSight、ContainsStaticFire、NumCellsInRadius 与数组取值 —— **无任何写点**，
    //   跳过它在观察上不可区分。
    //
    // ── 生效性检查 ──────────────────────────────────────────────────────────
    //   本机制**不含时间窗**：它对每一次调用都生效，与调用方节奏完全解耦。
    //   说明文档所述调用节奏（SituationalThoughtHandler.RecalculateStateEveryTicks=100、
    //   MentalState_PanicFleeFire 每 30 tick）只是**上游**节奏，本模块不依赖、不复刻、不套用该数字；
    //   机制在第 1 次调用即生效 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的历史失败形态。
    //
    // ── 覆盖范围（说明文档所列 6 条签名 = 键集 方法数=6）─────────────────────
    //   ① NearFire(Pawn) ② NumCellsInRadius ③ LineOfSight ④ ContainsStaticFire ⑤⑥ Fogged×2
    //   覆盖证明：②③④⑤⑥ 全部**只在 NearFire 的这个循环体内**被调用
    
    //   六个签名本身**不被删改**，只在「地图零火」这一可证明为假的子集上短路；非空时原样走原版。
    //
    // 安全阀：见 ContractDescription。
    [LeanModule("G892", "恐火思维零火地图早退", 2, HostGen.V17)]
    public static class G892
    {
        public static ModuleState State;
        public const string ContractId = "G892.D5.6.nearfire-empty-firelist-earlyout.v1";

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "「火畏/恐火 pawn 周围 19.9 格半径逐格扫描感知火，且视线判定排在火格判定之前」。\n" +
            "1.7 IL 实读（宿主 sha256=a97a01c4…b4e751 / 15622656 B / v1.7）\n" +
            "  RimWorld.ThoughtWorker_Pyrophobia::NearFire(Pawn) 115 字节 / 55 条指令\n" +
            "    ldc.r4 19.9 → GenRadial::NumCellsInRadius → 每格依次判\n" +
            "    GenGrid::InBounds → GridsUtility::Fogged → **GenSight::LineOfSight**\n" +
            "    → RimWorld.FireUtility::ContainsStaticFire。\n" +
            "    即视线射线排在火格判据之前：地图上一个火点都没有时，\n" +
            "    每个在界内且未被雾遮的格（半径 19.9 约 1250 格）仍要付一次完整视线射线。\n" +
            "  ContainsStaticFire 58 字节 / 30 条指令：thingGrid 取该格物表后逐项判 Fire 且无父物，\n" +
            "    表通常只有 0~2 项 —— 比视线射线便宜两个数量级。\n" +
            "改什么：进入 NearFire 时先看该地图的权威 Thing 索引里有没有火点；\n" +
            "     没有就直接给出「附近无火」，不再进入那圈逐格射线扫描。\n" +
            "★ 等价性依据（实测，非推断）\n" +
            "  NearFire 为真必须存在某格使 ContainsStaticFire 为真；该判定为真要求该格物表里\n" +
            "  有一团没有父物的已生成火，而任何已生成且落在本图上的火都必然出现在\n" +
            "  map.listerThings.ThingsOfDef(ThingDefOf.Fire) 里（宿主自己也走这条索引）。\n" +
            "  所以火点表为空 ⇒ 任何格都不可能有静态火 ⇒ NearFire 必为假。\n" +
            "  且原方法体 55 条指令里没有任何写点，跳过它不可被观察到。\n" +
            "  火点表非空时**完全走原版**，一条指令都不改。\n" +
            "覆盖范围（所列 6 条签名，6/6 覆盖）\n" +
            "  ①NearFire(Pawn) ②NumCellsInRadius ③LineOfSight ④ContainsStaticFire\n" +
            "  ⑤⑥GridsUtility::Fogged（两个重载）。②~⑥ 只在 NearFire 的这一个循环体内被调用，\n" +
            "  早退命中时一个都不执行；六个签名本身不被删改。\n" +
            "好处：常态（地图无火）的火畏/恐火思维从「每 100 tick 约 1250 次视线射线」\n" +
            "     降到「一次数组索引判空」，火情爆发时行为与原版完全一致。\n" +
            "代价：无。地图上确有一点火苗（包括任何并非通过附着生成在图内的火）时，\n" +
            "     一律走原版逐格扫描，绝不改变判定结果；不想要任何行为变化也请保持本项关闭。\n" +
            "安全阀\n" +
            "  1. 锚点①：ThoughtWorker_Pyrophobia 上名为 NearFire 的方法必须恰好 1 个，\n" +
            "     是静态方法、恰收 1 个 Verse.Pawn、返回 System.Boolean；\n" +
            "  2. 锚点②：其指令数必须恰为 55（★ 同时证明方法体真的解出来了、逐格成本形态没变）；\n" +
            "  3. 锚点③：体内 Verse.GenSight::LineOfSight 恰 1 次、\n" +
            "     RimWorld.FireUtility::ContainsStaticFire 恰 1 次、\n" +
            "     Verse.GenRadial::NumCellsInRadius 恰 1 次（★ 三者构成的成本结构还在）；\n" +
            "  4. 锚点④：Verse.Map 的 listerThings 必须是**公开实例字段**\n" +
            "     （等价性论证依赖它是本图已生成物的权威索引；变成静态/消失即拒绝安装）；\n" +
            "  5. 锚点⑤：Verse.ListerThings::ThingsOfDef(ThingDef) 必须是公开实例方法；\n" +
            "  6. 锚点⑥：RimWorld.ThingDefOf.Fire 字段必须存在（空表判据的查询目标）；\n" +
            "  · 以上各锚点缺一不可。\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // NearFire 在 1.7.9784.3272 上的实测指令数（unknown=0 / exactLanding=True）。
        // 判据与报错文案共用此常量，杜绝「判据改了、文案没改」的自相矛盾证据。
        private const int ExpectNearFireInstrs = 55;

        private static long skipped, passed, faults, noMap;
        // ★ 运行探针：Slot=137，在 NearFirePrefix 的真实分支处计数。
        private const int Slot = 137;

        public static void Bind(ModuleState state) { State = state; }

        // ⚠ 解析方式：按「参数类型数组」逐位匹配，绝不按名字取重载。
        private static MethodInfo ResolveNearFire(out int sameName)
        {
            MethodInfo[] ms = typeof(ThoughtWorker_Pyrophobia).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo hit = null;
            sameName = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "NearFire") continue;
                sameName++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(Pawn)) hit = ms[i];
            }
            return hit;
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            int n;
            MethodInfo m = ResolveNearFire(out n);
            if (n != 1 || m == null) return new MethodBase[0];
            if (!m.IsStatic || m.ReturnType != typeof(bool)) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            if (m.Length != 1) return;
            harmony.Patch(m[0], prefix: Patch(nameof(NearFirePrefix)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(G892), name)); }

        // ── 机制 ───────────────────────────────────────────────────────────────
        private static bool NearFirePrefix(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (pawn == null) { noMap++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = pawn.MapHeld;
                if (map == null) { noMap++; if (meter) ModuleProbe.Miss(Slot); return true; }        // 原版自己就会返 false；不介入
                List<Thing> fires = map.listerThings.ThingsOfDef(ThingDefOf.Fire);
                if (fires != null && fires.Count == 0)
                {
                    // ★ 空火表 ⇒ 任何格都不可能有静态火 ⇒ NearFire 必为假（见文件头等价性论证）
                    skipped++;
                    __result = false;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                                // 跳过那圈逐格视线射线
                }
                passed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                                     // 有火 ⇒ 完全走原版
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G892.恐火思维零火早退/" + Gate.Desc(ex));
                return true;
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G892要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G892宿主代际=" + Gate.HostGenerationName + "，本模块只对 1.7 取证";

            // 锚点①：签名唯一性
            int n;
            MethodInfo nf = ResolveNearFire(out n);
            if (n != 1)
                return "G892锚点①失败：ThoughtWorker_Pyrophobia 上名为 NearFire 的方法数=" +
                       n + "，要求恰好1";
            if (nf == null)
                return "G892锚点①失败：NearFire(Pawn) 缺失（点名方法不见了）";
            if (!nf.IsStatic)
                return "G892锚点①失败：NearFire 变成了实例方法（形态变了）";
            if (nf.ReturnType != typeof(bool))
                return "G892锚点①失败：返回类型为 " + nf.ReturnType.FullName + "，要求 System.Boolean";
            ParameterInfo[] ps0 = nf.GetParameters();
            if (ps0.Length != 1 || ps0[0].ParameterType != typeof(Pawn))
                return "G892锚点①失败：NearFire 的参数形态为 " + ps0.Length +
                       " 个，要求恰 1 个 Verse.Pawn";

            // 锚点②：★ 先证明方法体真的解出来了（指令数）
            int nIns = S065IlScan.CountInstructions(nf);
            if (nIns < 0) return "G892锚点②失败：方法体不可读（IL 解码失败）";
            if (nIns != ExpectNearFireInstrs)
                return "G892锚点②失败：NearFire 指令数=" + nIns +
                       "，要求" + ExpectNearFireInstrs + "（★ 成本形态变了）";

            // 锚点③：★ 三者构成的逐格成本结构还在
            int nLos = S065IlScan.CountCall(nf, "LineOfSight", "Verse.GenSight");
            if (nLos != 1)
                return "G892锚点③失败：体内 GenSight::LineOfSight 命中数=" + nLos + "，要求1";
            int nFire = S065IlScan.CountCall(nf, "ContainsStaticFire", "RimWorld.FireUtility");
            if (nFire != 1)
                return "G892锚点③失败：体内 FireUtility::ContainsStaticFire 命中数=" + nFire + "，要求1";
            int nRad = S065IlScan.CountCall(nf, "NumCellsInRadius", "Verse.GenRadial");
            if (nRad != 1)
                return "G892锚点③失败：体内 GenRadial::NumCellsInRadius 命中数=" + nRad + "，要求1";

            // 锚点④：★ 等价性论证依赖 listerThings 是本图已生成物的权威索引
            FieldInfo lt = AccessTools.Field(typeof(Map), "listerThings");
            if (lt == null)
                return "G892锚点④失败：Verse.Map 找不到字段 listerThings（★ 空表判据对象不存在）";
            if (lt.IsStatic)
                return "G892锚点④失败：listerThings 变成了静态字段" +
                       "（★ 跨地图共享 ⇒ 判据会读到别的图的火）";
            if (!lt.IsPublic)
                return "G892锚点④失败：listerThings 不是公开字段（本模块按直接访问写，需宿主保持公开）";

            // 锚点⑤：查询入口形态
            MethodInfo tod = AccessTools.Method(typeof(ListerThings), "ThingsOfDef",
                new[] { typeof(ThingDef) });
            if (tod == null)
                return "G892锚点⑤失败：Verse.ListerThings::ThingsOfDef(ThingDef) 未解析到";
            if (tod.IsStatic)
                return "G892锚点⑤失败：ThingsOfDef 变成了静态方法（形态变了）";

            // 锚点⑥：空表判据的查询目标
            FieldInfo fireDef = AccessTools.Field(typeof(ThingDefOf), "Fire");
            if (fireDef == null)
                return "G892锚点⑥失败：RimWorld.ThingDefOf 找不到字段 Fire（★ 判据目标不见了）";

            if (Targets().Length != 1)
                return "G892锚点⑦失败：Targets() 返回 " + Targets().Length + " 个，要求恰好1";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(ThoughtWorker_Pyrophobia), typeof(FireUtility),
                               typeof(GenRadial), typeof(GenSight));
        }

        public static void Clear()
        {
            skipped = passed = faults = noMap = 0;
        }

        public static string Diagnostics()
        {
            return "G892 恐火思维零火早退｜早退(跳过整圈视线扫描)=" + skipped +
                   "｜有火或无地图(走原版)=" + passed + "｜无地图/空 pawn=" + noMap +
                   "｜判据故障=" + faults + "｜NearFire实测指令数=" + ExpectNearFireInstrs;
        }

        public static string Report()
        {
            return "G892 早退=" + skipped + "｜有火走原版=" + passed + "｜无图空Pawn=" + noMap + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
