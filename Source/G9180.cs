// ============================================================================
// G9180 · ThingSetMaker_Count::Generate(ThingSetMakerParams, List<Thing>)
//   候选定义集一次物化：循环内每次挑选都不再重跑三层筛选管线
//   S1_P086（Tier_S1_Fast）· 原批 Batch_08 [002/185] · 频率 COLD_BOOT

//   ExactKey: Assembly-CSharp::RimWorld.ThingSetMaker_Count::

//


//   形参: (1) RimWorld.ThingSetMakerParams parms   (2) System.Collections.Generic.List`1<Verse.Thing> outThings
//   返回 void · codeSize 235 · 89 条指令 · calls 14 · linq 1 · back_branches 1
//   局部槽（由 StandAloneSig 实际解码 10 个）：
//     [0] IEnumerable<ThingDef>（候选序列）[1] TechLevel [2] IntRange [3] float [4] int [5] float
//     [6] Nullable<IntRange> [7] int [8] ThingStuffPair [9] Thing




//                       parms.maxTotalMass.GetValueOrDefault(float.MaxValue) -> [3]














//   ⇒ 等价 C#：










//                 maxMass == float.MaxValue ? float.MaxValue : maxMass - num2, parms.qualityGenerator, out pair))








//   实测 235 / 89 / 14 / 1 / 1，逐项吻合。
//
// ---- 成本本体 ---------------------------------------------------------------


//   Enumerable.Where 后交 TryRandomElement / TryRandomElementByWeight，每次都要把整条
//   GetAllowedThingDefs 管线（闭包 + 三层 Where，必要时 PawnsFinder 扫描）重新走一遍。
//   循环跑 num 次（num = max(RandomInRange,1)），同一份候选集就被重复筛选 num 次。
//
// ---- 机制 -------------------------------------------------------------------
//   前缀先把候选序列物化进 [ThreadStatic] 缓冲（一次筛选），再以逐条镜像原方法体的方式执行：
//   .Any() 改为快照非空判定，循环里每次挑选都消费同一份快照。其余一切（Rand 调用点、
//   outThings 的 Add 次序、质量指派、重量累加）与原体逐条一致。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 候选序列：GetAllowedThingDefs 是纯只读过滤（零写字段、零 Rand、零事件），单次调用内
//     游戏状态不变 ⇒ 物化一次与每次重新枚举所得元素顺序逐项相同。

//     TryGetRandomThingWhichCanWeighNoMoreThan 每轮恰好一次，实参逐项相同。
//     传入 List 而非原管线不改变其内部路径：它总是先 Where(candidates) 再交 TryRandomElement /
//     TryRandomElementByWeight（实际 IL 实读：两处拿到的都是 Where 迭代器，永远走不到


