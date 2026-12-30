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
    // G9031 · 拾取机会武器作业分配的负结果记忆（Tier_S1_Fast · Batch_06 [025/174]）
    //
    // 挂载点：RimWorld.JobGiver_PickUpOpportunisticWeapon::TryGiveJob(Pawn)
    
    
    //
    // 消除的主要成本：
    //   每次作业分配都构造捕获 Pawn 的谓词闭包（(Thing x) => pawn.CanReserve(x) && !x.IsBurning()
    //   && ShouldEquipWeapon(x, pawn)），武器一支、效用物品一支，并沿可达集合整段扫描；
    //   扫不到合适目标时结果被立刻丢弃，下一轮思考原样再扫一遍，无任何节流或失败记忆。
    //
    // 机制：per-(作业分配节点实例, 小人) 的负结果记忆。
    //   原方法返回 null 时记一笔「该签名下扫过且没结果」，并武装一次跳过：
    //   下一次调用若廉价签名逐位相同（小人位置、地图、携带/穿着物、武器组内容、tick 桶），
    //   则直接给出 null 并跳过整段扫描；跳过额度只给 1 次，随后强制放行一次完整原链。
    //
    // 严格等价性论证（跳过路径）：
    //   ① 原方法在「没找到目标」时返回 null，方法体内对宿主字段/静态状态零写入
    //      （Job 只在找到时才由 JobMaker 构造；Apparel 分支只读）；
    //   ② 本方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用
    //      => 跳过它不移动随机数流、不改变 Rand 调用点数与顺序；
    //   ③ 跳过时 __result 置 null，与原版落空时写出的值逐字相同；
    //   ④ 谓词只做 CanReserve / IsBurning / 只读评分，不预定、不改任何 Thing 状态。
    //   唯一可观察差异：武器真出现时，小人最多晚一次尝试才开始去捡（签名变化即失效，
    //   新一轮武器加入会改变武器组 id 和 => 立即重跑原链）。
    //
    // 安全阀：Gate.CanUse 为假、签名不符、额度用完、表项缺失一律放行原体；
    //   任何反射/类型/主机异常 => faults++、Gate.Block，且当前调用仍按原版放行（return true）。
    //
    // 覆盖：只覆盖 TryGiveJob 自身的重复扫描；不碰 GenClosest、不改枚举顺序、
    //   不写存档字段、不改宿主字段。
    // =====================================================================
    [LeanModule("G9031", "拾取机会武器派工的负结果记忆", 1, HostGen.V17), HarmonyPatch]
    public static class G9031
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（573）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 570;
        public const string ContractId = "G9031.CoreSimAI.opportunistic-weapon-negative-cache.v1";
        public const string ContractDescription =
            "改什么：RimWorld.JobGiver_PickUpOpportunisticWeapon::TryGiveJob(Pawn)（677B/233 INSNS/newobj=4）"
            + "每次派工都新建捕获 Pawn 的谓词闭包、沿可达武器/效用物品集合整段扫描，扫空即丢弃结果、"
            + "下一轮思考原样重扫，无节流也无失败记忆。本模块给它记一笔负结果，并在廉价签名不变时跳过一次完整扫描。\n"
            + "::TryGiveJob(Verse.Pawn)@0x060053A5）。\n"
            + "怎么保证行为不变：原方法落空时只返回 null、不写宿主字段也不写静态状态；方法体内无任何 Rand 调用，"
            + "跳过不移动随机数流；跳过时 __result 就是 null，与原版落空逐字相同。签名含小人位置、地图、"
            + "当前武器、穿着物、武器组内容与 tick 桶，任一项变化立即失效并重跑原链。\n"
            + "好处：被跳过的那一次省下谓词闭包分配与整段可达集合扫描（含逐候选的 CanReserve 判定）。\n"
            + "代价：武器真出现时，小人最多晚一次尝试（跳过额度=1，随后强制放行）。\n"
            + "安全网：Gate 关闭、签名不符、额度耗尽、表项缺失一律走原体；任何异常 => 记 faults、Gate.Block，"
            + "当前调用仍回落原生执行。";

        // 跳过额度与表规模上限（有界正面缓存：条目数封顶，超出即整表清空）。
        private const int SkipAttempts = 1;
        private const int MaxEntries = 4096;
        // tick 桶：64 tick 内签名稳定，跨桶即失效，给「无法进签名的状态」一个上界过期窗。
        private const int TickBucketShift = 6;

        private struct Rec
        {
            public long Sig;
            public int SkipLeft;
        }

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static readonly Dictionary<int, Rec> Table = new Dictionary<int, Rec>();

        [ThreadStatic] private static bool skippedThisCall;

        private static long calls, skips, passes, cleared, prunes, faults;

        private static MethodInfo Resolve()
        {
            if (resolved) return targetMethod;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(JobGiver_PickUpOpportunisticWeapon), "TryGiveJob", new[] { typeof(Pawn) });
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
            MethodInfo pre = typeof(G9031).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            MethodInfo post = typeof(G9031).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(target, prefix: new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        // 廉价签名：只做 O(n) 只读算术，不做任何评分、可达性判定或字符串构造。
        private static long ComputeSignature(Pawn pawn, JobGiver_PickUpOpportunisticWeapon inst)
        {
            long h = 17;
            h = h * 31 + RuntimeHelpers.GetHashCode(inst);
            h = h * 31 + pawn.thingIDNumber;
            IntVec3 pos = pawn.Position;
            h = h * 31 + pos.x;
            h = h * 31 + pos.z;
            Map map = pawn.Map;
            if (map != null) h = h * 31 + map.uniqueID;
            h = h * 31 + (Find.TickManager.TicksGame >> TickBucketShift);

            Pawn_EquipmentTracker eq = pawn.equipment;
            ThingWithComps primary = eq != null ? eq.Primary : null;
            h = h * 31 + (primary != null ? primary.thingIDNumber : 0);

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
                }
            }

            if (map != null)
            {
                List<Thing> weapons = map.listerThings.ThingsInGroup(ThingRequestGroup.Weapon);
                if (weapons != null)
                {
                    h = h * 31 + weapons.Count;
                    for (int i = 0; i < weapons.Count; i++)
                    {
                        Thing w = weapons[i];
                        if (w == null) continue;
                        h = h * 31 + w.thingIDNumber;
                        h = h * 31 + w.HitPoints;
                    }
                }
            }
            return h;
        }

        [HarmonyPrefix]
        private static bool Prefix(JobGiver_PickUpOpportunisticWeapon __instance, Pawn pawn, ref Job __result)
        {
            skippedThisCall = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (__instance == null || pawn == null || pawn.Map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Rec rec;
                if (!Table.TryGetValue(pawn.thingIDNumber, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 只在已武装时才算签名：未武装的调用零额外开销。
                long sig = ComputeSignature(pawn, __instance);
                if (rec.Sig != sig) { if (meter) ModuleProbe.Miss(Slot); return true; }
                rec.SkipLeft = rec.SkipLeft - 1;
                Table[pawn.thingIDNumber] = rec;
                skips++;
                skippedThisCall = true;
                __result = null;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9031.拾取武器门/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(JobGiver_PickUpOpportunisticWeapon __instance, Pawn pawn, Job __result, bool __runOriginal)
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
                // 只在落空（即真跑过昂贵扫描）时才算签名并武装，热路径不承担该开销。
                rec.Sig = ComputeSignature(pawn, __instance);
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
                Gate.Block(State, "G9031.记账/" + Gate.Desc(e));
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
                return "G9031 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGeneration + "）";
            MethodInfo m = Resolve();
            if (m == null)
                return "G9031 目标方法缺失 JobGiver_PickUpOpportunisticWeapon.TryGiveJob(Pawn)";
            if (m.IsStatic)
                return "G9031 目标方法应为实例方法（this 不占 __0、须用 __instance），实测 IsStatic=true";
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn))
                return "G9031 目标形参不符：要求 (Pawn)，实测 " + DescribeParams(ps);
            if (m.ReturnType != typeof(Job))
                return "G9031 目标返回类型不是 Verse.AI.Job，实测 " + m.ReturnType.Name;

            // 锚点取无歧义的属性 getter：AccessTools 按裸方法名解析重载会返回 null（静默假阴性）。
            int anchors = CountCallToken(m, AccessTools.PropertyGetter(typeof(Pawn_ApparelTracker), "WornApparel"));
            if (anchors < 1)
                return "G9031 锚点 Pawn_ApparelTracker::get_WornApparel 在目标 IL 内命中=" + anchors + "，要求至少 1";

            if (AccessTools.Method(typeof(JobGiver_PickUpOpportunisticWeapon), "TryGiveJobFabricatedG9031", new[] { typeof(Pawn) }) != null)
                return "G9031 负对照失败：编造成员竟然存在";

            MethodInfo prefix = typeof(G9031).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9031 Prefix 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9031 进入=" + calls + "｜跳过=" + skips + "｜落空记账=" + passes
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
