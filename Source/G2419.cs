// G2419 · 放置设计器「同一鼠标格每帧两次完整 CanDesignateCell」收敛为每帧每格一次

// 合同：G2419.D9.5.place-candesignatecell-frame-memo.v1
//

// 「选中建造设计ator后Designator_Place.SelectedUpdate每帧执行（经DesignatorManager.DesignatorManagerUpdate→SelectedUpdate，
//   742748与243599-243606）：先取ghostCol时调一次CanDesignateCell(intVec)（DCS:690779，内部GenConstruct.CanPlaceBlueprintAt全链路），
//   随后DrawGhost，再以CanDesignateCell(intVec).Accepted条件判断specialDisplayRadius时第二次调CanDesignateCell（690781），
//   两次结果在同一帧内不可能不同（鼠标格未变）属纯重复」
//
// ══ 二、R4 生效性闸：不是转述条目原文，是 IL 实读钉死的结构前提 ══

//   / 15,632,896 B（Get-FileHash 实算，非文档值）；Harmony 工坊 0Harmony.dll = c8ef7856… / 2,532,864 B / 3.0.0.0。
// ▓ ★ `RimWorld.Designator_Place::SelectedUpdate()`（**94 条指令**、Instance、virtual override of Verse.Designator）：




//   ⇒ **两次调用读的是同一个 local、没有任何写点夹在中间 ⇒ 实参逐位相同。**

//   `Verse.Designator::CanDesignateCell(IntVec3)` 共 **14** 个静态调用点；其中 `Designator_Place.SelectedUpdate`

//   ProcessInputEvents/各设计器自身/三个 lambda。
// ⚠⚠ **分派事实（IL 实读，此处订正一处容易走错的点）**：
//   `Verse.Designator::CanDesignateCell(IntVec3)` 是 **abstract**（无方法体，insns=-1），全程序集 **58 处声明 / 57 个 override**。

//   ⇒ 本模块只挂 SelectedUpdate 实际会分派到的两个 override：
//     `RimWorld.Designator_Build::CanDesignateCell`（**25 条指令**、virtual override）
//     `RimWorld.Designator_Install::CanDesignateCell`（**55 条指令**、virtual override）

//   ⇒ 成本路径：SelectedUpdate →(×2 同参) CanDesignateCell override → CanPlaceBlueprintAt → _NewTemp（472 条指令）。
//   ⇒ 本模块的帧内记忆**每帧必然命中一次**；不含时间窗 / 节奏门 / 计数门，不套用其他模块的节奏常量。
//
// ══ 三、机制 ══
//   帧级记忆（键 = RealTime.frameCount + 设计器**实例** + IntVec3 单元格）。
//   命中 ⇒ 写 `__result` 并 **return false**（整个 CanPlaceBlueprintAt 全链路不再执行）。
//   未命中 / 守卫不过 / 记忆表超限 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ catch 分支**绝不** return false —— CanDesignateCell 是**真校验**，
//     沿用上一次判定会让放置结果过期（比多重算一次糟得多）。
//   后缀只在**原体真的跑完且未抛异常**时记账（绝不拿半成品结果覆盖记忆）。
//   记忆键含帧号 ⇒ 下一帧立刻重算，跨帧零缓存。
//
// ══ 四、R1 / R2 / R3 ══
// ── R1（看路径不看方法名）：成本只发生在「放置预览的逐帧重复校验」这条路径上，

