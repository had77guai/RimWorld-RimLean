// G2450 · OrderVerbForceTarget 炮塔循环：N+1 次 CurrentTargetUnderMouse（全量命中扫描 + LOS）⇒ 窗口内合并为 1 次

// 合同：G2450.D9.5.order-verb-force-target-memo.v1
//
// ══ 一、覆盖条目段（同一段成本被多条点名时逐条登记 key）══

//   「Targeter.OrderVerbForceTarget 非 pawn caster 分支对 SelectedObjects 逐个 is Building_Turret 判定…，
//     **循环体内每座炮塔各调一次 CurrentTargetUnderMouse(mustBeHittableNowIfNotMelee:true)** ——
//     该调用内部 GenUI.TargetsAtMouse **全量重建候选并做 CanHitTarget(LOS) 校验**，
//     **循环外 targetingSource 为炮塔时再调一次**；多座炮塔被选中时同一点击对同一鼠标位置
//     **重复执行 N+1 次完整命中检测加 N+1 次 LOS**，结果必然相同，循环内本可共享一次」
//   ⚠ 同一段成本**没有**被别的维度条目点名 ⇒ 覆盖条目段只有这一条 key。
//   ⚠ 本模块**只**覆盖炮塔分支的 N+1 冗余；**不**触碰「每帧多次 CTUM」那条（另有条目负责）、
//     **不**触碰附加-pawn 分支（1.7 上该分支根本没有 CTUM 调用，见下文第 3 节第 4 项）。
//
// ══ 二、R1（看路径，不看方法名）══
//   该成本**只**发生在「用右键给多座炮塔下达集火命令」这一条路径上：
//     RimWorld.MapInterface::HandleMapClicks  →  RimWorld.Targeter::ProcessInputEvents
//        → RimWorld.Targeter::OrderVerbForceTarget()


//                 → 候选全量重建 + RimWorld.ITargetingSource::CanHitTarget(candidate)
//                    → Verse.Verb::CanHitTarget → Verse.Verb::CanHitTargetFrom
//                       → Verse.Verb::TryFindShootLineFromTo → Verse.GenSight::LineOfSight（逐格 LOS）



















//     ⇒ **方法体内 `call CurrentTargetUnderMouse/1` 恰好 2 处静态调用点**（循环 1 处 + 循环外 1 处），
//       运行时按选中炮塔数展开成 N+1 次。**「N+1 次」逐字为真。**






//                          call GenCollection::FirstOrFallback/2**   ← 成本主体在这条链上

//     ▓ **全程序集 `Verse.GenUI::TargetsAtMouse` 只有 1 个调用点**（唯一调用方 = `RimWorld.Targeter::CurrentTargetUnderMouse`）
//       ⇒ 合并 CTUM 的调用次数就等于减少 TargetsAtMouse 的调用次数。
//

//   ① `RimWorld.Targeter::OrderVerbForceTarget()`                    —— **已消**（本模块唯一承载方法体）
//   ② `Verse.GenUI::TargetsAtMouse(TargetingParameters,bool,ITargetingSource)`
//                                                                       —— **已消**（N+1 次 ⇒ 1 次；该方法全程序集唯一调用点就在 CTUM 里）
//   ③ `RimWorld.Targeter::GetTargetingVerb(Pawn)`                      —— **不计入本条成本**
//        ⚠ 条目原文明写这一处「**见006**」＝ 成本归别条；且 1.7 IL 实读 `GetTargetingVerb/1` 全程序集只有


//        ⇒ 按「条目自己写明成本归别条的成员不计入本条成本」＋「点名清单瑕疵不据此销掉真实成本」
//          ⇒ 记为**点名清单归属差异**，**不据此判 A**（本条的真实成本 ①、② 照消）。
//   ④ `RimWorld.Targeter::OrderPawnForceTarget(ITargetingSource)`     —— **不计入本条成本**（同上）
//        ⚠ 事实订正：原文写「targetingSourceAdditionalPawns 分支对每个附加 pawn 调 GetTargetingVerb 后
//          各自 OrderPawnForceTarget **再各调一次 CurrentTargetUnderMouse**」—— 1.7 IL 实读该分支

