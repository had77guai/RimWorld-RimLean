// ============================================================================
// G9061 · 神经超频组件 CanAutoUse(Pawn)：合法性判定里对 Pawn.Ideo 的两次读取
//          收成一次，并消除未知模式分支的插值 handler 分配
//   S1_P033（Tier_S1_Fast）· 原批 Batch_06 [061/174] · 频率 WARM_TICK


//

//   RimWorld.CompNeuralSupercharger::CanAutoUse(Verse.Pawn)

//     codeSize 125 · 44 条指令 · maxstack 3 · 局部变量 2 个 · 异常块 0 个
//     形参 1 个，名字逐字为 pawn（System.Class Verse.Pawn）


















//   枚举当前取值（嵌套类型 RimWorld.CompNeuralSupercharger+AutoUseMode）：


//
// ---- 成本本体 -------------------------------------------------------------

//   中间只夹一个判空短路分支。实读该属性链是纯字段读取：


//   无副作用、无分配、不触任何回调，同线程内两次读取必然同值
//   => 缓存进局部变量再判空/取 precept 是严格等价消除，不是猜测。
//   未知模式分支用 DefaultInterpolatedStringHandler 拼日志串（.ctor / AppendLiteral /
//   AppendFormatted / ToStringAndClear 四次调用）；该分支只在枚举越界时到达，
//   本模块保留同一日志文本，只是不再走 handler。
//


//   Prefix 内 Ideo 只读一次；任何异常一律 return true 交还原生执行。
//   判定结果、分支顺序、日志文本、主线程与存档写入面全部保持不变。
//
// ---- 覆盖边界（不夸大）----------------------------------------------------
//   本模块消除的是「同一次调用内对同一 Pawn 的第二次 Ideo 链读取」与「未知模式分支的

// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9061", "神经超频组件：自动使用判定只读一次 Ideo", 1, HostGen.V17)]
    public static class G9061
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（730）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 729;

        public const string ContractId =
            "G9061.VC-RH-INTERACT_ABILITY_VALID_REASON.canautouse-ideo-once.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.CompNeuralSupercharger::CanAutoUse(Verse.Pawn)@0x06006353"
            + "（1.7 实测：125 字节 / 44 条指令 / 实例方法 / 形参 pawn / maxstack 3 / 无异常块）。"
            + "消除的成本：AutoUseWithDesire 分支对同一 Pawn 连读两次 Ideo 属性链。"
            + "做法：单块 Prefix 接管判定，Ideo 只读一次后同时用于判空与 HasPrecept；"
            + "未知模式分支保留同一日志文本但不走插值 handler。"
            + "行为严格等价依据：Pawn::get_Ideo 实读为纯字段读取（无副作用、无分配），同线程两次必然同值；"
            + "switch 三个取值与 default 分支逐条对应原 IL，判定结果、执行顺序、日志内容、主线程与存档写入面均不变。"
            + "安全阀：形参注入名与宿主字段名不符、IL 锚点漂移或补丁体抛异常时，一律 return true 交还原生执行。"
            + "触发条件：JobGiver_GetNeuralSupercharge 的校验器每次调用 CanAutoUse 时。";

        // ── 1.7 实测锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 125;
        private const int TargetInsns = 44;
        private const int TargetMaxStack = 3;
        private const int TargetLocals = 2;
        private const int TargetLodgerCalls = 1;
        private const int TargetIdeoCalls = 2;
        private const int TargetPreceptCalls = 1;
        private const int TargetLogErrorCalls = 1;
        private const int TargetHandlerCtorCalls = 1;
        private const int TargetAppendLiteralCalls = 1;
        private const int TargetAppendFormattedCalls = 1;
        private const int TargetToStringAndClearCalls = 1;
        private const int TargetAllowGuestsReads = 1;
        private const int TargetAutoUseModeReads = 2;
        private const int TargetPreferredReads = 1;
        private const int TargetSwitchOps = 1;
        private const int TargetRetOps = 6;
        private const int TargetBrfalseOps = 2;
        private const int TargetBrtrueOps = 1;
        private const int TargetBrOps = 1;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static Type compType;
        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static FieldInfo allowGuestsField;
        private static FieldInfo autoUseModeField;
        private static FieldInfo preferredField;
        private static bool resolved;

        // ── 真实运行时读数（Report）─────────────────────────────────────────
        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径重试反射
            try
            {
                compType = AccessTools.TypeByName("RimWorld.CompNeuralSupercharger");
                if (compType == null) return;
                targetMethod = AccessTools.Method(compType, "CanAutoUse", new Type[] { typeof(Pawn) });
                allowGuestsField = AccessTools.Field(compType, "allowGuests");
                autoUseModeField = AccessTools.Field(compType, "autoUseMode");
                preferredField = AccessTools.Field(typeof(PreceptDefOf), "NeuralSupercharge_Preferred");
                prefixMethod = typeof(G9061).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                prefixMethod = null;
                allowGuestsField = null;
                autoUseModeField = null;
                preferredField = null;
                if (State != null) State.Reason = "G9061 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        // =================================================================
        // Prefix：整体接管判定，Ideo 只读一次
        
        
        
        //   本：同一顺序、同一结果，只把两次 pawn.Ideo 收成一次。
        // =================================================================
        [HarmonyPrefix]
        private static bool Prefix(CompNeuralSupercharger __instance, Pawn pawn,
            bool ___allowGuests, CompNeuralSupercharger.AutoUseMode ___autoUseMode, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; } 
            try
            {
                if (!___allowGuests && QuestUtility.IsQuestLodger(pawn))
                {
                    __result = false;
                }
                else
                {
                    switch (___autoUseMode)
                    {
                        case CompNeuralSupercharger.AutoUseMode.NoAutoUse:
                            __result = false;
                            break;
                        case CompNeuralSupercharger.AutoUseMode.AutoUseWithDesire:
                            {
                                // 唯一的一次属性链读取：原方法在此处读了两次
                                Ideo ideo = pawn.Ideo;
                                __result = ideo != null
                                    && ideo.HasPrecept(PreceptDefOf.NeuralSupercharge_Preferred);
                                break;
                            }
                        case CompNeuralSupercharger.AutoUseMode.AutoUseForEveryone:
                            __result = true;
                            break;
                        default:
                            // 与原插值句同文本；不再构造 DefaultInterpolatedStringHandler
                            Log.Error("Unknown auto use mode: " + ___autoUseMode.ToString());
                            __result = false;
                            break;
                    }
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9061", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        private static Type ParamType(MethodInfo m, string name)
        {
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].Name == name) return ps[i].ParameterType;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9061 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (compType == null)
                return "G9061 目标类型缺失：RimWorld.CompNeuralSupercharger";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9061 目标方法缺失：CompNeuralSupercharger::CanAutoUse(Pawn)";
            if (t.DeclaringType != compType)
                return "G9061 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9061 目标极性错误：实读 CanAutoUse 为实例方法（mdStatic=False），必须用 __instance";
            if (t.ReturnType != typeof(bool))
                return "G9061 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Boolean";
            ParameterInfo[] hps = t.GetParameters();
            if (hps.Length != 1 || hps[0].ParameterType != typeof(Pawn))
                return "G9061 目标签名异常：要求 (Verse.Pawn)";
            if (hps[0].Name != "pawn")
                return "G9061 目标形参名异常：" + hps[0].Name + "，实测 pawn（Prefix 形参必须逐字一致）";

            MethodBody mb;
            try { mb = t.GetMethodBody(); }
            catch (Exception ex) { return "G9061 无法读取目标方法体：" + Gate.Desc(ex); }
            if (mb == null) return "G9061 无法读取目标方法体（MethodBody 为 null）";
            if (mb.MaxStackSize != TargetMaxStack)
                return "G9061 锚点：maxstack=" + mb.MaxStackSize + "，实测 " + TargetMaxStack;
            if (mb.LocalVariables.Count != TargetLocals)
                return "G9061 锚点：局部变量数=" + mb.LocalVariables.Count + "，实测 " + TargetLocals;
            if (mb.ExceptionHandlingClauses.Count != 0)
                return "G9061 锚点：目标方法出现异常块（" + mb.ExceptionHandlingClauses.Count + "），结构已变";

            // ── 反射成员：非空 + 极性 ──────────────────────────────────────
            FieldInfo fg = allowGuestsField;
            if (fg == null) return "G9061 反射成员缺失：allowGuests";
            if (fg.IsStatic) return "G9061 allowGuests 极性错误：实测为实例字段";
            if (fg.FieldType != typeof(bool)) return "G9061 allowGuests 类型异常：" + fg.FieldType.FullName;

            FieldInfo fm = autoUseModeField;
            if (fm == null) return "G9061 反射成员缺失：autoUseMode";
            if (fm.IsStatic) return "G9061 autoUseMode 极性错误：实测为实例字段";
            if (fm.FieldType != typeof(CompNeuralSupercharger.AutoUseMode))
                return "G9061 autoUseMode 类型异常：" + fm.FieldType.FullName;

            FieldInfo fp = preferredField;
            if (fp == null) return "G9061 反射成员缺失：PreceptDefOf::NeuralSupercharge_Preferred";
            if (!fp.IsStatic) return "G9061 NeuralSupercharge_Preferred 极性错误：实测为静态字段";
            if (fp.FieldType != typeof(PreceptDef))
                return "G9061 NeuralSupercharge_Preferred 类型异常：" + fp.FieldType.FullName;

            // ── Prefix 签名（含形参名校验：注入名必须逐字等于宿主字段名）──────
            MethodInfo p = prefixMethod;
            if (p == null) return "G9061 Prefix 方法缺失";
            if (!p.IsStatic) return "G9061 Prefix 必须为静态方法";
            if (p.ReturnType != typeof(bool))
                return "G9061 Prefix 返回类型异常：" + p.ReturnType.FullName + "，要求 System.Boolean";
            if (ParamType(p, "__instance") != compType)
                return "G9061 Prefix 缺 __instance 或类型不符（实例方法必须用 __instance，不得绑 __0/__1）";
            if (ParamType(p, "pawn") != typeof(Pawn))
                return "G9061 Prefix 缺 pawn 形参或类型不符";
            if (ParamType(p, "___" + fg.Name) != typeof(bool))
                return "G9061 形参名校验：Prefix 未按宿主字段名注入 ___" + fg.Name;
            if (ParamType(p, "___" + fm.Name) != typeof(CompNeuralSupercharger.AutoUseMode))
                return "G9061 形参名校验：Prefix 未按宿主字段名注入 ___" + fm.Name;
            if (ParamType(p, "__result") != typeof(bool).MakeByRefType())
                return "G9061 Prefix 缺 ref bool __result";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9061 锚点：CanAutoUse codeSize=" + cs + "，实测 " + TargetCodeSize + "（宿主改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9061 锚点：CanAutoUse 指令数=" + ins + "，实测 " + TargetInsns;
            int cLodger = S062IlScan.CountCall(t, "IsQuestLodger", "QuestUtility");
            if (cLodger != TargetLodgerCalls)
                return "G9061 锚点：QuestUtility::IsQuestLodger=" + cLodger + "，实测 " + TargetLodgerCalls;
            int cIdeo = S062IlScan.CountCall(t, "get_Ideo", "Pawn");
            if (cIdeo != TargetIdeoCalls)
                return "G9061 锚点：Pawn::get_Ideo=" + cIdeo + "，实测 " + TargetIdeoCalls + "（本模块的消除对象即此处两次）";
            int cPrecept = S062IlScan.CountCall(t, "HasPrecept", "Ideo");
            if (cPrecept != TargetPreceptCalls)
                return "G9061 锚点：Ideo::HasPrecept=" + cPrecept + "，实测 " + TargetPreceptCalls;
            int cLog = S062IlScan.CountCall(t, "Error", "Log");
            if (cLog != TargetLogErrorCalls)
                return "G9061 锚点：Verse.Log::Error=" + cLog + "，实测 " + TargetLogErrorCalls;
            int cCtor = S062IlScan.CountCall(t, ".ctor", "DefaultInterpolatedStringHandler");
            if (cCtor != TargetHandlerCtorCalls)
                return "G9061 锚点：插值 handler 构造=" + cCtor + "，实测 " + TargetHandlerCtorCalls;
            int cLit = S062IlScan.CountCall(t, "AppendLiteral", "DefaultInterpolatedStringHandler");
            if (cLit != TargetAppendLiteralCalls)
                return "G9061 锚点：AppendLiteral=" + cLit + "，实测 " + TargetAppendLiteralCalls;
            int cFmt = S062IlScan.CountCall(t, "AppendFormatted", "DefaultInterpolatedStringHandler");
            if (cFmt != TargetAppendFormattedCalls)
                return "G9061 锚点：AppendFormatted=" + cFmt + "，实测 " + TargetAppendFormattedCalls;
            int cToStr = S062IlScan.CountCall(t, "ToStringAndClear", "DefaultInterpolatedStringHandler");
            if (cToStr != TargetToStringAndClearCalls)
                return "G9061 锚点：ToStringAndClear=" + cToStr + "，实测 " + TargetToStringAndClearCalls;
            int fAllow = S062IlScan.CountField(t, "allowGuests", "CompNeuralSupercharger");
            if (fAllow != TargetAllowGuestsReads)
                return "G9061 锚点：allowGuests 访问=" + fAllow + "，实测 " + TargetAllowGuestsReads;
            int fMode = S062IlScan.CountField(t, "autoUseMode", "CompNeuralSupercharger");
            if (fMode != TargetAutoUseModeReads)
                return "G9061 锚点：autoUseMode 访问=" + fMode + "，实测 " + TargetAutoUseModeReads;
            int fPref = S062IlScan.CountField(t, "NeuralSupercharge_Preferred", "PreceptDefOf");
            if (fPref != TargetPreferredReads)
                return "G9061 锚点：NeuralSupercharge_Preferred 访问=" + fPref + "，实测 " + TargetPreferredReads;
            int oSwitch = S062IlScan.CountOp(t, "switch");
            if (oSwitch != TargetSwitchOps)
                return "G9061 锚点：switch=" + oSwitch + "，实测 " + TargetSwitchOps;
            int oRet = S062IlScan.CountOp(t, "ret");
            if (oRet != TargetRetOps)
                return "G9061 锚点：ret=" + oRet + "，实测 " + TargetRetOps;
            int oBrfalse = S062IlScan.CountOp(t, "brfalse.s");
            if (oBrfalse != TargetBrfalseOps)
                return "G9061 锚点：brfalse.s=" + oBrfalse + "，实测 " + TargetBrfalseOps;
            int oBrtrue = S062IlScan.CountOp(t, "brtrue.s");
            if (oBrtrue != TargetBrtrueOps)
                return "G9061 锚点：brtrue.s=" + oBrtrue + "，实测 " + TargetBrtrueOps;
            int oBr = S062IlScan.CountOp(t, "br.s");
            if (oBr != TargetBrOps)
                return "G9061 锚点：br.s=" + oBr + "，实测 " + TargetBrOps;

            // ── 结构锚点（逐条走读，不只靠计数）──────────────────────────
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9061 锚点：CanAutoUse IL 解码失败（" + derr + "）";
            if (decoded.Count != TargetInsns)
                return "G9061 锚点：解码后指令数=" + decoded.Count + "，实测 " + TargetInsns;
            if (decoded[0].Op != OpCodes.Ldarg_0)
                return "G9061 锚点：首条不是 ldarg.0";
            if (decoded[1].Op != OpCodes.Ldfld)
                return "G9061 锚点：第二条不是 ldfld";
            FieldInfo firstField = decoded[1].Operand as FieldInfo;
            if (firstField == null || firstField.Name != fg.Name)
                return "G9061 锚点：首读字段不是 allowGuests";

            int swAt = -1;
            for (int i = 0; i < decoded.Count; i++)
            {
                if (decoded[i].Op != OpCodes.Switch) continue;
                swAt = i;
                break;
            }
            if (swAt < 3)
                return "G9061 锚点：switch 缺失或位置异常（下标 " + swAt + "）";
            if (swAt + 4 >= decoded.Count)
                return "G9061 锚点：switch 位置过于靠后（下标 " + swAt + "）";
            if (decoded[swAt].Op.OperandType != OperandType.InlineSwitch)
                return "G9061 锚点：switch 操作数形态异常";
            if (decoded[swAt - 1].Op != OpCodes.Ldloc_0)
                return "G9061 锚点：switch 前一条不是 ldloc.0";
            if (decoded[swAt - 2].Op != OpCodes.Stloc_0)
                return "G9061 锚点：switch 前两条不是 stloc.0";
            FieldInfo modeLoad = decoded[swAt - 3].Operand as FieldInfo;
            if (decoded[swAt - 3].Op != OpCodes.Ldfld || modeLoad == null || modeLoad.Name != fm.Name)
                return "G9061 锚点：switch 分派源不是 ldfld autoUseMode";
            if (decoded[swAt + 1].Op != OpCodes.Br_S)
                return "G9061 锚点：switch 之后不是 br.s（default 分支结构已变）";
            if (decoded[swAt + 2].Op != OpCodes.Ldc_I4_0 || decoded[swAt + 3].Op != OpCodes.Ret)
                return "G9061 锚点：switch 首分支体不是 ldc.i4.0/ret（NoAutoUse -> false 已变）";
            if (decoded[swAt + 4].Op != OpCodes.Ldarg_1)
                return "G9061 锚点：switch 次分支入口不是 ldarg.1（AutoUseWithDesire 已变）";
            int trueAt = -1;
            for (int i = 0; i < decoded.Count - 1; i++)
                if (decoded[i].Op == OpCodes.Ldc_I4_1 && decoded[i + 1].Op == OpCodes.Ret) trueAt = i;
            if (trueAt < 0)
                return "G9061 锚点：未找到 AutoUseForEveryone 的 ldc.i4.1/ret";

            int i1 = -1, i2 = -1;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase g = decoded[i].Operand as MethodBase;
                if (g == null || g.Name != "get_Ideo") continue;
                if (i1 < 0) i1 = i; else i2 = i;
            }
            if (i1 < 0 || i2 < 0)
                return "G9061 锚点：未找到两次 Pawn::get_Ideo 调用";
            if (i2 + 1 >= decoded.Count)
                return "G9061 锚点：第二次 get_Ideo 位于方法末尾，结构已变";
            if (i2 - i1 != 3)
                return "G9061 锚点：两次 get_Ideo 间距=" + (i2 - i1) + "，实测 3（中间应夹 brfalse.s + ldarg.1）";
            if (decoded[i1 + 1].Op != OpCodes.Brfalse_S)
                return "G9061 锚点：两次 get_Ideo 之间不是 brfalse.s（判空短路结构已变）";
            if (decoded[i1 + 2].Op != OpCodes.Ldarg_1)
                return "G9061 锚点：两次 get_Ideo 之间不是 ldarg.1";
            if (decoded[i2 + 1].Op != OpCodes.Ldsfld)
                return "G9061 锚点：第二次 get_Ideo 之后不是 ldsfld";
            FieldInfo prefLoad = decoded[i2 + 1].Operand as FieldInfo;
            if (prefLoad == null || prefLoad.Name != fp.Name)
                return "G9061 锚点：get_Ideo 之后读的不是 NeuralSupercharge_Preferred";
            int iLog = -1;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase g = decoded[i].Operand as MethodBase;
                if (g != null && g.Name == "Error" && S062IlScan.TypeIs(g.DeclaringType, "Log")) iLog = i;
            }
            if (iLog < 1)
                return "G9061 锚点：未找到 Log::Error";
            if (decoded[iLog].Op != OpCodes.Call)
                return "G9061 锚点：Log::Error 不是 call";
            if (decoded[iLog - 1].Op != OpCodes.Call)
                return "G9061 锚点：Log::Error 之前不是 ToStringAndClear";

            // ── 负对照：判据必须能 fail，否则是恒真闸 ──────────────────────
            if (AccessTools.Method(compType, "CanAutoUseX", new Type[] { typeof(Pawn) }) != null)
                return "G9061 负对照失守：编造方法 CanAutoUseX 竟然存在（判据空转）";
            if (AccessTools.Field(compType, "allowGuestsX") != null)
                return "G9061 负对照失守：编造字段 allowGuestsX 竟然存在（判据空转）";
            return null;
        }

        public static string Report()
        {
            return "G9061 接管=" + hits + "｜故障回落=" + guardedFallbacks;
        }
    }
}
