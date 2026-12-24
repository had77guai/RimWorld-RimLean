using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9005 · TextLayout::LineAt(float) 行定位二分索引（合并挂载 IndexAt）
    //
    
    
    //            ⇒ Transpiler 只把那一条 call LineAt 换成 call FastLineAt，其余指令一字不动；
    //              即使 LineAt 被 JIT 内联进 IndexAt，快路径照样生效。
    
    //            ⇒ 非内联调用与将来新增的调用方同样走同一条快路径。
    
    //            ⇒ lines 只在 Layout 内被清空重建；一进排版就作废本实例索引，
    //              即使 Layout 中途抛异常，也不会留下按旧 Top 算出的过期索引。
    //
    // 宿主原体（当前版本 IL 逐指令实读，48B / 19 条）：
    
    
    
    //
    // 行为等价论证：
    //   · 只在 lines 的 Top 序列非递减时才二分；建索引时逐项以 !(prev <= cur) 判单调，
    //     NaN 与任何下降都命中该判据 ⇒ 直接放行原体（前缀 return true / 转译路径回原线性扫描）。
    //   · 单调非递减时，原循环停在第一个 y < Top[i+1] 处，正是「满足 Top[k] <= y 的最大 k」；
    //     二分取上中位求同一个最大 k，含 y=NaN（两侧比较同假 ⇒ 0）、y=+∞（Count-1）、
    
    //   · 索引由 Layout Postfix 即时作废，另在 Count 变化 / 全局代际变化时重建 ⇒ 读不到过期 Top。
    // =====================================================================
    [LeanModule("G9005", "文本行定位二分索引", 1, HostGen.V17)]
    public static class G9005
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=模块清单行号（864）；计数含义见本模块补丁入口（Entered=守卫前入口 / Fallback=守卫未过回退原版 / Hit=快路径命中 / Miss=尝试未命中；异常路径不计）。
        private const int Slot = 863;

        public const string ContractId = "G9005.TextLayout.LineAt.binary-search.v1";
        public const string ContractDescription =
            @"改什么：多行文本每次按纵坐标找行号，都是从第一行起逐行比 Top，长文本要扫上百上千行；
            而一份排版内的行顶坐标表是稳定的。本模块在首次查询时给 Top 序列取一份快照并验证非递减，
            之后同一份排版内改用二分查找；行数变化或宿主重新排版（Layout）即作废重取。
            ";

        private static MethodInfo lineAtMethod;
        private static MethodInfo indexAtMethod;
        private static MethodInfo layoutMethod;
        private static PropertyInfo linesProperty;
        private static PropertyInfo sourceProperty;
        private static FieldInfo topField;
        private static bool resolved;

        // 每个 TextLayout 实例一份索引；随实例一起被 GC 回收。
        private sealed class LineIndex
        {
            public bool Ready;
            public int Generation = -1;
            public int Count = -1;
            public float[] Tops = new float[0];
            public bool Monotonic;
        }

        private static readonly ConditionalWeakTable<TextLayout, LineIndex> Caches =
            new ConditionalWeakTable<TextLayout, LineIndex>();
        private static readonly ConditionalWeakTable<TextLayout, LineIndex>.CreateValueCallback CreateIndexCallback =
            CreateIndex;

        private static int cacheGeneration;
        private static long queries, hits, fallbacks, rebuilds, invalidations, nonMonotonic, transpilerRewrites;

        private static LineIndex CreateIndex(TextLayout key) { return new LineIndex(); }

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
                lineAtMethod = FindMethod(typeof(TextLayout), "LineAt", 1);
                indexAtMethod = FindMethod(typeof(TextLayout), "IndexAt", 1);
                layoutMethod = FindMethod(typeof(TextLayout), "Layout", 7);
                linesProperty = typeof(TextLayout).GetProperty("Lines", BindingFlags.Public | BindingFlags.Instance);
                sourceProperty = typeof(TextLayout).GetProperty("Source", BindingFlags.Public | BindingFlags.Instance);
                topField = typeof(TextLayout.Line).GetField("Top", BindingFlags.Public | BindingFlags.Instance);
            }
            catch (Exception)
            {
                lineAtMethod = null;
                indexAtMethod = null;
                layoutMethod = null;
                linesProperty = null;
                sourceProperty = null;
                topField = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(3);
            if (lineAtMethod != null) list.Add(lineAtMethod);
            if (indexAtMethod != null) list.Add(indexAtMethod);
            if (layoutMethod != null) list.Add(layoutMethod);
            return list.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) return;
            MethodInfo prefix = typeof(G9005).GetMethod("PrefixLineAt", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo transpiler = typeof(G9005).GetMethod("TranspilerIndexAt", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo layoutPrefix = typeof(G9005).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic);
            if (lineAtMethod != null && prefix != null)
                harmony.Patch(lineAtMethod, prefix: new HarmonyMethod(prefix));
            if (indexAtMethod != null && transpiler != null)
                harmony.Patch(indexAtMethod, transpiler: new HarmonyMethod(transpiler));
            if (layoutMethod != null && layoutPrefix != null)
                harmony.Patch(layoutMethod, prefix: new HarmonyMethod(layoutPrefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9005 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (lineAtMethod == null) return "G9005 目标 TextLayout::LineAt(float) 缺失";
            if (indexAtMethod == null) return "G9005 目标 TextLayout::IndexAt(Vector2) 缺失";
            if (layoutMethod == null) return "G9005 目标 TextLayout::Layout(...) 缺失";
            if (linesProperty == null || linesProperty.GetGetMethod(true) == null)
                return "G9005 TextLayout::Lines 属性缺失";
            if (linesProperty.GetGetMethod(true).IsStatic)
                return "G9005 TextLayout::Lines 应为实例属性，实测为静态";
            if (sourceProperty == null || sourceProperty.GetGetMethod(true) == null)
                return "G9005 TextLayout::Source 属性缺失";
            if (sourceProperty.GetGetMethod(true).IsStatic)
                return "G9005 TextLayout::Source 应为实例属性，实测为静态";
            if (topField == null) return "G9005 TextLayout.Line::Top 字段缺失";
            if (topField.IsStatic) return "G9005 TextLayout.Line::Top 应为实例字段，实测为静态";
            if (lineAtMethod.IsStatic) return "G9005 TextLayout::LineAt 应为实例方法，实测为静态";
            if (indexAtMethod.IsStatic) return "G9005 TextLayout::IndexAt 应为实例方法，实测为静态";
            if (layoutMethod.IsStatic) return "G9005 TextLayout::Layout 应为实例方法，实测为静态";
            ParameterInfo[] lineAtParams = lineAtMethod.GetParameters();
            if (lineAtMethod.ReturnType != typeof(int) || lineAtParams.Length != 1 ||
                lineAtParams[0].ParameterType != typeof(float))
                return "G9005 TextLayout::LineAt 签名异常（应为 (float)->int）";
            ParameterInfo[] indexAtParams = indexAtMethod.GetParameters();
            if (indexAtMethod.ReturnType != typeof(int) || indexAtParams.Length != 1 ||
                indexAtParams[0].ParameterType != typeof(UnityEngine.Vector2))
                return "G9005 TextLayout::IndexAt 签名异常（应为 (Vector2)->int）";
            ParameterInfo[] layoutParams = layoutMethod.GetParameters();
            if (layoutMethod.ReturnType != typeof(void) || layoutParams.Length != 7 ||
                layoutParams[0].ParameterType != typeof(int) ||
                layoutParams[1].ParameterType != typeof(float) ||
                layoutParams[2].ParameterType.FullName != "UnityEngine.FontStyle" ||
                layoutParams[3].ParameterType != typeof(string) ||
                layoutParams[4].ParameterType != typeof(float) ||
                layoutParams[5].ParameterType.FullName != "UnityEngine.Color" ||
                layoutParams[6].ParameterType != typeof(bool))
                return "G9005 TextLayout::Layout 签名异常（应为 (int,float,FontStyle,string,float,Color,bool)->void）";
            if (linesProperty.PropertyType != typeof(IReadOnlyList<TextLayout.Line>))
                return "G9005 TextLayout::Lines 返回类型异常（应为 IReadOnlyList<Line>）";
            if (sourceProperty.PropertyType != typeof(string))
                return "G9005 TextLayout::Source 返回类型异常（应为 string）";
            if (topField.FieldType != typeof(float))
                return "G9005 TextLayout.Line::Top 字段类型异常（应为 float）";
            if (typeof(G9005).GetMethod("PrefixLineAt", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9005 Prefix 方法签名异常";
            if (typeof(G9005).GetMethod("TranspilerIndexAt", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9005 Transpiler 方法签名异常";
            if (typeof(G9005).GetMethod("PrefixLayout", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9005 Layout 失效前缀方法签名异常";
            // 锚点核验：同一程序集内的 MethodDef / FieldDef token 才可直接比数值。
            int topRefs = TokenCount(lineAtMethod, topField.MetadataToken);
            if (topRefs != 1)
                return "G9005 LineAt 的 Line.Top 锚点数=" + topRefs + "，要求 1（宿主 IL 已漂移）";
            int callRefs = TokenCount(indexAtMethod, lineAtMethod.MetadataToken);
            if (callRefs != 1)
                return "G9005 IndexAt 内 call LineAt 锚点数=" + callRefs + "，要求 1（转译锚点已漂移）";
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

        private static void BuildIndex(IReadOnlyList<TextLayout.Line> lines, LineIndex idx)
        {
            int n = lines.Count;
            if (idx.Tops == null || idx.Tops.Length < n) idx.Tops = new float[n];
            float prev = lines[0].Top;
            idx.Tops[0] = prev;
            bool monotonic = true;
            for (int i = 1; i < n; i++)
            {
                float cur = lines[i].Top;
                idx.Tops[i] = cur;
                if (!(prev <= cur)) monotonic = false; // 下降或 NaN
                prev = cur;
            }
            idx.Count = n;
            idx.Monotonic = monotonic;
            idx.Generation = cacheGeneration;
            idx.Ready = true;
            rebuilds++;
        }

        
        private static bool TryBinary(TextLayout layout, float y, out int result)
        {
            result = 0;
            if (layout == null) return false;
            IReadOnlyList<TextLayout.Line> lines = layout.Lines;
            if (lines == null) return false;
            int n = lines.Count;
            if (n <= 1) return true; // 原体一次都不进循环，恒返回 0
            LineIndex idx = Caches.GetValue(layout, CreateIndexCallback);
            if (!idx.Ready || idx.Generation != cacheGeneration || idx.Count != n) BuildIndex(lines, idx);
            if (!idx.Monotonic) { nonMonotonic++; return false; }
            float[] tops = idx.Tops;
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1; // 上中位：重复 Top 时向最右推进，不丢解
                if (tops[mid] <= y) lo = mid; else hi = mid - 1;
            }
            result = lo;
            return true;
        }

        // 前缀：拿不到索引或序列非单调时返回 true，交还原生执行。
        private static bool PrefixLineAt(TextLayout __instance, float y, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            queries++;
            try
            {
                int r;
                if (TryBinary(__instance, y, out r)) { __result = r; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception)
            {
                fallbacks++;
                return true;
            }
        }

        // 转译路径的落点（必须 public：它会被 IndexAt 的方法体直接 call）。
        public static int FastLineAt(TextLayout layout, float y)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            queries++;
            try
            {
                int r;
                if (TryBinary(layout, y, out r)) { hits++; if (meter) ModuleProbe.Hit(Slot); return r; }
                fallbacks++; if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception)
            {
                fallbacks++;
            }
            // 等价兜底：逐字复刻宿主 48B 原体（非单调 / 索引不可用时就是它）。
            IReadOnlyList<TextLayout.Line> lines = layout != null ? layout.Lines : null;
            if (lines == null) return 0;
            int i = 0;
            while (i + 1 < lines.Count && y >= lines[i + 1].Top) i++;
            return i;
        }

        // 只把 IndexAt 里那一条 call LineAt 换成 call FastLineAt；锚点数 != 1 时原样放行。
        private static IEnumerable<CodeInstruction> TranspilerIndexAt(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            bool mutated = false;
            try
            {
                original = IL.Copy(instructions);
                MethodInfo fast = typeof(G9005).GetMethod("FastLineAt", BindingFlags.Static | BindingFlags.Public);
                if (fast == null || lineAtMethod == null) { fallbacks++; return original; }
                int matches = 0, at = -1;
                for (int i = 0; i < original.Count; i++)
                {
                    if (!IsLineAtCall(original[i])) continue;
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

        private static bool IsLineAtCall(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            return mi.Name == "LineAt" && mi.DeclaringType == typeof(TextLayout) && mi.GetParameters().Length == 1;
        }

        // lines 只在 Layout 内变动 ⇒ 一进排版就作废本实例索引（异常中断同样已作废）。
        private static void PrefixLayout(TextLayout __instance)
        {
            try
            {
                if (__instance == null) return;
                LineIndex idx;
                if (Caches.TryGetValue(__instance, out idx)) { idx.Ready = false; invalidations++; }
            }
            catch (Exception)
            {
                fallbacks++;
            }
        }

        public static void Clear() { cacheGeneration++; }

        public static string Report()
        {
            return "G9005 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " rebuilds=" + rebuilds + " invalidations=" + invalidations
                + " non-monotonic=" + nonMonotonic + " transpiler-rewrites=" + transpilerRewrites;
        }
    }
}
