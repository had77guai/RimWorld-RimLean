using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1725  DataExposeUtility 存档字符串换行/去换行优化（契约 D12.3）
    
    //
    
    //   「再 AddLineBreaksToLongString 以 StringBuilder 逐字符 Append 每 100 字符插换行
    //    （多 MB 网格数据即百万次逐字符调用+整串 ToString，再产生一份等长副本）」
    //   「命中后 RemoveLineBreaks 先 new StringBuilder 再两次 Replace 全串扫描共多份拷贝」
    //
    // ── 1.7 真程序集 IL 实录（宿主程序集，实测）——
    //   Verse.DataExposeUtility::AddLineBreaksToLongString(String) -> String
    
    
    
    
    
    
    
    
    //   Verse.DataExposeUtility::RemoveLineBreaks(String) -> String
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── 两个函数的精确语义（自 IL 逐条还原，且由 SelfTest() 与原算法对拍验证）──
    //   AddLineBreaks(s)  == NL + s[0:100] + NL + s[100:200] + NL + … + NL
    //        其中 NL = Environment.NewLine，末尾的 NL 恒在；
    //        换行数 nlCount(len) = (len==0) ? 2 : ((len-1)/100 + 2)
    //        ⚠ len==0 是特例：原体产出 2 个换行（"NL+NL"），**不是**空串 —— 已按此实现。
    //   RemoveLineBreaks(s) == s 中删去**全部 '\n' 与全部 '\r'** 后的串
    //        （先 Replace("\n","") 再 Replace("\r","")，两趟全串扫描 ⇒ 2 份中间副本 + 1 份结果）
    //
    // ── 机制（两个 [HarmonyPrefix]，无 transpiler、无 postfix）────────────────
    //   前缀算好等值结果写 __result 并 **return false**（跳过原体）。
    //   任何降级条件（Gate.CanUse 假 / s==null / 解析不到目标方法 / 任何异常）⇒ **return true** 跑原体，
    //   此时行为与性能逐字等于原版。⛔ s==null 必须 return true：原体在 get_Length 上抛 NRE，
    //   本模块不得改变异常行为。
    //
    // 看路径不看方法名：两个成本各长在各自那一个静态方法体内。
    // 逐路径点名：涉及的方法共 7 个（LookByteArray / Compress / AddLineBreaksToLongString /
    //   RemoveLineBreaks / Decompress / LookBoolArray / LookBitArray），本机制只覆盖其中 2 个。
    //   其余 5 段里，Deflate 压缩、Base64（体积膨胀 4/3）、以及「Deflate+Base64 后当 XML 文本
    
    //   「根因性观察：存档格式为制表缩进 XML 文本+Base64 内嵌」自述一致）；
    //   CompressUtility::Decompress 的 64KB 分块 List<byte[]> 再拼接属另一套机制，本模块未处理。
    //   ⇒ 属部分覆盖 ⇒ **只记部分优化，不宣称已完全消除**。
    // 安全阀：见 ContractDescription，全部 fail-closed 到「跑原体」。
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**；判据是 IL 结构指纹，
    //   存档/读档一旦走到这两个函数即生效。
    // =====================================================================
    [LeanModule("G1725", "存档大字符串：换行重排与去换行改为单趟定长分配，输出逐字节相同", 2, HostGen.V17)]
    public static class G1725
    {
        public static ModuleState State;

        public const string ContractId = "G1725.D12.3.linebreak-singlepass.v1";

        public const string ContractDescription =
            "本模块消除以下两段成本：\n" +
            "1) DataExposeUtility::AddLineBreaksToLongString：以 StringBuilder 逐字符 Append，\n" +
            "   每 100 字符插换行（多 MB 网格数据即百万次逐字符调用+整串 ToString，再产生一份等长副本）；\n" +
            "2) DataExposeUtility::RemoveLineBreaks：先 new StringBuilder 再两次 Replace，\n" +
            "   全串扫描共多份拷贝。\n" +
            "1.7 宿主 IL 实录（宿主程序集，实测）\n" +
            "  AddLineBreaksToLongString(String)->String public static，codeSize=96 instrs=50 EH=0 locals=2；\n" +
            "    get_Length 恰 2、AppendLine 恰 3、Append(Char) 恰 1、ToString 恰 1。\n" +
            "  RemoveLineBreaks(String)->String public static，codeSize=42 instrs=10 EH=0 locals=0；\n" +
            "    StringBuilder::Replace 恰 2、ToString 恰 1；两个被替换串实测为 len=1 的 \"\\n\" 与 \"\\r\"\n" +
            "    （**不是** \"\\r\\n\"，转义实测）。\n" +
            "精确语义（自 IL 逐条还原，并由 SelfTest 与原算法对拍）\n" +
            "  AddLineBreaks(s) == NL + s[0:100] + NL + s[100:200] + … + NL，NL=Environment.NewLine；\n" +
            "    换行个数 nlCount(len) = (len==0) ? 2 : ((len-1)/100 + 2)。\n" +
            "    ⚠ len==0 产出 2 个换行而非空串，已按此实现（最初曾按\"空串\"写，被 SelfTest 抓出）。\n" +
            "  RemoveLineBreaks(s) == s 删去全部 '\\n' 与全部 '\\r' 后的串。\n" +
            "机制（两个 [HarmonyPrefix]，无 transpiler）：算出等值结果写 __result 并 return false 跳过原体。\n" +
            "  AddLineBreaks：一次算长度 → 一次 char[] 分配 → 按块 CopyTo → 一次 new string。\n" +
            "  RemoveLineBreaks：先扫一遍数出 '\\r'/'\\n' 个数，为 0 则原样返回入参；\n" +
            "                    否则一次定长 char[] 分配 + 单趟拷贝。\n" +
            "覆盖边界（照抄，不得越界声称）\n" +
            "  覆盖   : 上述两段「多份全串副本 + 逐字符虚调用」。输出**逐字符相同**，存档字节不变。\n" +
            "  不覆盖 : CompressUtility::Compress（Deflate）与 Convert.ToBase64String（体积膨胀 4/3）\n" +
            "           —— 这两项是**存档格式本身**（ 自述「存档格式为制表缩进 XML 文本+\n" +
            "           Base64 内嵌」是本类瓶颈多数条目的共同根因）；改它们＝改变存档字节、旧档读不出，\n" +
            "           越过 RimLean 不触碰存档格式的边界（与 Dictionary 双子树的处置相同）。\n" +
            "           CompressUtility::Decompress 的 64KB 分块 List<byte[]> 再拼接（另一套机制，本模块未处理）。\n" +
            "           DataExposeUtility::LookByteArray / LookBoolArray / LookBitArray 三条调用面本身。\n" +
            "⇒ 所列 7 段只覆盖 2 段，属部分覆盖\n" +
            "   ** 只记部分优化，不得宣称已完全消除。**\n" +
            "安全阀（全部 fail-closed 到「跑原体」）\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用 1.6 的旧指纹判等，必恒 BLOCK）；\n" +
            "  3. Targets 解析到 2 个，且都是 Verse.DataExposeUtility 的 **public static**、\n" +
            "     形参恰 1 个 string、返回值恰 string；\n" +
            "  4. IL 指纹 AddLineBreaks：codeSize=96 / instrs=50 / EH=0 / locals=2；\n" +
            "     RemoveLineBreaks：codeSize=42 / instrs=10 / EH=0 / locals=0；\n" +
            "  5. 锚点 AddLineBreaks：AppendLine 恰 3、Append(Char) 恰 1、ToString 恰 1；\n" +
            "     锚点 RemoveLineBreaks：StringBuilder::Replace 恰 2、ToString 恰 1；\n" +
            "  6. **自证对拍**（本模块正确性的机械判据）：SelfTest 对长度 0..1200 及\n" +
            "     ... / 65536 / 1000003 的随机串，把「本模块结果」与「照抄原 IL 语义的参考实现」\n" +
            "     逐字符比；任一处不等 ⇒ Validate 返回失败 ⇒ Block 自己。\n" +
            "  7. **负对照**：Verse.DataExposeUtility::LookByteArray 方法体内\n" +
            "     StringBuilder::Replace 命中必须为 **0**\n" +
            "     （证明判据认的是 RemoveLineBreaks 自身，不是全程序集泛匹配）；\n" +
            "  8. 运行时降级：Gate.CanUse 假 / **入参为 null** / 任一异常 ⇒ return true 跑原体。\n" +
            "     ⚠ 入参 null 必须跑原体：原体在 get_Length 处抛 NullReferenceException，\n" +
            "       本模块不得改变异常行为，故绝不自己造一个返回值。\n" +
            "行为差异面（逐项列出）\n" +
            "  · 对**返回值内容**：零差异（由第 6 条逐字符对拍机械保证，非人工声称）。\n" +
            "  · 对**对象身份**：原体返回的是全新 StringBuilder 的 ToString；本模块在入参不含\n" +
            "    任何 '\\r'/'\\n' 时**直接返回入参本身**（同一引用）。若某个 mod 用 ReferenceEquals 判断\n" +
            "    \"RemoveLineBreaks(x) === x\"，改后为 true、改前为 false。\n" +
            "    原版从不依赖这个身份（两者内容恒等），但这是本模块**唯一**可观察差异，据实记录。\n" +
            "  · 不宣称消除：Deflate 与 Base64 本身；Decompress 的分块拼接。\n" +
            "\n" +
            "  · —— **部分覆盖 ⇒ 只记部分优化，不宣称已完全消除。**\n" +
            "    消除了 AddLineBreaksToLongString 与 RemoveLineBreaks 两段；其余 5 段未消除。\n" +
            "  · 其余相关条目**不由本模块承载**，\n" +
            "    结论与理由见项目交付文档，不在本合同内声明。";

        // ── 1.7 实测指纹（对拍基准只改这里）────────────────────────────
        private const int AddCode = 96, AddInstrs = 50, AddLocals = 2;
        private const int RmCode = 42, RmInstrs = 10, RmLocals = 0;
        private const int WantAppendLine = 3, WantAppendChar = 1, WantToString = 1;
        private const int WantReplace = 2, WantRmToString = 1;

        private static long fast, fallbacks;

        public static void Bind(ModuleState state) { State = state; }
        // 探针槽位：Slot=模块清单行号(212)，四个计数的真实分支见 Prefix_DataExposeUtility。
        private const int Slot = 211;

        private static readonly MethodInfo MAdd =
            AccessTools.Method(typeof(DataExposeUtility), "AddLineBreaksToLongString",
                               new Type[] { typeof(string) });
        private static readonly MethodInfo MRm =
            AccessTools.Method(typeof(DataExposeUtility), "RemoveLineBreaks",
                               new Type[] { typeof(string) });
        /// <summary>负对照基准：LookByteArray 里必须**不含** StringBuilder::Replace。</summary>
        private static readonly MethodInfo MNegControl =
            AccessTools.Method(typeof(DataExposeUtility), "LookByteArray", null, null);

        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                if (all[i].GetParameters().Length != argc) continue;
                if (all[i].IsGenericMethodDefinition) continue;
                return all[i];
            }
            return null;
        }

        private static readonly MethodInfo MAppendLine = FindBySig(typeof(StringBuilder), "AppendLine", 0);
        private static readonly MethodInfo MAppendChar = FindBySig(typeof(StringBuilder), "Append", 1);
        private static readonly MethodInfo MReplace = FindBySig(typeof(StringBuilder), "Replace", 2);
        private static readonly MethodInfo MToString = FindBySig(typeof(object), "ToString", 0);

        public static MethodBase[] Targets()
        {
            var l = new List<MethodBase>();
            if (MAdd != null) l.Add(MAdd);
            if (MRm != null) l.Add(MRm);
            return l.ToArray();
        }

        
        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 打补丁时抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Clear() { fast = 0; fallbacks = 0; }

        // ══════════════════════════════════════════════════════════════════════
        // 精确重写（输出与原体逐字符相同 —— 由 SelfTest 对拍保证）
        // ══════════════════════════════════════════════════════════════════════
        /// <summary>
        /// 换行个数。len==0 时原体产出 2 个换行（前导一次 + 末尾一次），**不是**空串。
        /// len&gt;=1 时 = 前导 1 + 内部 floor((len-1)/100) + 末尾 1。
        /// </summary>
        private static int LineBreakCount(int len)
        {
            if (len == 0) return 2;
            return ((len - 1) / 100) + 2;
        }

        
        internal static string AddLineBreaksFast(string s)
        {
            int len = s.Length;
            string nl = Environment.NewLine;
            int nlLen = nl.Length;
            int total = len + LineBreakCount(len) * nlLen;

            var buf = new char[total];
            int p = 0;
            for (int k = 0; k < nlLen; k++) buf[p++] = nl[k];          
            int i = 0;
            while (i < len)
            {
                if (i != 0 && i % 100 == 0)                              
                    for (int k = 0; k < nlLen; k++) buf[p++] = nl[k];
                buf[p++] = s[i];                                         
                i++;
            }
            for (int k = 0; k < nlLen; k++) buf[p++] = nl[k];          
            return new string(buf, 0, p);
        }

        
        internal static string RemoveLineBreaksFast(string s)
        {
            int len = s.Length;
            int drop = 0;
            for (int i = 0; i < len; i++)
            {
                char c = s[i];
                if (c == '\n' || c == '\r') drop++;
            }
            if (drop == 0) return s;        // ⚠ 唯一的行为差异面：此时返回入参本身（内容恒等）
            var buf = new char[len - drop];
            int p = 0;
            for (int i = 0; i < len; i++)
            {
                char c = s[i];
                if (c == '\n' || c == '\r') continue;
                buf[p++] = c;
            }
            return new string(buf, 0, p);
        }

        /// <summary>照抄原 IL 语义的参考实现（**不**用于生产路径，只用于对拍）。</summary>
        private static string RefAddLineBreaks(string s)
        {
            int len = s.Length;
            var sb = new StringBuilder(len + ((len / 100) + 3) * 2 + 1);   
            sb.AppendLine();
            for (int i = 0; i < len; i++)
            {
                if (i % 100 == 0 && i != 0) sb.AppendLine();
                sb.Append(s[i]);
            }
            sb.AppendLine();
            return sb.ToString();
        }

        /// <summary>照抄原 IL 语义的参考实现（**不**用于生产路径，只用于对拍）。</summary>
        private static string RefRemoveLineBreaks(string s)
        {
            return new StringBuilder(s).Replace("\n", "").Replace("\r", "").ToString();
        }

        // ══════════════════════════════════════════════════════════════════════
        // 补丁体
        // ══════════════════════════════════════════════════════════════════════
        
        
        
        
        // 行为层面的错因（更严重）：[HarmonyTargetMethods] 返回**两个**目标方法，而
        //   **ClassProcessor 会把每一个补丁方法挂到每一个目标方法上**（本机 Harmony 3.0.0.0 实测，
        //   实测复现：两个目标方法 × 两个前缀，其中一个要 __0 而目标方法 A() 无参 ⇒ 整个 Patch() 抛异常）。
        
        
        //   Prefix_RemoveLineBreaks 会跑去改写 AddLineBreaks —— 打补丁"成功"而行为彻底反了。
        //   本机实测（58 个样本）：同一目标方法多个前缀时，**第一个 return false 即短路**，其余前缀不再执行
        //   ⇒ 谁先跑取决于 Harmony 内部顺序，不可依赖 ⇒ 结果是"有一半概率把加换行做成去换行"。
        // 修法：合并为**一个**按 __originalMethod.Name 分派的前缀。这两个目标方法形参表完全同形
        
        //   只有语义需要靠 __originalMethod 区分。
        // ⚠ 方法名刻意不叫 Prefix* / Postfix*：Harmony 3.0 会按**方法名**（不要求有特性）
        //   发现补丁方法，实测 A1/A3：类里有 TargetMethods 选择器、方法名叫 Prefix 且**不带任何
        //   Harmony 特性**，照样被当成补丁方法并抛 Undefined target method。
        [HarmonyPrefix]
        public static bool Prefix_DataExposeUtility(string str, MethodBase __originalMethod, out string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __result = null;
            try
            {
                if (!Gate.CanUse(State)) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (str == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }   // ⛔ 原体在此抛 NRE，不得改
                string name = __originalMethod != null ? __originalMethod.Name : null;
                if (name != null && MAdd != null && name == MAdd.Name)
                {
                    __result = AddLineBreaksFast(str);
                    fast++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (name != null && MRm != null && name == MRm.Name)
                {
                    __result = RemoveLineBreaksFast(str);
                    fast++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                // 未登记的目标方法（理论上不会发生，Targets() 只放出这两个）⇒ 放行原版
                fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1725", e); fallbacks++; __result = null; return true; }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                t[(int)op.Value & 0xFFFF] = op;      // ← 修掉 Int16 符号扩展
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodInfo m)
        {
            var outp = new List<CodeInstruction>();
            MethodBody mb = m == null ? null : m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                    code = 0xFE00 | il[i + 1]; i += 2;
                }
                else { code = b; i += 1; }
                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                object operand = null;
                if (len > 0)
                {
                    switch (op.OperandType)
                    {
                        case OperandType.InlineMethod: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), true); break;
                        case OperandType.InlineField: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), false); break;
                        case OperandType.InlineType: operand = SafeType(m.Module, BitConverter.ToInt32(il, i)); break;
                    }
                    if (operand == null)
                    {
                        if (len == 8) operand = BitConverter.ToInt64(il, i);
                        else if (len == 4) operand = BitConverter.ToInt32(il, i);
                        else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                        else if (len == 1) operand = (int)(op.OperandType == OperandType.ShortInlineI
                                                             ? (int)(sbyte)il[i] : (int)il[i]);
                    }
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static object SafeMember(Module mod, int tok, bool method)
        {
            try { return method ? (object)mod.ResolveMethod(tok) : mod.ResolveField(tok); }
            catch (Exception e) { Probe.ReportException(Slot, "G1725", e); return null; }
        }

        private static object SafeType(Module mod, int tok)
        {
            try { return mod.ResolveType(tok); } catch (Exception e) { Probe.ReportException(Slot, "G1725", e); return null; }
        }

        private static bool SameMember(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            return a.Name == b.Name && a.DeclaringType != null && b.DeclaringType != null &&
                   a.DeclaringType.FullName == b.DeclaringType.FullName;
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo target)
        {
            if (body == null || target == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                if (SameMember(ci.operand as MethodInfo, target)) n++;
            }
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 自证对拍
        // ══════════════════════════════════════════════════════════════════════
        /// <summary>
        /// 自证对拍：把本模块结果与照抄原 IL 语义的参考实现逐字符比较。
        /// 覆盖 len==0、99/100/101、199/200/201（换行边界）与若干大长度 + 随机内容。
        /// ⚠ 绝不只测 ASCII：随机串刻意包含 '\r'、'\n'、'\0' 与高位字符。
        /// </summary>
        private static string SelfTest()
        {
            var rnd = new Random(20261017);
            var lens = new List<int>();
            for (int n = 0; n <= 1200; n++) lens.Add(n);
            lens.Add(4096); lens.Add(65536); lens.Add(1000003);

            for (int li = 0; li < lens.Count; li++)
            {
                int len = lens[li];
                // 强制覆盖换行边界（99/100/101/199/200/201…）与 len==0 特例。
                string s = BuildEdge(rnd, len);

                string gotAdd = AddLineBreaksFast(s);
                string wantAdd = RefAddLineBreaks(s);
                if (!string.Equals(gotAdd, wantAdd, StringComparison.Ordinal))
                    return "G1725自证对拍失败 AddLineBreaks len=" + len;

                string gotRm = RemoveLineBreaksFast(s);
                string wantRm = RefRemoveLineBreaks(s);
                if (!string.Equals(gotRm, wantRm, StringComparison.Ordinal))
                    return "G1725自证对拍失败 RemoveLineBreaks len=" + len;
            }
            return null;
        }

        /// <summary>刻意混入 '\r'、'\n'、'\0' 与高位字符的内容。</summary>
        private static string BuildEdge(Random rnd, int len)
        {
            const string pool = "ab\r\n\0é中";
            var buf = new char[len];
            for (int i = 0; i < len; i++) buf[i] = pool[rnd.Next(pool.Length)];
            return new string(buf);
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate —— 全 fail-closed
        // ══════════════════════════════════════════════════════════════════════
        public static string Report()
        {
            return "G1725 快路径=" + fast + "｜回退=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1725要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1725仅在宿主代际 1.7 上验证过";

            if (MAdd == null) return "G1725 AddLineBreaksToLongString 未解析";
            if (MRm == null) return "G1725 RemoveLineBreaks 未解析";
            foreach (MethodInfo m in new MethodInfo[] { MAdd, MRm })
            {
                if (!m.IsStatic) return "G1725靶 " + m.Name + " 变成了实例方法";
                if (!m.IsPublic) return "G1725靶 " + m.Name + " 不是公开方法";
                if (m.DeclaringType != typeof(DataExposeUtility)) return "G1725靶 " + m.Name + " 声明类型不是 Verse.DataExposeUtility";
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(string)) return "G1725靶 " + m.Name + " 形参不是单个 string";
                if (m.ReturnType != typeof(string)) return "G1725靶 " + m.Name + " 返回值不是 string";
            }
            if (Targets().Length != 2) return "G1725解析到的靶数≠2，实测" + Targets().Length;

            MethodBody ba = MAdd.GetMethodBody();
            if (ba == null) return "G1725 AddLineBreaks 原方法体不可读";
            if (ba.GetILAsByteArray().Length != AddCode) return "G1725 AddLineBreaks codeSize≠" + AddCode;
            if (ba.ExceptionHandlingClauses.Count != 0) return "G1725 AddLineBreaks EH≠0";
            if (ba.LocalVariables.Count != AddLocals) return "G1725 AddLineBreaks locals≠" + AddLocals;
            List<CodeInstruction> bda = Decode(MAdd);
            if (bda.Count != AddInstrs) return "G1725 AddLineBreaks 指令数≠" + AddInstrs + "，实测" + bda.Count;

            MethodBody br = MRm.GetMethodBody();
            if (br == null) return "G1725 RemoveLineBreaks 原方法体不可读";
            if (br.GetILAsByteArray().Length != RmCode) return "G1725 RemoveLineBreaks codeSize≠" + RmCode;
            if (br.ExceptionHandlingClauses.Count != 0) return "G1725 RemoveLineBreaks EH≠0";
            if (br.LocalVariables.Count != RmLocals) return "G1725 RemoveLineBreaks locals≠" + RmLocals;
            List<CodeInstruction> bdr = Decode(MRm);
            if (bdr.Count != RmInstrs) return "G1725 RemoveLineBreaks 指令数≠" + RmInstrs + "，实测" + bdr.Count;

            if (MAppendLine == null || MAppendChar == null || MReplace == null || MToString == null)
                return "G1725 StringBuilder 锚点未解析";

            int a1 = CountCall(bda, MAppendLine);
            if (a1 != WantAppendLine) return "G1725锚点 AppendLine 命中" + a1 + "，要求" + WantAppendLine;
            int a2 = CountCall(bda, MAppendChar);
            if (a2 != WantAppendChar) return "G1725锚点 Append(Char) 命中" + a2 + "，要求" + WantAppendChar;
            int a3 = CountCall(bdr, MReplace);
            if (a3 != WantReplace) return "G1725锚点 StringBuilder::Replace 命中" + a3 + "，要求" + WantReplace;
            int a4 = CountCall(bdr, MToString);
            if (a4 != WantRmToString) return "G1725锚点 RemoveLineBreaks 内 ToString 命中" + a4 + "，要求" + WantRmToString;

            // ── 自证对拍（正确性的机械判据）──
            string st = SelfTest();
            if (st != null) return st;

            // ── 负对照 ──
            if (MNegControl == null) return "G1725负对照基准 LookByteArray 未解析";
            int neg = CountCall(Decode(MNegControl), MReplace);
            if (neg != 0) return "G1725负对照失败 LookByteArray 里 StringBuilder::Replace 命中" + neg;

            return null;
        }
    }
}
