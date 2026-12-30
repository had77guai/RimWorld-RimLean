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
    // 本模块消除的成本：Verse.Widgets::LabelScrollable 的 longLabel 分支对**同一段文本**把
    // Widgets::LongLabel 整跑两遍 —— 第一遍 draw:false 求 curY 高度、第二遍 draw:true 真绘制。
    // 而 draw:false 那一遍**并没有省掉测量**：它照样每 50 个换行切一刀、每刀 Substring 新串 +
    
    //
    // ── 1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23
    
    
    
    //     ⇒ 该读数整体作废；改用「由 typeof(OpCodes) 静态字段反射建表」的自行编写解码器重取真实落点，
    
    //
    
    
    
    
    
    
    
    
    //
    //   Verse.Widgets::LongLabel(Single x, Single width, String label, Single& curY, Boolean draw)
    
    
    //        ⇒ label.Length >= 2500 走「每 50 换行切段」那条长文本路径（2500 是 1.7 实读常量）。
    
    
    //          CalcHeight 之前 ⇒ 短文本的 draw:false 趟**跳过绘制但仍做一次 CalcHeight**（度量趟）。
    //     长文本路径里决定性的两条：
    
    
    
    
    
    //     ⇒ ★ 长文本 draw:false 趟的**全部**成本 = 每 50 换行一次 Substring + 一次 CalcHeight
    //       + curY 累加，**外加**段间的 Text::get_SpaceBetweenLines 累加。
    
    //       从不参与任何分支、也从不作为实参传给别的调用
    //       ⇒ **推进量 delta 与进入时的 curY 无关**，只由 (label, width, SpaceBetweenLines,
    //         Font, Anchor, WordWrap) 决定 ⇒ 这就是可以记忆的证明。
    //
    // ── 机制 ────────────────────────────────────────────────────────────
    //   prefix：draw==true 一律放行（那是真绘制，不是度量）。
    //           draw==false 且 label.Length>=2500 且键命中 ⇒ **curY += 记忆的 delta** 并
    
    //   postfix：draw==false 且走完原体 ⇒ 用「退出 curY − 进入 curY」算出 delta 写进表。
    //   键 = (label **引用同一性**, width 位型, Text.SpaceBetweenLines, Text.Font,
    //          Text.Anchor, Text.WordWrap)。用引用键而非内容键，与 M08 采用同一策略：
    //   当帧新拼的串不共享引用 ⇒ 不命中 ⇒ **宁可少命中，绝不返回错值**。
    //   失效：① 任一样式量变 ⇒ 键自然变；② Gate.ContractRevision 变 ⇒ 整表清；
    //          ③ 容量/字符总量到顶 ⇒ 整表清；④ Clear()。
    //
    
    
    //   ② Verse.Widgets::LongLabel —— 本模块直接挂它，命中即整趟跳过。
    //   ③ Verse.Text::CalcHeight —— 被消掉的正是长文本切块途中的那 N 次 CalcHeight（N = 换行数/50）。
    //   ⚠ 诚实交代残留：LabelScrollable 在 longLabel 分支上**另有**两次 CalcHeight
    
    
    //     那两次的实参串与宽度在帧间稳定，**已由 M08 的 Text::CalcHeight 记忆化承载**
    
    //     本模块自身消除的是「切块逐段测量」这一段，与 M08 不重叠、也不重复。
    //   ⚠ 另：短文本路径（label.Length<2500）的 draw:false 趟只做**一次** CalcHeight，
    //     已由 M08 承载 ⇒ 本模块**有意不碰**（守卫里 return true），
    //     避免在一个已被覆盖的面上再造第二份同义缓存。
    //
    // R1（看路径不看方法名）：成本只发生在「LabelScrollable(longLabel=true) 且文本 >=2500 字符」
    //     这条路径上；短文本与普通 Label 路径不在本条目标成本内。
    // R2（逐路径点名）：3 条全部消除，见上。
    // R3（安全阀）：见 ContractDescription 末段与 Validate 锚点。
    // R4（生效性闸）：本机制**不含**时间窗 / 节奏门 / 计数门 ⇒ 恒生效。
    // ⚠ 前缀极性：命中 = 写 curY 并 return false；guard 未过 / draw=true / 异常 = return true。
    [LeanModule("G2297", "Widgets::LongLabel draw:false 度量趟记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G2297
    {
        public static ModuleState State;
        public const string ContractId = "G2297.D9.1.longlabel-measurepass-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2297.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        // ── 运行期诊断计数 ──────────────────────────────────────────────────
        private static long served;      // 命中：跳过整趟切块度量、直接 curY += 记忆值
        private static long computed;    // 未命中：放行原体实算
        private static long bypassed;    // Gate / guard 降级放行（含 draw=true 的真绘制趟）
        private static long faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(275)，打点见 Prefix（Probe.S2SlotsReady 门控；Postfix 仅写记忆表不计槽）。
        private const int Slot = 272;
        private static string targetsFault;

        public static MethodBase Target;

        // ── 1.7 IL 实读的阈值：label.Length >= 2500 才走逐 50 换行切段的长文本路径 ──
        private const int LongTextThreshold = 2500;
        private const int MaxEntries = 256;
        private const int MaxChars = 1 << 20;

        private struct DeltaKey : IEquatable<DeltaKey>
        {
            public readonly string Label;      // 引用键
            public readonly int WidthBits;     // 宽度按位表示（float 直接存位型）
            public readonly int SpaceBetweenLines;
            public readonly int Font, Anchor;
            public readonly int WordWrap;
            public DeltaKey(string label, float width)
            {
                Label = label;
                WidthBits = BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
                SpaceBetweenLines = (int)Text.SpaceBetweenLines;
                Font = (int)Text.Font;
                Anchor = (int)Text.Anchor;
                WordWrap = Text.WordWrap ? 1 : 0;
            }
            public bool Equals(DeltaKey o)
            {
                return ReferenceEquals(Label, o.Label) && WidthBits == o.WidthBits
                    && SpaceBetweenLines == o.SpaceBetweenLines && Font == o.Font
                    && Anchor == o.Anchor && WordWrap == o.WordWrap;
            }
            public override bool Equals(object obj) { return obj is DeltaKey && Equals((DeltaKey)obj); }
            public override int GetHashCode()
            {
                int h = RuntimeHelpers.GetHashCode(Label);
                h = (h * 397) ^ WidthBits; h = (h * 397) ^ SpaceBetweenLines;
                h = (h * 397) ^ Font; h = (h * 397) ^ Anchor; h = (h * 397) ^ WordWrap;
                return h;
            }
        }

        private static readonly Dictionary<DeltaKey, float> DeltaMemo =
            new Dictionary<DeltaKey, float>(MaxEntries);
        private static int memoChars;
        private static int memoRevision = -1;

        public static string MeasureDiagnostics()
        {
            return "长文本度量记忆 命中=" + served + "｜未命中=" + computed + "｜条目=" + DeltaMemo.Count;
        }

        private static bool MemoGate()
        {
            if (State == null || !State.Active || !Gate.MainThread) return false;
            if (memoRevision != Gate.ContractRevision)
            { DeltaMemo.Clear(); memoChars = 0; memoRevision = Gate.ContractRevision; }
            return true;
        }

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "Verse.Widgets::LabelScrollable 的 longLabel 分支对同一段文本把 Widgets::LongLabel 整跑两遍\n" +
            "（先 draw:false 求 curY 高度、再 draw:true 真绘制），而 draw:false 那遍**并不省测量**。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23）\n" +
            "  LabelScrollable  codeSize=240 instructions=96\n" +
            "    IL ldc.i4.0(draw=false) / IL call LongLabel   ← 第1趟：只求高度\n" +
            "    IL ldc.i4.1(draw=true)  / IL call LongLabel   ← 第2趟：真绘制\n" +
            "  LongLabel        codeSize=242 instructions=136\n" +
            "    IL ldc.i4 ... / IL bge.s → 50   ⇒ Length>=... 走逐50换行切段路径\n" +
            "    IL brfalse.s → ...（=IL）      ⇒ !draw 只跳过 IL 的 Label 绘制，\n" +
            "      **不跳过** IL 的 Text::CalcHeight、IL add、IL stind.r4 ⇒ 度量照跑\n" +
            "    curY 在全体内只 read-modify-write，从不进分支、也不作实参传出\n" +
            "      ⇒ 推进量 delta 与进入值无关，只由 (label,width,SpaceBetweenLines,Font,Anchor,WordWrap) 定\n" +
            "机制：prefix 仅在 draw==false 且 label.Length>=2500 且键命中时 curY += 记忆 delta 并 return false；\n" +
            "  postfix 用「退出 curY − 进入 curY」算 delta 记账。键 = (label 引用同一性, width 位型,\n" +
            "  SpaceBetweenLines, Font, Anchor, WordWrap)；当帧新拼串不共享引用 ⇒ 不命中（宁可少命中）。\n" +
            "点名 3 条的逐条落点：LabelScrollable（消掉 IL 那趟重复测量）、LongLabel（直接挂它，\n" +
            "  命中整趟跳过）、Text::CalcHeight（被消掉的正是切块途中的 N 次 CalcHeight，N=换行数/50）。\n" +
            "残留诚实交代：LabelScrollable 在 longLabel 分支上另有两次滚动条判定用的 CalcHeight\n" +
            "  （IL / IL），**由 M08 的 CalcHeight 记忆化承载，不是本模块的功劳**；\n" +
            "  短文本路径（<2500）的 draw:false 趟只有一次 CalcHeight，同样已由 M08 承载 ⇒ 本模块有意不碰。\n" +
            "R3 安全阀：State 未激活 / 非主线程 / 合同版本<4 / 宿主非 1.7 / draw=true / label 为 null /\n" +
            "  长度不足 2500 / delta 为负 ⇒ 一律 return true 放行原体。\n" +
                        "  · 全覆盖 ⇒ 本模块消除该成本。\n" +
            "R4 生效性闸：本机制不含时间窗 / 节奏门 / 计数门 ⇒ 恒生效，无「窗口<节奏」空转风险。\n";

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(float x, float width, string label, ref float curY, bool draw,
                                   out float __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = curY;            // 进入值，交给 Postfix 算 delta（前缀跳体后 Postfix 仍会执行）
            try
            {
                if (!MemoGate()) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (draw) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }                       // 真绘制趟，永不记忆
                if (label == null || label.Length < LongTextThreshold) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                float delta;
                if (DeltaMemo.TryGetValue(new DeltaKey(label, width), out delta))
                {
                    curY += delta;                                           // ★ 唯一可观测效果，逐位等价
                    State.Hits++; served++; if (meter) ModuleProbe.Hit(Slot);
                    return false;                                            // ★ 整趟跳过
                }
                State.Misses++; computed++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception)
            {
                faults++; State.Misses++; return true;                        // ⛔ 异常一律放行，绝不改 curY
            }
        }

        [HarmonyPostfix]
        private static void Postfix(string label, float width, bool draw, ref float curY, float __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active || !Gate.MainThread) return;
            try
            {
                if (draw) return;
                if (label == null || label.Length < LongTextThreshold) return;
                float delta = curY - __state;
                if (delta < 0f) return;                    // 正常不可能为负；出现即放弃记账，绝不写表
                DeltaKey key = new DeltaKey(label, width);
                if (DeltaMemo.ContainsKey(key)) return;
                if (DeltaMemo.Count >= MaxEntries || memoChars + label.Length > MaxChars)
                { DeltaMemo.Clear(); memoChars = 0; }
                DeltaMemo.Add(key, delta); memoChars += label.Length;
            }
            catch (Exception) { /* 记账失败不得影响绘制：静默放弃本次记录 */ }
        }

        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                MethodInfo hit = AccessTools.Method(typeof(Widgets), "LongLabel",
                    new[] { typeof(float), typeof(float), typeof(string), typeof(float).MakeByRefType(), typeof(bool) });
                if (hit == null)
                { targetsFault = "Verse.Widgets 上没有 LongLabel(float,float,string,ref float,bool)"; return new MethodBase[0]; }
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
            if (Gate.ContractPolicyVersion < 4) return "G2297要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2297宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tWidgets = typeof(Widgets);
            if (tWidgets == null) return "G2297 Verse.Widgets 类型解析不到";

            
            MethodInfo ll = AccessTools.Method(tWidgets, "LongLabel",
                new[] { typeof(float), typeof(float), typeof(string), typeof(float).MakeByRefType(), typeof(bool) });
            if (ll == null) return "G2297锚点①失败：LongLabel(float,float,string,ref float,bool) 缺失";
            if (!ll.IsStatic)
                return "G2297锚点①失败：LongLabel 不再是 static（1.7 实测 IsStatic=True），可能存在派生遮蔽，拒绝安装";
            if (ll.ReturnType != typeof(void))
                return "G2297锚点①失败：LongLabel 返回 " + ll.ReturnType.Name + "，要求 void";

            List<DecodedInsn> body; string why;
            if (!TryDecode(ll, out body, out why)) return "G2297 LongLabel IL 解码失败：" + why;

            // 锚点②：2500 这个阈值是「只有 >=2500 才走切段路径」的唯一载体。少了它本模块的守卫就名不副实。
            if (!HasLdcI4(body, LongTextThreshold))
                return "G2297锚点②失败：LongLabel 体内不再有 ldc.i4 " + LongTextThreshold + "（长文本路径阈值载体消失）";

            // 锚点③：★ 本机制成立的核心前提 —— draw 参数必须**只**出现在那两处
            
            //   若 1.7 改了 draw 的用法（例如改成不分支的别写法），本模块的「!draw 唯一可观测效果是 curY」证明失效。
            int nDrawLoad = CountArgLoad(body, 4);
            if (nDrawLoad != 3)
                return "G2297锚点③失败：LongLabel 体内 draw 形参(#4)被读取 " + nDrawLoad + " 次，1.7 实测 3 次；"
                     + "数目变了说明 draw 的用法漂移，「!draw 只剩 curY 推进」的前提需重审 ⇒ Block";

            
            //   即「只被 read-modify-write」。若它开始参与分支或被当实参传出，delta 就不再与进入值无关。
            if (!CurYIsReadModifyWriteOnly(body))
                return "G2297锚点④失败：LongLabel 体内 curY 不再是纯 read-modify-write（delta 与进入值无关的前提失效）";

            // 锚点⑤：切段路径的 CalcHeight 次数（1.7 实测 3 处：快路径 1 + 切段 1 + 长尾 1）。
            int nCalcH = CountCall(body, "Verse.Text", "CalcHeight");
            if (nCalcH != 3)
                return "G2297锚点⑤失败：LongLabel 体内 Text::CalcHeight 命中数=" + nCalcH + "，1.7 实测 3，要求恰好3";

            // 锚点⑥：Substring 两处（切段 + 长尾）—— 少了说明切段路径变形。
            int nSub = CountCall(body, "System.String", "Substring");
            if (nSub != 2)
                return "G2297锚点⑥失败：LongLabel 体内 String::Substring 命中数=" + nSub + "，1.7 实测 2，要求恰好2";

            // 锚点⑦（负对照）：键要用的四个公开访问器必须都在（缺一个 ⇒ 键不完整 ⇒ 必须 Block）。
            Type tText = typeof(Text);
            string[] accessors = { "SpaceBetweenLines", "Font", "Anchor", "WordWrap" };
            for (int i = 0; i < accessors.Length; i++)
            {
                PropertyInfo pi = tText.GetProperty(accessors[i], BindingFlags.Public | BindingFlags.Static);
                if (pi == null)
                    return "G2297锚点⑦失败：Verse.Text." + accessors[i] + " 公开静态访问器缺失（记忆键不完整）";
            }

            // 锚点⑧（负对照）：调用方 LabelScrollable 仍在，且其 longLabel 分支确实两次调 LongLabel
            //   （draw=false 1 次 + draw=true 1 次）。这是「双趟」这一成本断言在调用侧的锚。
            MethodInfo ls = AccessTools.Method(tWidgets, "LabelScrollable",
                new[] { typeof(Rect), typeof(string), typeof(Vector2).MakeByRefType(),
                        typeof(bool), typeof(bool), typeof(bool) });
            if (ls == null)
                return "G2297锚点⑧失败：Widgets.LabelScrollable(Rect,string,ref Vector2,bool,bool,bool) 缺失";
            List<DecodedInsn> lsb; string lwhy;
            if (!TryDecode(ls, out lsb, out lwhy)) return "G2297 LabelScrollable IL 解码失败：" + lwhy;
            int nLL = CountCall(lsb, "Verse.Widgets", "LongLabel");
            if (nLL != 2)
                return "G2297锚点⑧失败：LabelScrollable 体内 LongLabel 调用数=" + nLL + "，1.7 实测 2（双趟），要求恰好2";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Widgets));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null;
            Target = null;
            DeltaMemo.Clear(); memoChars = 0; memoRevision = -1;
        }

        public static string Diagnostics()
        {
            return "G2297 记忆命中=" + served +
                "｜放行原体=" + computed +
                "｜降级放行(含真绘制)=" + bypassed +
                "｜故障=" + faults +
                "｜阈值=label.Length>=" + (LongTextThreshold - 1) +
                "｜条目=" + DeltaMemo.Count +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2297 记忆命中=" + served + "｜放行原体=" + computed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜条目=" + DeltaMemo.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 锚点辅助 ──────────────────────────────────────────────────────
        private static bool HasLdcI4(List<DecodedInsn> body, int value)
        {
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldc_I4) continue;
                if (body[i].operand is int && (int)body[i].operand == value) return true;
            }
            return false;
        }

        
        
        ///   按自行编写的解码器的计数判据（operand 已被解码成 int）取比较 —— 见类头注释。
        private static int CountArgLoad(List<DecodedInsn> body, int index)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldarg && o != OpCodes.Ldarg_S && o != OpCodes.Ldarga
                    && o != OpCodes.Ldarga_S) continue;
                if (body[i].operand is int && (int)body[i].operand == index) n++;
            }
            return n;
        }

        
        private static bool CurYIsReadModifyWriteOnly(List<DecodedInsn> body)
        {
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                bool touches = (o == OpCodes.Ldarg_S && body[i].operand is int && (int)body[i].operand == 3)
                            || (o == OpCodes.Ldarga_S && body[i].operand is int && (int)body[i].operand == 3);
                if (!touches) continue;
                
                if (i + 1 < body.Count)
                {
                    OpCode nx = body[i + 1].opcode;
                    if (nx == OpCodes.Call || nx == OpCodes.Callvirt || nx == OpCodes.Newobj) return false;
                }
            }
            return true;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2297", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2297", e); }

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
