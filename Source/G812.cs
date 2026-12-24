using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**GameConditionManager::ElectricityDisabled(Map) 被同一张地图上的每一个电网
    //   在同一个游戏刻内重复求值**，每次都要遍历 activeConditions 并再递归进 Parent（世界级）管理器
    //   重走一遍同一张条件表。
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4…b4e751 / 15622656 B / v1.7.9784.3272）──
    //   GameConditionManager::ElectricityDisabled(Map) = **42 条指令**（unknown=0 / mismatch=0）：
    
    
    
    
    
    
    //   ⇒ 一次调用 = 本地图条件表遍历 + 世界级条件表遍历。
    //
    
    //     `Map.gameConditionManager.ElectricityDisabled(Map)` —— 同一 Map、N 次。
    
    //
    // ── ★ 为什么「同一刻内重复」是纯冗余（实测，不是推断）──
    //   该方法的两个输入：
    //     ① activeConditions 的**成员集合** —— 字段引用在全程序集内从不被重新赋值（IL 实读：
    
    //        唯一的**成员**写点是
    
    
    //        ⇒ 本模块把**这三个事件直接挂成失效钩子**，成员集合一变立即作废。

//          Verse.MapEvents::Notify_GameConditionAdded，事件集合不变——理由见 Targets() 上方。）
    //     ② 每个条件的 CanApplyOnMap(Map) —— IL 实读其全部入参：map.generatorDef.isUnderground、
    //        def.allowUnderground、MapExcludedByFilter(def,map)、ModsConfig.OdysseyActive、
    //        def.requireFish、map.waterBodyTracker.AnyBodyContainsFish()
    //        —— 全部是 def / 地图生成器常量 / 玩家动作态，**没有一个随游戏刻推进**。
    
    //   ⇒ 刻内缓存与原版逐点等价；跨刻由缓存键强制重算。
    //
    // ── 生效性闸 ────────────────────────────────────────────────────────
    
    //   即条件成员变更与刻推进同相；消费者节奏 = PowerNetTick 每网每刻一次。
    //   本模块的有效窗口**就是**一个游戏刻，且缓存键**就是**节奏常量本身（TicksGame）
    //   ⇒ 缓存永远不会跨刻复用（跨刻即重算），机制在同一刻的第 2..N 次调用上必然触发。
    //   ⚠ 这与「窗口 < 节奏 ⇒ 机制一次都不触发」的历史失败形态方向相反：
    //     窗口短于变更节奏才会空转；这里窗口恰等于变更边界，且两个变更事件还额外挂了失效钩子。
    //
    // ── 逐路径点名（D5.2-G02-007 点名 4 条路径 = 键集 方法数=4）──
    //   ① GameConditionManager::ElectricityDisabled(Map)   ← 本模块的记忆对象
    //   ② PowerNet::PowerNetTick()                        ← 每网每刻的重复驱动
    //   ③ GameCondition::CanApplyOnMap(Map)               ← 命中缓存时不再重复执行
    //   ④ GameCondition::HiddenByOtherCondition(Map)       ← 命中缓存时不再重复执行
    //   覆盖证明：④③④② 都是 ① 的**内部**或**调用方**；缓存命中即整条 ①→③④ 链短路，
    //   故 4/4 覆盖。CanApplyOnMap / HiddenByOtherCondition 本身**不被删改**，
    //   只是在同一刻的重复求值上不再重复执行（首次求值仍走原版）。
    //
    // 安全阀：见 ContractDescription。
    [LeanModule("G812", "电网电禁判定同刻记忆", 2, HostGen.V17)]
    public static class G812
    {
        public static ModuleState State;
        public const string ContractId = "G812.D5.2.electricity-disabled-memo.v1";

        public const string ContractDescription =
            "消除的成本（D5.2-G02-007）\n" +
            "「该地图是否断电」被同一张地图上的每一个电网在同一个游戏刻内反复重算，\n" +
            "每次都要遍历本地图条件表，再递归进世界级管理器把同一张表再走一遍。\n" +
            "1.7 IL 实读（宿主 sha256=a97a01c4…b4e751 / 15622656 B / v1.7）\n" +
            "  GameConditionManager::ElectricityDisabled(Map) 42 条指令\n" +
            "    ldfld activeConditions → 遍历；每个条件判 get_ElectricityDisabled /\n" +
            "    CanApplyOnMap(Map) / HiddenByOtherCondition(Map)；未命中则 call get_Parent\n" +
            "    并递归 ElectricityDisabled(Map) —— 世界级条件表再走一遍。\n" +
            "  PowerNet::PowerNetTick（... 条）IL 每网每刻调一次 ⇒ 同图 N 网即算 N 次。\n" +
            "改什么：同一游戏刻内，同一个地图条件管理器只求值一次，其余直接复用。\n" +
            "★ 等价性依据（实测，非推断）\n" +
            "  ① activeConditions 的字段引用在全程序集内**从不被重新赋值**（IL 实读：字段触点\n" +
            "     62 处 = 61×ldfld + 1×ldflda(ExposeData)，stfld/stflda 计数为 0），\n" +
            "     所以成员集合只能被 RegisterCondition（Add）与 OnConditionEnd（Remove）改掉——\n" +
            "     本模块把这两个事件与 ExposeData（读档）直接挂成失效钩子，任何条件开始/结束/读档\n" +
            "     都会立即作废缓存。\n" +
            "  ② 「注册」这一路的失效钩子挂在 Verse.MapEvents::Notify_GameConditionAdded 上，\n" +
            "     而非 GameConditionManager::RegisterCondition —— 二者是**同一条事件链的上下游**\n" +
            "     RegisterCondition 先 Add，再 Init，最后遍历 Find.Maps 逐个发 Notify（IL）；\n" +
            "     全程序集 Notify_GameConditionAdded 只有这一个调用点。\n" +
            "     ★ 为什么下移：原目标 RegisterCondition 会被外部补丁挂前缀，\n" +
            "       而本工程自己的共存门会把未核定的外部补丁判为整模块 Block ⇒ 外部补丁常驻时\n" +
            "       原目标会让本模块永不生效。下移后二者互不相关，功能不减。\n" +
            "  ② CanApplyOnMap 的全部入参（地图生成器常量、def 字段、ModsConfig、\n" +
            "     水体追踪器）没有一项随游戏刻推进。\n" +
            "  ③ 缓存键就是节奏常量 TicksGame，跨刻必然重算，缓存不会跨刻存活。\n" +
            "覆盖证明（点名 4 条路径，4/4 覆盖）\n" +
            "  ①ElectricityDisabled(Map) ②PowerNet::PowerNetTick ③CanApplyOnMap(Map)\n" +
            "  ④HiddenByOtherCondition(Map)。②③④ 是 ① 的调用方与内部，命中缓存即整条链短路；\n" +
            "  ③④ 本身不被删改，同一刻的首次求值仍走原版。\n" +
            "好处：大型殖民地一张地图上电网多时，每个游戏刻只算一次断电判定，而不是每网一次。\n" +
            "代价：无。条件开始/结束、读档、跨刻三种情况都会重新求值，判定结果与原版逐点一致；\n" +
            "不想要任何行为变化也请保持本项关闭。\n" +
            "安全阀\n" +
            "  1. 锚点①：GameConditionManager 上名为 ElectricityDisabled 的方法必须恰好 1 个，\n" +
            "     是实例方法、恰收 1 个 Verse.Map、返回 System.Boolean；\n" +
            "  2. 锚点②：其指令数必须恰为 42（★ 同时证明方法体真的解出来了、成本形态没变）；\n" +
            "  3. 锚点③：体内 CanApplyOnMap 与 HiddenByOtherCondition 各恰 1 次、activeConditions 恰读 1 次\n" +
            "     （★ 断电判定的三重遍历结构还在）；\n" +
            "  4. 锚点④：RegisterCondition 恰 1 次 List.Add + 恰 1 次调用 Notify_GameConditionAdded、\n" +
            "     OnConditionEnd 恰 1 次 List.Remove（★ 失效钩子仍然覆盖唯一的两个成员写点，\n" +
            "     且新目标与注册写点确在同一链上；任一改动即拒绝安装）；\n" +
            "  5. 锚点⑤：activeConditions 必须是 GameConditionManager 的**实例**字段\n" +
            "     （若变成静态共享，逐实例缓存就会互相污染 ⇒ 拒绝安装）；\n" +
            "  6. 锚点⑥：四个补丁目标 ElectricityDisabled/Notify_GameConditionAdded/\n" +
            "     OnConditionEnd/ExposeData 必须全部解析出来（恰好4个）；\n" +
            "  7. 锚点⑦：Notify_GameConditionAdded 必须恰 1 个声明、实例、非虚、非属性访问器、\n" +
            "     返回 void（★ 虚化会让补丁打在基类声明上而实际走覆写 ⇒ 失效面不可信）；\n" +
            "  8. 锚点⑧：公开只读属性 ActiveConditions 必须存在且直接返回该字段（3 条指令、\n" +
            "     体内恰 1 次字段读）—— 它是命中路径上 O(1) 长度兜底的取值来源；\n" +
            "  9. 取不到 TickManager（读档早期/开局前）⇒ 完全不缓存，原样放行；\n" +
            "  10. 条件表尚未建立（ActiveConditions 为 null）⇒ 完全不缓存，原样放行；\n" +
            "  11. 命中时 activeConditions 长度必须与建立时一致，否则退回原版全算\n" +
            "     （★ 兜底：新失效目标在 Find.Maps 为空的那次注册上不触发，长度一变即补作废）；\n" +
            "  12. 表上限 64 个管理器，超限整表清空（宁可退回原版全算，也不无限持有地图引用）；\n" +
            "  13. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const int MaxManagers = 64;

        // ElectricityDisabled(Map) 在 1.7.9784.3272 上的实测指令数（unknown=0 / mismatch=0）。
        // 判据与报错文案共用此常量，杜绝「判据改了、文案没改」的自相矛盾证据。
        private const int ExpectElecInstrs = 42;

        private sealed class Entry
        {
            public int Tick;        // 缓存建立时的游戏刻（= 节奏常量本身）
            public long Epoch;      // 建立时的失效代数
            public int CondCount;   // 建立时的 activeConditions 长度（O(1) 兜底，见下）
            public bool Value;      // 缓存的判定结果
            public bool Valid;      // 是否已填过
        }

        // 按实例引用持有（不用 Equals/GetHashCode：Map 侧管理器不覆写相等语义）。
        private sealed class RefKey : IEqualityComparer<GameConditionManager>
        {
            public static readonly RefKey I = new RefKey();
            public bool Equals(GameConditionManager a, GameConditionManager b) { return ReferenceEquals(a, b); }
            public int GetHashCode(GameConditionManager v) { return RuntimeHelpers.GetHashCode(v); }
        }

        private static readonly Dictionary<GameConditionManager, Entry> memo =
            new Dictionary<GameConditionManager, Entry>(RefKey.I);

        private static long epoch;                  // 条件成员变更代数
        private static long hits, misses, invalidations, overflows, faults, noTick;

        // ★ RimLean 特敏探针：Slot=manifest行号(136)，打点见 ElectricityPrefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 136;
        public static void Bind(ModuleState state) { State = state; }

        // ── 节奏常量读取点（唯一来源；取不到就完全不缓存）───────────────────────
        private static int Ticks()
        {
            TickManager tm = Find.TickManager;
            if (tm == null) return -1;
            return tm.TicksGame;
        }

        // ⚠ 解析约定：所有目标一律按「参数类型数组」逐位匹配，绝不按名字取重载
        //   （1.7 上 GameConditionManager 有 35 个声明方法，同名重载按名字取会取到任意一个）。

        // ── Targets ───────────────────────────────────────────────────────────
//   ⚠ 失效触发目标从 `GameConditionManager::RegisterCondition` 下移到
//     `Verse.MapEvents::Notify_GameConditionAdded(GameCondition)`。
//     原因：原目标 RegisterCondition 会被外部补丁挂**前缀**，而 RimLean 自己的
//     审计门（Gate.InspectEffects）会把「未核定的外部补丁」判为整模块 Block
//     ⇒ 只要该外部补丁常驻，G812 就永不生效。两者不争同一槽位（Harmony 可并存），

//
//   下移不是「缩小覆盖」，而是**换了同一条事件链的下游站位**，等价性由 IL 实读钉死：






//     · 全程序集 9,980 处 List<T> 改元调用中，落在「读过 activeConditions 的方法」里
//       的只有 3 处：RegisterCondition 的 Add、OnConditionEnd 的 Remove、以及


//     · `Notify_GameConditionAdded` / `Notify_GameConditionRemoved` 各在全程序集**只有
//       1 个调用点**（NOTIFY_* 合计=2），即 RegisterCondition / OnConditionEnd 各自那一处。
//   ⇒ 成员变更事件集合 = {RegisterCondition, OnConditionEnd, ExposeData}，与改前完全一致。
//
//   ⚠ 残留缺口（如实写明，未粉饰）：新目标位于 `foreach (map in Find.Maps())` 循环体内，
//     故 **Find.Maps() 为空时该次注册不会触发失效**（改前 postfix 会触发）。
//     此缺口**是真空的**——`ElectricityDisabled(Map)` 必须传入一个活 Map 才可能建立缓存，
//     没有地图时根本不存在可被喂陈旧值的条目。
//     且本模块另加一道 O(1) 兜底：命中时还要 `activeConditions.Count` 与建立时相等，
//     长度一变（增或减）立即退回原版全算。真正抓不到的只剩「同刻一增一减、长度不变」
//     这一形状，而它同样要求存在活 Map 才有条目可陈旧。
public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            if (m.Length != 4) return;
            harmony.Patch(m[0], prefix: Patch(nameof(ElectricityPrefix)), postfix: Patch(nameof(ElectricityPostfix)));
            
            //        （原为 GameConditionManager::RegisterCondition，因外部补丁前缀撞名而下移）
            harmony.Patch(m[1], postfix: Patch(nameof(InvalidateOnRegister)));
            harmony.Patch(m[2], postfix: Patch(nameof(InvalidateOnEnd)));
            harmony.Patch(m[3], postfix: Patch(nameof(InvalidateOnExpose)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(G812), name)); }

        // ── 机制 ───────────────────────────────────────────────────────────────
        
        //   新失效目标 Notify_GameConditionAdded 位于 `foreach (map in Find.Maps())` 循环内，
        //   Find.Maps() 为空的那次注册不会触发失效。这里补一道 O(1) 兜底 ——
        //   命中时额外要求 activeConditions 长度与建立时一致，长度一变即退回原版全算。
        private static int CondCount(GameConditionManager m)
        {
            List<GameCondition> list = m.ActiveConditions;
            return list == null ? -1 : list.Count;
        }

        private static bool ElectricityPrefix(GameConditionManager __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                int now = Ticks();
                if (now < 0) { noTick++; if (meter) ModuleProbe.Miss(Slot); return true; }        // 安全阀 7：拿不到节奏就完全不缓存
                int cnt = CondCount(__instance);
                if (cnt < 0) { noTick++; if (meter) ModuleProbe.Miss(Slot); return true; }        // 安全阀 10：条件表尚未建立 ⇒ 不缓存
                Entry e;
                if (memo.TryGetValue(__instance, out e) && e.Valid && e.Tick == now && e.Epoch == epoch &&
                    e.CondCount == cnt)
                {
                    __result = e.Value;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;                             // 命中 ⇒ 整条 ①→③④ 链短路
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;                                  // 未命中 ⇒ 原版全算
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G812.电禁判定记忆/" + Gate.Desc(ex));
                return true;
            }
        }

        private static void ElectricityPostfix(GameConditionManager __instance, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                int now = Ticks();
                if (now < 0) return;                           // 与 prefix 同一处理：不缓存
                int cnt = CondCount(__instance);
                if (cnt < 0) return;                           // 与 prefix 同一处理：不缓存
                Entry e;
                if (!memo.TryGetValue(__instance, out e))
                {
                    if (memo.Count >= MaxManagers) { memo.Clear(); overflows++; }   // 安全阀 8
                    e = new Entry();
                    memo[__instance] = e;
                }
                e.Tick = now; e.Epoch = epoch; e.CondCount = cnt; e.Value = __result; e.Valid = true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G812.电禁判定记账/" + Gate.Desc(ex));
            }
        }

        private static void InvalidateOnRegister()      { Bump(); }
        private static void InvalidateOnEnd()          { Bump(); }
        private static void InvalidateOnExpose()       { Bump(); }

        private static void Bump()
        {
            if (!Gate.CanUse(State)) return;
            epoch++;                                         // 单调作废，方向永远 = 回到原版全算
            invalidations++;
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            return "G812 已退役（Targets()=0，不挂载；与 R233S1 目标相同、机制相同（GameConditionManager::ElectricityDisabled(Map) 同刻记忆，失效事件集相同：Notify_GameConditionAdded/Removed 与 ExposeData），已合并进 R233S1）";
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(GameConditionManager), typeof(GameCondition), typeof(PowerNet));
        }

        public static void Clear()
        {
            hits = misses = invalidations = overflows = faults = noTick = 0;
            epoch++;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G812 电禁判定 同刻命中=" + hits + "｜未命中(走原版)=" + misses +
                   "｜失效事件=" + invalidations + "｜无节奏刻不缓存=" + noTick +
                   "｜超限清表=" + overflows + "｜判据故障=" + faults +
                   "｜缓存管理器数=" + (memo == null ? -1 : memo.Count) +
                   "｜代数=" + epoch + "｜容量上限=" + MaxManagers;
        }

        public static string Report()
        {
            return "G812 同刻命中=" + hits + "｜未命中走原版=" + misses + "｜失效事件=" + invalidations + "｜无节奏不缓存=" + noTick + "｜超限清表=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
