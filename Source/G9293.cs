// ============================================================================
// G9293 · RimWorld.QuestGen.QuestNode_GetMonumentSketch::DoWork(Slate)

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD

// ============================================================================


//   useOnlyResourcesAvailableOnMap（SlateRef<Map>）的 GetValue 在同一方法体内被调用 3 次：




//   同一 (SlateRef 实例, Slate) 上的只读查询结果必然相同 ⇒ 三次可合并为一次。
//
// 【改造 · 手法族 2（缓存）+ 7（局部内存）】
//   Prefix 全量接管方法体：map 只求值一次，供三处复用；其余取值顺序、写入面、
//   RNG 调用序列逐条照原版。
//   ⚠ 手法族 8（Transpiler）不采用：改用 Prefix 全量接管，语义面可逐条与原 IL 对照。
//
// 【严格等价性（6 维）】

//   ② 尺寸：num5/num6 的算术、Mathf::Min/Max 的调用顺序与 Rand.Bool 后的交换逐条照抄。
//   ③ RNG：FloatRange::get_RandomInRange → GenMath::RoundRandom(num4) →
//      GenMath::RoundRandom(sqrt) → Rand::get_Bool，次数/顺序/参数与当前版本 IL 完全一致；
//      去重只发生在无 RNG 的只读 lookup 上。
//   ④ 线程：主线程（Gate.CanUse 内含 MainThread 判定）。
//   ⑤ 引用身份：Sketch / ThingFilter / IntVec2 等一次性新对象照原版逐个新建，不池化、不跨调用持有。
//   ⑥ 字段与存档：不新增宿主字段、不写存档，只在本次调用内缓存。
//
// 【安全阀】
//   State 未启用 / 非主线程 / __instance 或 slate 为 null ⇒ return true 交还原生；
//   首次抽随机数（RandomInRange）之前的异常 ⇒ return true 交还原生；
//   一旦进入随机抽取即置 committed，此后任何异常（含 SketchGen.Generate 与

