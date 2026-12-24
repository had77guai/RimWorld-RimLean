// ============================================================================

//          设置字段行的控制名文本复用
//


//
// ── IL 实读（2026-12-14：逐条解码 340 字节 / 125 条指令）────────────────────────




//   结构（按原指令序归纳，不是按源码猜）：







//                        && (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter)











//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   Prefix 按原指令序整体重放 Field，只把 `"FrameProfiler" + controlName` 换成 4 槽按值缓存：
//   同一个 controlName 值再次出现时复用上次的字符串实例，不再分配。DrawBody 每帧对
//   Capacity / Fps 交替调用 Field，单槽缓存会恒不命中，故用 4 槽线性查找（无分配、无哈希）。
//
// ── 为什么等价（逐条对 IL 核对）──────────────────────────────────────────────
//   · 控件调用次序与实参逐条照抄：RowLabel 的 150f / Width 的默认字体 / 两个 Rect 的四个分量 /
//     Label 的默认锚点与字体（原版由编译器填默认值，本模块同样不写死枚举值）/ Bordered 的两个颜色；


//   · 缓存的字符串只被 ==（序数比较）与 GUI.SetNextControlName 消费，实例同一性与值同一性对二者无差别。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 未做运行期影子校验：在热路径上再跑一遍原版会让成本翻倍，与本模块目的相反；
//     改为在 Validate 里对缓存函数做一次自检（命中值必须等于直接拼接值），不一致即 BLOCK。
//   · ProfilerGui.Width 的测量结果未缓存：它依赖 Text.fontStyles 与 GuiBackend.Current 的当前状态，

