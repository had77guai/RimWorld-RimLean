


//   改为 Gate.TryComputeNormalizedIlSha16 5041 实测双锚（FHPF norm=11e627b870ac5dbc、Clear norm=c89bcee47549b270）+ 保留签名/模块/首末字节/负对照，fail-closed。

// 本文件逐字继承自历史停用源码的目标方法/机制/Targets/Guard/Transpiler，仅清除全部反引号残留并去掉 Validate 的 Gate 前置（Validate 无 State 无 Gate）。
// G8085 MapPawns.FreeHumanlikesSpawnedOfFaction(Faction) 同 tick 被多个告警求值重复 Clear+全量重建 → 按 (MapPawns实例, Faction, TicksGame) 刻级记忆收敛为每 tick 每实例每派系一次；PawnsFinder.Clear() 后缀作失效合同清除同源记忆。

// 合同：G8085.D9.3.freehumanlikes-tick-memo.v1
//




//         负对照伪造方法名不存在）逐字成立时才安装；任何锚点漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null）。
//         运行时降级门（State 非 Active / State.Blocked / tick 不可用 / 实例或派系为 null / 任何异常）只在 Prefix/Postfix 里，
//         一律 fail-open（Pref 命中 return false 用缓存、否则 return true 放行；catch 绝不 return false、绝不抛）。
//         本文件不含任何预计提升百分比数字。
//

//   "PawnsFinder 全部静态列表属性 getter 每次访问即 Clear()+AddRange 全量级联重建，无任何跨帧/逐 tick 缓存与脏标记，
//    是告警求值链的最大公共成本源……告警类区段内各处共 35/38/60+ 处 PawnsFinder.* 访问，
//    同一帧轮转到的多个告警各自独立访问这些属性，同帧同一份全 pawn 列表被完整重建多遍。"
//   另补充逐字："FreeColonistsSpawned=>FreeHumanlikesSpawnedOfFaction 每次访问同样 Clear+重建。"



//     同 tick 内结果随 (MapPawns 实例, Faction) 唯一确定；告警求值链同帧多告警反复访问 ⇒ 同 tick 同键结果必然相等却无缓存。
//     本模块消除的正是这段重复的全量 Clear+过滤+回填。PawnsFinder.Clear() 是点名的第 2 个方法（世界级列表失效入口），
//     本模块在其上挂 Postfix 作失效合同：一旦原版清空全部 finder 列表即同步丢弃本模块刻级记忆，避免跨失效窗口持有旧结果（同 G8002 安全边界）。
//

//   [1] Verse.MapPawns::FreeHumanlikesSpawnedOfFaction(RimWorld.Faction)
//       Public HideBySig, System.Collections.Generic.List<Verse.Pawn>(RimWorld.Faction), 实例,








//   [2] RimWorld.PawnsFinder::Clear()






