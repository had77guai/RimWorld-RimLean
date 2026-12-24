using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9314 · 存储缓冲槽解析免中间枚举（Tier_S1_Fast · S1_P131）
    //
    
    
    
    //   原体结构（逐指令实读）：
    //     foreach (Match item in MaterialStorageBufferRegex().Matches(source))
    
    
    
    
    
    
    
    //
    // 消除的成本：MatchCollection 对象 + 其 IEnumerator 对象 + 每次匹配两次按名取组（GroupCollection 的
    
    // 机制：Prefix 用 Regex.Match / Match.NextMatch 手工推进（与 MatchCollection 枚举器同一条内部路径：
    
    // 严格等价：set / binding 两个局部变量与原体一样声明在循环外、跨轮复用（不在每轮重置为 0），
    //   因此即便被调方在返回 false 时写过它们，行为也与原体逐位一致；匹配顺序、过滤条件、Add 顺序全部不变。
    // 安全阀：Gate 关闭 / 解析缺失 / 组名缺失 / 任何异常 => 先 RemoveRange 回滚本轮已写入槽位（修复：防原版重跑重复 Add）再 fallbacks++ 且 return true 交还原体。
    // ======================================================================
    [LeanModule("G9314", "存储缓冲槽解析免中间枚举", 1, HostGen.V17)]
    public static class G9314
    {
        public static ModuleState State;
        private const int Slot = 683;

        public const string ContractId = "G9314.Waylith.storage-buffer-slots.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::ExtractStorageBufferSlots(string,int,List<MaterialStorageBufferSlot>)@0x06000F1B"
            + "（153B / 53 指令 / 1 个 newobj）用 foreach 遍历 MaterialStorageBufferRegex.Matches(source)，"
            + "每次匹配按字符串名两次取组（layout / name）再取 Value 子串。\n"
            + "\n"
            + "怎么保证行为不变：Prefix 用 Regex.Match + Match.NextMatch 手工推进（与 MatchCollection 枚举器走同一条内部匹配路径，"
            + "同一 prevlen、同一 startAt），组下标在循环外一次算好；set / binding 两个局部变量与原体一样跨轮复用、不每轮清零；"
            + "匹配顺序、过滤条件（set == materialSet、binding 可解析）、槽位 Add 顺序与构造实参全部逐条不变。\n"
            + "好处：省掉 MatchCollection 与其枚举器两个对象，以及每次匹配两次按名取组的下标查找。\n"
            + "代价（如实登记）：Match / Group / Capture.Value 仍由 Regex 本身产生，字符串子串仍然分配，属部分覆盖。\n"
            + "安全网：Gate 关闭、类型或成员解析缺失、组名缺失、任何异常一律 fallback 并回落原生执行。";

        private delegate Regex RegexGetter();
        private delegate bool TryGetLayoutDel(string layout, ref int value);

        private static MethodInfo targetMethod;
        private static MethodInfo regexGetterMethod;
        private static MethodInfo tryGetSetMethod;
        private static MethodInfo tryGetBindingMethod;
        private static RegexGetter regexGetter;
        private static TryGetLayoutDel tryGetSet;
        private static TryGetLayoutDel tryGetBinding;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(ShaderMetadataParser), "ExtractStorageBufferSlots",
                new[] { typeof(string), typeof(int), typeof(List<MaterialStorageBufferSlot>) });
            regexGetterMethod = AccessTools.Method(typeof(ShaderMetadataParser), "MaterialStorageBufferRegex", Type.EmptyTypes);
            tryGetSetMethod = AccessTools.Method(typeof(ShaderMetadataParser), "TryGetLayoutSet",
                new[] { typeof(string), typeof(int).MakeByRefType() });
            tryGetBindingMethod = AccessTools.Method(typeof(ShaderMetadataParser), "TryGetLayoutBinding",
                new[] { typeof(string), typeof(int).MakeByRefType() });
            try { if (regexGetterMethod != null) regexGetter = (RegexGetter)Delegate.CreateDelegate(typeof(RegexGetter), regexGetterMethod); } catch (Exception e) { Probe.ReportException(Slot, "G9314", e); regexGetter = null; }
            try { if (tryGetSetMethod != null) tryGetSet = (TryGetLayoutDel)Delegate.CreateDelegate(typeof(TryGetLayoutDel), tryGetSetMethod); } catch (Exception e) { Probe.ReportException(Slot, "G9314", e); tryGetSet = null; }
            try { if (tryGetBindingMethod != null) tryGetBinding = (TryGetLayoutDel)Delegate.CreateDelegate(typeof(TryGetLayoutDel), tryGetBindingMethod); } catch (Exception e) { Probe.ReportException(Slot, "G9314", e); tryGetBinding = null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标在运行期解析，故显式安装补丁（Core 的安装序会优先调用本方法），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9314).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool Prefix(string source, int materialSet, List<MaterialStorageBufferSlot> slots)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int slotBase = slots != null ? slots.Count : 0;   // 修复: 入口基线, catch 回滚本轮已 Add 槽位防原版重跑重复
            try
            {
                Regex regex = regexGetter();
                if (regex == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int layoutGroup = regex.GroupNumberFromName("layout");
                int nameGroup = regex.GroupNumberFromName("name");
                if (layoutGroup < 0 || nameGroup < 0) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // 与原体一致：两个局部变量声明在循环外、跨轮复用（不每轮重置）。
                int set = 0;
                int binding = 0;
                for (Match match = regex.Match(source); match.Success; match = match.NextMatch())
                {
                    GroupCollection groups = match.Groups;
                    string layout = groups[layoutGroup].Value;
                    if (!tryGetSet(layout, ref set) || set != materialSet) continue;
                    if (!tryGetBinding(layout, ref binding)) continue;
                    string name = groups[nameGroup].Value;
                    slots.Add(new MaterialStorageBufferSlot(binding, name, ShaderPropertyId.GetOrCreate(name)));
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9314", e);
                try { if (slots != null && slots.Count > slotBase) slots.RemoveRange(slotBase, slots.Count - slotBase); } catch (Exception ex) { Probe.ReportException(Slot, "G9314", ex); }
                fallbacks++;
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
            if (member == null) return "G9314 锚点成员解析失败";
            int n = CountToken(il, member.MetadataToken);
            if (n != expected)
                return "G9314 锚点 " + member.DeclaringType.Name + "::" + member.Name + " 在 IL 内出现 " + n + " 次，要求 " + expected;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9314 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9314 目标方法缺失：ShaderMetadataParser::ExtractStorageBufferSlots(string,int,List<MaterialStorageBufferSlot>)";
            if (targetMethod.DeclaringType != typeof(ShaderMetadataParser))
                return "G9314 目标宿主异常：" + targetMethod.DeclaringType.Name;
            if (!targetMethod.IsStatic)
                return "G9314 目标极性错误：ExtractStorageBufferSlots 应为静态方法（无 this，不得绑 __instance）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9314 目标返回类型异常：" + targetMethod.ReturnType.Name;
            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 3
                || tp[0].ParameterType != typeof(string)
                || tp[1].ParameterType != typeof(int)
                || tp[2].ParameterType != typeof(List<MaterialStorageBufferSlot>))
                return "G9314 目标签名异常：要求 (string,int,List<MaterialStorageBufferSlot>)";
            // 形参名是补丁框架的绑定键：名字对不上会静默挂 0 个补丁（Validate 仍可能全绿）。
            if (tp[0].Name != "source" || tp[1].Name != "materialSet" || tp[2].Name != "slots")
                return "G9314 目标形参名异常：" + tp[0].Name + "/" + tp[1].Name + "/" + tp[2].Name + "，要求 source/materialSet/slots";

            if (regexGetterMethod == null || !regexGetterMethod.IsStatic) return "G9314 辅助方法缺失或极性异常：MaterialStorageBufferRegex()";
            if (tryGetSetMethod == null || !tryGetSetMethod.IsStatic) return "G9314 辅助方法缺失或极性异常：TryGetLayoutSet(string,ref int)";
            if (tryGetBindingMethod == null || !tryGetBindingMethod.IsStatic) return "G9314 辅助方法缺失或极性异常：TryGetLayoutBinding(string,ref int)";
            if (regexGetter == null || tryGetSet == null || tryGetBinding == null) return "G9314 辅助委托绑定失败";

            // 组名自校准：Prefix 依赖 layout / name 两个命名组真实存在。
            Regex regex;
            try { regex = regexGetter(); } catch (Exception e) { return "G9314 正则取用异常：" + e.GetType().Name; }
            if (regex == null) return "G9314 正则缺失：MaterialStorageBufferRegex() 返回 null";
            if (regex.GroupNumberFromName("layout") < 0) return "G9314 正则缺命名组 layout";
            if (regex.GroupNumberFromName("name") < 0) return "G9314 正则缺命名组 name";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); } catch (Exception e) { return "G9314 目标方法体读取异常：" + e.GetType().Name; }
            if (body == null) return "G9314 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9314 目标 IL 不可读";

            MethodInfo getOrCreate = AccessTools.Method(typeof(ShaderPropertyId), "GetOrCreate", new[] { typeof(string) });
            ConstructorInfo slotCtor = AccessTools.Constructor(typeof(MaterialStorageBufferSlot), new[] { typeof(int), typeof(string), typeof(int) });
            if (getOrCreate == null) return "G9314 成员缺失：ShaderPropertyId::GetOrCreate(string)";
            if (slotCtor == null) return "G9314 成员缺失：MaterialStorageBufferSlot::.ctor(int,string,int)";

            string anchorErr = CheckAnchor(il, regexGetterMethod, 1)
                            ?? CheckAnchor(il, tryGetSetMethod, 1)
                            ?? CheckAnchor(il, tryGetBindingMethod, 1)
                            ?? CheckAnchor(il, getOrCreate, 1)
                            ?? CheckAnchor(il, slotCtor, 1);
            if (anchorErr != null) return anchorErr;

            MethodInfo mPre = typeof(G9314).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9314 Prefix 方法缺失";
            if (mPre.ReturnType != typeof(bool)) return "G9314 Prefix 返回类型异常：" + mPre.ReturnType.Name;
            ParameterInfo[] pp = mPre.GetParameters();
            if (pp.Length != 3
                || pp[0].ParameterType != typeof(string)
                || pp[1].ParameterType != typeof(int)
                || pp[2].ParameterType != typeof(List<MaterialStorageBufferSlot>))
                return "G9314 Prefix 签名异常：要求 bool Prefix(string source, int materialSet, List<MaterialStorageBufferSlot> slots)";
            if (pp[0].Name != "source" || pp[1].Name != "materialSet" || pp[2].Name != "slots")
                return "G9314 Prefix 形参名异常：须逐字匹配宿主 source/materialSet/slots";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9314 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
