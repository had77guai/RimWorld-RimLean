using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9142
    
    //       实例（mdStatic=False）/ protected override / 无参 / 返回 void
    
    
    //       即 Sliders:/Updating:/Normalized:/Invert: 前缀与 Enabled|Disabled 的拼接。
    
    //       （同栈形、同返回类型、不加任何 Label、不移动分支）。
    //   不做：handler 复用 StringBuilder（CoreLib IL 实测证明 ctor 只租数组、
    
    
    
    //       原生路径每次新建实例——若有 mod 以 ReferenceEquals 观察 Toggle 文本会看到身份差异。
    // =====================================================================
    [LeanModule("G9142", "开发者噪声窗口布尔标签复用", 2, HostGen.V17), HarmonyPatch]
    public static class G9142
    {
        public static ModuleState State;
        // 诊断探针：Slot=787（模块清单行号）；打点见本模块补丁与替身方法（Entered=入口 / Fallback=状态未启用放行原版 / Hit=生效 / Miss=条件不满足；异常路径不计）。
        private const int Slot = 787;

        public const string ContractId = "G9142.StageC.devnoise-label-cache.v1";
        public const string ContractDescription =
            "只覆盖 4 处 String::Concat 标签缓存：目标 Assembly-CSharp::LudeonTK.Dialog_DevNoiseBase::DoWindowListing@0x060001E3（实例、protected override、无参、返回 void）。"
            + "成本来源：方法体内 4 处 System.String::Concat(string,string) 为 Sliders:/Updating:/Normalized:/Invert: 前缀与 Enabled|Disabled 拼接新建字符串，开发者噪声窗口打开时每帧 OnGUI 多次执行；消除方式为原地替换为按 (前缀, 布尔态) 惰性缓存的静态字符串。"
            + "未覆盖：handler 改复用 StringBuilder 经 CoreLib IL 实测证伪（ctor 只从 ArrayPool 租数组、唯一分配是 ToStringAndClear 的 new string，替换后仍须生成同一字符串），Quality Mode 按钮分支 5 个 newobj 只在点击时发生，均不在本模块范围。"
            + "严格等价：每个组合文本逐字相同，Toggle(string,ref bool) 只消费文本绘制；唯被缓存组合复用同一 string 实例（引用身份与原生每帧新建不同，值等价）。"
            + "安全阀：State 关 / Gate 不许 / 句柄缺失 / 模式不匹配 / 任何异常 => 原样返回指令流（fail-open），行为等同原版。"
            + "生效条件：只在开发者噪声窗口打开时该方法被绘制；不改变噪声取值、随机数、控件顺序。";

        private static MethodInfo targetMethod;
        private static MethodInfo miConcat;
        private static int resolved;          // 0=未试 1=成功 2=失败
        private static int transpiledSites;
        private static long hits;
        private static long guardedFallbacks;

        // 4 组标签 x 2 个布尔态。只在 OnGUI 主线程惰性写；无锁但幂等（最坏重复算出同一个值）。
        private static string slidersOn;
        private static string slidersOff;
        private static string updatingOn;
        private static string updatingOff;
        private static string normalizedOn;
        private static string normalizedOff;
        private static string invertOn;
        private static string invertOff;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (targetMethod == null) return new MethodBase[0];
            return new MethodBase[] { targetMethod };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        // 安装形态：显式 Install 手动挂载目标方法（与同类模块同形）；
        // 类上 [HarmonyPatch] + [HarmonyTargetMethods] 仅作类处理器回落保留。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo transpiler = typeof(G9142).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (transpiler == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpiler));
        }

        private static void Resolve()
        {
            if (resolved != 0) return;
            try
            {
                Type t = AccessTools.TypeByName("LudeonTK.Dialog_DevNoiseBase");
                if (t != null) targetMethod = AccessTools.Method(t, "DoWindowListing", Type.EmptyTypes);
                miConcat = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string) });
                resolved = (targetMethod != null && miConcat != null) ? 1 : 2;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9142", e);
                resolved = 2;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9142 仅支持 RimWorld 1.7";
            if (resolved != 1 || targetMethod == null || miConcat == null) return "G9142 目标方法或成员缺失";
            if (targetMethod.IsStatic) return "G9142 目标方法是实例靶，禁止按静态靶绑定";
            if (targetMethod.GetParameters().Length != 0) return "G9142 目标方法应为无参";
            if (targetMethod.ReturnType != typeof(void)) return "G9142 目标方法应返回 void";
            if (targetMethod.DeclaringType == null || targetMethod.DeclaringType.FullName != "LudeonTK.Dialog_DevNoiseBase")
                return "G9142 声明类型不符";
            MethodInfo tr = typeof(G9142).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null) return "G9142 Transpiler 缺失";
            if (tr.ReturnType != typeof(IEnumerable<CodeInstruction>)) return "G9142 Transpiler 返回类型异常";
            ParameterInfo[] tp = tr.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9142 Transpiler 形参不是 IEnumerable<CodeInstruction>";
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null) return "G9142 目标方法没有方法体";
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return "G9142 目标方法 IL 为空";
                int handlerLocals = 0;
                foreach (LocalVariableInfo lv in body.LocalVariables)
                    if (lv.LocalType.FullName == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler") handlerLocals++;
                if (handlerLocals == 0) return "G9142 方法体里没有内插字符串 handler 局部（宿主已漂移）";
                int finallys = 0;
                foreach (ExceptionHandlingClause eh in body.ExceptionHandlingClauses)
                    if (eh.Flags == ExceptionHandlingClauseOptions.Finally) finallys++;
                if (finallys == 0) return "G9142 方法体里没有 finally 异常区（宿主已漂移）";
            }
            catch (Exception e)
            {
                return "G9142 方法体结构读取失败：" + e.GetType().Name;
            }
            return null;
        }

        
        private static string CachedConcat(string a, string b)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                bool on = string.Equals(b, "Enabled", StringComparison.Ordinal);
                bool off = string.Equals(b, "Disabled", StringComparison.Ordinal);
                if (on || off)
                {
                    if (a == "Sliders: ")
                    {
                        if (on) { hits++; if (meter) ModuleProbe.Hit(Slot); if (slidersOn == null) slidersOn = a + b; return slidersOn; }
                        hits++; if (meter) ModuleProbe.Hit(Slot); if (slidersOff == null) slidersOff = a + b; return slidersOff;
                    }
                    if (a == "Updating: ")
                    {
                        if (on) { hits++; if (meter) ModuleProbe.Hit(Slot); if (updatingOn == null) updatingOn = a + b; return updatingOn; }
                        hits++; if (meter) ModuleProbe.Hit(Slot); if (updatingOff == null) updatingOff = a + b; return updatingOff;
                    }
                    if (a == "Normalized: ")
                    {
                        if (on) { hits++; if (meter) ModuleProbe.Hit(Slot); if (normalizedOn == null) normalizedOn = a + b; return normalizedOn; }
                        hits++; if (meter) ModuleProbe.Hit(Slot); if (normalizedOff == null) normalizedOff = a + b; return normalizedOff;
                    }
                    if (a == "Invert: ")
                    {
                        if (on) { hits++; if (meter) ModuleProbe.Hit(Slot); if (invertOn == null) invertOn = a + b; return invertOn; }
                        hits++; if (meter) ModuleProbe.Hit(Slot); if (invertOff == null) invertOff = a + b; return invertOff;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9142", e);
                guardedFallbacks++;
            }
            return string.Concat(a, b);
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                List<CodeInstruction> input = new List<CodeInstruction>(instructions);
                if (State == null || !Gate.CanUse(State)) return input;
                Resolve();
                if (resolved != 1) return input;
                MethodInfo replacement = typeof(G9142).GetMethod("CachedConcat",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new Type[] { typeof(string), typeof(string) }, null);
                if (replacement == null) return input;

                // 自校准：Concat 调用数必须等于已知前缀字面量的出现数且 > 0，否则原样返回（安全 NOP）。
                // 这样加窄的原因：单独按 MethodInfo 替换全部 Concat 过宽，宿主新增任意 Concat
                // 或标签改非字面量时计数必不等而自动放行原生，不会误伤无关拼接。
                int nConcat = 0;
                int nPrefix = 0;
                foreach (CodeInstruction ins in input)
                {
                    if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodInfo mi && IsTwoArgStringConcat(mi))
                        nConcat++;
                    else if (ins.opcode == OpCodes.Ldstr && ins.operand is string s && IsKnownPrefix(s))
                        nPrefix++;
                }
                if (nConcat == 0 || nConcat != nPrefix) return input;

                List<CodeInstruction> output = new List<CodeInstruction>(input.Count);
                int replaced = 0;
                foreach (CodeInstruction ins in input)
                {
                    if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodInfo mi2 && IsTwoArgStringConcat(mi2))
                    {
                        
                        // 新建指令必须搬走原 labels/blocks，否则 Harmony 发射期找不到标签目标而抛
                        // Patching exception（与同类模块的通过写法一致）。
                        CodeInstruction rep = new CodeInstruction(OpCodes.Call, replacement);
                        if (ins.labels != null) rep.labels.AddRange(ins.labels);
                        if (ins.blocks != null) rep.blocks.AddRange(ins.blocks);
                        output.Add(rep);
                        replaced++;
                        continue;
                    }
                    output.Add(ins);
                }
                if (replaced != nConcat) return input;
                transpiledSites = replaced;
                return output;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return instructions;
            }
        }

        private static bool IsTwoArgStringConcat(MethodInfo mi)
        {
            if (mi == null || mi.Name != "Concat") return false;
            if (mi.DeclaringType != typeof(string)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(string);
        }

        private static bool IsKnownPrefix(string s)
        {
            return s == "Sliders: " || s == "Updating: " || s == "Normalized: " || s == "Invert: ";
        }

        public static string Report()
        {
            return "G9142 sites=" + transpiledSites + " hits=" + hits + " fallbacks=" + guardedFallbacks + " resolved=" + resolved;
        }
    }
}
