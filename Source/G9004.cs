using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using UnityEngine;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9004 · TextLayout::IndexAt(Vector2) 点击定位二分/查表接管
    //
    
    // 主挂载点 : 同上（HarmonyPrefix，完整执行等价优化版后返回 false）
    
    //            ⇒ lines/pieces 只在 Layout 内被清空重建；一进排版就作废本实例索引，
    //              即使 Layout 中途抛异常，也不会留下按旧排版算出的过期索引。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // 而 LineAt(float)（48B 实读）是「i 自 0 起，y >= lines[i+1].Top 则 i++」的线性扫描，
    // LineStartIndex(int)（122B 实读）是「从 li+1 向后找第一个 PieceCount>0 的行 j，
    // 返回 Max(0, pieces[j.PieceStart].Start - (j-li))，找不到返回
    // Max(0, source.Length - (lines.Count-1-li))」。
    //
    
    //   · 行数 > 16 时按当前实例 lines/pieces/source 一次性建三张快照表：
    //     Tops（每行 Top 及单调标记）、LineStarts（每行 LineStartIndex 原返回值，反向单趟递推）、
    //     PieceEnds（每个 Piece 的 X+Width 及逐行单调标记）。
    //   · 行定位：Top 非递减时对 Tops 二分；否则逐字复刻原线性扫描。
    //   · 空行：直接读 LineStarts[num]，O(1)。
    //   · 行内 Piece 定位：该行 PieceCount>8、该行 PieceEnds 非递减且 p.x 非 NaN 时二分
    //     第一个 end > p.x 的 Piece；否则逐字复刻原线性跳过扫描。
    //   · 进入 Piece 后的逐码点扫描：比较式、步进与返回点逐字照原体（见下）。
    //
    // 行为严格等价论证：
    //   · 早退原样：lines.Count==0 或 source.Length==0 时原体返回 0；本模块行数 <= 16
    //     （含 0 行）一律放行原体、空源串也直接返回 0，与原体一致。
    //   · LineAt 二分：建表时逐项以 !(prev <= cur) 判 Top 非递减，NaN 与任何下降都命中
    //     该判据 ⇒ 回落逐字线性复刻（循环条件 y >= lines[i+1].Top 不变）。
    //     非递减时原循环停在「满足 Top[k] <= y 的最大 k」；二分取上中位求同一最大 k，
    //     含 y=NaN（比较同假 ⇒ 0）、y=+∞（n-1）、y=-∞（0）与重复 Top（停最右一个），
    //     与原循环在每个 Top 上停住的位置逐位相同。
    //   · 空行 LineStarts：反向维护「右侧最近非空行」锚 (anchorLine, anchorStart)，初无锚；
    
    //     随后若 lines[k].PieceCount>0 则把锚更新为本行。锚定义即原 LineStartIndex 的
    //     扫描终点 j（含尾随空行、无后续非空行两分支），故 S[k] 与原体逐比特相同；
    //     Math.Max(0,·) 钳位原样保留。仅在已核签名（行数/片数/源串引用）后使用。
    //   · Piece 二分：gate 为该行 PieceCount>8、该行 Ends 非递减（建表同用 !(prev<=cur)，
    //     NaN 必然命中而回落线性）、!float.IsNaN(p.x)。三者同时成立时「end > p.x」在行内
    //     单调（假…假真…真），二分下界即原线性扫描首个 !(p.x >= end) 的同一 Piece；
    //     无满足项时二分返回行尾哨兵，与原体落到行尾返回最后一片 Start+Length 一致。
    
    //   · 逐码点扫描：保持原条件 p.x < x + width*0.5f、累加 x += width、命中返回 j、
    //     扫完返回 piece.Start+piece.Length。测宽改走宿主 public 实例方法
    //     CodePointAt(in Piece, int, out float)——当前亲查其体即
    
    //     GlyphAdvances 后反复调用 CodePoint 取到同一测宽对象、同一宽与同一进位（1 或 2）；
    //     AdvancesOf 的 pieceAdv 缓存只在首调时写入，重复调用返回同一对象，无语义差异。
    //   · 索引失效：Layout 前缀作废本实例索引（排版中途异常亦已作废），另以
    //     行数/pieces 数/源串引用三重签名核对，任一不符即重建 ⇒ 读不到过期 Top/Ends。
    //
    // 明确不做项：
    
    //     只调用宿主公开的 CodePointAt 测宽入口。
    //   · 不注册 Transpiler 改写 IndexAt 体：G9005 已对本方法注册转译器把唯一的
    //     call LineAt 换成其 FastLineAt；本模块 Prefix 放行时原体连同该转译照常生效，
    //     本 Prefix 接管时原体不执行。双转译叠加无收益、只有指令改写面风险，故不做。
    //   · 不接管 LineAt / LineStartIndex / LineOf / PositionOf 的独立挂载点
    //     （分别由 G9005 / G9007 / G9006 / 同族模块负责），本模块只在 IndexAt 体内内联等价查询。
    //   · 行数 <= 16 不建任何表（小标签零额外开销）；不建跨实例表（弱表随实例回收）。
    //
    
    
    //     用 Layout Prefix 作废（重建开始前即作废，中途异常也不残留过期索引），另加三重签名核对。
    
    //     均取 Tier=1，本模块同取 1。
    // =====================================================================
    [LeanModule("G9004", "文本点击定位二分索引", 1, HostGen.V17)]
    public static class G9004
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=清单行号（863）；打点见本模块补丁决策方法（Entered=守卫前入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 862;

        public const string ContractId = "G9004.TextLayout.IndexAt.binary-search.v1";
        public const string ContractDescription =
            @"改什么：鼠标点在多行文本上定位到第几个字符时，原实现要先从第一行逐行比坐标找行、
            空行再向后扫一遍找行首、行内再逐片比宽。长文本（使用说明、调试输出、几千行日志框）
            点击一次要扫上百上千行。本模块在行数超过 16 时给当前排版建三张快照表
            （每行顶坐标、每行行首下标、每片右端坐标），之后同一份排版内改用二分查找与查表；
            宿主重新排版（Layout）或行数/片数/源串变化即作废重建。
            ";

        private static MethodInfo indexAtMethod;
        private static MethodInfo lineAtMethod;
        private static MethodInfo lineStartIndexMethod;
        private static MethodInfo layoutMethod;
        private static MethodInfo codePointAtMethod;
        private static PropertyInfo linesProperty;
        private static PropertyInfo piecesProperty;
        private static PropertyInfo sourceProperty;
        private static FieldInfo topField;
        private static FieldInfo linePieceStartField;
        private static FieldInfo linePieceCountField;
        private static FieldInfo pieceStartField;
        private static FieldInfo pieceLengthField;
        private static FieldInfo pieceXField;
        private static FieldInfo pieceWidthField;
        private static bool resolved;

        // 每个 TextLayout 实例一份点击定位索引；随实例一起被 GC 回收。
        private sealed class HitTestIndex
        {
            public bool Ready;
            public int Generation = -1;
            public int Count = -1;
            public int PiecesCount = -1;
            public string CachedSource;
            public float[] Tops = new float[0];
            public bool TopsMonotonic;
            public int[] LineStarts = new int[0];
            public float[] PieceEnds = new float[0];
            public bool[] LinePieceMonotonic = new bool[0];
        }

        private static readonly ConditionalWeakTable<TextLayout, HitTestIndex> Caches =
            new ConditionalWeakTable<TextLayout, HitTestIndex>();
        private static readonly ConditionalWeakTable<TextLayout, HitTestIndex>.CreateValueCallback CreateIndexCallback =
            CreateIndex;

        private static int cacheGeneration;
        private static long queries, hits, fallbacks, rebuilds, invalidations, binaryLines, binaryPieces, emptyLines;

        private static HitTestIndex CreateIndex(TextLayout key) { return new HitTestIndex(); }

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
                indexAtMethod = FindMethod(typeof(TextLayout), "IndexAt", 1);
                lineAtMethod = FindMethod(typeof(TextLayout), "LineAt", 1);
                lineStartIndexMethod = FindMethod(typeof(TextLayout), "LineStartIndex", 1);
                layoutMethod = FindMethod(typeof(TextLayout), "Layout", 7);
                codePointAtMethod = FindMethod(typeof(TextLayout), "CodePointAt", 3);
                linesProperty = typeof(TextLayout).GetProperty("Lines", BindingFlags.Public | BindingFlags.Instance);
                piecesProperty = typeof(TextLayout).GetProperty("Pieces", BindingFlags.Public | BindingFlags.Instance);
                sourceProperty = typeof(TextLayout).GetProperty("Source", BindingFlags.Public | BindingFlags.Instance);
                topField = typeof(TextLayout.Line).GetField("Top", BindingFlags.Public | BindingFlags.Instance);
                linePieceStartField = typeof(TextLayout.Line).GetField("PieceStart", BindingFlags.Public | BindingFlags.Instance);
                linePieceCountField = typeof(TextLayout.Line).GetField("PieceCount", BindingFlags.Public | BindingFlags.Instance);
                pieceStartField = typeof(TextLayout.Piece).GetField("Start", BindingFlags.Public | BindingFlags.Instance);
                pieceLengthField = typeof(TextLayout.Piece).GetField("Length", BindingFlags.Public | BindingFlags.Instance);
                pieceXField = typeof(TextLayout.Piece).GetField("X", BindingFlags.Public | BindingFlags.Instance);
                pieceWidthField = typeof(TextLayout.Piece).GetField("Width", BindingFlags.Public | BindingFlags.Instance);
            }
            catch (Exception)
            {
                indexAtMethod = null;
                lineAtMethod = null;
                lineStartIndexMethod = null;
                layoutMethod = null;
                codePointAtMethod = null;
                linesProperty = null;
                piecesProperty = null;
                sourceProperty = null;
                topField = null;
                linePieceStartField = null;
                linePieceCountField = null;
                pieceStartField = null;
                pieceLengthField = null;
                pieceXField = null;
                pieceWidthField = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (indexAtMethod != null) list.Add(indexAtMethod);
            if (layoutMethod != null) list.Add(layoutMethod);
            return list.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) return;
            MethodInfo prefix = typeof(G9004).GetMethod("PrefixIndexAt", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo layoutPrefix = typeof(G9004).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic);
            if (indexAtMethod != null && prefix != null)
                harmony.Patch(indexAtMethod, prefix: new HarmonyMethod(prefix));
            if (layoutMethod != null && layoutPrefix != null)
                harmony.Patch(layoutMethod, prefix: new HarmonyMethod(layoutPrefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9004 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (indexAtMethod == null) return "G9004 目标 TextLayout::IndexAt(Vector2) 缺失";
            if (indexAtMethod.IsStatic) return "G9004 TextLayout::IndexAt 应为实例方法，实测为静态";
            if (lineAtMethod == null) return "G9004 TextLayout::LineAt(float) 缺失（等价性依据）";
            if (lineAtMethod.IsStatic) return "G9004 TextLayout::LineAt 应为实例方法，实测为静态";
            if (lineStartIndexMethod == null) return "G9004 TextLayout::LineStartIndex(int) 缺失（等价性依据）";
            if (lineStartIndexMethod.IsStatic) return "G9004 TextLayout::LineStartIndex 应为实例方法，实测为静态";
            if (layoutMethod == null) return "G9004 目标 TextLayout::Layout(...) 缺失";
            if (layoutMethod.IsStatic) return "G9004 TextLayout::Layout 应为实例方法，实测为静态";
            if (codePointAtMethod == null) return "G9004 TextLayout::CodePointAt(...) 缺失（逐码点测宽入口）";
            if (codePointAtMethod.IsStatic) return "G9004 TextLayout::CodePointAt 应为实例方法，实测为静态";
            if (codePointAtMethod.ReturnType != typeof(int))
                return "G9004 TextLayout::CodePointAt 返回值应为 int，实测为 " + codePointAtMethod.ReturnType.Name;
            ParameterInfo[] cpParams = codePointAtMethod.GetParameters();
            if (cpParams.Length != 3 || !cpParams[2].IsOut)
                return "G9004 TextLayout::CodePointAt 参数极性异常（应为 in Piece/int/out float）";
            if (!cpParams[0].ParameterType.IsByRef ||
                cpParams[0].ParameterType.GetElementType() != typeof(TextLayout.Piece))
                return "G9004 TextLayout::CodePointAt 首参应为 Piece 的 in 引用，实测不符";
            if (cpParams[1].ParameterType != typeof(int))
                return "G9004 TextLayout::CodePointAt 第二参应为 int，实测不符";
            if (!cpParams[2].ParameterType.IsByRef ||
                cpParams[2].ParameterType.GetElementType() != typeof(float))
                return "G9004 TextLayout::CodePointAt 第三参应为 float 的 out 引用，实测不符";
            if (linesProperty == null || linesProperty.GetGetMethod(true) == null)
                return "G9004 TextLayout::Lines 属性缺失";
            if (linesProperty.GetGetMethod(true).IsStatic)
                return "G9004 TextLayout::Lines 应为实例属性，实测为静态";
            if (piecesProperty == null || piecesProperty.GetGetMethod(true) == null)
                return "G9004 TextLayout::Pieces 属性缺失";
            if (piecesProperty.GetGetMethod(true).IsStatic)
                return "G9004 TextLayout::Pieces 应为实例属性，实测为静态";
            if (sourceProperty == null || sourceProperty.GetGetMethod(true) == null)
                return "G9004 TextLayout::Source 属性缺失";
            if (sourceProperty.GetGetMethod(true).IsStatic)
                return "G9004 TextLayout::Source 应为实例属性，实测为静态";
            if (topField == null || topField.IsStatic)
                return "G9004 TextLayout.Line::Top 缺失或为静态（应为实例字段）";
            if (linePieceStartField == null || linePieceStartField.IsStatic)
                return "G9004 TextLayout.Line::PieceStart 缺失或为静态（应为实例字段）";
            if (linePieceCountField == null || linePieceCountField.IsStatic)
                return "G9004 TextLayout.Line::PieceCount 缺失或为静态（应为实例字段）";
            if (pieceStartField == null || pieceStartField.IsStatic)
                return "G9004 TextLayout.Piece::Start 缺失或为静态（应为实例字段）";
            if (pieceLengthField == null || pieceLengthField.IsStatic)
                return "G9004 TextLayout.Piece::Length 缺失或为静态（应为实例字段）";
            if (pieceXField == null || pieceXField.IsStatic)
                return "G9004 TextLayout.Piece::X 缺失或为静态（应为实例字段）";
            if (pieceWidthField == null || pieceWidthField.IsStatic)
                return "G9004 TextLayout.Piece::Width 缺失或为静态（应为实例字段）";
            ParameterInfo[] indexAtParams = indexAtMethod.GetParameters();
            if (indexAtMethod.ReturnType != typeof(int) || indexAtParams.Length != 1 ||
                indexAtParams[0].ParameterType != typeof(Vector2))
                return "G9004 TextLayout::IndexAt 签名异常（应为 (Vector2)->int）";
            ParameterInfo[] lineAtParams = lineAtMethod.GetParameters();
            if (lineAtMethod.ReturnType != typeof(int) || lineAtParams.Length != 1 ||
                lineAtParams[0].ParameterType != typeof(float))
                return "G9004 TextLayout::LineAt 签名异常（应为 (float)->int）";
            ParameterInfo[] lineStartParams = lineStartIndexMethod.GetParameters();
            if (lineStartIndexMethod.ReturnType != typeof(int) || lineStartParams.Length != 1 ||
                lineStartParams[0].ParameterType != typeof(int))
                return "G9004 TextLayout::LineStartIndex 签名异常（应为 (int)->int）";
            if (linesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Line>))
                return "G9004 TextLayout::Lines 返回类型异常（应为 IReadOnlyList<Line>）";
            if (piecesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Piece>))
                return "G9004 TextLayout::Pieces 返回类型异常（应为 IReadOnlyList<Piece>）";
            if (sourceProperty.PropertyType != typeof(string))
                return "G9004 TextLayout::Source 返回类型异常（应为 string）";
            if (topField.FieldType != typeof(float))
                return "G9004 TextLayout.Line::Top 字段类型异常（应为 float）";
            if (linePieceStartField.FieldType != typeof(int))
                return "G9004 TextLayout.Line::PieceStart 字段类型异常（应为 int）";
            if (linePieceCountField.FieldType != typeof(int))
                return "G9004 TextLayout.Line::PieceCount 字段类型异常（应为 int）";
            if (pieceStartField.FieldType != typeof(int))
                return "G9004 TextLayout.Piece::Start 字段类型异常（应为 int）";
            if (pieceLengthField.FieldType != typeof(int))
                return "G9004 TextLayout.Piece::Length 字段类型异常（应为 int）";
            if (pieceXField.FieldType != typeof(float))
                return "G9004 TextLayout.Piece::X 字段类型异常（应为 float）";
            if (pieceWidthField.FieldType != typeof(float))
                return "G9004 TextLayout.Piece::Width 字段类型异常（应为 float）";
            if (typeof(G9004).GetMethod("PrefixIndexAt", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9004 Prefix 方法签名异常";
            if (typeof(G9004).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9004 Layout 失效前缀方法签名异常";
            // 锚点核验：同一程序集内的 MethodDef / FieldDef token 才可直接比数值。
            int lineAtRefs = TokenCount(indexAtMethod, lineAtMethod.MetadataToken);
            if (lineAtRefs != 1)
                return "G9004 IndexAt 内 call LineAt 锚点数=" + lineAtRefs + "，要求 1（宿主 IL 已漂移）";
            int lineStartRefs = TokenCount(indexAtMethod, lineStartIndexMethod.MetadataToken);
            if (lineStartRefs != 1)
                return "G9004 IndexAt 内 call LineStartIndex 锚点数=" + lineStartRefs + "，要求 1（宿主 IL 已漂移）";
            int topRefs = TokenCount(lineAtMethod, topField.MetadataToken);
            if (topRefs != 1)
                return "G9004 LineAt 的 Line.Top 锚点数=" + topRefs + "，要求 1（宿主 IL 已漂移）";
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

        // 一次性建快照：Tops 及单调标记、LineStarts 反向递推表、PieceEnds 及逐行单调标记。
        private static void BuildIndex(IReadOnlyList<TextLayout.Line> lines,
            IReadOnlyList<TextLayout.Piece> pieces, string source, HitTestIndex idx)
        {
            idx.Ready = false; // 建表途中任何越界都只留下未就绪表，绝不被当作有效索引读走
            int n = lines.Count;
            int pieceCount = pieces.Count;
            int sourceLength = source.Length;
            if (idx.Tops == null || idx.Tops.Length < n) idx.Tops = new float[n];
            if (idx.LineStarts == null || idx.LineStarts.Length < n) idx.LineStarts = new int[n];
            if (idx.PieceEnds == null || idx.PieceEnds.Length < pieceCount) idx.PieceEnds = new float[pieceCount];
            if (idx.LinePieceMonotonic == null || idx.LinePieceMonotonic.Length < n)
                idx.LinePieceMonotonic = new bool[n];

            // Tops 快照与单调标记（!(prev <= cur) 命中下降或 NaN）。
            bool topsMonotonic = true;
            float prevTop = 0f;
            for (int i = 0; i < n; i++)
            {
                float top = lines[i].Top;
                idx.Tops[i] = top;
                if (i > 0 && !(prevTop <= top)) topsMonotonic = false;
                prevTop = top;
            }

            // PieceEnds 快照与逐行单调标记（行与行之间的 X 重置不参与比较）。
            for (int k = 0; k < n; k++)
            {
                TextLayout.Line line = lines[k];
                int start = line.PieceStart;
                int count = line.PieceCount;
                bool monotonic = true;
                float prevEnd = 0f;
                for (int j = 0; j < count; j++)
                {
                    TextLayout.Piece piece = pieces[start + j];
                    float end = piece.X + piece.Width;
                    idx.PieceEnds[start + j] = end;
                    if (j > 0 && !(prevEnd <= end)) monotonic = false;
                    prevEnd = end;
                }
                idx.LinePieceMonotonic[k] = monotonic;
            }

            // LineStarts 反向单趟：锚 = 右侧最近非空行（即原 LineStartIndex 的扫描终点）。
            int anchorLine = -1;
            int anchorStart = 0;
            for (int k = n - 1; k >= 0; k--)
            {
                int v = anchorLine >= 0
                    ? anchorStart - (anchorLine - k)
                    : sourceLength - (n - 1 - k);
                if (v < 0) v = 0;
                idx.LineStarts[k] = v;
                TextLayout.Line line = lines[k];
                if (line.PieceCount > 0)
                {
                    anchorLine = k;
                    anchorStart = pieces[line.PieceStart].Start;
                }
            }

            idx.TopsMonotonic = topsMonotonic;
            idx.Count = n;
            idx.PiecesCount = pieceCount;
            idx.CachedSource = source;
            idx.Generation = cacheGeneration;
            idx.Ready = true;
            rebuilds++;
        }

        // Top 非递减时求「Top[k] <= y 的最大 k」：上中位二分，重复 Top 停最右（与原循环一致）。
        private static int BinaryLineAt(float[] tops, int n, float y)
        {
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (tops[mid] <= y) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        
        private static int BinaryPiece(float[] ends, int start, int count, float x)
        {
            int lo = start, hi = start + count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (ends[mid] > x) hi = mid; else lo = mid + 1;
            }
            return lo;
        }

        // 前缀：完整等价接管 IndexAt；拿不到可信索引或行数 <= 16 时返回 true 放行原体。
        private static bool PrefixIndexAt(TextLayout __instance, Vector2 p, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            queries++;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                IReadOnlyList<TextLayout.Line> lines = __instance.Lines;
                if (lines == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int n = lines.Count;
                if (n <= 16) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; } // 小文本原体至多扫 16 行，不值得建表
                IReadOnlyList<TextLayout.Piece> pieces = __instance.Pieces;
                string source = __instance.Source;
                if (pieces == null || source == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (source.Length == 0) { __result = 0; hits++; if (meter) ModuleProbe.Hit(Slot); return false; } // 原体早退

                HitTestIndex idx = Caches.GetValue(__instance, CreateIndexCallback);
                if (!idx.Ready || idx.Generation != cacheGeneration || idx.Count != n ||
                    idx.PiecesCount != pieces.Count || !object.ReferenceEquals(idx.CachedSource, source))
                    BuildIndex(lines, pieces, source, idx);

                // 行定位：Top 非递减才二分；否则逐字复刻 LineAt 原线性扫描。
                int num;
                if (idx.TopsMonotonic)
                {
                    num = BinaryLineAt(idx.Tops, n, p.y);
                    binaryLines++;
                }
                else
                {
                    num = 0;
                    while (num + 1 < n && p.y >= lines[num + 1].Top) num++;
                }
                TextLayout.Line line = lines[num];

                // 空行：LineStarts[num] 即原 LineStartIndex(num) 的返回值（见文件头论证）。
                if (line.PieceCount == 0)
                {
                    __result = idx.LineStarts[num];
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    emptyLines++;
                    return false;
                }
                if (p.x <= 0f)
                {
                    __result = pieces[line.PieceStart].Start;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // 行内 Piece 定位：多片且该行 Ends 非递减、p.x 非 NaN 才二分；否则复刻原线性跳过。
                int pieceIndex;
                if (line.PieceCount > 8 && idx.LinePieceMonotonic[num] && !float.IsNaN(p.x))
                {
                    pieceIndex = BinaryPiece(idx.PieceEnds, line.PieceStart, line.PieceCount, p.x);
                    binaryPieces++;
                }
                else
                {
                    pieceIndex = line.PieceStart;
                    int pieceEndIndex = line.PieceStart + line.PieceCount;
                    while (pieceIndex < pieceEndIndex)
                    {
                        TextLayout.Piece candidate = pieces[pieceIndex];
                        if (!(p.x >= candidate.X + candidate.Width)) break;
                        pieceIndex++;
                    }
                }
                if (pieceIndex >= line.PieceStart + line.PieceCount)
                {
                    TextLayout.Piece last = pieces[line.PieceStart + line.PieceCount - 1];
                    __result = last.Start + last.Length;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // 逐码点扫描：比较式与步进照原体；测宽走宿主 public CodePointAt（见文件头论证）。
                TextLayout.Piece piece = pieces[pieceIndex];
                float x = piece.X;
                int j = piece.Start;
                int end = piece.Start + piece.Length;
                int step = 1;
                for (; j < end; j += step)
                {
                    step = __instance.CodePointAt(piece, j, out float width);
                    if (p.x < x + width * 0.5f)
                    {
                        __result = j;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                    x += width;
                }
                __result = end;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                fallbacks++;
                return true;
            }
        }

        // lines/pieces 只在 Layout 内变动 ⇒ 一进排版就作废本实例索引（异常中断同样已作废）。
        private static void PrefixLayout(TextLayout __instance)
        {
            try
            {
                if (__instance == null) return;
                HitTestIndex idx;
                if (Caches.TryGetValue(__instance, out idx) && idx != null && idx.Ready)
                {
                    idx.Ready = false;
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
            return "G9004 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " rebuilds=" + rebuilds + " invalidations=" + invalidations
                + " binary-lines=" + binaryLines + " binary-pieces=" + binaryPieces
                + " empty-lines=" + emptyLines;
        }
    }
}
