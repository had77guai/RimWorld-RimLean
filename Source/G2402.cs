// G2402 · Verse.WindowStack::get_Windows 每次访问都 new 一个 ReadOnlyCollection 包装
//        ⇒ 改为「按底层 List 实例缓存的单个活包装」。
//

//   「属性本身每次访问分配」这一段；同条点名的 LudeonTK.EditWindow::PostOpen 的
//   Where+Cast LINQ 枚举器分配**不在**本模块覆盖内（见下方说明），
//   故该条目按部分覆盖规则记为尚未完全覆盖，本模块照常登记。
//
// ── 1.7 IL 实读（工具：自建 PEReader 指令走步器；
//     独立交叉：限定名调用普查）────────────────────────────────────





//   属性声明类型 = System.Collections.Generic.IList<Verse.Window>（元数据实读，
//   ⛔ 不是 ReadOnlyCollection<Window> ⇒ 后缀 __result 必须按 IList<Window> 收）。
//

//     STORE Verse.WindowStack::windows [F]  sites=**1**  <- Verse.WindowStack::.ctor
//   ⇒ `windows` 这个 List 实例**只在构造器里赋值一次，运行期从不重绑**。
//   ⇒ 「按该 List 实例缓存一个 ReadOnlyCollection 包装」在语义上与每次 AsReadOnly()
//      **完全等价**：ReadOnlyCollection 是对 IList 的**引用包装**，不是快照，
//      Add/TryRemove/InsertAtCorrectPositionInList 对底层 List 的改动照样透过包装可见。
//
// ⚠ 本模块不依赖「windows 永不重绑」这条经验结论来保证正确性：
//   运行期守卫按 **ReferenceEquals(缓存源, 当前 windows)** 比对，一旦该字段被重绑
//   （将来某个 mod 或游戏更新改了这一点），引用一变即缓存未命中 ⇒ 重新 new 包装并重建缓存。
//   ⇒ 失配是 fail-safe 的（退回原版分配），不是 fail-open 的。
//
// ── 路径判定（看路径不看方法名）：成本只发生在「读 WindowStack.Windows」这条路径上。
//     本模块挂在**求值本体**（属性 getter）上，一处盖住全部消费点，
//     含点名的 Verse.Window::InnerWindowOnGUI 灰罩路径（每 OnGUI 事件一次分配）。
//

