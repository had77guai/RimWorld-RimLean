using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G9067 · 休息需求：入睡资格判定合并重复的成长阶段读取（Tier 1 · S1_P037）
    //
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // 成本本体：同一方法体内对 Pawn_AgeTracker::get_CurLifeStage 的两次取值。
    //   它只在「未生成」分支走完且没有被前四个早退条件截断时才真正重复，
    //   因此本模块只在确实需要第二次取值时复用第一次的结果，不改变任何读取次数。
    //
    // 本模块做什么：Prefix 以逐条对齐原体的顺序重算同一判定，
    //   把两次成长阶段读取合并为一次局部缓存，其余早退条件、调用点与次序逐条保持原样。
    //
    // 严格等价性论证（6 维）：
    //   1. 取值：每个早退条件是原体同一表达式、同一顺序、同一短路方向；
    //      成长阶段缓存只在原体「本来就要再读一次」的位置复用，读到的仍是同一对象。
    //   2. 异常：所有成员访问顺序与原体一致（jobs -> curDriver -> asleep -> CanFallAsleep
    //      -> Spawned -> ageTracker -> ...），因此异常类型与抛出点相同；
    //      本模块捕获异常后一律 return true 交还原体，不吞异常也不改终态。
    //   3. Rand：不调用任何随机数。
    //   4. 线程：Gate.CanUse 要求可用态（含主线程），只读 Pawn 状态。
    //   5. 写入面：不写任何字段、不写存档字段、不改变任何集合。
    //   6. 池化/逃逸：无分配、无跨帧持有。
    //
    // 安全阀：
    //   - State 不可用 -> 放行；pawn 为 null -> 放行（保持原体的空引用行为）；
    //   - 目标/成员未解析到 -> Validate 阻断，运行期 Targets() 为空；
    //   - 任何异常 -> fallbacks++ 并 return true。
    //
    
    
    //       System.Nullable<bool>::.ctor（值类型构造、不占托管堆），且本模块按原表达式
    //       书写同样的 jobs/curDriver/asleep 判定，不宣称消除该值类型构造（无托管收益）。
    
    //       校验必须把原体再跑一遍，成本翻倍且与降本目的相悖；改为 Validate() 做静态锚点
    //       （方法体长度、成长阶段取值次数、静态极性、形参名机械闸）+ 负对照。
    // =====================================================================
    [LeanModule("G9067", "休息需求：入睡资格判定合并重复的成长阶段读取", 1, HostGen.V17)]
    public static class G9067
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（731）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 730;

        public const string ContractId = "G9067.VC-RH-PAWN_TICK_STATE_REDUNDANT_SCAN.needrest-single-lifestage.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Need_Rest::CanInvoluntarilySleep(Verse.Pawn)@0x0600870E" +
            "（1.7 实读：163 字节 / 67 指令 / 静态方法 / 返回 Boolean / 1 形参 pawn）。\n" +
            "消除的成本：同一方法体内 Pawn_AgeTracker::get_CurLifeStage 被读两次（未生成分支一次、尾部共用一次），" +
            "本模块用一次局部缓存复用第一次结果，只在原体本来就要第二次读取的位置复用。\n" +
            "行为严格等价依据：各早退条件、调用点与次序逐条与原体一致；成长阶段对象为同一引用；" +
            "无随机数、无字段写入、无存档写入、无分配；异常一律交还原体。" +
            "\n安全阀：State 不可用、pawn 为空、成员缺失、任何异常 => return true 交还原生执行。" +
            "\n触发条件：Need_Rest 每次判定能否非自愿入睡（含未生成分支走完的路径）。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转阻断）--
        private const int AnchorIlBytes = 163;
        private const int AnchorCurLifeStageCalls = 2;
        private const string HostParamName = "pawn";

        private static MethodInfo targetMethod;
        private static MethodInfo curLifeStageGetter;
        private static bool resolved;
        private static string resolveError;

        private static long hits;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Need_Rest), "CanInvoluntarilySleep", new[] { typeof(Pawn) });
                PropertyInfo stageProperty = typeof(Pawn_AgeTracker).GetProperty(
                    "CurLifeStage",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                curLifeStageGetter = stageProperty == null ? null : stageProperty.GetGetMethod(true);
                if (targetMethod == null || curLifeStageGetter == null)
                {
                    resolveError = "成员不全(目标=" + (targetMethod != null) +
                                   ",成长阶段取值器=" + (curLifeStageGetter != null) + ")";
                }
            }
            catch (Exception ex)
            {
                resolveError = "解析异常/" + Gate.Desc(ex);
                targetMethod = null;
                curLifeStageGetter = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 框架安装入口：本模块不带 [HarmonyPatch] 类级标注，
        //   必须自己给出 Install，否则框架走 CreateClassProcessor(...).Patch() 并抛 HarmonyException。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9067).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9067要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9067仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (resolveError != null) return "G9067 解析异常：" + resolveError;
            MethodInfo t = targetMethod;
            if (t == null) return "G9067目标方法缺失（RimWorld.Need_Rest::CanInvoluntarilySleep(Verse.Pawn)）";
            if (t.DeclaringType != typeof(Need_Rest))
                return "G9067锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9067锚点：目标为实例方法，1.7 实测为静态方法（mdStatic=True），绑定形态会整体错位";
            ParameterInfo[] hp = t.GetParameters();
            if (hp.Length != 1) return "G9067锚点：形参个数=" + hp.Length + "，1.7 实测 1";
            if (hp[0].ParameterType != typeof(Pawn))
                return "G9067锚点：首参类型=" + hp[0].ParameterType + "，1.7 实测 Verse.Pawn";
            if (hp[0].Name != HostParamName)
                return "G9067锚点：首参名=" + hp[0].Name + "，实测为 " + HostParamName +
                       "（补丁框架对普通形参只按名字绑定，名不符即整组静默挂 0 个）";
            if (t.ReturnType != typeof(bool))
                return "G9067锚点：返回类型=" + t.ReturnType + "，1.7 实测 Boolean";

            MethodInfo stageGetter = curLifeStageGetter;
            if (stageGetter == null) return "G9067锚点：Pawn_AgeTracker::get_CurLifeStage 未解析到";
            if (stageGetter.IsStatic)
                return "G9067锚点：get_CurLifeStage 是静态方法，实测为实例取值器";
            if (stageGetter.ReturnType != typeof(LifeStageDef))
                return "G9067锚点：get_CurLifeStage 返回=" + stageGetter.ReturnType + "，实测 RimWorld.LifeStageDef";

            byte[] il = IlOf(t);
            if (il == null) return "G9067锚点：取不到 IL 字节数组";
            if (il.Length != AnchorIlBytes)
                return "G9067锚点：方法体长度=" + il.Length + "，1.7 实测 " + AnchorIlBytes +
                       " 字节（宿主换代或改版则本模块不自证）";
            int stageCalls = CountToken(il, stageGetter.MetadataToken);
            if (stageCalls != AnchorCurLifeStageCalls)
                return "G9067锚点：get_CurLifeStage 在方法体内出现 " + stageCalls + " 次，1.7 实测 " +
                       AnchorCurLifeStageCalls + " 次（重复读取前提已变，本模块不成立）";

            MethodInfo pre = typeof(G9067).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9067 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9067 Prefix 返回类型=" + pre.ReturnType + "，Harmony 要求 Boolean";
            bool pawnBound = false;
            bool resultBound = false;
            ParameterInfo[] pp = pre.GetParameters();
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name == HostParamName && pp[i].ParameterType == typeof(Pawn)) pawnBound = true;
                if (pp[i].Name == "__result" && pp[i].ParameterType == typeof(bool).MakeByRefType()) resultBound = true;
            }
            if (!pawnBound) return "G9067 Prefix 形参绑定不符：缺少与宿逐字同名同型的 pawn(Verse.Pawn) 形参";
            if (!resultBound) return "G9067 Prefix 缺少 ref bool __result 形参（本模块需自行给出返回值）";

            // 负对照：判据必须能 fail，否则是恒真闸
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                     BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (typeof(Need_Rest).GetMethod("CanInvoluntarilySleepX", any) != null)
                return "G9067负对照失守：编造方法竟然存在（判据空转）";
            if (typeof(Pawn_AgeTracker).GetProperty("CurLifeStageX", any) != null)
                return "G9067负对照失守：编造属性竟然存在（判据空转）";
            return null;
        }

        private static byte[] IlOf(MethodBase owner)
        {
            try
            {
                MethodBody body = owner.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9067", e); return null; }
        }

        private static int CountToken(byte[] il, int token)
        {
            if (il == null || token == 0) return 0;
            byte b0 = (byte)(token & 0xFF);
            byte b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF);
            byte b3 = (byte)((token >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        // 前置接管：逐条对齐原体顺序重算同一判定，只把成长阶段读取合并为一次。
        private static bool Prefix(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (pawn == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Pawn_JobTracker jobTracker = pawn.jobs;
                if (jobTracker != null)
                {
                    JobDriver driver = jobTracker.curDriver;
                    if (driver != null && driver.asleep) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                }

                if (!RestUtility.CanFallAsleep(pawn)) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                LifeStageDef stage = null;
                bool stageKnown = false;
                if (!pawn.Spawned)
                {
                    stage = pawn.ageTracker.CurLifeStage;
                    stageKnown = true;
                    if (!stage.canSleepWhileHeld) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                    Pawn parentPawn = pawn.SpawnedParentOrMe as Pawn;
                    if (parentPawn == null) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                    if (WorldPawnsUtility.IsWorldPawn(pawn)) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                    if (CaravanUtility.IsCaravanMember(pawn)) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                }
                if (!stageKnown) stage = pawn.ageTracker.CurLifeStage;

                __result = !(stage.canVoluntarilySleep && pawn.CurJobDef == JobDefOf.LayDown);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9067", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static void Clear()
        {
            targetMethod = null;
            curLifeStageGetter = null;
            resolved = false;
            resolveError = null;
            hits = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9067 命中=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks +
                   "｜解析=" + (targetMethod != null ? "OK" : "未完成");
        }
    }
}
