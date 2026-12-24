using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9325 · 着色器纹理槽后缀匹配免子串分配（Tier_S1_Fast · S1_P137）
    //
    
    
    
    
    
    //   foreach (MaterialTextureSlot slot in textureSlots)                    // try-finally + Dispose
    
    
    
    //
    // 消除的成本：每次调用一次的 Substring 子串分配（以及随之的一整串逐码位比较前的字符串物化）。
    // 机制：Prefix 用 name.AsSpan(0, len - 3) 做只读切片，逐槽用序数 Span 比较，不产生任何堆分配。
    // 严格等价：
    //   · 后缀判定逐字符复刻 EndsWith("_ST", Ordinal)（长度 < 3 必不匹配）；
    //   · 遍历顺序与「首个命中即返回」逐字保留（仍用 List<T>.Enumerator，版本校验行为不变）；
    //   · 未命中回写 0；PropertyName 为 null 时原版 String.Equals(null, b, Ordinal) 恒 false（b 非 null），
    //     本实现显式跳过 null 槽位，等价；
    //   · Span 序数比较与 String.Equals(Ordinal) 同为逐 UTF-16 码位比较（Validate 内有对跑自校准）。
    // 安全阀：Gate 关闭 / name 为 null（原版会在 EndsWith 抛空引用）/ 任何异常 => fallbacks++ 且 return true。
    // ======================================================================
    [LeanModule("G9325", "着色器纹理槽后缀匹配免子串分配", 1, HostGen.V17)]
    public static class G9325
    {
        public static ModuleState State;
        private const int Slot = 685;

        public const string ContractId = "G9325.Waylith.shader-metadata-try-get-texture-st.v1";

        public const string ContractDescription =
            "改什么：ShaderMetadataParser::TryGetTextureST(string, List<MaterialTextureSlot>, ref int)@0x06000F2D"
            + "（当前方法体 112B / 50 指令 / 10 次调用 / 0 次 newobj）里先 Substring(0, len-3) 再逐槽序数比较。\n"
            + "\n"
            + "怎么保证行为不变：改为 name.AsSpan(0, len-3) 只读切片 + 逐槽 Span 序数比较；"
            + "遍历顺序、首个命中即返回、未命中回写 0、PropertyName 为 null 恒不命中，全部与原体逐条一致。\n"
            + "好处：消除每次调用一次的 Substring 子串分配。\n"
            + "安全网：Gate 关闭、name 为 null（原版会抛空引用）、任何异常一律回落原生执行。";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(
                typeof(ShaderMetadataParser),
                "TryGetTextureST",
                new[] { typeof(string), typeof(List<MaterialTextureSlot>), typeof(int).MakeByRefType() });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法在运行期解析，故显式挂补丁（Core 的安装序会优先调用本方法）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9325).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        // 返回 true = 已接管（result 即原版应返回的值，textureResourceSlot 已按原版写回）；
        // 返回 false = 本实现不接管，交还原版执行。
        private static bool Apply(string name, List<MaterialTextureSlot> textureSlots, ref int textureResourceSlot, out bool result)
        {
            result = false;
            if (name == null) return false; // 原版会在 EndsWith 抛空引用：交还原生以保持逐字行为
            int len = name.Length;
            if (len < 3 || name[len - 3] != '_' || name[len - 2] != 'S' || name[len - 1] != 'T')
            {
                // 原版早退分支：后缀不是 _ST => 回写 0 并返回 false（该路径本就零分配，直算省一次调用）。
                textureResourceSlot = 0;
                return true;
            }
            ReadOnlySpan<char> wanted = name.AsSpan(0, len - 3);
            List<MaterialTextureSlot>.Enumerator e = textureSlots.GetEnumerator();
            while (e.MoveNext())
            {
                MaterialTextureSlot slot = e.Current;
                string prop = slot.PropertyName;
                if (prop == null) continue; // 原版 String.Equals(null, wanted, Ordinal) 恒 false（wanted 非 null）
                if (prop.AsSpan().Equals(wanted, StringComparison.Ordinal))
                {
                    textureResourceSlot = slot.ResourceSlot;
                    result = true;
                    return true;
                }
            }
            textureResourceSlot = 0;
            return true;
        }

        private static bool Prefix(string name, List<MaterialTextureSlot> textureSlots, ref int textureResourceSlot, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                bool result;
                if (!Apply(name, textureSlots, ref textureResourceSlot, out result)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = result;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9325", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        
        private static int CountToken(byte[] il, int token)
        {
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == (byte)(token & 0xFF)
                    && il[i + 1] == (byte)((token >> 8) & 0xFF)
                    && il[i + 2] == (byte)((token >> 16) & 0xFF)
                    && il[i + 3] == (byte)((token >> 24) & 0xFF)) n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9325 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9325 目标方法缺失：ShaderMetadataParser::TryGetTextureST(string, List<MaterialTextureSlot>, ref int)";
            if (!targetMethod.IsStatic)
                return "G9325 目标极性错误：TryGetTextureST 应为静态方法（不得按实例方法绑定 __instance）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9325 目标返回类型异常：要求 bool";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 3
                || ps[0].ParameterType != typeof(string)
                || ps[1].ParameterType != typeof(List<MaterialTextureSlot>)
                || ps[2].ParameterType != typeof(int).MakeByRefType())
                return "G9325 目标签名异常：要求 (string, List<MaterialTextureSlot>, ref int)";
            if (ps[0].Name != "name" || ps[1].Name != "textureSlots" || ps[2].Name != "textureResourceSlot")
                return "G9325 目标形参名异常（补丁按名绑定，不符即静默挂 0 个）："
                    + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name;

            PropertyInfo pn = typeof(MaterialTextureSlot).GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public);
            PropertyInfo rs = typeof(MaterialTextureSlot).GetProperty("ResourceSlot", BindingFlags.Instance | BindingFlags.Public);
            if (pn == null || rs == null)
                return "G9325 宿主成员缺失：MaterialTextureSlot.PropertyName / ResourceSlot";
            MethodInfo getProp = pn.GetGetMethod();
            MethodInfo getRes = rs.GetGetMethod();
            if (getProp == null || getRes == null || getProp.IsStatic || getRes.IsStatic)
                return "G9325 宿主成员极性错误：PropertyName / ResourceSlot 的 getter 应为实例方法";

            MethodBody body = mi.GetMethodBody();
            if (body == null)
                return "G9325 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0)
                return "G9325 目标 IL 不可读";
            // 结构自校准（实测：5 个局部变量、1 个 finally 子句 = foreach 的 try-finally）。
            if (body.LocalVariables.Count != 5)
                return "G9325 目标局部变量数=" + body.LocalVariables.Count + "，要求 5（原体形态已变，Prefix 假设失效）";
            if (body.ExceptionHandlingClauses.Count != 1)
                return "G9325 目标异常子句数=" + body.ExceptionHandlingClauses.Count + "，要求 1（foreach 的 finally）";
            int nProp = CountToken(il, getProp.MetadataToken);
            int nRes = CountToken(il, getRes.MetadataToken);
            if (nProp != 1 || nRes != 1)
                return "G9325 目标 IL 内 get_PropertyName=" + nProp + " 次 / get_ResourceSlot=" + nRes
                    + " 次，要求各 1 次（本实现逐槽只读这两个成员）";

            // 对跑自校准：Span 序数比较必须与 String.Equals(Ordinal) 逐例一致（含空串、非 ASCII、代理对、组合字符）。
            string[] probes = { "", "a", "ab", "_ST", "vec2", "Aa", "aa", "\u00e9", "e\u0301", "\u0130", "\ud83d\ude00" };
            for (int i = 0; i < probes.Length; i++)
            {
                for (int j = 0; j < probes.Length; j++)
                {
                    bool expect = string.Equals(probes[i], probes[j], StringComparison.Ordinal);
                    bool actual = probes[i].AsSpan().Equals(probes[j].AsSpan(), StringComparison.Ordinal);
                    if (expect != actual)
                        return "G9325 序数比较自校准不通过：probe[" + i + "] vs probe[" + j + "] 期望 " + expect + " 实测 " + actual;
                }
            }

            MethodInfo mPre = typeof(G9325).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9325 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 4
                || pp[0].ParameterType != typeof(string)
                || pp[1].ParameterType != typeof(List<MaterialTextureSlot>)
                || pp[2].ParameterType != typeof(int).MakeByRefType()
                || pp[3].ParameterType != typeof(bool).MakeByRefType())
                return "G9325 Prefix 签名异常：要求 bool Prefix(string, List<MaterialTextureSlot>, ref int, ref bool)";
            if (pp[0].Name != "name" || pp[1].Name != "textureSlots" || pp[2].Name != "textureResourceSlot" || pp[3].Name != "__result")
                return "G9325 Prefix 形参名异常：须与宿主逐字一致并含 __result";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9325 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
