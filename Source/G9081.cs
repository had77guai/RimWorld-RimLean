// ============================================================================
// G9081 · Verse.ProfilerUI.ProfilerSettingsDrawer::Draw(UnityEngine.Rect)
//          绘制入口的 panelRect 分量复用
//


//
// ── 1.7 IL 实读（逐条解码 512 字节 / 161 条指令）────────────
//   形态：实例方法（mdStatic=False），形参 windowRect（UnityEngine.Rect 按值），返回 void。




















//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   Prefix 在窗口开启时按原指令序整体重放 Draw，把 this.panelRect 的 10 次属性链读取

//   收敛为进入时读 4 个分量各一次，其余全部走局部值。
//
// ── 为什么可以这样替换（等价性依据，逐条对 IL 核对）───────────────────────────

//     DrawHeader / DrawBody / PanelRect / Fill 都不写该字段（本类字段读写面全量扫描实测）。
//   · Rect 的 x/y/width/height 是纯读属性（getter 只返回字段），无副作用。

//   · 控件绘制本体（Fill / DrawHeader / DrawBody / 滚动 / GUI 分组）一字未改，不移动随机数流、不写存档字段。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 异常回落：若重放途中的宿主调用自身抛异常，catch 后 return true 会让原版再执行一遍；
//     这是纪律要求的 fail-safe 方向（宁可多重绘一次，不可半截丢绘制），已在 Validate 里把全部可失败的解析前置。
//   · 未取 Event.mousePosition 的局部缓存：Event 是共享对象，无法证明调用树内零写入，故保持逐次读取。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 成员缺失 / 未通过 Validate / 任何异常 ⇒ 一律 return true 交还原生执行；
//   Validate 在锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9081", "性能面板设置抽屉绘制入口的矩形分量复用", 1, HostGen.V17)]
    public static class G9081
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（838）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 837;

        public const string ContractId = "G9081.VC-RH-PROFILER_SETTINGS_DRAWER.panelrect-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerSettingsDrawer::Draw(UnityEngine.Rect)@0x06003E86"
            + "（1.7 实测 codeSize=512 / 161 条指令 / 实例方法 / 形参 windowRect / 返回 void）。\n"
            + "消除的成本：Draw 入口每次 OnGUI 事件对 this.panelRect 的 10 次 get_x/get_y/get_width/get_height 属性链读取"
            + "（10 次 ldflda + 10 次 extern 调用），改为进入时读 4 个分量各一次、其余走局部值。\n"
            + "做法：Prefix 在窗口开启时按原指令序整体重放 Draw；窗口关闭时直接放行，由原版自己早退。\n"
            + "行为严格等价依据：panelRect 在 Draw 的调用树内无任何写入点（本类内唯一写入者是 Draw 自身与 MaskInput，"
            + "而 Draw 不调用 MaskInput），Rect 分量 getter 为纯读；控件绘制本体、滚动、GUI 分组与返回路径逐条照抄。\n"
            + "安全阀：Gate 关闭、成员缺失、未通过 Validate 或任何异常 => return true 交还原生执行。\n"
            + "触发条件：性能分析器设置抽屉展开时的每帧 OnGUI 重绘（HOT_FRAME）。";

        // ── 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 512;
        
        private const int TargetPanelRectAddr = 12;   
        
        private const int TargetPanelRectReads = 1;   
        private const int TargetPanelRectWrites = 1;  
        private const int TargetPanelRectCalls = 1;   // call PanelRect(Rect)
        private const int TargetDrawHeaderCalls = 1;
        private const int TargetDrawBodyCalls = 1;
        private const int TargetIsOpenCalls = 1;
        private const int TargetScrollYWrites = 2;    

        private static Type drawerType;
        private static MethodInfo targetMethod;
        private static MethodInfo panelRectMethod;
        private static MethodInfo drawHeaderMethod;
        private static MethodInfo drawBodyMethod;
        private static FieldInfo panelRectField;
        private static FieldInfo scrollYField;
        private static FieldInfo contentHeightField;
        private static FieldInfo bodyHoveredField;
        private static FieldInfo maskedField;
        private static FieldInfo maskedTypeField;

        private static AccessTools.FieldRef<ProfilerSettingsDrawer, Rect> panelRectRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, float> scrollYRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, float> contentHeightRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, bool> bodyHoveredRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, bool> maskedRef;

        private delegate Rect PanelRectFn(Rect windowRect);
        private delegate void DrawHeaderFn(ProfilerSettingsDrawer inst, Rect rect);
        private delegate float DrawBodyFn(ProfilerSettingsDrawer inst, float w, float y);

        private static PanelRectFn panelRectFn;
        private static DrawHeaderFn drawHeaderFn;
        private static DrawBodyFn drawBodyFn;

        private static bool resolved;
        private static bool ready;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不触碰运行态对象（存档中途启用安全）。
        private static long hits, bypassed, passes, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                drawerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerSettingsDrawer");
                if (drawerType == null) return;
                // 不按方法名假定单一重载：按精确签名取，取不到即 null（Validate 会报 BLOCK）。
                targetMethod = AccessTools.Method(drawerType, "Draw", new[] { typeof(Rect) });
                panelRectMethod = AccessTools.Method(drawerType, "PanelRect", new[] { typeof(Rect) });
                drawHeaderMethod = AccessTools.Method(drawerType, "DrawHeader", new[] { typeof(Rect) });
                drawBodyMethod = AccessTools.Method(drawerType, "DrawBody", new[] { typeof(float), typeof(float) });
                panelRectField = AccessTools.Field(drawerType, "panelRect");
                scrollYField = AccessTools.Field(drawerType, "scrollY");
                contentHeightField = AccessTools.Field(drawerType, "contentHeight");
                bodyHoveredField = AccessTools.Field(drawerType, "bodyHovered");
                maskedField = AccessTools.Field(drawerType, "masked");
                maskedTypeField = AccessTools.Field(drawerType, "maskedType");
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9081 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁，不依赖类处理器（无 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9081), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9081 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (drawerType == null)
                return "G9081 目标类型缺失：Verse.ProfilerUI.ProfilerSettingsDrawer";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9081 目标方法缺失：ProfilerSettingsDrawer::Draw(UnityEngine.Rect)";
            if (t.DeclaringType != drawerType)
                return "G9081 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9081 目标极性错误：Draw 实测为实例方法，Prefix 必须用 __instance";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Rect))
                return "G9081 目标签名异常：要求 (UnityEngine.Rect windowRect)";
            if (ps[0].Name != "windowRect")
                return "G9081 目标形参名异常：" + ps[0].Name + "，实测 windowRect（Harmony 按名绑定，防静默零挂载）";
            if (t.ReturnType != typeof(void))
                return "G9081 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Void";

            if (panelRectField == null) return "G9081 宿主字段 panelRect 缺失";
            if (panelRectField.IsStatic) return "G9081 宿主字段 panelRect 极性不符：应为实例字段";
            if (panelRectField.FieldType != typeof(Rect)) return "G9081 宿主字段 panelRect 类型漂移：" + panelRectField.FieldType;
            if (scrollYField == null) return "G9081 宿主字段 scrollY 缺失";
            if (scrollYField.IsStatic) return "G9081 宿主字段 scrollY 极性不符：应为实例字段";
            if (scrollYField.FieldType != typeof(float)) return "G9081 宿主字段 scrollY 类型漂移：" + scrollYField.FieldType;
            if (contentHeightField == null) return "G9081 宿主字段 contentHeight 缺失";
            if (contentHeightField.IsStatic) return "G9081 宿主字段 contentHeight 极性不符：应为实例字段";
            if (contentHeightField.FieldType != typeof(float)) return "G9081 宿主字段 contentHeight 类型漂移：" + contentHeightField.FieldType;
            if (bodyHoveredField == null) return "G9081 宿主字段 bodyHovered 缺失";
            if (bodyHoveredField.IsStatic) return "G9081 宿主字段 bodyHovered 极性不符：应为实例字段";
            if (bodyHoveredField.FieldType != typeof(bool)) return "G9081 宿主字段 bodyHovered 类型漂移：" + bodyHoveredField.FieldType;
            if (maskedField == null) return "G9081 宿主字段 masked 缺失";
            if (maskedField.IsStatic) return "G9081 宿主字段 masked 极性不符：应为实例字段";
            if (maskedField.FieldType != typeof(bool)) return "G9081 宿主字段 masked 类型漂移：" + maskedField.FieldType;
            if (maskedTypeField == null) return "G9081 宿主字段 maskedType 缺失";
            if (maskedTypeField.IsStatic) return "G9081 宿主字段 maskedType 极性不符：应为实例字段";
            if (maskedTypeField.FieldType != typeof(EventType)) return "G9081 宿主字段 maskedType 类型漂移：" + maskedTypeField.FieldType;

            if (panelRectMethod == null) return "G9081 私有静态方法 PanelRect(Rect) 缺失";
            if (!panelRectMethod.IsStatic) return "G9081 PanelRect 极性不符：实测为静态方法";
            if (panelRectMethod.ReturnType != typeof(Rect)) return "G9081 PanelRect 返回类型异常：" + panelRectMethod.ReturnType;
            if (drawHeaderMethod == null) return "G9081 私有实例方法 DrawHeader(Rect) 缺失";
            if (drawHeaderMethod.IsStatic) return "G9081 DrawHeader 极性不符：实测为实例方法";
            if (drawHeaderMethod.ReturnType != typeof(void)) return "G9081 DrawHeader 返回类型异常：" + drawHeaderMethod.ReturnType;
            if (drawBodyMethod == null) return "G9081 私有实例方法 DrawBody(float,float) 缺失";
            if (drawBodyMethod.IsStatic) return "G9081 DrawBody 极性不符：实测为实例方法";
            if (drawBodyMethod.ReturnType != typeof(float)) return "G9081 DrawBody 返回类型异常：" + drawBodyMethod.ReturnType + "，实测 System.Single";

            MethodBody body = t.GetMethodBody();
            if (body == null) return "G9081 无法读取目标方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9081 无法读取目标 IL";
            if (il.Length != TargetCodeSize)
                return "G9081 锚点：Draw codeSize=" + il.Length + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";

            int addr = CountToken(t, panelRectField.MetadataToken, 0x7C);
            if (addr != TargetPanelRectAddr) return "G9081 锚点：ldflda panelRect=" + addr + "，期望 " + TargetPanelRectAddr;
            int reads = CountToken(t, panelRectField.MetadataToken, 0x7B);
            if (reads != TargetPanelRectReads) return "G9081 锚点：ldfld panelRect=" + reads + "，期望 " + TargetPanelRectReads;
            int writes = CountToken(t, panelRectField.MetadataToken, 0x7D);
            if (writes != TargetPanelRectWrites) return "G9081 锚点：stfld panelRect=" + writes + "，期望 " + TargetPanelRectWrites;
            int scrollWrites = CountToken(t, scrollYField.MetadataToken, 0x7D);
            if (scrollWrites != TargetScrollYWrites) return "G9081 锚点：stfld scrollY=" + scrollWrites + "，期望 " + TargetScrollYWrites;

            int panelCalls = CountToken(t, panelRectMethod.MetadataToken, 0x28);
            if (panelCalls != TargetPanelRectCalls) return "G9081 锚点：call PanelRect=" + panelCalls + "，期望 " + TargetPanelRectCalls;
            int headerCalls = CountToken(t, drawHeaderMethod.MetadataToken, 0x28);
            if (headerCalls != TargetDrawHeaderCalls) return "G9081 锚点：call DrawHeader=" + headerCalls + "，期望 " + TargetDrawHeaderCalls;
            int bodyCalls = CountToken(t, drawBodyMethod.MetadataToken, 0x28);
            if (bodyCalls != TargetDrawBodyCalls) return "G9081 锚点：call DrawBody=" + bodyCalls + "，期望 " + TargetDrawBodyCalls;
            MethodInfo isOpenGetter = AccessTools.PropertyGetter(drawerType, "IsOpen");
            if (isOpenGetter == null) return "G9081 属性 ProfilerSettingsDrawer::IsOpen 缺失";
            int isOpenCalls = CountToken(t, isOpenGetter.MetadataToken, 0x28);
            if (isOpenCalls != TargetIsOpenCalls) return "G9081 锚点：call get_IsOpen=" + isOpenCalls + "，期望 " + TargetIsOpenCalls;

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(drawerType, "DrawX", new[] { typeof(Rect) }) != null)
                return "G9081 负对照失守：编造方法 DrawX 竟然存在（判据空转）";
            if (CountToken(t, panelRectField.MetadataToken, 0x7E) != 0)
                return "G9081 负对照失守：stsfld panelRect 非零（字段极性判据空转）";

            MethodInfo pre = typeof(G9081).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9081 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool)) return "G9081 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            bool hasInstance = false, hasWindow = false;
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name == "__instance" && pp[i].ParameterType == drawerType) hasInstance = true;
                if (pp[i].Name == "windowRect" && pp[i].ParameterType == typeof(Rect)) hasWindow = true;
            }
            if (!hasInstance || !hasWindow)
                return "G9081 Prefix 签名不完整（需 __instance : ProfilerSettingsDrawer / Rect windowRect）";

            // 全部解析与锚点通过后，才建立运行期快路径句柄。
            try
            {
                panelRectRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, Rect>("panelRect");
                scrollYRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, float>("scrollY");
                contentHeightRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, float>("contentHeight");
                bodyHoveredRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, bool>("bodyHovered");
                maskedRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, bool>("masked");
                panelRectFn = (PanelRectFn)Delegate.CreateDelegate(typeof(PanelRectFn), panelRectMethod);
                drawHeaderFn = (DrawHeaderFn)Delegate.CreateDelegate(typeof(DrawHeaderFn), drawHeaderMethod);
                drawBodyFn = (DrawBodyFn)Delegate.CreateDelegate(typeof(DrawBodyFn), drawBodyMethod);
            }
            catch (Exception ex)
            {
                return "G9081 运行期句柄建立失败：" + Gate.Desc(ex);
            }
            if (panelRectRef == null || scrollYRef == null || contentHeightRef == null || bodyHoveredRef == null
                || maskedRef == null || panelRectFn == null || drawHeaderFn == null || drawBodyFn == null)
                return "G9081 运行期句柄建立失败：存在 null 句柄";

            ready = true;
            return null;
        }

        // 整体重放：与原版逐段对应，唯一差异是 panelRect 分量走局部值。
        [HarmonyPrefix]
        private static bool Prefix(ProfilerSettingsDrawer __instance, Rect windowRect)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || __instance == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!__instance.IsOpen) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版早退原样保留（不接管）
                Event ev = Event.current;
                if (ev == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }

                if (maskedRef(__instance) && ev.type == (EventType)11)
                    ev.type = (EventType)maskedTypeField.GetValue(__instance);
                maskedRef(__instance) = false;
                ProfilerGui.ClearOverlays();

                Rect pr = panelRectFn(windowRect);
                panelRectRef(__instance) = pr;
                float px = pr.x, py = pr.y, pw = pr.width, ph = pr.height;

                if (pr.Contains(ev.mousePosition)) ProfilerGui.ClearTooltip();
                ProfilerGui.Fill(pr, ProfilerGui.TitleBar);
                ProfilerGui.Fill(new Rect(px, py, 1f, ph), ProfilerGui.FocusBorder);
                drawHeaderFn(__instance, new Rect(px + 1f, py, pw - 1f, 38f));
                Rect body = new Rect(px + 1f, py + 38f, pw - 1f, ph - 38f);
                float maxScroll = Mathf.Max(0f, contentHeightRef(__instance) - body.height);

                if (ev.type == (EventType)6 && body.Contains(ev.mousePosition))
                {
                    scrollYRef(__instance) = scrollYRef(__instance) + ev.delta.y / 3f * 40f;
                    ev.Use();
                }
                scrollYRef(__instance) = Mathf.Clamp(scrollYRef(__instance), 0f, maxScroll);

                bodyHoveredRef(__instance) = body.Contains(ev.mousePosition);

                GUI.BeginGroup(body);
                try
                {
                    float drawn = drawBodyFn(__instance, body.width, -scrollYRef(__instance));
                    contentHeightRef(__instance) = scrollYRef(__instance) + drawn;
                }
                finally
                {
                    GUI.EndGroup();
                }

                if (ev.type == (EventType)0 && pr.Contains(ev.mousePosition)) ev.Use();

                hits++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9081", e);
                fallbacks++;
                return true;   // fail-safe：交还原生执行
            }
        }

        // 记号锚点：只认「给定 opcode 后紧跟 4 字节 token」的指令，按 token 精确比对。
        // 跨程序集成员的 token 与本地 MethodDef 不是同一编号空间，故只用于同程序集成员。
        private static int CountToken(MethodBase host, int token, byte opcode)
        {
            if (host == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte[] want = { (byte)(token & 0xFF), (byte)((token >> 8) & 0xFF), (byte)((token >> 16) & 0xFF), (byte)((token >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                if (il[i - 1] != opcode) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        public static void Clear()
        {
            hits = 0;
            bypassed = 0;
            passes = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9081 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
