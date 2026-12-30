using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G03 · 全图食物源搜索的负结果记忆
    //
    // 本模块消除的成本：
    
    //                 FoodUtility.TryFindBestFoodSourceFor（含储备/料理机/尸体等全图食物源搜索、
    //                 候选比较与预定检查，全游戏最重的食物搜寻）只为回答"是否该起床吃饭"；
    //                 伤病卧床+饥饿醒转的 pawn 每次主树/常驻思考求值到该节点都重复整套扫描
    
    //                 JobGiver_GetFood 失败后无冷却逐轮重扫（"每轮返回 null 且不记任何节流、
    //                 无失败黑名单"）
    //
    // 挂载点：RimWorld.FoodUtility::TryFindBestFoodSourceFor(Pawn, Pawn, bool, out Thing, out ThingDef,
    //        bool×10, FoodPreferability)（1.7 返回 bool）。
    
    //   call RimWorld.FoodUtility::BestFoodInInventory x2（候选比较的内核），
    //   **方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用**
    //   ⇒ 跳过它不移动随机数流。
    //
    // 机制：per-(想吃的人, 找的人) 负结果记忆。返回 false（没找到）时记一笔；随后**按尝试次数**退避
    //   ——跳过 SkipAttempts 次完整搜索链，再放行一次。计数单位刻意不是绝对 game tick：1.7 实测
    //   Pawn::get_UpdateRateTicks→GenTicks::GetCameraUpdateRate 对动物/镜头外人类/无地图绘制一律返回 15，
    //   绝大多数 pawn 的重试节奏就是 15 tick，任何 ≤10 的绝对 tick 窗口都会被下一次尝试直接穿透
    //   （旧实现在这些 pawn 上一次都没跳过，却对外申报已消除该成本）。
    //
    // 行为等价论证：跳过后 __result=false、foodSource=null、foodDef=null —— 与原方法真的把全图
    //   扫完、没找到任何食物源时写出的三个值逐字相同（out 参数在原方法里也是只在找到时才赋值）。
    //   原方法体内只有 ProfilerBlock（try/finally 成对、finally 里 Dispose）与纯读，
    //   无静态写、无宿主字段写、无 Rand 调用。
    //   找到食物的那一次不缓存、永远走原版 ⇒ 唯一可观察差异是"没找到时下一次重搜被延后"。
    // =====================================================================
    [LeanModule("G03", "全图食物搜索负结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G03
    {
        public static ModuleState State;
        public const string ContractId = "G03.A2.food-source-negative-cache.v1";
        public const string ContractDescription =
            "改什么：游戏里最重的食物搜寻（全图食物源枚举、逐个比较、预定检查）在两处被反复调用\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 2 次真正重试仍失败后不再介入，永久放行原链。达上限后该成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "一是\"躺着要不要起来吃饭\"这个条件判定，二是找工作时的取食节点。两处都在没找到\n"
            + "食物时立刻丢弃结果，下一轮思考原样再扫一遍全图。本模块给\"刚刚把全图食物源扫完、\n"
            + "且没找到\"的小人记一笔，**跳过一次完整搜索链**、再放行一次让它真正重试——退避按\n"
            + "\"尝试次数\"计，与重试节拍无关：1.7 实测该节拍对动物与镜头外人类恒为 15 tick，若用绝对\n"
            + "节拍窗口会被节奏直接穿透、一次都跳不过（这正是旧实现从未生效的原因）。\n"
            + "本模块针对的两条成本：①\"条件节点的判定内嵌全游戏最重的食物搜寻…每次主树/常驻思考\n"
            + "求值到该节点都重复整套扫描\"；②\"取食节点失败后无冷却逐轮重扫，每轮返回\n"
            + "null 且不记任何节流、无失败黑名单\"。\n"
            + "好处：被跳过的每一次省下整张地图的食物源枚举与逐候选比较（含可达性判断）。\n"
            + "省下多少取决于地图食物源与建筑数量，本机没有实测数字。\n"
            + "代价：食物真正出现时，小人最多晚**一次尝试**才开始吃（按 1.7 实测的该节拍长度折算：动物与\n"
            + "镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类为 2~4 tick ≈ 1/30~1/15 秒）。\n"
            + "安全网：找到食物的那一次不缓存、永远走原版；两个输出参数在跳过时按\"没找到\"原样置空，\n"
            + "与原方法落空时写出的值逐字相同；连续失败到上限强制放行一次完整原版全图扫描并永久退出。";

        // 1.7 反射实测：TryFindBestFoodSourceFor 共 17 个形参，其中 bool 形参 12 个（desperate + 11 开关）。
        public const int FoodSwitchCount = 11;
        public const int FoodParamCount = 17;
        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 2;
        private const int CapEntries = 20000;
        private const int PruneEvery = 256;

        private struct Rec { public int SkipLeft; public int Consecutive; }
        private struct Key
        {
            public Pawn Getter, Eater;
            public override int GetHashCode()
            {
                return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Getter)
                     ^ (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Eater) << 1);
            }
        }
        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b) { return ReferenceEquals(a.Getter, b.Getter) && ReferenceEquals(a.Eater, b.Eater); }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private static readonly Dictionary<Key, Rec> Table = new Dictionary<Key, Rec>(KeyEq.Instance);
        [ThreadStatic] private static bool skippedThisCall;
        private static long calls, skips, passes, clears, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（62）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 59;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            // 逐字参数量（1.7 反射实测 17，其中 bool 形参 12 个：desperate + 11 个开关）。
            // ⚠ 手写 Type[] 一旦个数写错，AccessTools.Method 静默返回 null ⇒ Targets() 零挂载
            //   ⇒ 模块零效果且不报错（N62 的实测教训）。故这里按常量拼装并在 Validate 断言元数。
            var ps = new List<Type>();
            ps.Add(typeof(Pawn)); ps.Add(typeof(Pawn)); ps.Add(typeof(bool));
            ps.Add(typeof(Thing).MakeByRefType()); ps.Add(typeof(ThingDef).MakeByRefType());
            for (int i = 0; i < FoodSwitchCount; i++) ps.Add(typeof(bool));
            ps.Add(typeof(FoodPreferability));
            MethodBase m = AccessTools.Method(typeof(FoodUtility), "TryFindBestFoodSourceFor", ps.ToArray());
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(JobGiver_GetFood), "TryGiveJob", new[] { typeof(Pawn) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G03要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G03仅在宿主代际 1.7 上验证过";
            if (Targets().Length != 1) return "G03原FoodUtility.TryFindBestFoodSourceFor签名缺失";
            if (Targets()[0].GetParameters().Length != FoodParamCount)
                return "G03原TryFindBestFoodSourceFor形参数=" + Targets()[0].GetParameters().Length + "，要求" + FoodParamCount;
            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G03原JobGiver_GetFood.TryGiveJob签名缺失";
            MethodInfo probe = AccessTools.Method(typeof(FoodUtility), "BestFoodInInventory");
            int n = MethodAnchor(Targets()[0], probe);
            if (n != 2) return "G03原TryFindBestFoodSourceFor的BestFoodInInventory锚点数=" + n + "，要求2";
            return null;
        }

        internal static int MethodAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn getter, Pawn eater, bool desperate,
            ref Thing foodSource, ref ThingDef foodDef,
            bool canRefillDispenser, bool canUseInventory, bool canUsePackAnimalInventory,
            bool allowForbidden, bool allowCorpse, bool allowSociallyImproper, bool allowHarvest,
            bool forceScanWholeMap, bool ignoreReservations, bool calculateWantedStackCount,
            bool allowVenerated, FoodPreferability minPrefOverride, ref bool __result)
        {
            skippedThisCall = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (getter == null || eater == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Key k = new Key { Getter = getter, Eater = eater };
                Rec rec;
                if (!Table.TryGetValue(k, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;                 // 只扣计数：不写 FailTick、不累加 Consecutive
                Table[k] = rec;
                skips++;
                skippedThisCall = true;
                foodSource = null;
                foodDef = null;
                __result = false;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                faults++; skippedThisCall = false; Gate.Block(State, "G03.食物搜索门/" + Gate.Desc(e));
                // 缓存自身异常时 fail-open：交还原版执行，不写伪造的否定结果
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn getter, Pawn eater, bool __result, bool __runOriginal)
        {
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) return;
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (getter == null || eater == null) return;
                Key k = new Key { Getter = getter, Eater = eater };
                if (__result) { if (Table.Remove(k)) clears++; return; }
                passes++;
                Rec rec;
                Table.TryGetValue(k, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[k] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G03.记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<Key> dead = null;
            foreach (KeyValuePair<Key, Rec> kv in Table)
            {
                bool gone = kv.Key.Getter == null || kv.Key.Eater == null;
                if (!gone) { try { gone = kv.Key.Getter.Destroyed || kv.Key.Eater.Destroyed; } catch (Exception e) { Probe.ReportException(Slot, "G03", e); gone = true; } }
                if (gone) { if (dead == null) dead = new List<Key>(); dead.Add(kv.Key); }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); }

        public static string Report()
        {
            return "G03 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes + "｜找到食物清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G03 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes +
                "｜找到食物清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}