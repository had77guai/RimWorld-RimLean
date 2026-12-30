// G2415 · PlaceWorker_PreventInteractionSpotOverlap.AllowsPlacing 帧内重复三重嵌套枚举收敛为每帧每格一次

// 合同：G2415.D9.5.prevent-interaction-spot-overlap-frame-memo.v1
//

// 「具体重载：PlaceWorker_PreventInteractionSpotOverlap.AllowsPlacing每次调用new两个List<IntVec3>，
//   先InteractionCellsWhenAt计算交互格（每次调用都重新计算交互格布局无缓存），随后对每交互格做3x3邻域共9格循环，
//   每格再对thingGrid.ThingsListAtFast全列表遍历做重叠判定并对其InteractionCellsWhenAt再展开比对（793322-793375）——
//   每次调用约数十次thingGrid查询加两处堆分配，按每帧200格buffer、每格两次计单帧可达数万次thingGrid访问量级」
// 与「由于042的CanDesignateCell每帧两遍加035拖拽buffer全量一遍的调用密度，全部PlaceWorkers的AllowsPlacing以相同密度执行」
//
// ══ 二、R4 生效性闸：不是转述条目原文，是 IL 实读钉死的结构前提 ══

//   / 15,632,896 B（Get-FileHash 实算）；Harmony 工坊 0Harmony.dll = c8ef7856… / 2,532,864 B / 3.0.0.0。




//   ⇒ **两次调用读同一个 local、中间无任何写点 ⇒ 实参逐位相同。**
// ▓ 调用链（全程序集普查，解码器自证 unknownOpcode=0 / 越界=0）：
//   `Verse.Designator::CanDesignateCell` 共 14 个静态调用点；其中

//   分别调 `RimWorld.GenConstruct::CanPlaceBlueprintAt`（全程序集 12 个静态调用点）。





//   ⇒ 本模块的帧内记忆**每帧必然命中一次**；不含时间窗/节奏门，不套用其他模块的节奏常量。
//

// ▓ `RimWorld.PlaceWorker_PreventInteractionSpotOverlap::AllowsPlacing`



//     · `Verse.ThingUtility::InteractionCellsWhenAt(List<IntVec3>, ThingDef, IntVec3, Rot4, Map, Boolean)` = **2**

//     · `Verse.ThingGrid::ThingsListAtFast(IntVec3)` = **1**（3×3 邻域内取格内物全列表）。
//     · 3 个 EH `Finally` 子句（try=72..349 / 150..243 / 272..93）= 三层枚举器的 try/finally。
//
// ══ 四、机制 ══
//   帧级记忆（键 = RealTime.frameCount + PlaceWorker 实例 + BuildableDef + IntVec3 + Rot4 + Map + Thing + Thing）。
//   命中 ⇒ 写 `__result` 并 **return false**（两处堆分配 + 交互格重算 + 9 格邻域 × 格内物全列表遍历整段不执行）。
//   未命中 / 守卫不过 / 记忆表超限 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ catch 分支**绝不** return false —— 那会把「记忆不可用」变成「沿用上一次判定」，
//     而本方法是**真校验**（不是纯绘制），跳过一次会让放置校验结果过期。
//   后缀只在**原体真的跑完且未抛异常**时记账（绝不拿半成品结果覆盖记忆）。
//
// ══ 五、R1 / R2 / R3 ══
// ── R1（看路径不看方法名）：成本只发生在「放置校验」这条路径上，且该路径唯一（见上方调用链说明）。
// ── R2（逐路径点名）：本模块消除点名清单中的 **1 条**：`PlaceWorker_PreventInteractionSpotOverlap::AllowsPlacing`
//    （含其内部的 2× InteractionCellsWhenAt 与 2× 堆分配）。
//    ⚠ **其余 4 条点名路径本模块一律不覆盖，如实登记**：
//      ✘ `GenConstruct::CanPlaceBlueprintAt`（11 参旧入口）—— 1.7 上它只是 14 条指令的转发器，
//         本模块不动它，且**转发这件事本身就说明条目原文「内层逐步复制_NewTemp逻辑」在 1.7 不成立**（按 1.7 实读修正）；
//      ✘ `GenConstruct::CanPlaceBlueprintAt_NewTemp`（472 条指令本体）—— 它内部对**全部** PlaceWorker
//         逐个调 AllowsPlacing，其中约 29 个其它 override 不在本模块覆盖范围内；
//      ✘ `ThingUtility::InteractionCellsWhenAt`（5 参返回 List 的那个重载）—— 本模块只是**少调用**它两次里的一次，
//         没有改它本身，且全程序集共 6 个静态调用点，另 5 处不受本模块影响；



