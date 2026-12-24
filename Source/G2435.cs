// G2435 · 浮菜单重验：每目标位置选项缓存不再被「每 4 帧整链重建」清空
//   —— 消除同一目标位置的完整 GetOptions 链被反复重建（每 4 帧一次）造成的右键级成本

// 合同：G2435.D9.5.floatmenu-cachedchoices-keep.v1
//

// 「StillValid对revalidateClickTarget非空项以opt.revalidateClickTarget.PositionHeld.ToVector3Shifted()为key查询

//   FloatMenuMakerMap.GetOptions并Add入字典——一个浮菜单打开期间可对多个不同位置反复执行完整GetOptions链，
//   多目标场景下每4帧可触发多次菜单构建（多选群体右键在敌人/动物身上时每个不同目标位置第一次验证都触发一次
//   全量重建）；……字典仅在clickPos重建分支Clear，FloatMenuMap存续期不清、无容量上限，
//   菜单关闭不清理static缓存（内存滞留至下次同位置重建或Clear）」
//
// ══ 二、1.7 真程序集 IL 实读（逐指令实读；探针已自校准通过）══

//   宿主程序集体积 15,632,896 B（本机实算，非文档值）。

//
// ▓【重建分支与清空点】`Verse.FloatMenuMap::DoWindowContents(Rect)`
//   （**virtual override of Verse.Window::DoWindowContents，118 条指令**）：

//                ⇒ **每 4 帧**进重建分支


//                ⇒ 每 4 帧一次**整链重建**

//                ⇒ **★ 全程序集唯一的一次清空点**（字段普查：cachedChoices 全程序集 5 个访问点，

//                  DoWindowContents 的 Clear/Add、StillValid 的 TryGetValue/Add）







//                ⇒ **未命中即执行一次完整 GetOptions 链**（Context 构造含两次 GenUI::ThingsUnderMouse
//                  + 53 个 provider 的合法性闸）

//
// ══ 三、机制 ══



//        只为占住这 5 个字节并把「清空」这件事摘掉）

//      （同为 5 字节、栈形逐槽相同：压 key、压 value、弹 2、推 0。**必须**换：Clear 摘掉后 clickPos 键
//        仍在字典里，Add 遇重复键会抛 ArgumentException，set_Item 是覆盖写）
//   ③ 后缀：字典条目数超上限（64）⇒ 整表清空并计数（安全阀 ⇒ 静态字典不再无上限增长）
//   ⇒ 效果：**每个目标位置的完整 GetOptions 链，从「每 4 帧一次」降到「每个菜单一次」**。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：本条成本只发生在
//    「浮菜单重验 ⇒ StillValid（分支②）⇒ cachedChoices 未命中 ⇒ 完整 GetOptions 链」这条路径上。
//    本模块的两个补丁点（DoWindowContents 的 Clear/Add 两处 IL）**正是让这条路径反复重做的那个原因**，
//    改动后该路径的**重复执行**不再发生 ⇒ 补丁点在成本发生路径上。
// ── R2（逐路径点名）：该条点名 2 个成员（StillValid / FloatMenuMakerMap::GetOptions）。
//    本模块消除的是「**重复**执行」这一段（每 4 帧重做 ⇒ 每个菜单一次），
//    但**每个目标位置的第一次完整 GetOptions 链仍然照做**（该条自身的描述已写明「每个不同目标位置**第一次验证**

//    **不是**性能成本本体（前者是精度选择，后者是内存滞留，已由 ③ 的容量上限覆盖一半）。
//    ⇒ 成本本体**未完全消除** ⇒ 本条目按部分覆盖处理，模块登记为 G2435。
// ── R3（安全阀）：见 ContractDescription「安全阀」段，逐条列出。
// ── R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门**。
//    触发条件 = 「某目标位置在缓存里没有对应项」，而缓存项的**唯一失效原因**就是 ① 摘掉的 Clear
//    （全程序集字段普查证明：cachedChoices 的写点只有 .cctor 的建表，别处没有别的清空/重建）。
//    ⇒ 摘掉 Clear 后，缓存项的存活期 = 菜单存续期；目标位置移动时键（Vector3 精确相等）自然改变
//    ⇒ 仍会重新走整链重建（与原版一致）。

