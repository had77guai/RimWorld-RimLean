// G2448 · SelectionDrawer.selectTimes 随「对象离开选择集」逐键清理（消除已损毁/已取消选中对象的引用滞留）

// 合同：G2448.D9.5.selectiondrawer-selecttimes-evict-on-deselect.v1
//

// 「selectTimes是Dictionary<object,float>强引用表，Notify_Selected在每次Select时写入
//   Time.realtimeSinceStartup；选中随后损毁的对象（被击杀pawn、被拆建筑、腐烂尸体）不触发任何移除，
//   单个Deselect（shift反选路径）后键也留存至下次全清，仅ClearSelection（ESC或重新单击空地）
//   时整表清空——长会话玩家不断框选战斗单位/尸体而不清除选择集的场景下，字典持有大量已损毁对象的引用阻止GC回收
//   （对象本体可能被多个系统引用链延长存活）；每帧DrawSelectionOverlays只遍历当前selected故绘制侧无成本，
//   括号绘制查询SelectTimes的TryGetValue为热路径小负担（每物每帧），纯内存侧隐患；200上限的选择列表本身已限规模，
//   风险等级边缘。」
//

// ▓ 宿主 Assembly-CSharp.dll sha256=69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 / 15,632,896 B；
//   Harmony 工坊 0Harmony.dll c8ef7856b2be3cf24b345c9b5c2f197f68fcf92649635064fce7b3ccc8f77cb0 / 2,532,864 B / 3.0.0.0。


//   ⇒ 「以object装箱为键」的强引用表在 1.7 逐字为真。






//   ⇒ **全程序集里没有任何一处按键删除 selectTimes**（IL 普查：384 处 List::RemoveAll 调用点无一作用于它；
//   SelectionDrawer 自身的方法里 0 处 Dictionary::Remove；公开属性 SelectTimes 只有 1 个读取方
//   `RimWorld.SelectionDrawerUtility::DrawSelectionOverlayOnGUI`，它也不删键）⇒ 「只增不减」逐字为真。


//   全程序集唯一调用方：`RimWorld.Selector::Deselect`（4 条指令，纯转发）。
// ▓ ★ 损毁对象的路径（IL 实读）：




//   ⇒ 损毁/脱图的对象**确实会走 Deselect ⇒ DeselectInternal** ⇒ 在那里逐键清理就能断掉这条滞留。


//   `DrawSelectionBracketFor` 的另一个调用方是 `RimWorld.StorageGroupUtility::DrawSelectionOverlaysFor`（传的是储存组对象，
//   它本来就没有 selectTimes 的键）⇒ **「键不存在」是原版已有的常态分支** ⇒ 删键不会引入新分支。
//
// ══ 三、机制 ══
//   在 `RimWorld.Selector::DeselectInternal(object)` 的**后缀**里，把该对象从 `SelectionDrawer.selectTimes` 里删掉
//   （`Dictionary.Remove`）。后缀只在**原体正常跑完**（无异常）时执行。
//   ⇒ 对象一离开选择集（手动取消选中 / shift 反选 / 损毁 / 脱图 / 跨图清理），它的 selectTimes 键立刻被删
//   ⇒ 字典不再持有已损毁对象的强引用 ⇒ 那些对象可以被 GC 回收。
//   ⚠ 原体抛异常 ⇒ 不删键（保守：宁可留一个键，也不动一个可能还在被读的状态）。
//   ⚠ 任何异常 ⇒ 吞掉并计数，**绝不影响宿主**。
//
// ══ 四、覆盖边界 ══

//   `RimWorld.Selector::DeselectInternal()` —— 点名的成本主体就是「DeselectInternal 无清理」，
//   本模块正是在这个成员上补上逐键清理；损毁路径（Thing::Destroy / DeSpawn / DeSpawnOrDeselect）经由
//   RimWorld.Selector::Deselect 同样落到这个成员 ⇒ **该条成本主体已消除**；但同段所提到的「每物每帧 TryGetValue」不在消除范围 ⇒ **部分覆盖**，其余部分尚未处理。
//   （该条另一个被顺带提到的热路径小负担「每物每帧 TryGetValue」**不在**本模块的消除范围里：
//   原文自己写「每帧DrawSelectionOverlays只遍历当前selected故绘制侧无成本」⇒ 绘制侧不是本条的目标成本。）
//
// ══ 五、锚点断言（Validate；任一不过 ⇒ 返回非 null ⇒ Gate Block，模块永不安装）══

