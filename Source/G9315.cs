using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9315 · 材质纹理槽解析转子片直读（Tier_S1_Fast · S1_P132）
    //
    // 目标：Waylith.Rendering.ShaderMetadataParser::ExtractTextureSlots(
    
    
    
    
    
    //     遍历 MaterialTextureRegex().Matches(source) 的每个 Match：
    
    //       TryGetLayoutSet(layout, ref set) 失败 → 下一个；set != materialSet → 下一个；
    //       TryGetLayoutBinding(layout, ref binding) 失败 → 下一个；
    //       Groups["array"].Success → LogError(插值串) 且 hasErrors |= 返回值；
    
    
    //       resourceSlot 按确认纳入的非 Sampler 条目顺序递增（Sampler 传 -1），与宿主原体逐项一致；
    
    
    
    
    //       dm.Success ⇒ first = Groups["value"].Value.Trim().Split(new[]{' '},2,None)[0]
    //                    Groups["assign"].Success 为假 → LogError；
    //                    否则 first.Length == 0 或 TryParseTextureDefault(first, out def) 为假 → LogError；
    //       slots.Add(new MaterialTextureSlot(textureST, binding, name,
    //                  ShaderPropertyId.GetOrCreate(name), vertexVisible, kind, def))。
    //
    // 消除的成本：MatchCollection + 其 IEnumerator 的装箱、每次访问 Groups["..."] 的按名查表、
    
    // 机制：Prefix 用同一 Regex 对象的 Match/NextMatch 链（与 MatchCollection 枚举器逐项等价），
    //   组号在 Resolve 期由 GroupNumberFromName 解析一次并缓存，@default 首段用游标切片取代 Trim+Split。
    
    //   （LayoutSetRegex().Match(layout).Groups[1].Value → int.TryParse）；
    //   kind/枚举值、纹理槽构造参数序与原体逐位一致。
    // 安全阀：Gate 关闭 / 解析缺失 / 任何异常 ⇒ 回滚本轮已写入的 slots 与 hasErrors，再 return true 交还原体。
    // ======================================================================
    [LeanModule("G9315", "材质纹理槽解析转子片直读", 1, HostGen.V17)]
    public static class G9315
    {
        public static ModuleState State;
        private const int Slot = 888;

        public const string ContractId = "G9315.Waylith.extract-texture-slots.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::ExtractTextureSlots@0x06000F18"
            + "（716B / 237 指令 / 66 次调用）每次调用都新建 MatchCollection 与枚举器，并按字符串键查命名组。\n"
            + "\n"
            + "怎么保证行为不变：同一 Regex 对象走 Match/NextMatch（与 MatchCollection 枚举器逐项等价）；"
            + "命名组号由 GroupNumberFromName 解析一次后缓存，取值结果与原按名查表逐字相同；"
            + "TryGetLayoutSet/TryGetLayoutBinding 按其当前构建 IL 逐字复刻；纹理槽构造参数序与枚举值与原体一致。\n"
            + "好处：省掉每轮 MatchCollection/枚举器分配、命名组字典查表，以及 @default 首段的 Trim+Split 临时数组。\n"
            + "安全网：Gate 关闭、正则/私有成员解析缺失、任何异常 ⇒ 回滚已写入的槽位与 hasErrors 后回落原生执行。";

        private static Type parserType;
        private static MethodInfo targetMethod;
        private static MethodInfo logErrorMethod;

        private static Regex materialTextureRegex;
        private static Regex vertexHintRegex;
        private static Regex defaultAnnotationRegex;
        private static Regex layoutSetRegex;
        private static Regex layoutBindingRegex;

        private static int gLayout = -1;
        private static int gArray = -1;
        private static int gType = -1;
        private static int gName = -1;
        private static int gValue = -1;
        private static int gAssign = -1;

        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            parserType = typeof(ShaderMetadataParser);
            targetMethod = AccessTools.Method(parserType, "ExtractTextureSlots", new Type[]
            {
                typeof(string), typeof(string), typeof(int),
                typeof(List<MaterialTextureSlot>),
                typeof(Dictionary<string, string>),
                typeof(bool).MakeByRefType()
            });
            materialTextureRegex = GetRegex("MaterialTextureRegex");
            vertexHintRegex = GetRegex("VertexHintRegex");
            defaultAnnotationRegex = GetRegex("DefaultAnnotationRegex");
            layoutSetRegex = GetRegex("LayoutSetRegex");
            layoutBindingRegex = GetRegex("LayoutBindingRegex");
            logErrorMethod = AccessTools.Method(parserType, "LogError", new Type[] { typeof(string) });
            if (materialTextureRegex != null)
            {
                gLayout = materialTextureRegex.GroupNumberFromName("layout");
                gArray = materialTextureRegex.GroupNumberFromName("array");
                gType = materialTextureRegex.GroupNumberFromName("type");
                gName = materialTextureRegex.GroupNumberFromName("name");
            }
            if (defaultAnnotationRegex != null)
            {
                gValue = defaultAnnotationRegex.GroupNumberFromName("value");
                gAssign = defaultAnnotationRegex.GroupNumberFromName("assign");
            }
        }

        // 私有静态访问器返回静态 Regex 字段，跨程序集只能反射取一次并缓存（不进 .cctor，守 Lazy 铁律）。
        private static Regex GetRegex(string accessorName)
        {
            MethodInfo mi = AccessTools.Method(parserType, accessorName, Type.EmptyTypes);
            if (mi == null) return null;
            try { return mi.Invoke(null, null) as Regex; }
            catch (Exception e) { Probe.ReportException(Slot, "G9315", e); return null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标与私有成员均在运行期解析，故显式安装补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9315).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool Prefix(
            string shaderName,
            string source,
            int materialSet,
            List<MaterialTextureSlot> slots,
            Dictionary<string, string> textureComments,
            ref bool hasErrors)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!resolved || targetMethod == null || materialTextureRegex == null
                || vertexHintRegex == null || defaultAnnotationRegex == null
                || layoutSetRegex == null || layoutBindingRegex == null || logErrorMethod == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }

            int slotBase = slots != null ? slots.Count : 0;
            bool errBase = hasErrors;
            int resourceSlot = 0;
            try
            {
                for (Match m = materialTextureRegex.Match(source); m.Success; m = m.NextMatch())
                {
                    string layout = m.Groups[gLayout].Value;
                    int set;
                    if (!TryGetLayoutValue(layoutSetRegex, layout, out set)) continue;
                    if (set != materialSet) continue;
                    int binding;
                    if (!TryGetLayoutValue(layoutBindingRegex, layout, out binding)) continue;

                    if (m.Groups[gArray].Success)
                    {
                        hasErrors = hasErrors | LogError(
                            "Shader '" + shaderName + "' material sampler array '"
                            + m.Groups[gName].Value + "' is not supported.");
                    }

                    string type = m.Groups[gType].Value;
                    // IL 原值：type == "sampler" ⇒ 2；StartsWith("texture", Ordinal) ⇒ 1；否则 0。
                    MaterialTextureKind kind = type == "sampler"
                        ? (MaterialTextureKind)2
                        : (type.StartsWith("texture", StringComparison.Ordinal) ? (MaterialTextureKind)1 : (MaterialTextureKind)0);

                    // 与宿主原体同位取值：确认纳入的条目中 Sampler 传 -1，其余按序递增；
                    // 此行之前已被布局过滤跳过的条目不计入序号。
                    int textureST = kind == MaterialTextureKind.Sampler ? -1 : resourceSlot++;
                    string name = m.Groups[gName].Value;
                    string comment;
                    if (!textureComments.TryGetValue(name, out comment) || comment == null)
                        comment = string.Empty;

                    bool vertexVisible = vertexHintRegex.IsMatch(comment);
                    MaterialTextureDefault def = default(MaterialTextureDefault);
                    Match defMatch = defaultAnnotationRegex.Match(comment);
                    if (defMatch.Success)
                    {
                        string first = FirstToken(defMatch.Groups[gValue].Value);
                        if (!defMatch.Groups[gAssign].Success)
                        {
                            hasErrors = hasErrors | LogError(
                                "Shader '" + shaderName + "' material texture '" + name
                                + "' has '@default' without '=' (expected '@default = white|black|gray').");
                        }
                        else if (first.Length == 0 || !ShaderMetadataParser.TryParseTextureDefault(first, out def))
                        {
                            hasErrors = hasErrors | LogError(
                                "Shader '" + shaderName + "' material texture '" + name
                                + "' has an unknown @default '" + first + "' (expected '@default = white|black|gray').");
                        }
                    }

                    slots.Add(new MaterialTextureSlot(textureST, binding, name,
                        ShaderPropertyId.GetOrCreate(name), vertexVisible, kind, def));
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9315", e);
                // 失败即回滚：撤掉本轮追加的槽位、还原 hasErrors，再交还原生执行（避免半应用后被重跑成重复槽位）。
                if (slots != null && slots.Count > slotBase) slots.RemoveRange(slotBase, slots.Count - slotBase);
                hasErrors = errBase;
                fallbacks++;
                return true;
            }
        }

        // 逐字复刻 TryGetLayoutSet/TryGetLayoutBinding：
        //   LayoutXxxRegex().Match(layout).Groups[1].Value → int.TryParse(值, out 结果)（失败即 0）。
        private static bool TryGetLayoutValue(Regex rx, string layout, out int value)
        {
            value = 0;
            if (rx == null) return false;
            return int.TryParse(rx.Match(layout).Groups[1].Value, out value);
        }

        // 逐字复刻 Groups["value"].Value.Trim().Split(new[]{' '}, 2, StringSplitOptions.None)[0]。
        private static string FirstToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            int start = 0;
            int end = s.Length;
            while (start < end && char.IsWhiteSpace(s[start])) start++;
            while (end > start && char.IsWhiteSpace(s[end - 1])) end--;
            int stop = start;
            while (stop < end && s[stop] != ' ') stop++;
            return s.Substring(start, stop - start);
        }

        private static bool LogError(string message)
        {
            object r = logErrorMethod.Invoke(null, new object[] { message });
            return r is bool b && b;
        }

        
        private static int CountPattern(byte[] il, byte[] pattern)
        {
            int n = 0;
            for (int i = 0; i + pattern.Length - 1 < il.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (il[i + j] != pattern[j]) { ok = false; break; }
                }
                if (ok) n++;
            }
            return n;
        }

        private static int CountToken(byte[] il, int token)
        {
            return CountPattern(il, new byte[]
            {
                (byte)(token & 0xFF),
                (byte)((token >> 8) & 0xFF),
                (byte)((token >> 16) & 0xFF),
                (byte)((token >> 24) & 0xFF)
            });
        }

        // minCount：体内真实出现次数下限（LogError 在错误分支里多次出现，正则访问器各一次）。
        private static string CheckAnchor(byte[] il, string accessorName, int minCount)
        {
            return CheckAnchor(il, AccessTools.Method(parserType, accessorName, Type.EmptyTypes), accessorName, minCount);
        }

        
        // 旧写法恒取到 null，把「查不到方法」误报成「锚点缺失」；改为直接用手上已解析的 MethodInfo。
        private static string CheckAnchor(byte[] il, MethodInfo mi, string what, int minCount)
        {
            if (mi == null) return "G9315 锚点缺失：" + what;
            int n = CountToken(il, mi.MetadataToken);
            if (n < minCount) return "G9315 锚点 " + what + " 在目标 IL 内出现 " + n + " 次，要求至少 " + minCount;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9315 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9315 目标方法缺失：ShaderMetadataParser::ExtractTextureSlots(string,string,int,List<MaterialTextureSlot>,Dictionary<string,string>,ref bool)";
            if (!targetMethod.IsStatic)
                return "G9315 目标极性错误：ExtractTextureSlots 应为静态方法（无 this，按形参名绑定，不得用 __instance）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9315 目标返回类型异常：" + targetMethod.ReturnType.Name;

            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 6
                || tp[0].ParameterType != typeof(string)
                || tp[1].ParameterType != typeof(string)
                || tp[2].ParameterType != typeof(int)
                || tp[3].ParameterType != typeof(List<MaterialTextureSlot>)
                || tp[4].ParameterType != typeof(Dictionary<string, string>)
                || tp[5].ParameterType != typeof(bool).MakeByRefType())
                return "G9315 目标签名异常：要求 (string,string,int,List<MaterialTextureSlot>,Dictionary<string,string>,ref bool)";

            // 形参名机械闸：Harmony 只按名绑定，名字不符会静默挂 0 个。
            string[] expectNames = { "shaderName", "source", "materialSet", "slots", "textureComments", "hasErrors" };
            for (int i = 0; i < expectNames.Length; i++)
            {
                if (tp[i].Name != expectNames[i])
                    return "G9315 目标形参名异常：第 " + (i + 1) + " 个实测 " + tp[i].Name + "，要求 " + expectNames[i];
            }

            if (materialTextureRegex == null) return "G9315 正则缺失：MaterialTextureRegex";
            if (vertexHintRegex == null) return "G9315 正则缺失：VertexHintRegex";
            if (defaultAnnotationRegex == null) return "G9315 正则缺失：DefaultAnnotationRegex";
            if (layoutSetRegex == null) return "G9315 正则缺失：LayoutSetRegex";
            if (layoutBindingRegex == null) return "G9315 正则缺失：LayoutBindingRegex";
            if (logErrorMethod == null) return "G9315 私有成员缺失：LogError(string)";
            if (!logErrorMethod.IsStatic) return "G9315 私有成员极性错误：LogError 应为静态方法";
            if (gLayout < 0 || gArray < 0 || gType < 0 || gName < 0)
                return "G9315 命名组缺失：MaterialTextureRegex 须含 layout/array/type/name";
            if (gValue < 0 || gAssign < 0)
                return "G9315 命名组缺失：DefaultAnnotationRegex 须含 value/assign";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9315 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9315 目标 IL 不可读";

            // 锚点自校准：每个私有访问器在目标方法体内恰好被调用一次（方法体一变即 Block）。
            // 只锚定真正出现在本方法体内的成员：LayoutSetRegex/LayoutBindingRegex 是在
            // TryGetLayoutSet/TryGetLayoutBinding 里调用的，不在本体内，不得当锚点。
            string anchorErr =
                CheckAnchor(il, "MaterialTextureRegex", 1)
                ?? CheckAnchor(il, "VertexHintRegex", 1)
                ?? CheckAnchor(il, "DefaultAnnotationRegex", 1)
                ?? CheckAnchor(il, logErrorMethod, "LogError", 1);
            if (anchorErr != null) return anchorErr;

            MethodInfo mPre = typeof(G9315).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9315 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 6
                || pp[0].ParameterType != typeof(string)
                || pp[1].ParameterType != typeof(string)
                || pp[2].ParameterType != typeof(int)
                || pp[3].ParameterType != typeof(List<MaterialTextureSlot>)
                || pp[4].ParameterType != typeof(Dictionary<string, string>)
                || pp[5].ParameterType != typeof(bool).MakeByRefType())
                return "G9315 Prefix 签名异常：要求 bool Prefix(string,string,int,List<MaterialTextureSlot>,Dictionary<string,string>,ref bool)";
            if (pp[0].Name != "shaderName" || pp[1].Name != "source" || pp[2].Name != "materialSet"
                || pp[3].Name != "slots" || pp[4].Name != "textureComments" || pp[5].Name != "hasErrors")
                return "G9315 Prefix 形参名异常：须与宿主逐字一致（shaderName/source/materialSet/slots/textureComments/hasErrors）";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9315 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}