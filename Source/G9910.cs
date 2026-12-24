using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // G9910 · RimWorld.GameComponent_PsychicRitualManager::GameComponentTick()
    
    
    // 即使 ritualCooldowns 为空（绝大多数时候），每 tick 仍产生闭包/迭代器/List 堆分配。
    // 方案：Prefix 绑定 __instance，反射 private 字段 ritualCooldowns / availableRitualDefs：
    //   - State 为 null/未激活/非主线程 -> return true 放回原版；
    //   - !ModsConfig.AnomalyActive -> return false（跳过原版立即返回，逐字等价）；
    //   - ritualCooldowns == null || Count == 0 -> 若 availableRitualDefs 非空则 Clear()，return false（跳过 Where+ToList）；
    //   - Count > 0 -> return true 交回原版执行，零行为/顺序差异风险；
    //   - 任何异常 -> Gate.Block + return true（Fail-safe 回退原生）。
    // availableRitualDefs 在 1.7 当前版本全类仅 .ctor/GameComponentTick 读写，ExposeData 只序列化 ritualCooldowns。
    [LeanModule("G9910", "GameComponent_PsychicRitualManager.GameComponentTick 空冷却表跳过每tick Where+ToList 堆分配", 1, HostGen.V17), HarmonyPatch]
    public static class G9910
    {
        public static ModuleState State;
        private const int Slot = 900;
        public const string ContractId = "G9910.B3BT-T01-007.psychic-ritual-empty-cooldowns-skip.v1";
        public const string ContractDescription =
            "改什么：GameComponent_PsychicRitualManager.GameComponentTick 在 ModsConfig.AnomalyActive 为真时，每 tick 无条件执行 ritualCooldowns.Where(...).ToList()，即使冷却表为空也持续分配闭包/迭代器/List；且 availableRitualDefs 每次被重赋为新的空表。\n" +
            "做法：Prefix 绑定 __instance，读取 private 实例字段 ritualCooldowns 与 availableRitualDefs（强类型直读委托）。State 未启用/非主线程 -> return true；!ModsConfig.AnomalyActive -> return false（原版立刻 return，无副作用）；ritualCooldowns == null -> return true 放行原版（保留原版 Where 的 NRE 语义）；Count == 0 -> 若 availableRitualDefs 非空则 Clear() 后 return false（跳过 Where+ToList 分配）；Count > 0 -> return true 交回原版执行。\n" +
            "等价性：1.7 当前版本全类可用引用核实 availableRitualDefs 仅 .ctor 与 GameComponentTick 读写，ExposeData 只序列化 ritualCooldowns；空消费表时原版生成的 Where 结果为空、foreach 零次，唯一可见结果是把 availableRitualDefs 置空；本模块在该分支清空旧表并跳过分配，语义一致。\n" +
            "安全阀：State==null/!Active/非主线程/字段解析失败/任何异常 -> return true（异常先 Gate.Block）；Validate 锚定 HostGen.V17、目标实例无参 void、两字段非静态及类型、codeSize=.../60 指令、get_AnomalyActive 1、Where 1、ToList 1、两字段各 2 次引用。";

        private static MethodInfo targetMethod;
        private static FieldInfo fCooldowns;
        private static FieldInfo fAvailable;
        // ⚠ 注意：① 两个 FieldInfo.GetValue 热路径反射 ⇒ 一次性编译的强类型直读委托；
        //             ② ritualCooldowns == null 时原版 Where 会抛 NRE（本模块曾静默吞掉）⇒ 改为放行原版，保留 NRE 语义。
        private static Func<GameComponent_PsychicRitualManager, Dictionary<PsychicRitualDef, int>> cooldownsGet;
        private static Func<GameComponent_PsychicRitualManager, List<KeyValuePair<PsychicRitualDef, int>>> availableGet;
        private static long hits, misses, fallbacks, faults;

        private static bool EnsureResolved()
        {
            if (targetMethod == null)
            {
                targetMethod = typeof(GameComponent_PsychicRitualManager).GetMethod(
                    "GameComponentTick",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                    null, Type.EmptyTypes, null);
            }
            if (fCooldowns == null)
                fCooldowns = AccessTools.Field(typeof(GameComponent_PsychicRitualManager), "ritualCooldowns");
            if (fAvailable == null)
                fAvailable = AccessTools.Field(typeof(GameComponent_PsychicRitualManager), "availableRitualDefs");
            if (targetMethod != null && fCooldowns != null && fAvailable != null)
            {
                if (cooldownsGet == null)
                {
                    try
                    {
                        DynamicMethod dm = new DynamicMethod("G9910_CooldownsGet",
                            typeof(Dictionary<PsychicRitualDef, int>),
                            new Type[] { typeof(GameComponent_PsychicRitualManager) },
                            typeof(GameComponent_PsychicRitualManager), true);
                        ILGenerator ig = dm.GetILGenerator();
                        ig.Emit(OpCodes.Ldarg_0);
                        ig.Emit(OpCodes.Ldfld, fCooldowns);
                        ig.Emit(OpCodes.Ret);
                        cooldownsGet = (Func<GameComponent_PsychicRitualManager, Dictionary<PsychicRitualDef, int>>)
                            dm.CreateDelegate(typeof(Func<GameComponent_PsychicRitualManager, Dictionary<PsychicRitualDef, int>>));
                    }
                    catch (Exception) { cooldownsGet = null; }
                }
                if (availableGet == null)
                {
                    try
                    {
                        DynamicMethod dm = new DynamicMethod("G9910_AvailableGet",
                            typeof(List<KeyValuePair<PsychicRitualDef, int>>),
                            new Type[] { typeof(GameComponent_PsychicRitualManager) },
                            typeof(GameComponent_PsychicRitualManager), true);
                        ILGenerator ig = dm.GetILGenerator();
                        ig.Emit(OpCodes.Ldarg_0);
                        ig.Emit(OpCodes.Ldfld, fAvailable);
                        ig.Emit(OpCodes.Ret);
                        availableGet = (Func<GameComponent_PsychicRitualManager, List<KeyValuePair<PsychicRitualDef, int>>>)
                            dm.CreateDelegate(typeof(Func<GameComponent_PsychicRitualManager, List<KeyValuePair<PsychicRitualDef, int>>>));
                    }
                    catch (Exception) { availableGet = null; }
                }
            }
            return targetMethod != null && fCooldowns != null && fAvailable != null
                && cooldownsGet != null && availableGet != null;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            EnsureResolved();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9910要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9910宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            EnsureResolved();
            if (targetMethod == null)
                return "G9910目标方法缺失：RimWorld.GameComponent_PsychicRitualManager::GameComponentTick()";
            if (targetMethod.IsStatic)
                return "G9910锚点失败：GameComponentTick 变成了静态方法";
            if (targetMethod.ReturnType != typeof(void))
                return "G9910锚点失败：GameComponentTick 返回类型漂移";
            if (targetMethod.GetParameters().Length != 0)
                return "G9910锚点失败：GameComponentTick 参数个数漂移";
            if (targetMethod.DeclaringType != typeof(GameComponent_PsychicRitualManager))
                return "G9910锚点失败：GameComponentTick 声明类型漂移";

            if (fCooldowns == null)
                return "G9910字段缺失：GameComponent_PsychicRitualManager::ritualCooldowns";
            if (fCooldowns.IsStatic)
                return "G9910字段极性错误：ritualCooldowns 不应为 static（Prefix 按实例读取）";
            if (fCooldowns.FieldType != typeof(Dictionary<PsychicRitualDef, int>))
                return "G9910字段类型漂移：ritualCooldowns 类型=" + fCooldowns.FieldType.FullName;
            if (fAvailable == null)
                return "G9910字段缺失：GameComponent_PsychicRitualManager::availableRitualDefs";
            if (fAvailable.IsStatic)
                return "G9910字段极性错误：availableRitualDefs 不应为 static（Prefix 按实例清空）";
            if (fAvailable.FieldType != typeof(List<KeyValuePair<PsychicRitualDef, int>>))
                return "G9910字段类型漂移：availableRitualDefs 类型=" + fAvailable.FieldType.FullName;
            if (cooldownsGet == null || availableGet == null)
                return "G9910锚点失败：字段直读委托编译失败（cooldownsGet/availableGet）";

            int cs = S062IlScan.CodeSize(targetMethod);
            if (cs != 204) return "G9910锚点失败：codeSize=" + cs + "，要求204";
            int nIns = S062IlScan.CountInstructions(targetMethod);
            if (nIns != 60) return "G9910锚点失败：指令数=" + nIns + "，要求60";
            int nAnomaly = S062IlScan.CountCall(targetMethod, "get_AnomalyActive", "ModsConfig");
            int nWhere = S062IlScan.CountCall(targetMethod, "Where", "Enumerable");
            int nToList = S062IlScan.CountCall(targetMethod, "ToList", "Enumerable");
            if (nAnomaly < 0 || nWhere < 0 || nToList < 0)
                return "G9910锚点失败：方法体不可读（IL解码失败）";
            if (nAnomaly != 1) return "G9910锚点失败：get_AnomalyActive=" + nAnomaly + "，要求1";
            if (nWhere != 1) return "G9910锚点失败：Enumerable.Where=" + nWhere + "，要求1";
            if (nToList != 1) return "G9910锚点失败：Enumerable.ToList=" + nToList + "，要求1";
            int nCool = S062IlScan.CountField(targetMethod, "ritualCooldowns", "GameComponent_PsychicRitualManager");
            int nAvail = S062IlScan.CountField(targetMethod, "availableRitualDefs", "GameComponent_PsychicRitualManager");
            if (nCool != 2 || nAvail != 2)
                return "G9910锚点失败：ritualCooldowns/availableRitualDefs 引用=" + nCool + "/" + nAvail + "，要求2/2";
            int nLdfld = S062IlScan.CountOp(targetMethod, "ldfld");
            int nStfld = S062IlScan.CountOp(targetMethod, "stfld");
            int nLdftn = S062IlScan.CountOp(targetMethod, "ldftn");
            int nNewobj = S062IlScan.CountOp(targetMethod, "newobj");
            int nBrtrue = S062IlScan.CountOp(targetMethod, "brtrue.s");
            int nRet = S062IlScan.CountOp(targetMethod, "ret");
            if (nLdfld != 6 || nStfld != 1 || nLdftn != 1 || nNewobj != 1 || nBrtrue != 3 || nRet != 2)
                return "G9910锚点失败：ldfld/stfld/ldftn/newobj/brtrue.s/ret=" +
                    nLdfld + "/" + nStfld + "/" + nLdftn + "/" + nNewobj + "/" + nBrtrue + "/" + nRet +
                    "，要求6/1/1/1/3/2";
            int nStr = S062IlScan.CountLdstr(targetMethod, "PsychicRitualCanBeCastAgain");
            if (nStr != 1) return "G9910锚点失败：ldstr PsychicRitualCanBeCastAgain=" + nStr + "，要求1";
            int nFin = S062IlScan.CountCall(targetMethod, "get_IsFinished", "ResearchProjectDef");
            if (nFin != 1) return "G9910锚点失败：ResearchProjectDef.get_IsFinished=" + nFin + "，要求1";

            MethodInfo pre = typeof(G9910).GetMethod("Prefix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null) return "G9910 Prefix 方法缺失";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(GameComponent_PsychicRitualManager __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
            if (__instance == null)
            {
                fallbacks++;
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
            try
            {
                if (!EnsureResolved())
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Fallback(Slot);
                    return true;
                }
                if (!ModsConfig.AnomalyActive)
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                Dictionary<PsychicRitualDef, int> cooldowns = cooldownsGet(__instance);
                if (cooldowns == null)
                {
                    // ⚠ 原版 ritualCooldowns.Where 会抛 NRE —— 原把 null 当空表跳过会吞掉该异常；
                    //   改为放行原版，保留异常语义（与 !AnomalyActive 之外的路径逐字一致）。
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                if (cooldowns.Count == 0)
                {
                    List<KeyValuePair<PsychicRitualDef, int>> available = availableGet(__instance);
                    if (available != null && available.Count > 0)
                        available.Clear();
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G9910.prefix/" + Gate.Desc(e)); } catch { }
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
        }

        public static void Clear()
        {
            hits = misses = fallbacks = faults = 0;
            targetMethod = null;
            fCooldowns = null;
            fAvailable = null;
            cooldownsGet = null;
            availableGet = null;
        }

        public static string Report()
        {
            return "G9910 命中=" + hits + " 未命中=" + misses + " 回退=" + fallbacks + " 故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) +
                   " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G9910 跳过空冷却表tick=" + hits + "｜冷却非空放行原生=" + misses +
                   "｜回退=" + fallbacks + "｜故障=" + faults;
        }
    }
}
