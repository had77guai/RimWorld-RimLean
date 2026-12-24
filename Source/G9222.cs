using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9222", "冷启动时未启用深剖析则跳过模组内容标签构建", 3, HostGen.V17)]
    [HarmonyPatch(typeof(LoadedModManager), "LoadModContent", new Type[] { typeof(bool) })]
    public static class G9222
    {
        public static ModuleState State;
        private const int Slot = 857;
        public const string ContractId = "G9222.LoadedModManager.LoadModContent.v1";
        public const string ContractDescription =
            "承载 Verse.LoadedModManager.LoadModContent(bool)@0x0600191D 内两段字符串拼接指令：" +
            "label 段(偏移..78)与 catch 段(偏移123..152)原地替换为助手调用，不触碰 ExecuteWhenFinished、" +
            "DeepProfiler.Start/End、Log.Error 调用与异常处理区；深剖析门控关时标签助手短路返回空串，语义与原版逐项等价。";

        private static MethodInfo targetMethod;
        private static MethodInfo buildLabelMethod;
        private static MethodInfo buildErrorMethod;
        private static bool resolved;

        private static long labelCalls;
        private static long labelSkips;
        private static long errorCalls;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(LoadedModManager), "LoadModContent", new Type[] { typeof(bool) });
            buildLabelMethod = AccessTools.Method(typeof(G9222), "BuildLabel", new Type[] { typeof(ModContentPack) });
            buildErrorMethod = AccessTools.Method(typeof(G9222), "BuildError", new Type[] { typeof(ModContentPack), typeof(Exception) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9222 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9222 目标方法缺失: Verse.LoadedModManager.LoadModContent(bool)";
            if (!targetMethod.IsStatic)
                return "G9222 目标方法静态性漂移(实测 mdStatic=True，静态靶)";
            if (targetMethod.DeclaringType != typeof(LoadedModManager))
                return "G9222 目标声明类型漂移";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9222 目标非方法签名";
            if (mi.ReturnType != typeof(void))
                return "G9222 目标返回类型漂移(实测 void)";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(bool))
                return "G9222 目标形参漂移(实测单 bool)";
            MethodBody body = mi.GetMethodBody();
            if (body == null || body.LocalVariables.Count != 3
                || body.LocalVariables[0].LocalType != typeof(int)
                || body.LocalVariables[1].LocalType != typeof(ModContentPack)
                || body.LocalVariables[2].LocalType != typeof(Exception))
                return "G9222 局部变量结构漂移(实测槽0 int / 槽1 ModContentPack / 槽2 Exception)";
            if (buildLabelMethod == null || buildErrorMethod == null)
                return "G9222 构造助手解析失败";
            FieldInfo enabledField = AccessTools.Field(typeof(DeepProfiler), "enabled");
            if (enabledField == null || !enabledField.IsStatic || enabledField.FieldType != typeof(bool))
                return "G9222 DeepProfiler.enabled 字段漂移(实测 public static bool)";
            MethodInfo mTr = typeof(G9222).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mTr == null)
                return "G9222 Transpiler 签名缺失";
            // 硬断言: 原Validate只核静态性/返回/形参/3局部槽/助手/Transpiler存在,宿主IL段漂移而局部结构不变时仍PASS、补丁静默部分或完全不改写。
            // 现解码当前IL,要求label/error两段Find各恰1处(Find返回-2为多命中、-1为未命中,均拒)、分支落点索引逐一对齐,并DryRun真转译器回读两助手各引入恰1次。
            List<CodeInstruction> decoded;
            List<int> branchTargets;
            string decodeErr;
            if (!TryDecode(targetMethod, out decoded, out branchTargets, out decodeErr))
                return "G9222 IL解码失败: " + decodeErr;
            int labelIdx = FindLabelSegment(decoded);
            int errorIdx = FindErrorSegment(decoded);
            if (labelIdx < 0)
                return "G9222 label段锚点未恰好命中1处(Find=" + labelIdx + ")";
            if (errorIdx < 0)
                return "G9222 error段锚点未恰好命中1处(Find=" + errorIdx + ")";
            
            if (!(labelIdx < errorIdx && labelIdx + 10 <= errorIdx))
                return "G9222 label/error两段位置漂移(label段须在catch段之前且不重叠,合同偏移..78须在123..152之前,实测labelIdx=" + labelIdx + " errorIdx=" + errorIdx + ")";
            if (branchTargets[labelIdx + 3] != labelIdx + 7 || branchTargets[labelIdx + 6] != labelIdx + 8)
                return "G9222 label段分支落点漂移(Brtrue_S须落+7、Br_S须落+8)";
            if (branchTargets[errorIdx + 6] != errorIdx + 10 || branchTargets[errorIdx + 9] != errorIdx + 11)
                return "G9222 error段分支落点漂移(Brtrue_S须落+10、Br_S须落+11)";
            int nLabelCalls, nErrorCalls;
            if (!DryRunTranspiler(decoded, out nLabelCalls, out nErrorCalls))
                return "G9222 DryRun转译在当前IL上异常";
            if (nLabelCalls != 1 || nErrorCalls != 1)
                return "G9222 DryRun转译引入助手数异常(BuildLabel=" + nLabelCalls + " BuildError=" + nErrorCalls + ",要求各1)";
            return null;
        }

        public static string Report()
        {
            return "G9222 labelCalls=" + labelCalls + " labelSkips=" + labelSkips
                + " errorCalls=" + errorCalls + " fallbacks=" + guardedFallbacks;
        }

        private static string BuildLabel(ModContentPack pack)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            labelCalls++;
            try
            {
                bool active = State != null && State.Active;
                if (active && (!DeepProfiler.enabled || !Prefs.LogVerbose))
                {
                    labelSkips++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return string.Empty;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return string.Concat("Loading ", pack == null ? null : pack.ToString(), " content");
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9222", e);
                guardedFallbacks++;
                return string.Concat("Loading ", pack == null ? null : pack.ToString(), " content");
            }
        }

        private static string BuildError(ModContentPack pack, Exception ex)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            errorCalls++;
            try
            {
                if (meter) ModuleProbe.Hit(Slot);
                return string.Concat("Could not reload mod content for mod ", pack.PackageIdPlayerFacing, ": ", ex == null ? null : ex.ToString());
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9222", e);
                guardedFallbacks++;
                return string.Concat("Could not reload mod content for mod ", pack.PackageIdPlayerFacing, ": ", ex == null ? null : ex.ToString());
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 原则: 先IL.Copy留未改快照再改副本;两段必须各恰好命中,任一段未命中或异常一律返回未改快照,
            // 禁止单段部分改写(原实现双段独立判定,单段命中即部分改写)与就地改写入参对象。
            List<CodeInstruction> snapshot = null;
            try
            {
                Resolve();
                snapshot = IL.Copy(instructions);
                if (buildLabelMethod == null || buildErrorMethod == null) { guardedFallbacks++; return snapshot; }
                List<CodeInstruction> list = IL.Copy(snapshot);
                int labelIdx = FindLabelSegment(list);
                int errorIdx = FindErrorSegment(list);
                if (labelIdx < 0 || errorIdx < 0) { guardedFallbacks++; return snapshot; }
                // 计数门: 倒序替换先换靠后的error段(12条换3条,净减9),原labelIdx仅当label在先且labelIdx+10<=errorIdx(10=label段ReplaceSegment条数)两段不重叠时仍有效;不符走快照回退(fallbacks计数),禁错位拼接。
                if (!(labelIdx < errorIdx && labelIdx + 10 <= errorIdx)) { guardedFallbacks++; return snapshot; }
                ReplaceSegment(list, errorIdx, 12,
                    new CodeInstruction(OpCodes.Ldloc_1),
                    new CodeInstruction(OpCodes.Ldloc_2),
                    new CodeInstruction(OpCodes.Call, buildErrorMethod));
                ReplaceSegment(list, labelIdx, 10,
                    new CodeInstruction(OpCodes.Ldloc_1),
                    new CodeInstruction(OpCodes.Call, buildLabelMethod));
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9222", e);
                guardedFallbacks++;
                if (snapshot != null) return snapshot;
                try { return IL.Copy(instructions); } catch (Exception ex) { Probe.ReportException(Slot, "G9222", ex); return instructions; }
            }
        }

        private static int FindLabelSegment(List<CodeInstruction> list)
        {
            int found = -1;
            for (int i = 0; i + 10 < list.Count; i++)
            {
                if (!(list[i].opcode == OpCodes.Ldstr && list[i].operand is string s0 && s0 == "Loading ")) continue;
                if (!IsLoadLocal(list[i + 1], 1)) continue;
                if (list[i + 2].opcode != OpCodes.Dup) continue;
                if (list[i + 3].opcode != OpCodes.Brtrue_S) continue;
                if (list[i + 4].opcode != OpCodes.Pop) continue;
                if (list[i + 5].opcode != OpCodes.Ldnull) continue;
                if (list[i + 6].opcode != OpCodes.Br_S) continue;
                if (!IsCall(list[i + 7], OpCodes.Callvirt, "ToString", 0)) continue;
                if (!(list[i + 8].opcode == OpCodes.Ldstr && list[i + 8].operand is string s1 && s1 == " content")) continue;
                if (!IsConcat(list[i + 9], 3)) continue;
                if (!IsCall(list[i + 10], OpCodes.Call, "Start", 1)) continue;
                if (!IsCallTo(list[i + 10], typeof(DeepProfiler))) continue;
                if (!HasExactlyLabel(list[i + 7], list[i + 3])) continue;
                if (!HasExactlyLabel(list[i + 8], list[i + 6])) continue;
                bool ext = false;
                for (int k = 1; k < 10; k++)
                {
                    if (k == 7 || k == 8) continue;
                    if (list[i + k].labels.Count != 0) { ext = true; break; }
                }
                if (ext) continue;
                if (found >= 0) return -2;
                found = i;
            }
            return found;
        }

        private static int FindErrorSegment(List<CodeInstruction> list)
        {
            int found = -1;
            for (int i = 0; i + 12 < list.Count; i++)
            {
                if (!(list[i].opcode == OpCodes.Ldstr && list[i].operand is string s0 && s0 == "Could not reload mod content for mod ")) continue;
                if (!IsLoadLocal(list[i + 1], 1)) continue;
                if (!IsCall(list[i + 2], OpCodes.Callvirt, "get_PackageIdPlayerFacing", 0)) continue;
                if (!(list[i + 3].opcode == OpCodes.Ldstr && list[i + 3].operand is string s1 && s1 == ": ")) continue;
                if (!IsLoadLocal(list[i + 4], 2)) continue;
                if (list[i + 5].opcode != OpCodes.Dup) continue;
                if (list[i + 6].opcode != OpCodes.Brtrue_S) continue;
                if (list[i + 7].opcode != OpCodes.Pop) continue;
                if (list[i + 8].opcode != OpCodes.Ldnull) continue;
                if (list[i + 9].opcode != OpCodes.Br_S) continue;
                if (!IsCall(list[i + 10], OpCodes.Callvirt, "ToString", 0)) continue;
                if (!IsConcat(list[i + 11], 4)) continue;
                if (!IsCall(list[i + 12], OpCodes.Call, "Error", 1)) continue;
                if (!IsCallTo(list[i + 12], typeof(Log))) continue;
                if (!HasExactlyLabel(list[i + 10], list[i + 6])) continue;
                if (!HasExactlyLabel(list[i + 11], list[i + 9])) continue;
                bool ext = false;
                for (int k = 1; k < 12; k++)
                {
                    if (k == 10 || k == 11) continue;
                    if (list[i + k].labels.Count != 0) { ext = true; break; }
                }
                if (ext) continue;
                if (found >= 0) return -2;
                found = i;
            }
            return found;
        }

        // ldloc呈现形态兼容: 宏形(Ldloc_0..3)/短形(Ldloc_S)/长形(Ldloc+int或LocalVariableInfo操作数)三形态等价接受,槽号必须精确。
        // 原Find只认宏形,若Harmony以长形呈现则真实转译永假命中;Validate自解码保留原始宏形,两形态必须同尺。
        private static bool IsLoadLocal(CodeInstruction ins, int idx)
        {
            if (idx == 0 && ins.opcode == OpCodes.Ldloc_0) return true;
            if (idx == 1 && ins.opcode == OpCodes.Ldloc_1) return true;
            if (idx == 2 && ins.opcode == OpCodes.Ldloc_2) return true;
            if (idx == 3 && ins.opcode == OpCodes.Ldloc_3) return true;
            if (ins.opcode != OpCodes.Ldloc && ins.opcode != OpCodes.Ldloc_S) return false;
            if (ins.operand is int) return (int)ins.operand == idx;
            LocalVariableInfo lv = ins.operand as LocalVariableInfo;
            return lv != null && lv.LocalIndex == idx;
        }

        // DryRun 说明: decoded为TryDecode的占位列表,分支/switch操作数与落点labels均为default(Label),
        // 彼此相等、标签身份不可见,故本方法只能数结构形态——即转译后BuildLabel/BuildError助手Call各出现几次,
        
        // 真实转译走Transpiler的IL.Copy原始指令快照(保留真实Label对象),不受本占位列表影响。
        private static bool DryRunTranspiler(List<CodeInstruction> decoded, out int nLabel, out int nError)
        {
            nLabel = 0; nError = 0;
            try
            {
                List<CodeInstruction> after = new List<CodeInstruction>(Transpiler(IL.Copy(decoded)));
                for (int i = 0; i < after.Count; i++)
                {
                    if (after[i].opcode != OpCodes.Call) continue;
                    if (Equals(after[i].operand, buildLabelMethod)) nLabel++;
                    else if (Equals(after[i].operand, buildErrorMethod)) nError++;
                }
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9222", e); return false; }
        }

        // ── Validate专用IL解码 ──
        // 解码当前IL为CodeInstruction列表供Find/DryRun计数;成员类操作数Resolve为真实对象不比token。
        
        // default Label彼此相等不能区分落点,故落点关系另以branchTargets索引并行数组逐一断言,
        // 每落点指令只挂一枚占位Label以保labels.Count计数真实。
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
                try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G9222", e); }
                try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G9222", e); }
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
                            try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); } catch (Exception e) { Probe.ReportException(Slot, "G9222", e); ci.operand = null; }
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

        private static bool IsCall(CodeInstruction instr, OpCode op, string name, int paramCount)
        {
            if (instr.opcode != op) return false;
            MethodInfo mi = instr.operand as MethodInfo;
            return mi != null && mi.Name == name && mi.GetParameters().Length == paramCount;
        }

        private static bool IsCallTo(CodeInstruction instr, Type declaringType)
        {
            MethodInfo mi = instr.operand as MethodInfo;
            return mi != null && mi.DeclaringType == declaringType;
        }

        private static bool IsConcat(CodeInstruction instr, int paramCount)
        {
            if (instr.opcode != OpCodes.Call) return false;
            MethodInfo mi = instr.operand as MethodInfo;
            return mi != null && mi.DeclaringType == typeof(string) && mi.IsStatic
                && mi.Name == "Concat" && mi.GetParameters().Length == paramCount;
        }

        private static bool HasExactlyLabel(CodeInstruction target, CodeInstruction branch)
        {
            if (!(branch.operand is Label lbl)) return false;
            return target.labels.Count == 1 && target.labels.Contains(lbl);
        }

        private static void ReplaceSegment(List<CodeInstruction> list, int idx, int count, params CodeInstruction[] repl)
        {
            List<Label> labels = list[idx].labels;
            List<ExceptionBlock> blocks = list[idx].blocks;
            list.RemoveRange(idx, count);
            if (repl.Length > 0)
            {
                if (labels.Count > 0) repl[0].labels.AddRange(labels);
                if (blocks != null && blocks.Count > 0) repl[0].blocks.AddRange(blocks);
            }
            list.InsertRange(idx, repl);
        }
    }
}
