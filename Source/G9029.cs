
// 合同：G9029.VC-RH-AI_JOBGIVER_REACHABLE_DELEGATE.dyehair-closure-reuse.v1
//
// ── 目标成本（ExactKey）──────────────────────────────────────────────────


//

//   protected override Job TryGiveJob(Pawn pawn)




//           pawn.Map.listerBuildings.AllBuildingsColonistOfDef(ThingDefOf.StylingStation),
//           PathEndMode.InteractionCell, TraverseParms.For(pawn), 9999f,



//           pawn.Map.listerThings.ThingsOfDef(ThingDefOf.Dye),
//           PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f,






//   ⇒ 两个 lambda 都捕获 pawn ⇒ 编译器生成 1 个闭包显示类实例 + 2 个委托实例

//
// ── 本模块做什么（Prefix 接管方法体，语义逐条照抄）────────────────────────

//   try/finally 保存-恢复。C# 编译器把不捕获变量的 lambda 缓存进 <>9__N 静态字段

//
// ── 行为等价性 ───────────────────────────────────────────────────────────
//   ① 两条早退逐字相同（IdeologyActive 门、nextHairColor 无值或已等于当前发色）；
//   ② 两次 GenClosest 的集合源、PathEndMode、TraverseParms、半径 9999f 逐字相同；
//   ③ 谓词判定链相同（!IsForbidden(pawn) && CanReserve(x) / CanReserve(x,1,1)）；
//   ④ 失败返回 null、成功 JobMaker.MakeJob(JobDefOf.DyeHair, thing, thing2) + count=1 相同；
//   ⑤ 不引入任何 Rand.* 调用（原方法体实测也没有），枚举顺序不变；
//   ⑥ 异常一律 return true 交还原生执行（此时 currentPawn 已在 finally 里恢复）。
//
// ── 覆盖说明 ────────────────────────────────────────────────────────────


