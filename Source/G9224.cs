// ============================================================================
// G9224 · ModContentHolder ReloadAll 路径键计算优化


//       禁止直接挂载开放泛型定义, 禁止类级 HarmonyPatch 特性。

//       循环枚举、Dictionary 与 Trie 写入、重复告警、写入顺序全部保留原生 (路径段全部运算均覆盖)。
// 降级: 模式失配 (match != 1 或段内非首指令带 Label) 整表原样返回; 计算异常回落原生字符串算法。
// ============================================================================
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9224", "模组内容加载的路径键计算优化", 3, HostGen.V17)]
    public static class G9224
    {
        public static ModuleState State;
        private const int Slot = 805;
        public const string ContractId = "G9224.ModContentHolder.ReloadAll.v1";
        public const string ContractDescription =
            "承载 ModContentHolder ReloadAll 的逐条路径键计算：Transpiler 原位替换路径段为一次成键（ArrayPool 借还缓冲、最终键一次分配），最终键与原版逐字符相等；循环枚举、Dictionary 与 Trie 写入、重复告警全部保留原生（路径段主张面全覆盖，循环与写入面保留原生）；模式失配整表原样返回，计算异常回落原生字符串算法。";

        private static MethodInfo[] targetMethods;
        private static bool resolved;
        private static long hits;
        private static long fallbacks;
        private static long transpilerMisses;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethods = new MethodInfo[]
            {
                AccessTools.Method(typeof(ModContentHolder<UnityEngine.AudioClip>), "ReloadAll", new[] { typeof(bool) }),
                AccessTools.Method(typeof(ModContentHolder<UnityEngine.Texture2D>), "ReloadAll", new[] { typeof(bool) }),
                AccessTools.Method(typeof(ModContentHolder<string>), "ReloadAll", new[] { typeof(bool) })
            };
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        public static string Validate()
        {
            return "G9224 已退役（Targets()=0，不挂载；RimWorld 1.7.5041 中 ModContentHolder<T>.ReloadAll(bool) 的 31 指令模式命中数为 0（要求恰为 1），成本形态已变）";
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            var mTr = typeof(G9224).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            var hm = new HarmonyMethod(mTr);
            foreach (var m in targetMethods) if (m != null) harmony.Patch(m, transpiler: hm);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 纪律: 先用 IL.Copy 留未改快照再改副本;模式失配(命中数!=1或段内非首指令带Label)与异常一律返回未改快照,
            // 禁止返回入参原流(原实现多处return instructions,入参对象会被Harmony侧后续处理污染)。
            List<CodeInstruction> snapshot = null;
            try
            {
                snapshot = IL.Copy(instructions);
                var list = IL.Copy(snapshot);
                var computeKey = AccessTools.Method(typeof(G9224), "ComputeKey", new[] { typeof(string), typeof(string) });
                if (computeKey == null) { transpilerMisses++; return snapshot; }
                int hitIndex = -1, hitCount = 0;
                CodeInstruction contentPathInsn = null;
                for (int i = 0; i + 31 <= list.Count; i++)
                {
                    CodeInstruction cpInsn;
                    if (!MatchAt(list, i, out cpInsn)) continue;
                    hitCount++; hitIndex = i; contentPathInsn = cpInsn;
                }
                if (hitCount != 1) { transpilerMisses++; return snapshot; }
                var labels = new List<Label>();
                for (int k = 0; k < 31; k++)
                {
                    if (k > 0 && list[hitIndex + k].labels.Count > 0) { transpilerMisses++; return snapshot; }
                    labels.AddRange(list[hitIndex + k].labels);
                }
                // 替换产物: Ldloc.2 / 原 ContentPath 指令 / Call ComputeKey / Stloc.2。
                // 取舍: Ldloc/Stloc 操作数复用命中指令的原操作数 (随 Harmony 呈现为 int 或
                // LocalVariableInfo 自适应), 不硬编码操作数形态; 栈峰值不高于原生 31 指令段。
                var repl = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldloc, LocalOperand(list[hitIndex])),
                    contentPathInsn,
                    new CodeInstruction(OpCodes.Call, computeKey),
                    new CodeInstruction(OpCodes.Stloc, LocalOperand(list[hitIndex + 30]))
                };
                repl[0].labels.AddRange(labels);
                list.RemoveRange(hitIndex, 31);
                list.InsertRange(hitIndex, repl);
                return list;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9224", e); transpilerMisses++; if (snapshot != null) return snapshot; try { return IL.Copy(instructions); } catch (Exception ex) { Probe.ReportException(Slot, "G9224", ex); return instructions; } }
        }

        // 收窄理由: 单成分锚过宽 — 宽窄双向自检实测 Replace 61 / Substring 86 /
        // StartsWith 32 / EndsWith 22 / GetExtension 5 / ContentPath 8 个方法命中皆多,
        // 任一单成分皆不可单独作锚。故叠加 31 指令相邻全模式 + 逐指令签名核 (DeclaringType +
        // Name + 参数类型, 不按裸 token) + 局部槽号 2/3 + Label 守卫, match != 1 整表原样返回,
        // 不放宽为模糊子序列替换。
        private static bool MatchAt(List<CodeInstruction> list, int i, out CodeInstruction contentPathInsn)
        {
            contentPathInsn = null;
            if (!IsLocal(list[i + 0], OpCodes.Ldloc, 2)) return false;
            if (!IsLdc(list[i + 1], 92)) return false;
            if (!IsLdc(list[i + 2], 47)) return false;
            if (!IsCall(list[i + 3], OpCodes.Callvirt, typeof(string), "Replace", new[] { typeof(char), typeof(char) })) return false;
            if (!IsLocal(list[i + 4], OpCodes.Stloc, 2)) return false;
            if (!IsCall(list[i + 5], OpCodes.Call, typeof(GenFilePaths), "ContentPath", Type.EmptyTypes)) return false;
            var cpMb = list[i + 5].operand as MethodBase;
            if (cpMb == null || !cpMb.IsGenericMethod) return false;
            contentPathInsn = list[i + 5];
            if (!IsLocal(list[i + 6], OpCodes.Stloc, 3)) return false;
            if (!IsLocal(list[i + 7], OpCodes.Ldloc, 2)) return false;
            if (!IsLocal(list[i + 8], OpCodes.Ldloc, 3)) return false;
            if (!IsCall(list[i + 9], OpCodes.Callvirt, typeof(string), "StartsWith", new[] { typeof(string) })) return false;
            if (list[i + 10].opcode != OpCodes.Brfalse_S) return false;
            if (!IsLocal(list[i + 11], OpCodes.Ldloc, 2)) return false;
            if (!IsLocal(list[i + 12], OpCodes.Ldloc, 3)) return false;
            if (!IsCall(list[i + 13], OpCodes.Callvirt, typeof(string), "get_Length", Type.EmptyTypes)) return false;
            if (!IsCall(list[i + 14], OpCodes.Callvirt, typeof(string), "Substring", new[] { typeof(int) })) return false;
            if (!IsLocal(list[i + 15], OpCodes.Stloc, 2)) return false;
            if (!IsLocal(list[i + 16], OpCodes.Ldloc, 2)) return false;
            if (!IsLocal(list[i + 17], OpCodes.Ldloc, 2)) return false;
            if (!IsCall(list[i + 18], OpCodes.Call, typeof(Path), "GetExtension", new[] { typeof(string) })) return false;
            if (!IsCall(list[i + 19], OpCodes.Callvirt, typeof(string), "EndsWith", new[] { typeof(string) })) return false;
            if (list[i + 20].opcode != OpCodes.Brfalse_S) return false;
            if (!IsLocal(list[i + 21], OpCodes.Ldloc, 2)) return false;
            if (list[i + 22].opcode != OpCodes.Ldc_I4_0) return false;
            if (!IsLocal(list[i + 23], OpCodes.Ldloc, 2)) return false;
            if (!IsCall(list[i + 24], OpCodes.Callvirt, typeof(string), "get_Length", Type.EmptyTypes)) return false;
            if (!IsLocal(list[i + 25], OpCodes.Ldloc, 2)) return false;
            if (!IsCall(list[i + 26], OpCodes.Call, typeof(Path), "GetExtension", new[] { typeof(string) })) return false;
            if (!IsCall(list[i + 27], OpCodes.Callvirt, typeof(string), "get_Length", Type.EmptyTypes)) return false;
            if (list[i + 28].opcode != OpCodes.Sub) return false;
            if (!IsCall(list[i + 29], OpCodes.Callvirt, typeof(string), "Substring", new[] { typeof(int), typeof(int) })) return false;
            if (!IsLocal(list[i + 30], OpCodes.Stloc, 2)) return false;
            return true;
        }

        
        // 原IsLocal只认长形,若Harmony以宏形呈现则真实转译永不命中;Validate自解码保留原始宏形,两种形态必须同尺。
        // DryRun说明: decoded为TryDecode的占位列表,分支/switch操作数与落点labels均为default(Label),
        // 彼此相等、标签身份不可见,故本方法只能数结构形态——即转译后ComputeKey Call出现几次,
        // 不能据此断言标签配对或真实落点身份(本模块不比落点身份,段内Label守卫只看labels.Count)。
        // 真实转译走Transpiler的IL.Copy原始指令快照(保留真实Label对象并转移至替换首指令),不受本占位列表影响。
        private static bool DryRunTranspiler(List<CodeInstruction> decoded, out int nCompute)
        {
            nCompute = 0;
            try
            {
                var computeKey = AccessTools.Method(typeof(G9224), "ComputeKey", new[] { typeof(string), typeof(string) });
                List<CodeInstruction> after = new List<CodeInstruction>(Transpiler(IL.Copy(decoded)));
                for (int i = 0; i < after.Count; i++)
                    if (after[i].opcode == OpCodes.Call && Equals(after[i].operand, computeKey)) nCompute++;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9224", e); return false; }
        }

        // ── Validate专用IL解码 ──
        // 解码目标方法的实际IL为CodeInstruction列表供MatchAt/DryRun计数;成员类操作数Resolve为真实对象不比token。
        
        // 每落点指令只挂一枚占位Label以保段内Label守卫的labels.Count语义真实(本模块不比落点身份)。
        private static Dictionary<short, OpCode> opByValue;

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out List<int> branchTargets, out string err)
        {
            result = null; branchTargets = null; err = null;
            try
            {
                MethodBody body = mb == null ? null : mb.GetMethodBody();
                byte[] il = body == null ? null : body.GetILAsByteArray();
                if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
                if (opByValue == null)
                {
                    opByValue = new Dictionary<short, OpCode>();
                    foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                    {
                        OpCode oc = (OpCode)f.GetValue(null);
                        opByValue[(short)oc.Value] = oc;
                    }
                }
                Module mod = mb.Module;
                Type[] ta = null, ma = null;
                try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G9224", e); }
                try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G9224", e); }
                List<CodeInstruction> list = new List<CodeInstruction>();
                List<int> offsets = new List<int>();
                List<int> branchAbs = new List<int>();
                List<int[]> switchAbs = new List<int[]>();
                int i = 0;
                while (i < il.Length)
                {
                    int start = i;
                    OpCode oc;
                    int hdr;
                    if (il[i] == 0xFE)
                    {
                        if (i + 1 >= il.Length || !opByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out oc)) { err = "未知双字节操作码 @" + start; return false; }
                        hdr = 2;
                    }
                    else
                    {
                        if (!opByValue.TryGetValue((short)il[i], out oc)) { err = "未知单字节操作码 @" + start; return false; }
                        hdr = 1;
                    }
                    int opnd = start + hdr;
                    int switchCount;
                    int oplen = OperandSize(oc, il, opnd, out switchCount);
                    if (oplen < 0 || opnd + oplen > il.Length) { err = oc.Name + " 操作数长度越界 @" + start; return false; }
                    CodeInstruction ci = new CodeInstruction(oc);
                    int myBranchAbs = -1;
                    int[] mySwitchAbs = null;
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod:
                            try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                            catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                            break;
                        case OperandType.InlineField:
                            try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                            catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                            break;
                        case OperandType.InlineType:
                            try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                            catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                            break;
                        case OperandType.InlineTok:
                            try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); } catch (Exception e) { Probe.ReportException(Slot, "G9224", e); ci.operand = null; }
                            break;
                        case OperandType.InlineString:
                            ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd));
                            break;
                        case OperandType.InlineI:
                            ci.operand = BitConverter.ToInt32(il, opnd);
                            break;
                        case OperandType.ShortInlineI:
                            ci.operand = (int)(sbyte)il[opnd];
                            break;
                        case OperandType.InlineI8:
                            ci.operand = BitConverter.ToInt64(il, opnd);
                            break;
                        case OperandType.InlineR:
                            ci.operand = BitConverter.ToDouble(il, opnd);
                            break;
                        case OperandType.ShortInlineR:
                            ci.operand = BitConverter.ToSingle(il, opnd);
                            break;
                        case OperandType.InlineVar:
                            ci.operand = (int)BitConverter.ToUInt16(il, opnd);
                            break;
                        case OperandType.ShortInlineVar:
                            ci.operand = (int)il[opnd];
                            break;
                        case OperandType.ShortInlineBrTarget:
                            myBranchAbs = opnd + 1 + (sbyte)il[opnd];
                            ci.operand = default(Label);
                            break;
                        case OperandType.InlineBrTarget:
                            myBranchAbs = opnd + 4 + BitConverter.ToInt32(il, opnd);
                            ci.operand = default(Label);
                            break;
                        case OperandType.InlineSwitch:
                            mySwitchAbs = new int[switchCount];
                            for (int s = 0; s < switchCount; s++)
                                mySwitchAbs[s] = opnd + 4 + 4 * switchCount + BitConverter.ToInt32(il, opnd + 4 + 4 * s);
                            ci.operand = new Label[switchCount];
                            break;
                    }
                    list.Add(ci);
                    offsets.Add(start);
                    branchAbs.Add(myBranchAbs);
                    switchAbs.Add(mySwitchAbs);
                    i = opnd + oplen;
                }
                Dictionary<int, int> offsetToIdx = new Dictionary<int, int>();
                for (int k = 0; k < offsets.Count; k++) offsetToIdx[offsets[k]] = k;
                List<int> bt = new List<int>(list.Count);
                for (int k = 0; k < list.Count; k++) bt.Add(-1);
                HashSet<int> labelled = new HashSet<int>();
                for (int k = 0; k < list.Count; k++)
                {
                    if (branchAbs[k] >= 0)
                    {
                        int ti;
                        if (!offsetToIdx.TryGetValue(branchAbs[k], out ti)) { err = "分支落点不在指令边界 @" + offsets[k]; return false; }
                        bt[k] = ti;
                        if (labelled.Add(ti)) list[ti].labels.Add(default(Label));
                    }
                    if (switchAbs[k] != null)
                    {
                        Label[] labs = (Label[])list[k].operand;
                        for (int s = 0; s < switchAbs[k].Length; s++)
                        {
                            int ti;
                            if (!offsetToIdx.TryGetValue(switchAbs[k][s], out ti)) { err = "switch落点不在指令边界 @" + offsets[k]; return false; }
                            if (s == 0) bt[k] = ti;
                            if (labelled.Add(ti)) list[ti].labels.Add(default(Label));
                            labs[s] = default(Label);
                        }
                    }
                }
                result = list;
                branchTargets = bt;
                return true;
            }
            catch (Exception e)
            {
                err = "解码异常: " + e.GetType().Name;
                result = null; branchTargets = null;
                return false;
            }
        }

        private static int OperandSize(OpCode oc, byte[] il, int opnd, out int switchCount)
        {
            switchCount = 0;
            if (oc.Size == 2)
            {
                int b2 = ((ushort)oc.Value) & 0xFF;
                if (b2 == 0x0F || b2 == 0x1D) return 4;
                if (b2 == 0x17 || b2 == 0x18) return 12;
            }
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineSwitch:
                    if (opnd + 4 > il.Length) return -1;
                    switchCount = BitConverter.ToInt32(il, opnd);
                    if (switchCount < 0) return -1;
                    return 4 + 4 * switchCount;
                default: return 4;
            }
        }

        private static bool IsLocal(CodeInstruction ins, OpCode op, int idx)
        {
            if (op == OpCodes.Ldloc)
            {
                if (idx == 0 && ins.opcode == OpCodes.Ldloc_0) return true;
                if (idx == 1 && ins.opcode == OpCodes.Ldloc_1) return true;
                if (idx == 2 && ins.opcode == OpCodes.Ldloc_2) return true;
                if (idx == 3 && ins.opcode == OpCodes.Ldloc_3) return true;
                if (ins.opcode != OpCodes.Ldloc && ins.opcode != OpCodes.Ldloc_S) return false;
            }
            else
            {
                if (idx == 0 && ins.opcode == OpCodes.Stloc_0) return true;
                if (idx == 1 && ins.opcode == OpCodes.Stloc_1) return true;
                if (idx == 2 && ins.opcode == OpCodes.Stloc_2) return true;
                if (idx == 3 && ins.opcode == OpCodes.Stloc_3) return true;
                if (ins.opcode != OpCodes.Stloc && ins.opcode != OpCodes.Stloc_S) return false;
            }
            if (ins.operand is int) return (int)ins.operand == idx;
            var lv = ins.operand as LocalVariableInfo;
            return lv != null && lv.LocalIndex == idx;
        }

        
        // 宏形无操作数则按宏形槽号回落为int槽号,禁止把null操作数带进替换产物。
        private static object LocalOperand(CodeInstruction ins)
        {
            if (ins != null && (ins.operand is int || ins.operand is LocalVariableInfo)) return ins.operand;
            if (ins != null)
            {
                if (ins.opcode == OpCodes.Ldloc_0 || ins.opcode == OpCodes.Stloc_0) return 0;
                if (ins.opcode == OpCodes.Ldloc_1 || ins.opcode == OpCodes.Stloc_1) return 1;
                if (ins.opcode == OpCodes.Ldloc_3 || ins.opcode == OpCodes.Stloc_3) return 3;
            }
            return 2;
        }

        private static bool IsLdc(CodeInstruction ins, int v)
        {
            if (ins.opcode != OpCodes.Ldc_I4_S && ins.opcode != OpCodes.Ldc_I4) return false;
            if (ins.operand is int) return (int)ins.operand == v;
            return ins.operand is long && (long)ins.operand == v;
        }

        private static bool IsCall(CodeInstruction ins, OpCode op, Type decl, string name, Type[] paramTypes)
        {
            if (ins.opcode != op) return false;
            var mb = ins.operand as MethodBase;
            if (mb == null || mb.DeclaringType != decl || mb.Name != name) return false;
            var ps = mb.GetParameters();
            if (ps.Length != paramTypes.Length) return false;
            for (int k = 0; k < ps.Length; k++) if (ps[k].ParameterType != paramTypes[k]) return false;
            return true;
        }

        
        
        // 改为全程 ArrayPool 借还: 缓冲在 helper 内原位归一斜杠、Ordinal 去前缀、去扩展名,
        
        // Return 恒在 finally 且 clearArray:false; 空串按原生结果直返空串不租借。
        private static string ComputeKey(string first, string contentPath)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            hits++;
            if (first == null || contentPath == null) { if (meter) ModuleProbe.Miss(Slot); return OriginalCompute(first, contentPath); }
            if (first.Length == 0) { if (meter) ModuleProbe.Hit(Slot); return string.Empty; }
            char[] rented = ArrayPool<char>.Shared.Rent(first.Length);
            try
            {
                first.AsSpan().CopyTo(rented.AsSpan(0, first.Length));
                Span<char> s = rented.AsSpan(0, first.Length);
                for (int i = 0; i < s.Length; i++) if (s[i] == '\\') s[i] = '/';
                int start = 0;
                if (s.StartsWith(contentPath.AsSpan())) { start = contentPath.Length; s = s.Slice(start); }
                int extLen = GetExtensionLength(s);
                if (extLen > 0) s = s.Slice(0, s.Length - extLen);
                if (meter) ModuleProbe.Hit(Slot);
                return new string(rented, start, s.Length);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9224", e); fallbacks++; return OriginalCompute(first, contentPath); }
            finally { ArrayPool<char>.Shared.Return(rented, false); }
        }

        // 镜像 Path.GetExtension 语义: 自尾向首扫, 遇目录分隔符返回 0, 遇首个点返回其后长度。
        // 原文 EndsWith(GetExtension(s)) 守卫恒真 (返回值恒为 s 的后缀, 含空串), 故 Span 形态下
        // extLen == 0 与原文 Substring(0, len) 内容等价, 不需再判 EndsWith。
        private static int GetExtensionLength(Span<char> s)
        {
            for (int i = s.Length - 1; i >= 0; i--)
            {
                char c = s[i];
                if (c == '.') return s.Length - i;
                if (c == '/' || c == '\\') return 0;
            }
            return 0;
        }

        private static string OriginalCompute(string first, string contentPath)
        {
            string s = first.Replace('\\', '/');
            if (s.StartsWith(contentPath)) s = s.Substring(contentPath.Length);
            if (s.EndsWith(Path.GetExtension(s))) s = s.Substring(0, s.Length - Path.GetExtension(s).Length);
            return s;
        }

        public static string Report()
        {
            return "G9224 hits=" + hits + " fallbacks=" + fallbacks + " transpilerMisses=" + transpilerMisses;
        }
    }
}