//   4 写入面：不写任何宿主字段、不改 Rand 状态、无 Scribe 存档写入；主线程同步执行。
//   5 缓冲：try/finally 退出即 Clear()（引用类型数组被显式清零，不滞留 ThingDef），
//     嵌套深度保护下重入改用自己的新 List。
//   6 异常：物化阶段（尚未产生任何副作用）catch 一律 return true 交还原生；
//     镜像循环段不设 catch，异常与原方法在同一点抛出、同样上抛，避免「已消费 Rand 后再回落」
//     造成双重执行。原方法在此路径无任何可回滚的先置状态，故该取舍是唯一安全的。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   只消除循环内对同一候选序列的重复筛选与入口 .Any() 迭代器分配；
//   TryGetRandomThingWhichCanWeighNoMoreThan 自身的加权抽取、Rand 消费、
//   MakeThing/AssignQuality/GetStatValue 全部保留不动。
//   影子校验：同一输入下比对 Rand 消费次数必须再跑一遍循环，会改变随机序列，
//   故不设运行期影子比对，等价性由上面的结构锚点（Validate）+ 逐条镜像保证。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9180", "物集计数生成：候选定义集一次物化，循环内不再重复筛选全库", 1, HostGen.V17)]
    public static class G9180
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（876）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 875;

        public const string ContractId = "G9180.VC-RH-THINGSETMAKER_LINQ_ALLOC.generate-candidates-materialize.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.ThingSetMaker_Count::Generate(RimWorld.ThingSetMakerParams,System.Collections.Generic.List`1<Verse.Thing>)@0x0600B40A"
            + "（1.7 实测：实例方法 mdStatic=False / 形参 parms、outThings / 返回 void / codeSize 235 / 89 条指令 / calls 14 / linq 1 / back_branches 1）。"
            + "消除的成本：候选序列存进局部槽 0 后，循环体每轮都把它重新喂给 TryGetRandomThingWhichCanWeighNoMoreThan，"
            + "而该被调方内部先套一层 Enumerable.Where 再抽取，等于每轮都把 GetAllowedThingDefs 的闭包与三层 Where 管线重跑一遍；"
            + "入口还有一次 Enumerable.Any 迭代器分配。"
            + "做法：前缀把候选序列一次物化进线程静态缓冲，入口非空判定与循环内的每次挑选共用同一份快照，"
            + "随后逐条镜像原方法体（Rand 调用点、Add 次序、质量指派、重量累加完全一致）。"
            + "行为严格等价依据：候选序列为纯只读过滤，物化一次与重复枚举所得元素顺序逐项相同；"
            + "RandomInRange 恰好一次且在循环前、每轮挑选恰好一次且实参逐项相同；"
            + "传入 List 不改变被调方内部路径（其总是先 Where，永远走不到 IList 快路径），故随机序列逐字不变；"
            + "零宿主字段写入、无存档写入、主线程；缓冲退出即清空且带重入深度保护。"
            + "安全阀：宿主形态漂移、候选序列不可得、任一守卫失败或物化阶段抛异常时 return true 交还原生执行；"
            + "镜像循环段不吞异常（避免已消费 Rand 后再回落造成双重执行）。"
            + "触发条件：地图/事件任务/商人库存的批量物集生成。";

        
        private const int TargetAllowedDefsCalls = 1;
        private const int TargetAnyCalls = 1;
        private const int TargetRandomInRangeCalls = 1;
        private const int TargetTryRandomCalls = 1;
        private const int TargetMakeThingCalls = 1;
        private const int TargetAssignQualityCalls = 1;
        private const int TargetOutThingsAddCalls = 1;
        private const int TargetMassFieldReads = 1;
        private const int TargetStackCountReads = 1;
        private const int TargetRetOps = 2;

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
                targetMethod = AccessTools.Method(typeof(ThingSetMaker_Count), "Generate",
                    new Type[] { typeof(ThingSetMakerParams), typeof(List<Thing>) }, null);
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
            MethodInfo pre = AccessTools.Method(typeof(G9180), "Prefix", null, null);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        
        // AllowedThingDefs 是 protected 实例方法，不能直接点；按已解析 MethodInfo 调用以保留虚派发。
        private static IEnumerable<ThingDef> AllowedDefs(ThingSetMaker_Count inst, ThingSetMakerParams parms)
        {
            return (IEnumerable<ThingDef>)mAllowedThingDefs.Invoke(inst, new object[] { parms });
        }

        [HarmonyPrefix]
        private static bool Prefix(ThingSetMaker_Count __instance, ThingSetMakerParams parms, List<Thing> outThings)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || outThings == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (mAllowedThingDefs == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }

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
                return true; // 物化阶段尚无任何副作用 ⇒ 回落原生安全
            }

            if (buf.Count == 0)
            {
                if (entered) depth--;
                if (borrowed && scratch != null) scratch.Clear();
                hits++;
                if (meter) ModuleProbe.Hit(Slot); return false; 
            }

            try
            {
                
                TechLevel techLevel = parms.techLevel.GetValueOrDefault();
                IntRange countRange = parms.countRange ?? IntRange.One;
                float maxMass = parms.maxTotalMass.GetValueOrDefault(float.MaxValue);
                int num = Mathf.Max(countRange.RandomInRange, 1);
                float num2 = 0f;
                int num3 = 0;
                while (num3 < num)
                {
                    ThingStuffPair pair;   // 由被调方 out 赋值（宿主第 5 形参在 C# 层是 out，不是 ref）
                    if (!ThingSetMakerUtility.TryGetRandomThingWhichCanWeighNoMoreThan(buf, techLevel,
                            maxMass == float.MaxValue ? float.MaxValue : maxMass - num2,
                            parms.qualityGenerator, out pair))
                        { if (meter) ModuleProbe.Hit(Slot); return false; } // 原方法此处直接 return
                    Thing thing = ThingMaker.MakeThing(pair.thing, pair.stuff);
                    ThingSetMakerUtility.AssignQuality(thing, parms.qualityGenerator);
                    outThings.Add(thing);
                    if (!(thing is Pawn))
                        num2 += thing.GetStatValue(StatDefOf.Mass) * thing.stackCount;
                    num3++;
                }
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
                return "G9180 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9180 目标方法缺失：ThingSetMaker_Count::Generate(ThingSetMakerParams, List<Thing>)";
            if (t.DeclaringType != typeof(ThingSetMaker_Count))
                return "G9180 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9180 目标极性错误：实测 Generate 为实例方法（mdStatic=False），必须用 __instance";
            if (t.ReturnType != typeof(void))
                return "G9180 目标返回类型异常：" + t.ReturnType.FullName + "，实测 void";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(ThingSetMakerParams) || ps[1].ParameterType != typeof(List<Thing>))
                return "G9180 目标形参异常：要求 (RimWorld.ThingSetMakerParams, List<Verse.Thing>)";
            if (ps[0].Name != "parms" || ps[1].Name != "outThings")
                return "G9180 形参名异常：" + ps[0].Name + "," + ps[1].Name + "，实测 parms,outThings（Prefix 形参必须逐字一致）";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9180 目标不在 Assembly-CSharp.dll";

            MethodInfo ad = mAllowedThingDefs;
            if (ad == null)
                return "G9180 反射成员缺失：ThingSetMaker_Count::AllowedThingDefs(ThingSetMakerParams)";
            if (ad.IsStatic)
                return "G9180 AllowedThingDefs 极性错误：实测为实例方法（mdFamily|mdVirtual）";
            if (ad.ReturnType != typeof(IEnumerable<ThingDef>))
                return "G9180 AllowedThingDefs 返回类型异常：" + ad.ReturnType.FullName;

            // ── 局部槽结构锚：槽 0 必须是候选序列（它既供入口判定、又供循环体重复挑选）──
            MethodBody body;
            try { body = t.GetMethodBody(); }
            catch (Exception e) { return "G9180 锚点失败：读方法体异常 " + e.GetType().Name; }
            if (body == null) return "G9180 锚点失败：Generate 无 IL 方法体";
            IList<LocalVariableInfo> lv = body.LocalVariables;
            if (lv == null || lv.Count == 0)
                return "G9180 锚点失败：Generate 无局部变量";
            if (lv[0].LocalType != typeof(IEnumerable<ThingDef>))
                return "G9180 锚点失败：局部槽 0 不再是 IEnumerable<ThingDef>（候选序列被循环体复用的前提），现为 " + lv[0].LocalType.FullName;

            
            int cs = S062IlScan.CodeSize(t);
            if (cs <= 0) return "G9180 锚点失败：Generate 方法体不可读";
            int cAllowed = S062IlScan.CountCall(t, "AllowedThingDefs", "ThingSetMaker_Count");
            if (cAllowed != TargetAllowedDefsCalls)
                return "G9180 锚点失败：AllowedThingDefs 调用点=" + cAllowed + "，1.7 实测 " + TargetAllowedDefsCalls;
            int cAny = S062IlScan.CountCall(t, "Any", "Enumerable");
            if (cAny != TargetAnyCalls)
                return "G9180 锚点失败：Enumerable.Any=" + cAny + "，1.7 实测 " + TargetAnyCalls;
            int cRir = S062IlScan.CountCall(t, "get_RandomInRange", "IntRange");
            if (cRir != TargetRandomInRangeCalls)
                return "G9180 锚点失败：IntRange::get_RandomInRange=" + cRir + "，1.7 实测 " + TargetRandomInRangeCalls;
            int cTry = S062IlScan.CountCall(t, "TryGetRandomThingWhichCanWeighNoMoreThan", "ThingSetMakerUtility");
            if (cTry != TargetTryRandomCalls)
                return "G9180 锚点失败：TryGetRandomThingWhichCanWeighNoMoreThan=" + cTry + "，1.7 实测 " + TargetTryRandomCalls;
            int cMake = S062IlScan.CountCall(t, "MakeThing", "ThingMaker");
            if (cMake != TargetMakeThingCalls)
                return "G9180 锚点失败：ThingMaker::MakeThing=" + cMake + "，1.7 实测 " + TargetMakeThingCalls;
            int cAq = S062IlScan.CountCall(t, "AssignQuality", "ThingSetMakerUtility");
            if (cAq != TargetAssignQualityCalls)
                return "G9180 锚点失败：AssignQuality=" + cAq + "，1.7 实测 " + TargetAssignQualityCalls;
            int cAdd = S062IlScan.CountCall(t, "Add", "List`1");
            if (cAdd != TargetOutThingsAddCalls)
                return "G9180 锚点失败：outThings.Add=" + cAdd + "，1.7 实测 " + TargetOutThingsAddCalls;
            int fMass = S062IlScan.CountField(t, "Mass", "StatDefOf");
            if (fMass != TargetMassFieldReads)
                return "G9180 锚点失败：StatDefOf::Mass 访问=" + fMass + "，1.7 实测 " + TargetMassFieldReads;
            int fStack = S062IlScan.CountField(t, "stackCount", "Thing");
            if (fStack != TargetStackCountReads)
                return "G9180 锚点失败：Thing::stackCount 访问=" + fStack + "，1.7 实测 " + TargetStackCountReads;
            int cRet = S062IlScan.CountOp(t, "ret");
            if (cRet != TargetRetOps)
                return "G9180 锚点失败：ret=" + cRet + "，1.7 实测 " + TargetRetOps;

            // ── Prefix 签名 ──
            MethodInfo pre = AccessTools.Method(typeof(G9180), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9180 Prefix 方法签名异常";
            if (ParamType(pre, "__instance") != typeof(ThingSetMaker_Count))
                return "G9180 Prefix 缺 __instance 或类型不符（实例靶必须用 __instance，不得绑 __0/__1）";
            if (ParamType(pre, "parms") != typeof(ThingSetMakerParams))
                return "G9180 Prefix 形参名机械闸：未按宿主形参名注入 ThingSetMakerParams parms";
            if (ParamType(pre, "outThings") != typeof(List<Thing>))
                return "G9180 Prefix 形参名机械闸：未按宿主形参名注入 List<Thing> outThings";

            // ── 负对照 ──
            if (AccessTools.Method(typeof(ThingSetMaker_Count), "Generate_G9180_FABRICATED",
                    new Type[] { typeof(ThingSetMakerParams), typeof(List<Thing>) }, null) != null)
                return "G9180 负对照失败：伪造方法名被解析到";

            return null;
        }

        public static string Report()
        {
            return "G9180 hits=" + hits + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
