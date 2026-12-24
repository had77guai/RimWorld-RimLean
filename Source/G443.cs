using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.ColoredText.Colorize 富文本包装每次调用分配 **三样**，
    //   其中两样（颜色→HTML 串、String.Format 的 object[2] 参数数组）与传入的文本**完全无关**，
    //   属于纯粹可缓存的重复工作。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll）──
    
    
    
    
    
    
    
    //   ⇒ 分配① = ToHtmlStringRGBA 的结果串；分配② = String.Format(String,Object,Object)
    //     的隐式 **object[2] 参数数组**；分配③ = 拼好的结果串。
    //     其中 ①② **只依赖 Color，与 text 无关**，可跨调用复用。
    //
    
    
    
    
    
    
    //   ⇒ TaggedString 重载**自身零分配**（不 new 任何东西，只是转发）。
    //     故只补丁 String 重载，即**同时**覆盖两个点名重载的全部 Colorize 自有成本。
    //
    // ── 输出等价性 ───────────────────────────────────────────────────────────
    //   String.Format("<color=#{0}>{1}</color>", html, text)
    //     ≡ "<color=#" + html + ">" + text + "</color>"
    
    //   故上式与原版输出**逐字节相同**。本模块只把 ①② 换成缓存、③④ 合成一次 concat。
    //
    // ── 消费面（自证扫描，分母已报）──────────────────────────────────────────
    //   Colorize 全库调用点 ≥ 41（SCANNED_BODIES=72641，DECODE_FAIL=0），已覆盖条目点名的全部调用点。
    
    
    
    
    
    //   另有 GeneDef::GetDescriptionFull（11 处）、Hediff 系 TipStringExtra 等。
    //   ⇒ Colorize 是这一族标签链的**唯一收口**，改它即逐条覆盖，无需动任何调用点。
    //   ⚠ 既有记录称该链「每帧被选中 pawn 的 InspectPane / ColonistBar / 悬停标签消费」；
    //     本模块只消除 Colorize 自身的三次分配中的两次 + 合并第三次，**不触碰** Pawn 侧的
    //     LabelPrefix + Name.ToStringShort 字符串串联（那是另一处、且不在本条点名方法内），
    //     收益按此收窄，不夸大。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // Harmony **prefix**（不是 transpiler）：按 Color 的四通道位模式缓存前缀串。
    
    //   原体只有 6 条指令且语义完全由「格式化串 + 两个实参」决定，跳过后语义由 concat 承担。
    //
    // R1（看路径不看方法名）：本条点名 Colorize 这一个方法（两个重载）。成本**完全长在方法体内**，
    //   TaggedString 重载又只是转发到 String 重载 ⇒ 改 String 重载即逐条覆盖两个点名重载。
    //
    
    //   本模块把该面从「每次 3 次分配」降到「每次 1 次分配」（仅结果串）⇒ **完整覆盖**。
    //   ⚠ Pawn.LabelNoCount/LabelShort 自身的串联属另条记录的字符串拼接面，
    //     其点名方法不在 Colorize 内、本模块也不声称覆盖，已在报告「未查清」列明。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐条列出。
    //
    // R4（生效性判据）：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据是
    //   「按 Color 位模式的缓存命中」，与任何 tick/帧常量无关。
    //   缓存键 = Color 的四通道位模式组合；实际 UI 调色板取值有限，
    //   另设 512 条硬上限，超限即整表丢弃重建 ⇒ 任何情况下都不无界增长。
    [LeanModule("G443", "ColoredText.Colorize 颜色前缀缓存", 2, HostGen.V17), HarmonyPatch]
    public static class G443
    {
        public static ModuleState State;
        public const string ContractId = "G443.D13.1.colorize-html-prefix-cache.v1";

        public const string ContractDescription =
            "本模块覆盖 ColoredText.Colorize 的**部分**重复分配（前缀串与参数数组复用，结果串仍每次新建）\n"
            + "（覆盖度说明：部分覆盖；模块归属保留本模块，完整覆盖需另行评估）\n" +
            "⚠ 跨维度同一成本追加登记（2026-10-17 补充）\n" +
            "登记的是同一段 ColoredText.Colorize 颜色前缀缓存 ⇒ 本模块消的正是它。\n" +
            "该条**仍按未开始优化登记**（核对的是「机制实质重复」而非「成本全量覆盖」）；\n" +
            "此处只登记**成本归属**，不改最终状态；改判须先过全覆盖判定。\n" +
            "依据：IL 实读 + 运行期实测通过（校验与放行均正常）。\n" +
            "Pawn 标签链每帧新分配字符串，其中 Colorize 富文本包装每次调用分配三样。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll）\n" +
            "  Colorize(String,Color)  codeSize=18 / 6 条\n" +
            "    IL ldstr \"<color=#{0}>{1}</color>\"\n" +
            "    IL call ColorUtility::ToHtmlStringRGBA(Color)  ← 分配①（只依赖 Color）\n" +
            "    IL call String::Format(String,Object,Object)   ← 分配②object[2] + ③结果串\n" +
            "  Colorize(TaggedString,Color)  codeSize=14 / 5 条：ldarga.s → TaggedString::Resolve\n" +
            "    → ldarg.1 → call Colorize(String,Color) → ret  ⇒ **自身零分配，纯转发**。\n" +
            "改什么：Harmony prefix 按 Color 四通道位模式缓存 \"<color=#RRGGBBAA>\" 前缀，\n" +
            "  命中后一次 string.Concat 拼出结果。原体 6 条指令、语义全由「格式化串 + 两实参」决定。\n" +
            "  输出等价性：String.Format(\"<color=#{0}>{1}</color>\", html, text) 与\n" +
            "  \"<color=#\"+html+\">\"+text+\"</color>\" 逐字节相同（{0}/{1} 是纯占位替换，实参为 string）。\n" +
            "  ⇒ 分配从每次 3 次（html 串 + object[2] + 结果串）降到每次 1 次（仅结果串）。\n" +
            "消费面（自证扫描，Colorize 全库调用点 ≥41；SCANNED_BODIES=72641 DECODE_FAIL=0）\n" +
            "  Colorize 是 Pawn 标签链的**唯一收口**，逐条核对到 IL 偏移\n" +
            "    Pawn::get_LabelNoCount @IL；get_LabelNoCountColored @IL/.../...；\n" +
            "    get_NameShortColored @IL；get_NameFullColored @IL；另有 GeneDef/Hediff 等。\n" +
            "  ⇒ 改这一个方法即覆盖全部调用点，无需改动任何调用点。\n" +
            "安全阀\n" +
            "  1. 锚点①：Colorize(String,Color) 指令条数必须恰为 6 —— 不符即 Block 自己；\n" +
            "  2. 锚点②：其内 ColorUtility::ToHtmlStringRGBA 恰 1、String::Format 恰 1 ——\n" +
            "     这两处正是本模块所替换的两次分配，命中数 ≠1 即语义前提已变；\n" +
            "  3. 锚点③（负对照）：Colorize(TaggedString,Color) 内上述两个成员命中数必须为 **0**。\n" +
            "     它同时证明两件事：判据能失败（不是「怎么数都对」），以及 TaggedString 重载\n" +
            "     确实只是转发、不自带 Colorize 成本 ⇒ 只补 String 重载即覆盖两个点名重载；\n" +
            "  4. text 为 null ⇒ return true 原样放行（让 String.Format 抛它原本会抛的异常，\n" +
            "     不吞异常、不改写异常类型）；\n" +
            "  5. ToHtmlStringRGBA 抛异常 ⇒ faults++ 并 return true 原样放行；\n" +
            "  6. 缓存键 = Color 四通道位模式四元组（逐通道整位模式等值，防移位 OR 碰撞）；设 512 条硬上限，超限整表丢弃重建，\n" +
            "     任何情况下都不无界增长；本模块只读缓存、从不写入缓存里的前缀串。";

        private static int hits, misses, faults, rebuilds;
        private const int Slot = 103;
        private static Dictionary<ColorKey, string> s_prefixCache;

        private const int CacheHardCap = 512;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // 只补 String 重载：TaggedString 重载自身零分配、纯转发（见锚点③）。
            MethodBase t = AccessTools.Method(typeof(ColoredText), "Colorize",
                                            new Type[] { typeof(string), typeof(Color) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点：prefix ─────────────────────────────────────────────────────
        private static bool Prefix(string s, Color color, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }      // 降级门：原样放行
            try
            {
                if (s == null) { if (meter) ModuleProbe.Miss(Slot); return true; }         // 交给原版抛它原本的异常
                ColorKey key = PackColor(color);
                string open;
                if (s_prefixCache == null) s_prefixCache = new Dictionary<ColorKey, string>();
                if (!s_prefixCache.TryGetValue(key, out open))
                {
                    open = "<color=#" + UnityEngine.ColorUtility.ToHtmlStringRGBA(color) + ">";
                    if (s_prefixCache.Count >= CacheHardCap) { s_prefixCache.Clear(); rebuilds++; }
                    s_prefixCache[key] = open;
                    misses++;
                }
                else hits++;
                // String.Format("<color=#{0}>{1}</color>", html, text) 的逐字节等价展开
                __result = string.Concat(open, s, "</color>");
                if (meter) ModuleProbe.Hit(Slot);
                return false;                          // 跳过原方法体
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G443.Colorize前缀缓存/" + Gate.Desc(e));
                return true;                           // 原样放行原版
            }
        }

        /// <summary>把 Color 的四个单精度通道按位模式组成四元组缓存键。</summary>
        
        private static ColorKey PackColor(Color c)
        {
            return new ColorKey(
                BitConverter.SingleToInt32Bits(c.r),
                BitConverter.SingleToInt32Bits(c.g),
                BitConverter.SingleToInt32Bits(c.b),
                BitConverter.SingleToInt32Bits(c.a));
        }

        private struct ColorKey : IEquatable<ColorKey>
        {
            private readonly int rBits, gBits, bBits, aBits;

            public ColorKey(int r, int g, int b, int a)
            {
                rBits = r; gBits = g; bBits = b; aBits = a;
            }

            public bool Equals(ColorKey other)
            {
                return rBits == other.rBits && gBits == other.gBits
                    && bBits == other.bBits && aBits == other.aBits;
            }

            public override bool Equals(object obj)
            {
                return obj is ColorKey && Equals((ColorKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = rBits;
                    h = h * 397 ^ gBits;
                    h = h * 397 ^ bBits;
                    h = h * 397 ^ aBits;
                    return h;
                }
            }
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        private const int ExpectedInstr = 6;

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G443要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G443宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(ColoredText), "Colorize",
                                                new Type[] { typeof(string), typeof(Color) });
            if (self == null)
                return "G443原Verse.ColoredText.Colorize(String,Color)缺失（补丁目标不存在）";
            if (self.DeclaringType == null || self.DeclaringType.FullName != "Verse.ColoredText")
                return "G443负对照：Colorize 解析到了非预期的宿主类型 " +
                       (self.DeclaringType == null ? "<null>" : self.DeclaringType.FullName);

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G443原Colorize IL 解码失败：" + why;
            if (body.Count != ExpectedInstr)
                return "G443原Colorize(String,Color) 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 6；不符说明方法体已变，须重新取证）";

            // 锚点②：两次被替换的分配各恰 1。
            MethodBase mToHtml = AccessTools.Method(typeof(UnityEngine.ColorUtility), "ToHtmlStringRGBA",
                                                   new Type[] { typeof(Color) });
            if (mToHtml == null) return "G443锚点②失败：ColorUtility.ToHtmlStringRGBA(Color) 解析失败";
            MethodBase mFormat = AccessTools.Method(typeof(string), "Format",
                                                   new Type[] { typeof(string), typeof(object), typeof(object) });
            if (mFormat == null) return "G443锚点②失败：String.Format(String,Object,Object) 解析失败";

            int nHtml = G240.CountCall(body, mToHtml, OpCodes.Call) + G240.CountCall(body, mToHtml, OpCodes.Callvirt);
            int nFmt = G240.CountCall(body, mFormat, OpCodes.Call) + G240.CountCall(body, mFormat, OpCodes.Callvirt);
            if (nHtml != 1) return "G443锚点② ToHtmlStringRGBA 命中数=" + nHtml + "，要求1";
            if (nFmt != 1) return "G443锚点② String.Format 命中数=" + nFmt + "，要求1";

            // 锚点③（负对照）：TaggedString 重载里这两个成员必须为 0。
            //   既证明判据能失败，也证明该重载是纯转发 ⇒ 只补 String 重载即覆盖两个点名重载。
            MethodBase tagged = AccessTools.Method(typeof(ColoredText), "Colorize",
                                                   new Type[] { typeof(TaggedString), typeof(Color) });
            if (tagged == null)
                return "G443锚点③失败：Colorize(TaggedString,Color) 重载缺失（点名方法之一不见了）";
            List<G240.Ins> tb; string why2;
            if (!TryDecode(tagged, out tb, out why2)) return "G443锚点③ TaggedString 重载 IL 解码失败：" + why2;
            int nHtmlT = G240.CountCall(tb, mToHtml, OpCodes.Call) + G240.CountCall(tb, mToHtml, OpCodes.Callvirt);
            int nFmtT = G240.CountCall(tb, mFormat, OpCodes.Call) + G240.CountCall(tb, mFormat, OpCodes.Callvirt);
            if (nHtmlT != 0)
                return "G443负对照失败：Colorize(TaggedString,Color) 内 ToHtmlStringRGBA 命中数=" + nHtmlT + "，要求0";
            if (nFmtT != 0)
                return "G443负对照失败：Colorize(TaggedString,Color) 内 String.Format 命中数=" + nFmtT + "，要求0";

            // 锚点③b：TaggedString 重载必须**转发**到 String 重载，否则「只补 String 重载
            //   即覆盖两个点名重载」的前提不成立。
            MethodBase strOverload = AccessTools.Method(typeof(ColoredText), "Colorize",
                                                        new Type[] { typeof(string), typeof(Color) });
            int nFwd = G240.CountCall(tb, strOverload, OpCodes.Call) +
                       G240.CountCall(tb, strOverload, OpCodes.Callvirt);
            if (nFwd != 1)
                return "G443锚点③b：TaggedString 重载内对 String 重载的转发命中数=" + nFwd +
                       "，要求1（转发链断裂 ⇒ 须重新评估补丁目标）";

            // 锚点④（防回归硬断言）：旧 uint 移位 OR 键的报告碰撞对在新四元组键下必须可区分，
            //   且同色键必须自等；任一不符即 Block，防键逻辑回退为碰撞成键。
            Color colA = new Color(
                BitConverter.Int32BitsToSingle(0x3F800000),
                BitConverter.Int32BitsToSingle(0x3F000000), 0f, 0f);
            Color colB = new Color(
                0f, BitConverter.Int32BitsToSingle(0x3F800000), 0f,
                BitConverter.Int32BitsToSingle(0x00100000));
            if (PackColor(colA).Equals(PackColor(colB)))
                return "G443锚点④失败：报告碰撞对颜色键相等（四元组键失效，须重新评估成键逻辑）";
            if (!PackColor(colA).Equals(PackColor(colA)))
                return "G443锚点④失败：同色颜色键不自等（ColorKey.Equals 失效）";

            // ★机制可生效性：ColorUtility 必须真的能产出 HTML 串。
            string probe = UnityEngine.ColorUtility.ToHtmlStringRGBA(Color.white);
            if (string.IsNullOrEmpty(probe))
                return "G443机制自检：ColorUtility.ToHtmlStringRGBA(Color.white) 返回空，颜色前缀不可用";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = rebuilds = 0;
            s_prefixCache = null;
        }

        public static string Diagnostics()
        {
            return "G443 前缀缓存命中=" + hits + "｜首次构建=" + misses +
                "｜判据故障=" + faults + "｜缓存整表重建=" + rebuilds +
                "｜Colorize 指令条数指纹=" + ExpectedInstr;
        }

        public static string Report()
        {
            return "G443 前缀缓存命中=" + hits + "｜首次构建=" + misses + "｜判据故障=" + faults + "｜缓存整表重建=" + rebuilds + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G443", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G443", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G443", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G443", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G443", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
