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
    // ==========================================================================
    // D9.1 · G9820 Text 原生排版测量有界记忆化
    
    
    // 宿主：Assembly-CSharp.dll（1.7）与 UnityStubs.dll；
    //       IL 锚点与指纹断言见下方 Validate。
    //
    // 1.7 实读锚：
    
    
    
    
    
    
    
    //     fontStyles[fontInt] 三分支；随后 set_alignment(anchorInt)、set_wordWrap(wordWrapInt)。
    
    //     均进入 MeasureText；MeasureText 依赖 FontIndex/fontSize/fontStyle/GuiBackend.Current。
    // ==========================================================================
    [LeanModule("G9820", "Text.CalcHeight/CalcSize 原生排版结果有界记忆化", 2, HostGen.V17)]
    public static class G9820
    {
        public static ModuleState State;
        private const int Slot = 512;
        public const string ContractId = "G9820.D9.1.text-native-measure-memo.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 真 IL 的 CalcHeight=33字节/9条、CalcSize=32字节/8条、" +
            "CurFontStyle=88字节/32条及 UnityStubs MeasureText 依赖形态逐项成立时安装；" +
            "任一锚点漂移、后端不可解析、非主线程、模块未启用或被 Block 时原样放行。\n" +
            "本模块消除 Text.CalcHeight/CalcSize 对同一字符串重复做原生排版测量的成本，" +
            "并连带覆盖纵向 Label 的 CalcHeight+CalcSize 双测量与 " +
            "WidgetRow 自动宽 CalcSize。机制为两个目标各自的 prefix/postfix：" +
            "命中写 __result 并 return false；未命中放行原体，postfix 用原版刚算出的结果回填。\n" +
            "键不是简单字符串：包含文本内容、Font/Anchor/WordWrap、宽度位型、当前 GUIStyle 引用、" +
            "Font 资源引用、fontSize/fontStyle/imagePosition、padding 四边与 GuiBackend.Current 引用。" +
            "因此跨字体、跨对齐、跨换行、跨宽度、换皮肤样式或换 GUI 后端都不会取旧值。\n" +
            "缓存有界：每表最多 2048 项、每表最多 1MiB 字符，FIFO 逐条淘汰；Gate.ContractRevision 变化整表清。" +
            "空串及超过 16384 字符的串不缓存，以避免长动态串主导内存与哈希成本。\n" +
            "行为差异：首次未命中仍执行原版测量；命中返回同键下原版结果，不改变排版。动态串每次内容不同则自然未命中，" +
            "不会为凑命中率返回近似值。G8651 目标方法相同但只缓存 StripTags，和本模块的原生测量结果层不重复；" +
            "M08 仅 V16，在 1.7 不安装。G8651/G9820（及冲突扫描可见的 M08/G9820）需登记同目标共存豁免。\n" +
            "覆盖边界：部分条目的测量环节由本模块部分承载，但其 textGetter/闭包/拼串/" +
            "窗口扫描等成本未消，只能记部分覆盖，不得记全覆盖。";

        private const int MaxEntriesPerTable = 2048;
        private const int MaxCharsPerTable = 1 << 20;
        private const int MaxCachedTextLength = 16384;

        private static bool resolved;
        private static MethodInfo mCalcHeight, mCalcSize, mCurFontStyle;
        private static FieldInfo fFontStyles, fTmpContent;
        private static PropertyInfo pBackendCurrent;

        private static readonly Dictionary<MeasureKey, Vector2> SizeMemo =
            new Dictionary<MeasureKey, Vector2>(256);
        private static readonly Dictionary<MeasureKey, float> HeightMemo =
            new Dictionary<MeasureKey, float>(256);
        private static readonly Queue<MeasureKey> SizeOrder = new Queue<MeasureKey>();
        private static readonly Queue<MeasureKey> HeightOrder = new Queue<MeasureKey>();
        private static int sizeChars, heightChars;
        private static MeasureKey lastSizeKey, lastHeightKey;
        private static Vector2 lastSizeValue;
        private static float lastHeightValue;
        private static bool hasLastSize, hasLastHeight;
        private static int memoRevision = -1;

        private static long sizeHits, sizeMisses, sizeWrites, sizeEvictions;
        private static long heightHits, heightMisses, heightWrites, heightEvictions;
        private static long bypasses, faults;

        private struct MeasureKey : IEquatable<MeasureKey>
        {
            public readonly string Text;
            public readonly int FontKind, Anchor, WordWrap, WidthBits;
            public readonly GUIStyle Style;
            public readonly Font FontAsset;
            public readonly object Backend;
            public readonly int FontSize, FontStyle, ImagePosition;
            public readonly int PadLeft, PadRight, PadTop, PadBottom;

            public MeasureKey(string text, float width, GUIStyle style, Font fontAsset,
                object backend, int fontKind, int anchor, int wordWrap)
            {
                Text = text;
                FontKind = fontKind;
                Anchor = anchor;
                WordWrap = wordWrap;
                WidthBits = BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
                Style = style;
                FontAsset = fontAsset;
                Backend = backend;
                FontSize = style.fontSize;
                FontStyle = (int)style.fontStyle;
                ImagePosition = (int)style.imagePosition;
                RectOffset pad = style.padding;
                PadLeft = pad == null ? 0 : pad.left;
                PadRight = pad == null ? 0 : pad.right;
                PadTop = pad == null ? 0 : pad.top;
                PadBottom = pad == null ? 0 : pad.bottom;
            }

            public bool Equals(MeasureKey other)
            {
                return string.Equals(Text, other.Text, StringComparison.Ordinal)
                    && FontKind == other.FontKind && Anchor == other.Anchor
                    && WordWrap == other.WordWrap && WidthBits == other.WidthBits
                    && ReferenceEquals(Style, other.Style) && ReferenceEquals(FontAsset, other.FontAsset)
                    && ReferenceEquals(Backend, other.Backend) && FontSize == other.FontSize
                    && FontStyle == other.FontStyle && ImagePosition == other.ImagePosition
                    && PadLeft == other.PadLeft && PadRight == other.PadRight
                    && PadTop == other.PadTop && PadBottom == other.PadBottom;
            }

            public override bool Equals(object obj)
            {
                return obj is MeasureKey && Equals((MeasureKey)obj);
            }

            public override int GetHashCode()
            {
                int h = Text == null ? 0 : StringComparer.Ordinal.GetHashCode(Text);
                h = (h * 397) ^ FontKind;
                h = (h * 397) ^ Anchor;
                h = (h * 397) ^ WordWrap;
                h = (h * 397) ^ WidthBits;
                h = (h * 397) ^ RuntimeHelpers.GetHashCode(Style);
                h = (h * 397) ^ RuntimeHelpers.GetHashCode(FontAsset);
                h = (h * 397) ^ RuntimeHelpers.GetHashCode(Backend);
                h = (h * 397) ^ FontSize;
                h = (h * 397) ^ FontStyle;
                h = (h * 397) ^ ImagePosition;
                h = (h * 397) ^ PadLeft;
                h = (h * 397) ^ PadRight;
                h = (h * 397) ^ PadTop;
                return (h * 397) ^ PadBottom;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mCalcHeight == null || mCalcSize == null) return new MethodBase[0];
            return new MethodBase[] { mCalcHeight, mCalcSize };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mCalcHeight == null || mCalcSize == null)
                throw new MissingMethodException("G9820 Text.CalcHeight/CalcSize 签名缺失");
            harmony.Patch(mCalcHeight,
                prefix: Patch(nameof(CalcHeightPrefix)),
                postfix: Patch(nameof(CalcHeightPostfix)));
            harmony.Patch(mCalcSize,
                prefix: Patch(nameof(CalcSizePrefix)),
                postfix: Patch(nameof(CalcSizePostfix)));
        }

        private static HarmonyMethod Patch(string name)
        {
            MethodInfo m = typeof(G9820).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) throw new MissingMethodException("G9820补丁方法缺失:" + name);
            return new HarmonyMethod(m);
        }

        private static bool RuntimeReady()
        {
            if (!Gate.CanUse(State)) return false;
            if (memoRevision != Gate.ContractRevision)
            {
                Clear();
                memoRevision = Gate.ContractRevision;
            }
            return fFontStyles != null && pBackendCurrent != null;
        }

        private static bool TryMakeKey(string text, float width, out MeasureKey key)
        {
            key = default(MeasureKey);
            if (string.IsNullOrEmpty(text) || text.Length > MaxCachedTextLength) return false;
            try
            {
                GUIStyle[] styles = fFontStyles.GetValue(null) as GUIStyle[];
                if (styles == null) return false;
                int font = (int)Verse.Text.Font;
                if (font < 0 || font >= styles.Length) return false;
                GUIStyle style = styles[font];
                if (style == null) return false;
                object backend = pBackendCurrent.GetValue(null, null);
                if (backend == null) return false; // 非 OnGUI/后端未就绪：不缓存
                key = new MeasureKey(text, width, style, style.font, backend, font,
                    (int)Verse.Text.Anchor, Verse.Text.WordWrap ? 1 : 0);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9820", e);
                faults++;
                return false;
            }
        }

        [HarmonyPrefix]
        private static bool CalcHeightPrefix(string text, float width, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!RuntimeReady()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            MeasureKey key;
            if (!TryMakeKey(text, width, out key)) { bypasses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (hasLastHeight && key.Equals(lastHeightKey))
            {
                __result = lastHeightValue;
                heightHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            float value;
            if (HeightMemo.TryGetValue(key, out value))
            {
                lastHeightKey = key;
                lastHeightValue = value;
                hasLastHeight = true;
                __result = value;
                heightHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            if (meter) ModuleProbe.Miss(Slot);
            heightMisses++;
            return true;
        }

        [HarmonyPostfix]
        private static void CalcHeightPostfix(string text, float width, ref float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!RuntimeReady()) return;
            MeasureKey key;
            if (!TryMakeKey(text, width, out key)) return;
            if (HeightMemo.ContainsKey(key)) return;
            while (HeightMemo.Count >= MaxEntriesPerTable || heightChars + text.Length > MaxCharsPerTable)
            {
                if (HeightOrder.Count == 0) { HeightMemo.Clear(); heightChars = 0; break; }
                MeasureKey old = HeightOrder.Dequeue();
                if (HeightMemo.Remove(old)) heightChars -= old.Text.Length;
                if (hasLastHeight && old.Equals(lastHeightKey)) hasLastHeight = false;
                heightEvictions++;
            }
            HeightMemo.Add(key, __result);
            HeightOrder.Enqueue(key);
            heightChars += text.Length;
            lastHeightKey = key;
            lastHeightValue = __result;
            hasLastHeight = true;
            heightWrites++;
        }

        [HarmonyPrefix]
        private static bool CalcSizePrefix(string text, ref Vector2 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!RuntimeReady()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            MeasureKey key;
            if (!TryMakeKey(text, 0f, out key)) { bypasses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (hasLastSize && key.Equals(lastSizeKey))
            {
                __result = lastSizeValue;
                sizeHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            Vector2 value;
            if (SizeMemo.TryGetValue(key, out value))
            {
                lastSizeKey = key;
                lastSizeValue = value;
                hasLastSize = true;
                __result = value;
                sizeHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            if (meter) ModuleProbe.Miss(Slot);
            sizeMisses++;
            return true;
        }

        [HarmonyPostfix]
        private static void CalcSizePostfix(string text, ref Vector2 __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!RuntimeReady()) return;
            MeasureKey key;
            if (!TryMakeKey(text, 0f, out key)) return;
            if (SizeMemo.ContainsKey(key)) return;
            while (SizeMemo.Count >= MaxEntriesPerTable || sizeChars + text.Length > MaxCharsPerTable)
            {
                if (SizeOrder.Count == 0) { SizeMemo.Clear(); sizeChars = 0; break; }
                MeasureKey old = SizeOrder.Dequeue();
                if (SizeMemo.Remove(old)) sizeChars -= old.Text.Length;
                if (hasLastSize && old.Equals(lastSizeKey)) hasLastSize = false;
                sizeEvictions++;
            }
            SizeMemo.Add(key, __result);
            SizeOrder.Enqueue(key);
            sizeChars += text.Length;
            lastSizeKey = key;
            lastSizeValue = __result;
            hasLastSize = true;
            sizeWrites++;
        }

        public static void Clear()
        {
            SizeMemo.Clear();
            HeightMemo.Clear();
            SizeOrder.Clear();
            HeightOrder.Clear();
            sizeChars = heightChars = 0;
            hasLastSize = hasLastHeight = false;
            lastSizeKey = lastHeightKey = default(MeasureKey);
            memoRevision = Gate.ContractRevision;
        }

        public static string Report()
        {
            return "G9820 sizeHit=" + sizeHits + " sizeMiss=" + sizeMisses + " heightHit=" + heightHits + " heightMiss=" + heightMisses + " bypass=" + bypasses + " faults=" + faults + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Stats()
        {
            return "G9820 sizeHit=" + sizeHits + " sizeMiss=" + sizeMisses + " sizeWrite=" + sizeWrites
                + " sizeEvict=" + sizeEvictions + " heightHit=" + heightHits + " heightMiss=" + heightMisses
                + " heightWrite=" + heightWrites + " heightEvict=" + heightEvictions
                + " bypass=" + bypasses + " faults=" + faults
                + " sizeEntries=" + SizeMemo.Count + " heightEntries=" + HeightMemo.Count;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mCalcHeight = AccessTools.Method(typeof(Text), "CalcHeight",
                    new Type[] { typeof(string), typeof(float) }, null);
                mCalcSize = AccessTools.Method(typeof(Text), "CalcSize",
                    new Type[] { typeof(string) }, null);
                mCurFontStyle = AccessTools.Method(typeof(Text), "get_CurFontStyle", Type.EmptyTypes);
                fFontStyles = AccessTools.Field(typeof(Text), "fontStyles");
                fTmpContent = AccessTools.Field(typeof(Text), "tmpTextGUIContent");
                Type backend = AccessTools.TypeByName("UnityStubs.Gui.GuiBackend");
                if (backend != null)
                    pBackendCurrent = backend.GetProperty("Current",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9820", e);
                mCalcHeight = mCalcSize = mCurFontStyle = null;
                fFontStyles = fTmpContent = null;
                pBackendCurrent = null;
            }
        }

        // ================== Validate：纯静态形态锚，不读运行期 State ==================
        private sealed class Ins
        {
            public int Offset;
            public OpCode Op;
            public object Operand;
        }

        private static readonly Dictionary<ushort, OpCode> OpTable = BuildOpTable();
        private static readonly Dictionary<ushort, int> OpWidths = BuildOpWidths();

        private static Dictionary<ushort, OpCode> BuildOpTable()
        {
            var d = new Dictionary<ushort, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)f.GetValue(null);
                d[unchecked((ushort)op.Value)] = op;
            }
            return d;
        }

        private static Dictionary<ushort, int> BuildOpWidths()
        {
            var d = new Dictionary<ushort, int>();
            foreach (KeyValuePair<ushort, OpCode> pair in OpTable)
            {
                int w;
                switch (pair.Value.OperandType)
                {
                    case OperandType.InlineNone: w = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: w = 1; break;
                    case OperandType.ShortInlineR: w = 4; break;
                    case OperandType.InlineVar:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType: w = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: w = 8; break;
                    case OperandType.InlineSwitch: w = -1; break;
                    default: w = 0; break;
                }
                d[pair.Key] = w;
            }
            return d;
        }

        private static bool TryDecode(MethodBase method, out List<Ins> result)
        {
            result = new List<Ins>();
            if (method == null) return false;
            MethodBody body;
            byte[] il;
            try { body = method.GetMethodBody(); il = body == null ? null : body.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9820", e); return false; }
            if (il == null || il.Length == 0 || OpTable.Count < 200) return false;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                ushort code = il[i++];
                if (code == 0xFE)
                {
                    if (i >= il.Length) return false;
                    code = (ushort)(0xFE00 | il[i++]);
                }
                OpCode op;
                int width;
                if (!OpTable.TryGetValue(code, out op) || !OpWidths.TryGetValue(code, out width)) return false;
                if (width < 0)
                {
                    if (i + 4 > il.Length) return false;
                    int count = BitConverter.ToInt32(il, i);
                    if (count < 0 || i + 4 + count * 4 > il.Length) return false;
                    i += 4 + count * 4;
                    result.Add(new Ins { Offset = start, Op = op, Operand = null });
                    continue;
                }
                if (i + width > il.Length) return false;
                object operand = null;
                try
                {
                    if (op.OperandType == OperandType.InlineMethod)
                        operand = method.Module.ResolveMethod(BitConverter.ToInt32(il, i));
                    else if (op.OperandType == OperandType.InlineField)
                        operand = method.Module.ResolveField(BitConverter.ToInt32(il, i));
                    else if (op.OperandType == OperandType.InlineType)
                        operand = method.Module.ResolveType(BitConverter.ToInt32(il, i));
                    else if (op.OperandType == OperandType.InlineString)
                        operand = method.Module.ResolveString(BitConverter.ToInt32(il, i));
                }
                catch (Exception e) { Probe.ReportException(Slot, "G9820", e); operand = null; }
                result.Add(new Ins { Offset = start, Op = op, Operand = operand });
                i += width;
            }
            return i == il.Length;
        }

        private static int CountOp(List<Ins> list, OpCode op)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].Op == op) n++;
            return n;
        }

        private static int CountCall(List<Ins> list, Type owner, string name)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                MethodBase m = list[i].Operand as MethodBase;
                if (m != null && m.DeclaringType == owner && m.Name == name) n++;
            }
            return n;
        }

        private static int CountField(List<Ins> list, FieldInfo field)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Operand is FieldInfo && (FieldInfo)list[i].Operand == field) n++;
            return n;
        }

        private static int OffsetOfCall(List<Ins> list, Type owner, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                MethodBase m = list[i].Operand as MethodBase;
                if (m != null && m.DeclaringType == owner && m.Name == name) return list[i].Offset;
            }
            return -1;
        }

        private static bool IsCallAt(List<Ins> list, int offset, Type owner, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Offset != offset) continue;
                MethodBase m = list[i].Operand as MethodBase;
                return m != null && m.DeclaringType == owner && m.Name == name;
            }
            return false;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G9820要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G9820宿主代际=" + Gate.HostGenerationName + "，本模块仅在 1.7 验证过";
                if (mCalcHeight == null || mCalcSize == null || mCurFontStyle == null)
                    return "G9820 Text 测量/样式锚点缺失";
                if (fFontStyles == null || !fFontStyles.IsStatic || fFontStyles.FieldType != typeof(GUIStyle[]))
                    return "G9820 Text.fontStyles 必须是 static GUIStyle[]";
                if (fTmpContent == null || !fTmpContent.IsStatic || fTmpContent.FieldType != typeof(GUIContent))
                    return "G9820 Text.tmpTextGUIContent 必须是 static GUIContent";
                if (pBackendCurrent == null || !pBackendCurrent.GetGetMethod(true).IsStatic)
                    return "G9820 UnityStubs.Gui.GuiBackend.Current 静态属性缺失";

                List<Ins> h, s, style;
                if (!TryDecode(mCalcHeight, out h) || !TryDecode(mCalcSize, out s)
                    || !TryDecode(mCurFontStyle, out style))
                    return "G9820 真 IL 解码失败";
                if (mCalcHeight.GetMethodBody().GetILAsByteArray().Length != 33 || h.Count != 9
                    || mCalcSize.GetMethodBody().GetILAsByteArray().Length != 32 || s.Count != 8)
                    return "G9820 CalcHeight/CalcSize codeSize 或指令数漂移（要求 33/9 与 32/8）";
                if (mCalcHeight.GetMethodBody().ExceptionHandlingClauses.Count != 0
                    || mCalcSize.GetMethodBody().ExceptionHandlingClauses.Count != 0)
                    return "G9820 测量方法异常处理子句漂移（要求0）";
                if (CountCall(h, typeof(ColoredText), "StripTags") != 1
                    || CountCall(s, typeof(ColoredText), "StripTags") != 1
                    || CountCall(h, typeof(Text), "get_CurFontStyle") != 1
                    || CountCall(s, typeof(Text), "get_CurFontStyle") != 1)
                    return "G9820 StripTags/CurFontStyle 调用计数漂移（要求各1）";
                if (CountCall(h, typeof(GUIStyle), "CalcHeight") != 1
                    || CountCall(h, typeof(GUIStyle), "CalcSize") != 0
                    || CountCall(s, typeof(GUIStyle), "CalcSize") != 1
                    || CountCall(s, typeof(GUIStyle), "CalcHeight") != 0)
                    return "G9820 GUIStyle 测量调用互斥形态漂移";
                if (CountField(h, fTmpContent) != 2 || CountField(s, fTmpContent) != 2)
                    return "G9820 tmpTextGUIContent 读取次数漂移（要求各2）";
                if (!IsCallAt(h, 0x0006, typeof(ColoredText), "StripTags")
                    || !IsCallAt(h, 0x0010, typeof(Text), "get_CurFontStyle")
                    || !IsCallAt(h, 0x001B, typeof(GUIStyle), "CalcHeight")
                    || !IsCallAt(s, 0x0006, typeof(ColoredText), "StripTags")
                    || !IsCallAt(s, 0x0010, typeof(Text), "get_CurFontStyle")
                    || !IsCallAt(s, 0x001A, typeof(GUIStyle), "CalcSize"))
                    return "G9820 测量调用真 IL 偏移漂移（要求 .../.../001B 与 .../.../001A）";
                if (h[h.Count - 1].Offset != 0x20 || s[s.Count - 1].Offset != 0x1F
                    || h[h.Count - 1].Op != OpCodes.Ret || s[s.Count - 1].Op != OpCodes.Ret)
                    return "G9820 测量方法末尾 ret 偏移漂移";

                if (mCurFontStyle.GetMethodBody().GetILAsByteArray().Length != 88 || style.Count != 32
                    || CountField(style, fFontStyles) != 3
                    || CountCall(style, typeof(GUIStyle), "set_alignment") != 1
                    || CountCall(style, typeof(GUIStyle), "set_wordWrap") != 1)
                    return "G9820 CurFontStyle 形态漂移（要求88/32、fontStyles=3、alignment=1、wordWrap=1）";

                MethodInfo gsSize = AccessTools.Method(typeof(GUIStyle), "CalcSize",
                    new Type[] { typeof(GUIContent) }, null);
                MethodInfo gsHeight = AccessTools.Method(typeof(GUIStyle), "CalcHeight",
                    new Type[] { typeof(GUIContent), typeof(float) }, null);
                MethodInfo measure = AccessTools.Method(typeof(GUIStyle), "MeasureText",
                    new Type[] { typeof(string), typeof(float) }, null);
                List<Ins> us, uh, um;
                if (gsSize == null || gsHeight == null || measure == null
                    || !TryDecode(gsSize, out us) || !TryDecode(gsHeight, out uh) || !TryDecode(measure, out um))
                    return "G9820 UnityStubs GUIStyle 测量依赖缺失或解码失败";
                if (gsSize.GetMethodBody().GetILAsByteArray().Length != 253 || us.Count != 95
                    || gsHeight.GetMethodBody().GetILAsByteArray().Length != 286 || uh.Count != 112
                    || measure.GetMethodBody().GetILAsByteArray().Length != 47 || um.Count != 22)
                    return "G9820 UnityStubs CalcSize/CalcHeight/MeasureText 指纹漂移";
                if (CountCall(us, typeof(GUIStyle), "MeasureText") != 1
                    || CountCall(uh, typeof(GUIStyle), "MeasureText") < 1
                    || CountCall(um, typeof(GUIStyle), "get_FontIndex") != 1
                    || CountCall(um, typeof(GUIStyle), "get_fontSize") != 1
                    || CountCall(um, typeof(GUIStyle), "get_fontStyle") != 1)
                    return "G9820 UnityStubs MeasureText 依赖调用计数漂移";

                if (AccessTools.Method(typeof(Text), "CalcSizeZZZ9820", new Type[] { typeof(string) }, null) != null
                    || AccessTools.Field(typeof(Text), "fontStylesZZZ9820") != null
                    || AccessTools.TypeByName("UnityStubs.Gui.GuiBackendZZZ9820") != null
                    || OffsetOfCall(h, typeof(Text), "CalcSize") >= 0)
                    return "G9820 负对照失败：编造成员被解析或出现了非预期测量调用";
                return null;
            }
            catch (Exception e)
            {
                return "G9820锚点失败：" + (e == null ? "null" : e.GetType().Name);
            }
        }
    }
}


