using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimLean
{
    // R28＝电网族（五条电网优化合并承载）。
    // 形态：独立新模块 R28（R27 已被其它模块占用；五条共享 PowerNet/CompPower 域与同一套
    // 失效事件钩子，拆多模块会让失效钩子被两个模块重复挂载，故单模块承载，R29 起顺延）。
    // 挂载形态：显式 Install(Harmony)（不与注解混用）。
    
    // 与唯一主控点 PowerNet.PowerNetTick 合并成一个判据；两个补丁点无其它注册方、离线扫描 0 引用。
    // 净简化：写侧钩子由 12 个减为 11 个，PowerOn 翻转不再依赖「谁写的」而只依赖「现在读到什么」。
    // 等级：A2 有界（Tier2 默认关）——本模块只做等价优化：结算数学、分支、动作节拍、随机数
    // 消费流与原版逐点一致（探针差分实证），被缓存的只有「待开机候选扫描」与「太阳能屋顶因子」
    // 两个纯读输入，且失效面逐写点钩全（见失效证书说明）。
    [LeanModule("R28", "电网族Tick等价优化", 2)]
    public static class R28
    {
        public static ModuleState State;
        public const string ContractId = "R28.A2.powernet-family.v1";
        public const string ContractDescription = "注意：本模块默认关闭，需要你明确启用。\n改什么：电网结算的数学公式、开关机节拍、随机数消耗全部保持原版不变，只把三件重复的计算换成等价或带失效证书的写法——①每拍对待开机设备的全量扫描（任何设备的电源开关、损坏、修复、时刻表、入网退网变化都会作废缓存、当拍回到原版全扫，另设 30 拍强制重建兜底；其中电源开关不靠写侧钩子，而是每拍对缓存里的候选逐个再读一次开关值对照，改动在下一次结算前必被查出）；②太阳能板的屋顶遮挡系数（只在屋顶变化时重算）；③网内没有电池时原方法会先付一次枚举分配再原样返回，本模块用一次计数直接早退，语义逐点相同。\n好处：大型殖民地电网多、设备多时，降低每帧电网扫描与太阳能逐格查屋顶的开销。\n代价：若第三方模组绕过原版方法直接改写损坏、开关计划这类内部字段，缓存最多 30 拍（半秒）后自愈重建，期间该设备的开机候选状态会滞后；含「自动供电」类组件（如舞台灯球）的电网整体不缓存、走原版。随机数消耗流与原版一致。\n不想要任何行为变化，请保持本项关闭。";
        public const int MaxNets = 256, MaxSolar = 2048;
        // 兜底重建间隔：对齐 PowerNet.MinRestartTryInterval=30——缓存陈旧上界
        // 30 拍，不劣于原版开机动作自身的 30~200 拍等待带。
        public static int RebuildInterval = 30;

        // 时间与电禁两读点的注入缝（生产=原版逐字读法；探针差分注入用）。
        internal static Func<int> Now = () => Find.TickManager.TicksGame;
        internal static Func<PowerNet, bool> Disabled = net => net.Map.gameConditionManager.ElectricityDisabled(net.Map);

        // internal 仅为探针（同程序集）差分/状态机实测开放；运行期无外部消费者。
        internal static readonly Dictionary<PowerNet, NetState> Nets = new Dictionary<PowerNet, NetState>(RefComparer<PowerNet>.Instance);
        internal static readonly Dictionary<CompPowerPlantSolar, SolarEntry> Solar = new Dictionary<CompPowerPlantSolar, SolarEntry>(RefComparer<CompPowerPlantSolar>.Instance);
        internal static readonly Dictionary<Map, SolarEpoch> SolarMaps = new Dictionary<Map, SolarEpoch>(RefComparer<Map>.Instance);
        private static MethodBase[] targets;
        private static Action<PowerNet, float> changeStoredEnergy;

        private static long replicaSurplus, replicaDeficit, scanRebuilds, cacheTicks, vanillaTicks, ineligibleTicks;
        private static long bumpFlick, bumpSchedule, bumpBreakdown, bumpMember, bumpReset;
        private static long powerOnReads, powerOnStale;
        private static long distributeSkips, distributeRuns, censusTraders, censusBatteries, censusProducers, censusTicks;
        private static long solarHits, solarMisses, solarRoofBumps, solarFaults;

        private sealed class RefComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly RefComparer<T> Instance = new RefComparer<T>();
            public bool Equals(T a, T b) { return ReferenceEquals(a, b); }
            public int GetHashCode(T value) { return RuntimeHelpers.GetHashCode(value); }
        }

        internal sealed class NetState
        {
            public long Epoch;          // 失效事件代：任何钩子命中 ++
            public long SeenEpoch;      // 上次扫描时的代数
            public int LastScan = int.MinValue;
            public bool Ineligible;     // 域拒绝：网内任一成员宿主带 CompAutoPowered（时变 WantsToBeOn）
            public readonly List<CompPowerTrader> Scan = new List<CompPowerTrader>();    // 候选（powerComps 序）
            public readonly List<CompPowerTrader> Shutdown = new List<CompPowerTrader>(); // 亏空支镜像
            public long Traders, Batteries, Producers; // 重扫时快照的普查数（计量出口）
        }

        internal sealed class SolarEntry
        {
            public Map Map; public IntVec3 Position; public Rot4 Rotation;
            public long Generation; public float Value; public bool Valid;
        }
        // 太阳能屋顶输入代：RoofGrid.SetRoof 是屋顶唯一写点且变更必发 MapEvents.RoofChanged；
        // 整网格清空仅发生于地图重生成=面板重生。
        internal sealed class SolarEpoch
        {
            public long Value;
            public void RoofChanged(IntVec3 cell) { Value++; solarRoofBumps++; }
        }
        internal static void BumpSolarEpoch(Map map)   // 探针注入用：等效 MapEvents.RoofChanged 命中
        {
            if (map == null) return;
            SolarEpoch epoch;
            if (SolarMaps.TryGetValue(map, out epoch)) { epoch.Value++; solarRoofBumps++; }
        }

        public static void Bind(ModuleState state) { State = state; }
        private static MethodInfo Named(Type type, string name)
        {
            var found = AccessTools.GetDeclaredMethods(type).Where(m => m.Name == name).ToArray();
            if (found.Length != 1) throw new MissingMethodException(type.FullName, name);
            return found[0];
        }
        public static MethodBase[] Targets()
        {
            if (targets != null) return targets;
            changeStoredEnergy = (Action<PowerNet, float>)Delegate.CreateDelegate(
                typeof(Action<PowerNet, float>), AccessTools.Method(typeof(PowerNet), "ChangeStoredEnergy"));
            targets = new MethodBase[] {
                Named(typeof(PowerNet), "PowerNetTick"),                                   // [0]  结算复刻 + 读侧复查
                AccessTools.PropertyGetter(typeof(CompPowerTrader), "PowerOn"),             
                Named(typeof(CompPowerTrader), "ResetPowerVars"),                          // [2]  S1 旁路直写
                AccessTools.PropertySetter(typeof(CompFlickable), "SwitchIsOn"),           // [3]  S5 WantsToBeOn 输入
                AccessTools.PropertySetter(typeof(CompSchedule), "Allowed"),               // [4]  S5 WantsToBeOn 输入
                Named(typeof(CompBreakdownable), "DoBreakdown"),                           // [5]  IsBrokenDown→true
                Named(typeof(CompBreakdownable), "Notify_Repaired"),                       // [6]  IsBrokenDown→false
                Named(typeof(PowerNet), "RegisterAllComponentsOf"),                        // [7]  S7 成员+
                Named(typeof(PowerNet), "DeregisterAllComponentsOf"),                      // [8]  S7 成员−
                Named(typeof(PowerNetManager), "RegisterPowerNet"),                        // [9]  S7 网生
                Named(typeof(PowerNetManager), "DeletePowerNet"),                          // [10] S7 网灭
                Named(typeof(PowerNet), "DistributeEnergyAmongBatteries"),                 // [11] 零电池早退
                AccessTools.PropertyGetter(typeof(CompPowerPlantSolar), "RoofedPowerOutputFactor") // [12] 屋顶因子缓存
            };
            if (targets.Any(m => m == null)) throw new MissingMethodException("R28 target");
            return targets;
        }
        // ★ 计量。**本模块的挂载同样不是注解发现出来的**：Install 里逐条
        //   `harmony.Patch(m[i], ...)` 挂 13 个目标、共 14 个挂载槽（m[12] 兼挂 prefix+postfix）。
        //   ⚠ 有一处**刻意不挂**（见下）：m[1]=CompPowerTrader.get_PowerOn。
        //     那一格不插桩、也不该插桩 —— 它根本不是本模块的调用点。
        
        //   S2SlotsReady 门：自检未过 ⇒ 计量整体静默停摆，补丁行为与未加计量时逐字一致。
        private const int Slot = 47;
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R28), name)); }
        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            harmony.Patch(m[0], prefix: Patch(nameof(TickBefore)), finalizer: Patch(nameof(TickFault)));
            
            
            // 在此另挂 postfix 只会给全游戏的每次电源读加一次委托调用，收益为零、开销为正。
            harmony.Patch(m[2], postfix: Patch(nameof(ResetVarsAfter)));
            harmony.Patch(m[3], postfix: Patch(nameof(FlickAfter)));
            harmony.Patch(m[4], postfix: Patch(nameof(ScheduleAfter)));
            harmony.Patch(m[5], postfix: Patch(nameof(BrokeAfter)));
            harmony.Patch(m[6], postfix: Patch(nameof(RepairedAfter)));
            harmony.Patch(m[7], postfix: Patch(nameof(MemberAddAfter)));
            harmony.Patch(m[8], prefix: Patch(nameof(MemberRemoveBefore)));
            harmony.Patch(m[9], postfix: Patch(nameof(NetAddAfter)));
            harmony.Patch(m[10], prefix: Patch(nameof(NetRemoveBefore)));
            harmony.Patch(m[11], prefix: Patch(nameof(DistributeBefore)));
            harmony.Patch(m[12], prefix: Patch(nameof(RoofBefore)), postfix: Patch(nameof(RoofAfter)));
        }
        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(PowerNet), typeof(PowerNetManager), typeof(CompPower),
                typeof(CompPowerTrader), typeof(CompPowerBattery), typeof(CompPowerPlant), typeof(CompPowerPlantSolar),
                typeof(CompFlickable), typeof(CompSchedule), typeof(CompBreakdownable), typeof(CompAutoPowered),
                typeof(MapEvents), typeof(FlickUtility));
        }
        public static string Validate()
        {
            MethodBase[] resolved;
            try { resolved = Targets(); }
            catch (Exception ex) { return "R28 解析失败: " + Gate.Desc(ex); }
            if (resolved == null || resolved.Length != 13) return "R28 目标数量=" + (resolved == null ? -1 : resolved.Length) + "，要求 13";
            for (int i = 0; i < resolved.Length; i++) if (resolved[i] == null) return "R28 目标 " + i + " 解析为空";
            if (Gate.ContractPolicyVersion < 2) return "R28要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R28游戏二进制版本未认证";
            return null;
        }
        private static bool Enabled() { return Gate.CanUse(State); }

        // ── 失效面（全部单调失效：只作废缓存，方向永远=下次回到原版全扫）──
        private static void BumpNet(PowerNet net)
        {
            if (net == null) return;
            NetState st;
            if (Nets.TryGetValue(net, out st)) { st.Epoch++; st.Ineligible = false; }
        }
        private static void Bump(CompPower comp)
        {
            if (comp == null) return;
            BumpNet(comp.PowerNet);          // 公有只读链，无副作用
        }
        private static void BumpParent(ThingComp comp)
        {
            if (comp == null || comp.parent == null) return;
            Bump(comp.parent.GetComp<CompPowerTrader>());
        }
        
        // ★ 代失效钩子。本钩子的「条件」= 有没有可作废的对象：取到 ⇒ Hit，取不到 ⇒ Miss。
        private static void ResetVarsAfter(CompPowerTrader __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpReset++;
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            Bump(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ 同族。parent 为 null ⇒ 无 CompPowerTrader 可作废 ⇒ Miss。
        private static void FlickAfter(CompFlickable __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpFlick++;
            if (__instance == null || __instance.parent == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            BumpParent(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ 同族。
        private static void ScheduleAfter(CompSchedule __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpSchedule++;
            if (__instance == null || __instance.parent == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            BumpParent(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ 同族。
        private static void BrokeAfter(CompBreakdownable __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpBreakdown++;
            if (__instance == null || __instance.parent == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            BumpParent(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ 同族。
        private static void RepairedAfter(CompBreakdownable __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpBreakdown++;
            if (__instance == null || __instance.parent == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            BumpParent(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ 同族（PowerNet 直挂，无需 parent）。
        private static void MemberAddAfter(PowerNet __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpMember++;
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            BumpNet(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ 同族（prefix 侧，与 MemberAddAfter 后缀成对）。
        private static void MemberRemoveBefore(PowerNet __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpMember++;
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            BumpNet(__instance);
            if (meter) ModuleProbe.Hit(Slot);
        }
        // ★ NetAddAfter **没有任何分支**（改前就是纯 `bumpMember++`）⇒ 结构上只有一条出路。
        //   按「Entered + Hit」记账；⚠ 此处「Hit」读作『挂载点执行了它的工作』，与 R07/R27 的计量方式一致。
        //   已按同一方式登记。
        private static void NetAddAfter(PowerNetManager __instance, PowerNet newNet)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            bumpMember++;
        }
        private static void NetRemoveBefore(PowerNetManager __instance, PowerNet oldNet)
        {
            // ★ 有 oldNet ⇒ 真从表里摘掉 ⇒ Hit；为 null ⇒ 无可摘 ⇒ Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bumpMember++;
            if (oldNet == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            Nets.Remove(oldNet);
            if (meter) ModuleProbe.Hit(Slot);
        }

        // 零电池早退等价抢断——原方法首个判断 `energy<=0f || !batteryComps.Any()`
        // 在 energy>0 且零电池时付出一次 IEnumerable 装箱枚举器分配后原样返回；
        // 本前缀以 Count 检查替代（List 的 Any()≡Count!=0），语义逐点等价、零分配。
        // 有电池路径一律原路（Shuffle 随机流与 do-while 轮次不动）。
        private static bool DistributeBefore(PowerNet __instance, ref float energy)
        {
            // ★ guard 假⇒Fallback；energy<=0 ⇒ Miss（原方法同样无事发生，见该行原注释）；
            //   零电池短路 ⇒ Hit（本模块用 Count 取代 LINQ Any 的那一次优化）；
            //   有电池走原路 ⇒ Hit（本挂载点判定过并放行）。
            //   ⚠ 第一行的判据**逐字未动**（不额外加 `__instance == null` —— 加了会把原来的
            //     NullReferenceException 变成静默放行，那是行为改动，不是计量）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Enabled() || __instance.batteryComps == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (energy <= 0f) { if (meter) ModuleProbe.Miss(Slot); return false; }   // 原方法同样无事发生（||短路不触 Any）
            if (__instance.batteryComps.Count == 0) { distributeSkips++; if (meter) ModuleProbe.Hit(Slot); return false; }
            distributeRuns++;
            if (meter) ModuleProbe.Hit(Slot);
            return true;
        }

        // ── 太阳能屋顶因子缓存（纯读 · 键=实例+位置+朝向+地图+屋顶代）──
        private static bool RoofBefore(CompPowerPlantSolar __instance, ref float __result, out bool __state)
        {
            // ★ guard 假⇒Fallback；缓存键不匹配（面板移动/未生成/代过期）⇒ Miss；
            //   命中 ⇒ Hit（跳过逐格 Roofed 扫描，改写 __result）；抛错 ⇒ Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = true;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                SolarEntry e;
                if (!Solar.TryGetValue(__instance, out e) || !e.Valid || __instance.parent == null || e.Map == null ||
                    !ReferenceEquals(e.Map, __instance.parent.Map) ||
                    e.Position != __instance.parent.Position || e.Rotation != __instance.parent.Rotation)
                { solarMisses++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 未生成面板（Map=null）不缓存：getter 只对已生成面板有意义
                SolarEpoch epoch;
                if (!SolarMaps.TryGetValue(e.Map, out epoch) || Volatile.Read(ref epoch.Value) != e.Generation)
                { e.Valid = false; solarMisses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = e.Value; __state = false; solarHits++;   // 命中：跳过逐格 Roofed 扫描
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception) { solarFaults++; if (meter) ModuleProbe.Miss(Slot); return true; }
        }
        private static void RoofAfter(CompPowerPlantSolar __instance, float __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            // ★ `__state` 为 true（前缀未命中）⇒ 本后缀不属模块有效路径 ⇒ Fallback；
            //   guard 假 / parent 缺 ⇒ Fallback；map 为 null ⇒ Miss；录成功 ⇒ Hit；抛错 ⇒ Miss。
            //   ⚠ 原来的 `if (__state || !Enabled() || __instance.parent == null) return;` 拆成两条，
            //     `||` 短路顺序与求值次数逐字不变。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state) { if (meter) ModuleProbe.Fallback(Slot); return; }   
            if (!Enabled() || __instance.parent == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                Map map = __instance.parent.Map;
                if (map == null) { solarMisses++; if (meter) ModuleProbe.Miss(Slot); return; }   // 未生成面板不缓存
                if (Solar.Count >= MaxSolar) Solar.Clear();         // 超限粗暴收缩（fail-safe=全部回源计算）
                SolarEpoch epoch;
                if (!SolarMaps.TryGetValue(map, out epoch))
                {
                    if (SolarMaps.Count >= MaxNets) { foreach (SolarEpoch old in SolarMaps.Values) UnhookMap(old); SolarMaps.Clear(); }
                    epoch = new SolarEpoch();
                    if (map != null && map.events != null) map.events.RoofChanged += epoch.RoofChanged;
                    SolarMaps.Add(map, epoch);
                }
                SolarEntry e;
                if (!Solar.TryGetValue(__instance, out e)) { e = new SolarEntry(); Solar.Add(__instance, e); }
                e.Map = map; e.Position = __instance.parent.Position; e.Rotation = __instance.parent.Rotation;
                e.Generation = Volatile.Read(ref epoch.Value); e.Value = __result; e.Valid = true;
                solarMisses++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception) { solarFaults++; if (meter) ModuleProbe.Miss(Slot); }
        }
        private static void UnhookMap(SolarEpoch epoch)
        {
            if (epoch == null) return;
            foreach (Map map in SolarMaps.Keys.ToArray())
                if (ReferenceEquals(SolarMaps[map], epoch) && map != null && map.events != null)
                    map.events.RoofChanged -= epoch.RoofChanged;
        }

        // ── 结算复刻 + 待开机候选扫描缓存 ──
        private static NetState GetState(PowerNet net)
        {
            NetState st;
            if (Nets.TryGetValue(net, out st)) return st;
            if (Nets.Count >= MaxNets) Nets.Clear();               // 超限粗暴收缩（fail-safe=新网走原路直至重建）
            st = new NetState();
            Nets.Add(net, st);
            return st;
        }
        // 候选扫描谓词与原版逐字同源；域拒绝=任一成员宿主带 CompAutoPowered。
        internal static bool Rescan(PowerNet net, NetState st, int now)
        {
            st.Scan.Clear();
            st.Shutdown.Clear();
            List<CompPowerTrader> pcs = net.powerComps;
            long producers = 0;
            for (int i = 0; i < pcs.Count; i++)
            {
                CompPowerTrader comp = pcs[i];
                if (comp.parent == null || comp.parent.GetComp<CompAutoPowered>() != null)
                { st.Ineligible = true; return false; }            // 时变 WantsToBeOn 输入不可证书化：整体原路
                if (comp.EnergyOutputPerTick > 0f) producers++;
                if (!comp.PowerOn && FlickUtility.WantsToBeOn(comp.parent) && !comp.parent.IsBrokenDown())
                    st.Scan.Add(comp);
            }
            st.Traders = pcs.Count; st.Batteries = net.batteryComps.Count; st.Producers = producers;
            st.SeenEpoch = st.Epoch; st.LastScan = now; st.Ineligible = false;
            scanRebuilds++;
            return true;
        }
        
        // Rescan 建档时只收录 PowerOn==false 的候选，故缓存内不变量恒为「这批设备此刻都还关着」；
        // 用缓存前对同一批候选逐个再读一次 get_PowerOn，任一读值变为 true 即判定建档值已变，
        // 当拍作废缓存并回原版全扫。失效方向仍是单调的——只会多扫，不会少扫。
        internal static bool PowerIntact(NetState st)
        {
            List<CompPowerTrader> scan = st.Scan;
            int count = scan.Count;
            powerOnReads += count;
            for (int i = 0; i < count; i++)
            {
                CompPowerTrader comp = scan[i];
                if (comp == null || comp.PowerOn) return false;
            }
            return true;
        }
        // 结算复刻：与原版逐行同源，唯二读点替换=时间（Now 缝）与电禁（Disabled 缝），
        // 唯一数据源替换=partsWantingPowerOn 静态扫描列表 → st.Scan 缓存（失效证书见上）。
        // CurrentEnergyGainRate/CurrentStoredEnergy/PowerOn setter/RandomElement/ChangeStoredEnergy
        // 全部调用游戏原方法——发电侧与储能侧永不缓存，随机流逐拍一致。
        private static void Replicate(PowerNet net, NetState st, int now)
        {
            float num = net.CurrentEnergyGainRate();
            float num2 = net.CurrentStoredEnergy();
            if (num2 + num >= -1E-07f && !Disabled(net))
            {
                float num3 = ((net.batteryComps.Count <= 0 || !(num2 >= 0.1f)) ? num2 : (num2 - 5f));
                if (num3 + num >= 0f)
                {
                    if (st.Scan.Count > 0)
                    {
                        int num4 = 200 / st.Scan.Count;
                        if (num4 < 30) num4 = 30;
                        if (now % num4 == 0)
                        {
                            int num5 = Mathf.Max(1, Mathf.RoundToInt((float)st.Scan.Count * 0.05f));
                            for (int j = 0; j < num5; j++)
                            {
                                CompPowerTrader compPowerTrader = st.Scan.RandomElement();
                                if (!compPowerTrader.PowerOn && num + num2 >= 0f - (compPowerTrader.EnergyOutputPerTick + 1E-07f))
                                {
                                    compPowerTrader.PowerOn = true;   // 真 setter：声音/信号/失效钩子全保留
                                    num += compPowerTrader.EnergyOutputPerTick;
                                }
                            }
                        }
                    }
                }
                replicaSurplus++;
                changeStoredEnergy(net, num);                       // 原方法直调（含 Distribution 全链）
            }
            else
            {
                replicaDeficit++;
                if (now % 20 != 0) return;
                st.Shutdown.Clear();
                List<CompPowerTrader> pcs = net.powerComps;         // 亏空支扫描不缓存（PowerOutput 时变，S2）
                for (int k = 0; k < pcs.Count; k++)
                    if (pcs[k].PowerOn && pcs[k].EnergyOutputPerTick < 0f)
                        st.Shutdown.Add(pcs[k]);
                if (st.Shutdown.Count > 0)
                {
                    int num6 = Mathf.Max(1, Mathf.RoundToInt((float)st.Shutdown.Count * 0.05f));
                    for (int l = 0; l < num6; l++)
                        st.Shutdown.RandomElement().PowerOn = false;  // 真 setter
                }
            }
        }
        private static bool TickBefore(PowerNet __instance)
        {
            // ★ 本挂载点是 R28 的决定性调用点（缓存拍的核心）。
            //   guard 假⇒Fallback；域不存在 / 已判不合格 / 重扫被拒 ⇒ Miss（回原版全扫）；
            //   走完复刻并短路原方法 ⇒ Hit；两处异常 ⇒ Miss（并由 Gate.Block 记录）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); vanillaTicks++; return true; }
            NetState st;
            int now;
            try
            {
                st = GetState(__instance);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); vanillaTicks++; return true; }
                now = Now();
                if (st.Ineligible) { if (meter) ModuleProbe.Miss(Slot); ineligibleTicks++; vanillaTicks++; return true; }
                bool stale = st.Epoch != st.SeenEpoch || st.LastScan == int.MinValue || now < st.LastScan ||
                    (long)now - st.LastScan > RebuildInterval;
                
                if (!stale && !PowerIntact(st)) { stale = true; powerOnStale++; }
                if (stale)
                {
                    if (!Rescan(__instance, st, now)) { if (meter) ModuleProbe.Miss(Slot); ineligibleTicks++; vanillaTicks++; return true; } // 域拒绝：整体原路
                    censusTraders += st.Traders; censusBatteries += st.Batteries;
                    censusProducers += st.Producers; censusTicks++;
                }
            }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R28缓存核证退出/" + Gate.Desc(e)); vanillaTicks++; return true; }
            // 复刻段：任何异常=本拍跳过原方法（防双重结算）+自停；未拦截路径永远=原版方法体。
            try { Replicate(__instance, st, now); cacheTicks++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R28结算复刻退出/" + Gate.Desc(e)); return false; }
        }
        private static Exception TickFault(Exception __exception)
        {
            // ★ 真异常 ⇒ 挂载点确实拦下了本拍 ⇒ Hit；无异常 ⇒ 本 finalizer 只是走过场 ⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__exception != null) { if (meter) ModuleProbe.Hit(Slot); Gate.Block(State, "R28挂载点异常退出"); }
            else if (meter) ModuleProbe.Fallback(Slot);
            return __exception;
        }

        public static void Clear()
        {
            Nets.Clear();
            Solar.Clear();
            foreach (SolarEpoch epoch in SolarMaps.Values.ToArray()) UnhookMap(epoch);
            SolarMaps.Clear();
        }
        public static string Report()
        {
            return "R28 cache-ticks=" + cacheTicks + " vanilla-ticks=" + vanillaTicks + " ineligible-ticks=" + ineligibleTicks + " scan-rebuilds=" + scanRebuilds + " surplus=" + replicaSurplus + " deficit=" + replicaDeficit + " solar-hits=" + solarHits + " solar-misses=" + solarMisses + " solar-faults=" + solarFaults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R28 nets=" + Nets.Count + " cache-ticks=" + cacheTicks + " vanilla-ticks=" + vanillaTicks +
                " ineligible-ticks=" + ineligibleTicks + " scan-rebuilds=" + scanRebuilds +
                " surplus=" + replicaSurplus + " deficit=" + replicaDeficit +
                " bump(poweron-read=" + powerOnReads + " poweron-stale=" + powerOnStale + " flick=" + bumpFlick +
                " schedule=" + bumpSchedule + " breakdown=" + bumpBreakdown + " member=" + bumpMember + " resetvars=" + bumpReset + ")" +
                " distribute(skip0b=" + distributeSkips + " runs=" + distributeRuns + ")" +
                " census(ticks=" + censusTicks + " traders=" + censusTraders + " batteries=" + censusBatteries +
                " producers=" + censusProducers + ")" +
                " solar(hits=" + solarHits + " miss=" + solarMisses + " roof-bump=" + solarRoofBumps +
                " fault=" + solarFaults + ")";
        }
    }
}
