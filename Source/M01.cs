using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("M01", "网格单扫注销", 1, HostGen.V17), HarmonyPatch]
    public static class M01
    {
        public static ModuleState State;
        public static void Bind(ModuleState s) { State = s; }
        public const string ContractId = "M01.deregister-in-cell.v1";
        public const string ContractDescription = "改什么：网格注销目标 ThingGrid::DeregisterInCell(Thing,IntVec3) 内部先用 List<Thing>::Contains 扫描确认元素在格、命中后再用 List<Thing>::Remove 第二次扫描删除；本模块把 Contains 调用改指到替换体 ContainsOrRemove，模块活跃时直接 Remove 并返回 false 跳过原版的第二次扫描分支，元素不在格时效果与原版相同（都只扫一次）。\n好处：成功注销时省掉第二次线性扫描，扫描次数从两次降为一次；元素不在格时扫描次数与原版相同。无实测收益数字。\n代价：List.Remove 内部用 Equals 比较，若某个已加载的 Thing 子类重写了 IEquatable<Thing> 的相等实现，Remove 可能删错「相等但不是同一个」的元素、或漏删目标元素，与原版先 Contains 再 Remove 的结果不同；每次调用多一次方法跳转与守卫判断。\n安全网：Validate 先硬核目标方法存在、为实例方法、双参签名 (Thing,IntVec3) 不变，List<Thing>::Contains 与替换体可解析，再逐程序集扫描全部已加载程序集中 Thing 子类的 IEquatable<Thing> 接口映射（元数据 Token 与所属 Module 都相同才算原实现），发现非原实现即返回 BLOCK 字符串停用本模块，部分可加载程序集只跳过不拖垮整轮扫描；模块未绑定、未激活或非主线程时替换体直接委托原版 List.Contains；Transpiler 先对指令流做快照只改副本，失败时 Block 本模块并返回未改动的原指令副本，异常不穿透宿主调用栈。";
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(ThingGrid), "DeregisterInCell", new[] { typeof(Thing), typeof(IntVec3) }) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches() { return new MethodBase[] {
            AccessTools.Method(typeof(Thing), "Equals", new[] { typeof(Thing) }),
            AccessTools.Method(typeof(Def), "Equals", new[] { typeof(Def) }),
            AccessTools.Method(typeof(List<Thing>), "Contains", new[] { typeof(Thing) }),
            AccessTools.Method(typeof(List<Thing>), "Remove", new[] { typeof(Thing) }),
            AccessTools.Method(typeof(List<Thing>), "IndexOf", new[] { typeof(Thing) }),
            AccessTools.Method(typeof(List<Thing>), "RemoveAt", new[] { typeof(int) }),
            AccessTools.Method(EqualityComparer<Thing>.Default.GetType(), "Equals", new[] { typeof(Thing), typeof(Thing) }) }; }
        
        // 纯继承子类（零覆写）引用必不等但 Token/Module/MethodHandle 全同（实验确认）——引用比较对所有继承情形全量误报。
        // Token+Module 判同保留真防护域：类型级替换（Ref.Emit/动态方法）Module 必异仍被抓住；Harmony 方法体级 patch 不改接口映射。
        private static bool IsOriginalEqualsImpl(MethodInfo got, MethodInfo expected)
        { return got.MetadataToken == expected.MetadataToken && got.Module == expected.Module; }

        public static string Validate()
        {
            
            // 原 Validate 只核 IEquatable<Thing> 接口映射，从不解析 DeregisterInCell 与 List<Thing>.Contains，
            // 目标漂移丢失时仍可返回 null 静默空转。以下任一缺失/签名不符即返回 BLOCK 字符串停用本模块。
            MethodBase targetMethod = AccessTools.Method(typeof(ThingGrid), "DeregisterInCell", new[] { typeof(Thing), typeof(IntVec3) });
            if (targetMethod == null) return "BLOCK: ThingGrid::DeregisterInCell(Thing,IntVec3) 未解析";
            if (targetMethod.IsStatic) return "BLOCK: ThingGrid::DeregisterInCell 非实例方法，与宿主签名不符";
            ParameterInfo[] targetParams = targetMethod.GetParameters();
            if (targetParams.Length != 2 || targetParams[0].ParameterType != typeof(Thing) || targetParams[1].ParameterType != typeof(IntVec3))
                return "BLOCK: ThingGrid::DeregisterInCell 签名漂移";
            if (AccessTools.Method(typeof(List<Thing>), "Contains", new[] { typeof(Thing) }) == null)
                return "BLOCK: List<Thing>::Contains(Thing) 未解析";
            if (AccessTools.Method(typeof(M01), nameof(ContainsOrRemove)) == null)
                return "BLOCK: M01.ContainsOrRemove 未解析";
            // ── 2026-10-20 装载期健壮性修复 ──
            // 原写法：对**每一个**已加载程序集调 assembly.GetTypes()，**不捕获** ReflectionTypeLoadException。
            // ⇒ 域里只要有一个「部分可加载」的程序集（实测：Waylith 拉起的 Waylith.AssetBake /
            //   AssetsTools.NET / Brutal.* 等缺依赖），整个 Validate() 就抛
            //   ⇒ 模块在装载期被判 THROW，而不是被正常判定。
            // 修法：
            //   ① **逐程序集** try/catch：抛 ReflectionTypeLoadException 时改取 ex.Types
            //      （里面是**能载动的那部分**类型，载不动的位置是 null）继续核；
            //      载不动的类型拿不到 ⇒ 不可能是被比较接口污染的嫌疑类型，跳过即可。
            //   ② 其它异常（该程序集整体不可用）⇒ 整个程序集跳过，不影响其余程序集的核对。
            //   ⇒ 语义不变（仍扫全部已加载程序集里**能拿到**的类型），但不再被单个坏程序集拖垮。
            //   注：类型级判据（是否实现 IEquatable<Thing>）本身也加了 try/catch 兜底。
            MethodInfo expected;
            try { expected = typeof(Thing).GetInterfaceMap(typeof(IEquatable<Thing>)).TargetMethods[0]; }
            catch (Exception e) { return "取 IEquatable<Thing> 映射失败：" + e.GetType().Name; }
            int scanned = 0, skipped = 0;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex)
                {
                    // 部分可加载：**只取能载动的那部分**继续核，载不动的类型无法是 Verse.Thing 的子类。
                    skipped++;
                    types = ex.Types ?? new Type[0];
                }
                catch (Exception) { skipped++; continue; }
                foreach (var type in types)
                {
                    if (type == null) continue;
                    scanned++;
                    if (type.ContainsGenericParameters) continue;
                    if (!typeof(Thing).IsAssignableFrom(type)) continue;
                    MethodInfo got;
                    try { got = type.GetInterfaceMap(typeof(IEquatable<Thing>)).TargetMethods[0]; }
                    catch (Exception) { continue; }      // 该类型没有实现 IEquatable<Thing> ⇒ 不是嫌疑
                    if (!IsOriginalEqualsImpl(got, expected))
                        return "比较接口非原实现：" + type.FullName + " / " + assembly.GetName().Name;
                }
            }
            LastScannedTypes = scanned;
            LastSkippedAssemblies = skipped;
            return null;
        }
        /// <summary>上次 Validate 实际扫过的类型数（诊断用；装载期自检读数）。</summary>
        public static int LastScannedTypes;
        /// <summary>上次 Validate 因「部分可加载」被跳过的程序集数（诊断用）。</summary>
        public static int LastSkippedAssemblies;
        public static string Report()
        {
            return "M01 网格单扫注销｜上次Validate扫描类型=" + LastScannedTypes + "｜跳过程序集=" + LastSkippedAssemblies + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 0;
        public static bool ContainsOrRemove(List<Thing> list, Thing value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot); return list.Contains(value); }
            list.Remove(value);
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception ex)
            {
                Gate.Block(State, "M01 transpiler snapshot failed: " + ex.GetType().Name);
                return instructions;
            }
            try
            {
                var old = AccessTools.Method(typeof(List<Thing>), "Contains", new[] { typeof(Thing) });
                if (old == null) { Gate.Block(State, "M01: List<Thing>::Contains(Thing) 未解析"); return IL.Copy(instructions); }
                var matches = snapshot.Where(c => IL.Calls(c, old)).ToArray();
                if (IL.One(State, matches.Length))
                {
                    var replacement = AccessTools.Method(typeof(M01), nameof(ContainsOrRemove));
                    if (replacement == null) { Gate.Block(State, "M01.ContainsOrRemove 未解析"); return IL.Copy(instructions); }
                    IL.Redirect(matches[0], replacement);
                }
                return snapshot;
            }
            catch (Exception ex)
            {
                Gate.Block(State, "M01 transpiler failed: " + ex.GetType().Name);
                return IL.Copy(instructions);
            }
        }
    }
}
