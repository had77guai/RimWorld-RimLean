// G8002 · RelationsUtility.PawnsKnowEachOther / HasAnySocialMemoryWith 同 tick 按 pawn 对重复关系扫描收敛为每 tick 每对一次

// 合同：G8002.D7.5.pawnsknoweachother-tick-memo.v1
//

//   "RelationsUtility.PawnsKnowEachOther先做派系等同判断（同派系走快速路径），未过则对双方directRelations
//    各做一次Find(x=>x.otherPawn==p)闭包扫描（各带Lambda闭包分配），再调HasAnySocialMemoryWith对双方memories
//    全表做is-pattern匹配扫描——最坏4次线性扫+4个闭包分配；跨派系/无关系对走全链。"
//   "该函数是浮菜单、安抚、任务类逻辑与ThoughtWorker_Incestuous/Affair等十余~二十处CurrentSocialStateInternal的

//   ⇒ 成本主体 = 同一 (pawnA,pawnB) 对在同一复算/tick 窗口内被多个 ThoughtWorker 反复调用，
//     每次都重跑双向 directRelations 闭包 Find + 双向 memories is-pattern 全表扫描。
//     两方法结果只依赖双方关系/记忆状态，该 tick 内不变 ⇒ 同 tick 同对结果必然相等、却无缓存。
//
// 二、1.7 IL 实读（精确命中 + 逐指令形态，非文档值）：
//   [1] RimWorld.RelationsUtility::PawnsKnowEachOther(Verse.Pawn,Verse.Pawn)



//       IL 形态：先 Faction 等同快速路径；未过则两侧 directRelations 各一次 Find(lambda) +

//   [2] RimWorld.RelationsUtility::HasAnySocialMemoryWith(Verse.Pawn,Verse.Pawn)




//   零事件订阅、零 Rand 推进、零 GUI 绘制 ⇒ 纯只读判定，跳体无外部可观察差异。
//   调用者 CurrentSocialStateInternal 十余~二十处（条目【详述】）在一轮按对复算内
//   对同一 (pawnA,pawnB) 反复调用 ⇒ 命中率 = 同 tick 同对调用数-1。
//
// 三、覆盖度：条目点名恰好这 2 个方法，本模块 2 个全挂、全完整覆盖 ⇒ 可记「已修复」，模块列填 G8002。

//   非逐帧缓存：键是游戏 tick（GenTicks.TicksGame）+ pawn 对（know 位无序、social 位分方向，见第四节），与条目"100-tick 按对复算"
//   同节奏；不跨 tick 持有关系判定，规避跨 tick 陈旧（与 N14/G3494 反对的全局跨 tick 缓存不同形）。
//
// 四、安全阀 / 行为差异面：
//   形态、codeSize、静态性、参数类型、返回类型任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；

//   TicksGame 可读 int getter（G60/G3494 同款写法）漂移 ⇒ Block。
//   运行期任何守卫失败/异常/pawn==null/tick 不可用/未知目标方法 ⇒ prefix return true 放行原实现（fail-open，
//   宁可多扫一次绝不给错值）；catch 分支绝不 return false。跨 tick 绝不缓存：tick 变即整表清空。
//   键规范化：PawnsKnowEachOther 语义对 (a,b) 与 (b,a) 对称，可按 pawn.thingIDNumber 排序共用 know 位；
//   HasAnySocialMemoryWith 是方向性方法（只查首参 p 的 memories 且有 p.Dead 守卫，宿主 PawnsKnowEachOther
//   内部依次调 (p1,p2)/(p2,p1) 两方向），故 social 位按原序分两个方向槽另存，绝不与反向共用无序槽
//   （无序共用会把首方向值误命中到反向调用、写错 PawnsKnowEachOther 结果）。
//   ⚠ 残留差异面：同 tick 内若两 pawn 关系/记忆在两次调用之间合法改变，缓存返回首判值 = 一 tick 滞后；
//   与 G7500/G7602/G3494 帧级/刻级缓存同形，属可登记的行为边界（不宣称绝对零差异）。
//
// 五、manifest 登记（由模块清单统一接线，本文件只登记不自行注册）：
//   Manifest 行建议：Id=G8002, Bind=nameof(G8002.Bind), Targets=G8002.Targets, Validate=G8002.Validate,

