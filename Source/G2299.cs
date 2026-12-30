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
    
    
    
    //
    
    
    //   **不通向** ClampTextWithEllipses：
    //     ButtonTextLabeled(String,String,TextAnchor,String,String)  实读 ins=10，
    
    //     ButtonTextLabeledPct(String,String,Single,TextAnchor,String,String,Texture2D) 实读 ins=112，
    
    //   ⇒ 只修 ClampTextWithEllipsis 会漏掉第 7 条 ⇒ 部分覆盖 ⇒ 不能记作已修复。
    //   两个模块合起来才是全覆盖。
    //
    // ── 1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23
    
    //
    
    
    
    //        ⇒ 调用方**自己带了 cache** 时，原体第一件事就是查缓存。
    
    
    
    
    
    
    
    //        ⇒ ★ do-while 逐字符回退循环，每轮 1 次 Substring + 1 次 Concat + 1 次 CalcHeight 类测量
    
    //
    //   ⓘ 说明文档称「cache 参数默认 null」——在 1.7 上已核实该说法**成立且关键**：
    
    
    
    //
    // ── 机制与行为等价性 ──────────────────────────────────────────────────
    //   prefix：**仅当调用方传进来的 cache == null** 才接管（cache 非 null 时原体自己就在缓存，
    
    //   命中 ⇒ __result = 记忆值并 return false。
    
    
    
    //   ⚠ Anchor 必须在键里：ButtonTextLabeledPct 在调 Truncate 前后各做一次 Text::set_Anchor
    
    //   ⚠ 余项（不是缺陷）：首次调用仍要真跑一遍循环，那是算出结果本身的固有代价；
    //     本项要消除的成本是「每帧重复整套循环且结果不缓存」。
    //
    // ── 名义范围之外的诚实交代 ────────────────────────────────────────────
    //   1.7 上还有一个 **TaggedString 重载** Truncate(TaggedString,Single,Dictionary<String,TaggedString>)
    //   （实读 ins=67），说明文档在【详述】里提到它「每轮还叠加 StripTags」。
    //   ⚠ 它**不在**本项涉及的 7 个方法里 ⇒ 不构成本项的 R2 缺口，本模块**有意不碰**
    
    //
    // R1（看路径不看方法名）：成本只发生在「Listing_Standard 按钮/复选框等每事件绘制的列表项、
    //     且文本超宽、且调用方未自带 cache」这条路径上。
    // R2（逐路径核对）：本模块承载第 ⑦ 条（ButtonTextLabeled）；第 ①②③④⑤ 由 G2298 承载，
    //     第 ⑥ GenText::AddEllipses 实读零测量、无可消成本。
    // R3（安全阀）：见 ContractDescription 末段与 Validate 锚点。
    // R4（生效性闸）：本机制**不含**时间窗 / 节奏门 / 计数门 ⇒ 恒生效。
    // ⚠ 前缀极性：命中 = 写 __result + return false；guard 未过 / 未命中 / 异常 = return true。
    [LeanModule("G2299", "GenText::Truncate 逐字符截断循环结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G2299
    {
        public static ModuleState State;
        public const string ContractId = "G2299.D9.1.gentext-truncate-result-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2299.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long served, computed, bypassed, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(277)，打点见 Prefix（Probe.S2SlotsReady 门控；Postfix 仅写记忆表不计槽）。
        private const int Slot = 274;
        private static string targetsFault;
        public static MethodBase Target;

        private const int MaxEntries = 1024;
        private const int MaxChars = 1 << 20;

        private struct TruncKey : IEquatable<TruncKey>
        {
            public readonly string Str;       // 引用键
            public readonly int WidthBits;
            public readonly int Font, Anchor, WordWrap;
            public TruncKey(string str, float width)
            {
                Str = str;
                WidthBits = BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
                // ⚠ 写全名 Verse.Text：本类在 Verse 命名空间内，写 `Text.Font` 有被同名成员遮蔽的风险
                
                Font = (int)Verse.Text.Font;
                Anchor = (int)Verse.Text.Anchor;
                WordWrap = Verse.Text.WordWrap ? 1 : 0;
            }
            public bool Equals(TruncKey o)
            {
                return ReferenceEquals(Str, o.Str) && WidthBits == o.WidthBits
                    && Font == o.Font && Anchor == o.Anchor && WordWrap == o.WordWrap;
            }
            public override bool Equals(object obj) { return obj is TruncKey && Equals((TruncKey)obj); }
            public override int GetHashCode()
            {
                int h = RuntimeHelpers.GetHashCode(Str);
                h = (h * 397) ^ WidthBits; h = (h * 397) ^ Font; h = (h * 397) ^ Anchor;
                return (h * 397) ^ WordWrap;
            }
        }

        private static readonly Dictionary<TruncKey, string> TruncMemo =
            new Dictionary<TruncKey, string>(MaxEntries);
        private static int memoChars, memoRevision = -1;

        private static bool MemoGate()
        {
            if (State == null || !State.Active || !Gate.MainThread) return false;
            if (memoRevision != Gate.ContractRevision)
            { TruncMemo.Clear(); memoChars = 0; memoRevision = Gate.ContractRevision; }
            return true;
        }

        public const string ContractDescription =
            "本模块消除该项优化所指路径中经由\n" +
            "Verse.GenText::Truncate(string,float,Dictionary) 的那一半：调用方未自带 cache 时，\n" +
            "原体的两段缓存读写全部落空，逐字符截断循环每事件整跑一遍。\n" +
            "⚠ 同一项优化的另一半（经由 Text::ClampTextWithEllipsis 的那 5 条路径）由 G2298 承载。\n" +
            "为什么必须单独一个模块（目标清单并列了两条互不相交的截断链，IL 实测坐实）\n" +
            "  Listing_Standard::ButtonTextLabeled(String,String,TextAnchor,String,String)  实读 ins=10，\n" +
            "    IL 唯一一条 call → ButtonTextLabeledPct\n" +
            "  ButtonTextLabeledPct(...) 实读后，调的是 **GenText::Truncate**，\n" +
            "    通篇无 LabelEllipses / LabelFit / ClampTextWithEllipsis\n" +
            "  ⇒ 只修 ClampTextWithEllipsis 会漏掉第⑦条 ⇒ 部分覆盖。两模块合起来才是全覆盖。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23）\n" +
            "  GenText::Truncate(String,Single,Dictionary<String,String>) -> String，static，ins=55\n" +
            "    IL ldarg.2 / IL brfalse.s / IL Dictionary::TryGetValue / IL ret\n" +
            "    IL call Text::CalcSize / IL bgt.un.s        ⇒ 放得下就原样返回\n" +
            "    IL callvirt String::Substring                 ← 每轮第 1 次分配\n" +
            "    IL call String::Concat(\"...\")                 ← 每轮第 2 次分配\n" +
            "    IL call Text::CalcSize / IL bgt.s（回跳）  ← 每轮第 3 次：完整测量\n" +
            "  「cache 参数默认 null」在 1.7 上核实**成立且关键**：正因多数调用点传 null，\n" +
            "  缓存读与缓存写两段全落空 ⇒ 整个循环每事件重跑。ButtonTextLabeledPct 正在此路径上。\n" +
            "机制：**仅当调用方传入的 cache == null 才接管**（cache 非 null 时原体自己就在缓存，再记一份是\n" +
            "  纯重复）。键 = (str 引用同一性, width 位型, Font, Anchor, WordWrap)；命中 ⇒ __result 记忆值并\n" +
            "  return false（整循环跳过）。当帧新拼串不共享引用 ⇒ 不命中（宁可少命中，绝不返回错值）。\n" +
            "行为等价性：cache==null 这条路径上该函数只读 str.Length / Text::CalcSize(str) / width / 常量 3，\n" +
            "  **无静态写、无对外部状态的写** ⇒ 纯函数 ⇒ 同键回放逐位等价。\n" +
            "  ⚠ Anchor 必须在键里：ButtonTextLabeledPct 在调 Truncate 前后各做一次 Text::set_Anchor\n" +
            "    （实读 IL 两处）⇒ 同一串在不同 anchor 下截断结果不同，漏 anchor 会串值。\n" +
            "  余项（不是缺陷）：首次调用仍要真跑一遍循环，那是算出结果本身的固有代价。\n" +
            "范围外的诚实交代：1.7 上还有 TaggedString 重载 Truncate(TaggedString,Single,Dictionary)（ins=67），\n" +
            "  详述提到它「每轮还叠加 StripTags」，但它**不在**本项涉及的 7 个方法里\n" +
            "  ⇒ 不构成 R2 缺口，本模块有意不碰；如需覆盖可另开条目。\n" +
            "R3 安全阀：State 未激活 / 非主线程 / 合同版本<4 / 宿主非 1.7 / cache 非 null /\n" +
            "  str 为 null / 任何异常 ⇒ 一律 return true 放行原体。\n" +
            "R4 生效性闸：本机制不含时间窗 / 节奏门 / 计数门 ⇒ 恒生效，无「窗口<节奏」空转风险。\n";

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(string str, float width, Dictionary<string, string> cache,
                                   ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!MemoGate()) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                // ⚠ 调用方自带 cache 时，原体开头就在查它自己的缓存；此时本模块再记一份是纯重复。
                if (cache != null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (string.IsNullOrEmpty(str)) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string cached;
                if (TruncMemo.TryGetValue(new TruncKey(str, width), out cached))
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
                faults++; State.Misses++; return true;        // ⛔ 异常一律放行
            }
        }

        [HarmonyPostfix]
        private static void Postfix(string str, float width, Dictionary<string, string> cache, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active || !Gate.MainThread) return;
            try
            {
                if (cache != null) return;
                if (string.IsNullOrEmpty(str)) return;
                TruncKey key = new TruncKey(str, width);
                if (TruncMemo.ContainsKey(key)) return;
                if (TruncMemo.Count >= MaxEntries || memoChars + str.Length > MaxChars)
                { TruncMemo.Clear(); memoChars = 0; }
                TruncMemo.Add(key, __result); memoChars += str.Length;
            }
            catch (Exception) { /* 记账失败不得影响绘制：静默放弃本次记录 */ }
        }

        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                MethodInfo hit = AccessTools.Method(typeof(GenText), "Truncate",
                    new[] { typeof(string), typeof(float), typeof(Dictionary<string, string>) });
                if (hit == null)
                { targetsFault = "Verse.GenText 上没有 Truncate(string,float,Dictionary<string,string>)"; return new MethodBase[0]; }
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
            if (Gate.ContractPolicyVersion < 4) return "G2299要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2299宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tGenText = typeof(GenText);
            if (tGenText == null) return "G2299 Verse.GenText 类型解析不到";

            
            
            MethodInfo tr = AccessTools.Method(tGenText, "Truncate",
                new[] { typeof(string), typeof(float), typeof(Dictionary<string, string>) });
            if (tr == null) return "G2299锚点①失败：GenText.Truncate(string,float,Dictionary<string,string>) 缺失";
            if (!tr.IsStatic)
                return "G2299锚点①失败：GenText.Truncate 不再是 static，拒绝安装";
            if (tr.ReturnType != typeof(string))
                return "G2299锚点①失败：Truncate 返回 " + tr.ReturnType.Name + "，要求 String";

            List<DecodedInsn> body; string why;
            if (!TryDecode(tr, out body, out why)) return "G2299 GenText.Truncate IL 解码失败：" + why;

            // 锚点②：★ 缓存形参必须是 Dictionary 且**被读被写**（TryGetValue + Add）——
            //   这两段是「cache 非 null 时原体自己缓存」的载体，也是本模块「cache!=null 就放行」的依据。
            //   ⚠ 首轮实测修正：泛型实例类型的 DeclaringType.FullName **带泛型实参**
            //   （System.Collections.Generic.Dictionary`2[[System.String, …],[System.String, …]]），
            //   用裸串做精确匹配恒为 0 —— 首轮就在真实程序集验证中被当场判 Block
            //   （"TryGetValue=0"）⇒ 这条判据是**能失败**的。改用泛型定义名比较。
            int nTryGet = CountCallOnGenericDef(body, "System.Collections.Generic.Dictionary`2", "TryGetValue");
            int nAdd = CountCallOnGenericDef(body, "System.Collections.Generic.Dictionary`2", "Add");
            if (nTryGet != 1)
                return "G2299锚点②失败：Truncate 体内 Dictionary::TryGetValue=" + nTryGet + "，1.7 实测 1，要求恰好1";
            if (nAdd != 2)
                return "G2299锚点②失败：Truncate 体内 Dictionary::Add=" + nAdd + "，1.7 实测 2（放得下1 + 截断后1），要求恰好2";

            // 锚点③：★ 循环本体：Substring 恰 1、Concat 恰 2、Text.CalcSize 恰 2，且必须有回跳分支。
            int nSub = CountCall(body, "System.String", "Substring");
            int nCon = CountCall(body, "System.String", "Concat");
            int nCalc = CountCall(body, "Verse.Text", "CalcSize");
            if (nSub != 1) return "G2299锚点③失败：体内 String::Substring=" + nSub + "，1.7 实测 1，要求恰好1";
            if (nCon != 2) return "G2299锚点③失败：体内 String::Concat=" + nCon + "，1.7 实测 2，要求恰好2";
            if (nCalc != 2) return "G2299锚点③失败：体内 Text::CalcSize=" + nCalc + "，1.7 实测 2，要求恰好2";
            if (CountBackwardBranches(body) < 1)
                return "G2299锚点③失败：体内没有回跳分支 ⇒ 「逐字符回退循环」这一成本前提不成立 ⇒ Block";

            // 锚点④：纯函数前提（cache==null 的接管路径上不得有静态写）。
            
            if (CountOp(body, OpCodes.Stsfld) != 0)
                return "G2299锚点④失败：体内出现 stsfld ⇒ 纯函数前提失效";

            // 锚点⑤（负对照）：键要用的三个公开访问器必须都在。
            Type tText = typeof(Text);
            string[] accessors = { "Font", "Anchor", "WordWrap" };
            for (int i = 0; i < accessors.Length; i++)
            {
                if (tText.GetProperty(accessors[i], BindingFlags.Public | BindingFlags.Static) == null)
                    return "G2299锚点⑤失败：Verse.Text." + accessors[i] + " 公开静态访问器缺失（记忆键不完整）";
            }

            // 锚点⑥（负对照，调用侧）：第⑦条 ButtonTextLabeled 必须真能通到本方法。
            //   —— 实读 ButtonTextLabeled 只有 10 条指令转给 ButtonTextLabeledPct，
            
            //   若将来 ButtonTextLabeledPct 改走别的路，本模块就不再承载第⑦条 ⇒ 需要重判。
            MethodInfo btl = AccessTools.Method(typeof(GenText), "Truncate",
                new[] { typeof(string), typeof(float), typeof(Dictionary<string, string>) });
            if (btl == null) return "G2299锚点⑥失败：取不到 Truncate(string,float,Dictionary) 本身";
            MethodInfo pct = AccessTools.Method(typeof(Listing_Standard), "ButtonTextLabeledPct",
                new[] { typeof(string), typeof(string), typeof(float), typeof(TextAnchor),
                        typeof(string), typeof(string), typeof(Texture2D) });
            if (pct == null)
                return "G2299锚点⑥失败：Listing_Standard::ButtonTextLabeledPct(7参) 缺失（1.7 命名漂移，本模块的承载关系需重审）";
            List<DecodedInsn> pbody; string pwhy;
            if (!TryDecode(pct, out pbody, out pwhy)) return "G2299 ButtonTextLabeledPct IL 解码失败：" + pwhy;
            int nTr = CountCall(pbody, "Verse.GenText", "Truncate");
            if (nTr != 1)
                return "G2299锚点⑥失败：ButtonTextLabeledPct 体内 GenText::Truncate 调用数=" + nTr + "，1.7 实测 1，要求恰好1";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(GenText), typeof(Listing_Standard));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null; Target = null;
            TruncMemo.Clear(); memoChars = 0; memoRevision = -1;
        }

        public static string Diagnostics()
        {
            return "G2299 截断结果记忆命中=" + served + "｜放行原体=" + computed +
                "｜降级放行(含自带cache)=" + bypassed + "｜故障=" + faults + "｜条目=" + TruncMemo.Count +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2299 截断结果记忆命中=" + served + "｜放行原体=" + computed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜条目=" + TruncMemo.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 锚点辅助 ──────────────────────────────────────────────────────
        
        
        
        ///   45&lt;=20 为假 ⇒ 回跳被漏判 ⇒ 真实程序集验证当场判 Block 并指名。
        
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

        /// 按**泛型类型定义**的全名计数调用点。
        /// ⚠ 泛型实例的 DeclaringType.FullName 带泛型实参，裸串精确匹配恒为 0
        ///   （首轮在 Dictionary\`2::TryGetValue 上实测踩到，被真实程序集验证判 Block 才发现）。
        private static int CountCallOnGenericDef(List<DecodedInsn> body, string genericDefFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                Type dt = got.DeclaringType;
                if (dt == null || !dt.IsGenericType) continue;
                Type gd = null;
                try { gd = dt.GetGenericTypeDefinition(); } catch (Exception e) { Probe.ReportException(Slot, "G2299", e); continue; }
                if (gd.FullName != genericDefFullName) continue;
                n++;
            }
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2299", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2299", e); }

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