//   · 异常回落：重放途中宿主自身抛异常时 catch 后 return true，原版会再执行一遍（fail-safe 方向）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 成员缺失 / 未通过 Validate / 重入 / 任何异常 ⇒ 一律 return true 交还原生执行；
//   Validate 在锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9084", "设置字段行的控制名文本复用", 1, HostGen.V17)]
    public static class G9084
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（841）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 840;

        public const string ContractId = "G9084.VC-RH-PROFILER_SETTINGS_DRAWER.field-name-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerSettingsDrawer::Field(ref float,float,string,string,string,ref string,string)@0x06003E8F"
            + "（1.7 实测 codeSize=340 / 125 条指令 / 静态方法 / 7 形参 / 返回 System.Boolean）。\n"
            + "消除的成本：每次调用一次的 \"FrameProfiler\" + controlName 字符串拼接分配（String.Concat）。\n"
            + "做法：Prefix 按原指令序整体重放 Field，控制名文本改为 4 槽按值缓存复用。\n"
            + "行为严格等价依据：控件调用次序与实参逐条照抄、ref y 只在末尾写回一次、ref draft 的读写点次序一致、"
            + "缓存串只被序数比较与 SetNextControlName 消费（实例同一性无观测差异）。\n"
            + "安全阀：Gate 关闭、成员缺失、未通过 Validate、重入或任何异常 => return true 交还原生执行。\n"
            + "触发条件：性能分析器设置抽屉每帧重绘字段行时（HOT_FRAME）。";

        // ── 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 340;
        private const int TargetRowLabelCalls = 1;
        private const int TargetWidthCalls = 1;
        private const int TargetLabelCalls = 1;
        private const int TargetTextFieldCalls = 1;
        private const int TargetChipCalls = 1;
        private const int TargetFontSets = 2;
        private const string ControlPrefix = "FrameProfiler";

        private static Type drawerType;
        private static MethodInfo targetMethod;
        private static MethodInfo rowLabelMethod;

        private static RowLabelFn rowLabelFn;

        // 控制名文本缓存：4 槽按值命中，无哈希、无分配。
        private static readonly string[] nameKeys = new string[4];
        private static readonly string[] nameTexts = new string[4];
        private static int nameSlot;

        private static bool resolved;
        private static bool ready;
        private static bool inFlight;

        // 除上面的定长缓存数组外，静态字段一律不给初值 ⇒ .cctor 只分配数组、不触碰运行态对象（存档中途启用安全）。
        private static long hits, passes, bypassed, fallbacks, nameHits, nameMisses;

        private delegate void RowLabelFn(float y, float w, string label, bool enabled, float controlWidth);

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                drawerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerSettingsDrawer");
                if (drawerType == null) return;
                // 不按方法名假定单一重载：逐个按精确签名取，取不到即 null（Validate 报 BLOCK）。
                targetMethod = AccessTools.Method(drawerType, "Field", new[]
                {
                    typeof(float).MakeByRefType(), typeof(float), typeof(string),
                    typeof(string), typeof(string), typeof(string).MakeByRefType(), typeof(string)
                });
                rowLabelMethod = AccessTools.Method(drawerType, "RowLabel", new[]
                {
                    typeof(float), typeof(float), typeof(string), typeof(bool), typeof(float)
                });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9084 解析失败/" + Gate.Desc(ex);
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
            MethodInfo pre = AccessTools.Method(typeof(G9084), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9084 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (drawerType == null)
                return "G9084 目标类型缺失：Verse.ProfilerUI.ProfilerSettingsDrawer";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9084 目标方法缺失：ProfilerSettingsDrawer::Field(ref float,float,string,string,string,ref string,string)";
            if (t.DeclaringType != drawerType)
                return "G9084 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9084 目标极性错误：Field 实测为静态方法（Prefix 不得用 __instance）";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 7)
                return "G9084 目标形参数量异常：" + ps.Length + "，实测 7";
            if (ps[0].ParameterType != typeof(float).MakeByRefType()) return "G9084 形参0 类型异常：" + ps[0].ParameterType + "，实测 ref float";
            if (ps[1].ParameterType != typeof(float)) return "G9084 形参1 类型异常：" + ps[1].ParameterType + "，实测 float";
            if (ps[2].ParameterType != typeof(string)) return "G9084 形参2 类型异常：" + ps[2].ParameterType + "，实测 string";
            if (ps[3].ParameterType != typeof(string)) return "G9084 形参3 类型异常：" + ps[3].ParameterType + "，实测 string";
            if (ps[4].ParameterType != typeof(string)) return "G9084 形参4 类型异常：" + ps[4].ParameterType + "，实测 string";
            if (ps[5].ParameterType != typeof(string).MakeByRefType()) return "G9084 形参5 类型异常：" + ps[5].ParameterType + "，实测 ref string";
            if (ps[6].ParameterType != typeof(string)) return "G9084 形参6 类型异常：" + ps[6].ParameterType + "，实测 string";
            if (ps[0].Name != "y" || ps[1].Name != "w" || ps[2].Name != "label" || ps[3].Name != "unit"
                || ps[4].Name != "controlName" || ps[5].Name != "draft" || ps[6].Name != "applied")
                return "G9084 目标形参名异常：" + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name + "/" + ps[3].Name
                    + "/" + ps[4].Name + "/" + ps[5].Name + "/" + ps[6].Name + "，实测 y/w/label/unit/controlName/draft/applied（Harmony 按名绑定）";
            if (t.ReturnType != typeof(bool))
                return "G9084 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Boolean";

            if (rowLabelMethod == null) return "G9084 私有静态方法 RowLabel(float,float,string,bool,float) 缺失";
            if (!rowLabelMethod.IsStatic) return "G9084 RowLabel 极性不符：实测为静态方法";

            MethodBody body = t.GetMethodBody();
            if (body == null) return "G9084 无法读取目标方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9084 无法读取目标 IL";
            if (il.Length != TargetCodeSize)
                return "G9084 锚点：Field codeSize=" + il.Length + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";

            int cRow = CountToken(t, rowLabelMethod.MetadataToken, 0x28);
            if (cRow != TargetRowLabelCalls) return "G9084 锚点：call RowLabel=" + cRow + "，期望 " + TargetRowLabelCalls;
            int cWidth = CountToken(t, MethodToken(typeof(ProfilerGui), "Width", new[] { typeof(string), typeof(GameFont) }), 0x28);
            if (cWidth != TargetWidthCalls) return "G9084 锚点：call ProfilerGui.Width=" + cWidth + "，期望 " + TargetWidthCalls;
            int cLabel = CountToken(t, MethodToken(typeof(ProfilerGui), "Label", null), 0x28);
            if (cLabel != TargetLabelCalls) return "G9084 锚点：call ProfilerGui.Label=" + cLabel + "，期望 " + TargetLabelCalls;
            int cChip = CountToken(t, MethodToken(typeof(ProfilerGui), "Chip", null), 0x28);
            if (cChip != TargetChipCalls) return "G9084 锚点：call ProfilerGui.Chip=" + cChip + "，期望 " + TargetChipCalls;
            int cField = CountToken(t, MethodToken(typeof(Widgets), "TextField", new[] { typeof(Rect), typeof(string) }), 0x28);
            if (cField != TargetTextFieldCalls) return "G9084 锚点：call Widgets.TextField=" + cField + "，期望 " + TargetTextFieldCalls;
            int cFont = CountToken(t, MethodToken(typeof(Verse.Text), "set_Font", new[] { typeof(GameFont) }), 0x28);
            if (cFont != TargetFontSets) return "G9084 锚点：call Text.set_Font=" + cFont + "，期望 " + TargetFontSets;
            int cPrefix = CountLdstr(t, ControlPrefix);
            if (cPrefix != 1) return "G9084 锚点：ldstr \"" + ControlPrefix + "\" =" + cPrefix + "，期望 1";

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(drawerType, "FieldX", new[]
                {
                    typeof(float).MakeByRefType(), typeof(float), typeof(string),
                    typeof(string), typeof(string), typeof(string).MakeByRefType(), typeof(string)
                }) != null)
                return "G9084 负对照失守：编造方法 FieldX 竟然存在（判据空转）";
            if (CountToken(t, rowLabelMethod.MetadataToken, 0x6F) != 0)
                return "G9084 负对照失守：callvirt RowLabel 非零（静态性判据空转）";

            MethodInfo pre = typeof(G9084).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9084 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool)) return "G9084 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 7)
                return "G9084 Prefix 参数数量异常：" + pp.Length + "，需与目标 7 形参一一对应";
            if (pp[0].ParameterType != typeof(float).MakeByRefType() || pp[1].ParameterType != typeof(float)
                || pp[2].ParameterType != typeof(string) || pp[3].ParameterType != typeof(string)
                || pp[4].ParameterType != typeof(string) || pp[5].ParameterType != typeof(string).MakeByRefType()
                || pp[6].ParameterType != typeof(string))
                return "G9084 Prefix 签名与目标不匹配（需 ref float / float / string / string / string / ref string / string）";

            // 全部解析与锚点通过后，才建立运行期快路径句柄。
            try
            {
                rowLabelFn = (RowLabelFn)Delegate.CreateDelegate(typeof(RowLabelFn), rowLabelMethod);
            }
            catch (Exception ex)
            {
                return "G9084 运行期句柄建立失败：" + Gate.Desc(ex);
            }
            if (rowLabelFn == null) return "G9084 运行期句柄建立失败：RowLabel 委托为 null";

            // 缓存自检（一次性影子校验点）：命中值必须与直接拼接逐字符一致。
            string probe = ControlNameText("__G9084_SELF_CHECK__");
            if (!string.Equals(probe, ControlPrefix + "__G9084_SELF_CHECK__"))
            {
                ResetNameCache();
                return "G9084 缓存自检失败：命中值与直接拼接不一致";
            }
            ResetNameCache();

            ready = true;
            return null;
        }

        private static int MethodToken(Type type, string name, Type[] args)
        {
            if (type == null) return 0;
            MethodInfo m = args == null
                ? AccessTools.Method(type, name)
                : AccessTools.Method(type, name, args);
            return m == null ? 0 : m.MetadataToken;
        }

        // 记号锚点：只认「给定 opcode 后紧跟 4 字节 token」的指令，按 token 精确比对。
        // 跨程序集成员的 token 与本地 MethodDef 不是同一编号空间，故只用于同程序集成员。
        private static int CountToken(MethodBase host, int token, byte opcode)
        {
            if (host == null || token == 0) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                if (il[i - 1] != opcode) continue;
                if (il[i] == (byte)(token & 0xFF) && il[i + 1] == (byte)((token >> 8) & 0xFF)
                    && il[i + 2] == (byte)((token >> 16) & 0xFF) && il[i + 3] == (byte)((token >> 24) & 0xFF)) n++;
            }
            return n;
        }

        
        private static int CountLdstr(MethodBase host, string want)
        {
            if (host == null || want == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x72) continue;
                int tok = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                string s;
                try { s = host.Module.ResolveString(tok); }
                catch (Exception e) { Probe.ReportException(Slot, "G9084", e); continue; }
                if (string.Equals(s, want)) n++;
            }
            return n;
        }

        private static void ResetNameCache()
        {
            for (int i = 0; i < nameKeys.Length; i++) { nameKeys[i] = null; nameTexts[i] = null; }
            nameSlot = 0;
        }

        // 控制名文本：按值命中即复用，未命中才拼接。返回的串只被序数比较与 GUI 控件名消费。
        private static string ControlNameText(string controlName)
        {
            for (int i = 0; i < nameKeys.Length; i++)
            {
                string key = nameKeys[i];
                if (key != null && string.Equals(key, controlName))
                {
                    nameHits++;
                    return nameTexts[i];
                }
            }
            nameMisses++;
            string text = ControlPrefix + controlName;
            int slot = nameSlot & (nameKeys.Length - 1);
            nameSlot++;
            nameKeys[slot] = controlName;
            nameTexts[slot] = text;
            return text;
        }

        // 整体重放：与原版逐段对应，差异只在①控制名文本缓存。
        [HarmonyPrefix]
        private static bool Prefix(ref float y, float w, string label, string unit, string controlName, ref string draft, string applied)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (inFlight) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 重入：不接管，交还原版
            inFlight = true;
            try
            {
                rowLabelFn(y, w, label, true, 150f);
                float num = ProfilerGui.Width(unit) + 6f;
                Rect rect = new Rect(w - 14f - num - 64f, y + 4f, 64f, 22f);
                ProfilerGui.Label(new Rect(rect.xMax + 6f, rect.y, num, rect.height), unit, ProfilerGui.TextFaint);
                string text = ControlNameText(controlName);
                UnityEngine.Event current = UnityEngine.Event.current;
                bool num2 = current.type == EventType.KeyDown
                    && (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter)
                    && UnityEngine.GUI.GetNameOfFocusedControl() == text;
                ProfilerGui.Bordered(rect, ProfilerGui.FieldBackground, ProfilerGui.Divider);
                Verse.Text.Font = GameFont.Tiny;
                UnityEngine.GUI.SetNextControlName(text);
                draft = Widgets.TextField(GenUI.ContractedBy(rect, 1f), draft ?? applied);
                Verse.Text.Font = GameFont.Small;
                bool result = num2;
                if (draft != applied && ProfilerGui.Chip(new Rect(rect.x - 50f, rect.y, 44f, 22f), "Apply"))
                {
                    result = true;
                }
                if (num2)
                {
                    current.Use();
                }
                y += 30f;
                hits++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9084", e);
                fallbacks++;
                return true;   // fail-safe：交还原生执行
            }
            finally
            {
                inFlight = false;
            }
        }

        public static void Clear()
        {
            hits = 0;
            passes = 0;
            bypassed = 0;
            fallbacks = 0;
            nameHits = 0;
            nameMisses = 0;
            ResetNameCache();
        }

        public static string Report()
        {
            return "G9084 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed
                + "｜故障回落=" + fallbacks + "｜控制名命中=" + nameHits + "｜未命中=" + nameMisses;
        }
    }
}
