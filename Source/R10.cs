using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // 补丁登记（每个补丁目标一行；宿主 Assembly-CSharp.dll，哈希常量见 Core.cs 的宿主指纹常量）：
    // Verse.HediffSet｜get_HasPreventsDeath｜R10.PreventsDeathPrefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.HediffSet｜get_HasPreventsDeath｜R10.PreventsDeathPostfix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.HediffSet｜DirtyPainCache｜R10.DirtyPainCacheAfter｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    
    // 不再逐个识别第三方补丁（pre/post/transpiler 三通道），改由共用态自身划域：
    //   开域 = 一次未被命中的 get_HasPreventsDeath 原版查询；关域 = DirtyPainCache / 换主 /
    //   输入逐元素变化 / 超长拒收 / Clear()，先到先算。DirtyPainCache 运行期登记 0 条、
    //   离线扫描 0 引用、两路独立取证均无命中；同族的 DirtyCache 有 VanillaPsycastsExpanded 静态声明，
    //   Pawn_HealthTracker.ShouldBeDead 有 RigorMortis 与 MiliraImperium 静态声明，二者均不取。
    [LeanModule("R10", "临床原时点纯查询共用", 2), HarmonyPatch]
    public static class R10
    {
        public static ModuleState State;
        public const string ContractId = "R10.A0.checkforstatechange-pure-read-share.v1";
        public const string ContractDescription = "改什么：把「有没有防止死亡的效果」这项只读查询，在 hediff 列表逐元素一致的那一段内只算一次，后续同段内重复取用该值；一段的起点是一次没有被复用的原版查询，终点是疼痛缓存被标脏、换了 HediffSet 实例、hediff 列表逐元素变化、列表超长或模块关闭。同时统计每一段内这项查询的真实重复次数，为后续候测提供实测数据。\n好处：理论上减少同一份健康输入下这项查询的重复执行次数。\n代价：量级属于微秒至亚毫秒候选，本机没有实测数字，开启属于实验，没有效果属正常。疼痛缓存被标脏这一条在整个游戏里只有一处调用，作为失效信号很弱，段的有效性靠换主与 hediff 列表逐元素身份比对兜住；任何一次增加、删除、换位、替换都会让共用值作废。\n安全网：复用前逐元素比对 hediff 列表的元素身份，并要求仍是同一个 HediffSet 实例；不等主线程、合同版本变化、列表超长或出现异常时一律走原版逐次读取。原有生死、倒地、需求阈值、随机流与通知顺序一次都不少，不推迟任何一次判定。";

        // 复用缓冲上限。超过该长度的 hediff 列表不进入共用，直接走原版。
        public const int MaxSharedElements = 256;

        private static readonly MethodBase[] PatchTargets = new MethodBase[] {
            AccessTools.PropertyGetter(typeof(HediffSet), "HasPreventsDeath"),
            AccessTools.Method(typeof(HediffSet), "DirtyPainCache") };

        // 静态缓冲复用：共用态不新建派生对象，只有引用槽位，避免每次判定产生垃圾。
        private static Hediff[] keys = new Hediff[64];
        private static HediffDef[] keyDefs = new HediffDef[64];
        private static bool[] keyPreventsDeath = new bool[64];
        private static int keyCount;
        private static HediffSet sharedSet;
        private static bool hasShare, sharedValue, inDomain;
        private static int domainQueries;

        private static long domains, queries, reuses, verifies, rejectCount, rejectElement, rejectCap, originalCalls;
        private static long k1, k2, k3plus, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        { return (MethodBase[])PatchTargets.Clone(); }
        
        // 禁止 TargetMethods 与方法级 [HarmonyPatch] 目标注解混用（ArgumentException → 挂载失败）。
        
        // 目标面由各补丁方法自带的方法级注解声明（删行后挂载正确，已由对照组验证）。

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(HediffSet), "DirtyCache"),
                AccessTools.Method(typeof(HediffSet), "DirtyPainCache"),
                AccessTools.Method(typeof(HediffSet), "AddDirect", new[] { typeof(Hediff), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) }),
                // AddHediff 有两个重载（HediffDef / Hediff），必须显式给出签名，
                // 否则 AccessTools.Method 抛 AmbiguousMatchException，Validate 会直接 Block 掉本模块。
                AccessTools.Method(typeof(Pawn_HealthTracker), "AddHediff", new[] { typeof(HediffDef), typeof(BodyPartRecord), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) }),
                AccessTools.Method(typeof(Pawn_HealthTracker), "RemoveHediff", new[] { typeof(Hediff) }),
                AccessTools.Method(typeof(PawnCapacitiesHandler), "GetLevel", new[] { typeof(PawnCapacityDef) }) };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R10要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R10游戏二进制版本未认证";
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++) if (targets[i] == null) return "R10目标签名缺失，序号=" + i;
            MethodBase[] watches = Watches();
            for (int i = 0; i < watches.Length; i++) if (watches[i] == null) return "R10失效面签名缺失，序号=" + i;
            FieldInfo list = AccessTools.Field(typeof(HediffSet), "hediffs");
            if (list == null) return "R10原hediffs列表字段缺失，无法做输入封闭性自检";
            if (list.FieldType != typeof(List<Hediff>)) return "R10原hediffs字段类型与预期不符";
            return null;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 计量槽位：Slot = Manifest 行号 38（R10），由 ModuleProbe.Manifest[] 的顺序实数得出。
        //   三个执行路径 = 三个独立注解挂载点（DirtyPainCache 后缀 / HasPreventsDeath 前缀 + 后缀）。
        private const int Slot = 38;

        // 输入封闭性核验：元素身份、def 身份与 preventsDeath 值必须逐项一致。
        // 只比 Hediff 身份无法识别原对象被换 def，单比 def 身份也无法识别同一 def 的值被改写。
        private static bool MatchesElement(Hediff hediff, int index)
        {
            if (hediff == null || !ReferenceEquals(hediff, keys[index])) return false;
            HediffDef def = hediff.def;
            return def != null && ReferenceEquals(def, keyDefs[index]) &&
                def.preventsDeath == keyPreventsDeath[index];
        }

        // 两个读侧校验入口共用逐项判据；SameInput 计拒绝数，Unchanged 只划分输入段。
        private static bool SameInput(HediffSet set)
        {
            verifies++;
            List<Hediff> list = set.hediffs;
            if (list == null) return false;
            if (list.Count != keyCount) { rejectCount++; return false; }
            for (int i = 0; i < keyCount; i++)
            {
                if (!MatchesElement(list[i], i)) { rejectElement++; return false; }
            }
            return true;
        }

        // 域切分判据（不计量）：与 SameInput 同一条判据、同一份逐元素比对，但不动核验/作废计数
        // ——那三个计数专供「复用被拒」解释；这里回答的是「这一段输入还是不是刚才那段」。
        // def 与 preventsDeath 均纳入运行期输入证书，不再把构造期赋值习惯当成不可变保证。
        // 不增加写钩子，也不收缩 Watches()；不一致时放弃共用，重新走原查询。
        private static bool Unchanged(HediffSet set)
        {
            List<Hediff> list = set.hediffs;
            if (list == null) return false;
            if (list.Count != keyCount) return false;
            for (int i = 0; i < keyCount; i++)
            {
                if (!MatchesElement(list[i], i)) return false;
            }
            return true;
        }

        
        // 触发源：DirtyPainCache 之后、换主（HediffSet 实例变了）、输入逐元素变化、
        // 超长拒收、模块 Clear()。五条路径同一条收敛口。
        private static void CloseDomain()
        {
            if (domainQueries > 0)
            {
                if (domainQueries == 1) k1++;
                else if (domainQueries == 2) k2++;
                else k3plus++;
            }
            inDomain = false;
            hasShare = false;
            sharedSet = null;
            domainQueries = 0;
        }

        
        
        [HarmonyPatch(typeof(HediffSet), "DirtyPainCache")]
        [HarmonyPostfix]
        public static void DirtyPainCacheAfter(HediffSet __instance)
        {
            // 计量槽位：Slot = Manifest 行号 38（R10），由 ModuleProbe.Manifest[] 的顺序实数得出。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null || !inDomain) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);   // 权威作废入口命中且确有活动段 ⇒ 关域
            try { CloseDomain(); }
            catch (Exception e) { faults++; Gate.Block(State, "R10.判定域关闭/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(HediffSet), "get_HasPreventsDeath")]
        [HarmonyPrefix]
        public static bool PreventsDeathPrefix(HediffSet __instance, ref bool __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 命中标记属于这一次调用；嵌套查询不能消费或覆盖另一调用的标记。
            __state = false;
            if (__instance == null || !inDomain || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            try
            {
                if (hasShare && ReferenceEquals(sharedSet, __instance) && SameInput(__instance) && Current(revision))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    __state = true;
                    reuses++;
                    State.Hits++;
                    __result = sharedValue;
                    return false;
                }
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "R10.共用取值/" + Gate.Desc(e));
            }
            if (meter) ModuleProbe.Miss(Slot);   // 无共用答案 ⇒ 交原版求值并把结果记进本段
            return true;
        }

        [HarmonyPatch(typeof(HediffSet), "get_HasPreventsDeath")]
        [HarmonyPostfix]
        public static void PreventsDeathPostfix(HediffSet __instance, bool __result, bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot);   // 本次由原版算出（原版后缀 = 收集面）
            queries++;
            try
            {
                
                // 换主（HediffSet 实例变了）、输入逐元素已变。
                // 本次命中只记账，不能把自己的缓存答案当成另一输入段的原版结果再登记。
                if (__state)
                {
                    if (inDomain && ReferenceEquals(sharedSet, __instance)) domainQueries++;
                    return;
                }
                if (inDomain && (!ReferenceEquals(sharedSet, __instance) || !Unchanged(__instance))) CloseDomain();
                if (!inDomain) { inDomain = true; domainQueries = 0; domains++; }
                domainQueries++;   
                originalCalls++;
                State.Misses++;
                List<Hediff> list = __instance.hediffs;
                if (list == null || list.Count > MaxSharedElements) { rejectCap++; CloseDomain(); return; }
                if (keys.Length < list.Count)
                {
                    int capacity = Math.Max(list.Count, keys.Length * 2);
                    var nextKeys = new Hediff[capacity];
                    var nextDefs = new HediffDef[capacity];
                    var nextPreventsDeath = new bool[capacity];
                    keys = nextKeys; keyDefs = nextDefs; keyPreventsDeath = nextPreventsDeath;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    Hediff hediff = list[i];
                    HediffDef def = hediff == null ? null : hediff.def;
                    if (def == null) { rejectElement++; CloseDomain(); return; }
                    keys[i] = hediff; keyDefs[i] = def; keyPreventsDeath[i] = def.preventsDeath;
                }
                for (int i = list.Count; i < keyCount; i++)
                { keys[i] = null; keyDefs[i] = null; keyPreventsDeath[i] = false; }
                keyCount = list.Count;
                sharedSet = __instance;
                sharedValue = __result;
                hasShare = true;
            }
            catch (Exception e)
            {
                faults++;
                CloseDomain();
                Gate.Block(State, "R10.共用登记/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            CloseDomain();
            sharedValue = false;
            for (int i = 0; i < keys.Length; i++)
            { keys[i] = null; keyDefs[i] = null; keyPreventsDeath[i] = false; }
            keyCount = 0;
        }

        public static string Diagnostics()
        {
            return "R10 输入段=" + domains + "｜查询=" + queries + "｜共用命中=" + reuses + "｜原查询=" + originalCalls +
                "｜核验=" + verifies + "｜个数不符作废=" + rejectCount + "｜元素不符作废=" + rejectElement + "｜超长不共用=" + rejectCap +
                "｜段内k=1:" + k1 + " k=2:" + k2 + " k>=3:" + k3plus + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "R10 输入段=" + domains + "｜查询=" + queries + "｜共用命中=" + reuses + "｜原查询=" + originalCalls + "｜核验=" + verifies + "｜个数不符作废=" + rejectCount + "｜元素不符作废=" + rejectElement + "｜超长不共用=" + rejectCap + "｜段内k=1:" + k1 + " k=2:" + k2 + " k>=3:" + k3plus + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
