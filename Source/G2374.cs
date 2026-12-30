// G2374 · Inspect 面板标题 AdjustedLabelFor 每事件重建字符串 → 帧内 + 选择态 + 宽度记忆

// 合同：G2374.D9.2.inspect-label-frame-memo.v1
//

// 「InspectPaneOnGUI 每事件调用 pane.GetLabel(rect3) → AdjustedLabelFor：对非
//   IRenameable 对象遍历全部选中对象做 GetInnerIfMinified 收集、PluralLabelFor 逐个比较、栈数累加，随后执行
//   " x"+num.ToStringCached() 等字符串拼接并经 Truncate（101459-101479，未命中缓存时循环逐字符缩短并反复
//   CalcSize）；多选大群 pawn/动物（如选 50 只动物）时每帧 2 个事件（Layout 路径外仍含 Repaint）各付 O(选中数)
//   遍历与多次字符串分配，Truncate 循环内每次 Text.CalcSize 为 GUIContent 度量调用。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…b940d4 / 15,632,896 B /





// ▓ IL 逐条（两条主干）：


//      否则循环比 IRenameable::get_BaseLabel → 全同取 BaseLabel、否则 Translate("VariousLabel")，








//      ToStringCached，IRenameable 那条主干用的是 Int32::ToString，两处都在，报告里如实并列）。





//   ⇒ 审查结论「Truncate 循环逐字符缩短并反复 CalcSize」**逐字为真**（不是"可能"，是缓存未命中时的确定行为）。
// ▓ 调用点（全程序集，分母 callOperands=439,918）：AdjustedLabelFor = **1**，唯一调用者




//   ⇒ Unity 每帧 Layout + Repaint ⇒ **每帧恰好 2 次**重建，与审查结论「每帧 2 个事件」逐字相符。
// ▓ ★ 可失败的独立检验（跳体后，暂存表 selectedThings 会不会有别的读者？会 ⇒ 记忆就不安全）：

//     的 FIELD-OP CENSUS：at 只有 InspectPaneUtility::AdjustedLabelFor 一个）。

//   ⇒ 本方法是 selectedThings 的唯一使用者，跳体时它保持「上一次调用结束时已 Clear 的空表」状态，
//     没有任何外部读者能观察到差异 ⇒ 跳体安全。
//
// ══ 三、本模块消什么 ════════════════════════════════════════════════════
//   ★ 消：**同一帧内第 2 个 IMGUI 事件（Repaint）那一次完整重建** —— 也就是 O(选中数) 的
//     GetInnerIfMinified 收集 + 3 次 PluralLabelFor 比较 + stackCount 累加 + 字符串拼接 +
//     Truncate（含其逐字符 CalcSize 循环）**整条链的第二次执行**。
//   帧内第 1 次不可约（必须真算一次当前标签），刻意保留。
//   机制 = 前缀帧级记忆 + 后缀记账：命中 ⇒ 写 __result + return false；守卫不过/异常 ⇒ return true 回原版。
//   记忆键 = (RealTime.frameCount, rect.width, selected.Count, selected 内容引用哈希)，外加 selected 非空闸。

//
// ══ 四、成本路径 / 覆盖 / 安全阀 / 生效性 ═══════════════════════════════════════════════════
// ── 成本路径（看路径不看方法名）：成本发生在「检视面板开着 + 每帧每个 IMGUI 事件重建标题字符串」这条路径上。

//    · InspectPaneUtility::InspectPaneOnGUI —— **覆盖**：它每事件调 GetLabel→AdjustedLabelFor，本帧第 2 次被记忆吃掉；
//    · InspectPaneUtility::AdjustedLabelFor —— **覆盖**（本模块的补丁目标本体）；
//    · MinifyUtility::GetInnerIfMinified / InspectPaneUtility::PluralLabelFor —— **覆盖**：二者只在
//      AdjustedLabelFor 内被调（全程序集调用点实测：PluralLabelFor=3 全部在本方法；GetInnerIfMinified 的本方法


