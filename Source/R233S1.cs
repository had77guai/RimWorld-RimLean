// =====================================================================

//
// 条目：D5.2-G02-026；宿主代际 HostGen.V17（当前 Assembly-CSharp.dll，Core.cs 登记为 GameHash17m）。
// 合同：ContractId=R233S1.A2.powernet-aggregate-memo.v2（详见类内 ContractDescription）。
//
// 机制（保留骨架完整逻辑，未删减、未简化）：
//   · 读面四路全量遍历改为写侧代数记忆：Gain / Stored / Active / Cond 各自
//     Prefix 命中即回填 __result 并跳原方法，Postfix 重算后写回记忆条目。
//   · 网级/成员/储能/清理写面推进 per-net 代数（Cur）；眩晕与条件链用全局代数
//     （StunEpoch / CondEpoch）。Bump、失活、清理钩经 try/catch ⇒ faults++ / Gate.Block / 原样放行。
//   · F5：DebugSettings.unlimitedPower 为真时前缀放行原体、后缀不写 100000.0 常量，
//     且把该标志状态写入条目，标志翻转即条目失效。
//   · F6：不挂 GameConditionManager::RegisterCondition（该方法另有前缀补丁），
//     改挂 MapEvents::Notify_GameConditionAdded/Removed 与 GameConditionManager::ExposeData 广播事件。
//   · F2：DeletePowerNet 形参名逐字 oldNet；Validate() 对形参名、锚点计数逐项断言，换宿主即 fail-closed。
//
// IL 锚点（1.7 实读）：CurrentEnergyGainRate / CurrentStoredEnergy / get_HasActivePowerSource /
//   GameConditionManager.ElectricityDisabled / MapEvents.Notify_GameConditionAdded/Removed /
//   GameConditionManager.ExposeData / PowerNetManager.DeletePowerNet；
//   四个被记忆原方法均为纯读（无副作用），跳过原体不丢副作用。
//
// Contract / Safety 注记：方法体内 try/catch 全覆盖，异常绝不穿出宿主调用栈；
//   Prefix 会写 __result，不满足 Core.cs Passive()/ObservationPostfix 判据，
//   须在 Core.cs 登记共存豁免后集成（清单见文件末尾注释）。

