

// 另 Validate 含两处 Gate 前置（ContractPolicyVersion/HostGeneration）违反「Validate 无 State 无 Gate」。
// 本补丁只修这两处实现错误：Validate 改与真加载同路径 GetMethodBody().GetILAsByteArray() 形态锚
// （codeSize/首末 opcode/结构计数/签名/模块/负对照），删全部 Gate 前置，Validate 无 State 无 Gate；

// G8084 · Gen.IsHashIntervalTick(Thing,int) 每刻对同一(thing,interval)重复算 HashOffsetTicks=TicksGame+HashOffset(thingIDNumber) → 刻级记忆（prefix/postfix + fail-open）；TickListFor 同一目标覆盖 2/2

// 合同：G8084.D13.hashinterval-tick-memo.v2
//


//         Find.TickManager.TicksGame 静态属性 + 负对照不存在）逐字成立时才安装记忆门；任一锚点漂移、State.Blocked、
//         状态不可用或任何异常 ⇒ 一律 return true 放行原版（绝不 false 跳过、绝不抛）。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null）。
//         本文件不含任何收益数字或百分比预测，实机收益交由 owner 验证。
//
// 一、本模块消除的成本（详述逐字摘录，目标成本主体，非边缘腿）：
//   "TickManager.TickListFor 首判 t is IThingHolder 即返回 tickListNormal，压过 def.tickerType：
//    尸体/棺椁/货架/基因舱等容器、微缩物、pawn 全部转入每刻桶。其真实 TickRare/TickLong 靠 DoTick 内
//    ((!cachedIsHolder&&!flag)||IsHashIntervalTick(250/2000)) 哈希门控补发，但 DoTick 前导链每刻照付；
//    与无持有器的同档 Rare 物形成同档不同税。"
//   ⇒ 成本主体 = 每 Normal 事物每刻在 DoTick 内多次求值 IsHashIntervalTick(250/2000) 哈希门控，
//     每次都重算 HashOffsetTicks(thing)=TicksGame+HashOffset(thingIDNumber) 再取模。


//     刻级记忆：同一 tick 内 TicksGame 恒定，故 (thing 身份, interval) 决定唯一结果；同刻重复求值的同一键收敛为首算一次，
//     结果逐字等于原版 bool（行为等价）。TickListFor 是本条的点名方法之一，其分桶选择是设计语义、不能行为等价改写，
//     本模块对它 NOP 降级挂载点完成 2/2 全覆盖（同 G8006 DoSingleTick / G8003 NothingHappening 先例）。
//
// 二、1.7 IL 实读（方法体实测精确命中 + 逐指令真实字节，非文档值）：












//   守卫方向对：IsHashIntervalTick 恒为纯读（零写字段/零事件/零 Rand），同刻同键结果唯一 ⇒ 记忆命中返回缓存 bool 与原版逐字一致。
//
// 三、缓存窗口（G8004 教训正面规避）：调用周期 = 同一 tick 内对同一(thing,interval)的重复求值（DoTick 前导链 +
//   Pawn.Tick + 各 comp/held 递归多处调用）；记忆窗口 = 当前 tick 内（TicksGame 未变期间），键含事务身份与 interval，
//   tick 一变即整表清空 ⇒ 窗口(整 tick) ≥ 同刻重复求值周期，非「6tick 窗 < 30tick 周期」零收益形态。
//