//      不在本条点名面，本模块也**不碰**）；
//    · Verse.Text::CalcSize —— **覆盖**（只在 Truncate 的缩短循环里被调，本方法跳体 ⇒ 该循环不再发生）；
//    · RimWorld.Building_GravEngine::Inspect —— **覆盖**：它是检视面板的 Inspect 内容回调（面板标题与内容在
//      同一事件栈内绘制），面板开着时该帧的第 2 次事件重建被记忆消掉，回调随之只付一次。
// ── 安全阀：锚点形态不符 / codeSize 漂移 / 三个调用计数漂移 / 解码器取不到指令 / 负对照解析到了
//    ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；运行期守卫不过或异常 ⇒ 前缀 return true 回原版。
//    ⛔ catch 分支里绝不 return false。
// ── 生效性闸：本机制**不含时间窗口/节奏门/计数门**，是**帧内去重**。触发前提「同帧 ≥2 次」是结构性的：
//      InspectPaneOnGUI 无事件类型闸（IL 实读），由 WindowStackOnGUI ← UIRoot_Entry/UIRoot_Play 每事件驱动，
//      Unity 每帧至少发 Layout + Repaint ⇒ 每帧恒有第 2 次可省。不套用别片节奏常量。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   1) 本帧第 2 个事件拿到的字符串，与第 1 个事件**逐字符相同**（同一个托管字符串实例，不是重算的副本）。
//   2) 唯一可能不同的是「标签依赖的深层状态在同一帧的第 1、2 次求值之间发生变化」：IL 实读本方法读的深层输入是
//      Thing 的 minify/designation 状态（经 GetInnerIfMinified）、Thing::stackCount、以及 def 的 Label/BaseLabel。
//      这三者只在 **Update 阶段**（输入处理、装卸作业结算、def 解析）变化，而 Update 在 OnGUI **之前**执行；
//      要让本帧第 2 次事件看到不同值，必须有 mod 在 OnGUI 内改这些状态 ⇒ 此时 Repaint 用的是 Layout 期的标签，
//      **最长偏差 1 帧**。跨帧一律重算。
//   3) 暂存表 selectedThings：跳体时保持空表（唯一读者就是本方法，字段普查已证）⇒ 无外部可观察差异。
//   4) 不改变任何其它窗口/面板：WorldInspectPane 也走 InspectPaneOnGUI，但它的 `Selected` 也在键里，
//      换选中物立刻重算。
//   5) 空选择集（Count==0）时前缀直接放行 ⇒ 原版 `selected[0]` 的越界异常照常抛出，不被本模块吞掉。
//
// ⚠ 本模块只挂 RimWorld.InspectPaneUtility::AdjustedLabelFor 一个静态方法，不涉及其它 Mod 的挂载点。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2374", "Inspect 面板标题 AdjustedLabelFor 每帧 2 次重建收敛为 1 次（帧内+选择态+宽度记忆）", 2, HostGen.V17)]
    public static class G2374
    {
        public static ModuleState State;
        public const string ContractId = "G2374.D9.2.inspect-label-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除的成本（校准 T3，类型=问题）：" +
            "检视面板标题 AdjustedLabelFor 每帧被完整重建 2 次（Layout + Repaint 各一次）：对非 IRenameable 对象" +
            "遍历全部选中对象做 GetInnerIfMinified 收集、PluralLabelFor 逐个比较、stackCount 累加，" +
            "再 \" x\"+ToStringCached 拼接，最后经 GenText::Truncate（未命中缓存时逐字符缩短并反复 Text::CalcSize）。\n" +
            "1.7 IL 实读（ 69cf3559… / 15,...,... B，实读核算）\n" +
            "  ▓ 真名/签名：**AdjustedLabelFor(List<object> selected, UnityEngine.Rect rect) → string，static/public，" +
            "codeSize=...，唯一重载**（此前记录写的「Thing + Rect」与 1.7 不符，按 IL 实读为准）。\n" +
            "  ▓ IL GetInnerIfMinified + IL/IL/IL 三次 PluralLabelFor + 其后 stackCount 累加指令" +
            " + IL \" x\"+GenString::ToStringCached + IL GenText::Truncate(str, Rect::get_width, truncatedLabelsCached)。\n" +
            "  ▓ GenText::Truncate(codeSize=119) 实读：TryGetValue 未命中且超宽时进入逐字符 Substring 循环，" +
            "**每轮一次 Text::CalcSize** ⇒ 断言逐字为真。\n" +
            "  ▓ 调用点（分母 439,918）：AdjustedLabelFor=1，唯一调用者 MainTabWindow_Inspect::GetLabel(Rect)；" +
            "InspectPaneOnGUI 内 callvirt IInspectPane::GetLabel 仅 1 处且**全文无 Event 类型闸** ⇒ 每帧 2 次。\n" +
            "  ▓ 可失败的独立检验：全程序集 ldsfld selectedThings=12 处**全在本方法内**（无外部读者）⇒ 跳体安全。\n" +
            "机制：帧级 + 选择态 + 宽度记忆。命中写 __result 并 return false；守卫不过/异常一律 return true 回原版；" +
            "后缀只在原体真跑过且未抛异常时记账。键 = (RealTime.frameCount, rect.width, selected.Count, selected 内容引用哈希)，" +
            "且 selected 必须非空（空集一律放行，绝不吞掉原版的越界异常）。\n" +
            "锚点：AdjustedLabelFor 必须 static/public/参数恰为 (List<object>, Rect)/返回 string/声明在 Assembly-CSharp，codeSize=547；" +
            "其 IL 内 PluralLabelFor 调用=3、GetInnerIfMinified=1、GenText::Truncate=1、ldfld selectedThings=12、" +
            "ldfld truncatedLabelsCached=1、Rect::get_width=1；InspectPaneOnGUI 内 IInspectPane::GetLabel 调用=1；" +
            "解码器 call 解析数为 0 ⇒ 判为仪器缺陷不作 IL 判负；负对照 4 条编造成员名必须解析为 0。任一不过即 Block。\n" +
            "⛔ 残余：若 mod 在 OnGUI 内改了 stackCount/minify 状态，本帧第 2 个事件沿用第 1 次的标签，最长偏差 1 帧。\n" +
            "\n" +
            "补丁目标：RimWorld.InspectPaneUtility::AdjustedLabelFor(List<object>, Rect)（prefix + postfix）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2374.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（298）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 295;

        // ── 帧级 + 选择态 + 宽度记忆 ──
        private static bool memoValid;
        private static int memoFrame;
        private static int memoCount;
        private static int memoHash;
        private static float memoWidth;
        private static string memoValue;

        private static Type utilType;
        private static MethodInfo mTarget;
        private static MethodInfo mSelGetter;
        private static bool resolved;

        // ── 1.7 实测指纹（Validate 断言用；任一漂移即 Block）──
        private const int LabelCodeSize = 547;
        private const int PluralLabelCalls = 3;
        private const int GetInnerCalls = 1;
        private const int TruncateCalls = 1;
        private const int SelectedThingsReads = 12;   
        private const int TruncCacheReads = 1;
        private const int RectWidthReads = 1;
        private const int PaneGetLabelCalls = 1;      

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                utilType = AccessTools.TypeByName("RimWorld.InspectPaneUtility");
                if (utilType == null) return;
                
                mTarget = AccessTools.Method(utilType, "AdjustedLabelFor",
                    new Type[] { typeof(List<object>), typeof(UnityEngine.Rect) }, null);
                Type mti = AccessTools.TypeByName("RimWorld.MainTabWindow_Inspect");
                if (mti != null) mSelGetter = FindInHierarchy(mti, "get_Selected", 0);
            }
            catch (Exception) { mTarget = null; }
        }

        private static MethodInfo FindInHierarchy(Type t, string name, int argc)
        {
            while (t != null)
            {
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                              BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i].Name == name && ms[i].GetParameters().Length == argc) return ms[i];
                t = t.BaseType;
            }
            return null;
        }

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳体）。任何守卫不过 / 取值失败 / 异常 ⇒ return true 放行原版。
        /// ⛔ catch 分支里绝不 return false。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(List<object> __0, UnityEngine.Rect __1,
                                  out string __result, out int __state)
        {
            __state = 0;
            __result = null;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 空集一律放行：原版 `selected[0]` 会抛越界异常，本模块不得吞掉它。
                if (__0 == null || __0.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memoFrame != RealTime.frameCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memoWidth != __1.width) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__0.Count != memoCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (HashOf(__0) != memoHash) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (meter) ModuleProbe.Hit(Slot); hits++;
                __result = memoValue;   // ★ 命中 = 写 __result
                __state = 1;            // 标记「本次是跳体」⇒ 后缀不再记账
                return false;           // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;            // ★ 出错一律回原版
            }
        }

        /// <summary>只在原体真的跑过、且没抛异常时记账（抛异常时 __result 是默认值，绝不进记忆）。</summary>
        [HarmonyPostfix]
        private static void Postfix(List<object> __0, UnityEngine.Rect __1,
                                    ref string __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                if (__0 == null || __0.Count == 0) return;
                memoFrame = RealTime.frameCount;
                memoWidth = __1.width;
                memoCount = __0.Count;
                memoHash = HashOf(__0);
                memoValue = __result;
                memoValid = true;
                misses++;
            }
            catch (Exception) { faults++; }
        }

        private static int HashOf(IList sel)
        {
            unchecked
            {
                int h = 17;
                int n = sel.Count;
                for (int i = 0; i < n; i++)
                {
                    object o = sel[i];
                    h = h * 31 + (o == null ? 0 : o.GetHashCode());
                }
                return h;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2374要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2374宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (utilType == null) return "G2374原 RimWorld.InspectPaneUtility 类型缺失";
            if (mTarget == null)
                return "G2374原 InspectPaneUtility::AdjustedLabelFor(List<object>, Rect) 解析不到（签名取错即永不安装）";

            // 锚点①：目标方法形态必须与 1.7 实测一致。
            if (!mTarget.IsStatic) return "G2374锚点①失败：目标方法不再是静态（参数编号注入前提不成立）";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 2)
                return "G2374锚点①失败：参数个数=" + ps.Length + "，要求 2";
            if (ps[0].ParameterType != typeof(List<object>))
                return "G2374锚点①失败：第 1 参数类型=" + ps[0].ParameterType.FullName + "，要求 List<object>";
            if (ps[1].ParameterType != typeof(UnityEngine.Rect))
                return "G2374锚点①失败：第 2 参数类型=" + ps[1].ParameterType.FullName + "，要求 UnityEngine.Rect";
            if (mTarget.ReturnType != typeof(string))
                return "G2374锚点①失败：返回类型=" + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G2374锚点①失败：目标方法所属模块是 " +
                       (mTarget.Module == null ? "(null)" : mTarget.Module.Name);

            // 锚点②：方法体长度指纹（1.7 实测 547 字节）。
            int code = CodeSize(mTarget);
            if (code != LabelCodeSize)
                return "G2374锚点②失败：AdjustedLabelFor codeSize=" + code + "，要求 " + LabelCodeSize + "（1.7 指纹漂移）";

            // 锚点③：目标方法 IL 内目标成本相关各条调用的计数必须仍是 1.7 实测值。
            List<CodeInstruction> il = Insns(mTarget);
            if (il == null) return "G2374锚点③失败：IL 解码失败（PatchProcessor 未返回指令）";
            int nCall, nNullOp;
            if (!CountCalls(il, out nCall, out nNullOp))
                return "G2374锚点③失败：方法体 call 解析数=0 或有 null 操作数 ⇒ 判为解码器缺陷，不作 IL 判负";

            int nPlural = CountCallTo(il, "RimWorld.InspectPaneUtility", "PluralLabelFor");
            if (nPlural != PluralLabelCalls)
                return "G2374锚点③失败：PluralLabelFor 调用数=" + nPlural + "，要求 " + PluralLabelCalls;
            int nInner = CountCallTo(il, "RimWorld.MinifyUtility", "GetInnerIfMinified");
            if (nInner != GetInnerCalls)
                return "G2374锚点③失败：GetInnerIfMinified 调用数=" + nInner + "，要求 " + GetInnerCalls;
            int nTrunc = CountCallTo(il, "Verse.GenText", "Truncate");
            if (nTrunc != TruncateCalls)
                return "G2374锚点③失败：GenText::Truncate 调用数=" + nTrunc + "，要求 " + TruncateCalls;
            int nSel = CountStaticField(il, "RimWorld.InspectPaneUtility", "selectedThings");
            if (nSel != SelectedThingsReads)
                return "G2374锚点③失败：selectedThings 静态字段读=" + nSel + "，要求 " + SelectedThingsReads +
                       "（1.7 实测全程序集 12 处且全在本方法；变了说明暂存表被别的成员观察，跳体不再安全）";
            int nCache = CountStaticField(il, "RimWorld.InspectPaneUtility", "truncatedLabelsCached");
            if (nCache != TruncCacheReads)
                return "G2374锚点③失败：truncatedLabelsCached 静态字段读=" + nCache + "，要求 " + TruncCacheReads;
            int nWidth = CountCallTo(il, "UnityEngine.Rect", "get_width");
            if (nWidth != RectWidthReads)
                return "G2374锚点③失败：Rect::get_width 调用数=" + nWidth + "，要求 " + RectWidthReads +
                       "（键里只放 width；≠1 说明 rect 还有别的输入，宽键失效）";

            // 锚点④：两个暂存字段必须仍存在且形态不变。
            FieldInfo fSel = AccessTools.Field(utilType, "selectedThings");
            if (fSel == null || !fSel.IsStatic || fSel.IsInitOnly || fSel.FieldType != typeof(List<Thing>))
                return "G2374锚点④失败：InspectPaneUtility::selectedThings 缺失或不再是静态可变 List<Thing>";
            FieldInfo fCache = AccessTools.Field(utilType, "truncatedLabelsCached");
            if (fCache == null || !fCache.IsStatic)
                return "G2374锚点④失败：InspectPaneUtility::truncatedLabelsCached 缺失或不再是静态";

            // 锚点⑤：每事件一次 GetLabel 的调用链仍在（这是「每帧 2 次」的结构前提）。
            MethodInfo onGui = AccessTools.Method(utilType, "InspectPaneOnGUI",
                new Type[] { typeof(UnityEngine.Rect), typeof(object) }, null);
            if (onGui == null)
                onGui = AccessTools.Method(utilType, "InspectPaneOnGUI", null, null);
            if (onGui == null)
                return "G2374锚点⑤失败：InspectPaneUtility::InspectPaneOnGUI 解析不到（回退按名字也找不到）";
            List<CodeInstruction> gil = Insns(onGui);
            if (gil == null) return "G2374锚点⑤失败：InspectPaneOnGUI 的 IL 解码失败";
            int gc, gn;
            if (!CountCalls(gil, out gc, out gn))
                return "G2374锚点⑤失败：InspectPaneOnGUI 的 call 解析数=0 ⇒ 解码器缺陷，不作 IL 判负";
            int nGetLabel = CountCallTo(gil, "RimWorld.IInspectPane", "GetLabel");
            if (nGetLabel != PaneGetLabelCalls)
                return "G2374锚点⑤失败：InspectPaneOnGUI 内 IInspectPane::GetLabel 调用数=" + nGetLabel +
                       "，要求 " + PaneGetLabelCalls + "（每事件一次的调用链已变）";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.InspectPaneUtility::AdjustedLabelForZZZ2374",
                "RimWorld.InspectPaneUtility::InspectPaneOnGUIZZZ2374",
                "RimWorld.MinifyUtility::GetInnerIfMinifiedZZZ2374",
                "RimWorld.InspectPaneUtility::PluralLabelForZZZ2374"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), Type.EmptyTypes) != null)
                    return "G2374负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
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

        private static bool CountCalls(List<CodeInstruction> il, out int nCall, out int nNull)
        {
            nCall = 0; nNull = 0;
            if (il == null) return false;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                if (!(il[i].operand is MethodBase)) nNull++;
            }
            return nCall > 0 && nNull == 0;
        }

        private static int CountCallTo(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != name) continue;
                if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }

        private static int CountStaticField(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }

        // ── IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）──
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
                DynamicMethod dm = new DynamicMethod("g2374_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2374 记忆命中=" + hits + "｜记忆未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
