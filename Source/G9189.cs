// ============================================================================
// G9189 · 世界地点生成器：分组字典/列表的扩容重分配消除

//
// 当前程序集实读（Assembly-CSharp.dll，rid=57113，STATIC=False，实例构造器）：

//   结构：base(world) → 按 world.PlanetCoverage 分档取 3/8/12/20 → 写实例字段 →
//         遍历 DefDatabase<GeneratedLocationDef>.AllDefsListForReading（local3 即 GeneratedLocationDef），
//         对每个 def 再遍历 def.LayerDefs（属性，底层字段 layerDefs），
//         以 layer 为键查静态分组字典，缺失则 new List 并写回，随后 list.Add(def)。
//   实读结论：该 AllDefsListForReading 在方法体内只被调用**一次**，不存在「重复枚举 DefDatabase」；
//   真正可消除的是每个新键的 List 对象及其后续扩容重分配。
//
// 本模块：Prefix 先按同一枚举把每个键的出现次数数出来（计数表 [ThreadStatic] 复用、Clear 复位），
// 再对字典里尚不存在的键预建**精确容量**的 List。原方法随后照常执行，
// 其 TryGetValue 全部命中、Add 不再触发扩容 ⇒ 只省下扩容重分配，分组结果逐项不变。
// 类型全部运行时实测（非泛型 IDictionary/IEnumerable + 反射建表），不硬编码泛型实参。
// 安全阀：State 未激活 / 非主线程 / 类型关系不符 / 任何异常 ⇒ 立即放行原方法（不改任何状态）。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using World = RimWorld.Planet.World;

namespace RimLean
{
    [LeanModule("G9189", "世界地点分组预留容量", 1, HostGen.V17)]
    public static class G9189
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（597）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 596;
        public const string ContractId = "G9189.VC-RH-WORLD_PLANET_GEN_TRAVERSAL.location-generator-ctor-presize.v1";
        public const string ContractDescription =
            "承载  ExactKey：世界组件 WorldComponent_LocationGenerator 构造期把 GeneratedLocationDef 按 LayerDefs 分组进静态字典。\n"
            + "消除成本路径：对每个新键的 List 扩容重分配（List 首次 Add 即分配 4 槽数组、超限再翻倍重拷）。\n"
            + "做法：Prefix 按同一枚举统计每个键的出现次数，仅对字典中尚不存在的键预建精确容量的空 List。\n"
            + "严格等价依据：预建的 List 为空，原方法随后的 Add 顺序与内容一字不改，最终分组结果逐项同序；\n"
            + "不新建键、不改已有键的列表、不替换字典对象本身。\n"
            + "安全阀：类型关系不符、非主线程、任何异常一律直接放行原方法。\n"
            + "覆盖说明（部分覆盖）：Def 枚举本体与原方法的分组写入是必需算力，本模块不消除。";

        // 当前程序集实读结构指纹。
        private const int ExpectedIlSize = 203;
        private const int ExpectedLocals = 7;
        private const int ExpectedExceptionClauses = 2;

        private static MethodBase targetMethod;
        private static FieldInfo layerDictField;
        private static PropertyInfo layerDefsProperty;
        private static bool resolved;

        [ThreadStatic] private static Dictionary<object, int> countsScratch;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                ConstructorInfo[] ctors = typeof(WorldComponent_LocationGenerator).GetConstructors(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < ctors.Length; i++)
                {
                    ParameterInfo[] ps = ctors[i].GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(World)) continue;
                    if (targetMethod != null) { targetMethod = null; break; }
                    targetMethod = ctors[i];
                }
                FieldInfo[] fields = typeof(WorldComponent_LocationGenerator).GetFields(
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < fields.Length; i++)
                {
                    Type ft = fields[i].FieldType;
                    if (!ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(Dictionary<,>)) continue;
                    Type[] ga = ft.GetGenericArguments();
                    if (!ga[1].IsGenericType || ga[1].GetGenericTypeDefinition() != typeof(List<>)) continue;
                    if (layerDictField != null) { layerDictField = null; break; }
                    layerDictField = fields[i];
                }
                layerDefsProperty = typeof(GeneratedLocationDef).GetProperty(
                    "LayerDefs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9189", e);
                targetMethod = null;
                layerDictField = null;
                layerDefsProperty = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || layerDictField == null) return;
            MethodInfo prefix = typeof(G9189).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9189 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9189 目标 WorldComponent_LocationGenerator..ctor(World) 缺失或不唯一";
            if (targetMethod.IsStatic) return "G9189 目标应为实例构造器，实读为静态";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(World))
                return "G9189 目标形参不是单个 World";
            if (layerDictField == null)
                return "G9189 静态分组字典字段缺失或不是 Dictionary<,> 且值类型为 List<>";
            if (!layerDictField.IsStatic) return "G9189 分组字典字段不是静态字段";
            Type[] dictArgs = layerDictField.FieldType.GetGenericArguments();
            if (dictArgs[1].GetGenericArguments()[0] != typeof(GeneratedLocationDef))
                return "G9189 分组字典值不是 List<GeneratedLocationDef>";
            if (layerDefsProperty == null)
                return "G9189 GeneratedLocationDef.LayerDefs 属性缺失";
            Type propType = layerDefsProperty.PropertyType;
            if (propType.IsGenericType)
            {
                Type[] propArgs = propType.GetGenericArguments();
                if (propArgs.Length == 1 && propArgs[0] != dictArgs[0])
                    return "G9189 分组字典键类型与 LayerDefs 元素类型不一致";
            }
            MethodInfo prefix = typeof(G9189).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9189 Prefix 方法签名异常";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9189 目标无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9189 目标 IL 不可读";
            if (il.Length != ExpectedIlSize) return "G9189 目标 IL 尺寸=" + il.Length + "，要求 " + ExpectedIlSize;
            if (body.LocalVariables.Count != ExpectedLocals)
                return "G9189 目标局部变量数=" + body.LocalVariables.Count + "，要求 " + ExpectedLocals;
            if (body.ExceptionHandlingClauses.Count != ExpectedExceptionClauses)
                return "G9189 目标异常处理子句数=" + body.ExceptionHandlingClauses.Count + "，要求 " + ExpectedExceptionClauses;
            return null;
        }

        private static bool Prefix(World world)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || !Gate.MainThread) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (layerDictField == null || world == null) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                IDictionary dict = layerDictField.GetValue(null) as IDictionary;
                if (dict == null) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                IReadOnlyList<GeneratedLocationDef> defs = DefDatabase<GeneratedLocationDef>.AllDefsListForReading;
                if (defs == null || defs.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Dictionary<object, int> counts = countsScratch;
                if (counts == null) { counts = new Dictionary<object, int>(); countsScratch = counts; }
                counts.Clear();

                for (int i = 0; i < defs.Count; i++)
                {
                    GeneratedLocationDef def = defs[i];
                    if (def == null) continue;
                    IEnumerable layers = def.LayerDefs;
                    if (layers == null) continue;
                    foreach (object layer in layers)
                    {
                        if (layer == null) continue;
                        int seen;
                        counts.TryGetValue(layer, out seen);
                        counts[layer] = seen + 1;
                    }
                }

                Type listType = dict.GetType().GetGenericArguments()[1];
                ConstructorInfo capCtor = listType.GetConstructor(new[] { typeof(int) });
                if (capCtor == null) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                foreach (KeyValuePair<object, int> kv in counts)
                {
                    if (dict.Contains(kv.Key)) continue;
                    dict[kv.Key] = capCtor.Invoke(new object[] { kv.Value });
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot); return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9189", e);
                fallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            return "G9189 预建分组=" + hits + " 回退=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
