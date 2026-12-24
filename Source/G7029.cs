// G7029 · BiomeDef.AllWildAnimals per-access yield iterator + full PawnKindDef rescan eliminated by per-instance memo (non-IList delivery)
// 源: 原合并文件 G7028_G7029.cs 拆出本件


using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   条目原文（逐字摘录）：「BiomeDef.AllWildAnimals/Map级WildPlantSpawner.AllWildPlants
    //   在多个热路径被反复 LINQ 枚举，动物生成路径每次分配闭包」「BiomeDef.AllWildAnimals
    //   每次访问都全量枚举 DefDatabase<PawnKindDef> 并逐个查三种 commonality，
    //   被 DesiredAnimalDensity、
    //   SpawnRandomWildAnimalAt 的 Where+TryRandomElementByWeight……
    //   反复消费……枚举型属性导致调用方无法复用结果且每次分配迭代器/委托」。
    //
    //   1.7 真 IL 实读（宿主声明 7fbce7a5b2a26cac；IL 读数基于旧宿主 82387F78262461E5，未在当前宿主 7FBCE7A5B2A26CAC 上重验）：
    //     BiomeDef::get_AllWildAnimals()        6 insns / codeSize 15 / ilSha16 e70a0883486f228e
    
    //       （无任何结果缓存字段）
    //     <get_AllWildAnimals>d__94::MoveNext() 73 insns / codeSize 180 / ilSha16 db620694eea44db7
    
    
    
    
    //     对照 BiomeDef::get_AllWildPlants() 37 insns / ilSha16 58c2dc9a3ddb09d6
    //       IL: cachedWildPlants x4 ⇒ 植物侧惰性构建后缓存，动物侧没有等价缓存。
    //     WildAnimalSpawner::SpawnRandomWildAnimalAt 202 insns
    //       IL: BiomeDef::get_AllWildAnimals x1 + GenCollection::TryRandomElementByWeight x1
    //     BiomeDef::CommonalityOfAnimal 92 insns：cachedAnimalCommonalities x4，惰性建表后为字典查询；
    //     CommonalityOfPollutionAnimal 45 insns 依赖 ModsConfig.BiotechActive（静态，进程内不变）；
    //     CommonalityOfCoastalAnimal 45 insns 依赖 ModsConfig.OdysseyActive（同上）。
    //     ⇒ 过滤结果（哪些 PawnKindDef 属于本群系）只由 def 数据决定，运行时不变。
    //
    //   修法（postfix 即可，prefix 不需要）：
    //     对 get_AllWildAnimals 的 getter 挂 postfix，把「每次新建迭代器 + 每次全库重扫」
    //     换成「每个 BiomeDef 实例物化一次、后续复用」。
    //
    //   ⚠ 关键等价性约束：
    //     Verse.GenCollection::TryRandomElementByWeight 共 209 insns：
    
    
    
    //     ⇒ 若把迭代器换成 List（List 是 IList），消费面会从慢路径换到快路径 ⇒
    //       抽签原语与抽签次数改变 ⇒ 选中的个体可能不同 ⇒ 行为改变。
    //     因此缓存物化结果**必须以「非 IList 的 IEnumerable」交付**：
    
    //       消费面分支与未装补丁时逐位一致。
    //
    //   形参名与绑定依据（形参名与类型都必须逐字匹配）：
    //     宿主方法：RimWorld.BiomeDef::get_AllWildAnimals() —— **无形参**（属性 getter），
    //       返回类型 IEnumerable<Verse.PawnKindDef>。故本模块的前/后缀参数里
    //       **没有**任何宿主形参需要按名绑定；只有两个 Harmony 特殊名：
    //         __instance —— Harmony 注入的「被补丁方法的 this」，要求宿主方法为实例方法
    //                      （get_AllWildAnimals 是实例属性 getter ⇒ 合法）；
    //         __result  —— Harmony 特殊名，绑定到被补丁方法的**返回值**；
    //                      声明为 ref IEnumerable<PawnKindDef> 才能回写；
    //                      要求宿主返回类型可赋给 IEnumerable<PawnKindDef>
    //                      （实测返回 IEnumerable<Verse.PawnKindDef> ⇒ 逐字相符）。
    //       ⇒ Validate() 只断言 Targets()==1 与 getter 签名/返回类型；
    //         **Validate 通过 ≠ 补丁真挂上**：形参绑定是否成立由运行期
    
    //         并以 builds>0 / hits>0 计数暴露「挂了但没生效」。
    //
    //   零行为变化论证：交付序列的元素与顺序与原迭代器逐位相同（按原枚举顺序物化）；
    //     消费面拿到的是非 IList 的 IEnumerable ⇒ 分派不变 ⇒ 抽签路径与次数不变；
    //     宿主字段零写入（只写自有 ConditionalWeakTable 缓存与计数器）；
    //     失效闸与宿主自身等价：BiomeDef 的 cachedAnimalCommonalities /
    //     cachedWildPlants 在原版同样不做运行时失效，def 重载会产出新的 BiomeDef 实例，
    //     本缓存按实例键（ConditionalWeakTable）随之重新物化。
    //
    //   残留差异面（如实登记）：
    //     (a) 原版是惰性枚举（首次 MoveNext 才建 commonality 字典），本版在首次
    //         **访问**时即物化 ⇒ 若某消费面取了属性但从不枚举，原版不建表、本版建表
    //         （一次性建表成本，非结果差异）；
    //     (b) 若某消费面在 def 重载前取属性、重载后才枚举，原版读到新 def 数据、
    //         本版读到物化时的旧数据（def 重载会重建 BiomeDef 实例，概率极低）；
    //     (c) 本补丁**不覆盖**植物侧残留：WildPlantSpawner::CalculatePlantsWhichCanGrowAt
    
    //         条目点名的「每次 AddRange 两个来源列表」未被本补丁消除 ⇒
    //         本行只覆盖动物侧（G7029），植物侧残留不在此模块覆盖范围。
    //
    //   能失败的检验（行为中性检验）：
    
    //     T3 成本确实消除；T4 失效闸；T5 异常闸；T6「挂了但没生效」判否。
    // =====================================================================
    [LeanModule("G7029", "BiomeDef.AllWildAnimals per-access yield iterator + full PawnKindDef rescan eliminated by per-instance memo (non-IList delivery keeps consumer dispatch)", 2, HostGen.V17), HarmonyPatch]
    public static class G7029
    {
        public static ModuleState State;

        public const string ContractId = "G7029.D5.5.00035.all-wild-animals-memo.v2";

        public const string ContractDescription =
            "What (D5.5 #L35, verbatim): BiomeDef.AllWildAnimals is enumerated\n" +
            "  again and again on hot paths; every access allocates a fresh iterator and every\n" +
            "  enumeration rescans the whole DefDatabase<PawnKindDef> with three commonality\n" +
            "  lookups per def, so callers cannot reuse the result.\n" +
            "  1.7 real IL (host sha16 7fbce7a5b2a26cac declared; readings taken on the old host 82387F78262461E5, NOT re-verified on the current host 7FBCE7A5B2A26CAC): get_AllWildAnimals() is 6 insns and does\n" +
            "  newobj <get_AllWildAnimals>d__94 (a fresh yield iterator per access, no result\n" +
            "  cache); <get_AllWildAnimals>d__94::MoveNext() is 73 insns and does\n" +
            "  DefDatabase<PawnKindDef>::get_AllDefs plus CommonalityOfAnimal /\n" +
            "  CommonalityOfPollutionAnimal / CommonalityOfCoastalAnimal per def. The plant side\n" +
            "  (get_AllWildPlants, 37 insns) does cache into cachedWildPlants; the animal side\n" +
            "  has no equivalent cache.\n" +
            "How: ONE [HarmonyPostfix] on BiomeDef::get_AllWildAnimals. The result is materialised\n" +
            "  once per BiomeDef instance and reused; the instance-keyed\n" +
            "  ConditionalWeakTable drops the entry with the def instance.\n" +
            "  Binding basis (parameter names and types matched verbatim):\n" +
            "  the host method RimWorld.BiomeDef::get_AllWildAnimals() is a property getter with\n" +
            "  NO parameters, so no host parameter name has to be matched by name; the postfix\n" +
            "  uses only the two Harmony special names __instance (the patched instance) and\n" +
            "  __result (the return value, declared ref so it can be replaced), and the host\n" +
            "  return type IEnumerable<Verse.PawnKindDef> matches that declaration verbatim.\n" +
            "  CRITICAL equivalence constraint: GenCollection::TryRandomElementByWeight (209 insns)\n" +
            "  does isinst IList at IL and takes a fast path (Rand::Value at IL) for an\n" +
            "  IList, but the slow path (Rand::Range at IL) for a non-IList. Materialising\n" +
            "  into a List would move consumers onto the fast path and change the draw, so the\n" +
            "  cached value is delivered through CachedNonListEnumerable<T>, which implements\n" +
            "  IEnumerable<T> only, so isinst IList stays false and the dispatch is unchanged.\n" +
            "Equivalence: the delivered sequence has the same elements in the same order as the\n" +
            "  original iterator; consumer dispatch, draw primitive and draw count are unchanged.\n" +
            "  Zero host field writes. Invalidation matches the host's own def-level caches.\n" +
            "  Registered residual surfaces: (a) materialisation happens at first ACCESS instead\n" +
            "  of first ENUMERATION (one-time table build, no result difference); (b) the plant\n" +
            "  side residual tmpWildPlants.AddRange in CalculatePlantsWhichCanGrowAt is NOT\n" +
            "  covered by this module.\n" +
            "Coexist: no private hook-list entry matches BiomeDef::get_AllWildAnimals;\n" +
            "  the Source [LeanModule] types have 0 exact method-level hits on it.\n" +
            "Safety: Validate() asserts policy v4, host gen V17, Targets()==1, the getter\n" +
            "  signature and the Postfix signature; any mismatch => Block.\n" +
            "Boundary: isolated single-module change; nothing is deployed and no\n" +
            "  runtime state is recorded here.\n";

        public const string CoveredEntries =
            "Covers the animal side of D5.5#00035 (entry D5.5-034):\n" +
            "  the repeated BiomeDef.AllWildAnimals enumeration (per-access iterator allocation\n" +
            "  plus full PawnKindDef rescan). The plant side residual (tmpWildPlants.AddRange in\n" +
            "  CalculatePlantsWhichCanGrowAt) is NOT covered and is registered as a residual.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "get_AllWildAnimals_G7029_SYNTHETIC_zzz";

        private static readonly object Lock = new object();
        private static readonly ConditionalWeakTable<BiomeDef, List<PawnKindDef>> Cache =
            new ConditionalWeakTable<BiomeDef, List<PawnKindDef>>();
        private static long calls, builds, hits, faults;

        private const int Slot = 427;
        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            PropertyInfo prop = AccessTools.Property(typeof(BiomeDef), "AllWildAnimals");
            MethodInfo getter = prop == null ? null : prop.GetGetMethod();
            if (getter == null) return new MethodBase[0];
            if (getter.DeclaringType != typeof(BiomeDef)) return new MethodBase[0];
            if (getter.IsStatic) return new MethodBase[0]; 
            if (getter.ReturnType != typeof(IEnumerable<PawnKindDef>)) return new MethodBase[0];
            if (getter.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { getter };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7029 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7029 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G7029 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo tg0 = tg[0] as MethodInfo;
            if (tg0 == null || tg0.IsStatic || tg0.DeclaringType != typeof(BiomeDef) ||
                tg0.ReturnType != typeof(IEnumerable<PawnKindDef>) || tg0.GetParameters().Length != 0)
                return "G7029 anchor fail: getter must be instance BiomeDef.AllWildAnimals() -> IEnumerable<PawnKindDef>, Block.";
            MethodInfo post = typeof(G7029).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(BiomeDef), typeof(IEnumerable<PawnKindDef>).MakeByRefType() }, null);
            if (post == null || post.ReturnType != typeof(void))
                return "G7029 anchor fail: Postfix signature.";
            if (AccessTools.Method(typeof(BiomeDef), SyntheticMember, new Type[0]) != null)
                return "G7029 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        [HarmonyPostfix]
        private static void Postfix(BiomeDef __instance, ref IEnumerable<PawnKindDef> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                calls++;
                if (__instance == null || __result == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                List<PawnKindDef> cached;
                lock (Lock)
                {
                    if (!Cache.TryGetValue(__instance, out cached))
                    {
                        cached = new List<PawnKindDef>();
                        foreach (PawnKindDef kind in __result) cached.Add(kind);
                        Cache.Add(__instance, cached);
                        builds++;
                    }
                }
                hits++;
                // 关键：必须交付非 IList 的 IEnumerable，否则消费面在
                // GenCollection::TryRandomElementByWeight 内会从慢路径换到快路径
                // （Rand::Range -> Rand::Value），抽签次数与选中个体可能改变。
                if (meter) ModuleProbe.Hit(Slot);
                __result = new CachedNonListEnumerable<PawnKindDef>(cached);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7029.物化失败/" + Gate.Desc(e));
                // fail-open：__result 保持原迭代器 ⇒ 行为与未装补丁逐位一致
            }
        }

        public static string Report()
        {
            return "G7029 calls=" + calls + "｜builds=" + builds + "｜hits=" + hits + "｜faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

    }

    // ---------------------------------------------------------------------
    // 只实现 IEnumerable<T> 的包装：刻意不实现 IList<T>，
    // 从而 isinst IList 为 false，调用方的快/慢路径选择不变 ⇒
    // 分派与未装补丁时完全一致。
    // 形参名：CachedNonListEnumerable<T>(IEnumerable<T> inner)
    // ---------------------------------------------------------------------
    internal sealed class CachedNonListEnumerable<T> : IEnumerable<T>
    {
        private readonly IEnumerable<T> inner;

        internal CachedNonListEnumerable(IEnumerable<T> inner)
        {
            this.inner = inner;
        }

        public IEnumerator<T> GetEnumerator() { return inner.GetEnumerator(); }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return inner.GetEnumerator();
        }
    }
    
    
}