//   RoundRandom/Rand.Bool 二次抽取，使错误路径之后的确定性链整体漂移，
//   与原版「直接在该步抛错」的单次执行不可观测等价。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9293", "任务节点：纪念碑草图装配的只读取值去重", 1, HostGen.V17)]
    public static class G9293
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(620)；计数点在 Prefix（Entered=入口 / Fallback=守卫条件不满足、回落原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 619;

        public const string ContractId = "G9293.QuestGen.QuestNode_GetMonumentSketch.dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.QuestGen.QuestNode_GetMonumentSketch::" +
            "DoWork(RimWorld.QuestGen.Slate)@0x0600D764。消除成本路径：useOnlyResourcesAvailableOnMap" +
            "（SlateRef<Map>）在同一方法体内被 GetValue 三次（写 parms 字段、判空、取 Biome.TreeDensity），" +
            "三次之间无 Slate 写入，只读查询可合并为一次。本模块用 Harmony Prefix 接管方法体，" +
            "按原版逐条顺序复算尺寸、RNG、草图生成与写入面，仅把该只读 lookup 降为一次。" +
            "行为严格等价依据：1.7 当前版本 IL 实读（517B，8 分支 / 2 回边 / 5 newobj / 37 call），" +
            "唯一出口恒返回 true，RNG 调用序列（FloatRange::RandomInRange、GenMath::RoundRandom ×2、Rand::Bool）" +
            "逐条不变，Sketch/ThingFilter 等对象逐个新建不池化。" +
            "安全阀：State 未启用、非主线程或入参为 null 一律 return true；首次抽随机数前的异常 return true 回落原生执行，抽取后置已提交标记、此后异常一律重抛以防 RNG 二次抽取漂移。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        
        private const int TargetCodeSize = 517;
        private const int TargetSlateRefReads = 7;   // 方法体内全部 SlateRef::GetValue（含被去重的那 3 次 Map）
        private const int TargetRandBool = 1;
        private const int TargetAspectDraws = 1;
        private const int TargetRoundRandom = 2;
        private const int TargetSketchGenCalls = 1;
        private const int TargetSlateSets = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo fieldMap;
        private static FieldInfo fieldAspectRange;
        private static string resolveError;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long committedRethrows;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type node = typeof(QuestNode_GetMonumentSketch);
                targetMethod = node.GetMethod("DoWork",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null, new[] { typeof(Slate) }, null);
                fieldMap = node.GetField("useOnlyResourcesAvailableOnMap",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldAspectRange = node.GetField("RandomAspectRatioRange",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一靶；
        // 本类不带 [HarmonyPatch] 目标特性，故绝不能省略 Install。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo m = targetMethod;
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9293).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9293 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9293 仅支持 RimWorld 1.7";

            MethodInfo m = targetMethod;
            if (m == null) return "G9293 目标方法缺失 QuestNode_GetMonumentSketch::DoWork(Slate)";
            if (m.DeclaringType != typeof(QuestNode_GetMonumentSketch)) return "G9293 目标声明类型异常";
            if (m.IsStatic) return "G9293 目标为静态方法（当前版本为实例方法，绑定形态会整体错位）";
            if (m.ReturnType != typeof(bool)) return "G9293 目标返回类型非 bool";
            ParameterInfo[] hp = m.GetParameters();
            if (hp.Length != 1 || hp[0].ParameterType != typeof(Slate)) return "G9293 目标形参异常（期望单参 Slate）";
            if (hp[0].Name != "slate") return "G9293 目标形参名漂移：" + hp[0].Name;

            if (fieldMap == null) return "G9293 反射成员缺失 useOnlyResourcesAvailableOnMap";
            if (fieldMap.IsStatic) return "G9293 反射成员极性错误 useOnlyResourcesAvailableOnMap 应为实例字段";
            if (fieldMap.FieldType != typeof(SlateRef<Map>)) return "G9293 反射成员类型异常 useOnlyResourcesAvailableOnMap 非 SlateRef<Map>";
            if (fieldAspectRange == null) return "G9293 反射成员缺失 RandomAspectRatioRange";
            if (!fieldAspectRange.IsStatic) return "G9293 反射成员极性错误 RandomAspectRatioRange 应为静态字段";
            if (fieldAspectRange.FieldType != typeof(FloatRange)) return "G9293 反射成员类型异常 RandomAspectRatioRange 非 FloatRange";

            MethodInfo pre = typeof(G9293).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9293 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool)) return "G9293 Prefix 必须返回 bool";
            // 形参名机械闸：补丁框架对普通形参只按名字绑定，名字或类型不符即整组静默挂 0 个。
            bool bound = false;
            foreach (ParameterInfo p in pre.GetParameters())
                if (p.Name == "slate" && p.ParameterType == typeof(Slate)) bound = true;
            if (!bound) return "G9293 Prefix 形参绑定不符：slate(Slate) 无同名同型形参";

            int cs = S062IlScan.CodeSize(m);
            if (cs != TargetCodeSize) return "G9293 锚点:DoWork codeSize=" + cs + "，1.7 当前版本实测 " + TargetCodeSize;
            int reads = S062IlScan.CountCall(m, "GetValue", "SlateRef");
            if (reads != TargetSlateRefReads) return "G9293 锚点:SlateRef::GetValue=" + reads + "，当前版本实测 " + TargetSlateRefReads;
            int addr = S062IlScan.CountOp(m, "ldflda");
            if (addr != reads) return "G9293 锚点:ldflda=" + addr + " 与 SlateRef::GetValue=" + reads + " 不等（取值点结构已漂移）";
            int rb = S062IlScan.CountCall(m, "get_Bool", "Rand");
            if (rb != TargetRandBool) return "G9293 锚点:Rand::Bool=" + rb + "，当前版本实测 " + TargetRandBool;
            int ar = S062IlScan.CountCall(m, "get_RandomInRange", "FloatRange");
            if (ar != TargetAspectDraws) return "G9293 锚点:FloatRange::RandomInRange=" + ar + "，当前版本实测 " + TargetAspectDraws;
            int rr = S062IlScan.CountCall(m, "RoundRandom", "GenMath");
            if (rr != TargetRoundRandom) return "G9293 锚点:GenMath::RoundRandom=" + rr + "，当前版本实测 " + TargetRoundRandom;
            int sg = S062IlScan.CountCall(m, "Generate", "SketchGen");
            if (sg != TargetSketchGenCalls) return "G9293 锚点:SketchGen::Generate=" + sg + "，当前版本实测 " + TargetSketchGenCalls;
            int ss = S062IlScan.CountCall(m, "Set", "Slate");
            if (ss != TargetSlateSets) return "G9293 锚点:Slate::Set=" + ss + "，当前版本实测 " + TargetSlateSets;
            int rets = S062IlScan.CountOp(m, "ret");
            if (rets != 1) return "G9293 锚点:ret=" + rets + "，当前版本实测 1（唯一出口是等价前提）";

            if (AccessTools.Method(typeof(QuestNode_GetMonumentSketch), "DoWorkX", new[] { typeof(Slate) }) != null)
                return "G9293 负对照失守：编造方法 DoWorkX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(QuestNode_GetMonumentSketch), "useOnlyResourcesAvailableOnMapX") != null)
                return "G9293 负对照失守：编造字段竟然存在（判据空转）";
            return null;
        }

        // 补丁实现：Prefix 全量接管（返回 false = 不再执行原方法体）。
        private static bool Prefix(QuestNode_GetMonumentSketch __instance, Slate slate, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null || slate == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool committed = false; // 置位点：首次随机抽取之前；置位后异常禁止回退原版重放
            try
            {
                float points = slate.Get<float>("points", 0f, false);
                float pointsPerArea = __instance.pointsPerArea.GetValue(slate);
                float num = UnityEngine.Mathf.Min(points / pointsPerArea, 2500f);

                FloatRange aspectRange = (FloatRange)fieldAspectRange.GetValue(null);
                committed = true; // RandomInRange 起即消耗随机数，其后回退原版必然二次抽取
                float ratio = aspectRange.RandomInRange;
                float sqrtRatio = UnityEngine.Mathf.Sqrt(ratio * num);

                int sizeA = GenMath.RoundRandom(sqrtRatio);
                int sizeB = GenMath.RoundRandom(UnityEngine.Mathf.Sqrt(num / ratio));
                if (Rand.Bool)
                {
                    int swap = sizeA;
                    sizeA = sizeB;
                    sizeB = swap;
                }
                int? maxSize = __instance.maxSize.GetValue(slate);
                if (maxSize.HasValue)
                {
                    sizeA = UnityEngine.Mathf.Min(sizeA, maxSize.Value);
                    sizeB = UnityEngine.Mathf.Min(sizeB, maxSize.Value);
                }
                sizeA = UnityEngine.Mathf.Max(sizeA, 3);
                sizeB = UnityEngine.Mathf.Max(sizeB, 3);

                RimWorld.SketchGen.SketchResolveParams parms = default(RimWorld.SketchGen.SketchResolveParams);
                parms.sketch = new Sketch();
                parms.monumentSize = new IntVec2?(new IntVec2(sizeA, sizeB));
                // 唯一被去重的只读 lookup：原版在 227 / 257 / 273 三处重复求值。
                Map map = __instance.useOnlyResourcesAvailableOnMap.GetValue(slate);
                parms.useOnlyStonesAvailableOnMap = map;
                parms.onlyBuildableByPlayer = new bool?(true);
                if (map != null)
                {
                    parms.allowWood = new bool?(map.Biome.TreeDensity >= BiomeDefOf.BorealForest.TreeDensity);
                }
                parms.allowedMonumentThings = new ThingFilter();
                parms.allowedMonumentThings.SetAllowAll(null, true);
                parms.allowedMonumentThings.SetAllow(ThingDefOf.Urn, false);

                Sketch sketch = RimWorld.SketchGen.SketchGen.Generate(SketchResolverDefOf.Monument, parms);

                bool? clearStuff = __instance.clearStuff.GetValue(slate);
                if (clearStuff ?? true)
                {
                    List<SketchThing> things = sketch.Things;
                    for (int i = 0; i < things.Count; i++) things[i].stuff = null;
                    List<SketchTerrain> terrain = sketch.Terrain;
                    for (int j = 0; j < terrain.Count; j++) terrain[j].treatSimilarAsSame = true;
                }
                slate.Set<Sketch>(__instance.storeAs.GetValue(slate), sketch, false);

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9293", e);
                if (committed) { committedRethrows++; throw; } // RNG 已消耗：重抛，禁止回退重放
                guardedFallbacks++;
                return true; // Fail-safe：仅首次抽随机数前的异常回落原生执行
            }
        }

        public static string Report()
        {
            return "G9293 hits=" + hits + " fallbacks=" + guardedFallbacks + " rethrows=" + committedRethrows
                 + " active=" + (State != null && State.Active) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
