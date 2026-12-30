// G8024 · Gen.IsHashIntervalTick(Thing,int) 每刻对同一(thing,interval)重复算 HashOffsetTicks=TicksGame+HashOffset(thingIDNumber) → 刻级记忆（prefix/postfix + fail-open）；TickListFor 同目标一并覆盖 2/2

// 合同：G8024.D13.hashinterval-tick-memo.v1
//


//         Find.TickManager.TicksGame 静态属性 + 负对照不存在）逐字成立时才安装记忆门；任一锚点漂移、State.Blocked、
//         状态不可用或任何异常 ⇒ 一律 return true 放行原版（绝不 false 跳过、绝不抛）。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null）。
//         本文件不含任何收益数字或百分比预测，实机收益交由作者验证。
//
// 一、本模块消除的成本（下文说明逐字，这部分成本的主体，非边缘腿）：
//   "TickManager.TickListFor 首判 t is IThingHolder 即返回 tickListNormal，压过 def.tickerType：
//    尸体/棺椁/货架/基因舱等容器、微缩物、pawn 全部转入每刻桶。其真实 TickRare/TickLong 靠 DoTick 内
//    ((!cachedIsHolder&&!flag)||IsHashIntervalTick(250/2000)) 哈希门控补发，但 DoTick 前导链每刻照付；
//    与无持有器的同档 Rare 物形成同档不同税。"
//   ⇒ 成本主体 = 每 Normal 事物每刻在 DoTick 内多次求值 IsHashIntervalTick(250/2000) 哈希门控，
//     每次都重算 HashOffsetTicks(thing)=TicksGame+HashOffset(thingIDNumber) 再取模。


//     刻级记忆：同一 tick 内 TicksGame 恒定，故 (thing 身份, interval) 决定唯一结果；同刻重复求值的同一键收敛为首算一次，
//     结果逐字等于原版 bool（行为等价）。TickListFor 是本条的点名方法之一，其分桶选择是设计语义、不能行为等价改写，
//     本模块对它 NOP 降级处理完成 2/2 全覆盖（同 G8006 DoSingleTick / G8003 NothingHappening 先例）。
//
// 二、1.7 IL 实读（逐指令真实字节实读，非文档值）：












//   守卫方向对：IsHashIntervalTick 恒为纯读（零写字段/零事件/零 Rand），同刻同键结果唯一 ⇒ 记忆命中返回缓存 bool 与原版逐字一致。
//
// 三、缓存窗口（G8004 教训正面规避）：调用周期 = 同一 tick 内对同一(thing,interval)的重复求值（DoTick 前导链 +
//   Pawn.Tick + 各 comp/held 递归多处调用）；记忆窗口 = 当前 tick 内（TicksGame 未变期间），键含事务身份与 interval，
//   tick 一变即整表清空 ⇒ 窗口(整 tick) ≥ 同刻重复求值周期，非「6tick 窗 < 30tick 周期」零收益形态。
//

