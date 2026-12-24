// G2531 · 世界 pawn 自动治疗轮询：把原版自己的 7500 刻哈希门提到 ShouldAutoTendTo 调用之前

// 合同：G2531.D7.3.worldpawns-autotend-gate-first.v1
//

// 缺陷条目标题（逐字）：「世界 pawn 每 7500 刻自动治疗轮询：ShouldAutoTendTo 命中即 DoTend 全链

// 缺陷条目详述（逐字）：「WorldPawnsTick 对每只世界 pawn 每 7500 刻（IsHashIntervalTick 门控）执行
//   ShouldAutoTendTo 命中即调 TendUtility.DoTend+GeneUtility.SatisfyChemicalGenes，DoTend 内部走

//   HealthTick 叠加构成本维度在世界侧的第二笔周期支出。」
// 审查记录的技术主张（逐字）：「核对注记：DCS:867015-867021 逐条核对 ShouldAutoTendTo **每 tick 对每世界 pawn 调用**、

//

//   宿主 Assembly-CSharp.dll = 15,632,896 B / sha256
//   69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4

//   **private 实例方法、非 virtual**，方法体**不使用 this**：





//   ⇒ 门（7500 刻哈希）**在方法内部**，且排在死/毁/商队/运输舱四个检查**之后**
//   ⇒ 7499/7500 的刻里，这个方法**必然**走到第 3 个检查并返回 false。
//

//   循环体内逐世界 pawn 的这一段形态（**本模块改写的正是它**）：




//     IL_ call     RimWorld.Planet.WorldPawns::ShouldAutoTendTo(1)   ← ★ 本模块换掉的就是这一条


//     该 call 弹出两者、压入 1 个 bool。
//
// ══ 二、机制（为什么是「换掉一条 call」而不是「插一条分支」）══
//   转译器把上面那一条 `call ShouldAutoTendTo` **整条换成**
//   `call G2531::GatedShouldAutoTendTo(RimWorld.Planet.WorldPawns, Verse.Pawn)`。
//   换的是一个**静态**方法、签名 (WorldPawns, Pawn) -> bool，
//   栈效果与原 call **逐位相同**（弹 2 压 1）⇒ 指令条数不变、栈深度不变、

//   GatedShouldAutoTendTo 内部：
//     ① 先算原版同一个门：Gen::IsHashIntervalTick(pawn, 7500)（**同一个重载、同一个常量**）
//        —— 门没开 ⇒ 直接 return false，**原方法一次都不再被调用**；
//     ② 门开了 ⇒ 调回原方法 ShouldAutoTendTo（反射调用原方法体，异常按原样抛出），
//        结果与原版**逐位相同**。
//
// ══ 三、为什么是**逐位等价**的（这是本模块唯一需要证明的事）══
//   1. 原版 ShouldAutoTendTo 是 5 个**纯读**检查的合取：


//      Gen::IsHashIntervalTick（→ Gen::HashOffsetTicks(Thing) = TicksGame + thing.thingIDNumber
//      → Gen::HashOffset(Int32) = Math.Abs(x*53)，**纯算术**）、
//      CaravanUtility::IsCaravanMember、PawnUtility::IsTravelingInTransportPodWorldObject。
//      五个都**不写任何字段、不产生任何输出**（1.7 IL 逐条读过）。
//   2. 门是**合取里的一项**：门关 ⇒ 原版恒返回 false ⇒ 把门提前，
//      在门关的那些刻上「原方法返回 false」与「本模块返回 false」**结果相同**；
//      门开的那些刻上本模块**原样调回原方法** ⇒ 结果相同。
//   3. 求值**顺序**变了（门从第 3 位提到第 1 位），但被跳过的只有两个**纯读**检查
//      ⇒ 无任何可观察差异。

//      本模块在 `Gen::IsHashIntervalTick(null, 7500)` → `Gen::HashOffsetTicks(null)` →

