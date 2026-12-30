using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    // S1_P010 / G9025：Verse.ProfilerUI.ProfilerTreeModel::FindLevelRow(List<Row>, ProfilerLabelId) -> int
    
    
    //
    
    
    
    
    
    
    
    
    
    //   调用点计数（按 S062IlScan 统计）：get_Count 2（字典分支 1 + 循环头 1）、get_Item 1、op_Equality 1、
    
    //
    
    // 机制：Prefix 只接管小表路径——CollectionsMarshal.AsSpan(rows) 取一次区间视图，
    
    //   比较仍是 ProfilerLabelId::op_Equality（与原版同一个运算符，语义逐位相同）。
    //   rows.Count > 16 时直接 return true，字典快路径完全交还原体。
    //
    // 严格等价性：AsSpan 视图是同一底层数组的 [0, _size) 段，顺序与逐轮 get_Item(i) 同源同序；
    //   列表在本次调用内不被修改（Unity 主线程，调用方 EmitLevel 在外层排序完成后才按行调用），
    
    // 影子校验：每 300 次小表调用放行一次原体，Postfix 把原版返回值与本模块预测逐值比对，不一致即 Block。
    // 安全阀：Gate.CanUse 为假、rows 为 null（原版此处本就会 NRE，交还原体以保持原样）、
    //   任何异常 ⇒ fallbacks++ 并 return true，由原体执行。
    [LeanModule("G9025", "层级行查找小表改区间直取", 1, HostGen.V17), HarmonyPatch]
    public static class G9025
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（819）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 816;

        public const string ContractId = "G9025.ProfilerUI.findlevelrow-span.v1";

        public const string ContractDescription =
            "挂 Verse.ProfilerUI.ProfilerTreeModel::FindLevelRow(List<Row>, ProfilerLabelId)@0x06003EDF（Prefix，内联 hoist + Span）。\n" +
            "消除的成本：<= 16 行小表线性循环里每轮的 List::get_Count 与 List::get_Item 两次 callvirt（循环头每轮重读 Count）。\n" +
            "做法：Prefix 用 CollectionsMarshal.AsSpan(rows) 取一次视图，循环上界 span.Length、元素 span[i]，\n" +
            "  比较仍用 ProfilerLabelId::op_Equality。rows.Count > 16 的 levelLookup 字典快路径一行不动、直接放行原体。\n" +
            "等价依据：视图与逐轮 get_Item(i) 同源同序，列表在调用内不被修改；返回值仍为 int（命中下标或 -1）。\n" +
            "影子校验：每 300 次小表调用放行一次原体，Postfix 逐值比对本模块预测与原版返回值，不一致即 Block。\n" +
            "安全阀：Gate.CanUse 为假 / rows 为 null / 任何异常 ⇒ 记 fallback 并 return true 交还原体。\n" +
            "锚点：codeSize=71、36 条指令、get_Count=2、get_Item=1、op_Equality=1、TryGetValue=1（RimWorld 1.7 IL 实读）。";

        private const int ShadowEvery = 300;

        private static Type TreeModelType;
        private static MethodInfo MFindLevelRow;
        private static FieldInfo LevelLookupField;
        private static bool resolved;

        private static long hits;
        private static long passthrough;
        private static long fallbacks;
        private static long shadowChecked;
        private static long shadowMismatch;
        private static int shadowTick;

        [ThreadStatic] private static bool shadowHas;
        [ThreadStatic] private static int shadowPredicted;

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                TreeModelType = typeof(ProfilerTreeModel);
                MFindLevelRow = AccessTools.Method(TreeModelType, "FindLevelRow",
                    new Type[] { typeof(List<ProfilerTreeModel.Row>), typeof(ProfilerLabelId) });
                LevelLookupField = TreeModelType.GetField("levelLookup",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                resolved = MFindLevelRow != null && LevelLookupField != null;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9025", e);
                resolved = false;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return MFindLevelRow != null ? new MethodBase[] { MFindLevelRow } : new MethodBase[0];
        }

        [HarmonyPatch]
        private static class FindLevelRowPatch
        {
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            [HarmonyPrefix]
            private static bool Prefix(List<ProfilerTreeModel.Row> rows, ProfilerLabelId labelId, ref int __result)
            {
                return Prefix_FindLevelRow(rows, labelId, ref __result);
            }

            [HarmonyPostfix]
            private static void Postfix(ref int __result, bool __runOriginal)
            {
                if (!__runOriginal || State == null || !State.Active) return;
                Postfix_Shadow(ref __result, __runOriginal);
            }
        }

        public static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(FindLevelRowPatch)).Patch();
        }

        private static bool Prefix_FindLevelRow(List<ProfilerTreeModel.Row> rows, ProfilerLabelId labelId, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            shadowHas = false;
            try
            {
                if (rows == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rows.Count > 16) { passthrough++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Span<ProfilerTreeModel.Row> span = CollectionsMarshal.AsSpan(rows);
                int found = -1;
                for (int i = 0; i < span.Length; i++)
                {
                    if (span[i].labelId == labelId) { found = i; break; }
                }
                if (++shadowTick >= ShadowEvery)
                {
                    shadowTick = 0;
                    shadowPredicted = found;
                    shadowHas = true;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                __result = found;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9025", e);
                fallbacks++;
                return true;
            }
        }

        private static void Postfix_Shadow(ref int __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!shadowHas) return;
            shadowHas = false;
            shadowChecked++;
            if (shadowPredicted != __result)
            {
                shadowMismatch++;
                Gate.Block(State, "G9025 影子校验不一致：区间直取=" + shadowPredicted + "，原版=" + __result);
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9025 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (TreeModelType == null)
                return "G9025 目标类型缺失：Verse.ProfilerUI.ProfilerTreeModel";
            if (MFindLevelRow == null)
                return "G9025 目标方法缺失：FindLevelRow(List<Row>, ProfilerLabelId)";
            if (MFindLevelRow.IsStatic)
                return "G9025 目标极性错误：FindLevelRow 应为实例方法";
            if (MFindLevelRow.ReturnType != typeof(int))
                return "G9025 目标返回类型异常：" + MFindLevelRow.ReturnType;
            ParameterInfo[] ps = MFindLevelRow.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(List<ProfilerTreeModel.Row>) || ps[1].ParameterType != typeof(ProfilerLabelId))
                return "G9025 目标签名异常：要求 (List<Row>, ProfilerLabelId)";
            if (LevelLookupField == null)
                return "G9025 反射成员缺失：levelLookup";
            if (LevelLookupField.IsStatic)
                return "G9025 levelLookup 极性错误：应为实例字段";
            Type ft = LevelLookupField.FieldType;
            if (!ft.IsGenericType || ft.GetGenericArguments().Length != 2 ||
                ft.GetGenericArguments()[0] != typeof(ProfilerLabelId) || ft.GetGenericArguments()[1] != typeof(int))
                return "G9025 levelLookup 类型异常：" + ft;
            MethodInfo mPre = typeof(G9025).GetMethod("Prefix_FindLevelRow", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9025 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != typeof(List<ProfilerTreeModel.Row>) ||
                pp[1].ParameterType != typeof(ProfilerLabelId) ||
                pp[2].ParameterType != typeof(int).MakeByRefType())
                return "G9025 Prefix 签名异常：要求 bool Prefix(List<Row> rows, ProfilerLabelId labelId, ref int __result)";
            MethodInfo mPost = typeof(G9025).GetMethod("Postfix_Shadow", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null)
                return "G9025 Postfix 影子校验方法缺失";
            ParameterInfo[] po = mPost.GetParameters();
            if (mPost.ReturnType != typeof(void) || po.Length != 2 || po[0].ParameterType != typeof(int).MakeByRefType() || po[1].ParameterType != typeof(bool))
                return "G9025 Postfix 签名异常：要求 Postfix(ref int __result, bool __runOriginal)";
            int cs = S062IlScan.CodeSize(MFindLevelRow);
            if (cs != 71)
                return "G9025 FindLevelRow codeSize=" + cs + "，要求 71";
            int n = S062IlScan.CountInstructions(MFindLevelRow);
            if (n != 36)
                return "G9025 FindLevelRow 指令数=" + n + "，要求 36";
            int gc = S062IlScan.CountCall(MFindLevelRow, "get_Count", "List");
            if (gc != 2)
                return "G9025 FindLevelRow 的 List::get_Count=" + gc + "，要求 2（字典分支 1 + 循环头 1）";
            int gi = S062IlScan.CountCall(MFindLevelRow, "get_Item", "List");
            if (gi != 1)
                return "G9025 FindLevelRow 的 List::get_Item=" + gi + "，要求 1";
            int eq = S062IlScan.CountCall(MFindLevelRow, "op_Equality", "ProfilerLabelId");
            if (eq != 1)
                return "G9025 FindLevelRow 的 ProfilerLabelId::op_Equality=" + eq + "，要求 1";
            int tg = S062IlScan.CountCall(MFindLevelRow, "TryGetValue", "Dictionary");
            if (tg != 1)
                return "G9025 FindLevelRow 的 Dictionary::TryGetValue=" + tg + "，要求 1";
            return null;
        }

        public static void Clear()
        {
            hits = passthrough = fallbacks = shadowChecked = shadowMismatch = 0;
            shadowTick = 0;
            shadowHas = false;
            shadowPredicted = -1;
        }

        public static string Report()
        {
            return "G9025 hits=" + hits + " passthrough=" + passthrough + " fallbacks=" + fallbacks +
                   " shadow=" + shadowChecked + "/" + shadowMismatch;
        }
    }
}
