using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using UnityEngine;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9008 · TextLayout::PositionOf(int) 光标坐标单趟定行加行内二分
    //
    
    
    
    //            ⇒ Transpiler 先 IL.Copy 快照再只改副本上那一条 call，其余指令一字不动；
    //              前缀放行走原体时，原体的定行也走单趟 FastLineOf。
    
    //            ⇒ lines/pieces 只在 Layout 内被清空重建；一进排版就作废本实例双槽
    //              与逐行单调标记，即使 Layout 中途抛异常也不会留下按旧排版算的坐标。
    //
    
    // HitTestIndex 且由 [051] 的 Layout Postfix 单次注册维护 Epoch。本模块不依赖
    // 其它模块是否装载，自带 ConditionalWeakTable 按实例缓存并以 Layout 前缀失效，
    // 语义等价（同一 Layout 代内 lines/pieces/source 不变），装载顺序独立。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    //   LineOf(int)（对当前版本实读）：逐行比较，空行走 LineStartIndex(i) 后向扫描，
    
    //   从 li+1 向后找第一个 PieceCount>0 的行 j 返回 Max(0, pieces[j行首].Start-(j-li))，
    //   无则返回 Max(0, source.Length-(lines.Count-1-li))。
    //
    // 行为等价论证：
    
    //     更新次序与 LineOf 逐行相同；空行段只向后找一次锚行 j，段内按
    //     LineStartIndex 原公式 Max(0, anchorStart-(j-i)) 或尾段公式递推。
    //     Max(0, Max(0, v)-1) 恒等于 Max(0, v-1)，全整数域含钳位边界成立。
    //   · 行内二分：仅当 PieceCount>8 且逐片核实 Length>=0、End=Start+Length
    //     非递减时，二分取第一个 End>=index 的 Piece 并对其复用原循环单步逻辑；
    //     全表 End 均小于 index 时与原体一致取最后一片的 X+Width。
    
    
    //     必同时有 index>Start 且 index>End）。非单调或负 Length 直接走
    //     逐字复刻的原线性循环。
    //   · Measure 只对严格落在内部的命中片调用（原体对已越过的片走 X+Width，
    //     从不调 AdvancesOf），故跳过无关片无副作用差。本模块经 public 的
    //     CodePointAt(in Piece, int, out float) 按 GlyphAdvances.Measure 的
    //     同一循环（逐码点累加，代理对前进 2）复刻，不反射私有 AdvancesOf，
    //     不触碰 GlyphAdvances::CreateTable。
    //   · 双槽微缓存：仅存同一次查询的完整坐标，命中前逐项核对代际、行数、
    //     片数、源串引用、Scale，以及槽内记录的行首/片数/Top 与命中片的
    //     Start/Length/X/Width/Style/Size 指纹；任一不符即按未命中重算，
    //     Layout 前缀另行整体作废。
    //   · 边界：lines.Count==0 返回 Vector2.zero（同原体）；空行 PieceCount<=0
    //     时原循环不执行、x=0，返回 (0, Top)；行或片范围越界、源串为空等
    //     异常形态一律放行原体（前缀 return true），由原体抛与原版相同的异常。
    //
    // 明确不做项：不与 G9006/G9007 共享缓存结构（独立 CWT，各自在 Layout
    // 前缀失效）；不缓存跨 Layout 的坐标；不反射调用实例成员且绝不传 null
    // 接收者；不改动 AdvancesOf/GlyphAdvances 的任何内部表。
    // =====================================================================
    [LeanModule("G9008", "文本光标坐标快速定位", 1, HostGen.V17)]
    public static class G9008
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（867）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 866;

        public const string ContractId = "G9008.TextLayout.PositionOf.binary-search.v1";
        public const string ContractDescription =
            @"改什么：把「字符下标 → 光标坐标」改快。原实现每次先用 LineOf 逐行定行
            （每遇一个空行就从该行再向后扫到下一个非空行，连续空行越多越慢，最坏平方级），
            再从行首逐个走该行的文本片。同一份排版里行与片的划分是固定的，
            本模块定行只走一趟（对每段连续空行只向后找一次锚行，其余行按原公式递推），
            并在行内文本片多于 8 个且片尾坐标单调递增时改用二分查找，只对真正命中
            的那一片按原算法量宽；光标和选区常对相邻的两个下标反复查询，
            本模块另备两个小槽，同一份排版内记下最近两次完整坐标，下次同下标直接返回。
            ";

        private static MethodInfo positionOfMethod;
        private static MethodInfo lineOfMethod;
        private static MethodInfo lineStartIndexMethod;
        private static MethodInfo layoutMethod;
        private static MethodInfo codePointAtMethod;
        private static PropertyInfo linesProperty;
        private static PropertyInfo piecesProperty;
        private static PropertyInfo sourceProperty;
        private static PropertyInfo scaleProperty;
        private static FieldInfo linePieceStartField;
        private static FieldInfo linePieceCountField;
        private static FieldInfo lineTopField;
        private static FieldInfo pieceStartField;
        private static FieldInfo pieceLengthField;
        private static FieldInfo pieceXField;
        private static FieldInfo pieceWidthField;
        private static FieldInfo pieceStyleField;
        private static FieldInfo pieceSizeField;
        private static bool resolved;

        // 双槽微缓存的一个槽：只保存一次完整查询的坐标与可核对的指纹。
        // 探针 const int Slot 与嵌套类同名会 CS0102 ⇒ 仅改嵌套类名为 PosSlot（字段与用法不变）。
        private sealed class PosSlot
        {
            public bool Valid;
            public bool HasPos;
            public int QueryIndex;
            public int LineIdx;
            public Vector2 Pos;
            public int PieceStart;
            public int PieceCount;
            public float Top;
            public int PieceAbsIndex;
            public int FpStart;
            public int FpLength;
            public float FpX;
            public float FpWidth;
            public UnityEngine.FontStyle FpStyle;
            public float FpSize;
        }

        // 每个 TextLayout 实例一份缓存；随实例一起被 GC 回收。
        private sealed class PosCache
        {
            public bool Ready;
            public int Generation = -1;
            public string SourceRef;
            public int LinesCount = -1;
            public int PiecesCount = -1;
            public float Scale;
            public int[] LineStates;
            public readonly PosSlot Slot0 = new PosSlot();
            public readonly PosSlot Slot1 = new PosSlot();
            public bool NextSlotIsSlot1;
        }

        private static readonly ConditionalWeakTable<TextLayout, PosCache> Caches =
            new ConditionalWeakTable<TextLayout, PosCache>();
        private static readonly ConditionalWeakTable<TextLayout, PosCache>.CreateValueCallback CreateCacheCallback =
            CreateCache;

        private static int cacheGeneration;
        private static long queries, hits, fallbacks, slotHits, binarySearches, nonMonotonicLines, invalidations, transpilerRewrites, fastLineOfCalls;

        private static PosCache CreateCache(TextLayout key) { return new PosCache(); }

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i].Name != name) continue;
                if (parameterCount >= 0 && all[i].GetParameters().Length != parameterCount) continue;
                if (found != null) return null; // 同名同参数量重载 ⇒ 宁可 Block 也不猜
                found = all[i];
            }
            return found;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                positionOfMethod = FindMethod(typeof(TextLayout), "PositionOf", 1);
                lineOfMethod = FindMethod(typeof(TextLayout), "LineOf", 1);
                lineStartIndexMethod = FindMethod(typeof(TextLayout), "LineStartIndex", 1);
                layoutMethod = FindMethod(typeof(TextLayout), "Layout", 7);
                codePointAtMethod = FindMethod(typeof(TextLayout), "CodePointAt", 3);
                linesProperty = typeof(TextLayout).GetProperty("Lines", BindingFlags.Public | BindingFlags.Instance);
                piecesProperty = typeof(TextLayout).GetProperty("Pieces", BindingFlags.Public | BindingFlags.Instance);
                sourceProperty = typeof(TextLayout).GetProperty("Source", BindingFlags.Public | BindingFlags.Instance);
                scaleProperty = typeof(TextLayout).GetProperty("Scale", BindingFlags.Public | BindingFlags.Instance);
                linePieceStartField = typeof(TextLayout.Line).GetField("PieceStart", BindingFlags.Public | BindingFlags.Instance);
                linePieceCountField = typeof(TextLayout.Line).GetField("PieceCount", BindingFlags.Public | BindingFlags.Instance);
                lineTopField = typeof(TextLayout.Line).GetField("Top", BindingFlags.Public | BindingFlags.Instance);
                pieceStartField = typeof(TextLayout.Piece).GetField("Start", BindingFlags.Public | BindingFlags.Instance);
                pieceLengthField = typeof(TextLayout.Piece).GetField("Length", BindingFlags.Public | BindingFlags.Instance);
                pieceXField = typeof(TextLayout.Piece).GetField("X", BindingFlags.Public | BindingFlags.Instance);
                pieceWidthField = typeof(TextLayout.Piece).GetField("Width", BindingFlags.Public | BindingFlags.Instance);
                pieceStyleField = typeof(TextLayout.Piece).GetField("Style", BindingFlags.Public | BindingFlags.Instance);
                pieceSizeField = typeof(TextLayout.Piece).GetField("Size", BindingFlags.Public | BindingFlags.Instance);
            }
            catch (Exception)
            {
                positionOfMethod = null;
                lineOfMethod = null;
                lineStartIndexMethod = null;
                layoutMethod = null;
                codePointAtMethod = null;
                linesProperty = null;
                piecesProperty = null;
                sourceProperty = null;
                scaleProperty = null;
                linePieceStartField = null;
                linePieceCountField = null;
                lineTopField = null;
                pieceStartField = null;
                pieceLengthField = null;
                pieceXField = null;
                pieceWidthField = null;
                pieceStyleField = null;
                pieceSizeField = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (positionOfMethod != null) list.Add(positionOfMethod);
            if (layoutMethod != null) list.Add(layoutMethod);
            return list.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) return;
            MethodInfo prefix = typeof(G9008).GetMethod("PrefixPositionOf", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo transpiler = typeof(G9008).GetMethod("TranspilerPositionOf", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo layoutPrefix = typeof(G9008).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic);
            if (positionOfMethod != null && prefix != null && transpiler != null)
                harmony.Patch(positionOfMethod, prefix: new HarmonyMethod(prefix), transpiler: new HarmonyMethod(transpiler));
            if (layoutMethod != null && layoutPrefix != null)
                harmony.Patch(layoutMethod, prefix: new HarmonyMethod(layoutPrefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9008 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (positionOfMethod == null) return "G9008 目标 TextLayout::PositionOf(int) 缺失";
            if (positionOfMethod.IsStatic) return "G9008 TextLayout::PositionOf 应为实例方法，实测为静态";
            if (positionOfMethod.ReturnType != typeof(UnityEngine.Vector2))
                return "G9008 TextLayout::PositionOf 返回值应为 Vector2，实测为 " + positionOfMethod.ReturnType.Name;
            ParameterInfo[] positionOfParams = positionOfMethod.GetParameters();
            if (positionOfParams.Length != 1 || positionOfParams[0].ParameterType != typeof(int))
                return "G9008 TextLayout::PositionOf 参数应为 int，实测不符";
            if (lineOfMethod == null) return "G9008 TextLayout::LineOf(int) 缺失（等价性依据与转译锚点）";
            if (lineOfMethod.IsStatic) return "G9008 TextLayout::LineOf 应为实例方法，实测为静态";
            if (lineOfMethod.ReturnType != typeof(int))
                return "G9008 TextLayout::LineOf 返回值应为 int，实测为 " + lineOfMethod.ReturnType.Name;
            ParameterInfo[] lineOfParams = lineOfMethod.GetParameters();
            if (lineOfParams.Length != 1 || lineOfParams[0].ParameterType != typeof(int))
                return "G9008 TextLayout::LineOf 参数应为 int，实测不符";
            if (lineStartIndexMethod == null) return "G9008 TextLayout::LineStartIndex(int) 缺失（等价性依据）";
            if (lineStartIndexMethod.IsStatic) return "G9008 TextLayout::LineStartIndex 应为实例方法，实测为静态";
            if (lineStartIndexMethod.ReturnType != typeof(int))
                return "G9008 TextLayout::LineStartIndex 返回值应为 int，实测为 " + lineStartIndexMethod.ReturnType.Name;
            ParameterInfo[] lineStartIndexParams = lineStartIndexMethod.GetParameters();
            if (lineStartIndexParams.Length != 1 || lineStartIndexParams[0].ParameterType != typeof(int))
                return "G9008 TextLayout::LineStartIndex 参数应为 int，实测不符";
            if (layoutMethod == null) return "G9008 目标 TextLayout::Layout(...) 缺失";
            if (layoutMethod.IsStatic) return "G9008 TextLayout::Layout 应为实例方法，实测为静态";
            if (layoutMethod.ReturnType != typeof(void))
                return "G9008 TextLayout::Layout 返回值应为 void，实测为 " + layoutMethod.ReturnType.Name;
            ParameterInfo[] layoutParams = layoutMethod.GetParameters();
            if (layoutParams.Length != 7 || layoutParams[0].ParameterType != typeof(int)
                || layoutParams[1].ParameterType != typeof(float)
                || layoutParams[2].ParameterType != typeof(UnityEngine.FontStyle)
                || layoutParams[3].ParameterType != typeof(string)
                || layoutParams[4].ParameterType != typeof(float)
                || layoutParams[5].ParameterType != typeof(UnityEngine.Color)
                || layoutParams[6].ParameterType != typeof(bool))
                return "G9008 TextLayout::Layout 参数应为 int/float/FontStyle/string/float/Color/bool，实测不符";
            if (codePointAtMethod == null) return "G9008 TextLayout::CodePointAt 缺失（量宽等价路径）";
            if (codePointAtMethod.IsStatic) return "G9008 TextLayout::CodePointAt 应为实例方法，实测为静态";
            if (codePointAtMethod.ReturnType != typeof(int))
                return "G9008 TextLayout::CodePointAt 返回值应为 int，实测为 " + codePointAtMethod.ReturnType.Name;
            ParameterInfo[] cpParams = codePointAtMethod.GetParameters();
            if (cpParams.Length != 3 || !cpParams[2].IsOut)
                return "G9008 TextLayout::CodePointAt 参数极性异常（应为 in Piece/int/out float）";
            if (!cpParams[0].ParameterType.IsByRef ||
                cpParams[0].ParameterType.GetElementType() != typeof(TextLayout.Piece))
                return "G9008 TextLayout::CodePointAt 首参应为 Piece 的 in 引用，实测不符";
            if (cpParams[1].ParameterType != typeof(int))
                return "G9008 TextLayout::CodePointAt 第二参应为 int，实测不符";
            if (!cpParams[2].ParameterType.IsByRef ||
                cpParams[2].ParameterType.GetElementType() != typeof(float))
                return "G9008 TextLayout::CodePointAt 第三参应为 float 的 out 引用，实测不符";
            if (linesProperty == null || linesProperty.GetGetMethod(true) == null)
                return "G9008 TextLayout::Lines 属性缺失";
            if (linesProperty.GetGetMethod(true).IsStatic)
                return "G9008 TextLayout::Lines 应为实例属性，实测为静态";
            if (piecesProperty == null || piecesProperty.GetGetMethod(true) == null)
                return "G9008 TextLayout::Pieces 属性缺失";
            if (piecesProperty.GetGetMethod(true).IsStatic)
                return "G9008 TextLayout::Pieces 应为实例属性，实测为静态";
            if (sourceProperty == null || sourceProperty.GetGetMethod(true) == null)
                return "G9008 TextLayout::Source 属性缺失";
            if (sourceProperty.GetGetMethod(true).IsStatic)
                return "G9008 TextLayout::Source 应为实例属性，实测为静态";
            if (scaleProperty == null || scaleProperty.GetGetMethod(true) == null)
                return "G9008 TextLayout::Scale 属性缺失";
            if (scaleProperty.GetGetMethod(true).IsStatic)
                return "G9008 TextLayout::Scale 应为实例属性，实测为静态";
            if (linePieceStartField == null || linePieceStartField.IsStatic)
                return "G9008 TextLayout.Line::PieceStart 缺失或为静态（应为实例字段）";
            if (linePieceCountField == null || linePieceCountField.IsStatic)
                return "G9008 TextLayout.Line::PieceCount 缺失或为静态（应为实例字段）";
            if (lineTopField == null || lineTopField.IsStatic)
                return "G9008 TextLayout.Line::Top 缺失或为静态（应为实例字段）";
            if (pieceStartField == null || pieceStartField.IsStatic)
                return "G9008 TextLayout.Piece::Start 缺失或为静态（应为实例字段）";
            if (pieceLengthField == null || pieceLengthField.IsStatic)
                return "G9008 TextLayout.Piece::Length 缺失或为静态（应为实例字段）";
            if (pieceXField == null || pieceXField.IsStatic)
                return "G9008 TextLayout.Piece::X 缺失或为静态（应为实例字段）";
            if (pieceWidthField == null || pieceWidthField.IsStatic)
                return "G9008 TextLayout.Piece::Width 缺失或为静态（应为实例字段）";
            if (pieceStyleField == null || pieceStyleField.IsStatic)
                return "G9008 TextLayout.Piece::Style 缺失或为静态（应为实例字段）";
            if (pieceSizeField == null || pieceSizeField.IsStatic)
                return "G9008 TextLayout.Piece::Size 缺失或为静态（应为实例字段）";
            if (linesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Line>))
                return "G9008 TextLayout::Lines 返回类型异常（应为 IReadOnlyList<Line>）";
            if (piecesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Piece>))
                return "G9008 TextLayout::Pieces 返回类型异常（应为 IReadOnlyList<Piece>）";
            if (sourceProperty.PropertyType != typeof(string))
                return "G9008 TextLayout::Source 返回类型异常（应为 string）";
            if (scaleProperty.PropertyType != typeof(float))
                return "G9008 TextLayout::Scale 返回类型异常（应为 float）";
            if (linePieceStartField.FieldType != typeof(int))
                return "G9008 TextLayout.Line::PieceStart 字段类型异常（应为 int）";
            if (linePieceCountField.FieldType != typeof(int))
                return "G9008 TextLayout.Line::PieceCount 字段类型异常（应为 int）";
            if (lineTopField.FieldType != typeof(float))
                return "G9008 TextLayout.Line::Top 字段类型异常（应为 float）";
            if (pieceStartField.FieldType != typeof(int))
                return "G9008 TextLayout.Piece::Start 字段类型异常（应为 int）";
            if (pieceLengthField.FieldType != typeof(int))
                return "G9008 TextLayout.Piece::Length 字段类型异常（应为 int）";
            if (pieceXField.FieldType != typeof(float))
                return "G9008 TextLayout.Piece::X 字段类型异常（应为 float）";
            if (pieceWidthField.FieldType != typeof(float))
                return "G9008 TextLayout.Piece::Width 字段类型异常（应为 float）";
            if (pieceStyleField.FieldType != typeof(UnityEngine.FontStyle))
                return "G9008 TextLayout.Piece::Style 字段类型异常（应为 FontStyle）";
            if (pieceSizeField.FieldType != typeof(float))
                return "G9008 TextLayout.Piece::Size 字段类型异常（应为 float）";
            if (typeof(G9008).GetMethod("PrefixPositionOf", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9008 Prefix 方法签名异常";
            if (typeof(G9008).GetMethod("TranspilerPositionOf", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9008 Transpiler 方法签名异常";
            if (typeof(G9008).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9008 Layout 失效前缀方法签名异常";
            if (typeof(G9008).GetMethod("FastLineOf", BindingFlags.Static | BindingFlags.Public) == null)
                return "G9008 FastLineOf 方法签名异常";
            // 锚点核验：LineOf 与 PositionOf 同属 RimWorld.dll，MethodDef token 可直接比数值。
            int callRefs = TokenCount(positionOfMethod, lineOfMethod.MetadataToken);
            if (callRefs != 1)
                return "G9008 PositionOf 内 call LineOf 锚点数=" + callRefs + "，要求 1（转译锚点已漂移）";
            int topRefs = TokenCount(positionOfMethod, lineTopField.MetadataToken);
            if (topRefs < 1)
                return "G9008 PositionOf 的 Line.Top 锚点数=" + topRefs + "，要求至少 1（宿主 IL 已漂移）";
            return null;
        }

        private static int TokenCount(MethodBase host, int token)
        {
            if (host == null) return -1;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return -1; }
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte b0 = (byte)token, b1 = (byte)(token >> 8), b2 = (byte)(token >> 16), b3 = (byte)(token >> 24);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            return n;
        }

        private static void ClearSlot(PosSlot slot)
        {
            if (slot == null) return;
            slot.Valid = false;
            slot.HasPos = false;
        }

        private static void ResetCache(PosCache cache, string source, int linesCount, int piecesCount, float scale)
        {
            cache.Ready = true;
            cache.Generation = cacheGeneration;
            cache.SourceRef = source;
            cache.LinesCount = linesCount;
            cache.PiecesCount = piecesCount;
            cache.Scale = scale;
            cache.LineStates = null;
            ClearSlot(cache.Slot0);
            ClearSlot(cache.Slot1);
            cache.NextSlotIsSlot1 = false;
        }

        private static bool SnapshotMatches(PosCache cache, string source, int linesCount, int piecesCount, float scale)
        {
            return cache.Ready
                && cache.Generation == cacheGeneration
                && object.ReferenceEquals(cache.SourceRef, source)
                && cache.LinesCount == linesCount
                && cache.PiecesCount == piecesCount
                && cache.Scale.Equals(scale);
        }

        private static bool SlotMatches(PosSlot slot, IReadOnlyList<TextLayout.Line> lines, IReadOnlyList<TextLayout.Piece> pieces)
        {
            if (slot == null || !slot.Valid || !slot.HasPos) return false;
            if ((uint)slot.LineIdx >= (uint)lines.Count) return false;
            TextLayout.Line line = lines[slot.LineIdx];
            if (line.PieceStart != slot.PieceStart || line.PieceCount != slot.PieceCount || !line.Top.Equals(slot.Top)) return false;
            if (slot.PieceAbsIndex >= 0)
            {
                if (line.PieceCount <= 0) return false;
                if (slot.PieceAbsIndex < line.PieceStart) return false;
                if (slot.PieceAbsIndex >= pieces.Count) return false;
                if (slot.PieceAbsIndex - line.PieceStart >= line.PieceCount) return false;
                TextLayout.Piece p = pieces[slot.PieceAbsIndex];
                return p.Start == slot.FpStart && p.Length == slot.FpLength
                    && p.X.Equals(slot.FpX) && p.Width.Equals(slot.FpWidth)
                    && p.Style == slot.FpStyle && p.Size.Equals(slot.FpSize);
            }
            return line.PieceCount <= 0;
        }

        private static void StoreSlot(PosCache cache, int index, int lineIdx, Vector2 pos,
            TextLayout.Line line, IReadOnlyList<TextLayout.Piece> pieces, int pieceAbsIndex)
        {
            PosSlot slot;
            if (cache.Slot0.Valid && cache.Slot0.HasPos && cache.Slot0.QueryIndex == index) slot = cache.Slot0;
            else if (cache.Slot1.Valid && cache.Slot1.HasPos && cache.Slot1.QueryIndex == index) slot = cache.Slot1;
            else if (!cache.Slot0.Valid) slot = cache.Slot0;
            else if (!cache.Slot1.Valid) slot = cache.Slot1;
            else
            {
                slot = cache.NextSlotIsSlot1 ? cache.Slot1 : cache.Slot0;
                cache.NextSlotIsSlot1 = !cache.NextSlotIsSlot1;
            }
            slot.Valid = true;
            slot.HasPos = true;
            slot.QueryIndex = index;
            slot.LineIdx = lineIdx;
            slot.Pos = pos;
            slot.PieceStart = line.PieceStart;
            slot.PieceCount = line.PieceCount;
            slot.Top = line.Top;
            slot.PieceAbsIndex = pieceAbsIndex;
            if (pieceAbsIndex >= 0)
            {
                TextLayout.Piece p = pieces[pieceAbsIndex];
                slot.FpStart = p.Start;
                slot.FpLength = p.Length;
                slot.FpX = p.X;
                slot.FpWidth = p.Width;
                slot.FpStyle = p.Style;
                slot.FpSize = p.Size;
            }
            else
            {
                slot.FpStart = 0;
                slot.FpLength = 0;
                slot.FpX = 0f;
                slot.FpWidth = 0f;
                slot.FpStyle = UnityEngine.FontStyle.Normal;
                slot.FpSize = 0f;
            }
        }

        // 与 LineOf 逐行同序的单趟定行；任何范围异常返回 false 交还调用方放行原体。
        private static bool TryFindLine(IReadOnlyList<TextLayout.Line> lines, IReadOnlyList<TextLayout.Piece> pieces,
            string source, int index, out int lineIdx)
        {
            lineIdx = 0;
            int n = lines.Count;
            if (n <= 1) return true; // 原体循环条件 1 < Count 为假 ⇒ 恒 0
            int result = 0;
            int i = 1;
            while (i < n)
            {
                TextLayout.Line line = lines[i];
                if (line.PieceCount > 0)
                {
                    if ((uint)line.PieceStart >= (uint)pieces.Count) return false;
                    if (pieces[line.PieceStart].Start > index) { lineIdx = result; return true; }
                    result = i;
                    i++;
                    continue;
                }
                // 空行段：只向后找一次锚行 j（= LineStartIndex 的扫描终点）。
                int j = i;
                while (j < n && lines[j].PieceCount <= 0) j++;
                if (j < n)
                {
                    TextLayout.Line anchor = lines[j];
                    if ((uint)anchor.PieceStart >= (uint)pieces.Count) return false;
                    int anchorStart = pieces[anchor.PieceStart].Start;
                    while (i < j)
                    {
                        int start = anchorStart - (j - i);
                        if (start < 0) start = 0;
                        if (start > index) { lineIdx = result; return true; }
                        result = i;
                        i++;
                    }
                }
                else
                {
                    int length = source.Length;
                    while (i < n)
                    {
                        int start = length - (n - 1 - i);
                        if (start < 0) start = 0;
                        if (start > index) { lineIdx = result; return true; }
                        result = i;
                        i++;
                    }
                }
            }
            lineIdx = result;
            return true;
        }

        // 转译路径的落点（必须 public：它会被 PositionOf 的方法体直接 call）。
        // 单趟不可行时回落宿主 LineOf 本身复刻原行为（含其异常）。
        public static int FastLineOf(TextLayout layout, int index)
        {
            fastLineOfCalls++;
            try
            {
                if (layout != null)
                {
                    IReadOnlyList<TextLayout.Line> lines = layout.Lines;
                    IReadOnlyList<TextLayout.Piece> pieces = layout.Pieces;
                    string source = layout.Source;
                    int lineIdx;
                    if (lines != null && pieces != null && source != null &&
                        TryFindLine(lines, pieces, source, index, out lineIdx)) return lineIdx;
                }
            }
            catch (Exception)
            {
            }
            return layout.LineOf(index);
        }

        // 按 GlyphAdvances.Measure 的同一循环复刻命中片量宽：
        // 逐码点经 public CodePointAt 累加，代理字符对前进 2，与原体同序同浮点累加。
        private static bool TryMeasurePieceX(TextLayout layout, TextLayout.Piece piece, int index, out float x)
        {
            x = 0f;
            if (layout.Source == null) return false;
            float sum = 0f;
            int i = piece.Start;
            while (i < index)
            {
                float w;
                int adv = layout.CodePointAt(piece, i, out w);
                if (adv <= 0) return false;
                sum += w;
                i += adv;
            }
            x = piece.X + sum;
            return true;
        }

        // 原循环的一步：算出本片的 x，并报告原体是否会 break。
        private static bool ComputePieceX(TextLayout layout, TextLayout.Piece piece, int index, out float x, out bool breakOut)
        {
            x = 0f;
            breakOut = false;
            int end = piece.Start + piece.Length;
            if (index <= piece.Start) { x = piece.X; breakOut = true; return true; }
            if (index >= end)
            {
                x = piece.X + piece.Width;
                if (index <= end) breakOut = true;
                return true;
            }
            if (piece.Start < 0) return false;
            float mx;
            if (!TryMeasurePieceX(layout, piece, index, out mx)) return false;
            x = mx;
            breakOut = true;
            return true;
        }

        // 首次为该行核实：全部 Length>=0 且 End 非递减。结果随 Layout 代际作废。
        private static bool EnsureMonotonic(PosCache cache, int linesCount,
            IReadOnlyList<TextLayout.Piece> pieces, int lineIdx, TextLayout.Line line)
        {
            if (cache.LineStates == null || cache.LineStates.Length != linesCount)
                cache.LineStates = new int[linesCount];
            int st = cache.LineStates[lineIdx];
            if (st == 1) return true;
            if (st == 2) return false;
            bool ok = true;
            bool first = true;
            int prevEnd = 0;
            int rangeEnd = line.PieceStart + line.PieceCount;
            for (int abs = line.PieceStart; abs < rangeEnd; abs++)
            {
                TextLayout.Piece p = pieces[abs];
                if (p.Length < 0) { ok = false; break; }
                int end = p.Start + p.Length;
                if (!first && !(prevEnd <= end)) { ok = false; break; }
                first = false;
                prevEnd = end;
            }
            cache.LineStates[lineIdx] = ok ? 1 : 2;
            if (!ok) nonMonotonicLines++;
            return ok;
        }

        private static bool TryComputePosition(TextLayout layout, int index, out Vector2 pos)
        {
            pos = Vector2.zero;
            IReadOnlyList<TextLayout.Line> lines = layout.Lines;
            if (lines == null) return false;
            int n = lines.Count;
            if (n == 0) { pos = Vector2.zero; return true; } // 与原体一致，连缓存也不必建
            IReadOnlyList<TextLayout.Piece> pieces = layout.Pieces;
            if (pieces == null) return false;
            string source = layout.Source;
            if (source == null) return false;

            PosCache cache = Caches.GetValue(layout, CreateCacheCallback);
            float scale = layout.Scale;
            if (!SnapshotMatches(cache, source, n, pieces.Count, scale))
                ResetCache(cache, source, n, pieces.Count, scale);

            if (cache.Slot0.QueryIndex == index && cache.Slot0.Valid && cache.Slot0.HasPos &&
                SlotMatches(cache.Slot0, lines, pieces))
            {
                pos = cache.Slot0.Pos;
                slotHits++;
                return true;
            }
            if (cache.Slot1.QueryIndex == index && cache.Slot1.Valid && cache.Slot1.HasPos &&
                SlotMatches(cache.Slot1, lines, pieces))
            {
                pos = cache.Slot1.Pos;
                slotHits++;
                return true;
            }

            int lineIdx;
            if (!TryFindLine(lines, pieces, source, index, out lineIdx)) return false;
            TextLayout.Line line = lines[lineIdx];

            float x = 0f;
            int pieceAbs = -1;
            if (line.PieceCount > 0)
            {
                if (line.PieceStart < 0) return false;
                if (line.PieceCount > pieces.Count - line.PieceStart) return false;
                int ps = line.PieceStart;
                int pc = line.PieceCount;
                int rangeEnd = ps + pc;
                if (pc > 8 && EnsureMonotonic(cache, n, pieces, lineIdx, line))
                {
                    binarySearches++;
                    int lo = ps, hi = rangeEnd - 1, ans = -1;
                    while (lo <= hi)
                    {
                        int mid = (lo + hi) >> 1;
                        TextLayout.Piece mp = pieces[mid];
                        if (mp.Start + mp.Length >= index) { ans = mid; hi = mid - 1; }
                        else lo = mid + 1;
                    }
                    if (ans < 0)
                    {
                        TextLayout.Piece last = pieces[rangeEnd - 1];
                        x = last.X + last.Width;
                        pieceAbs = rangeEnd - 1;
                    }
                    else
                    {
                        TextLayout.Piece p = pieces[ans];
                        float px;
                        bool brk;
                        if (!ComputePieceX(layout, p, index, out px, out brk)) return false;
                        x = px;
                        pieceAbs = ans;
                    }
                }
                else
                {
                    // 非单调 / 小行：逐字复刻原线性循环（含每步的 break 判定）。
                    for (int abs = ps; abs < rangeEnd; abs++)
                    {
                        TextLayout.Piece p = pieces[abs];
                        float px;
                        bool brk;
                        if (!ComputePieceX(layout, p, index, out px, out brk)) return false;
                        x = px;
                        pieceAbs = abs;
                        if (brk) break;
                    }
                }
            }

            pos = new Vector2(x, line.Top);
            StoreSlot(cache, index, lineIdx, pos, line, pieces, pieceAbs);
            return true;
        }

        // 前缀：算不出（异常形态）时返回 true，交还原生执行。
        private static bool PrefixPositionOf(TextLayout __instance, int index, ref Vector2 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            queries++;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Vector2 pos;
                if (TryComputePosition(__instance, index, out pos)) { __result = pos; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception)
            {
                fallbacks++;
                return true;
            }
        }

        // 只把 PositionOf 里那一条 call LineOf 换成 call FastLineOf；锚点数 != 1 时原样放行快照。
        private static IEnumerable<CodeInstruction> TranspilerPositionOf(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            bool mutated = false;
            try
            {
                original = IL.Copy(instructions);
                MethodInfo fast = typeof(G9008).GetMethod("FastLineOf", BindingFlags.Static | BindingFlags.Public);
                if (fast == null || lineOfMethod == null) { fallbacks++; return original; }
                int matches = 0, at = -1;
                for (int i = 0; i < original.Count; i++)
                {
                    if (!IsLineOfCall(original[i])) continue;
                    matches++;
                    at = i;
                }
                if (matches != 1 || at < 0) { fallbacks++; return original; }
                mutated = true;
                original[at].opcode = OpCodes.Call;
                original[at].operand = fast;
                transpilerRewrites++;
                return original;
            }
            catch (Exception)
            {
                fallbacks++;
                if (!mutated && original != null) return original;
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        private static bool IsLineOfCall(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            return mi.Name == "LineOf" && mi.DeclaringType == typeof(TextLayout) && mi.GetParameters().Length == 1;
        }

        // lines/pieces 只在 Layout 内变动 ⇒ 一进排版就作废本实例缓存（异常中断同样已作废）。
        private static void PrefixLayout(TextLayout __instance)
        {
            try
            {
                if (__instance == null) return;
                PosCache cache;
                if (Caches.TryGetValue(__instance, out cache))
                {
                    cache.Ready = false;
                    cache.LineStates = null;
                    ClearSlot(cache.Slot0);
                    ClearSlot(cache.Slot1);
                    invalidations++;
                }
            }
            catch (Exception)
            {
                fallbacks++;
            }
        }

        public static void Clear() { cacheGeneration++; }

        public static string Report()
        {
            return "G9008 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " slot-hits=" + slotHits + " binary=" + binarySearches
                + " non-monotonic=" + nonMonotonicLines + " invalidations=" + invalidations
                + " fast-lineof=" + fastLineOfCalls + " transpiler-rewrites=" + transpilerRewrites;
        }
    }
}
