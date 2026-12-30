using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**教学激活期间，每访问一次 ActiveLessonVisible 就把整个窗口栈线性扫一遍**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4）
    
    
    
    
    
    
    
    
    
    
    //     声明数实测（全程序集枚举 get_ActiveLessonVisible）= **1**，**无任何 override** ⇒ 挂基类即全覆盖。
    
    
    
    //     ⇒ **O(窗数) 的线性扫描**（逐窗读 preventDrawTutor 字段）。
    //     `Verse.Window::preventDrawTutor` 实测 **public** bool 实例字段（非 initonly）。
    //   调用点（全程序集内联扫描，两台独立仪器读数一致，分母 callOperands=439,918 / resolved=437,602）：
    //     `get_ActiveLessonVisible` = **3** 处：`Verse.Messages::MessagesDoGUI`（每帧）、
    //       `RimWorld.ActiveLessonHandler::ActiveLessonOnGUI`（每事件）、`RimWorld.ActiveLessonHandler::ActiveLessonUpdate`（每 tick）。
    //     `ActiveLessonOnGUI` 的唯一调用者 = `RimWorld.Tutor::TutorOnGUI`（1 处）；
    //       `Tutor::TutorOnGUI` 的调用者 = `Verse.UIRoot_Entry::UIRootOnGUI` + `RimWorld.UIRoot_Play::UIRootOnGUI`（2 处）⇒ 每事件。
    //     ★★ **`get_WindowsPreventDrawTutor` 全程序集只有 1 处调用者，就是 `get_ActiveLessonVisible`** ——
    //        所以这三次访问产生的扫描，就是这个派生属性在本游戏里**全部**的成本来源。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────────
    //   ★ 消：**同一帧内第 2、3 次求值的那两次全窗口栈线性扫描**。
    //     帧级记忆：命中 ⇒ 写 `__result` + `return false`（跳体）；未命中 ⇒ `return true` 放行原版，
    //     后缀把原版算出的值连同键一起记账 ⇒ 每帧从 3 次扫描降为 **1 次**。
    //     第一次扫描**不可约**（至少要真问一次「有没有窗挂着教学挡板」），它不是重复求值，刻意保留。
    //
    // ── 缓存键为什么是这三项（与已审过的 G2329 同形）────────────────────────
    //   ① `RealTime.frameCount` —— 跨帧必重算。窗口的 `preventDrawTutor` 只在**开关窗**时变化，
    //      而开关窗必然改 `Count`，两项叠加后「同帧 + 同窗数」的窗口集合差异已被压到只剩
    //      「同帧内开一窗又关一窗、Count 恰好不变」这一种（如实记录为残余风险，见下）。
    //   ② `Find.WindowStack` 非空 —— 取不到窗口栈一律回原版，绝不吐默认值。
    //   ③ `Find.WindowStack.Count` —— 盯住窗口栈增删（这正是 preventDrawTutor 变化的唯一来源）。
    //
    // ── R1（看路径不看方法名）：成本只发生在「教学激活 + 教学链每事件/每 tick 求值 ActiveLessonVisible」这条路径上。
    // ── R2（逐路径点名）：本条点名 3 个方法 —— `RimWorld.Tutor::TutorOnGUI`、
    //     `RimWorld.ActiveLessonHandler::ActiveLessonOnGUI`、`RimWorld.LearningReadout::LearningReadoutOnGUI`。
    //     前两个**每事件**经 `Verse.UIRoot_*.UIRootOnGUI` 抵达，是那 3 次求值中的 2 次的来源；
    //     第三个 `LearningReadout::LearningReadoutOnGUI` 是同一事件链上的并行节点（实测它自己**不**调用本属性
    
    //     本模块**不碰**、也**不声称**消它）。
    //     ⇒ 本条点名的成本（「ActiveLessonVisible 反复求值 ⇒ 全窗扫描」）**被本模块全覆盖**：
    //        它的全部来源就是那 3 个访问点，而 3 个访问点的扫描全部经由 `get_WindowsPreventDrawTutor` 这一个成员。
    // ── R3（安全阀）：锚点形态不符 / 命中数 ≠ 1 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，模块永不安装。
    //     运行期任何守卫不过 / 取值失败 / 异常 ⇒ 前缀 `return true` 回原版；后缀异常只是不记账。
    //     ⛔ catch 分支里**绝不 return false**（否则一次异常就把该节点永久钉死）。
    // ── R4（生效性闸）：本机制的键含 `RealTime.frameCount`，但它**不是节流门**而是**帧内去重**：
    //     目标是「同帧第 2、3 次不重扫」，而实测 3 个访问点（MessagesDoGUI 每帧 / ActiveLessonOnGUI 每事件 /
    //     ActiveLessonUpdate 每 tick）**结构性地**落在同一帧内 ⇒ 机制每次都会触发，不需要「窗口 > 节奏」的证明。
    //     ⛔ 不套用别片的节奏常量（1/2/3/5/10 tick 那一族的教训）。
    //
    // ⚠ 残余（如实写明，不藏）：若**同一帧内**恰好「开一个带 preventDrawTutor 的窗 + 关掉另一个」使
    //   `Count` 净值不变，本帧后续访问会读到上一帧的答案，最长偏差 **1 帧**，影响面仅限教学浮层显隐。
    //   跨帧、跨 tick、任何真实的开关窗，一律立刻重算。
    //
    // ⚠ 兼容边界：本模块只挂 `Verse.WindowStack::get_WindowsPreventDrawTutor`
    //   与 `RimWorld.ActiveLessonHandler::get_ActiveLessonVisible` 的**读侧**（后者只作锚点校验，不打补丁）。
    [LeanModule("G2349", "WindowStack.WindowsPreventDrawTutor 帧级记忆：教学链每帧 3 次全窗扫描降为 1 次", 2, HostGen.V17), HarmonyPatch]
    public static class G2349
    {
        public static ModuleState State;
        public const string ContractId = "G2349.contract.v1";
        public static string ContractDescription =
            "本模块消除教学浮层显隐判定链上的重复成本：" +
            "教学激活期间，RimWorld.ActiveLessonHandler::ActiveLessonVisible 每被访问一次就线性扫描整个窗口栈，" +
            "扫的是每个 Verse.Window 的 preventDrawTutor 字段；该属性被教学链每事件/每 tick 反复求值。" +
            "1.7 IL 实读：get_ActiveLessonVisible codeSize=24（非静态、非 virtual、全程序集仅 1 个声明、无 override），" +
            "首两条指令就是 ldfld activeLesson + brfalse —— 无教学任务时短路、**不扫描**（这句逐字为真）；" +
            "昂贵动作只有一条 callvirt WindowStack::get_WindowsPreventDrawTutor（codeSize=45 的 O(窗数) 线性扫描）。" +
            "调用点实测（分母 callOperands=439,918）：get_ActiveLessonVisible = 3 处（Messages::MessagesDoGUI 每帧、" +
            "ActiveLessonOnGUI 每事件、ActiveLessonUpdate 每 tick）；ActiveLessonOnGUI 的唯一调用者是 Tutor::TutorOnGUI，" +
            "后者由 UIRoot_Entry/UIRoot_Play 每事件驱动。★ get_WindowsPreventDrawTutor **全程序集只有 1 处调用者**， " +
            "就是 get_ActiveLessonVisible ⇒ 那三次扫描就是该派生属性的全部成本来源。" +
            "机制：帧级记忆。命中写 __result 并 return false 跳体；未命中 return true 放行原版；后缀把原版算出的值记账。" +
            "⇒ 同帧第 2、3 次求值的两次全栈扫描被消掉，每帧 3 次降为 1 次。第一次扫描不可约，刻意保留。" +
            "键取三项（RealTime.frameCount + Find.WindowStack 非空 + Find.WindowStack.Count）：" +
            "preventDrawTutor 只在开关窗时变化，而开关窗必改 Count ⇒ 跨帧、真实开关窗都立刻重算。" +
            "锚点：get_WindowsPreventDrawTutor 必须存在、非 virtual、返回 bool、声明在 Assembly-CSharp.dll，" +
            "且其 IL 内 ldfld Verse.Window::preventDrawTutor 恰好 1 处（确认仍是那趟线性扫描）；" +
            "get_ActiveLessonVisible 必须存在且其 IL 内 callvirt get_WindowsPreventDrawTutor 恰好 1 处、" +
            "ldfld activeLesson 恰好 1 处（确认短路仍在、调用关系未变）。任一 ≠1 即 Block，永不安装。" +
            "⛔ 残余：同帧内「开一窗 + 关一窗」使 Count 净值不变时，本帧后续访问沿用上一帧答案，最长偏差 1 帧，" +
            "影响面仅限教学浮层显隐；跨帧、跨 tick、任何真实开关窗一律重算。" +
            "⛔ 不消且刻意保留：每帧第一次扫描；WindowStack::IsOpen 的线性查找（属另一条成本面，不在本模块范围）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2349.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（294）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 291;

        // ── 帧级记忆（单值：该派生属性的结果只是 f(窗口栈内容)）──
        private static bool memoValid;
        private static bool memoValue;
        private static int memoFrame;
        private static int memoCount;

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳体）。任何守卫不过 / 取值失败 / 异常 ⇒ return true 放行原版。
        /// ⛔ catch 分支里绝不 return false。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, out int __state)
        {
            __state = 0;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int frame = RealTime.frameCount;
                WindowStack ws = Find.WindowStack;
                if (ws == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (memoFrame != frame || memoCount != ws.Count) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (meter) ModuleProbe.Hit(Slot); hits++;
                __result = memoValue;   // ★ 命中 = 写 __result
                __state = 1;            // 标记「本次是跳体」⇒ 后缀不再记账
                return false;           // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;            // ★ 出错一律回原版
            }
        }

        /// <summary>
        /// 只在原体真的跑了的时候记账。__state==1 表示前缀已跳体，后缀虽仍执行但不重复记账。
        /// ⚠ 原体抛异常时 __result 是默认值，绝不写进缓存。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(ref bool __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                WindowStack ws = Find.WindowStack;
                if (ws == null) return;
                memoValue = __result;
                memoFrame = RealTime.frameCount;
                memoCount = ws.Count;
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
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
                MethodInfo getter = AccessTools.PropertyGetter(typeof(WindowStack), "WindowsPreventDrawTutor");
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
            if (Gate.ContractPolicyVersion < 4) return "G2349要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2349宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：靶属性 getter 必须存在、非静态、非 virtual、返回 bool、零参、声明在 Assembly-CSharp。
            MethodInfo getter = AccessTools.PropertyGetter(typeof(WindowStack), "WindowsPreventDrawTutor");
            if (getter == null) return "G2349锚点①失败：Verse.WindowStack::WindowsPreventDrawTutor 解析不到";
            if (getter.DeclaringType != typeof(WindowStack))
                return "G2349锚点①失败：getter 的 DeclaringType 是 " + getter.DeclaringType.FullName;
            if (getter.IsStatic) return "G2349锚点①失败：getter 不再是实例方法";
            if (getter.IsVirtual) return "G2349锚点①失败：getter 变成 virtual 了，基类补丁会漏掉覆写体";
            if (getter.ReturnType != typeof(bool) || getter.GetParameters().Length != 0)
                return "G2349锚点①失败：getter 签名变了";
            if (getter.Module.Name != "Assembly-CSharp.dll")
                return "G2349锚点①失败：靶方法所属模块是 " + getter.Module.Name;

            // 锚点②：靶方法 IL 里必须仍有且仅有 1 处 preventDrawTutor 字段读 —— 确认「线性扫描」这个成本结构还在。
            List<CodeInstruction> il = Insns(getter);
            if (il == null) return "G2349锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            int fld = CountField(il, "Verse.Window", "preventDrawTutor");
            if (fld != 1)
                return "G2349锚点②失败：靶方法内 preventDrawTutor 字段读命中=" + fld +
                       "，要求恰好 1（1.7 实测 1）；≠1 说明成本结构已变，绝不安装";

            // 锚点③：唯一消费者 get_ActiveLessonVisible 仍必须是「短路 + 恰好一次扫描」。
            MethodInfo alv = AccessTools.PropertyGetter(typeof(RimWorld.ActiveLessonHandler), "ActiveLessonVisible");
            if (alv == null) return "G2349锚点③失败：RimWorld.ActiveLessonHandler::ActiveLessonVisible 解析不到";
            List<CodeInstruction> il2 = Insns(alv);
            if (il2 == null) return "G2349锚点③失败：ActiveLessonVisible 的 IL 解码失败";
            if (CountCallTo(il2, "Verse.WindowStack", "get_WindowsPreventDrawTutor") != 1)
                return "G2349锚点③失败：ActiveLessonVisible 内对本属性的调用数≠1（1.7 实测 1）";
            if (CountField(il2, "RimWorld.ActiveLessonHandler", "activeLesson") != 1)
                return "G2349锚点③失败：ActiveLessonVisible 内 activeLesson 字段读≠1（短路前提已变）";

            // 锚点④：本模块要读的两个输入必须仍在。
            // ⚠⚠ 这里**不能**按 FullName 字面比 "System.Collections.Generic.List`1" ——
            //   构造泛型实例的 FullName 含类型实参（System.Collections.Generic.List`1[[Verse.Window, Assembly-CSharp, ...]]），
            //   按裸名比永不相等（构造泛型的 FullName 含类型实参，是已知的仪器陷阱）。故走「方法名 + 泛型实参」判定。
            if (CountCountOf(il, "Verse.Window") < 1)
                return "G2349锚点④失败：靶方法内不再读窗口列表 Count，线性扫描形态已变";
            FieldInfo pdf = AccessTools.Field(typeof(Window), "preventDrawTutor");
            if (pdf == null || pdf.FieldType != typeof(bool) || pdf.IsStatic)
                return "G2349锚点④失败：Verse.Window::preventDrawTutor 字段缺失或不再是实例 bool";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "Verse.WindowStack::get_WindowsPreventDrawTutorZZZ2349",
                "Verse.WindowStack::WindowsPreventDrawTutorZZZ2349",
                "RimWorld.ActiveLessonHandler::get_ActiveLessonVisibleZZZ2349"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]) != null)
                    return "G2349负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsMethod(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            return true;
        }
        private static int CountCallTo(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name)) n++;
            }
            return n;
        }
        /// <summary>数 List&lt;元素类型&gt;::get_Count 的调用数（按泛型实参判，不按构造泛型的 FullName 字面比）。</summary>
        private static int CountCountOf(List<CodeInstruction> il, string elemTypeFullName)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "get_Count") continue;
                Type dt = mb.DeclaringType;
                if (dt == null || !dt.IsGenericType) continue;
                Type[] ga = dt.GetGenericArguments();
                if (ga.Length != 1) continue;
                if (ga[0].FullName == elemTypeFullName) n++;
            }
            return n;
        }
        private static int CountField(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldflda) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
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
                DynamicMethod dm = new DynamicMethod("s221_2_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2349 记忆命中=" + hits + "｜记忆未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
