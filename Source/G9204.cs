// ============================================================================


// ----------------------------------------------------------------------------








//   ⇒ 结果进的是局部变量，Prefix 无法注入，故只能做「最小指令替换」而不是整方法前缀。
//   被调方当前 IL：



//     Text::get_CurFontStyle()    = fontStyles[fontInt]（并 set_alignment(anchorInt)、
//                                   set_wordWrap(wordWrapInt)）
//   ⇒ 度量结果 = f(文本内容, GUIStyle 身份, 字号, 字体资产, alignment, wordWrap)，
//     而 alignment/wordWrap 又由 Text.Anchor / Text.WordWrap 决定 ⇒ 版本戳就取这些量。
// ----------------------------------------------------------------------------
// 等价性边界：只记忆化「同输入 ⇒ 同输出」的纯度量，不改控件树、不改像素位置、
//   不池化闭包、不缓存 Action（红线1：每帧即时构造保持原样）。
// ============================================================================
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
    [LeanModule("G9204", "鼠标附着物文本度量记忆化", 2, HostGen.V17)]
    public static class G9204
    {
        public static ModuleState State;

        public const string ContractId = "G9204.S1P099.mouse-attachment-text-metrics.v1";

        public const string ContractDescription =
            "改什么：Verse.GenUI::DrawMouseAttachment(10 参) 每帧对同一串文本重复度量——" +
            "Text::CalcSize(string) 与 Text::CalcHeight(string,float) 各 1 次，" +
            "二者都是「StripTags 全串扫描 + Unity GUIStyle 文本网格度量」，结果只取决于" +
            "(文本内容, GUIStyle 状态)。本模块把这两次度量按严格版本戳记忆化。\n" +
            "怎么改：Transpiler 只把体内那 2 条 call 指令换成同签名的缓存包装函数，" +
            "其余指令一条不动（Rect 构造、DrawBoxSolid、ImmediateWindow、闭包与 Action 全部保留）。\n" +
            "严格等价：命中时返回的正是同一状态下原度量函数的既有结果；版本戳 = " +
            "(Text.Font, Text.Anchor, Text.WordWrap, GUIStyle 身份, 字号, 字体资产身份)，" +
            "由 Text::get_CurFontStyle 的当前 IL 实读推导，任一变化即当未命中重算。\n" +
            "安全阀：目标或被调方解析不到、体内替换点不是各 1 处、任何异常 ⇒ 原样交还，" +
            "一律回落原生执行；缓存硬上界 256 条，到顶整表清空；不持有任何 language/font 强引用。";

        private const int MaxEntries = 256;

        private static MethodInfo targetMethod;
        private static bool resolved;

        // 缓存条目：版本戳逐字段精确比对（不用单值哈希做最终判据，避免哈希碰撞直接错值）。
        private struct Entry
        {
            public int StyleId;      // RuntimeHelpers.GetHashCode(GUIStyle)：不持有强引用
            public int FontId;       // RuntimeHelpers.GetHashCode(Font)：不持有强引用
            public int FontSize;
            public int Anchor;
            public bool WordWrap;
            public Vector2 Size;
            public float Width;      // CalcHeight 的宽度入参
            public float Height;
            public bool HasSize;
            public bool HasHeight;
        }

        private static Dictionary<string, Entry> cache;
        private static long hits, misses, fallbacks, bypasses, clears;
        // ★ 性能探针：Slot=模块清单行号(792)，四态计数（进入/命中/未命中/回落）见 CachedCalcSize/CachedCalcHeight 两个转译替换方法。
        private const int Slot = 791;
        private static OpCode[] oneByteOps, twoByteOps;

        public static void Bind(ModuleState s) { State = s; }

        // ── 目标解析 ─────────────────────────────────────────────────────────
        private static Type[] TargetSignature()
        {
            return new Type[]
            {
                typeof(Texture), typeof(string), typeof(float), typeof(Vector2),
                typeof(Rect?), typeof(Color?), typeof(bool), typeof(Color),
                typeof(Color?), typeof(Action<Rect>)
            };
        }

        private static MethodInfo ResolveTarget()
        {
            if (resolved) return targetMethod;
            try { targetMethod = AccessTools.Method(typeof(GenUI), "DrawMouseAttachment", TargetSignature()); }
            catch (Exception) { targetMethod = null; }
            resolved = true;
            return targetMethod;
        }

        public static MethodBase[] Targets()
        {
            MethodInfo m = ResolveTarget();
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // ── 安装（显式 Install，由 Core 调用）──────────────────────
        public static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo target = ResolveTarget();
                MethodInfo tr = typeof(G9204).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (harmony == null || target == null || tr == null)
                {
                    fallbacks++;
                    return;
                }
                harmony.Patch(target, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9204安装失败/" + Gate.Desc(e));
            }
        }

        // ── 转译：只换 2 条 call，其余指令对象原地保留（label/block/异常区不动）──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                if (instructions == null) return instructions;
                MethodInfo calcSize = AccessTools.Method(typeof(Text), "CalcSize", new Type[] { typeof(string) });
                MethodInfo calcHeight = AccessTools.Method(typeof(Text), "CalcHeight", new Type[] { typeof(string), typeof(float) });
                MethodInfo cachedSize = AccessTools.Method(typeof(G9204), "CachedCalcSize", new Type[] { typeof(string) });
                MethodInfo cachedHeight = AccessTools.Method(typeof(G9204), "CachedCalcHeight", new Type[] { typeof(string), typeof(float) });
                if (calcSize == null || calcHeight == null || cachedSize == null || cachedHeight == null)
                    return instructions;

                List<CodeInstruction> list = new List<CodeInstruction>();
                foreach (CodeInstruction c in instructions) list.Add(c);

                // 先数后改：不是恰好各 1 处就原样交还，绝不改一半。
                int nSize = 0, nHeight = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (SameCall(list[i], calcSize)) nSize++;
                    else if (SameCall(list[i], calcHeight)) nHeight++;
                }
                if (nSize != 1 || nHeight != 1) return list;

                for (int i = 0; i < list.Count; i++)
                {
                    if (SameCall(list[i], calcSize)) list[i].operand = cachedSize;
                    else if (SameCall(list[i], calcHeight)) list[i].operand = cachedHeight;
                }
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9204", e);
                return instructions;   // Fail-safe：交还原指令列表
            }
        }

        // 调用点判据：opcode 为 call 且被调者是同名同声明类型同形参数的方法（不比较 token）。
        private static bool SameCall(CodeInstruction c, MethodInfo want)
        {
            if (c == null || want == null || c.opcode != OpCodes.Call) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            return mi.Name == want.Name && mi.DeclaringType == want.DeclaringType
                && mi.GetParameters().Length == want.GetParameters().Length;
        }

        // ── 缓存包装 ─────────────────────────────────────────────────────────
        private static Dictionary<string, Entry> EnsureCache()
        {
            Dictionary<string, Entry> table = cache;
            if (table == null)
            {
                table = new Dictionary<string, Entry>(MaxEntries);
                cache = table;
            }
            return table;
        }

        // 版本戳：GUIStyle 身份/字号/字体身份用 GetHashCode 只做弱比较（不拴住 language/font 对象）。
        private static void Stamp(GUIStyle style, out int styleId, out int fontId, out int fontSize, out int anchor, out bool wordWrap)
        {
            anchor = (int)Text.Anchor;
            wordWrap = Text.WordWrap;
            styleId = style == null ? 0 : RuntimeHelpers.GetHashCode(style);
            fontSize = style == null ? 0 : style.fontSize;
            Font f = style == null ? null : style.font;
            fontId = f == null ? 0 : RuntimeHelpers.GetHashCode(f);
        }

        private static bool Matches(ref Entry e, int styleId, int fontId, int fontSize, int anchor, bool wordWrap)
        {
            return e.StyleId == styleId && e.FontId == fontId && e.FontSize == fontSize
                && e.Anchor == anchor && e.WordWrap == wordWrap;
        }

        private static Vector2 CachedCalcSize(string text)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (text == null) { bypasses++; if (meter) ModuleProbe.Miss(Slot); return Text.CalcSize(text); }
            if (!Gate.CanUse(State)) { bypasses++; if (meter) ModuleProbe.Fallback(Slot); return Text.CalcSize(text); }
            try
            {
                GUIStyle style = Text.CurFontStyle;   // 与宿主 CalcSize 内部同一个取值点
                int styleId, fontId, fontSize, anchor; bool wordWrap;
                Stamp(style, out styleId, out fontId, out fontSize, out anchor, out wordWrap);
                Dictionary<string, Entry> table = EnsureCache();
                Entry e;
                bool found = table.TryGetValue(text, out e);
                bool sameStamp = found && Matches(ref e, styleId, fontId, fontSize, anchor, wordWrap);
                if (sameStamp && e.HasSize)
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return e.Size;
                }
                Vector2 size = Text.CalcSize(text);
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                // 戳变即整条作废：只重置高度会留下「新戳 + 旧高度」的假命中。
                Entry n = sameStamp ? e : new Entry();
                n.StyleId = styleId; n.FontId = fontId; n.FontSize = fontSize; n.Anchor = anchor; n.WordWrap = wordWrap;
                n.Size = size; n.HasSize = true;
                Store(table, text, n);
                return size;
            }
            catch (Exception ex)
            {
                fallbacks++;
                Gate.Block(State, "G9204文本宽度记忆化/" + Gate.Desc(ex));
                return Text.CalcSize(text);
            }
        }

        private static float CachedCalcHeight(string text, float width)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (text == null) { bypasses++; if (meter) ModuleProbe.Miss(Slot); return Text.CalcHeight(text, width); }
            if (!Gate.CanUse(State)) { bypasses++; if (meter) ModuleProbe.Fallback(Slot); return Text.CalcHeight(text, width); }
            try
            {
                GUIStyle style = Text.CurFontStyle;
                int styleId, fontId, fontSize, anchor; bool wordWrap;
                Stamp(style, out styleId, out fontId, out fontSize, out anchor, out wordWrap);
                Dictionary<string, Entry> table = EnsureCache();
                Entry e;
                bool found = table.TryGetValue(text, out e);
                bool sameStamp = found && Matches(ref e, styleId, fontId, fontSize, anchor, wordWrap);
                if (sameStamp && e.HasHeight && e.Width == width)
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return e.Height;
                }
                float h = Text.CalcHeight(text, width);
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                Entry n = sameStamp ? e : new Entry();   // 戳变整条作废；仅宽度变则保留已缓存的宽度值
                n.StyleId = styleId; n.FontId = fontId; n.FontSize = fontSize; n.Anchor = anchor; n.WordWrap = wordWrap;
                n.Width = width; n.Height = h; n.HasHeight = true;
                Store(table, text, n);
                return h;
            }
            catch (Exception ex)
            {
                fallbacks++;
                Gate.Block(State, "G9204文本高度记忆化/" + Gate.Desc(ex));
                return Text.CalcHeight(text, width);
            }
        }

        private static void Store(Dictionary<string, Entry> table, string text, Entry e)
        {
            bool known = table.ContainsKey(text);
            if (!known && table.Count >= MaxEntries) { table.Clear(); clears++; }
            table[text] = e;
        }

        public static void Clear()
        {
            hits = misses = fallbacks = bypasses = clears = 0;
            Dictionary<string, Entry> table = cache;
            if (table != null) table.Clear();
        }

        public static string Report()
        {
            Dictionary<string, Entry> table = cache;
            return "G9204 hits=" + hits + " misses=" + misses + " fallbacks=" + fallbacks
                 + " bypass=" + bypasses + " clears=" + clears
                 + " entries=" + (table == null ? 0 : table.Count) + " cap=" + MaxEntries;
        }

        public static string Diagnostics() { return Report(); }

        // ── Validate：现场自校准锚点 ─────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9204要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9204宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodInfo target = ResolveTarget();
            if (target == null) return "G9204目标方法缺失：Verse.GenUI::DrawMouseAttachment(10 参) 解析不到";
            if (!target.IsStatic) return "G9204极性失败：DrawMouseAttachment 现为实例方法，与绑定的静态靶不符";

            
            ParameterInfo[] ps = target.GetParameters();
            Type[] want = TargetSignature();
            if (ps.Length != want.Length)
                return "G9204锚点①失败：形参数=" + ps.Length + "，要求" + want.Length;
            for (int i = 0; i < want.Length; i++)
                if (ps[i].ParameterType != want[i])
                    return "G9204锚点①失败：第" + (i + 1) + "个形参类型=" + ps[i].ParameterType.Name + "，要求" + want[i].Name;

            // 锚点②：精确签名在 GenUI 上必须唯一（同名重载逐个核，不按方法名假定单一重载）。
            MethodInfo[] all = typeof(GenUI).GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int nExact = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "DrawMouseAttachment") continue;
                ParameterInfo[] q = all[i].GetParameters();
                if (q.Length != want.Length) continue;
                bool same = true;
                for (int j = 0; j < want.Length; j++) if (q[j].ParameterType != want[j]) { same = false; break; }
                if (same) nExact++;
            }
            if (nExact != 1) return "G9204锚点②失败：GenUI 上精确签名匹配数=" + nExact + "，要求1";

            // 锚点③：体内度量调用点各恰 1（替换点的全部依据）。
            int nSize = CountCalls(target, typeof(Text), "CalcSize", 1);
            int nHeight = CountCalls(target, typeof(Text), "CalcHeight", 2);
            if (nSize < 0 || nHeight < 0) return "G9204锚点③失败：方法体不可读（IL 解码失败）";
            if (nSize != 1) return "G9204锚点③失败：体内 Text::CalcSize(string) 调用数=" + nSize + "，要求1";
            if (nHeight != 1) return "G9204锚点③失败：体内 Text::CalcHeight(string,float) 调用数=" + nHeight + "，要求1";

            // 锚点④（负对照）：编造的成员计数必须为 0，否则计数器在空转，③ 的两条不成立。
            int nNeg = CountCalls(target, typeof(Text), "G9204_SYNTHETIC_MEASURE", 1);
            if (nNeg != 0) return "G9204锚点④失败（判据空转）：负对照计数=" + nNeg + "，要求0";

            // 锚点⑤：度量链结构自校准（被调方体内仍走 CurFontStyle，版本戳所依据的状态面没变）。
            MethodInfo calcSize = AccessTools.Method(typeof(Text), "CalcSize", new Type[] { typeof(string) });
            MethodInfo calcHeight = AccessTools.Method(typeof(Text), "CalcHeight", new Type[] { typeof(string), typeof(float) });
            if (calcSize == null || calcHeight == null)
                return "G9204锚点⑤失败：Text::CalcSize/CalcHeight 缺失";
            int s1 = CountCalls(calcSize, typeof(Text), "get_CurFontStyle", 0);
            int h1 = CountCalls(calcHeight, typeof(Text), "get_CurFontStyle", 0);
            if (s1 != 1 || h1 != 1)
                return "G9204锚点⑤失败：CalcSize/CalcHeight 内 CurFontStyle 调用数=" + s1 + "/" + h1 + "，要求1/1";

            // 锚点⑥：版本戳所读的样式面必须存在且可读（只核 API 面，不去真读值以免触发类型初始化器）。
            try
            {
                PropertyInfo pf = typeof(Text).GetProperty("Font", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pf == null || !pf.CanRead) return "G9204锚点⑥失败：Verse.Text.Font 不可读";
                PropertyInfo pa = typeof(Text).GetProperty("Anchor", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pa == null || !pa.CanRead) return "G9204锚点⑥失败：Verse.Text.Anchor 不可读";
                PropertyInfo pw = typeof(Text).GetProperty("WordWrap", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pw == null || !pw.CanRead || pw.PropertyType != typeof(bool)) return "G9204锚点⑥失败：Verse.Text.WordWrap 不是可读 bool";
                PropertyInfo pc = typeof(Text).GetProperty("CurFontStyle", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pc == null || !pc.CanRead) return "G9204锚点⑥失败：Verse.Text.CurFontStyle 不可读";
            }
            catch (Exception e) { return "G9204锚点⑥失败：样式面核对抛异常 " + Gate.Desc(e); }

            // 锚点⑦：Install 取用的 Transpiler 签名在位。
            MethodInfo tr = typeof(G9204).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9204锚点⑦失败：Transpiler 方法签名异常";
            return null;
        }

        
        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value & 0xFFFF;
                if (v < 0x100) one[v] = op;
                else if ((v >> 8) == 0xFE) two[v & 0xFF] = op;
            }
            twoByteOps = two;
            oneByteOps = one;
        }

        
        // 不比较 MetadataToken（跨程序集恒不相等）；失败返回 -1。
        private static int CountCalls(MethodBase host, Type declaringType, string name, int parameterCount)
        {
            if (host == null || declaringType == null) return -1;
            MethodBody body;
            try { body = host.GetMethodBody(); } catch (Exception) { return -1; }
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            EnsureOpcodeTable();
            int n = 0;
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                byte b = il[i++];
                if (b == 0xFE)
                {
                    if (i >= il.Length) return -1;
                    op = twoByteOps[il[i++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) return -1;   
                if (op.OperandType == OperandType.InlineMethod)
                {
                    if (i + 4 > il.Length) return -1;
                    int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    if (op == OpCodes.Call || op == OpCodes.Callvirt)
                    {
                        MethodBase callee = null;
                        try { callee = host.Module.ResolveMethod(tok, null, null); }
                        catch (Exception) { callee = null; }
                        if (callee != null && callee.Name == name && callee.DeclaringType == declaringType
                            && callee.GetParameters().Length == parameterCount) n++;
                    }
                }
                else if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return -1;
                    int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    i += 4 + 4 * cnt;
                    continue;
                }
                i += OperandSize(op);
            }
            return n;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }
    }
}
