// G2431 · 浮菜单点击路径「重建结果无人读」的 provider 扇出消除
//   —— FloatMenuMap::PreOptionChosen 每次点击都全量重建一次选项表；当被点的选项带
//      revalidateClickTarget 时，这次重建出来的表**根本不会被读** ⇒ 扇出是死工作。

// 合同：G2431.D9.5.floatmenu-preoptionchosen-deadfanout.v1
//

// 「玩家点选某选项的瞬间FloatMenuMap.PreOptionChosen调FloatMenuMakerMap.GetOptions(
//    Find.Selector.SelectedPawns,clickPos)全量重建一次再StillValid比对」
//
// ══ 二、1.7 真程序集 IL 实读（本次实测）══

//
// ▓【点击路径】
//   `Verse.FloatMenuMap::PreOptionChosen(FloatMenuOption)`（19 条指令）:






//
// ▓【★ 关键读数：那张表什么时候会被读】`Verse.FloatMenuMap::StillValid(option, list)`（82 条指令）











//     而这一段只在 `revalidateClickTarget == null` 时才可达。**
//     ⇒ 当被点的选项带 revalidateClickTarget 时：**那张表一个元素都不会被读**。

//
// ▓【被跳过的扇出有哪些副作用，逐条核对是否可观察】
//   `RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext, List<FloatMenuOption>)`（207 条指令）:

//                SelectedPawnValid / get_ValidSelectedPawns，**这三处都在扇出内部**；

//                ⇒ 跳过 ⇒ 它保持 null（与原实现完全相同）。





//   ⇒ **所有副作用都落在「即将被丢弃的选项对象」或「原样复位的静态字段」上 ⇒ 跳过不可观察。**
//
// ▓【被跳过的扇出之外，PreOptionChosen 的重建还要做什么（⇒ 本模块没消的那部分）】
//   `RimWorld.FloatMenuMakerMap::GetOptions(List<Pawn>, Vector3, out FloatMenuContext)`（103 条指令）:

//     `RimWorld.FloatMenuContext::.ctor`（56 条指令）:


//                  `.OfType<Pawn>().ToList()`            ← **既有说明所述「Context 两次 ThingsUnderMouse」逐字为真**



//   ⇒ 「Context 两次 ThingsUnderMouse」与 RejectInput 提示**原样保留**（刻意保留：前者是点名成员，
//     后者是玩家可见行为，删掉它会造成差异）。
//
// ══ 三、机制 ══
//   ① `Verse.FloatMenuMap::PreOptionChosen` 的**前缀**：读被点的选项；
//      `option != null && option.revalidateClickTarget != null` ⇒ 置作用域标志；否则清零。
//      **Finalizer**：无条件清零（finally 语义，正常返回与原体抛异常路径都执行；原样回传异常，不吞）。
//   ② `RimWorld.FloatMenuMakerMap::GetProviderOptions` 的**前缀**：作用域标志为真 ⇒ **跳体**
//      （不跑 provider 扇出）；否则原样放行。
//   ⚠ 极性：命中 = 跳体 = `return false`（本方法返回 void，无返回值可吐）；
//     未命中 / 守卫不过 / 任何异常 ⇒ `return true` 让原实现照跑。
//   ⚠ 作用域是 [ThreadStatic] 深度计数 ⇒ 多线程互不污染。
//   ⚠ `GetProviderOptions` 全程序集只有 1 个调用点（owner = `FloatMenuMakerMap::GetOptions`）
//     ⇒ 标志为真时只可能影响点击路径内部那一次重建。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本发生在「玩家点击 ⇒ PreOptionChosen ⇒ GetOptions ⇒ GetProviderOptions
//    逐 provider 生成选项」这条路径上；本模块的两个挂载点**都在这条路径上**。
// ── R2（逐路径点名）：该条点名 4 条（FloatMenuMap::PreOptionChosen / FloatMenuMakerMap::GetOptions /
//    Verse.GenUI::ThingsUnderMouse / RimWorld.FloatMenuUtility::DecoratePrioritizedTask）。
//    本模块消掉其中「provider 扇出」这一段：
//    · PreOptionChosen ✓（它那次额外全量重建的扇出部分不再发生）
//    · GetOptions ✓（它的 GetProviderOptions 尾段不再发生；前段的 Context 构造仍发生）
//    · Verse.GenUI::ThingsUnderMouse **未被消**（Context 构造里的两次仍在）
//    · RimWorld.FloatMenuUtility::DecoratePrioritizedTask **未被消**；且其 IL 实读的
//      「CanReserve 双查」是**两次不同的查询**（第一次 ignoreOtherReservations=false 失败后，
//      才用 ignoreOtherReservations=true 再查一次），**不是可去重的重复** ⇒ 天然不可消。
//    ⇒ **缺一条即部分覆盖** ⇒ 本模块只消除这一段，其余仍由原实现承担。
// ── R3（安全阀）：作用域只覆盖「一次 PreOptionChosen 调用」；标志在 Finalizer 无条件清零（原体抛异常时也执行）；
//    作用域之外 GetProviderOptions 原样放行；任何异常一律放行原实现。已写进合同首句。
// ── R4（生效性检查）：本模块**不含**时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 节奏常量解耦 ⇒ R4 不适用。
//
// ══ 五、行为差异面（逐字）══
//   **逐位无差异。** 唯一被改变的是「点击路径上那张刚建出来、随即被丢弃的选项表的内容」：
//   ① 当被点的选项带 revalidateClickTarget 时，那张表经 IL 证明**一个元素都不会被读**

