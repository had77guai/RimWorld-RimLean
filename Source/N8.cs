using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // N8 · D5.4 电网/环境域 · 「环境节拍重复求值去重」
    //
    // 审查清单 D5.4（9 条）落地面：
    
    //        —— 取其 IL 层实证确认的同一 tick 重复求值两处：
    //           (a) Room.UsesOutdoorTemperature 逐格重算；
    //           (b) WeatherManager.SnowRate / RainRate / SandRate 逐格回到天气对象重读。
    
    //   其余 7 条未做，清单与原因见模块设计记录。
    //
    // 独立性核对（详见模块设计记录）：
    
    
    //   三者与本模块无同一收益面，不按经验主义合并。
    //
    // 为什么这三处可以判为 A0 级等价安全：
    //   它们的「输入」都封闭在一个 tick 内不可变 —— 同一个 map、同一段 tick int、
    //   同一个 Room / 同一个 WeatherManager 引用下的属性 getter，返回值只由这些输入决定。
    //   所以「同一 tick 内重复求同一函数 -> 记下来直接用」在语义上等价。
    //   但跨 tick 绝不等价（天气拉平 lerp 每 tick 都在变），因此本模块只做「当 tick 内」缓存，tick 前进即作废。
    [LeanModule("N8", "环境节拍重复求值去重", 2), HarmonyPatch]
    public static class N8
    {
        public static ModuleState State;

        public const string ContractId = "N8.A0.env-domain.v1";

        // 换行必须是转义序列，不得写成真换行（历史上曾因真换行触发 CS1010 编译错误）。
        // 文案已按项目术语规范自检（不在本文件逐字抄录禁用术语，以免自撞字面扫描）。
        public const string ContractDescription = "改什么：地图每 tick 都要跑一遍天气与环境计算。其中少数取值方法在同一 tick 内会被反复调用很多次（房间是否按室外温度算、当前的雪率、雨率、沙尘率），本模块把算过的值暂时记起来，同一 tick 内取同一个物件的同一个值就直接用现成的。缓存键由 tick、物件身份、属性槽位三项组成，三项齐备才算同一份中间结果。\n好处：理论上减少同一 tick 内重复求值的次数；记的是游戏自己的取值方法的返回值，命中一次即等同于原版重算一次。\n代价：额外占用两张小表，条数上限两千零四十八。取键与核键本身是新增开销；本机未实测收益，所以保持默认关闭，开启属于实验，没效果属正常。\n安全：记录只在单个 tick 内有效，tick 前进即整表作废；条数触顶也整表作废，不留半张旧表；取不到、取表失败、模块已停用或执行链版本变化一律按取不到处理，走原版重算，结果不变。";

        // 宿主 Assembly-CSharp.dll 的 SHA256 统一取自 Core.cs 的宿主指纹常量，不在本文件二次硬编码。
        // 四元组回退列（按补丁目标成表）：
        //   Verse.Room          ｜ get_UsesOutdoorTemperature ｜ N8.UsesOutdoorTemperature ｜ Assembly-CSharp.dll ｜ 宿主指纹常量
        //   RimWorld.WeatherManager ｜ get_SnowRate            ｜ N8.SnowRate               ｜ Assembly-CSharp.dll ｜ 宿主指纹常量
        //   RimWorld.WeatherManager ｜ get_RainRate            ｜ N8.RainRate               ｜ Assembly-CSharp.dll ｜ 宿主指纹常量
        //   RimWorld.WeatherManager ｜ get_SandRate            ｜ N8.SandRate               ｜ Assembly-CSharp.dll ｜ 宿主指纹常量

        // 键值 = (当前 tick, 目标对象引用, 属性槽位)。三项齐备才算同一份中间结果。
        // Slot 为什么必须进键：WeatherManager 这一个实例上挂了 SnowRate / RainRate / SandRate 三个 getter，
        // 只用 (tick, instance) 会把三种率互相串味 —— 这是初稿踩过的坑，故显式加 Slot。
        private struct Key : IEquatable<Key>
        {
            public int Tick;
            public object Target;
            public int Slot;
            public bool Equals(Key other)
            {
                return Tick == other.Tick && Slot == other.Slot && ReferenceEquals(Target, other.Target);
            }
            public override bool Equals(object other) { return other is Key && Equals((Key)other); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = Tick * 397;
                    hash ^= Slot;
                    hash *= 397;
                    return hash ^ (Target == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Target));
                }
            }
        }

        private const int MaxEntries = 2048;

        // ★ 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
        //   `harmony.Patch(...)` 手工挂 4 个目标共 8 个挂载点（Core.cs:3694 的分派互斥 ——
        
        //   类级 `[HarmonyPatch]` / `[HarmonyTargetMethods]` 是**死特性**）
        //   ⇒ 插桩点只能落在下面 8 个自有钩子体里。
        
        
        //   （N8.cs:57，缓存键的「属性槽位」业务字段）。它是**嵌套类型 Key 的实例字段**，
        //   不是 N8 自身的成员，故与本常量既不构成 CS0102，`GetField("Slot", Public|NonPublic|Static)`
        
        //   且该匹配规则**不含 `Instance`** ⇒ `Key.Slot` 这个 public **实例**字段永不参与匹配。
        //   ⇒ 本常量**必须**就叫 `Slot`：ModuleProbe 的普查与中央表对账都按字段名 `Slot` 查找
        //   （`SelfCheck` 对 `SlotConstIds` 的每一条都要求该名字存在且为 literal int），
        //   改名成别的会让本模块**在加载期抛错「已登记为已插桩但没有 const int Slot」**。
        //   ⚠ 该结论是**实测**的，不是推理：沙箱里用 Roslyn 4.14 编了一个最小样例，
        
        //   `/warnaserror+` **零错误**，且 `GetField("Slot", Public|NonPublic|Static)` 读回
        //   `IsLiteral=True / Type=System.Int32 / Value=15` ⇒ 反射面无 `AmbiguousMatchException`。
        //   ⚠⚠ **边界订正**：上面那句「无 AmbiguousMatchException」是**实测**结论，
        //   而它成立是**结构性的**：`GetField` **永不走进嵌套类型**，且 `Public|NonPublic|Static`
        //   **不带 `FlattenHierarchy`** ⇒ 在这个调用形状下 **`AmbiguousMatchException` 不可达**
        //   （不是「本模块不会」，是**这个形状都不会**）。
        //   顺带订正旧措辞：把「同名静态字段」列作「反射歧义」形态是**错的** ——
        
        //   实测**同样**返回外层 const、**无异常**；嵌套**类型**叫 `Slot` 而外层无 `Slot` 字段时返回 **NULL**；
        //   真正的编译期冲突只有「外层 const + **同类型**内同名」的 **CS0102**。
        //   ⚠ 不改名的理由是 **`SelfCheck` 三处按**字段名** `Slot` 查找**（改名**加载期**抛），
        //   **不是**反射歧义 —— 反射歧义在本形状下压根不存在。
        private const int Slot = 15;

        // 房间属性槽位
        private const int SlotUsesOutdoorTemperature = 1;
        // 天气率属性槽位（三值互不相等，且不允许按字符派生，防拼写漂移引发串味）
        private const int SlotSnowRate = 2;
        private const int SlotRainRate = 3;
        private const int SlotSandRate = 4;

        private static readonly Dictionary<Key, bool> Flags = new Dictionary<Key, bool>();
        private static readonly Dictionary<Key, float> Values = new Dictionary<Key, float>();

        private static int currentTick = int.MinValue;

        // 探针读数
        private static long hitsRoom, missesRoom, hitsRate, missesRate, clears;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        private static bool TickAlive()
        {
            try { return Find.TickManager != null; }
            catch (Exception e) { Probe.ReportException(Slot, "N8", e); return false; }
        }

        private static int NowTick()
        {
            try { return Find.TickManager == null ? currentTick : Find.TickManager.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "N8", e); return currentTick; }
        }

        // 缓存进入前的照料：
        //   - tick 前进 -> 整表作废（这是本模块语义安全的支点，绝不能省）
        //   - 超上限 -> 整表作废（保守优先：宁可全 miss 走原版，也不留半张脏表）
        // 保守优先：照料失败即 Gate.Block 整个模块，不留半吊子状态。
        private static void Maintain(int tick)
        {
            try
            {
                bool rolled = tick != currentTick;
                if (!rolled && Flags.Count < MaxEntries && Values.Count < MaxEntries) return;
                if (rolled) currentTick = tick;
                if (Flags.Count != 0 || Values.Count != 0)
                {
                    Flags.Clear();
                    Values.Clear();
                    clears++;
                }
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "N8.情理/" + Gate.Desc(e));
            }
        }

        private static bool TryGetFlag(object target, int slot, out bool value)
        {
            value = false;
            try
            {
                if (!Gate.CanUse(State) || target == null || !TickAlive()) return false;
                int tick = NowTick();
                Maintain(tick);
                if (!Current(Gate.ContractRevision)) return false;
                Key key;
                key.Tick = tick;
                key.Target = target;
                key.Slot = slot;
                return Flags.TryGetValue(key, out value);
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "N8.查记/" + Gate.Desc(e));
                return false;
            }
        }

        private static void SetFlag(object target, int slot, bool value)
        {
            try
            {
                if (!Gate.CanUse(State) || target == null || !TickAlive()) return;
                int tick = NowTick();
                Maintain(tick);
                if (!Current(Gate.ContractRevision)) return;
                Key key;
                key.Tick = tick;
                key.Target = target;
                key.Slot = slot;
                Flags[key] = value;
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "N8.记入/" + Gate.Desc(e));
            }
        }

        private static bool TryGetValue(object target, int slot, out float value)
        {
            value = 0f;
            try
            {
                if (!Gate.CanUse(State) || target == null || !TickAlive()) return false;
                int tick = NowTick();
                Maintain(tick);
                if (!Current(Gate.ContractRevision)) return false;
                Key key;
                key.Tick = tick;
                key.Target = target;
                key.Slot = slot;
                return Values.TryGetValue(key, out value);
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "N8.查值/" + Gate.Desc(e));
                return false;
            }
        }

        private static void SetValue(object target, int slot, float value)
        {
            try
            {
                if (!Gate.CanUse(State) || target == null || !TickAlive()) return;
                int tick = NowTick();
                Maintain(tick);
                if (!Current(Gate.ContractRevision)) return;
                Key key;
                key.Tick = tick;
                key.Target = target;
                key.Slot = slot;
                Values[key] = value;
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "N8.值记入/" + Gate.Desc(e));
            }
        }

        // ==========================================================================
        // 拦截点 ①：Verse.Room.get_UsesOutdoorTemperature
        // 原版签名：public bool UsesOutdoorTemperature { get; }  —— 源码行 171244
        // ==========================================================================
        public static bool UsesOutdoorTemperature(Room __instance, ref bool __result)
        {
            if (!Gate.CanUse(State)) return true;
            // ★ 探针计量：缓存命中⇒Hit；缓存未命中⇒Miss。
            //   ⚠ 本钩子体内**没有模块级 guard**（模块让路判定在 TryGetFlag 内部），
            
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool cached;
            if (TryGetFlag(__instance, SlotUsesOutdoorTemperature, out cached))
            {
                __result = cached;
                hitsRoom++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                      // 命中：跳过原方法
            }
            missesRoom++;
            if (State != null) State.Misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return true;                           // 未命中：走原版
        }

        public static void UsesOutdoorTemperatureAfter(Room __instance, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            // ★ 探针计量：独立「每调用点」。本后缀是「原版算完记回缓存」，只有一条出路⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            SetFlag(__instance, SlotUsesOutdoorTemperature, __result);
        }

        // ==========================================================================
        // 拦截点 ②③④：RimWorld.WeatherManager.get_SnowRate / get_RainRate / get_SandRate
        // 原版签名：public float SnowRate { get; } 等 —— 源码行 498196 / 498198 / 498200
        // ==========================================================================
        public static bool SnowRate(WeatherManager __instance, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            // ★ 探针计量：同 UsesOutdoorTemperature —— 命中⇒Hit；未命中⇒Miss；本体内无模块级 guard。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            float cached;
            if (TryGetValue(__instance, SlotSnowRate, out cached))
            {
                __result = cached;
                hitsRate++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            missesRate++;
            if (State != null) State.Misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }

        public static void SnowRateAfter(WeatherManager __instance, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            SetValue(__instance, SlotSnowRate, __result);
        }

        public static bool RainRate(WeatherManager __instance, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            float cached;
            if (TryGetValue(__instance, SlotRainRate, out cached))
            {
                __result = cached;
                hitsRate++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            missesRate++;
            if (State != null) State.Misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }

        public static void RainRateAfter(WeatherManager __instance, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            SetValue(__instance, SlotRainRate, __result);
        }

        public static bool SandRate(WeatherManager __instance, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            float cached;
            if (TryGetValue(__instance, SlotSandRate, out cached))
            {
                __result = cached;
                hitsRate++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            missesRate++;
            if (State != null) State.Misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }

        public static void SandRateAfter(WeatherManager __instance, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            SetValue(__instance, SlotSandRate, __result);
        }

        // ==========================================================================
        // 接口成员
        // ==========================================================================
        public static MethodBase[] Targets()
        {
            return new MethodBase[]
            {
                AccessTools.PropertyGetter(typeof(Room), "UsesOutdoorTemperature"),      // Verse.Room —— 见 N8 命名空间说明
                AccessTools.PropertyGetter(typeof(WeatherManager), "SnowRate"),
                AccessTools.PropertyGetter(typeof(WeatherManager), "RainRate"),
                AccessTools.PropertyGetter(typeof(WeatherManager), "SandRate")
            };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[]
            {
                // 房间侧的选中 getter 组成本模块 cache 的输入面；任何一侧被第三方改写 -> Gate 自动 Block。
                AccessTools.PropertyGetter(typeof(Room), "CellCount"),
                AccessTools.PropertyGetter(typeof(Room), "TouchesMapEdge"),
                AccessTools.PropertyGetter(typeof(Room), "OpenRoofCount"),
                AccessTools.Method(typeof(Room), "OpenRoofCountStopAt", new[] { typeof(int) }),
                AccessTools.PropertyGetter(typeof(Room), "Temperature"),
                // 天气侧的 lerp 面决定了 SnowRate/RainRate/SandRate 的值，同样纳管。
                AccessTools.PropertyGetter(typeof(WeatherManager), "TransitionLerpFactor"),
                AccessTools.PropertyGetter(typeof(WeatherManager), "CurWeatherLerped"),
                AccessTools.PropertyGetter(typeof(WeatherManager), "CurWeatherPerceived")
            };
        }

        // 多目标模块的安装器形态照抄 R07.cs L204（Core.cs L335 会优先调用 Install）。
        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            harmony.Patch(m[0], prefix: Patch(nameof(UsesOutdoorTemperature)), postfix: Patch(nameof(UsesOutdoorTemperatureAfter)));
            harmony.Patch(m[1], prefix: Patch(nameof(SnowRate)), postfix: Patch(nameof(SnowRateAfter)));
            harmony.Patch(m[2], prefix: Patch(nameof(RainRate)), postfix: Patch(nameof(RainRateAfter)));
            harmony.Patch(m[3], prefix: Patch(nameof(SandRate)), postfix: Patch(nameof(SandRateAfter)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(N8), name)); }

        public static string Validate()
        {
            MethodBase[] targets = Targets();
            if (targets == null || targets.Length != 4) return "N8目标方法集缺失";
            // 保守优先：任何一处签名解析不到 -> 直接让 Gate Block 掉，不许带病运行。
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) return "N8目标签名缺失：" + i;

            if (Gate.HostGeneration != HostGen.V17)
                return "N8宿主程序集未认证";

            return null;
        }

        public static void Clear()
        {
            Flags.Clear();
            Values.Clear();
            currentTick = int.MinValue;
            hitsRoom = missesRoom = hitsRate = missesRate = clears = 0;
        }

        public static string Report()
        {
            return "N8 hit-room=" + hitsRoom + " miss-room=" + missesRoom + "｜hit-rate=" + hitsRate + " miss-rate=" + missesRate + "｜roll=" + clears + "｜cache=" + Flags.Count + "+" + Values.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "N8 hit-room=" + hitsRoom + " miss-room=" + missesRoom +
                   "｜hit-rate=" + hitsRate + " miss-rate=" + missesRate +
                   "｜roll=" + clears +
                   "｜cache=" + Flags.Count + "+" + Values.Count +
                   "｜tick=" + (currentTick == int.MinValue ? "-" : currentTick.ToString());
        }
    }
}
