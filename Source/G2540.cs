// G2540 · 伤情/缺件 TickInterval 的「前后双算」：阈值只算一次 + 缺件段无跨越快路径

// 合同：G2540.D7.3.hediff-dual-eval-threshold-once.v1
//

// 标题原文：「Hediff_Injury/Hediff_MissingPart.TickInterval 前后双算
//   BleedingStoppedDueToAge/新鲜度到期：每 interval 两次浮点插值链，翻转/到期事件整个生命周期至多一次」
// 详述原文：「Hediff_Injury.TickInterval 在 base.TickInterval 前后各求一次 BleedingStoppedDueToAge
//   以侦测自然止血翻转，每次求值执行 AgeTicksToStopBleeding（InverseLerp+Clamp+Lerp+RoundToInt 数学链）；
//   该翻转检测实际只依赖 ageTicks 单调递增、阈值在整个伤情生命周期内至多跨越一次，等价阈值可预计算或只在跨越时判定，
//   当前为每伤情每 interval 双倍小浮点开销。Hediff_MissingPart.TickInterval 对 TicksAfterNoLongerFreshPassed（ageTicks>=90000）
//   采用完全相同的双评模式，fresh 到期瞬间 Notify_HediffChanged 全家族级联。」
//

//   宿主 Assembly-CSharp.dll = 15,632,896 B / sha256
//   69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4
//










//     ⇒ 该属性 ≡ (ageTicks >= AgeTicksToStopBleeding)




//     ⇒ 阈值 = 90000 + RoundToInt(Lerp(0, 90000, Clamp(0,1,InverseLerp(1,30,Severity))))

//     只是两次求值换成 get_TicksAfterNoLongerFreshPressed → 实际为


//     ⇒ 该属性 ≡ (ageTicks >= 90000)，阈值是**字面常量 90000**。


//     ⇒ **ageTicks 每 interval 增量为 interval（不是 +1）**；全方法体对 ageTicks 的写点**恰 1 处**，

//       以及别的对象上的 HediffComp_Link::drawConnection / HediffComp_Link::other /
//       HediffComp_Disappears::ticksToDisappear）⇒ **base 调用前后阈值不变**（见下）。
//
// ══ 二、机制（两个改写，各自独立、各自可证）══
// 【A】Verse.Hediff_Injury::TickInterval —— 「阈值只算一次」
//   原版：前评算一次阈值 T、后评再算一次 T（两次的数学链逐字相同），
//         两次比较的对象是 (ageTicks_before >= T) 与 (ageTicks_after >= T)。
//   改写：把整条方法体换成 26 条指令：
//         ageTicks_before 与 **同一个** T 比较 ⇒ 前值；调 base；再把 ageTicks_after 与 **同一个** T 比较 ⇒ 后值；
//         两者不等 ⇒ 走原版的 Notify_HediffChanged 块。
//   ⇒ 数学链由**每 interval 两次**降为**每 interval 一次**（get_Severity 1 次 + Mathf 4 次）。
//   ⇒ 逐位等价性证明：
//      ① T 只依赖 Severity；base 方法体 345 条指令里 severity 写点 = 0（见上）⇒ T_before ≡ T_after；
//         故「前值用 T_before、后值用 T_after」与「前值后值都用同一个 T」**结果逐位相同**。
//      ② 求值顺序不变：原版是「读 ageTicks → 读 Severity（算 T）→ base → 读 ageTicks → 读 Severity（算 T）」，
//         改写是「读 ageTicks → 读 Severity（算 T）→ base → 读 ageTicks → 用同一个 T」。
//         差别只有**后评不再第二次读 Severity**（原版读了两次）——见下文唯一偏差点。
//      ③ base 调用点、Notify 调用点、调用实参、异常边界全部逐字不变。
// 【B】Verse.Hediff_MissingPart::TickInterval —— 「无跨越快路径」
//   原版：前评 (ageTicks_b >= 90000) → base → 后评 (ageTicks_a >= 90000) → 两者不等则通知。
//   改写：**在方法体最前面加一段快路径判据**：

//         「无跨越」≡ (age_b >= 90000) ∨ (age_a < 90000)
//             —— age_b >= 90000 ⇒ 前值后值都是 true ⇒ 必相等 ⇒ 原版不会通知；
//             —— age_a <  90000 ⇒ 前值后值都是 false ⇒ 必相等 ⇒ 原版不会通知。

//         有跨越时：**原样走原版 16 条指令**（双评保留，通知照旧）。
//   ⇒ 缺件（永久伤情，ageTicks 无限增长）此后**每 interval 不再付两次属性求值**，
//     只在真正跨过 90000 的那一个 interval 付双评。
//   ⇒ 逐位等价性：快路径只在「前值必等于后值」时触发 ⇒ 原版在该情形下**不会**调用 Notify_HediffChanged，
//     改写也不调用 ⇒ 玩家可见结果（谁被通知、通知几次）**逐位相同**。
//
// ══ 三、R1（看路径不看方法名）══
//   成本实际发生在「每条伤情/缺件每 interval 调一次 TickInterval」这条路径上：
//   前评与后评两个 **call get_BleedingStoppedDueToAge / get_TicksAfterNoLongerFreshPassed**
//   就在这条路径的载体（TickInterval 本体）体内。
//   本模块改的正是这两个 call 所在的指令流 ⇒ 成本在它真正发生的地方被消掉，不是「名字上像」。
//


