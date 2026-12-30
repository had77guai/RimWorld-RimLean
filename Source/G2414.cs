// G2414 · PlaceWorker「绘制型 AllowsPlacing」帧内重复执行收敛为每帧每格一次

// 合同：G2414.D9.5.placeworker-draw-allowsplacing-frame-memo.v1
//

// 「PlaceWorker_ShowTurretRadius把GenDraw.DrawRadiusRing写进AllowsPlacing（本应是纯校验），
//   内含((ThingDef)checkingDef).building.turretGunDef.Verbs.Find(LINQ谓词)线性查找无缓存；
//   PlaceWorker_ShowInstrumentAoE同法在AllowsPlacing内对GenRadial半径instrumentRange全环逐格IsAffectedByInstrument
//   （大型乐器数千格/格/帧）并DrawFieldEdges（tmpCells每次清空重算）；
//   PlaceWorker_ShowSpeakerConnections在AllowsPlacing内对半径12格GenRadial约450+格逐格GetFirstThing(map,thingDef)
//   （每次为listerThings按def的定位查询）加画线。
//   由于放置设计器的CanDesignateCell每帧两次、拖拽时每格校验都经CanPlaceBlueprintAt串行触发全部PlaceWorkers.AllowsPlacing，
//   这些绘制型PlaceWorker在校验通道每帧重复执行径向扫描与绘制指令，鼠标静止悬停炮塔/扬声器/乐器时每帧两遍全径向扫描，
//   拖拽时随每格再放大」
//
// ══ 二、生效性核对：不是转述既有结论，而是 IL 实读钉死的结构前提 ══

//   实算值（Get-FileHash，非文档值）：15,632,896 B；Harmony 工坊 0Harmony.dll = c8ef7856… / 2,532,864 B / 3.0.0.0。




//   ⇒ **两次调用读的是同一个 local、没有任何写点夹在中间 ⇒ 实参逐位相同。**

//     之一调用一次（两个设计器互斥）⇒ **每帧恰好 2 遍完全相同的 CanDesignateCell**。
//   ⇒ 本模块的帧内记忆**每帧必然命中一次**，不依赖任何节奏常量、不含时间窗。
//   ⇒ 全程序集 `Verse.Designator::CanDesignateCell` 共 14 个静态调用点，`Verse.PlaceWorker::AllowsPlacing` 共 2 个

//



//     随后 **2** 次 `Verse.GenDraw::DrawRadiusRing(IntVec3, Single)`（暖机半径 + 空袭半径）



//     循环内 `Building_MusicalInstrument::IsAffectedByInstrument(ThingDef,IntVec3,IntVec3,Map)` = **1**
//     循环后 `Verse.GenDraw::DrawFieldEdges(List<IntVec3>, Int32)`（**2 参重载**）= **1**


//     ⚠ 只有 8 条指令 —— 径向扫描**不在本体内**，而是转手交给
//       `PlaceWorker_ShowSpeakerConnections::DrawConnections(ThingDef, IntVec3, Map)` = **1**
//     （全程序集共 3 个调用点：另两个来自 `CompLightball::PostDrawExtraSelectionOverlays`、`CompLoudspeaker::PostDrawExtraSelectionOverlays`）。

//     ⚠ 这与「迭代器/转发只读一层就下结论」同族：只读一层会把它误判成「成本不存在」。
//
// ══ 四、机制 ══
//   帧级记忆（键 = RealTime.frameCount + PlaceWorker 实例 + BuildableDef + IntVec3 + Rot4 + Map + Thing + Thing）。
//   命中 ⇒ 写 `__result` 并 **return false**（整段 Verbs.Find / GenRadial 环扫 / DrawConnections 都不再执行）。
//   未命中 / 守卫不过 / 记忆表超限 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ catch 分支**绝不** return false —— 那会把「记忆不可用」变成「沿用上一次判定」，
//     而这三个方法带绘制副作用，跳过一次绘制会让玩家可见的半径环消失。
//   后缀只在**原体真的跑完且未抛异常**时记账（绝不拿半成品结果覆盖记忆）。
//
// ══ 五、路径与安全阀核对 ══
// ── 路径核对（看路径不看方法名）：成本只发生在「校验通道上执行绘制」这条路径上。


// ── 逐路径核对：本模块消除的是条目所列的**三段**绘制副作用成本
//    （ShowTurretRadius 的 Verbs.Find + DrawRadiusRing×2；ShowInstrumentAoE 的 GenRadial 环扫 +
//    IsAffectedByInstrument + DrawFieldEdges；ShowSpeakerConnections 的 DrawConnections 半径12环扫），
//    每段由每帧 2 遍降到每帧 1 遍。
//    ⚠ **清单里有一条本模块不覆盖，如实登记**：`RimWorld.RoadDefGenStep_DryWithFallback::PlaceWorker`。

