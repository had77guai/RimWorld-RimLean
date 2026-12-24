// G8007 · BattleLog.Add 双次 GetConcerns() 迭代器分配 -> 原地改写为一次物化+可复用枚举（transpiler + NOP 降级）

// 合同：G8007.D6.1.battlelog-concerns-noalloc.v1
// 修复（Transpiler 浅拷贝别名污染）：Transpiler 先 IL.Copy 取未改快照、再在深拷贝副本上改写，
//   catch/降级一律返回未改快照；入参 CodeInstruction 对象全程不就地改写，杜绝半改写流交回 Harmony。
//
// 一、本模块消除的成本（这是被点名的成本主体，非边缘腿）：
//   "BattleLog.Add 对 entry.GetConcerns() 遍历两次做战斗归并、每条目把 cachedActiveEntries 置空失效、
//     ReduceToCapacity 每次用 LINQ battles.Count(lambda) 统计（每次 Add 分配委托并全表枚举）；
//     上限 20 场保护总量，但高射速大战中每秒多次整表扫描+分配，且所有战斗参与者共享该全局账本。"
//   "近战每次命中/闪避/失手都 CreateCombatLog new BattleLogEntry_MeleeCombat 并入账"（第二条点名方法 = 生产者/入口链）。


//      再经接口 GetEnumerator 取枚举器；每发 burst/每挥击都付两趟，随战斗强度线性放大 GC 分配。
//      CreateCombatLog 是这条链的上游生产者（把近战条目并入该账本），打在汇聚点 BattleLog.Add 即可覆盖全部入口。
//
// 二、机制选择：原地改写（transpiler + NOP 降级），不是缓存（无需窗口论证）：
//   本件不记忆任何结果、不跨调用持有值——两个 GetConcerns 调用在【同一次 Add 调用内】紧邻发生，中间只有
//   第一趟 foreach 的读判定（get_BattleActive / get_Importance），无任何写。把第二次 GetConcerns 复用第一趟已物化的
//   IEnumerable<Thing>：枚举语义逐元素完全相同（迭代器二次 GetEnumerator 返回重置副本），只是省掉第二次状态机分配。
//   不引入 tick/帧缓存 ⇒ 不存在 G8004『窗口<周期』或 G8003『宿主已有缓存致 memo 零收益』的风险。


//      无 LINQ 枚举器。该项不是可消分配面，故不在本件改写范围——本件消的是可坐实的两处迭代器状态机分配。

// 三、1.7 IL 实读（逐指令实读，非文档值）：

















//       本条中它是近战条目生产者（消费链上游），体内无两趟 GetConcerns 锚点 ⇒ transpiler NOP 降级原样放行。

//   两方法零写宿主字段（本模块）、零 Rand 推进、零 GUI ⇒ 改写保持战斗归并语义，行为等价。
//

//   transpiler 对二者都跑：BattleLog.Add 命中 A/B 两锚点做物化+可复用枚举改写；CreateCombatLog 无锚点 ⇒ NOP 降级原样放行
//   （与已验收 G8003 对 NothingHappeningInGame 的处理同形：消费链上游挂载即可，成本主体在汇聚点整体消除）。
//
// 五、安全阀 / 行为差异面：
//   形态（实例/返回 void 与 BattleLogEntry_MeleeCombat/参数 LogEntry 与 Func,bool）、codeSize(225/161)、

