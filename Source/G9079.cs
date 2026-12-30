// ============================================================================
// G9079 · 折叠区悬停提示 ShowCollapsedTooltip(...)：按(折叠数, 总耗时)记忆提示文本，
//          悬停同一折叠区时不再每帧重建插值串、不再产生两次字符串分配
//   S1_P042（Tier_S1_Fast）· 批次 Batch_06 [102/174] · 频率 ON_DEMAND

//   ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::

//

//   Verse.ProfilerUI.ProfilerFlamechartWidget::ShowCollapsedTooltip

//     形参: (0) UnityEngine.Vector2 position   (1) ref CollapsedRun run

















//     ProfilerFlamechartWidget::ClearHover = private 实例方法（本模块经缓存委托调用）。

//
// ---- 成本本体：每次调用重建同一段提示文本 -----------------------------------
//   tooltipText 的内容只是 (run.count, run.totalMicroseconds) 的纯函数：
//     常量字面量 4 条 + 两个字段读 + 两个常量格式串（"n0" / "0.000" / " "）+ AppendMs 的固定参数。
//   每调一次产生**两处堆分配**：AppendFormatted<int> 的 ToStringAndClear 出的插值串、
//   以及末尾 StringBuilder::ToString 出的最终串；另有一次 handler 构造与数次 Append。
//   UpdateTooltip 在鼠标停在同一个折叠区期间是**每帧**调本方法（ON_DEMAND 门控在上游），
//   而内容在这段时间里完全不变 => 重建是纯重复工作。
//
// ---- 机制（前缀记忆 + 后缀记账）---------------------------------------------
//   ① 前缀先做零副作用判定：State 激活、委托就绪、上次结果有效、
//      (count, totalMicroseconds) 与记忆键逐字相等、且 tooltipText 仍**就是**记忆里那只串
//      （引用相等，防别处改过该字段）；
//   ② 全部命中才接管：调用一次 ClearHover()（与原方法同一副作用、同样只调一次），
//      把 tooltipText 写回记忆串，并把共享 Scratch 复原成原方法结束时的内容（Clear+Append 记忆串，
//      只是一次拷贝、不分配），随后 return false 跳体；
//   ③ 任一不命中：return true，原方法逐字执行，后缀把本次 (count, total) 与产出的串记进记忆。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 文本：命中时写入的是原方法在同一 (count, total) 上会生成的同一内容串；
//     字符串不可变且按值比较，任何消费方读到的内容逐字相同（复用同一实例不可观测）。

//     hoverPauseIndex / hoverRectVisible / pauseBandVisible 七个字段，**不读也不写 tooltipText**、
//     不碰 run；故本模块把「先判记忆再调 ClearHover」与原序「先 ClearHover 再算文本」等价，
//     且两条路径下 ClearHover 都恰好被调用一次（不重复调用）。

