// G2442 · 框选释放帧内 DragBox.ScreenRect 重复换算收敛为 1 次（调用域记忆）


// 合同：G2442.D9.5.dragbox-screenrect-callscope-memo.v1
//
// ══ 一、本模块消除的成本（条目原文逐字）══

//   DragBoxOnGUI每帧绘制拖拽框（742672）但换算仅MouseUp求值集中。"

//   SelectInsideDragBox多次访问形成重复换算。"
// ⇒ **同一段成本被两条条目同时点名**（两条指向同一段 IL）⇒ 按附带要求，
//   **两条 key 都写进本合同的「覆盖条目」段**。
//
// ══ 二、1.7 真程序集 IL 实读（本轮实测）══

//   宿主程序集 / 15,632,896 B（Get-FileHash 实测）；Harmony 工坊 0Harmony.dll = c8ef7856…8f77cb0 / 2,532,864 B。
//
// ▓【被点名成员的真实形态】`RimWorld.DragBox::get_ScreenRect`（**56 条指令**，Public, SpecialName，
//   返回 `UnityEngine.Rect`）：

//     IL[ 4- 5] call Verse.UI::get_MousePositionOnUIInverted/0
//     IL[ 6-35] x/y 的 min/max 归一（纯算术）

//   而 `Verse.UI::MapToUIPosition(Vector3)`（**15 条指令**）本体是：



//   ⇒ 每次读一次 ScreenRect = **1 次原生相机投影 + 2 次 Vector2 堆分配 + ~71 条指令**。
//
// ▓【重复点 —— 本模块要消除的对象】`RimWorld.Selector::SelectInsideDragBox`（**204 条指令**，Private, Instance, void）
//   在**一次**调用里读了 **5 次** `dragBox.ScreenRect`：





//                → call ThingSelectionUtility::MultiSelectableThingsInScreenRectDistinct/1 → Enumerable::ToList

//                → call ThingSelectionUtility::MultiSelectableZonesInScreenRectDistinct/2

//                → call ThingSelectionUtility::MultiSelectablePlansInScreenRectDistinct/2
//   ⇒ 条目原文「SelectInsideDragBox多次访问形成重复换算」**逐字为真**，实测重复次数 = **5**。
//
// ▓【为什么这 5 次的值必然相同（记忆成立的前提）】
//   `get_ScreenRect` 的全部输入只有三项：

//     ② `UI.MousePositionOnUIInverted`（Unity 鼠标位置）—— 一次同步调用内**不会变**；
//     ③ `Find.Camera` 的投影（相机变换/投影矩阵）—— 相机只在游戏的 update 阶段更新，
//        **不会在一次同步方法调用中途变**；`UI.screenHeight` 同理。
//   ⇒ **一次 SelectInsideDragBox 调用内，5 次读到的 ScreenRect 逐位相同** ⇒ 记忆是逐位等价的。
//
// ══ 三、机制 ══
//   **调用域记忆**（不是帧级记忆 —— 帧级记忆会跨到 DragBoxOnGUI 那条路径上，而那条路径的相机可能在帧内变）。
//   作用域 = 一次 `RimWorld.Selector::SelectInsideDragBox` 调用（prefix 开 / finalizer 关（成功与异常路径各关一次，不泄漏深度；见 ScopeFinalizer））。
//   作用域内第 1 次读 `DragBox.get_ScreenRect` ⇒ **放行原体**，由同一目标上的 postfix 记下真值；
//   第 2..5 次 ⇒ 写 `__result` 并 **return false**（跳原体，直接回填记忆值）。
//   作用域外（DragBoxOnGUI 每帧那次、以及任何其它调用方）**完全放行**，对全游戏零影响。
//   ⚠ 作用域结束即**丢弃**记忆 ⇒ 跨调用零缓存，不存在过期答案。
//   ⚠ 记忆还按**拖拽框实例**核对 ⇒ 作用域内若换了实例 ⇒ 放行原体（不误用别实例的值）。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本只发生在「框选 MouseUp 的一次 SelectInsideDragBox 内重复读同一个
//    拖拽矩形」这条路径上。1.7 IL 实读：该方法体内 get_ScreenRect 恰好 5 次，且**全部**读同一个
//    `Selector::dragBox` 字段 ⇒ 本模块的挂载点（get_ScreenRect + SelectInsideDragBox）**都在这条路径上**。
// ── R2（逐路径点名）：见合同「覆盖条目」段 —— **两条**条目都只被本模块覆盖了「重复换算」这一段，
//    其余成员的成本**未被消除** ⇒ 两条都记为尚未完全覆盖（只覆盖部分路径时不记已修复）。
// ── R3（安全阀）：作用域外完全放行；实例不符放行；任何异常放行；作用域结束即丢记忆。
// ── R4（生效性前提）：机制**不含**任何时间窗口 / 节奏门 / 计数门 —— 作用域 = 一次 SelectInsideDragBox 调用，
//    而重复换算**恰恰只发生在那一次调用里** ⇒ 成本存在的那一次，机制必然触发；不存在空转。
//
// ══ 五、行为差异面（逐字，供对照）══
//   **在框选释放这一帧内逐位无差异**：5 次读到的矩形与原版逐位相同（前提见上面 IL 实读）。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：