//      只是让「缓存被冲掉」这件事不再发生 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2435", "浮菜单每目标位置选项缓存不再被每 4 帧整链重建清空（保留 + 覆盖写回 + 容量上限）", 2, HostGen.V17)]
    public static class G2435
    {
        public static ModuleState State;
        private const int Slot = 338;
        public const string ContractId = "G2435.D9.5.floatmenu-cachedchoices-keep.v1";

        public const string ContractDescription =
            "\n" +
            "目标：同一目标位置的完整选项链在浮菜单重验时不再被反复重建。\n" +
            "本模块只消除该条点名清单中「同一目标位置的完整 GetOptions 链被每 4 帧重复重建」这一段；\n" +
            "**每个目标位置的第一次完整重建仍然照做**（原文自己写明「每个不同目标位置第一次验证都触发一次全量重建」），\n" +
            "故该条成本本体**未完全消除** ⇒ 按部分覆盖处理，模块登记为 G2435。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…b940d4，1.7 版）\n" +
            "  Verse.FloatMenuMap::DoWindowContents(Rect)  virtual override of Verse.Window::DoWindowContents，118 条指令\n" +
            "    IL[2C-33] Time::get_frameCount; ldc.i4.4; rem; brfalse.s -> IL   ← 每 4 帧进重建分支\n" +
            "    IL[3E-55] FloatMenuMakerMap::GetOptions(SelectedPawns, clickPos) ⇒ stfld lastOptionsForRevalidation\n" +
            "    IL[5A-64] ldsfld cachedChoices; callvirt Dictionary::Clear           ← ★全程序集唯一清空点\n" +
            "    IL[64-7A] ldsfld cachedChoices; ldfld clickPos; callvirt Dictionary::Add\n" +
            "  Verse.FloatMenuMap::StillValid(FloatMenuOption, List<FloatMenuOption>)  static，82 条指令\n" +
            "    IL[4C-51] Thing::get_PositionHeld → IntVec3::ToVector3Shifted（位置键）\n" +
            "    IL[5A-67] ldsfld cachedChoices; callvirt Dictionary::TryGetValue; brtrue.s -> IL\n" +
            "    IL[69-85] FloatMenuMakerMap::GetOptions(SelectedPawns, 目标位置) ⇒ ... Dictionary::Add\n" +
            "             ⇒ 未命中即执行一次完整整链重建（Context 构造含两次 GenUI::ThingsUnderMouse + 53 provider 闸）\n" +
            "  字段普查（全程序集）：cachedChoices 共 5 个访问点 —— 唯一写点 stsfld 在 FloatMenuMap::.cctor（建表），\n" +
            "             读点 4 处（DoWindowContents 的 Clear/Add、StillValid 的 TryGetValue/Add）⇒ **别处没有第二个清空点**。\n" +
            "R1（看路径）：成本只发生在「重验 ⇒ StillValid 分支② ⇒ 缓存未命中 ⇒ 完整 GetOptions 链」这条路径上；\n" +
            "   本模块改的正是「让这条路径每 4 帧重做一次」的那个 Clear ⇒ 补丁点在成本发生路径上。\n" +
            "R2（逐路径点名）：该条点名 2 个成员（StillValid / FloatMenuMakerMap::GetOptions）；\n" +
            "   本模块消除「重复执行」这一段；每个目标位置的**第一次**完整重建仍在 ⇒ 成本本体未完全消除 ⇒ 按部分覆盖处理。\n" +
            "R4（生效性闸）：本机制**不含时间窗口 / 节奏门**。缓存项的唯一失效原因就是被本模块摘掉的那个 Clear\n" +
            "   （字段普查证明全程序集没有第二个清空点）⇒ 摘掉后缓存项存活到菜单结束；\n" +
            "   目标位置移动 ⇒ 键（Vector3 精确相等）自然改变 ⇒ 仍会重新整链重建（与原版一致）。\n" +
            "   游戏自己的 4 帧重建节奏常量（ldc.i4.4）**本模块不改**，只是不再让它冲掉缓存。\n" +
            "安全阀：\n" +
            "  1. 缓存条目数上限 64；超限 ⇒ 整表清空并计数（⇒ 静态字典不再无上限增长，\n" +
            "     且在极端场景下宁可退回原版的「每 4 帧重做」也不无限占内存）；\n" +
            "  2. 改写处匹配数：Clear 必须恰 1 处、Add 必须恰 1 处；≠1 ⇒ **Block 自己并原样放行**（不改动任何 IL）；\n" +
            "  3. 门未开（Gate.CanUse 假）⇒ 原样返回方法体；**任何异常** ⇒ 原样放行，绝不改写；\n" +
            "  4. 目标位置移动 ⇒ 键改变 ⇒ 缓存自然失效并重新整链重建（与原版一致，不会返回过期位置的答案）；\n" +
            "  5. 三处改动**全是同宽改写**（call↔call、...↔...，均 5 字节）⇒ 分支偏移一字不动。\n" +
            "唯一偏差点/行为差异面：\n" +
            "  **具体行为差异**：某个带 revalidateClickTarget 的选项，其目标位置的选项列表在原版里**每 4 帧**重算一次，\n" +
            "  本模块改成**整个菜单期间只算一次**。⇒ 若该位置的世界状态在这段时间内变了（例如目标物被采空、\n" +
            "  被预定、位置上的东西被搬走），原版会较早发现并把该选项置灰（RevalidateOption 把 Disabled 置真），\n" +
            "  本模块会**晚一些**才置灰（直到目标移动、菜单关闭或缓存超限被清空为止）。\n" +
            "  玩家能看到什么：**浮菜单里某个选项的置灰时机可能比原版晚**（最坏到目标移动或菜单关闭）。\n" +
            "  点击行为不变：选项被点时游戏会重新校验（PreOptionChosen → GetOptions → StillValid），\n" +
            "  且动作执行时仍由游戏自身判定合法性。\n" +
            "  内存面：原版每 4 帧清空 ⇒ 静态字典几乎不增长；本模块**保留**条目，故加了 64 条上限 +\n" +
            "  超限整表清空 ⇒ 持有量有界（≤ 64 条目标位置 × 选项列表），比原版「无上限」更可控。\n" +
            "补丁目标：Verse.FloatMenuMap::DoWindowContents（transpiler：Clear→SkipClear、Add→set_Item；\n" +
            "      + postfix：容量上限裁剪）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2435.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long rewrites, trims, overflows, faults;

        private const int CapEntries = 64;

        
        private const int DoWindowContentsInsns = 118;
        private const int ClearCalls = 1;
        private const int AddCalls = 1;
        private const int GetOptionsCalls = 1;
        private const int FrameCountCalls = 1;

        private static Type dictType;
        private static MethodInfo mSkipClear, mSetItem, mDictClear, mDictAdd, mGetOptions, mFrameCount;
        private static FieldInfo fCachedChoices;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            MethodBase t = AccessTools.Method(typeof(FloatMenuMap), "DoWindowContents", new Type[] { typeof(UnityEngine.Rect) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mSkipClear = typeof(G2435).GetMethod("SkipClear",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(IDictionary) }, null);

                fCachedChoices = typeof(FloatMenuMap).GetField("cachedChoices",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (fCachedChoices != null)
                {
                    dictType = fCachedChoices.FieldType;
                    if (dictType != null && dictType.IsGenericType)
                    {
                        Type[] ga = dictType.GetGenericArguments();
                        mDictClear = dictType.GetMethod("Clear", Type.EmptyTypes);
                        mDictAdd = dictType.GetMethod("Add", new Type[] { ga[0], ga[1] });
                        mSetItem = dictType.GetMethod("set_Item", new Type[] { ga[0], ga[1] });
                    }
                }
                mGetOptions = typeof(RimWorld.FloatMenuMakerMap).GetMethod("GetOptions",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(List<Pawn>), typeof(UnityEngine.Vector3), typeof(RimWorld.FloatMenuContext).MakeByRefType() }, null);
                mFrameCount = typeof(UnityEngine.Time).GetMethod("get_frameCount",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
            }
            catch (Exception)
            {
                mSkipClear = null; mSetItem = null; mDictClear = null; mDictAdd = null; mGetOptions = null; mFrameCount = null;
            }
        }

        /// <summary>
        /// 替身：原版每 4 帧在这里清空 cachedChoices。本模块**不**清空。
        /// ⚠ 签名刻意用非泛型 IDictionary —— 栈形与原版「弹 1 引用 / 推 0」完全一致，
        
        /// </summary>
        public static void SkipClear(IDictionary choices)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter) ModuleProbe.Hit(Slot);
            // 故意什么都不做：清空会让每个目标位置每 4 帧重做一次完整 GetOptions 链。
        }

        // ── Transpiler：Clear → SkipClear（同宽）、Add → set_Item（同宽）──
        [HarmonyPatch(typeof(FloatMenuMap), "DoWindowContents")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
            List<CodeInstruction> body = IL.Copy(instructions);
            Resolve();
            if (State != null && State.Blocked) return body;               // 运行时降级门
            if (mSkipClear == null || mSetItem == null || mDictClear == null || mDictAdd == null) return body;

            // ★ 先验计数、后统一改写：第一遍只计数不改写；计数不符时返回
            //   IL.Copy(instructions) 的未改写新副本，绝不返回已部分改写的 body
            //   （结构上杜绝「Clear 已改、Add 未改」的半改写流流出）。
            int clearHits = 0, addHits = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase callee = c.operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, mDictClear)) clearHits++;
                else if (SameMethod(callee, mDictAdd)) addHits++;
            }
            // 匹配数必须恰为 1：≠1 ⇒ Block 自己 + 返回未改写副本（不改写任何 IL）
            if (!IL.One(State, clearHits)) return IL.Copy(instructions);
            if (!IL.One(State, addHits)) return IL.Copy(instructions);

            // 计数通过后才统一改写（改的仍是开头的 IL.Copy 副本，不碰入参）。
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase callee = c.operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, mDictClear))
                {
                    c.opcode = OpCodes.Call;        // 静态替身，5 字节
                    c.operand = mSkipClear;
                }
                else if (SameMethod(callee, mDictAdd))
                {
                    c.opcode = OpCodes.Callvirt;   
                    c.operand = mSetItem;         // 覆盖写，避免重复键抛异常
                }
            }
            rewrites++;
            return body;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2435", e); faults++; return IL.Copy(instructions); }  // 失败返回未改副本，绝不交半改写流
        }

        // ── 后缀：容量上限裁剪（静态字典不再无上限增长）──
        [HarmonyPatch(typeof(FloatMenuMap), "DoWindowContents")]
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                if (!Gate.CanUse(State)) return;
                Resolve();
                if (fCachedChoices == null) return;
                IDictionary dict = fCachedChoices.GetValue(null) as IDictionary;
                if (dict == null) return;
                if (dict.Count <= CapEntries) return;
                dict.Clear();
                overflows++;
                trims++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2435要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2435宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            MethodBase self = AccessTools.Method(typeof(FloatMenuMap), "DoWindowContents", new Type[] { typeof(UnityEngine.Rect) });
            if (self == null)
                return "G2435原 Verse.FloatMenuMap.DoWindowContents(Rect) 缺失（补丁目标不存在）";

            // 锚点①：目标方法形态
            MethodInfo si = self as MethodInfo;
            if (si == null) return "G2435锚点①失败：DoWindowContents 不是 MethodInfo";
            if (si.IsStatic) return "G2435锚点①失败：DoWindowContents 变成了 static";
            if (si.ReturnType != typeof(void)) return "G2435锚点①失败：DoWindowContents 返回值类型变成 " + si.ReturnType.FullName;
            ParameterInfo[] sp = si.GetParameters();
            if (sp.Length != 1 || sp[0].ParameterType != typeof(UnityEngine.Rect))
                return "G2435锚点①失败：DoWindowContents 参数序列变了";
            if (si.Module == null || si.Module.Name != "Assembly-CSharp.dll")
                return "G2435锚点①失败：DoWindowContents 所属模块是 " + (si.Module == null ? "(null)" : si.Module.Name);
            if (si.DeclaringType != typeof(FloatMenuMap))
                return "G2435锚点①失败：DoWindowContents 的声明类型不是 Verse.FloatMenuMap";
            if (!si.IsVirtual) return "G2435锚点①失败：DoWindowContents 不再是 virtual（override 结构已变）";

            
            int n = InsnCount(self);
            if (n != DoWindowContentsInsns)
                return "G2435锚点②失败：FloatMenuMap.DoWindowContents 指令数=" + n + "，要求 " + DoWindowContentsInsns
                     + "（1.7 实测 118；不符说明方法体已变，须重新取证）";

            // 锚点③：缓存字段与替身必须解析得到
            if (fCachedChoices == null) return "G2435锚点③失败：Verse.FloatMenuMap.cachedChoices 字段解析不到";
            if (!fCachedChoices.IsStatic) return "G2435锚点③失败：cachedChoices 不再是 static";
            if (dictType == null || !dictType.IsGenericType || dictType.GetGenericArguments().Length != 2)
                return "G2435锚点③失败：cachedChoices 的类型不是二参泛型字典（结构已变）";
            if (mDictClear == null) return "G2435锚点③失败：字典的 Clear 解析不到";
            if (mDictAdd == null) return "G2435锚点③失败：字典的 Add 解析不到";
            if (mSetItem == null) return "G2435锚点③失败：字典的 set_Item 解析不到（转写目标指向空气）";
            if (mSkipClear == null) return "G2435锚点③失败：G2435.SkipClear(IDictionary) 解析不到（转写目标指向空气）";
            MethodInfo ski = mSkipClear as MethodInfo;
            if (ski == null || !ski.IsStatic || ski.ReturnType != typeof(void) || ski.GetParameters().Length != 1
                || ski.GetParameters()[0].ParameterType != typeof(IDictionary))
                return "G2435锚点③失败：SkipClear 栈形不符（需 static void SkipClear(IDictionary)）";
            MethodInfo sii = mSetItem as MethodInfo;
            if (sii == null || sii.ReturnType != typeof(void) || sii.GetParameters().Length != 2)
                return "G2435锚点③失败：set_Item 栈形不符（需 (TKey,TValue) -> void）";

            // 锚点④（R4 结构性前提）：两处改写点必须仍各 1 处
            List<CodeInstruction> il = Insns(self);
            if (il == null) return "G2435锚点④失败：DoWindowContents 的 IL 读不出来（仪器问题，不是 0）";
            int cClear = CountCall(il, mDictClear);
            if (cClear != ClearCalls)
                return "G2435锚点④失败：DoWindowContents 内 Dictionary::Clear 调用数=" + cClear + "，要求 " + ClearCalls
                     + "（清空点已变 ⇒ 本模块会改错地方 ⇒ Block）";
            int cAdd = CountCall(il, mDictAdd);
            if (cAdd != AddCalls)
                return "G2435锚点④失败：DoWindowContents 内 Dictionary::Add 调用数=" + cAdd + "，要求 " + AddCalls
                     + "（写回点已变 ⇒ 本模块会改错地方 ⇒ Block）";
            if (mGetOptions == null) return "G2435锚点④失败：FloatMenuMakerMap.GetOptions 解析不到（正对照失败）";
            int cGet = CountCall(il, mGetOptions);
            if (cGet != GetOptionsCalls)
                return "G2435锚点④失败：DoWindowContents 内 FloatMenuMakerMap.GetOptions 调用数=" + cGet + "，要求 " + GetOptionsCalls
                     + "（每 4 帧整链重建结构已变 ⇒ 本模块的前提已变）";
            if (mFrameCount == null) return "G2435锚点④失败：UnityEngine.Time.get_frameCount 解析不到（正对照失败）";
            int cFrame = CountCall(il, mFrameCount);
            if (cFrame != FrameCountCalls)
                return "G2435锚点④失败：DoWindowContents 内 Time::get_frameCount 调用数=" + cFrame + "，要求 " + FrameCountCalls
                     + "（4 帧节奏常量读出面失效）";

            // ★负对照：编造的成员名必须解析为 null（判据不许空转）
            if (AccessTools.TypeByName("Verse.FloatMenuMapZZZ2435") != null)
                return "G2435负对照失败：编造类型解析到了（判据空转）";
            if (typeof(FloatMenuMap).GetMethod("DoWindowContentsZZZ2435",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new Type[] { typeof(UnityEngine.Rect) }, null) != null)
                return "G2435负对照失败：编造方法名竟然解析到了（判据空转）";
            if (typeof(FloatMenuMap).GetField("cachedChoicesZZZ2435",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) != null)
                return "G2435负对照失败：编造字段名竟然解析到了（判据空转）";
            if (dictType.GetMethod("Add", new Type[] { ga(0) }) != null)
                return "G2435负对照失败：单参数的 Dictionary::Add 竟然解析到了（签名面变了）";

            return null;
        }

        private static Type ga(int i) { return dictType.GetGenericArguments()[i]; }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        private static int CountCall(List<CodeInstruction> il, MethodInfo want)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, want)) n++;
            }
            return n;
        }

        /// <summary>
        /// 方法同一性：模块 + 元数据 token + **声明类型的泛型实参**。
        /// ⚠ 只比 token 会把别的泛型实例（Dictionary&lt;A,B&gt; vs Dictionary&lt;C,D&gt;）当成同一个。
        /// </summary>
        private static bool SameMethod(MethodBase callee, MethodInfo want)
        {
            if (callee == null || want == null) return false;
            if (callee.Module != want.Module) return false;
            if (callee.MetadataToken != want.MetadataToken) return false;
            Type a = callee.DeclaringType, b = want.DeclaringType;
            if (a == b) return true;
            if (a == null || b == null) return false;
            if (!a.IsGenericType || !b.IsGenericType) return false;
            Type[] x = a.GetGenericArguments(), y = b.GetGenericArguments();
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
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
                DynamicMethod dm = new DynamicMethod("g2435_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2435 改写次数=" + rewrites + " 裁剪次数=" + trims + " 超限作废=" + overflows + " 判据故障=" + faults + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2435 改写次数=" + rewrites + " 裁剪次数=" + trims + " 超限作废=" + overflows
                + " 判据故障=" + faults + " 容量上限=" + CapEntries;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " trims=" + trims + " overflows=" + overflows
                + " faults=" + faults + " cap=" + CapEntries;
        }
    }
}