// Id: G9820
// ContractId: G9820.D9.1.text-native-measure-memo.v1
// Bind: RimLean.G9820.Bind(ModuleState)
// Targets: RimLean.G9820.Targets()


// Install: RimLean.G9820.Install(Harmony)（逐目标手工配对，避免 float/Vector2 __result 串挂）
// Prefix: CalcHeightPrefix / CalcSizePrefix（命中写 __result + return false；未命中/降级 return true）
// Postfix: CalcHeightPostfix / CalcSizePostfix（原版结果按完备键回填）
// Validate: RimLean.G9820.Validate()（纯静态真 IL 锚 + UnityStubs 依赖 + 负对照）
// Clear: RimLean.G9820.Clear()
// Stats: RimLean.G9820.Stats()
// HostGen: V17
// 降级: Gate.CanUse(State) 为假、后端/样式字段不可读、键构造异常、超长串 ⇒ 原样放行；
//       无 transpiler；prefix 异常由 Harmony 按原版失败处理，postfix 不改变返回值。


// 待框架主入口接线（本文件未做）：
//   1) build-17-precise.rsp 增加 Source\G9820.cs；
//   2) ModuleProbe.Manifest 增加 new ManifestRow("G9820", typeof(G9820), nameof(G9820.Bind),
//      ProbeSideFx.UNKNOWN, "RimLean.G9820.Bind")，并同步 ManifestRows；
//   3) CoexistExemptions 登记 G8651,G9820 与 M08,G9820 的 Text.CalcHeight/CalcSize 同目标共存：
//      G8651 是 StripTags 结果缓存，G9820 是 GUIStyle 原生排版结果缓存，机制层不同；M08 仅 V16。
//   4) 仍须编译、真实 Patch/Validate 与独立复核后才能启用。