//   4 写入面：tooltipText 是 UI 状态字段，不写任何存档；无 Rand 调用点；全程主线程。
//   5 失效：count / total 变、tooltipText 被别处改过、记忆无效 => 一律回原方法重算，绝不返回近似值。
//   6 异常：前缀/后缀各自 try/catch，出错只记故障并 return true / 不记账，绝不 return false。
//
// ---- 覆盖边界（不夸大）-----------------------------------------------------
//   只消除「同一折叠区连续悬停时重复重建文本」的成本；首次悬停、内容变化、以及
//   ClearHover 与 AppendMs 自身的语义一字未改，全部保留。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9079", "折叠区悬停提示：按(折叠数,总耗时)记忆文本，不再每帧重建插值串", 1, HostGen.V17)]
    public static class G9079
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=manifest行号（836）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 833;

        public const string ContractId =
            "G9079.VC-RH-PROFILER_FLAMECHART_TEXT_FORMAT.collapsed-tooltip-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::"
            + "ShowCollapsedTooltip(UnityEngine.Vector2,ref Verse.ProfilerUI.ProfilerFlamechartWidget+CollapsedRun)@0x06003D70"
            + "（1.7 当前程序集实测：实例方法 / codeSize 131 / 42 条指令 / calls 10 / newobj 0 / 无分支 / 返回 void）。"
            + "消除的成本：tooltipText 只是 (run.count, run.totalMicroseconds) 的纯函数，而每次调用都重建一遍——"
            + "插值 handler 的 ToStringAndClear 与末尾 StringBuilder::ToString 两处堆分配、外加多次 Append，"
            + "鼠标停在同一折叠区期间每帧重复。"
            + "做法：前缀在 (count,total) 与记忆键逐字相等且 tooltipText 仍是记忆串（引用相等）时，"
            + "调用一次 ClearHover 后写回记忆串、复原 Scratch 内容并跳体；否则放行原方法并由后缀记账。"
            + "行为严格等价依据：命中写回的是原方法在同一输入上会生成的同一内容串（字符串不可变、按值比较）；"
            + "ClearHover 当前 IL 只写七个 hover 字段，不读不写 tooltipText、不碰 run，故前置判定与调用次序可换且两条路径各调用一次；"
            + "Scratch 后态用 Clear+Append 复原；count/total 变或字段被别处改过即失效重算；主线程、无 Rand、无存档写入。"
            + "安全阀：宿主形态漂移、记忆无效、字段被改、任一守卫失败或补丁体抛异常时一律 return true 交还原生执行（绝不 return false）。"
            + "触发条件：鼠标悬停在火焰图折叠区上时由 UpdateTooltip 调用。";

        // ── 1.7 当前程序集实测锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 131;
        private const int TargetInsns = 42;
        private const int TargetClearHoverCalls = 1;
        private const int TargetScratchLoads = 1;
        private const int TargetRunCountReads = 1;
        private const int TargetRunTotalReads = 1;
        private const int TargetTooltipTextWrites = 1;
        private const int TargetAppendMsCalls = 1;
        private const int TargetHandlerCtorCalls = 1;
        private const int TargetAppendLiteralCalls = 1;
        private const int TargetAppendFormattedCalls = 1;
        private const int TargetToStringAndClearCalls = 1;
        private const int TargetBuilderClearCalls = 1;
        private const int TargetBuilderAppendCalls = 2;
        private const int TargetObjectToStringCalls = 1;
        private const int TargetRetOps = 1;

        private static Type widgetType;
        private static Type runType;
        private static MethodInfo targetMethod;
        private static MethodInfo clearHoverMethod;
        private static Action<ProfilerFlamechartWidget> clearHover;
        // CollapsedRun 是不可访问的嵌套类型：只能在运行期反射取 Type，故按 __1 注入（每次调用一次装箱），
        // 再用下面两个运行期构造的访问器读字段（读取本身不再装箱）。
        private static Func<object, int> getCount;
        private static Func<object, double> getTotal;
        private static bool resolved;

        // ── 记忆（键 = 决定文本的全部输入；值 = 原方法产出的串本体）──
        private static bool memoValid;
        private static int memoCount;
        private static double memoTotal;
        private static string memoText;
        private static string memoCulture;

        // ── 真实运行时读数（Report）──
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径重试反射
            try
            {
                widgetType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
                if (widgetType == null) return;
                runType = AccessTools.Inner(widgetType, "CollapsedRun");
                if (runType == null) return;
                FieldInfo fc = runType.GetField("count", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                FieldInfo ft = runType.GetField("totalMicroseconds", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (fc != null) getCount = BuildFieldGetter<int>(runType, fc);
                if (ft != null) getTotal = BuildFieldGetter<double>(runType, ft);
                targetMethod = AccessTools.Method(widgetType, "ShowCollapsedTooltip",
                    new Type[] { typeof(Vector2), runType.MakeByRefType() }, null);
                clearHoverMethod = AccessTools.Method(widgetType, "ClearHover", Type.EmptyTypes, null);
                if (clearHoverMethod != null)
                    clearHover = (Action<ProfilerFlamechartWidget>)Delegate.CreateDelegate(
                        typeof(Action<ProfilerFlamechartWidget>), clearHoverMethod);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                clearHoverMethod = null;
                clearHover = null;
                if (State != null) State.Reason = "G9079 解析失败/" + Gate.Desc(ex);
            }
        }

        // 运行期构造字段读取器：宿主嵌套类型不可在编译期命名，用不了强类型 lambda，
        
        private static Func<object, TResult> BuildFieldGetter<TResult>(Type ownerType, FieldInfo field)
        {
            DynamicMethod dm = new DynamicMethod("G9079_get_" + field.Name, typeof(TResult),
                new Type[] { typeof(object) }, typeof(G9079).Module, true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Unbox_Any, ownerType);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<object, TResult>)dm.CreateDelegate(typeof(Func<object, TResult>));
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
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9079), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9079), "Postfix", null, null);
            if (pre == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: post != null ? new HarmonyMethod(post) : null);
        }

        // =================================================================
        // Prefix：命中记忆则接管，否则放行。
        
        //   ⛔ catch 里绝不 return false。
        // =================================================================
        [HarmonyPrefix]
        private static bool Prefix(ProfilerFlamechartWidget __instance,
            object __1,
            ref string ___tooltipText, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || clearHover == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (__1 == null || getCount == null || getTotal == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                // ① 零副作用判定：任一不满足即放行原方法。
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (getCount(__1) != memoCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (getTotal(__1) != memoTotal) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memoCulture != CultureInfo.CurrentCulture.Name) { if (meter) ModuleProbe.Miss(Slot); return true; } // 文本经 n0/0.000 格式化，随区域变化
                if (!ReferenceEquals(___tooltipText, memoText)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ② 命中：先做与原方法同一件副作用（且只做一次），再复原可观测后态。
                clearHover(__instance);
                ___tooltipText = memoText;
                StringBuilder scratch = ProfilerGui.Scratch;
                if (scratch != null)
                {
                    scratch.Clear();
                    scratch.Append(memoText);
                }
                __state = 1;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9079", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        // =================================================================
        // Postfix：只在原体真的跑过时记账（__state==0）。
        // =================================================================
        [HarmonyPostfix]
        private static void Postfix(object __1,
            ref string ___tooltipText, int __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__1 == null || getCount == null || getTotal == null) return;
            try
            {
                if (___tooltipText == null) { memoValid = false; return; }
                memoCount = getCount(__1);
                memoTotal = getTotal(__1);
                memoText = ___tooltipText;
                memoCulture = CultureInfo.CurrentCulture.Name;
                memoValid = true;
                misses++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9079", e);
                guardedFallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9079 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (widgetType == null)
                return "G9079 目标类型缺失：Verse.ProfilerUI.ProfilerFlamechartWidget";
            if (runType == null)
                return "G9079 嵌套类型缺失：ProfilerFlamechartWidget+CollapsedRun";
            if (!runType.IsValueType)
                return "G9079 CollapsedRun 不再是值类型";
            if (runType.DeclaringType != widgetType)
                return "G9079 CollapsedRun 不再是 ProfilerFlamechartWidget 的嵌套类型";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9079 目标方法缺失：ShowCollapsedTooltip(Vector2, ref CollapsedRun)";
            if (t.DeclaringType != widgetType)
                return "G9079 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9079 目标极性错误：当前程序集实测 ShowCollapsedTooltip 为实例方法（mdStatic=False），必须用 __instance";
            if (t.ReturnType != typeof(void))
                return "G9079 目标返回类型异常：" + t.ReturnType.FullName + "，当前程序集实测 void";

            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2)
                return "G9079 目标形参数=" + ps.Length + "，当前程序集实测 2";
            if (ps[0].ParameterType != typeof(Vector2) || ps[0].Name != "position")
                return "G9079 形参0 异常：要求 UnityEngine.Vector2 position（现为 " + ps[0].ParameterType.Name + " " + ps[0].Name + "）";
            if (ps[1].ParameterType != runType.MakeByRefType())
                return "G9079 形参1 异常：要求 ref CollapsedRun（现为 " + ps[1].ParameterType.Name + "）";
            if (ps[1].Name != "run")
                return "G9079 形参1 名异常：" + ps[1].Name + "，当前程序集实测 run（Prefix 形参必须逐字一致）";

            // ── 反射成员：非空 + 极性 ──
            MethodInfo ch = clearHoverMethod;
            if (ch == null)
                return "G9079 反射成员缺失：ProfilerFlamechartWidget::ClearHover()";
            if (ch.IsStatic) return "G9079 ClearHover 极性错误：当前程序集实测为实例方法";
            if (ch.ReturnType != typeof(void) || ch.GetParameters().Length != 0)
                return "G9079 ClearHover 签名异常：要求 void ClearHover()";
            if (clearHover == null)
                return "G9079 ClearHover 委托未建成（Delegate.CreateDelegate 失败）";

            FieldInfo fCount = runType.GetField("count", BindingFlags.Public | BindingFlags.Instance);
            FieldInfo fTotal = runType.GetField("totalMicroseconds", BindingFlags.Public | BindingFlags.Instance);
            if (fCount == null || fCount.FieldType != typeof(int) || fCount.IsStatic)
                return "G9079 记忆键字段异常：CollapsedRun::count 不再是实例 int";
            if (fTotal == null || fTotal.FieldType != typeof(double) || fTotal.IsStatic)
                return "G9079 记忆键字段异常：CollapsedRun::totalMicroseconds 不再是实例 double";

            FieldInfo fTooltip = widgetType.GetField("tooltipText", BindingFlags.NonPublic | BindingFlags.Instance);
            if (fTooltip == null)
                return "G9079 目标字段缺失：ProfilerFlamechartWidget::tooltipText";
            if (fTooltip.IsStatic || fTooltip.FieldType != typeof(string))
                return "G9079 tooltipText 形态异常：要求实例 string 字段";

            FieldInfo fScratch = typeof(ProfilerGui).GetField("Scratch", BindingFlags.Public | BindingFlags.Static);
            if (fScratch == null || !fScratch.IsStatic || fScratch.FieldType != typeof(StringBuilder))
                return "G9079 ProfilerGui::Scratch 形态异常：要求 public static StringBuilder";

            MethodInfo pre = AccessTools.Method(typeof(G9079), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9079 Prefix 方法签名异常";
            if (ParamType(pre, "__instance") != widgetType)
                return "G9079 Prefix 缺 __instance 或类型不符（实例方法必须用 __instance，不得绑 __0/__1）";
            if (ParamType(pre, "__1") != typeof(object))
                return "G9079 Prefix 必须按索引注入 object __1（CollapsedRun 不可访问，禁止直接声明该类型）";
            if (getCount == null || getTotal == null)
                return "G9079 运行期字段读取器未建成（DynamicMethod 失败）";
            if (ParamType(pre, "___tooltipText") != typeof(string).MakeByRefType())
                return "G9079 Prefix 形参名机械校验：未按宿主字段名注入 ref ___tooltipText";
            if (ParamType(pre, "__state") != typeof(int).MakeByRefType())
                return "G9079 Prefix 缺 out int __state";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9079 锚点：ShowCollapsedTooltip codeSize=" + cs + "，1.7 实测 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9079 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cCh = S062IlScan.CountCall(t, "ClearHover", "ProfilerFlamechartWidget");
            if (cCh != TargetClearHoverCalls)
                return "G9079 锚点：ClearHover=" + cCh + "，1.7 实测 " + TargetClearHoverCalls;
            int fScr = S062IlScan.CountField(t, "Scratch", "ProfilerGui");
            if (fScr != TargetScratchLoads)
                return "G9079 锚点：Scratch 访问=" + fScr + "，1.7 实测 " + TargetScratchLoads;
            int fCnt = S062IlScan.CountField(t, "count", "CollapsedRun");
            if (fCnt != TargetRunCountReads)
                return "G9079 锚点：CollapsedRun::count 访问=" + fCnt + "，1.7 实测 " + TargetRunCountReads;
            int fTot = S062IlScan.CountField(t, "totalMicroseconds", "CollapsedRun");
            if (fTot != TargetRunTotalReads)
                return "G9079 锚点：CollapsedRun::totalMicroseconds 访问=" + fTot + "，1.7 实测 " + TargetRunTotalReads;
            int wTxt = S062IlScan.CountField(t, "tooltipText", "ProfilerFlamechartWidget");
            if (wTxt != TargetTooltipTextWrites)
                return "G9079 锚点：tooltipText 访问=" + wTxt + "，1.7 实测 " + TargetTooltipTextWrites;
            int cMs = S062IlScan.CountCall(t, "AppendMs", "ProfilerTreeModel");
            if (cMs != TargetAppendMsCalls)
                return "G9079 锚点：AppendMs=" + cMs + "，1.7 实测 " + TargetAppendMsCalls;
            int cCtor = S062IlScan.CountCall(t, ".ctor", "DefaultInterpolatedStringHandler");
            if (cCtor != TargetHandlerCtorCalls)
                return "G9079 锚点：插值 handler 构造=" + cCtor + "，1.7 实测 " + TargetHandlerCtorCalls;
            int cLit = S062IlScan.CountCall(t, "AppendLiteral", "DefaultInterpolatedStringHandler");
            if (cLit != TargetAppendLiteralCalls)
                return "G9079 锚点：AppendLiteral=" + cLit + "，1.7 实测 " + TargetAppendLiteralCalls;
            int cFmt = S062IlScan.CountCall(t, "AppendFormatted", "DefaultInterpolatedStringHandler");
            if (cFmt != TargetAppendFormattedCalls)
                return "G9079 锚点：AppendFormatted=" + cFmt + "，1.7 实测 " + TargetAppendFormattedCalls;
            int cTsc = S062IlScan.CountCall(t, "ToStringAndClear", "DefaultInterpolatedStringHandler");
            if (cTsc != TargetToStringAndClearCalls)
                return "G9079 锚点：ToStringAndClear=" + cTsc + "，1.7 实测 " + TargetToStringAndClearCalls;
            int cClr = S062IlScan.CountCall(t, "Clear", "StringBuilder");
            if (cClr != TargetBuilderClearCalls)
                return "G9079 锚点：StringBuilder::Clear=" + cClr + "，1.7 实测 " + TargetBuilderClearCalls;
            int cApp = S062IlScan.CountCall(t, "Append", "StringBuilder");
            if (cApp != TargetBuilderAppendCalls)
                return "G9079 锚点：StringBuilder::Append=" + cApp + "，1.7 实测 " + TargetBuilderAppendCalls;
            int cOts = S062IlScan.CountCall(t, "ToString", "Object");
            if (cOts != TargetObjectToStringCalls)
                return "G9079 锚点：Object::ToString=" + cOts + "，1.7 实测 " + TargetObjectToStringCalls;
            int oRet = S062IlScan.CountOp(t, "ret");
            if (oRet != TargetRetOps)
                return "G9079 锚点：ret=" + oRet + "，1.7 实测 " + TargetRetOps;

            // ── 结构锚点（逐条走读，不只靠计数）──
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9079 锚点：IL 解码失败（" + derr + "）";
            if (decoded.Count != TargetInsns)
                return "G9079 锚点：解码后指令数=" + decoded.Count + "，1.7 实测 " + TargetInsns;
            if (decoded[0].Op != OpCodes.Ldarg_0)
                return "G9079 锚点：首条不是 ldarg.0";
            if (decoded[1].Op != OpCodes.Call)
                return "G9079 锚点：第二条不是 call ClearHover";
            MethodBase first = decoded[1].Operand as MethodBase;
            if (first == null || first.Name != "ClearHover" || !S062IlScan.TypeIs(first.DeclaringType, "ProfilerFlamechartWidget"))
                return "G9079 锚点：第二条不是 ClearHover()";
            if (decoded[2].Op != OpCodes.Ldsfld)
                return "G9079 锚点：第三条不是 ldsfld Scratch";
            FieldInfo scratchLoad = decoded[2].Operand as FieldInfo;
            if (scratchLoad == null || scratchLoad.Name != "Scratch")
                return "G9079 锚点：第三条读的不是 ProfilerGui::Scratch";
            if (decoded[decoded.Count - 1].Op != OpCodes.Ret)
                return "G9079 锚点：末条不是 ret";
            if (decoded[decoded.Count - 2].Op != OpCodes.Stfld)
                return "G9079 锚点：倒数第二条不是 stfld tooltipText";
            FieldInfo txtWrite = decoded[decoded.Count - 2].Operand as FieldInfo;
            if (txtWrite == null || txtWrite.Name != "tooltipText")
                return "G9079 锚点：倒数第二条写的不是 tooltipText";

            // ── 负对照：判据必须能 fail，否则是恒真校验 ──
            if (AccessTools.Method(widgetType, "ShowCollapsedTooltipX",
                    new Type[] { typeof(Vector2), runType.MakeByRefType() }, null) != null)
                return "G9079 负对照失守：编造方法 ShowCollapsedTooltipX 竟然存在（判据空转）";
            if (runType.GetField("countX", BindingFlags.Public | BindingFlags.Instance) != null)
                return "G9079 负对照失守：编造字段 countX 竟然存在（判据空转）";
            return null;
        }

        private static Type ParamType(MethodInfo m, string name)
        {
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].Name == name) return ps[i].ParameterType;
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            guardedFallbacks = 0;
            memoValid = false;
            memoText = null;
        }

        public static string Report()
        {
            return "G9079 命中=" + hits + "｜未命中=" + misses + "｜故障回落=" + guardedFallbacks
                 + "｜记忆有效=" + memoValid + "｜目标数=" + Targets().Length;
        }
    }
}
