using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9313 · 着色器材质布局解析免中间枚举（Tier_S1_Fast · S1_P131）
    //
    
    
    
    //   注意同名重载共 3 个，本模块只认带 ref bool 的那个（另两个是 ReadOnlySpan<byte> 版与三参版）。
    //   原体结构（逐指令实读，局部变量编号照原 IL）：
    
    
    
    
    
    
    
    
    
    
    
    //     foreach (Match item in UniformBlockRegex().Matches(source))  // 仍是剥块注释后的 source
    
    
    
    
    
    
    
    
    
    
    
    //
    // 消除的成本：MatchCollection 对象 + 其 IEnumerator 对象 + 每次匹配两次按名取组（字符串索引器每次查组名表）。
    // 机制：Prefix 完整复刻上述编排（同样按原顺序调用全部子步骤），只把正则枚举换成 Regex.Match / Match.NextMatch
    
    // 严格等价：set / binding / blockCount / hasErrors 四个局部变量与原体一样声明在循环外、跨轮复用（不每轮重置）；
    //   子步骤入参逐处照原 IL 取（CollectTextureComments 与正则都用剥块注释后的 source，ExtractTextureSlots 用再剥行注释的 text）；
    //   loggedErrors 在返回前写、写完再判 HasErrors 的原顺序不变。
    // 安全阀：Gate 关闭 / 解析缺失 / 组名缺失 / 任何异常 => fallbacks++ 且 return true 交还原体；
    //   异常另记真类型与消息（lastFallbackError，见 Report），不再吞（D0 类别6）。
    
    // ======================================================================
    [LeanModule("G9313", "着色器材质布局解析免中间枚举", 1, HostGen.V17)]
    public static class G9313
    {
        public static ModuleState State;
        private const int Slot = 682;

        public const string ContractId = "G9313.Waylith.material-layout-extract.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::ExtractMaterialLayout(string,string,int,ref bool)@0x06000F10"
            + "（308B / 117 指令 / 5 个 newobj）在剥注释后按 UniformBlockRegex 逐匹配取 layout/body 两个命名组，再分发到各子解析。"
            + "\n"
            + "\n怎么保证行为不变：Prefix 按原 IL 的同一顺序、同一入参来源调用全部子步骤（CollectTextureComments 与正则用剥块注释后的 source，"
            + "ExtractTextureSlots 用再剥行注释的 text），只把 foreach (Match in Matches) 换成 Regex.Match + Match.NextMatch 手工推进，"
            + "组下标循环外一次算好；set / binding / blockCount / hasErrors 与原体一样跨轮复用，不每轮清零；"
            + "loggedErrors 先写、再判 HasErrors 的原顺序逐字保留。"
            + "\n好处：省掉 MatchCollection 与其枚举器两个对象，以及每次匹配两次按名取组的下标查找。"
            + "\n代价（如实登记）：Match / Group / Capture.Value 仍由 Regex 本身产生，字符串子串仍分配，属部分覆盖。"
            + "\n安全网：Gate 关闭、类型或成员解析缺失、组名缺失、任何异常一律 fallback 并回落原生执行。";

        private delegate string StringToString(string value);
        private delegate Dictionary<string, string> CollectTextureCommentsDel(string source, int materialSet);
        private delegate void ExtractTextureSlotsDel(string shaderName, string source, int materialSet,
            List<MaterialTextureSlot> slots, Dictionary<string, string> textureComments, ref bool hasErrors);
        private delegate void ExtractStorageBufferSlotsDel(string source, int materialSet, List<MaterialStorageBufferSlot> slots);
        private delegate bool CheckSamplerCountDel(string shaderName, string source);
        private delegate Regex RegexGetter();
        private delegate bool TryGetLayoutDel(string layout, ref int value);
        private delegate int ExtractUniformBlockSlotsDel(string shaderName, string body,
            List<MaterialTextureSlot> textureSlots, List<MaterialUniformSlot> slots, ref bool hasErrors);

        private static MethodInfo targetMethod;
        private static MethodInfo stripBlockMethod;
        private static MethodInfo stripLineMethod;
        private static MethodInfo collectMethod;
        private static MethodInfo extractTextureMethod;
        private static MethodInfo extractStorageMethod;
        private static MethodInfo checkSamplerMethod;
        private static MethodInfo uniformBlockRegexMethod;
        private static MethodInfo tryGetSetMethod;
        private static MethodInfo tryGetBindingMethod;
        private static MethodInfo extractUniformBlockMethod;
        private static StringToString stripBlock;
        private static StringToString stripLine;
        private static CollectTextureCommentsDel collectComments;
        private static ExtractTextureSlotsDel extractTexture;
        private static ExtractStorageBufferSlotsDel extractStorage;
        private static CheckSamplerCountDel checkSampler;
        private static RegexGetter uniformBlockRegex;
        private static TryGetLayoutDel tryGetSet;
        private static TryGetLayoutDel tryGetBinding;
        private static ExtractUniformBlockSlotsDel extractUniformBlock;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;
        private static string lastFallbackError;

        private static MethodInfo Find(string name, params Type[] types)
        {
            return AccessTools.Method(typeof(ShaderMetadataParser), name, types);
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = Find("ExtractMaterialLayout",
                typeof(string), typeof(string), typeof(int), typeof(bool).MakeByRefType());
            stripBlockMethod = Find("StripBlockComments", typeof(string));
            stripLineMethod = Find("StripLineComments", typeof(string));
            collectMethod = Find("CollectTextureComments", typeof(string), typeof(int));
            extractTextureMethod = Find("ExtractTextureSlots", typeof(string), typeof(string), typeof(int),
                typeof(List<MaterialTextureSlot>), typeof(Dictionary<string, string>), typeof(bool).MakeByRefType());
            extractStorageMethod = Find("ExtractStorageBufferSlots", typeof(string), typeof(int),
                typeof(List<MaterialStorageBufferSlot>));
            checkSamplerMethod = Find("CheckSamplerCount", typeof(string), typeof(string));
            uniformBlockRegexMethod = Find("UniformBlockRegex", Type.EmptyTypes);
            tryGetSetMethod = Find("TryGetLayoutSet", typeof(string), typeof(int).MakeByRefType());
            tryGetBindingMethod = Find("TryGetLayoutBinding", typeof(string), typeof(int).MakeByRefType());
            extractUniformBlockMethod = Find("ExtractUniformBlockSlots", typeof(string), typeof(string),
                typeof(List<MaterialTextureSlot>), typeof(List<MaterialUniformSlot>), typeof(bool).MakeByRefType());
            stripBlock = BindDel<StringToString>(stripBlockMethod);
            stripLine = BindDel<StringToString>(stripLineMethod);
            collectComments = BindDel<CollectTextureCommentsDel>(collectMethod);
            extractTexture = BindDel<ExtractTextureSlotsDel>(extractTextureMethod);
            extractStorage = BindDel<ExtractStorageBufferSlotsDel>(extractStorageMethod);
            checkSampler = BindDel<CheckSamplerCountDel>(checkSamplerMethod);
            uniformBlockRegex = BindDel<RegexGetter>(uniformBlockRegexMethod);
            tryGetSet = BindDel<TryGetLayoutDel>(tryGetSetMethod);
            tryGetBinding = BindDel<TryGetLayoutDel>(tryGetBindingMethod);
            extractUniformBlock = BindDel<ExtractUniformBlockSlotsDel>(extractUniformBlockMethod);
        }

        private static T BindDel<T>(MethodInfo method) where T : class
        {
            if (method == null) return null;
            try { return Delegate.CreateDelegate(typeof(T), method) as T; } catch (Exception e) { Probe.ReportException(Slot, "G9313", e); return null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁（Core 的安装序会优先调用本方法），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9313).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool Prefix(string source, string shaderName, int materialSet, ref bool loggedErrors,
            ref MaterialLayout __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                string stripped = stripBlock(source);
                List<MaterialUniformSlot> uniforms = new List<MaterialUniformSlot>();
                List<MaterialTextureSlot> textures = new List<MaterialTextureSlot>();
                List<MaterialStorageBufferSlot> buffers = new List<MaterialStorageBufferSlot>();
                // 与原体一致：这四个局部变量声明在循环外、跨轮复用（不每轮重置）。
                int blockCount = 0;
                bool hasErrors = false;
                string text = stripLine(stripped);
                Dictionary<string, string> comments = collectComments(stripped, materialSet);
                extractTexture(shaderName, text, materialSet, textures, comments, ref hasErrors);
                extractStorage(text, materialSet, buffers);
                bool samplerErrors = checkSampler(shaderName, text);
                Regex regex = uniformBlockRegex();
                if (regex == null) { fallbacks++; lastFallbackError = "UniformBlockRegex() 返回 null"; if (meter) ModuleProbe.Miss(Slot); return true; }
                int layoutGroup = regex.GroupNumberFromName("layout");
                int bodyGroup = regex.GroupNumberFromName("body");
                if (layoutGroup < 0 || bodyGroup < 0) { fallbacks++; lastFallbackError = "layout/body 命名组缺失（layout=" + layoutGroup + ", body=" + bodyGroup + "）"; if (meter) ModuleProbe.Miss(Slot); return true; }
                int set = 0;
                int binding = 0;
                for (Match match = regex.Match(stripped); match.Success; match = match.NextMatch())
                {
                    GroupCollection groups = match.Groups;
                    string layout = groups[layoutGroup].Value;
                    if (!tryGetSet(layout, ref set) || set != materialSet) continue;
                    if (!tryGetBinding(layout, ref binding) || binding != 0) continue;
                    blockCount = extractUniformBlock(shaderName, groups[bodyGroup].Value, textures, uniforms, ref hasErrors);
                }
                MaterialLayout layout2 = new MaterialLayout(uniforms.ToArray(), textures.ToArray(), blockCount,
                    buffers.ToArray(), hasErrors, null);
                loggedErrors = layout2.HasErrors || samplerErrors;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                if (layout2.HasErrors)
                {
                    __result = new MaterialLayout(Array.Empty<MaterialUniformSlot>(), Array.Empty<MaterialTextureSlot>(),
                        0, null, true, null);
                    return false;
                }
                __result = layout2;
                return false;
            }
            catch (Exception e)
            {
                // 全量接管异常回落后原版重跑（loggedErrors 由原版重写）；真异常必须留痕，
                // 不再吞（D0 类别6）：类型全名 + 消息进 Report 的 lastFallback 字段。
                fallbacks++;
                lastFallbackError = e.GetType().FullName + ": " + e.Message;
                return true;
            }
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

        private static string CheckAnchor(byte[] il, MethodBase member, int expected)
        {
            if (member == null) return "G9313 锚点成员解析失败";
            int n = CountToken(il, member.MetadataToken);
            if (n != expected)
                return "G9313 锚点 " + member.DeclaringType.Name + "::" + member.Name + " 在 IL 内出现 " + n + " 次，要求 " + expected;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9313 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9313 目标方法缺失：ShaderMetadataParser::ExtractMaterialLayout(string,string,int,ref bool)";
            if (targetMethod.DeclaringType != typeof(ShaderMetadataParser))
                return "G9313 目标宿主异常：" + targetMethod.DeclaringType.Name;
            if (!targetMethod.IsStatic)
                return "G9313 目标极性错误：ExtractMaterialLayout 应为静态方法（无 this，不得绑 __instance）";
            if (targetMethod.ReturnType != typeof(MaterialLayout))
                return "G9313 目标返回类型异常：" + targetMethod.ReturnType.Name;
            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 4
                || tp[0].ParameterType != typeof(string)
                || tp[1].ParameterType != typeof(string)
                || tp[2].ParameterType != typeof(int)
                || tp[3].ParameterType != typeof(bool).MakeByRefType())
                return "G9313 目标签名异常：要求 (string,string,int,ref bool)";
            // 形参名是补丁框架的绑定键：名字对不上会静默挂 0 个补丁（Validate 仍可能全绿）。
            if (tp[0].Name != "source" || tp[1].Name != "shaderName" || tp[2].Name != "materialSet" || tp[3].Name != "loggedErrors")
                return "G9313 目标形参名异常：" + tp[0].Name + "/" + tp[1].Name + "/" + tp[2].Name + "/" + tp[3].Name
                    + "，要求 source/shaderName/materialSet/loggedErrors";

            MethodInfo[] helpers = new MethodInfo[]
            {
                stripBlockMethod, stripLineMethod, collectMethod, extractTextureMethod, extractStorageMethod,
                checkSamplerMethod, uniformBlockRegexMethod, tryGetSetMethod, tryGetBindingMethod, extractUniformBlockMethod
            };
            for (int i = 0; i < helpers.Length; i++)
            {
                if (helpers[i] == null) return "G9313 辅助方法缺失（第 " + i + " 项）";
                if (!helpers[i].IsStatic) return "G9313 辅助方法极性异常：" + helpers[i].Name + " 应为静态";
            }
            if (stripBlock == null || stripLine == null || collectComments == null || extractTexture == null
                || extractStorage == null || checkSampler == null || uniformBlockRegex == null
                || tryGetSet == null || tryGetBinding == null || extractUniformBlock == null)
                return "G9313 辅助委托绑定失败";

            // 组名自校准：Prefix 依赖 layout / body 两个命名组真实存在。
            Regex regex;
            try { regex = uniformBlockRegex(); } catch (Exception e) { return "G9313 正则取用异常：" + e.GetType().Name; }
            if (regex == null) return "G9313 正则缺失：UniformBlockRegex() 返回 null";
            if (regex.GroupNumberFromName("layout") < 0) return "G9313 正则缺命名组 layout";
            if (regex.GroupNumberFromName("body") < 0) return "G9313 正则缺命名组 body";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); } catch (Exception e) { return "G9313 目标方法体读取异常：" + e.GetType().Name; }
            if (body == null) return "G9313 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9313 目标 IL 不可读";

            ConstructorInfo layoutCtor = AccessTools.Constructor(typeof(MaterialLayout), new[]
            {
                typeof(MaterialUniformSlot[]), typeof(MaterialTextureSlot[]), typeof(int),
                typeof(MaterialStorageBufferSlot[]), typeof(bool), typeof(MaterialUniformBlockSlot[])
            });
            MethodInfo hasErrors = AccessTools.PropertyGetter(typeof(MaterialLayout), "HasErrors");
            if (layoutCtor == null) return "G9313 成员缺失：MaterialLayout 六参构造器";
            if (hasErrors == null) return "G9313 成员缺失：MaterialLayout::get_HasErrors";

            // 自校准锚点：构造器恰 2 次（主布局 + 错误路径空布局）、HasErrors 恰 2 次（or 一次 + 分支一次）。
            string anchorErr = CheckAnchor(il, stripBlockMethod, 1)
                            ?? CheckAnchor(il, stripLineMethod, 1)
                            ?? CheckAnchor(il, collectMethod, 1)
                            ?? CheckAnchor(il, extractTextureMethod, 1)
                            ?? CheckAnchor(il, extractStorageMethod, 1)
                            ?? CheckAnchor(il, checkSamplerMethod, 1)
                            ?? CheckAnchor(il, uniformBlockRegexMethod, 1)
                            ?? CheckAnchor(il, tryGetSetMethod, 1)
                            ?? CheckAnchor(il, tryGetBindingMethod, 1)
                            ?? CheckAnchor(il, extractUniformBlockMethod, 1)
                            ?? CheckAnchor(il, layoutCtor, 2)
                            ?? CheckAnchor(il, hasErrors, 2);
            if (anchorErr != null) return anchorErr;

            MethodInfo mPre = typeof(G9313).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9313 Prefix 方法缺失";
            if (mPre.ReturnType != typeof(bool)) return "G9313 Prefix 返回类型异常：" + mPre.ReturnType.Name;
            ParameterInfo[] pp = mPre.GetParameters();
            if (pp.Length != 5
                || pp[0].ParameterType != typeof(string)
                || pp[1].ParameterType != typeof(string)
                || pp[2].ParameterType != typeof(int)
                || pp[3].ParameterType != typeof(bool).MakeByRefType()
                || pp[4].ParameterType != typeof(MaterialLayout).MakeByRefType())
                return "G9313 Prefix 签名异常：要求 bool Prefix(string,string,int,ref bool,ref MaterialLayout __result)";
            if (pp[0].Name != "source" || pp[1].Name != "shaderName" || pp[2].Name != "materialSet"
                || pp[3].Name != "loggedErrors" || pp[4].Name != "__result")
                return "G9313 Prefix 形参名异常：须逐字匹配宿主 source/shaderName/materialSet/loggedErrors 且结果参数名为 __result";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
            lastFallbackError = null;
        }

        public static string Report()
        {
            return "G9313 hits=" + hits + " fallbacks=" + fallbacks + " lastFallback=" + (lastFallbackError ?? "(none)");
        }
    }
}
