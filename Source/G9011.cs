using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // 模块 G9011 · 簇 VC-W13R-STATIC_TEXTURE_ATLAS_BUILD_AND_QUERY · 频率 COLD_BOOT
    
    //
    // ── 宿主 IL 实读（Assembly-CSharp.dll）──
    
    
    //   方法体结构逐条如下（每条都在宿主 IL 里核对过）：
    //     1) textures.OrderByDescending(t => t.height).ToList()
    //     2) list.Sum(t => (t.width + 8) * (t.height + 8)) → (float) → Sqrt → CeilToInt → *1.05f
    //        → (int) → NextPowerOfTwo → Min(_, MaxAtlasSize)
    //     3) list.Select(t => new Vector2(RoundToInt((float)t.width / divisor),
    //                                    RoundToInt((float)t.height / divisor))).ToList()
    //     4) 行式装箱：x 游标 / y 游标 / 行高，越界换行并 y += 行高 + 8；总高 = y + 行高
    //        → NextPowerOfTwo 得页高
    //     5) 超页上限（总高 > MaxAtlasSize 或 (long)页宽 * 页高 > MaxPagePixels）：
    //        divisor < 4 → Log.Warning(原文案) → 递归 CalcRectsForAtlasNew(divisor * 2)
    //        否则 → CalcRectsForAtlas()
    //     6) 逐 textures[j] 调 list.IndexOf(纹理)（O(N^2) 线性扫描）→ 归一化 UV Rect
    //     7) 对数分档算 mipCount（Min(页宽,页高)/512f, 底 2, FloorToInt + 1）
    //        → colorTexture = CreatePage(...) → Object.DestroyImmediate(旧页)
    //
    // 本模块做什么（Prefix 整方法替换，返回 false）：
    
    
    //   · 整型位次表把 IndexOf 的 O(N^2) 降为 O(N)（保留「首次出现」语义，重复引用退回线性扫描）；
    //   · 去掉 5 条 LINQ 管线与 List<Vector2> 中间表，缩放尺寸在装箱循环内就地计算。
    //   浮点与整型算术逐运算符照抄（1.05f / 512f / 2f / 8 像素间隔 / RoundToInt 与 CeilToInt 的分工）。
    [LeanModule("G9011", "静态图集矩形打包去 LINQ 与二次方反查", 1, HostGen.V17), HarmonyPatch]
    public static class G9011
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=模块清单行号（808）；打点位置见本模块 Prefix 决策路径（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 807;
        public const string ContractId = "G9011.W13R.static-atlas-rect-packing.v1";

        public const string ContractDescription =
            "消除的目标成本（Verse.StaticTextureAtlas::CalcRectsForAtlasNew(int)）\n" +
            "静态图集烘焙时，每个图集页都要把纹理按高度排序、逐纹理算缩放尺寸、做一次行式装箱，\n" +
            "再对每个纹理在已排序列表里做一次线性反查（O(N^2)），全程还铺开 5 条 LINQ 管线与一个 List<Vector2> 中间表。\n" +
            "改什么：用位打包排序键（高度降序 + 原下标升序）复刻稳定降序排序；用整型位次表把线性反查降为 O(1)；\n" +
            "缩放尺寸在装箱循环内就地计算，不再建中间表。\n" +
            "等价性（宿主 IL 实读，codeSize=... / ... 条指令）：排序键 ~(uint)(h ^ int.MinValue) 对任意 int32 高度严格保序，\n" +
            "低 32 位原下标保证等高元素维持原顺序；面积按 (w+8)*(h+8) 的 checked 累加、Sqrt/CeilToInt/*1.05f/(int)/NextPowerOfTwo/Min、\n" +
            "8 像素间隔、RoundToInt 缩放、512f 与 2f 的对数分档、超限时的 Log.Warning 原文案与 divisor*2 递归、\n" +
            "以及最终的 CreatePage + DestroyImmediate(旧页) 时序，全部逐运算符照抄。\n" +
            "位次表保留「首次出现」语义，与 List.IndexOf 一一对应；若出现重复引用则退回线性扫描，与原生完全同构。\n" +
            "覆盖范围：本方法全部逻辑；divisor>=4 仍超限时回退的 CalcRectsForAtlas 原样交给原生实现，不重复实现。\n" +
            "安全阀：Validate 复核宿主代际、目标方法极性/形参名/返回类型、字段与私有方法的形态、属性 getter 形态，\n" +
            "并以 codeSize==832 断言方法体未漂移；任一条不成立即整模块不挂载。运行时任何异常 return true 回落原生。";

        // 宿主 Verse.StaticTextureAtlas::CalcRectsForAtlasNew(int) 的方法体字节数（IL 实读 832）。
        private const int ExpectedCodeSize = 832;

        private static MethodInfo targetMethod;
        private static FieldInfo texturesField;
        private static FieldInfo colorTextField;
        private static MethodInfo createPageMethod;
        private static MethodInfo calcRectsForAtlasMethod;
        private static PropertyInfo maxAtlasSizeProperty;
        private static PropertyInfo maxPagePixelsProperty;

        private static bool resolved;
        private static string resolveError;
        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type host = typeof(StaticTextureAtlas);
                targetMethod = AccessTools.Method(host, "CalcRectsForAtlasNew", new Type[] { typeof(int) });
                texturesField = AccessTools.Field(host, "textures");
                colorTextField = AccessTools.Field(host, "colorTexture");
                createPageMethod = AccessTools.Method(host, "CreatePage",
                    new Type[] { typeof(int), typeof(int), typeof(int), typeof(string) });
                calcRectsForAtlasMethod = AccessTools.Method(host, "CalcRectsForAtlas", Type.EmptyTypes);
                maxAtlasSizeProperty = AccessTools.Property(host, "MaxAtlasSize");
                maxPagePixelsProperty = AccessTools.Property(host, "MaxPagePixels");
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod == null ? new MethodBase[0] : new MethodBase[] { targetMethod };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：目标方法由 Resolve 在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9011).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9011 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9011 目标方法缺失：" + (resolveError ?? "Verse.StaticTextureAtlas.CalcRectsForAtlasNew(int)");
            if (targetMethod.IsStatic) return "G9011 目标方法极性异常：应为实例方法";
            ParameterInfo[] targetParams = targetMethod.GetParameters();
            if (targetParams.Length != 1 || targetParams[0].ParameterType != typeof(int))
                return "G9011 目标方法参数形态异常";
            // Harmony 对普通形参按名绑定：形参名一变，补丁会静默匹配不到形参，故在此机械校验。
            if (targetParams[0].Name != "divisor")
                return "G9011 目标方法形参名已变（Harmony 按名绑定）：" + targetParams[0].Name;
            if (targetMethod.ReturnType != typeof(Rect[])) return "G9011 目标方法返回类型异常";
            if (texturesField == null || texturesField.IsStatic || texturesField.FieldType != typeof(List<Texture2D>))
                return "G9011 textures 字段缺失或形态异常";
            if (colorTextField == null || colorTextField.IsStatic || colorTextField.FieldType != typeof(Texture2D))
                return "G9011 colorTexture 字段缺失或形态异常";
            if (createPageMethod == null || createPageMethod.IsStatic || createPageMethod.ReturnType != typeof(Texture2D))
                return "G9011 CreatePage 缺失或形态异常";
            if (calcRectsForAtlasMethod == null || calcRectsForAtlasMethod.IsStatic ||
                calcRectsForAtlasMethod.ReturnType != typeof(Rect[]))
                return "G9011 CalcRectsForAtlas 缺失或形态异常";
            if (maxAtlasSizeProperty == null) return "G9011 MaxAtlasSize 属性缺失";
            MethodInfo maxSizeGetter = maxAtlasSizeProperty.GetGetMethod(true);
            if (maxSizeGetter == null || !maxSizeGetter.IsStatic || maxSizeGetter.ReturnType != typeof(int))
                return "G9011 MaxAtlasSize getter 形态异常";
            if (maxPagePixelsProperty == null) return "G9011 MaxPagePixels 属性缺失";
            MethodInfo maxPixelsGetter = maxPagePixelsProperty.GetGetMethod(true);
            if (maxPixelsGetter == null || !maxPixelsGetter.IsStatic || maxPixelsGetter.ReturnType != typeof(int))
                return "G9011 MaxPagePixels getter 形态异常";
            MethodInfo prefix = typeof(G9011).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9011 Prefix 方法签名异常";
            int codeSize;
            string sha16;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha16, out err))
                return "G9011 目标方法 IL 不可读：" + err;
            if (codeSize != ExpectedCodeSize)
                return "G9011 目标方法已漂移：codeSize=" + codeSize + "（期望 " + ExpectedCodeSize + "）";
            return null;
        }

        // 极性：只有把原体该做的事全做完才 return false；门未开 / 任何异常一律 return true 回落原生。
        [HarmonyPrefix]
        private static bool Prefix(StaticTextureAtlas __instance, int divisor, ref Rect[] __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                __result = CalcFast(__instance, divisor);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9011", e);
                fallbacks++;
                return true;
            }
        }

        private static Rect[] CalcFast(StaticTextureAtlas instance, int divisor)
        {
            List<Texture2D> textures = (List<Texture2D>)texturesField.GetValue(instance);
            Texture2D colorTexture = (Texture2D)colorTextField.GetValue(instance);
            int maxAtlasSize = (int)maxAtlasSizeProperty.GetValue(null, null);
            int maxPagePixels = (int)maxPagePixelsProperty.GetValue(null, null);
            int n = textures.Count;

            
            ulong[] keys = new ulong[n];
            for (int i = 0; i < n; i++)
            {
                Texture2D texture = textures[i];
                keys[i] = ((ulong)~(uint)(texture.height ^ int.MinValue) << 32) | (uint)i;
            }
            Array.Sort(keys);

            // 面积：lambda 内 (w+8)*(h+8) 为 unchecked int 乘法，Enumerable.Sum<int> 的累加为 checked。
            int area = 0;
            for (int i = 0; i < n; i++)
            {
                Texture2D texture = textures[(int)(keys[i] & 0xFFFFFFFFu)];
                int item = (texture.width + 8) * (texture.height + 8);
                area = checked(area + item);
            }
            int pageWidth = Mathf.NextPowerOfTwo((int)(Mathf.CeilToInt(Mathf.Sqrt((float)area)) * 1.05f));
            pageWidth = Mathf.Min(pageWidth, maxAtlasSize);

            int x = 0;
            int y = 0;
            int rowHeight = 0;
            Rect[] packed = new Rect[n];
            for (int i = 0; i < n; i++)
            {
                Texture2D texture = textures[(int)(keys[i] & 0xFFFFFFFFu)];
                float width = Mathf.RoundToInt((float)texture.width / (float)divisor);
                float height = Mathf.RoundToInt((float)texture.height / (float)divisor);
                if ((float)x + width > (float)pageWidth)
                {
                    x = 0;
                    y += rowHeight + 8;
                    rowHeight = 0;
                }
                packed[i] = new Rect((float)x, (float)y, width, height);
                x += Mathf.CeilToInt(width) + 8;
                if (height > (float)rowHeight) rowHeight = Mathf.CeilToInt(height);
            }
            int totalHeight = y + rowHeight;
            int pageHeight = Mathf.NextPowerOfTwo(totalHeight);
            if (totalHeight > maxAtlasSize || (long)pageWidth * (long)pageHeight > (long)maxPagePixels)
            {
                if (divisor < 4)
                {
                    Log.Warning("StaticTextureAtlas: Textures pack to " + pageWidth + "x" + totalHeight +
                        ", over the page limit of " + maxPagePixels + " pixels (max axis " + maxAtlasSize +
                        "). Retrying with divisor of " + (divisor * 2) + ".");
                    return CalcFast(instance, divisor * 2);
                }
                return (Rect[])calcRectsForAtlasMethod.Invoke(instance, null);
            }

            
            int[] rank = new int[n];
            for (int i = 0; i < n; i++) rank[i] = -1;
            bool hasDuplicate = false;
            for (int i = 0; i < n; i++)
            {
                int original = (int)(keys[i] & 0xFFFFFFFFu);
                if (rank[original] >= 0) hasDuplicate = true;
                else rank[original] = i;
            }

            Rect[] result = new Rect[n];
            for (int j = 0; j < n; j++)
            {
                Texture2D texture = textures[j];
                int index = hasDuplicate ? SortedIndexOf(textures, keys, n, texture) : rank[j];
                if (index < 0)
                {
                    Log.Error("Texture " + texture.name + " not found in height sorted list, cannot calculate UV rect.");
                    continue;
                }
                Rect rect = packed[index];
                result[j] = new Rect(rect.x / (float)pageWidth, rect.y / (float)pageHeight,
                    rect.width / (float)pageWidth, rect.height / (float)pageHeight);
            }

            int mipCount = Mathf.FloorToInt(Mathf.Log(Mathf.Min(pageWidth, pageHeight) / 512f, 2f)) + 1;
            Texture2D previous = colorTexture;
            colorTextField.SetValue(instance, createPageMethod.Invoke(instance,
                new object[] { pageWidth, pageHeight, mipCount, "TextureAtlas_Working" }));
            UnityEngine.Object.DestroyImmediate(previous);
            return result;
        }

        // 与 List<Texture2D>.IndexOf 同语义（EqualityComparer<Texture2D>.Default），仅重复引用时走。
        private static int SortedIndexOf(List<Texture2D> textures, ulong[] keys, int n, Texture2D texture)
        {
            for (int i = 0; i < n; i++)
            {
                if (EqualityComparer<Texture2D>.Default.Equals(textures[(int)(keys[i] & 0xFFFFFFFFu)], texture))
                    return i;
            }
            return -1;
        }

        public static string Report()
        {
            return "G9011 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
