using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    // S1_P010 / G9026：Verse.ProfilerUI.ProfilerTreeModel::SelectedThreadIds() -> int[]
    
    
    //
    
    
    
    
    
    
    
    //   ⇒ 未变路径上 get_Version / get_SelectionVersion 各被读 2 次（比较一次、赋值一次）。
    //   调用点计数（按 S062IlScan 统计）：get_Version=2、get_SelectionVersion=2、get_AllSelected=1、
    
    //
    // 机制：Prefix hoist 版本读取——只读一次 Version / SelectionVersion 到局部变量，与实例字段
    //   submittedThreadVersion / submittedSelectionVersion 比对；两者都未变时直接给出
    
    //   版本有变则 return true，原体照旧执行（重建、排序、SequenceEqual、ToArray 全部不动）。
    // 快速访问器：静态属性经 Delegate.CreateDelegate 变成 Func<int>，三个实例字段经
    
    //
    // 严格等价性：原体第一分支的判定条件与本 Prefix 完全相同（同一对属性、同一对字段），
    //   命中时原体返回的就是 submittedThreadIds 本体 ⇒ 返回值逐位相同；本 Prefix 不写任何字段，
    //   未命中时原体从第一行起完整执行 ⇒ 版本字段写入值与返回值均不变。
    // 影子校验：每 300 次命中放行一次原体，Postfix 把原版返回值与本模块预测比对（先比引用、再比内容），
    //   不一致即 Block。
    // 安全阀：Gate.CanUse 为假、任一访问器缺失、任何异常 ⇒ fallbacks++ 并 return true，由原体执行。
    [LeanModule("G9026", "选中线程版本读取去重", 1, HostGen.V17), HarmonyPatch]
    public static class G9026
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（820）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 817;

        public const string ContractId = "G9026.ProfilerUI.selectedthreadids-versionhoist.v1";

        public const string ContractDescription =
            "挂 Verse.ProfilerUI.ProfilerTreeModel::SelectedThreadIds@0x06003EBF（Prefix，hoist 版本读取）。\n" +
            "消除的成本：未变路径上 get_Version 与 get_SelectionVersion 各被读 2 次（比较一次、赋值一次）中的重复读取。\n" +
            "做法：Prefix 只读一次 Version / SelectionVersion 与两个实例版本字段比对；都未变时\n" +
            "  __result = submittedThreadIds 并跳过原体。版本有变则放行原体，重建/排序/去重/ToArray 全不动。\n" +
            "等价依据：原体第一分支的判定条件与本 Prefix 逐字相同，命中时原体返回的也是 submittedThreadIds 本体；\n" +
            "  本 Prefix 不写任何字段，未命中时原体从第一行完整执行。\n" +
            "影子校验：每 300 次命中放行一次原体，Postfix 比对原版返回值与本模块预测（先比引用、再比内容），不一致即 Block。\n" +
            "安全阀：Gate.CanUse 为假 / 访问器缺失 / 任何异常 ⇒ 记 fallback 并 return true 交还原体。\n" +
            "锚点：codeSize=...、get_Version=2、get_SelectionVersion=2、get_AllSelected=1、get_Entries=1（RimWorld 1.7 IL 实读）。";

        private const int ShadowEvery = 300;

        private static readonly BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        private static Type TreeModelType;
        private static Type RegistryType;
        private static MethodInfo MSelectedThreadIds;
        private static FieldInfo SubmittedThreadVersionField;
        private static FieldInfo SubmittedSelectionVersionField;
        private static FieldInfo SubmittedThreadIdsField;
        private static PropertyInfo VersionProp;
        private static PropertyInfo SelectionVersionProp;

        private static Func<int> GetVersion;
        private static Func<int> GetSelectionVersion;
        private static Func<ProfilerTreeModel, int> GetSubmittedThreadVersion;
        private static Func<ProfilerTreeModel, int> GetSubmittedSelectionVersion;
        private static Func<ProfilerTreeModel, int[]> GetSubmittedThreadIds;

        private static bool resolved;

        private static long hits;
        private static long passthrough;
        private static long fallbacks;
        private static long shadowChecked;
        private static long shadowMismatch;
        private static int shadowTick;

        [ThreadStatic] private static bool shadowHas;
        [ThreadStatic] private static int[] shadowPredicted;

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                TreeModelType = typeof(ProfilerTreeModel);
                MSelectedThreadIds = AccessTools.Method(TreeModelType, "SelectedThreadIds", Type.EmptyTypes);
                SubmittedThreadVersionField = TreeModelType.GetField("submittedThreadVersion", InstanceFlags);
                SubmittedSelectionVersionField = TreeModelType.GetField("submittedSelectionVersion", InstanceFlags);
                SubmittedThreadIdsField = TreeModelType.GetField("submittedThreadIds", InstanceFlags);
                RegistryType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerThreadRegistry");
                if (RegistryType != null)
                {
                    VersionProp = RegistryType.GetProperty("Version", StaticFlags);
                    SelectionVersionProp = RegistryType.GetProperty("SelectionVersion", StaticFlags);
                    GetVersion = MakeStaticIntGetter(VersionProp);
                    GetSelectionVersion = MakeStaticIntGetter(SelectionVersionProp);
                }
                if (SubmittedThreadVersionField != null)
                    GetSubmittedThreadVersion = MakeIntGetter(SubmittedThreadVersionField);
                if (SubmittedSelectionVersionField != null)
                    GetSubmittedSelectionVersion = MakeIntGetter(SubmittedSelectionVersionField);
                if (SubmittedThreadIdsField != null)
                    GetSubmittedThreadIds = MakeIntArrayGetter(SubmittedThreadIdsField);
                resolved = MSelectedThreadIds != null && GetVersion != null && GetSelectionVersion != null &&
                           GetSubmittedThreadVersion != null && GetSubmittedSelectionVersion != null &&
                           GetSubmittedThreadIds != null;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9026", e);
                resolved = false;
            }
        }

        private static Func<int> MakeStaticIntGetter(PropertyInfo p)
        {
            MethodInfo g = p == null ? null : p.GetGetMethod(true);
            if (g == null || !g.IsStatic || g.ReturnType != typeof(int)) return null;
            return (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), g);
        }

        private static Func<ProfilerTreeModel, int> MakeIntGetter(FieldInfo f)
        {
            DynamicMethod dm = new DynamicMethod("G9026_get_" + f.Name, typeof(int),
                new Type[] { typeof(ProfilerTreeModel) }, f.DeclaringType, true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, f);
            il.Emit(OpCodes.Ret);
            return (Func<ProfilerTreeModel, int>)dm.CreateDelegate(typeof(Func<ProfilerTreeModel, int>));
        }

        private static Func<ProfilerTreeModel, int[]> MakeIntArrayGetter(FieldInfo f)
        {
            DynamicMethod dm = new DynamicMethod("G9026_get_" + f.Name, typeof(int[]),
                new Type[] { typeof(ProfilerTreeModel) }, f.DeclaringType, true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, f);
            il.Emit(OpCodes.Ret);
            return (Func<ProfilerTreeModel, int[]>)dm.CreateDelegate(typeof(Func<ProfilerTreeModel, int[]>));
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return MSelectedThreadIds != null ? new MethodBase[] { MSelectedThreadIds } : new MethodBase[0];
        }

        [HarmonyPatch]
        private static class SelectedThreadIdsPatch
        {
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            [HarmonyPrefix]
            private static bool Prefix(ProfilerTreeModel __instance, ref int[] __result)
            {
                return Prefix_SelectedThreadIds(__instance, ref __result);
            }

            [HarmonyPostfix]
            private static void Postfix(ref int[] __result, bool __runOriginal)
            {
                if (!__runOriginal || State == null || !State.Active) return;
                Postfix_Shadow(ref __result, __runOriginal);
            }
        }

        public static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(SelectedThreadIdsPatch)).Patch();
        }

        private static bool Prefix_SelectedThreadIds(ProfilerTreeModel __instance, ref int[] __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            shadowHas = false;
            try
            {
                if (__instance == null || GetVersion == null || GetSelectionVersion == null ||
                    GetSubmittedThreadVersion == null || GetSubmittedSelectionVersion == null ||
                    GetSubmittedThreadIds == null)
                    { if (meter) ModuleProbe.Miss(Slot); return true; }
                int version = GetVersion();
                int selectionVersion = GetSelectionVersion();
                int submittedVersion = GetSubmittedThreadVersion(__instance);
                int submittedSelection = GetSubmittedSelectionVersion(__instance);
                if (version == submittedVersion && selectionVersion == submittedSelection)
                {
                    int[] ids = GetSubmittedThreadIds(__instance);
                    if (++shadowTick >= ShadowEvery)
                    {
                        shadowTick = 0;
                        shadowPredicted = ids;
                        shadowHas = true;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    __result = ids;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                passthrough++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9026", e);
                fallbacks++;
                return true;
            }
        }

        private static void Postfix_Shadow(ref int[] __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!shadowHas) return;
            shadowHas = false;
            int[] predicted = shadowPredicted;
            shadowPredicted = null;
            shadowChecked++;
            bool same = ReferenceEquals(predicted, __result) ||
                        (predicted != null && __result != null && new ReadOnlySpan<int>(predicted).SequenceEqual(__result));
            if (!same)
            {
                shadowMismatch++;
                Gate.Block(State, "G9026 影子校验不一致：hoist 预测与原版返回值不同");
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9026 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (TreeModelType == null)
                return "G9026 目标类型缺失：Verse.ProfilerUI.ProfilerTreeModel";
            if (MSelectedThreadIds == null)
                return "G9026 目标方法缺失：SelectedThreadIds()";
            if (MSelectedThreadIds.IsStatic)
                return "G9026 目标极性错误：SelectedThreadIds 应为实例方法";
            if (MSelectedThreadIds.ReturnType != typeof(int[]))
                return "G9026 目标返回类型异常：" + MSelectedThreadIds.ReturnType;
            if (MSelectedThreadIds.GetParameters().Length != 0)
                return "G9026 目标签名异常：要求无参";
            if (SubmittedThreadVersionField == null || SubmittedSelectionVersionField == null || SubmittedThreadIdsField == null)
                return "G9026 反射字段缺失：submittedThreadVersion / submittedSelectionVersion / submittedThreadIds";
            if (SubmittedThreadVersionField.IsStatic || SubmittedSelectionVersionField.IsStatic || SubmittedThreadIdsField.IsStatic)
                return "G9026 反射字段极性错误：三个字段都应为实例字段";
            if (SubmittedThreadVersionField.FieldType != typeof(int) ||
                SubmittedSelectionVersionField.FieldType != typeof(int) ||
                SubmittedThreadIdsField.FieldType != typeof(int[]))
                return "G9026 反射字段类型异常：要求 int / int / int[]";
            if (RegistryType == null)
                return "G9026 注册表类型缺失：Verse.ProfilerUI.ProfilerThreadRegistry";
            if (VersionProp == null || SelectionVersionProp == null)
                return "G9026 注册表版本属性缺失：Version / SelectionVersion";
            MethodInfo vg = VersionProp.GetGetMethod(true);
            MethodInfo sg = SelectionVersionProp.GetGetMethod(true);
            if (vg == null || !vg.IsStatic || vg.ReturnType != typeof(int))
                return "G9026 Version 极性/类型错误：应为静态 int 属性";
            if (sg == null || !sg.IsStatic || sg.ReturnType != typeof(int))
                return "G9026 SelectionVersion 极性/类型错误：应为静态 int 属性";
            if (GetVersion == null || GetSelectionVersion == null || GetSubmittedThreadVersion == null ||
                GetSubmittedSelectionVersion == null || GetSubmittedThreadIds == null)
                return "G9026 快速访问器构建失败（委托为 null）";
            MethodInfo mPre = typeof(G9026).GetMethod("Prefix_SelectedThreadIds", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9026 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 2 ||
                pp[0].ParameterType != typeof(ProfilerTreeModel) ||
                pp[1].ParameterType != typeof(int[]).MakeByRefType())
                return "G9026 Prefix 签名异常：要求 bool Prefix(ProfilerTreeModel __instance, ref int[] __result)";
            MethodInfo mPost = typeof(G9026).GetMethod("Postfix_Shadow", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null)
                return "G9026 Postfix 影子校验方法缺失";
            ParameterInfo[] po = mPost.GetParameters();
            if (mPost.ReturnType != typeof(void) || po.Length != 2 || po[0].ParameterType != typeof(int[]).MakeByRefType() || po[1].ParameterType != typeof(bool))
                return "G9026 Postfix 签名异常：要求 Postfix(ref int[] __result, bool __runOriginal)";
            int cs = S062IlScan.CodeSize(MSelectedThreadIds);
            if (cs != 230)
                return "G9026 SelectedThreadIds codeSize=" + cs + "，要求 230";
            int gv = S062IlScan.CountCall(MSelectedThreadIds, "get_Version", "ProfilerThreadRegistry");
            if (gv != 2)
                return "G9026 SelectedThreadIds 的 get_Version=" + gv + "，要求 2（比较 1 + 赋值 1）";
            int gs = S062IlScan.CountCall(MSelectedThreadIds, "get_SelectionVersion", "ProfilerThreadRegistry");
            if (gs != 2)
                return "G9026 SelectedThreadIds 的 get_SelectionVersion=" + gs + "，要求 2（比较 1 + 赋值 1）";
            int ga = S062IlScan.CountCall(MSelectedThreadIds, "get_AllSelected", "ProfilerThreadRegistry");
            if (ga != 1)
                return "G9026 SelectedThreadIds 的 get_AllSelected=" + ga + "，要求 1";
            int ge = S062IlScan.CountCall(MSelectedThreadIds, "get_Entries", "ProfilerThreadRegistry");
            if (ge != 1)
                return "G9026 SelectedThreadIds 的 get_Entries=" + ge + "，要求 1";
            return null;
        }

        public static void Clear()
        {
            hits = passthrough = fallbacks = shadowChecked = shadowMismatch = 0;
            shadowTick = 0;
            shadowHas = false;
            shadowPredicted = null;
        }

        public static string Report()
        {
            return "G9026 hits=" + hits + " passthrough=" + passthrough + " fallbacks=" + fallbacks +
                   " shadow=" + shadowChecked + "/" + shadowMismatch;
        }
    }
}
