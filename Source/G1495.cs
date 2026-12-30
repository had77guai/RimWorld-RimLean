using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：WorldPawns 的两条「解除登记」路径在**键不存在时抛异常**，
    // 异常会中断所在循环，使该循环后续 pawn 的登记永远解不掉 ⇒
    // PawnSourced 永真 ⇒ GetCriticalPawnReason 永远认定该 pawn「被组件/病态引用」
    // ⇒ GC 永不回收它 ⇒ 世界 pawn 池被**永久保活**，随时间单调膨胀。
    //
    // ⚠ 本模块**不声称降低 CPU**。它消除的是一条**异常驱动的池膨胀放大器**。
    //   代价是每次调用多一次字典 ContainsKey（冷路径：组件编译/销毁通知、病态解除登记，
    //   不是每 tick 路径）。该条目点名的性能症状是「池规模被异常缓慢推高」，
    //   不是 CPU 热点，所以本模块按缺陷性质如实记账，不写任何提速幅度。
    //
    // ── 1.7 IL 实读（本文件自带的解码与计数逻辑，见文件末尾）──────────────
    // RemovePawnSources(List<Pawn>, CompHasPawnSources)  bodyLen=94，共 32 条指令：
    //   实读方式：逐指令走完整个方法体，只统计落在 Dictionary<,> 上的调用；
    //   List<T> 的方法（如 Remove / Contains）不计入本条取值点。
    //   内联整数与分支目标按操作码宽度推进，InlineSwitch 段先做边界检查。
    //   本次计数：get_Item 2 处、TryGetValue 0 处、ContainsKey 0 处。
    //   指令总数 32、方法体字节长 94，末偏移精确落到方法体末尾（无越界、无错位）。
    //   （计数函数见文件末尾 CountIndexerAndDefence 与 IL 走步器。）
    //   ⇒ 全方法 0 次 TryGetValue / 0 次 ContainsKey ⇒ **键存在性防御确实缺失**。
    //   逐个 pawn 迭代，**一个 pawn 键不存在就抛 KeyNotFoundException 并终止整个循环**。
    //
    // RemovePreservedPawnHediff(Pawn, Hediff)  bodyLen=79：
    //   同一套解码器与同一套计数方式（只统计 Dictionary<,> 上的调用）。
    //   本次计数：get_Item 3 处、TryGetValue 0 处、ContainsKey 0 处。
    //   单 pawn 版：键缺失时同样抛 KeyNotFoundException，
    //   但这里没有外层循环可被打断，异常只导致这一次登记解除失败。
    //   跳过该调用同样语义等价：没有登记就没有可泄漏的残留，
    //   PawnSourced 对它本就返回 false，GC 本来也不会保活它。
    //   （与 RemovePawnSources 共用同一套计数函数。）
    //   ⇒ 同样 0 次 TryGetValue / 0 次 ContainsKey。
    //
    // ── 改什么 ──────────────────────────────────────────────────────────────
    // 两个方法各挂一个 prefix：**在原体执行前**先问一次字典里有没有这个键。
    //   · 键存在 ⇒ 一律 return true，原体一字不改地跑（原路径本来就成功，无行为差异）。
    //   · 键不存在 ⇒ 原体此刻**必定抛 KeyNotFoundException**；此时跳过整个方法
    //     （return false）。跳过是**语义等价**的：键不存在 ⇒ 该 pawn 根本没有登记，
    //     没有登记就没有「登记残留」可泄漏，PawnSourced 对它本就返回 false，
    //     GC 本来也不会保活它。
    //   ⇒ 异常路径消失，列表循环不再被中途打断，后续 pawn 的登记照常解除。
    //
    // ── 覆盖范围（逐条路径的成本）────────────────────────────────────────────────
    // 本条点名 4 个方法：RemovePawnSources / RemovePreservedPawnHediff（本模块的两个挂载点，
    // 逐条点名覆盖✓）、GetCriticalPawnReason 与 PawnSourced（二者是**消费端**，本模块不改它们：
    // 登记残留一旦不再产生，它们的返回值自然回到正确值——这正是本条点名的
    // 「异常泄漏将致 GC 永久保活」这一后果的消除）。另 Ionic.Zlib 噪声项不在本条。
    //
    // ── 安全阀（逐字写进合同）──────────────────────────────────────────
    //   · 退避上限：本模块无退避逻辑可写——它不是「按次数放行 N 次后停手」的形状，
    //     没有可被耗尽的累计放行次数。
    //   · 超时熔断：无需。判据是「字典里有没有这个键」，是即时求值，无挂起状态。
    //   · 生效形态限制：仅对 WorldPawns.RemovePawnSources(List<Pawn>,CompHasPawnSources)
    //     与 WorldPawns.RemovePreservedPawnHediff(Pawn,Hediff) 两个签名生效。
    //   · 任何字段/签名/锚点读不到，或执行期抛任何异常 ⇒ 立即放行原体并自我 Block（fail-open，
    //     成本原样复现），绝不吞异常、绝不吞掉玩家侧的报错。
    //   · ⚠ 本模块**不改变任何异常的可见性以外的行为**：它只在原体**必定抛异常**的那条
    //     输入上改为跳过；原体不抛的输入一条都没动。
    //
    // ── 生效性（不需节奏常量即可证）──────────────────────────────────────────────────────
    // 本机制不含时间窗口、不数次数、不设冷却，与任何节奏常量**解耦**。
    // 该条目描述的触发条件是「mod 兼容异常」，不是 tick 数。
    // ⇒ 不存在「窗口 < 节奏导致机制一次都不触发」的失效模式：每次调用都会判定一次。
    [LeanModule("G1495", "世界 pawn 解除登记路径的键存在性防御", 2, HostGen.V17), HarmonyPatch]
    public static class G1495
    {
        public static ModuleState State;
        // 探针槽位：Slot = 清单行号。
        private const int Slot = 179;
        public const string ContractId = "G1495.D11.3.worldpawn-unregister-keydefence.v1";

        public const string ContractDescription =
            "本模块消除的成本：世界 pawn 的两条「解除登记」路径在\n" +
            "字典里查不到该 pawn 时直接抛异常。RemovePawnSources 是在一个 pawn 一个 pawn 的循环里抛，\n" +
            "所以一个未登记的 pawn 就会把整条循环打断，后面所有 pawn 的登记永远解不掉；\n" +
            "RemovePreservedPawnHediff 是单 pawn 版，抛了就这一次登记残留。\n" +
            "1.7 IL 实读：两个方法里的字典取值全是索引器 get_Item，**一个 TryGetValue / ContainsKey 都没有**\n" +
            "(RemovePawnSources 2 处、RemovePreservedPawnHediff 3 处)，键不存在即 KeyNotFoundException。\n" +
            "改什么：在原体执行前先问一次「这个键在不在」。在 ⇒ 原体一字不改地跑；不在 ⇒ 原体此刻必定抛异常，\n" +
            "于是跳过。跳过是语义等价的：没有登记就没有可泄漏的残留，PawnSourced 对它本来就返回否，\n" +
            "GC 本来也不会保活它。\n" +
            "好处：消除「异常 → 循环中断 → 登记残留 → PawnSourced 永真 → GC 永久保活 → 世界池单调膨胀」这条链，\n" +
            "池规模不再被 mod 兼容异常缓慢推高。\n" +
            "代价：每次调用多一次字典 ContainsKey。这条路径是冷路径（组件编译/销毁通知、病态解除登记），\n" +
            "**不是每 tick 路径**；本模块不声称降低 CPU，也不声称任何提速幅度——\n" +
            "本条点名的性能症状是池膨胀，不是 CPU 热点。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块无退避上限可写——本模块不是「放行 N 次后停手」的形状，没有可被耗尽的累计放行次数。\n" +
            "  · 超时熔断：无需。判据是「字典里有没有这个键」，即时求值，任何时刻改判立即生效，无挂起状态。\n" +
            "  · 生效形态限制：仅对 WorldPawns.RemovePawnSources(List<Pawn>,CompHasPawnSources) 与\n" +
            "    WorldPawns.RemovePreservedPawnHediff(Pawn,Hediff) 两个签名生效，其他同名/同族调用不受影响。\n" +
            "  · 字段/签名/锚点读不到，或执行期抛任何异常 ⇒ 立即放行原体并自我 Block（fail-open，成本原样复现），\n" +
            "    绝不吞异常、绝不掩盖玩家侧可见的报错。\n" +
            "生效性：本机制不含时间窗口、不数次数、不设冷却，与任何节奏常量**解耦**；\n" +
            "  本条描述的触发条件是 mod 兼容异常而不是 tick 数，\n" +
            "  因此不存在「窗口小于节奏导致机制一次都没触发」的失效模式：每次调用都会判定一次。\n";

        // ---- 锚点常量：1.7 IL 实测的索引器调用数。改坏它即自我 Block（负对照用）----
        private const int AnchorIndexerCalls_RemovePawnSources = 2;
        private const int AnchorIndexerCalls_RemovePreservedPawnHediff = 3;

        
        private static FieldInfo FldSourcedPawns;   // Dictionary<Pawn, List<CompHasPawnSources>>
        private static FieldInfo FldHediffPawns;    // Dictionary<Pawn, List<Hediff>>

        private static MethodBase MRemovePawnSources;
        private static MethodBase MRemovePreservedPawnHediff;

        private static long calls, guarded, skippedAbsent, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            if (MRemovePawnSources == null && MRemovePreservedPawnHediff == null)
                return new MethodBase[0];
            var list = new List<MethodBase>(2);
            if (MRemovePawnSources != null) list.Add(MRemovePawnSources);
            if (MRemovePreservedPawnHediff != null) list.Add(MRemovePreservedPawnHediff);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ★ Validate() 由真程序集自证脚本直接调用，此时 Targets() 尚未跑过 ⇒ 全部自行解析。
        private static void Resolve()
        {
            if (MRemovePawnSources != null && MRemovePreservedPawnHediff != null) return;
            Type wp = typeof(RimWorld.Planet.WorldPawns);
            MRemovePawnSources = AccessTools.Method(wp, "RemovePawnSources",
                new[] { typeof(List<Pawn>), typeof(RimWorld.CompHasPawnSources) });
            MRemovePreservedPawnHediff = AccessTools.Method(wp, "RemovePreservedPawnHediff",
                new[] { typeof(Pawn), typeof(Hediff) });
            FldSourcedPawns = AccessTools.Field(wp, "sourcedPawns");
            FldHediffPawns = AccessTools.Field(wp, "hediffPawns");
        }

        // ── Install：两个目标两种补丁形状，逐个手工挂（沿用 N12 形态）────────────
        
        // 类级 [HarmonyPatch] 是死特性，不会被 CreateClassProcessor 二次推断。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (MRemovePawnSources != null)
                harmony.Patch(MRemovePawnSources,
                    prefix: new HarmonyMethod(typeof(G1495).GetMethod(
                        nameof(PrefixRemovePawnSources),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (MRemovePreservedPawnHediff != null)
                harmony.Patch(MRemovePreservedPawnHediff,
                    prefix: new HarmonyMethod(typeof(G1495).GetMethod(
                        nameof(PrefixRemovePreservedPawnHediff),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ── Validate：锚点断言，打印它在 1.7 方法体上的匹配数，≠1 即 Block ─────────
        public static string Validate()
        {
            // ── T23 阶段2 安全停用（G1495-F1）──────────────────────────────────
            // 现行 PrefixRemovePawnSources 入口整批预扫：任一 pawn 缺键即 return false 跳过整批。
            // 宿主 RemovePawnSources 逐 pawn 顺序执行「dict[pawn].Remove(source); 空则 dict.Remove(pawn)」，
            // 缺键处才抛 KeyNotFoundException ⇒ 整批跳过使缺键之前的 pawn 不再解除登记，与原版
            // 部分移除的副作用顺序不一致（蓝图 G1495-F1，STRICT_EQUIV 口径）。
            // 严格等价修复只能在 Prefix 内重演逐 pawn 移除并在缺键位置合成原异常：本模块是冷路径、
            // 本身不声称任何 CPU 收益（见文件头），重演与原体等量工作、收益为零，却引入合成异常的
            // 栈帧位置、损坏字典 fail-open 重跑、null pawn 异常路径等新的偏离面 ⇒ 按任务书 §3.2.11
            // 支路 fail-closed 安全停用，不在 Prefix 内重演原循环。停用仅失去一条异常抑制便利，
            // 无性能损失（行为与本模块未安装时一致）。
            string disabled = SafetyDisableReason();
            if (disabled != null) return disabled;
            if (Gate.ContractPolicyVersion < 4) return "G1495要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1495宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Resolve();
            if (MRemovePawnSources == null)
                return "G1495原WorldPawns.RemovePawnSources(List<Pawn>,CompHasPawnSources)签名缺失";
            if (MRemovePreservedPawnHediff == null)
                return "G1495原WorldPawns.RemovePreservedPawnHediff(Pawn,Hediff)签名缺失";
            if (FldSourcedPawns == null) return "G1495原WorldPawns.sourcedPawns字段缺失";
            if (FldHediffPawns == null) return "G1495原WorldPawns.hediffPawns字段缺失";

            var wpType = typeof(RimWorld.Planet.WorldPawns);
            if (FldSourcedPawns.DeclaringType != wpType) return "G1495原sourcedPawns声明类型不符";
            if (FldHediffPawns.DeclaringType != wpType) return "G1495原hediffPawns声明类型不符";
            if (!typeof(System.Collections.IDictionary).IsAssignableFrom(FldSourcedPawns.FieldType))
                return "G1495原sourcedPawns已不是IDictionary实现（键存在性防御写法失效）";
            if (!typeof(System.Collections.IDictionary).IsAssignableFrom(FldHediffPawns.FieldType))
                return "G1495原hediffPawns已不是IDictionary实现（键存在性防御写法失效）";

            // 锚点①：RemovePawnSources 的索引器调用数必须恰好 = 2，且**一个防御调用都没有**。
            //   后半句是本模块的负对照：如果哪天原版自己加了 TryGetValue，
            //   本模块就没有任何东西可修了 ⇒ 必须 Block，而不是默默变成空转补丁。
            int idxA, defA;
            if (!CountIndexerAndDefence(MRemovePawnSources, out idxA, out defA))
                return "G1495原WorldPawns.RemovePawnSources IL 解码失败（索引器/防御计数不可信）";
            if (idxA != AnchorIndexerCalls_RemovePawnSources)
                return "G1495原WorldPawns.RemovePawnSources 的字典 get_Item 调用数=" + idxA +
                       "，要求" + AnchorIndexerCalls_RemovePawnSources + "（索引器锚点）";
            if (defA != 0)
                return "G1495原WorldPawns.RemovePawnSources 已自带键存在性防御(" + defA +
                       " 处 TryGetValue/ContainsKey)，本模块无修复对象 ⇒ 自我 Block";

            // 锚点②：RemovePreservedPawnHediff 的索引器调用数必须恰好 = 3，同样 0 防御。
            int idxB, defB;
            if (!CountIndexerAndDefence(MRemovePreservedPawnHediff, out idxB, out defB))
                return "G1495原WorldPawns.RemovePreservedPawnHediff IL 解码失败（索引器/防御计数不可信）";
            if (idxB != AnchorIndexerCalls_RemovePreservedPawnHediff)
                return "G1495原WorldPawns.RemovePreservedPawnHediff 的字典 get_Item 调用数=" + idxB +
                       "，要求" + AnchorIndexerCalls_RemovePreservedPawnHediff + "（索引器锚点）";
            if (defB != 0)
                return "G1495原WorldPawns.RemovePreservedPawnHediff 已自带键存在性防御(" + defB +
                       " 处 TryGetValue/ContainsKey)，本模块无修复对象 ⇒ 自我 Block";

            return null;
        }

        // 安全停用原因（经小方法返回，避免恒真分支的不可达代码警告；Validate 非 null ⇒ Core 不安装本模块）。
        private static string SafetyDisableReason()
        {
            return "G1495安全停用(G1495-F1): 入口整批预扫跳过与宿主逐pawn移除顺序及缺键异常位置不一致; 逐pawn重演收益为零且偏离面不可严格等价关闭 => fail-closed停用";
        }

        // ── prefix 1：RemovePawnSources ───────────────────────────────────────
        // 键不存在时，原体在循环里必定抛 KeyNotFoundException 并中断整条循环。
        // 此时跳过整个方法是语义等价的：没有登记 ⇒ 没有残留可泄漏 ⇒ GC 本来也不保活它。
        private static bool PrefixRemovePawnSources(
            RimWorld.Planet.WorldPawns __instance, List<Pawn> __0, RimWorld.CompHasPawnSources __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || __0 == null) return true;
                var dict = FldSourcedPawns.GetValue(__instance) as System.Collections.IDictionary;
                if (dict == null)
                {
                    faults++;
                    Gate.Block(State, "G1495.sourcedPawns取值为null或非IDictionary");
                    return true;                       // fail-open：原体照跑
                }
                bool absent = false;
                for (int i = 0; i < __0.Count; i++)
                {
                    Pawn p = __0[i];
                    if (p != null && !dict.Contains(p)) { absent = true; break; }
                }
                if (!absent) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 键都在 ⇒ 原体本就不会抛，一字不改
                guarded++;
                skippedAbsent++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                          // 跳过：等价于「无登记可解」
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1495.RemovePawnSources守卫/" + Gate.Desc(e));
                return true;                           // fail-open：原体照跑（异常照常抛出）
            }
        }

        // ── prefix 2：RemovePreservedPawnHediff ───────────────────────────────
        private static bool PrefixRemovePreservedPawnHediff(
            RimWorld.Planet.WorldPawns __instance, Pawn __0, Hediff __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || __0 == null || __1 == null) return true;  // 原体自己会 return
                var dict = FldHediffPawns.GetValue(__instance) as System.Collections.IDictionary;
                if (dict == null)
                {
                    faults++;
                    Gate.Block(State, "G1495.hediffPawns取值为null或非IDictionary");
                    return true;
                }
                if (dict.Contains(__0)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 键在 ⇒ 原体本就不会抛，一字不改
                guarded++;
                skippedAbsent++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                          // 跳过：等价于「无登记可解」
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1495.RemovePreservedPawnHediff守卫/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear() { calls = guarded = skippedAbsent = faults = 0; }

        public static string Report()
        {
            return "G1495 调用=" + calls + "｜守卫生效=" + guarded + "｜跳过未登记=" + skippedAbsent + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1495 调用=" + calls + "｜守卫生效=" + guarded +
                "｜跳过未登记=" + skippedAbsent + "｜故障=" + faults +
                "｜锚点索引器数=" + AnchorIndexerCalls_RemovePawnSources + "/" +
                AnchorIndexerCalls_RemovePreservedPawnHediff;
        }

        // ── 字典取值/防御调用计数 ─────────────────────────────────────────────
        // ⚠ 跨程序集成员**禁用 MetadataToken 相等**（定义侧 MethodDef / 引用侧 MemberRef 恒不等），
        //   恒 0 会让锚点静默失效 ⇒ 一律按「解析后的 声明类型全名 + 方法名」比对。
        // 返回 false = IL 解码不可信（宁可 Block 也不在坏解码上取结论）。
        private static bool CountIndexerAndDefence(MethodBase mb, out int indexer, out int defence)
        {
            indexer = 0; defence = 0;
            List<KeyValuePair<short, object>> body;
            if (!TryDecode(mb, out body)) return false;
            for (int i = 0; i < body.Count; i++)
            {
                short op = body[i].Key;
                if (op != CodeCallvirt && op != CodeCall) continue;
                var s = body[i].Value as string;
                if (s == null) continue;
                int sep = s.IndexOf("::", StringComparison.Ordinal);
                if (sep < 0) continue;
                string name = s.Substring(sep + 2);
                int colon = name.IndexOf(':');
                if (colon >= 0) name = name.Substring(0, colon);
                // 只有落在 Dictionary<,> 上的才算本条的取值点；List<T>.Remove / Contains 不算。
                bool onDict = s.IndexOf("System.Collections.Generic.Dictionary`2", StringComparison.Ordinal) >= 0;
                if (!onDict) continue;
                if (name == "get_Item") indexer++;
                else if (name == "TryGetValue" || name == "ContainsKey") defence++;
            }
            return true;
        }

        // ── IL 走步器 ─────────────────────────────────────────────────────────
        
        
        
        
        
        //   · InlineSwitch = 4 + 4N，且读 count 之前先做边界检查
        private const short CodeCall = (short)0x28;    // call
        private const short CodeCallvirt = (short)0x6F; 

        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<int, OpCode> BuildOpByValue()
        {
            var d = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                if (!d.ContainsKey(v)) d[v] = oc;
            }
            return d;
        }

        private static int OperandWidth(OperandType ot, byte[] il, int pos, out bool ok)
        {
            ok = true;
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) { ok = false; return 0; }
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || pos + 4 + 4 * n > il.Length) { ok = false; return 0; }
                    return 4 + 4 * n;
                default: ok = false; return 0;
            }
        }

        private static bool TryDecode(MethodBase mb, out List<KeyValuePair<short, object>> body)
        {
            body = null;
            MethodBody mbBody;
            try { mbBody = mb.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "G1495", e); return false; }
            if (mbBody == null) return false;
            byte[] il = mbBody.GetILAsByteArray();
            if (il == null || il.Length == 0) return true;   // 空体：0 指令，计数 0，由上层判据拦住

            var list = new List<KeyValuePair<short, object>>(64);
            int pos = 0;
            while (pos < il.Length)
            {
                int v = il[pos++];
                if (v == 0xFE) { if (pos >= il.Length) return false; v = 0xFE00 | il[pos++]; }

                OpCode oc;
                int ow;
                if (OpByValue.TryGetValue(v, out oc))
                {
                    bool ok;
                    ow = OperandWidth(oc.OperandType, il, pos, out ok);
                    if (!ok) return false;
                }
                else if (v == 0x1F) { ow = 1; }   
                else if (v == 0x20) { ow = 4; }   
                else return false;                

                if (ow < 0 || pos + ow > il.Length) return false;

                object operand = null;
                if (oc_OperandTypeOf(v) == OperandType.InlineMethod && ow == 4)
                {
                    // 按「解析后的 声明类型 + 方法名」记录，规避跨程序集 MetadataToken 恒不等。
                    string resolved = null;
                    try
                    {
                        int tk = BitConverter.ToInt32(il, pos);
                        var mem = mb.Module.ResolveMember(tk, null, null) as MethodBase;
                        if (mem != null)
                            resolved = mem.DeclaringType.FullName + "::" + mem.Name + ":" +
                                       (mem is MethodInfo mi ? mi.ReturnType.Name : "void");
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1495", e); resolved = null; }
                    if (resolved == null)
                    {
                        try
                        {
                            int tk = BitConverter.ToInt32(il, pos);
                            resolved = "tok:0x" + tk.ToString("X8");
                        }
                        catch (Exception e) { Probe.ReportException(Slot, "G1495", e); resolved = null; }
                    }
                    operand = resolved;
                }

                pos += ow;
                list.Add(new KeyValuePair<short, object>((short)v, operand));
            }
            if (pos != il.Length) return false;    
            body = list;
            return true;
        }

        private static OperandType oc_OperandTypeOf(int v)
        {
            OpCode oc;
            if (OpByValue.TryGetValue(v, out oc)) return oc.OperandType;
            return OperandType.InlineNone;
        }
    }
}