//   也没有逐物体线性过滤（集合源直接取自 lister 的 def 索引 AllBuildingsColonistOfDef /
//   ThingsOfDef），故这两项无对应成本可消，本模块不虚报它们。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("G9029", "染色派发时 闭包与委托分配归零", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9029
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（547）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 546;

        public const string ContractId = "G9029.VC-RH-AI_JOBGIVER_REACHABLE_DELEGATE.dyehair-closure-reuse.v1";

        public const string ContractDescription =
            "消除 JobGiver_DyeHair.TryGiveJob(Pawn) 每次派发的 3 次堆分配：两个捕获 pawn 的 lambda "
            + "使编译器生成 1 个闭包显示类实例 + 2 个委托实例。本模块用 Prefix 接管方法体，"
            + "两个谓词改为不捕获任何变量的静态方法（编译器缓存成 <>9__N 单例，只分配一次），"
            + "当前 pawn 通过 [ThreadStatic] 字段传递并在 finally 中恢复。"
            + "严格等价依据：两条早退、两次最近物搜索的全部实参、谓词判定链、JobMaker.MakeJob 与 count=1 "
            + "逐条照抄，且不增删任何随机数调用。任一锚点不符即 Block，异常一律回落原生执行。";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long validatorCalls;

        // 谓词的「当前调用」通道：只在一次 TryGiveJob 调用期间有效。
        [ThreadStatic] private static Pawn currentPawn;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = typeof(JobGiver_DyeHair).GetMethod(
                    "TryGiveJob",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new[] { typeof(Pawn) }, null);
            }
            catch (Exception) { targetMethod = null; }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9029 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9029 目标方法缺失：JobGiver_DyeHair.TryGiveJob(Pawn)";
            if (targetMethod.IsStatic)
                return "G9029 极性异常：目标方法应为实例方法（当前 IsStatic=True）";
            if (targetMethod.ReturnType != typeof(Job))
                return "G9029 目标方法返回值=" + targetMethod.ReturnType.Name + "，要求 Job";
            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(Pawn))
                return "G9029 目标方法参数不是单一 Verse.Pawn";
            if (targetMethod.DeclaringType != typeof(JobGiver_DyeHair))
                return "G9029 目标方法声明类型=" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                     + "，要求 RimWorld.JobGiver_DyeHair";

            MethodBody body = null;
            try { body = targetMethod.GetMethodBody(); } catch (Exception) { body = null; }
            if (body == null) return "G9029 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9029 目标方法 IL 读取失败";
            if (il.Length != 332)
                return "G9029 目标方法 codeSize=" + il.Length + "，要求 332（1.7 实测基线，方法体已漂移）";

            string bad = CheckMember(typeof(ModsConfig), "IdeologyActive", true, "ModsConfig.IdeologyActive");
            if (bad != null) return "G9029 " + bad;
            bad = CheckMember(typeof(ThingDefOf), "StylingStation", true, "ThingDefOf.StylingStation");
            if (bad != null) return "G9029 " + bad;
            bad = CheckMember(typeof(ThingDefOf), "Dye", true, "ThingDefOf.Dye");
            if (bad != null) return "G9029 " + bad;
            bad = CheckMember(typeof(JobDefOf), "DyeHair", true, "JobDefOf.DyeHair");
            if (bad != null) return "G9029 " + bad;

            FieldInfo styleF = typeof(Pawn).GetField("style", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (styleF == null) return "G9029 成员缺失：Pawn.style";
            if (styleF.IsStatic) return "G9029 极性异常：Pawn.style 不应是静态字段";
            FieldInfo storyF = typeof(Pawn).GetField("story", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (storyF == null) return "G9029 成员缺失：Pawn.story";
            if (storyF.IsStatic) return "G9029 极性异常：Pawn.story 不应是静态字段";
            bad = CheckMember(styleF.FieldType, "nextHairColor", false, "Pawn_Style.nextHairColor");
            if (bad != null) return "G9029 " + bad;
            bad = CheckMember(storyF.FieldType, "HairColor", false, "Pawn_StoryTracker.HairColor");
            if (bad != null) return "G9029 " + bad;

            MethodInfo pre = typeof(G9029).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9029 Prefix 方法缺失";
            ParameterInfo[] ps = pre.GetParameters();
            if (pre.ReturnType != typeof(bool))
                return "G9029 Prefix 返回值=" + pre.ReturnType.Name + "，要求 Boolean";
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Pawn)
                || ps[1].ParameterType != typeof(Job).MakeByRefType())
                return "G9029 Prefix 签名异常：要求 (Pawn, ref Job)";
            return null;
        }

        // 成员存在性 + IsStatic 极性（字段/属性/方法三种载体统一读）。
        private static string CheckMember(Type host, string name, bool wantStatic, string label)
        {
            if (host == null) return label + " 宿主类型为空";
            MemberInfo[] ms = host.GetMember(name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (ms == null || ms.Length == 0) return label + " 缺失";
            bool isStatic = false;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo mi = ms[i] as MethodInfo;
                if (mi != null) { isStatic = mi.IsStatic; break; }
                FieldInfo fi = ms[i] as FieldInfo;
                if (fi != null) { isStatic = fi.IsStatic; break; }
                PropertyInfo pi = ms[i] as PropertyInfo;
                if (pi != null && pi.GetGetMethod(true) != null) { isStatic = pi.GetGetMethod(true).IsStatic; break; }
            }
            if (isStatic != wantStatic)
                return label + " 极性异常（IsStatic=" + isStatic + "，要求 " + wantStatic + "）";
            return null;
        }

        // ⚠ 极性：自己把原方法体该做的事全做完了才 return false；任何异常一律 return true。
        [HarmonyPrefix]
        private static bool Prefix(Pawn __0, ref Job __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Pawn pawn = __0;
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (!ModsConfig.IdeologyActive) { __result = null; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (!pawn.style.nextHairColor.HasValue || pawn.style.nextHairColor == pawn.story.HairColor)
                {
                    __result = null;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                Pawn previous = currentPawn;
                currentPawn = pawn;
                Thing station = null;
                Thing dye = null;
                try
                {
                    station = GenClosest.ClosestThing_Global_Reachable(
                        pawn.Position, pawn.Map,
                        pawn.Map.listerBuildings.AllBuildingsColonistOfDef(ThingDefOf.StylingStation),
                        PathEndMode.InteractionCell, TraverseParms.For(pawn), 9999f,
                        (Thing x) => StationValidator(x));
                    if (station == null) { __result = null; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                    dye = GenClosest.ClosestThing_Global_Reachable(
                        pawn.Position, pawn.Map,
                        pawn.Map.listerThings.ThingsOfDef(ThingDefOf.Dye),
                        PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f,
                        (Thing x) => DyeValidator(x));
                }
                finally { currentPawn = previous; }

                if (dye == null) { __result = null; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                Job job = JobMaker.MakeJob(JobDefOf.DyeHair, station, dye);
                job.count = 1;
                __result = job;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return true;
            }
        }

        // 两个谓词都不捕获任何变量 ⇒ 编译器缓存成静态单例委托，每次派发零分配。
        private static bool StationValidator(Thing x)
        {
            validatorCalls++;
            Pawn pawn = currentPawn;
            if (pawn == null || x == null) return false;
            return !x.IsForbidden(pawn) && pawn.CanReserve(x);
        }

        private static bool DyeValidator(Thing x)
        {
            validatorCalls++;
            Pawn pawn = currentPawn;
            if (pawn == null || x == null) return false;
            return !x.IsForbidden(pawn) && pawn.CanReserve(x, 1, 1);
        }

        public static string Report()
        {
            return "G9029 hits=" + hits + " fallbacks=" + guardedFallbacks + " validatorCalls=" + validatorCalls;
        }
    }
}
