// G1571 · CaravanTendUtility.CheckTend 条件顺序对调：便宜的 1250 tick 哈希门提到 IsValidDoctorFor 之前

// 合同：G1571.D11.4.checktend-gate-first.v1
//

// 「CheckTend 对每 pawn 先求值 IsValidDoctorFor（内含 RaceProps.Humanlike 分支、IsOwner、Downed、

//   pawn.IsHashIntervalTick(1250,delta)——99.92% 的 interval 里昂贵条件在间隔判定之前白算，

//   非 humanlike 且非玩家机械体的 pawn 也要走 NotNullAndContains 检查；医生资格集合以小时级变化，
//   形成常驻的每 interval O(成员数) 校验面；把便宜的哈希取模门放前即可剔除绝大多数求值，属条件排序浪费。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
//                    / 15,622,656 B，**实测所得**）══



//










//   而 A 是昂贵链、B 只是一次 `rem` + `Math.Abs` + `clt`。
//








//
// Gen::IsHashIntervalTick(Thing,Int32,Int32) 指令数=8，**纯读**：

//
// ══ 三、为什么对调是**逐位等价**的（这是本模块唯一需要证明的事）══
//  1. 两个谓词都是**纯读**，不写任何字段、不产生任何输出：
//     · IsHashIntervalTick = rem/rem/Math.Abs/clt，零副作用；
//     · IsValidDoctorFor 全链只有 get_RaceProps / get_Humanlike / get_IsColonyMechPlayerControlled /




//     真值表与副作用序列都不变 ⇒ `TryTendToAnyPawn` 的调用次数与参数逐位相同。


//     （同样解引用入参）。⇒ 原版在 null 上必崩于 IsValidDoctorFor；对调后崩于 IsHashIntervalTick。
//     两者都是同一次 CheckTend 调用中、同一个 pawn 上抛出的 NullReferenceException，异常继续
//     向外传播的行为一致（只是栈帧不同）。⇒ 不构成行为差异面。
//
// ══ 四、R2 逐路径清点 ══


//   2) CaravanTendUtility::IsValidDoctorFor()            ← 对调后仅在 1250 tick 门命中时才执行；
//      已量化的 99.92% interval 里**一次都不再被调用** —— 这正是本模块针对的成本本体
//   3) CaravanTendUtility::TryTendToAnyPawn()            ← 真值表不变 ⇒ 调用次数/参数逐位相同

//      只被 2) 调用 ⇒ 随 2) 一并从绝大多数 interval 中消失
// ⇒ 4 条相关路径的成本同时消除，未缩小任何一条。


//   原文是「把便宜的哈希取模门放前即可剔除绝大多数求值，属条件排序浪费」——
//   「剔」是动词、不是排除句（已逐字读原文确认）⇒ **无排除语**，按覆盖判定；本模块对该条为全覆盖。
//

//   （其 8 个成员：Caravan::TickInterval / Caravan::CheckAnyNonWorldPawns / WorldPawnsUtility::IsWorldPawn /
//   Verse.Log::Error / CaravanDrugPolicyUtility::CheckTakeScheduledDrugs / CaravanTendUtility::CheckTend /
//   Verse.CaravanPollutionUtility::CheckDamageFromPollution / WorldPawns::Contains）。
//   本模块覆盖其中 **CheckTend 一条**，其余 7 条未动 ⇒ 该条为**部分覆盖，不记为已修复**，

//
// ══ 五、R4 生效性检查 ══
// 本模块**不含任何新增时间窗口 / 节奏门 / 计数门**：1250 tick 这个门槛是**原版自己的常量**

// 一个新常量、一个新窗口都没有引入。
//   · 判据读取的节奏常量：`Gen::HashOffsetTicks`（原版在用），本模块不读任何 GenTicks 节奏常量
//     （IsTickInterval / GetCameraUpdateRate 一概不碰）⇒ 与 15 tick（世界物件 UpdateRateTicks）/

