using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // S1_P125 · G9299 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    
    //
    
    
    //   继承 QuestNode（protected override void RunInt()，实例方法、可重写）。
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   其余 500 余条指令为任务部件装配：9 个闭包（QuestGen_Delay::Delay 15 参调用、
    //     QuestGen_Misc::Letter、QuestGen_End::End 等）与 12 类 QuestPart 的构造/字段赋值。
    //
    
    //   只在上面三处插值序列上把「每次新建字符串」换成「按 (i, 模板) 缓存复用」，其余指令一条不动、原样放行。
    //   分叉理由：RunInt 含 9 个闭包与多处 15 参 Delay 调用，整体 Prefix 接管需逐条重写 631 条指令；
    //   本机无编译器可验（本轮只做静态检查），重写后的等价性无法自证，一旦有偏差是**静默改变任务生成**；
    //   而定点转译的失败模式是「匹配不上就原样放行」，可证更安全。
    // 严格等价性依据：i 的取值域由循环上界字面量 3 固定（0..2），三处插值的结果只由 (模板, i) 决定，
    //   与原版逐字相同（同样走 $"" 插值生成，文化/数字格式路径一致）；字符串不可变、消费者按值使用
    //   （字典键、信号名），引用身份变化无观察面。缓存写入只在主线程、模块启用时发生；
    //   模块未启用时直接走原算路（不缓存），行为与原版完全一致。
    // 安全阀：State 未启用或非主线程一律现算；任何异常由转译器外层 try/catch 原样交还原指令列表。
    [LeanModule("G9299", "虚空觉醒根节点：阶段插值串缓存", 1, HostGen.V17)]
    public static class G9299
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(624)；打点见 Cached（Transpiler 注入的运行时回调）（Entered=入口 / Fallback=guard 判否放行原版 / Hit=命中 / Miss=未命中；异常 catch 路径不计）。
        private const int Slot = 623;

        public const string ContractId = "G9299.QuestGen.QuestNode_Root_VoidAwakening.runint-stage-string-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_Root_VoidAwakening::RunInt@0x0600DAEA。" +
            "消除成本路径：原方法在 for(i<3) 循环里对每个 i 用 DefaultInterpolatedStringHandler 现算三条插值串" +
            "（stageStructure.{i} / StageBegan.{i} / AllStructuresActivated.{i}），每次调用都要新建 handler、逐段 Append、" +
            "再 ToStringAndClear 分配一个字符串；本模块用定点转译把这三段序列换成按 (i, 模板) 缓存复用，" +
            "同一 i 的字符串只算一次、后续调用直接取用。" +
            "行为严格等价依据：1.7 当前版本 IL 实读（1751B / ... 条 / 0 形参）显示三处插值的字面长度常量分别为 15/11/23，" +
            "与 ldstr 字面 stageStructure. / StageBegan. / AllStructuresActivated. 的长度逐一对齐（Validate 现场自校准）；" +
            "i 的取值域由循环上界字面量 3 固定，插值结果只由 (模板, i) 决定且与原版逐字相同；字符串不可变、按值消费。" +
            "其余 628 条指令（含 9 个闭包与 Delay/Letter/End/SignalPass 序列）一条不动、原样放行。" +
            "安全阀：State 未启用或非主线程一律现算不缓存；转译器任何异常一律返回原指令列表。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        // ── 当前版本实测指纹（2026-12-15 本地实算；宿主换代或改版即 Block，绝不放行）────────
        private const int TargetCodeSize = 1751;
        private const int TargetInsnCount = 631;
        private const int TargetInterpolations = 3;
        private const int TargetLoopBound = 3;

        private static readonly string[] stageLits = new string[] { "stageStructure.", "StageBegan.", "AllStructuresActivated." };

        private static MethodInfo targetMethod;
        private static MethodInfo transpilerMethod;
        private static bool resolved;

        private static string[][] cache = new string[3][];
        private static long hits;
        private static long misses;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = typeof(QuestNode_Root_VoidAwakening).GetMethod("RunInt",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            transpilerMethod = typeof(G9299).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一目标，不依赖 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo m = targetMethod;
            MethodInfo tp = transpilerMethod;
            if (harmony == null || m == null || tp == null) return;
            harmony.Patch(m, transpiler: new HarmonyMethod(tp));
        }

        // ── 缓存本体：i 有界（0..2，由循环上界字面量 3 固定），越界或未启用一律现算不缓存 ──
        internal static string Cached(int i, int pattern)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State))
            {
                misses++;
                if (meter) ModuleProbe.Fallback(Slot);
                return Build(i, pattern);
            }
            hits++;
            if (i < 0 || i >= TargetLoopBound || pattern < 0 || pattern >= stageLits.Length)
            {
                if (meter) ModuleProbe.Miss(Slot);
                return Build(i, pattern);
            }
            string[] arr = cache[pattern];
            if (arr == null)
            {
                arr = new string[TargetLoopBound];
                cache[pattern] = arr;
            }
            string s = arr[i];
            if (s == null)
            {
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                s = Build(i, pattern);
                arr[i] = s;
            }
            else if (meter) ModuleProbe.Hit(Slot);
            return s;
        }

        // 与宿主原插值同一条生成路径（同样走 $"" 插值），保证逐字相同
        private static string Build(int i, int pattern)
        {
            if (pattern == 1) return $"StageBegan.{i}";
            if (pattern == 2) return $"AllStructuresActivated.{i}";
            return $"stageStructure.{i}";
        }

        // ── 定点转译：只替换「handler 初始化 → AppendLiteral → AppendFormatted<int> → ToStringAndClear」整段 ──
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                List<CodeInstruction> src = new List<CodeInstruction>(instructions);
                MethodInfo cached = typeof(G9299).GetMethod("Cached",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (cached == null) return instructions;
                List<CodeInstruction> dst = new List<CodeInstruction>(src.Count);
                int k = 0;
                while (k < src.Count)
                {
                    int pattern = MatchInterpolation(src, k);
                    if (pattern < 0)
                    {
                        dst.Add(src[k]);
                        k++;
                        continue;
                    }
                    
                    
                    
                    CodeInstruction loadI = new CodeInstruction(src[k + 8].opcode, src[k + 8].operand);
                    loadI.labels.AddRange(src[k].labels);
                    loadI.blocks.AddRange(src[k].blocks);
                    dst.Add(loadI);
                    dst.Add(new CodeInstruction(OpCodes.Ldc_I4, pattern));
                    dst.Add(new CodeInstruction(OpCodes.Call, cached));
                    k += 12;
                }
                return dst;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9299", e);
                return instructions;
            }
        }

        /// <summary>匹配起点 k 处的插值序列；命中返回模板号，否则 -1。</summary>
        private static int MatchInterpolation(List<CodeInstruction> src, int k)
        {
            if (k + 11 >= src.Count) return -1;
            if (src[k].opcode != OpCodes.Ldloca_S && src[k].opcode != OpCodes.Ldloca) return -1;
            if (src[k + 2].opcode != OpCodes.Ldc_I4_1) return -1;
            if (!IsHandlerMethod(src[k + 3], ".ctor")) return -1;
            if (src[k + 4].opcode != OpCodes.Ldloca_S && src[k + 4].opcode != OpCodes.Ldloca) return -1;
            if (src[k + 5].opcode != OpCodes.Ldstr) return -1;
            if (!IsHandlerMethod(src[k + 6], "AppendLiteral")) return -1;
            if (src[k + 7].opcode != OpCodes.Ldloca_S && src[k + 7].opcode != OpCodes.Ldloca) return -1;
            if (src[k + 8].opcode != OpCodes.Ldloc_S && src[k + 8].opcode != OpCodes.Ldloc) return -1;
            if (!IsHandlerMethod(src[k + 9], "AppendFormatted")) return -1;
            if (src[k + 10].opcode != OpCodes.Ldloca_S && src[k + 10].opcode != OpCodes.Ldloca) return -1;
            if (!IsHandlerMethod(src[k + 11], "ToStringAndClear")) return -1;
            // 只替换「无跳转标签、无异常块」的干净段：被替换段的标签/块一旦丢失会造成静默错跳，宁可原样放行
            for (int q = 1; q < 12; q++)
                if (src[k + q].labels.Count > 0 || src[k + q].blocks.Count > 0) return -1;

            int litLen;
            if (!TryIntOperand(src[k + 1], out litLen)) return -1;
            string lit = src[k + 5].operand as string;
            if (lit == null) return -1;
            
            if (litLen != lit.Length) return -1;
            for (int p = 0; p < stageLits.Length; p++)
                if (stageLits[p] == lit) return p;
            return -1;
        }

        private static bool IsHandlerMethod(CodeInstruction ci, string name)
        {
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            return dt != null && dt.Name == "DefaultInterpolatedStringHandler";
        }

        private static bool TryIntOperand(CodeInstruction ci, out int value)
        {
            value = 0;
            switch (ci.opcode.Value)
            {
                case 0x16: case 0x17: case 0x18: case 0x19: case 0x1A:
                case 0x1B: case 0x1C: case 0x1D: case 0x1E:
                    value = ci.opcode.Value - 0x16;
                    return true;
                case 0x1F:
                    if (ci.operand == null) return false;
                    value = Convert.ToInt32(ci.operand);
                    return true;
                case 0x20:
                    if (ci.operand == null) return false;
                    value = Convert.ToInt32(ci.operand);
                    return true;
            }
            return false;
        }

        // ── 极简 IL 走步器：宽度表由运行时权威 OpCodes 反射生成（禁手搓），走完须恰好落到方法体末尾 ──
        private struct Ins
        {
            public int Offset;
            public short Opcode;
            public int Token;
        }

        private static Dictionary<short, OpCode> opcodeTable;

        private static Dictionary<short, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[oc.Value] = oc;
            }
            opcodeTable = d;
            return d;
        }

        private static int OperandSize(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return 4;
            }
        }

        /// <summary>走完整段 IL；任何解析失败或未恰好落到末尾都返回 false（fail-closed，绝不当成通过）。</summary>
        private static bool TryWalk(MethodInfo m, out List<Ins> insns)
        {
            insns = new List<Ins>();
            try
            {
                MethodBody body = m.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;
                Dictionary<short, OpCode> table = OpcodeTable();
                int pos = 0;
                while (pos < il.Length)
                {
                    int start = pos;
                    short code = il[pos++];
                    if (code == 0xFE)
                    {
                        if (pos >= il.Length) return false;
                        code = (short)(0xFE00 | il[pos++]);
                    }
                    OpCode oc;
                    if (!table.TryGetValue(code, out oc)) return false;
                    int size = OperandSize(oc.OperandType);
                    int token = 0;
                    if (size < 0)
                    {
                        if (pos + 4 > il.Length) return false;
                        int n = BitConverter.ToInt32(il, pos);
                        if (n < 0 || pos + 4 + 4 * n > il.Length) return false;
                        pos += 4 + 4 * n;
                    }
                    else
                    {
                        if (pos + size > il.Length) return false;
                        if (oc.OperandType == OperandType.InlineMethod || oc.OperandType == OperandType.InlineField ||
                            oc.OperandType == OperandType.InlineTok || oc.OperandType == OperandType.InlineString)
                            token = BitConverter.ToInt32(il, pos);
                        pos += size;
                    }
                    Ins ins = new Ins();
                    ins.Offset = start;
                    ins.Opcode = code;
                    ins.Token = token;
                    insns.Add(ins);
                }
                return pos == il.Length;   // 自校准：走完必须恰好等于 codeSize
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9299", e);
                return false;
            }
        }

        private static bool OwnerMatches(Type dt, string owner)
        {
            if (dt == null) return false;
            if (dt.Name == owner) return true;
            if (dt.IsGenericType && dt.GetGenericTypeDefinition().Name == owner) return true;
            return dt.FullName == owner;
        }

        /// <summary>按「解析后的声明类型 + 方法名」计数，绝不比裸 MetadataToken（跨表编号空间永不相等）。</summary>
        private static int CountCalls(MethodInfo m, List<Ins> insns, string owner, string name)
        {
            int n = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                Ins ins = insns[i];
                if (ins.Opcode != 0x28 && ins.Opcode != 0x6F && ins.Opcode != 0x73) continue;   
                MethodBase mb;
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9299", e); continue; }
                if (mb == null || !OwnerMatches(mb.DeclaringType, owner)) continue;
                if (mb.Name != name) continue;
                n++;
            }
            return n;
        }

        
        private static int CountLiteral(MethodInfo m, List<Ins> insns, string lit)
        {
            int n = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                if (insns[i].Opcode != 0x72) continue;   
                string v;
                try { v = m.Module.ResolveString(insns[i].Token); } catch (Exception e) { Probe.ReportException(Slot, "G9299", e); continue; }
                if (v == lit) n++;
            }
            return n;
        }

        
        private static string CheckHandlerLengths(MethodInfo m, List<Ins> insns)
        {
            MethodBody hbody = m.GetMethodBody();
            byte[] il = hbody == null ? null : hbody.GetILAsByteArray();
            if (il == null) return "G9299锚点:方法体不可读";
            int checkedCount = 0;
            for (int i = 3; i < insns.Count; i++)
            {
                if (insns[i].Opcode != 0x28) continue;   // call
                MethodBase mb;
                try { mb = m.Module.ResolveMethod(insns[i].Token); } catch (Exception e) { Probe.ReportException(Slot, "G9299", e); continue; }
                if (mb == null || mb.Name != ".ctor") continue;
                if (!OwnerMatches(mb.DeclaringType, "DefaultInterpolatedStringHandler")) continue;
                
                
                int litLen;
                if (!TryGetLdcI4(il, insns[i - 2], out litLen)) return "G9299锚点:handler 字面长度非常量形态";
                string lit = null;
                for (int j = i + 1; j < insns.Count; j++)
                {
                    if (insns[j].Opcode != 0x72) continue;
                    try { lit = m.Module.ResolveString(insns[j].Token); } catch (Exception e) { Probe.ReportException(Slot, "G9299", e); lit = null; }
                    break;
                }
                if (lit == null) return "G9299锚点:handler 后未找到 ldstr 字面";
                if (lit.Length != litLen)
                    return "G9299锚点:handler 字面长度=" + litLen + " 与 ldstr 长度=" + lit.Length + " 不符(自校准失败)";
                checkedCount++;
            }
            if (checkedCount != TargetInterpolations)
                return "G9299锚点:可自校准的 handler 数=" + checkedCount + ",1.7实测 " + TargetInterpolations;
            return null;
        }

        
        private static bool TryGetLdcI4(byte[] il, Ins ins, out int value)
        {
            value = 0;
            int op = ins.Opcode;
            if (op >= 0x15 && op <= 0x1E) { value = op - 0x16; return true; }
            if (op == 0x1F)
            {
                if (ins.Offset + 1 >= il.Length) return false;
                value = (sbyte)il[ins.Offset + 1];
                return true;
            }
            if (op == 0x20)
            {
                if (ins.Offset + 4 >= il.Length) return false;
                value = BitConverter.ToInt32(il, ins.Offset + 1);
                return true;
            }
            return false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9299要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9299宿主代际=" + Gate.HostGenerationName + "不在登记内";

            MethodInfo m = targetMethod;
            if (m == null) return "G9299锚点失败:QuestNode_Root_VoidAwakening.RunInt()缺失";
            if (m.DeclaringType != typeof(QuestNode_Root_VoidAwakening)) return "G9299锚点失败:RunInt声明类型异常";
            if (m.IsStatic) return "G9299锚点失败:目标为静态方法(1.7实测实例方法,须用__instance)";
            if (m.ReturnType != typeof(void)) return "G9299锚点失败:返回类型非void";
            if (m.GetParameters().Length != 0) return "G9299锚点失败:参数数=" + m.GetParameters().Length + ",1.7实测 0";

            MethodInfo tp = transpilerMethod;
            if (tp == null) return "G9299 Transpiler 方法缺失";
            if (tp.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9299 Transpiler 返回类型异常";
            ParameterInfo[] tps = tp.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9299 Transpiler 签名异常:要求 IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction>)";

            List<Ins> insns;
            if (!TryWalk(m, out insns)) return "G9299锚点:RunInt IL 无法完整走完(解码失败或长度不闭合)";
            if (insns.Count != TargetInsnCount)
                return "G9299锚点:RunInt 指令数=" + insns.Count + ",1.7实测 " + TargetInsnCount;
            int cs = m.GetMethodBody().GetILAsByteArray().Length;
            if (cs != TargetCodeSize) return "G9299锚点:RunInt codeSize=" + cs + ",1.7实测 " + TargetCodeSize;

            int n = CountCalls(m, insns, "DefaultInterpolatedStringHandler", "ToStringAndClear");
            if (n != TargetInterpolations) return "G9299锚点:ToStringAndClear=" + n + ",1.7实测 " + TargetInterpolations;
            n = CountCalls(m, insns, "DefaultInterpolatedStringHandler", "AppendLiteral");
            if (n != TargetInterpolations) return "G9299锚点:AppendLiteral=" + n + ",1.7实测 " + TargetInterpolations;
            n = CountCalls(m, insns, "DefaultInterpolatedStringHandler", "AppendFormatted");
            if (n != TargetInterpolations) return "G9299锚点:AppendFormatted=" + n + ",1.7实测 " + TargetInterpolations;

            for (int i = 0; i < stageLits.Length; i++)
            {
                int c = CountLiteral(m, insns, stageLits[i]);
                if (c != 1) return "G9299锚点:字面 " + stageLits[i] + " 出现=" + c + " 次,1.7实测 1";
            }
            string lenErr = CheckHandlerLengths(m, insns);
            if (lenErr != null) return lenErr;

            if (AccessTools.Method(typeof(QuestNode_Root_VoidAwakening), "RunIntX") != null)
                return "G9299负对照失守:编造方法 RunIntX 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_Root_VoidAwakening), "stagesX") != null)
                return "G9299负对照失守:编造字段 stagesX 竟然存在(判据空转)";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
        }

        public static string Report()
        {
            return "G9299 hits=" + hits + " misses=" + misses + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
