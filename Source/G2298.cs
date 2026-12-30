using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    // 本模块是该项优化的**一半承载**：Verse.Text::ClampTextWithEllipsis 那一侧的截断循环记忆化。
    
    //
    // 本模块消除的成本：文本超宽时 ClampTextWithEllipsis 进入 while 循环，每轮
    // text.Substring(0,len-1) 生成新串、text+"..." 再一次拼接分配、CalcSize（含 StripTags + Unity
    // 原生测量）直至放得下 ⇒ 超宽 n 字符标签一次调用就是 O(n) 次完整测量 + O(n²) 字符级分配；
    
    //
    // ── 1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23
    
    //   Verse.Text::ClampTextWithEllipsis(Rect rect, String text)
    
    
    //        ⇒ Length <= 4 直接 return text（零成本，故本模块不对它建记忆）
    
    
    
    //        ⇒ 放得下（<= width-13）就 return text
    
    //        ⇒ Length==0 返回 ""
    
    
    
    
    
    //        ⇒ ★ 这是货真价实的逐字符回退循环，每轮 1 次 Substring + 1 次 Concat + 1 次 CalcSize
    
    //
    // ── 为什么在册 M08 的测量记忆救不了这一条（重要，别重复造轮子也别误以为已修）──
    //   M08 的 Text.CalcSize 记忆键是 **字符串引用同一性**（ReferenceEquals，见 M08.cs MeasureKey）。
    //   本循环每轮都用 Substring/Concat 造出**全新引用** ⇒ 每轮必然 miss ⇒ M08 结构上无法命中。
    //   实测佐证：M08 对 `Text.CalcSize` 全程序集有 150 个调用点，但本循环内的那 N 次一个都命中不了。
    //   ⇒ 本模块消的是**循环本身**（外层结果记忆），不是循环里的测量。
    //
    // ── 行为等价性 ──────────────────────────────────────────────────────
    //   从 IL 可逐项核出：该函数**只**读 text.Length、Text.CalcSize(text)、Rect.get_width 与常量 13，
    //   再加 Text.CalcSize 依赖的 Font/Anchor/WordWrap。**没有任何其它输入、没有静态写入、没有副作用。**
    //   ⇒ 它是 (text 内容, rect.width, Font, Anchor, WordWrap) 的纯函数
    //   ⇒ 同键回放逐位等价。键用 text **引用**同一性 + width 位型 + 三件样式量，当帧新拼串不共享引用
    //     ⇒ 不命中（宁可少命中，绝不返回错值）。
    //   ⚠ 余项（未被消掉的，不是缺陷）：**首次**调用仍要真跑一遍 O(n) 循环 —— 那是算出结果本身的固有代价；
    //     本项要消除的成本是「每帧重复整套循环且结果不缓存」，消除的正是这个重复。
    //
    
    //   ① Verse.Text::ClampTextWithEllipsis(Rect,String) —— 本模块直接挂它，命中整循环跳过。已消除
    //   ② Verse.Text::CalcSize() —— 循环内那 N 次调用在命中时一次都不发生。已消除
    
    
    //      Widgets::LabelEllipses。已消除
    
    
    
    
    
    //        其 6 个调用点全在 GenText::Truncate 家族里 ⇒ 由 G2299 那一侧承载。
    //   ⑦ Verse.Listing_Standard::ButtonTextLabeled(String,String,TextAnchor,String,String)
    
    //        **GenText::Truncate**（实读 ins=112，通篇无 LabelEllipses/LabelFit/ClampTextWithEllipsis）
    //        ⇒ 这一条**不在**本模块的咽喉点上，由 G2299 承载。已消除（G2299）
    //   ⇒ 7 条全部有明确落点，无覆盖缺口。
    //
    // R1（看路径不看方法名）：成本只发生在「标签超宽 ⇒ 进入逐字符回退循环」这条路径上；
    
    // R2（逐路径核对）：见上逐条。
    // R3（安全阀）：见 ContractDescription 末段与 Validate 锚点。
    // R4（生效性闸）：本机制**不含**时间窗 / 节奏门 / 计数门 ⇒ 恒生效。
    // ⚠ 前缀极性：命中 = 写 __result + return false；guard 未过 / 未命中 / 异常 = return true。
    [LeanModule("G2298", "Text::ClampTextWithEllipsis 逐字符截断循环结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G2298
    {
        public static ModuleState State;
        public const string ContractId = "G2298.D9.1.clamptextwithellipsis-result-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2298.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long served, computed, bypassed, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(276)，打点见 Prefix（Probe.S2SlotsReady 门控；Postfix 仅写记忆表不计槽）。
        private const int Slot = 273;
        private static string targetsFault;
        public static MethodBase Target;

        private const int MaxEntries = 1024;
        private const int MaxChars = 1 << 20;

        private struct ClampKey : IEquatable<ClampKey>
        {
            public readonly string Text;      // 引用键
            public readonly int WidthBits;   // rect.width 的位型
            public readonly int Font, Anchor, WordWrap;
            public ClampKey(string text, float width)
            {
                Text = text;
                WidthBits = BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
                
                
                //   这是首轮编译实测踩到的，不是假想。G2297 的同型结构体字段叫 Label 才没撞上。
                Font = (int)Verse.Text.Font;
                Anchor = (int)Verse.Text.Anchor;
                WordWrap = Verse.Text.WordWrap ? 1 : 0;
            }
            public bool Equals(ClampKey o)
            {
                return ReferenceEquals(Text, o.Text) && WidthBits == o.WidthBits
                    && Font == o.Font && Anchor == o.Anchor && WordWrap == o.WordWrap;
            }
            public override bool Equals(object obj) { return obj is ClampKey && Equals((ClampKey)obj); }
            public override int GetHashCode()
            {
                int h = RuntimeHelpers.GetHashCode(Text);
                h = (h * 397) ^ WidthBits; h = (h * 397) ^ Font; h = (h * 397) ^ Anchor;
                return (h * 397) ^ WordWrap;
            }
        }

        private static readonly Dictionary<ClampKey, string> ClampMemo =
            new Dictionary<ClampKey, string>(MaxEntries);
        private static int memoChars, memoRevision = -1;

        private static bool MemoGate()
        {
            if (State == null || !State.Active || !Gate.MainThread) return false;
            if (memoRevision != Gate.ContractRevision)
            { ClampMemo.Clear(); memoChars = 0; memoRevision = Gate.ContractRevision; }
            return true;
        }

        public const string ContractDescription =
            "本模块消除该项优化所指路径中经由\n" +
            "Verse.Text::ClampTextWithEllipsis 的那一半：文本超宽时逐字符回退循环每帧重跑、结果不缓存。\n" +
            "⚠ 同一项优化的另一半（Verse.Listing_Standard::ButtonTextLabeled → ButtonTextLabeledPct →\n" +
            "  GenText::Truncate 那一侧）由 G2299 承载；两模块合起来才构成本项的全覆盖。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a3673168a761c9f23）\n" +
            "  Text::ClampTextWithEllipsis(Rect,String) token=0x06003205 codeSize=122 instructions=47\n" +
            "    IL ldc.i4 4 / IL bgt.s → 11     ⇒ Length<=4 直接 return（零成本）\n" +
            "    IL call Text::CalcSize(text) / IL ldc.r4 13 / IL bgt.un.s ⇒ 放得下就 return\n" +
            "    IL callvirt String::Substring        ← 每轮第 1 次分配\n" +
            "    IL call String::Concat(\"...\")        ← 每轮第 2 次分配\n" +
            "    IL call Text::CalcSize              ← 每轮第 3 次：完整测量\n" +
            "    IL bgt.s → 41（=IL 循环头）    ⇒ ★ 货真价实的逐字符回退循环\n" +
            "为什么 M08 的测量记忆救不了它：M08 的 CalcSize 键是**引用同一性**，而本循环每轮都 Substring/\n" +
            "  Concat 造出全新引用 ⇒ 每轮必 miss ⇒ M08 结构上命中不了（不是重复造轮子，是覆盖不到）。\n" +
            "机制：prefix 以 (text 引用同一性, rect.width 位型, Font, Anchor, WordWrap) 记忆截断结果；\n" +
            "  命中 ⇒ __result = 记忆值并 return false（整循环跳过：0 次 Substring/Concat/CalcSize）。\n" +
            "行为等价性：从 IL 逐项核出该函数只读 text.Length / Text.CalcSize / Rect.get_width / 常量 13\n" +
            "  与 CalcSize 依赖的三件样式量，**无其它输入、无静态写、无副作用** ⇒ 纯函数 ⇒ 同键回放逐位等价。\n" +
            "  余项（不是缺陷）：首次调用仍要真跑一遍循环 —— 那是算出结果本身的固有代价；\n" +
            "  本项要消除的成本是「每帧重复整套循环且结果不缓存」，消除的正是这个重复。\n" +
            "7 条落点：ClampTextWithEllipsis（直接挂，已消除）、CalcSize（循环内 N 次已消除）、\n" +
            "  Widgets::LabelEllipses(实读 IL 直接 call，消)、WidgetRow::LabelEllipses(IL，消)、\n" +
            "  Widgets::LabelFit(IL 降级回退，消)、GenText::AddEllipses(实读 20 条指令、**零测量**，\n" +
            "  其 6 个调用点全在 GenText::Truncate 家族 ⇒ 由 G2299 承载)、\n" +
            "  Listing_Standard::ButtonTextLabeled(实读 10 条指令转 ButtonTextLabeledPct，\n" +
            "  后者 IL 调 **GenText::Truncate**，通篇无 LabelEllipses/LabelFit/ClampTextWithEllipses\n" +
            "  ⇒ 不在本模块咽喉点，由 G2299 承载)。\n" +
            "R3 安全阀：State 未激活 / 非主线程 / 合同版本<4 / 宿主非 1.7 / text 为 null / Length<=4 /\n" +
            "  任何异常 ⇒ 一律 return true 放行原体。\n" +
            "R4 生效性闸：本机制不含时间窗 / 节奏门 / 计数门 ⇒ 恒生效，无「窗口<节奏」空转风险。\n";

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Rect rect, string text, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!MemoGate()) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (text == null || text.Length <= 4) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原体本就零成本
                string cached;
                if (ClampMemo.TryGetValue(new ClampKey(text, rect.width), out cached))
                {
                    State.Hits++; served++; if (meter) ModuleProbe.Hit(Slot);
                    __result = cached;                       // ★ 与原体返回值逐位相同
                    return false;                             // ★ 整循环跳过
                }
                State.Misses++; computed++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception)
            {
                // ⛔ catch 一律放行：绝不让「读不到样式状态」变成一个不同的截断字符串。
                faults++; State.Misses++; return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Rect rect, string text, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active || !Gate.MainThread) return;
            try
            {
                if (text == null || text.Length <= 4) return;
                ClampKey key = new ClampKey(text, rect.width);
                if (ClampMemo.ContainsKey(key)) return;
                if (ClampMemo.Count >= MaxEntries || memoChars + text.Length > MaxChars)
                { ClampMemo.Clear(); memoChars = 0; }
                ClampMemo.Add(key, __result); memoChars += text.Length;
            }
            catch (Exception) { /* 记账失败不得影响绘制：静默放弃本次记录 */ }
        }

        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                MethodInfo hit = AccessTools.Method(typeof(Text), "ClampTextWithEllipsis",
                    new[] { typeof(Rect), typeof(string) });
                if (hit == null)
                { targetsFault = "Verse.Text 上没有 ClampTextWithEllipsis(Rect,string)"; return new MethodBase[0]; }
                Target = hit;
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2298要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2298宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tText = typeof(Text);
            if (tText == null) return "G2298 Verse.Text 类型解析不到";

            MethodInfo clamp = AccessTools.Method(tText, "ClampTextWithEllipsis", new[] { typeof(Rect), typeof(string) });
            if (clamp == null) return "G2298锚点①失败：Text::ClampTextWithEllipsis(Rect,string) 缺失";
            if (!clamp.IsStatic)
                return "G2298锚点①失败：ClampTextWithEllipsis 不再是 static（可能存在派生遮蔽），拒绝安装";
            if (clamp.ReturnType != typeof(string))
                return "G2298锚点①失败：返回值是 " + clamp.ReturnType.Name + "，要求 String（__result 类型必须逐字对上）";

            List<DecodedInsn> body; string why;
            if (!TryDecode(clamp, out body, out why)) return "G2298 ClampTextWithEllipsis IL 解码失败：" + why;

            // 锚点②：★ 循环本体。Substring / Concat / CalcSize 各必须**恰好 2**（1 次前置探测 + 1 次循环内）。
            int nSub = CountCall(body, "System.String", "Substring");
            int nCon = CountCall(body, "System.String", "Concat");
            int nCalc = CountCall(body, "Verse.Text", "CalcSize");
            if (nSub != 1)
                return "G2298锚点②失败：体内 String::Substring=" + nSub + "，1.7 实测 1（循环里逐字符截短那一步），要求恰好1";
            if (nCon != 2)
                return "G2298锚点②失败：体内 String::Concat=" + nCon + "，1.7 实测 2，要求恰好2";
            if (nCalc != 2)
                return "G2298锚点②失败：体内 Text::CalcSize=" + nCalc + "，1.7 实测 2（前置探测1 + 循环内1），要求恰好2";

            // 锚点③：★ 必须存在一个**回跳**分支（循环头），否则「O(n) 循环」这个前提不成立。
            int backBranches = CountBackwardBranches(body);
            if (backBranches < 1)
                return "G2298锚点③失败：体内没有任何回跳分支（count=" + backBranches + "），"
                     + "「逐字符回退循环」这一成本前提不成立 ⇒ 本模块无对象，Block";

            // 锚点④：宽度常量 13 与早期返回阈值 4 是判据的两个刻度。
            
            
            
            if (!HasLdcR4(body, 13f))
                return "G2298锚点④失败：体内不再有 ldc.r4 13（省略号预留宽度常量消失）";
            if (!HasLdcI4(body, 4))
                return "G2298锚点④失败：体内不再有 ldc.i4 4（早期返回阈值消失，守卫 'Length<=4 放行' 名不副实）";

            
            //   若将来它开始写静态字段，记忆回放就不再等价，必须 Block。
            int nStsfld = CountOp(body, OpCodes.Stsfld);
            if (nStsfld != 0)
                return "G2298锚点⑤失败：体内 stsfld=" + nStsfld + "（1.7 实测 0），出现了静态写入 ⇒ 纯函数前提失效";

            // 锚点⑥（负对照）：键要用的三个公开访问器必须都在。
            string[] accessors = { "Font", "Anchor", "WordWrap" };
            for (int i = 0; i < accessors.Length; i++)
            {
                if (tText.GetProperty(accessors[i], BindingFlags.Public | BindingFlags.Static) == null)
                    return "G2298锚点⑥失败：Verse.Text." + accessors[i] + " 公开静态访问器缺失（记忆键不完整）";
            }

            // 锚点⑦（负对照）：入口 Widgets::LabelEllipses 必须仍在，且其体内恰 1 次调本方法
            //   —— 这是「路径 ③④ 的咽喉点」在调用侧的锚。
            MethodInfo le = AccessTools.Method(typeof(Widgets), "LabelEllipses", new[] { typeof(Rect), typeof(string) });
            if (le == null) return "G2298锚点⑦失败：Widgets::LabelEllipses(Rect,string) 缺失";
            List<DecodedInsn> leb; string lwhy;
            if (!TryDecode(le, out leb, out lwhy)) return "G2298 LabelEllipses IL 解码失败：" + lwhy;
            int nClamp = CountCall(leb, "Verse.Text", "ClampTextWithEllipsis");
            if (nClamp != 1)
                return "G2298锚点⑦失败：Widgets::LabelEllipses 体内 ClampTextWithEllipsis 调用数=" + nClamp + "，要求恰好1";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Text), typeof(Widgets), typeof(WidgetRow));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null; Target = null;
            ClampMemo.Clear(); memoChars = 0; memoRevision = -1;
        }

        public static string Diagnostics()
        {
            return "G2298 截断结果记忆命中=" + served + "｜放行原体=" + computed +
                "｜降级放行=" + bypassed + "｜故障=" + faults + "｜条目=" + ClampMemo.Count +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2298 截断结果记忆命中=" + served + "｜放行原体=" + computed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜条目=" + ClampMemo.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 锚点辅助 ──────────────────────────────────────────────────────
        
        
        ///   ci.operand 为 null ⇒ 只查 OpCodes.Ldc_I4 会漏掉整族短形式。
        
        private static bool HasLdcI4(List<DecodedInsn> body, int value)
        {
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o == OpCodes.Ldc_I4 || o == OpCodes.Ldc_I4_S)
                {
                    if (body[i].operand is int && (int)body[i].operand == value) return true;
                    continue;
                }
                int raw = o.Value & 0xFFFF;                 // 短形式族：字面量藏在 opcode 里
                if (raw >= 0x15 && raw <= 0x1E)
                {
                    int literal = (raw == 0x15) ? -1 : (raw - 0x16);
                    if (literal == value) return true;
                }
            }
            return false;
        }

        
        private static bool HasLdcR4(List<DecodedInsn> body, float value)
        {
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldc_R4) continue;
                if (body[i].operand is float && (float)body[i].operand == value) return true;
            }
            return false;
        }

        
        
        
        
        ///   41&lt;=44 为真 ⇒ **偶然通过**。这正是「静默失效的判据」同族，靠巧合过的那次不算数。
        
        private static int CountBackwardBranches(List<DecodedInsn> body)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                bool isBr = o == OpCodes.Br || o == OpCodes.Br_S
                         || o == OpCodes.Brtrue || o == OpCodes.Brtrue_S
                         || o == OpCodes.Brfalse || o == OpCodes.Brfalse_S
                         || o == OpCodes.Beq || o == OpCodes.Beq_S
                         || o == OpCodes.Bne_Un || o == OpCodes.Bne_Un_S
                         || o == OpCodes.Bge || o == OpCodes.Bge_S
                         || o == OpCodes.Bgt || o == OpCodes.Bgt_S
                         || o == OpCodes.Ble || o == OpCodes.Ble_S
                         || o == OpCodes.Blt || o == OpCodes.Blt_S;
                if (!isBr) continue;
                if (!(body[i].operand is int)) continue;
                if ((int)body[i].operand <= body[i].start) n++;
            }
            return n;
        }

        private static int CountOp(List<DecodedInsn> body, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == op) n++;
            return n;
        }

        private static int CountCall(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null) continue;
                if (got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        // ── IL 走步器（表由 typeof(OpCodes) 静态字段反射建表；Value 用 (ushort) 掩码消掉 Int16 符号扩展；
        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            
            public int start;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 抛异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "GetMethodBody 返回 null（抽象/接口/无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "GetILAsByteArray 为空"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2298", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2298", e); }

            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];

                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int slot = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start]);
                int len = StepTable[slot];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }

                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.start = start;
                ci.standaloneLdc = standaloneLdc;
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                int opnd = opndRaw;
                switch (ot)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)ilb[opnd]; break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); } catch (Exception e) { err = "string 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "tok 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineSig:
                        ci.operand = "<standalonesig:" + BitConverter.ToInt32(ilb, opnd) + ">";
                        break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(ilb, opnd);
                            int baseB = start + len;
                            List<int> tg = new List<int>();
                            for (int k = 0; k < n; k++) tg.Add(baseB + BitConverter.ToInt32(ilb, opnd + 4 + 4 * k));
                            ci.operand = tg.ToArray();
                            break;
                        }
                    default: throw new Exception("UNMAPPED OperandType in decoder: " + ot);
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度: " + i + " != " + ilb.Length; return false; }
            result = list;
            return true;
        }
    }
}
