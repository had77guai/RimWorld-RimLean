// ============================================================================
// G9179 · ThingSetMaker_Count::CanGenerateSub(ThingSetMakerParams)
//   候选定义集只构造一次：同一 parms 的候选管线不再被第二次全量枚举
//   S1_P086（Tier_S1_Fast）· 原批 Batch_08 [001/185] · 频率 COLD_BOOT

//   ExactKey: Assembly-CSharp::RimWorld.ThingSetMaker_Count::

//



//   返回 bool · codeSize 156 · 53 条指令 · calls 12 · linq 1 · back_branches 0











//                       countRange.HasValue ? countRange.GetValueOrDefault().max : 1



//   ⇒ 等价 C#：




//                 parms.techLevel.GetValueOrDefault(), parms.maxTotalMass.Value,
//                 parms.countRange.HasValue ? parms.countRange.GetValueOrDefault().max : 1))



//   实测 156 / 53 / 12 / 1 / 0，逐项吻合。零 Rand 调用（全表 53 条指令内无 Rand 成员）。
//
// ---- 成本本体 ---------------------------------------------------------------

//   每次调用都 new 一个 <>c__DisplayClass3_0 闭包、读 parms.filter.AllowedThingDefs、
//   按 techLevel 套一层 Enumerable.Where、必要时扫 PawnsFinder 求 highestTitle、再套两层 Where。
//   原方法在「maxTotalMass 有值且不是 float.MaxValue」的分支里把这条管线构造两次：
//   第一次只为 .Any()（只取 1 个元素），第二次整条交给 PossibleToWeighNoMoreThan 全量枚举。
//   第二次构造（闭包 + 三层 Where + 可能的 PawnsFinder 扫描）是完全重复的工作。
//
// ---- 机制 -------------------------------------------------------------------
//   只在上述分支接管：用一次 AllowedThingDefs 的结果物化到 [ThreadStatic] 缓冲，
//   随后 .Any() 判定与 PossibleToWeighNoMoreThan 的全量枚举都消费同一份快照，
//   不再第二次构造管线。其余分支（maxTotalMass 无值或恰为 float.MaxValue）一律 return true，
//   原方法逐字执行，零额外开销。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 返回 bool：三条早退（空集 / countRange.max<=0 / 超重）与末尾 true 逐条镜像原判定，
//     参数取值表达式与原 IL 逐条对应（含 countRange 无值时第 4 参取 1）。
//   2 候选序列：快照按原序列的同一顺序、同一元素完整收录；GetAllowedThingDefs 是纯只读过滤
//     （只读 DefDatabase 与 parms 条件，零写字段、零 Rand、零事件），单次调用内游戏状态不变 ⇒
//     物化一次与枚举两次所得元素序列逐项相同。