//          该方法的 6 个静态调用点是 ProcessInputEvents / TargeterOnGUI / TargeterUpdate / UpdateTargetingSource
//          / OrderVerbForceTarget / OrderPawnForceTarget，其中落在 OrderVerbForceTarget 里的是
//          **炮塔分支那 2 处**，不在附加-pawn 分支。⇒ 该句不成立（**不据此销掉本条**：本条成本在炮塔分支，真实存在）。
//
// ══ 四、1.7 IL 实读读数（决定「合并」是否**逐位等价**的那几条）══







//                         且 burstCooldownTicksLeft <= 0 ⇒ `Building_TurretGun::TryStartShootSomething(false)`


//       清理 progressBarEffecter（只删自己的特效对象）；

//                         —— **TryFindNewTarget 是只读扫描**（不改世界）；




//       ⇒ **全链没有造成伤害、没有生成投射物、没有改动地图物件栅格、没有改动选择集**；
//         真正的开火发生在**下一次 tick** 的 `Building_TurretGun::Tick` 里（另一次调用，不在本次调用栈内）。
//   ▓ CTUM 真正读的东西：① `get_IsTargeting()`、② `targetingSource` / `targetParams`（Targeter 自己的字段）、
//     ③ 鼠标位置与 `Find.ColonistBar`（依赖选择集）、④ `GenUI::TargetsAtMouse`（依赖**地图物件栅格**与
//     `targetingSource.CanHitTarget`）、⑤ `targetingSourceAdditionalPawns` 及其 verb。
//     ⇒ 上面两条链**一条都不碰** ①、②、③、④、⑤ ⇒ **窗口内 N+1 次 CTUM 的输入逐位相同 ⇒ 结果逐位相同**。
//   ▓ 1.7 `RimWorld.Building_Turret` **不是** `RimWorld.ITargetingSource` 的实现者
//     （全程序集 ITargetingSource 实现者 90 个，无一个是 Building_Turret/Building_TurretGun）。
//
// ══ 五、唯一偏差点 / 行为差异面（逐字，供对照）══
//   ① **窗口内 N+1 次 CTUM 变成 1 次**：返回给 `Building_Turret::OrderAttack` 的 `LocalTargetInfo` **逐位相同**
//      （由上文逐位等价性说明保证）⇒ 每座炮塔收到的集火目标**完全一致**，与原版相同。
//   ② **窗口外的一切原样放行**：CTUM 的另外 5 个调用点（ProcessInputEvents / TargeterOnGUI / TargeterUpdate /
//      UpdateTargetingSource / OrderPawnForceTarget）**不经过本模块的窗口** ⇒ 一行代码都不改，
//      「Targeter 激活期间每帧多次 CTUM」那条（另有条目负责）**完全不受影响**。
//   ③ **唯一真正的行为差异面**：若第三方 mod 在 `Building_Turret::OrderAttack` 内部 hook 了
//      `Verse.GenUI::TargetsAtMouse`（或 `RimWorld.ITargetingSource::CanHitTarget`）并**依赖它被调用 N+1 次**
//      （例如按调用次数累计统计、每次调用注入一次副作用），它在窗口内只会看到 **1 次**。
//      ⇒ 该差异只对「在 OrderAttack 内部按调用次数做副作用」的第三方 mod 可见；
//      游戏自身**无此依赖**（全程序集 TargetsAtMouse 只有 1 个调用点，调用方就是 CTUM 自己）。
//   ④ 玩家可见行为**零变化**：瞄准环、集火目标、指令语义、存档全部不变。
//
// ══ 六、为什么本条目可以记「已修复」（不是部分覆盖）══
//   点名的 4 个成员里，本条真正主张的成本载体是 ① `OrderVerbForceTarget` 与 ② `GenUI::TargetsAtMouse`；
//   ③④ 原文自己写明归别条（见上文第 3 节）且 1.7 IL 实读它们的调用点都不在炮塔循环里
//   ⇒ 按「旁证/归别条成员不计入本条成本」的判据，本条**不存在未消的命名成本** ⇒ 可记「已修复」。
//
// ══ 七、安全阀（R3，已逐字写进合同首句）══
//   ① 窗口**只**在 `OrderVerbForceTarget` 方法体内开启（前缀开、Finalizer 关），窗口外 CTUM 一行都不改；
//   ② 记忆**按入参 bool 分槽**（炮塔分支恒为 true）⇒ 不同入参绝不串味；
//   ③ Finalizer **无条件**关闭窗口并作废记忆（原体抛异常时普通 Postfix 不执行、Finalizer 照样执行 ⇒ 不会把上一次的记忆带到下一次调用；原样回传 __exception、异常照原样抛出）；
//   ④ 任何异常 ⇒ catch 里放行（return true）⇒ 绝不吐错值、绝不吞原版；
//   ⑤ 模块未启用（Gate.CanUse == false）⇒ 前缀不开窗、后缀不记 ⇒ 与原版逐位一致；
//   ⑥ 本机制**不含任何时间窗 / 节奏门 / 计数门** ⇒ 与 1.7 的 tick/帧节奏常量**解耦**（无时间窗门控，不存在窗口小于节奏而一次不触发的情形）；
//   ⑦ 极性纪律：命中 = 写 `__result` + **return false**（跳原体、用记忆值）；
//      未命中 / 守卫 / catch **一律 return true**（原样放行、绝不吐 default 错值）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2450", "OrderVerbForceTarget 炮塔循环 N+1 次 CurrentTargetUnderMouse 合并为 1 次（窗口内记忆）", 2, HostGen.V17)]
    public static class G2450
    {
        public static ModuleState State;
        public const string ContractId = "G2450.D9.5.order-verb-force-target-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本。\n" +
            "同靶披露（同靶共存逐对核对 + 组合实测）：本模块与 G2455 同挂 RimWorld.Targeter::CurrentTargetUnderMouse(Boolean)；写集——本模块只写自有的 [ThreadStatic] inWindow/memoValid/memoArg/memoValue 与计数，G2455 只写自有的 Memo 字典与 [ThreadStatic] pendingValid/pendingKey 与计数 ⇒ 两块写集互不相交；组合实测——两者同装后该补丁目标的方法指纹 / bodyLen 前后不变，两个模块的 Validate 全部 PASS；同级前缀之间没有次序保证、先跑并 return false 的前缀会截断后续前缀 ⇒ 任何时刻只有一个前缀的 __result 生效，另一方按自己的守门放行或退化为纯放行，两种先后都不给出过期判定 ⇒ 两个改写同时在场、互不破坏，判「A 可共存」，该同靶对的共存判定已全覆盖；分工——本模块负责窗口内的记忆槽（窗口由 OrderVerbForceTarget 开合），G2455 负责带 tick 与鼠标位键的记忆字典；本模块的条目终态沿用既有判定，本次披露只追加同靶证据与共存结论。\n" +
            "点名清单中「OrderVerbForceTarget 炮塔分支**循环体内每座炮塔各调一次 CurrentTargetUnderMouse**，\n" +
            "  该调用内部 GenUI.TargetsAtMouse 全量重建候选并做 CanHitTarget(LOS) 校验，\n" +
            "  **循环外 targetingSource 为炮塔时再调一次** ⇒ 选中 N 座炮塔就是 N+1 次全量命中扫描 + N+1 次 LOS，\n" +
            "  结果必然相同，循环内本可共享一次」这一段成本。\n" +
            "1.7 IL 实读钉死：RimWorld.Targeter::OrderVerbForceTarget（insns=94）方法体内\n" +
            "  `call CurrentTargetUnderMouse/1` 恰好 **2 处静态调用点**（IL 循环内 + IL 循环外），\n" +
            "  运行时按选中炮塔数展开成 N+1 次；CurrentTargetUnderMouse 内部\n" +
            "  调 Verse.GenUI::TargetsAtMouse —— 该方法**全程序集只有这 1 个调用点**。\n" +
            "机制：在 OrderVerbForceTarget 的方法体窗口内，把 CTUM 的结果按入参 bool 记忆一次，\n" +
            "  窗口内后续同入参的 CTUM 直接复用（写 __result + return false ⇒ 跳原体）。\n" +
            "等价性由 1.7 IL 三条读数保证：① 窗口内两次 CTUM 之间原版只做循环推进与 Building_Turret::OrderAttack；\n" +
            "  ② Building_TurretGun::OrderAttack（insns=86）全链只写炮塔自己的字段 / 发 UI 提示消息；\n" +
            "  ③ 其调用的 Building_TurretGun::TryStartShootSomething（insns=101）全链只写 currentTargetInt /\n" +
            "  burstWarmupTicksLeft / 播音效，**不开火、不生成投射物、不改地图物件栅格、不改选择集**\n" +
            "  ⇒ CTUM 读的那五样东西（IsTargeting / targetingSource / targetParams / 鼠标与殖民者栏 /\n" +
            "  TargetsAtMouse 的地图候选栅格与附加 pawn 列表）**一条都没被碰** ⇒ N+1 次输入逐位相同 ⇒ 结果逐位相同。\n" +
            "安全阀：① 窗口只在 OrderVerbForceTarget 方法体内（前缀开、Finalizer 关），窗口外 CTUM 一行都不改；\n" +
            "  ② 记忆按入参 bool 分槽，不同入参绝不串味；③ Finalizer 无条件关窗并作废记忆（原体抛异常时普通 Postfix 不执行、Finalizer 照样执行；原样回传 __exception）；\n" +
            "  ④ 任何异常 ⇒ 一律 return true 原样放行，绝不吐 default 错值；\n" +
            "  ⑤ 模块未启用 ⇒ 前缀不开窗、后缀不记 ⇒ 与原版逐位一致；\n" +
            "  ⑥ 本机制不含时间窗/节奏门/计数门 ⇒ 与 1.7 节奏常量解耦（R4 不适用）。\n" +
            "\n" +
            "⚠ 覆盖边界：① 本模块**只**覆盖炮塔分支的 N+1 冗余；CTUM 的另外 5 个调用点（每帧多次 CTUM 那条）\n" +
            "   归别条，本模块**完全不动**；② 点名的 GetTargetingVerb / OrderPawnForceTarget 归别条\n" +
            "   （原文标注「见006」），1.7 IL 实读其调用点不在炮塔循环里 ⇒ 不计入本条成本。\n" +
            "行为差异面：① 窗口内 N+1 次 CTUM 变成 1 次，但返回给每座炮塔的 LocalTargetInfo 逐位相同\n" +
            "   ⇒ 集火目标、瞄准环、指令语义、存档全部不变；② 唯一可见差异：第三方 mod 若在\n" +
            "   Building_Turret::OrderAttack 内部 hook GenUI::TargetsAtMouse（或 ITargetingSource::CanHitTarget）\n" +
            "   并**依赖它被调用 N+1 次**（按调用次数累计副作用），窗口内它只会看到 1 次。\n" +
            "补丁目标：RimWorld.Targeter::OrderVerbForceTarget（前缀开窗 + Finalizer 关窗）与\n" +
            "      RimWorld.Targeter::CurrentTargetUnderMouse（前缀命中写 __result + return false；后缀记一次）。\n" +
            "      ⚠ 本模块用 public static Install(Harmony) 逐靶手工挂（两个靶两种补丁形状，\n" +
            "        不能用类级 TargetMethods —— Harmony 会把容器内全部补丁方法套到每一个靶上）。";

        /// <summary>ModuleProbe 的 ManifestRow 用 nameof(G2450.Bind) 锚它，缺了整个 dll 编不出来。</summary>
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（348）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 345;

        // ── 反射解析（静态成员一律不给初值 ⇒ 不生成 .cctor）──
        private static Type tTargeter;
        private static MethodBase mOrderVerbForceTarget, mCurrentTargetUnderMouse;
        private static bool resolved;

        // ── 窗口状态（[ThreadStatic]：RimWorld 游戏逻辑单线程，但改写语义不应依赖这一假设）──
        [ThreadStatic] private static bool inWindow;
        [ThreadStatic] private static bool memoValid;
        [ThreadStatic] private static bool memoArg;
        [ThreadStatic] private static LocalTargetInfo memoValue;

        // ── 计数（不给初值）──
        private static long windowOpens, memoHits, memoMisses, faults;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (mOrderVerbForceTarget != null) list.Add(mOrderVerbForceTarget);
            if (mCurrentTargetUnderMouse != null) list.Add(mCurrentTargetUnderMouse);
            return list.ToArray();
        }

        /// <summary>
        /// 两个靶两种补丁形状 ⇒ 逐靶手工挂。
        /// ⚠ 不用类级 [HarmonyTargetMethods]：Harmony 会把容器内**全部**补丁方法套到**每一个**靶上。
        
        /// </summary>
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mOrderVerbForceTarget != null)
                harmony.Patch(mOrderVerbForceTarget,
                    prefix: new HarmonyMethod(typeof(G2450).GetMethod(
                        nameof(PrefixOrderVerbForceTarget),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G2450).GetMethod(
                        nameof(FinalizerOrderVerbForceTarget),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mCurrentTargetUnderMouse != null)
                harmony.Patch(mCurrentTargetUnderMouse,
                    prefix: new HarmonyMethod(typeof(G2450).GetMethod(
                        nameof(PrefixCurrentTargetUnderMouse),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2450).GetMethod(
                        nameof(PostfixCurrentTargetUnderMouse),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tTargeter = AccessTools.TypeByName("RimWorld.Targeter");
                if (tTargeter == null) return;
                mOrderVerbForceTarget = AccessTools.Method(tTargeter, "OrderVerbForceTarget", new Type[0], null);
                // ⚠ CurrentTargetUnderMouse 是**私有**方法且带 1 个 bool 参数；
                
                mCurrentTargetUnderMouse = AccessTools.Method(tTargeter, "CurrentTargetUnderMouse",
                                        new Type[] { typeof(bool) }, null);
            }
            catch (Exception)
            {
                mOrderVerbForceTarget = null; mCurrentTargetUnderMouse = null;
            }
        }

        // ── 靶①：RimWorld.Targeter::OrderVerbForceTarget（窗口）────────────────

        /// <summary>开窗口：窗口内 CTUM 才可能被记忆；窗口外原样放行。</summary>
        [HarmonyPrefix]
        private static void PrefixOrderVerbForceTarget()
        {
            if (!Gate.CanUse(State)) { inWindow = false; memoValid = false; return; }
            inWindow = true;
            memoValid = false;
            windowOpens++;
        }

        /// <summary>
        /// 关窗口并作废记忆。只在 Finalizer 里关、不用 Postfix：
        
        /// ⇒ 原体抛异常时普通 Postfix 不执行（旧实现窗口永久残留、memoValid 保留，作用域外同参 CTUM 返回陈旧值），
        ///   Finalizer 在成功与失败路径各恰好执行一次 ⇒ 异常路径同样关窗作废、记忆不带到下一次调用。
        /// 原样回传 __exception ⇒ 异常照原样抛出，绝不吞异常。
        /// </summary>
        [HarmonyFinalizer]
        private static Exception FinalizerOrderVerbForceTarget(Exception __exception)
        {
            try
            {
                inWindow = false;
                memoValid = false;
            }
            catch (Exception) { faults++; }
            return __exception;
        }

        // ── 靶②：RimWorld.Targeter::CurrentTargetUnderMouse（记忆）────────────

        /// <summary>
        /// 命中（窗口内 + 入参相同 + 已有记忆）⇒ 写 __result 并 return false ⇒ 跳原体、用记忆值。
        /// 未命中 / 守卫 / 异常 ⇒ **一律 return true**（原样放行，绝不吐 default 错值）。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixCurrentTargetUnderMouse(bool __0, ref LocalTargetInfo __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!inWindow) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!memoValid || memoArg != __0) { if (meter) ModuleProbe.Miss(Slot); memoMisses++; return true; }
                __result = memoValue;
                if (meter) ModuleProbe.Hit(Slot);
                memoHits++;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        /// <summary>记一次（原体跑完后才有结果）。前缀命中跳过原体时记忆已有效 ⇒ 不会覆写。</summary>
        [HarmonyPostfix]
        private static void PostfixCurrentTargetUnderMouse(bool __0, ref LocalTargetInfo __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!inWindow) return;
            try
            {
                if (memoValid) return;
                memoValue = __result;
                memoArg = __0;
                memoValid = true;
            }
            catch (Exception) { faults++; }
        }

        // ── 锚点断言 ─────────────────────────────────────────────────────────
        
        private const int OrderVerbForceTargetInsns = 94;
        private const int CurrentTargetUnderMouseInsns = 132;
        private const int CtumCallSitesInOrder = 2;   // OrderVerbForceTarget 内 call CurrentTargetUnderMouse/1 的静态调用点数
        private const int TargetsAtMouseInCtum = 1;  // CTUM 内 call GenUI::TargetsAtMouse/3 的调用点数
        private const int GetTargetingVerbSites = 2;  // 全程序集 GetTargetingVerb/1 的调用点数（OrderVerbForceTarget + CTUM）

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2450要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2450宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tTargeter == null) return "G2450原 RimWorld.Targeter 类型解析不到";
            if (mOrderVerbForceTarget == null) return "G2450原 RimWorld.Targeter::OrderVerbForceTarget 解析不到";
            if (mCurrentTargetUnderMouse == null) return "G2450原 RimWorld.Targeter::CurrentTargetUnderMouse 解析不到";

            // 锚点①：靶形态
            if (mOrderVerbForceTarget.IsStatic) return "G2450锚点①失败：OrderVerbForceTarget 不再是实例方法";
            if (mCurrentTargetUnderMouse.IsStatic) return "G2450锚点①失败：CurrentTargetUnderMouse 不再是实例方法";
            if (mCurrentTargetUnderMouse.GetParameters().Length != 1)
                return "G2450锚点①失败：CurrentTargetUnderMouse 参数数=" + mCurrentTargetUnderMouse.GetParameters().Length + "，要求 1";
            if (mCurrentTargetUnderMouse.GetParameters()[0].ParameterType != typeof(bool))
                return "G2450锚点①失败：CurrentTargetUnderMouse 第 1 参数类型变了";
            MethodInfo ctu = mCurrentTargetUnderMouse as MethodInfo;
            if (ctu == null) return "G2450锚点①失败：CurrentTargetUnderMouse 不是 MethodInfo";
            if (ctu.ReturnType != typeof(LocalTargetInfo))
                return "G2450锚点①失败：CurrentTargetUnderMouse 返回值类型变成 " + ctu.ReturnType.FullName;
            if (mOrderVerbForceTarget.Module == null || mOrderVerbForceTarget.Module.Name != "Assembly-CSharp.dll")
                return "G2450锚点①失败：靶①所属模块是 " + (mOrderVerbForceTarget.Module == null ? "(null)" : mOrderVerbForceTarget.Module.Name);
            if (mCurrentTargetUnderMouse.Module == null || mCurrentTargetUnderMouse.Module.Name != "Assembly-CSharp.dll")
                return "G2450锚点①失败：靶②所属模块是 " + (mCurrentTargetUnderMouse.Module == null ? "(null)" : mCurrentTargetUnderMouse.Module.Name);

            // 锚点②：方法体指令数指纹
            int n1 = InsnCount(mOrderVerbForceTarget);
            if (n1 != OrderVerbForceTargetInsns)
                return "G2450锚点②失败：OrderVerbForceTarget 指令数=" + n1 + "，要求 " + OrderVerbForceTargetInsns;
            int n2 = InsnCount(mCurrentTargetUnderMouse);
            if (n2 != CurrentTargetUnderMouseInsns)
                return "G2450锚点②失败：CurrentTargetUnderMouse 指令数=" + n2 + "，要求 " + CurrentTargetUnderMouseInsns;

            // 锚点③：**恰好 2 处** CTUM 调用点（N+1 结构）与 **恰好 1 处** TargetsAtMouse（成本主体）
            int nCtum = CountCall(mOrderVerbForceTarget, "RimWorld.Targeter", "CurrentTargetUnderMouse", 1);
            if (nCtum != CtumCallSitesInOrder)
                return "G2450锚点③失败：OrderVerbForceTarget 内 CurrentTargetUnderMouse 调用数=" + nCtum + "，要求 " + CtumCallSitesInOrder + "（循环内 1 + 循环外 1 = N+1 结构）";
            int nTam = CountCall(mCurrentTargetUnderMouse, "Verse.GenUI", "TargetsAtMouse", 3);
            if (nTam != TargetsAtMouseInCtum)
                return "G2450锚点③失败：CurrentTargetUnderMouse 内 GenUI::TargetsAtMouse 调用数=" + nTam + "，要求 " + TargetsAtMouseInCtum;

            // 锚点④：归别条成员的调用点数（GetTargetingVerb 全程序集 2 处，且都不在炮塔循环里）
            int nGtv = CountCall(mOrderVerbForceTarget, "RimWorld.Targeter", "GetTargetingVerb", 1);
            if (nGtv != 1)
                return "G2450锚点④失败：OrderVerbForceTarget 内 GetTargetingVerb 调用数=" + nGtv + "，要求 1（该调用在 pawn-caster 分支，不在炮塔循环里）";

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.TargeterZZZ2450") != null)
                return "G2450负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(tTargeter, "OrderVerbForceTargetZZZ2450", new Type[0], null) != null)
                return "G2450负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(tTargeter, "CurrentTargetUnderMouseZZZ2450", new Type[] { typeof(bool) }, null) != null)
                return "G2450负对照失败：编造方法名竟然解析到了（判据空转）";

            // 锚点⑤：关窗必须挂在 Finalizer 上（类别6：普通 Postfix 在原体异常时不执行 ⇒ 窗口残留、同参 CTUM 返回陈旧值）
            MethodInfo fin = typeof(G2450).GetMethod(nameof(FinalizerOrderVerbForceTarget),
                                BindingFlags.Static | BindingFlags.NonPublic);
            if (fin == null || fin.ReturnType != typeof(Exception))
                return "G2450锚点⑤失败：关窗 Finalizer 不存在或返回类型不是 Exception（原体异常时窗口关不上）";
            ParameterInfo[] fp = fin.GetParameters();
            if (fp.Length != 1 || fp[0].ParameterType != typeof(Exception) || fp[0].Name != "__exception")
                return "G2450锚点⑤失败：Finalizer 形参不是单个 Exception __exception";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────────────
        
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

        /// <summary>声明类型匹配。⚠ 泛型实例的 FullName 带类型实参 ⇒ 必须走 GetGenericTypeDefinition。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2450_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2450 windows=" + windowOpens + " hits=" + memoHits + " misses=" + memoMisses + " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2450 窗口开启=" + windowOpens + "  记忆命中=" + memoHits + "  记忆未命中=" + memoMisses +
                   "  故障=" + faults + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "windows=" + windowOpens + " hits=" + memoHits + " misses=" + memoMisses +
                   " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