// ── R2（逐路径点名）：该条点名 **16** 条路径，本模块**只覆盖其中「每帧两遍」这一段重复成本**。
//    ⇒ 其余 15 条（DesignatorManagerUpdate / CanPlaceBlueprintAt / _NewTemp / GetThingList / CanReplace /
//      InteractionCellStandable / NotBlockingAnyInteractionCells / ThingsOfDef / MonumentMarker.AllowsPlacingBlueprint /
//      CanPlaceBlueprintOver / RenderMouseoverBracket / DrawPlaceWorkers / DrawNoBuildEdgeLines /
//      Designator_Build.SelectedUpdate / OverlayDrawHandler.DrawPowerGridOverlayThisFrame）**仍在每帧执行一次**，
//      本模块没有消除它们的**单次**成本（只是把两遍降成一遍）。
//    ⇒ 按「缺一条即部分覆盖」的纪律，本条目记为**尚未完全覆盖**，模块列填 G2419。
// ── R3（安全阀）：形态/指令数/IL 计数任一不符、代际不符、记忆键读出面解析不到、负对照解析到了，
//    ⇒ Validate() 返回非 null ⇒ Block 自己，绝不带着失效判据运行。
// ── ⚠ 与既有模块的同靶核查（判据是**写集是否重叠**）：
//    G2414 / G2415 命中的是**下游** `Verse.PlaceWorker::AllowsPlacing` 的三个具体 override
//    （PlaceWorker_ShowTurretRadius / _ShowInstrumentAoE / _ShowSpeakerConnections / _PreventInteractionSpotOverlap），
//    它们只把 `CanDesignateCell` 当 **Validate() 的计数锚点**读取，从不改写它。
//    本模块的写集 = {Designator_Build.CanDesignateCell, Designator_Install.CanDesignateCell}。
//    ⇒ **写集不重叠，不构成同靶**，两模块可并存、互补生效（叠加后重复成本消除得更多）。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   同一帧内第二次同参 CanDesignateCell 直接沿用第一次的结论。若**在同一帧的两次调用之间**
//   有第三方 mod 改变了该格的放置可行性（交互位占用 / 地形 / MonumentMarker 状态），
//   第二次会沿用第一次的答案。1.7 上两次之间只有 `Designator_Place::DrawGhost(Color)` 这一步**绘制**，
//   不改世界状态；跨帧绝不缓存（记忆键含 RealTime.frameCount）。
//   ⇒ 行为差异面：**玩家在同一帧内被第三方 mod 改变了目标格放置可行性时，ghost 颜色可能比原版晚一帧更新。**
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2419", "放置设计器同一鼠标格每帧两次 CanDesignateCell 收敛为每帧一次", 2, HostGen.V17)]
    public static class G2419
    {
        public static ModuleState State;
        public const string ContractId = "G2419.D9.5.place-candesignatecell-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除的成本（放置设计器）：\n" +
            "点名清单中「同一鼠标格每帧两次完整 CanDesignateCell」这一段重复成本\n" +
            "选中建造设计器后，游戏自己的放置刷新函数每帧会把**同一个鼠标格**问两遍 —— 第一遍决定 ghost 颜色，\n" +
            "第二遍判断要不要画半径环。1.7 上 IL 实读钉死：两次读的是同一个局部变量、中间没有任何写点，\n" +
            "所以两次答案必然相同；第二遍还要再走一遍完整的「能不能放」全流程（占位矩形逐格检查、交互位、\n" +
            "地形、纪念碑扫描、逐个放置工作者）。静止悬停时这份全链路每帧白跑一遍。\n" +
            "机制：帧内记忆。第二次同参数调用直接作答并跳过原体，上述整条链路不再执行；\n" +
            "未命中 / 守卫不过 / 异常一律放行原实现，绝不吐默认值。记忆键含帧号 ⇒ 下一帧立刻重算，跨帧零缓存。\n" +
            "⚠ 覆盖条目（同一段成本被多条点名）：本模块的帧内记忆键是 (设计器实例, 单元格)，\n" +
            "   因此对本条目有效；对同一文件内 DesignateMultiCell 逐格校验路径\n" +
            "   只有在**同帧重复**问同一格时才顺带命中（跨帧重算不命中），**不计入其所属条目的覆盖**。\n" +
            "⚠ 覆盖边界（如实登记）：该条点名 16 条路径，本模块**只消掉其中「每帧两遍」这一段重复**，\n" +
            "   其余 15 条（DesignatorManagerUpdate / CanPlaceBlueprintAt / CanPlaceBlueprintAt_NewTemp / GetThingList /\n" +
            "   CanReplace / InteractionCellStandable / NotBlockingAnyInteractionCells / ThingsOfDef /\n" +
            "   MonumentMarker.AllowsPlacingBlueprint / CanPlaceBlueprintOver / RenderMouseoverBracket / DrawPlaceWorkers /\n" +
            "   DrawNoBuildEdgeLines / Designator_Build.SelectedUpdate / OverlayDrawHandler.DrawPowerGridOverlayThisFrame）\n" +
            "   仍然每帧执行**一次**，本模块没有消除它们的单次成本。\n" +
            "   ⇒ 按「缺一条即部分覆盖」的纪律，本条目记为尚未完全覆盖，模块列填 G2419。\n" +
            "⚠ 挂载点选择（IL 实读订正）：Verse.Designator::CanDesignateCell(IntVec3) 在 1.7 上是 **abstract**\n" +
            "   （无方法体，全程序集 57 个 override），挂基类无效；本模块只挂 SelectedUpdate 实际分派到的\n" +
            "   Designator_Build.CanDesignateCell（25 条指令）与 Designator_Install.CanDesignateCell（55 条指令）。\n" +
            "   ⚠ 行为差异：同一帧两次校验之间若有第三方 mod 改了目标格的放置可行性，第二次会沿用第一次的答案；\n" +
            "   1.7 上两次之间只有 DrawGhost 这一步绘制，跨帧绝不缓存。\n" +
            "挂载点：Designator_Build.CanDesignateCell + Designator_Install.CanDesignateCell\n" +
            "      （prefix 命中写 __result 并 return false；postfix 仅在原体正常跑完时记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2419.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, overflows;
        // ★ RimLean 特敏探针：Slot=manifest行号（309）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 306;

        // ── 帧级记忆 ────────────────────────────────────────────────
        private sealed class Entry
        {
            public Designator D;
            public IntVec3 Cell;
            public AcceptanceReport Rep;
        }

        private const int CapEntries = 32;
        private static readonly List<Entry> Memo = new List<Entry>();
        private static int memoFrame = -1;

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始实参，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static Designator pendingD;
        [ThreadStatic] private static IntVec3 pendingCell;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type baseType, buildType, installType, dpType;
        private static MethodBase mBuild, mInstall, mSelectedUpdate;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        
        private const int BuildCanInsns = 25;
        private const int InstallCanInsns = 55;
        private const int SelectedUpdateInsns = 94;
        private const int SelectedUpdateCanDesignateCalls = 2;   // ★ R4 结构前提

        private static readonly Type[] Arg1Cell = new Type[] { typeof(IntVec3) };

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mBuild != null) list.Add(mBuild);
            if (mInstall != null) list.Add(mInstall);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodBase PickCanDesignateCell(Type t)
        {
            if (t == null) return null;
            MethodBase viaAccessTools = AccessTools.Method(t, "CanDesignateCell", Arg1Cell, null);
            if (viaAccessTools != null) return viaAccessTools;
            foreach (MethodBase m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] ps = m.GetParameters();
                if (m.Name == "CanDesignateCell" && ps.Length == 1 && ps[0].ParameterType == typeof(IntVec3))
                    return m;
            }
            return null;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                baseType = AccessTools.TypeByName("Verse.Designator");
                buildType = AccessTools.TypeByName("RimWorld.Designator_Build");
                installType = AccessTools.TypeByName("RimWorld.Designator_Install");
                dpType = AccessTools.TypeByName("RimWorld.Designator_Place");
                mBuild = PickCanDesignateCell(buildType);
                mInstall = PickCanDesignateCell(installType);
                if (dpType != null)
                    mSelectedUpdate = AccessTools.Method(dpType, "SelectedUpdate", new Type[0], null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mBuild = null; mInstall = null; mSelectedUpdate = null;
            }
        }

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（CanPlaceBlueprintAt 全链路整段不执行）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 本方法是**真校验**，沿用上一次判定会让放置结果过期。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(Designator __instance, IntVec3 c, ref AcceptanceReport __result,
                                   out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = RealTime.frameCount;
                if (frame != memoFrame) { memoFrame = frame; Memo.Clear(); }

                for (int i = 0; i < Memo.Count; i++)
                {
                    Entry e = Memo[i];
                    if (!ReferenceEquals(e.D, __instance)) continue;
                    if (!e.Cell.Equals(c)) continue;

                    __result = e.Rep;   // 写 __result + return false 才是「跳过原体并采用本值」
                    __state = 1;        // 标记「本次是跳体」⇒ 后缀不再记账
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                pendingValid = true;
                pendingD = __instance; pendingCell = c;
                return true;
            }
            catch (Exception)
            {
                faults++;
                return true;            // fail-safe：宁可多重算一次，绝不给过期判定
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPostfix]
        private static void Postfix(AcceptanceReport __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (State == null || !State.Active) return;
                if (Memo.Count >= CapEntries) { Memo.Clear(); overflows++; }
                Memo.Add(new Entry { D = pendingD, Cell = pendingCell, Rep = __result });
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            Memo.Clear();
            memoFrame = -1;
            pendingValid = false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2419要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2419宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (baseType == null) return "G2419原 Verse.Designator 类型解析不到";
            if (buildType == null) return "G2419原 RimWorld.Designator_Build 类型解析不到";
            if (installType == null) return "G2419原 RimWorld.Designator_Install 类型解析不到";
            if (dpType == null) return "G2419原 RimWorld.Designator_Place 类型解析不到";
            if (mBuild == null) return "G2419原 Designator_Build.CanDesignateCell(IntVec3) 解析不到";
            if (mInstall == null) return "G2419原 Designator_Install.CanDesignateCell(IntVec3) 解析不到";
            if (mSelectedUpdate == null) return "G2419原 Designator_Place::SelectedUpdate 解析不到（R4 前提读出面失效）";
            if (fFrameCount == null) return "G2419原 Verse.RealTime.frameCount 字段缺失";
            if (!fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G2419原 Verse.RealTime.frameCount 不再是 static int（帧号读出面变了）";

            // 锚点①：靶方法形态 —— 两个都必须是 Verse.Designator.CanDesignateCell(IntVec3) 的 override
            MethodBase[] both = new MethodBase[] { mBuild, mInstall };
            for (int i = 0; i < both.Length; i++)
            {
                MethodBase m = both[i];
                MethodBase bd = ((MethodInfo)m).GetBaseDefinition();
                if (bd == null || bd.DeclaringType != baseType)
                    return "G2419锚点①失败：" + m.DeclaringType.Name + ".CanDesignateCell 的基定义声明在 " +
                           (bd == null ? "(null)" : bd.DeclaringType.FullName) + "，要求 Verse.Designator";
                if (bd == m) return "G2419锚点①失败：" + m.DeclaringType.Name + ".CanDesignateCell 不再是 override";
                if (m.IsStatic) return "G2419锚点①失败：" + m.DeclaringType.Name + ".CanDesignateCell 不再是实例方法";
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3))
                    return "G2419锚点①失败：" + m.DeclaringType.Name + ".CanDesignateCell 签名变了（参数数 " + ps.Length + "）";
                MethodInfo mti = m as MethodInfo;
                if (mti == null || mti.ReturnType != typeof(AcceptanceReport))
                    return "G2419锚点①失败：" + m.DeclaringType.Name + ".CanDesignateCell 返回值类型变成 " +
                           (mti == null ? "(null)" : mti.ReturnType.FullName);
                if (m.Module == null || m.Module.Name != "Assembly-CSharp.dll")
                    return "G2419锚点①失败：靶方法所属模块是 " + (m.Module == null ? "(null)" : m.Module.Name);
            }

            
            int nBuild = InsnCount(mBuild);
            if (nBuild != BuildCanInsns)
                return "G2419锚点②失败：Designator_Build.CanDesignateCell 指令数=" + nBuild + "，要求 " + BuildCanInsns;
            int nInstall = InsnCount(mInstall);
            if (nInstall != InstallCanInsns)
                return "G2419锚点②失败：Designator_Install.CanDesignateCell 指令数=" + nInstall + "，要求 " + InstallCanInsns;
            int nSel = InsnCount(mSelectedUpdate);
            if (nSel != SelectedUpdateInsns)
                return "G2419锚点②失败：Designator_Place.SelectedUpdate 指令数=" + nSel + "，要求 " + SelectedUpdateInsns;

            // ★ 锚点③（R4 生效性前提）：SelectedUpdate 里必须**恰好 2 处**同参 CanDesignateCell 调用。
            int nCan = CountCall(mSelectedUpdate, "Verse.Designator", "CanDesignateCell", 1);
            if (nCan != SelectedUpdateCanDesignateCalls)
                return "G2419锚点③失败：Designator_Place.SelectedUpdate 内 CanDesignateCell 调用数=" + nCan +
                       "，要求 " + SelectedUpdateCanDesignateCalls + "（R4 前提漂移，本模块会退化成静默空转）";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.Designator_BuildZZZ2419") != null)
                return "G2419负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.Designator_InstallZZZ2419") != null)
                return "G2419负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("Verse.DesignatorZZZ2419") != null)
                return "G2419负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(buildType, "CanDesignateCellZZZ2419", Arg1Cell, null) != null)
                return "G2419负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(buildType, "CanDesignateCell", new Type[] { typeof(Thing) }, null) != null)
                return "G2419负对照失败：Thing 参数的 CanDesignateCell 竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须 Block 而不是判负。
        /// </summary>
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;   // 解码器自证：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参，
        /// 与泛型定义做字符串全等比较永远为假 ⇒ 判据会静默读成 0。
        /// </summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2419_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Diagnostics()
        {
            return "G2419 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 表满作废=" + overflows + " 记忆帧=" + memoFrame + " 表=" + Memo.Count
                 + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " overflows=" + overflows + " memoEntries=" + Memo.Count + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2419 命中=" + hits + "｜放行原实现=" + misses + "｜故障=" + faults + "｜表满作废=" + overflows + "｜记忆帧=" + memoFrame + "｜表条数=" + Memo.Count + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