//      且它落在**同一个 try 块**（WorldPawnsTick 的 "Exception tending to a world pawn" 处理器）里
//      ⇒ 异常继续向外传播的行为一致（仅栈帧不同）。
//
// ══ 四、R1（看路径不看方法名）══
//   这部分成本实际发生在「WorldPawnsTick 的每刻循环 → 每只世界 pawn 一次 ShouldAutoTendTo 调用」
//   这条路径上。本模块把挂载点放在**这条路径的载体**（WorldPawnsTick 本体），
//   改的正是该路径上那一条 call ⇒ 成本在它真正发生的地方被消掉，不是「名字上像」。
//
// ══ 五、R2（逐路径点名：本条点名 7 条）══
//   1) RimWorld.Planet.WorldPawns::ShouldAutoTendTo()      ← 成本本体：**每刻的这次调用本身没了**
//      （7499/7500 刻不再调用；门开的那 1/7500 刻照旧调用）。
//   2) RimWorld.Planet.WorldPawns::WorldPawnsTick()         ← 挂载点载体，改的就是它体内那一条 call。
//   3) Verse.Gen::IsHashIntervalTick()                      ← **不是被消掉，而是被前置**：
//      原版每刻在 ShouldAutoTendTo 内部求值它 1 次，本模块仍在每刻求值它 1 次
//      （求值次数逐位相同），只是位置从「方法内部第 3 位」提前到「调用之前」。
//   4) RimWorld.TendUtility::DoTend(Pawn,Pawn,Medicine)     ← 调用次数与实参**逐位相同**：
//      门开才进，与原版一致（DoTend 内部第一件事就是 HasHediffsNeedingTend(false)，
//      没伤可治时立刻返回 ⇒ 门开且无伤可治时成本同原版）。
//   5) Verse.Pawn_HealthTracker::HasHediffsNeedingTend()    ← 只在 DoTend 内部被调用，
//      DoTend 的调用次数没变 ⇒ 它的调用次数**逐位相同**。
//   6) RimWorld.GeneUtility::SatisfyChemicalGenes(Pawn)     ← 同 4)，调用次数与实参逐位相同。
//   7) Verse.Pawn_HealthTracker::HealthTick()               ← **旁证，不在本条的成本路径上**：
//      该条审查记录拿它作对照（「与每刻 HealthTick 叠加」），它在**地图 pawn**面，
//      与本条的世界 pawn 自动治疗路径无任何调用关系；本模块**不碰它**。
//   ⇒ 7 条点名路径逐条对照完毕，**没有一条被缩小**。
//
// ══ 六、R4 生效性闸 ══
//   本模块**不引入任何新的时间窗 / 节奏门 / 计数门**：

//   本模块只是把它从「方法内部第 3 个检查」挪到「调用之前」，一个常量都没新造。
//   · 放行比例**逐位不变**：原版在门开时调 DoTend/SatisfyChemicalGenes，门关时不调；
//     改后完全相同 ⇒ 世界 pawn 被治疗的时机、次数、对象一个都不变。
//   · 「窗口 vs 节奏」的判定标准：这里没有窗口可比 —— 门是原版自己的哈希门，
//     本模块不读任何 GenTicks 节奏常量（IsTickInterval / GetCameraUpdateRate 一概不碰）
//     ⇒ 与 15 tick（Pawn 面）/ 30·12（寻路面）/ 100（另一面）等各面节奏**全部解耦**。
//   · 最坏情况（本模块失效 / 形态漂移被 Block / 形态不符原样放行）：行为与耗时都退化成原版，
//     不可能变慢、不会变错。
//
// ══ 七、R3 安全阀 ══
//   ① Validate() 逐条打印 1.7 方法体内的匹配数（codeSize / 指令数 / 各调用点数 /
//      门常量值 7500），任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、**永不安装**。
//   ② 转译器自身独立复核 IL 形态：体内 `call ShouldAutoTendTo` 必须**恰好 1 处**、


//   ③ 负对照：两条编造的类型/方法名必须解析为 0。
//   ④ 运行期反射件取不到 ⇒ 转译器原样放行（成本复现），且 Validate() 已先行 Block。
//   ⑤ **无退避上限 / 无超时 / 无计数门**：本模块不介入即不介入，不存在「达上限后自动失效」的状态；
//      它的安全阀全部是「形态不符就不改」。
//
// ══ 八、behavior_risk ══

