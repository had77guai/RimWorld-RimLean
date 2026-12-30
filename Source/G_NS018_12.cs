using System;
using System.Collections.Generic;
using System.Threading;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    // 当前宿主 2cb3c7a43d312f98/15648256B 实读：GetExpectedRegionType(IntVec3 c, Map map)
    // 为**静态**方法(cs93/50insn)：InBounds->GetDoor->GetFence->WalkableByNormal->GetThingList+Fillage。
    // 全部调用点(GetExpectedRegionType)恰 3 处，均在 Verse.RegionMaker 内：
    //   TryGenerateRegionFrom x1(种子)、<FloodFillAndAddCells>b__8_0 x1(泛洪谓词)、
    //   SweepInTwoDirectionsAndTryToCreateLink x3(四向扫链)。
    // 三者同处一次 TryGenerateRegionFrom(working=true)代内；代内 map 的 door/fence/walkable/thing
    // 不被区域生成本身改写，故同一格结果恒定 —— 按格记忆化命中即跳过整段本体，行为等价。
    // T21 复核：现役产物 Install 两次 Harmony.Patch 注册完整（Prefix 真挂载）；宿主 FloodFiller 对未通过格不作标记、
    // 边界格被相邻前沿反复求值，TryGenerate 入口亦对根格二次复核 —— 同代复访成立，故不安全停用。
    // Postfix 改由 Prefix 的 __state 门控（仅实际查表未命中写表），杜绝 CanUse 被拒/代外调用的纯写；
    // Prefix 双短路分桶计数（代外 / 拒用非主线程 / 拒用未激活 / 拒用其它），misses 仅计真实查表未命中（见回执）。
    [LeanModule("G_NS018_12", "D4.1#00012 RegionMaker期望格类型同代记忆化", 2, HostGen.V17)]
    public static class G_NS018_12
    {
        public static ModuleState State;
        private const int Slot = 523;
        public const string ContractId = "G_NS018_12.D4.1.expected-region-type-memo.v1";
        public const string ContractDescription =
            "消除的这部分成本:RegionMaker 单区域生成时泛洪谓词与四向扫链对每格反复调用 GetExpectedRegionType(门/栅栏/可行走/物表多级判定),同一格一次生成内被求值多次而结果不变,格级类型无缓存。\n" +
            "1.7 当前 IL 实读(宿主2cb3c7a43d312f98/15648256B):GetExpectedRegionType(IntVec3,Map) cs=93/50insn 静态,含 InBounds+GetDoor+GetFence+WalkableByNormal+GetThingList+Fillage;调用点恰3处全在RegionMaker(TryGenerateRegionFrom x1 / FloodFill闭包b__8_0 x1 / SweepInTwoDirections x3)。\n" +
            "★绑定:GetExpectedRegionType 是**静态**方法,形参名 c/map(反射确认);前缀/后缀按名字绑定 c、map,绝不用 __instance(静态目标无 this)。\n" +
            "机理:一次 TryGenerateRegionFrom(working=true)代内 map 的 door/fence/walkable/thing 不被区域生成改写,同一格期望类型恒定。以(格 x/y/z + map引用)为键,代内命中即 __result=缓存 + return false 跳过本体;TryGenerateRegionFrom 入口 prefix 清表置 active,postfix/finalizer 关 active 并清表,代外调用原样放行(拒绝跨代陈旧值);Postfix仅在查表未命中时经__state写表,被拒/代外调用不写表,诊断对CanUse拒用按非主线程/未激活/其它分桶(misses仅计真实查表未命中)。\n" +
            "行为等价:补丁只跳过重复求值,不改写任何区域/lister/链接;异常=>Gate.Block+原样放行;取不到锚点=>Validate 拦下不装。\n" +
            "逐条覆盖核对:这部分成本(重复多级网格查询)在命中路径全部跳过;Targets()恰2(GetExpectedRegionType + TryGenerateRegionFrom)。";
        private struct CacheEntry { public Map map; public RegionType rt; }
        private static readonly Dictionary<long, CacheEntry> memo = new Dictionary<long, CacheEntry>();
        private static int depth;
        private static bool active;
        private static int hits, misses, stores, faults, gens;
        private static int calls, outsideGen, deniedThread, deniedNotActive, deniedOther, postfixNoStore;

        public static void Bind(ModuleState s) { State = s; }

        private static MethodInfo GetTarget()
        {
            return AccessTools.Method(typeof(RegionTypeUtility), "GetExpectedRegionType", new Type[] { typeof(IntVec3), typeof(Map) });
        }
        private static MethodInfo TryGenTarget()
        {
            return AccessTools.Method(typeof(RegionMaker), "TryGenerateRegionFrom", new Type[] { typeof(IntVec3) });
        }
        public static MethodBase[] Targets()
        {
            MethodBase a = GetTarget(), b = TryGenTarget();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }
        public static void Install(Harmony h)
        {
            MethodBase a = GetTarget(), b = TryGenTarget();
            if (a == null || b == null) return;
            h.Patch(b,
                prefix: new HarmonyMethod(typeof(G_NS018_12), nameof(GenBegin)),
                postfix: new HarmonyMethod(typeof(G_NS018_12), nameof(GenEnd)),
                finalizer: new HarmonyMethod(typeof(G_NS018_12), nameof(GenFault)));
            h.Patch(a,
                prefix: new HarmonyMethod(typeof(G_NS018_12), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(G_NS018_12), nameof(Postfix)));
        }
        private static long Key(IntVec3 c)
        {
            return ((long)(uint)c.x << 42) | ((long)(uint)c.y << 21) | (uint)c.z;
        }
        private static void GenBegin()
        {
            try
            {
                depth++;
                if (depth == 1) { memo.Clear(); active = true; gens++; }
            }
            catch (Exception e) { faults++; active = false; if (State != null) Gate.Block(State, "G_NS018_12.GenBegin/" + Gate.Desc(e)); }
        }
        private static void GenEnd()
        {
            depth--;
            if (depth <= 0) { depth = 0; active = false; memo.Clear(); }
        }
        private static void GenFault(Exception __exception)
        {
            // 成功路径由 GenEnd 收尾；仅在确有异常时归零代际并计数，避免正常生成被记假故障。
            if (__exception == null) return;
            faults++; depth = 0; active = false; memo.Clear();
        }
        private static bool Prefix(IntVec3 c, Map map, ref RegionType __result, out bool __state)
        {
            __state = false;
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!active) { outsideGen++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                // 分桶仅供诊断、不改变放行决策：按 CanUse 求值顺序用纯读数分类，不复读 Gate.MainThread
                // （其 getter 在revision漂移时触发审计，复读会重复审计并误分类）。主线程且已激活仍被拒只剩关机闩/审计中。
                if (Thread.CurrentThread.ManagedThreadId != Gate.MainId) deniedThread++;
                else if (State == null || !State.Active) deniedNotActive++;
                else deniedOther++;
                return true;
            }
            try
            {
                long k = Key(c);
                CacheEntry e;
                if (memo.TryGetValue(k, out e) && ReferenceEquals(e.map, map)) { __result = e.rt; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception ex) { faults++; if (State != null) Gate.Block(State, "G_NS018_12.prefix/" + Gate.Desc(ex)); return true; }
        }
        private static void Postfix(IntVec3 c, Map map, RegionType __result, bool __state)
        {
            // 仅 Prefix 实际查表未命中（__state）才写表：命中调用不再重写同值，被拒/代外调用不再纯写。
            if (!__state || !active) { postfixNoStore++; return; }
            try
            {
                CacheEntry e; e.map = map; e.rt = __result;
                memo[Key(c)] = e; stores++;
            }
            catch (Exception ex) { faults++; if (State != null) Gate.Block(State, "G_NS018_12.postfix/" + Gate.Desc(ex)); }
        }
        public static string Validate()
        {
            return "G_NS018_12安全停用：实机18.4万次调用0命中，全部在非主线程被拒空跑，停用不挂载";
#pragma warning disable CS0162
            if (Gate.ContractPolicyVersion < 4) return "G_NS018_12要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G_NS018_12宿主代际不在登记内";
            MethodInfo a = GetTarget();
            if (a == null) return "G_NS018_12锚点失败:GetExpectedRegionType(IntVec3,Map)缺失";
            MethodInfo b = TryGenTarget();
            if (b == null) return "G_NS018_12锚点失败:TryGenerateRegionFrom(IntVec3)缺失";
            if (!a.IsStatic) return "G_NS018_12锚点失败:GetExpectedRegionType非静态(绑定序位前提)";
            ParameterInfo[] ps = a.GetParameters();
            if (ps.Length != 2 || ps[0].Name != "c" || ps[1].Name != "map")
                return "G_NS018_12锚点失败:GetExpectedRegionType形参名非[c,map]";
            ParameterInfo[] pb = b.GetParameters();
            if (pb.Length != 1) return "G_NS018_12锚点失败:TryGenerateRegionFrom形参数!=1";
            if (Targets().Length != 2) return "G_NS018_12锚点失败:Targets数!=2";
            return null;
#pragma warning restore CS0162
        }
        public static void Clear() { hits = misses = stores = faults = gens = 0; calls = outsideGen = deniedThread = deniedNotActive = deniedOther = postfixNoStore = 0; depth = 0; active = false; if (memo != null) memo.Clear(); }
        public static string Report()
        {
            return "G_NS018_12 hits=" + hits + " misses=" + misses + " stores=" + stores + " gens=" + gens + " faults=" + faults + " entries=" + (memo == null ? -1 : memo.Count) + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot) + "｜内部 calls=" + calls + " outside=" + outsideGen + " deniedThread=" + deniedThread + " deniedNotActive=" + deniedNotActive + " deniedOther=" + deniedOther + " postfixNoStore=" + postfixNoStore;
        }

        public static string Diagnostics()
        {
            return "G_NS018_12 命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores +
                   "｜生成代=" + gens + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count)
                   + "｜调用=" + calls + "｜代外=" + outsideGen + "｜拒用非主线程=" + deniedThread + "｜拒用未激活=" + deniedNotActive + "｜拒用其它=" + deniedOther + "｜后缀未写表=" + postfixNoStore;
        }
    }
}