//     目标=RimWorld.RelationsUtility::PawnsKnowEachOther(Verse.Pawn,Verse.Pawn)（Public Static）
//          + RimWorld.RelationsUtility::HasAnySocialMemoryWith(Verse.Pawn,Verse.Pawn)（Private Static），

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8002", "RelationsUtility.PawnsKnowEachOther/HasAnySocialMemoryWith 同 tick 按 pawn 对重复关系扫描收敛为每 tick 每对一次（刻级记忆+tick/pawn对复合键(know无序、social按向)）", 2, HostGen.V17), HarmonyPatch]
    public static class G8002
    {
        public static ModuleState State;
        public const string ContractId = "G8002.D7.5.pawnsknoweachother-tick-memo.v1";

        public const string ContractDescription =
            "改什么：条目 点名的 PawnsKnowEachOther 与 HasAnySocialMemoryWith（1.7 IL 实读 codeSize 分别为 ... 与 ...、bool(Pawn,Pawn)、零写宿主字段）在同一 tick 内被十余~二十处 CurrentSocialStateInternal/ThoughtWorker 按同一 (pawnA,pawnB) 对反复调用，每次重跑双向 directRelations 闭包 Find（含 Lambda 闭包分配）与双向 memories is-pattern 全表扫描，最坏 4 次线性扫 + 4 个闭包分配。本模块以 (GenTicks.TicksGame + 按 thingIDNumber 排序的 pawn 对) 做刻级记忆，know 位无序共用、social 位按 HasAnySocialMemoryWith 原序分 Fwd/Rev 两槽，同 tick 同对同方向只算一次。" +
            "好处：同 tick 同对同方向的重复调用命中缓存直接返回首判值、跳体跳掉重复扫描与闭包分配；两个点名方法全挂（2/2），本条可记已修复（帧收益量级未实测，不虚报）。" +
            "代价：每次调用多一次 tick 读取、PairKey 构造与字典查找，缓存上限 1024 对、满则整表清空；同一 tick 内若两 pawn 关系/记忆在两次调用间合法改变，返回首判值，至多一 tick 滞后（不宣称绝对零差异）。" +
            "安全网：Validate 校验合同政策 v4、HostGen.V17、两靶的静态性/参数(Pawn,Pawn)/返回 bool/所属 Assembly-CSharp.dll/可见性(PawnsKnowEachOther public、HasAnySocialMemoryWith private)/codeSize 213 与 132 及 TicksGame 为 int getter，任一漂移返回非 null 令 Gate Block 永不安装；运行期 State 未激活、pawn 为空、tick 不可用或任何异常一律 prefix return true 放行原实现，catch 分支绝不 return false。";

        // 缓存槽：刻号 + 结果位。PawnsKnowEachOther(know) 无序一位；HasAnySocialMemoryWith(social)
        // 方向性，按原序分 Fwd/Rev 两位（Fwd=首参 thingIDNumber<=次参，Rev=首参>次参；自对(x,x)归 Fwd）。
        // 同 tick 同对同方向调用各自的首判值被写回，后续同 tick 同对同方向的重复调用直接取位返回。
        private sealed class PairKey : IEquatable<PairKey>
        {
            public readonly int a;
            public readonly int b;
            public PairKey(int x, int y) { a = x < y ? x : y; b = x < y ? y : x; }
            public bool Equals(PairKey o) { return o != null && a == o.a && b == o.b; }
            public override bool Equals(object o) { return Equals(o as PairKey); }
            public override int GetHashCode() { return unchecked(a * 397 ^ b); }
        }

        private struct MemoSlot
        {
            public int tick;
            public bool knowValid;
            public bool knowValue;
            public bool socialValidFwd;
            public bool socialValueFwd;
            public bool socialValidRev;
            public bool socialValueRev;
        }

        private static Dictionary<PairKey, MemoSlot> memo;
        private static int memoTick = -1;
        private static long hits, misses, faults, evictions;
        // ★ RimLean 特敏探针：Slot=manifest行号(438)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 435;
        private const int TargetCodePK = 213;
        private const int TargetCodeHA = 132;
        private const int MaxPairs = 1024;

        private static Type ruType;
        private static Type pawnType;
        private static MethodInfo mPK;
        private static MethodInfo mHA;
        private static MethodInfo gTicks;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mPK != null) list.Add(mPK);
            if (mHA != null) list.Add(mHA);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                ruType = AccessTools.TypeByName("RimWorld.RelationsUtility");
                pawnType = AccessTools.TypeByName("Verse.Pawn");
                if (ruType == null || pawnType == null) return;
                Type[] pp = new Type[] { pawnType, pawnType };
                mPK = AccessTools.Method(ruType, "PawnsKnowEachOther", pp, null);
                
                mHA = AccessTools.Method(ruType, "HasAnySocialMemoryWith", pp, null);
                gTicks = AccessTools.PropertyGetter(typeof(GenTicks), "TicksGame");
            }
            catch (Exception) { mPK = null; mHA = null; gTicks = null; }
        }

        // 直接静态属性调用（G3494/G60 同款写法），避免每次调用付反射 Invoke + 装箱；
        // gTicks（反射）只用于 Validate 的漂移指纹校验，不参与运行期取值。
        private static int Tick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        private static int Id(Pawn p)
        {
            try { return p == null ? int.MinValue : p.thingIDNumber; }
            catch (Exception) { return int.MinValue; }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<PairKey, MemoSlot>();
        }

        private static PairKey Key(Pawn a, Pawn b)
        {
            return new PairKey(Id(a), Id(b));
        }

        // HasAnySocialMemoryWith 方向：true=(thingID 小的 pawn 为首参)，false=(大的为首参)。
        // 与 PairKey 的无序排序同基准（thingIDNumber），自对 (x,x) 时 Id 相等归 true，两次判定一致。
        private static bool SocialForward(Pawn a, Pawn b)
        {
            return Id(a) <= Id(b);
        }

        // 两方法的 Prefix/Postfix 同一形态（bool(Pawn,Pawn)），用 __originalMethod 区分目标方法。
        // 命中槽中对应位则写 __result + return false 跳体；否则 return true 放行原实现，由 Postfix 记录首判值。
        [HarmonyPrefix]
        private static bool Prefix(Pawn __0, Pawn __1, MethodBase __originalMethod, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0 == null || __1 == null || __originalMethod == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool isPK = __originalMethod.Name == "PawnsKnowEachOther";
                bool isHA = __originalMethod.Name == "HasAnySocialMemoryWith";
                if (!isPK && !isHA) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                PairKey k = Key(__0, __1);
                MemoSlot s;
                if (memo.TryGetValue(k, out s) && s.tick == tick)
                {
                    if (isPK && s.knowValid) { if (meter) ModuleProbe.Hit(Slot); hits++; __result = s.knowValue; return false; }
                    if (isHA && SocialForward(__0, __1) && s.socialValidFwd) { if (meter) ModuleProbe.Hit(Slot); hits++; __result = s.socialValueFwd; return false; }
                    if (isHA && !SocialForward(__0, __1) && s.socialValidRev) { if (meter) ModuleProbe.Hit(Slot); hits++; __result = s.socialValueRev; return false; }
                }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn __0, Pawn __1, MethodBase __originalMethod, bool __result, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__exception != null) return;
                if (State == null || !State.Active) return;
                if (__0 == null || __1 == null || __originalMethod == null) return;
                bool isPK = __originalMethod.Name == "PawnsKnowEachOther";
                bool isHA = __originalMethod.Name == "HasAnySocialMemoryWith";
                if (!isPK && !isHA) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                EnsureMemo();
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                PairKey k = Key(__0, __1);
                MemoSlot s;
                if (!memo.TryGetValue(k, out s))
                {
                    if (memo.Count >= MaxPairs) { memo.Clear(); evictions++; s = new MemoSlot(); }
                }
                s.tick = tick;
                if (isPK) { s.knowValue = __result; s.knowValid = true; }
                if (isHA && SocialForward(__0, __1)) { s.socialValueFwd = __result; s.socialValidFwd = true; }
                if (isHA && !SocialForward(__0, __1)) { s.socialValueRev = __result; s.socialValidRev = true; }
                memo[k] = s;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            memoTick = -1;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8002要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8002宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (ruType == null) return "G8002原 RimWorld.RelationsUtility 类型缺失";
            if (pawnType == null) return "G8002原 Verse.Pawn 类型缺失";
            if (mPK == null) return "G8002原 PawnsKnowEachOther(Pawn,Pawn) 解析不到";
            if (mHA == null) return "G8002原 HasAnySocialMemoryWith(Pawn,Pawn) 解析不到";
            if (gTicks == null || gTicks.ReturnType != typeof(int))
                return "G8002原 Verse.GenTicks.TicksGame 不再是 int getter";
            Type[] pp = new Type[] { pawnType, pawnType };
            foreach (MethodInfo m in new MethodInfo[] { mPK, mHA })
            {
                if (!m.IsStatic) return "G8002锚点失败：" + m.Name + " 不再是 static";
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != pawnType || ps[1].ParameterType != pawnType)
                    return "G8002锚点失败：" + m.Name + " 参数不再是 (Pawn,Pawn)";
                if (m.ReturnType != typeof(bool)) return "G8002锚点失败：" + m.Name + " 返回值变成 " + m.ReturnType.FullName;
                if (m.Module == null || m.Module.Name != "Assembly-CSharp.dll")
                    return "G8002锚点失败：" + m.Name + " 所属模块=" + (m.Module == null ? "(null)" : m.Module.Name);
            }
            if (!mPK.IsPublic) return "G8002锚点失败：PawnsKnowEachOther 不再是 public";
            if (mHA.IsPublic) return "G8002锚点失败：HasAnySocialMemoryWith 不再是 private（可见性漂移需复核）";
            try
            {
                int cpk = mPK.GetMethodBody().GetILAsByteArray().Length;
                if (cpk != TargetCodePK)
                    return "G8002锚点②失败：PawnsKnowEachOther codeSize=" + cpk + "，要求 " + TargetCodePK + "（1.7 指纹漂移）";
                int cha = mHA.GetMethodBody().GetILAsByteArray().Length;
                if (cha != TargetCodeHA)
                    return "G8002锚点②失败：HasAnySocialMemoryWith codeSize=" + cha + "，要求 " + TargetCodeHA + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G8002锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (memo == null) EnsureMemo();
            return null;
        }

        public static string Report()
        {
            return "G8002 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜淘汰=" + evictions + "｜记忆刻=" + memoTick + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8002 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 淘汰=" + evictions + " 记忆刻=" + memoTick
                 + " 记忆尺寸=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }
    }
}