//      属**道路生成步**，与炮塔半径环 / 乐器 AoE / 扬声器连线三者毫无调用关系（条目正文亦未列出它）。
//      ⚠ 同一个名字**同时**出现在三处清单里，且三处的方法列都注明
//      「三级回退：精确匹配1次/去参号3次」⇒ 判定为**检索侧按裸名 `PlaceWorker` 回退匹配造成的系统性假命中**，
//      不是 1.7 上真实存在的第三条成本。
//      ⇒ 按「缺一条即部分覆盖」，**本模块记为尚未完全覆盖，模块列填 G2414**。
// ── 安全阀：形态/长度/IL 计数任一不符、记忆键读取面解析不到、负对照解析到了、
//    解码器 call 操作数解析数为 0 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**。
//    运行期任何守卫不过或抛异常 ⇒ 前缀 return true 放行原实现。
//
// ══ 六、行为差异面（逐字，供复核对照）══
//   1) 玩家可见结果**基本不变**：被省掉的是**同帧同参数的第二次完全重复**绘制与扫描。
//      三个方法在 1.7 上 IL 实读均**恒返回 Accepted**，命中时写回的正是原体第一次算出的同一个 AcceptanceReport。
//   2) ⚠ **唯一可观察的差异（如实登记，不藏）**：这三个绘制路径的颜色若带 **alpha < 1**，
//      原版「同一帧画两遍」会因叠加而显得更亮/更浓；本模块只画一遍 ⇒ 该线条可能比原来**略淡**。
//      1.7 上三者分别走 `GenDraw::DrawRadiusRing(IntVec3, Single)` 与 `GenDraw::DrawFieldEdges(List, Int32)`
//      这两个 **2 参重载**（锚点计数已钉死调用的是哪一重载），走默认色；本模块**未在游戏内实测**最终屏幕像素，
//      故不断言「肉眼不可见」，只登记差异面。
//   3) 跨帧绝不缓存：记忆键含 `Verse.RealTime.frameCount` ⇒ 换帧立即作废，下一帧第一遍照画。
//   4) ⚠ 同帧一帧滞后（刻意接受）：若在同一帧的两次 CanDesignateCell 之间有第三方 mod 改变了该格的
//      输电体/乐器/扬声器布局，则第二次会沿用第一次的答案。1.7 上这两处之间只有 `DrawGhost(Color)` 绘制，
//      不改世界状态；第三方 mod 在该窗口内改布局属边缘情形。
//   5) 只挂这三个 override；`Verse.PlaceWorker` 基类、`CanPlaceBlueprintAt`/`_NewTemp`、其余 ~29 个
//      `AllowsPlacing` 覆写、以及 `DrawGhost` 通道全部**不改**。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2414", "PlaceWorker 绘制型 AllowsPlacing 帧内重复执行收敛为每帧每格一次", 2, HostGen.V17)]
    public static class G2414
    {
        public static ModuleState State;
        public const string ContractId = "G2414.D9.5.placeworker-draw-allowsplacing-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除的成本\n" +
            "有三种「建造放置预览」的校验回调把画图写进了本该只做判断的入口里 ——\n" +
            "炮塔半径环（每次先在武器表里线性找一遍，再画两个半径的圈）、\n" +
            "乐器作用范围（按乐器半径把整圈格子逐格问一遍「受不受这个乐器影响」，再画边界）、\n" +
            "扬声器连线（半径 12 格约 450+ 格逐格查有没有同类，再画线）。\n" +
            "玩家把鼠标悬停在炮塔/扬声器/乐器上**不动**，这三段扫描与绘制**每帧都会被跑两遍**\n" +
            "游戏自己的放置刷新函数里把同一个鼠标格拿去问了两遍「能不能放」（本模块 IL 实读钉死，\n" +
            "两次读的是同一个局部变量、中间没有任何写点），问一遍就顺带画一遍。\n" +
            "机制：帧内记忆。第二次同参数调用直接作答并跳过原体，那段扫描与绘制本帧不再执行；\n" +
            "未命中/守卫不过/异常一律放行原实现，绝不吐默认值。记忆键含帧号 ⇒ 下一帧立刻重画。\n" +
            "⚠ 覆盖边界（如实登记）：清单里还有一条 `RoadDefGenStep_DryWithFallback::PlaceWorker`，\n" +
            "IL 实读它是 static void PlaceWorker(Map, IntVec3, TerrainDef)，是**道路生成步**，\n" +
            "与上述三段绘制无关；且同一名字同时出现在另两处的清单里，\n" +
            "清单本身也注明「三级回退：去参号」⇒ 判定为检索侧裸名回退造成的假命中。\n" +
            "即便如此，按「缺一条即部分覆盖」的纪律，本模块记为尚未完全覆盖，模块列填 G2414。\n" +
            "⚠ 行为差异（如实登记）：若这三处颜色带透明度，原版画两遍会更浓，本模块只画一遍 ⇒ 线可能略淡。\n" +
            "本模块未在游戏内实测像素，不断言肉眼不可见。\n" +
            "⚠ 残余成本（本模块不覆盖）：约 29 个其它覆写 `AllowsPlacing` 的 PlaceWorker、\n" +
            "以及「沿墙附着」等其它每帧查询，均不在本模块射程内。\n" +
            "挂载目标：PlaceWorker_ShowTurretRadius / _ShowInstrumentAoE / _ShowSpeakerConnections 三个 AllowsPlacing。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2414.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, overflows;
        // ★ RimLean 特敏探针：Slot=manifest行号（307）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 304;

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

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type pwShowTurret, pwShowInstrument, pwShowSpeaker, dpType;
        private static MethodBase mTurret, mInstrument, mSpeaker, mSelectedUpdate;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        
        private const int TurretCodeSize = 115;
        private const int InstrumentCodeSize = 109;
        private const int SpeakerCodeSize = 21;
        private const int SelectedUpdateCodeSize = 282;
        private const int TurretDrawRadiusRingCalls = 2;      // 暖机半径 + 空袭半径
        private const int TurretVerbsFindCalls = 1;
        private const int InstrumentIsAffectedCalls = 1;
        private const int InstrumentDrawFieldEdgesCalls = 1;
        private const int InstrumentNumCellsCalls = 1;
        private const int SpeakerDrawConnectionsCalls = 1;
        private const int SelectedUpdateCanDesignateCalls = 2;  // ★ 生效性结构前提

        private static readonly Type[] Arg6 = new Type[]
        {
            typeof(BuildableDef), typeof(IntVec3), typeof(Rot4), typeof(Map), typeof(Thing), typeof(Thing)
        };

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> r = new List<MethodBase>();
            if (mTurret != null) r.Add(mTurret);
            if (mInstrument != null) r.Add(mInstrument);
            if (mSpeaker != null) r.Add(mSpeaker);
            return r.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodBase PickAllowsPlacing6(Type t)
        {
            if (t == null) return null;
            MethodBase viaAccessTools = AccessTools.Method(t, "AllowsPlacing", Arg6, null);
            if (viaAccessTools != null) return viaAccessTools;
            // 兜底：DeclaredOnly 精确扫一遍（不依赖 AccessTools 重载面）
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
                pwShowTurret = AccessTools.TypeByName("RimWorld.PlaceWorker_ShowTurretRadius");
                pwShowInstrument = AccessTools.TypeByName("RimWorld.PlaceWorker_ShowInstrumentAoE");
                pwShowSpeaker = AccessTools.TypeByName("RimWorld.PlaceWorker_ShowSpeakerConnections");
                dpType = AccessTools.TypeByName("RimWorld.Designator_Place");
                mTurret = PickAllowsPlacing6(pwShowTurret);
                mInstrument = PickAllowsPlacing6(pwShowInstrument);
                mSpeaker = PickAllowsPlacing6(pwShowSpeaker);
                if (dpType != null)
                    mSelectedUpdate = AccessTools.Method(dpType, "SelectedUpdate", new Type[0], null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mTurret = null; mInstrument = null; mSpeaker = null; mSelectedUpdate = null;
            }
        }

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（整段绘制型副作用不执行）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 那会让一次异常把该格的绘制永久钉掉，
        ///   玩家可见面就是「半径环不画了」。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(PlaceWorker __instance, BuildableDef __0, IntVec3 __1, Rot4 __2,
                                  Map __3, Thing __4, Thing __5, ref AcceptanceReport __result,
                                  out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__0 == null || __3 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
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
                // 交给后缀记账：Harmony 后缀拿不到原始实参，键只能由前缀交接。
                pendingValid = true;
                pendingPw = __instance; pendingDef = __0; pendingCell = __1; pendingRot = __2;
                pendingMap = __3; pendingT4 = __4; pendingT5 = __5;
                return true;
            }
            catch (Exception)
            {
                faults++;
                return true;            // fail-safe：宁可多画一次，绝不让半径环消失
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPostfix]
        private static void Postfix(AcceptanceReport __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            // 后缀拿不到原始实参（Harmony 后缀只注入 __instance/__result/__state/__exception），
            // 故记账所需的键由前缀写进暂存字段。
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

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始参数，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static PlaceWorker pendingPw;
        [ThreadStatic] private static BuildableDef pendingDef;
        [ThreadStatic] private static IntVec3 pendingCell;
        [ThreadStatic] private static Rot4 pendingRot;
        [ThreadStatic] private static Map pendingMap;
        [ThreadStatic] private static Thing pendingT4;
        [ThreadStatic] private static Thing pendingT5;

        public static void Clear()
        {
            Memo.Clear();
            memoFrame = -1;
            pendingValid = false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2414要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2414宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (pwShowTurret == null || pwShowInstrument == null || pwShowSpeaker == null)
                return "G2414原 PlaceWorker_ShowTurretRadius / _ShowInstrumentAoE / _ShowSpeakerConnections 类型解析不到";
            if (dpType == null) return "G2414原 RimWorld.Designator_Place 类型解析不到";
            if (mTurret == null || mInstrument == null || mSpeaker == null)
                return "G2414原三 AllowsPlacing 签名解析不到，要求每个恰好 1 份";
            if (mSelectedUpdate == null) return "G2414原 Designator_Place::SelectedUpdate 解析不到（生效性前提读出面失效）";
            if (fFrameCount == null) return "G2414原 Verse.RealTime.frameCount 字段缺失";
            if (!fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G2414原 Verse.RealTime.frameCount 不再是 static int（帧号读出面变了）";

            // 锚点①：三个靶方法的形态
            if (mTurret.DeclaringType != pwShowTurret || mInstrument.DeclaringType != pwShowInstrument ||
                mSpeaker.DeclaringType != pwShowSpeaker)
                return "G2414锚点①失败：靶方法的 DeclaringType 与预期不符";
            MethodBase[] all = new MethodBase[] { mTurret, mInstrument, mSpeaker };
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].IsStatic) return "G2414锚点①失败：靶方法不再是实例方法";
                if (all[i].GetParameters().Length != 6) return "G2414锚点①失败：靶方法参数数变成 " + all[i].GetParameters().Length;
                MethodInfo mi = all[i] as MethodInfo;
                if (mi == null || mi.ReturnType != typeof(AcceptanceReport))
                    return "G2414锚点①失败：返回值类型变成 " +
                           (mi == null ? "(null)" : mi.ReturnType.FullName);
                if (!all[i].IsVirtual) return "G2414锚点①失败：靶方法不再是 virtual override";
                if (all[i].Module == null || all[i].Module.Name != "Assembly-CSharp.dll")
                    return "G2414锚点①失败：靶方法所属模块是 " +
                           (all[i].Module == null ? "(null)" : all[i].Module.Name);
            }

            
            int cTurret = CodeSize(mTurret), cInst = CodeSize(mInstrument), cSpk = CodeSize(mSpeaker);
            if (cTurret != TurretCodeSize)
                return "G2414锚点②失败：ShowTurretRadius.AllowsPlacing codeSize=" + cTurret + "，要求 " + TurretCodeSize;
            if (cInst != InstrumentCodeSize)
                return "G2414锚点②失败：ShowInstrumentAoE.AllowsPlacing codeSize=" + cInst + "，要求 " + InstrumentCodeSize;
            if (cSpk != SpeakerCodeSize)
                return "G2414锚点②失败：ShowSpeakerConnections.AllowsPlacing codeSize=" + cSpk + "，要求 " + SpeakerCodeSize;
            int cSel = CodeSize(mSelectedUpdate);
            if (cSel != SelectedUpdateCodeSize)
                return "G2414锚点②失败：Designator_Place.SelectedUpdate codeSize=" + cSel + "，要求 " + SelectedUpdateCodeSize;

            // 锚点③：三段绘制成本的 IL 形状（≠ 实测值即 Block 自己）
            if (CountCall(mTurret, "Verse.GenDraw", "DrawRadiusRing", 2) != TurretDrawRadiusRingCalls)
                return "G2414锚点③失败：炮塔体内 DrawRadiusRing(2参) 调用数=" +
                       CountCall(mTurret, "Verse.GenDraw", "DrawRadiusRing", 2) + "，要求 " + TurretDrawRadiusRingCalls;
            if (CountCall(mTurret, "System.Collections.Generic.List`1", "Find", 1) != TurretVerbsFindCalls)
                return "G2414锚点③失败：炮塔体内 Verbs.Find 调用数=" +
                       CountCall(mTurret, "System.Collections.Generic.List`1", "Find", 1) + "，要求 " + TurretVerbsFindCalls;
            if (CountCall(mInstrument, "RimWorld.Building_MusicalInstrument", "IsAffectedByInstrument", 4) != InstrumentIsAffectedCalls)
                return "G2414锚点③失败：乐器体内 IsAffectedByInstrument 调用数=" +
                       CountCall(mInstrument, "RimWorld.Building_MusicalInstrument", "IsAffectedByInstrument", 4) + "，要求 " + InstrumentIsAffectedCalls;
            if (CountCall(mInstrument, "Verse.GenDraw", "DrawFieldEdges", 2) != InstrumentDrawFieldEdgesCalls)
                return "G2414锚点③失败：乐器体内 DrawFieldEdges(2参) 调用数=" +
                       CountCall(mInstrument, "Verse.GenDraw", "DrawFieldEdges", 2) + "，要求 " + InstrumentDrawFieldEdgesCalls;
            if (CountCall(mInstrument, "Verse.GenRadial", "NumCellsInRadius", 1) != InstrumentNumCellsCalls)
                return "G2414锚点③失败：乐器体内 NumCellsInRadius 调用数=" +
                       CountCall(mInstrument, "Verse.GenRadial", "NumCellsInRadius", 1) + "，要求 " + InstrumentNumCellsCalls;
            if (CountCall(mSpeaker, "RimWorld.PlaceWorker_ShowSpeakerConnections", "DrawConnections", 3) != SpeakerDrawConnectionsCalls)
                return "G2414锚点③失败：扬声器体内 DrawConnections 调用数=" +
                       CountCall(mSpeaker, "RimWorld.PlaceWorker_ShowSpeakerConnections", "DrawConnections", 3) + "，要求 " + SpeakerDrawConnectionsCalls;

            // ★ 锚点④（生效性前提）：SelectedUpdate 里必须**恰好 2 处** CanDesignateCell 调用。
            //   这正是「每帧两遍同参」的机器判据。漂了 ⇒ 本模块会退化成静默空转 ⇒ Block。
            int nCan = CountCall(mSelectedUpdate, "Verse.Designator", "CanDesignateCell", 1);
            if (nCan != SelectedUpdateCanDesignateCalls)
                return "G2414锚点④失败：Designator_Place.SelectedUpdate 内 CanDesignateCell 调用数=" + nCan +
                       "，要求 " + SelectedUpdateCanDesignateCalls + "（生效性前提漂移，本模块会空转）";

            // 负对照：真正编造的成员名必须解析为 0，否则判据空转
            string[] fakes = new string[] {
                "RimWorld.PlaceWorker_ShowTurretRadiusZZZ2414::AllowsPlacing",
                "RimWorld.PlaceWorker_ShowInstrumentAoEZZZ2414::AllowsPlacing",
                "RimWorld.Designator_PlaceZZZ2414::SelectedUpdate"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].IndexOf(':');
                if (sep < 0) return "G2414负对照失败：条目本身格式错误 " + fakes[i];
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft != null) return "G2414负对照失败：编造类型 " + fakes[i] + " 竟然解析到了（判据空转）";
            }
            if (AccessTools.TypeByName("RimWorld.PlaceWorker_ShowTurretRadiusZZZ2414") != null)
                return "G2414负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(pwShowTurret, "AllowsPlacingZZZ2414", Arg6, null) != null)
                return "G2414负对照失败：编造方法名竟然解析到了（判据空转）";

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
        
        /// ⚠ 返回 -1 = IL 解码失败或 call 操作数解析数为 0 ⇒ 仪器坏了，调用方必须 Block 而不是判负。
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
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带着类型实参，
        /// 例如 `List&lt;VerbProperties&gt;` 的 FullName 是
        /// `System.Collections.Generic.List`1[[Verse.VerbProperties, Assembly-CSharp, ...]]`，
        /// **与 `System.Collections.Generic.List`1` 做字符串全等比较永远为假** ⇒
        /// 判据会静默读成 0（首跑真程序集时实测撞到：
        /// 「G2414锚点③失败：炮塔体内 Verbs.Find 调用数=0，要求 1」）。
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
                DynamicMethod dm = new DynamicMethod("g2414_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Diagnostics()
        {
            return "G2414 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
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
            return "G2414 命中=" + hits + "｜放行原实现=" + misses + "｜故障=" + faults + "｜表满作废=" + overflows + "｜记忆帧=" + memoFrame + "｜表条数=" + Memo.Count + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