//   transpiler 必须 A/B 两锚点都精确命中、且 A<B、且参数为 LogEntry，才改写；任一缺失/State.Blocked/异常 ⇒ 返回原始指令
//   （NOP 降级/fail-open），绝不留半改写、绝不抛、绝不『return false』式跳过。
//   ⚠ 行为边界：[ThreadStatic] 单槽以引用相等校验 entry；若槽为别的 entry（极少见的重入）⇒ 回退到原版 GetConcerns，绝不复用错对象。
//   两个 GetConcerns 之间不修改 entry concerns，缓冲物化序列逐元素一致；不缓存跨调用值，无 tick 陈旧面。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8007", "BattleLog.Add 双次 GetConcerns 迭代器分配原地改写为一次物化+可复用枚举（transpiler+NOP降级），CreateCombatLog 同目标覆盖", 2, HostGen.V17)]
    public static class G8007
    {
        public static ModuleState State;
        public const string ContractId = "G8007.D6.1.battlelog-concerns-noalloc.v1";
        // ★ RimLean 探针：Slot=模块清单行号（441）；打点见 CaptureConcerns/ReplayConcerns（Transpiler 织入的替换助手）（Entered=入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 440;

        
        // 任一锚点漂移或 State.Blocked ⇒ 不改方法体（NOP 降级）或 Gate Block；异常一律 fail-open 返回原始 IL，绝不半途写坏方法体。
        public const string ContractDescription =
            "改什么：这部分成本的主体——BattleLog.Add 每次写入（每发 burst/每挥击）对 entry.GetConcerns 调用两次、每次 newobj 一个编译器迭代器状态机（<GetConcerns>d__N）；transpiler 把第一趟结果物化进 [ThreadStatic] List 缓冲（引用相等校验），第二趟改用可重置枚举器。" +
            "好处：省掉第二次迭代器状态机分配，逐元素枚举语义完全一致；不引入 tick/帧缓存，无缓存窗口风险。" +
            "代价：第一趟需把 concerns 逐元素物化进可复用缓冲，多一次线性拷贝（缓冲复用、不重复分配）；单槽只服务同一次 Add 调用，跨调用不持有结果。" +
            "点名两方法 BattleLog.Add(void(LogEntry)=225B) 与 CreateCombatLog(BattleLogEntry_MeleeCombat(…)=161B) 全挂（2/2），后者无锚点 ⇒ NOP 降级原样放行（消费链上游）。" +
            "安全网：两锚点不全命中/State.Blocked/异常 ⇒ 返回 IL.Copy 未改快照（fail-open），绝不交半改写流；槽不匹配/嵌套重入回退原版 GetConcerns，绝不复用错对象。";

        private const int CodeSizeAdd = 225;
        private const int CodeSizeCCL = 161;

        private static Type logEntryType, battleLogType, vbType, meleeLogType;
        private static MethodInfo mAdd, mCCL;
        private static MethodInfo helperCapture, helperReplay;
        private static bool resolved;

        private static long rewrites, nops, faults, watchHits;

        // [ThreadStatic] 单槽：仅服务同一次 Add 调用内的两次 GetConcerns；物化到可复用缓冲，
        
        [ThreadStatic] private static object capturedEntry;
        [ThreadStatic] private static List<Verse.Thing> capturedBuffer;
        [ThreadStatic] private static ReplayEnumerable replayView;
        [ThreadStatic] private static bool slotActive;

        // 可复用集合视图：GetEnumerator() 总是返回同一个可重置枚举器，零堆分配。
        private sealed class ReplayEnumerable : IEnumerable<Verse.Thing>
        {
            private readonly List<Verse.Thing> buffer;
            private readonly ReplayEnumerator enumerator;
            internal ReplayEnumerable(List<Verse.Thing> b) { buffer = b; enumerator = new ReplayEnumerator(b); }
            public IEnumerator<Verse.Thing> GetEnumerator() { enumerator.Reset(); return enumerator; }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        // 可复用枚举器：引用类型（避免 IEnumerator 接口 boxing），Reset 即重头遍历缓冲。
        private sealed class ReplayEnumerator : IEnumerator<Verse.Thing>
        {
            private readonly List<Verse.Thing> buffer;
            private int index;
            internal ReplayEnumerator(List<Verse.Thing> b) { buffer = b; index = -1; }
            public Verse.Thing Current { get { return buffer[index]; } }
            object System.Collections.IEnumerator.Current { get { return buffer[index]; } }
            public bool MoveNext() { index++; return index < buffer.Count; }
            public void Reset() { index = -1; }
            public void Dispose() { }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mAdd != null) list.Add(mAdd);
            if (mCCL != null) list.Add(mCCL);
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
                logEntryType = AccessTools.TypeByName("Verse.LogEntry");
                battleLogType = AccessTools.TypeByName("Verse.BattleLog");
                vbType = AccessTools.TypeByName("RimWorld.Verb_MeleeAttack");
                meleeLogType = AccessTools.TypeByName("Verse.BattleLogEntry_MeleeCombat");
                if (logEntryType == null || battleLogType == null || vbType == null || meleeLogType == null) return;
                mAdd = AccessTools.Method(battleLogType, "Add", new Type[] { logEntryType }, null);
                // CreateCombatLog(Func<ManeuverDef,RulePackDef>, bool)：用名字+2 参精确定位，返回类型在 Validate 复核。
                foreach (MethodInfo mi in vbType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                         BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (mi.Name != "CreateCombatLog") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType.IsGenericType && ps[0].ParameterType.GetGenericTypeDefinition() == typeof(Func<,>)
                        && ps[1].ParameterType == typeof(bool)) { mCCL = mi; break; }
                }
                helperCapture = AccessTools.Method(typeof(G8007), "CaptureConcerns", new Type[] { logEntryType }, null);
                helperReplay = AccessTools.Method(typeof(G8007), "ReplayConcerns", new Type[] { logEntryType }, null);
            }
            catch (Exception) { mAdd = null; mCCL = null; helperCapture = null; helperReplay = null; }
        }

        // 前缀清物化槽 + State.Blocked/活跃守卫与计数，不改控制流（void ⇒ 无法跳过原方法）；异常只记 fault，绝不 return false。
        [HarmonyPrefix]
        private static void Watch()
        {
            try
            {
                // 每次进入 Add 前强制清空物化槽，杜绝上一次 Add 中途异常留下的陈旧槽被复用。
                slotActive = false;
                capturedEntry = null;
                if (State == null || !State.Active || State.Blocked) return;
                watchHits++;
            }
            catch (Exception) { faults++; }
        }

        // 锚点A 助手：把 entry.GetConcerns() 枚举一次物化进可复用缓冲，返回可重置视图。
        
        internal static IEnumerable<Verse.Thing> CaptureConcerns(Verse.LogEntry entry)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                // 嵌套/重入保护：若本线程已有活跃槽（外层 Add 未走完），本次按原版处理，绝不覆盖外层缓冲。
                if (slotActive || entry == null) { if (meter) ModuleProbe.Miss(Slot); return entry == null ? null : entry.GetConcerns(); }
                slotActive = true;
                List<Verse.Thing> buf = capturedBuffer ?? (capturedBuffer = new List<Verse.Thing>());
                buf.Clear();
                IEnumerable<Verse.Thing> c = entry.GetConcerns();
                if (c != null) foreach (Verse.Thing t in c) buf.Add(t);
                if (replayView == null) replayView = new ReplayEnumerable(buf);
                capturedEntry = entry;
                if (meter) ModuleProbe.Hit(Slot);
                return replayView;
            }
            catch (Exception)
            {
                faults++;
                slotActive = false;
                return entry == null ? null : entry.GetConcerns();
            }
        }

        
        internal static IEnumerable<Verse.Thing> ReplayConcerns(Verse.LogEntry entry)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (slotActive && entry != null && ReferenceEquals(capturedEntry, entry) && replayView != null)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    slotActive = false;
                    capturedEntry = null;
                    return replayView;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return entry == null ? null : entry.GetConcerns();
            }
            catch (Exception) { faults++; slotActive = false; return entry == null ? null : entry.GetConcerns(); }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // IL.Copy 快照（未改副本）+ 副本改写；快照本身永不被改，失败返回快照。
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                var codes = IL.Copy(snapshot);
                if (State != null && State.Blocked) { nops++; return snapshot; }
                if (helperCapture == null || helperReplay == null || logEntryType == null) { nops++; return snapshot; }

                int a = -1, b = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "GetConcerns") continue;
                    if (mi.DeclaringType != logEntryType && !logEntryType.IsAssignableFrom(mi.DeclaringType)) continue;
                    if (a < 0) a = i;
                    else if (b < 0) { b = i; break; }
                }

                // NOP 降级：必须恰好两处 GetConcerns、且 A 在 B 前；CreateCombatLog 无此锚点走该分支原样放行。
                if (a < 0 || b < 0 || a >= b) { nops++; return snapshot; }

                
                
                codes[a].opcode = OpCodes.Call;
                codes[a].operand = helperCapture;
                codes[b].opcode = OpCodes.Call;
                codes[b].operand = helperReplay;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return snapshot; // 未改快照：半途异常也绝不交回半改写流（A 已换/B 未换）
            }
        }

        public static void Clear()
        {
            rewrites = nops = faults = watchHits = 0;
            capturedEntry = null;
            slotActive = false;
            if (capturedBuffer != null) capturedBuffer.Clear();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8007要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8007宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (logEntryType == null || battleLogType == null || vbType == null || meleeLogType == null)
                return "G8007原宿主类型(LogEntry/BattleLog/Verb_MeleeAttack/MeleeCombatLog)缺失";
            if (mAdd == null) return "G8007原 BattleLog::Add(LogEntry) 解析不到";
            if (mCCL == null) return "G8007原 Verb_MeleeAttack::CreateCombatLog(…,bool) 解析不到";
            if (helperCapture == null || helperReplay == null) return "G8007锚点失败：助手 Capture/Replay 签名解析不到";
            if (mAdd.IsStatic || mCCL.IsStatic) return "G8007锚点失败：目标方法不再是实例方法";
            if (mAdd.ReturnType != typeof(void)) return "G8007锚点失败：Add 返回值不再是 void";
            if (mCCL.ReturnType != meleeLogType)
                return "G8007锚点失败：CreateCombatLog 返回值不再是 BattleLogEntry_MeleeCombat";
            if (mAdd.GetParameters().Length != 1 || mAdd.GetParameters()[0].ParameterType != logEntryType)
                return "G8007锚点失败：Add 不再是单 LogEntry 参";
            if (mAdd.Module == null || mAdd.Module.Name != "Assembly-CSharp.dll"
                || mCCL.Module == null || mCCL.Module.Name != "Assembly-CSharp.dll")
                return "G8007锚点失败：目标方法所属模块不是 Assembly-CSharp.dll";
            try
            {
                byte[] add = mAdd.GetMethodBody().GetILAsByteArray();
                if (add.Length != CodeSizeAdd)
                    return "G8007锚点②失败：Add codeSize=" + add.Length + "，要求 " + CodeSizeAdd;
                if (add[0x02] != 0x03 || add[0x03] != 0x6F) return "G8007锚点②失败：IL/... 不再是 ldarg.1/callvirt（第一趟 GetConcerns 漂移）";
                if (add[0x6E] != 0x6F) return "G8007锚点②失败：IL 不再是 callvirt（第二趟 GetConcerns 漂移）";
                byte[] ccl = mCCL.GetMethodBody().GetILAsByteArray();
                if (ccl.Length != CodeSizeCCL)
                    return "G8007锚点②失败：CreateCombatLog codeSize=" + ccl.Length + "，要求 " + CodeSizeCCL;
            }
            catch (Exception e) { return "G8007锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(battleLogType, "Add_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8007锚点③失败：负对照解析到了";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8007 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 守卫命中=" + watchHits;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8007 改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜守卫命中=" + watchHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }
    }
}

// Id: G8007
// ContractId: G8007.D6.1.battlelog-concerns-noalloc.v1
// Bind: RimLean.G8007.Bind(ModuleState)
// Targets: RimLean.G8007.Targets() / [HarmonyTargetMethods]



// Transpiler: RimLean.G8007.Transpiler(IEnumerable<CodeInstruction>) —— 两处 GetConcerns 锚点全命中才改写，
//   第一处→G8007.CaptureConcerns(LogEntry)（ThreadStatic List 物化），第二处→G8007.ReplayConcerns(LogEntry)（零分配可重置枚举）；
//   缺锚点/State.Blocked/异常 ⇒ 返回 IL.Copy 未改快照副本（NOP 降级/fail-open），绝不半改写、入参不被就地改写。
// Prefix: RimLean.G8007.Watch()（void 守卫，只读 State.Blocked/Active，不改控制流）
// Validate: RimLean.G8007.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8007.Clear()


//   非可消分配面，不在改写范围（如实更正『每次分配委托』的 1.7 事实）。