//   · 「1250 tick 窗口 vs interval=15 tick」的关系说明：原版的条件顺序**并不影响**这条哈希门
//     实际放行的比例 —— 它对**每个** pawn 每 interval 都求值一次，只是求值位置不同。
//     本模块把其中 99.92% 的求值变成「先被 mod 掉、再算哈希」，放行比例与原版**逐位相同**。
//   · 最坏情况（本模块完全失效 / 锚点漂移被 Block）：行为与耗时都退化成原版，不可能变慢或变错。
//
// ══ 六、behavior_risk ══

//   ① 无 postfix、无事件订阅、无缓存、无新分配；只改写一段已存在指令的**排列顺序**；

//      循环控制流、局部变量表、异常处理边界一概不动；
//   ③ 两个谓词都无副作用 ⇒ 交换顺序不改变任何字段写入、不改变 TryTendToAnyPawn 的调用序列；
//   ④ 玩家可见结果完全不变：谁被治疗、治疗时机、治疗者选择、存档内容一概不动；

//     时 **原样返回 instructions**（等价于不装），绝不半改半留；
//   ⑥ Validate() 逐条打印 1.7 方法体内的匹配数，任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、永不安装。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G1571", "CheckTend 条件顺序对调：1250 tick 哈希门提到 IsValidDoctorFor 之前", 2, HostGen.V17)]
    public static class G1571
    {
        public static ModuleState State;
        public const string ContractId = "G1571.D11.4.checktend-gate-first.v1";

        public const string ContractDescription =
            "本模块消除该优化项所指成本\n" +
            "CaravanTendUtility.CheckTend 对每 pawn **先**求值昂贵的 IsValidDoctorFor\n" +
            "（get_RaceProps/get_Humanlike → get_IsColonyMechPlayerControlled → GenList::NotNullAndContains →\n" +
            "  Caravan::IsOwner → get_IsColonist/playerSettings.selfTend → get_Downed → get_InMentalState →\n" +
            "  story.WorkTypeIsDisabled(Doctor)），**通过后**才判便宜的 pawn.IsHashIntervalTick(1250,delta)，\n" +
            "于是 99.92% 的 interval 里昂贵条件在间隔判定之前白算，形成常驻的每 interval O(成员数) 校验面。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751\n" +
            "/ 15,622,656 B，实测）：CheckTend(Caravan,Int32) codeSize=66 / 指令数=30；\n" +
            "  IL ldloc.1 / IL ldnull / IL ldarg.0 / **IL call IsValidDoctorFor**（昂贵，在前）/ IL brfalse；\n" +
            "  IL ldloc.1 / IL ldc.i4 ... / IL ldarg.1 / **IL call Gen::IsHashIntervalTick**（便宜，在后）/ IL brfalse；\n" +
            "  两条 brfalse 跳向**同一个** IL ⇒ 构成 A && B，而 A 正是本模块针对的成本本体。\n" +
            "  IsValidDoctorFor codeSize=127 / 指令数=52（链条与逐项吻合）；\n" +
            "  Gen::IsHashIntervalTick(Thing,Int32,Int32) 指令数=8 = HashOffsetTicks / rem / Math.Abs / clt（纯读）。\n" +
            "机制：把两条谓词的**求值顺序对调**，其余一字不动（自己给的处置就是「把便宜的哈希取模门放前」）\n" +
            "  这 **10 条指令换成同样 10 条**（净变化 = 0 ⇒ 该点之后所有偏移不变），\n" +
            "  改后为：ldloc.1; ldc.i4 ...; ldarg.1; call IsHashIntervalTick; brfalse →原IL;\n" +
            "        ldloc.1; ldnull; ldarg.0; call IsValidDoctorFor; brfalse →原IL。\n" +
            "为什么逐位等价：\n" +
            "  · 两个谓词都是**纯读**，零字段写入、零输出；`A && B` 可交换 ⇒ 真值表不变。\n" +
            "  · TryTendToAnyPawn 的调用次数与实参**逐位相同**（两条 brfalse 目标同址，短路语义未变）。\n" +
            "  · null pawn 的行为也不变：IsValidDoctorFor 首指令即 ldarg.0; callvirt get_RaceProps（空指针不安全），\n" +
            "    IsHashIntervalTick 首指令即 ldarg.0; call HashOffsetTicks（同样解引用）⇒ 原版必崩于前者、对调后崩于后者，\n" +
            "    同一次调用、同一个 pawn 上抛出的 NullReferenceException 继续向外传播，异常行为一致（仅栈帧不同）。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**：谁被治疗、治疗时机、治疗者选择、治疗效果、存档内容一概不动。\n" +
            "  · 唯一差异是**耗时**：绝大多数 interval 里 IsValidDoctorFor 不再被执行 —— 而它在这些 interval 上\n" +
            "    本来就不写任何东西、不返回任何被使用的结果（它的返回值只喂给那条即将被跳过的 brfalse）。\n" +
            "  · 新增内存：0（不建缓存、不加字段、不生成 .cctor —— 静态字段一律不给初值，惰性构建）。\n" +
            "R4 生效性检查：... tick 是**原版自己的常量**（IL），本模块未引入任何新时间窗/节奏门/计数门；\n" +
            "  本模块不读任何 GenTicks 节奏常量（IsTickInterval / GetCameraUpdateRate 一概不碰）⇒ 与 15 tick /\n" +
            "  ... tick / 60 tick 等各面节奏常量解耦，不存在「窗口小于该面节奏 ⇒ 一次都不触发」的静默空转。\n" +
            "  对调不改变哈希门的放行比例（原版对每个 pawn 每 interval 也只求值它一次），只是把其中绝大多数\n" +
            "  变成「先被 mod 掉、再算哈希」⇒ 放行比例与原版逐位相同。最坏情况是本模块失效并退化成原版。\n" +
            "安全阀：\n" +
            "  · Validate() 逐条打印 1.7 方法体内的匹配数：codeSize=66、指令数=30、\n" +
            "    IsValidDoctorFor 调用点 1、Gen::IsHashIntervalTick 调用点 1、TryTendToAnyPawn 调用点 1、\n" +
            "    Caravan.pawns 字段引用 2、ldc.i4（1250）计数 1、ThingOwner::get_Count 1、ThingOwner::get_Item 1、\n" +
            "    stloc.1 计数 1；任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、永不安装。\n" +
            "  · Transpiler 自身还独立复核 IL 形态：两个 call 的下标差必须恰为 5、其后必须各紧跟一条 brfalse、\n" +
            "    两条 brfalse 的目标必须是**同一个对象**、四条压栈指令的 opcode 必须逐条吻合、ldc.i4 必须恰为 ...；\n" +
            "    任一条不符 ⇒ **原样返回 instructions**（等价于不装），绝不半改半留。\n" +
            "  · 负对照：两条编造成员名必须解析为 0；\n" +
            "  · 运行期反射件取不到 ⇒ Transpiler 原样返回（成本复现），且 Validate() 已先行 Block。\n" +
            "覆盖情况：\n" +
            "  · **D11.4#00014 / D11.4-010 —— 全覆盖 ⇒ 记为「已修复」。**\n" +
            "    涉及 4 条路径：CheckTend（补丁目标，条件顺序倒置在此）、IsValidDoctorFor（对调后仅在 1250 tick\n" +
            "    门命中时执行，已量化的 99.92% interval 一次都不再调用 —— 本模块针对的成本本体）、\n" +
            "    TryTendToAnyPawn（真值表不变，调用次数与实参逐位相同）、\n" +
            "    GenList::NotNullAndContains（位于 IsValidDoctorFor 内 IL，随之从绝大多数 interval 消失）。\n" +
            "  · **D11.4#00013 / D11.4-009 —— 部分覆盖 ⇒ 不记为已修复，本模块不声称已修复它。**\n" +
            "    该问题把 CheckTend 列入其 8 个成员之一，本模块覆盖了这一条；其余 7 条\n" +
            "    （Caravan::TickInterval / Caravan::CheckAnyNonWorldPawns / WorldPawnsUtility::IsWorldPawn /\n" +
            "      Verse.Log::Error / CaravanDrugPolicyUtility::CheckTakeScheduledDrugs /\n" +
            "      Verse.CaravanPollutionUtility::CheckDamageFromPollution / WorldPawns::Contains）一律未动。\n" +
            "    ⚠ 其中 WorldPawns::Contains 已由模块 **N12** 处理（见其挂载目标清单），\n" +
            "      按「不缩功能、不建第二套机制」的纪律，本模块不改动该目标 ⇒ 该问题只能记为部分覆盖。\n" +
            "补丁目标：RimWorld.Planet.CaravanTendUtility::CheckTend(Caravan,Int32)（transpiler，无 prefix/postfix、无 redirect）。";

        
        private const int CheckTendCodeSize = 66;
        private const int CheckTendInstrs = 30;
        private const int IsValidHits = 1;      // IsValidDoctorFor 调用点
        private const int IsHashHits = 1;       // Gen::IsHashIntervalTick 调用点
        private const int TryTendHits = 1;      // TryTendToAnyPawn 调用点
        private const int PawnsFieldHits = 2;   
        private const int GateConstHits = 1;    
        private const int OwnerCountHits = 1;   // ThingOwner::get_Count
        private const int OwnerItemHits = 1;    // ThingOwner::get_Item
        private const int Stloc1Hits = 1;       
        private const int GateTicks = 1250;     
        private const int CallGap = 5;          

        private static Type tendType;
        private static MethodInfo mCheckTend, mIsValidDoctorFor, mTryTendToAnyPawn;
        private static MethodInfo mIsHashIntervalTick;   // Verse.Gen::IsHashIntervalTick(Thing,int,int)

        private static long rewrites, passthru, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：纯Transpiler（只对调CheckTend内两谓词求值顺序，无模块运行时回调） ⇒ ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;

        private static void Resolve()
        {
            if (tendType != null) return;
            tendType = AccessTools.TypeByName("RimWorld.Planet.CaravanTendUtility");
            if (tendType == null) return;

            Type caravanT = AccessTools.TypeByName("RimWorld.Planet.Caravan");
            mCheckTend = AccessTools.Method(tendType, "CheckTend",
                new Type[] { caravanT, typeof(int) });
            mIsValidDoctorFor = AccessTools.Method(tendType, "IsValidDoctorFor",
                new Type[] { AccessTools.TypeByName("Verse.Pawn"), AccessTools.TypeByName("Verse.Pawn"), caravanT });
            mTryTendToAnyPawn = AccessTools.Method(tendType, "TryTendToAnyPawn", new Type[] { caravanT });

            // ★ Gen::IsHashIntervalTick 有 7 个重载，1.7 实测 CheckTend 调的是 (Thing,int,int)
            //   —— 那是全程序集里**唯一**带 delta 参数的 Thing 重载；按参数个数锁死，不靠名字猜。
            Type genT = AccessTools.TypeByName("Verse.Gen");
            Type thingT = AccessTools.TypeByName("Verse.Thing");
            if (genT != null && thingT != null)
            {
                MethodInfo[] all = genT.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name != "IsHashIntervalTick") continue;
                    ParameterInfo[] ps = all[i].GetParameters();
                    if (ps.Length == 3 && ps[0].ParameterType == thingT
                        && ps[1].ParameterType == typeof(int) && ps[2].ParameterType == typeof(int))
                    { mIsHashIntervalTick = all[i]; break; }
                }
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCheckTend != null) list.Add(mCheckTend);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mCheckTend != null)
                harmony.Patch(mCheckTend, transpiler: P(nameof(Transpiler)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1571).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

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

        
        
        
        
        
        
        
        //    try/catch 边界一概不动。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // fail-closed 外壳：改写过程中任何异常 ⇒ 记故障并**原样返回**（等价于不装，成本复现）
            try { return TranspilerCore(instructions); }
            catch { faults++; return instructions; }
        }

        private static IEnumerable<CodeInstruction> TranspilerCore(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (mIsValidDoctorFor == null || mIsHashIntervalTick == null) { passthru++; return instructions; }
            if (src.Count == 0) { passthru++; return instructions; }

            int idxA = -1, idxB = -1;
            for (int i = 0; i < src.Count; i++)
            {
                if (IsCallTo(src[i], mIsValidDoctorFor)) { if (idxA >= 0) { passthru++; return instructions; } idxA = i; }
                if (IsCallTo(src[i], mIsHashIntervalTick)) { if (idxB >= 0) { passthru++; return instructions; } idxB = i; }
            }
            if (idxA < 0 || idxB < 0) { passthru++; return instructions; }

            
            if (idxB != idxA + CallGap) { passthru++; return instructions; }
            if (idxA < 3 || idxB + 1 >= src.Count) { passthru++; return instructions; }
            if (src[idxA + 1].opcode != OpCodes.Brfalse) { passthru++; return instructions; }
            if (src[idxB + 1].opcode != OpCodes.Brfalse) { passthru++; return instructions; }
            if (!ReferenceEquals(src[idxA + 1].operand, src[idxB + 1].operand)) { passthru++; return instructions; }

            if (src[idxA - 3].opcode != OpCodes.Ldloc_1) { passthru++; return instructions; }
            if (src[idxA - 2].opcode != OpCodes.Ldnull) { passthru++; return instructions; }
            if (src[idxA - 1].opcode != OpCodes.Ldarg_0) { passthru++; return instructions; }
            if (src[idxB - 3].opcode != OpCodes.Ldloc_1) { passthru++; return instructions; }
            if (src[idxB - 2].opcode != OpCodes.Ldc_I4) { passthru++; return instructions; }
            if (src[idxB - 1].opcode != OpCodes.Ldarg_1) { passthru++; return instructions; }
            int gateConst;
            if (!TryAsInt(src[idxB - 2].operand, out gateConst) || gateConst != GateTicks) { passthru++; return instructions; }

            CodeInstruction ldPawn = new CodeInstruction(OpCodes.Ldloc_1);
            CodeInstruction ldcGate = new CodeInstruction(OpCodes.Ldc_I4, GateTicks);
            CodeInstruction ldDelta = new CodeInstruction(OpCodes.Ldarg_1);
            CodeInstruction callGate = new CodeInstruction(OpCodes.Call, mIsHashIntervalTick);
            CodeInstruction brGate = new CodeInstruction(OpCodes.Brfalse, src[idxB + 1].operand); // 复用原 Label

            CodeInstruction ldNull = new CodeInstruction(OpCodes.Ldnull);
            CodeInstruction ldCaravan = new CodeInstruction(OpCodes.Ldarg_0);
            CodeInstruction callHeavy = new CodeInstruction(OpCodes.Call, mIsValidDoctorFor);
            CodeInstruction brHeavy = new CodeInstruction(OpCodes.Brfalse, src[idxA + 1].operand); // 同一 Label

            var block = new List<CodeInstruction>
            {
                ldPawn, ldcGate, ldDelta, callGate, brGate,
                ldPawn, ldNull, ldCaravan, callHeavy, brHeavy
            };

            // ⚠ ldPawn 被用了两次 —— 同一 CodeInstruction 对象不能出现两次，
            //   否则 Harmony 回填 offset 时两条会互相覆盖。故第二条单独 new。
            block[5] = new CodeInstruction(OpCodes.Ldloc_1);

            src.RemoveRange(idxA - 3, 10);
            src.InsertRange(idxA - 3, block);
            rewrites++;
            return src;
        }

        private static bool TryAsInt(object o, out int v)
        {
            v = 0;
            if (o is int) { v = (int)o; return true; }
            if (o is short) { v = (short)o; return true; }
            if (o is sbyte) { v = (sbyte)o; return true; }
            if (o is byte) { v = (byte)o; return true; }
            return false;
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并逐条打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1571要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1571宿主代际=" + Gate.HostGenerationName
                     + "，CheckTend 的 IL 形态仅按 1.7（a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751）取证";
            if (tendType == null) return "G1571原 RimWorld.Planet.CaravanTendUtility 类型缺失（1.7 命名漂移？）";
            if (mCheckTend == null) return "G1571原 CheckTend(Caravan,Int32) 缺失";
            if (mCheckTend.ReturnType != typeof(void)) return "G1571原 CheckTend 返回类型不符（1.7 实测 void）";
            if (mIsValidDoctorFor == null) return "G1571原 IsValidDoctorFor(Pawn,Pawn,Caravan) 缺失（被对调的昂贵谓词）";
            if (mTryTendToAnyPawn == null) return "G1571原 TryTendToAnyPawn(Caravan) 缺失（条件真时才执行的那一侧）";
            if (mIsHashIntervalTick == null)
                return "G1571原 Verse.Gen::IsHashIntervalTick(Thing,Int32,Int32) 缺失（要提前的便宜谓词，1.7 实测 3 参 Thing 重载）";

            if (S062IlScan.OpcodeTableEntries < 200)
                return "G1571解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

            int cs = S062IlScan.CodeSize(mCheckTend);
            if (cs != CheckTendCodeSize)
                return "G1571原 CheckTend codeSize=" + cs + "，要求" + CheckTendCodeSize + "（1.7 指纹漂移）";

            int ni = S062IlScan.CountInstructions(mCheckTend);
            if (ni != CheckTendInstrs)
                return "G1571原 CheckTend 指令数=" + ni + "，要求" + CheckTendInstrs + "（1.7 指纹漂移）";

            string tn = tendType.Name;   // ⚠ S062IlScan.TypeIs 比的是 dt.Name（短名）

            int nHeavy = S062IlScan.CountCall(mCheckTend, "IsValidDoctorFor", tn);
            if (nHeavy != IsValidHits)
                return "G1571原 IsValidDoctorFor 命中数=" + nHeavy + "，要求" + IsValidHits + "（昂贵谓词唯一调用点）";
            int nGate = S062IlScan.CountCall(mCheckTend, "IsHashIntervalTick", "Gen");
            if (nGate != IsHashHits)
                return "G1571原 Gen::IsHashIntervalTick 命中数=" + nGate + "，要求" + IsHashHits + "（便宜谓词唯一调用点）";
            int nTend = S062IlScan.CountCall(mCheckTend, "TryTendToAnyPawn", tn);
            if (nTend != TryTendHits)
                return "G1571原 TryTendToAnyPawn 命中数=" + nTend + "，要求" + TryTendHits + "（条件真时执行的那一侧）";

            int nPawns = S062IlScan.CountField(mCheckTend, "pawns", "Caravan");
            if (nPawns != PawnsFieldHits)
                return "G1571原 Caravan.pawns 字段引用数=" + nPawns + "，要求" + PawnsFieldHits;
            int nCst = S062IlScan.CountOp(mCheckTend, "ldc.i4");
            if (nCst != GateConstHits)
                return "G1571原 ldc.i4（" + GateTicks + " tick 门槛常量）命中数=" + nCst + "，要求" + GateConstHits;
            int nCnt = S062IlScan.CountCall(mCheckTend, "get_Count", "ThingOwner");
            if (nCnt != OwnerCountHits)
                return "G1571原 ThingOwner::get_Count 命中数=" + nCnt + "，要求" + OwnerCountHits + "（循环上界）";
            int nItem = S062IlScan.CountCall(mCheckTend, "get_Item", "ThingOwner");
            if (nItem != OwnerItemHits)
                return "G1571原 ThingOwner::get_Item 命中数=" + nItem + "，要求" + OwnerItemHits + "（循环取成员）";
            int nSt1 = S062IlScan.CountOp(mCheckTend, "stloc.1");
            if (nSt1 != Stloc1Hits)
                return "G1571原 stloc.1 命中数=" + nSt1 + "，要求" + Stloc1Hits + "（成员暂存局部）";

            // —— 负对照：两条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(tendType, "IsValidDoctorForZZZ_S1571",
                new Type[] { AccessTools.TypeByName("Verse.Pawn"), AccessTools.TypeByName("Verse.Pawn"),
                             AccessTools.TypeByName("RimWorld.Planet.Caravan") }) == null ? 0 : 1;
            fake += AccessTools.Field(tendType, "zzzNoSuchDoctorGateS1571") == null ? 0 : 1;
            if (fake != 0) return "G1571负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        public static string Report()
        {
            return "G1571 条件对调=" + rewrites + "｜形态不符原样放行=" + passthru + "｜故障=" + faults;
        }
    }
}
