using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // S1_P029 / G9056：RimWorld.GlobalControlsUtility::DrawMemoryInfo(float,float,ref float)
    
    
    //
    
    //   DrawMemoryInfo：code_size=366，INSNS=130，STATIC=True；形参名实测 leftX / width / curBaseY。
    //     calls：FormatMemoryUsage 8、八项内存 getter 各 1（Verse.MemoryUsageUtility）、Mouse.IsOver 1、
    
    
    //   FormatMemoryUsage：code_size=182，INSNS=71，STATIC=True；形参名 sb / bytes；
    //     四个分支各做一次 float.ToString("F2"/"F0") 再 Append，末支为 long.ToString("F0")。
    
    
    
    //     依次读 Os / Graphics / GraphicsTotal / Managed / ManagedReserved / Audio / GraphicsTexture / GraphicsMesh；
    
    
    //     "Memory: " + 值 + 换行 / "C#: " + 值 + '/' + 值 + 换行 / "VRAM: " + 值 [+ " / " + 总值] + 换行 /
    //     '(' + 值 + " textures, " + 值 + " meshes)" + 换行 / "Audio: " + 值；
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 DrawMemoryInfo，逐语句照原序重放：
    //     ① 复用一个按线程保留的 StringBuilder（原体每次 new 一个默认 16 容量、随后多次扩容重分配）；
    //     ② 整段文本按八项读数 + 当前区域记忆化：同一帧内 OnGUI 的 Layout / Repaint / 输入事件反复调用时，
    //        读数未变则直接复用上一枚字符串，整段格式化与最终 ToString 都不再做。
    //   数值格式化仍调用宿主自己的 FormatMemoryUsage（经强类型委托），文本与宿主逐字符同源，不重写分支。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 文本：数值段由宿主 FormatMemoryUsage 原样产出；拼接次序与字面量与宿主主体逐条对应；
    //      命中路径返回的串由同一组读数在同一区域下生成过 => 逐字符相同。另有一次性影子校验（见下）兜住转写错误。
    //   2. 计算：八项读数仍按原序各读 1 次（不跨帧缓存旧值），width/leftX 仍先加减小量再读。
    //   3. 绘制：Rect 四元、Mouse.IsOver 分支、DrawHighlight、两次 Text.Anchor 赋值、Widgets.Label 与
    //      curBaseY 减量逐条照抄，次序不变。
    //   4. 随机数/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：OnGUI 只在 Unity 主线程；缓存与 StringBuilder 一律 [ThreadStatic]，不跨线程共享。
    //   6. 异常面：任何异常 => fallbacks++ 并 return true，交还原生执行，由原体原样抛出。
    //
    // -- 影子校验点（一次性） --
    //   前若干次未命中时，另用「字符串拼接模板」独立写一遍同一规格（与顺序 Append 是两条独立表达），
    //   与主路径结果逐字符比对；不一致 => 永久停用本前缀（后续一律放行原体）并计数。代价只在前几次。
    //
    
    
    //   单次调用内无重复可消；跨调用缓存 IsOver 结果会依赖鼠标位置与矩形，属行为改动，不做。
    
    //   故中间 ToString 分配只在未命中路径保留（与宿主一致），命中路径整体跳过。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、阴影校验不符、任何异常 => 放行或停用，交还原生执行。
    //   本模块不跨帧持有宿主对象引用、不随存档保留；按线程保留一个 StringBuilder 与一枚文本（容量有界）。
    [LeanModule("G9056", "内存面板文本记忆化并复用拼接缓冲", 1, HostGen.V17)]
    public static class G9056
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（654）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 653;

        public const string ContractId = "G9056.VC-RH-HUD_OVERLAY_STRING_FORMAT.memory-text-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.GlobalControlsUtility::DrawMemoryInfo(float,float,ref float)@0x0600C21D" +
            "（1.7 实测 codeSize=366 / 130 指令 / FormatMemoryUsage 8 次 / 八项内存 getter 各 1 次 / Mouse.IsOver 1 次 / " +
            "Widgets.Label 1 次 / Text.set_Anchor 2 次 / newobj 1 次 / ldstr 7 次）。\n" +
            "消除的成本：每次调用新建 StringBuilder 并多次扩容重分配，以及八次数值格式化与最终 ToString 的字符串分配。\n" +
            "做法：Prefix 接管 DrawMemoryInfo，按原次序重放；拼接缓冲按线程复用，整段文本按八项读数记忆化，读数不变即直接复用。\n" +
            "行为严格等价依据：数值段仍由宿主 FormatMemoryUsage 产出、拼接次序与字面量逐条对应、绘制次序照抄；" +
            "另设一次性影子校验（独立模板写法逐字符比对），不符即永久停用。\n" +
            "安全阀：Gate 关闭、反射绑定缺失、影子校验不符、任何异常 => 放行或停用，交还原生执行。\n" +
            "触发条件：内存面板被绘制时，OnGUI 每帧可能多次（Layout/Repaint/输入事件）调用本方法；读数未变的帧同样命中。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 366;
        private const int TargetInsns = 130;
        private const int TargetFormatCalls = 8;
        private const int TargetAnchorSets = 2;
        private const int TargetLabels = 1;
        private const int TargetIsOver = 1;
        private const int TargetNewobj = 1;
        private const int TargetLdstr = 7;
        private const int FormatCodeSize = 182;
        private const int FormatInsns = 71;

        private sealed class MemoState
        {
            public string Text;
            public int Lcid;
            public long Os, Gfx, GfxTotal, Managed, ManagedReserved, Audio, Tex, Mesh;
        }

        private static MethodInfo TargetMethod;
        private static MethodInfo FormatMemory;
        private static Action<StringBuilder, long> FormatFn;
        private static bool resolved;

        private static long hits;
        private static long reused;
        private static long bypassed;
        private static long fallbacks;
        private static int shadowLeft = 8;
        private static bool disabled;

        // 按线程隔离：OnGUI 只在主线程，但绝不假定（缓存与缓冲都不跨线程共享）。
        [ThreadStatic] private static MemoState memo;
        [ThreadStatic] private static StringBuilder memoBuilder;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                TargetMethod = AccessTools.Method(typeof(GlobalControlsUtility), "DrawMemoryInfo",
                    new Type[] { typeof(float), typeof(float), typeof(float).MakeByRefType() });
                FormatMemory = AccessTools.Method(typeof(GlobalControlsUtility), "FormatMemoryUsage",
                    new Type[] { typeof(StringBuilder), typeof(long) });
                if (FormatMemory != null)
                    FormatFn = AccessTools.MethodDelegate<Action<StringBuilder, long>>(FormatMemory);
            }
            catch (Exception ex)
            {
                TargetMethod = null;
                FormatFn = null;
                if (State != null) State.Reason = "G9056 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = TargetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9056), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，按原次序重放，整段文本按八项读数记忆化
        // =================================================================
        private static bool Prefix(float leftX, float width, ref float curBaseY)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (disabled || State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                Action<StringBuilder, long> fmt = FormatFn;
                if (fmt == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                width += 40f;
                leftX -= 40f;
                long os = MemoryUsageUtility.OsMemoryUsageBytes;
                long gfx = MemoryUsageUtility.GraphicsMemoryUsageBytes;
                long gfxTotal = MemoryUsageUtility.GraphicsMemoryTotalBytes;
                long managed = MemoryUsageUtility.ManagedMemoryUsageBytes;
                long managedReserved = MemoryUsageUtility.ManagedMemoryReservedBytes;
                long audio = MemoryUsageUtility.AudioMemoryUsageBytes;
                long tex = MemoryUsageUtility.GraphicsTextureMemoryUsageBytes;
                long mesh = MemoryUsageUtility.GraphicsMeshMemoryUsageBytes;
                Rect rect = new Rect(leftX, curBaseY - 104f, width - 7f, 104f);
                string text = MemoText(fmt, os, gfx, gfxTotal, managed, managedReserved, audio, tex, mesh);
                if (text == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (Mouse.IsOver(rect))
                {
                    Widgets.DrawHighlight(rect);
                }
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(rect, text);
                Text.Anchor = TextAnchor.UpperLeft;
                curBaseY -= 104f;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9056", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 纯函数式记忆化：(八项读数, 当前区域) -> 面板文本。
        private static string MemoText(Action<StringBuilder, long> fmt, long os, long gfx, long gfxTotal,
            long managed, long managedReserved, long audio, long tex, long mesh)
        {
            int lcid = CultureInfo.CurrentCulture.LCID;
            MemoState c = memo;
            if (c != null && c.Text != null && c.Lcid == lcid
                && c.Os == os && c.Gfx == gfx && c.GfxTotal == gfxTotal && c.Managed == managed
                && c.ManagedReserved == managedReserved && c.Audio == audio && c.Tex == tex && c.Mesh == mesh)
            {
                reused++;
                return c.Text;
            }

            StringBuilder sb = Builder();
            sb.Clear();
            sb.Append("Memory: ");
            fmt(sb, os);
            sb.AppendLine();
            sb.Append("C#: ");
            fmt(sb, managed);
            sb.Append('/');
            fmt(sb, managedReserved);
            sb.AppendLine();
            sb.Append("VRAM: ");
            fmt(sb, gfx);
            if (gfxTotal > 0)
            {
                sb.Append(" / ");
                fmt(sb, gfxTotal);
            }
            sb.AppendLine();
            sb.Append('(');
            fmt(sb, tex);
            sb.Append(" textures, ");
            fmt(sb, mesh);
            sb.AppendLine(" meshes)");
            sb.Append("Audio: ");
            fmt(sb, audio);
            string text = sb.ToString();

            if (shadowLeft > 0 && !ShadowMatches(fmt, text, os, gfx, gfxTotal, managed, managedReserved, audio, tex, mesh))
            {
                disabled = true;
                shadowLeft = 0;
                return null;
            }

            if (c == null)
            {
                c = new MemoState();
                memo = c;
            }
            c.Text = text;
            c.Lcid = lcid;
            c.Os = os;
            c.Gfx = gfx;
            c.GfxTotal = gfxTotal;
            c.Managed = managed;
            c.ManagedReserved = managedReserved;
            c.Audio = audio;
            c.Tex = tex;
            c.Mesh = mesh;
            return text;
        }

        private static StringBuilder Builder()
        {
            StringBuilder sb = memoBuilder;
            if (sb == null)
            {
                sb = new StringBuilder(256);
                memoBuilder = sb;
            }
            return sb;
        }

        // 影子校验：用「拼接模板」独立写一遍同一规格（与顺序 Append 是两条独立表达），逐字符比对。
        private static bool ShadowMatches(Action<StringBuilder, long> fmt, string actual, long os, long gfx,
            long gfxTotal, long managed, long managedReserved, long audio, long tex, long mesh)
        {
            shadowLeft--;
            string expected = "Memory: " + Mem(fmt, os) + Environment.NewLine
                + "C#: " + Mem(fmt, managed) + "/" + Mem(fmt, managedReserved) + Environment.NewLine
                + "VRAM: " + Mem(fmt, gfx) + (gfxTotal > 0 ? " / " + Mem(fmt, gfxTotal) : "") + Environment.NewLine
                + "(" + Mem(fmt, tex) + " textures, " + Mem(fmt, mesh) + " meshes)" + Environment.NewLine
                + "Audio: " + Mem(fmt, audio);
            return string.Equals(expected, actual, StringComparison.Ordinal);
        }

        private static string Mem(Action<StringBuilder, long> fmt, long bytes)
        {
            StringBuilder sb = new StringBuilder();
            fmt(sb, bytes);
            return sb.ToString();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9056 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = TargetMethod;
            if (t == null)
                return "G9056 目标方法缺失：GlobalControlsUtility::DrawMemoryInfo(float,float,ref float)";
            if (t.DeclaringType != typeof(GlobalControlsUtility))
                return "G9056 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9056 目标极性错误：DrawMemoryInfo 1.7 实测为静态方法";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float) ||
                ps[2].ParameterType != typeof(float).MakeByRefType())
                return "G9056 目标签名异常：要求 (System.Single, System.Single, System.Single&)";
            if (ps[0].Name != "leftX" || ps[1].Name != "width" || ps[2].Name != "curBaseY")
                return "G9056 目标形参名异常：" + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name +
                    "，1.7 实测 leftX/width/curBaseY（补丁按名绑定，名字不符即静默零挂载）";
            if (t.ReturnType != typeof(void))
                return "G9056 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            MethodInfo fm = FormatMemory;
            if (fm == null)
                return "G9056 反射成员缺失：GlobalControlsUtility::FormatMemoryUsage(StringBuilder,long)";
            if (!fm.IsStatic)
                return "G9056 FormatMemoryUsage 极性错误：1.7 实测为静态方法";
            ParameterInfo[] fp = fm.GetParameters();
            if (fp.Length != 2 || fp[0].ParameterType != typeof(StringBuilder) || fp[1].ParameterType != typeof(long))
                return "G9056 FormatMemoryUsage 签名异常：要求 (System.Text.StringBuilder, System.Int64)";
            if (FormatFn == null)
                return "G9056 强类型委托构建失败：FormatMemoryUsage";

            MethodInfo pre = typeof(G9056).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9056 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != typeof(float) || pp[1].ParameterType != typeof(float) ||
                pp[2].ParameterType != typeof(float).MakeByRefType())
                return "G9056 Prefix 签名异常：要求 bool Prefix(float leftX, float width, ref float curBaseY)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9056 锚点：DrawMemoryInfo codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9056 锚点：DrawMemoryInfo 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int fc = S062IlScan.CountCall(t, "FormatMemoryUsage", "GlobalControlsUtility");
            if (fc != TargetFormatCalls)
                return "G9056 锚点：FormatMemoryUsage 调用=" + fc + "，1.7 实测 " + TargetFormatCalls;
            int labels = S062IlScan.CountCall(t, "Label", "Widgets");
            if (labels != TargetLabels)
                return "G9056 锚点：Widgets.Label=" + labels + "，1.7 实测 " + TargetLabels;
            int isover = S062IlScan.CountCall(t, "IsOver", "Mouse");
            if (isover != TargetIsOver)
                return "G9056 锚点：Mouse.IsOver=" + isover + "，1.7 实测 " + TargetIsOver;
            int anchors = S062IlScan.CountCall(t, "set_Anchor", "Text");
            if (anchors != TargetAnchorSets)
                return "G9056 锚点：Text.set_Anchor=" + anchors + "，1.7 实测 " + TargetAnchorSets;
            int newobjs = S062IlScan.CountOp(t, "newobj");
            if (newobjs != TargetNewobj)
                return "G9056 锚点：newobj=" + newobjs + "，1.7 实测 " + TargetNewobj;
            int ldstrs = S062IlScan.CountOp(t, "ldstr");
            if (ldstrs != TargetLdstr)
                return "G9056 锚点：ldstr=" + ldstrs + "，1.7 实测 " + TargetLdstr;
            int fcs = S062IlScan.CodeSize(fm);
            if (fcs != FormatCodeSize)
                return "G9056 锚点：FormatMemoryUsage codeSize=" + fcs + "，1.7 实测 " + FormatCodeSize;
            int fins = S062IlScan.CountInstructions(fm);
            if (fins != FormatInsns)
                return "G9056 锚点：FormatMemoryUsage 指令数=" + fins + "，1.7 实测 " + FormatInsns;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(GlobalControlsUtility), "DrawMemoryInfoX",
                    new Type[] { typeof(float), typeof(float), typeof(float).MakeByRefType() }) != null)
                return "G9056 负对照失守：编造方法 DrawMemoryInfoX 竟然存在（判据空转）";
            if (AccessTools.Method(typeof(GlobalControlsUtility), "FormatMemoryUsageX",
                    new Type[] { typeof(StringBuilder), typeof(long) }) != null)
                return "G9056 负对照失守：编造方法 FormatMemoryUsageX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            reused = 0;
            bypassed = 0;
            fallbacks = 0;
            MemoState c = memo;
            if (c != null) c.Text = null;
        }

        public static string Report()
        {
            return "G9056 接管=" + hits + "｜文本复用=" + reused + "｜放行=" + bypassed
                + "｜故障回落=" + fallbacks + "｜影子校验待做=" + shadowLeft + "｜已停用=" + (disabled ? 1 : 0);
        }
    }
}