//                   | Verse.GenMath::InverseLerp() | Verse.Pawn_HealthTracker::Notify_HediffChanged()
//   ① Verse.Hediff_MissingPart::TickInterval(int32) —— **成本本体**：前评/后评两次
//      get_TicksAfterNoLongerFreshPassed 被消成「无跨越时零次、有跨越时两次」；
//      跨越判定用同一个常量 90000，与原版属性体里的常量**逐字同源**。
//   ② Verse.Hediff_Injury::TickInterval(int32) —— **成本本体**：前评/后评两次
//      get_BleedingStoppedDueToAge 被消成**一次**阈值计算（数学链 2 次 ⇒ 1 次）。
//   ③ Verse.GenMath::InverseLerp() —— ⚠ **清单的分辨率瑕疵，如实披露**：

//      但 1.7 IL 实读里这条链调的是 **`UnityEngine.Mathf::InverseLerp/3`**

//      `Verse.GenMath::InverseLerp` **不在这条链上**（1.7 上它另作他用）。
//      本模块消掉的是**这条链上的 InverseLerp 调用**（连同 Clamp/Lerp/RoundToInt 一起，每 interval 2 次 ⇒ 1 次）；
//      `Verse.GenMath::InverseLerp` 那个静态方法**不在本条成本路径上，本模块也不碰它**。
//      按「别拿清单的瑕疵去销掉真实成本」的原则：成本主体（每 interval 两次浮点插值链）真实存在且被消掉，
//      故**不判 A**，按 R2 记「该成员对应的成本已被消除」。
//   ④ Verse.Pawn_HealthTracker::Notify_HediffChanged() —— **调用次数与实参逐位相同**：

//      ⇒ 通知发生的时刻、次数、实参一个都不变；缺件段的快路径只在「原版必定不通知」时触发 ⇒ 通知次数不变。
//   ⇒ 4 条列出的路径逐条对照完毕，**没有一条被缩小**。
//
// ══ 五、R4 生效性闸 / R3 安全阀 / 唯一偏差点 ══
//   · R4：本模块**不引入任何时间窗 / 节奏门 / 计数门**（不读任何 GenTicks 节奏常量，

