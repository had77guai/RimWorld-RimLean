// ============================================================================
// G9024 · Verse.ProfilerUI.ProfilerTreeModel::EmitPathLevel(Row[], ulong, int)
//   ExactKey : Assembly-CSharp::Verse.ProfilerUI.ProfilerTreeModel::EmitPathLevel(

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : WARM_TICK / VC-W13R-PROFILER_UI_TREE_MODEL_SCAN

// ============================================================================




//   循环    区间 [val.Item1, val.Item2)：


//               childRangesByParentKey.ContainsKey(row.pathKey)         // ← 第 1 次哈希查找

//                                                                      // ← 递归入口再 TryGetValue = 第 2 次
//   ⇒ 对同一个 row.pathKey，同一轮内做了两次字典查找，而第二次要的 out 区间值
//     本来就能由第一次查找得到。
//
// 【改造 · 缓存 out 区间 + 以区间下界直接起循环 + 栈上值传递】
//   Prefix 先取一次父键区间，再交给私有 helper EmitRange(...)；helper 内用
//   TryGetValue(row.pathKey, out childRange) 一次查找同时得到「是否存在」与「子区间」，
//   命中即以 childRange 递归，不再回到原方法入口重查。
//   递归仍保持一行一层的深度（与原方法同层数），不引入任何跨帧结构。
//   ⚠ 只允许跨调用命中、不允许同一调用链内重入命中：缓存值随参数显式下传、
//     不放在字段里，故不存在「一次命中把整棵子树跳过」的可能。
//
// 【严格等价性（6 维零差异）】
//   顺序：emitTarget 追加顺序、row.depth 赋值、MarkExpanded 调用点逐项相同。
//   集合：MarkExpanded 只写 row.expanded 与 expandedKeys，不改 childRangesByParentKey；
//         故 ContainsKey 与紧随其后的递归 TryGetValue 之间字典不变 ⇒ 合并成一次查找等价。
//   Rand：无。线程：Unity 主线程。
//   写入面：只写调用方 emitTarget / expandedKeys / row 本身。
//   悬空：区间是栈上 ValueTuple，不跨帧。存档：不触碰 Scribe。
//   异常：helper 与原方法同序追加/赋值，抛出时已发生的副作用集合相同；且 catch 一律
//         重抛、不重跑原方法（否则 emitTarget 会重复追加、depth 会被多重写）。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9024", "性能分析器路径发射合并同键双次字典查找", 1, HostGen.V17)]
    public static class G9024
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（818）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 817;
        public const string ContractId = "G9024.ProfilerUI.EmitPathLevelSingleLookup.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::Verse.ProfilerUI.ProfilerTreeModel::EmitPathLevel(Row[],ulong,int)@0x06003EE9；" +
            "Prefix 取一次父键区间后交给 helper，helper 用一次 TryGetValue 同时得到子键存在性与子区间并据此递归，" +
            "取代原版对同一 row.pathKey 的 ContainsKey + 递归入口 TryGetValue 两次查找；" +
            "emitTarget 追加顺序、depth 赋值与 MarkExpanded 调用点逐项不变，行为严格等价；" +
            "异常一律重抛不重跑。仅在宿主 IL 长度 ... 且代际为 V17 时安装。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo markExpandedMethod;
        private static FieldInfo childRangesField;
        private static FieldInfo emitTargetField;
        private static Action<ProfilerTreeModel, ProfilerTreeModel.Row> markExpanded;
        private static string resolveError;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long calls;
        private static long shadowChecks;
        private static long shadowMismatches;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(ProfilerTreeModel), "EmitPathLevel",
                    new[] { typeof(ProfilerTreeModel.Row[]), typeof(ulong), typeof(int) });
                childRangesField = AccessTools.Field(typeof(ProfilerTreeModel), "childRangesByParentKey");
                emitTargetField = AccessTools.Field(typeof(ProfilerTreeModel), "emitTarget");
                markExpandedMethod = AccessTools.Method(
                    typeof(ProfilerTreeModel), "MarkExpanded", new[] { typeof(ProfilerTreeModel.Row) });
                prefixMethod = typeof(G9024).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                // 开放实例委托：一次绑定，之后每次调用只付一次委托调用，不用每次反射 Invoke。
                if (markExpandedMethod != null && !markExpandedMethod.IsStatic)
                {
                    markExpanded = (Action<ProfilerTreeModel, ProfilerTreeModel.Row>)Delegate.CreateDelegate(
                        typeof(Action<ProfilerTreeModel, ProfilerTreeModel.Row>), markExpandedMethod);
                }
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        //   否则回落到属性驱动 CreateClassProcessor；本类不带 [HarmonyPatch] 属性，
        //   属性驱动路径会抛 HarmonyException「Patching exception in method null」⇒ 必须显式提供。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9024 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9024 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9024 目标方法缺失 EmitPathLevel(Row[], ulong, int)";
            if (targetMethod.IsStatic) return "G9024 目标方法必须是实例方法（当前为静态，绑定形态会整体错位）";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 3) return "G9024 目标形参个数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(ProfilerTreeModel.Row[])) return "G9024 首参类型不符：" + hp[0].ParameterType;
            if (hp[1].ParameterType != typeof(ulong)) return "G9024 次参类型不符：" + hp[1].ParameterType;
            if (hp[2].ParameterType != typeof(int)) return "G9024 三参类型不符：" + hp[2].ParameterType;
            if (childRangesField == null) return "G9024 反射字段缺失 childRangesByParentKey";
            if (childRangesField.IsStatic) return "G9024 childRangesByParentKey 必须是实例字段";
            if (emitTargetField == null) return "G9024 反射字段缺失 emitTarget";
            if (emitTargetField.IsStatic) return "G9024 emitTarget 必须是实例字段";
            if (markExpandedMethod == null) return "G9024 反射方法缺失 MarkExpanded(Row)";
            if (markExpandedMethod.IsStatic) return "G9024 MarkExpanded 必须是实例方法";
            if (markExpanded == null) return "G9024 MarkExpanded 开放实例委托创建失败";
            if (prefixMethod == null) return "G9024 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9024 Prefix 必须返回 bool";
            ParameterInfo[] pp = prefixMethod.GetParameters();
            // 形参名机械闸：补丁框架对普通形参只按名字绑定，名字或类型不符即整组静默挂 0 个。
            for (int i = 0; i < hp.Length; i++)
            {
                bool bound = false;
                for (int j = 0; j < pp.Length; j++)
                {
                    if (pp[j].Name == hp[i].Name && pp[j].ParameterType == hp[i].ParameterType) { bound = true; break; }
                }
                if (!bound) return "G9024 Prefix 形参绑定不符：" + hp[i].Name + "(" + hp[i].ParameterType + ") 无同名同型形参";
            }
            bool hasInstance = false;
            for (int j = 0; j < pp.Length; j++)
            {
                if (pp[j].Name == "__instance" && pp[j].ParameterType == typeof(ProfilerTreeModel)) { hasInstance = true; break; }
            }
            if (!hasInstance) return "G9024 Prefix 缺少 __instance(ProfilerTreeModel) 绑定";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9024 目标 IL 读取失败：" + err;
            if (codeSize != 118) return "G9024 目标 IL 长度漂移：期望 ...，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        // 补丁实现：Prefix 接管整棵递归（返回 false = 不再执行原方法）。
        private static bool Prefix(ProfilerTreeModel __instance, ProfilerTreeModel.Row[] rows, ulong parentKey, int depth)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // __instance 不可能为空；rows 为空时原方法有两种表现（键未命中则静默返回、
            // 命中则在 rows[i] 抛 NullReferenceException），一律交还原方法逐字保持一致。
            if (__instance == null || rows == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (markExpanded == null || childRangesField == null || emitTargetField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Dictionary<ulong, ValueTuple<int, int>> ranges =
                    childRangesField.GetValue(__instance) as Dictionary<ulong, ValueTuple<int, int>>;
                if (ranges == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ValueTuple<int, int> range;
                
                if (!ranges.TryGetValue(parentKey, out range)) { hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                List<ProfilerTreeModel.Row> target = emitTargetField.GetValue(__instance) as List<ProfilerTreeModel.Row>;
                if (target == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool shadow = (++calls % 300) == 0;
                EmitRange(__instance, rows, ranges, target, range.Item1, range.Item2, depth, shadow);
                hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9024", e);
                guardedFallbacks++;
                // ⛔ 不 return true 回落：emitTarget 已追加若干行、depth 已写、expandedKeys 已动，
                //    重跑会重复发射并多重写 ⇒ 重抛，保持与原方法相同的异常类型与终态。
                throw;
            }
        }

        // 区间版递归：与 EmitPathLevel 逐指令同序，只把「先 ContainsKey 再递归重查」
        // 合并成一次 TryGetValue，并用它的 out 区间直接递归。
        private static void EmitRange(
            ProfilerTreeModel inst,
            ProfilerTreeModel.Row[] rows,
            Dictionary<ulong, ValueTuple<int, int>> ranges,
            List<ProfilerTreeModel.Row> target,
            int start,
            int end,
            int depth,
            bool shadow)
        {
            for (int i = start; i < end; i++)
            {
                ProfilerTreeModel.Row row = rows[i];
                row.depth = depth;
                target.Add(row);
                bool hasChild = false;
                ValueTuple<int, int> childRange = default(ValueTuple<int, int>);
                // 与原版同序：先 IsValid，再查字典（原版是短路 &&）。
                if (row.labelId.IsValid)
                {
                    hasChild = ranges.TryGetValue(row.pathKey, out childRange);
                    if (shadow)
                    {
                        // 影子校验（1/300 次调用，随调用链下传）：直接对照被替换前的
                        //   「ContainsKey + 递归 TryGetValue」两次查找，二者必须同真同值。
                        shadowChecks++;
                        bool contains = ranges.ContainsKey(row.pathKey);
                        ValueTuple<int, int> again;
                        bool againFound = ranges.TryGetValue(row.pathKey, out again);
                        if (contains != hasChild || againFound != hasChild || (hasChild && !again.Equals(childRange)))
                            shadowMismatches++;
                    }
                }
                if (hasChild)
                {
                    markExpanded(inst, row);
                    EmitRange(inst, rows, ranges, target, childRange.Item1, childRange.Item2, depth + 1, shadow);
                }
            }
        }

        public static string Report()
        {
            return "G9024 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " shadowChecks=" + shadowChecks + " shadowMismatches=" + shadowMismatches
                 + " active=" + (State != null && State.Active);
        }
    }
}
