// ============================================================================
// G9140 · 开发者音乐调试窗跳过布局事件

//   VC-RH-DEV_UI_STRING_FORMAT · 每帧高频路径（仅开发者调试窗打开时绘制）
//   ExactKey : Assembly-CSharp::LudeonTK.Dialog_DevMusic::DoWindowContents(

//   仅在 Layout 事件（EventType.Layout）时跳过整个方法体。
//



//   23 个局部变量（含 9 个 DefaultInterpolatedStringHandler 槽）；1 个 finally 异常区，
//   只包住 Trigger Transition 按钮点击路径的 foreach 枚举器，不在逐帧路径。


//   String::Concat 7 处；GenText::ToStringPercent 3 处。三个锚点在当前版本均为 call 调用。
//   调用者：精确 CALLERS=NONE；名级上游 Verse.Window::InnerWindowOnGUI 无事件门控，
//   Layout 与 Repaint 两次 OnGUI 调用都会进本方法（Layout 期绘制不可见、纯浪费）。
//   类型 Dialog_DevMusic（LudeonTK 命名空间）为公开类型（tdPublic=True），可直接 typeof 引用。
//
// ── 本模块做什么（只做能证明等价的部分）──────────────────────────────────
//   Prefix 仅当当前 Event.current 为 Layout 事件时返回 false 跳过整个方法体；
//   Repaint 与全部鼠标/键盘事件照常执行原生方法。
//   等价依据：Layout 期 IMGUI 不产生像素，按钮/控件不响应鼠标事件（恒返回 false），
//   本方法内无 GUILayout、无 GUI.BeginGroup 配对，局部变量全部按调用重建，
//   且本 Prefix 不读不改任何实例状态。返回值(void)/像素/RNG/线程/对象身份/存档六维无差异。
//
// ── 明确不覆盖的部分 ──────────────────────────────────────────────────────


//   其 ToStringAndClear 产出的字符串正是 PrintLabel 的入参，换 StringBuilder 仍须
//   ToString() 分配同一个字符串，9 点中仅 2 点（handler 进 Concat）各能省 1 次中间串；