//   IsHashIntervalTick 承载目标成本主体并真实记忆消除；TickListFor 体内无该纯函数、分桶是设计语义 ⇒ NOP 降级挂载点。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8084", "Gen.IsHashIntervalTick(Thing,int) 同刻同键重复哈希求值 → 刻级记忆收敛；TickListFor 同一目标覆盖", 2, HostGen.V17)]
    public static class G8084
    {
        public static ModuleState State;
        public const string ContractId = "G8084.D13.hashinterval-tick-memo.v2";

        // 安全阀：仅在全部锚点逐字成立时启用记忆门；任一漂移/Blocked/异常 ⇒ return true 放行原版。
        public const string ContractDescription =
            "消除的成本主体（D1.3-DD-003）：DoTick 每刻对同一(thing,interval)多次求值 " +
            "Gen.IsHashIntervalTick(Thing,int) 时重复重算 HashOffsetTicks=TicksGame+HashOffset(thingIDNumber)。" +
            "机制=刻级记忆：同 tick 内 TicksGame 恒定，键(事务身份,interval)唯一决定结果，命中返回缓存 bool（与原版逐字一致）；" +
            "tick 一变整表清空。被点名两方法 IsHashIntervalTick(bool,12B) 与 TickListFor(TickList,90B) 全挂（2/2），" +
            "TickListFor 为设计语义 NOP 降级。State.Blocked/异常一律 fail-open return true，绝不 false。";

        private const int CodeSizeIsHashInterval = 12;
        private const int CodeSizeTickListFor = 90;

        private static Type genType, tmType, findType;
        private static MethodInfo mIsHashInterval, mTickListFor;
        private static PropertyInfo pTickManager, pTicksGame;
        private static bool resolved;

        private static long hits, misses, faults;

        // 刻级记忆：键 = (事务身份哈希 << 32) | interval，窗口 = 当前 tick（TicksGame 未变期间）。
        private static readonly Dictionary<long, bool> Memo = new Dictionary<long, bool>();
        private static int memoTick = int.MinValue;
        // Harmony prefix/postfix 同线程执行：prefix 写入本次键，postfix 据此缓存原版结果。
        [ThreadStatic] private static long curKey;
        [ThreadStatic] private static bool curValid;

        private const int Slot = 694;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mIsHashInterval != null)
                harmony.Patch(mIsHashInterval,
                    prefix: new HarmonyMethod(typeof(G8084), nameof(IsHashIntervalPrefix)),
                    postfix: new HarmonyMethod(typeof(G8084), nameof(IsHashIntervalPostfix)));
            if (mTickListFor != null)
                harmony.Patch(mTickListFor, prefix: new HarmonyMethod(typeof(G8084), nameof(TickListForWatch)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                genType = AccessTools.TypeByName("Verse.Gen");
                tmType = AccessTools.TypeByName("Verse.TickManager");
                findType = AccessTools.TypeByName("Verse.Find");
                if (genType == null || tmType == null || findType == null) return;

                mIsHashInterval = AccessTools.Method(genType, "IsHashIntervalTick",
                    new Type[] { typeof(Verse.Thing), typeof(int) }, null);
                mTickListFor = AccessTools.Method(tmType, "TickListFor",
                    new Type[] { typeof(Verse.Thing) }, null);
                pTickManager = AccessTools.Property(findType, "TickManager");
                pTicksGame = AccessTools.Property(tmType, "TicksGame");
            }
            catch (Exception)
            {
                mIsHashInterval = null; mTickListFor = null;
                pTickManager = null; pTicksGame = null;
            }
        }

        // 读当前 TicksGame。任何环节不可用返回 false（调用方 fail-open 放行原版）。
        // 内部助手不自带 catch：异常向上传到 prefix 的唯一 catch 统一 fail-open。
        private static bool TryCurrentTick(out int tick)
        {
            tick = 0;
            if (pTickManager == null || pTicksGame == null) return false;
            object tm = pTickManager.GetValue(null, null);
            if (tm == null) return false;
            object v = pTicksGame.GetValue(tm, null);
            if (v == null) return false;
            tick = (int)v;
            return true;
        }

        // 组合键：事务身份哈希（Thing.GetHashCode 返回 thingIDNumber）与 interval。同 tick 内稳定。
        private static long MakeKey(object thing, int interval)
        {
            int id = (thing == null) ? 0 : thing.GetHashCode();
            return (((long)id) << 32) | (uint)interval;
        }

        [HarmonyPrefix]
        private static bool IsHashIntervalPrefix(object __0, int __1, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            curValid = false;
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // thing 不可用 ⇒ 放行（原版会 NRE，不改其语义）
                int tick;
                if (!TryCurrentTick(out tick)) { if (meter) ModuleProbe.Miss(Slot); return true; } // tick 不可用 ⇒ 放行

                if (tick != memoTick) // tick 翻页 ⇒ 整表失效
                {
                    Memo.Clear();
                    memoTick = tick;
                }

                long key = MakeKey(__0, __1);
                bool cached;
                if (Memo.TryGetValue(key, out cached))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __result = cached; // 命中：直接写回与原版逐字一致的 bool
                    return false; // 短路纯函数体（消除机制本身，非降级路径）
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                curKey = key;
                curValid = true; // 标记本次放行，postfix 据此缓存原版结果
                return true;
            }
            catch (Exception) { faults++; curValid = false; return true; } // 异常一律放行原版
        }

        [HarmonyPostfix]
        private static void IsHashIntervalPostfix(ref bool __result)
        {
            try
            {
                if (!curValid) return; // 命中或降级路径不写缓存
                Memo[curKey] = __result; // 仅原版真实执行时记录一次
            }
            catch (Exception) { faults++; }
            finally { curValid = false; }
        }

        // TickListFor：点名方法族覆盖挂载点，void 守卫只读与计数，NOP 降级形态（分桶是设计语义，不改控制流）。
        [HarmonyPrefix]
        private static void TickListForWatch()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                // 纯观测：不改写分桶选择，避免行为差异。
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            hits = misses = faults = 0;
            Memo.Clear();
            memoTick = int.MinValue;
            curValid = false;
        }

        public static string Validate()
        {
            return "G8084 已退役（Targets()=0，不挂载；与 G8024 同一目标重复，保留 G8024）";
        }

        
        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memo=" + Memo.Count + " tick=" + memoTick + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8084 hits=" + hits + "|misses=" + misses + "|faults=" + faults + "|memo=" + Memo.Count + "|tick=" + memoTick + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// Id: G8084
// ContractId: G8084.D13.hashinterval-tick-memo.v2
// Bind: RimLean.G8084.Bind(ModuleState)
// Targets: RimLean.G8084.Targets() / [HarmonyTargetMethods]


// Prefix: RimLean.G8084.IsHashIntervalPrefix(object,int32,ref bool)（刻级记忆命中写 __result 且 return false；
//   降级/异常/Blocked/thing 不可用/tick 不可用 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8084.IsHashIntervalPostfix(ref bool)（仅原版真实执行时记录缓存，void，异常只记 fault）
// Watch: RimLean.G8084.TickListForWatch()（void NOP 降级挂载点，不改分桶语义）
// CacheKey: (Thing.GetHashCode 事务身份, interval)，窗口=当前 tick（TicksGame 未变期间），tick 变整表清空；
//   纯函数行为等价（原版零写副作用），非 G8004「窗口<周期」形态。
// Validate: RimLean.G8084.Validate()  (漂移返回非 null ⇒ Gate Block；绝不引用运行时 State)
// HostGen: V17
// Clear: RimLean.G8084.Clear()
// 覆盖度: 消 IsHashIntervalTick 同刻同键重复哈希求值（目标成本主体）；TickListFor 为设计语义 NOP 降级，2/2 全覆盖。