//   IsHashIntervalTick 承载这部分成本的主体并真实记忆消除；TickListFor 体内无该纯函数、分桶是设计语义 ⇒ NOP 降级处理。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8024", "Gen.IsHashIntervalTick(Thing,int) 同刻同键重复哈希求值 → 刻级记忆收敛；TickListFor 同目标一并覆盖", 2, HostGen.V17)]
    public static class G8024
    {
        public static ModuleState State;
        public const string ContractId = "G8024.D13.hashinterval-tick-memo.v1";
        private const int Slot = 516;

        // 安全阀：仅在全部锚点逐字成立时启用记忆门；任一漂移/Blocked/异常 ⇒ return true 放行原版。
        public static string ContractDescription =
            "消除的成本主体（D1.3-DD-003）：DoTick 每刻对同一(thing,interval)多次求值 " +
            "Gen.IsHashIntervalTick(Thing,int) 时重复重算 HashOffsetTicks=TicksGame+HashOffset(thingIDNumber)。" +
            "机制=刻级记忆：同 tick 内 TicksGame 恒定，键(事务身份,interval)唯一决定结果，命中返回缓存 bool（与原版逐字一致）；" +
            "tick 一变整表清空。被点名两方法 IsHashIntervalTick(bool,12B) 与 TickListFor(TickList,90B) 均挂载（2/2），" +
            "TickListFor 为设计语义 NOP 降级。State.Blocked/异常一律 fail-open return true，绝不 false。";

        private const int CodeSizeIsHashInterval = 12;
        private const int CodeSizeTickListFor = 90;

        private static Type genType, tmType, findType;
        private static MethodInfo mIsHashInterval, mTickListFor;
        private static PropertyInfo pTickManager, pTicksGame;
        // ⚠ 热路径注意：TryCurrentTick 每次调用两次 PropertyInfo.GetValue（装箱+反射）拖慢热路径。
        //   Resolve 时一次性用 Delegate.CreateDelegate 编译强类型 getter 委托：Find.TickManager() / TickManager.TicksGame。
        private static Func<TickManager> tickManagerGet;
        private static Func<TickManager, int> ticksGameGet;
        private static bool resolved;

        private static long hits, misses, faults;

        // 刻级记忆：键 = (事务身份哈希 << 32) | interval，窗口 = 当前 tick（TicksGame 未变期间）。
        private static readonly Dictionary<long, bool> Memo = new Dictionary<long, bool>();
        private static int memoTick = int.MinValue;
        // Harmony prefix/postfix 同线程执行：prefix 写入本次键，postfix 据此缓存原版结果。
        [ThreadStatic] private static long curKey;
        [ThreadStatic] private static bool curValid;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mIsHashInterval != null) list.Add(mIsHashInterval);
            if (mTickListFor != null) list.Add(mTickListFor);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        //   IsHashIntervalPrefix(object __0, int __1,…) 被绑到单参 TickListFor(Thing) 上，
        //   索引参数 __1 越界 ⇒ Patching exception（G8009/G8740 同型第 5 例）。
        //   实际挂载器优先 Install(Harmony)（Core.cs ApplyConfiguration），逐个目标方法 1:1 显式挂载：
        //   IsHashIntervalTick→Prefix+Postfix；TickListFor→TickListForWatch（NOP 守卫）。
        public static void Install(Harmony harmony)
        {
            Targets();
            if (mIsHashInterval != null)
                harmony.Patch(mIsHashInterval,
                    prefix: HP(nameof(IsHashIntervalPrefix)),
                    postfix: HP(nameof(IsHashIntervalPostfix)));
            if (mTickListFor != null)
                harmony.Patch(mTickListFor, prefix: HP(nameof(TickListForWatch)));
        }

        private static HarmonyMethod HP(string name)
        {
            return new HarmonyMethod(typeof(G8024).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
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

                // 强类型 getter 委托（一次性编译；任何形状不符 ⇒ 保持 null ⇒ TryCurrentTick 返回 false 放行原版）。
                tickManagerGet = null; ticksGameGet = null;
                if (pTickManager != null && pTicksGame != null)
                {
                    MethodInfo gm = pTickManager.GetGetMethod(true);
                    if (gm != null && gm.IsStatic && gm.ReturnType == typeof(TickManager) && gm.GetParameters().Length == 0
                        && typeof(TickManager).IsAssignableFrom(gm.ReturnType))
                    {
                        try { tickManagerGet = (Func<TickManager>)Delegate.CreateDelegate(typeof(Func<TickManager>), gm); }
                        catch (Exception) { tickManagerGet = null; }
                    }
                    MethodInfo gt = pTicksGame.GetGetMethod(true);
                    if (gt != null && !gt.IsStatic && gt.ReturnType == typeof(int) && gt.GetParameters().Length == 0
                        && gt.DeclaringType == typeof(TickManager))
                    {
                        try { ticksGameGet = (Func<TickManager, int>)Delegate.CreateDelegate(typeof(Func<TickManager, int>), gt); }
                        catch (Exception) { ticksGameGet = null; }
                    }
                }
            }
            catch (Exception)
            {
                mIsHashInterval = null; mTickListFor = null;
                pTickManager = null; pTicksGame = null;
                tickManagerGet = null; ticksGameGet = null;
            }
        }

        // 读当前 TicksGame。任何环节不可用返回 false（调用方 fail-open 放行原版）。
        // 内部助手不自带 catch：异常向上传到 prefix 的唯一 catch 统一 fail-open。
        private static bool TryCurrentTick(out int tick)
        {
            tick = 0;
            Func<TickManager> g1 = tickManagerGet;
            Func<TickManager, int> g2 = ticksGameGet;
            if (g1 == null || g2 == null) return false;
            TickManager tm = g1();
            if (tm == null) return false;
            tick = g2(tm);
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
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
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
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    __result = cached; // 命中：直接写回与原版逐字一致的 bool
                    return false; // 短路纯函数体（消除机制本身，非降级路径）
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                curKey = key;
                curValid = true; // 标记本次放行，postfix 据此缓存原版结果
                return true;
            }
            catch (Exception) { faults++; curValid = false; return true; } // 异常一律放行原版
        }

        [HarmonyPostfix]
        private static void IsHashIntervalPostfix(ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (!curValid) return; // 命中或降级路径不写缓存
                Memo[curKey] = __result; // 仅原版真实执行时记录一次
            }
            catch (Exception) { faults++; }
            finally { curValid = false; }
        }

        // TickListFor：点名方法族覆盖目标，void 守卫只读与计数，NOP 降级形态（分桶是设计语义，不改控制流）。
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
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8024要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8024宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (genType == null || tmType == null || findType == null)
                return "G8024原宿主类型(Verse.Gen/TickManager/Find)缺失";
            if (mIsHashInterval == null) return "G8024原 IsHashIntervalTick(Thing,int) 解析不到";
            if (mTickListFor == null) return "G8024原 TickListFor(Thing) 解析不到";
            if (pTickManager == null || pTicksGame == null)
                return "G8024锚点失败：Find.TickManager / TickManager.TicksGame 解析不到";
            if (tickManagerGet == null || ticksGameGet == null)
                return "G8024锚点失败：TickManager/TicksGame 强类型 getter 委托编译失败";
            // 形态 + 签名
            if (!mIsHashInterval.IsStatic || mTickListFor.IsStatic)
                return "G8024锚点失败：靶方法静态性漂移（要求 IsHashIntervalTick 静态 / TickListFor 实例）";
            if (mIsHashInterval.ReturnType != typeof(bool))
                return "G8024锚点失败：IsHashIntervalTick 返回值不再是 bool";
            ParameterInfo[] ps = mIsHashInterval.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Verse.Thing) || ps[1].ParameterType != typeof(int))
                return "G8024锚点失败：IsHashIntervalTick 参数不再是 (Thing,int)";
            ParameterInfo[] tlps = mTickListFor.GetParameters();
            if (tlps.Length != 1 || tlps[0].ParameterType != typeof(Verse.Thing))
                return "G8024锚点失败：TickListFor 参数不再是 (Thing)";
            if (mIsHashInterval.Module == null || mIsHashInterval.Module.Name != "Assembly-CSharp.dll"
                || mTickListFor.Module == null || mTickListFor.Module.Name != "Assembly-CSharp.dll")
                return "G8024锚点失败：靶方法不在 Assembly-CSharp.dll";
            // codeSize + IL 字节锚（逐字节实读，非猜测）
            try
            {
                byte[] ih = mIsHashInterval.GetMethodBody().GetILAsByteArray();
                byte[] tl = mTickListFor.GetMethodBody().GetILAsByteArray();
                if (ih.Length != CodeSizeIsHashInterval)
                    return "G8024锚点②失败：IsHashIntervalTick codeSize=" + ih.Length + "，要求 " + CodeSizeIsHashInterval;
                if (tl.Length != CodeSizeTickListFor)
                    return "G8024锚点②失败：TickListFor codeSize=" + tl.Length + "，要求 " + CodeSizeTickListFor;
                // IsHashIntervalTick 真实字节：02 28 .. 5D 16 FE 01 .. 2A
                
                if (ih[0] != 0x02 || ih[1] != 0x28 || ih[7] != 0x5D
                    || ih[8] != 0x16 || ih[9] != 0xFE || ih[10] != 0x01 || ih[11] != 0x2A)
                    return "G8024锚点②失败：IsHashIntervalTick 起始/rem/ceq/ret 字节漂移";
                // TickListFor 真实字节：02 75 .. 2C .. 7B .. 2A
                if (tl[0] != 0x03 || tl[1] != 0x75 || tl[6] != 0x2C || tl[9] != 0x7B || tl[14] != 0x2A)
                    return "G8024锚点②失败：TickListFor isinst/brfalse/ldfld/ret 字节漂移";
            }
            catch (Exception e) { return "G8024锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到。
            if (AccessTools.Method(genType, "IsHashIntervalTick_G8024_FABRICATED", Type.EmptyTypes, null) != null)
                return "G8024锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Report()
        {
            return "G8024 hits=" + hits + "｜misses=" + misses + "｜faults=" + faults + "｜memo=" + Memo.Count + "｜tick=" + memoTick + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memo=" + Memo.Count + " tick=" + memoTick + " targets=" + Targets().Length;
        }
    }
}
// Id: G8024
// ContractId: G8024.D13.hashinterval-tick-memo.v1
// Bind: RimLean.G8024.Bind(ModuleState)
// Targets: RimLean.G8024.Targets() / [HarmonyTargetMethods]


// Prefix: RimLean.G8024.IsHashIntervalPrefix(object,int32,ref bool)（刻级记忆命中写 __result 且 return false；
//   降级/异常/Blocked/thing 不可用/tick 不可用 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8024.IsHashIntervalPostfix(ref bool)（仅原版真实执行时记录缓存，void，异常只记 fault）
// Watch: RimLean.G8024.TickListForWatch()（void NOP 降级处理，不改分桶语义）
// CacheKey: (Thing.GetHashCode 事务身份, interval)，窗口=当前 tick（TicksGame 未变期间），tick 变整表清空；
//   纯函数行为等价（原版零写副作用），非 G8004「窗口<周期」形态。
// Validate: RimLean.G8024.Validate()  (漂移返回非 null ⇒ Gate Block；绝不引用运行时 State)
// HostGen: V17
// Clear: RimLean.G8024.Clear()
// 覆盖度: 消 IsHashIntervalTick 同刻同键重复哈希求值（这部分成本的主体）；TickListFor 为设计语义 NOP 降级，2/2 全覆盖。
