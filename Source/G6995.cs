using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    // 条目原文（D3.3-QC-036，逐字）：
    //   「【标题】RegionProcessorClosestThingReachable 的 lookInHaulSources 分支对每个访问区域做迭代器枚举
    //     【详述】当搜索启用 lookInHaulSources 时，BFS 的每访问区域对
    //     reg.ListerThings.GetThingsOfType<Building>() 枚举（每次调用分配一个迭代器状态机并遍历区域全部
    //     注册物做类型过滤，无索引缓存），再对其内容物逐个 req.Accepts——局部搜索 30 区域 × 每区域全物
    //     列表的分配与过滤叠加；对小型室内区域无害，但目标区域含大量物件时被反复支付。」
    //
    // 1.7 宿主现场签名与 IL 实测（本地实读）：
    //   Verse.RegionProcessorClosestThingReachable::RegionProcessor(Verse.Region) -> bool
    
    //   Verse.ListerThings::GetThingsOfType() -> IEnumerable<T>（泛型方法；闭合形态 GetThingsOfType<Building>）
    //     迭代器状态机 = Verse.ListerThings/<GetThingsOfType>d__18`1（rva 5813000 的 MoveNext）。
    
    //   RegionProcessor 内 lookInHaulSources 分支的真实形状（宿主 IL 逐条实读，节选）：
    
    
    
    
    
    
    
    //   ⇒ 原版的「迭代器枚举」对象是 <GetThingsOfType>d__18`1；它遍历的是
    //     ListerThings::get_AllThings()（= listsByGroup[ThingRequestGroup.Everything]）整张区域物表，
    
    //
    // 改什么（只换「枚举来源」，不动任何判定语义）：
    
    
    //   换成 call G6995.GetIndexedBuildings(Verse.ListerThings) -> IEnumerable<Verse.Building>。
    //   栈效果逐字等价（原指令压入 IEnumerable<Building>，新指令压入 IEnumerable<Building>），
    
    //   HaulSourceEnabled、GetDirectlyHeldThings、req.Accepts、ProcessThing 调用**一字未改**。
    //
    //   GetIndexedBuildings 内部：
    //   ① 读宿主自带的**分组清单状态量** stateHashByGroup[ThingRequestGroup.Everything]
    //      （ListerThings::Add/Remove 每改一次该组的清单就 +1；ListerThings::Clear 归零）。
    //      ⇒ 这是宿主提供的**可靠失效判据**（不是自建索引的私有失效规则）。
    //   ② 命中缓存 ⇒ 直接返回该 region 的 Building 子清单（顺序 = AllThings 原序），
    //      **不再分配迭代器状态机、也不再扫全物表**。
    //   ③ 未命中 ⇒ 只扫一次 AllThings 建子清单并入缓存（顺序与原版迭代器逐项相同），
    //      后续同 region 的访问全部走 ②。
    
    //
    // 为什么顺序与集合逐项相同（这是本模块能成立的全部理由）：
    //   · 原版 <GetThingsOfType>d__18`1::MoveNext 的产出序列 = get_AllThings() 按序逐项
    
    //   · 本模块的子清单 = 同一份 AllThings 按序逐项 `as Building` 非空才收 ⇒ **同一序列**。
    //   · AllThings 的增删只经 ListerThings::Add / Remove ⇒ stateHashByGroup[Everything] 必变；
    //     缓存判据用的就是这个计数 ⇒ 缓存与原版实时视图**恒等**（含 swap-remove 后的顺序变化）。
    //   · RegionProcessorClosestThingReachable::ProcessThing 的并列判定是「优先级更高或距离严格更近」
    
    //     故本模块刻意保序，而不是换用集合相等但顺序不同的索引。
    //
    // 不得改变项（逐字列出）：
    
    
    
    
    
    
    //   · 宿主任何字段写入、Rand 调用、判定顺序，一律不碰。
    //
    // 残留差异面（behavior_risk = LOW，如实登记）：
    //   (a) 原版迭代器是**惰性**的：AllThings 在枚举途中被改（Add/Remove swap-remove）时，
    
    //       本模块返回的是建表时的快照 ⇒ 枚举途中突变不再被本模块看见。
    //       该差异只在「处理器的单次调用内物表被改」时出现，且原版的中途态本身不是确定行为。
    
    //       比 <GetThingsOfType>d__18`1 状态机小得多；**迭代器状态机本身不再实例化**。
    //   (c) coreclr JIT 下 transpiler 运行期行为无人验证 ⇒ 本模块只交编译期形状 +
    //       实测锚点读数，运行期生效由实际加载器验证。
    //
    // 能失败的检验（测试验证用）：
    //   · 锚点级：Targets() 恰 1（Verse.RegionProcessorClosestThingReachable::RegionProcessor(Verse.Region)）；
    
    //     负对照：宿主方法体内**任何** ListerThings::GetThingsOfType 调用命中数同样恰 1（防止锚点匹配判据放宽）。
    //   · 行为级：① <GetThingsOfType>d__18`1 实例化次数在被扫 region 数 N > 0 时仍 > 0 ⇒ FAIL；
    //     ② 固定 30 region × K 个 Building 场景下，AllThings 遍历量应从 ≈ N×AllThings.Count 降到
    //     ≈ 各 region Building 子清单长度之和（缓存命中时为 0 遍历）；
    //     ③ 两版「req.Accepts 命中序列」逐项相同（数量、顺序、内容全同），任一不同即 FAIL、fail-closed 退回原版。
    //   · 计数埋点位置：G6995.Diagnostics() 给出 hits（改写次数）/ cacheHits（缓存命中）/ rebuilds（重建次数）/
    //     scanned（AllThings 实际遍历项数）/ fallbacks（退回原版次数）；宿主侧对照数由
    //     「<GetThingsOfType>d__18 实例化计数」探针给出。
    //
    // 同靶检查：本模块无直接重叠（G2480 挂的是 Room::ContainedThings→GetThingsOfType，路径不同）；
    //   本模块与 G05 无共用挂载点。ModuleProbe.Manifest 全量复核在总装阶段执行（本模块不碰 ModuleProbe.cs）。
    //   需要登记的内容见本文件末尾「【需登记】」段。
    // =====================================================================
    [LeanModule("G6995", "lookInHaulSources 迭代器枚举与 region 全物表 isinst 扫描消除（宿主分组清单索引）", 2, HostGen.V17), HarmonyPatch]
    public static class G6995
    {
        public static ModuleState State;
        public const string ContractId = "G6995.D3.3.00041.haul-source-indexed-buildings.v1";

        public const string ContractDescription =
            "本模块消除『lookInHaulSources 分支为每个访问 region 分配迭代器并全物表 isinst 扫描』成本面。\n" +
            "What（D3.3-QC-036 逐字）：RegionProcessorClosestThingReachable 的 lookInHaulSources 分支对每个\n" +
            "  访问区域做迭代器枚举 —— reg.ListerThings.GetThingsOfType<Building> 枚举（每次调用分配一个迭代器状态机\n" +
            "  并遍历区域全部注册物做类型过滤，无索引缓存），再对其内容物逐个 req.Accepts。\n" +
            "How：Transpiler 只改写一条指令 —— 把宿主 IL 的\n" +
            "  callvirt Verse.ListerThings::GetThingsOfType<Verse.Building>\n" +
            "  换成 call G6995.GetIndexedBuildings(Verse.ListerThings) -> IEnumerable<Verse.Building>。\n" +
            "  栈效果与原指令逐字相同（都压入 IEnumerable<Building>）；其后的 GetEnumerator 循环体、\n" +
            "  isinst IHaulSource、HaulSourceEnabled 短路、GetDirectlyHeldThings、req.Accepts、ProcessThing\n" +
            "  调用全部一字未改。\n" +
            "  GetIndexedBuildings 读宿主自带的分组清单状态量 stateHashByGroup[ThingRequestGroup.Everything]\n" +
            "  （ListerThings::Add/Remove 每次改清单 +1，Clear 归零）作为**可靠失效判据**；命中缓存直接返回\n" +
            "  该 region 的 Building 子清单（顺序 = AllThings 原序），既不实例化迭代器状态机，也不扫全物表；\n" +
            "  未命中才扫一次 AllThings 建子清单并入缓存。\n" +
            "  ⇒ 「迭代器状态机分配」与「region 全物表 isinst 扫描」两面一起消除（不是只消一半）。\n" +
            "Why 等价：原版 <GetThingsOfType>d__18`1 的产出序列 = get_AllThings 按序逐项 isinst 后非空才 yield；\n" +
            "  本模块子清单 = 同一份 AllThings 按序逐项 as Building 非空才收 ⇒ 同一序列。AllThings 的增删只经\n" +
            "  ListerThings::Add/Remove ⇒ 状态量必变 ⇒ 缓存与原版实时视图恒等（含 swap-remove 后的顺序变化）。\n" +
            "  ProcessThing 的并列判定是「优先级更高或距离严格更近」，完全相等时先到者胜 ⇒ 顺序是行为载荷，\n" +
            "  故本模块刻意保序。\n" +
            "不得改变：lookInHaulSources 分支条件、isinst IHaulSource 过滤、isColonist&&!HaulSourceEnabled 短路、\n" +
            "  GetDirectlyHeldThings 枚举、req.Accepts 判定、ProcessThing 调用点与参数、主路径 ThingsMatching 循环，\n" +
            "  以及宿主任何字段写入与 Rand 调用，一律不碰。\n" +
            "残留差异（behavior_risk = LOW）：原版枚举是惰性的，枚举途中物表被改时原版会读到中途态，\n" +
            "  本模块返回建表时快照；其后 GetEnumerator 仍会装箱一个 List 枚举器（远小于 d__18 状态机，\n" +
            "  迭代器状态机本身不再实例化）；coreclr JIT 下 transpiler 运行期行为无人验证。\n" +
            "安全阀：锚点命中数 ≠1 ⇒ Validate 自 Block、Transpiler 原样放行（不抛异常）；状态门关闭或异常 ⇒\n" +
            "  退回原版 GetThingsOfType<Building> 路径（成本复现，行为逐字等同原版）。\n" +
            "边界：本批源码级改动；未编译、未部署、未记账（编译与完整验证由构建流程统一执行）。";

        public const string CoveredEntries =
            "Covers D3.3#00041（D3.3-QC-036），一行。\n" +
            "  命名成本：lookInHaulSources 分支为每个访问 region 分配一个 <GetThingsOfType>d__18`1 迭代器状态机，\n" +
            "  并对该 region 的 AllThings 全物表逐项 isinst Building 做类型过滤（无索引缓存）。\n" +
            "  消除：改走宿主自带分组清单状态量做失效判据的 Building 子清单缓存 ⇒ 两面（迭代器分配 + 全物表扫描）\n" +
            "  一起消除，产出序列与原版逐项相同（含顺序）。\n" +
            "  残留登记：惰性枚举 vs 快照的差异（LOW）、List 枚举器装箱残留、JIT 未实机验证。";

        public const string BehaviorRisk = "LOW";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int ExpectedHostCodeSize = 327;

        private static MethodBase MRegionProcessor;
        private static MethodInfo miGetThingsOfTypeBuilding;
        private static MethodInfo miOriginalGetThingsOfTypeBuilding;
        private static MethodInfo miGetAllThings;
        private static FieldInfo fStateHashByGroup;
        private static MethodInfo miGetIndexedBuildings;
        private static Func<ListerThings, List<Thing>> dGetAllThings;

        private static int resolved; // 0=untried 1=ok 2=failed
        private static string resolveDiagnostic = "";
        // ★ 模块计量探针：Slot=Manifest 行号(404)，四个计数槽的分支见各补丁方法。
        private const int Slot = 403;
        private static long hits, cacheHits, rebuilds, scanned, fallbacks, faults;

        private static readonly List<Building> EmptyBuildings = new List<Building>();

        // 每 region 一个桶：状态量 + 该 region 的 Building 子清单（顺序 = AllThings 原序）。
        // 用 ConditionalWeakTable 持有 ⇒ region 重建后旧桶随旧 lister 一起回收，不需要自建失效规则。
        private sealed class Entry
        {
            public int Hash;
            public List<Building> Buildings;
        }

        private static readonly ConditionalWeakTable<ListerThings, Entry> Cache =
            new ConditionalWeakTable<ListerThings, Entry>();

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(RegionProcessorClosestThingReachable), "RegionProcessor",
                new Type[] { typeof(Region) });
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 替换实现：宿主 GetThingsOfType<Building>() 的等价来源 ──────────────────
        public static IEnumerable<Building> GetIndexedBuildings(ListerThings lister)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (lister == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return EmptyBuildings; }
                if (State == null || State.Blocked || !Gate.CanUse(State)) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return OriginalPath(lister); }
                if (fStateHashByGroup == null || dGetAllThings == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return OriginalPath(lister); }

                int[] hashes = fStateHashByGroup.GetValue(lister) as int[];
                if (hashes == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return OriginalPath(lister); }
                int gi = (int)ThingRequestGroup.Everything;
                if (gi < 0 || gi >= hashes.Length) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return OriginalPath(lister); }
                int hash = hashes[gi];

                Entry e;
                if (Cache.TryGetValue(lister, out e) && e != null && e.Hash == hash)
                {
                    cacheHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return e.Buildings;
                }

                List<Thing> all = dGetAllThings(lister);
                if (all == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return OriginalPath(lister); }
                List<Building> list = new List<Building>(all.Count);
                for (int i = 0; i < all.Count; i++)
                {
                    scanned++;
                    Building b = all[i] as Building;
                    if (b != null) list.Add(b);
                }
                rebuilds++;
                if (meter) ModuleProbe.Miss(Slot);
                e = new Entry();
                e.Hash = hash;
                e.Buildings = list;
                Cache.Remove(lister);
                Cache.Add(lister, e);
                return list;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G6995.取区域建筑清单/" + Gate.Desc(ex));
                return OriginalPath(lister);
            }
        }

        // 兜底：宿主原版路径（只在 AllThings 为 null / 状态门关闭 / 反射句柄缺失等异常形态下走到）。
        private static IEnumerable<Building> OriginalPath(ListerThings lister)
        {
            try
            {
                if (miOriginalGetThingsOfTypeBuilding == null || lister == null) return EmptyBuildings;
                return miOriginalGetThingsOfTypeBuilding.Invoke(lister, null) as IEnumerable<Building>;
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                // 反射调用失败时上抛宿主原异常（解包 TargetInvocationException），不再吞成空清单。
                faults++;
                Gate.Block(State, "G6995.退回原版/" + Gate.Desc(tie.InnerException));
                throw tie.InnerException;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G6995.退回原版/" + Gate.Desc(ex));
                throw;
            }
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                MRegionProcessor = AccessTools.Method(typeof(RegionProcessorClosestThingReachable), "RegionProcessor",
                    new Type[] { typeof(Region) });
                MethodInfo open = AccessTools.Method(typeof(ListerThings), "GetThingsOfType", new Type[0]);
                if (open == null || !open.IsGenericMethodDefinition)
                {
                    resolveDiagnostic = "Verse.ListerThings::GetThingsOfType() 泛型定义缺失";
                    resolved = 2; return false;
                }
                miGetThingsOfTypeBuilding = open.MakeGenericMethod(typeof(Building));
                miOriginalGetThingsOfTypeBuilding = miGetThingsOfTypeBuilding;
                MethodInfo miAll = AccessTools.Method(typeof(ListerThings), "get_AllThings", new Type[0]);
                miGetAllThings = miAll;
                if (miAll != null)
                    dGetAllThings = (Func<ListerThings, List<Thing>>)Delegate.CreateDelegate(
                        typeof(Func<ListerThings, List<Thing>>), miAll);
                fStateHashByGroup = AccessTools.Field(typeof(ListerThings), "stateHashByGroup");
                miGetIndexedBuildings = AccessTools.Method(typeof(G6995), "GetIndexedBuildings",
                    new Type[] { typeof(ListerThings) });
                if (miGetThingsOfTypeBuilding == null || miGetAllThings == null || dGetAllThings == null ||
                    fStateHashByGroup == null || miGetIndexedBuildings == null)
                {
                    resolveDiagnostic = "宿主成员缺失（GetThingsOfType/AllThings/stateHashByGroup/本模块替换实现）";
                    resolved = 2; return false;
                }
                if (fStateHashByGroup.FieldType != typeof(int[]))
                {
                    resolveDiagnostic = "stateHashByGroup 字段类型异常：" + fStateHashByGroup.FieldType.ToString();
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (AmbiguousMatchException ame)
            {
                resolveDiagnostic = "AmbiguousMatchException: " + ame.Message;
                resolved = 2; return false;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        // ── Validate：锚点断言，锚点不符即自 Block ────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6995要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6995仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G6995 anchor fail: Targets()=" + tg.Length + "，要求1（Verse.RegionProcessorClosestThingReachable::RegionProcessor(Verse.Region)）";
            if (!EnsureResolved()) return "G6995 anchor fail: " + resolveDiagnostic + "，Block.";

            MethodBody mb = MRegionProcessor.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            if (il == null) return "G6995 anchor fail: RegionProcessor 方法体不可读，Block.";
            if (il.Length != ExpectedHostCodeSize)
                return "G6995 anchor fail: RegionProcessor codeSize=" + il.Length + "，要求" + ExpectedHostCodeSize + "（宿主形状变了），Block.";

            List<G240.Ins> body;
            string why;
            if (!TryDecode(MRegionProcessor, out body, out why))
                return "G6995 anchor fail: RegionProcessor IL 解码失败：" + why;

            int nAnchor = CountGetThingsOfType(body);
            if (nAnchor != 1)
                return "G6995 anchor fail: RegionProcessor 内 GetThingsOfType<Building> 命中数=" + nAnchor + "，要求1（改写锚点），Block.";

            // 负对照：宿主方法体内不应出现第二个 GetThingsOfType 泛型调用（防止锚点匹配判据放宽）。
            int nAnyGet = 0;
            foreach (G240.Ins c in body)
            {
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase mb2 = c.operand as MethodBase;
                if (mb2 == null) continue;
                if (mb2.DeclaringType == typeof(ListerThings) && mb2.Name == "GetThingsOfType") nAnyGet++;
            }
            if (nAnyGet != 1)
                return "G6995 anchor fail: RegionProcessor 内 ListerThings::GetThingsOfType 调用总数=" + nAnyGet + "，要求1，Block.";

            return null;
        }

        // ── Transpiler：只改写一条指令；锚点不是恰好 1 ⇒ 原样放行（NOP 放行安全降级）──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (!EnsureResolved() || resolved != 1 || miGetIndexedBuildings == null) return body;
            try
            {
                int n = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction ci = body[i];
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (!IsGetThingsOfTypeBuilding(ci.operand as MethodBase)) continue;
                    n++;
                }
                if (n != 1) { IL.One(State, n); return body; }
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction ci = body[i];
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (!IsGetThingsOfTypeBuilding(ci.operand as MethodBase)) continue;
                    ci.opcode = OpCodes.Call;
                    ci.operand = miGetIndexedBuildings;
                    hits++;
                }
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G6995.改写/" + Gate.Desc(ex));
                // 异常时返回全新 IL.Copy(instructions)，禁止回落已半改写的 body。
                return IL.Copy(instructions);
            }
            return body;
        }

        private static bool IsGetThingsOfTypeBuilding(MethodBase mb)
        {
            MethodInfo mi = mb as MethodInfo;
            if (mi == null) return false;
            if (mi.DeclaringType != typeof(ListerThings)) return false;
            if (mi.Name != "GetThingsOfType") return false;
            if (!mi.IsGenericMethod) return false;
            Type[] ga = mi.GetGenericArguments();
            return ga.Length == 1 && ga[0] == typeof(Building);
        }

        private static int CountGetThingsOfType(List<G240.Ins> body)
        {
            int n = 0;
            foreach (G240.Ins c in body)
            {
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                if (IsGetThingsOfTypeBuilding(c.operand as MethodBase)) n++;
            }
            return n;
        }

        public static string Report()
        {
            return "G6995 改写=" + hits + "｜缓存命中=" + cacheHits + "｜重建=" + rebuilds + "｜遍历=" + scanned + "｜退回原版=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            hits = cacheHits = rebuilds = scanned = fallbacks = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6995 改写次数=" + hits + "｜缓存命中=" + cacheHits + "｜清单重建=" + rebuilds +
                   "｜AllThings实际遍历项=" + scanned + "｜退回原版=" + fallbacks + "｜故障=" + faults +
                   "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        // 【需登记】（本模块不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  ① ModuleProbe.cs Manifest 追加行：
        //     new ManifestRow("G6995", typeof(G6995), nameof(G6995.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6995.Bind"),
        //  ② build-17.rsp 追加行（带双引号绝对路径，形态同 G6991）：
        
        //  ③ Core.cs 共存表：本模块无直接重叠（G2480 走 Room::ContainedThings→GetThingsOfType，路径不同）；
        //     与 G05 无共用挂载点。复核请用 ModuleProbe.Manifest 全量，不要 grep 粗筛。
        

        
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
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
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
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;
            t[0x1F] = 2;
            t[0x22] = 5;
            t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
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

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G6995", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G6995", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(il, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToSingle(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd)); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd)); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}