// ============================================================================
// G9317 · 着色器顶点输入布局解析：快乐路径免去逐 Group 临时串与错误串构建
//   S1_P133（Tier_S1_Fast）· 原批 Batch_10 [158/170] · 频率 ON_DEMAND


//



//     被调者（当前版本逐条解析）：StripBlockComments x1｜ShaderVertexInputRegex x1｜Matches x1｜
//       get_Groups x7｜get_Item x7｜get_Value x7｜AddInstanceInputSlot x1｜TryReadDefault x1｜
//       Int32::Parse x1｜CultureInfo::get_InvariantCulture x1｜ConfigErrors x1｜ToArray x2｜
//       LogError x6｜DefaultInterpolatedStringHandler::{AppendLiteral x16, AppendFormatted x11,
//       ToStringAndClear x5}｜List::Add x1
//     控制流（逐条读出，本模块即照此重建）：

//       slots / instanceSlots / hasErrors 三个局部初始化；












//           slots.Add(new ShaderVertexInputSlot { location = int.Parse(location, Invariant),







//
// ---- 做法（只覆盖可证等价的快乐路径）----------------------------------------
//   Prefix 用宿主自己的 StripBlockComments / ShaderVertexInputRegex / Enum.TryParse /
//   TryReadDefault / ToVertexDefaultValue / GetVertexSemanticDefaultValue 重建同一条快乐路径：

//   TryReadDefault 的上下文串里用一次，错误分支一律不做、直接交还原版。
//   只有整条输入都走完且 ConfigErrors() 为空、hasErrors 仍为 false 时才写 __result 并短路；
//   任何一步不符（instance 分支、语义解析失败、presence 非法、required 且带 @default、
//   TryReadDefault 置错误位、ConfigErrors 非空）立刻 return true 交还原版，
//   由原版生成完全相同的布局与日志。
//


//   System.Text.RegularExpressions.dll：ValueMatch 只有 _index/_length 与 get_Index/get_Length，
//   不暴露任何 Group ⇒ 用它取不到 name/kind/semantic/presence/type/tail/location 七个命名组，
//   无法等价重建，故保留 Matches 走查；省下的是逐组临时串与错误串构建。

