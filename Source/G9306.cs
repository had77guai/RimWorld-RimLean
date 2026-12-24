using System;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9306 · 材质纹理槽哈希展开直算（Tier_S1_Fast · S1_P127）
    //
    // 补丁目标：Waylith.Rendering.MaterialTextureSlot::GetHashCode()
    
    
    //   14 次调用 = 7 字段 × (EqualityComparer<T>.Default.get_Default + GetHashCode)。
    //   原体逐步求值序（逐指令实读，系数与原版逐位一致）：
    
    
    
    
    
    
    
    //   字段序：ResourceSlot, Binding, PropertyName, PropertyId, VertexVisible, Kind, Default。
    //
    // 消除的成本：7 次接口 get_Default + 7 次接口 GetHashCode（共 14 次接口派发）。
    // 机制：Prefix 按上述同一求值序直接算，H 逐字段复刻 EqualityComparer<F>.Default.GetHashCode：
    
    
    // 严格等价：同字段序、同系数、同 H，算术全在 unchecked 下与 IL 的 int32 回绕一致 => 哈希码逐位相同。
    // 安全阀：Gate 关闭 / 解析缺失 / 任何异常 => fallbacks++ 且 return true 交还原体。
    // ======================================================================
    [LeanModule("G9306", "材质纹理槽哈希展开直算", 1, HostGen.V17)]
    public static class G9306
    {
        public static ModuleState State;
        private const int Slot = 887;

        public const string ContractId = "G9306.Waylith.material-texture-slot-gethashcode.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.MaterialTextureSlot::GetHashCode@0x0600095C"
            + "（155B / 47 指令 / 14 次调用）逐字段用 EqualityComparer<T>.Default.GetHashCode 累积哈希。\n"
            + "\n"
            + "怎么保证行为不变：Prefix 按原 IL 的同一求值序与同一系数（与原版逐位一致）直算，"
            + "每字段的 H 与 EqualityComparer<F>.Default.GetHashCode 同算法（string 含 null 取 0），"
            + "算术在 unchecked 下与 int32 回绕一致 => 哈希码逐位相同、字典桶分布不变。\n"
            + "好处：省掉 7 次接口 get_Default 与 7 次接口 GetHashCode 派发。\n"
            + "安全网：Gate 关闭、类型/成员解析缺失、任何异常一律回落原生执行。";

        private const int HashMul = -1521134295;

        private static Type slotType;
        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            slotType = typeof(MaterialTextureSlot);
            targetMethod = AccessTools.Method(slotType, "GetHashCode", Type.EmptyTypes);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法在运行期解析，故显式挂载补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9306).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool Prefix(MaterialTextureSlot __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                unchecked
                {
                    int h = __instance.ResourceSlot * HashMul;
                    h = (h + __instance.Binding) * HashMul;
                    string name = __instance.PropertyName;
                    h = (h + (name == null ? 0 : name.GetHashCode())) * HashMul;
                    h = (h + __instance.PropertyId) * HashMul;
                    h = (h + (__instance.VertexVisible ? 1 : 0)) * HashMul;
                    h = (h + (int)__instance.Kind) * HashMul;
                    h = h + (int)__instance.Default;
                    __result = h;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9306", e);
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

        private static string CheckProperty(string name, Type expected)
        {
            PropertyInfo p = slotType.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null) return "G9306 属性缺失：" + name;
            if (p.PropertyType != expected)
                return "G9306 属性类型异常：" + name + " 实测 " + p.PropertyType.Name + "，要求 " + expected.Name;
            MethodInfo g = p.GetGetMethod(false);
            if (g == null || g.IsStatic)
                return "G9306 属性极性异常：" + name + " 的 getter 应为实例方法";
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9306 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9306 目标方法缺失：MaterialTextureSlot::GetHashCode()";
            if (targetMethod.IsStatic)
                return "G9306 目标极性错误：GetHashCode 应为实例方法（this 不占 __0，须用 __instance）";
            if (targetMethod.ReturnType != typeof(int))
                return "G9306 目标返回类型异常：" + targetMethod.ReturnType.Name;
            if (targetMethod.GetParameters().Length != 0)
                return "G9306 目标签名异常：要求无参";
            if (!slotType.IsValueType)
                return "G9306 目标类型形态异常：MaterialTextureSlot 应为值类型";

            // 结构自校准：Prefix 逐字段复刻哈希，字段数一旦变化即会漏算 => 必须封死。
            FieldInfo[] fields = slotType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fields.Length != 7)
                return "G9306 字段数=" + fields.Length + "，要求 7（哈希面已变，Prefix 会漏算字段）";
            string propErr = CheckProperty("ResourceSlot", typeof(int))
                          ?? CheckProperty("Binding", typeof(int))
                          ?? CheckProperty("PropertyName", typeof(string))
                          ?? CheckProperty("PropertyId", typeof(int))
                          ?? CheckProperty("VertexVisible", typeof(bool))
                          ?? CheckProperty("Kind", typeof(MaterialTextureKind))
                          ?? CheckProperty("Default", typeof(MaterialTextureDefault));
            if (propErr != null) return propErr;

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9306 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9306 目标 IL 不可读";
            
            for (int i = 0; i < fields.Length; i++)
            {
                int n = CountToken(il, fields[i].MetadataToken);
                if (n != 1)
                    return "G9306 字段 " + fields[i].Name + " 在 IL 内出现 " + n + " 次，要求 1";
            }
            
            int mulCount = CountPattern(il, new byte[] { 0x20, 0x29, 0x55, 0x55, 0xA5 });
            if (mulCount != fields.Length - 1)
                return "G9306 乘法常数（与原版逐位一致）在 IL 内出现 " + mulCount + " 次，要求 " + (fields.Length - 1);

            MethodInfo mPre = typeof(G9306).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9306 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 2
                || pp[0].ParameterType != slotType
                || pp[1].ParameterType != typeof(int).MakeByRefType())
                return "G9306 Prefix 签名异常：要求 bool Prefix(MaterialTextureSlot __instance, ref int __result)";
            if (pp[0].Name != "__instance" || pp[1].Name != "__result")
                return "G9306 Prefix 形参名异常：须为 __instance / __result";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9306 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}