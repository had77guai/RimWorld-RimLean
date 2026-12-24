// G2430 · 浮菜单选项「构造期死测量」消除
//   —— 选项构造时 set_Label 触发的 SetSizeMode(Undefined) 测量，必被浮菜单构造期的
//      SetSizeMode(Normal/Tiny) 覆盖 ⇒ 该次测量是死工作，本模块让它不发生。


// 合同：G2430.D9.5.floatmenu-dead-sizemode-measure.v1
//


//          说明：Label setter 每次赋值亦触发重排版，故构造期测量是双次排版测量。


//
// ══ 二、1.7 真程序集 IL 实读（实测计算）══

//
// ▓【被跳过的就是哪一次测量】
//   `Verse.FloatMenuOption::set_Label(String)`（14 条指令）:


//   `Verse.FloatMenuOption::SetSizeMode(FloatMenuSizeMode)`（57 条指令）:



//     ⇒ 一次 SetSizeMode = 2 次文本排版测量 + 1 次 StripTags 分配 + 1 次字体切换。
//
// ▓【为什么 sizeMode==Undefined(0) 的那次测量是死工作 —— 四条机械读数】







//                             （缓存尺寸的读取者：get_TotalViewHeight / get_ColumnCountIfNoScrollbar / DoWindowContents）
//       ⇒ **这两个缓存尺寸只有浮菜单的布局代码会读。**
//   (2) **谁在读之前一定会重测**：`Verse.FloatMenu::.ctor(List<FloatMenuOption>)`（77 条指令）


//   (3) **菜单的 SizeMode 永不是 Undefined**：`Verse.FloatMenu::get_SizeMode()`（9 条指令）

//       ⇒ 该方法体内**不出现常量 0**（锚点③ 实测断言）。
//       ⇒ 浮菜单的 SizeMode ∈ {Normal=1, Tiny=2}，**永远 ≠ Undefined=0**。
//   (4) **构造期那一次的 sizeMode 必是 Undefined**：`Verse.FloatMenuOption::.ctor`（11 参那版，49 条指令）

//       而 set_Label 传的是 `this.sizeMode` ⇒ set_Label → SetSizeMode(0)。
//       全程序集 `SetSizeMode` 的调用点只有两处（普查）：
//         call    : Verse.FloatMenuOption::set_Label

//       ⇒ **SetSizeMode(0) 只可能来自 set_Label**，没有任何别的调用者会传 0。
//   ⇒ 合并 (1)(2)(3)(4)：一个选项若进了浮菜单，它在**任何读者能看到之前**必已被
//     `FloatMenu::.ctor` 用 Normal/Tiny 重测过 ⇒ 构造期那次 Undefined 测量写进去的两个
//     缓存值**必然被覆盖**，永远不会被任何人读到。
//     若该选项**没有**进浮菜单，则 (1) 证明根本没有人读它的缓存尺寸 ⇒ 那次测量同样是死工作。
//   ⇒ **两种情形下，sizeMode==Undefined 的那次测量都是死工作。**
//
// ▓【被跳过的副作用是否可观察】
//   · `sizeMode` 字段：SetSizeMode(0) 写进去的还是 0（字段初值就是 0）⇒ **字段值不变**。

//     跳过那次字体设置 ⇒ 字体**同样不变**（不设也不恢复）。
//   · 缓存尺寸：写成 0（字段初值）而不是 Small 字体的实测值 ⇒ 由 (1)(2)(3) 证明无读者。
//   ⇒ **逐位无差异。**
//
// ══ 三、机制 ══
//   挂在 `Verse.FloatMenuOption::SetSizeMode(FloatMenuSizeMode)` 上的**前缀**：
//   参数 == FloatMenuSizeMode.Undefined ⇒ **跳体**（不写任何结果；本方法返回 void，无返回值可吐）；
//   参数 == Normal/Tiny ⇒ **原样放行**（原体照跑，测量照旧）。
//   ⚠ 极性：命中 = 跳体 = `return false`（本方法无返回值，故不涉及 __result）；
//     未命中 / 守卫不过 / 任何异常 ⇒ `return true` 让原实现照跑，绝不留下半截状态。
//   ⚠ 作用域：全局生效（无时间窗、无计数门），因为它只在「参数为 Undefined」这一形态下生效。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本发生在「浮菜单选项被构造 ⇒ set_Label ⇒ SetSizeMode 测一次排版」
//    这条路径上；本模块的挂载点（SetSizeMode）**就在这条路径上**，且是它的唯一一环。


