using System;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9305 · 材质纹理槽相等比较直连
    //
    // 补丁目标：Waylith.Rendering.MaterialTextureSlot::Equals(MaterialTextureSlot)
    
    
    //   14 次调用 = 7 字段 × (EqualityComparer<T>.Default.get_Default + Equals)；
    
    // 类型形态：public sealed 值类型（EXTENDS System.ValueType），7 个私有 init-only 字段，
    //   公开 getter 属性 ResourceSlot/Binding/PropertyName/PropertyId/VertexVisible/Kind/Default。
    //
    // 消除的成本：7 次接口 get_Default + 7 次接口 Equals（共 14 次接口派发）。
    // 机制：Prefix 按同一字段顺序展开成 && 短路链（顺序与原体一致，早退点不变）：
    
    // 严格等价：EqualityComparer<int|bool|枚举>.Default.Equals 与 == 同义；
    
    
    // 安全阀：Gate 关闭 / 解析缺失 / 任何异常 => fallbacks++ 且 return true 交还原体。
    // ======================================================================
    [LeanModule("G9305", "材质纹理槽相等比较直连", 1, HostGen.V17)]
    public static class G9305
    {
        public static ModuleState State;
        private const int Slot = 886;

        public const string ContractId = "G9305.Waylith.material-texture-slot-equals.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.MaterialTextureSlot::Equals(MaterialTextureSlot)@0x0600095E"
            + "（172B / 51 指令 / 14 次调用）逐字段用 EqualityComparer<T>.Default.Equals 比较。\n"
            + "\n"
            + "怎么保证行为不变：Prefix 按同一字段顺序展开 && 短路链；值字段用 ==（与 EqualityComparer 同义），"
            + "string 用序数比较（与 EqualityComparer<string>.Default 逐字等价，含 null 与引用相等边界）。\n"
            + "好处：省掉 7 次接口 get_Default 与 7 次接口 Equals 派发。\n"
            + "安全网：Gate 关闭、类型/成员解析缺失、任何异常一律回落原生执行。";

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
            targetMethod = AccessTools.Method(slotType, "Equals", new Type[] { slotType });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标在运行期解析，故显式挂补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9305).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool Prefix(MaterialTextureSlot __instance, MaterialTextureSlot other, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                __result = __instance.ResourceSlot == other.ResourceSlot
                        && __instance.Binding == other.Binding
                        && string.Equals(__instance.PropertyName, other.PropertyName, StringComparison.Ordinal)
                        && __instance.PropertyId == other.PropertyId
                        && __instance.VertexVisible == other.VertexVisible
                        && __instance.Kind == other.Kind
                        && __instance.Default == other.Default;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9305", e);
                fallbacks++;
                return true;
            }
        }

        
        private static int CountToken(byte[] il, int token)
        {
            byte b0 = (byte)(token & 0xFF);
            byte b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF);
            byte b3 = (byte)((token >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        private static string CheckProperty(string name, Type expected)
        {
            PropertyInfo p = slotType.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null) return "G9305 属性缺失：" + name;
            if (p.PropertyType != expected)
                return "G9305 属性类型异常：" + name + " 实测 " + p.PropertyType.Name + "，要求 " + expected.Name;
            MethodInfo g = p.GetGetMethod(false);
            if (g == null || g.IsStatic)
                return "G9305 属性极性异常：" + name + " 的 getter 应为实例方法";
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9305 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9305 目标方法缺失：MaterialTextureSlot::Equals(MaterialTextureSlot)";
            if (targetMethod.IsStatic)
                return "G9305 目标极性错误：Equals 应为实例方法（this 不占 __0，须用 __instance）";
            if (targetMethod.ReturnType != typeof(bool))
                return "G9305 目标返回类型异常：" + targetMethod.ReturnType.Name;
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != slotType)
                return "G9305 目标签名异常：要求 Equals(MaterialTextureSlot)";
            if (ps[0].Name != "other")
                return "G9305 目标形参名异常：" + ps[0].Name + "（Harmony 按名绑定，要求 other）";
            if (!slotType.IsValueType)
                return "G9305 目标类型形态异常：MaterialTextureSlot 应为值类型";

            // 结构自校准：Prefix 逐字段比较，字段数一旦变化即会漏比 => 必须封死。
            FieldInfo[] fields = slotType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fields.Length != 7)
                return "G9305 字段数=" + fields.Length + "，要求 7（比较面已变，Prefix 会漏比字段）";
            string propErr = CheckProperty("ResourceSlot", typeof(int))
                          ?? CheckProperty("Binding", typeof(int))
                          ?? CheckProperty("PropertyName", typeof(string))
                          ?? CheckProperty("PropertyId", typeof(int))
                          ?? CheckProperty("VertexVisible", typeof(bool))
                          ?? CheckProperty("Kind", typeof(MaterialTextureKind))
                          ?? CheckProperty("Default", typeof(MaterialTextureDefault));
            if (propErr != null) return propErr;

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9305 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9305 目标 IL 不可读";
            
            for (int i = 0; i < fields.Length; i++)
            {
                int n = CountToken(il, fields[i].MetadataToken);
                if (n != 2)
                    return "G9305 字段 " + fields[i].Name + " 在 IL 内出现 " + n + " 次，要求 2（两侧各读一次）";
            }

            MethodInfo mPre = typeof(G9305).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9305 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 3
                || pp[0].ParameterType != slotType
                || pp[1].ParameterType != slotType
                || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9305 Prefix 签名异常：要求 bool Prefix(MaterialTextureSlot __instance, MaterialTextureSlot other, ref bool __result)";
            if (pp[0].Name != "__instance" || pp[1].Name != "other" || pp[2].Name != "__result")
                return "G9305 Prefix 形参名异常：须为 __instance / other / __result";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9305 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}