using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9007 · TextLayout::LineStartIndex(int) 行起始索引 O(1) 查表
    //
    
    // 挂载点   : 同上（HarmonyPrefix，算出结果后返回 false）
    
    //            ⇒ lines 只在 Layout 内被清空重建；一进排版就作废本实例索引，
    //              即使 Layout 中途抛异常，也不会留下按旧 lines 算出的过期表。
    //
    
    
    
    
    
    //
    
    // 在 PieceCount==0 分支内 1 处，均从 li+1 起扫；连续空行时每次查询
    // 都要向后扫到下一个非空行，长文本空行密集时单次 O(L)。
    //
    // 本模块做法：仅当 lines.Count > 16 时、按当前实例 lines/pieces/source
    // 反向单趟建表 S[0..n-1]，其中 S[k] 即「LineStartIndex(k) 的原返回值」：
    //   反向维护「k 右侧最近非空行」锚 (anchorLine, anchorStart)，初值无锚；
    
    //               : Max(0, source.Length - (n - 1 - k))；
    //   随后若 lines[k].PieceCount > 0 则更新锚为 (k, pieces[PieceStart_k].Start)。
    // ⇒ 锚的定义与原循环的扫描终点逐一对应（含尾随空行与无后续非空行两分支），
    //   S[k] 与原体在任意 k（含 k 本身非空——原循环从 k+1 起跳、从不返回本行自身）、
    //   尾部空行、空源串 source.Length==0 下逐比特相同；Math.Max(0,·) 钳位原样保留。
    // 越界 li（li<0 或 li>=n）、n<=16、lines/pieces/source 为空一律放行原体，
    // 不在越界域猜测原体语义。明确不做：不改 LineOf/IndexAt 调用方、不建跨实例表、
    // 不触碰 GlyphAdvances/Measure。索引随实例回收（ConditionalWeakTable）。
    // =====================================================================
    [LeanModule("G9007", "文本行起始索引查表", 1, HostGen.V17)]
    public static class G9007
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=模块清单行号（866）；计数含义见本模块补丁入口（Entered=守卫前入口 / Fallback=守卫未过回退原版 / Hit=快路径命中 / Miss=尝试未命中；异常路径不计）。
        private const int Slot = 865;

        public const string ContractId = "G9007.TextLayout.LineStartIndex.o1-lookup.v1";
        public const string ContractDescription =
            @"改什么：问「第 li 行从源文本第几个字开始」时，原实现从 li+1 起逐行向后找下一个非空行，
            空行越多扫得越久。本模块在行数超过 16 时预先反向扫一遍，把每一行的起始下标算好存表，
            之后同一份排版内直接查表 O(1) 返回；宿主重新排版（Layout）即作废重算。
            ";

        private static MethodInfo lineStartIndexMethod;
        private static MethodInfo lineOfMethod;
        private static MethodInfo indexAtMethod;
        private static MethodInfo layoutMethod;
        private static PropertyInfo linesProperty;
        private static PropertyInfo piecesProperty;
        private static PropertyInfo sourceProperty;
        private static FieldInfo linePieceStartField;
        private static FieldInfo linePieceCountField;
        private static FieldInfo pieceStartField;
        private static bool resolved;

        // 每个 TextLayout 实例一份行起始表；随实例一起被 GC 回收。
        private sealed class LineStartTable
        {
            public bool Ready;
            public int Generation = -1;
            public int Count = -1;
            public int SourceLength = -1;
            public int[] Starts = new int[0];
        }

        private static readonly ConditionalWeakTable<TextLayout, LineStartTable> Tables =
            new ConditionalWeakTable<TextLayout, LineStartTable>();
        private static readonly ConditionalWeakTable<TextLayout, LineStartTable>.CreateValueCallback CreateTableCallback =
            CreateTable;

        private static int cacheGeneration;
        private static long queries, hits, fallbacks, rebuilds, invalidations;

        private static LineStartTable CreateTable(TextLayout key) { return new LineStartTable(); }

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
                lineStartIndexMethod = FindMethod(typeof(TextLayout), "LineStartIndex", 1);
                lineOfMethod = FindMethod(typeof(TextLayout), "LineOf", 1);
                indexAtMethod = FindMethod(typeof(TextLayout), "IndexAt", 1);
                layoutMethod = FindMethod(typeof(TextLayout), "Layout", 7);
                linesProperty = typeof(TextLayout).GetProperty("Lines", BindingFlags.Public | BindingFlags.Instance);
                piecesProperty = typeof(TextLayout).GetProperty("Pieces", BindingFlags.Public | BindingFlags.Instance);
                sourceProperty = typeof(TextLayout).GetProperty("Source", BindingFlags.Public | BindingFlags.Instance);
                linePieceStartField = typeof(TextLayout.Line).GetField("PieceStart", BindingFlags.Public | BindingFlags.Instance);
                linePieceCountField = typeof(TextLayout.Line).GetField("PieceCount", BindingFlags.Public | BindingFlags.Instance);
                pieceStartField = typeof(TextLayout.Piece).GetField("Start", BindingFlags.Public | BindingFlags.Instance);
            }
            catch (Exception)
            {
                lineStartIndexMethod = null;
                lineOfMethod = null;
                indexAtMethod = null;
                layoutMethod = null;
                linesProperty = null;
                piecesProperty = null;
                sourceProperty = null;
                linePieceStartField = null;
                linePieceCountField = null;
                pieceStartField = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (lineStartIndexMethod != null) list.Add(lineStartIndexMethod);
            if (layoutMethod != null) list.Add(layoutMethod);
            return list.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) return;
            MethodInfo prefix = typeof(G9007).GetMethod("PrefixLineStartIndex", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo layoutPrefix = typeof(G9007).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic);
            if (lineStartIndexMethod != null && prefix != null)
                harmony.Patch(lineStartIndexMethod, prefix: new HarmonyMethod(prefix));
            if (layoutMethod != null && layoutPrefix != null)
                harmony.Patch(layoutMethod, prefix: new HarmonyMethod(layoutPrefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9007 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (lineStartIndexMethod == null) return "G9007 目标 TextLayout::LineStartIndex(int) 缺失";
            if (lineStartIndexMethod.IsStatic)
                return "G9007 TextLayout::LineStartIndex 应为实例方法，实测为静态";
            if (lineStartIndexMethod.ReturnType.FullName != "System.Int32")
                return "G9007 TextLayout::LineStartIndex 返回类型漂移（要求 int），实测返回 " + lineStartIndexMethod.ReturnType.Name;
            if (lineStartIndexMethod.GetParameters().Length != 1
                || lineStartIndexMethod.GetParameters()[0].ParameterType.FullName != "System.Int32")
                return "G9007 TextLayout::LineStartIndex 参数类型漂移（要求 int）";
            if (lineOfMethod == null) return "G9007 TextLayout::LineOf(int) 缺失（调用方锚点）";
            if (lineOfMethod.IsStatic)
                return "G9007 TextLayout::LineOf 应为实例方法，实测为静态";
            if (lineOfMethod.ReturnType.FullName != "System.Int32")
                return "G9007 TextLayout::LineOf 返回类型漂移（要求 int），实测返回 " + lineOfMethod.ReturnType.Name;
            if (lineOfMethod.GetParameters().Length != 1
                || lineOfMethod.GetParameters()[0].ParameterType.FullName != "System.Int32")
                return "G9007 TextLayout::LineOf 参数类型漂移（要求 int）";
            if (indexAtMethod == null) return "G9007 TextLayout::IndexAt(Vector2) 缺失（调用方锚点）";
            if (indexAtMethod.IsStatic)
                return "G9007 TextLayout::IndexAt 应为实例方法，实测为静态";
            if (indexAtMethod.ReturnType.FullName != "System.Int32")
                return "G9007 TextLayout::IndexAt 返回类型漂移（要求 int），实测返回 " + indexAtMethod.ReturnType.Name;
            if (indexAtMethod.GetParameters().Length != 1
                || indexAtMethod.GetParameters()[0].ParameterType.FullName != "UnityEngine.Vector2")
                return "G9007 TextLayout::IndexAt 参数类型漂移（要求 Vector2）";
            if (layoutMethod == null) return "G9007 目标 TextLayout::Layout(...) 缺失";
            if (layoutMethod.IsStatic)
                return "G9007 TextLayout::Layout 应为实例方法，实测为静态";
            if (layoutMethod.ReturnType.FullName != "System.Void")
                return "G9007 TextLayout::Layout 返回类型漂移（要求 void），实测返回 " + layoutMethod.ReturnType.Name;
            if (layoutMethod.GetParameters().Length != 7
                || layoutMethod.GetParameters()[0].ParameterType.FullName != "System.Int32"
                || layoutMethod.GetParameters()[1].ParameterType.FullName != "System.Single"
                || layoutMethod.GetParameters()[2].ParameterType.FullName != "UnityEngine.FontStyle"
                || layoutMethod.GetParameters()[3].ParameterType.FullName != "System.String"
                || layoutMethod.GetParameters()[4].ParameterType.FullName != "System.Single"
                || layoutMethod.GetParameters()[5].ParameterType.FullName != "UnityEngine.Color"
                || layoutMethod.GetParameters()[6].ParameterType.FullName != "System.Boolean")
                return "G9007 TextLayout::Layout 参数类型漂移（要求 (int,float,FontStyle,string,float,Color,bool)）";
            if (linesProperty == null || linesProperty.GetGetMethod(true) == null)
                return "G9007 TextLayout::Lines 属性缺失";
            if (linesProperty.GetGetMethod(true).IsStatic)
                return "G9007 TextLayout::Lines 应为实例属性，实测为静态";
            if (piecesProperty == null || piecesProperty.GetGetMethod(true) == null)
                return "G9007 TextLayout::Pieces 属性缺失";
            if (piecesProperty.GetGetMethod(true).IsStatic)
                return "G9007 TextLayout::Pieces 应为实例属性，实测为静态";
            if (sourceProperty == null || sourceProperty.GetGetMethod(true) == null)
                return "G9007 TextLayout::Source 属性缺失";
            if (sourceProperty.GetGetMethod(true).IsStatic)
                return "G9007 TextLayout::Source 应为实例属性，实测为静态";
            if (linePieceStartField == null || linePieceStartField.IsStatic)
                return "G9007 TextLayout.Line::PieceStart 缺失或为静态（应为实例字段）";
            if (linePieceCountField == null || linePieceCountField.IsStatic)
                return "G9007 TextLayout.Line::PieceCount 缺失或为静态（应为实例字段）";
            if (pieceStartField == null || pieceStartField.IsStatic)
                return "G9007 TextLayout.Piece::Start 缺失或为静态（应为实例字段）";
            if (linesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Line>))
                return "G9007 TextLayout::Lines 返回类型异常（应为 IReadOnlyList<Line>）";
            if (piecesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Piece>))
                return "G9007 TextLayout::Pieces 返回类型异常（应为 IReadOnlyList<Piece>）";
            if (sourceProperty.PropertyType != typeof(string))
                return "G9007 TextLayout::Source 返回类型异常（应为 string）";
            if (linePieceStartField.FieldType != typeof(int))
                return "G9007 TextLayout.Line::PieceStart 字段类型异常（应为 int）";
            if (linePieceCountField.FieldType != typeof(int))
                return "G9007 TextLayout.Line::PieceCount 字段类型异常（应为 int）";
            if (pieceStartField.FieldType != typeof(int))
                return "G9007 TextLayout.Piece::Start 字段类型异常（应为 int）";
            if (typeof(G9007).GetMethod("PrefixLineStartIndex", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9007 Prefix 方法签名异常";
            if (typeof(G9007).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9007 Layout 失效前缀方法签名异常";
            // 锚点核验：同属 RimWorld.dll，MethodDef token 可直接比数值。
            int lineOfRefs = TokenCount(lineOfMethod, lineStartIndexMethod.MetadataToken);
            if (lineOfRefs != 1)
                return "G9007 LineOf 内 call LineStartIndex 锚点数=" + lineOfRefs + "，要求 1（宿主 IL 已漂移）";
            int indexAtRefs = TokenCount(indexAtMethod, lineStartIndexMethod.MetadataToken);
            if (indexAtRefs != 1)
                return "G9007 IndexAt 内 call LineStartIndex 锚点数=" + indexAtRefs + "，要求 1（宿主 IL 已漂移）";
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

        // 反向单趟建表：S[k] = 原 LineStartIndex(k) 的返回值（见文件头等价论证）。
        private static void BuildTable(IReadOnlyList<TextLayout.Line> lines, IReadOnlyList<TextLayout.Piece> pieces, int sourceLength, LineStartTable tbl)
        {
            int n = lines.Count;
            if (tbl.Starts == null || tbl.Starts.Length < n) tbl.Starts = new int[n];
            int anchorLine = -1;
            int anchorStart = 0;
            for (int k = n - 1; k >= 0; k--)
            {
                int v;
                if (anchorLine >= 0)
                {
                    v = anchorStart - (anchorLine - k);
                }
                else
                {
                    v = sourceLength - (n - 1 - k);
                }
                if (v < 0) v = 0;
                tbl.Starts[k] = v;
                TextLayout.Line line = lines[k];
                if (line.PieceCount > 0)
                {
                    anchorLine = k;
                    anchorStart = pieces[line.PieceStart].Start;
                }
            }
            tbl.Count = n;
            tbl.SourceLength = sourceLength;
            tbl.Generation = cacheGeneration;
            tbl.Ready = true;
            rebuilds++;
        }

        // 前缀：仅行数>16 且 li 在界内时查表；其余一律返回 true 交还原生执行。
        private static bool PrefixLineStartIndex(TextLayout __instance, int li, ref int __result)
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
                if (n <= 16) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; } // 原体至多扫 16 行，不值得建表
                if ((uint)li >= (uint)n) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; } // 越界域不在本快路径猜测原语义
                IReadOnlyList<TextLayout.Piece> pieces = __instance.Pieces;
                string source = __instance.Source;
                if (pieces == null || source == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                LineStartTable tbl = Tables.GetValue(__instance, CreateTableCallback);
                if (!tbl.Ready || tbl.Generation != cacheGeneration || tbl.Count != n || tbl.SourceLength != source.Length)
                    BuildTable(lines, pieces, source.Length, tbl);
                __result = tbl.Starts[li];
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

        // lines 只在 Layout 内变动 ⇒ 一进排版就作废本实例表（异常中断同样已作废）。
        private static void PrefixLayout(TextLayout __instance)
        {
            try
            {
                if (__instance == null) return;
                LineStartTable tbl;
                if (Tables.TryGetValue(__instance, out tbl)) { tbl.Ready = false; invalidations++; }
            }
            catch (Exception)
            {
                fallbacks++;
            }
        }

        public static void Clear() { cacheGeneration++; }

        public static string Report()
        {
            return "G9007 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " rebuilds=" + rebuilds + " invalidations=" + invalidations;
        }
    }
}