//     GetMinMass/Mathf.Min，零 Rand；本方法体内亦零 Rand ⇒ 不存在改变随机序列的面。
//   4 写入面：零字段写入、零全局状态写入、不返回池化引用、无 Scribe 存档写入；全程主线程。
//   5 缓冲：try/finally 退出即 Clear()（List<T>.Clear 对引用类型显式清数组，不滞留 ThingDef），
//     嵌套深度保护下重入改用自己的新 List。
//   6 异常：catch 一律 return true 交还原生执行；原方法在此分支亦无任何先置副作用，重跑安全。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   只消除「同一分支内第二次构造候选管线并重复筛选」这一项；
//   PossibleToWeighNoMoreThan 自身的全量枚举与 GetMinMass 计算是语义必需，未消除；
//   .Any() 的迭代器分配保留（改为在快照上判定，不再走原管线）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9179", "物集计数可行性判定：候选定义集单次构造复用，消除重复全库筛选", 1, HostGen.V17)]
    public static class G9179
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（875）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 874;

        public const string ContractId = "G9179.VC-RH-THINGSETMAKER_LINQ_ALLOC.cangeneratesub-single-pipeline.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.ThingSetMaker_Count::CanGenerateSub(RimWorld.ThingSetMakerParams)@0x0600B409"
            + "（1.7 实测：实例方法 mdStatic=False / 形参 parms / 返回 bool / codeSize 156 / 53 条指令 / calls 12 / linq 1 / back_branches 0）。"
            + "消除的成本：maxTotalMass 有值且不等于 float.MaxValue 的分支里，原方法对同一 parms 调用两次 AllowedThingDefs，"
            + "每次都重建 <>c__DisplayClass3_0 闭包与三层 Enumerable.Where 管线（必要时还扫一遍 PawnsFinder），"
            + "第一次只为 .Any 取一个元素，第二次才被 PossibleToWeighNoMoreThan 全量枚举。"
            + "做法：该分支内只构造一次候选序列并物化到线程静态缓冲，.Any 判定与质量可行性判定共用同一份快照；其余分支不介入、原方法逐字执行。"
            + "行为严格等价依据：候选序列为纯只读过滤（零写字段、零 Rand、零事件），物化一次与枚举两次所得元素顺序逐项相同；"
            + "三条早退与末尾 true 的参数取值表达式与原 IL 逐条对应；PossibleToWeighNoMoreThan 实际 IL 零 Rand，本方法体亦零 Rand；"
            + "零写入面、主线程、无存档写入、缓冲退出即清空且带重入深度保护。"
            + "安全阀：宿主形态漂移、候选序列不可得、任一守卫失败或补丁体抛异常时一律 return true 交还原生执行（绝不 return false）。"
            + "触发条件：物集生成前的可行性校验（大型任务、遗迹、商人库存批量物集）。";

        
        private const int TargetAllowedDefsCalls = 2;   // 同一 parms 被构造两次 = 本模块的前提
        private const int TargetAnyCalls = 1;
        private const int TargetPossibleCalls = 1;
        private const int TargetRetOps = 4;   

        private static MethodInfo targetMethod;
        private static MethodInfo mAllowedThingDefs;
        private static bool resolved;

        // 线程静态缓冲：单次调用内复用，退出即 Clear（不跨调用持有 ThingDef 引用）。
        // depth 用于嵌套重入保护：深度 > 0 时改用自己的新 List，绝不污染外层快照。
        [ThreadStatic] private static List<ThingDef> scratch;
        [ThreadStatic] private static int depth;

        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径重试反射
            try
            {
                targetMethod = AccessTools.Method(typeof(ThingSetMaker_Count), "CanGenerateSub",
                    new Type[] { typeof(ThingSetMakerParams) }, null);
                mAllowedThingDefs = AccessTools.Method(typeof(ThingSetMaker_Count), "AllowedThingDefs",
                    new Type[] { typeof(ThingSetMakerParams) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                mAllowedThingDefs = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 显式 Install(Harmony) 手动逐靶 Patch（Core.cs 分派优先走它），
        // 故本类不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9179), "Prefix", null, null);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        
        // AllowedThingDefs 是 protected 实例方法，不能直接点；按已解析 MethodInfo 调用以保留虚派发。
        private static IEnumerable<ThingDef> AllowedDefs(ThingSetMaker_Count inst, ThingSetMakerParams parms)
        {
            return (IEnumerable<ThingDef>)mAllowedThingDefs.Invoke(inst, new object[] { parms });
        }

        [HarmonyPrefix]
        private static bool Prefix(ThingSetMaker_Count __instance, ThingSetMakerParams parms, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (mAllowedThingDefs == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // 只在原方法会第二次构造候选管线的分支接管；其余分支零开销放行。
            if (!parms.maxTotalMass.HasValue || parms.maxTotalMass.GetValueOrDefault() == float.MaxValue) { if (meter) ModuleProbe.Fallback(Slot); return true; }

            List<ThingDef> buf = null;
            bool borrowed = false;
            bool entered = false;
            try
            {
                IEnumerable<ThingDef> defs = AllowedDefs(__instance, parms);
                if (defs == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (depth == 0)
                {
                    if (scratch == null) scratch = new List<ThingDef>(256);
                    scratch.Clear();
                    buf = scratch;
                    borrowed = true;
                }
                else buf = new List<ThingDef>();
                entered = true;
                depth++;
                foreach (ThingDef d in defs) buf.Add(d);
            }
            catch (Exception)
            {
                guardedFallbacks++;
                if (entered) depth--;
                if (borrowed && scratch != null) scratch.Clear();
                return true; // Fail-safe：任何异常必回落原生执行（此时尚无任何先置副作用）
            }

            // 缓冲必须在整段判定结束后才释放：finally 只包住消费快照的这一段。
            try
            {
                if (buf.Count == 0) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; } // 等价于 !Any()
                if (parms.countRange.HasValue && parms.countRange.GetValueOrDefault().max <= 0)
                { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                int max = parms.countRange.HasValue ? parms.countRange.GetValueOrDefault().max : 1;
                __result = ThingSetMakerUtility.PossibleToWeighNoMoreThan(
                    buf, parms.techLevel.GetValueOrDefault(), parms.maxTotalMass.Value, max);
                hits++;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            finally
            {
                if (entered) depth--;
                if (borrowed && scratch != null) scratch.Clear();
            }
        }

        private static Type ParamType(MethodInfo m, string name)
        {
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++) if (ps[i].Name == name) return ps[i].ParameterType;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9179 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9179 目标方法缺失：ThingSetMaker_Count::CanGenerateSub(ThingSetMakerParams)";
            if (t.DeclaringType != typeof(ThingSetMaker_Count))
                return "G9179 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9179 目标极性错误：实测 CanGenerateSub 为实例方法（mdStatic=False），必须用 __instance";
            if (t.ReturnType != typeof(bool))
                return "G9179 目标返回类型异常：" + t.ReturnType.FullName + "，实测 bool";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ThingSetMakerParams))
                return "G9179 目标形参异常：要求 (RimWorld.ThingSetMakerParams)";
            if (ps[0].Name != "parms")
                return "G9179 形参名异常：" + ps[0].Name + "，实测 parms（Prefix 形参必须逐字一致）";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9179 目标不在 Assembly-CSharp.dll";

            MethodInfo ad = mAllowedThingDefs;
            if (ad == null)
                return "G9179 反射成员缺失：ThingSetMaker_Count::AllowedThingDefs(ThingSetMakerParams)";
            if (ad.IsStatic)
                return "G9179 AllowedThingDefs 极性错误：实测为实例方法（mdFamily|mdVirtual）";
            if (ad.ReturnType != typeof(IEnumerable<ThingDef>))
                return "G9179 AllowedThingDefs 返回类型异常：" + ad.ReturnType.FullName;

            
            int cs = S062IlScan.CodeSize(t);
            if (cs <= 0) return "G9179 锚点失败：CanGenerateSub 方法体不可读";
            int cAllowed = S062IlScan.CountCall(t, "AllowedThingDefs", "ThingSetMaker_Count");
            if (cAllowed != TargetAllowedDefsCalls)
                return "G9179 锚点失败：AllowedThingDefs 调用点=" + cAllowed + "，本模块前提为 " + TargetAllowedDefsCalls;
            int cAny = S062IlScan.CountCall(t, "Any", "Enumerable");
            if (cAny != TargetAnyCalls)
                return "G9179 锚点失败：Enumerable.Any=" + cAny + "，1.7 实测 " + TargetAnyCalls;
            int cPos = S062IlScan.CountCall(t, "PossibleToWeighNoMoreThan", "ThingSetMakerUtility");
            if (cPos != TargetPossibleCalls)
                return "G9179 锚点失败：PossibleToWeighNoMoreThan=" + cPos + "，1.7 实测 " + TargetPossibleCalls;
            int cRet = S062IlScan.CountOp(t, "ret");
            if (cRet != TargetRetOps)
                return "G9179 锚点失败：ret=" + cRet + "，1.7 实测 " + TargetRetOps;

            // ── Prefix 签名 ──
            MethodInfo pre = AccessTools.Method(typeof(G9179), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9179 Prefix 方法签名异常";
            if (ParamType(pre, "__instance") != typeof(ThingSetMaker_Count))
                return "G9179 Prefix 缺 __instance 或类型不符（实例靶必须用 __instance，不得绑 __0/__1）";
            if (ParamType(pre, "parms") != typeof(ThingSetMakerParams))
                return "G9179 Prefix 形参名机械闸：未按宿主形参名注入 ThingSetMakerParams parms";
            if (ParamType(pre, "__result") != typeof(bool).MakeByRefType())
                return "G9179 Prefix 缺 ref bool __result";

            // ── 负对照 ──
            if (AccessTools.Method(typeof(ThingSetMaker_Count), "CanGenerateSub_G9179_FABRICATED", Type.EmptyTypes, null) != null)
                return "G9179 负对照失败：伪造方法名被解析到";

            return null;
        }

        public static string Report()
        {
            return "G9179 hits=" + hits + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
