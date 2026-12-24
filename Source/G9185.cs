using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // G9185：RimWorld.ThingSetMaker_StackCount::Generate(ThingSetMakerParams, List<Thing>)
    
    
    //
    
    
    
    
    //   参数名实读：parms、outThings（第 1、2 个参数）。
    
    
    //   AllowedThingDefs（rid 46117，protected virtual，7 字节）只做一件事：call ThingSetMakerUtility::GetAllowedThingDefs(parms)
    
    //     PawnsFinder...Colonists 取头衔，最终再叠两层 Where。每调用一次就重建一次整条管线。
    //   循环体（逐指令核对，未改一笔）：IntRange.get_RandomInRange、Mathf.Max、ThingSetMakerUtility::TryGetRandomThingWhichCanWeighNoMoreThan、
    //     ThingMaker::MakeThing、ThingSetMakerUtility::AssignQuality、StatExtension::GetStatValue(Mass) ×2、
    
    //   TryGetRandomThingWhichCanWeighNoMoreThan 对传入序列只走 Enumerable.Where/Enumerable.TryGetRandom，
    //     不做任何运行时类型判定（已逐指令核对），故「同序列不同实现」不改变元素序列与 Rand 消费次数。
    //
    // -- 本模块做什么 --
    //   Prefix 整体接管 Generate：把 AllowedThingDefs 的结果一次性物化进 [ThreadStatic] 复用缓冲，
    //   之后入口判空与循环里每次 TryGetRandom 都复用同一份缓冲。
    //   原体每次调用要付：1 条惰性管线重建 + Any() 的枚举器分配与一次 MoveNext + 循环每轮重新枚举整条管线；
    //   本模块付：1 条管线重建 + 1 次全枚举。循环轮数 k>=1 时恒不劣，k>=2 时净省 k-1 次管线枚举。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：循环体逐指令照抄（含 (massTotal == float.MaxValue) ? float.MaxValue : massTotal - usedMass 的三元、
    //      Clamp(n,1,stackLimit) 的次序、Pawn 的两处豁免），MakeThing/AssignQuality/GetStatValue 全部原样调用。
    //   2. 读取面：parms 各字段、thing.def.stackLimit、StatDefOf.Mass 的读取次数与次序不变。
    //   3. 随机序：RandomInRange 仍在原位调用一次；TryGetRandom 每轮一次的调用次数与实参序列完全一致（缓冲内容 = 原序列）。
    //   4. 存档：不写 Scribe 字段、不建 ThingDef/Def 数据库对象、不碰 Rand 以外的全局状态。
    //   5. 线程：只在宿主原调用线程执行；缓冲为 [ThreadStatic]，try/finally 退出 Clear，不跨线程、不跨调用持有宿主引用。
    //   6. 异常面：物化阶段（未写入、未消费 Rand）异常才 fallbacks++ 并 return true；Rand 消费前(commit)后一律上抛。
    //      接管阶段一旦已写入 outThings 则不再吞异常（吞掉再交还原生执行会让同一批 Thing 重复生效），finally 只清缓冲。
    //
    
    
    //      恒 >= 1，且 RandomInRange 在循环前就消费一次 Rand；在它之前早退会同时改变随机序与产出，违反 ColdCore 的严格等价约束。
    
    
    //      ThingSetMaker_StackCount」为守卫（子类若覆盖 AllowedThingDefs 则本模块静态取值不等价，一律交还原生）。
    
    //
    // -- 已知残差（如实声明）--
    //   宿主改版/目标缺失/门关/非精确类型 => bypassed/fallbacks 并 return true。本模块不跨帧缓存游戏数据。
    [LeanModule("G9185", "物集堆叠生成：允许集合一次物化复用，免去入口迭代器与重复管线", 1, HostGen.V17)]
    public static class G9185
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（877）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 876;

        public const string ContractId = "G9185.VC-RH-THINGSETMAKER_LINQ_ALLOC.stackcount-alloweddefs-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.ThingSetMaker_StackCount::Generate(ThingSetMakerParams,List<Thing>)@0x0600B424" +
            "（1.7 实测：fat 头 codeSize=326 / 118 指令 / 18 次调用 / 1 条回边 / 10 个局部变量 / 实例方法）。\n" +
            "消除的成本：每次调用重建的 AllowedThingDefs 惰性 LINQ 管线（闭包 + 两层 Where 委托 + 迭代器）被入口 Any 与循环内每轮 " +
            "TryGetRandomThingWhichCanWeighNoMoreThan 反复枚举；改为一次物化进 [ThreadStatic] 复用缓冲后，入口判空与全部轮次共用同一份序列。\n" +
            "做法：Harmony Prefix 整体接管 Generate，循环体逐指令等价照抄（MakeThing / AssignQuality / GetStatValue / Clamp / stackCount 写入全部原样），" +
            "只把「反复重建并枚举允许集合」换成「物化一次、复用缓冲」，缓冲在 try/finally 里 Clear。\n" +
            "行为严格等价依据：元素序列与枚举次序不变、RandomInRange 与 TryGetRandom 的调用次数与实参序列不变、Pawn 豁免与三元取值逐字一致、" +
            "outThings 的 Add 序与 stackCount 的 Clamp 次序不变。\n" +
            "安全阀：门关闭 / 目标缺失 / 运行时类型非精确 / 物化阶段异常 => bypassed/fallbacks 并 return true 交还原生执行。\n" +
            "触发条件：ThingSetMaker_StackCount 生成堆叠物集时（COLD_BOOT，非每帧）。";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long skippedEmpty;
        private static long bypassed;
        private static long fallbacks;

        // 线程内复用；[ThreadStatic] 不能带初始化器，按需创建（惰性原则：不在静态构造里读运行态）
        [ThreadStatic] private static List<ThingDef> scratchDefs;
        // Nest guard: depth>0 means the outer frame owns scratchDefs; a nested frame uses its own list
        [ThreadStatic] private static int scratchDepth;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每次重试反射
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(ThingSetMaker_StackCount),
                    "Generate",
                    new[] { typeof(ThingSetMakerParams), typeof(List<Thing>) });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9185 解析失败/" + Gate.Desc(ex);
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
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9185), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        private static List<ThingDef> Scratch()
        {
            List<ThingDef> buf = scratchDefs;
            if (buf == null) { buf = new List<ThingDef>(256); scratchDefs = buf; }
            return buf;
        }

        // =================================================================
        // Prefix：整体接管。先物化允许集合（唯一的行为等价改写点），再逐指令等价重放循环。
        // =================================================================
        private static bool Prefix(ThingSetMaker_StackCount __instance, ThingSetMakerParams parms, List<Thing> outThings)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || outThings == null) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }

            // 只对精确类型接管：子类可能覆盖 AllowedThingDefs，那时静态取 AllowedThingDefs 不等价，交还原生
            if (__instance.GetType() != typeof(ThingSetMaker_StackCount)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }

            bool ownsScratch;
            List<ThingDef> buffer;
            if (scratchDepth > 0) { buffer = new List<ThingDef>(256); ownsScratch = false; }
            else { buffer = Scratch(); scratchDepth = 1; ownsScratch = true; }
            try
            {
            try
            {
                buffer.Clear();
                IEnumerable<ThingDef> allowed = ThingSetMakerUtility.GetAllowedThingDefs(parms);
                if (allowed != null)
                {
                    foreach (ThingDef def in allowed) buffer.Add(def);
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9185", e);
                fallbacks++;
                buffer.Clear();
                return true; // 尚未写入任何东西：安全交还原生
            }

            if (buffer.Count == 0)
            {
                
                skippedEmpty++;
                hits++;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }

            bool committed = false;
            try
            {
                TechLevel techLevel = parms.techLevel.GetValueOrDefault();
                IntRange range = parms.countRange ?? IntRange.One;
                float massTotal = parms.maxTotalMass.GetValueOrDefault(float.MaxValue);
                // point of no return: set before RandomInRange consumes Rand
                committed = true;
                int remaining = Mathf.Max(range.RandomInRange, 1);
                float usedMass = 0f;

                while (remaining > 0)
                {
                    float massBudget = (massTotal == float.MaxValue) ? float.MaxValue : (massTotal - usedMass);
                    ThingStuffPair pair;
                    if (!ThingSetMakerUtility.TryGetRandomThingWhichCanWeighNoMoreThan(
                            buffer, techLevel, massBudget, parms.qualityGenerator, out pair))
                    {
                        break; 
                    }

                    Thing thing = ThingMaker.MakeThing(pair.thing, pair.stuff);
                    ThingSetMakerUtility.AssignQuality(thing, parms.qualityGenerator);

                    int count = remaining;
                    if (massTotal != float.MaxValue && !(thing is Pawn))
                    {
                        count = Mathf.Min(count, Mathf.FloorToInt((massTotal - usedMass) / thing.GetStatValue(StatDefOf.Mass, true, -1)));
                    }
                    count = Mathf.Clamp(count, 1, thing.def.stackLimit);
                    thing.stackCount = count;
                    remaining -= count;
                    outThings.Add(thing);
                    committed = true;
                    if (!(thing is Pawn))
                    {
                        usedMass += thing.GetStatValue(StatDefOf.Mass, true, -1) * (float)thing.stackCount;
                    }
                }
            }
            catch (Exception ex)
            {
                if (committed) throw; // Rand consumed: never fall back to vanilla // 已写入 outThings：再交还原生执行会重复生效，保持原异常语义
                fallbacks++;
                if (State != null) State.Reason = "G9185 接管失败/" + Gate.Desc(ex);
                return true;
            }
            finally
            {
                buffer.Clear();
            }

            hits++;
            if (meter) ModuleProbe.Hit(Slot); return false;
            }
            finally
            {
                buffer.Clear();
                if (ownsScratch) scratchDepth--;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9185 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9185 目标方法缺失：ThingSetMaker_StackCount::Generate(ThingSetMakerParams, List<Thing>)";
            if (t.DeclaringType != typeof(ThingSetMaker_StackCount))
                return "G9185 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9185 目标极性错误：Generate 1.7 实测为实例方法，必须用 __instance 绑定";
            if (t.ReturnType != typeof(void))
                return "G9185 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";
            ParameterInfo[] tp = t.GetParameters();
            if (tp.Length != 2 || tp[0].ParameterType != typeof(ThingSetMakerParams) || tp[1].ParameterType != typeof(List<Thing>))
                return "G9185 目标签名异常：1.7 实测 (ThingSetMakerParams parms, List<Thing> outThings)";

            MethodInfo pre = typeof(G9185).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9185 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9185 Prefix 返回类型异常：要求 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3
                || pp[0].ParameterType != typeof(ThingSetMaker_StackCount)
                || pp[1].ParameterType != typeof(ThingSetMakerParams)
                || pp[2].ParameterType != typeof(List<Thing>))
                return "G9185 Prefix 形参异常：要求 (ThingSetMaker_StackCount __instance, ThingSetMakerParams parms, List<Thing> outThings)";

            
            int codeSize = S062IlScan.CodeSize(t);
            if (codeSize <= 0)
                return "G9185 锚点：目标方法体不可读（codeSize=" + codeSize + "）";
            int insns = S062IlScan.CountInstructions(t);
            if (insns <= 0)
                return "G9185 锚点：指令解码失败（insns=" + insns + "，可能是操作码表或方法头判型失配）";

            int allowedCalls = S062IlScan.CountCall(t, "AllowedThingDefs", "ThingSetMaker_StackCount");
            int anyCalls = S062IlScan.CountCall(t, "Any", "Enumerable");
            if (allowedCalls != 1 || anyCalls != 1)
                return "G9185 锚点：入口形态已漂移（AllowedThingDefs=" + allowedCalls + "，Enumerable::Any=" + anyCalls + "，1.7 实测各 1）";

            int tryRand = S062IlScan.CountCall(t, "TryGetRandomThingWhichCanWeighNoMoreThan", "ThingSetMakerUtility");
            int make = S062IlScan.CountCall(t, "MakeThing", "ThingMaker");
            int assign = S62Assign(t);
            if (tryRand != 1 || make != 1 || assign != 1)
                return "G9185 锚点：循环体调用面已漂移（TryGetRandom=" + tryRand + "，MakeThing=" + make + "，AssignQuality=" + assign + "，1.7 实测各 1）";

            // 自校准关系：每取一次质量必对应一个 StatDefOf::Mass 字段引用；且循环内恰好两处（Clamp 前、累加处）
            int statCalls = S062IlScan.CountCall(t, "GetStatValue", "StatExtension");
            int massFields = S062IlScan.CountField(t, "Mass", "StatDefOf");
            if (statCalls != massFields || statCalls != 2)
                return "G9185 锚点：质量取值点与 Mass 字段引用不配对（GetStatValue=" + statCalls + "，Mass=" + massFields + "）";

            int stackFields = S062IlScan.CountField(t, "stackCount", "Thing");
            if (stackFields != 2)
                return "G9185 锚点：stackCount 访问=" + stackFields + "，1.7 实测 2（1 读 + 1 写）";
            int randCalls = S062IlScan.CountCall(t, "get_RandomInRange", "IntRange");
            if (randCalls != 1)
                return "G9185 锚点：RandomInRange=" + randCalls + "，1.7 实测 1（随机序约束）";
            int clamps = S062IlScan.CountCall(t, "Clamp", "Mathf");
            if (clamps != 1)
                return "G9185 锚点：Mathf::Clamp=" + clamps + "，1.7 实测 1";
            int isinsts = S062IlScan.CountOp(t, "isinst");
            if (isinsts != 2)
                return "G9185 锚点：isinst=" + isinsts + "，1.7 实测 2（两处 Pawn 豁免）";

            // 负对照：判据必须能 fail，否则是恒真校验
            if (AccessTools.Method(typeof(ThingSetMaker_StackCount), "GenerateUniqueForbidden",
                    new[] { typeof(ThingSetMakerParams), typeof(List<Thing>) }) != null)
                return "G9185 负对照失守：编造方法 GenerateUniqueForbidden 竟然存在（判据空转）";
            return null;
        }

        // AssignQuality 单独包一层，只为让上面的锚点行保持可读（被调者判定一致）
        private static int S62Assign(MethodBase mb)
        {
            return S062IlScan.CountCall(mb, "AssignQuality", "ThingSetMakerUtility");
        }

        public static void Clear()
        {
            hits = 0;
            skippedEmpty = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9185 接管=" + hits + "｜空集跳过=" + skippedEmpty + "｜放行=" + bypassed + "｜故障回落=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
