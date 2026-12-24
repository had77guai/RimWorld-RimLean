using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9096", "曲线悬停点绘制：鼠标不在绘制区时在方法体前直接跳过，省掉重复守卫与整帧方法进入开销", 1, HostGen.V17), HarmonyPatch]
    public static class G9096
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(579)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 578;

        public const string ContractId = "G9096.VC-RH-SIMPLE_CURVE_DRAWER_GUI.hover-guard-prefix.v1";

        public const string ContractDescription =
            "补丁目标（当前版本实读）：Assembly-CSharp::Verse.SimpleCurveDrawer::DrawCurveMousePoint" +
            "(System.Collections.Generic.List`1<Verse.SimpleCurveDrawInfo>,UnityEngine.Rect,UnityEngine.Rect,string)@0x060035FB，\n" +
            "静态方法，546 B / 181 条指令 / back 边 1 处。\n" +
            "消除的成本路径：原生方法体最前面是两段「守卫为假就 ret」的早退——\n" +
            "  · IL-IL：curves 为空 ⇒ get_Count 后 ret；\n" +
            "  · IL-IL：Mouse.IsOver(screenRect) 为假 ⇒ ret。\n" +
            "命中早退时原生仍要走完「方法进入 → 守卫求值 → 返回」；本模块的 Prefix 在补丁层做同样判定，\n" +
            "命中即 return false 跳过整个方法体，省掉的是方法进入/返回开销与那一次重复的守卫求值。\n" +
            "严格等价性支点（Validate 逐条断言，不是注释承诺）\n" +
            "  · 结构锚点：IL 前 18 字节逐字节核对为 ldarg.0 / callvirt get_Count / brtrue.s +1 / ret /\n" +
            "    ldarg.1 / call Mouse.IsOver / brtrue.s +1 / ret，两个分支偏移都恰为 +1\n" +
            "    （即「守卫为真 ⇒ 落到 ret 的下一句」）⇒ 跳过与方法体内早退的可观测行为相同；\n" +
            "  · 两个守卫都是纯读：get_Count 只读列表计数；Mouse.IsOver 只读 Event.current.mousePosition 与输入拦截态，无副作用；\n" +
            "  · curves 为 null 时本模块不跳过、交还原生执行，保留原生在 get_Count 上抛空引用的语义；\n" +
            "  · Mouse.IsOver 当前版本实读为 rect.Contains(mousePosition) && !IsInputBlockedNow，\n" +
            "    本模块直接调用同一个 Mouse.IsOver，不自行展开它的语义。\n" +
            "如实登记的未消除面（部分覆盖）：线性扫描本体（逐曲线 ScreenToCurveCoords / SimpleCurve.Evaluate /\n" +
            "CurveToScreenCoordsInsideScreenRect）、悬停文本构造与 Widgets.Label 全部未消除——\n" +
            "它们只能改方法体本身（Transpiler 面），不在本 Prefix 的权限内。\n" +
            "安全阀：Validate 任一锚点不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "Prefix 内任何异常 ⇒ return true 放行原生执行并计 fallbacks。\n" +
            "补丁目标：一个（Targets 如实返回）。";

        // ── 当前版本实读指纹（宿主升版即 BLOCK，不静默漂移）────────────────────────
        private const int HostCodeSize = 546;

        private static MethodInfo targetMethod;
        private static bool resolved;

        // ── 运行读数（OnGUI 主线程，无锁）────────────────────────────────────
        private static long hits;
        private static long passed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(SimpleCurveDrawer), "DrawCurveMousePoint",
                    new[] { typeof(List<SimpleCurveDrawInfo>), typeof(Rect), typeof(Rect), typeof(string) });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9096 目标解析异常/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s)
        {
            State = s;
            if (s != null) s.Clear = Clear;
        }

        public static void Clear()
        {
            hits = 0;
            passed = 0;
            fallbacks = 0;
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9096 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9096 目标方法 Verse.SimpleCurveDrawer::DrawCurveMousePoint 未解析到";

            // 极性：本模块按静态靶绑定 curves/screenRect，实例靶必须改 __instance。
            if (!targetMethod.IsStatic)
                return "G9096 目标方法不是静态方法（极性不符，Prefix 形参绑定会错位）";

            Type[] wantTypes = { typeof(List<SimpleCurveDrawInfo>), typeof(Rect), typeof(Rect), typeof(string) };
            string[] wantNames = { "curves", "screenRect", "viewRect", "labelX" };
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != wantTypes.Length)
                return "G9096 目标方法形参个数=" + hp.Length + "，要求 " + wantTypes.Length;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i].ParameterType != wantTypes[i])
                    return "G9096 第 " + (i + 1) + " 形参类型=" + hp[i].ParameterType + "，要求 " + wantTypes[i];
                if (hp[i].Name != wantNames[i])
                    return "G9096 第 " + (i + 1) + " 形参名=" + hp[i].Name + "，要求 " + wantNames[i]
                         + "（补丁按名绑定，名字不符会静默挂不上）";
            }

            // Prefix 自身签名/形参名机械闸：与宿主逐字对齐，防「名字不符 ⇒ 静默 skips」。
            MethodInfo mp = typeof(G9096).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mp == null)
                return "G9096 Prefix 方法缺失";
            ParameterInfo[] pp = mp.GetParameters();
            if (pp.Length != 2
                || pp[0].ParameterType != wantTypes[0] || pp[0].Name != "curves"
                || pp[1].ParameterType != typeof(Rect) || pp[1].Name != "screenRect")
                return "G9096 Prefix 形参必须为 (List<SimpleCurveDrawInfo> curves, Rect screenRect)";

            // IL 锚点 1：codeSize 由框架自己的归一化读取给出。
            int codeSize;
            string normSha16, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out err))
                return "G9096 目标方法 IL 读取失败：" + err;
            if (codeSize != HostCodeSize)
                return "G9096 目标方法 codeSize=" + codeSize + "，要求 " + HostCodeSize;

            MethodBody mb = targetMethod.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            if (il == null)
                return "G9096 目标方法无 IL 字节流";

            // IL 锚点 2：两处早退守卫必须原样在位（本 Prefix 跳过方法体的等价性支点）。
            return CheckGuardShape(il);
        }

        
        private static string Hex(byte[] il, int count, int start = 0)
        {
            if (il == null || start < 0 || start > il.Length) return "";
            int end = Math.Min(il.Length, start + count);
            char[] digits = "0123456789abcdef".ToCharArray();
            char[] buf = new char[(end - start) * 3];
            int w = 0;
            for (int i = start; i < end; i++)
            {
                if (w > 0) buf[w++] = (char)32;
                buf[w++] = digits[il[i] >> 4];
                buf[w++] = digits[il[i] & 0xF];
            }
            return new string(buf, 0, w);
        }

        
        
        
        
        //
        
        
        //   当前版本实测：IL 前 18 字节 = 02 6f 92 1c 00 0a 2d 01 2a 03 28 b0 32 00 06 2d 01 2a，
        
        
        
        private static string CheckGuardShape(byte[] il)
        {
            const int Need = 24;
            if (il.Length < Need)
                return "G9096 目标方法 IL 长度=" + il.Length + "，不足以核对早退守卫形态";
            byte ldarg0 = (byte)OpCodes.Ldarg_0.Value;
            byte ldarg1 = (byte)OpCodes.Ldarg_1.Value;
            byte callvirt = (byte)OpCodes.Callvirt.Value;
            byte call = (byte)OpCodes.Call.Value;
            byte brtrueS = (byte)OpCodes.Brtrue_S.Value;
            byte ret = (byte)OpCodes.Ret.Value;
            if (il[0] != ldarg0 || il[1] != callvirt || il[6] != brtrueS || il[7] != 0x01 || il[8] != ret)
                return "G9096 第一段早退守卫形态已变（期望 ldarg.0/callvirt/brtrue.s +1/ret），当前版本实测 " + Hex(il, 9);
            if (il[9] != ldarg1 || il[10] != call || il[15] != brtrueS || il[16] != 0x01 || il[17] != ret)
                return "G9096 第二段早退守卫形态已变（期望 ldarg.1/call/brtrue.s +1/ret），当前版本实测 " + Hex(il, 9, 9);
            if (il[18] != ldarg1 || il[19] != call)
                return "G9096 早退之后不是 ldarg.1 + call（期望紧接 Widgets.BeginGroup），当前版本实测 " + Hex(il, 6, 18);

            if (!IsListCountGetter(il, 2))
                return "G9096 第一段守卫调用的不是 List<SimpleCurveDrawInfo>::get_Count（当前版本实测 " + RenderMember(il, 2) + "）";
            if (!IsNamedCall(il, 11, typeof(Mouse), "IsOver"))
                return "G9096 第二段守卫调用的不是 Mouse::IsOver（当前版本实测 " + RenderMember(il, 11) + "）";
            if (!IsNamedCall(il, 20, typeof(Widgets), "BeginGroup"))
                return "G9096 早退之后调用的不是 Widgets::BeginGroup（当前版本实测 " + RenderMember(il, 20) + "）";
            return null;
        }

        // 按解析后的 token 真目标判定，不按方法名字面认领：
        // 泛型实例化类型的 FullName 形如 List`1[[Verse.SimpleCurveDrawInfo, Assembly-CSharp, ...]]，
        // 字面 EndsWith("List`1::get_Count") 永不成立（`1 后面紧跟的是 [[ 而不是 ::）。
        // 判据：被调者声明类型是具体实例化
        //   List<Verse.SimpleCurveDrawInfo>；用 ResolveMethod 后比较声明类型的泛型定义与类型实参。
        private static bool IsListCountGetter(byte[] il, int at)
        {
            try
            {
                if (at + 4 > il.Length) return false;
                MethodBase mb = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, at), null, null);
                if (mb == null || mb.Name != "get_Count") return false;
                Type dt = mb.DeclaringType;
                if (dt == null || !dt.IsGenericType) return false;
                if (dt.GetGenericTypeDefinition() != typeof(List<>)) return false;
                Type[] ga = dt.GetGenericArguments();
                return ga.Length == 1 && ga[0] == typeof(SimpleCurveDrawInfo);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9096", e); return false; }
        }

        private static bool IsNamedCall(byte[] il, int at, Type declType, string name)
        {
            try
            {
                if (at + 4 > il.Length) return false;
                MethodBase mb = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, at), null, null);
                return mb != null && mb.Name == name && mb.DeclaringType == declType;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9096", e); return false; }
        }

        // token → 「声明类型全名::成员名」。⛔ 不用 MetadataToken 数值比对：
        // 定义侧是 MethodDef、引用侧常是 MemberRef，两者编号空间不同、数值永不相等。
        private static string RenderMember(byte[] il, int at)
        {
            try
            {
                if (at + 4 > il.Length) return "";
                int token = BitConverter.ToInt32(il, at);
                MemberInfo mi = targetMethod.Module.ResolveMember(token, null, null);
                if (mi == null) return "";
                string dt = mi.DeclaringType == null ? "" : mi.DeclaringType.FullName;
                if (dt == null) dt = "";
                return dt + "::" + mi.Name;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9096", e); return ""; }
        }

        // ── 主逻辑：命中两段早退即跳过方法体；任何异常交还原生执行 ──────────────
        [HarmonyPrefix]
        private static bool Prefix(List<SimpleCurveDrawInfo> curves, Rect screenRect)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // curves 为 null 不跳过：原生会在 get_Count 上抛空引用，跳过就吞掉了该异常。
                if (curves == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (curves.Count == 0)
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (!Mouse.IsOver(screenRect))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                passed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9096", e);
                fallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            return "G9096 hits=" + hits + " passed=" + passed + " fallbacks=" + fallbacks;
        }
    }
}