//     则第 2..5 次读到的矩形会是**进入作用域那一刻**的矩形而不是那一刻之后的。
//     1.7 原版该段无回调点 ⇒ 在本工程判定下不可达。
//   ⇒ 玩家可见面：**无**。框选选中了哪些东西、选中顺序、框的位置，全部与原版一致。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G2442", "框选释放帧内 DragBox.ScreenRect 重复换算收敛为 1 次（调用域记忆）", 2, HostGen.V17)]
    public static class G2442
    {
        public static ModuleState State;
        private const int Slot = 342;
        public const string ContractId = "G2442.D9.5.dragbox-screenrect-callscope-memo.v1";

        public const string ContractDescription =
        "补充列出该条点名的其余成员：RimWorld.ThingSelectionUtility::GetMapRect。\n" +
            "本模块消除的成本（观察类）\n" +
            "与问题类共同指向的同一段成本\n" +
            "（两处指向同一段 IL）\n" +
            "玩家拉框选东西、松开鼠标的那一瞬间，游戏要把「屏幕矩形」换算成地图坐标，**同一个拖拽矩形被换算了 5 次**。\n" +
            "1.7 IL 实读钉死：框选函数 SelectInsideDragBox 一次调用里连着读 5 次那个矩形，\n" +
            "而每读一次就要做 **1 次原生相机投影 + 2 次向量堆分配 + 约 71 条指令**。\n" +
            "机制：**调用域记忆**。作用域 = 一次框选函数调用；第一次读放行原体并记下真值，\n" +
            "后 4 次直接回填记忆值、跳过换算。作用域一结束记忆即丢弃 ⇒ 跨调用零缓存、不存在过期答案；\n" +
            "作用域之外（每帧画拖拽框那条路径等）完全放行，对全游戏零影响。\n" +
            "为什么记忆是逐位等价的（1.7 IL 实读）：这个矩形的全部输入只有三项 —— 拖拽起点（一次调用内无写点）、\n" +
            "鼠标位置（一次同步调用内不变）、相机投影（相机只在 update 阶段更新，不会中途变）⇒ 5 次读到的是同一个值。\n" +
            "\n" +
            "  该条其余点名成员（DesignationDragger.DraggerUpdate 对比侧 / ColonistBar.MapColonistsOrCorpsesInScreenRect /\n" +
            "  WidgetRow.LeftX）的成本**未被消除**。\n" +
            "\n" +
            "  该条其余点名成员（逐格全格扫描 / EdgeCells 二次扫描 / 五轮 Where / ColonistBar 前缀检索 / SelectableByMapClick /\n" +
            "  Fogged / OccupiedRect / GetItemCount / GetZone / GetPlan / SpawnedParentOrMe）的成本**未被消除**。\n" +
            "安全阀：作用域（一次 SelectInsideDragBox 调用）之外**完全放行**；记忆的拖拽框实例与当前实例不符 ⇒ 放行；\n" +
            "   **任何异常** ⇒ 放行原实现；作用域结束即丢弃记忆 ⇒ 跨调用**零缓存**。\n" +
            "⚠ 行为差异面：框选释放这一帧内**逐位无差异**（5 次读到的矩形与原版相同）。\n" +
            "   唯一差异：若第三方 mod 在框选函数执行**中途**移动相机或改了拖拽起点，后 4 次读到的是**进入作用域那一刻**的矩形；\n" +
            "   1.7 原版该段无任何 mod 可插入的回调点 ⇒ 在本工程判定下不可达。\n" +
            "挂载点：RimWorld.DragBox::get_ScreenRect（prefix 命中写 __result 并 return false；postfix 记真值）\n" +
            "      + RimWorld.Selector::SelectInsideDragBox（prefix 开作用域 / finalizer 关作用域，异常路径同样关并原样回传原异常）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2442.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, scopes;

        // ── 调用域记忆（作用域 = 一次 SelectInsideDragBox 调用）──
        private static int scopeDepth;
        private static bool memoValid;
        private static RimWorld.DragBox memoOwner;
        private static UnityEngine.Rect memoRect;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type dragBoxType, selectorType, uiType;
        private static MethodBase mGetScreenRect, mSelectInsideDragBox, mMapToUIPosition;
        private static bool resolved;

        
        private const int GetScreenRectInsns = 56;        // RimWorld.DragBox::get_ScreenRect
        private const int SelectInsideDragBoxInsns = 204; // RimWorld.Selector::SelectInsideDragBox
        private const int MapToUIPositionInsns = 15;       // Verse.UI::MapToUIPosition
        // ★ R4 结构前提：SelectInsideDragBox 体内必须**恰好**读 5 次 get_ScreenRect
        private const int ScreenRectReadsInSelect = 5;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mGetScreenRect != null) list.Add(mGetScreenRect);
            if (mSelectInsideDragBox != null) list.Add(mSelectInsideDragBox);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                dragBoxType = AccessTools.TypeByName("RimWorld.DragBox");
                selectorType = AccessTools.TypeByName("RimWorld.Selector");
                uiType = AccessTools.TypeByName("Verse.UI");
                if (dragBoxType != null)
                    mGetScreenRect = AccessTools.Method(dragBoxType, "get_ScreenRect", new Type[0], null);
                if (selectorType != null)
                    mSelectInsideDragBox = AccessTools.Method(selectorType, "SelectInsideDragBox", new Type[0], null);
                if (uiType != null)
                    mMapToUIPosition = AccessTools.Method(uiType, "MapToUIPosition", new Type[] { typeof(Vector3) }, null);
            }
            catch (Exception)
            {
                mGetScreenRect = null; mSelectInsideDragBox = null; mMapToUIPosition = null;
            }
        }

        // ══ 作用域开关：RimWorld.Selector::SelectInsideDragBox ═════════════════════
        [HarmonyPatch(typeof(RimWorld.Selector), "SelectInsideDragBox")]
        [HarmonyPrefix]
        private static void ScopePrefix(out int __state)
        {
            __state = 0;                 // 默认「前缀没跑过」⇒ Finalizer 侧不关作用域（不漏减）
            try
            {
                if (State == null || !State.Active) return;
                scopeDepth++;
                __state = 1;             // 守卫：作用域确实开起来了，Finalizer 关时认这个
                scopes++;
                memoValid = false; memoOwner = null; memoRect = new UnityEngine.Rect();
            }
            catch (Exception) { faults++; }
        }

        /// <summary>
        
        /// catch(e) { __exception = e } finally { finalizer(__exception) }，原体抛异常时
        /// 普通 Postfix 不执行（旧 ScopePostfix 形态会令 scopeDepth 永久泄漏、记忆窗口常开）。
        /// Finalizer 在成功与异常路径上各恰好执行一次；__state 守卫保证前缀开过才关，不双减。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "SelectInsideDragBox")]
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception, int __state)
        {
            try
            {
                if (__state != 0)
                {
                    scopeDepth--;
                    if (scopeDepth <= 0)
                    {
                        scopeDepth = 0;
                        memoValid = false; memoOwner = null; memoRect = new UnityEngine.Rect();
                    }
                    else
                    {
                        // 嵌套（1.7 上不会发生）⇒ 放弃外层记忆，下一次访问重新算 —— 逐位正确，只是慢一点。
                        memoValid = false; memoOwner = null; memoRect = new UnityEngine.Rect();
                    }
                }
            }
            catch (Exception) { faults++; }
            return __exception;          // 原样回传，绝不吞异常
        }

        // ══ 记忆本体：RimWorld.DragBox::get_ScreenRect ══════════════════════════════
        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳原体：不重做换算）。
        /// 作用域外 / 第一次读 / 实例不符 / 任何异常 ⇒ return true，放行原实现。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.DragBox), "get_ScreenRect")]
        [HarmonyPrefix]
        private static bool ScreenRectPrefix(RimWorld.DragBox __instance, ref UnityEngine.Rect __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (scopeDepth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }          // 作用域外 ⇒ 零影响，放行
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }               // 第一次读 ⇒ 放行原体，由后缀记下真值
                if (!ReferenceEquals(memoOwner, __instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }  // 别实例 ⇒ 放行
                __result = memoRect;
                if (meter) ModuleProbe.Hit(Slot);                       // 写 __result + return false 才是「跳过原体并采用本值」
                hits++;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;                               // fail-safe：宁可多重算一次，绝不给错矩形
            }
        }

        /// <summary>只在原体真的跑完时记真值（跳体那次回填的是同一个值，重记无害且幂等）。</summary>
        [HarmonyPatch(typeof(RimWorld.DragBox), "get_ScreenRect")]
        [HarmonyPostfix]
        private static void ScreenRectPostfix(RimWorld.DragBox __instance, UnityEngine.Rect __result)
        {
            try
            {
                if (State == null || !State.Active) return;
                if (scopeDepth <= 0) return;
                memoOwner = __instance; memoRect = __result; memoValid = true;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            hits = 0; misses = 0; faults = 0; scopes = 0;
            scopeDepth = 0; memoValid = false; memoOwner = null; memoRect = new UnityEngine.Rect();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2442要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2442宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (dragBoxType == null) return "G2442原 RimWorld.DragBox 类型解析不到";
            if (selectorType == null) return "G2442原 RimWorld.Selector 类型解析不到";
            if (uiType == null) return "G2442原 Verse.UI 类型解析不到";
            if (mGetScreenRect == null) return "G2442原 RimWorld.DragBox.get_ScreenRect 解析不到";
            if (mSelectInsideDragBox == null) return "G2442原 RimWorld.Selector.SelectInsideDragBox 解析不到";
            if (mMapToUIPosition == null) return "G2442原 Verse.UI.MapToUIPosition 解析不到";

            // 锚点①：目标方法形态
            MethodInfo gsr = mGetScreenRect as MethodInfo;
            if (gsr == null) return "G2442锚点①失败：get_ScreenRect 不是 MethodInfo";
            if (gsr.IsStatic) return "G2442锚点①失败：get_ScreenRect 不再是实例方法";
            if (!gsr.IsSpecialName) return "G2442锚点①失败：get_ScreenRect 不再是属性 getter";
            if (gsr.ReturnType != typeof(UnityEngine.Rect))
                return "G2442锚点①失败：get_ScreenRect 返回值类型变成 " + gsr.ReturnType.FullName;
            if (gsr.GetParameters().Length != 0) return "G2442锚点①失败：get_ScreenRect 参数数不为 0";
            if (gsr.Module == null || gsr.Module.Name != "Assembly-CSharp.dll")
                return "G2442锚点①失败：get_ScreenRect 所属模块是 " + (gsr.Module == null ? "(null)" : gsr.Module.Name);

            MethodInfo sib = mSelectInsideDragBox as MethodInfo;
            if (sib == null) return "G2442锚点①失败：SelectInsideDragBox 不是 MethodInfo";
            if (sib.IsStatic) return "G2442锚点①失败：SelectInsideDragBox 不再是实例方法";
            if (sib.ReturnType != typeof(void)) return "G2442锚点①失败：SelectInsideDragBox 返回值类型变成 " + sib.ReturnType.FullName;
            if (sib.GetParameters().Length != 0) return "G2442锚点①失败：SelectInsideDragBox 参数数不为 0";
            if (sib.Module == null || sib.Module.Name != "Assembly-CSharp.dll")
                return "G2442锚点①失败：SelectInsideDragBox 所属模块是 " + (sib.Module == null ? "(null)" : sib.Module.Name);

            MethodInfo mtu = mMapToUIPosition as MethodInfo;
            if (mtu == null) return "G2442锚点①失败：MapToUIPosition 不是 MethodInfo";
            if (!mtu.IsStatic) return "G2442锚点①失败：MapToUIPosition 不再是 static";
            if (mtu.GetParameters().Length != 1 || mtu.GetParameters()[0].ParameterType != typeof(Vector3))
                return "G2442锚点①失败：MapToUIPosition 参数序列变了";

            
            int n1 = InsnCount(mGetScreenRect);
            if (n1 != GetScreenRectInsns)
                return "G2442锚点②失败：DragBox.get_ScreenRect 指令数=" + n1 + "，要求 " + GetScreenRectInsns;
            int n2 = InsnCount(mSelectInsideDragBox);
            if (n2 != SelectInsideDragBoxInsns)
                return "G2442锚点②失败：Selector.SelectInsideDragBox 指令数=" + n2 + "，要求 " + SelectInsideDragBoxInsns;
            int n3 = InsnCount(mMapToUIPosition);
            if (n3 != MapToUIPositionInsns)
                return "G2442锚点②失败：UI.MapToUIPosition 指令数=" + n3 + "，要求 " + MapToUIPositionInsns;

            // ★ 锚点③（R4 生效性前提）：SelectInsideDragBox 体内必须**恰好 5 处**读 get_ScreenRect。
            //   次数变了 ⇒ 「重复换算」这个前提已变 ⇒ 本模块会退化成静默空转 ⇒ Block。
            int c1 = CountCall(mSelectInsideDragBox, "RimWorld.DragBox", "get_ScreenRect", 0);
            if (c1 != ScreenRectReadsInSelect)
                return "G2442锚点③失败：SelectInsideDragBox 内 get_ScreenRect 读取次数=" + c1 + "，要求 " + ScreenRectReadsInSelect
                     + "（重复换算的前提已变，本模块会退化成静默空转）";

            // 锚点④（回归门）：作用域关闭必须挂 Finalizer，不许退回普通 Postfix。
            //   普通 Postfix 在原体抛异常时不执行 ⇒ scopeDepth 泄漏、记忆窗口常开（本模块缺陷根因）。
            MethodInfo scopeFin = typeof(G2442).GetMethod("ScopeFinalizer",
                BindingFlags.NonPublic | BindingFlags.Static);
            if (scopeFin == null) return "G2442锚点④失败：ScopeFinalizer 缺失（作用域无异常路径关闭点）";
            if (scopeFin.GetCustomAttributes(typeof(HarmonyFinalizer), false).Length != 1)
                return "G2442锚点④失败：ScopeFinalizer 未挂 [HarmonyFinalizer]";
            if (typeof(G2442).GetMethod("ScopePostfix",
                BindingFlags.NonPublic | BindingFlags.Static) != null)
                return "G2442锚点④失败：ScopePostfix 仍在（作用域关闭退回普通 Postfix，异常路径必漏关）";
            if (scopeFin.ReturnType != typeof(Exception))
                return "G2442锚点④失败：ScopeFinalizer 返回值类型不是 Exception（原异常会被吞）";

            // 负对照：编造的成员名必须解析为精确 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.DragBoxZZZ2442") != null)
                return "G2442负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.SelectorZZZ2442") != null)
                return "G2442负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(dragBoxType, "get_ScreenRectZZZ2442", new Type[0], null) != null)
                return "G2442负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(selectorType, "SelectInsideDragBoxZZZ2442", new Type[0], null) != null)
                return "G2442负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(uiType, "MapToUIPositionZZZ2442", new Type[] { typeof(Vector3) }, null) != null)
                return "G2442负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(dragBoxType, "get_ScreenRect", new Type[] { typeof(Rect) }, null) != null)
                return "G2442负对照失败：带参形态的 get_ScreenRect 竟然解析到了（签名面变了）";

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
                DynamicMethod dm = new DynamicMethod("g2442_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2442 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults + " 作用域=" + scopes + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2442 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 作用域=" + scopes + " 作用域深度=" + scopeDepth + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " scopes=" + scopes + " scopeDepth=" + scopeDepth + " targets=" + Targets().Length;
        }
    }
}