//    本模块只消掉其中「SetSizeMode 触发的 CalcHeight+CalcSize 双次测量」这一段：

//      1.7 IL 实读它是 `Verse.AnimalPenEnclosureStateCalculator` 的调用（动物栏舍围栏计算），与本条成本无关。

//      （原清单点错了成员，不得据此记已优化），如实登记；另「构造期 LINQ 排序分配新列表」「再验证 OptionsMatch 线性匹配」
//      「Disabled 置空化」三段**未被消除**。

//      DoGUI / DistFromRect / Mouse::IsOver / FloatMenu::DoWindowContents 四条**未被消除**。

//      Pawn::GetAcceptArrestChance / HistoryEventUtility::IsKillingInnocentAnimal /
//      FloatMenuOptionProvider_WorkGivers::GetWorkGiverOption 六条**未被消除**。
//    ⇒ 三条都只消除了一部分成本 ⇒ 按部分覆盖判据（列出的成本缺一条即不算修完，不得记已修复），
//      三条一律记「**未优化**」，模块归属照填 G2430。
// ── R3（安全阀）：本模块的安全阀就是判据本身 —— 只有「参数 == Undefined(0)」这一形态才跳体；
//    Normal/Tiny 一律原样放行。写进合同首句即有效设计。
// ── R4（生效性闸）：本模块**不含**任何时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量**解耦**
//    ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」那类失效。
//
// ══ 五、行为差异面（逐字）══
//   **逐位无差异。** 唯一被改变的三个可观测量全部被证明不可观察：
//   ① `sizeMode` 字段：跳过的那次写入的是 0，字段初值本就是 0 ⇒ 值不变。
//   ② 全局 `Verse.Text.Font`：原实现的净效果是「设了再恢复」= 不变；跳过 = 压根不动 ⇒ 同样不变。
//   ③ `cachedRequiredWidth/Height`：跳过后保持初值 0；由 (1)(2)(3)(4) 四条机械读数证明，
//      这两个字段**只有浮菜单布局代码读**，而进了浮菜单的选项**必已被 FloatMenu::.ctor 重测覆盖**，
//      没进浮菜单的选项**没有任何读者** ⇒ 无可观察差异。
//   ⚠ 已知盲区（如实写明）：若某第三方 mod 直接反射写 `FloatMenuOption.cachedRequiredWidth/Height`