//    ⇒ 依 R2「缺一条即部分覆盖」，**本条目记为尚未完全覆盖，模块列填 G2415**。
// ── R3（安全阀）：形态/长度/IL 计数任一不符、记忆键读取面解析不到、负对照解析到了、
//    解码器 call 操作数解析数为 0 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**。
//    运行期任何守卫不过或抛异常 ⇒ 前缀 return true 放行原实现。
//
// ══ 六、行为差异面（逐字，供审查对照）══
//   1) 玩家可见结果**基本不变**：被省掉的是**同帧同参数的第二次完全重复**校验；
//      命中时写回的是原体第一次在本帧真算出的同一个 `AcceptanceReport`（值类型，同值）。

//      它不写任何宿主状态、不订阅事件 ⇒ 跳体不留下任何外部可观察残留。

//   3) 跨帧绝不缓存：记忆键含 `Verse.RealTime.frameCount` ⇒ 放置状态一变化，下一帧立刻重算。
//   4) ⚠ 唯一可观察的差异（如实登记，**同帧一帧滞后**，刻意接受）：
//      同一帧内两次 `CanDesignateCell` 之间若有第三方 mod 改变了该格的交互位布局，

//      不改世界状态 ⇒ 窗口内无宿主自身的状态变更。
//   5) 只挂 `PlaceWorker_PreventInteractionSpotOverlap::AllowsPlacing` 一个 override；
//      基类 `Verse.PlaceWorker`、`CanPlaceBlueprintAt`/`_NewTemp`、`ThingUtility`、
//      以及其余 ~28 个 `AllowsPlacing` 覆写全部**不改**。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2415", "PreventInteractionSpotOverlap.AllowsPlacing 帧内重复三重嵌套枚举收敛为每帧每格一次", 2, HostGen.V17)]
    public static class G2415
    {
        public static ModuleState State;
        public const string ContractId = "G2415.D9.5.prevent-interaction-spot-overlap-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除以下 1 条路径的成本\n" +
            "「防止与他人交互位重叠」这个放置校验，每次被问都要重新分配两个格子列表、重新算一遍交互位布局，\n" +
            "再对每个交互位跑 3x3=9 格邻域、对邻域里每一格取出全部物件逐个比对，物件的交互位还要再展开比一次。\n" +
            "游戏自己的放置刷新函数每帧会把**同一个鼠标格**问两遍（IL 实读钉死：两次读同一个局部变量、中间无写点），\n" +
            "所以这整套「两个新列表 + 交互位重算 + 9 格 × 每格物件数 × 再展开」在静止悬停时被白跑一遍；\n" +
            "拖拽框扫过工作站密集区时按每帧每格再放大。\n" +
            "机制：帧内记忆。第二次同参数调用直接作答并跳过原体，上述整段不再执行；\n" +
            "未命中/守卫不过/异常一律放行原实现，绝不吐默认值。记忆键含帧号 ⇒ 下一帧立刻重算。\n" +
            "⚠ 覆盖边界（如实登记）：该条点名 5 条，本模块**只覆盖 1 条**。\n" +
            "另 4 条不覆盖：① GenConstruct::CanPlaceBlueprintAt（旧入口）—— 1.7 上它只有 14 条指令、\n" +
            "纯粹把实参转发给 _NewTemp，说的「内层逐步复制 _NewTemp 逻辑」在 1.7 上不成立，此处一并订正；\n" +
            "② GenConstruct::CanPlaceBlueprintAt_NewTemp（472 条指令本体，逐个遍历全部 PlaceWorker，约 29 个其它\n" +
            "AllowsPlacing 覆写不在本模块覆盖范围内）；③ ThingUtility::InteractionCellsWhenAt 的 5 参重载——\n" +
            "本模块只是把它的调用次数从两次减到一次，没有改它本身，且它全程序集另有 5 个调用点；\n" +
            "④ RoadDefGenStep_DryWithFallback::PlaceWorker——IL 实读是 static void PlaceWorker(Map, IntVec3, TerrainDef)，\n" +
            "**道路生成步**，与放置校验无关；同一名字同时出现在本文件另两条点名清单里、点名记录自注「去参号T2」回退，\n" +
            "判定为检索侧裸名回退造成的系统性假命中。\n" +
            "⇒ 按「缺一条即部分覆盖」的纪律，本条目记为尚未完全覆盖，模块列填 G2415。\n" +
            "⚠ 行为差异（如实登记）：同一帧两次校验之间若有第三方 mod 改了交互位布局，第二次会沿用第一次答案。\n" +
            "1.7 上两次之间只有绘制、不改世界状态；跨帧绝不缓存。\n" +
            "挂载点：PlaceWorker_PreventInteractionSpotOverlap.AllowsPlacing（prefix 跳体写 __result + postfix 记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2415.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, overflows;
        // ★ RimLean 特敏探针：Slot=manifest行号（308）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 305;

        // ── 帧级记忆 ────────────────────────────────────────────────
        private sealed class Entry
        {
            public PlaceWorker Pw;
            public BuildableDef Def;
            public IntVec3 Cell;
            public Rot4 Rot;
            public Map Map;
            public Thing T4;
            public Thing T5;
            public AcceptanceReport Rep;
        }

        private const int CapEntries = 64;
        private static readonly List<Entry> Memo = new List<Entry>();
        private static int memoFrame = -1;

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始实参，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static PlaceWorker pendingPw;
        [ThreadStatic] private static BuildableDef pendingDef;
        [ThreadStatic] private static IntVec3 pendingCell;
        [ThreadStatic] private static Rot4 pendingRot;
        [ThreadStatic] private static Map pendingMap;
        [ThreadStatic] private static Thing pendingT4;
        [ThreadStatic] private static Thing pendingT5;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type pwType, dpType;
        private static MethodBase mTarget, mSelectedUpdate;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        
        private const int TargetCodeSize = 470;
        private const int SelectedUpdateCodeSize = 282;
        private const int NewIntVec3ListAllocs = 2;      // 条目原文的「每次 new 两个 List」
        private const int InteractionCellsWhenAtCalls = 2;
        private const int ThingsListAtFastCalls = 1;
        private const int SelectedUpdateCanDesignateCalls = 2;  // ★ R4 结构前提

        private static readonly Type[] Arg6 = new Type[]
        {
            typeof(BuildableDef), typeof(IntVec3), typeof(Rot4), typeof(Map), typeof(Thing), typeof(Thing)
        };

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodBase PickAllowsPlacing6(Type t)
        {
            if (t == null) return null;
            MethodBase viaAccessTools = AccessTools.Method(t, "AllowsPlacing", Arg6, null);
            if (viaAccessTools != null) return viaAccessTools;
            foreach (MethodBase m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (m.Name == "AllowsPlacing" && m.GetParameters().Length == 6) return m;
            }
            return null;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                pwType = AccessTools.TypeByName("RimWorld.PlaceWorker_PreventInteractionSpotOverlap");
                dpType = AccessTools.TypeByName("RimWorld.Designator_Place");
                mTarget = PickAllowsPlacing6(pwType);
                if (dpType != null)
                    mSelectedUpdate = AccessTools.Method(dpType, "SelectedUpdate", new Type[0], null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mTarget = null; mSelectedUpdate = null;
            }
        }

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（两处堆分配 + 交互格重算 + 9 格邻域遍历整段不执行）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 本方法是**真校验**，沿用上一次判定会让放置结果过期。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(PlaceWorker __instance, BuildableDef __0, IntVec3 __1, Rot4 __2,
                                  Map __3, Thing __4, Thing __5, ref AcceptanceReport __result,
                                  out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { pendingValid = false; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { pendingValid = false; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__0 == null || __3 == null) { pendingValid = false; if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = RealTime.frameCount;
                if (frame != memoFrame) { memoFrame = frame; Memo.Clear(); }

                for (int i = 0; i < Memo.Count; i++)
                {
                    Entry e = Memo[i];
                    if (!ReferenceEquals(e.Pw, __instance)) continue;
                    if (!ReferenceEquals(e.Def, __0)) continue;
                    if (!e.Cell.Equals(__1)) continue;
                    if (!e.Rot.Equals(__2)) continue;
                    if (!ReferenceEquals(e.Map, __3)) continue;
                    if (!ReferenceEquals(e.T4, __4)) continue;
                    if (!ReferenceEquals(e.T5, __5)) continue;

                    __result = e.Rep;   // 写 __result + return false 才是「跳过原体并采用本值」
                    __state = 1;        // 标记「本次是跳体」⇒ 后缀不再记账
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                pendingValid = true;
                pendingPw = __instance; pendingDef = __0; pendingCell = __1; pendingRot = __2;
                pendingMap = __3; pendingT4 = __4; pendingT5 = __5;
                return true;
            }
            catch (Exception)
            {
                faults++;
                pendingValid = false;   // 异常路径不得把上一轮待记账条目带到下一次早返回
                return true;            // fail-safe：宁可多重算一次，绝不给过期判定
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPostfix]
        private static void Postfix(AcceptanceReport __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) { pendingValid = false; return; }
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (State == null || !State.Active) return;
                if (Memo.Count >= CapEntries) { Memo.Clear(); overflows++; }
                Memo.Add(new Entry
                {
                    Pw = pendingPw, Def = pendingDef, Cell = pendingCell, Rot = pendingRot,
                    Map = pendingMap, T4 = pendingT4, T5 = pendingT5, Rep = __result
                });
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
            if (Gate.ContractPolicyVersion < 4) return "G2415要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2415宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (pwType == null) return "G2415原 RimWorld.PlaceWorker_PreventInteractionSpotOverlap 类型解析不到";
            if (dpType == null) return "G2415原 RimWorld.Designator_Place 类型解析不到";
            if (mTarget == null) return "G2415原 PlaceWorker_PreventInteractionSpotOverlap.AllowsPlacing 签名解析不到";
            if (mSelectedUpdate == null) return "G2415原 Designator_Place::SelectedUpdate 解析不到（R4 前提读出面失效）";
            if (fFrameCount == null) return "G2415原 Verse.RealTime.frameCount 字段缺失";
            if (!fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G2415原 Verse.RealTime.frameCount 不再是 static int（帧号读出面变了）";

            // 锚点①：靶方法形态
            if (mTarget.DeclaringType != pwType)
                return "G2415锚点①失败：靶方法的 DeclaringType 是 " + mTarget.DeclaringType.FullName;
            if (mTarget.IsStatic) return "G2415锚点①失败：靶方法不再是实例方法";
            if (mTarget.GetParameters().Length != 6)
                return "G2415锚点①失败：靶方法参数数变成 " + mTarget.GetParameters().Length;
            MethodInfo mti = mTarget as MethodInfo;
            if (mti == null || mti.ReturnType != typeof(AcceptanceReport))
                return "G2415锚点①失败：返回值类型变成 " + (mti == null ? "(null)" : mti.ReturnType.FullName);
            if (!mTarget.IsVirtual) return "G2415锚点①失败：靶方法不再是 virtual override";
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G2415锚点①失败：靶方法所属模块是 " +
                       (mTarget.Module == null ? "(null)" : mTarget.Module.Name);

            
            int code = CodeSize(mTarget);
            if (code != TargetCodeSize)
                return "G2415锚点②失败：AllowsPlacing codeSize=" + code + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            int cSel = CodeSize(mSelectedUpdate);
            if (cSel != SelectedUpdateCodeSize)
                return "G2415锚点②失败：Designator_Place.SelectedUpdate codeSize=" + cSel + "，要求 " + SelectedUpdateCodeSize;

            // 锚点③：三重嵌套成本结构必须仍是原形状
            int nAlloc = CountCall(mTarget, "System.Collections.Generic.List`1", ".ctor", 0);
            if (nAlloc < NewIntVec3ListAllocs)
                return "G2415锚点③失败：体内 List::.ctor 调用数=" + nAlloc + "，要求 ≥" + NewIntVec3ListAllocs +
                       "（条目原文的「每次 new 两个 List」结构变了）";
            int nIcw = CountCall(mTarget, "Verse.ThingUtility", "InteractionCellsWhenAt", 6);
            if (nIcw != InteractionCellsWhenAtCalls)
                return "G2415锚点③失败：体内 InteractionCellsWhenAt 调用数=" + nIcw + "，要求 " + InteractionCellsWhenAtCalls;
            int nThings = CountCall(mTarget, "Verse.ThingGrid", "ThingsListAtFast", 1);
            if (nThings != ThingsListAtFastCalls)
                return "G2415锚点③失败：体内 ThingGrid.ThingsListAtFast 调用数=" + nThings + "，要求 " + ThingsListAtFastCalls +
                       "（=0 说明 9 格邻域遍历结构已变）";

            // ★ 锚点④（R4 生效性前提）：SelectedUpdate 里必须**恰好 2 处** CanDesignateCell 调用。
            int nCan = CountCall(mSelectedUpdate, "Verse.Designator", "CanDesignateCell", 1);
            if (nCan != SelectedUpdateCanDesignateCalls)
                return "G2415锚点④失败：Designator_Place.SelectedUpdate 内 CanDesignateCell 调用数=" + nCan +
                       "，要求 " + SelectedUpdateCanDesignateCalls + "（R4 前提漂移，本模块会空转）";

            // 负对照：真正编造的成员名必须解析为 0
            if (AccessTools.TypeByName("RimWorld.PlaceWorker_PreventInteractionSpotOverlapZZZ2415") != null)
                return "G2415负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.Designator_PlaceZZZ2415") != null)
                return "G2415负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(pwType, "AllowsPlacingZZZ2415", Arg6, null) != null)
                return "G2415负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(pwType, "AllowsPlacing", new Type[] { typeof(ThingDef) }, null) != null)
                return "G2415负对照失败：1 参 AllowsPlacing 竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static int CodeSize(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                return b.GetILAsByteArray().Length;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>
        
        
        
        ///   （在真程序集首跑实测撞到）。
        
        /// </summary>
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt &&
                    il[i].opcode != OpCodes.Newobj) continue;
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
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带着类型实参，
        /// 例如 `List&lt;IntVec3&gt;` 的 FullName 是
        /// `System.Collections.Generic.List`1[[Verse.IntVec3, Assembly-CSharp, ...]]`，
        /// **与 `System.Collections.Generic.List`1` 做字符串全等比较永远为假** ⇒
        /// 判据会静默读成 0（在真程序集首跑实测撞到：
        /// 「G2415锚点③失败：体内 List::.ctor 调用数=0，要求 ≥2」）。
        /// 这与「按 IsGenericMethod 过滤会恒得 0」是同族陷阱。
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
                DynamicMethod dm = new DynamicMethod("g2415_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Diagnostics()
        {
            return "G2415 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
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
            return "G2415 命中=" + hits + "｜放行原实现=" + misses + "｜故障=" + faults + "｜表满作废=" + overflows + "｜记忆帧=" + memoFrame + "｜表条数=" + Memo.Count + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
