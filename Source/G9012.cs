// ============================================================================
// G9012 · 绘制属性类型错配诊断的并发安全去重

//   ExactKey : Waylith::Waylith.Rendering.DrawPropertySpanLookup::WarnTypeMismatch(int, DrawPropertyType, DrawPropertyType)

//   频率/簇   : ERROR_ONLY / VC-W4-DRAW_PROPERTY_SPAN_LINEAR_SCAN

//





//     无日志输出、无锁直写非线程安全 HashSet（并发竞态本体）。

//   两个目标方法期望类型常量不同（TryGetColor=3、TryGetVector=2），故锚点断言只认上下文
//     序列形态，不硬编码该常量值（自校准，见 Validate 的 AnalyzeBody）。
//   同名重载面：TryGetColor 3 个、TryGetVector 4 个 ⇒ 必须按精确签名取重载，禁用按名取。
//
// ── 本模块做什么（四条件落实）────────────────────────────────────────────────
//   ① Transpiler 在两个调用方原位把 call WarnTypeMismatch 换成等签名
//      RecordTypeMismatchSafe（栈中性、搬移原 labels/blocks、零新增 Label、零控制流改动）；
//   ② 去重全收进被调函数内部：lock 守卫的 HashSet 快速门命中即返回；
//      未命中以 object 锁（非 .NET 9 的 Lock/EnterScope，宿主版本未取证，保守选 object）
//      写原 warnedMismatches 集合；_seen 达 4096 上限后仅停止增长 _seen，
//      仍在锁内写原集合（原版无上限 ⇒ 单线程可观测内容与原版逐项等价）；
//   ③ 任何异常只累加 guardedFallbacks 并吞下，绝不回落到无锁写 HashSet 的原方法，
//      也不输出任何日志（原方法本就无日志，日志等价成立）；
//   ④ Bind 时在锁内快照原集合并预同步进 _seen，中途启用不丢已有状态。
//
// ── 部分覆盖声明 ─────────────────────────────────────────────────────────────
//   本模块只消除 WarnTypeMismatch 的无锁并发写竞态与重复错配的重复哈希写入；
//   TryGetColor/TryGetVector 本身的线性扫描属独立根因，不在本模块范围，不冒领。