//   ② 扇出的副作用（currentProvider / iconThing / targetsDespawned / options.Add）
//      全部落在被丢弃的对象或原样复位的静态字段上 ⇒ 不可观察。
//   ③ RejectInput 提示与 Context 两次 ThingsUnderMouse **刻意保留** ⇒ 玩家看到的提示逐字相同。
//   ⚠ 已知盲区（如实写明）：若某第三方 mod 在 `GetProviderOptions` 内部（provider 的 GetOptions /
//     GetOptionsFor 里）依赖自己被调用（例如用「被调用过」做状态），则本模块会让它这一轮不被调用。
//     1.7 原版没有给 mod 插入 provider 扇出的公开回调点（provider 是原版类型，
//     RimLean/第三方 mod 只能改写其方法体），故该差异在本工程约定下不可达；
//     若某 mod 确实改写了 provider 方法体并自带状态，则该状态在本轮不会被推进 —— 如实登记。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2431", "浮菜单点击路径 provider 扇出消除（PreOptionChosen 重建结果在 revalidateClickTarget 非空时无人读）", 2, HostGen.V17)]
    public static class G2431
    {
        public static ModuleState State;
        private const int Slot = 336;
        public const string ContractId = "G2431.D9.5.floatmenu-preoptionchosen-deadfanout.v1";

        // ⚠ 用 const（不是带初值的静态字段）：带初值的静态字段会生成 .cctor，
        //   而 Core.cs:954 的 Gate.Passive 见到 DeclaringType.TypeInitializer != null 就直接判 false
        //   ⇒ 门分类读数会变成「有 cctor 所以 False」，而不是「补丁体本身是主动改写型」⇒ 读数失去证据力。
        //   本工程 290 个模块里 248 个用 const（G2377 等同族模块亦然）。
        public const string ContractDescription =
            "本模块消除的成本（锚点：性能校准记录#L58，校准档 T2，类型=问题）\n" +
            "同目标方法说明（2026-10-20 逐对判定 + 组合实测）：本模块与 G2427、G403 同挂 RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)；写集——本模块只写自有的 [ThreadStatic] skipDepth 与 skipped/passed/clicks 计数，G2427 只写自有的 buildDepth 与 Memo 记忆表，G403 是打补丁期转译器、运行期不写任何宿主或自有状态 ⇒ 三块写集互不相交；组合实测——三者同装后该目标方法指令数 207 / bodyLen 615 前后不变，Harmony 生成 _Patch1/_Patch2/_Patch3 三个包装，三个模块的 Validate 全部 PASS ⇒ 两个改写同时在场、互不破坏，判「可共存」，该同目标方法对的共存判定已全覆盖；分工——本模块负责 provider 扇出的跳体短路（省掉无谓扇出），G2427 负责浮菜单构建作用域内的同参去重记忆，G403 负责把 Enumerable::Any<Pawn> 换成自有 AnyNonEmpty；本模块的条目结论与模块清单均沿用既有判定，本次只追加同目标方法证据与共存结论。\n" +
            "点名清单里「点击瞬间那次额外全量重建」的 provider 扇出这一段成本\n" +
            "  「玩家点选某选项的瞬间，浮菜单会立即把全部选项重建一遍再逐条比对是否仍然有效」——\n" +
            "   而当被点的选项带 revalidateClickTarget（被重新校验的目标）时，这次重建出来的表\n" +
            "   **一个元素都不会被读**：比对逻辑会改走 cachedChoices 缓存那条路。\n" +
            "  ⇒ 这一整轮「逐 provider 生成选项」是**死工作**，本模块让它不发生。\n" +
            "1.7 IL 实读（宿主 15,...,... B / sha256 69cf3559…940d4，本次实测）\n" +
            "  FloatMenuMap::PreOptionChosen(19 条指令) IL[6-12] GetOptions(...) 全量重建、\n" +
            "     IL[13] call StillValid(option, 那张表)、IL[15-17] 无效则 set_Disabled(true)。\n" +
            "  FloatMenuMap::StillValid(82 条指令) **分支已解析**\n" +
            "     IL[0-2] `if (option.revalidateClickTarget != null) goto IL[23];`\n" +
            "     ⇒ 唯一读 list 参数的块是 IL[6-21]，它只在 revalidateClickTarget == null 时才可达；\n" +
            "        带 revalidateClickTarget 时走 IL[23] 起：despawn/spawn 判定 →\n" +
            "        cachedChoices[目标位置]（未命中才另建一张）→ 比对后返回 !matched.Disabled。\n" +
            "  FloatMenuMakerMap::GetProviderOptions(207 条指令) 的副作用逐条核对：\n" +
            "     stsfld currentProvider（原实现 IL[...-...] 必定复位成 null，读者都在扇出内部）、\n" +
            "     iconThing / targetsDespawned / options.Add（全部写在随即被丢弃的选项对象上）\n" +
            "     ⇒ 跳过不可观察。\n" +
            "机制：PreOptionChosen 的前缀置作用域标志（仅当 option.revalidateClickTarget != null），\n" +
            "  Finalizer 无条件清零（原体抛异常时也执行，原样回传异常）；GetProviderOptions 的前缀在标志为真时**跳体**（不跑扇出），否则原样放行。\n" +
            "  作用域为 [ThreadStatic] 深度计数，多线程互不污染；GetProviderOptions 全程序集只有 1 个\n" +
            "  调用点（owner = FloatMenuMakerMap::GetOptions）⇒ 标志只可能影响点击路径内部那一次重建。\n" +
            "⚠ 极性：命中=跳体（return false，本方法返回 void 故不写 __result）；\n" +
            "   未命中 / 守卫不过 / 任何异常一律 return true 原样放行。\n" +
            "覆盖条目：D9.5#00058（条目ID D9.5-027）—— 本模块只消掉其中「provider 扇出」这一段，\n" +
            "   该条点名的 Verse.GenUI::ThingsUnderMouse（Context 构造里的两次）**未被消**（刻意保留），\n" +
            "   RimWorld.FloatMenuUtility::DecoratePrioritizedTask 也未被消（其「CanReserve 双查」经 IL 实读是\n" +
            "   两次不同的查询 —— 第一次 ignoreOtherReservations=false 失败后才用 true 再查，不是可去重的重复），\n" +
            "   ⇒ 属部分覆盖，其余部分仍由原实现承担。\n" +
            "安全阀：作用域只覆盖一次 PreOptionChosen 调用，Finalizer 无条件清零（原体抛异常时也执行）；作用域之外 GetProviderOptions\n" +
            "   原样放行；任何异常一律放行原实现。⛔ 无时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 节奏常量解耦（R4 不适用）。\n" +
            "行为差异面：逐位无差异 —— ① 带 revalidateClickTarget 时那张重建表经 IL 证明不会被读；\n" +
            "   ② 扇出的副作用只落在被丢弃的选项对象与原样复位的静态字段上；\n" +
            "   ③ RejectInput 提示与 Context 两次 ThingsUnderMouse 刻意保留 ⇒ 玩家看到的提示逐字相同。\n" +
            "   ⚠ 已知盲区（写明不藏）：第三方 mod 若改写了 provider 方法体并靠「本轮被调用过」推进自有状态，\n" +
            "      则本模块会让该状态在这一次点击里不被推进（1.7 原版未给 mod 插入 provider 扇出的公开回调点）。\n" +
            "同目标方法共存（本模块与 G2427 / G403 同挂 RimWorld.FloatMenuMakerMap::GetProviderOptions）：\n" +
            "  ① G2427（浮菜单构建内同参 CanReserveAndReach 去重）在这一目标方法上是「前缀开作用域 + 后缀闭作用域并清表」，\n" +
            "     本模块在同一目标方法上是「作用域内跳体、不跑 provider 扇出」。\n" +
            "     作用域深度是**成对**的：⚠ Harmony 在前缀 return false 跳体后**仍会执行同一目标方法的 Postfix**\n" +
            "     （本工程已实测钉死；先例 G2168 / G1432 / G240-G422）\n" +
            "     ⇒ G2427 的 ScopePostfix 照常执行 ⇒ buildDepth 必定归零、记忆表照常清空；\n" +
            "     且若本模块的前缀先跑并截断了后续前缀（Harmony 同级前缀无次序保证），\n" +
            "     G2427 的 ScopePrefix 未执行 ⇒ buildDepth 仍为 0 ⇒ 其后缀把它减到 -1 后被自身钳位回 0\n" +
            "     ⇒ **两种先后都不泄漏作用域、不留过期记忆**。写集不相交：\n" +
            "     G2427 只写它自己的 Memo 表与 buildDepth；本模块只写自己的 [ThreadStatic] skipDepth。\n" +
            "  ② G403（右键浮菜单 LINQ Any 枚举器装箱消除）在这一目标方法上是 **[HarmonyTranspiler]**\n" +
            "     （打补丁期改 IL），本模块是**运行期 Prefix** ⇒ 二者不在同一时序层，无先后关系\n" +
            "     （形态正交，先例 G393-G494 已逐目标判定）。\n" +
            "  ⇒ 两条都判「可共存」。⚠ 待登记：请在 Core.cs CoexistExemptions 登记\n" +
            "     \"G2427,G2431\"（1 个目标）与 \"G403,G2431\"（1 个目标）。\n" +
            "挂载点：Verse.FloatMenuMap::PreOptionChosen(FloatMenuOption)（作用域开关，前缀 + Finalizer）\n" +
            "      + RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext, List<FloatMenuOption>)（跳体目标，前缀）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2431.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long skipped, passed, faults, clicks;

        // ── 作用域深度（>0 表示正处于一次「带 revalidateClickTarget 的点击」内）──
        [ThreadStatic] private static int skipDepth;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type mapType, makerType, ctxType;
        private static MethodBase mPreOptionChosen, mGetProviderOptions, mStillValid, mGetOptions, mCtxCtor;
        private static bool resolved;

        
        private const int PreOptionChosenInsns = 19;
        private const int GetProviderOptionsInsns = 207;
        private const int StillValidInsns = 82;
        private const int GetOptionsInsns = 103;
        private const int CtxCtorInsns = 56;
        private const int PreGetOptionsCalls = 1;      // PreOptionChosen 体内 GetOptions/3
        private const int PreStillValidCalls = 1;      // PreOptionChosen 体内 StillValid/2
        private const int GetOptionsProviderCalls = 1; // GetOptions 体内 GetProviderOptions/2
        private const int CtxThingsUnderMouseCalls = 2;// FloatMenuContext::.ctor 体内 GenUI::ThingsUnderMouse/4
        private const int StillValidArg1Reads = 2;     
        private const int RevalidateTargetFieldReads = 3; 
        private const int SkipBlockStart = 23;         // StillValid 中「带 revalidateClickTarget 走的那条路」的起点
        private const int ListReadBlockEnd = 21;       // StillValid 中唯一读 list 的块的末尾

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mPreOptionChosen != null) list.Add(mPreOptionChosen);
            if (mGetProviderOptions != null) list.Add(mGetProviderOptions);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mapType = AccessTools.TypeByName("Verse.FloatMenuMap");
                makerType = AccessTools.TypeByName("RimWorld.FloatMenuMakerMap");
                ctxType = AccessTools.TypeByName("RimWorld.FloatMenuContext");
                if (mapType != null)
                {
                    mPreOptionChosen = AccessTools.Method(mapType, "PreOptionChosen",
                        new Type[] { typeof(Verse.FloatMenuOption) }, null);
                    mStillValid = AccessTools.Method(mapType, "StillValid",
                        new Type[] { typeof(Verse.FloatMenuOption), typeof(List<Verse.FloatMenuOption>) }, null);
                }
                if (makerType != null)
                {
                    mGetProviderOptions = AccessTools.Method(makerType, "GetProviderOptions",
                        new Type[] { ctxType, typeof(List<Verse.FloatMenuOption>) }, null);
                    mGetOptions = AccessTools.Method(makerType, "GetOptions",
                        new Type[] { typeof(List<Verse.Pawn>), typeof(UnityEngine.Vector3),
                                     ctxType.MakeByRefType() }, null);
                }
                if (ctxType != null)
                    // ⚠ Harmony 3.0 的 AccessTools.Method 查不到构造器（GetMethods 不含 .ctor）⇒ 必须用 AccessTools.Constructor
                    mCtxCtor = AccessTools.Constructor(ctxType,
                        new Type[] { typeof(List<Verse.Pawn>), typeof(UnityEngine.Vector3), typeof(Map) });
            }
            catch (Exception)
            {
                mPreOptionChosen = null; mGetProviderOptions = null; mStillValid = null;
                mGetOptions = null; mCtxCtor = null;
            }
        }

        // ══ 作用域开关：FloatMenuMap::PreOptionChosen ═══════════════════════════
        [HarmonyPatch(typeof(Verse.FloatMenuMap), "PreOptionChosen")]
        [HarmonyPrefix]
        private static bool ScopePrefix(object[] __args)
        {
            try
            {
                if (State == null || !State.Active) { skipDepth = 0; return true; }
                clicks++;
                if (__args == null || __args.Length != 1) { skipDepth = 0; return true; }
                Verse.FloatMenuOption opt = __args[0] as Verse.FloatMenuOption;
                if (opt == null || opt.revalidateClickTarget == null) { skipDepth = 0; return true; }
                skipDepth = 1;      // 这次重建出来的表不会被读 ⇒ 扇出是死工作
                return true;        // 原实现照跑（只是它内部的扇出会被下面的前缀跳掉）
            }
            catch (Exception)
            {
                faults++;
                skipDepth = 0;
                return true;        // fail-safe：宁可多重建一次，绝不给错判定
            }
        }

        // 只在 Finalizer 里关作用域，不用普通 Postfix（异常路径漏关口的问题修复）：Harmony 无 Finalizer 时
        // 不开异常块、Postfix 只在原体正常返回路径执行，原体抛异常时 skipDepth 残留 1，此后
        // 直到下一次点击复位前全部 GetProviderOptions 都被 FanoutPrefix 跳体（浮菜单构建为空）。
        // Finalizer 是 finally 语义，成功与异常路径各恰好执行一次；return __exception 原样回传，
        // 异常照原样抛出、不吞不改型（同仓先例 G2462/G2471）。
        [HarmonyPatch(typeof(Verse.FloatMenuMap), "PreOptionChosen")]
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception)
        {
            try { skipDepth = 0; }
            catch (Exception) { faults++; }
            return __exception;          // 原样回传，绝不吞异常
        }

        // ══ 跳体目标方法：FloatMenuMakerMap::GetProviderOptions ═════════════════════════
        /// <summary>
        /// 作用域内 ⇒ 跳体（不跑 provider 扇出）。
        /// 作用域外 ⇒ 原样放行。
        /// ⛔ catch 分支里绝不 return false —— 任何异常都必须让原实现照跑。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.FloatMenuMakerMap), "GetProviderOptions")]
        [HarmonyPrefix]
        private static bool FanoutPrefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (skipDepth <= 0) { passed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;        // 跳体：本方法返回 void，无返回值可吐
            }
            catch (Exception)
            {
                faults++;
                return true;          // fail-safe：宁可多跑一次扇出，绝不改变判定
            }
        }

        public static void Clear()
        {
            skipped = 0; passed = 0; faults = 0; clicks = 0; skipDepth = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2431要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2431宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mapType == null) return "G2431原 Verse.FloatMenuMap 类型解析不到";
            if (makerType == null) return "G2431原 RimWorld.FloatMenuMakerMap 类型解析不到";
            if (ctxType == null) return "G2431原 RimWorld.FloatMenuContext 类型解析不到";
            if (mPreOptionChosen == null) return "G2431原 FloatMenuMap.PreOptionChosen 解析不到";
            if (mGetProviderOptions == null) return "G2431原 FloatMenuMakerMap.GetProviderOptions 解析不到";
            if (mStillValid == null) return "G2431原 FloatMenuMap.StillValid 解析不到（★ 死工作前提读出面失效）";
            if (mGetOptions == null) return "G2431原 FloatMenuMakerMap.GetOptions 解析不到";
            if (mCtxCtor == null) return "G2431原 FloatMenuContext..ctor 解析不到";
            // 锚点⑤：作用域收口必须挂 Finalizer（普通 Postfix 在原体抛异常时不执行，skipDepth 残留会
            //   使其后全部 GetProviderOptions 被跳体）。此断言防收口挂载点被改回 Postfix 后静默失效。
            MethodInfo scopeFin = typeof(G2431).GetMethod("ScopeFinalizer", BindingFlags.NonPublic | BindingFlags.Static);
            if (scopeFin == null) return "G2431锚点⑤失败：ScopeFinalizer 解析不到（作用域收口挂载点丢失）";
            if (scopeFin.GetCustomAttributes(typeof(HarmonyFinalizer), false).Length == 0)
                return "G2431锚点⑤失败：ScopeFinalizer 未挂 [HarmonyFinalizer]（原体抛异常时作用域不收口）";
            if (scopeFin.ReturnType != typeof(Exception))
                return "G2431锚点⑤失败：ScopeFinalizer 返回值类型=" + scopeFin.ReturnType.FullName + "，要求 System.Exception（须原样回传 __exception）";
            // 锚点①：ctor 签名面（防「解析到别的重载」假通过）
            ConstructorInfo cci = mCtxCtor as ConstructorInfo;
            if (cci == null) return "G2431锚点①失败：FloatMenuContext..ctor 不是 ConstructorInfo";
            ParameterInfo[] ccps = cci.GetParameters();
            if (ccps.Length != 3
                || ccps[0].ParameterType != typeof(List<Verse.Pawn>)
                || ccps[1].ParameterType != typeof(UnityEngine.Vector3)
                || ccps[2].ParameterType != typeof(Map))
                return "G2431锚点①失败：FloatMenuContext..ctor 签名变了（要求 .ctor(List<Pawn>,Vector3,Map)，实测 "
                     + ccps.Length + " 参）";

            // 锚点①：目标方法形态
            MethodInfo poc = mPreOptionChosen as MethodInfo;
            if (poc == null) return "G2431锚点①失败：PreOptionChosen 不是 MethodInfo";
            if (poc.IsStatic) return "G2431锚点①失败：PreOptionChosen 不再是实例方法";
            if (!poc.IsVirtual) return "G2431锚点①失败：PreOptionChosen 不再是 virtual（改写派发面变了）";
            if (poc.ReturnType != typeof(void)) return "G2431锚点①失败：PreOptionChosen 返回值类型变成 " + poc.ReturnType.FullName;
            ParameterInfo[] pp = poc.GetParameters();
            if (pp.Length != 1) return "G2431锚点①失败：PreOptionChosen 参数数=" + pp.Length + "，要求 1";
            if (pp[0].ParameterType != typeof(Verse.FloatMenuOption))
                return "G2431锚点①失败：PreOptionChosen 参数类型变成 " + pp[0].ParameterType.FullName;
            if (poc.Module == null || poc.Module.Name != "Assembly-CSharp.dll")
                return "G2431锚点①失败：PreOptionChosen 所属模块是 " + (poc.Module == null ? "(null)" : poc.Module.Name);

            MethodInfo gpo = mGetProviderOptions as MethodInfo;
            if (gpo == null) return "G2431锚点①失败：GetProviderOptions 不是 MethodInfo";
            if (!gpo.IsStatic) return "G2431锚点①失败：GetProviderOptions 不再是 static";
            if (gpo.ReturnType != typeof(void)) return "G2431锚点①失败：GetProviderOptions 返回值类型变成 " + gpo.ReturnType.FullName;
            ParameterInfo[] gp = gpo.GetParameters();
            if (gp.Length != 2) return "G2431锚点①失败：GetProviderOptions 参数数=" + gp.Length + "，要求 2";
            if (gp[0].ParameterType != ctxType)
                return "G2431锚点①失败：GetProviderOptions 参数0类型变成 " + gp[0].ParameterType.FullName;
            if (gp[1].ParameterType != typeof(List<Verse.FloatMenuOption>))
                return "G2431锚点①失败：GetProviderOptions 参数1类型变成 " + gp[1].ParameterType.FullName;
            if (gpo.Module == null || gpo.Module.Name != "Assembly-CSharp.dll")
                return "G2431锚点①失败：GetProviderOptions 所属模块是 " + (gpo.Module == null ? "(null)" : gpo.Module.Name);

            
            int n1 = InsnCount(mPreOptionChosen);
            if (n1 != PreOptionChosenInsns)
                return "G2431锚点②失败：PreOptionChosen 指令数=" + n1 + "，要求 " + PreOptionChosenInsns;
            int n2 = InsnCount(mGetProviderOptions);
            if (n2 != GetProviderOptionsInsns)
                return "G2431锚点②失败：GetProviderOptions 指令数=" + n2 + "，要求 " + GetProviderOptionsInsns;
            int n3 = InsnCount(mStillValid);
            if (n3 != StillValidInsns)
                return "G2431锚点②失败：StillValid 指令数=" + n3 + "，要求 " + StillValidInsns;
            int n4 = InsnCount(mGetOptions);
            if (n4 != GetOptionsInsns)
                return "G2431锚点②失败：GetOptions 指令数=" + n4 + "，要求 " + GetOptionsInsns;
            int n5 = InsnCount(mCtxCtor);
            if (n5 != CtxCtorInsns)
                return "G2431锚点②失败：FloatMenuContext..ctor 指令数=" + n5 + "，要求 " + CtxCtorInsns;

            // 锚点③：路径结构（点击 ⇒ 重建 ⇒ 比对）
            int c1 = CountCall(mPreOptionChosen, "RimWorld.FloatMenuMakerMap", "GetOptions", 3);
            if (c1 != PreGetOptionsCalls)
                return "G2431锚点③失败：PreOptionChosen 内 GetOptions 调用数=" + c1 + "，要求 " + PreGetOptionsCalls;
            int c2 = CountCall(mPreOptionChosen, "Verse.FloatMenuMap", "StillValid", 2);
            if (c2 != PreStillValidCalls)
                return "G2431锚点③失败：PreOptionChosen 内 StillValid 调用数=" + c2 + "，要求 " + PreStillValidCalls;
            int c3 = CountCall(mGetOptions, "RimWorld.FloatMenuMakerMap", "GetProviderOptions", 2);
            if (c3 != GetOptionsProviderCalls)
                return "G2431锚点③失败：GetOptions 内 GetProviderOptions 调用数=" + c3 + "，要求 " + GetOptionsProviderCalls;
            int c4 = CountCall(mCtxCtor, "Verse.GenUI", "ThingsUnderMouse", 4);
            if (c4 != CtxThingsUnderMouseCalls)
                return "G2431锚点③失败：FloatMenuContext..ctor 内 ThingsUnderMouse 调用数=" + c4 + "，要求 "
                     + CtxThingsUnderMouseCalls + "（「Context 两次 ThingsUnderMouse」前提）";

            // 锚点④：★ 死工作前提 —— StillValid 读 list 参数的位置必须全在「唯一读表块」里，
            //   且 revalidateClickTarget != null 时走的那条分支必须跳过该块。
            List<CodeInstruction> sv = Insns(mStillValid);
            if (sv == null) return "G2431锚点④失败：StillValid 的 IL 读不出来";
            List<int> arg1 = ArgReadIndices(sv, 1);
            if (arg1.Count != StillValidArg1Reads)
                return "G2431锚点④失败：StillValid 内读 list 参数(ldarg.1)的次数=" + arg1.Count + "，要求 "
                     + StillValidArg1Reads + "（比对块结构变了）";
            for (int i = 0; i < arg1.Count; i++)
                if (arg1[i] > ListReadBlockEnd)
                    return "G2431锚点④失败：StillValid 在索引 " + arg1[i] + " 读 list 参数，超出唯一读表块(<=21)"
                         + " ⇒ 「表不会被读」的前提不成立";
            List<int> ft = FieldReadIndices(sv, "Verse.FloatMenuOption", "revalidateClickTarget");
            if (ft.Count != RevalidateTargetFieldReads)
                return "G2431锚点④失败：StillValid 内 revalidateClickTarget 读数=" + ft.Count + "，要求 "
                     + RevalidateTargetFieldReads;
            int br = -1;
            for (int i = 0; i < sv.Count && br < 0; i++)
            {
                if (sv[i].opcode != OpCodes.Brtrue && sv[i].opcode != OpCodes.Brtrue_S) continue;
                if (i == 0) continue;
                // 该分支必须紧跟在 revalidateClickTarget 的第一次读之后
                if (ft.Count > 0 && ft[0] < i && i <= ft[0] + 2) br = i;
            }
            if (br < 0)
                return "G2431锚点④失败：StillValid 里找不到「revalidateClickTarget 非空则跳过读表块」的那条 brtrue";
            int tgt = BranchTarget(sv, br);
            if (tgt < 0)
                return "G2431锚点④失败：StillValid 的 brtrue 分支目标解析不出来（IL 读出面失效）";
            if (tgt <= ListReadBlockEnd)
                return "G2431锚点④失败：那条 brtrue 跳到索引 " + tgt + "，仍落在唯一读表块(<=21) 内"
                     + " ⇒ 「表不会被读」的前提不成立";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("Verse.FloatMenuMapZZZ2431") != null)
                return "G2431负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.FloatMenuMakerMapZZZ2431") != null)
                return "G2431负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(mapType, "PreOptionChosenZZZ2431",
                    new Type[] { typeof(Verse.FloatMenuOption) }, null) != null)
                return "G2431负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(makerType, "GetProviderOptionsZZZ2431",
                    new Type[] { ctxType, typeof(List<Verse.FloatMenuOption>) }, null) != null)
                return "G2431负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(mapType, "StillValid",
                    new Type[] { typeof(Verse.FloatMenuOption) }, null) != null)
                return "G2431负对照失败：1 参的 StillValid 竟然解析到了（签名面变了）";
            if (AccessTools.Method(mapType, "PreOptionChosen",
                    new Type[] { typeof(string) }, null) != null)
                return "G2431负对照失败：string 参数的 PreOptionChosen 竟然解析到了（签名面变了）";
            if (AccessTools.Constructor(ctxType, new Type[] { typeof(int) }) != null)
                return "G2431负对照失败：(int) 的 FloatMenuContext..ctor 竟然解析到了（判据空转）";

            // 正向断言：真实成员必须解析到
            if (AccessTools.Method(mapType, "PreOptionChosen",
                    new Type[] { typeof(Verse.FloatMenuOption) }, null) == null)
                return "G2431负对照失败：真实 PreOptionChosen 竟然解析不到（判据空转）";
            if (AccessTools.Method(makerType, "GetProviderOptions",
                    new Type[] { ctxType, typeof(List<Verse.FloatMenuOption>) }, null) == null)
                return "G2431负对照失败：真实 GetProviderOptions 竟然解析不到（判据空转）";

            return null;
        }

        // ── IL 读数小工具 ───────────────────────────────────────────
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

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
            if (nCall == 0 || nNull != 0) return -1;
            return n;
        }

        
        private static List<int> ArgReadIndices(List<CodeInstruction> il, int n)
        {
            List<int> r = new List<int>();
            if (il == null) return r;
            for (int i = 0; i < il.Count; i++)
            {
                OpCode op = il[i].opcode;
                bool hit = false;
                if (n >= 0 && n <= 3)
                {
                    if (op == OpCodes.Ldarg_0 && n == 0) hit = true;
                    else if (op == OpCodes.Ldarg_1 && n == 1) hit = true;
                    else if (op == OpCodes.Ldarg_2 && n == 2) hit = true;
                    else if (op == OpCodes.Ldarg_3 && n == 3) hit = true;
                }
                if (!hit && (op == OpCodes.Ldarg || op == OpCodes.Ldarg_S))
                {
                    if (il[i].operand is int && (int)il[i].operand == n) hit = true;
                }
                if (hit) r.Add(i);
            }
            return r;
        }

        
        private static List<int> FieldReadIndices(List<CodeInstruction> il, string typeName, string fieldName)
        {
            List<int> r = new List<int>();
            if (il == null) return r;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name != fieldName) continue;
                if (!TypeMatches(fi.DeclaringType, typeName)) continue;
                r.Add(i);
            }
            return r;
        }

        /// <summary>
        /// 解析第 idx 条指令的分支目标索引。
        /// ⚠ Harmony 3.0 里分支的 operand 是 System.Reflection.Emit.Label，
        ///   目标指令把同一个 Label 放在自己的 `labels` 列表里 ⇒ 建 map 反查。
        /// </summary>
        private static int BranchTarget(List<CodeInstruction> il, int idx)
        {
            if (il == null || idx < 0 || idx >= il.Count) return -1;
            object op = il[idx].operand;
            if (!(op is Label)) return -1;
            Label want = (Label)op;
            for (int i = 0; i < il.Count; i++)
            {
                List<Label> ls = il[i].labels;
                if (ls == null) continue;
                for (int k = 0; k < ls.Count; k++)
                    if (ls[k].Equals(want)) return i;
            }
            return -1;
        }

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
                DynamicMethod dm = new DynamicMethod("g2431_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2431 跳过死扇出=" + skipped + " 放行原实现=" + passed + " 故障=" + faults + " 点击次数=" + clicks + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2431 跳过死扇出=" + skipped + " 放行原实现=" + passed + " 故障=" + faults
                 + " 点击次数=" + clicks + " 作用域深度=" + skipDepth + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "skipped=" + skipped + " passed=" + passed + " faults=" + faults
                 + " clicks=" + clicks + " targets=" + Targets().Length;
        }
    }
}
