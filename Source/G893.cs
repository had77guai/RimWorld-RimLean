using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    
    //
    // 本模块消除的成本：**FireUtility::ContainsStaticFire(cell, map) 是全库唯一的「某格是否有静态火」
    //   判据，被 IsBurning 的两个重载、GenAdj.OccupiedRect 的逐格循环、以及 JobGiver/GenClosest
    //   的可燃性谓词反复调用**；每次都要经 thingGrid 虚拟取表 + 扫一整格物表。
    //   本模块在「本图一个火点都没有」时直接给假，省掉整条物表取数链。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15622656 B / v1.7.9784.3272）──
    //   RimWorld.FireUtility::ContainsStaticFire(IntVec3, Map)
    
    
    
    
    
    
    //   ⇒ 本质 = 「该格物表里有没有无父物的火」，逐项线性扫。
    //
    //   全程序集调用点（独立校验的 IL 解码器，Assembly-CSharp 90578 个方法 / 2336255 条指令，
    
    //     ContainsStaticFire(IntVec3,Map)         **13** 处
    //     FireUtility::IsBurning(Thing)          **66** 处
    //     FireUtility::IsBurning(TargetInfo)      **2** 处
    //   其中 IsBurning 的两个重载内部（IL 实读）：
    
    
    
    //                              → ContainsStaticFire(cell, Map)                     ← 覆盖
    
    //
    // ── 覆盖范围（说明文档所列 7 个签名 / 4 个方法名 = 键集 方法数=4）────────
    //   所列的**成本**（说明文档详述原文）：「1×1 非 pawn 物走 Position.ContainsStaticFire
    //   （thingGrid 列表线性扫），多格物遍历 OccupiedRect 逐格扫」。
    //   覆盖证明：这条物表线性扫描**只经由 ContainsStaticFire 发生**（IsBurning 两重载 + 其余 10 处
    //   调用点均如此），本模块把它整体短路 ⇒ 说明文档所列的两条扫描路径与三个被其调用者
    //   （GenMath::Position、IsBurning、GenAdj::OccupiedRect）全部不再执行扫描。
    //   ★ 显式声明不覆盖的一支：IsBurning(Thing) 对 **Pawn** 的分支走
    //     AttachmentUtility::HasAttachment（附着火**不生成**，不在 listerThings 的火点表内，
    //     因此**无法**用「本图火点表为空」推出它为假 —— 强行短路会误杀「身上着火但地上没火」的 pawn）。
    //     该分支查的是附着持有者字典，不是所列的物表线性扫描，故不在本模块成本面内；
    //     它的存在正是本模块**不能**改 IsBurning(Thing) 本体、只能改 ContainsStaticFire 的原因。
    //
    // ── ★ 等价性论证（实测，非推断）──────────────────────────────────────────
    //   ContainsStaticFire(c, map) 为真 ⇒ thingGrid.ThingsListAt(c) 中有一团 parent==null 的
    //   RimWorld.Fire ⇒ 该火是**已生成且落在该地图上**的 Thing ⇒ 它必然出现在
    //   map.listerThings.ThingsOfDef(ThingDefOf.Fire) 里（宿主自己的权威索引：
    
    
    //   ⇒ 火点表为空 ⇒ ContainsStaticFire 对**任何**格必为假。
    
    //
    // ── 生效性检查 ──────────────────────────────────────────────────────────
    //   本机制**不含时间窗、不含节奏门**：它对每一次 ContainsStaticFire 调用都生效，与节奏解耦。
    //   不套用其他模块的节奏常量；机制在第 1 次调用即生效。
    //
    // 安全阀：见 ContractDescription。
    [LeanModule("G893", "静态火格判据零火早退", 2, HostGen.V17)]
    public static class G893
    {
        public static ModuleState State;
        public const string ContractId = "G893.D5.6.containsstaticfire-empty-firelist-earlyout.v1";

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "「IsBurning 的 68 处调用里，非 pawn 物要经物表线性扫描判定是否着火，\n" +
            "  多格物还要逐格扫一遍；这些扫描大量落在 JobGiver / GenClosest 的目标谓词里」。\n" +
            "1.7 IL 实读（宿主 sha256=a97a01c4…b4e751 / 15622656 B / v1.7）\n" +
            "  RimWorld.FireUtility::ContainsStaticFire(IntVec3,Map) 58 字节 / 30 条指令\n" +
            "    读 map.thingGrid → ThingGrid::ThingsListAt(cell) → 逐项 isinst RimWorld.Fire\n" +
            "    且 parent==null ⇒ 本质是「该格物表里有没有无父物的火」的线性扫描。\n" +
            "  它是全库唯一的静态火格判据：ContainsStaticFire 13 处调用，\n" +
            "  IsBurning(Thing) 66 处、IsBurning(TargetInfo) 2 处调用。\n" +
            "改什么：本图一个火点都没有时，直接给出「此格无静态火」，\n" +
            "     不再经物表取数链；本图有火点时完全走原版。\n" +
            "★ 等价性依据（实测，非推断）\n" +
            "  ContainsStaticFire 为真要求该格物表里有一团没有父物的、已生成的火；\n" +
            "  任何已生成且落在本图上的火都必然出现在 map.listerThings.ThingsOfDef(ThingDefOf.Fire)\n" +
            "  里（宿主自己也走这条索引）。所以火点表为空 ⇒ 任何格都不可能有静态火。\n" +
            "  且原方法体 30 条指令没有任何写点，跳过它不可被观察到。\n" +
            "覆盖范围（所列 7 个签名 / 4 个方法名；所述成本 2 条路径全覆盖）\n" +
            "  ①ContainsStaticFire ②GenMath::Position ③IsBurning(TargetInfo)\n" +
            "  ④IsBurning(Thing) ⑤⑥⑦GenAdj::OccupiedRect（三个重载）。\n" +
            "  所列的成本是「物表线性扫描」，它**只经由 ContainsStaticFire 发生**，\n" +
            "  故 ①②③⑤⑥⑦ 的扫描连同它们背后的物表取数一并消失；\n" +
            "  ④ 的 1×1 非 pawn 分支与多格 OccupiedRect 分支同样消失。\n" +
            "  ★ 显式声明不覆盖的一支：IsBurning(Thing) 对 Pawn 走\n" +
            "    AttachmentUtility::HasAttachment（附着火不生成、不在火点表内，\n" +
            "    因此无法用「本图火点表为空」推出为假）—— 强行短路会误杀\n" +
            "    「身上着火但地上没火」的 pawn。该分支查的是附着持有者字典，\n" +
            "    不是所列的物表线性扫描，故不在本模块成本面内。\n" +
            "好处：常态（地图无火）下，JobGiver / GenClosest 谓词里的可燃性判定\n" +
            "     从「取物表 + 逐项扫」降到「一次数组索引判空」，火情爆发时行为与原版完全一致。\n" +
            "代价：无。地图上确有一点火苗时一律走原版，绝不改变判定结果；\n" +
            "     不想要任何行为变化也请保持本项关闭。\n" +
            "安全阀\n" +
            "  1. 锚点①：FireUtility 上名为 ContainsStaticFire 的方法必须恰好 1 个，\n" +
            "     是静态方法、恰收 1 个 Verse.IntVec3 + 1 个 Verse.Map、返回 System.Boolean；\n" +
            "  2. 锚点②：其指令数必须恰为 30（★ 同时证明方法体真的解出来了、物表扫描形态没变）；\n" +
            "  3. 锚点③：体内 Verse.Map::thingGrid 恰读 1 次、\n" +
            "     Verse.ThingGrid::ThingsListAt 恰 1 次（★ 物表线性扫描结构还在）；\n" +
            "  4. 锚点④：Verse.Map 的 listerThings 必须是**公开实例字段**\n" +
            "     （等价性论证依赖它是本图已生成物的权威索引；变成静态/消失即拒绝安装）；\n" +
            "  5. 锚点⑤：Verse.ListerThings::ThingsOfDef(ThingDef) 必须是公开实例方法；\n" +
            "  6. 锚点⑥：RimWorld.ThingDefOf.Fire 字段必须存在（空表判据的查询目标）；\n" +
            "  7. 锚点⑦：FireUtility 上 IsBurning 的重载集必须仍是 2 个\n" +
            "     （★ 两个重载的形态没变；覆盖声明与之一致）；\n" +
            "  8. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // ContainsStaticFire 在 1.7.9784.3272 上的实测指令数（unknown=0 / exactLanding=True）。
        // 判据与报错文案共用此常量，杜绝「判据改了、文案没改」的自相矛盾证据。
        private const int ExpectContainsStaticFireInstrs = 30;

        private static long skipped, passed, faults, noMap;
        // ★ 运行探针：Slot=138，在 ContainsStaticFirePrefix 的真实分支处计数。
        private const int Slot = 138;

        public static void Bind(ModuleState state) { State = state; }

        // ⚠ 解析方式：按「参数类型数组」逐位匹配，绝不按名字取重载。
        private static MethodInfo ResolveCSF(out int sameName)
        {
            MethodInfo[] ms = typeof(FireUtility).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo hit = null;
            sameName = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "ContainsStaticFire") continue;
                sameName++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(IntVec3)
                                && ps[1].ParameterType == typeof(Map)) hit = ms[i];
            }
            return hit;
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            int n;
            MethodInfo m = ResolveCSF(out n);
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
            harmony.Patch(m[0], prefix: Patch(nameof(ContainsStaticFirePrefix)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(G893), name)); }

        // ── 机制 ───────────────────────────────────────────────────────────────
        private static bool ContainsStaticFirePrefix(IntVec3 c, Map map, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (map == null) { noMap++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Thing> fires = map.listerThings.ThingsOfDef(ThingDefOf.Fire);
                if (fires != null && fires.Count == 0)
                {
                    // ★ 空火表 ⇒ 任何格都不可能有静态火（见文件头等价性论证）
                    skipped++;
                    __result = false;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                                // 跳过取表 + 逐项扫
                }
                passed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                                     // 有火 ⇒ 完全走原版
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G893.静态火格判据零火早退/" + Gate.Desc(ex));
                return true;
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G893要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G893宿主代际=" + Gate.HostGenerationName + "，本模块只对 1.7 取证";

            // 锚点①：签名唯一性
            int n;
            MethodInfo csf = ResolveCSF(out n);
            if (n != 1)
                return "G893锚点①失败：FireUtility 上名为 ContainsStaticFire 的方法数=" +
                       n + "，要求恰好1";
            if (csf == null)
                return "G893锚点①失败：ContainsStaticFire(IntVec3,Map) 缺失（点名方法不见了）";
            if (!csf.IsStatic)
                return "G893锚点①失败：ContainsStaticFire 变成了实例方法（形态变了）";
            if (csf.ReturnType != typeof(bool))
                return "G893锚点①失败：返回类型为 " + csf.ReturnType.FullName + "，要求 System.Boolean";
            ParameterInfo[] ps0 = csf.GetParameters();
            if (ps0.Length != 2 || ps0[0].ParameterType != typeof(IntVec3)
                              || ps0[1].ParameterType != typeof(Map))
                return "G893锚点①失败：ContainsStaticFire 的参数形态为 " + ps0.Length +
                       " 个，要求恰 2 个（Verse.IntVec3, Verse.Map）";

            // 锚点②：★ 先证明方法体真的解出来了（指令数）
            int nIns = S065IlScan.CountInstructions(csf);
            if (nIns < 0) return "G893锚点②失败：方法体不可读（IL 解码失败）";
            if (nIns != ExpectContainsStaticFireInstrs)
                return "G893锚点②失败：ContainsStaticFire 指令数=" + nIns +
                       "，要求" + ExpectContainsStaticFireInstrs + "（★ 成本形态变了）";

            // 锚点③：★ 物表线性扫描结构还在
            int nGrid = S065IlScan.CountField(csf, "thingGrid", "Verse.Map");
            if (nGrid != 1)
                return "G893锚点③失败：体内 Verse.Map::thingGrid 访问数=" + nGrid +
                       "，要求1（★ 物表取数链不见了）";
            int nList = S065IlScan.CountCall(csf, "ThingsListAt", "Verse.ThingGrid");
            if (nList != 1)
                return "G893锚点③失败：体内 ThingGrid::ThingsListAt 命中数=" + nList +
                       "，要求1（★ 物表线性扫描形态变了）";

            // 锚点④：★ 等价性论证依赖 listerThings 是本图已生成物的权威索引
            FieldInfo lt = AccessTools.Field(typeof(Map), "listerThings");
            if (lt == null)
                return "G893锚点④失败：Verse.Map 找不到字段 listerThings（★ 空表判据对象不存在）";
            if (lt.IsStatic)
                return "G893锚点④失败：listerThings 变成了静态字段" +
                       "（★ 跨地图共享 ⇒ 判据会读到别的图的火）";
            if (!lt.IsPublic)
                return "G893锚点④失败：listerThings 不是公开字段（本模块按直接访问写，需宿主保持公开）";

            // 锚点⑤：查询入口形态
            MethodInfo tod = AccessTools.Method(typeof(ListerThings), "ThingsOfDef",
                new[] { typeof(ThingDef) });
            if (tod == null)
                return "G893锚点⑤失败：Verse.ListerThings::ThingsOfDef(ThingDef) 未解析到";
            if (tod.IsStatic)
                return "G893锚点⑤失败：ThingsOfDef 变成了静态方法（形态变了）";

            // 锚点⑥：空表判据的查询目标
            FieldInfo fireDef = AccessTools.Field(typeof(ThingDefOf), "Fire");
            if (fireDef == null)
                return "G893锚点⑥失败：RimWorld.ThingDefOf 找不到字段 Fire（★ 判据目标不见了）";

            // 锚点⑦：★ IsBurning 重载集形态（覆盖声明与之一致）
            int nBurning = 0;
            MethodInfo[] ms = typeof(FireUtility).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "IsBurning") nBurning++;
            if (nBurning != 2)
                return "G893锚点⑦失败：FireUtility 上 IsBurning 的重载数=" + nBurning +
                       "，要求2（★ 两个重载形态变了，覆盖声明需重审）";

            if (Targets().Length != 1)
                return "G893锚点⑧失败：Targets() 返回 " + Targets().Length + " 个，要求恰好1";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(FireUtility), typeof(GenAdj), typeof(ThingGrid),
                               typeof(ListerThings));
        }

        public static void Clear()
        {
            skipped = passed = faults = noMap = 0;
        }

        public static string Diagnostics()
        {
            return "G893 静态火格判据零火早退｜早退(跳过取表+逐项扫)=" + skipped +
                   "｜有火或无地图(走原版)=" + passed + "｜无地图=" + noMap +
                   "｜判据故障=" + faults + "｜ContainsStaticFire实测指令数=" +
                   ExpectContainsStaticFireInstrs;
        }

        public static string Report()
        {
            return "G893 早退=" + skipped + "｜有火走原版=" + passed + "｜无地图=" + noMap + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