//     ① Verse.Window::InnerWindowOnGUI  —— 消费点，成本来自属性本身 ⇒ **已消除**
//     ② Verse.Widgets::DrawRectFast    —— 只负责画灰罩矩形，本身不分配 ⇒ 无独立目标成本
//     ③ LudeonTK.EditWindow::PostOpen   —— 其 Where+Cast LINQ 链每次分配枚举器
//        （独立成本结构，位于该方法体内，与属性 getter 无关）⇒ **未覆盖**
//     ⇒ 部分覆盖 ⇒ 条目记为尚未完全覆盖，本模块照常登记。**不记「已修复」。**
//
// ── 安全阀：Validate() 任一锚点不过 ⇒ 返回非 null ⇒ Gate Block ⇒ 永不安装。
//     运行期：Prefix 命中（引用比对相等）⇒ 写缓存包装并 return false 跳过原体；
//     冷路径 / 守卫不过 / 取字段失败 / 抛异常 ⇒ Prefix return true 放行原体，
//     其中冷路径由 Postfix 建缓存接管，其余路径 Postfix 直接返回、原版刚 new 的
//     包装即最终结果 ⇒ 与未装本模块逐位一致（fail-safe）。
//
// ── 生效性：本机制**不含**任何时间窗口 / 节奏门 / 计数门 ——
//     它是「同一 List 实例上复用同一个包装对象」，与 tick 节奏完全解耦，
//     故不套用其他分片的节奏常量，也不需要「窗口 > 节奏」的证明。
//
// ⚠ 行为差异面（如实写明，不藏）：
//   ① **对象同一性变了**：原版每次访问得到一个**互不相同**的包装对象；本模块让多次访问
//      得到**同一个**包装对象。可观察差异只可能来自「按包装对象引用做身份比较或写入」的代码：
//      在 1.7 本体上，全程序集 get_Windows 调用点共 **4** 处（限定名普查实测），
//      本模块不引入新的调用面；本体消费点全部是「读/遍历」。
//   ② **缓存驻留**：每个 WindowStack 实例恰好保留 1 个包装对象（≈24 B）直到该实例被回收。
//   ③ 若将来某个 mod 在**同一个包装对象**上做强转（(ReadOnlyCollection<Window>)x）并试图写入，
//      会看到原版那样立刻抛 NotSupportedException（包装本身仍是只读的）——**行为不变**。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2402", "WindowStack.Windows 只读包装按底层 List 复用（消掉每次访问的 ReadOnlyCollection 分配）", 2, HostGen.V17), HarmonyPatch]
    public static class G2402
    {
        public static ModuleState State;

        public const string ContractId = "G2402.D9.2.windowstack-windows-readonly-wrapper-memo.v1";

        public const string ContractDescription =
            "本模块消除一个性能条目点名的成本中的「属性每次访问分配」一段\n" +
            "Verse.WindowStack::Windows 实现为 windows.AsReadOnly，1.7 IL 实读 codeSize=12 / 4 条指令\n" +
            "（IL ldarg.0 / IL ldfld windows / IL callvirt AsReadOnly / IL ret），\n" +
            "每次访问都 new 一个 ReadOnlyCollection<Window> 包装对象；属性声明类型是 IList<Window>。\n" +
            "机制 = 按底层 List 实例缓存单个活包装（Prefix 命中跳体 / Postfix 冷路径建缓存）\n" +
            "  命中（ReferenceEquals(缓存源, 当前 windows)）⇒ Prefix 写 __result = 缓存包装并 return false 跳过原体 ⇒ 本次访问真 0 分配；\n" +
            "  冷路径 ⇒ Prefix return true 放行原体，Postfix 建缓存并接管 __result；守卫不过 / 取字段失败 / 抛异常 ⇒ 放行原体且不接管（逐位同未装）。\n" +
            "等价性依据：ReadOnlyCollection 是对 IList 的引用包装不是快照 ⇒ Add/TryRemove 等改动照样可见；\n" +
            "且全程序集 stfld/stsfld 普查显示 windows 字段只在 Verse.WindowStack::.ctor 里赋值 1 次。\n" +
            "⛔ 正确性不依赖那条普查结论：运行期按引用比对缓存源，重绑即未命中 ⇒ 重新建包装（fail-safe）。\n" +
            "消费面（限定名普查实测）：get_Windows 全程序集调用点 = 4；本体消费点全是读/遍历，\n" +
            "含点名的 Verse.Window::InnerWindowOnGUI 灰罩路径（每 OnGUI 事件一次分配 + 一次 O(w) 遍历）。\n" +
            "生效性：本机制不含时间窗口/节奏门/计数门，与 tick 节奏解耦，不套用其他分片节奏常量。\n" +
            "锚点：getter 必须存在、声明在 Verse.WindowStack、非静态、非 virtual、返回 IList<Window>、\n" +
            "零参、声明在 Assembly-CSharp.dll，Targets 恰好 1 靶；其 IL 指令条数必须 = 4，\n" +
            "内含恰 1 处 ldfld Verse.WindowStack::windows 与恰 1 处 AsReadOnly 调用（成本结构还在）；\n" +
            "Verse.WindowStack::windows 字段必须存在且为实例字段；另含 3 条编造成员名的负对照。\n" +
            "任一不过即 Block，永不安装。\n" +
            "行为差异面：① 多次访问得到同一个包装对象（本体 4 个调用点全为读/遍历，无身份比较面）；\n" +
            "② 每个 WindowStack 实例常驻 1 个 ≈24 B 包装对象；③ 包装本身仍是只读，强转写入照样抛。\n" +
            "\n" +
            "   LudeonTK.EditWindow::PostOpen 的 Where+Cast LINQ 枚举器分配**未覆盖**（独立成本结构）；\n" +
            "   另提的 Verse.PlayDataLoader 闭包内 Windows.ToList 亦**未覆盖**（不在点名方法列表内）。\n" +
            "   ⇒ 按部分覆盖规则，该条目记为尚未完全覆盖，本模块照常登记。\n" +
            "⛔ 只挂 get_Windows 一个求值本体，不订阅事件、不改 IL。";

        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（305）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 302;

        // ── 缓存：按底层 List 实例失效 ──
        // 线程安全现状（如实登记，本次不扩改）：三字段与 hits/misses/faults 均为无锁静态状态，
        // 与改造前一致；并发下至多多建一次包装并以最后写入者为准，不引入锁等待。
        private static ReadOnlyCollection<Window> cachedWrapper;
        private static List<Window> cachedSource;
        private static FieldInfo windowsField;
        // Prefix 已处理标记（命中跳体或守卫回退）：用预分配静态引用承载 __state，避免逐次装箱。
        private static readonly object PrefixHandled = new object();

        /// <summary>
        /// 前缀命中直返：读 windows 字段与缓存源引用比对，命中即写 __result 并 return false
        /// 跳过原体（原版 AsReadOnly 不再执行 ⇒ 本次访问真 0 分配）。
        /// 冷路径 return true 放行原体，由 Postfix 建缓存；守卫不过 / 取字段失败 / 抛异常
        /// 同样 return true 并标记 PrefixHandled，Postfix 直接返回、原版包装逐位保留。
        /// 计量口径：Entered 只在 Prefix 计一次，与改造前每访问一次一致。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(WindowStack __instance, ref IList<Window> __result, out object __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); __state = PrefixHandled; return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); __state = PrefixHandled; return true; }

                FieldInfo fw = windowsField;
                if (fw == null) { fw = AccessTools.Field(typeof(WindowStack), "windows"); windowsField = fw; }
                if (fw == null) { faults++; if (meter) ModuleProbe.Miss(Slot); __state = PrefixHandled; return true; }

                List<Window> live = fw.GetValue(__instance) as List<Window>;
                if (live == null) { misses++; if (meter) ModuleProbe.Miss(Slot); __state = PrefixHandled; return true; }

                if (cachedWrapper != null && ReferenceEquals(cachedSource, live))
                {
                    __result = cachedWrapper;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __state = PrefixHandled;
                    return false;
                }

                // 冷路径：放行原体，Postfix 负责建缓存并接管 __result（__state 保持 null）。
                return true;
            }
            catch (Exception)
            {
                // ⛔ 不写 __result、不建缓存：放行原体，其刚分配的包装即最终结果（与未装逐位一致）。
                faults++;
                __state = PrefixHandled;
                return true;
            }
        }

        /// <summary>
        /// 后缀只处理冷路径：Prefix 命中跳体或守卫回退时直接返回；
        /// 否则原体已跑完，在此按当前 windows 建缓存活包装并接管 __result。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(ref IList<Window> __result, WindowStack __instance, object __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (ReferenceEquals(__state, PrefixHandled)) return;
            bool meter = Probe.S2SlotsReady;
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                if (__result == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return; }

                FieldInfo fw = windowsField;
                if (fw == null) { fw = AccessTools.Field(typeof(WindowStack), "windows"); windowsField = fw; }
                if (fw == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return; }

                List<Window> live = fw.GetValue(__instance) as List<Window>;
                if (live == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return; }

                // 缓存冷（或底层 List 被重绑）⇒ 建一个新的活包装并接管。
                cachedWrapper = new ReadOnlyCollection<Window>(live);
                cachedSource = live;
                __result = cachedWrapper;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception)
            {
                // ⛔ 绝不改写 __result，保留原版返回值。
                faults++;
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                // ⚠ 该属性在 1.7 上是 public 实例属性，非 virtual ⇒ 直接 PropertyGetter 取。
                MethodInfo getter = AccessTools.PropertyGetter(typeof(WindowStack), "Windows");
                if (getter == null) return new MethodBase[0];
                return new MethodBase[] { getter };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2402要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2402宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：get_Windows 必须存在、声明在 Verse.WindowStack、非静态、非 virtual、
            //         返回 IList<Window>、零参、声明在 Assembly-CSharp.dll，且 Targets() 恰好 1 靶。
            MethodInfo getter = AccessTools.PropertyGetter(typeof(WindowStack), "Windows");
            if (getter == null) return "G2402锚点①失败：Verse.WindowStack::Windows 解析不到";
            if (getter.Name != "get_Windows")
                return "G2402锚点①失败：PropertyGetter 取到的是 " + getter.Name;
            if (getter.DeclaringType != typeof(WindowStack))
                return "G2402锚点①失败：getter 的 DeclaringType 是 " + getter.DeclaringType.FullName;
            if (getter.IsStatic) return "G2402锚点①失败：getter 不再是实例方法";
            if (getter.IsVirtual) return "G2402锚点①失败：getter 变成 virtual 了，基类补丁会漏掉覆写体";
            if (getter.ReturnType != typeof(IList<Window>))
                return "G2402锚点①失败：getter 返回类型变成 " + getter.ReturnType.FullName + "（要求 IList<Verse.Window>）";
            if (getter.GetParameters().Length != 0)
                return "G2402锚点①失败：getter 参数数变成 " + getter.GetParameters().Length;
            if (getter.Module.Name != "Assembly-CSharp.dll")
                return "G2402锚点①失败：靶方法所属模块是 " + getter.Module.Name;
            if (Targets().Length != 1) return "G2402锚点①失败：Targets() 必须恰好 1 个靶";

            
            //         指令条数与两处关键操作数任一不符 ⇒ 成本结构已变 ⇒ 绝不安装。
            List<CodeInstruction> il = Insns(getter);
            if (il == null) return "G2402锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            if (il.Count != 4)
                return "G2402锚点②失败：靶方法指令条数=" + il.Count + "，要求4（1.7 实测 4 条 / codeSize 12）；不符说明方法体已变";
            if (il[il.Count - 1].opcode != OpCodes.Ret)
                return "G2402锚点②失败：靶方法最后一条不是 ret";
            int fld = CountLdfld(il, "Verse.WindowStack", "windows");
            if (fld != 1)
                return "G2402锚点②失败：靶方法内 ldfld Verse.WindowStack::windows 命中=" + fld + "，要求恰好 1";
            int asr = CountAsReadOnly(il);
            if (asr != 1)
                return "G2402锚点②失败：靶方法内 AsReadOnly 调用命中=" + asr + "，要求恰好 1；≠1 说明成本结构已变";

            // 锚点③：解码器自证 —— 这两个操作数解析器必须本身是活的。
            //         （=0 会被读成「成本不存在」，而真相可能是解码器解析不出来。）
            if (fld == 0 && asr == 0)
                return "G2402锚点③失败：解码器一个关键操作数都没解析出来 ⇒ 判为解码器缺陷，不作 IL 判负，返 Block";

            // 锚点④：缓存所依附的字段必须真的存在且是实例字段。
            FieldInfo fw = AccessTools.Field(typeof(WindowStack), "windows");
            if (fw == null) return "G2402锚点④失败：Verse.WindowStack::windows 字段缺失";
            if (fw.IsStatic) return "G2402锚点④失败：Verse.WindowStack::windows 是静态字段（缓存前提不成立）";
            if (!typeof(IList<Window>).IsAssignableFrom(fw.FieldType))
                return "G2402锚点④失败：windows 字段类型=" + fw.FieldType.FullName + "，不是 IList<Verse.Window>";

            // 负对照：真正编造的成员名必须解析为 0，否则判据空转。
            string[] fakes = new string[] {
                "Verse.WindowStack::get_WindowsZZZ2402",
                "Verse.WindowStack::WindowsZZZ2402",
                "Verse.WindowStack::windowsZZZ2402"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]) != null)
                    return "G2402负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
                FieldInfo ff = AccessTools.Field(ft, fakes[i].Substring(sep + 2));
                if (ff != null)
                    return "G2402负对照失败：编造字段 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static int CountLdfld(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }

        /// <summary>
        /// 数 AsReadOnly 调用数。⚠ 调用点是泛型实例 List&lt;Window&gt;::AsReadOnly，
        /// 其 DeclaringType.FullName 含类型实参，**不能**按裸名比
        /// （已知的解码陷阱：泛型构造实例 FullName 含类型实参，按裸名比永不相等）。
        /// 故按「方法名 + 泛型实参」判定。
        /// </summary>
        private static int CountAsReadOnly(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "AsReadOnly") continue;
                Type dt = mb.DeclaringType;
                if (dt == null || !dt.IsGenericType) continue;
                Type[] ga = dt.GetGenericArguments();
                if (ga.Length != 1) continue;
                if (ga[0].FullName == "Verse.Window") n++;
            }
            return n;
        }

        // ── IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）──
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2402_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static void Clear()
        {
            hits = misses = faults = 0;
            cachedWrapper = null;
            cachedSource = null;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " cachedSource=" + (cachedSource == null ? "null" : cachedSource.GetHashCode().ToString())
                 + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2402 复用命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜缓存源已绑=" + (cachedSource != null) + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