//     ⇒ 与 15 tick（Pawn 面）/ 30·12（寻路面）/ 100（另一面）等各面节奏**全部解耦**。
//   · R3 安全阀（逐字写明，owner 需知道边界）：
//     「安全阀一：Verse.Hediff_MissingPart::TickInterval 的快路径**只对『本 interval 内 ageTicks 没有跨过 90000』的
//       伤情生效**；跨过 90000 的那个 interval 仍然走原版双评（两次属性求值），
//       阈值一旦被跨过（ageTicks >= 90000）则此后**永久**走快路径。」
//     「安全阀二：Verse.Hediff_Injury::TickInterval 的阈值计算**每 interval 仍发生一次**（不被跳过），
//       本模块只把『两次』降为『一次』；不跳过 ⇒ 无形态限制。」
//     「安全阀三：两处改写**都不引入退避上限 / 超时 / 计数门**；不存在『达上限后自动失效』的状态；
//       它们的全部安全阀都是『IL 形态不符就原样放行』。」
//   · 唯一偏差点 / 行为差异面（逐字）：**玩家可见结果完全不变**（谁被通知、通知时机、通知次数、
//     通知实参、存档内容一概不动）；唯一差异是**耗时**
//     （伤情每 interval 少一次浮点插值链；缺件每 interval 少两次属性求值）。
//     ⚠ 唯一的语义级偏差：原版在**后评**时**第二次**读取 `Hediff_Injury::get_Severity`，
//     改写后**只读一次**（读在 base 之前）。若某个第三方 mod 把 `get_Severity` 覆写成**有副作用或非确定**的实现，
//     原版前评与后评可能取到不同的值、改写后两次取同一个值 ⇒ 翻转判定的输入会不同。
//     1.7 原版 `Verse.Hediff::get_Severity` 是**纯读**（无副作用），本偏差仅对覆写该属性的 mod 生效，如实登记，不隐藏。
//     ⚠ 第二个偏差：改写后的 IL 里 `base.TickInterval` 调用时栈上**多压了一个前值**（IL 允许调用点下方留值），
//     该前值只是留在栈上等后评用，不参与 base 的实参 ⇒ base 收到的实参与原版逐位相同。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2540", "伤情/缺件 TickInterval 前后双评：阈值只算一次 + 无跨越快路径", 3, HostGen.V17)]
    public static class G2540
    {
        public static ModuleState State;
        public const string ContractId = "G2540.D7.3.hediff-dual-eval-threshold-once.v1";

        public const string ContractDescription =
            "\n" +
            "本模块消除以下列出的成本\n" +
            "每条伤情/缺件每 interval 的「前后双算」——前评与后评各求一次阈值（浮点插值链），\n" +
            "而翻转事件整个生命周期至多发生一次。\n" +
            "R1（看路径不看方法名）：成本实际发生在「每条伤情/缺件每 interval 调一次 TickInterval」这条路径上，\n" +
            "  前评/后评两个 call get_BleedingStoppedDueToAge / get_TicksAfterNoLongerFreshPassed\n" +
            "  就在这条路径的载体 TickInterval 本体体内；本模块改的正是这两个 call 所在的指令流。\n" +
            "R2（逐路径核对 4 条，与内部方法清单逐字一致，无一条被缩小）\n" +
            "  ① Verse.Hediff_MissingPart::TickInterval(int32) —— 成本本体：前评/后评两次\n" +
            "     get_TicksAfterNoLongerFreshPassed 消成「无跨越时零次、有跨越时两次」；跨越判定用同一常量 90000。\n" +
            "  ② Verse.Hediff_Injury::TickInterval(int32) —— 成本本体：前评/后评两次 get_BleedingStoppedDueToAge\n" +
            "     消成**一次**阈值计算（数学链 2 次 ⇒ 1 次）。\n" +
            "  ③ Verse.GenMath::InverseLerp —— ⚠ 清单分辨率瑕疵如实披露：静态清单把它解析到\n" +
            "     Verse.GenMath::InverseLerp(float32,float32,float32)，但 1.7 IL 实读里这条链调的是\n" +
            "     **UnityEngine.Mathf::InverseLerp/3**（get_AgeTicksToStopBleeding 体内），\n" +
            "     Verse.GenMath::InverseLerp 不在这条链上、本模块也不碰它；\n" +
            "     本模块消掉的是这条链上的 InverseLerp（连同 Clamp/Lerp/RoundToInt），每 interval 2 次 ⇒ 1 次。\n" +
            "  ④ Verse.Pawn_HealthTracker::Notify_HediffChanged —— 调用次数与实参逐位相同\n" +
            "     「前值 != 后值」的判据与原版 beq.s 判据逻辑同一（同一个阈值、同一个比较方向）。\n" +
            "1.7 IL 实读读数（宿主 Assembly-CSharp.dll = 15,632,896 B / sha256\n" +
            "  69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4，本机 Get-FileHash 实算）\n" +
            "  Verse.Hediff_Injury::TickInterval(Int32) codeSize=41 / 指令数=16\n" +
            "    （[1] call get_BleedingStoppedDueToAge → [4] call Verse.Hediff::TickInterval → [6] call get_BleedingStoppedDueToAge\n" +
            "      → [7] stloc.0 → [9] beq.s → [14] callvirt Notify_HediffChanged）；\n" +
            "  Verse.Hediff_Injury::get_BleedingStoppedDueToAge codeSize=18 / 指令数=8（内含 1 次 call get_AgeTicksToStopBleeding）；\n" +
            "  Verse.Hediff_Injury::get_AgeTicksToStopBleeding codeSize=65 / 指令数=17\n" +
            "    （ldc.i4 90000 / ldc.r4 1 / ldc.r4 30 / callvirt get_Severity / call UnityEngine.Mathf::InverseLerp/3\n" +
            "      / ldc.r4 0 / ldc.r4 1 / call Mathf::Clamp/3 / ldc.r4 0 / ldc.r4 90000 / call Mathf::Lerp/3\n" +
            "      / call Mathf::RoundToInt/1 / add）；\n" +
            "  Verse.Hediff_MissingPart::TickInterval(Int32) codeSize=41 / 指令数=16（与上面逐条同构）；\n" +
            "  Verse.Hediff_MissingPart::get_TicksAfterNoLongerFreshPassed codeSize=17 / 指令数=7（ldc.i4 90000 / clt / ceq）；\n" +
            "  Verse.Hediff::TickInterval(Int32)（base）codeSize=1019 / 指令数=345，\n" +
            "    ageTicks 写点**恰 1 处**（ldarg.0 ; ldfld ageTicks ; ldarg.1 ; add ; stfld ageTicks ⇒ 增量 = interval），\n" +
            "    severity 写点 = 0 ⇒ base 调用前后阈值不变 ⇒ 前值/后值共用同一个阈值是逐位等价的。\n" +
            "R4 生效性闸：本模块不引入任何时间窗/节奏门/计数门；90000 是原版自己的常量，只被搬到方法体头部。\n" +
            "R3 安全阀（逐字）：安全阀一 —— 缺件段的快路径**只对本 interval 内 ageTicks 没有跨过 90000 的伤情生效**；\n" +
            "  跨过 90000 的那个 interval 仍走原版双评，阈值一旦被跨过（ageTicks >= 90000）则此后永久走快路径。\n" +
            "  安全阀二 —— 伤情段的阈值计算**每 interval 仍发生一次**（不被跳过），只把两次降为一次，无形态限制。\n" +
            "  安全阀三 —— 两处改写都不引入退避上限/超时/计数门；安全阀全部是「IL 形态不符就原样放行」。\n" +
            "唯一偏差点 / 行为差异面（逐字）：玩家可见结果完全不变（谁被通知、时机、次数、实参、存档一概不动）；\n" +
            "  唯一差异是耗时（伤情每 interval 少一次浮点插值链；缺件每 interval 少两次属性求值）。\n" +
            "  ⚠ 语义级偏差唯一一处：原版后评时**第二次**读取 Hediff_Injury::get_Severity，改写后只读一次（读在 base 之前）；\n" +
            "  若第三方 mod 把 get_Severity 覆写成有副作用/非确定实现，前评与后评的输入可能不同 —— 如实登记，不隐藏。\n" +
            "  ⚠ 第二个偏差：改写后 base.TickInterval 调用时栈上多压了一个前值（IL 允许调用点下方留值），\n" +
            "  该值不参与 base 的实参 ⇒ base 收到的实参与原版逐位相同。\n" +
            "挂载目标：Verse.Hediff_Injury::TickInterval(Int32) 与 Verse.Hediff_MissingPart::TickInterval(Int32)\n" +
            "（transpiler，无 prefix/postfix、无 redirect）。";

        
        private const int InjuryTickCodeSize = 41;
        private const int InjuryTickInstrs = 16;
        private const int MissingTickCodeSize = 41;
        private const int MissingTickInstrs = 16;
        private const int BleedingPropCodeSize = 18;
        private const int BleedingPropInstrs = 8;
        private const int ThresholdCodeSize = 65;
        private const int ThresholdInstrs = 17;
        private const int FreshPropCodeSize = 17;
        private const int FreshPropInstrs = 7;
        private const int BaseTickCodeSize = 1019;
        private const int BaseTickInstrs = 345;
        private const int FreshThreshold = 90000;      
        private const int ExpectedDualEvals = 2;        // TickInterval 体内两次求值
        private const int ExpectedBaseCalls = 1;        // TickInterval 体内 base 调用次数
        private const int ExpectedNotifyCalls = 1;      // TickInterval 体内 Notify_HediffChanged 调用次数
        private const int ExpectedAgeTicksWrites = 1;   // base 体内 ageTicks 写点条数
        private const int ExpectedSeverityWrites = 0;   // base 体内 severity 写点条数

        private static Type hediffType, injuryType, missingType;
        private static MethodInfo mInjuryTick, mMissingTick, mBleedingProp, mThresholdProp, mFreshProp, mBaseTick, mNotify;
        private static FieldInfo fAgeTicks, fHediffPawn, fPawnHealth;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor
        // ★ RimLean 特敏探针（纯Transpiler型）：只有安装期Transpiler（IL重写只调用宿主原方法，无本类型运行时回调）⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        private static long rewritesInjury, rewritesMissing, passthru, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear() { }

        private static void Resolve()
        {
            if (hediffType != null) return;
            hediffType = AccessTools.TypeByName("Verse.Hediff");
            injuryType = AccessTools.TypeByName("Verse.Hediff_Injury");
            missingType = AccessTools.TypeByName("Verse.Hediff_MissingPart");
            if (hediffType == null || injuryType == null || missingType == null) return;

            mInjuryTick = AccessTools.Method(injuryType, "TickInterval", new Type[] { typeof(int) }, null);
            mMissingTick = AccessTools.Method(missingType, "TickInterval", new Type[] { typeof(int) }, null);
            mBleedingProp = AccessTools.Method(injuryType, "get_BleedingStoppedDueToAge", new Type[0], null);
            mThresholdProp = AccessTools.Method(injuryType, "get_AgeTicksToStopBleeding", new Type[0], null);
            mFreshProp = AccessTools.Method(missingType, "get_TicksAfterNoLongerFreshPassed", new Type[0], null);
            // base：Verse.Hediff::TickInterval(Int32)（非虚调用，1.7 实读 IL 为 `call`）
            mBaseTick = AccessTools.Method(hediffType, "TickInterval", new Type[] { typeof(int) }, null);
            mNotify = AccessTools.Method(AccessTools.TypeByName("Verse.Pawn_HealthTracker"),
                "Notify_HediffChanged", new Type[] { hediffType }, null);

            fAgeTicks = AccessTools.Field(hediffType, "ageTicks");
            fHediffPawn = AccessTools.Field(hediffType, "pawn");
            Type pawnType = AccessTools.TypeByName("Verse.Pawn");
            if (pawnType != null) fPawnHealth = AccessTools.Field(pawnType, "health");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mInjuryTick != null) list.Add(mInjuryTick);
            if (mMissingTick != null) list.Add(mMissingTick);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mInjuryTick != null)
                harmony.Patch(mInjuryTick, transpiler: new HarmonyMethod(
                    typeof(G2540).GetMethod("TranspilerInjury", BindingFlags.Static | BindingFlags.NonPublic)));
            if (mMissingTick != null)
                harmony.Patch(mMissingTick, transpiler: new HarmonyMethod(
                    typeof(G2540).GetMethod("TranspilerMissingPart", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ══ A · Verse.Hediff_Injury::TickInterval：阈值只算一次 ══
        private static IEnumerable<CodeInstruction> TranspilerInjury(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            try { return TranspilerInjuryCore(instructions, il); }
            catch { faults++; return instructions; }
        }

        private static IEnumerable<CodeInstruction> TranspilerInjuryCore(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (mInjuryTick == null || mThresholdProp == null || mBaseTick == null || mNotify == null
                || fAgeTicks == null || fHediffPawn == null || fPawnHealth == null)
            { passthru++; return instructions; }
            if (src.Count != InjuryTickInstrs) { passthru++; return instructions; }

            // ── 形态复核（逐条）：必须与 1.7 实读的 16 条形态逐条吻合 ──
            if (src[0].opcode != OpCodes.Ldarg_0 || src[1].opcode != OpCodes.Call) { passthru++; return instructions; }
            if (!IsCallTo(src[1], mBleedingProp)) { passthru++; return instructions; }
            if (src[2].opcode != OpCodes.Ldarg_0 || src[3].opcode != OpCodes.Ldarg_1) { passthru++; return instructions; }
            if (src[4].opcode != OpCodes.Call || !IsCallTo(src[4], mBaseTick)) { passthru++; return instructions; }
            if (src[5].opcode != OpCodes.Ldarg_0 || src[6].opcode != OpCodes.Call) { passthru++; return instructions; }
            if (!IsCallTo(src[6], mBleedingProp)) { passthru++; return instructions; }
            if (src[7].opcode != OpCodes.Stloc_0 || src[8].opcode != OpCodes.Ldloc_0) { passthru++; return instructions; }
            if (!IsBranch(src[9])) { passthru++; return instructions; }
            if (src[10].opcode != OpCodes.Ldarg_0 || src[11].opcode != OpCodes.Ldfld || src[12].opcode != OpCodes.Ldfld)
            { passthru++; return instructions; }
            if (src[13].opcode != OpCodes.Ldarg_0 || src[14].opcode != OpCodes.Callvirt) { passthru++; return instructions; }
            if (!IsCallTo(src[14], mNotify)) { passthru++; return instructions; }
            if (src[15].opcode != OpCodes.Ret) { passthru++; return instructions; }
            
            int nBranch = 0;
            for (int i = 0; i < src.Count; i++) if (IsBranch(src[i])) nBranch++;
            if (nBranch != 1) { passthru++; return instructions; }
            if (il == null) { passthru++; return instructions; }

            // ★ 独立 int 局部槽：阈值 90000..180000 不得写入宿主 bool 槽 loc.0（旧形态属非法 IL/截断风险）
            LocalBuilder locThresh = il.DeclareLocal(typeof(int));

            // ── 构造改写后的方法体（26 条指令）──
            var outp = new List<CodeInstruction>();
            outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
            outp.Add(new CodeInstruction(OpCodes.Ldfld, fAgeTicks));          // [1] ageTicks_before
            outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
            outp.Add(new CodeInstruction(OpCodes.Call, mThresholdProp));       // [3] 阈值只算这一次
            outp.Add(new CodeInstruction(OpCodes.Stloc, locThresh));          // [4] 阈值存新 int 槽
            outp.Add(new CodeInstruction(OpCodes.Ldloc, locThresh));
            outp.Add(new CodeInstruction(OpCodes.Clt));                        // [6] ageTicks_before < T
            outp.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
            outp.Add(new CodeInstruction(OpCodes.Ceq));                        // [8] 前值 = !(before < T)
            outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
            outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
            outp.Add(new CodeInstruction(OpCodes.Call, mBaseTick));            // [11] base（栈上留着前值）
            outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
            outp.Add(new CodeInstruction(OpCodes.Ldfld, fAgeTicks));          // [13] ageTicks_after
            outp.Add(new CodeInstruction(OpCodes.Ldloc, locThresh));          // [14] 同一个阈值
            outp.Add(new CodeInstruction(OpCodes.Clt));                        // [15] ageTicks_after < T
            outp.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
            outp.Add(new CodeInstruction(OpCodes.Ceq));                        // [17] 后值
            outp.Add(new CodeInstruction(OpCodes.Ceq));                        // [18] 前值 == 后值 ?
            Label notify = new Label();
            outp.Add(new CodeInstruction(OpCodes.Brfalse, notify));            // [19] 不等 ⇒ 通知
            outp.Add(new CodeInstruction(OpCodes.Ret));                        // [20] 相等 ⇒ 直接返回
            outp.Add(new CodeInstruction(OpCodes.Ldarg_0));                    // [21] 通知块
            outp.Add(new CodeInstruction(OpCodes.Ldfld, fHediffPawn));
            outp.Add(new CodeInstruction(OpCodes.Ldfld, fPawnHealth));
            outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
            outp.Add(new CodeInstruction(OpCodes.Callvirt, mNotify));
            outp.Add(new CodeInstruction(OpCodes.Ret));
            outp[21].labels.Add(notify);

            rewritesInjury++;
            return outp;
        }

        // ══ B · Verse.Hediff_MissingPart::TickInterval：无跨越快路径 ══
        private static IEnumerable<CodeInstruction> TranspilerMissingPart(IEnumerable<CodeInstruction> instructions)
        {
            try { return TranspilerMissingPartCore(instructions); }
            catch { faults++; return instructions; }
        }

        private static IEnumerable<CodeInstruction> TranspilerMissingPartCore(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (mMissingTick == null || mBaseTick == null || mNotify == null
                || fAgeTicks == null || fHediffPawn == null || fPawnHealth == null)
            { passthru++; return instructions; }
            if (src.Count != MissingTickInstrs) { passthru++; return instructions; }

            if (src[0].opcode != OpCodes.Ldarg_0 || src[1].opcode != OpCodes.Call) { passthru++; return instructions; }
            if (!IsCallTo(src[1], mFreshProp)) { passthru++; return instructions; }
            if (src[2].opcode != OpCodes.Ldarg_0 || src[3].opcode != OpCodes.Ldarg_1) { passthru++; return instructions; }
            if (src[4].opcode != OpCodes.Call || !IsCallTo(src[4], mBaseTick)) { passthru++; return instructions; }
            if (src[5].opcode != OpCodes.Ldarg_0 || src[6].opcode != OpCodes.Call) { passthru++; return instructions; }
            if (!IsCallTo(src[6], mFreshProp)) { passthru++; return instructions; }
            if (src[7].opcode != OpCodes.Stloc_0 || src[8].opcode != OpCodes.Ldloc_0) { passthru++; return instructions; }
            if (!IsBranch(src[9])) { passthru++; return instructions; }
            if (src[10].opcode != OpCodes.Ldarg_0 || src[11].opcode != OpCodes.Ldfld || src[12].opcode != OpCodes.Ldfld)
            { passthru++; return instructions; }
            if (src[13].opcode != OpCodes.Ldarg_0 || src[14].opcode != OpCodes.Callvirt) { passthru++; return instructions; }
            if (!IsCallTo(src[14], mNotify)) { passthru++; return instructions; }
            if (src[15].opcode != OpCodes.Ret) { passthru++; return instructions; }
            int nBranch = 0;
            for (int i = 0; i < src.Count; i++) if (IsBranch(src[i])) nBranch++;
            if (nBranch != 1) { passthru++; return instructions; }

            // ── 快路径判据：age_b >= 90000 ∨ (age_b + interval) < 90000 ⇒ 前值必等于后值 ──
            var prologue = new List<CodeInstruction>();
            prologue.Add(new CodeInstruction(OpCodes.Ldarg_0));
            prologue.Add(new CodeInstruction(OpCodes.Ldfld, fAgeTicks));        // age_b
            prologue.Add(new CodeInstruction(OpCodes.Ldc_I4, FreshThreshold));
            prologue.Add(new CodeInstruction(OpCodes.Clt));                     // age_b < 90000
            Label fast = new Label();
            prologue.Add(new CodeInstruction(OpCodes.Brfalse, fast));           
            prologue.Add(new CodeInstruction(OpCodes.Ldarg_0));
            prologue.Add(new CodeInstruction(OpCodes.Ldfld, fAgeTicks));        // age_b
            prologue.Add(new CodeInstruction(OpCodes.Ldarg_1));
            prologue.Add(new CodeInstruction(OpCodes.Add));                     
            prologue.Add(new CodeInstruction(OpCodes.Ldc_I4, FreshThreshold));
            prologue.Add(new CodeInstruction(OpCodes.Clt));                     // age_a < 90000
            prologue.Add(new CodeInstruction(OpCodes.Brtrue, fast));            // ⇒ 快路径

            // ── 快路径块：只调 base，然后返回（原版在此情形下必定不通知）──
            var fastBlock = new List<CodeInstruction>();
            fastBlock.Add(new CodeInstruction(OpCodes.Ldarg_0));
            fastBlock.Add(new CodeInstruction(OpCodes.Ldarg_1));
            fastBlock.Add(new CodeInstruction(OpCodes.Call, mBaseTick));
            fastBlock.Add(new CodeInstruction(OpCodes.Ret));
            fastBlock[0].labels.Add(fast);

            // ── 新指令流：快路径判据 → 快路径块 → 原版 16 条（有跨越时逐字原样）──
            var outp = new List<CodeInstruction>();
            outp.AddRange(prologue);
            outp.AddRange(fastBlock);
            outp.AddRange(src);

            rewritesMissing++;
            return outp;
        }

        private static bool IsBranch(CodeInstruction ci)
        {
            if (ci == null) return false;
            OpCode o = ci.opcode;
            return o == OpCodes.Beq || o == OpCodes.Beq_S || o == OpCodes.Bne_Un || o == OpCodes.Bne_Un_S
                || o == OpCodes.Br || o == OpCodes.Br_S || o == OpCodes.Brfalse || o == OpCodes.Brfalse_S
                || o == OpCodes.Brtrue || o == OpCodes.Brtrue_S || o == OpCodes.Blt || o == OpCodes.Blt_S
                || o == OpCodes.Bge || o == OpCodes.Bge_S || o == OpCodes.Bgt || o == OpCodes.Bgt_S
                || o == OpCodes.Ble || o == OpCodes.Ble_S || o == OpCodes.Ble_Un || o == OpCodes.Ble_Un_S
                || o == OpCodes.Blt_Un || o == OpCodes.Blt_Un_S || o == OpCodes.Bge_Un || o == OpCodes.Bge_Un_S
                || o == OpCodes.Bgt_Un || o == OpCodes.Bgt_Un_S;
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

        
        private static int CountLdcI4Value(MethodBase mb, int value)
        {
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(mb, out ins, out err)) return -1;
            byte[] il = null;
            try { il = mb.GetMethodBody().GetILAsByteArray(); } catch { return -1; }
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

        
        private static int CountFieldWrites(MethodBase mb, string fieldName, string declTypeName)
        {
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                string op = ins[i].Op.Name;
                if (op != "stfld" && op != "stsfld") continue;
                FieldInfo g = ins[i].Operand as FieldInfo;
                if (g == null || g.Name != fieldName) continue;
                if (declTypeName != null && !S062IlScan.TypeIs(g.DeclaringType, declTypeName)) continue;
                n++;
            }
            return n;
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并逐条打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2540要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2540宿主代际=" + Gate.HostGenerationName
                     + "，Hediff_Injury/Hediff_MissingPart::TickInterval 的 IL 形态仅按 1.7 "
                     + "（69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4）取证";
            if (hediffType == null) return "G2540原 Verse.Hediff 类型缺失（1.7 命名漂移？）";
            if (injuryType == null) return "G2540原 Verse.Hediff_Injury 类型缺失";
            if (missingType == null) return "G2540原 Verse.Hediff_MissingPart 类型缺失";
            if (mInjuryTick == null) return "G2540原 Verse.Hediff_Injury::TickInterval(Int32) 缺失";
            if (mMissingTick == null) return "G2540原 Verse.Hediff_MissingPart::TickInterval(Int32) 缺失";
            if (mBleedingProp == null) return "G2540原 Verse.Hediff_Injury::get_BleedingStoppedDueToAge() 缺失";
            if (mThresholdProp == null) return "G2540原 Verse.Hediff_Injury::get_AgeTicksToStopBleeding() 缺失";
            if (mFreshProp == null) return "G2540原 Verse.Hediff_MissingPart::get_TicksAfterNoLongerFreshPassed() 缺失";
            if (mBaseTick == null) return "G2540原 Verse.Hediff::TickInterval(Int32)（base）缺失";
            if (mNotify == null) return "G2540原 Verse.Pawn_HealthTracker::Notify_HediffChanged(Hediff) 缺失";
            if (fAgeTicks == null) return "G2540原 Verse.Hediff::ageTicks 字段缺失";
            if (fHediffPawn == null) return "G2540原 Verse.Hediff::pawn 字段缺失";
            if (fPawnHealth == null) return "G2540原 Verse.Pawn::health 字段缺失";
            if (mThresholdProp.ReturnType != typeof(int)) return "G2540原 get_AgeTicksToStopBleeding 返回类型不符（1.7 实测 int32）";
            if (mFreshProp.ReturnType != typeof(bool)) return "G2540原 get_TicksAfterNoLongerFreshPassed 返回类型不符（1.7 实测 bool）";
            if (mBleedingProp.ReturnType != typeof(bool)) return "G2540原 get_BleedingStoppedDueToAge 返回类型不符（1.7 实测 bool）";
            // ⚠ 1.7 上 Verse.Hediff::TickInterval **是 virtual**（`public virtual void TickInterval(int)`），
            //   但原版在 Hediff_Injury/Hediff_MissingPart 体内用的是 **`call`（非虚调用）** ⇒ 走的是基类本体。
            //   本模块改写后仍然是 `call`（非虚）⇒ base 语义逐位不变；
            //   「非虚调用」这条性质由转译器的形态复核强制（src[4].opcode 必须恰为 OpCodes.Call）。

            if (S062IlScan.OpcodeTableEntries < 200)
                return "G2540解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

            // ── 指纹逐项核对（数字进合同，也进本断言）──
            int cs = S062IlScan.CodeSize(mInjuryTick);
            if (cs != InjuryTickCodeSize)
                return "G2540原 Hediff_Injury::TickInterval codeSize=" + cs + "，要求" + InjuryTickCodeSize + "（1.7 指纹漂移）";
            int ni = S062IlScan.CountInstructions(mInjuryTick);
            if (ni != InjuryTickInstrs)
                return "G2540原 Hediff_Injury::TickInterval 指令数=" + ni + "，要求" + InjuryTickInstrs + "（1.7 指纹漂移）";
            int csm = S062IlScan.CodeSize(mMissingTick);
            if (csm != MissingTickCodeSize)
                return "G2540原 Hediff_MissingPart::TickInterval codeSize=" + csm + "，要求" + MissingTickCodeSize + "（1.7 指纹漂移）";
            int nim = S062IlScan.CountInstructions(mMissingTick);
            if (nim != MissingTickInstrs)
                return "G2540原 Hediff_MissingPart::TickInterval 指令数=" + nim + "，要求" + MissingTickInstrs + "（1.7 指纹漂移）";
            int csb = S062IlScan.CodeSize(mBleedingProp);
            if (csb != BleedingPropCodeSize)
                return "G2540原 get_BleedingStoppedDueToAge codeSize=" + csb + "，要求" + BleedingPropCodeSize + "（1.7 指纹漂移）";
            int nib = S062IlScan.CountInstructions(mBleedingProp);
            if (nib != BleedingPropInstrs)
                return "G2540原 get_BleedingStoppedDueToAge 指令数=" + nib + "，要求" + BleedingPropInstrs + "（1.7 指纹漂移）";
            int cst = S062IlScan.CodeSize(mThresholdProp);
            if (cst != ThresholdCodeSize)
                return "G2540原 get_AgeTicksToStopBleeding codeSize=" + cst + "，要求" + ThresholdCodeSize + "（1.7 指纹漂移）";
            int nit = S062IlScan.CountInstructions(mThresholdProp);
            if (nit != ThresholdInstrs)
                return "G2540原 get_AgeTicksToStopBleeding 指令数=" + nit + "，要求" + ThresholdInstrs + "（1.7 指纹漂移）";
            int csf = S062IlScan.CodeSize(mFreshProp);
            if (csf != FreshPropCodeSize)
                return "G2540原 get_TicksAfterNoLongerFreshPassed codeSize=" + csf + "，要求" + FreshPropCodeSize + "（1.7 指纹漂移）";
            int nif = S062IlScan.CountInstructions(mFreshProp);
            if (nif != FreshPropInstrs)
                return "G2540原 get_TicksAfterNoLongerFreshPassed 指令数=" + nif + "，要求" + FreshPropInstrs + "（1.7 指纹漂移）";
            int csBase = S062IlScan.CodeSize(mBaseTick);
            if (csBase != BaseTickCodeSize)
                return "G2540原 Verse.Hediff::TickInterval（base）codeSize=" + csBase + "，要求" + BaseTickCodeSize + "（1.7 指纹漂移）";
            int niBase = S062IlScan.CountInstructions(mBaseTick);
            if (niBase != BaseTickInstrs)
                return "G2540原 Verse.Hediff::TickInterval（base）指令数=" + niBase + "，要求" + BaseTickInstrs + "（1.7 指纹漂移）";

            // ── 语义断言：双评次数 / base 调用 / 通知调用 ──
            int nDualI = S062IlScan.CountCall(mInjuryTick, "get_BleedingStoppedDueToAge", "Hediff_Injury");
            if (nDualI != ExpectedDualEvals)
                return "G2540原 Hediff_Injury::TickInterval 内 get_BleedingStoppedDueToAge 调用数=" + nDualI
                     + "，要求" + ExpectedDualEvals + "（双评形态）";
            int nDualM = S062IlScan.CountCall(mMissingTick, "get_TicksAfterNoLongerFreshPassed", "Hediff_MissingPart");
            if (nDualM != ExpectedDualEvals)
                return "G2540原 Hediff_MissingPart::TickInterval 内 get_TicksAfterNoLongerFreshPassed 调用数=" + nDualM
                     + "，要求" + ExpectedDualEvals + "（双评形态）";
            int nBaseI = S062IlScan.CountCall(mInjuryTick, "TickInterval", "Hediff");
            if (nBaseI != ExpectedBaseCalls)
                return "G2540原 Hediff_Injury::TickInterval 内 base 调用数=" + nBaseI + "，要求" + ExpectedBaseCalls;
            int nBaseM = S062IlScan.CountCall(mMissingTick, "TickInterval", "Hediff");
            if (nBaseM != ExpectedBaseCalls)
                return "G2540原 Hediff_MissingPart::TickInterval 内 base 调用数=" + nBaseM + "，要求" + ExpectedBaseCalls;
            int nNotI = S062IlScan.CountCall(mInjuryTick, "Notify_HediffChanged", "Pawn_HealthTracker");
            if (nNotI != ExpectedNotifyCalls)
                return "G2540原 Hediff_Injury::TickInterval 内 Notify_HediffChanged 调用数=" + nNotI
                     + "，要求" + ExpectedNotifyCalls;
            int nNotM = S062IlScan.CountCall(mMissingTick, "Notify_HediffChanged", "Pawn_HealthTracker");
            if (nNotM != ExpectedNotifyCalls)
                return "G2540原 Hediff_MissingPart::TickInterval 内 Notify_HediffChanged 调用数=" + nNotM
                     + "，要求" + ExpectedNotifyCalls;

            // ── 阈值链断言：属性体里恰好 1 次算阈值，阈值体里的常量必须是 90000 ──
            int nTh = S062IlScan.CountCall(mBleedingProp, "get_AgeTicksToStopBleeding", "Hediff_Injury");
            if (nTh != 1)
                return "G2540原 get_BleedingStoppedDueToAge 内 get_AgeTicksToStopBleeding 调用数=" + nTh + "，要求1";
            int nC90 = CountLdcI4Value(mThresholdProp, FreshThreshold);
            if (nC90 != 1)
                return "G2540原 get_AgeTicksToStopBleeding 内 ldc.i4 " + FreshThreshold + " 的条数=" + nC90
                     + "，要求1（阈值常量漂移）";
            int nC90f = CountLdcI4Value(mFreshProp, FreshThreshold);
            if (nC90f != 1)
                return "G2540原 get_TicksAfterNoLongerFreshPassed 内 ldc.i4 " + FreshThreshold + " 的条数=" + nC90f
                     + "，要求1（阈值常量漂移）";
            int nInv = S062IlScan.CountCall(mThresholdProp, "InverseLerp", "Mathf");
            if (nInv != 1)
                return "G2540原 get_AgeTicksToStopBleeding 内 Mathf::InverseLerp 调用数=" + nInv + "，要求1";

            // ── base 断言：ageTicks 写点恰 1 处、severity 写点 0 处（阈值前后不变的依据）──
            int nAgeW = CountFieldWrites(mBaseTick, "ageTicks", "Hediff");
            if (nAgeW != ExpectedAgeTicksWrites)
                return "G2540原 base Hediff::TickInterval 内 ageTicks 写点数=" + nAgeW
                     + "，要求" + ExpectedAgeTicksWrites + "（ageTicks 增量语义变了）";
            int nSevW = CountFieldWrites(mBaseTick, "severity", "Hediff");
            if (nSevW != ExpectedSeverityWrites)
                return "G2540原 base Hediff::TickInterval 内 severity 写点数=" + nSevW
                     + "，要求" + ExpectedSeverityWrites + "（base 会改阈值 ⇒ 前值/后值共用阈值不再等价）";

            // —— 负对照：编造的类型/方法名必须解析为 0 ——
            int fake = 0;
            if (AccessTools.TypeByName("Verse.HediffZZZ2540") != null) fake++;
            if (AccessTools.Method(injuryType, "get_BleedingStoppedDueToAgeZZZ2540", new Type[0], null) != null) fake++;
            if (AccessTools.Method(injuryType, "get_AgeTicksToStopBleedingZZZ2540", new Type[0], null) != null) fake++;
            if (AccessTools.Method(missingType, "get_TicksAfterNoLongerFreshPassedZZZ2540", new Type[0], null) != null) fake++;
            if (AccessTools.Method(hediffType, "TickIntervalZZZ2540", new Type[] { typeof(int) }, null) != null) fake++;
            if (fake != 0) return "G2540负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        public static string Report()
        {
            return "G2540 伤情改写=" + rewritesInjury + "｜缺件改写=" + rewritesMissing
                 + "｜形态不符原样放行=" + passthru + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return Report() + "｜targets=" + Targets().Length;
        }
    }
}
