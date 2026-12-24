

//
// 1.7 真 IL（由宿主程序集 Assembly-CSharp.dll 实读核对）：

// 写入 severityInt 后连续出现：



// 不删除指令、不移动 label；OnStageIndexChanged 之后的重算保留，避免跨虚回调复用。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9280", "Severity setter 相邻 CurStageIndex 查询原地复用，消除一次冗余反扫", 2, HostGen.V17), HarmonyPatch]
    public static class G9280
    {
        public static ModuleState State;
        // ★ RimLean 探针：纯Transpiler安装期改写（插入dup/stloc复用首查结果，无模块方法被织入调用、无运行时回调） ⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G9280.D7.3.severity-stage-index-cse.v1";

        
        public const string ContractDescription =
            "安全阀：本模块消除 Severity setter 相邻 CurStageIndex 的冗余反扫；" +
            "Transpiler 在写入 severityInt 后的首次 get_CurStageIndex 后插入 dup/stloc，并把紧接着传给 " +
            "OnStageIndexChanged 的第二次 get_CurStageIndex 原地改为 ldloc；回调之后的重算保留。" +
            "1.7 真 IL 锚：set_Severity codeSize=271/96 指令/get_CurStageIndex×4/OnStageIndexChanged×1/severityInt 写入×1；" +
            "任一漂移、State.Blocked、匹配数!=1 或异常一律原始 IL（NOP 放行）。" +
            "behavior_risk=MEDIUM（第三方若给纯读 getter 加副作用，调用次数会少一次）；不改 RNG/存档/通知顺序。";

        private const int TargetCodeSize = 271;
        private const int TargetInstructions = 96;
        private static Type tHediff;
        private static MethodInfo mSetter, mStageIndex, mOnStageChanged;
        private static FieldInfo fSeverity;
        private static bool resolved;
        private static long rewrites, nops, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mSetter == null ? new MethodBase[0] : new MethodBase[] { mSetter };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tHediff = AccessTools.TypeByName("Verse.Hediff");
                if (tHediff == null) return;
                mSetter = AccessTools.Method(tHediff, "set_Severity", new Type[] { typeof(float) }, null);
                mStageIndex = AccessTools.Method(tHediff, "get_CurStageIndex", Type.EmptyTypes, null);
                mOnStageChanged = AccessTools.Method(tHediff, "OnStageIndexChanged", new Type[] { typeof(int) }, null);
                fSeverity = AccessTools.Field(tHediff, "severityInt");
            }
            catch (Exception)
            {
                mSetter = null; mStageIndex = null; mOnStageChanged = null; fSeverity = null;
            }
        }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        
        //   与本模块解析出的成员可能不是同一实例（重解析/跨副本），ReferenceEquals 恒假
        //   ⇒ Stfld severityInt 永远找不到 ⇒ 恒 NOP 零改写。改按「名字+声明类型全名」
        //   判定同一成员，与 G9580 的 CalleeIs 判定一致；三处目标成员均无同名重载，判定唯一。
        private static bool SameMember(MemberInfo got, MemberInfo want)
        {
            if (got == null || want == null) return false;
            if (got.Name != want.Name) return false;
            if (got.DeclaringType == null || want.DeclaringType == null) return false;
            return got.DeclaringType.FullName == want.DeclaringType.FullName;
        }

        private static bool IsCall(CodeInstruction c, OpCode op, MethodBase method)
        {
            return c != null && c.opcode == op && SameMember(c.operand as MethodBase, method);
        }

        private static bool IsStoreSeverity(CodeInstruction c)
        {
            return c != null && c.opcode == OpCodes.Stfld && SameMember(c.operand as FieldInfo, fSeverity);
        }

        
        
        //   （rewrites=1）但真实挂载恒 NOP ⇒ 形态判定需同时兼容两种形态。
        private static bool IsLdarg0(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode == OpCodes.Ldarg_0) return true;
            if (c.opcode == OpCodes.Ldarg_S || c.opcode == OpCodes.Ldarg)
            {
                object o = c.operand;
                if (o is int ix) return ix == 0;
                if (o is short sh) return sh == 0;
                if (o is byte by) return by == 0;
            }
            return false;
        }

        private static bool IsLdloc2(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode == OpCodes.Ldloc_2) return true;
            if (c.opcode == OpCodes.Ldloc_S || c.opcode == OpCodes.Ldloc)
            {
                object o = c.operand;
                if (o is LocalBuilder lb) return lb.LocalIndex == 2;
                if (o is int ix) return ix == 2;
                if (o is short sh) return sh == 2;
                if (o is byte by) return by == 2;
            }
            return false;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original,
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            
            //   new CodeInstruction(x) 拷贝 labels/blocks），只改工作副本 codes（IL.Copy(pristine)）；任一守卫/失败
            //   路径一律交回未改快照 pristine，禁止就地改写入参、禁止 catch 交回半改写流。门控改用 SameMember
            //   （名字+声明类型全名，与 IsCall 判定一致），不再用 Equals 直接比 original 与 mSetter。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                var codes = IL.Copy(pristine);
                Resolve();
                if (Blocked() || original == null || !SameMember(original, mSetter) || il == null ||
                    mStageIndex == null || mOnStageChanged == null || fSeverity == null)
                { nops++; return pristine; }

                int store = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (IsStoreSeverity(codes[i]))
                    {
                        if (store >= 0) { nops++; return pristine; }
                        store = i;
                    }
                }
                if (store < 0 || store + 9 >= codes.Count) { nops++; return pristine; }

                
                
                
                //   一条供 OnStageIndexChanged 的 this）；原假设只有一条 ⇒ 索引整体错位、恒 NOP
                //   （头注释的 IL 记录本身漏了一条，短形态构造可改写、真实挂载恒 NOP 的根因）。
                //   形态判定兼容短指令与规范化形态（IsLdarg0/IsLdloc2）。
                if (!IsLdarg0(codes[store + 1]) ||
                    !IsCall(codes[store + 2], OpCodes.Callvirt, mStageIndex) ||
                    !IsLdloc2(codes[store + 3]) ||
                    !(codes[store + 4].opcode == OpCodes.Beq_S || codes[store + 4].opcode == OpCodes.Beq) ||
                    !IsLdarg0(codes[store + 5]) ||
                    !IsLdarg0(codes[store + 6]) ||
                    !IsCall(codes[store + 7], OpCodes.Callvirt, mStageIndex) ||
                    !IsCall(codes[store + 8], OpCodes.Callvirt, mOnStageChanged))
                { nops++; return pristine; }

                LocalBuilder stage = il.DeclareLocal(typeof(int));
                codes.InsertRange(store + 3, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Stloc, stage)
                });
                
                
                
                
                //   两次查询之间无写字段/回调（1.7 真 IL 实读），复用与原语义逐位一致。
                codes[store + 7].opcode = OpCodes.Nop;
                codes[store + 7].operand = null;
                codes[store + 9].opcode = OpCodes.Ldloc;
                codes[store + 9].operand = stage;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return pristine;
            }
        }

        public static void Clear() { rewrites = nops = faults = 0; }

        public static string Diagnostics()
        {
            return "G9280 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G9280 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " targets=" + Targets().Length;
        }

        // Validate 纯静态；复用工程既有同路径 IL 解码器，不写死 token。
        public static string Validate()
        {
            Resolve();
            if (tHediff == null) return "G9280锚点失败：Verse.Hediff 缺失";
            if (mSetter == null || mStageIndex == null || mOnStageChanged == null || fSeverity == null)
                return "G9280锚点失败：setter/stage getter/changed 回调/severityInt 不全";
            if (mSetter.IsStatic || mSetter.ReturnType != typeof(void) || mSetter.GetParameters().Length != 1 ||
                mSetter.GetParameters()[0].ParameterType != typeof(float))
                return "G9280锚点失败：set_Severity 签名漂移";
            if (fSeverity.FieldType != typeof(float) || fSeverity.IsStatic)
                return "G9280锚点失败：severityInt 不再是实例 float";
            if (mStageIndex.IsStatic || mStageIndex.ReturnType != typeof(int) || mStageIndex.GetParameters().Length != 0)
                return "G9280锚点失败：get_CurStageIndex 不再是实例 int()";
            if (mOnStageChanged.IsStatic || mOnStageChanged.ReturnType != typeof(void) || mOnStageChanged.GetParameters().Length != 1 ||
                mOnStageChanged.GetParameters()[0].ParameterType != typeof(int))
                return "G9280锚点失败：OnStageIndexChanged 不再是实例 void(int)";
            // 硬断言：Ldarg_S+0 规范化形态必须被 IsLdarg0 认出且 Ldarg_1 不得误认，
            //   回归到仅认 Ldarg_0 时在此 BLOCK，避免门控形态漂移静默 NOP 而 Validate 假绿。
            if (!IsLdarg0(new CodeInstruction(OpCodes.Ldarg_S, (byte)0)) || IsLdarg0(new CodeInstruction(OpCodes.Ldarg_1)))
                return "G9280锚点失败：ldarg.0 规范化形态判定回归";
            if (mSetter.Module == null || mSetter.Module.Name != "Assembly-CSharp.dll")
                return "G9280锚点失败：目标不在 Assembly-CSharp.dll";
            if (S062IlScan.OpcodeTableEntries < 200) return "G9280锚点失败：IL 解码器未就绪";
            if (S062IlScan.CodeSize(mSetter) != TargetCodeSize || S062IlScan.CountInstructions(mSetter) != TargetInstructions)
                return "G9280锚点失败：codeSize/指令数漂移";
            if (S062IlScan.CountCall(mSetter, "get_CurStageIndex", "Hediff") != 4)
                return "G9280锚点失败：CurStageIndex 调用数不是4";
            if (S062IlScan.CountCall(mSetter, "OnStageIndexChanged", "Hediff") != 1)
                return "G9280锚点失败：OnStageIndexChanged 调用数不是1";
            if (AccessTools.Method(tHediff, "set_Severity_G9280_Fabricated", new Type[] { typeof(float) }, null) != null)
                return "G9280负对照失败：伪造方法竟存在";
            return null;
        }
    }
}
// ── manifest 尾注（统一接线；本文件不改正式清单）────────────────────────
// Id: G9280

// Bind: RimLean.G9280.Bind(ModuleState)
// Targets: RimLean.G9280.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G9280.Transpiler(MethodBase,IEnumerable<CodeInstruction>,ILGenerator)

//   -> 零 RemoveAt、零删除原指令、label 全保留；callback 后重算保留；匹配!=1/异常 => 原始 IL
// Validate: 签名+codeSize+指令数+CurStageIndex×4+OnStageIndexChanged×1+负对照；纯静态
// RuntimeGate: State 非 Active/Blocked/匹配失败/异常 => NOP 放行
// BehaviorRisk: MEDIUM

// Coexist: G8054/G8090 只改 Hediff_Level 调用侧等值跳过；本模块改 setter 内 CSE，同成本面但不同机制
// Evidence: 宿主程序集 1.7 实读（Verse.Hediff::set_Severity IL 结构）
// Clear: RimLean.G9280.Clear()