//     则本模块会让那次写入被推迟到浮菜单构造时。1.7 原版无此路径，本工程范围内不可达。
//   ⚠ 另一盲区：若某 mod 把 `FloatMenuSizeMode.Undefined`（0）当作有效尺寸**主动**调用
//     `SetSizeMode(Undefined)` 并期望拿到测量值，则该测量被本模块跳过。
//     1.7 原版里 SetSizeMode 的调用点只有 set_Label 与 FloatMenu::.ctor 两处（普查），
//     没有任何地方传 0 ⇒ 不可达。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2430", "浮菜单选项构造期死测量消除（set_Label 触发的 SetSizeMode(Undefined) 必被菜单构造覆盖）", 2, HostGen.V17)]
    public static class G2430
    {
        public static ModuleState State;
        private const int Slot = 335;
        public const string ContractId = "G2430.D9.5.floatmenu-dead-sizemode-measure.v1";

        // ⚠ 用 const（不是带初值的静态字段）：带初值的静态字段会生成 .cctor，
        //   而 Core.cs:954 的 Gate.Passive 见到 DeclaringType.TypeInitializer != null 就直接判 false
        //   ⇒ 门分类读数会变成「有 cctor 所以 False」，而不是「补丁体本身是主动改写型」⇒ 读数失去证据力。
        //   本工程 290 个模块里 248 个用 const（G2377 等同类模块亦然）。
        public const string ContractDescription =
            "本模块消除浮菜单选项构造期的死测量。\n" +
            "同靶共存：本模块与 G2377 同挂 Verse.FloatMenuOption::SetSizeMode(FloatMenuSizeMode)；写集——本模块在该靶上是前缀、只写自有的 skipped/passed 计数，G2377 在该靶上只有后缀、只写自有的 ssmStamp 与 invalidations 计数且不碰宿主任何字段 ⇒ 两块写集互不相交；同装实测——两者同装后该靶指令数 57 / bodyLen 161 前后不变，两个模块的 Validate 全部通过；前缀跳体的那一次 G2377 的后缀照常执行、失效戳照常推进 ⇒ 两个改写同时在场、互不破坏，判「可共存」，该同靶对的共存判定已完整覆盖；分工——本模块负责构造期那次死测量的消除（参数为 Undefined 时跳体），G2377 负责浮菜单布局属性按帧记忆化与失效戳推进；本模块的条目状态与模块归属沿用既有结论，本次只补充同靶证据与共存结论。\n" +
            "三个条目曾分别记录同一段成本，现统一由本模块处置；\n" +
            "各条目其余未消除的成本仍归属原条目。\n" +
            "三条记录共同指出的那一段成本\n" +
            "  「浮菜单选项被构造时，Label setter 立刻用 Undefined 尺寸模式把标签量一遍排版尺寸，\n" +
            "   而浮菜单构造时又会把每个选项按菜单自己的尺寸模式重量一遍」—— 前一次测量必然被后一次覆盖。\n" +
            "1.7 IL 实读（宿主程序集 Assembly-CSharp.dll，实测计算）\n" +
            "  set_Label(14 条指令) IL[9-12] SetSizeMode(this.sizeMode)；\n" +
            "  SetSizeMode(57 条指令) IL[30] Text::CalcHeight/2、IL[40] Text::CalcSize/1（各 1 次）；\n" +
            "  FloatMenuOption::.ctor IL[18-20] set_Label ⇒ 此刻 sizeMode 仍是枚举默认值 Undefined(0)；\n" +
            "  FloatMenu::.ctor(List)（77 条指令）IL[44-57] 逐项 SetSizeMode(this.SizeMode)（callvirt 1 处）；\n" +
            "  FloatMenu::get_SizeMode（9 条指令）只返回 1(Normal) 或 2(Tiny)，**从不返回 0**。\n" +
            "  全程序集字段普查（分母 90,608 个已解码方法 / 415,310 个 call+callvirt 操作数）\n" +
            "  cachedRequiredWidth / cachedRequiredHeight 的 stfld 各只有 1 处（owner 只有 SetSizeMode）、\n" +
            "  ldfld 各只有 1 处（owner 只有 get_RequiredWidth / get_RequiredHeight）；\n" +
            "  get_RequiredWidth 的调用点 1 处（owner 只有 FloatMenu::get_ColumnWidth）、\n" +
            "  get_RequiredHeight 的调用点 4 处（owner 只有 FloatMenu 的布局属性与 DoWindowContents）\n" +
            "  ⇒ 这两个缓存尺寸**只有浮菜单布局代码会读**；进了浮菜单的选项必已被重测覆盖，\n" +
            "     没进浮菜单的选项没有任何读者 ⇒ 那次 Undefined 测量是**死工作**。\n" +
            "机制：SetSizeMode 前缀。参数 == FloatMenuSizeMode.Undefined ⇒ 跳体（不测量）；\n" +
            "  参数 == Normal/Tiny ⇒ 原样放行（原测量照旧）。本方法返回 void，跳体不涉及任何返回值。\n" +
            "⚠ 极性：命中=跳体（return false，本方法无返回值故不写 __result）；\n" +
            "   未命中 / 守卫不过 / 任何异常一律 return true 原样放行，绝不留下半截状态。\n" +
            "\n" +
            "   构造期 LINQ 排序分配新列表、再验证 OptionsMatch 线性匹配、Disabled 置空化三段未被消除，\n" +
            "   其中 Verse.PenMarkerState::Calc 经 IL 实读是动物栏舍围栏计算、与本条成本无关（原清单点错），\n" +
            "   ⇒ 只消除了部分成本，该条目维持未优化。\n" +
            "\n" +
            "   DoGUI 每帧那次 Text.CalcSize、GenUI::DistFromRect、Mouse::IsOver、FloatMenu::DoWindowContents\n" +
            "   这几段每帧成本未被消除（其中布局属性簇那一段已由 G2377 覆盖，不是本模块的作用范围）\n" +
            "   ⇒ 只消除了部分成本，该条目维持未优化。\n" +
            "\n" +
            "   闭包分配、Translate 即时构造、GetAutoTakeOption 命中后整表弃置、GetAcceptArrestChance、\n" +
            "   IsKillingInnocentAnimal、GetWorkGiverOption 的先行文本拼接这几段未被消除\n" +
            "   ⇒ 只消除了部分成本，该条目维持未优化。\n" +
            "安全阀：只有「参数 == FloatMenuSizeMode.Undefined(0)」这一形态才跳体；Normal/Tiny 一律原样放行；\n" +
            "   任何异常一律放行原实现。⛔ 无时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 节奏常量解耦（R4 不适用）。\n" +
            "行为差异面：逐位无差异 —— ① sizeMode 字段：被跳过的那次写入值就是 0，字段初值本就是 0，值不变；\n" +
            "   ② 全局 Verse.Text.Font：原实现「设了再恢复」净效果为零，跳过后压根不动，同样不变；\n" +
            "   ③ cachedRequiredWidth/Height：跳过后保持初值 0，而这两个字段只有浮菜单布局代码读、\n" +
            "      进了浮菜单的选项必已被 FloatMenu::.ctor 重测覆盖 ⇒ 无可观察差异。\n" +
            "   ⚠ 已知盲区（写明不藏）：第三方 mod 若反射写这两个 private 缓存字段、或主动以 Undefined 调\n" +
            "      SetSizeMode 并期望拿到测量值，则该测量被推迟/跳过；1.7 原版无此路径（stfld 只有 SetSizeMode 一处，\n" +
            "      SetSizeMode 调用点只有两处且都不传 0），本工程范围内不可达。\n" +
            "同靶共存（本模块与 G2377 同挂 Verse.FloatMenuOption::SetSizeMode）\n" +
            "  G2377（浮菜单布局属性按帧记忆化）在这一个靶上**只有一个 Postfix**\n" +
            "  （PostfixSsm：只做 ssmStamp++/invalidations++，用来发现「尺寸变了、布局记忆该失效」），\n" +
            "  本模块在这一个靶上是**一个 Prefix**（参数 == Undefined 时跳体、不做那次死测量）。\n" +
            "  写集不相交：G2377 的后缀只写它自己的两个计数器，一个宿主字段都不碰；\n" +
            "  本模块的前缀不写任何字段（跳体是「不执行」，不是「改写」）。\n" +
            "  顺序无碍：⚠ Harmony 在前缀 return false 跳体后**仍会执行同靶 Postfix**\n" +
            "  （本工程已实测确认；先例 G2168 / G1432 / G240-G422）\n" +
            "  ⇒ 本模块跳体的那一次，G2377 的 ssmStamp 照常推进 ⇒ G2377 的失效戳语义**逐字不变**。\n" +
            "  ⇒ 判「可共存」；同靶对 \"G2377,G2430\"（1 个目标）需在 Core.cs 的 CoexistExemptions 登记。\n" +
            "挂载点：Verse.FloatMenuOption::SetSizeMode(FloatMenuSizeMode)（唯一靶，前缀；\n" +
            "      命中=跳体 return false，未命中=return true 原样放行）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2430.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long skipped, passed, faults;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type optType, menuType, textType;
        private static MethodBase mSetSizeMode, mSetLabel, mMenuCtor, mGetSizeMode, mGetReqW, mGetReqH;
        private static bool resolved;

        
        private const int SetSizeModeInsns = 57;
        private const int SetLabelInsns = 14;
        private const int MenuCtorInsns = 77;
        private const int GetSizeModeInsns = 9;
        private const int GetReqWidthInsns = 3;
        private const int GetReqHeightInsns = 3;
        private const int CalcHeightCalls = 1;   // SetSizeMode 体内 Text::CalcHeight/2
        private const int CalcSizeCalls = 1;     // SetSizeMode 体内 Text::CalcSize/1
        private const int SetFontCalls = 2;      // SetSizeMode 体内 Text::set_Font（设+恢复）
        private const int CachedWidthWrites = 1; 
        private const int CachedHeightWrites = 1;
        private const int SizeModeWrites = 1;    
        private const int SetLabelSizeModeCalls = 1; // set_Label 体内 SetSizeMode/1
        private const int MenuCtorSizeModeCalls = 1; 
        private const int MenuCtorOrderByCalls = 1;  // FloatMenu::.ctor 体内 OrderByDescending/2
        private const int MenuCtorThenByCalls = 1;   // FloatMenu::.ctor 体内 ThenByDescending/2
        private const int MenuCtorToListCalls = 1;    // FloatMenu::.ctor 体内 ToList/1

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mSetSizeMode == null) return new MethodBase[0];
            return new MethodBase[] { mSetSizeMode };
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                optType = AccessTools.TypeByName("Verse.FloatMenuOption");
                menuType = AccessTools.TypeByName("Verse.FloatMenu");
                textType = AccessTools.TypeByName("Verse.Text");
                if (optType != null)
                {
                    mSetSizeMode = AccessTools.Method(optType, "SetSizeMode",
                        new Type[] { AccessTools.TypeByName("Verse.FloatMenuSizeMode") }, null);
                    mSetLabel = AccessTools.Method(optType, "set_Label", new Type[] { typeof(string) }, null);
                    mGetReqW = AccessTools.Method(optType, "get_RequiredWidth", Type.EmptyTypes, null);
                    mGetReqH = AccessTools.Method(optType, "get_RequiredHeight", Type.EmptyTypes, null);
                }
                if (menuType != null)
                {
                    // ⚠ Harmony 3.0 的 AccessTools.Method 查不到构造器（GetMethods 不含 .ctor）⇒ 必须用 AccessTools.Constructor
                    mMenuCtor = AccessTools.Constructor(menuType,
                        new Type[] { typeof(List<Verse.FloatMenuOption>) });
                    mGetSizeMode = AccessTools.Method(menuType, "get_SizeMode", Type.EmptyTypes, null);
                }
            }
            catch (Exception)
            {
                mSetSizeMode = null; mSetLabel = null; mMenuCtor = null; mGetSizeMode = null;
                mGetReqW = null; mGetReqH = null;
            }
        }

        // ══ 机制本体 ══════════════════════════════════════════════════════════════
        /// <summary>
        /// 参数 == FloatMenuSizeMode.Undefined ⇒ 跳体（这次测量必被浮菜单构造期的
        /// SetSizeMode(Normal/Tiny) 覆盖 ⇒ 死工作）。
        /// 参数 == Normal/Tiny ⇒ 原样放行。
        /// ⛔ catch 分支里绝不 return false —— 任何异常都必须让原实现照跑。
        /// </summary>
        [HarmonyPatch(typeof(Verse.FloatMenuOption), "SetSizeMode")]
        [HarmonyPrefix]
        private static bool Prefix(object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__args == null || __args.Length != 1) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object a = __args[0];
                if (a == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!(a is Verse.FloatMenuSizeMode)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if ((Verse.FloatMenuSizeMode)a != Verse.FloatMenuSizeMode.Undefined)
                {
                    passed++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;          // Normal/Tiny ⇒ 原测量照旧
                }
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;             // Undefined ⇒ 跳体：这次测量是死工作（本方法 void，无返回值可吐）
            }
            catch (Exception)
            {
                faults++;
                return true;                // fail-safe：宁可多测一次，绝不给错尺寸
            }
        }

        public static void Clear()
        {
            skipped = 0; passed = 0; faults = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2430要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2430宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (optType == null) return "G2430原 Verse.FloatMenuOption 类型解析不到";
            if (menuType == null) return "G2430原 Verse.FloatMenu 类型解析不到";
            if (mSetSizeMode == null) return "G2430原 FloatMenuOption.SetSizeMode 解析不到";
            if (mSetLabel == null) return "G2430原 FloatMenuOption.set_Label 解析不到";
            if (mMenuCtor == null) return "G2430原 FloatMenu..ctor(List) 解析不到";
            // 锚点①：ctor 签名面（防「解析到别的重载」假通过）
            ConstructorInfo mci = mMenuCtor as ConstructorInfo;
            if (mci == null) return "G2430锚点①失败：FloatMenu..ctor 不是 ConstructorInfo";
            ParameterInfo[] mcps = mci.GetParameters();
            if (mcps.Length != 1 || mcps[0].ParameterType != typeof(List<Verse.FloatMenuOption>))
                return "G2430锚点①失败：FloatMenu..ctor 签名变了（要求 .ctor(List<FloatMenuOption>)，实测 "
                     + mcps.Length + " 参）";
            if (mGetSizeMode == null) return "G2430原 FloatMenu.get_SizeMode 解析不到";
            if (mGetReqW == null) return "G2430原 FloatMenuOption.get_RequiredWidth 解析不到";
            if (mGetReqH == null) return "G2430原 FloatMenuOption.get_RequiredHeight 解析不到";

            // 锚点①：靶形态
            MethodInfo ssm = mSetSizeMode as MethodInfo;
            if (ssm == null) return "G2430锚点①失败：SetSizeMode 不是 MethodInfo";
            if (ssm.IsStatic) return "G2430锚点①失败：SetSizeMode 不再是实例方法";
            if (ssm.IsAbstract) return "G2430锚点①失败：SetSizeMode 变成抽象方法";
            if (ssm.ReturnType != typeof(void)) return "G2430锚点①失败：SetSizeMode 返回值类型变成 " + ssm.ReturnType.FullName;
            ParameterInfo[] sp = ssm.GetParameters();
            if (sp.Length != 1) return "G2430锚点①失败：SetSizeMode 参数数=" + sp.Length + "，要求 1";
            if (sp[0].ParameterType.FullName != "Verse.FloatMenuSizeMode")
                return "G2430锚点①失败：SetSizeMode 参数类型变成 " + sp[0].ParameterType.FullName;
            if (ssm.Module == null || ssm.Module.Name != "Assembly-CSharp.dll")
                return "G2430锚点①失败：SetSizeMode 所属模块是 " + (ssm.Module == null ? "(null)" : ssm.Module.Name);
            if (ssm.DeclaringType != optType)
                return "G2430锚点①失败：SetSizeMode 的声明类型不是 Verse.FloatMenuOption";

            
            int n1 = InsnCount(mSetSizeMode);
            if (n1 != SetSizeModeInsns)
                return "G2430锚点②失败：SetSizeMode 指令数=" + n1 + "，要求 " + SetSizeModeInsns;
            int n2 = InsnCount(mSetLabel);
            if (n2 != SetLabelInsns)
                return "G2430锚点②失败：set_Label 指令数=" + n2 + "，要求 " + SetLabelInsns;
            int n3 = InsnCount(mMenuCtor);
            if (n3 != MenuCtorInsns)
                return "G2430锚点②失败：FloatMenu..ctor(List) 指令数=" + n3 + "，要求 " + MenuCtorInsns;
            int n4 = InsnCount(mGetSizeMode);
            if (n4 != GetSizeModeInsns)
                return "G2430锚点②失败：FloatMenu.get_SizeMode 指令数=" + n4 + "，要求 " + GetSizeModeInsns;
            int n5 = InsnCount(mGetReqW);
            if (n5 != GetReqWidthInsns)
                return "G2430锚点②失败：get_RequiredWidth 指令数=" + n5 + "，要求 " + GetReqWidthInsns;
            int n6 = InsnCount(mGetReqH);
            if (n6 != GetReqHeightInsns)
                return "G2430锚点②失败：get_RequiredHeight 指令数=" + n6 + "，要求 " + GetReqHeightInsns;

            // 锚点③：成本结构唯一性（SetSizeMode 体内）
            int c1 = CountCall(mSetSizeMode, "Verse.Text", "CalcHeight", 2);
            if (c1 != CalcHeightCalls)
                return "G2430锚点③失败：SetSizeMode 内 Text.CalcHeight 调用数=" + c1 + "，要求 " + CalcHeightCalls;
            int c2 = CountCall(mSetSizeMode, "Verse.Text", "CalcSize", 1);
            if (c2 != CalcSizeCalls)
                return "G2430锚点③失败：SetSizeMode 内 Text.CalcSize 调用数=" + c2 + "，要求 " + CalcSizeCalls;
            int c3 = CountCall(mSetSizeMode, "Verse.Text", "set_Font", 1);
            if (c3 != SetFontCalls)
                return "G2430锚点③失败：SetSizeMode 内 Text.set_Font 调用数=" + c3 + "，要求 " + SetFontCalls;
            int w1 = CountFieldWrite(mSetSizeMode, "Verse.FloatMenuOption", "cachedRequiredWidth");
            if (w1 != CachedWidthWrites)
                return "G2430锚点③失败：SetSizeMode 内 cachedRequiredWidth 写数=" + w1 + "，要求 " + CachedWidthWrites;
            int w2 = CountFieldWrite(mSetSizeMode, "Verse.FloatMenuOption", "cachedRequiredHeight");
            if (w2 != CachedHeightWrites)
                return "G2430锚点③失败：SetSizeMode 内 cachedRequiredHeight 写数=" + w2 + "，要求 " + CachedHeightWrites;
            int w3 = CountFieldWrite(mSetSizeMode, "Verse.FloatMenuOption", "sizeMode");
            if (w3 != SizeModeWrites)
                return "G2430锚点③失败：SetSizeMode 内 sizeMode 写数=" + w3 + "，要求 " + SizeModeWrites;

            // 锚点④：调用面（set_Label 触发 / 浮菜单构造覆盖）
            int c4 = CountCall(mSetLabel, "Verse.FloatMenuOption", "SetSizeMode", 1);
            if (c4 != SetLabelSizeModeCalls)
                return "G2430锚点④失败：set_Label 内 SetSizeMode 调用数=" + c4 + "，要求 " + SetLabelSizeModeCalls;
            int c5 = CountCall(mMenuCtor, "Verse.FloatMenuOption", "SetSizeMode", 1);
            if (c5 != MenuCtorSizeModeCalls)
                return "G2430锚点④失败：FloatMenu..ctor 内 SetSizeMode 调用数=" + c5 + "，要求 " + MenuCtorSizeModeCalls;
            int c6 = CountCall(mMenuCtor, "System.Linq.Enumerable", "OrderByDescending", 2);
            if (c6 != MenuCtorOrderByCalls)
                return "G2430锚点④失败：FloatMenu..ctor 内 OrderByDescending 调用数=" + c6 + "，要求 " + MenuCtorOrderByCalls;
            int c7 = CountCall(mMenuCtor, "System.Linq.Enumerable", "ThenByDescending", 2);
            if (c7 != MenuCtorThenByCalls)
                return "G2430锚点④失败：FloatMenu..ctor 内 ThenByDescending 调用数=" + c7 + "，要求 " + MenuCtorThenByCalls;
            int c8 = CountCall(mMenuCtor, "System.Linq.Enumerable", "ToList", 1);
            if (c8 != MenuCtorToListCalls)
                return "G2430锚点④失败：FloatMenu..ctor 内 ToList 调用数=" + c8 + "，要求 " + MenuCtorToListCalls;

            // 锚点⑤：★ 死工作前提 —— 菜单的 SizeMode 必须是 1(Normal) 或 2(Tiny)，**绝不是 0(Undefined)**
            //   若 get_SizeMode 体内出现常量 0 ⇒ 菜单可能用 Undefined 去量选项 ⇒ 本模块会破坏布局 ⇒ 必须判失败。
            List<int> consts = IntConsts(mGetSizeMode);
            if (consts.Count == 0)
                return "G2430锚点⑤失败：get_SizeMode 读不出整型常量（IL 读出面失效）";
            if (consts.Contains(0))
                return "G2430锚点⑤失败：get_SizeMode 体内出现常量 0（菜单可能用 Undefined 尺寸模式）"
                     + "，死工作前提不成立 ⇒ 本模块会退化成静默空转/破坏布局";
            if (!consts.Contains(1) || !consts.Contains(2))
                return "G2430锚点⑤失败：get_SizeMode 体内常量集=" + string.Join(",", consts.ToArray())
                     + "，不含 1(Normal)/2(Tiny)";

            // 锚点⑥：读取面 —— 缓存尺寸只能被两个纯字段读取器读到
            int r1 = CountFieldRead(mGetReqW, "Verse.FloatMenuOption", "cachedRequiredWidth");
            if (r1 != 1)
                return "G2430锚点⑥失败：get_RequiredWidth 内 cachedRequiredWidth 读数=" + r1 + "，要求 1";
            int r2 = CountFieldRead(mGetReqH, "Verse.FloatMenuOption", "cachedRequiredHeight");
            if (r2 != 1)
                return "G2430锚点⑥失败：get_RequiredHeight 内 cachedRequiredHeight 读数=" + r2 + "，要求 1";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("Verse.FloatMenuOptionZZZ2430") != null)
                return "G2430负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("Verse.FloatMenuZZZ2430") != null)
                return "G2430负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(optType, "SetSizeModeZZZ2430",
                    new Type[] { AccessTools.TypeByName("Verse.FloatMenuSizeMode") }, null) != null)
                return "G2430负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(menuType, "get_SizeModeZZZ2430", Type.EmptyTypes, null) != null)
                return "G2430负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(optType, "set_Label", new Type[] { typeof(int) }, null) != null)
                return "G2430负对照失败：int 参数的 set_Label 竟然解析到了（签名面变了）";
            if (AccessTools.Constructor(menuType, new Type[] { typeof(int), typeof(int) }) != null)
                return "G2430负对照失败：(int,int) 的 FloatMenu..ctor 竟然解析到了（判据空转）";

            // 正向断言：真实成员必须解析到（防「参数类型不符仍返回同名方法」的假通过）
            if (AccessTools.Method(optType, "SetSizeMode",
                    new Type[] { AccessTools.TypeByName("Verse.FloatMenuSizeMode") }, null) == null)
                return "G2430负对照失败：真实 SetSizeMode 竟然解析不到（判据空转）";
            if (AccessTools.Method(menuType, "get_SizeMode", Type.EmptyTypes, null) == null)
                return "G2430负对照失败：真实 get_SizeMode 竟然解析不到（判据空转）";

            return null;
        }

        // ── IL 读数小工具 ───────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须判失败而不是判负。
        /// </summary>
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;   // 解码器自证：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        
        private static int CountFieldWrite(MethodBase m, string typeName, string fieldName)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Stfld && il[i].opcode != OpCodes.Stsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name != fieldName) continue;
                if (!TypeMatches(fi.DeclaringType, typeName)) continue;
                n++;
            }
            return n;
        }

        
        private static int CountFieldRead(MethodBase m, string typeName, string fieldName)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name != fieldName) continue;
                if (!TypeMatches(fi.DeclaringType, typeName)) continue;
                n++;
            }
            return n;
        }

        
        private static List<int> IntConsts(MethodBase m)
        {
            List<int> r = new List<int>();
            List<CodeInstruction> il = Insns(m);
            if (il == null) return r;
            for (int i = 0; i < il.Count; i++)
            {
                OpCode op = il[i].opcode;
                int v;
                if (op == OpCodes.Ldc_I4_0) v = 0;
                else if (op == OpCodes.Ldc_I4_1) v = 1;
                else if (op == OpCodes.Ldc_I4_2) v = 2;
                else if (op == OpCodes.Ldc_I4_3) v = 3;
                else if (op == OpCodes.Ldc_I4_4) v = 4;
                else if (op == OpCodes.Ldc_I4_5) v = 5;
                else if (op == OpCodes.Ldc_I4_6) v = 6;
                else if (op == OpCodes.Ldc_I4_7) v = 7;
                else if (op == OpCodes.Ldc_I4_8) v = 8;
                else if (op == OpCodes.Ldc_I4_S || op == OpCodes.Ldc_I4)
                {
                    if (!(il[i].operand is int)) continue;
                    v = (int)il[i].operand;
                }
                else continue;
                r.Add(v);
            }
            return r;
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参，
        /// 与泛型定义做字符串全等比较永远为假 ⇒ 判据会静默读成 0。
        /// </summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2430_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2430 跳过死测量=" + skipped + " 放行原实现=" + passed + " 故障=" + faults + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2430 跳过死测量=" + skipped + " 放行原实现=" + passed + " 故障=" + faults
                 + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "skipped=" + skipped + " passed=" + passed + " faults=" + faults
                 + " targets=" + Targets().Length;
        }
    }
}
