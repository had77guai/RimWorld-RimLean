using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // R02：纯展示子段降频刷新（k=2）。
    
    // ResourceReadout.DrawResourceSimple 三个绘制方法上各挂一个 Transpiler，而这三个方法
    // 均被第三方 mod 触碰（DoCategory：第三方 PinningSys 转译体；DoThingDef/DrawResourceSimple：
    // 第三方转译体），同法双改体 → 整模块 Block。
    // 现改为在取数口 ResourceCounter.GetCount(ThingDef) 与 GetCountIn(ThingCategoryDef) 上
    // 挂 Prefix/Postfix 对：命中降频窗口（判定逐字沿用 ComputeImmediate 的只读条件）时，
    // Prefix 改写 __result 并跳过原查询；窗口外原样放行走原版。三个绘制方法上不再挂任何补丁。
    // 已知代价：窗口判定比原实现宽一档——同帧同条件（同为 IMGUI Repaint、无窗口、
    // 鼠标与选中未变、语言未变、100ms 内）的其它绘制者也会读到快照值。这是这条路径唯一
    // 的语义差异，其余调用点（建造、账单、医疗、工作分配等游戏逻辑）仍走原版即时查询。
    [LeanModule("R02", "资源栏数量降频取数", 2), HarmonyPatch]
    public static class R02
    {
        public static ModuleState State;
        public const string ContractId = "R02.A1.resource-readout-count.v1";
        public const string ContractDescription = "改什么：资源栏（含分类展开）里每种资源的数量，原本每查一次都现问地图资源表一遍；本模块挂在原版的资源计数查询上，同一帧内隔一次查询沿用上一次查到的数字，判定成立时直接改写返回值并跳过原查询。\n好处：资源种类多、地图大时，这一段的重复查询次数减半；帧率收益待测，本模块不承诺毫秒数。\n代价：判定窗口比只改资源栏绘制宽一档——同一帧内、同样处在界面重绘阶段、没有打开任何面板、鼠标位置与选中数量未变、语言未变、且距上次刷新不足 ... 毫秒的其它绘制代码，也会读到这份快照；复用的数字来自本帧上一次查询，不跨帧。建造、账单、医疗、工作分配等不在界面重绘阶段发生的读取一律现查，不受影响。\n安全网：只对认定的原版资源计数查询挂补丁，答案只存在本模块自己的表里；条目达上限、非资源定义、模块未启用或合同版本不符时原样放行走原查询；窗口外一律现查；关闭后下一次取数即恢复完整原路；异常自动停用并发信指名本模块。";

        // 路线卷授权档位为 k=2 或 k=4；31 代首期只做 k=2 一档（跳过 1 次，第 2 帧刷新）。
        public const int K = 2;
        public const int MaxEntries = 4096;
        public const int ExpireMs = 100;

        
        // RimWorld.ResourceCounter｜GetCount(ThingDef)｜R02.PrefixCountDef/PostfixCountDef
        // RimWorld.ResourceCounter｜GetCountIn(ThingCategoryDef)｜R02.PrefixCountCat/PostfixCountCat

        private static MethodInfo countDef, countCat, countGroup;
        // 逐调用捕获态：Prefix 放行原查询时置位，由 Postfix 负责回填快照条目。
        private struct Capture
        {
            public bool Store;
        }

        private static readonly Dictionary<ThingDef, int> Counts = new Dictionary<ThingDef, int>();
        private static readonly Dictionary<ThingCategoryDef, int> CatCounts = new Dictionary<ThingCategoryDef, int>();
        // 批04·新补丁①：GetCountIn(ThingRequestGroup) 的降频快照。
        // ⚠ 枚举型（值类型）不能直接当字典键的等价判据用 —— 用 int 底值，
        //   避免 ToString/GetHashCode 的分配，同时天然按值判等。
        private static readonly Dictionary<int, int> GroupCounts = new Dictionary<int, int>();
        private static ResourceCounter owner;
        private static int snapFrame = -1, snapTick = -1, snapSelection = -1, snapMs, skips;
        private static int immediateFrame = -1;
        private static bool snapValid, immediateValue = true;
        private static Vector2 snapMouse;
        private static object snapLanguage;
        private static long refreshed, reused, computed, passthrough, forced;
        // 立即失效六条件首因计数，与 ComputeImmediate 短路序一一对应（空事件/非重绘/有窗口/鼠标移/选中变/语言变/超时/放行）。
        // 口径与 refreshed 等现行计数器一致：仅主线程 IMGUI 回调内单线程递增、不加锁，long 累计以 long.MaxValue 为上限、
        // 实际量级远离溢出，故不加饱和分支；Clear() 亦不复位累计值（与 refreshed 同口径，只复位每帧锁与快照）。
        private static long immNull, immNonRepaint, immWindow, immMouse, immSelect, immLang, immTimeout, immPass;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (countDef != null && countCat != null && countGroup != null) return;
            countDef = AccessTools.Method(typeof(ResourceCounter), "GetCount", new[] { typeof(ThingDef) });
            countCat = AccessTools.Method(typeof(ResourceCounter), "GetCountIn", new[] { typeof(ThingCategoryDef) });
            // 批04·新补丁①：GetCountIn(ThingRequestGroup) 重载（宿主 MethodDef[47927]，参数名 group）。
            
            // 而原实现只挂了 (ThingDef) 与 (ThingCategoryDef) 两个口 ⇒ 该子项此前是零覆盖。
            countGroup = AccessTools.Method(typeof(ResourceCounter), "GetCountIn", new[] { typeof(ThingRequestGroup) });
        }
        public static MethodBase[] Targets()
        {
            Resolve();
            var targets = new MethodBase[] { countDef, countCat, countGroup };
            if (targets.Any(m => m == null)) throw new MissingMethodException("R02原资源计数查询签名缺失");
            return targets;
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            Resolve();
            if (countDef == null || countCat == null || countGroup == null) throw new MissingMethodException("R02原资源计数查询签名缺失");
            return Gate.Methods(typeof(ResourceCounter), typeof(ResourceReadout), typeof(Listing_ResourceReadout))
                .Concat(new MethodBase[] { countDef, countCat, countGroup }).Distinct().ToArray();
        }
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R02), name)); }
        public static void Install(Harmony harmony)
        {
            // ★ S2-2·B3-B 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 2 个目标共 4 个挂载点（Core.cs:3694 的分派互斥 ——
            
            //   类级 `[HarmonyPatch]` 是**死特性**）⇒ 插桩点落在下面 4 个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            Resolve();
            if (countDef == null || countCat == null || countGroup == null) throw new MissingMethodException("R02原资源计数查询签名缺失");
            harmony.Patch(countDef, prefix: Patch(nameof(PrefixCountDef)), postfix: Patch(nameof(PostfixCountDef)));
            harmony.Patch(countCat, prefix: Patch(nameof(PrefixCountCat)), postfix: Patch(nameof(PostfixCountCat)));
            // 批04·新补丁①：第三个取数口。实测宿主该重载参数名是 group（前缀用 __0 取参，
            // 不依赖名字 —— 与 PrefixCountCat 同形态，避开 R02.cs:165 登记过的形参名不匹配缺陷）。
            harmony.Patch(countGroup, prefix: Patch(nameof(PrefixCountGroup)), postfix: Patch(nameof(PostfixCountGroup)));
        }

        // ★ S2-2·B3-B 计量轴常量。Slot = manifest 行号 30（**从 Manifest[] 顺序实数得出**，非抄）。
        private const int Slot = 30;
        public static string Validate()
        {
            return "R02安全停用：实机968万次调用0命中，零收益纯开销，停用不挂载";
#pragma warning disable CS0162
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R02要求G0合同政策v2";
            if (countDef == null || countDef.ReturnType != typeof(int)) return "R02原资源计数查询签名缺失";
            if (countCat == null || countCat.ReturnType != typeof(int)) return "R02原分类计数查询签名缺失";
            if (countGroup == null || countGroup.ReturnType != typeof(int)) return "R02原组计数查询签名缺失";
            return null;
#pragma warning restore CS0162
        }
        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }
        private static int Tick()
        {
            
            if (Verse.Current.Game == null) return -1;
            TickManager manager = Find.TickManager;
            return manager == null ? -1 : manager.TicksGame;
        }
        // 立即失效条件：输入变更、打开面板、鼠标进入、选中变化、语言切换、100ms 到期。
        // 六条件逐项拆（短路序与阈值不变）：每次实际求值只计最先命中的失效首因，全部通过计放行；
        // 计数口径（实际求值次数、Repaint 锁命中不重复计数）见 Immediate() 的相位锁注释。
        private static bool ComputeImmediate(Event current)
        {
            if (current == null) { immNull++; return true; }
            if (current.type != EventType.Repaint) { immNonRepaint++; return true; }
            WindowStack windowStack = Find.WindowStack;
            if (windowStack != null && windowStack.Count != 0) { immWindow++; return true; }
            Vector2 mousePosition = current.mousePosition;
            if (snapMouse.x != mousePosition.x || snapMouse.y != mousePosition.y) { immMouse++; return true; }
            Selector selector = Find.Selector;
            if (selector == null || selector.NumSelected != snapSelection) { immSelect++; return true; }
            if (!ReferenceEquals(LanguageDatabase.activeLanguage, snapLanguage)) { immLang++; return true; }
            if (unchecked(Environment.TickCount - snapMs) > ExpireMs) { immTimeout++; return true; }
            immPass++;
            return false;
        }
        private static bool Immediate()
        {
            Event current = Event.current;
            // 按帧锁机理（修同帧 Repaint 不可达，原首调锁整帧）：一帧内 OnGUI 先 Layout 后 Repaint，
            // 同一帧会先后出现非 Repaint 与 Repaint 两种事件。原实现首调即把结论锁死整帧：首调落在
            // 空事件/Layout 时锁 true，本帧后续 Repaint 再查也直接返回 true，快照永不命中。
            // 现仅 Repaint 相位启用按帧缓存（同帧同相位内窗口/鼠标/选中/语言稳定，沿用本帧首个 Repaint 判定）；
            // 空事件/非 Repaint 逐调现算且不写帧锁，使同帧后续 Repaint 仍能被正常判定。
            // 六条件本身一字未改：ComputeImmediate 的短路序与阈值 ExpireMs 保持原样，放宽的只是
            // 错误的跨相位锁，不是失效语义。诊断口径：首因计数只统计实际求值次数，Repaint 同帧锁命中时
            // 不重复计数，故八项之和等于求值总次数而非查询总次数。
            if (current == null || current.type != EventType.Repaint) return ComputeImmediate(current);
            int frame = Time.frameCount;
            if (frame == immediateFrame) return immediateValue;
            immediateFrame = frame;
            immediateValue = ComputeImmediate(current);
            return immediateValue;
        }
        private static void Start(ResourceCounter counter)
        {
            owner = counter;
            snapFrame = Time.frameCount;
            snapTick = Tick();
            skips = 0;
            snapMs = Environment.TickCount;
            Event current = Event.current;
            snapMouse = current == null ? Vector2.zero : current.mousePosition;
            Selector selector = Find.Selector;
            snapSelection = selector == null ? -1 : selector.NumSelected;
            snapLanguage = LanguageDatabase.activeLanguage;
            // 三字典本空时跳过 Clear：空表 Clear 仍付版本递增与桶数组处理，高频调用下是纯浪费；非空才清，清后为空，语义不变。
            if (Counts.Count != 0) Counts.Clear();
            if (CatCounts.Count != 0) CatCounts.Clear();
            if (GroupCounts.Count != 0) GroupCounts.Clear();
            snapValid = true;
        }
        // 返回 true 表示本次是刷新（快照已重建），false 表示沿用上一帧快照。
        private static bool Take(ResourceCounter counter)
        {
            if (snapValid && ReferenceEquals(counter, owner) && Time.frameCount == snapFrame &&
                Tick() == snapTick && skips < K - 1)
            {
                if (!Immediate()) { skips++; return false; }
                forced++;
            }
            Start(counter);
            refreshed++;
            return true;
        }
        [HarmonyPrefix]
        
        // (ThingDef rDef)（反射实测），不是 def。Harmony 按名字取参，名字对不上就在挂载那一刻抛
        //   Exception: Parameter "def" not found in method ...GetCount(ThingDef rDef)
        // 本模块当前被「依赖合同未闭合」挡在挂载之前，故一直潜伏。
        private static bool PrefixCountDef(ResourceCounter __instance, ThingDef __0, ref int __result, out Capture __state)
        {
            // ★ B3-B：实参空 / 执行链版本不符⇒Fallback；快照命中⇒Hit；未命中⇒Miss（交还原版并登记回填）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Capture);
            if (__instance == null || __0 == null) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            if (!Current(revision)) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                bool fresh = Take(__instance);
                int value;
                if (!fresh && Counts.TryGetValue(__0, out value)) { reused++; State.Hits++; __result = value; if (meter) ModuleProbe.Hit(Slot); return false; }
                __state.Store = true;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Gate.Block(State, "R02.资源栏数量/" + Gate.Desc(e));
                passthrough++;
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
        }
        [HarmonyPostfix]
        private static void PostfixCountDef(ThingDef __0, int __result, Capture __state)
        {
            // ★ B3-B：独立「每调用点」。`__state.Store == false` ⇔ 前缀未登记回填
            //   （实参空 / 版本不符 / 已命中作答 / 前缀抛异常）⇒ 本后缀无回填可做 ⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__state.Store) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                // 非资源定义在原版里会走「登记并报一次错」的分支，不入缓存，保持该分支原样。
                if (__0.CountAsResource && Counts.Count < MaxEntries) Counts[__0] = __result;
                computed++;
                State.Misses++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R02.资源栏数量回填/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        [HarmonyPrefix]
        private static bool PrefixCountCat(ResourceCounter __instance, ThingCategoryDef __0, ref int __result, out Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Capture);
            if (__instance == null || __0 == null) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            if (!Current(revision)) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                bool fresh = Take(__instance);
                int value;
                if (!fresh && CatCounts.TryGetValue(__0, out value)) { reused++; State.Hits++; __result = value; if (meter) ModuleProbe.Hit(Slot); return false; }
                __state.Store = true;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Gate.Block(State, "R02.资源栏分类数量/" + Gate.Desc(e));
                passthrough++;
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
        }
        [HarmonyPostfix]
        private static void PostfixCountCat(ThingCategoryDef __0, int __result, Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__state.Store) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (CatCounts.Count < MaxEntries) CatCounts[__0] = __result;
                computed++;
                State.Misses++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R02.资源栏分类数量回填/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        // 批04·新补丁①：GetCountIn(ThingRequestGroup) 的降频前/后置。
        // 语义与另两个口逐字同型：命中降频窗口且已有快照 ⇒ 改写 __result 并跳过原查询；
        // 否则原样放行，由后置回填快照。异常一律 Block + 原路放行。
        [HarmonyPrefix]
        private static bool PrefixCountGroup(ResourceCounter __instance, ThingRequestGroup __0, ref int __result, out Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Capture);
            if (__instance == null) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            if (!Current(revision)) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                bool fresh = Take(__instance);
                int value;
                if (!fresh && GroupCounts.TryGetValue((int)__0, out value)) { reused++; State.Hits++; __result = value; if (meter) ModuleProbe.Hit(Slot); return false; }
                __state.Store = true;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Gate.Block(State, "R02.资源栏组计数/" + Gate.Desc(e));
                passthrough++;
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
        }
        [HarmonyPostfix]
        private static void PostfixCountGroup(ThingRequestGroup __0, int __result, Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__state.Store) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (GroupCounts.Count < MaxEntries) GroupCounts[(int)__0] = __result;
                computed++;
                State.Misses++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R02.资源栏组计数回填/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        public static void Clear()
        {
            Counts.Clear();
            CatCounts.Clear();
            GroupCounts.Clear();
            snapValid = false;
            owner = null;
            skips = 0;
            snapFrame = -1;
            snapTick = -1;
            snapSelection = -1;
            snapMs = 0;
            snapMouse = Vector2.zero;
            snapLanguage = null;
            immediateFrame = -1;
            immediateValue = true;
        }
        public static string Diagnostics()
        {
            return "R02 k=" + K + "｜刷新帧=" + refreshed + "｜沿用=" + reused + "｜强制刷新=" + forced +
                "｜本帧现算=" + computed + "｜原路=" + passthrough + "｜条目=" + (Counts.Count + CatCounts.Count + GroupCounts.Count) +
                "｜命中=" + (State == null ? 0 : State.Hits) + "｜未命中=" + (State == null ? 0 : State.Misses) + "｜失效首因[空事件=" + immNull + " 非重绘=" + immNonRepaint + " 有窗口=" + immWindow + " 鼠标移=" + immMouse + " 选中变=" + immSelect + " 语言变=" + immLang + " 超时=" + immTimeout + " 放行=" + immPass + "]";
        }

        public static string Report()
        {
            return "R02 k=" + K + "｜刷新帧=" + refreshed + "｜沿用=" + reused + "｜强制刷新=" + forced + "｜本帧现算=" + computed + "｜原路=" + passthrough + "｜条目=" + (Counts.Count + CatCounts.Count + GroupCounts.Count) + "｜命中=" + (State == null ? 0 : State.Hits) + "｜未命中=" + (State == null ? 0 : State.Misses) + "｜失效首因[空事件=" + immNull + " 非重绘=" + immNonRepaint + " 有窗口=" + immWindow + " 鼠标移=" + immMouse + " 选中变=" + immSelect + " 语言变=" + immLang + " 超时=" + immTimeout + " 放行=" + immPass + "]" + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