//       Validate 只用 token 无关的结构计数 + codeSize + 首末字节，规避宿主小版本 token 漂移（G8016 教训：IL 字节锚必须实读真实字节）。
//   两方法均零写宿主的逐 tick 结果之外的副作用：FHPF 仅 Clear+回填自有复用 List（读 SpawnedPawnsInFaction 等只读查询），
//   PawnsFinder.Clear 仅 Clear 静态 List；二者零 Rand 推进、零 GUI、零事件订阅。
//   SOURCE 全量扫（剥注释后 AccessTools/GetMethod/HarmonyPatch 引用）：无任何模块真实挂 FHPF 或 PawnsFinder.Clear（零挂载）。
//
// 三、机制（刻级记忆，窗口与调用周期精确匹配，正面规避 G8004/G8012/G8016）：
//   键 = (MapPawns 实例引用, Faction 引用, GenTicks.TicksGame)。值 = 该方法返回名单的**独立快照**（new List<Pawn>(__result)）。
//   FHPF 的结果只由 (实例, 派系, 当前世界 pawns 集合) 决定；同一 tick 内 pawns 集合在告警求值窗内稳定，
//   故同 tick 同键结果相等 ⇒ 命中即跳过 Clear+SpawnedPawnsInFaction+过滤+回填，直接返回缓存的快照 List 引用。
//   ⚠ 注意：不能直接缓存宿主复用 List 的引用 —— 同 tick 内另一派系调用会把同一 List Clear+重填，导致旧键串值。
//   窗口 = 1 tick：memoTick 变化即整表 Clear，绝不跨 tick 持有 ⇒ 不存在"窗口<调用周期必 miss"(G8004)
//   也不存在跨 tick 陈旧(G8004/G8006)；失效合同：PawnsFinder.Clear() 被调用（世界级 finder 清空）时 Postfix 同步 Clear memo。
//   键内不含任何 List<T>._version / FieldInfo，不跨多种闭合泛型表取值 ⇒ 无 G8012 静默 no-op 面。
//   同窗重入真实存在：同帧多告警对同一 MapPawns 的同一 Faction 各取一次 FHPF ⇒ 首查付全价、其后 O(1) 命中。
//   Prefix 命中 return false 用缓存；未命中 return true 走原版，Postfix 记录首判值。PawnsFinder.Clear 只挂 Postfix 清 memo（不改原版语义）。
//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 2/2 全挂全覆盖。
//   两个签名不同（void() 静态 / List<Pawn>(Faction) 实例），故用 Install(Harmony) 逐目标挂对应签名的补丁方法
//   （G7004/G7005 同款多签名安装模式）；[HarmonyTargetMethods] 仍保留供契约与冲突检测面使用。

//   是全覆盖的一部分（提供失效信号），非第二笔独立可消成本；两方法不得被借用作他条覆盖声明。
//
// 五、安全阀 / 行为差异面：
//   形态（FHPF 实例 List<Pawn>(Faction) / Clear 静态 void()）、codeSize(113/321)、所属模块 Assembly-CSharp.dll、