//      体内恰好 1 处 List::Contains + 1 处 List::Remove。

//   ③ 写点普查（SelectionDrawer 自身方法，DeclaredOnly）：
//      · `Dictionary::set_Item` 恰好 1 处（Notify_Selected）、`Dictionary::Clear` 恰好 1 处（Clear）、
//      · `Dictionary::Remove` **0 处**（1.7 原版没有按键删除的先例 ⇒ 本模块是第一个 ⇒ 这条断言钉住「原版行为」）；
//      · `get_SelectTimes` 的唯一读取方 `RimWorld.SelectionDrawerUtility::DrawSelectionOverlayOnGUI` 内
//        `Dictionary::Remove` **0 处**。
//   ④ 路径连通性：`RimWorld.Selector::Deselect` 内 `DeselectInternal` 调用数 = 1；
//      `Verse.Thing::Destroy` 与 `Verse.Thing::DeSpawn` 内 `RimWorld.Selector::Deselect/1` 调用数各 = 1
//      （⇒ 损毁对象确实走这条路径，本模块的清理才覆盖得到）。
//   ⑤ 负对照：编造的类型名/方法名/字段名必须解析不到；同名但参数数不同的方法必须解析不到。
//
// ══ 六、行为差异面（如实登记）══
//   ① 删除的是**已不在选择集**的对象的键 ⇒ 绘制侧（DrawSelectionOverlays 只遍历当前选择集）读不到它
//      ⇒ 玩家看不到任何差异。唯一可见差别是 `SelectionDrawer.SelectTimes`（公开字典）里
//      **已取消选中的对象不再留有历史时间戳** —— 1.7 原版程序集内没有任何代码读这个键来做业务判断
//      （唯一读取方是绘制用的 DrawSelectionOverlayOnGUI），外部 mod 若依赖「已取消选中的对象仍在 SelectTimes 里」
//      这一原版怪癖，会看到该对象消失。
//   ② 跨图清理（RimWorld.Selector.SelectInternal 里的循环）调的是 `RimWorld.Selector::Deselect` ⇒ 也会逐键清理
//      ⇒ 被跨图清理掉的对象同样不留键。
//   ③ 本模块**不改变**选择集内容、不改变绘制、不改变任何游戏规则。
//
// ══ 七、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本发生在「对象离开选择集，但 selectTimes 仍留着它的键」这条路径上；
//    离开选择集**只有**一条路径：`RimWorld.Selector::Deselect` → `RimWorld.Selector::DeselectInternal`（IL 普查：List::Remove 只有这一处写点）
//    ⇒ 本模块挂在这条路径上，路必经。
// ── R2（逐路径点名）：该条的主体成员（DeselectInternal）已覆盖；但同段所提到的「每物每帧 TryGetValue」不在消除范围 ⇒ 部分覆盖，其余部分尚未处理。
// ── R3（安全阀）：安全阀 = 「原体抛异常 ⇒ 不删键」+「任何异常 ⇒ 吞掉计数，不影响宿主」；
//    异常路径下本模块不省成本（键仍滞留），行为与原版一致。
// ── R4（生效性闸）：本模块**不含**时间窗/节奏门/计数门；命中判据是「对象离开了选择集」，
//    而这条路径由 IL 普查证明是唯一的 ⇒ 命中即等价。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2448", "SelectionDrawer.selectTimes 随对象离开选择集逐键清理（消除已损毁对象引用滞留）", 4, HostGen.V17)]
    public static class G2448
    {
        public static ModuleState State;
        public const string ContractId = "G2448.D9.5.selectiondrawer-selecttimes-evict-on-deselect.v1";

        public static string ContractDescription =
            "本模块消除的成本\n" +
            "同靶披露（同靶共存逐对核对 + 组合实测）：本模块与 G2446 同挂 RimWorld.Selector::DeselectInternal(Object)；写集——本模块只写宿主那一个 SelectionDrawer.selectTimes 字典（逐键清理），G2446 只写自有的 HashSet 镜像 ⇒ 两块写集互不相交；组合实测——两者同装后该补丁目标的方法指纹 11 / bodyLen 28 前后不变，两个模块的 Validate 全部 PASS；G2446 跳体时本模块的后缀照常执行、键照常被清掉 ⇒ 本模块断强引用这一核心价值一点不丢 ⇒ 两个改写同时在场、互不破坏，判「A 可共存」，该同靶对的共存判定已全覆盖；分工——本模块负责把已损毁对象从 SelectTimes 逐键清理，G2446 负责选择集镜像的建立与对账；本模块的条目终态沿用既有判定，本次披露只追加同靶证据与共存结论。\n" +
            "RimWorld.SelectionDrawer 有一张 static Dictionary<object,float> selectTimes，\n" +
            "每次选中都会往里写一条「这个对象是什么时候被选中的」；它是**强引用表**，\n" +
            "而 1.7 原版里**没有任何一处按键删它** —— 只有整表清空（ESC / 点空地清选择）才把键清掉。\n" +
            "⇒ 玩家框选过战斗单位、尸体、拆掉的建筑之后，这些已损毁对象被字典强引用着，GC 收不走，\n" +
            "长会话里越积越多。\n" +
            "机制：在 RimWorld.Selector.DeselectInternal（= 对象离开选择集的唯一入口）后缀里，\n" +
            "把该对象从 selectTimes 里删掉。\n" +
            "1.7 IL 实读：Verse.Thing::Destroy、Thing::DeSpawn、\n" +
            "Thing::DeSpawnOrDeselect 三处都调 Find.Selector.Deselect(this) ⇒\n" +
            "被击杀的 pawn、腐烂的尸体、被拆的建筑走的正是这条路径 ⇒ 它们的键会被立刻删掉。\n" +
            "安全阀：原体抛异常 ⇒ 不删键（宁可留一个键，也不动可能还在被读的状态）；任何异常 ⇒ 吞掉并计数，\n" +
            "绝不影响宿主。\n" +
            "\n"
            + "  模块归属保留本模块。\n"
            + "  （全量覆盖度审计：本模块后缀消掉的是主缺陷（已损毁对象的强引用滞留）；\n"
            + "  但同段逐字点名「括号绘制查询 SelectTimes 的 TryGetValue 为热路径小负担（每物每帧）」，\n"
            + "  本模块合同自陈该负担不在消除范围里；「每帧 DrawSelectionOverlays 只遍历当前 selected\n"
            + "  故绘制侧无成本」的否定句，主语是**遍历**，不含 TryGetValue ⇒ 该成员未被消除。）\n"
            + "  该条只点名 1 个成员\n" +
            "RimWorld.Selector::DeselectInternal，点名的成本主体就是「DeselectInternal 无清理」，\n" +
            "本模块正是在这个成员上补上逐键清理 ⇒ **该条成本主体已消除**；但同段所提到的「每物每帧 TryGetValue」不在本模块消除范围 ⇒ **部分覆盖**，其余部分尚未处理（模块归属保留本模块）。\n" +
            "（顺带提到的「每物每帧 TryGetValue 小负担」不属本条的目标成本：自己写\n" +
            "「每帧DrawSelectionOverlays只遍历当前selected故绘制侧无成本」。）\n" +
            "1.7 IL 实读读数：宿主 Assembly-CSharp.dll sha256=69cf3559…、\n" +
            "Harmony 0Harmony.dll c8ef7856…（3.0.0.0）；Notify_Selected codeSize=17/insns=5、\n" +
            "SelectionDrawer.Clear codeSize=11/insns=3、DeselectInternal codeSize=28/insns=11。\n" +
            "行为差异面：删的是**已不在选择集**的对象的键 ⇒ 绘制侧（只遍历当前选择集）读不到它 ⇒ 玩家看不到差异；\n" +
            "唯一差别是公开字典 SelectTimes 里已取消选中的对象不再留时间戳（1.7 原版程序集内没有代码拿它做业务判断）。\n" +
            "补丁目标：RimWorld.Selector.DeselectInternal（后缀：逐键清理）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2448.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（347）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 346;

        private static long evicted, missing, faults;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type selType, drawerType, drawerUtilType, thingType;
        private static FieldInfo fSelectTimes;
        private static MethodBase mDeselectInternal, mSelectorDeselect, mDrawerClear, mNotifySelected;
        private static MethodBase mThingDestroy, mThingDeSpawn, mDrawerUtilDrawOverlay;
        private static bool resolved;

        
        private const int DeselectInternalCodeSize = 28;
        private const int DeselectInternalInsns = 11;
        private const int NotifySelectedCodeSize = 17;
        private const int NotifySelectedInsns = 5;
        private const int DrawerClearCodeSize = 11;
        private const int DrawerClearInsns = 3;

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mDeselectInternal == null) return new MethodBase[0];
            return new MethodBase[] { mDeselectInternal };
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                selType = AccessTools.TypeByName("RimWorld.Selector");
                drawerType = AccessTools.TypeByName("RimWorld.SelectionDrawer");
                drawerUtilType = AccessTools.TypeByName("RimWorld.SelectionDrawerUtility");
                thingType = AccessTools.TypeByName("Verse.Thing");
                if (selType == null || drawerType == null) return;
                mDeselectInternal = AccessTools.Method(selType, "DeselectInternal", new Type[] { typeof(object) }, null);
                mSelectorDeselect = AccessTools.Method(selType, "Deselect", new Type[] { typeof(object) }, null);
                mDrawerClear = AccessTools.Method(drawerType, "Clear", Type.EmptyTypes, null);
                mNotifySelected = AccessTools.Method(drawerType, "Notify_Selected", new Type[] { typeof(object) }, null);
                if (drawerUtilType != null)
                    mDrawerUtilDrawOverlay = AccessTools.Method(drawerUtilType, "DrawSelectionOverlayOnGUI", Type.EmptyTypes, null);
                if (thingType != null)
                {
                    mThingDestroy = AccessTools.Method(thingType, "Destroy", null, null);
                    mThingDeSpawn = AccessTools.Method(thingType, "DeSpawn", null, null);
                }
                FieldInfo f = null;
                try { f = drawerType.GetField("selectTimes", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public); }
                catch (Exception) { f = null; }
                if (f != null && f.IsStatic && f.FieldType == typeof(Dictionary<object, float>)) fSelectTimes = f;
            }
            catch (Exception)
            {
                selType = null; drawerType = null; drawerUtilType = null; thingType = null;
                fSelectTimes = null;
                mDeselectInternal = null; mSelectorDeselect = null; mDrawerClear = null; mNotifySelected = null;
                mThingDestroy = null; mThingDeSpawn = null; mDrawerUtilDrawOverlay = null;
            }
        }

        // ══ 补丁 ═══════════════════════════════════════════════════

        /// <summary>
        /// 对象离开选择集 ⇒ 把它在 selectTimes 里的键删掉（断掉对已损毁对象的强引用）。
        /// ⚠ 原体抛异常 ⇒ 不删键；任何异常 ⇒ 吞掉计数，绝不影响宿主。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "DeselectInternal")]
        [HarmonyPostfix]
        private static void PostfixDeselectInternal(RimWorld.Selector __instance, object __0, Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (__exception != null) { if (meter) ModuleProbe.Miss(Slot); return; }   // 原体没跑完 ⇒ 保守，不动键
                if (__0 == null || fSelectTimes == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                Dictionary<object, float> dict = fSelectTimes.GetValue(null) as Dictionary<object, float>;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                if (dict.Remove(__0)) { if (meter) ModuleProbe.Hit(Slot); evicted++; } else { if (meter) ModuleProbe.Miss(Slot); missing++; }
            }
            catch (Exception) { faults++; }
        }

        // ══ 锚点断言 ═══════════════════════════════════════════════

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2448要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2448宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (selType == null) return "G2448原 RimWorld.Selector 类型解析不到";
            if (drawerType == null) return "G2448原 RimWorld.SelectionDrawer 类型解析不到";
            if (mDeselectInternal == null) return "G2448原 RimWorld.Selector.DeselectInternal(object) 解析不到";
            if (mSelectorDeselect == null) return "G2448原 RimWorld.Selector.Deselect(object) 解析不到";
            if (mDrawerClear == null) return "G2448原 SelectionDrawer.Clear() 解析不到";
            if (mNotifySelected == null) return "G2448原 SelectionDrawer.Notify_Selected(object) 解析不到";
            if (fSelectTimes == null) return "G2448原 SelectionDrawer.selectTimes（static Dictionary<object,float>）解析不到";
            if (thingType == null) return "G2448原 Verse.Thing 类型解析不到";
            if (mThingDestroy == null) return "G2448原 Verse.Thing::Destroy 解析不到";
            if (mThingDeSpawn == null) return "G2448原 Verse.Thing::DeSpawn 解析不到";

            // 锚点①：靶方法形态
            if (mDeselectInternal.IsStatic) return "G2448锚点①失败：DeselectInternal 不再是实例方法";
            if (mDeselectInternal.GetParameters().Length != 1)
                return "G2448锚点①失败：DeselectInternal 参数数变成 " + mDeselectInternal.GetParameters().Length;
            MethodInfo mi = mDeselectInternal as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void))
                return "G2448锚点①失败：DeselectInternal 返回值类型变成 " + (mi == null ? "(null)" : mi.ReturnType.FullName);
            int c = CodeSize(mDeselectInternal);
            if (c != DeselectInternalCodeSize)
                return "G2448锚点①失败：DeselectInternal codeSize=" + c + "，要求 " + DeselectInternalCodeSize;
            List<CodeInstruction> il = Insns(mDeselectInternal);
            if (il == null || il.Count != DeselectInternalInsns)
                return "G2448锚点①失败：DeselectInternal 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + DeselectInternalInsns;
            int nContains = CountListOp(il, "Contains");
            int nRemove = CountListOp(il, "Remove");
            if (nContains != 1) return "G2448锚点①失败：DeselectInternal 内 List::Contains 数=" + nContains + "，要求 1";
            if (nRemove != 1) return "G2448锚点①失败：DeselectInternal 内 List::Remove 数=" + nRemove + "，要求 1";

            // 锚点②：selectTimes 字段形态
            if (!fSelectTimes.IsStatic) return "G2448锚点②失败：selectTimes 不再是 static";
            if (fSelectTimes.DeclaringType != drawerType) return "G2448锚点②失败：selectTimes 的声明类型变了";
            if (fSelectTimes.FieldType != typeof(Dictionary<object, float>))
                return "G2448锚点②失败：selectTimes 的类型变成 " + fSelectTimes.FieldType.FullName;

            // 锚点③：写点普查（SelectionDrawer 自身 + 公开字典的唯一读取方）
            c = CodeSize(mNotifySelected);
            if (c != NotifySelectedCodeSize)
                return "G2448锚点③失败：Notify_Selected codeSize=" + c + "，要求 " + NotifySelectedCodeSize;
            il = Insns(mNotifySelected);
            if (il == null || il.Count != NotifySelectedInsns)
                return "G2448锚点③失败：Notify_Selected 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + NotifySelectedInsns;
            int nSet = CountDictOp(il, "set_Item");
            if (nSet != 1) return "G2448锚点③失败：Notify_Selected 内 Dictionary::set_Item 数=" + nSet + "，要求 1";
            c = CodeSize(mDrawerClear);
            if (c != DrawerClearCodeSize)
                return "G2448锚点③失败：SelectionDrawer.Clear codeSize=" + c + "，要求 " + DrawerClearCodeSize;
            il = Insns(mDrawerClear);
            if (il == null || il.Count != DrawerClearInsns)
                return "G2448锚点③失败：SelectionDrawer.Clear 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + DrawerClearInsns;
            int nClear = CountDictOp(il, "Clear");
            if (nClear != 1) return "G2448锚点③失败：SelectionDrawer.Clear 内 Dictionary::Clear 数=" + nClear + "，要求 1";
            int nRemoveDrawer = 0, nSetDrawer = 0, nClearDrawer = 0;
            {
                const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                MethodBase[] ms = drawerType.GetMethods(F);
                foreach (MethodBase m in ms)
                {
                    List<CodeInstruction> x = Insns(m);
                    if (x == null) continue;
                    nRemoveDrawer += CountDictOp(x, "Remove");
                    nSetDrawer += CountDictOp(x, "set_Item");
                    nClearDrawer += CountDictOp(x, "Clear");
                }
            }
            if (nRemoveDrawer != 0)
                return "G2448锚点③失败：SelectionDrawer 自身方法内出现 Dictionary::Remove ×" + nRemoveDrawer
                     + "（1.7 原版没有按键删除的先例，这个前提变了）";
            if (nSetDrawer != 1) return "G2448锚点③失败：SelectionDrawer 内 Dictionary::set_Item 数=" + nSetDrawer + "，要求 1";
            if (nClearDrawer != 1) return "G2448锚点③失败：SelectionDrawer 内 Dictionary::Clear 数=" + nClearDrawer + "，要求 1";
            if (mDrawerUtilDrawOverlay != null)
            {
                List<CodeInstruction> x = Insns(mDrawerUtilDrawOverlay);
                if (x == null) return "G2448锚点③失败：读 DrawSelectionOverlayOnGUI 的 IL 失败（仪器坏了 ⇒ 按判负处理）";
                int n = CountDictOp(x, "Remove");
                if (n != 0)
                    return "G2448锚点③失败：公开字典 SelectTimes 的唯一读取方 DrawSelectionOverlayOnGUI 内出现 Dictionary::Remove ×" + n;
            }

            // 锚点④：路径连通性
            il = Insns(mSelectorDeselect);
            if (il == null) return "G2448锚点④失败：读 RimWorld.Selector.Deselect 的 IL 失败（仪器坏了 ⇒ 按判负处理）";
            int nDi = 0;
            for (int i = 0; i < il.Count; i++)
            {
                MethodBase mb = il[i].operand as MethodBase;
                if (mb != null && mb.Name == "DeselectInternal" && mb.DeclaringType == selType) nDi++;
            }
            if (nDi != 1) return "G2448锚点④失败：RimWorld.Selector.Deselect 内 DeselectInternal 调用数=" + nDi + "，要求 1";
            il = Insns(mThingDestroy);
            if (il == null) return "G2448锚点④失败：读 Thing::Destroy 的 IL 失败（仪器坏了 ⇒ 按判负处理）";
            if (CountSelectorDeselect(il) != 1)
                return "G2448锚点④失败：Thing::Destroy 内 RimWorld.Selector::Deselect/1 调用数≠1（损毁对象不走这条路径了）";
            il = Insns(mThingDeSpawn);
            if (il == null) return "G2448锚点④失败：读 Thing::DeSpawn 的 IL 失败（仪器坏了 ⇒ 按判负处理）";
            if (CountSelectorDeselect(il) != 1)
                return "G2448锚点④失败：Thing::DeSpawn 内 RimWorld.Selector::Deselect/1 调用数≠1（脱图对象不走这条路径了）";

            // 负对照
            if (AccessTools.TypeByName("RimWorld.SelectionDrawerZZZ2448") != null)
                return "G2448负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(drawerType, "Notify_SelectedZZZ2448", new Type[] { typeof(object) }, null) != null)
                return "G2448负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(selType, "DeselectInternalZZZ2448", new Type[] { typeof(object) }, null) != null)
                return "G2448负对照失败：编造方法名竟然解析到了（判据空转）";
            // ⚠ 不能拿「同名但参数类型不同 ⇒ 解析不到」当负对照：实测 Harmony 3.0 的 AccessTools.Method
            //   在参数类型对不上时**仍会返回**该名字的方法 ⇒ 该写法会误判 Block（首跑实测即被误判）
            
            if (mDeselectInternal.GetParameters()[0].ParameterType != typeof(object))
                return "G2448锚点①失败：DeselectInternal 参数类型变成 " + mDeselectInternal.GetParameters()[0].ParameterType.FullName;
            if (drawerType.GetField("selectTimesZZZ2448", BindingFlags.Static | BindingFlags.NonPublic) != null)
                return "G2448负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static int CountListOp(List<CodeInstruction> il, string name)
        {
            if (il == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in il)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodBase mb = ci.operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != name) continue;
                if (!TypeMatches(mb.DeclaringType, "System.Collections.Generic.List`1")) continue;
                n++;
            }
            return n;
        }

        private static int CountDictOp(List<CodeInstruction> il, string name)
        {
            if (il == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in il)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodBase mb = ci.operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != name) continue;
                if (!TypeMatches(mb.DeclaringType, "System.Collections.Generic.Dictionary`2")) continue;
                n++;
            }
            return n;
        }

        private static int CountSelectorDeselect(List<CodeInstruction> il)
        {
            if (il == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in il)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodBase mb = ci.operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != "Deselect") continue;
                if (mb.DeclaringType == null || mb.DeclaringType.Name != "Selector") continue;
                if (mb.GetParameters().Length != 1) continue;
                n++;
            }
            return n;
        }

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

        /// <summary>取原方法指令（Harmony 3.0 没有 AccessTools.GetInstructions ⇒ 走 PatchProcessor）。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2448_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        /// <summary>⚠ 泛型实例的 FullName 带类型实参 ⇒ 必须走 GetGenericTypeDefinition() 做比较。</summary>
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

        public static string Report()
        {
            return "G2448 evicted=" + evicted + " missing=" + missing + " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2448 逐键清理=" + evicted + " 本来就没有键=" + missing + " 故障=" + faults
                 + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "evicted=" + evicted + " missing=" + missing + " faults=" + faults
                 + " targets=" + Targets().Length;
        }
    }
}