//   无一是 handler/Concat。故本模块不改写任何 IL、不引入跨帧状态，上述分配仍由原生路径产生。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 组合锚：方法级 token（MetadataToken）+ 签名/极性 + 当前版本 token 身份解析
//   + 自校准结构断言（handler 局部槽数与构造/收尾调用数三方对齐，期望值由方法体现场推导，
//   不硬编码 9）。codeSize 与 PrintLabel 计数为不可推导的漂移指纹，指纹失配即不挂载。
//   Prefix 任何异常一律 return true 回落原生执行。
// ============================================================================
using System;
using System.Reflection;
using HarmonyLib;
using LudeonTK;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G9140", "开发者音乐调试窗跳过布局事件", 3, HostGen.V17)]
    public static class G9140
    {
        public static ModuleState State;
        // 诊断探针：Slot=804（模块清单行号）；打点见 Prefix（Entered=入口 / Fallback=状态未启用放行原版 / Hit=生效跳过原方法体 / Miss=条件不满足走原版；异常路径不计）。
        private const int Slot = 804;
        public const string ContractId = "G9140.DevUI.Dialog_DevMusic.LayoutSkip.v1";
        public const string ContractDescription =
            "Assembly-CSharp::LudeonTK.Dialog_DevMusic::DoWindowContents(UnityEngine.Rect)@0x060001DC："
          + "仅在 EventType.Layout 事件跳过整个方法体（Layout 不产生像素、按钮不响应、无 GUILayout/BeginGroup 配对），"
          + "Repaint 与全部鼠标/键盘事件照常执行；未覆盖：handler 改写与静态标签缓存未实现"
          + "（handler 为栈上 ref struct，其 ToStringAndClear 结果即 PrintLabel 入参，复用 StringBuilder 消不掉该次分配；"
          + "静态标签为驻留字面量），该部分分配仍由原生路径产生，本模块不宣称消除；"
          + "不读不改实例状态，任何异常 return true 回落原生。";

        // 方法级锚：MethodDef token（全程序集唯一）。方法内单成分均过宽
        // （PrintLabel 16 处、handler 构造 1000 处、Concat 2760 处），故必须组合结构断言。
        private const int TargetMethodToken = 0x060001DC;
        private const int PrintLabelToken = 0x060001DD;
        private const int HandlerCtorToken = 0x0A000228;
        private const int HandlerEndToken = 0x0A00022B;
        // 不可由方法体推导的漂移指纹（实测）：失配即 fail-closed 不挂载。
        private const int ExpectedCodeSize = 1604;
        private const int ExpectedPrintLabelSites = 16;

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits;
        private static long layoutSkips;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Dialog_DevMusic), "DoWindowContents", new[] { typeof(Rect) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：① Install(Harmony) 手动 Patch（目标方法由反射在当前版本解析，不依赖目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9140).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Report()
        {
            return "G9140 hits=" + hits + " layoutSkips=" + layoutSkips + " fallbacks=" + guardedFallbacks;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9140 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9140 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(Dialog_DevMusic)) return "G9140 目标声明类型不符";
            if (targetMethod.IsStatic) return "G9140 目标为实例方法，极性不符";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G9140 目标签名异常（期望 void）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Rect)) return "G9140 形参异常（期望单个 Rect）";

            // 方法级 token 锚：全程序集 MethodDef 唯一命中本方法。
            if (mi.MetadataToken != TargetMethodToken)
                return "G9140 方法级 token 漂移：0x" + mi.MetadataToken.ToString("X8");

            MethodBody mb;
            try { mb = mi.GetMethodBody(); } catch (Exception e) { return "G9140 方法体不可读：" + e.GetType().Name; }
            if (mb == null) return "G9140 方法体为空";
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return "G9140 IL 为空";
            if (il.Length != ExpectedCodeSize) return "G9140 codeSize 漂移：" + il.Length;

            // 先对当前版本解析三个成分 token 的身份（名字+声明类型），再计数：不盲信历史常量。
            string why = CheckToken(mi.Module, PrintLabelToken, "LudeonTK.Dialog_DevMusic", "PrintLabel");
            if (why != null) return why;
            why = CheckToken(mi.Module, HandlerCtorToken, "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler", ".ctor");
            if (why != null) return why;
            why = CheckToken(mi.Module, HandlerEndToken, "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler", "ToStringAndClear");
            if (why != null) return why;

            // 自校准：handler 局部槽数由方法体现场数，不硬编码历史计数 9。
            int handlerLocals = 0;
            foreach (LocalVariableInfo lv in mb.LocalVariables)
                if (lv.LocalType != null && lv.LocalType.FullName == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler")
                    handlerLocals++;
            if (handlerLocals < 1) return "G9140 handler 局部槽异常：" + handlerLocals;

            int ctorSites = CountCallToken(il, HandlerCtorToken);
            int endSites = CountCallToken(il, HandlerEndToken);
            int labelSites = CountCallToken(il, PrintLabelToken);
            if (ctorSites != handlerLocals)
                return "G9140 handler 构造数与局部槽数不等 ctor=" + ctorSites + " locals=" + handlerLocals;
            if (endSites != ctorSites)
                return "G9140 ToStringAndClear 与构造数不等 end=" + endSites + " ctor=" + ctorSites;
            if (labelSites != ExpectedPrintLabelSites)
                return "G9140 PrintLabel 调用数漂移：" + labelSites;

            MethodInfo pre = typeof(G9140).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9140 Prefix 方法缺失";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 1 || pps[0].ParameterType != typeof(Dialog_DevMusic)) return "G9140 Prefix 签名异常";
            return null;
        }

        private static string CheckToken(Module mod, int token, string typeName, string methodName)
        {
            try
            {
                MethodBase mb = mod.ResolveMethod(token);
                if (mb == null) return "G9140 token 0x" + token.ToString("X8") + " 解析为空";
                if (mb.Name != methodName) return "G9140 token 归属漂移：期望 " + methodName + " 实得 " + mb.Name;
                if (mb.DeclaringType == null || mb.DeclaringType.FullName != typeName) return "G9140 token 声明类型漂移";
                return null;
            }
            catch (Exception e) { return "G9140 token 解析异常：" + e.GetType().Name; }
        }

        
        private static int CountCallToken(byte[] il, int token)
        {
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x28 && il[i] != 0x6F) continue;
                if (il[i + 1] == (byte)token && il[i + 2] == (byte)(token >> 8)
                    && il[i + 3] == (byte)(token >> 16) && il[i + 4] == (byte)(token >> 24)) n++;
            }
            return n;
        }

        private static bool Prefix(Dialog_DevMusic __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Event e = Event.current;
                if (e != null && e.type == EventType.Layout)
                {
                    layoutSkips++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                hits++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9140", e);
                guardedFallbacks++;
                return true;
            }
        }
    }
}
