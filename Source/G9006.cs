using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9006 · TextLayout::LineOf(int) 行号单趟映射
    //
    
    // 挂载点   : 同上（HarmonyPrefix，算出结果后返回 false）
    //
    // 宿主原体（当前版本 IL 逐指令实读，93B）：
    
    
    
    
    //           ? pieces[lines[i].PieceStart].Start
    //           : LineStartIndex(i);                 // ← 每遇到一个空行就再扫一遍
    
    
    
    
    //
    
    
    
    
    
    //
    // ⇒ 每个空行都从自己位置再向后扫到下一个非空行，连续 k 个空行就是 O(k^2)；
    //   外层再套一圈，最坏整体 O(L^2)。
    //
    // 本模块做法：外层照原顺序走，只在第一次遇到空行段时向后找一次该段的锚行 j，
    // 之后段内每一行按 LineStartIndex 的原公式 O(1) 递推：
    
    
    
    //   整体单趟 O(L)，且不建任何跨调用缓存（无需失效源，存档中途启用也安全）。
    // =====================================================================
    [LeanModule("G9006", "文本行号单趟映射", 1, HostGen.V17)]
    public static class G9006
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=模块清单行号（865）；计数含义见本模块补丁入口（Entered=守卫前入口 / Fallback=守卫未过回退原版 / Hit=快路径命中 / Miss=尝试未命中；异常路径不计）。
        private const int Slot = 864;

        public const string ContractId = "G9006.TextLayout.LineOf.single-pass.v1";
        public const string ContractDescription =
            @"改什么：把「字符下标 → 行号」的映射改成单趟。原实现逐行走，每遇到一个空行就调用
            LineStartIndex(i)，后者又从 i+1 向后扫到下一个非空行；连续空行越多，重复扫描越多，
            最坏 O(L^2)（上千个空行就是上百万次内层迭代）。本模块在同一外层顺序里，
            对每段连续空行只向后找一次锚行，段内按原公式 O(1) 递推。
            ";

        private static MethodInfo lineOfMethod;
        private static MethodInfo lineStartIndexMethod;
        private static PropertyInfo linesProperty;
        private static PropertyInfo piecesProperty;
        private static PropertyInfo sourceProperty;
        private static FieldInfo linePieceStartField;
        private static FieldInfo linePieceCountField;
        private static FieldInfo pieceStartField;
        private static bool resolved;

        private static long queries, hits, fallbacks, anchorSegments;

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
                lineOfMethod = FindMethod(typeof(TextLayout), "LineOf", 1);
                lineStartIndexMethod = FindMethod(typeof(TextLayout), "LineStartIndex", 1);
                linesProperty = typeof(TextLayout).GetProperty("Lines", BindingFlags.Public | BindingFlags.Instance);
                piecesProperty = typeof(TextLayout).GetProperty("Pieces", BindingFlags.Public | BindingFlags.Instance);
                sourceProperty = typeof(TextLayout).GetProperty("Source", BindingFlags.Public | BindingFlags.Instance);
                linePieceStartField = typeof(TextLayout.Line).GetField("PieceStart", BindingFlags.Public | BindingFlags.Instance);
                linePieceCountField = typeof(TextLayout.Line).GetField("PieceCount", BindingFlags.Public | BindingFlags.Instance);
                pieceStartField = typeof(TextLayout.Piece).GetField("Start", BindingFlags.Public | BindingFlags.Instance);
            }
            catch (Exception)
            {
                lineOfMethod = null;
                lineStartIndexMethod = null;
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
            return lineOfMethod != null ? new MethodBase[] { lineOfMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || lineOfMethod == null) return;
            MethodInfo prefix = typeof(G9006).GetMethod("PrefixLineOf", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix != null) harmony.Patch(lineOfMethod, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9006 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (lineOfMethod == null) return "G9006 目标 TextLayout::LineOf(int) 缺失";
            if (lineOfMethod.IsStatic)
                return "G9006 TextLayout::LineOf 应为实例方法，实测为静态";
            if (lineOfMethod.ReturnType.FullName != "System.Int32")
                return "G9006 TextLayout::LineOf 返回类型漂移（要求 int），实测返回 " + lineOfMethod.ReturnType.Name;
            if (lineOfMethod.GetParameters().Length != 1
                || lineOfMethod.GetParameters()[0].ParameterType.FullName != "System.Int32")
                return "G9006 TextLayout::LineOf 参数类型漂移（要求 int）";
            if (lineStartIndexMethod == null) return "G9006 TextLayout::LineStartIndex(int) 缺失（等价性依据）";
            if (lineStartIndexMethod.IsStatic)
                return "G9006 TextLayout::LineStartIndex 应为实例方法，实测为静态";
            if (lineStartIndexMethod.ReturnType.FullName != "System.Int32")
                return "G9006 TextLayout::LineStartIndex 返回类型漂移（要求 int），实测返回 " + lineStartIndexMethod.ReturnType.Name;
            if (lineStartIndexMethod.GetParameters().Length != 1
                || lineStartIndexMethod.GetParameters()[0].ParameterType.FullName != "System.Int32")
                return "G9006 TextLayout::LineStartIndex 参数类型漂移（要求 int）";
            if (linesProperty == null || linesProperty.GetGetMethod(true) == null)
                return "G9006 TextLayout::Lines 属性缺失";
            if (linesProperty.GetGetMethod(true).IsStatic)
                return "G9006 TextLayout::Lines 应为实例属性，实测为静态";
            if (piecesProperty == null || piecesProperty.GetGetMethod(true) == null)
                return "G9006 TextLayout::Pieces 属性缺失";
            if (piecesProperty.GetGetMethod(true).IsStatic)
                return "G9006 TextLayout::Pieces 应为实例属性，实测为静态";
            if (sourceProperty == null || sourceProperty.GetGetMethod(true) == null)
                return "G9006 TextLayout::Source 属性缺失";
            if (sourceProperty.GetGetMethod(true).IsStatic)
                return "G9006 TextLayout::Source 应为实例属性，实测为静态";
            if (linePieceStartField == null || linePieceStartField.IsStatic)
                return "G9006 TextLayout.Line::PieceStart 缺失或为静态（应为实例字段）";
            if (linePieceCountField == null || linePieceCountField.IsStatic)
                return "G9006 TextLayout.Line::PieceCount 缺失或为静态（应为实例字段）";
            if (pieceStartField == null || pieceStartField.IsStatic)
                return "G9006 TextLayout.Piece::Start 缺失或为静态（应为实例字段）";
            if (linesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Line>))
                return "G9006 TextLayout::Lines 返回类型异常（应为 IReadOnlyList<Line>）";
            if (piecesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Piece>))
                return "G9006 TextLayout::Pieces 返回类型异常（应为 IReadOnlyList<Piece>）";
            if (sourceProperty.PropertyType != typeof(string))
                return "G9006 TextLayout::Source 返回类型异常（应为 string）";
            if (linePieceStartField.FieldType != typeof(int))
                return "G9006 TextLayout.Line::PieceStart 字段类型异常（应为 int）";
            if (linePieceCountField.FieldType != typeof(int))
                return "G9006 TextLayout.Line::PieceCount 字段类型异常（应为 int）";
            if (pieceStartField.FieldType != typeof(int))
                return "G9006 TextLayout.Piece::Start 字段类型异常（应为 int）";
            if (typeof(G9006).GetMethod("PrefixLineOf", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9006 Prefix 方法签名异常";
            // 锚点核验：LineStartIndex 与 LineOf 同属 RimWorld.dll，MethodDef token 可直接比数值。
            int anchorRefs = TokenCount(lineOfMethod, lineStartIndexMethod.MetadataToken);
            if (anchorRefs != 1)
                return "G9006 LineOf 内 call LineStartIndex 锚点数=" + anchorRefs + "，要求 1（宿主 IL 已漂移）";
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

        private static bool PrefixLineOf(TextLayout __instance, int index, ref int __result)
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
                if (n <= 1) { __result = 0; hits++; if (meter) ModuleProbe.Hit(Slot); return false; } // 原体循环条件 1 < Count 为假 ⇒ 恒 0
                IReadOnlyList<TextLayout.Piece> pieces = __instance.Pieces;
                if (pieces == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int result = 0;
                int i = 1;
                while (i < n)
                {
                    TextLayout.Line line = lines[i];
                    if (line.PieceCount > 0)
                    {
                        if (pieces[line.PieceStart].Start > index) break;
                        result = i;
                        i++;
                        continue;
                    }
                    // 空行段：只向后找一次锚行 j（= LineStartIndex 的扫描终点）。
                    int j = i;
                    while (j < n && lines[j].PieceCount <= 0) j++;
                    anchorSegments++;
                    if (j < n)
                    {
                        int anchorStart = pieces[lines[j].PieceStart].Start;
                        while (i < j)
                        {
                            int start = anchorStart - (j - i);
                            if (start < 0) start = 0;
                            if (start > index) { __result = result; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                            result = i;
                            i++;
                        }
                    }
                    else
                    {
                        int length = __instance.Source.Length;
                        while (i < n)
                        {
                            int start = length - (n - 1 - i);
                            if (start < 0) start = 0;
                            if (start > index) { __result = result; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                            result = i;
                            i++;
                        }
                    }
                }
                __result = result;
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

        public static string Report()
        {
            return "G9006 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " anchor-segments=" + anchorSegments;
        }
    }
}