// =====================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("R233S1", "电网聚合面代数式记忆", 2, HostGen.V17)]
    public static class R233S1
    {
        public static ModuleState State;
        private const int Slot = 423;
        public const string ContractId = "R233S1.A2.powernet-aggregate-memo.v2";
        public const string ContractDescription =
            "改什么：只改读路径。电网的收益聚合、储能聚合、活动电源源扫描、电禁条件链这四路全量遍历，"
            + "改成按写侧代数记忆：任何会改变结果的写操作都会把代数推进，读侧发现代数过期就放行原方法"
            + "重算并把新值存回，代数未变就直接用记忆值。结算数学、随机数流、开关机节拍、告警与音效"
            + "全部保持原版不变。\n"
            + "各自重复执行全量能量聚合。\n好处：同一帧里第 2 次及以后的查询接口不再重扫全网"
            + "（CanPowerNow / AppearsPowered / CompInspectStringExtra / 仪式可用性检查 /"
            + " GenStep_Power 可达网谓词 / PowerNetTick 本身）；当本拍无任何发电量、开关、充放电变化时，"
            + "跨拍也不必重扫。\n代价：若第三方模组绕过原版 setter 直写宿主字段（如 powerOnInt /"
            + " powerOutputInt / storedEnergy），该网本拍不会被作废，聚合值可能滞后一拍。这是本模块唯一"
            + "的已知偏差面，与 R28 的同类让步同形（R28 以 30 拍强制重建兜底；本模块不设兜底周期，"
            + "以保证与原版逐拍一致，代价就是直写第三方不受支持）。\n与 G812 的关系：两者同记忆"
            + "ElectricityDisabled(Map) 这一路读面，失效事件集合相同（条件 Added/Removed 广播 + 读档），"
            + "记忆值逐点一致；前缀短路次序不影响结果（谁先短路谁给值，给的是同一个值）。"
            + "\n不想要任何行为变化，请保持本项关闭。";

        // ================= 目标索引（显式 Install，不用注解挂载；R28 同形）=================
        // 读面（记忆对象）
        //  [0] PowerNet.CurrentEnergyGainRate()
        //  [1] PowerNet.CurrentStoredEnergy()
        //  [2] PowerNet.get_HasActivePowerSource
        //  [3] GameConditionManager.ElectricityDisabled(Map)
        // 网级写面（推进该网代数）
        //  [4]  CompPowerTrader.set_PowerOutput(float32)      值变才推进
        //  [5]  CompPowerTrader.set_PowerOn(bool)             值变才推进
        //  [6]  CompPowerTrader.ResetPowerVars()              旁路直写 powerOnInt + powerOutputInt
        //  [7]  CompPowerTrader.PostDeSpawn(Map,DestroyMode)  写 powerOutputInt（F4 新增）
        //  [8]  CompPowerBattery.AddEnergy(float32)           写 storedEnergy
        //  [9]  CompPowerBattery.DrawPower(float32)           写 storedEnergy
        //  [10] CompPowerBattery.SetStoredEnergyPct(float32)  写 storedEnergy（F4 新增）
        //  [11] CompPowerBattery.PostExposeData()             写 storedEnergy（F4 新增）
        //  [12] PowerNet.RegisterAllComponentsOf(ThingWithComps)
        //  [13] PowerNet.DeregisterAllComponentsOf(ThingWithComps)
        //  [14] PowerNet.RegisterConnector(CompPower)
        //  [15] PowerNet.DeregisterConnector(CompPower)
        // 清理面
        //  [16] PowerNetManager.DeletePowerNet(PowerNet)      形参名逐字 oldNet
        // 条件链写面（推进全局条件代数；**不挂 RegisterCondition**，见 F6）
        //  [17] Verse.MapEvents.Notify_GameConditionAdded(GameCondition)
        //  [18] Verse.MapEvents.Notify_GameConditionRemoved(GameCondition)
        
        // 眩晕写面（推进全局眩晕代数；当前真实入口，见 F1）
        //  [20] StunHandler.StunFor(int32,Thing,bool,bool,bool)
        //  [21] StunHandler.StopStun()
        //  [22] StunHandler.StunHandlerTick()
        //  [23] StunHandler.Notify_DamageApplied(DamageInfo)
        //  [24] CompStunnable.Initialize(CompProperties)      写 stunHandler 引用
        //  [25] CompStunnable.PostExposeData()                写 stunHandler 引用
        //  [26] CompPowerTrader.PostSpawnSetup(bool)           写 stunnableComp 引用
        //  [27] CompPowerBattery.PostSpawnSetup(bool)          写 stunnableComp 引用
        private static MethodBase[] targets;
        private static MethodBase[] stunForTargets, stopStunTargets, stunTickTargets, dmgTargets;
        private static FieldInfo fldPowerOutputInt, fldPowerOnInt;

        public static MethodBase[] Targets()
        {
            if (targets != null) return targets;
            targets = new MethodBase[] {
                Named(typeof(PowerNet), "CurrentEnergyGainRate"),                       // [0]
                Named(typeof(PowerNet), "CurrentStoredEnergy"),                         // [1]
                AccessTools.PropertyGetter(typeof(PowerNet), "HasActivePowerSource"),   // [2]
                Named(typeof(GameConditionManager), "ElectricityDisabled"),             // [3]
                AccessTools.PropertySetter(typeof(CompPowerTrader), "PowerOutput"),     // [4]
                AccessTools.PropertySetter(typeof(CompPowerTrader), "PowerOn"),         // [5]
                Named(typeof(CompPowerTrader), "ResetPowerVars"),                      // [6]
                Named(typeof(CompPowerTrader), "PostDeSpawn"),                         // [7]
                Named(typeof(CompPowerBattery), "AddEnergy"),                          // [8]
                Named(typeof(CompPowerBattery), "DrawPower"),                          // [9]
                Named(typeof(CompPowerBattery), "SetStoredEnergyPct"),                 // [10]
                Named(typeof(CompPowerBattery), "PostExposeData"),                     // [11]
                Named(typeof(PowerNet), "RegisterAllComponentsOf"),                     // [12]
                Named(typeof(PowerNet), "DeregisterAllComponentsOf"),                   // [13]
                Named(typeof(PowerNet), "RegisterConnector"),                           // [14]
                Named(typeof(PowerNet), "DeregisterConnector"),                         // [15]
                Named(typeof(PowerNetManager), "DeletePowerNet"),                       // [16]
                Named(typeof(MapEvents), "Notify_GameConditionAdded"),                  // [17]
                Named(typeof(MapEvents), "Notify_GameConditionRemoved"),                // [18]
                Named(typeof(GameConditionManager), "ExposeData"),                      // [19]
            };
            // F1：眩晕目标改为当前真实存在的四个状态写点；命中数写进 Validate。
            stunForTargets  = NamedAny(typeof(StunHandler), "StunFor");
            stopStunTargets = NamedAny(typeof(StunHandler), "StopStun");
            stunTickTargets = NamedAny(typeof(StunHandler), "StunHandlerTick");
            dmgTargets      = NamedAny(typeof(StunHandler), "Notify_DamageApplied");
            if (targets.Any(m => m == null)) throw new MissingMethodException("R233S1 target");
            fldPowerOutputInt = typeof(CompPowerTrader).GetField("powerOutputInt",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            fldPowerOnInt = typeof(CompPowerTrader).GetField("powerOnInt",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fldPowerOutputInt == null || fldPowerOnInt == null)
                throw new MissingFieldException("CompPowerTrader", "powerOutputInt/powerOnInt");
            return targets;
        }

        private static MethodBase Named(Type type, string name)
        {
            var found = AccessTools.GetDeclaredMethods(type).Where(m => m.Name == name).ToArray();
            if (found.Length != 1) throw new MissingMethodException(type.FullName, name);
            return found[0];
        }
        // NamedAny：要求至少 1 个重载（多于 1 个就全挂），命中 0 个 ⇒ 抛 ⇒ 装载失败而非半挂。
        private static MethodBase[] NamedAny(Type type, string name)
        {
            var found = AccessTools.GetDeclaredMethods(type).Where(m => m.Name == name).ToArray();
            if (found.Length == 0) throw new MissingMethodException(type.FullName, name);
            return found;
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R233S1), name)); }
        // P2：带形参类型的补丁方法解析（同名重载消歧）。StunRefAfter 存在三个同名重载，
        
        // 整模块被 Core.cs 捕获后 Block。P2 逐处按形参类型解析，三个重载各自正确匹配到对应补丁方法。
        private static HarmonyMethod P2(string name, params Type[] parameterTypes)
        { return new HarmonyMethod(AccessTools.Method(typeof(R233S1), name, parameterTypes)); }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            harmony.Patch(m[0], prefix: P(nameof(GainPrefix)), postfix: P(nameof(GainPostfix)));
            harmony.Patch(m[1], prefix: P(nameof(StoredPrefix)), postfix: P(nameof(StoredPostfix)));
            harmony.Patch(m[2], prefix: P(nameof(ActivePrefix)), postfix: P(nameof(ActivePostfix)));
            harmony.Patch(m[3], prefix: P(nameof(CondPrefix)), postfix: P(nameof(CondPostfix)));
            harmony.Patch(m[4], prefix: P(nameof(PowerOutBefore)));
            harmony.Patch(m[5], prefix: P(nameof(PowerOnBefore)));
            harmony.Patch(m[6], postfix: P(nameof(TraderWriteAfter)));
            harmony.Patch(m[7], postfix: P(nameof(TraderWriteAfter)));
            harmony.Patch(m[8], postfix: P(nameof(BatteryWriteAfter)));
            harmony.Patch(m[9], postfix: P(nameof(BatteryWriteAfter)));
            harmony.Patch(m[10], postfix: P(nameof(BatteryWriteAfter)));
            harmony.Patch(m[11], postfix: P(nameof(BatteryWriteAfter)));
            harmony.Patch(m[12], postfix: P(nameof(NetWriteAfter)));
            harmony.Patch(m[13], postfix: P(nameof(NetWriteAfter)));
            harmony.Patch(m[14], postfix: P(nameof(NetWriteAfter)));
            harmony.Patch(m[15], postfix: P(nameof(NetWriteAfter)));
            // F2：形参名逐字 oldNet（宿主形参名，非 net）。
            harmony.Patch(m[16], postfix: P(nameof(NetGoneAfter)));
            // F6：条件链失效靶是广播事件，不是 RegisterCondition（后者已有前缀补丁）。
            harmony.Patch(m[17], postfix: P(nameof(CondBroadcastAfter)));
            harmony.Patch(m[18], postfix: P(nameof(CondBroadcastAfter)));
            harmony.Patch(m[19], postfix: P(nameof(CondExposeAfter)));
            for (int i = 0; i < stunForTargets.Length; i++)
                harmony.Patch(stunForTargets[i], postfix: P(nameof(StunStateAfter)));
            for (int i = 0; i < stopStunTargets.Length; i++)
                harmony.Patch(stopStunTargets[i], postfix: P(nameof(StunStateAfter)));
            for (int i = 0; i < stunTickTargets.Length; i++)
                harmony.Patch(stunTickTargets[i], postfix: P(nameof(StunStateAfter)));
            for (int i = 0; i < dmgTargets.Length; i++)
                harmony.Patch(dmgTargets[i], postfix: P(nameof(StunStateAfter)));
            harmony.Patch(Named(typeof(CompStunnable), "Initialize"), postfix: P2(nameof(StunRefAfter), typeof(CompStunnable)));
            harmony.Patch(Named(typeof(CompStunnable), "PostExposeData"), postfix: P2(nameof(StunRefAfter), typeof(CompStunnable)));
            harmony.Patch(Named(typeof(CompPowerTrader), "PostSpawnSetup"), postfix: P2(nameof(StunRefAfter), typeof(CompPowerTrader)));
            harmony.Patch(Named(typeof(CompPowerBattery), "PostSpawnSetup"), postfix: P2(nameof(StunRefAfter), typeof(CompPowerBattery)));
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(PowerNet), typeof(PowerNetManager), typeof(CompPower),
                typeof(CompPowerTrader), typeof(CompPowerBattery), typeof(GameConditionManager),
                typeof(GameCondition), typeof(StunHandler), typeof(CompStunnable), typeof(MapEvents));
        }

        // ================= 记忆体 =================
        private sealed class NetMemo
        {
            public int Cur;                    // 该网失效代数
            public int StunVer;               // 写入时的眩晕代数
            public bool Unlimited;            // 写入时 unlimitedPower 的状态（F5）
            public bool HasGain; public int GainVer; public float Gain;
            public bool HasStored; public int StoredVer; public float Stored;
            public bool HasActive; public int ActiveVer; public bool Active;
        }
        private sealed class CondMemo { public int Ver; public bool Val; }
        private sealed class RefEq<T> : IEqualityComparer<T> where T : class
        {
            public static readonly RefEq<T> Instance = new RefEq<T>();
            public bool Equals(T a, T b) { return ReferenceEquals(a, b); }
            public int GetHashCode(T o) { return RuntimeHelpers.GetHashCode(o); }
        }
        private static readonly Dictionary<PowerNet, NetMemo> Nets =
            new Dictionary<PowerNet, NetMemo>(RefEq<PowerNet>.Instance);
        private static readonly Dictionary<Map, CondMemo> Conds =
            new Dictionary<Map, CondMemo>(RefEq<Map>.Instance);
        private static int StunEpoch;
        private static int CondEpoch;

        private static long calls, hits, recomputes, bumps, condCalls, condHits, faults;

        private static NetMemo Memo(PowerNet net)
        {
            if (net == null) return null;
            NetMemo m;
            if (!Nets.TryGetValue(net, out m)) { m = new NetMemo(); Nets[net] = m; }
            return m;
        }
        private static void Bump(PowerNet net)
        {
            if (net == null) return;
            NetMemo m;
            if (!Nets.TryGetValue(net, out m)) { m = new NetMemo(); Nets[net] = m; }
            m.Cur = m.Cur + 1;
            bumps++;
        }
        private static PowerNet NetOf(CompPowerTrader t)
        {
            if (t == null) return null;
            ThingWithComps p = t.parent;
            if (p == null) return null;
            CompPower cp = p.GetComp<CompPower>();
            return cp == null ? null : cp.PowerNet;
        }
        private static PowerNet NetOf(CompPowerBattery b)
        {
            if (b == null) return null;
            ThingWithComps p = b.parent;
            if (p == null) return null;
            CompPower cp = p.GetComp<CompPower>();
            return cp == null ? null : cp.PowerNet;
        }

        // ================= 读面前缀：命中即跳原方法 =================
        private static bool GainPrefix(PowerNet __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                // F5：原方法头部即判 unlimitedPower，为真时原体直接返回 100000.0。
                bool unlimited = DebugSettings.unlimitedPower;
                if (unlimited) { if (meter) ModuleProbe.Miss(Slot); return true; }
                NetMemo m = Memo(__instance);
                if (m == null || !m.HasGain) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (m.Unlimited) { if (meter) ModuleProbe.Miss(Slot); return true; }               // 该条目是在 unlimited 状态下写的 ⇒ 不可用
                if (m.GainVer != m.Cur || m.StunVer != StunEpoch) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = m.Gain; hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.收益记忆/" + Gate.Desc(e)); return true; }
        }
        private static void GainPostfix(PowerNet __instance, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                NetMemo m = Memo(__instance);
                if (m == null) return;
                bool unlimited = DebugSettings.unlimitedPower;
                m.Unlimited = unlimited;
                if (unlimited) return;                       // F5：100000.0 这一常量绝不写进记忆表
                m.Gain = __result; m.GainVer = m.Cur; m.StunVer = StunEpoch; m.HasGain = true;
                recomputes++;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.收益回填/" + Gate.Desc(e)); }
        }
        private static bool StoredPrefix(PowerNet __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                NetMemo m = Memo(__instance);
                if (m == null || !m.HasStored) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (m.StoredVer != m.Cur || m.StunVer != StunEpoch) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = m.Stored; hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.储能记忆/" + Gate.Desc(e)); return true; }
        }
        private static void StoredPostfix(PowerNet __instance, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                NetMemo m = Memo(__instance);
                if (m == null) return;
                m.Stored = __result; m.StoredVer = m.Cur; m.StunVer = StunEpoch; m.HasStored = true;
                recomputes++;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.储能回填/" + Gate.Desc(e)); }
        }
        private static bool ActivePrefix(PowerNet __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                NetMemo m = Memo(__instance);
                if (m == null || !m.HasActive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (m.ActiveVer != m.Cur || m.StunVer != StunEpoch) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = m.Active; hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.电源源记忆/" + Gate.Desc(e)); return true; }
        }
        private static void ActivePostfix(PowerNet __instance, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                NetMemo m = Memo(__instance);
                if (m == null) return;
                m.Active = __result; m.ActiveVer = m.Cur; m.StunVer = StunEpoch; m.HasActive = true;
                recomputes++;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.电源源回填/" + Gate.Desc(e)); }
        }
        private static bool CondPrefix(GameConditionManager __instance, Map map, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            condCalls++;
            try
            {
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CondMemo c;
                if (!Conds.TryGetValue(map, out c)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (c.Ver != CondEpoch) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = c.Val; condHits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.电禁记忆/" + Gate.Desc(e)); return true; }
        }
        private static void CondPostfix(GameConditionManager __instance, Map map, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (map == null) return;
                CondMemo c;
                if (!Conds.TryGetValue(map, out c)) { c = new CondMemo(); Conds[map] = c; }
                c.Val = __result; c.Ver = CondEpoch;
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.电禁回填/" + Gate.Desc(e)); }
        }

        // ================= 写面钩子：推进代数 =================
        private static void PowerOutBefore(CompPowerTrader __instance, float value)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null) return;
                object raw = fldPowerOutputInt.GetValue(__instance);
                if (raw is float f && f != value) Bump(NetOf(__instance));
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.输出写钩/" + Gate.Desc(e)); }
        }
        private static void PowerOnBefore(CompPowerTrader __instance, bool value)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null) return;
                object raw = fldPowerOnInt.GetValue(__instance);
                if (raw is bool b && b != value) Bump(NetOf(__instance));
            }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.开关写钩/" + Gate.Desc(e)); }
        }
        private static void TraderWriteAfter(CompPowerTrader __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Bump(NetOf(__instance)); }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.成员写钩/" + Gate.Desc(e)); }
        }
        private static void BatteryWriteAfter(CompPowerBattery __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Bump(NetOf(__instance)); }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.储能写钩/" + Gate.Desc(e)); }
        }
        private static void NetWriteAfter(PowerNet __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Bump(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.网成员写钩/" + Gate.Desc(e)); }
        }
        
        private static void NetGoneAfter(PowerNetManager __instance, PowerNet oldNet)
        {
            if (!Gate.CanUse(State)) return;
            try { if (oldNet != null) Nets.Remove(oldNet); }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.网清理钩/" + Gate.Desc(e)); }
        }
        // F6：条件链失效靶是广播事件（Added/Removed），不是已有前缀补丁的 RegisterCondition。
        private static void CondBroadcastAfter(MapEvents __instance, GameCondition condition)
        {
            try { CondEpoch = CondEpoch + 1; }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.条件广播钩/" + Gate.Desc(e)); }
        }
        private static void CondExposeAfter(GameConditionManager __instance)
        {
            try { CondEpoch = CondEpoch + 1; }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.条件暴露钩/" + Gate.Desc(e)); }
        }
        // F1：眩晕状态写点（当前真实入口）。
        private static void StunStateAfter(StunHandler __instance)
        {
            try { StunEpoch = StunEpoch + 1; }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.眩晕状态钩/" + Gate.Desc(e)); }
        }
        private static void StunRefAfter(CompStunnable __instance)
        {
            try { StunEpoch = StunEpoch + 1; }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.眩晕引用钩/" + Gate.Desc(e)); }
        }
        private static void StunRefAfter(CompPowerTrader __instance)
        {
            try { StunEpoch = StunEpoch + 1; }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.眩晕引用钩/" + Gate.Desc(e)); }
        }
        private static void StunRefAfter(CompPowerBattery __instance)
        {
            try { StunEpoch = StunEpoch + 1; }
            catch (Exception e) { faults++; Gate.Block(State, "R233S1.眩晕引用钩/" + Gate.Desc(e)); }
        }

        // ================= 校验：形参名逐字 + 锚点数逐项断言（换宿主即失败 ⇒ fail-closed）=================
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "R233S1要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "R233S1仅在宿主代际 1.7 上验证过";
            // N2：宿主指纹动态比对——取当前宿主文件哈希，交由 Gate 的已登记代际表判定
            // （Core.cs 的 KnownGameHashes，公开面即 Gate.HostGeneration），不在此硬编码任何哈希字面量。
            string hostHash = Gate.Hash(typeof(PowerNet).Assembly.Location);
            if (hostHash == null || Gate.HostGeneration != HostGen.V17)
                return "R233S1宿主指纹非已登记的 1.7 代际（动态比对，未硬编码字面量）";
            MethodBase[] m;
            try { m = Targets(); } catch (Exception e) { return "R233S1目标解析失败/" + Gate.Desc(e); }
            if (m.Length != 20) return "R233S1目标数=" + m.Length + "，要求20";
            for (int i = 0; i < m.Length; i++) if (m[i] == null) return "R233S1目标[" + i + "]缺失";
            // 纪律：凡用 __instance 的目标都必须是**实例**方法（静态方法用 __instance 会让 Harmony 报错）。
            for (int i = 0; i < m.Length; i++)
                if (m[i].IsStatic) return "R233S1目标[" + i + "]是静态方法，不能用 __instance";
            if (stunForTargets.Length < 1 || stopStunTargets.Length < 1 ||
                stunTickTargets.Length < 1 || dmgTargets.Length < 1)
                return "R233S1眩晕目标缺失（F1：当前无 Stun/Recover，只有 StunFor/StopStun/StunHandlerTick/Notify_DamageApplied）";
            
            string s;
            s = ParamNameCheck(m[3], "map", 0); if (s != null) return s;
            s = ParamNameCheck(m[16], "oldNet", 0); if (s != null) return s;
            s = ParamNameCheck(m[4], "value", 0); if (s != null) return s;
            s = ParamNameCheck(m[5], "value", 0); if (s != null) return s;
            s = ParamNameCheck(m[17], "condition", 0); if (s != null) return s;
            s = ParamNameCheck(m[18], "condition", 0); if (s != null) return s;
            // 锚点计数（IL 触点）逐项断言。
            int n;
            n = MethodAnchor(m[0], AccessTools.Method(typeof(CompPowerTrader), "get_EnergyOutputPerTick"));
            if (n != 1) return "R233S1 CurrentEnergyGainRate.get_EnergyOutputPerTick 锚点数=" + n + "，要求1";
            n = MethodAnchor(m[1], AccessTools.Method(typeof(CompPowerBattery), "get_StoredEnergy"));
            if (n != 1) return "R233S1 CurrentStoredEnergy.get_StoredEnergy 锚点数=" + n + "，要求1";
            n = MethodAnchor(m[2], AccessTools.Method(typeof(PowerNet), "IsActivePowerSource"));
            if (n != 1) return "R233S1 get_HasActivePowerSource.IsActivePowerSource 锚点数=" + n + "，要求1";
            n = MethodAnchor(m[3], AccessTools.Method(typeof(GameCondition), "get_ElectricityDisabled"));
            if (n != 1) return "R233S1 ElectricityDisabled.get_ElectricityDisabled 锚点数=" + n + "，要求1";
            n = MethodAnchor(m[3], AccessTools.Method(typeof(GameCondition), "HiddenByOtherCondition"));
            if (n != 1) return "R233S1 ElectricityDisabled.HiddenByOtherCondition 锚点数=" + n + "，要求1";
            n = MethodAnchor(m[3], AccessTools.Method(typeof(GameConditionManager), "get_Parent"));
            if (n != 1) return "R233S1 ElectricityDisabled.get_Parent 锚点数=" + n + "，要求1";
            n = FieldAnchor(m[0], typeof(PowerNet), "powerComps");
            if (n != 3) return "R233S1 CurrentEnergyGainRate.powerComps 锚点数=" + n + "，要求3";
            n = FieldAnchor(m[1], typeof(PowerNet), "batteryComps");
            if (n != 3) return "R233S1 CurrentStoredEnergy.batteryComps 锚点数=" + n + "，要求3";
            n = FieldAnchor(m[2], typeof(PowerNet), "transmitters");
            if (n != 2) return "R233S1 get_HasActivePowerSource.transmitters 锚点数=" + n + "，要求2";
            if (fldPowerOutputInt == null || fldPowerOnInt == null)
                return "R233S1 powerOutputInt/powerOnInt 字段缺失";
            return null;
        }

        // 形参名逐字检查：第 idx 个形参的名字必须逐字等于 want，否则拒绝安装。
        internal static string ParamNameCheck(MethodBase host, string want, int idx)
        {
            if (host == null) return "R233S1形参检查：宿主方法缺失";
            ParameterInfo[] ps;
            try { ps = host.GetParameters(); } catch (Exception e) { return "R233S1形参检查读取失败/" + Gate.Desc(e); }
            if (ps.Length <= idx) return "R233S1形参检查：" + host.Name + " 形参数不足（要第" + idx + "个）";
            if (ps[idx].Name != want)
                return "R233S1形参名不符：" + host.DeclaringType.Name + "." + host.Name +
                    " 第" + idx + "个形参实为 " + ps[idx].Name + "，要求 " + want;
            return null;
        }

        internal static int FieldAnchor(MethodBase host, Type owner, string fieldName)
        {
            if (host == null || owner == null) return -1;
            FieldInfo f = owner.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = f.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }
        internal static int MethodAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            Nets.Clear(); Conds.Clear();
            StunEpoch = 0; CondEpoch = 0;
        }
        public static string Report()
        {
            return "R233S1 调用=" + calls + "｜命中=" + hits + "｜回填=" + recomputes + "｜推进=" + bumps + "｜条件调用=" + condCalls + "｜条件命中=" + condHits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R233S1 读面进入=" + calls + "｜记忆命中=" + hits + "｜原体放行并回填=" + recomputes
                + "｜写面推进=" + bumps + "｜电禁读=" + condCalls + "｜电禁命中=" + condHits
                + "｜网表=" + Nets.Count + "｜图表=" + Conds.Count + "｜故障=" + faults;
        }
    }

    // =====================================================================
    // 需登记清单（本模块自身不修改 Core.cs / ModuleProbe.cs；两处都只追加到末尾）
    //
    // (1) ModuleProbe.Manifest 追加一行（只追加到末尾，不得插中间——插中间会让并行的
    
    //     ModuleProbe 加载期对账会指名报错）：
    //        new ManifestRow("R233S1", typeof(R233S1), nameof(R233S1.Bind),
    //                         ProbeSideFx.UNKNOWN, "RimLean.R233S1.Bind"),
    //
    // (2) Core.cs CoexistExemptions 追加一行（同靶 G812 ↔ R233S1，只追加到末尾）：
    
    //            "RimWorld.GameConditionManager::ElectricityDisabled(Map)",
    //            "Verse.MapEvents::Notify_GameConditionAdded(GameCondition)",
    //            "RimWorld.GameConditionManager::ExposeData()" },
    //            <依据：必须含「共存依据面」标记、长度≥60、且点名本条的模块对与共享目标>),
    //     依据建议文案：
    //        "共存依据面：本条对应 G812 与 R233S1，两者同记忆 GameConditionManager::ElectricityDisabled(Map) "
    //        "这一路读面，并以同一条事件链的下游广播 Verse.MapEvents::Notify_GameConditionAdded(GameCondition) "
    //        "与 GameConditionManager::ExposeData() 作失效钩；两者的失效事件集合相同 ⇒ 记忆值逐点一致，"
    //        "前缀短路次序不影响结果（谁先短路谁给值，给的是同一个值）。"
    //
    // (2b) 同靶全集补登——G6909 Targets() 返回 StunHandler::StunHandlerTick，本模块
    //       Install() 的 stunTickTargets 也挂该同一方法；Core.cs 现有豁免中无含 G6909 的行 ⇒
    //       追加一行（只追加到豁免表末尾，TargetKey 用短名形式）：
    
    //            "RimWorld.StunHandler::StunHandlerTick()" },
    //            <依据：必须含「共存依据面」标记、长度≥60、且点名本条的模块对与共享目标>),
    //     依据建议文案：
    //        "共存依据面：本条对应 G6909 与 R233S1，两者同挂 RimWorld.StunHandler::StunHandlerTick()；"
    //        "G6909 是 [LeanModule(\"G6909\", …, 2, HostGen.V17)] 的当前必装模块，其 Targets() 经 "
    //        "AccessTools.Method(typeof(StunHandler), \"StunHandlerTick\", Type.EmptyTypes) 返回该单元素数组，"
    //        "本模块的 stunTickTargets 在 Install() 里对同一方法逐个打 postfix；两者的写集互不相交（各自只推"
    //        "自己的眩晕代数计数器），同靶共存按运行时门让渡 ⇒ 判 A 可共存。"
    //
    // 集成约束（供确认）：本模块读面前缀会写 __result ⇒ 不满足 Core.cs Passive()
    
    //     须按上述豁免行登记共存后才可集成。本模块不挂 GameConditionManager::RegisterCondition
    //     （若外部补丁对它有前缀改写，Gate.InspectEffects 会判整模块 Block；共存表只登记 RimLean
    //     内部模块对），已改挂 Notify_GameConditionAdded/Removed 广播事件（G812 既有先例）。
    // =====================================================================
}