//   非严格等价，实现已收敛为原位同签名替换（见上）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using RimWorld;
using Verse;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9012", "绘制属性类型错配诊断的并发安全去重", 3, HostGen.V17)]
    public static class G9012
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=模块清单行号（809）；打点位置见本模块替换函数决策路径（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 808;
        public const string ContractId = "G9012.Rendering.WarnTypeMismatch.dedup.v1";
        public const string ContractDescription =
            "承载 Waylith::Waylith.Rendering.DrawPropertySpanLookup::WarnTypeMismatch(int,DrawPropertyType,DrawPropertyType)@0x060008A2 "
            + "对非线程安全 HashSet 的无锁并发写；以 Transpiler 在唯二调用方 TryGetColor@0x0600089D / TryGetVector@0x0600089E 的 IL "
            + "原位把 call WarnTypeMismatch 换成等签名 RecordTypeMismatchSafe（栈中性、不新增 Label、不改控制流）；"
            + "部分覆盖：仅消除该诊断记录的并发写竞态与重复错配重复哈希，TryGetColor/TryGetVector 本身的线性扫描不在本模块范围；"
            + "warnedMismatches 的单线程可观测内容与原版逐项等价，全程不输出日志。";

        private const int MaxSeen = 4096;

        private static MethodInfo[] targetMethods;
        private static MethodInfo warnMethod;
        private static MethodInfo safeMethod;
        private static FieldInfo warnedField;
        private static HashSet<(int, DrawPropertyType, DrawPropertyType)> origSet;
        private static bool resolved;

        private static readonly HashSet<(int, DrawPropertyType, DrawPropertyType)> seen
            = new HashSet<(int, DrawPropertyType, DrawPropertyType)>();
        private static readonly object seenLock = new object();
        private static readonly object origSetLock = new object();
        private static int seenCount;
        private static long hits;
        private static long guardedFallbacks;
        private static long patchedTargets;

        // 运行时权威 opcode 表（System.Reflection.Emit.OpCodes 反射构表，禁手搓）：
        
        // 空槽位的 Value 也是 0，与 nop 同值，故另用 filled 标记判存在（见 AnalyzeBody）。
        private static OpCode[] opOneByte;
        private static bool[] opOneFilled;
        private static OpCode[] opTwoByte;
        private static bool[] opTwoFilled;
        private static bool opcodeTableBuilt;
        private static bool opcodeTableOk;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type host = typeof(DrawPropertySpanLookup);
            // 条件①：按精确签名取重载——同名方法当前有多个（Color 3 个 / Vector 4 个），
            // 按名 GetMethod 会取错重载；签名即 (ReadOnlySpan<DrawProperty>, int, ref Vector4)。
            Type[] sig =
            {
                typeof(ReadOnlySpan<DrawProperty>),
                typeof(int),
                typeof(System.Numerics.Vector4).MakeByRefType()
            };
            const BindingFlags F = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo a = host.GetMethod("TryGetColor", F, null, sig, null);
            MethodInfo b = host.GetMethod("TryGetVector", F, null, sig, null);
            targetMethods = (a != null && b != null) ? new[] { a, b } : new MethodInfo[0];
            warnMethod = host.GetMethod("WarnTypeMismatch", F, null,
                new[] { typeof(int), typeof(DrawPropertyType), typeof(DrawPropertyType) }, null);
            warnedField = host.GetField("warnedMismatches", F);
            safeMethod = typeof(G9012).GetMethod(nameof(RecordTypeMismatchSafe), F);
            BuildOpcodeTable();
        }

        public static void Bind(ModuleState s)
        {
            State = s;
            Resolve();
            SyncOriginalSet();
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (targetMethods == null || targetMethods.Length == 0) return new MethodBase[0];
            return targetMethods;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9012 仅支持 RimWorld 1.7";
            
            // 自证不过则整个 IL 走步不可信 ⇒ fail-closed，不许继续锚点判定。
            if (!opcodeTableOk) return "G9012 opcode 权威表自证失败，IL 解码不可信";
            if (targetMethods == null || targetMethods.Length != 2) return "G9012 目标方法缺失（须按精确签名命中两个重载）";
            if (warnMethod == null || !warnMethod.IsStatic) return "G9012 WarnTypeMismatch 解析失败或极性异常";
            if (warnedField == null || !warnedField.IsStatic) return "G9012 warnedMismatches 字段缺失或非静态";
            if (safeMethod == null || !safeMethod.IsStatic) return "G9012 RecordTypeMismatchSafe 缺失";
            if (safeMethod.ReturnType != typeof(void)) return "G9012 RecordTypeMismatchSafe 返回值异常（须与叶子同签名 void）";
            ParameterInfo[] wp = warnMethod.GetParameters();
            ParameterInfo[] sp = safeMethod.GetParameters();
            if (wp.Length != sp.Length) return "G9012 替换函数形参数量与叶子不一致";
            for (int i = 0; i < wp.Length; i++)
            {
                if (wp[i].ParameterType != sp[i].ParameterType)
                    return "G9012 替换函数形参类型与叶子不一致（同签名替换前提不成立）";
            }
            MethodInfo tr = typeof(G9012).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>)) return "G9012 Transpiler 签名异常";
            ParameterInfo[] tp = tr.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>)) return "G9012 Transpiler 形参异常";

            for (int t = 0; t < targetMethods.Length; t++)
            {
                MethodInfo m = targetMethods[t];
                if (m == null || !m.IsStatic) return "G9012 目标方法非静态：" + (m == null ? "null" : m.Name);
                bool seqOk;
                string err = AnalyzeBody(m, out seqOk);
                if (err != null) return err;
                if (!seqOk) return "G9012 锚点上下文序列不符（疑似宿主结构漂移）：" + m.Name;
            }
            return null;
        }

        // ── opcode 权威表构建与宽度自证 ─────────────────────────────────────────
        // 表由运行时 OpCodes 枚举反射构表（取枚举值而非名字符串，避免数值强转错位）；
        
        // 宽度按 ECMA：InlineR=8、ShortInlineR=4（注意与某些模块写反的版本区分），
        

        private static void BuildOpcodeTable()
        {
            if (opcodeTableBuilt) return;
            opcodeTableBuilt = true;
            opOneByte = new OpCode[256];
            opOneFilled = new bool[256];
            opTwoByte = new OpCode[256];
            opTwoFilled = new bool[256];
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                int v = op.Value;
                if (v >= 0 && v < 256)
                {
                    opOneByte[v] = op;
                    opOneFilled[v] = true;
                }
                else if ((v & 0xFF00) == 0xFE00)
                {
                    int idx = v & 0xFF;
                    opTwoByte[idx] = op;
                    opTwoFilled[idx] = true;
                }
            }
            opcodeTableOk = OpcodeTableSelfCheck();
        }

        private static bool OpcodeTableSelfCheck()
        {
            byte[] probe = BitConverter.GetBytes(3);
            int nopKey = OpCodes.Nop.Value & 0xFF;
            int callKey = OpCodes.Call.Value & 0xFF;
            int ldarg0Key = OpCodes.Ldarg_0.Value & 0xFF;
            int ldargSKey = OpCodes.Ldarg_S.Value & 0xFF;
            int ceqKey = OpCodes.Ceq.Value & 0xFF;
            if (!opOneFilled[nopKey] || opOneByte[nopKey].Value != OpCodes.Nop.Value) return false;
            if (!opOneFilled[callKey] || opOneByte[callKey].Value != OpCodes.Call.Value) return false;
            if (!opOneFilled[ldarg0Key] || opOneByte[ldarg0Key].Value != OpCodes.Ldarg_0.Value) return false;
            
            if (!opOneFilled[ldargSKey] || opOneByte[ldargSKey].Value != OpCodes.Ldarg_S.Value) return false;
            if (!opTwoFilled[ceqKey] || opTwoByte[ceqKey].Value != OpCodes.Ceq.Value) return false;
            if (OperandSizeFor(OperandType.InlineNone, probe, 0) != 0) return false;
            if (OperandSizeFor(OperandType.InlineMethod, probe, 0) != 4) return false;
            if (OperandSizeFor(OperandType.ShortInlineVar, probe, 0) != 1) return false;
            if (OperandSizeFor(OperandType.InlineR, probe, 0) != 8) return false;
            if (OperandSizeFor(OperandType.ShortInlineR, probe, 0) != 4) return false;
            if (OperandSizeFor(OperandType.InlineI8, probe, 0) != 8) return false;
            if (OperandSizeFor(OperandType.InlineSwitch, probe, 0) != 16) return false;
            for (int i = 0; i < 256; i++)
            {
                if (opOneFilled[i] && (opOneByte[i].Value & 0xFF) != i) return false;
                if (opTwoFilled[i] && (opTwoByte[i].Value & 0xFF) != i) return false;
            }
            return true;
        }

        private static int OperandSizeFor(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI: return 4;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineR: return 8;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0) return -1;
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        private static bool SameMethod(MethodBase x, MethodBase y)
        {
            if (x == null || y == null) return false;
            try
            {
                return x.MetadataToken == y.MetadataToken && x.Module == y.Module;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9012", e);
                return false;
            }
        }

        private static bool IsLdcI4(OpCode op)
        {
            int v = op.Value;
            return v == OpCodes.Ldc_I4_0.Value || v == OpCodes.Ldc_I4_1.Value || v == OpCodes.Ldc_I4_2.Value
                || v == OpCodes.Ldc_I4_3.Value || v == OpCodes.Ldc_I4_4.Value || v == OpCodes.Ldc_I4_5.Value
                || v == OpCodes.Ldc_I4_6.Value || v == OpCodes.Ldc_I4_7.Value || v == OpCodes.Ldc_I4_8.Value
                || v == OpCodes.Ldc_I4.Value;
        }

        // 自校准锚点分析：逐指令走完方法体（走步守恒到 IL 末尾），数对 warn 的 call。
        // 为什么叠加相邻序列窄判别：仅 token 单成分匹配在宿主重构后可能命中同名调用，故再核对上下文序列。
        
        
        
        // 不断言其值——期望值从方法体自身形态推导，不硬编码历史计数/常量。
        // 返回 null 表示结构成立（序列是否成立由 seqOk 给出）；返回错误串表示 fail-closed。
        private static string AnalyzeBody(MethodInfo m, out bool seqOk)
        {
            seqOk = false;
            MethodBody body = m.GetMethodBody();
            if (body == null) return "G9012 无法读取目标方法体：" + m.Name;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9012 无法读取目标方法体：" + m.Name;
            // 目标方法下限门槛（非历史精确值）：目标方法须是容纳循环与双分支的调用方方法体，
            // 20B 量级的叶子不在此列；与下方 match==1 及序列共同构成结构等价判定。
            if (il.Length < 64) return "G9012 目标方法体过小，疑似叶子或已改写：" + m.Name + " codeSize=" + il.Length;

            List<OpCode> ops = new List<OpCode>();
            List<int> toks = new List<int>();
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                byte b = il[pos++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) return "G9012 IL 双字节操作码截断 @" + start + "：" + m.Name;
                    byte b2 = il[pos++];
                    if (!opTwoFilled[b2]) return "G9012 IL 未知双字节操作码 0xFE" + b2.ToString("X2") + " @" + start + "：" + m.Name;
                    op = opTwoByte[b2];
                }
                else
                {
                    if (!opOneFilled[b]) return "G9012 IL 未知操作码 0x" + b.ToString("X2") + " @" + start + "：" + m.Name;
                    op = opOneByte[b];
                }
                int size = OperandSizeFor(op.OperandType, il, pos);
                if (size < 0 || pos + size > il.Length) return "G9012 IL 操作数越界 @" + start + "：" + m.Name;
                int tok = 0;
                if (size == 4 && op.OperandType == OperandType.InlineMethod)
                    tok = BitConverter.ToInt32(il, pos);
                ops.Add(op);
                toks.Add(tok);
                pos += size;
                if (pos <= start) return "G9012 IL 走步不前进 @" + start + "：" + m.Name;
            }
            if (pos != il.Length) return "G9012 IL 走步未守恒：" + m.Name;

            int match = 0;
            int at = -1;
            for (int i = 0; i < ops.Count; i++)
            {
                int v = ops[i].Value;
                if ((v == OpCodes.Call.Value || v == OpCodes.Callvirt.Value) && toks[i] != 0)
                {
                    MethodBase callee = null;
                    try { callee = m.Module.ResolveMethod(toks[i]); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9012", e); callee = null; }
                    if (SameMethod(callee, warnMethod))
                    {
                        match++;
                        at = i;
                    }
                }
            }
            if (match != 1 || at < 0) return "G9012 锚点不唯一：" + m.Name + " match=" + match;

            if (at < 4 || at + 4 >= ops.Count) return null;
            bool s = true;
            s = s && ops[at - 4].Value == OpCodes.Ldarg_1.Value;
            s = s && IsLdcI4(ops[at - 3]);
            s = s && ops[at - 2].Value == OpCodes.Ldloc_1.Value;
            int pv = ops[at - 1].Value;
            s = s && (pv == OpCodes.Call.Value || pv == OpCodes.Callvirt.Value);
            if (s)
            {
                MethodBase prev = null;
                try { prev = toks[at - 1] != 0 ? m.Module.ResolveMethod(toks[at - 1]) : null; }
                catch (Exception e) { Probe.ReportException(Slot, "G9012", e); prev = null; }
                s = s && prev != null && prev.Name == "get_Type";
            }
            s = s && ops[at + 1].Value == OpCodes.Ldloc_0.Value;
            s = s && IsLdcI4(ops[at + 2]) && ops[at + 2].Value == OpCodes.Ldc_I4_1.Value;
            s = s && ops[at + 3].Value == OpCodes.Sub.Value;
            s = s && ops[at + 4].Value == OpCodes.Stloc_0.Value;
            seqOk = s;
            return null;
        }

        // 无 Label 新增：原位同签名 call 替换，栈中性、控制流一字不动（条件①）。
        // 映射到两个精确签名目标（条件②）经 Install(Harmony) 安装，禁用按名挂载。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = instructions as List<CodeInstruction>;
            try
            {
                if (list == null) list = new List<CodeInstruction>(instructions);
                MethodInfo warn = warnMethod;
                MethodInfo safe = safeMethod;
                if (warn == null || safe == null) { Interlocked.Increment(ref guardedFallbacks); return list; }
                int at = -1;
                int match = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                        && ci.operand is MethodInfo mi && SameMethod(mi, warn))
                    {
                        match++;
                        at = i;
                    }
                }
                if (match != 1 || at < 0) { Interlocked.Increment(ref guardedFallbacks); return list; }
                CodeInstruction orig = list[at];
                CodeInstruction repl = new CodeInstruction(OpCodes.Call, safe);
                repl.labels.AddRange(orig.labels);
                repl.blocks.AddRange(orig.blocks);
                list[at] = repl;
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9012", e);
                Interlocked.Increment(ref guardedFallbacks);
                return list ?? instructions;
            }
        }

        // 与叶子同签名的替换函数。public 是刻意的：注入的 IL call 位于宿主程序集
        // 方法体内，跨程序集调用非公开方法存在 MethodAccessException 风险；
        // 公开静态同签名方法是零语义代价的保守选择。
        public static void RecordTypeMismatchSafe(int propertyId, DrawPropertyType expected, DrawPropertyType actual)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                var key = (propertyId, expected, actual);
                bool seenAlready; lock (seenLock) { seenAlready = seen.Contains(key); }
                if (seenAlready) { Interlocked.Increment(ref hits); if (meter) ModuleProbe.Hit(Slot); return; }
                HashSet<(int, DrawPropertyType, DrawPropertyType)> set = origSet;
                if (set == null) { Interlocked.Increment(ref guardedFallbacks); if (meter) ModuleProbe.Miss(Slot); return; }
                bool added = false;
                if (Volatile.Read(ref seenCount) < MaxSeen) { lock (seenLock) { if (Volatile.Read(ref seenCount) < MaxSeen) added = seen.Add(key); } }
                if (added)
                {
                    Interlocked.Increment(ref seenCount);
                    lock (origSetLock) { set.Add(key); }
                    if (meter) ModuleProbe.Hit(Slot);
                    return;
                }
                lock (origSetLock) { set.Add(key); }
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9012", e);
                Interlocked.Increment(ref guardedFallbacks);
            }
        }

        private static void SyncOriginalSet()
        {
            try
            {
                if (warnedField == null) { Interlocked.Increment(ref guardedFallbacks); return; }
                HashSet<(int, DrawPropertyType, DrawPropertyType)> set =
                    warnedField.GetValue(null) as HashSet<(int, DrawPropertyType, DrawPropertyType)>;
                if (set == null) { Interlocked.Increment(ref guardedFallbacks); return; }
                origSet = set;
                List<(int, DrawPropertyType, DrawPropertyType)> snapshot;
                lock (origSetLock)
                {
                    snapshot = new List<(int, DrawPropertyType, DrawPropertyType)>(set);
                }
                for (int i = 0; i < snapshot.Count; i++)
                {
                    if (Volatile.Read(ref seenCount) >= MaxSeen) break;
                    bool restored = false; lock (seenLock) { if (seenCount < MaxSeen) restored = seen.Add(snapshot[i]); }
                    if (restored) Interlocked.Increment(ref seenCount);
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9012", e); Interlocked.Increment(ref guardedFallbacks); }
        }

        // 安装形态：自带 Install(Harmony)（条件②），精确 MethodInfo 两个目标；
        // 类上不写按名 HarmonyPatch 特性（同名多重载会误挂）。
        public static void Install(Harmony harmony)
        {
            try
            {
                MethodBase[] ts = Targets();
                MethodInfo tr = typeof(G9012).GetMethod(nameof(Transpiler),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (harmony == null || tr == null || ts.Length == 0) { Interlocked.Increment(ref guardedFallbacks); return; }
                for (int i = 0; i < ts.Length; i++)
                {
                    harmony.Patch(ts[i], transpiler: new HarmonyMethod(tr));
                    patchedTargets++;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9012", e); Interlocked.Increment(ref guardedFallbacks); }
        }

        public static string Report()
        {
            return "G9012 hits=" + hits + " recorded=" + seenCount
                 + " patched=" + patchedTargets + " fallbacks=" + guardedFallbacks;
        }
    }
}