//   本模块只允许改 ExtractVertexInputLayout，故这里照旧调用宿主原方法，语义逐字不变。
//
// ---- 安全阀 ---------------------------------------------------------------
//   State 不可用 / 任一反射成员缺失 / source 为 null / 重载歧义 / 补丁体自身抛异常
//   => 一律 return true 回落原生执行，并计入「放行 / 故障回落」。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9317", "着色器顶点输入布局解析：免去逐组临时字符串", 1, HostGen.V17)]
    public static class G9317
    {
        public static ModuleState State;
        private const int Slot = 628;

        public const string ContractId =
            "G9317.VC-W4-SHADER_METADATA_REGEX_PARSING.vertex-input-layout-happy-path.v1";

        public const string ContractDescription =
            "承载  ExactKey: Waylith::Waylith.Rendering.ShaderMetadataParser::ExtractVertexInputLayout(string,string)@0x06000F11"
            + "（当前版本实读：静态 / 1024 字节 / 330 条指令 / maxstack 7）。"
            + "消除的成本：每个 @vertex 匹配都要为 kind/presence 各复制一份临时串，并沿途构建错误串。"
            + "做法：Harmony Prefix 用宿主自己的 StripBlockComments / ShaderVertexInputRegex / Enum.TryParse /"
            + " TryReadDefault / ToVertexDefaultValue / GetVertexSemanticDefaultValue 重建同一条快乐路径，"
            + "kind 与 presence 改在 Group.ValueSpan 上比较，零临时串。"
            + "行为严格等价依据：只在 hasErrors 仍为 false、ConfigErrors 为空时短路，返回的布局由宿主自己的"
            + " 构造器与默认值换算生成；任何非常规分支（instance、语义非法、presence 非法、required 带 @default、"
            + " 错误位被置起、配置校验有错）立即交还原版，由原版给出与原行为完全相同的布局与日志。"
            + "安全阀：反射成员缺失或 State 不可用或任何异常 => 原样放行。"
            + "触发条件：每次加载着色器源、解析其顶点输入声明时。";

        // ── 当前版本实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转阻断）──
        private const int TargetCodeSize = 1024;
        private const int TargetInsns = 330;
        private const int TargetStripCalls = 1;
        private const int TargetRegexCalls = 1;
        private const int TargetMatchesCalls = 1;
        private const int TargetGroupsCalls = 7;
        private const int TargetValueCalls = 7;
        private const int TargetItemCalls = 7;
        private const int TargetInstanceSlotCalls = 1;
        private const int TargetTryReadDefaultCalls = 1;
        private const int TargetConfigErrorsCalls = 1;
        private const int TargetToArrayCalls = 2;
        private const int TargetLogErrorCalls = 6;
        private const int TargetAddCalls = 1;
        private const int TargetParseCalls = 1;
        private const int TargetInvariantCultureCalls = 1;

        private static Type parserType;
        private static MethodInfo targetMethod;
        private static MethodInfo stripMethod;
        private static MethodInfo regexMethod;
        private static MethodInfo tryReadDefaultMethod;
        private static MethodInfo toVertexDefaultMethod;
        private static MethodInfo getSemanticDefaultMethod;
        private static MethodInfo configErrorsMethod;
        private static ConstructorInfo layoutCtor;
        private static Type slotType;
        private static Type instSlotType;
        private static Type semanticType;
        private static Type vec4Type;
        private static FieldInfo slotLocation;
        private static FieldInfo slotSemantic;
        private static FieldInfo slotRequired;
        private static FieldInfo slotDefaultValue;
        private static ParameterInfo[] tryReadDefaultParams;
        private static bool resolved;

        private static long hits;
        private static long passthru;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在调用路径上重试反射
            try
            {
                parserType = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
                if (parserType == null) return;

                targetMethod = FindTarget(parserType);
                if (targetMethod == null) return;

                stripMethod = FindUnique(parserType, "StripBlockComments", 1, new Type[] { typeof(string) });

                regexMethod = FindUnique(parserType, "ShaderVertexInputRegex", 0, new Type[0]);

                // TryReadDefault 的形参类型逐个从当前版本签名取，不手抄。
                tryReadDefaultMethod = FindTryReadDefault(parserType);
                if (tryReadDefaultMethod != null) tryReadDefaultParams = tryReadDefaultMethod.GetParameters();

                toVertexDefaultMethod = FindUnique(parserType, "ToVertexDefaultValue", 1, new Type[] { null });
                getSemanticDefaultMethod = FindUnique(parserType, "GetVertexSemanticDefaultValue", 1, new Type[] { null });

                Type layoutType = targetMethod.ReturnType;
                if (layoutType == null) return;
                configErrorsMethod = FindUnique(layoutType, "ConfigErrors", 0, new Type[0]);
                layoutCtor = FindLayoutCtor(layoutType);
                if (layoutCtor == null) return;

                ParameterInfo[] cp = layoutCtor.GetParameters();
                if (cp.Length == 3)
                {
                    slotType = cp[0].ParameterType.GetElementType();
                    instSlotType = cp[1].ParameterType.GetElementType();
                }
                if (slotType == null) return;

                slotLocation = AccessTools.Field(slotType, "location");
                slotSemantic = AccessTools.Field(slotType, "semantic");
                slotRequired = AccessTools.Field(slotType, "required");
                slotDefaultValue = AccessTools.Field(slotType, "defaultValue");
                if (slotSemantic != null) semanticType = slotSemantic.FieldType;

                
                
                if (tryReadDefaultParams != null && tryReadDefaultParams.Length > 5)
                {
                    Type byRef = tryReadDefaultParams[5].ParameterType;
                    if (byRef != null && byRef.IsByRef) vec4Type = byRef.GetElementType();
                }
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9317 解析失败/" + Gate.Desc(ex);
            }
        }

        // 方法名相同不等于唯一：逐个核形参签名与 STATIC 极性，重载歧义一律不认。
        private static MethodInfo FindTarget(Type t)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m.Name != "ExtractVertexInputLayout") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 2) continue;
                if (p[0].ParameterType != typeof(string) || p[1].ParameterType != typeof(string)) continue;
                if (m.ReturnType == null || m.ReturnType.FullName != "Waylith.Rendering.ShaderVertexInputLayout") continue;
                if (!m.IsStatic) continue;
                if (found != null) return null; // 重载歧义：不猜
                found = m;
            }
            return found;
        }

        private static MethodInfo FindTryReadDefault(Type t)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m.Name != "TryReadDefault") continue;
                ParameterInfo[] p = m.GetParameters();
                
                if (p.Length != 7) continue;
                if (p[0].ParameterType != typeof(string)) continue;
                if (p[1].ParameterType != typeof(string)) continue;
                if (p[2].ParameterType != typeof(string)) continue;
                if (p[3].ParameterType != typeof(string)) continue;
                if (p[4].ParameterType != typeof(bool).MakeByRefType()) continue;
                if (p[5].ParameterType != typeof(float[]).MakeByRefType()) continue;
                if (p[6].ParameterType != typeof(string)) continue;
                if (found != null) return null;
                found = m;
            }
            return found;
        }

        private static ConstructorInfo FindLayoutCtor(Type layoutType)
        {
            ConstructorInfo[] all = layoutType.GetConstructors(BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic);
            ConstructorInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                ParameterInfo[] p = all[i].GetParameters();
                if (p.Length != 3) continue;
                if (!p[0].ParameterType.IsArray) continue;
                if (!p[1].ParameterType.IsArray) continue;
                if (p[2].ParameterType != typeof(bool)) continue;
                if (found != null) return null;
                found = all[i];
            }
            return found;
        }

        private static MethodInfo FindUnique(Type t, string name, int argc, Type[] argTypes)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m.Name != name) continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != argc) continue;
                bool ok = true;
                for (int j = 0; j < argc; j++)
                {
                    if (argTypes[j] == null) continue;
                    if (p[j].ParameterType != argTypes[j]) { ok = false; break; }
                }
                if (!ok) continue;
                if (found != null) return null;
                found = m;
            }
            return found;
        }

        private static bool Ready()
        {
            return targetMethod != null && stripMethod != null && regexMethod != null
                && tryReadDefaultMethod != null && toVertexDefaultMethod != null
                && getSemanticDefaultMethod != null && configErrorsMethod != null && layoutCtor != null
                && slotType != null && instSlotType != null && semanticType != null && vec4Type != null
                && slotLocation != null && slotSemantic != null && slotRequired != null && slotDefaultValue != null
                && tryReadDefaultParams != null && tryReadDefaultParams.Length == 7;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 本模块不带 [HarmonyPatch] 类级目标，必须自己给出安装入口（Core 安装序第一条）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9317), "Prefix",
                new Type[] { typeof(string), typeof(string),
                    typeof(Waylith.Rendering.ShaderVertexInputLayout).MakeByRefType() });
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        // 形参名必须与宿主逐字一致（source / shaderName）：补丁框架对普通形参只按名字绑定。
        private static bool Prefix(string source, string shaderName,
            ref Waylith.Rendering.ShaderVertexInputLayout __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (!Ready()) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (source == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                string stripped = (string)stripMethod.Invoke(null, new object[] { source });
                if (stripped == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Regex re = (Regex)regexMethod.Invoke(null, null);
                if (re == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                List<object> built = new List<object>();
                foreach (Match m in re.Matches(stripped))
                {
                    GroupCollection g = m.Groups;

                    // kind 只在 span 上比较：instance 分支与非 vertex 的错误分支都交还原版。
                    if (!SpanEquals(g, "kind", "vertex")) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                    string semanticText = g["semantic"].Value;
                    object semantic;
                    if (!Enum.TryParse(semanticType, semanticText, false, out semantic)) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (semantic == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                    bool required;
                    if (SpanEquals(g, "presence", "required")) required = true;
                    else if (SpanEquals(g, "presence", "optional")) required = false;
                    else { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                    
                    //   Groups["type"].Value, Groups["tail"].Value, ref hasErrors, ref components, "vec4"。
                    object[] args = new object[7];
                    args[0] = shaderName;
                    args[1] = string.Concat("vertex input '", g["name"].Value, "'");
                    args[2] = g["type"].Value;
                    args[3] = g["tail"].Value;
                    args[4] = false;
                    args[5] = vec4Type.IsArray
                        ? Array.CreateInstance(vec4Type.GetElementType(), 0)
                        : (vec4Type.IsValueType ? Activator.CreateInstance(vec4Type) : null);
                    args[6] = "vec4";

                    object hasDefaultObj = tryReadDefaultMethod.Invoke(null, args);
                    if (!(hasDefaultObj is bool)) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    bool hasDefault = (bool)hasDefaultObj;
                    if (args[4] is bool && (bool)args[4]) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; } // 原版会置错误位
                    if (required && hasDefault) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                    object slot = Activator.CreateInstance(slotType);
                    slotLocation.SetValue(slot, int.Parse(g["location"].Value, CultureInfo.InvariantCulture));
                    slotSemantic.SetValue(slot, semantic);
                    slotRequired.SetValue(slot, required);
                    slotDefaultValue.SetValue(slot, hasDefault
                        ? toVertexDefaultMethod.Invoke(null, new object[] { args[5] })
                        : getSemanticDefaultMethod.Invoke(null, new object[] { semantic }));
                    built.Add(slot);
                }

                Array slotArray = Array.CreateInstance(slotType, built.Count);
                for (int i = 0; i < built.Count; i++) slotArray.SetValue(built[i], i);
                Array instArray = Array.CreateInstance(instSlotType, 0);

                object layout = layoutCtor.Invoke(new object[] { slotArray, instArray, false });
                if (layout == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                IEnumerable errs = configErrorsMethod.Invoke(layout, null) as IEnumerable;
                if (errs != null)
                {
                    foreach (object e in errs)
                    {
                        if (e != null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    }
                }

                __result = (Waylith.Rendering.ShaderVertexInputLayout)layout;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9317", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        
        private static bool SpanEquals(GroupCollection g, string groupName, string want)
        {
            return g[groupName].ValueSpan.SequenceEqual(want.AsSpan());
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9317 仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (parserType == null)
                return "G9317 目标类型缺失：Waylith.Rendering.ShaderMetadataParser";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9317 目标方法缺失或重载歧义：ExtractVertexInputLayout(string,string)";
            if (t.DeclaringType != parserType)
                return "G9317 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9317 目标极性错误：当前版本实读为静态方法（mdStatic=True）";
            if (t.ReturnType == null || t.ReturnType.FullName != "Waylith.Rendering.ShaderVertexInputLayout")
                return "G9317 目标返回类型异常：" + (t.ReturnType == null ? "(null)" : t.ReturnType.FullName);

            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2)
                return "G9317 目标形参数=" + ps.Length + "，当前版本实读 2";
            if (ps[0].ParameterType != typeof(string) || ps[0].Name != "source")
                return "G9317 形参0 异常：要求 string source（当前版本 " + ps[0].ParameterType + " " + ps[0].Name + "）";
            if (ps[1].ParameterType != typeof(string) || ps[1].Name != "shaderName")
                return "G9317 形参1 异常：要求 string shaderName（补丁按名字绑定，不符即静默不挂）";

            // ── 反射成员与极性 ───────────────────────────────────────────────
            if (stripMethod == null || !stripMethod.IsStatic || stripMethod.ReturnType != typeof(string))
                return "G9317 锚点：StripBlockComments(string) 缺失或形态异常";
            if (regexMethod == null || !regexMethod.IsStatic || regexMethod.ReturnType != typeof(Regex))
                return "G9317 锚点：ShaderVertexInputRegex() 缺失或返回类型非 Regex";
            if (tryReadDefaultMethod == null || !tryReadDefaultMethod.IsStatic)
                return "G9317 锚点：TryReadDefault 七参形态缺失（当前版本实读 string,string,string,string,ref bool,ref float[],string）";
            if (tryReadDefaultParams == null || tryReadDefaultParams.Length != 7)
                return "G9317 锚点：TryReadDefault 形参数=" + (tryReadDefaultParams == null ? -1 : tryReadDefaultParams.Length) + "，当前版本实读 7";
            if (tryReadDefaultParams[3].ParameterType != typeof(string))
                return "G9317 锚点：TryReadDefault 第四参不是 string";
            if (tryReadDefaultParams[4].ParameterType != typeof(bool).MakeByRefType())
                return "G9317 锚点：TryReadDefault 第五参不是 ref bool";
            if (tryReadDefaultParams[5].ParameterType != typeof(float[]).MakeByRefType())
                return "G9317 锚点：TryReadDefault 第六参不是 ref float[]";
            if (toVertexDefaultMethod == null || !toVertexDefaultMethod.IsStatic)
                return "G9317 锚点：ToVertexDefaultValue 缺失或非静态";
            if (getSemanticDefaultMethod == null || !getSemanticDefaultMethod.IsStatic)
                return "G9317 锚点：GetVertexSemanticDefaultValue 缺失或非静态";
            if (configErrorsMethod == null || configErrorsMethod.IsStatic)
                return "G9317 锚点：ConfigErrors 缺失或极性错误（当前版本为实例方法）";
            if (!typeof(IEnumerable).IsAssignableFrom(configErrorsMethod.ReturnType))
                return "G9317 锚点：ConfigErrors 返回类型不可枚举：" + configErrorsMethod.ReturnType.FullName;
            if (layoutCtor == null)
                return "G9317 锚点：ShaderVertexInputLayout(slots, instanceSlots, hasErrors) 构造器缺失或歧义";

            if (slotLocation == null || slotLocation.IsStatic || slotLocation.FieldType != typeof(int))
                return "G9317 锚点：ShaderVertexInputSlot.location 缺失或形态异常（当前版本为实例 int 字段）";
            if (slotSemantic == null || slotSemantic.IsStatic)
                return "G9317 锚点：ShaderVertexInputSlot.semantic 缺失或形态异常";
            // 2026-12-15 当前版本实读：该枚举真名是 Waylith.Graphics.Meshes.VertexAttributeSemantic（旧断言命名空间写错）。
            // 自校准：不写死全名，改为「与 GetVertexSemanticDefaultValue 的形参类型逐字相同且为枚举」。
            ParameterInfo[] gsParams = getSemanticDefaultMethod.GetParameters();
            Type semanticParam = gsParams.Length == 1 ? gsParams[0].ParameterType : null;
            if (semanticType == null || semanticType != semanticParam || !semanticType.IsEnum)
                return "G9317 锚点：semantic 字段类型=" + (semanticType == null ? "(null)" : semanticType.FullName)
                     + "，要求 = GetVertexSemanticDefaultValue 形参枚举类型 " + (semanticParam == null ? "(null)" : semanticParam.FullName);
            if (slotRequired == null || slotRequired.IsStatic || slotRequired.FieldType != typeof(bool))
                return "G9317 锚点：ShaderVertexInputSlot.required 缺失或形态异常（当前版本为实例 bool 字段）";
            if (slotDefaultValue == null || slotDefaultValue.IsStatic)
                return "G9317 锚点：ShaderVertexInputSlot.defaultValue 缺失或形态异常";
            if (slotDefaultValue.FieldType != toVertexDefaultMethod.ReturnType ||
                slotDefaultValue.FieldType != getSemanticDefaultMethod.ReturnType)
                return "G9317 锚点：defaultValue 字段类型与两个换算方法返回类型不一致";

            MethodInfo pre = AccessTools.Method(typeof(G9317), "Prefix",
                new Type[] { typeof(string), typeof(string),
                    typeof(Waylith.Rendering.ShaderVertexInputLayout).MakeByRefType() });
            if (pre == null || !pre.IsStatic)
                return "G9317 Prefix 方法签名异常：要求 static bool Prefix(string, string, ref ShaderVertexInputLayout)";
            // 补丁框架对普通形参按名字绑定：只按类型查到 Prefix 不证明名字对（D0 类别4）。
            // 宿主形参名 source/shaderName 上面已硬核，这里把 Prefix 三形参名也逐字硬核，
            // 名字漂移时 Validate 硬拦，防静默零挂载。
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3 || pp[0].Name != "source" || pp[1].Name != "shaderName" || pp[2].Name != "__result")
            {
                string names = "(";
                for (int i = 0; i < pp.Length; i++) names += (i == 0 ? "" : ",") + pp[i].Name;
                return "G9317 Prefix 形参名异常：" + names + ")，要求 (source,shaderName,__result)";
            }

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9317 锚点：ExtractVertexInputLayout codeSize=" + cs + "，当前版本实读 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9317 锚点：ExtractVertexInputLayout 指令数=" + ins + "，当前版本实读 " + TargetInsns;

            int strip = S062IlScan.CountCall(t, "StripBlockComments", null);
            if (strip != TargetStripCalls) return "G9317 锚点：StripBlockComments=" + strip + "，当前版本实读 " + TargetStripCalls;
            int rex = S062IlScan.CountCall(t, "ShaderVertexInputRegex", null);
            if (rex != TargetRegexCalls) return "G9317 锚点：ShaderVertexInputRegex=" + rex + "，当前版本实读 " + TargetRegexCalls;
            int mt = S062IlScan.CountCall(t, "Matches", null);
            if (mt != TargetMatchesCalls) return "G9317 锚点：Regex::Matches=" + mt + "，当前版本实读 " + TargetMatchesCalls;
            int gr = S062IlScan.CountCall(t, "get_Groups", null);
            if (gr != TargetGroupsCalls) return "G9317 锚点：get_Groups=" + gr + "，当前版本实读 " + TargetGroupsCalls;
            int vl = S062IlScan.CountCall(t, "get_Value", null);
            if (vl != TargetValueCalls) return "G9317 锚点：Group::get_Value=" + vl + "，当前版本实读 " + TargetValueCalls;
            int it = S062IlScan.CountCall(t, "get_Item", null);
            if (it != TargetItemCalls) return "G9317 锚点：GroupCollection::get_Item=" + it + "，当前版本实读 " + TargetItemCalls;
            int isl = S062IlScan.CountCall(t, "AddInstanceInputSlot", null);
            if (isl != TargetInstanceSlotCalls) return "G9317 锚点：AddInstanceInputSlot=" + isl + "，当前版本实读 " + TargetInstanceSlotCalls;
            int trd = S062IlScan.CountCall(t, "TryReadDefault", null);
            if (trd != TargetTryReadDefaultCalls) return "G9317 锚点：TryReadDefault=" + trd + "，当前版本实读 " + TargetTryReadDefaultCalls;
            int ce = S062IlScan.CountCall(t, "ConfigErrors", null);
            if (ce != TargetConfigErrorsCalls) return "G9317 锚点：ConfigErrors=" + ce + "，当前版本实读 " + TargetConfigErrorsCalls;
            int ta = S062IlScan.CountCall(t, "ToArray", null);
            if (ta != TargetToArrayCalls) return "G9317 锚点：ToArray=" + ta + "，当前版本实读 " + TargetToArrayCalls;
            int le = S062IlScan.CountCall(t, "LogError", null);
            if (le != TargetLogErrorCalls) return "G9317 锚点：LogError=" + le + "，当前版本实读 " + TargetLogErrorCalls;
            int add = S062IlScan.CountCall(t, "Add", null);
            if (add != TargetAddCalls) return "G9317 锚点：List::Add=" + add + "，当前版本实读 " + TargetAddCalls;
            int pa = S062IlScan.CountCall(t, "Parse", null);
            if (pa != TargetParseCalls) return "G9317 锚点：Int32::Parse=" + pa + "，当前版本实读 " + TargetParseCalls;
            int iv = S062IlScan.CountCall(t, "get_InvariantCulture", null);
            if (iv != TargetInvariantCultureCalls) return "G9317 锚点：CultureInfo::get_InvariantCulture=" + iv + "，当前版本实读 " + TargetInvariantCultureCalls;

            // ── 负对照：判据必须能 fail，否则是恒真闸 ─────────────────────────
            if (AccessTools.Method(parserType, "ExtractVertexInputLayoutX",
                    new Type[] { typeof(string), typeof(string) }) != null)
                return "G9317 负对照失守：编造方法 ExtractVertexInputLayoutX 竟然存在（判据空转）";
            if (typeof(Regex).GetMethod("Matches", new Type[] { typeof(string) }) == null)
                return "G9317 负对照失守：Regex::Matches(string) 竟不存在（等价前提被推翻）";

            
            Match cal = Regex.Match("kind: vertex", "kind: (?<kind>\\w+)");
            if (!cal.Success) return "G9317 自校准失败：校准样本未匹配";
            if (!SpanEquals(cal.Groups, "kind", "vertex"))
                return "G9317 自校准失败：相同内容被判不等（会误放行）";
            if (SpanEquals(cal.Groups, "kind", "vertex "))
                return "G9317 自校准失败：不同内容被判相等（会误短路）";
            return null;
        }

        public static string Report()
        {
            return "G9317 命中=" + hits + "｜放行=" + passthru + "｜故障回落=" + guardedFallbacks;
        }
    }
}
