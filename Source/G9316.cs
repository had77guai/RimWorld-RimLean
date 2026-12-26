using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9316 · 统一块成员匹配零分配枚举（Tier_S1_Fast · S1_P132）
    //
    // 补丁目标：Waylith.Rendering.ShaderMetadataParser::ExtractUniformBlockSlots(
    
    //         List<MaterialTextureSlot> textureSlots, List<MaterialUniformSlot> slots,
    
    
    //   原方法体关键序列（逐指令实读）：
    //     2-18  : UniformMemberRegex().Matches(body).GetEnumerator() → 枚举器进 loc1
    
    //     36-57 : Groups["name"].Value        → loc3
    //     58-79 : Groups["array"].Success     → 真则 LogError 且 hasErrors |= 返回值
    //     162-183: Groups["type"].Value       → loc4
    //     221-242: Groups["comment"].Value    → loc7
    //     其余：TryParseMaterialUniformType / TryGetTextureST / HasColorAnnotation /
    //           TryReadDefault / ToDefaultValue / GetStd140Alignment / Align / MaterialLayout.GetStd140Size
    //           / MaterialUniformValue.Zero / ShaderPropertyId.GetOrCreate / MaterialUniformSlot..ctor
    //           / LogError —— 全部是 ShaderMetadataParser 自身的 private 方法。
    //
    // 消除的成本（只做这些，不多做）：
    //   ① 每次调用新建的 MatchCollection 与其 IEnumerator（含装箱）；
    //   ② 每轮 3 次 Groups["name"/"type"/"comment"] 的按名查表（字符串哈希 + 字典命中）。
    // 机制：Transpiler 先 IL.Copy 快照、只改副本，把
    
    
    
    
    // 严格等价：枚举器逐项产出与原 MatchCollection 枚举器相同的 Match 对象序列；
    
    // 不做的事（部分覆盖自审，如实声明）：不动正则引擎本身、不动 Capture.Value 的子串分配、
    //   也不改任何私有辅助方法的调用链（它们跨程序集不可达，重写需复制十余个私有方法体）。
    // 安全阀：Resolve 缺失、指令模式不符或任一异常 ⇒ 返回未改动的快照副本，入参列表与其指令对象全程不改写（fail-safe）。
    // ======================================================================
    [LeanModule("G9316", "统一块成员匹配零分配枚举", 1, HostGen.V17)]
    public static class G9316
    {
        public static ModuleState State;
        // RimLean probe: pure Transpiler install-time rewrite; Enumerate is a woven substitute helper with no Gate guard or Hit/Miss/Fallback branch. ProbeNoCallPoint, no Slot (template type 2).
        public const bool ProbeNoCallPoint = true;

        public const string ContractId = "G9316.Waylith.extract-uniform-block-slots.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::ExtractUniformBlockSlots@0x06000F1C"
            + "（413B / 146 指令）的正则枚举与命名组取值两处。\n"
            + "\n"
            + "怎么保证行为不变：仅把 Matches(string)+GetEnumerator 换成等价的自写枚举器（Match.NextMatch 链），"
            + "把 Groups[字符串组名] 换成 Groups[组号]（组号由同一 Regex 的 GroupNumberFromName 现解析）。\n"
            + "好处：省掉每次调用的 MatchCollection 与枚举器分配、每轮三次字符串键查表。\n"
            + "明确不做：不改正则引擎、不改 Capture.Value 的子串分配、不改私有辅助方法调用链。\n"
            + "安全网：解析缺失或指令模式不符时不改任何指令，原样交还原执行。";

        private static Type parserType;
        private static MethodInfo targetMethod;
        private static Regex uniformMemberRegex;

        private static MethodInfo matchesString;
        private static MethodInfo matchCollectionGetEnumerator;
        private static MethodInfo groupCollectionGetItemString;
        private static MethodInfo groupCollectionGetItemInt;
        private static MethodInfo enumerateMethod;

        private static int gName = -1;
        private static int gType = -1;
        private static int gComment = -1;

        private static bool resolved;

        // 运行期读数（Report 用）：枚举次数 / 产出的 Match 数 / 已生效的指令改写数。
        private static long hits;
        private static long matched;
        private static long rewrites;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            parserType = typeof(ShaderMetadataParser);
            targetMethod = AccessTools.Method(parserType, "ExtractUniformBlockSlots", new Type[]
            {
                typeof(string), typeof(string),
                typeof(List<MaterialTextureSlot>),
                typeof(List<MaterialUniformSlot>),
                typeof(bool).MakeByRefType()
            });
            MethodInfo rxAccessor = AccessTools.Method(parserType, "UniformMemberRegex", Type.EmptyTypes);
            if (rxAccessor != null)
            {
                try { uniformMemberRegex = rxAccessor.Invoke(null, null) as Regex; }
                catch { uniformMemberRegex = null; }
            }
            if (uniformMemberRegex != null)
            {
                gName = uniformMemberRegex.GroupNumberFromName("name");
                gType = uniformMemberRegex.GroupNumberFromName("type");
                gComment = uniformMemberRegex.GroupNumberFromName("comment");
            }
            matchesString = AccessTools.Method(typeof(Regex), "Matches", new Type[] { typeof(string) });
            matchCollectionGetEnumerator = AccessTools.Method(typeof(MatchCollection), "GetEnumerator", Type.EmptyTypes);
            groupCollectionGetItemString = AccessTools.Method(typeof(GroupCollection), "get_Item", new Type[] { typeof(string) });
            groupCollectionGetItemInt = AccessTools.Method(typeof(GroupCollection), "get_Item", new Type[] { typeof(int) });
            enumerateMethod = typeof(G9316).GetMethod("Enumerate", BindingFlags.Static | BindingFlags.Public);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法在运行期解析，故显式挂补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tp = typeof(G9316).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        // 与 MatchCollection 枚举器逐项等价：首项 Match(input)，其后 NextMatch()。
        public static IEnumerator Enumerate(Regex regex, string input)
        {
            hits++;
            return new MatchCursor(regex, input);
        }

        private sealed class MatchCursor : IEnumerator
        {
            private readonly Regex regex;
            private Match current;
            private bool pending;

            public MatchCursor(Regex regex, string input)
            {
                this.regex = regex;
                // 与原 Matches(input) 同点抛 ArgumentNullException（input 为 null 时）。
                current = regex.Match(input);
                pending = true;
            }

            // 与 MatchCollection 枚举器一致：首次 MoveNext 之前读 Current 抛异常。
            public object Current { get { if (pending) throw new InvalidOperationException(); return current; } }

            public bool MoveNext()
            {
                if (pending) pending = false;
                else current = current.NextMatch();
                if (current.Success) matched++;
                return current.Success;
            }

            public void Reset() { throw new NotSupportedException(); }
        }

        // D0 修复（入参别名污染）：进入后先 IL.Copy 快照、再改副本 —— snapshot 与 list
        //   各自经 Core.cs 的 IL.Copy 逐条克隆（新列表 + new CodeInstruction(x)，
        //   labels/exceptionBlocks 按 IL.Copy 既有实现承接），入参列表及其指令对象
        //   全程只读、绝不写入。校验不通过的早退与 catch 一律交还未改动的
        //   snapshot，绝不交还可能已被部分改写的 list。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot = null;
            List<CodeInstruction> list = null;
            try
            {
                snapshot = IL.Copy(instructions);
                if (snapshot == null) return instructions;
                list = IL.Copy(snapshot);

                Resolve();
                if (uniformMemberRegex == null || matchesString == null || matchCollectionGetEnumerator == null
                    || groupCollectionGetItemString == null || groupCollectionGetItemInt == null
                    || enumerateMethod == null || gName < 0 || gType < 0 || gComment < 0)
                    return snapshot;

                // 第一阶段：只校验、不改写。收集全部待改写点（Groups["name"] 在体内出现不止一次）。
                int matchesIdx = -1;
                int pairCount = 0;
                List<int> siteIdx = new List<int>();
                List<int> siteGroup = new List<int>();
                bool sawName = false;
                bool sawType = false;
                bool sawComment = false;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if (ci.opcode == OpCodes.Callvirt && Equals(ci.operand, matchesString)
                        && i + 1 < list.Count && list[i + 1].opcode == OpCodes.Callvirt
                        && Equals(list[i + 1].operand, matchCollectionGetEnumerator))
                    {
                        pairCount++;
                        matchesIdx = i;
                    }
                    if (ci.opcode == OpCodes.Ldstr && i + 1 < list.Count
                        && list[i + 1].opcode == OpCodes.Callvirt
                        && Equals(list[i + 1].operand, groupCollectionGetItemString))
                    {
                        string nm = ci.operand as string;
                        if (nm == "name") { siteIdx.Add(i); siteGroup.Add(gName); sawName = true; }
                        else if (nm == "type") { siteIdx.Add(i); siteGroup.Add(gType); sawType = true; }
                        else if (nm == "comment") { siteIdx.Add(i); siteGroup.Add(gComment); sawComment = true; }
                    }
                }
                if (pairCount != 1 || matchesIdx < 0 || !sawName || !sawType || !sawComment)
                    return snapshot;

                // 第二阶段：只改副本 list（保留每条指令原有的 Label 与异常块归属）。
                for (int k = 0; k < siteIdx.Count; k++)
                {
                    int i = siteIdx[k];
                    list[i].opcode = OpCodes.Ldc_I4;
                    list[i].operand = siteGroup[k];
                    list[i + 1].operand = groupCollectionGetItemInt;
                }

                list[matchesIdx].opcode = OpCodes.Call;
                list[matchesIdx].operand = enumerateMethod;
                list[matchesIdx + 1].opcode = OpCodes.Nop;
                list[matchesIdx + 1].operand = null;

                rewrites += siteIdx.Count + 1;
                return list;
            }
            catch (Exception ex)
            {
                Gate.Block(State, "G9316.Transpiler失败/" + Gate.Desc(ex));
                // Fail-safe：交还未改动的 snapshot，绝不交还原可能已被部分改写的 list；
                //   snapshot 都建不出时回退入参本身，此时入参同样未被触碰。
                return snapshot ?? instructions;
            }
        }

        
        private static int CountUserStringRefs(byte[] il, Module module, string expected)
        {
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x72) continue; 
                int token;
                unchecked
                {
                    token = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                }
                if ((token & -16777216) != 0x70000000) continue;
                try
                {
                    if (module.ResolveString(token) == expected) n++;
                }
                catch
                {
                    // 非 UserString token：忽略。
                }
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9316 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9316 目标方法缺失：ShaderMetadataParser::ExtractUniformBlockSlots(string,string,List<MaterialTextureSlot>,List<MaterialUniformSlot>,ref bool)";
            if (!targetMethod.IsStatic)
                return "G9316 目标极性错误：ExtractUniformBlockSlots 应为静态方法（无 this，按形参名绑定，不得用 __instance）";
            if (targetMethod.ReturnType != typeof(int))
                return "G9316 目标返回类型异常：" + targetMethod.ReturnType.Name;

            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 5
                || tp[0].ParameterType != typeof(string)
                || tp[1].ParameterType != typeof(string)
                || tp[2].ParameterType != typeof(List<MaterialTextureSlot>)
                || tp[3].ParameterType != typeof(List<MaterialUniformSlot>)
                || tp[4].ParameterType != typeof(bool).MakeByRefType())
                return "G9316 目标签名异常：要求 (string,string,List<MaterialTextureSlot>,List<MaterialUniformSlot>,ref bool)";

            string[] expectNames = { "shaderName", "body", "textureSlots", "slots", "hasErrors" };
            for (int i = 0; i < expectNames.Length; i++)
            {
                if (tp[i].Name != expectNames[i])
                    return "G9316 目标形参名异常：第 " + (i + 1) + " 个实测 " + tp[i].Name + "，要求 " + expectNames[i];
            }

            if (uniformMemberRegex == null) return "G9316 正则缺失：UniformMemberRegex";
            if (matchesString == null || matchCollectionGetEnumerator == null
                || groupCollectionGetItemString == null || groupCollectionGetItemInt == null)
                return "G9316 反射成员缺失：Regex::Matches / MatchCollection::GetEnumerator / GroupCollection::get_Item";
            if (enumerateMethod == null) return "G9316 内部成员缺失：Enumerate(Regex,string)";
            if (gName < 0 || gType < 0 || gComment < 0)
                return "G9316 命名组缺失：UniformMemberRegex 须含 name/type/comment";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9316 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9316 目标 IL 不可读";

            // 锚点自校准：方法体仍按名取这三个组（token 现解析，不写死历史值）。
            string[] anchorNames = { "name", "type", "comment" };
            for (int i = 0; i < anchorNames.Length; i++)
            {
                int n = CountUserStringRefs(il, targetMethod.Module, anchorNames[i]);
                if (n < 1)
                    return "G9316 锚点缺失：目标 IL 内未找到 \"" + anchorNames[i] + "\" 的 ldstr 引用";
            }

            MethodInfo mTp = typeof(G9316).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (mTp == null) return "G9316 Transpiler 方法缺失";
            ParameterInfo[] pp = mTp.GetParameters();
            if (mTp.ReturnType != typeof(IEnumerable<CodeInstruction>) || pp.Length != 1
                || pp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9316 Transpiler 签名异常：要求 IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction>)";
            return null;
        }

        public static void Clear()
        {
            hits = matched = 0;
        }

        public static string Report()
        {
            return "G9316 hits=" + hits + " matched=" + matched + " rewrites=" + rewrites;
        }
    }
}