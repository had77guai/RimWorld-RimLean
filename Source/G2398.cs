using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**每读一次 Verse.WindowStack::WindowsPreventCameraMotion 就把整个窗口栈
    // 线性扫一遍读 Verse.Window::preventCameraMotion。**
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4）
    
    
    
    
    
    //    ⛔ 仪器自证：正对照 Verse.Widgets::Label=479 / Verse.Thing::get_Position=1,713 /
    //      UnityEngine.Rect::get_width=664 全部非 0；负对照 6 条编造普查键全部精确 0。
    //    ★ 交叉核对：仪器 B 独立读出 get_WindowsForcePause = 3 调用点 / 22 条指令，
    //      与既有模块 G2381 合同里记录的 3 / 22 逐字相同 ⇒ 两台仪器互证。
    //
    
    //     全程序集**仅 1 个声明**（无覆写）/ insns=**22**
    
    
    
    
    
    
    //     ⇒ 与同族的 get_WindowsForcePause（同样 45 B / 22 条 / 同样形态）逐条同构。
    
    
    //     20 处在 `.ctor`（Verse.Window::.ctor、Verse.ImmediateWindow::.ctor、RimWorld.MainTabWindow::.ctor、
    //     Verse.FloatMenu::.ctor、LudeonTK.EditWindow::.ctor、RimWorld.Dialog_Search`1::.ctor …）
    //     ⇒ 写它必然意味着「构造一个窗」，而构造窗必然改 WindowStack.Count。
    //     ⚠⚠ **唯一的例外**：`Verse.ProfilerUI.Window_FrameProfiler::UpdateCameraBlock` —— Ludeon 自家
    //     开发期帧分析器在**运行期**翻转自己那个窗的标志。详见下方「行为差异面」，如实写明、不藏。
    
    //     `get_WindowsPreventCameraMotion` = **2** 处：`Verse.CameraDriver::get_AnythingPreventsCameraMotion`、
    //                                          `RimWorld.Planet.WorldCameraDriver::get_AnythingPreventsCameraMotion`
    //     `Verse.CameraDriver::get_AnythingPreventsCameraMotion`      = **2**：`CameraDriverOnGUI`、`Update`
    //     `RimWorld.Planet.WorldCameraDriver::get_AnythingPreventsCameraMotion` = **2**：
    //                                          `WorldCameraDriverOnGUI`、`Update`
    //   ⚠⚠ **真名核对（先查真名再落结论）**：旧记录写的 `CameraDriver.AnythingPreventsCameraMotion`
    //     与 `CameraManagerWorld` 在 1.7 上**按这些名字一个都查不到**；真名是
    //     **`Verse.CameraDriver`** 与 **`RimWorld.Planet.WorldCameraDriver`**（IL 取证记录）。
    //     成员 `AnythingPreventsCameraMotion`（bool 属性）两侧**都真实存在**，成本结构成立
    //     ⇒ ⛔ 不据此判缺陷不实。这正是「点名清单的瑕疵 ≠ 缺陷不实」的又一次实测。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────────
    //   ★ 消：**同一帧内第 2 次及以后的所有全窗扫描**（帧级记忆）。
    //     命中 ⇒ 写 `__result` + `return false`（跳体）；未命中 ⇒ `return true` 放行原版，
    //     后缀把原版算出的值连同键一起记账 ⇒ 全程序集的扫描从「每帧 N 次」降为**每帧 1 次**。
    //     每帧第一次扫描**不可约**（至少要真问一次），刻意保留。
    //
    // ── 键为什么是这三项 ────────────────────────────────────────────────
    //   ① `RealTime.frameCount` —— 跨帧必重算（帧号每渲染帧 +1；`UnityEngine.Time` 在 UnityStubs 里
    //      不存在，故用 `Verse.RealTime`）。
    //   ② `Find.WindowStack` 的**实例引用** —— 取不到窗口栈一律回原版，绝不吐默认值；
    //      窗口栈被整体换掉（新游戏/换档）时立刻失效。
    //   ③ `Find.WindowStack.Count` —— 盯住窗口栈增删。上面的 20 个 ctor 写点全部伴随「加一个窗口」，
    //      故 Count 变化即覆盖；Count 不变则窗口集合在统计上未变。
    //
    // ── 路径覆盖（看路径不看方法名）：成本只发生在「读 WindowsPreventCameraMotion」这条路径上，
    //     而它唯一的昂贵实现就是那条 O(窗数) 扫描。本模块的补丁目标就是**求值本体**，
    //     一处盖住 2 个直接调用点 + 两个相机驱动各自的 Update/OnGUI 传导读点。
    
    //     被点名的路径全部是「每次求值都调 Find.WindowStack.WindowsPreventCameraMotion」：
    //       ① `Verse.CameraDriver::get_AnythingPreventsCameraMotion`（旧记录写的 CameraDriver，真名见上）
    //       ② `RimWorld.Planet.WorldCameraDriver::get_AnythingPreventsCameraMotion`（旧记录写的 CameraManagerWorld）
    //       ③ `Verse.WindowStack::WindowsPreventCameraMotion` 本体
    //       ④ 相机每帧 Update/OnGUI 的消费点（CameraDriverUpdate / WorldCameraDriverOnGUI 更新链）
    //     ①②③④ **全部**经由同一个求值本体 `get_WindowsPreventCameraMotion`，
    //     故一处记忆即**逐条**消除，无一条遗漏 ⇒ 该条**全覆盖**。
    // ── 安全阀：锚点形态不符 / 命中数 ≠ 1 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，
    //     模块永不安装。运行期任何守卫不过 / 取值失败 / 异常 ⇒ 前缀 `return true` 回原版；
    //     后缀异常只是不记账。⛔ catch 分支里**绝不 return false**。
    // ── 生效性验证：本机制的键是 `RealTime.frameCount`，但它**不是节流门**而是**帧内去重**：
    //     目标是「同帧第 2 次起不重扫」。仪器 B 实读出的结构性证据：
    //       `Verse.CameraDriver::get_AnythingPreventsCameraMotion` 有 **2** 个调用点
    //         （`CameraDriverOnGUI` 与 `Update`）—— 二者都是**每帧**各跑一次 ⇒ 单台相机每帧**至少 2 次**读。
    //       `RimWorld.Planet.WorldCameraDriver::get_AnythingPreventsCameraMotion` 同为 **2** 个
    //         （`WorldCameraDriverOnGUI` 与 `Update`）⇒ 再加 **至少 2 次**。
    //       而这两个 getter 是该底层属性的**全部 2 个**调用点 ⇒ 两相机同时活跃时**每帧恰好 ≥4 次**
    //       同一个 O(窗数) 扫描，且答案完全相同。
    //     ⇒ 记忆把「每帧 ≥4 次」降为「每帧 1 次」，命中是**结构性必然**，不依赖存档内容。
    //     不需要「窗口 > 节奏」那套证明，也不套用其他模块的节奏常量。
    //     ⚠ 如实写明一处非命中：每帧**第一次**读记忆尚冷，仍做真扫描，这是不可约的，刻意保留。
    //
    // ⚠ 行为差异面（如实写明，不藏）：
    //   本模块只改**求值时机**，不改判据：记忆失效时一律回原版重算，命中时返回的就是同一帧内
    //   第一次扫描算出的**同一个 bool**（不是近似值、不是默认值）。
    //   跨帧、换窗口栈实例、任何开关窗（Count 变化）一律立刻重算。
    //   ⚠⚠ **唯一已知的可观测偏差**，来自那 1 个非 ctor 写点：
    //     `Verse.ProfilerUI.Window_FrameProfiler::UpdateCameraBlock` 会在**运行期**翻转某个已存在窗口的
    //     `preventCameraMotion`，而它**不改 WindowStack.Count**，故本帧内不触发失效。
    //     ⇒ 最坏情况：同一帧内先读后翻转时，本帧后续读沿用旧答案，**最长偏差 1 帧**。
    //     影响面：仅「相机是否允许平移」这一个布尔，最坏表现为该帧相机该动/该不动反了 1 帧。
    //     为何仍判可接受（如实权衡，不回避）：该类型是 Ludeon **开发期**帧分析器
    //     （`Verse.ProfilerUI.*`，普通存档不可达）；且它自己的 `.ctor` 已把该标志置位，
    //     扫描又**命中即短路**，故该窗口开着时答案本就恒为 true，翻转不改变结果；
    //     真正会翻转的组合在正常游玩中不存在。
    //     ⛔ 若要求 dev 期帧分析器路径必须逐帧精确，唯一正确做法是本模块**不装**
    //       （Gate 关掉本模块），而不是把偏差藏起来。
    //
    // ⚠ 与既有 G2381 的关系：G2381 记忆的是**同族另一个属性** `get_WindowsForcePause`（读 `forcePause` 字段），
    //   本模块记忆的是 `get_WindowsPreventCameraMotion`（读 `preventCameraMotion` 字段）。
    //   两个目标方法、两个字段、两套记忆，**Targets() 无交集**，可并存。
    // ⚠ 本模块只挂 `Verse.WindowStack::get_WindowsPreventCameraMotion`
    //   这**一个**求值本体，不订阅事件、不改写 IL、不写任何 `Verse.Window` 字段。
    [LeanModule("G2398", "WindowStack.WindowsPreventCameraMotion 帧级记忆：相机禁止移动门全窗扫描每帧只做 1 次", 2, HostGen.V17), HarmonyPatch]
    public static class G2398
    {
        public static ModuleState State;

        public const string ContractId = "G2398.D9.2.windowstack-windowspreventcameramotion-frame-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本（类型=观察）\n" +
            "Verse.WindowStack::WindowsPreventCameraMotion 每被读一次，就把整个窗口栈线性扫一遍读 Verse.Window::preventCameraMotion。\n" +
            "1.7 IL 实读：get_WindowsPreventCameraMotion codeSize=45（非静态、非 virtual、全程序集仅 1 个声明、无覆写），\n" +
            "循环体唯一昂贵动作是 ldfld Verse.Window::preventCameraMotion，末尾 List<Window>::get_Count + blt.s ⇒ O(窗数) 扫描、命中即短路。\n" +
            "全程序集 ldfld preventCameraMotion 的**读**只有这 1 处；**写**有 21 处（普查含构造函数），其中 20 处在 .ctor\n" +
            "（Verse.Window / Verse.ImmediateWindow / RimWorld.MainTabWindow / Verse.FloatMenu / LudeonTK.EditWindow / Dialog_Search`1 …）\n" +
            "⇒ 写它必然意味着构造一个窗，而构造窗必然改 WindowStack.Count。\n" +
            "⚠ 唯一例外：Verse.ProfilerUI.Window_FrameProfiler::UpdateCameraBlock 在运行期翻转该标志（Ludeon 开发期帧分析器）。\n" +
            "调用点（分母 callOperands=390,069）：get_WindowsPreventCameraMotion=2（Verse.CameraDriver::get_AnythingPreventsCameraMotion、\n" +
            "RimWorld.Planet.WorldCameraDriver::get_AnythingPreventsCameraMotion）；前者=2（CameraDriverOnGUI、Update）；后者=2（WorldCameraDriverOnGUI、Update）\n" +
            "⇒ 两相机同时活跃时每帧 ≥4 次同一个 O(窗数) 扫描，且答案完全相同。\n" +
            "⚠⚠ 真名核对（先查真名再落结论）：旧记录写的 CameraDriver / CameraManagerWorld 在 1.7 按这些名字查不到；\n" +
            "真名是 Verse.CameraDriver 与 RimWorld.Planet.WorldCameraDriver，两侧 AnythingPreventsCameraMotion（bool）都真实存在 ⇒ 不判 A。\n" +
            "机制：帧级记忆。命中写 __result 并 return false 跳体；未命中 return true 放行原版；后缀把原版算出的值连同键一起记账。\n" +
            "⇒ 同帧第 2 次起的全栈扫描被消掉，全程序集从「每帧 ≥4 次」降为「每帧 1 次」。每帧第一次扫描不可约，刻意保留。\n" +
            "键取三项（RealTime.frameCount + Find.WindowStack 实例引用 + Find.WindowStack.Count）：跨帧重算、换栈重算、开关窗重算。\n" +
            "生效性验证：本机制是帧内去重、不是节流门。结构性命中证据（仪器 B 实读）：两个驱动属性各有 2 个**每帧**调用点\n" +
            "（Update 与各自的 OnGUI），而它们是该底层属性的全部 2 个调用点 ⇒ 每帧 ≥4 次扫描，命中是结构性必然。\n" +
            "⚠ 如实写明非命中：每帧第一次读记忆尚冷，仍做真扫描（每帧不可约的第一次）。\n" +
            "锚点：getter 必须存在、声明在 Verse.WindowStack、非静态、非 virtual、返回 bool、零参、声明在 Assembly-CSharp.dll，\n" +
            "且其 IL 指令条数必须 = 22（两台仪器一致实测），内含恰 1 处 ldfld Verse.Window::preventCameraMotion、\n" +
            "并至少 1 处 List<Window>::get_Count（确认仍是那趟 O(窗数) 线性扫描）；\n" +
            "Verse.Window::preventCameraMotion 必须是实例 bool 且非 initonly（键的「只在建窗时变」前提）；Verse.RealTime.frameCount 必须是静态 int。\n" +
            "另含 3 条编造成员名的负对照（必须全部解析为 0 成员，否则判据空转）。任一不过即 Block，永不安装。\n" +
            "行为差异面：只改求值时机不改判据 —— 命中时返回的就是同帧第一次扫描算出的同一个 bool。跨帧、换栈、开关窗一律重算。\n" +
            "⚠⚠ 唯一已知偏差：Verse.ProfilerUI.Window_FrameProfiler::UpdateCameraBlock 运行期翻转该标志且不改 WindowStack.Count，\n" +
            "故本帧不触发失效，最长偏差 1 帧，影响面仅「相机是否允许平移」这一个布尔。\n" +
            "该类型是 Ludeon 开发期帧分析器（普通存档不可达），且其自身 .ctor 已置位、扫描命中即短路，故该窗口开着时答案恒为 true、翻转不改结果。\n" +
            "若要求 dev 期路径逐帧精确，正确做法是本模块不装（Gate 关掉），而不是把偏差藏起来。\n" +
            "⛔ 不消且刻意保留：每帧第一次扫描。\n" +
            "⛔ 本模块与既有 G2381 无交集：G2381 记忆 get_WindowsForcePause（读 forcePause），本模块记忆 get_WindowsPreventCameraMotion（读 preventCameraMotion），\n" +
            "   目标方法与字段都不同，两个 Targets 无交集，可并存。\n";

        /// <summary>⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2398.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（304）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 301;

        // ── 帧级记忆（单值：该属性的结果只是 f(窗口栈内容)）──
        private static bool memoValid;
        private static bool memoValue;
        private static int memoFrame;
        private static int memoCount;
        private static WindowStack memoStack;

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳体）。任何守卫不过 / 取值失败 / 异常 ⇒ return true 放行原版。
        /// ⛔ catch 分支里绝不 return false。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int frame = RealTime.frameCount;
                WindowStack ws = Find.WindowStack;
                if (ws == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (memoFrame != frame || memoCount != ws.Count || !ReferenceEquals(memoStack, ws)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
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
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                WindowStack ws = Find.WindowStack;
                if (ws == null) return;
                memoValue = __result;
                memoFrame = RealTime.frameCount;
                memoCount = ws.Count;
                memoStack = ws;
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
                MethodInfo getter = AccessTools.PropertyGetter(typeof(WindowStack), "WindowsPreventCameraMotion");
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
            if (Gate.ContractPolicyVersion < 4) return "G2398要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2398宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：目标属性的 getter 必须存在、声明在 Verse.WindowStack、非静态、非 virtual、返回 bool、零参。
            MethodInfo getter = AccessTools.PropertyGetter(typeof(WindowStack), "WindowsPreventCameraMotion");
            if (getter == null) return "G2398锚点①失败：Verse.WindowStack::WindowsPreventCameraMotion 解析不到";
            if (getter.DeclaringType != typeof(WindowStack))
                return "G2398锚点①失败：getter 的 DeclaringType 是 " + getter.DeclaringType.FullName;
            if (getter.IsStatic) return "G2398锚点①失败：getter 不再是实例方法";
            if (getter.IsVirtual) return "G2398锚点①失败：getter 变成 virtual 了，基类补丁会漏掉覆写体";
            if (getter.ReturnType != typeof(bool) || getter.GetParameters().Length != 0)
                return "G2398锚点①失败：getter 签名变了";
            if (getter.Module.Name != "Assembly-CSharp.dll")
                return "G2398锚点①失败：目标方法所属模块是 " + getter.Module.Name;
            if (Targets().Length != 1) return "G2398锚点①失败：Targets() 必须恰好 1 个目标方法";

            // 锚点②：目标方法 IL 里必须仍有且仅有 1 处 preventCameraMotion 字段读 —— 确认「线性扫描」这个成本结构还在。
            List<CodeInstruction> il = Insns(getter);
            if (il == null) return "G2398锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            int fld = CountField(il, "Verse.Window", "preventCameraMotion");
            if (fld != 1)
                return "G2398锚点②失败：目标方法内 preventCameraMotion 字段读命中=" + fld +
                       "，要求恰好 1（1.7 实测 1）；≠1 说明成本结构已变，绝不安装";
            if (il.Count != 22)
                return "G2398锚点②失败：目标方法指令条数=" + il.Count + "，要求22（两台仪器一致实测 22 条 / codeSize 45）；不符说明方法体已变";

            // 锚点③：仍然是那趟「按 List<Window>::Count 循环」的扫描。
            if (CountCountOf(il, "Verse.Window") < 1)
                return "G2398锚点③失败：目标方法内不再读窗口列表 Count，线性扫描形态已变";

            // 锚点④：本模块的键依赖的两个输入必须仍在。
            FieldInfo fp = AccessTools.Field(typeof(Window), "preventCameraMotion");
            if (fp == null || fp.FieldType != typeof(bool) || fp.IsStatic)
                return "G2398锚点④失败：Verse.Window::preventCameraMotion 字段缺失或不再是实例 bool";
            if (fp.IsInitOnly)
                return "G2398锚点④失败：Verse.Window::preventCameraMotion 变成 initonly 了，键的「开窗才变」前提不再成立";
            FieldInfo ffc = AccessTools.Field(typeof(RealTime), "frameCount");
            if (ffc == null || !ffc.IsStatic || ffc.FieldType != typeof(int))
                return "G2398锚点④失败：Verse.RealTime.frameCount 静态 int 字段缺失（帧时钟失效）";

            // ★ 负对照（真正编造的成员名必须解析为 0 成员，否则判据空转）。
            //   用 BCL 的 Type.GetMember 而不是 AccessTools.Method —— 后者在本工程的 Harmony 3.0 上按成员名解析的行为不同，负对照须用 BCL 的精确成员枚举。
            
            string[] fakes = new string[] {
                "Verse.WindowStack::get_WindowsPreventCameraMotionZZZ2398",
                "Verse.WindowStack::WindowsPreventCameraMotionZZZ2398",
                "Verse.Window::preventCameraMotionZZZ2398"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                MemberInfo[] found = ft.GetMember(fakes[i].Substring(sep + 2),
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                if (found != null && found.Length > 0)
                    return "G2398负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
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
                DynamicMethod dm = new DynamicMethod("g2398_ilgen", typeof(void), new Type[0]);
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
            memoValid = false;
            memoStack = null;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " memoFrame=" + memoFrame + " memoCount=" + memoCount
                 + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2398 命中=" + hits + "｜未命中记账=" + misses + "｜故障=" + faults + "｜记忆有效=" + memoValid + "｜记忆帧=" + memoFrame + "｜记忆Count=" + memoCount + "｜目标数=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