//   助手签名、负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。⚠ Validate 只做锚点静态校验，绝不读 State。
//   运行时降级：State==null/!Active/Blocked/tick 不可用/实例或派系 null/任何异常 ⇒ Prefix 一律 return true 放行原版、
//   Postfix 一律只记 fault 不改任何结果；catch 绝不 return false、绝不抛。memo 超上限即整表淘汰（fail-safe）。
//   ⚠ 残留差异面（如实）：同 tick 内若某 MapPawns 的 freeHumanlikesSpawnedOfFactionResult 内容在两次 FHPF 调用之间被合法改动
//   （如 pawn 在同 tick 中途 spawn/despawn 且未触发 PawnsFinder.Clear），缓存返回首判值 = 一 tick 滞后；
//   与 G8002/G7500/G7602 刻级缓存同形、属可登记的行为边界；告警求值链同帧内不产生此类写入。不宣称绝对零差异。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8085", "MapPawns.FreeHumanlikesSpawnedOfFaction 同 tick 重复全量重建 → (实例,派系,TicksGame) 刻级记忆；PawnsFinder.Clear 后缀失效合同", 2, HostGen.V17)]
    public static class G8085
    {
        public static ModuleState State;
        public const string ContractId = "G8085.D9.3.freehumanlikes-tick-memo.v1";

        public static string ContractDescription =
            "安全阀：仅在 1.7 实测形态（FHPF codeSize=113 / 实例 List<Pawn>(Faction) / 起始字节 02 7B / 末 2A / ret×1 / callvirt×12；" +
            "PawnsFinder.Clear codeSize=321 / 静态 void / 起始 7E..6F / 7E..6F×32 / ret×1；Assembly-CSharp.dll；负对照不存在）逐字成立时安装；" +
            "Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/tick 不可用/实例或派系 null/异常）" +
            "只在 Prefix/Postfix，一律 fail-open，catch 绝不 return false。消除的目标成本主体：" +
            "同 tick 内多告警反复访问 MapPawns.FreeHumanlikesSpawnedOfFaction，每次都 Clear+SpawnedPawnsInFaction+过滤+回填同一复用 List。" +
            "机制=刻级记忆，键=(MapPawns 实例引用, Faction 引用, TicksGame)，窗口=1 tick（变即整表清），无跨 tick 陈旧、无 FieldInfo/泛型键" +
            "（正面规避 G8004/G8012/G8016），PawnsFinder.Clear 后缀同步清记忆作失效合同。不含任何预计提升百分比数字。";

        private const int CodeFHPF = 113;
        private const int CodeClear = 321;
        
        private const string NormFHPF = "11e627b870ac5dbc";
        private const string NormClear = "c89bcee47549b270";
        private const int MaxEntries = 2048;

        private static Type tMapPawns, tFaction, tPawnsFinder;
        private static MethodInfo mFHPF, mClear;
        private static bool resolved;

        private static Dictionary<MemoKey, List<Pawn>> memo;
        private static int memoTick = -1;
        private static long hits, misses, faults, evictions;

        private const int Slot = 474;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mFHPF != null) list.Add(mFHPF);
            if (mClear != null) list.Add(mClear);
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
                tMapPawns = AccessTools.TypeByName("Verse.MapPawns");
                tFaction = AccessTools.TypeByName("RimWorld.Faction");
                tPawnsFinder = AccessTools.TypeByName("RimWorld.PawnsFinder");
                if (tMapPawns == null || tFaction == null || tPawnsFinder == null) return;
                mFHPF = AccessTools.Method(tMapPawns, "FreeHumanlikesSpawnedOfFaction", new Type[] { tFaction }, null);
                mClear = AccessTools.Method(tPawnsFinder, "Clear", Type.EmptyTypes, null);
            }
            catch (Exception)
            {
                mFHPF = null; mClear = null;
            }
        }

        // 引用身份键：MapPawns 与 Faction 均按引用身份，绝不调被 hook 类型的 Equals。
        private sealed class MemoKey : IEquatable<MemoKey>
        {
            internal readonly object Inst;
            internal readonly object Fac;
            internal readonly int Tick;
            internal MemoKey(object inst, object fac, int tick) { Inst = inst; Fac = fac; Tick = tick; }
            public bool Equals(MemoKey o)
            {
                return o != null && ReferenceEquals(Inst, o.Inst) && ReferenceEquals(Fac, o.Fac) && Tick == o.Tick;
            }
            public override bool Equals(object o) { return Equals(o as MemoKey); }
            public override int GetHashCode()
            {
                int a = Inst == null ? 0 : RuntimeHelpers.GetHashCode(Inst);
                int b = Fac == null ? 0 : RuntimeHelpers.GetHashCode(Fac);
                unchecked { return ((a * 397) ^ b) * 397 ^ Tick; }
            }
        }

        private static int Tick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<MemoKey, List<Pawn>>();
        }

        private static bool KeyAndTick(MapPawns inst, Faction fac, out MemoKey key, out int tick)
        {
            key = null;
            tick = Tick();
            if (tick == int.MinValue || inst == null || fac == null) return false;
            key = new MemoKey(inst, fac, tick);
            return true;
        }

        // FreeHumanlikesSpawnedOfFaction：命中则写 __result + return false 跳体；否则放行原版，由 Postfix 记录首判值。
        private static bool PrefFHPF(MapPawns __instance, Faction faction, ref List<Pawn> __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __result = null;
            try
            {
                if (Blocked()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                MemoKey key; int tick;
                if (!KeyAndTick(__instance, faction, out key, out tick)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                if (tick != memoTick) { memo.Clear(); memoTick = tick; }
                List<Pawn> cached;
                if (memo.TryGetValue(key, out cached) && cached != null) { hits++; if (meter) ModuleProbe.Hit(Slot); __result = cached; return false; }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception) { faults++; return true; }
        }

        private static void PostFHPF(MapPawns __instance, Faction faction, List<Pawn> __result, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__exception != null || __result == null) return;
                if (Blocked()) return;
                MemoKey key; int tick;
                if (!KeyAndTick(__instance, faction, out key, out tick)) return;
                EnsureMemo();
                if (tick != memoTick) { memo.Clear(); memoTick = tick; }
                if (memo.Count >= MaxEntries) { memo.Clear(); evictions++; }
                // ⚠ 注意（P1-20-02）：__result 是 MapPawns 复用的同一个 List<Pawn> 实例，直接存引用会被
                //   同 tick 内另一派系的调用 Clear+重填而串值。必须存独立快照。
                memo[key] = new List<Pawn>(__result);
            }
            catch (Exception) { faults++; }
        }

        // PawnsFinder.Clear：失效合同——世界级 finder 列表被清空时同步丢弃本模块刻级记忆。不改原版语义。
        private static void PostClear()
        {
            try { if (memo != null) memo.Clear(); }
            catch (Exception) { faults++; }
        }

        // 两目标签名不同（void() 静态 / List<Pawn>(Faction) 实例）⇒ 用 Install 逐目标挂对应签名补丁方法。
        // Core.cs L3781-3783：存在 Install 时走 installer.Invoke，CreateClassProcessor 不执行；[HarmonyTargetMethods] 保留供契约/冲突检测。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mFHPF != null)
                    harmony.Patch(mFHPF,
                        prefix: new HarmonyMethod(typeof(G8085), nameof(PrefFHPF)),
                        postfix: new HarmonyMethod(typeof(G8085), nameof(PostFHPF)));
            }
            catch (Exception) { faults++; }
            try
            {
                if (mClear != null)
                    harmony.Patch(mClear, postfix: new HarmonyMethod(typeof(G8085), nameof(PostClear)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            memoTick = -1;
            hits = misses = faults = evictions = 0;
        }

        // Validate：锚点静态校验，绝不读运行时 State（真加载时 Bind 未调用，State 必为 null）。
        public static string Validate()
        {
            try
            {
                Resolve();
                // Validate 无 State 无 Gate 前置（G8056/57/58 教训）：只做锚点静态校验。
                if (tMapPawns == null || tFaction == null || tPawnsFinder == null)
                    return "G8085宿主类型(MapPawns/Faction/PawnsFinder)缺失";
                if (mFHPF == null) return "G8085锚点失败：MapPawns::FreeHumanlikesSpawnedOfFaction(Faction) 解析不到";
                if (mClear == null) return "G8085锚点失败：PawnsFinder::Clear() 解析不到";

                MethodInfo f = (MethodInfo)mFHPF, c = (MethodInfo)mClear;
                if (f.IsStatic || f.ReturnType != typeof(List<Pawn>))
                    return "G8085锚点失败：FHPF 不再是实例 List<Pawn>(Faction)";
                ParameterInfo[] pf = f.GetParameters();
                if (pf.Length != 1 || pf[0].ParameterType != tFaction)
                    return "G8085锚点失败：FHPF 参数不再是 (Faction)";
                if (!c.IsStatic || c.ReturnType != typeof(void) || c.GetParameters().Length != 0)
                    return "G8085锚点失败：PawnsFinder.Clear 不再是 static void()";
                if (f.Module == null || f.Module.Name != "Assembly-CSharp.dll"
                    || c.Module == null || c.Module.Name != "Assembly-CSharp.dll")
                    return "G8085锚点失败：目标方法不在 Assembly-CSharp.dll";
                if (!f.IsPublic || !c.IsPublic)
                    return "G8085锚点失败：目标方法不再是 public";

                int cf = CodeSize(f), cc = CodeSize(c);
                if (cf != CodeFHPF) return "G8085锚点②失败：FHPF codeSize=" + cf + "，要求 " + CodeFHPF;
                if (cc != CodeClear) return "G8085锚点②失败：Clear codeSize=" + cc + "，要求 " + CodeClear;

                
                byte[] bf = f.GetMethodBody().GetILAsByteArray();
                byte[] bc = c.GetMethodBody().GetILAsByteArray();
                if (bf == null || bf.Length != CodeFHPF || bc == null || bc.Length != CodeClear)
                    return "G8085锚点②失败：IL 读取失败或长度漂移";
                
                if (bf[0] != 0x02 || bf[1] != 0x7B || bf[bf.Length - 1] != 0x2A)
                    return "G8085锚点②失败：FHPF 首字节/末字节漂移";
                
                // 改以归一化指纹双锚（cs + Gate norm；token 无关，覆盖全部指令/操作数语义/局部/EH），fail-closed 不放松。
                int fCs, cCs; string fNorm, cNorm, fErr, cErr;
                if (!Gate.TryComputeNormalizedIlSha16(f, out fCs, out fNorm, out fErr))
                    return "G8085锚点②失败：FHPF IL 指纹不可读：" + fErr;
                if (fCs != CodeFHPF || fNorm != NormFHPF)
                    return "G8085锚点②失败：FHPF 归一化 IL 指纹漂移（cs=" + fCs + " norm=" + fNorm + "）";
                if (!Gate.TryComputeNormalizedIlSha16(c, out cCs, out cNorm, out cErr))
                    return "G8085锚点②失败：Clear IL 指纹不可读：" + cErr;
                if (cCs != CodeClear || cNorm != NormClear)
                    return "G8085锚点②失败：Clear 归一化 IL 指纹漂移（cs=" + cCs + " norm=" + cNorm + "）";
                
                
                if (bc[0] != 0x7E || bc[5] != 0x6F || bc[bc.Length - 1] != 0x2A)
                    return "G8085锚点②失败：Clear 首字节/末字节漂移";
                
                
                if (bc[5] != 0x6F)
                    return "G8085锚点②失败：Clear 首结构 ldsfld→callvirt 漂移";

                // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
                if (AccessTools.Method(tMapPawns, "FreeHumanlikesSpawnedOfFaction_G8085_SYNTH", new Type[] { tFaction }, null) != null)
                    return "G8085锚点③失败：负对照命中（FHPF 伪方法竟存在）";
                if (AccessTools.Method(tPawnsFinder, "Clear_G8085_SYNTH", Type.EmptyTypes, null) != null)
                    return "G8085锚点③失败：负对照命中（Clear 伪方法竟存在）";
                return null;
            }
            catch (Exception e)
            {
                try { faults++; } catch (Exception) { }
                return "G8085: Validate 异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults + " evictions=" + evictions
                 + " memo=" + (memo == null ? 0 : memo.Count) + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8085 hits=" + hits + "|misses=" + misses + "|faults=" + faults + "|evictions=" + evictions + "|memo=" + (memo == null ? 0 : memo.Count) + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8085
// ContractId: G8085.D9.3.freehumanlikes-tick-memo.v1
// Bind: RimLean.G8085.Bind(ModuleState)
// Targets: RimLean.G8085.Targets() / [HarmonyTargetMethods]


// Install: RimLean.G8085.Install(Harmony) —— 两目标签名不同，逐目标 harmony.Patch（Pref/Post FHPF + Post Clear）
// Prefix: RimLean.G8085.PrefFHPF(MapPawns, Faction, ref List<Pawn> __result) —— 命中 return false 用缓存，否则 return true；State.Blocked 只在此类运行时路径守卫
// Postfix: RimLean.G8085.PostFHPF(..., List<Pawn> __result, Exception __exception) 记首判值；RimLean.G8085.PostClear() 清 memo（失效合同）
// Validate: RimLean.G8085.Validate() —— 形态+codeSize(113/321)+签名+Assembly-CSharp+IL 结构字节锚

// HostGen: V17
// Clear: RimLean.G8085.Clear()  Stats: RimLean.G8085.Stats()

//   窗口=1 tick（变即整表清），PawnsFinder.Clear 后缀同步清记忆作失效合同；不跨 tick、无 FieldInfo/泛型键（规避 G8004/G8012/G8016）。
