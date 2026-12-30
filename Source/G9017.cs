// ============================================================================
// G9017 · 帧耗时格式化文本单键缓存

//   模块组：帧分析器窗口 · 频率 WARM_TICK


//   锚点指纹更新（2026-12-14）：按 Gate.TryComputeNormalizedIlSha16 的计算方式，当前真值 = e62e37cf871a4541（cs=30 不变）。
//      旧值 ed467ee25a4fefd0 → 新值 e62e37cf871a4541；依据：按 Gate 源码同一计算方式在 Assembly-CSharp.dll 上复算一致。

//









//   CALLEES：StringBuilder::Clear、ProfilerTreeModel::AppendFrameMs、Object::ToString。
//
// ── 本模块做什么 ────────────────────────────────────────────────────────────
//   Prefix 以「ms 入参（按位，含 ±0 区分）+ culture」取缓存串：命中即直接写 __result
//   并把共享 scratch 复原成与原方法相同的末态（Clear + Append 缓存串），跳过
//   AppendFrameMs 的格式化与 ToString 的每次分配；未命中则放行原方法，由 Postfix
//   把原方法自己产出的返回值回填进缓存。缓存容量 1，键变即失效。
//
// ── 为什么严格等价 ──────────────────────────────────────────────────────────

//   · AppendFrameMs(builder, ms) 对 (ms 位模式, culture) 是纯函数（默认 format "0.0"），
//     scratch 进入前恒被 Clear，故 (ms, culture) 是**完备键**：同键必得同串；
//   · 命中路径的 scratch 末态＝缓存串，与原方法 AppendFrameMs 产出的内容逐字相同；
//   · ±0 用 1/x 区分（float.ToString 对 -0 出 "-0.0"），NaN 恒不命中（安全侧）；
//   · 不碰 RNG、不写存档、不加锁、不改任何静态字段的语义。
//


//   与帧号无关，故改用完备键 (ms, culture)：多加帧号只会制造无谓失效、不会更安全。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   Validate 硬校验锚点 IL 指纹（cs=30 / norm=e62e37cf871a4541）、静态极性、返回类型、
//   参数形态与 ProfilerGui.Scratch 可读；任何异常 return true 放行原版。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9017", "帧耗时格式化文本单键缓存", 1, HostGen.V17)]
    public static class G9017
    {
        public static ModuleState State;
        // ★ 探针槽位：模块清单第 812 行；打点位置见本模块补丁（Entered=入口 / Fallback=放行原版 / Hit=生效 / Miss=未生效；异常路径不计）。
        private const int Slot = 809;
        public const string ContractId = "G9017.ProfilerUI.FrameMs.text-cache.v1";
        public const string ContractDescription =
            "承载 Verse.ProfilerUI.Window_FrameProfiler::FrameMs(float)@0x06003F2E（cs=30；Gate 归一化指纹 e62e37cf871a4541）\n"
            + "把一帧的毫秒数格式化成\"0.0 (N FPS)\"文本，每次调用都 Clear 共享 StringBuilder、重跑格式化、再 ToString 分配一个新串。\n"
            + "本模块以 (ms 位模式, culture) 为完备键缓存该串：命中时直接复用同一 string，并把共享 scratch 复原成与原方法相同的末态；\n"
            + "未命中时放行原方法，由后缀把原方法自己的返回值回填缓存。\n"
            + "严格等价：返回 string、同键必得同串、scratch 末态逐字一致、±0 按位区分、NaN 永不命中、无 RNG/无存档。\n"
            + "安全阀：锚点 IL 指纹不符即不挂载；静态极性与参数形态逐个校验；任何异常放行原版。";

        // 1.7 实测常量（Validate 现场按 Gate.TryComputeNormalizedIlSha16 复算比对）
        
        
        
        private const int AnchorIlBytes = 30;
        private const string AnchorNormSha16 = "e62e37cf871a4541";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static bool hasCache;
        private static float cachedMs;
        private static int cachedCulture;
        private static string cachedText;
        private static bool pendingStore;

        private static long calls;
        private static long hits;
        private static long rebuilds;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Window_FrameProfiler), "FrameMs",
                    new Type[] { typeof(float) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9017", e);
                targetMethod = null;
            }
        }

        private static MethodBase Target()
        {
            Resolve();
            return targetMethod;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            return t != null ? new MethodBase[] { t } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (harmony == null || t == null) return;
            MethodInfo pre = typeof(G9017).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9017).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(t,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "G9017 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase t = Target();
            if (t == null) return "G9017 原 Verse.ProfilerUI.Window_FrameProfiler.FrameMs(float) 未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.ProfilerUI.Window_FrameProfiler")
                return "G9017 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(string)) return "G9017 锚点返回类型异常（应为 string）";
            if (!mi.IsStatic) return "G9017 锚点应为静态方法（FrameMs 为 private static），不得按实例靶绑定 __instance";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(float))
                return "G9017 锚点参数形态异常：要求 (float)，实际 " + ps.Length + " 个";

            if (ProfilerGui.Scratch == null) return "G9017 读不到 ProfilerGui.Scratch（共享缓冲判据无法进行）";

            int codeSize;
            string normSha16;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(t, out codeSize, out normSha16, out err))
                return "G9017 锚点 IL 指纹无法计算：" + (err == null ? "(unknown)" : err);
            if (codeSize != AnchorIlBytes || !string.Equals(normSha16, AnchorNormSha16, StringComparison.Ordinal))
                return "G9017 锚点 IL 指纹漂移：cs=" + codeSize + " norm=" + normSha16 +
                       "，要求 cs=" + AnchorIlBytes + " norm=" + AnchorNormSha16;

            MethodInfo pre = typeof(G9017).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9017 Prefix 方法签名异常";
            MethodInfo post = typeof(G9017).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9017 Postfix 方法签名异常";
            return null;
        }

        /// <summary>float 按位相等：普通值直接比；±0 用倒数符号区分；NaN 恒判不等（不命中）。</summary>
        private static bool SameMs(float a, float b)
        {
            if (a != b) return false;
            if (a != 0f) return true;
            return 1f / a == 1f / b;
        }

        private static bool Prefix(float ms, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            pendingStore = false;
            try
            {
                int culture = CultureInfo.CurrentCulture.LCID;
                if (hasCache && cachedText != null && culture == cachedCulture && SameMs(ms, cachedMs))
                {
                    // 复原共享 scratch 末态（原方法必然留下 AppendFrameMs 的产物）
                    StringBuilder scratch = ProfilerGui.Scratch;
                    if (scratch != null)
                    {
                        scratch.Clear();
                        scratch.Append(cachedText);
                    }
                    __result = cachedText;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                pendingStore = true; if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9017.帧耗时缓存/" + Gate.Desc(e));
            }
            return true;
        }

        private static void Postfix(float ms, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!pendingStore) return;
            pendingStore = false;
            try
            {
                if (__result == null) return;
                cachedMs = ms;
                cachedCulture = CultureInfo.CurrentCulture.LCID;
                cachedText = __result;
                hasCache = true;
                rebuilds++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9017", e);
                guardedFallbacks++;
            }
        }

        public static void Clear()
        {
            calls = hits = rebuilds = guardedFallbacks = 0;
        }

        public static string Report()
        {
            return "G9017 调用=" + calls + " 命中=" + hits + " 回填=" + rebuilds +
                   " 放行原版=" + guardedFallbacks + " 缓存=" + (hasCache ? "有" : "无");
        }
    }
}
