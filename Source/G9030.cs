using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G9030 · 装备优化派工的负结果记忆（Tier_S1_Fast · Batch_06 [024/174]）
    //
    // 补丁目标：RimWorld.JobGiver_OptimizeApparel::TryGiveJob(Pawn)
    
    
    //
    // 消除的这部分成本：
    //   每次真正进入方法体都做一遍全图衣物普查（listerThings.GetAllThings + 搬运源嵌套枚举），
    //   再对每个候选衣物做评分（ApparelScoreGain -> ApparelScoreRaw：多次 GetStatValue、
    //   需求条目与头衔全表遍历）与可达/预定判定（CanReserveAndReach，含寻路）。
    //   一套扫完若没有更优装备，结果被丢弃并只把下次检查推到 6000~9000 tick 之后；
    //   期间同一 pawn 的衣物、随身装备、地图衣物集合若毫无变化，这一整套重算是纯重复。
    //
    // 机制：per-小人 的负结果记忆 + 一次跳过。
    //   原方法落空（thing == null）时记一笔「该签名下扫过且没结果」，并武装一次跳过：
    //   下一次调用若廉价签名逐位相同，则跳过整段普查与评分，但仍逐字复刻原版落空尾巴。
    //
    // 严格等价性论证（跳过路径）：
    //   ① 原方法落空尾巴是 SetNextOptimizeTick(pawn)，其唯一内容是
    
    //      本模块用反射调用同一个 SetNextOptimizeTick（不自行硬编码 6000/9000），
    //      => 随机数流消耗点数、顺序与字段写入值与原版逐位相同；
    
    //      故在落空前提下跳过不改变随机数流；
    //   ③ 跳过时 __result 置 null，与原版落空写出值逐字相同；
    //   ④ 方法体内对静态 tmp 容器的清空（tmpApparelList.Clear 等）只是清空，跳过不改变可观察状态
    //      （这些容器在每次使用时都会先 Clear 再填充）。
    //   唯一可观察差异：签名不变时，pawn 穿上一件更优衣物最多晚一个检查周期（跳过额度=1，随后强制放行）。
    //
    // 安全阀：Gate.CanUse 为假、签名不符、额度用完、表项缺失、SetNextOptimizeTick 解析失败
    //   一律放行原体；任何反射/类型/主机异常 => faults++、Gate.Block，当前调用仍回落原生执行。
    //
    // 覆盖：只覆盖 TryGiveJob 自身的重复普查与评分；不改 Handle 内层方法、不改枚举顺序、
    //   不写存档字段、不改宿主字段。穿戴/卸下的真实写入全部留在原体。
    // =====================================================================
    [LeanModule("G9030", "装备优化派工的负结果记忆", 1, HostGen.V17), HarmonyPatch]
    public static class G9030
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（572）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 569;
        public const string ContractId = "G9030.CoreSimAI.apparel-optimize-negative-cache.v1";
        public const string ContractDescription =
            "改什么：RimWorld.JobGiver_OptimizeApparel::TryGiveJob(Pawn)（1326B/428 INSNS/105 calls）"
            + "每次真正进入方法体都做全图衣物普查、逐候选评分（含 GetStatValue、需求与头衔全表遍历）"
            + "与可达/预定判定，扫完无更优装备即丢弃结果、只把下次检查推后 6000~9000 tick。"
            + "本模块给它记一笔负结果，并在廉价签名不变时跳过一次完整普查。\n"
            + "（目标：RimWorld.JobGiver_OptimizeApparel::TryGiveJob(Verse.Pawn)）。\n"
            + "怎么保证行为不变：跳过时用反射调用原版自己的 SetNextOptimizeTick(pawn)，"
            + "因此 Random 消耗点数/顺序与 mindState.nextApparelOptimizeTick 写入值都与原版落空逐位相同；"
            + "原方法体内除该调用外无任何 Rand。签名含小人位置、地图、穿着衣物（id/def/耐久）、"
            + "随身武器、着装政策与地图衣物集合（数量/id 和/耐久和/def 和），任一项变化立即失效并重跑原链。\n"
            + "好处：被跳过的那一次省下全图衣物普查、逐候选评分与寻路可达判定。\n"
            + "代价：签名不变时，穿上一件更优衣物最多晚一个检查周期（跳过额度=1，随后强制放行）。\n"
            + "安全网：Gate 关闭、签名不符、额度耗尽、表项缺失一律走原体；任何异常 => 记 faults、Gate.Block，"
            + "当前调用仍回落原生执行。";

        // 跳过额度与表规模上限（有界正面缓存：条目数封顶，超出即整表清空）。
        private const int SkipAttempts = 1;
        private const int MaxEntries = 4096;

        private struct Rec
        {
            public long Sig;
            public int SkipLeft;
        }

        private static MethodInfo targetMethod;
        private static MethodInfo setNextOptimizeTick;
        private static bool resolved;

        private static readonly Dictionary<int, Rec> Table = new Dictionary<int, Rec>();

        [ThreadStatic] private static bool skippedThisCall;

        private static long calls, skips, passes, cleared, prunes, faults;

        private static MethodInfo Resolve()
        {
            if (resolved) return targetMethod;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(JobGiver_OptimizeApparel), "TryGiveJob", new[] { typeof(Pawn) });
            setNextOptimizeTick = AccessTools.Method(typeof(JobGiver_OptimizeApparel), "SetNextOptimizeTick", new[] { typeof(Pawn) });
            return targetMethod;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            MethodInfo m = Resolve();
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：靶由 Resolve 在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            MethodInfo target = Resolve();
            if (harmony == null || target == null) return;
            MethodInfo pre = typeof(G9030).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            MethodInfo post = typeof(G9030).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(target, prefix: new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        // 廉价签名：只做 O(n) 只读算术，不做任何评分、可达性判定或字符串构造。
        private static long ComputeSignature(Pawn pawn)
        {
            long h = 17;
            h = h * 31 + pawn.thingIDNumber;
            IntVec3 pos = pawn.Position;
            h = h * 31 + pos.x;
            h = h * 31 + pos.z;
            h = h * 31 + (int)pawn.gender;
            Map map = pawn.Map;
            if (map != null) h = h * 31 + map.uniqueID;

            Pawn_EquipmentTracker eq = pawn.equipment;
            ThingWithComps primary = eq != null ? eq.Primary : null;
            h = h * 31 + (primary != null ? primary.thingIDNumber : 0);

            Pawn_OutfitTracker outfits = pawn.outfits;
            if (outfits != null)
            {
                ApparelPolicy policy = outfits.CurrentApparelPolicy;
                h = h * 31 + (policy != null ? RuntimeHelpers.GetHashCode(policy) : 0);
            }

            Pawn_ApparelTracker ap = pawn.apparel;
            if (ap != null)
            {
                List<Apparel> worn = ap.WornApparel;
                for (int i = 0; i < worn.Count; i++)
                {
                    Apparel a = worn[i];
                    if (a == null) continue;
                    h = h * 31 + a.thingIDNumber;
                    h = h * 31 + a.def.shortHash;
                    h = h * 31 + a.HitPoints;
                }
            }

            if (map != null)
            {
                List<Thing> all = map.listerThings.ThingsInGroup(ThingRequestGroup.Apparel);
                if (all != null)
                {
                    h = h * 31 + all.Count;
                    for (int i = 0; i < all.Count; i++)
                    {
                        Thing t = all[i];
                        if (t == null) continue;
                        h = h * 31 + t.thingIDNumber;
                        h = h * 31 + t.def.shortHash;
                        h = h * 31 + t.HitPoints;
                    }
                }
            }
            return h;
        }

        [HarmonyPrefix]
        private static bool Prefix(JobGiver_OptimizeApparel __instance, Pawn pawn, ref Job __result)
        {
            skippedThisCall = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (__instance == null || pawn == null || pawn.Map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (pawn.outfits == null || pawn.apparel == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 调试路径会构造字符串并写静态 debugSb，一律交还原体。
                if (DebugViewSettings.debugApparelOptimize) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (setNextOptimizeTick == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Rec rec;
                if (!Table.TryGetValue(pawn.thingIDNumber, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 只在已武装时才算签名：未武装的调用（含被 tick 门直接拒绝的绝大多数）零额外开销。
                long sig = ComputeSignature(pawn);
                if (rec.Sig != sig) { if (meter) ModuleProbe.Miss(Slot); return true; }

                rec.SkipLeft = rec.SkipLeft - 1;
                Table[pawn.thingIDNumber] = rec;
                // 逐字复刻原版落空尾巴：同一个 SetNextOptimizeTick（Rand 消耗 + 字段写入）。
                setNextOptimizeTick.Invoke(null, new object[] { pawn });
                skips++;
                skippedThisCall = true;
                __result = null;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9030.装备优化门/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(JobGiver_OptimizeApparel __instance, Pawn pawn, Job __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null || pawn == null || pawn.Map == null) return;
                if (__result != null)
                {
                    if (Table.Remove(pawn.thingIDNumber)) cleared++;
                    return;
                }
                passes++;
                Rec rec;
                Table.TryGetValue(pawn.thingIDNumber, out rec);
                // 只在落空（即真跑过昂贵普查）时才算签名并武装，热路径不承担该开销。
                rec.Sig = ComputeSignature(pawn);
                rec.SkipLeft = SkipAttempts;
                if (Table.Count >= MaxEntries)
                {
                    Table.Clear();
                    prunes++;
                }
                Table[pawn.thingIDNumber] = rec;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9030.记账/" + Gate.Desc(e));
            }
        }

        private static string DescribeParams(ParameterInfo[] ps)
        {
            if (ps == null || ps.Length == 0) return "()";
            string s = "(";
            for (int i = 0; i < ps.Length; i++)
            {
                if (i > 0) s += ",";
                s += ps[i].ParameterType == null ? "?" : ps[i].ParameterType.Name;
            }
            return s + ")";
        }

        
        private static int CountCallToken(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte b0 = (byte)(t & 0xFF);
            byte b1 = (byte)((t >> 8) & 0xFF);
            byte b2 = (byte)((t >> 16) & 0xFF);
            byte b3 = (byte)((t >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9030 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGeneration + "）";
            MethodInfo m = Resolve();
            if (m == null)
                return "G9030 目标方法缺失 JobGiver_OptimizeApparel.TryGiveJob(Pawn)";
            if (m.IsStatic)
                return "G9030 目标方法应为实例方法（this 不占 __0、须用 __instance），实测 IsStatic=true";
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn))
                return "G9030 目标形参不符：要求 (Pawn)，实测 " + DescribeParams(ps);
            if (m.ReturnType != typeof(Job))
                return "G9030 目标返回类型不是 Verse.AI.Job，实测 " + m.ReturnType.Name;
            if (setNextOptimizeTick == null)
                return "G9030 反射成员缺失 JobGiver_OptimizeApparel.SetNextOptimizeTick(Pawn)";
            if (!setNextOptimizeTick.IsStatic)
                return "G9030 SetNextOptimizeTick 极性不符：要求静态方法（Invoke(null,...) 前提），实测 IsStatic=false";

            // 锚点取无歧义的属性 getter：AccessTools 按裸方法名解析重载会返回 null（静默假阴性）。
            int anchors = CountCallToken(m, AccessTools.PropertyGetter(typeof(Pawn_ApparelTracker), "WornApparel"));
            if (anchors < 1)
                return "G9030 锚点 Pawn_ApparelTracker::get_WornApparel 在目标 IL 内命中=" + anchors + "，要求至少 1";

            if (AccessTools.Method(typeof(JobGiver_OptimizeApparel), "TryGiveJobFabricatedG9030", new[] { typeof(Pawn) }) != null)
                return "G9030 负对照失败：编造成员竟然存在";

            MethodInfo prefix = typeof(G9030).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9030 Prefix 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9030 进入=" + calls + "｜跳过=" + skips + "｜落空记账=" + passes
                 + "｜表=" + Table.Count + "｜清表=" + prunes + "｜有结果清账=" + cleared + "｜故障=" + faults;
        }

        public static void Clear()
        {
            Table.Clear();
            calls = skips = passes = cleared = prunes = faults = 0;
        }

        public static string Diagnostics() { return Report(); }
    }
}