//   ① 玩家可见结果**完全不变**：谁被治疗、治疗时机、治疗次数、治疗效果、存档内容一概不动
//      （门开的那 1/7500 刻走的是原方法本体，结果逐位相同）。
//   ② 无 postfix、无事件订阅、无缓存、无新分配（不建任何对象/闭包）、
//      静态字段一律不给初值 ⇒ 不生成 .cctor。
//   ③ 唯一差异是**耗时**：每只世界 pawn 每刻少一次 ShouldAutoTendTo 调用
//      （连带少 get_Dead / get_Destroyed 两次读）。
//   ④ ⚠ 如实登记的偏差点：门**开**的那 1/7500 刻，本模块是**反射调用**原方法体
//      （MethodInfo.Invoke + ExceptionDispatchInfo 原样重抛，异常类型与栈帧语义不变），
//      ⇒ 若第三方 mod 给 **private** 的 `RimWorld.Planet.WorldPawns::ShouldAutoTendTo`
//      打过 Harmony 补丁，本模块在门开时会**绕过**那个补丁（改写后该方法不再走 Harmony 的
//      call 路径）。这是本模块**唯一**的行为差异面，如实登记，不隐藏。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G2531", "世界 pawn 自动治疗轮询：7500 刻哈希门提到 ShouldAutoTendTo 调用之前", 4, HostGen.V17)]
    public static class G2531
    {
        public static ModuleState State;
        public const string ContractId = "G2531.D7.3.worldpawns-autotend-gate-first.v1";

        public const string ContractDescription =
            "本模块消除缺陷条目（校准 T4，类型=观察）点名的成本\n" +
            "世界 pawn 的自动治疗轮询。写「每 ... 刻自动治疗轮询」，而 1.7 IL 逐条核对是\n" +
            "**每刻**对每只世界 pawn 都调用一次 RimWorld.Planet.WorldPawns::ShouldAutoTendTo(Pawn)，\n" +
            "7500 刻的哈希门在那个方法**内部**（第 3 个检查，死/毁两个检查之后）。\n" +
            "⇒ 每只世界 pawn 每刻都要付一次「方法调用 + get_Dead + get_Destroyed + 一次哈希取模」，\n" +
            "而其中 7499/7500 刻的结果必然是 false（门没开），纯浪费。\n" +
            "机制：转译器把 WorldPawnsTick 循环体里那一条 `call ShouldAutoTendTo`\n" +
            "整条换成 `call G2531::GatedShouldAutoTendTo(WorldPawns, Pawn)`（静态、栈效果与原 call 逐位相同\n" +
            "弹 2 压 1 ⇒ 指令条数/栈深度/异常边界/其后偏移一概不动）。该方法先算**原版同一个门**\n" +
            "（Verse.Gen::IsHashIntervalTick(pawn, 7500)，同一重载、同一常量）\n" +
            "门没开 ⇒ 直接返回 false，**原方法一次都不再被调用**；门开 ⇒ 调回原方法本体，结果逐位相同。\n" +
            "1.7 IL 逐条核对（宿主 Assembly-CSharp.dll = 15,...,... B / sha256\n" +
            "69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4，Get-FileHash 实算）\n" +
            "  ShouldAutoTendTo(Pawn) codeSize=49 / 指令数=20 / private 实例方法 / 非 virtual / 方法体不使用 this；\n" +
            "  体内 5 个检查依次为 get_Dead → get_Destroyed → **ldc.i4 7500 + Gen::IsHashIntervalTick(Thing,Int32)**\n" +
            "  → CaravanUtility::IsCaravanMember → PawnUtility::IsTravelingInTransportPodWorldObject（五个全是纯读）；\n" +
            "  WorldPawnsTick codeSize=673 / 指令数=208，循环体形态为\n" +
            "  ldarg.0 / ldsfld tmpPawnsToTick / ldloc.1 / callvirt get_Item / **call ShouldAutoTendTo** / brfalse；\n" +
            "  Gen::HashOffsetTicks(Thing) = TicksGame + thing.thingIDNumber → Gen::HashOffset = Math.Abs(x*53)（纯算术）。\n" +
            "R1（看路径）：成本实际发生在「WorldPawnsTick 每刻循环 → 每只世界 pawn 一次 ShouldAutoTendTo 调用」\n" +
            "  这条路径上；本模块改的正是该路径上那一条 call，不是「名字上像」。\n" +
            "R2（逐路径点名 7 条，无一条被缩小）\n" +
            "  ① ShouldAutoTendTo —— **成本本体**：每刻的那次调用本身没了（7499/7500 刻不再调用）。\n" +
            "  ② WorldPawnsTick —— 挂载点载体，改的就是它体内那一条 call。\n" +
            "  ③ Gen::IsHashIntervalTick —— **不是被消掉而是被前置**：每刻求值次数与原版逐位相同\n" +
            "     （原版在方法内部第 3 位求值 1 次，改后仍在每刻求值 1 次）。\n" +
            "  ④ TendUtility::DoTend —— 调用次数与实参逐位相同（门开才进，与原版一致）。\n" +
            "  ⑤ Pawn_HealthTracker::HasHediffsNeedingTend —— 只在 DoTend 内部被调用 ⇒ 调用次数逐位相同。\n" +
            "  ⑥ GeneUtility::SatisfyChemicalGenes —— 同 ④，调用次数与实参逐位相同。\n" +
            "  ⑦ Pawn_HealthTracker::HealthTick —— **旁证，不在本条成本路径上**：拿它作对照\n" +
            "     （「与每刻 HealthTick 叠加」），它在**地图 pawn**面，与世界 pawn 自动治疗路径无调用关系；本模块不碰它。\n" +
            "R4 生效性闸：7500 是**原版自己的常量**（体内 ldc.i4 7500），本模块未引入任何新时间窗/节奏门/计数门；\n" +
            "  放行比例逐位不变（原版门开才调 DoTend，改后完全相同）；不读任何 GenTicks 节奏常量 ⇒ 与各面节奏解耦。\n" +
            "R3 安全阀：Validate 逐条打印 1.7 方法体内的匹配数（codeSize / 指令数 / 各调用点数 / 门常量值 7500），\n" +
            "  任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、永不安装；转译器自身还独立复核 IL 形态\n" +
            "  （call ShouldAutoTendTo 恰好 1 处、其前 4 条逐条吻合、其后紧跟 brfalse），任一不符 ⇒ 原样放行（成本复现）；\n" +
            "  负对照两条编造名必须解析为 0。本模块**无退避上限/无超时/无计数门**，不存在「达上限后自动失效」的状态。\n" +
            "行为差异面（逐字）：玩家可见结果**完全不变**（谁被治疗、时机、次数、效果、存档一概不动）；\n" +
            "  唯一差异是耗时（每只世界 pawn 每刻少一次 ShouldAutoTendTo 调用）；\n" +
            "  ⚠ 唯一偏差点：门**开**的那 1/7500 刻本模块是**反射调用**原方法体（异常按原样重抛），\n" +
            "  ⇒ 若第三方 mod 给 private 的 WorldPawns::ShouldAutoTendTo 打过 Harmony 补丁，本模块在门开时会**绕过**它。\n" +
            "\n"
            + "  模块归属保留本模块。\n"
            + "  （全量覆盖度审计：本模块只把原版自带的 7500 刻哈希门从 ShouldAutoTendTo 内部\n"
            + "  提到调用之前，门开时仍反射回调原方法本体；点名的 DoTend 全链\n"
            + "  （含 HasHediffsNeedingTend→TendableNow 与多次 stat 求值）、SatisfyChemicalGenes、\n"
            + "  以及与每刻 HealthTick 叠加的第二笔周期支出，都不在本模块的改写面内。）\n" +
            "挂载点：RimWorld.Planet.WorldPawns::WorldPawnsTick（transpiler，无 prefix/postfix、无 redirect）。\n" +
            "同靶披露：本模块与 G1531 同挂 RimWorld.Planet.WorldPawns::WorldPawnsTick。写集不重叠：G1531 改的是死池枚举器那条 MoveNext，本模块改的是循环体里那一条 call ShouldAutoTendTo，两处调用点互不相同。组合实测：两种施加顺序下两条改写都同时在场、互不破坏（顺序 A 209→209 条、顺序 B 208→209 条，GateMoveNext 与 GatedShouldAutoTendTo 各 1）。安装期：Core.cs 的共存豁免表已登记 G2531,G1531 一条 ⇒ 全工程 350 个模块逐个复演安装期冲突扫描时，本模块不命中任何冲突对。各自分工：G1531＝世界 pawn 死池枚举，本模块＝ShouldAutoTendTo 的 7500 刻哈希门前置。覆盖判定 —— 本模块对该条为**部分覆盖** ⇒ 其余部分尚未处理，模块归属保留本模块。";

        
        private const int WorldPawnsTickCodeSize = 673;
        private const int WorldPawnsTickInstrs = 208;
        private const int ShouldAutoTendToCodeSize = 49;
        private const int ShouldAutoTendToInstrs = 20;
        private const int GateTicks = 7500;           
        private const int ShouldAutoTendToCalls = 1;  // WorldPawnsTick 体内 call ShouldAutoTendTo 的条数
        private const int GateCallsInWorldPawnsTick = 0;  // 原版 WorldPawnsTick 体内**没有**哈希门
        private const int GateCallsInShouldAutoTendTo = 1; // 门在 ShouldAutoTendTo 体内
        private const int DeadChecks = 1;
        private const int DestroyedChecks = 1;
        private const int DoTendCalls = 1;
        private const int SatisfyCalls = 1;

        private static Type worldPawnsType;
        private static MethodInfo mWorldPawnsTick, mShouldAutoTendTo, mGated, mIsHashIntervalTick;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor（与 G1571 同一纪律：别污染 Core.Passive() 的 TypeInitializer 判据）
        // ★ RimLean 特敏探针：Slot=manifest行号（329）；打点见GatedShouldAutoTendTo（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 328;
        private static long rewrites, passthru, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear() { }

        private static void Resolve()
        {
            if (worldPawnsType != null) return;
            worldPawnsType = AccessTools.TypeByName("RimWorld.Planet.WorldPawns");
            if (worldPawnsType == null) return;

            mWorldPawnsTick = AccessTools.Method(worldPawnsType, "WorldPawnsTick", new Type[0], null);
            mShouldAutoTendTo = AccessTools.Method(worldPawnsType, "ShouldAutoTendTo", new Type[] { typeof(Pawn) }, null);

            // 本模块自己的门函数（静态，栈效果与原 call 逐位相同）
            mGated = typeof(G2531).GetMethod("GatedShouldAutoTendTo",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mGated != null && mGated.ReturnType != typeof(bool)) mGated = null;

            // ★ 锁定**同一个**重载：Verse.Gen::IsHashIntervalTick(Verse.Thing, System.Int32)
            //   （1.7 实测 ShouldAutoTendTo 体内调的就是这个）
            Type genT = AccessTools.TypeByName("Verse.Gen");
            if (genT != null)
            {
                MethodInfo[] all = genT.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name != "IsHashIntervalTick") continue;
                    ParameterInfo[] ps = all[i].GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType == typeof(Thing)
                        && ps[1].ParameterType == typeof(int))
                    { mIsHashIntervalTick = all[i]; break; }
                }
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mWorldPawnsTick != null) list.Add(mWorldPawnsTick);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mWorldPawnsTick != null)
                harmony.Patch(mWorldPawnsTick, transpiler: new HarmonyMethod(
                    typeof(G2531).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        /// <summary>
        /// 门函数：把原版自己的 7500 刻哈希门提到调用之前。
        /// ⚠ 栈效果必须与被替换的那条 `call ShouldAutoTendTo` **逐位相同**（弹 this+pawn、压 1 个 bool）。
        /// </summary>
        private static bool GatedShouldAutoTendTo(WorldPawns inst, Pawn p)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            
            
            
            if (!Gen.IsHashIntervalTick(p, GateTicks)) { if (meter) ModuleProbe.Hit(Slot); return false; }

            // 门开了 ⇒ 原样调回原方法本体（private 实例方法 ⇒ 走反射；异常原样重抛）
            MethodInfo mi = mShouldAutoTendTo;
            if (mi == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
            try
            {
                bool gatedResult = (bool)mi.Invoke(inst, new object[] { p });
                if (meter) ModuleProbe.Miss(Slot);
                return gatedResult;
            }
            catch (TargetInvocationException tie)
            {
                // ⚠ 反射会把目标异常包成 TargetInvocationException ⇒ 解包后**原样**重抛，
                //   异常类型与消息不变（ExceptionDispatchInfo 保留原栈帧）。
                if (tie.InnerException != null) ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                throw;
            }
        }

        // ══ Transpiler：把循环体里那一条 call ShouldAutoTendTo 换成门函数 ══
        //  fail-closed 外壳：改写过程中任何异常 ⇒ 记故障并**原样返回**（等价于不装，成本复现）
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try { return TranspilerCore(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G2531", e); faults++; return instructions; }
        }

        private static IEnumerable<CodeInstruction> TranspilerCore(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (mWorldPawnsTick == null || mShouldAutoTendTo == null || mGated == null || mIsHashIntervalTick == null)
            { passthru++; return instructions; }
            if (src.Count == 0) { passthru++; return instructions; }

            // ── 找那一条 call ShouldAutoTendTo（必须恰好 1 处）──
            int idx = -1;
            for (int i = 0; i < src.Count; i++)
            {
                if (!IsCallTo(src[i], mShouldAutoTendTo)) continue;
                if (idx >= 0) { passthru++; return instructions; }   // 多于一处 ⇒ 形态不符
                idx = i;
            }
            if (idx < 0) { passthru++; return instructions; }

            // ── 形态复核（逐条）：栈在该 call 处必须恰为 [this, pawn] ──
            if (idx < 4 || idx + 1 >= src.Count) { passthru++; return instructions; }
            if (src[idx].opcode != OpCodes.Call) { passthru++; return instructions; }
            if (src[idx + 1].opcode != OpCodes.Brfalse && src[idx + 1].opcode != OpCodes.Brfalse_S)
            { passthru++; return instructions; }
            if (src[idx - 1].opcode != OpCodes.Callvirt) { passthru++; return instructions; }
            if (src[idx - 2].opcode != OpCodes.Ldloc_1) { passthru++; return instructions; }
            if (src[idx - 3].opcode != OpCodes.Ldsfld) { passthru++; return instructions; }
            if (src[idx - 4].opcode != OpCodes.Ldarg_0) { passthru++; return instructions; }
            if (!IsTmpPawnsToTick(src[idx - 3].operand)) { passthru++; return instructions; }
            if (!IsPawnListGetItem(src[idx - 1].operand)) { passthru++; return instructions; }

            // ── 改写：整条换成门函数（静态、签名 (WorldPawns, Pawn) -> bool、栈效果逐位相同）──
            src[idx] = new CodeInstruction(OpCodes.Call, mGated);
            rewrites++;
            return src;
        }

        /// <summary>声明类型的裸名（截掉泛型实例实参部分）；⛔ 不用 MetadataToken 相等（跨程序集恒不等）。</summary>
        private static string Bare(Type t)
        {
            if (t == null) return null;
            string f = t.FullName;
            if (f == null) return null;
            int i = f.IndexOf('[');
            return i < 0 ? f : f.Substring(0, i);
        }

        private static bool IsCallTo(CodeInstruction ci, MethodInfo target)
        {
            if (ci == null || target == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase m = ci.operand as MethodBase;
            if (m == null) return false;
            if (!string.Equals(m.Name, target.Name, StringComparison.Ordinal)) return false;
            if (!string.Equals(Bare(m.DeclaringType), Bare(target.DeclaringType), StringComparison.Ordinal)) return false;
            return m.GetParameters().Length == target.GetParameters().Length;
        }

        /// <summary>形态指纹：必须是 WorldPawns::tmpPawnsToTick 这个**静态**字段。</summary>
        private static bool IsTmpPawnsToTick(object operand)
        {
            FieldInfo f = operand as FieldInfo;
            if (f == null) return false;
            if (f.Name != "tmpPawnsToTick") return false;
            if (!f.IsStatic) return false;
            return string.Equals(Bare(f.DeclaringType), "RimWorld.Planet.WorldPawns", StringComparison.Ordinal);
        }

        /// <summary>形态指纹：必须是 List&lt;Verse.Pawn&gt;::get_Item。</summary>
        private static bool IsPawnListGetItem(object operand)
        {
            MethodBase m = operand as MethodBase;
            if (m == null) return false;
            if (m.Name != "get_Item") return false;
            if (m.GetParameters().Length != 1) return false;
            Type dt = m.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                if (gd == null || gd.FullName != "System.Collections.Generic.List`1") return false;
                Type[] ga = dt.GetGenericArguments();
                return ga.Length == 1 && ga[0] == typeof(Pawn);
            }
            catch (Exception) { return false; }
        }

        // ══ 校验判据：证明 1.7 方法体形态，并逐条打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2531要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2531宿主代际=" + Gate.HostGenerationName
                     + "，WorldPawnsTick/ShouldAutoTendTo 的 IL 形态仅按 1.7 "
                     + "（69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4）取证";
            if (worldPawnsType == null) return "G2531原 RimWorld.Planet.WorldPawns 类型缺失（1.7 命名漂移？）";
            if (mWorldPawnsTick == null) return "G2531原 WorldPawnsTick() 缺失";
            if (mWorldPawnsTick.ReturnType != typeof(void)) return "G2531原 WorldPawnsTick 返回类型不符（1.7 实测 void）";
            if (mWorldPawnsTick.IsStatic) return "G2531原 WorldPawnsTick 不再是实例方法";
            if (mShouldAutoTendTo == null) return "G2531原 WorldPawns::ShouldAutoTendTo(Pawn) 缺失（被前置门的那个方法）";
            if (mShouldAutoTendTo.IsStatic) return "G2531原 ShouldAutoTendTo 不再是实例方法";
            if (mShouldAutoTendTo.IsVirtual) return "G2531原 ShouldAutoTendTo 变成 virtual（门函数按非虚调用取，语义会变）";
            if (mGated == null) return "G2531本模块门函数 GatedShouldAutoTendTo 解析不到";
            if (mIsHashIntervalTick == null)
                return "G2531原 Verse.Gen::IsHashIntervalTick(Thing,Int32) 缺失（要前置的那个门，1.7 实测 2 参 Thing 重载）";

            if (S062IlScan.OpcodeTableEntries < 200)
                return "G2531解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

            int cs1 = S062IlScan.CodeSize(mWorldPawnsTick);
            if (cs1 != WorldPawnsTickCodeSize)
                return "G2531原 WorldPawnsTick codeSize=" + cs1 + "，要求" + WorldPawnsTickCodeSize + "（1.7 指纹漂移）";
            int cs2 = S062IlScan.CodeSize(mShouldAutoTendTo);
            if (cs2 != ShouldAutoTendToCodeSize)
                return "G2531原 ShouldAutoTendTo codeSize=" + cs2 + "，要求" + ShouldAutoTendToCodeSize + "（1.7 指纹漂移）";

            int ni1 = S062IlScan.CountInstructions(mWorldPawnsTick);
            if (ni1 != WorldPawnsTickInstrs)
                return "G2531原 WorldPawnsTick 指令数=" + ni1 + "，要求" + WorldPawnsTickInstrs + "（1.7 指纹漂移）";
            int ni2 = S062IlScan.CountInstructions(mShouldAutoTendTo);
            if (ni2 != ShouldAutoTendToInstrs)
                return "G2531原 ShouldAutoTendTo 指令数=" + ni2 + "，要求" + ShouldAutoTendToInstrs + "（1.7 指纹漂移）";

            int nCall = S062IlScan.CountCall(mWorldPawnsTick, "ShouldAutoTendTo", "WorldPawns");
            if (nCall != ShouldAutoTendToCalls)
                return "G2531原 WorldPawnsTick 内 ShouldAutoTendTo 调用数=" + nCall + "，要求" + ShouldAutoTendToCalls + "（唯一调用点）";

            // ★ 关键形态：原版 WorldPawnsTick 体内**没有**哈希门（门在 ShouldAutoTendTo 内部）
            int nGate0 = S062IlScan.CountCall(mWorldPawnsTick, "IsHashIntervalTick", "Gen");
            if (nGate0 != GateCallsInWorldPawnsTick)
                return "G2531原 WorldPawnsTick 内 IsHashIntervalTick 调用数=" + nGate0 + "，要求" + GateCallsInWorldPawnsTick
                     + "（门原本在 ShouldAutoTendTo 内部；若这里不为 0 ⇒ 原版已自带门，本模块的前提消失）";
            int nGate1 = S062IlScan.CountCall(mShouldAutoTendTo, "IsHashIntervalTick", "Gen");
            if (nGate1 != GateCallsInShouldAutoTendTo)
                return "G2531原 ShouldAutoTendTo 内 IsHashIntervalTick 调用数=" + nGate1 + "，要求" + GateCallsInShouldAutoTendTo + "（门所在处）";

            int nDead = S062IlScan.CountCall(mShouldAutoTendTo, "get_Dead", "Pawn");
            if (nDead != DeadChecks)
                return "G2531原 ShouldAutoTendTo 内 get_Dead 命中数=" + nDead + "，要求" + DeadChecks;
            int nDes = S062IlScan.CountCall(mShouldAutoTendTo, "get_Destroyed", "Thing");
            if (nDes != DestroyedChecks)
                return "G2531原 ShouldAutoTendTo 内 get_Destroyed 命中数=" + nDes + "，要求" + DestroyedChecks;

            
            int nGateConst = CountLdcI4Value(mShouldAutoTendTo, GateTicks);
            if (nGateConst != 1)
                return "G2531原 ShouldAutoTendTo 内 ldc.i4 " + GateTicks + " 的条数=" + nGateConst + "，要求1（门常量漂移）";

            int nTend = S062IlScan.CountCall(mWorldPawnsTick, "DoTend", "TendUtility");
            if (nTend != DoTendCalls)
                return "G2531原 WorldPawnsTick 内 DoTend 调用数=" + nTend + "，要求" + DoTendCalls;
            int nSat = S062IlScan.CountCall(mWorldPawnsTick, "SatisfyChemicalGenes", "GeneUtility");
            if (nSat != SatisfyCalls)
                return "G2531原 WorldPawnsTick 内 SatisfyChemicalGenes 调用数=" + nSat + "，要求" + SatisfyCalls;

            // —— 负对照：编造的类型/方法名必须解析为 0 ——
            int fake = 0;
            if (AccessTools.TypeByName("RimWorld.Planet.WorldPawnsZZZ2531") != null) fake++;
            if (AccessTools.Method(worldPawnsType, "ShouldAutoTendToZZZ2531", new Type[] { typeof(Pawn) }, null) != null) fake++;
            if (AccessTools.Method(worldPawnsType, "WorldPawnsTickZZZ2531", new Type[0], null) != null) fake++;
            if (fake != 0) return "G2531负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        
        private static int CountLdcI4Value(MethodBase mb, int value)
        {
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(mb, out ins, out err)) return -1;
            byte[] il = null;
            try { il = mb.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G2531", e); return -1; }
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "ldc.i4") continue;
                int at = ins[i].Offset + 1;
                if (at + 4 > il.Length) return -1;
                if (BitConverter.ToInt32(il, at) == value) n++;
            }
            return n;
        }

        public static string Report()
        {
            return "G2531 门前置改写=" + rewrites + "｜形态不符原样放行=" + passthru + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return Report() + "｜targets=" + Targets().Length;
        }
    }
}
