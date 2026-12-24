using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    
    //
    // ── 机制（设计优先序：①postfix 不可能 ②精确锚点可做 ③无第三方挂载点 ⇒ ④transpiler）──
    //   ① 为何不能用 postfix 观测：本模块要消除的是**方法体内的字符串分配**，必须改写方法体；
    //      postfix 只能观察，跑完之后分配早已发生。
    
    //   ③ 无可用挂载点：宿主中**没有** GrammarResolver / TryResolveRecursive / RuleEntry 的现成挂载点
    //      （唯一的 "TryResolve" 命中在无关类型上，与本补丁目标无关）。
    //   ④ ⇒ 走 transpiler，并带「锚点找不到 → 原样放行」（成本复现，不改变行为）。
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751 / 15,622,656 B）──
    
    
    
    //             结构校验结果：目标方法正对照 6/6 通过、负对照 4/4 精确返回 0。
    //
    
    //   参数名（反射实读，非猜）：arg0=entry arg1=depth arg2=constants arg3=out output
    
    //
    //   方法序言（局部槽 0 = 缩进串 indent；局部槽 4 = 循环变量 i）：
    
    
    
    
    
    
    
    
    
    
    //
    // ── ★等价性命门：indent（局部槽 0）在整个方法体里被读的**全部 7 处**（逐一核过）──
    
    
    
    
    
    
    
    //   ⇒ **当 log==false 时，indent 被写了两次（O(depth) 次 Concat + 1 次 Concat）却一次也没被读。**
    //   ⇒ 而 log==false 正是常规路径：每层递归入口仍执行该构建。
    
    //     该区间之后缩进串不再被读取 ⇒ 跳过其构建不会留下未初始化局部槽的读。
    
    //
    // ── ⚠ 缩进串用途的精确说明 ──
    //   该缩进串并非任何路径都弃用：它**仅当 log==true 时**被 logSbTrace 使用。
    
    
    
    //   成本（每层递归 O(depth²) 字符分配）**是真的**，
    //   「弃用」只适用于日志关闭路径，本模块按 log 门控处理。
    //
    
    //   ① Verse.Grammar.GrammarResolver::TryResolveRecursive
    
    
    //        （父层随后经 Clear+AddRange 将快照回写） ← **不覆盖**
    
    //        理由：(b) 是回溯所需的快照，去掉即改回溯语义；(c) 是产出文本本身，改写要重写整个
    //        符号展开循环。二者都属行为差异/高风险重实现，超出本模块范围。
    //   ② RuleEntry::MarkKnownUnresolvable —— **不覆盖**：它是回退重试的状态标记，删掉改变解析语义。
    //   ③ GrammarResolver::RandomPossiblyResolvableEntry —— **不覆盖**：它是候选规则选择本体（不在本模块范围内）。
    //   ⇒ 本模块只消掉 (a) 一项 ⇒ **部分覆盖**。
    
    //     模块照建：它交付的是一条真实、可验证、行为等价的分配消除。
    //
    // R3（安全阀）：见 Validate() 锚点①–⑧ + Transpiler 的 fail-open 外壳。
    // R4（生效性闸）：本模块**不含任何自造的时间窗口 / 节奏门 / 计数门**。
    //   唯一的条件是原版自己的 `log` 参数（参数名已反射实读确认），且 log==true 分支**原样保留**，
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险，无需做窗口论证。
    [LeanModule("G1588", "GrammarResolver.TryResolveRecursive 跳过 log==false 时的缩进串构建（消除每层递归 O(depth²) 字符分配）", 2, HostGen.V17)]
    public static class G1588
    {
        public static ModuleState State;
        public const string ContractId = "G1588.D11.2.grammar-triesolve-indent.v1";
        public const string ContractDescription =
            "改什么：GrammarResolver 递归解析时，游戏在每层递归入口无条件构建缩进串并反复拼接，但该串仅在开启日志时被使用；常规路径下构建结果从未被读取。本模块在方法入口按日志开关分流：常规路径直接跳过缩进串构建，日志路径保持原版序言不变。\n" +
            "安全阀：改写锚点未命中时原样放行原版方法，行为不变，仅恢复原有分配成本。\n";

        // 覆盖条目说明
        public const string CoveredEntries =
            "覆盖条目：D11.2#00102（对应条目 D11.2-050）—— 仅覆盖其自陈「三重可避免分配」中的第 (a) 项\n" +
            "（在每层递归入口无条件构建缩进串并反复拼接），\n" +
            "第 (b) resolvedTags.ToList() 快照与第 (c) Substring 三段重组**均不覆盖**；\n" +
            "点名方法 ② RuleEntry::MarkKnownUnresolvable 与 ③ RandomPossiblyResolvableEntry **均不覆盖**。\n" +
            "⇒ 1/3 部分覆盖 ⇒ 该条目仍有部分未覆盖，**不记已修复**。\n";

        // ── 锚点常量：全部从 1.7 IL 实读（见文件头），不是套用别片 ──
        private const int AnchorCodeSize = 687;      // 与解码器无关的字节长度指纹
        private const int AnchorInstrs = 259;
        private const int LogArgIndex = 4;           // 实读参数名 = "log"（Validate 锚点②再确认一次）
        private const int PrologueFirstOffset = 0x00; 
        private const int LogGuardOffset = 0x22;     
        private const int LogGuardBrOffset = 0x24;   
        private const int TailConcatLdloc = 0x6A;    
        private const int TailConcatLdstr = 0x6B;    
        private const int TailConcatCall = 0x70;     // call String::Concat
        private const int PrologueEndOffset = 0x75;  
        private const int LoopCountLdsfld = 0x76;    

        
        private static readonly int[] IndentReadOffsets = { 0x0B, 0x51, 0x6A, 0xAD, 0xF9, 0x164, 0x1C3 };
        // 其中「纯写」两处（循环自身的 Concat 输入 / 尾部拼接），其余 5 处必须被 log 守卫覆盖
        private static readonly int[] IndentWriteOnlyOffsets = { 0x0B, 0x6A };

        private static int skipped, faults, blocked;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：纯Transpiler（只在TryResolveRecursive序言插入log门前导，无模块运行时回调） ⇒ ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;

        private static Type TResolver()
        {
            // ⚠ 不能写 typeof(Verse.Grammar.GrammarResolver.RuleEntry)：RuleEntry 是**嵌套私有**
            //   （实读 IsNestedPrivate=True），ICustomizer 的外层 GrammarRequest 亦非 public
            //   ⇒ 两者都只能按名解析。解析失败 ⇒ 返回空数组 ⇒ 模块不装。
            return AccessTools.TypeByName("Verse.Grammar.GrammarResolver");
        }

        private static Type TNested(string full)
        {
            return AccessTools.TypeByName(full);
        }

        private static MethodBase ResolveTarget()
        {
            Type gr = TResolver();
            if (gr == null) return null;
            Type ruleEntry = TNested("Verse.Grammar.GrammarResolver+RuleEntry");
            Type icustom = TNested("Verse.Grammar.GrammarRequest+ICustomizer");
            if (ruleEntry == null || icustom == null) return null;
            MethodInfo m = AccessTools.Method(gr, "TryResolveRecursive",
                new Type[] {
                    ruleEntry,
                    typeof(int),
                    typeof(System.Collections.Generic.Dictionary<string, string>),
                    typeof(string).MakeByRefType(),
                    typeof(bool),
                    typeof(System.Collections.Generic.List<string>),
                    typeof(System.Collections.Generic.List<string>),
                    icustom
                });
            return m;
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = ResolveTarget();
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点：transpiler（fail-open 外壳）────────────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // fail-closed 外壳：改写过程中任何异常 ⇒ 记故障并**原样返回**（等价于不装，成本复现）
            try { return TranspilerCore(instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1588.改写异常/" + Gate.Desc(e));
                return instructions;
            }
        }

        private static IEnumerable<CodeInstruction> TranspilerCore(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> src = new List<CodeInstruction>(instructions);
            if (src.Count == 0) { blocked++; return instructions; }

            
            int iLoop = -1;
            for (int i = 0; i < src.Count; i++)
            {
                FieldInfo fi = src[i].operand as FieldInfo;
                if (src[i].opcode == OpCodes.Ldsfld && fi != null && fi.Name == "loopCount" &&
                    fi.DeclaringType != null && fi.DeclaringType.FullName == "Verse.Grammar.GrammarResolver")
                {
                    if (iLoop >= 0) { blocked++; return instructions; }   // 不唯一 ⇒ 不改
                    iLoop = i;
                }
            }
            if (iLoop < 1) { blocked++; return instructions; }

            
            if (src[0].opcode != OpCodes.Ldstr || !("\"\"" == src[0].operand as string)) { blocked++; return instructions; }

            
            if (src[iLoop - 1].opcode != OpCodes.Stloc_0) { blocked++; return instructions; }

            
            
            bool guardFound = false;
            for (int i = 1; i < iLoop - 1; i++)
            {
                if (src[i].opcode != OpCodes.Ldarg_S) continue;
                int lv;
                if (!TryAsInt(src[i].operand, out lv) || lv != LogArgIndex) continue;
                if (src[i + 1].opcode != OpCodes.Brfalse_S) continue;
                guardFound = true;
                break;
            }
            if (!guardFound) { blocked++; return instructions; }

            // 改写：在原版序言**之前**插入 5 条，log==true 走原版序言（一个字节都不动），
            //        log==false 置 indent="" 并直接跳到 iLoop。
            
            
            
            
            
            
            var ins = new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Ldarg_S, LogArgIndex),
                new CodeInstruction(OpCodes.Brtrue, src[0]),
                new CodeInstruction(OpCodes.Ldstr, ""),
                new CodeInstruction(OpCodes.Stloc_0),
                new CodeInstruction(OpCodes.Br, src[iLoop])
            };
            src.InsertRange(0, ins);
            rewrites++;
            skipped++;                      // 记账：此处 skipped 表示「本方法序言已被改写」
            return src;
        }

        private static int rewrites;

        // operand 可能是 int / short / byte，统一取整数（取不到就返回 false ⇒ 判据不放行）
        private static bool TryAsInt(object o, out int v)
        {
            if (o is int) { v = (int)o; return true; }
            if (o is short) { v = (short)o; return true; }
            if (o is byte) { v = (byte)o; return true; }
            v = 0;
            return false;
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1588要求合同政策v4";
            // ⚠ fail-closed：本模块全部取证只在 1.7（sha256=a97a01c4…b4e751 / 15,622,656 B）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G1588宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            
            MethodBase tb = ResolveTarget();
            if (tb == null) return "G1588锚点①失败：Verse.Grammar.GrammarResolver::TryResolveRecursive 解析不到（类型或嵌套参数类型漂移）";
            MethodInfo mi = tb as MethodInfo;
            if (mi == null) return "G1588锚点①失败：补丁目标不是 MethodInfo";
            if (!mi.IsStatic) return "G1588锚点①失败：TryResolveRecursive 不再是 static（IL 序言的 ldarg.s 4 前提失效）";
            if (mi.ReturnType != typeof(bool)) return "G1588锚点①失败：返回值是 " + mi.ReturnType.FullName + "，要求 bool";
            if (mi.GetParameters().Length != 8) return "G1588锚点①失败：参数数=" + mi.GetParameters().Length + "，要求8（ldarg.s 4 的含义会漂移）";
            Type dt = mi.DeclaringType;
            if (dt == null || dt.FullName != "Verse.Grammar.GrammarResolver")
                return "G1588锚点①失败：声明类型是 " + (dt == null ? "null" : dt.FullName) + "，要求 Verse.Grammar.GrammarResolver";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G1588锚点①失败：Targets() 返回 " + tg.Length + " 个，要求恰好1";

            // 锚点②（★★等价性命门的前置）：第 5 个参数必须**仍然叫 log** 且是 bool。
            
            ParameterInfo pLog = mi.GetParameters()[LogArgIndex];
            if (pLog.ParameterType != typeof(bool))
                return "G1588锚点②失败：arg" + LogArgIndex + " 类型是 " + pLog.ParameterType.FullName + "，要求 bool";
            if (!"log".Equals(pLog.Name, StringComparison.Ordinal))
                return "G1588锚点②失败：arg" + LogArgIndex + " 参数名是 \"" + pLog.Name +
                       "\"，要求逐字 \"log\"；★ 该门失效，本模块会误跳过真实成本，必须 Block";

            // 锚点③：形状指纹（codeSize 与指令数，均与解码器无关/可复核）
            int nBytes = S062IlScan.CodeSize(mi);
            if (nBytes != AnchorCodeSize)
                return "G1588锚点③失败：codeSize=" + nBytes + "，要求 " + AnchorCodeSize + "（字节长度指纹）";
            int nIns = S062IlScan.CountInstructions(mi);
            if (nIns != AnchorInstrs)
                return "G1588锚点③失败：指令数=" + nIns + "，要求 " + AnchorInstrs + "；★ 序言形态已变";

            
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(mi, out ins, out derr))
                return "G1588锚点④失败：方法体解码失败 " + derr;
            if (OpAt(ins, PrologueFirstOffset) != "ldstr") return "G1588锚点④失败：偏移 0x00 不是 ldstr";
            if (OpAt(ins, LogGuardOffset) != "ldarg.s") return "G1588锚点④失败：偏移 0x22 不是 ldarg.s（log 守卫起点漂移）";
            if (OpAt(ins, LogGuardBrOffset) != "brfalse.s") return "G1588锚点④失败：偏移 0x24 不是 brfalse.s（log 守卫失效）";
            if (OpAt(ins, TailConcatLdloc) != "ldloc.0") return "G1588锚点④失败：偏移 0x6A 不是 ldloc.0";
            if (LdstrAt(ins, TailConcatLdstr) != "     ") return "G1588锚点④失败：偏移 0x6B 的字面量不是 \"     \"";
            if (OpAt(ins, PrologueEndOffset) != "stloc.0") return "G1588锚点④失败：偏移 0x75 不是 stloc.0（序言终点漂移）";
            FieldInfo fLoop = null;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Offset != LoopCountLdsfld) continue;
                if (ins[i].Op.Name != "ldsfld")
                    return "G1588锚点④失败：偏移 0x76 不是 ldsfld";
                fLoop = ins[i].Operand as FieldInfo;
            }
            if (fLoop == null || fLoop.Name != "loopCount" || fLoop.FieldType != typeof(int))
                return "G1588锚点④失败：偏移 0x76 不是 GrammarResolver::loopCount（跳转落点漂移）";

            // 锚点⑤（★★★等价性命门本体）：indent（局部槽 0）的读取点集合必须**逐字等于白名单**，
            
            //   「log==false 即跳过」区间内。少一处 ⇒ 说明有本模块没读到的消费者 ⇒ Block。
            if (!BuildRawMaps(mi))
                return "G1588锚点⑤失败：原始 IL 步进器建表失败（未知操作码 / 越界 / 末偏移不齐）⇒ 不可证，必须 Block";
            // ★双仪器交叉：本模块自建步进器数出的指令数必须与共享的 S062IlScan **一致**。
            //   两台原理不同的仪器（一个按 OperandType 建表、一个反射 OpCodes 字段）在同一方法上
            //   条数不等 ⇒ 至少有一台错了 ⇒ 等价性论证作废，必须 Block。
            if (_rawOps.Count != ins.Count)
                return "G1588锚点⑤失败：双仪器交叉不一致 —— 自建步进器数出 " + _rawOps.Count +
                       " 条，S062IlScan 数出 " + ins.Count + " 条 ⇒ 至少一台错，必须 Block";
            List<int> reads = new List<int>();
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name == "ldloc.0" || ins[i].Op.Name == "ldloca.0")
                    reads.Add(ins[i].Offset);
            }
            if (reads.Count != IndentReadOffsets.Length)
                return "G1588锚点⑤失败：indent 读取点数=" + reads.Count + "，白名单=" +
                       IndentReadOffsets.Length + "（实际偏移 " + OffsetsToString(reads) +
                       "）⇒ 白名单外的读取点未纳入等价性论证，必须 Block";
            for (int i = 0; i < IndentReadOffsets.Length; i++)
            {
                if (!reads.Contains(IndentReadOffsets[i]))
                    return "G1588锚点⑤失败：白名单偏移 0x" + IndentReadOffsets[i].ToString("X") +
                           " 已不在实际读取点里（实际 " + OffsetsToString(reads) + "）⇒ 必须 Block";
            }
            for (int i = 0; i < ins.Count; i++)
            {
                if (!reads.Contains(ins[i].Offset)) continue;
                if (IsWriteOnly(ins[i].Offset)) continue;      
                if (!GuardedByLog(ins[i].Offset))
                    return "G1588锚点⑤失败：indent 在偏移 0x" + ins[i].Offset.ToString("X") +
                           " 被读取，但该处不在任何 `ldarg.s 4`+brfalse 的 log==false 跳过区间内" +
                           " ⇒ log==false 时它**会被读**，跳过构建即改变行为，必须 Block";
            }

            // 锚点⑥：本模块**只**改写序言；三项未覆盖成本必须仍在（防止「成本自己消失了」的空转）
            int nToList = S062IlScan.CountCall(mi, "ToList", "Enumerable");
            int nSubstr = S062IlScan.CountCall(mi, "Substring", "String");
            if (nToList < 1)
                return "G1588锚点⑥失败：方法体内 Enumerable::ToList 调用数=" + nToList +
                       "，要求≥1（resolvedTags 快照那项成本本模块**不覆盖**，它不见了说明形态变了）";
            if (nSubstr < 1)
                return "G1588锚点⑥失败：方法体内 String::Substring 调用数=" + nSubstr +
                       "，要求≥1（Substring 三段重组那项成本本模块**不覆盖**）";

            // 锚点⑦：静态字段确实存在（跳转落点与守卫都依赖它）
            FieldInfo trace = AccessTools.Field(dt, "logSbTrace");
            if (trace == null || trace.FieldType != typeof(System.Text.StringBuilder))
                return "G1588锚点⑦失败：GrammarResolver::logSbTrace 缺失或类型变了";

            // 锚点⑧（负对照 / 探针自检）：合成名必须查不到，否则说明本模块的查找探针失灵
            MethodInfo upper = AccessTools.Method(dt, "TRYRESOLVERECURSIVE166");
            if (upper != null)
                return "G1588锚点⑧失败：方法查找被大小写不敏感地匹配上（探针失效，判据不可信）";
            if (AccessTools.TypeByName("Verse.Grammar.GrammarResolver166") != null)
                return "G1588锚点⑧失败：类型查找被模糊匹配上（探针失效，判据不可信）";

            return null;
        }

        private static bool IsWriteOnly(int off)
        {
            for (int i = 0; i < IndentWriteOnlyOffsets.Length; i++)
                if (IndentWriteOnlyOffsets[i] == off) return true;
            return false;
        }

        
        // （即 log==false 时该指令不会执行）。
        //
        
        //   ShortInlineBrTarget / InlineBrTarget 两个 case ⇒ 分支指令的 Operand 恒为 null。
        //   拿它判「这段读取是否被 log 守卫住」会得到**恒假**，判据空转（本次实测遇到的坑）。
        //   而 S062_IlScan.cs 是**共享文件**（被多个模块共享，改动会波及其他模块），⛔ 本模块不许改它。
        //   ⇒ 下面自建一个最小 IL 步进器：步长**按 OperandType 硬编**（⛔ 不信任 OpCode.Size ——
        
        
        private static Dictionary<int, int> _rawOps;   
        private static Dictionary<int, int> _rawBrTgt; 
        private static byte[] _rawIl;

        private static bool BuildRawMaps(MethodInfo mi)
        {
            _rawOps = new Dictionary<int, int>();
            _rawBrTgt = new Dictionary<int, int>();
            _rawIl = null;
            MethodBody body = mi.GetMethodBody();
            if (body == null) return false;
            _rawIl = body.GetILAsByteArray();
            if (_rawIl == null || _rawIl.Length == 0) return false;

            
            Dictionary<short, int> step = new Dictionary<short, int>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            foreach (FieldInfo f in fs)
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                short key = (short)(oc.Value & 0xFFFF);          
                int opnd = OperandBytes(oc.OperandType);
                int len = (oc.Size == 2 ? 2 : 1) + opnd;
                if (oc.OperandType == OperandType.InlineSwitch) continue;  
                step[key] = len;
            }
            if (step.Count < 200) return false;                 // 表建塌了就当仪器死了

            int i = 0;
            while (i < _rawIl.Length)
            {
                int start = i;
                int key = _rawIl[i];
                int hdr = 1;
                if (key == 0xFE) { if (i + 1 >= _rawIl.Length) return false; key = 0xFE00 | _rawIl[i + 1]; hdr = 2; }
                int len;
                if (!step.TryGetValue((short)key, out len)) return false;
                if (len <= 0 || start + len > _rawIl.Length) return false;

                _rawOps[start] = key;
                
                
                //     操作数 1 字节有符号，target = 操作数位置 + 1 + (sbyte)
                
                
                if (key >= 0x2B && key <= 0x37)
                {
                    int opndPos = start + hdr;
                    _rawBrTgt[start] = opndPos + 1 + (sbyte)_rawIl[opndPos];
                }
                else if (key >= 0x38 && key <= 0x3A)
                {
                    int opndPos = start + hdr;
                    _rawBrTgt[start] = opndPos + 4 + BitConverter.ToInt32(_rawIl, opndPos);
                }
                i = start + len;
            }
            return i == _rawIl.Length;
        }

        private static int OperandBytes(OperandType t)
        {
            switch (t)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR:
                case OperandType.InlineI: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return -1;
            }
        }

        private static bool GuardedByLog(int readOffset)
        {
            if (_rawOps == null || _rawBrTgt == null) return false;      // 仪器没建成 ⇒ 判否（fail-closed）
            
            
            
            
            
            //   Validate 把自己 Block（fail-closed 生效，但机制空转），故此处两种都认。
            for (int k = readOffset - 1; k >= 0; k--)
            {
                int op;
                if (!_rawOps.TryGetValue(k, out op)) continue;
                int valPos, nextPos;
                if (op == 0x0E) { valPos = k + 1; nextPos = k + 2; }
                else if (op == 0xFE09) { valPos = k + 2; nextPos = k + 6; }
                else continue;
                int v = op == 0x0E ? _rawIl[valPos] : BitConverter.ToInt32(_rawIl, valPos);
                if (v != LogArgIndex) return false;                       // 别的参数 ⇒ 不是 log 门
                
                //   且落点在本读取之后 ⇒ 本读取处于「log==false 时被跳过」的区间内
                int nxt;
                if (!_rawOps.TryGetValue(nextPos, out nxt)) return false;
                if (nxt != 0x2C && nxt != 0x39) return false;
                int tgt;
                if (!_rawBrTgt.TryGetValue(nextPos, out tgt)) return false;
                return tgt > readOffset;
            }
            return false;
        }

        private static string OpAt(List<S062IlScan.Ins> ins, int off)
        {
            for (int i = 0; i < ins.Count; i++) if (ins[i].Offset == off) return ins[i].Op.Name;
            return "<no-insn-at-offset>";
        }

        private static string LdstrAt(List<S062IlScan.Ins> ins, int off)
        {
            for (int i = 0; i < ins.Count; i++)
                if (ins[i].Offset == off && ins[i].Op.Name == "ldstr") return ins[i].Operand as string;
            return null;
        }

        private static string OffsetsToString(List<int> offs)
        {
            List<string> parts = new List<string>();
            for (int i = 0; i < offs.Count; i++) parts.Add("0x" + offs[i].ToString("X"));
            return string.Join(",", parts.ToArray());
        }

        public static void Clear()
        {
            skipped = faults = blocked = rewrites = 0;
        }

        public static string Report()
        {
            return "G1588 纯转译(无每调用点)｜序言改写=" + rewrites + "｜锚点未命中放行=" + blocked + "｜跳过记账=" + skipped + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1588 TryResolveRecursive 缩进串门(log==false)｜序言改写次数=" + rewrites +
                   "｜锚点未命中放行=" + blocked +
                   "｜判据故障=" + faults;
        }
    }
}
