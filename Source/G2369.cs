using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：`RimWorld.MainButtonsRoot::MainButtonsOnGUI` 在**每一个非 Layout 的 IMGUI 事件**上
    // 都对全部 13 个底栏按钮跑一遍热键扫描，而该扫描在非 KeyDown 事件上**可证明什么都不会发生**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll）──
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 「唯一早退条件为 EventType.Layout」逐字为真（本模块的锚点①）。
    //
    // ── 为什么这段扫描在非 KeyDown 事件上可证明是空转（三条 IL 证据，全部来自真程序集）──
    //   ① `Verse.KeyBindingDef::get_KeyDownEvent()` 前 4 条指令就是 `Event.current.type != keyDown` 即返回 false，
    
    //      ⇒ 非 keyDown 事件它**必定**在第 4 条就返回 false ⇒ 循环体里那两句
    //      `Event::Use()` 与 `MainButtonWorker::InterfaceTryActivate()` 在非 KeyDown 事件上**不可达**。
    //   ② `RimWorld.MainButtonWorker::get_Disabled()` 全文 46 条指令，实读其调用集合只有
    //      `Find::get_CurrentMap` / `Find::get_WorldRoutePlanner` + `WorldRoutePlanner::get_Active|get_FormingCaravan` /
    //      `Find::get_TilePicker` + `TilePicker::get_Active|get_AllowEscape` 以及 `def`/`MainButtonDefOf::World` 字段读。
    
    //   ③ `RimWorld.MainButtonDef::get_Worker()` 确实**有副作用**（`workerInt == null` 时 `Activator.CreateInstance`）。
    
    //      `get_Worker().get_Visible()` ⇒ 跳过热键循环时，全部 worker 早已在同一事件里被创建完毕，
    //      **惰性实例化时机不变**（这一条是本模块最容易踩空的地方，已逐条核对）。
    //   ⇒ 三条合起来：非 KeyDown 事件上，热键扫描只读、不写、不 Use 事件、不激活接口 ⇒ 跳过它**逐字等价**。
    //
    // ── 为什么用转译器而不是前缀 ──────────────────────────────────────────
    //   `DoButtons()` 在 1.7 上是 **private**（实测 IsPublic=False），前缀里**调不到**它；
    //   若用反射调用，一次 `MethodInfo.Invoke` 的开销就吃掉本模块省下的全部收益（净收益 ≤ 0）。
    //   而「让原版自己跑完 DoButtons 再跳过扫描」只有一种表达方式：在 `call DoButtons` 之后**插入**一道门。
    
    //     **一条原版指令都不删、不改、不换序**，失效面比改算术式小一个量级（对比 G2320/G2350）。
    //
    // ── 调用路径（看路径不看方法名）：成本只发生在「底栏常驻 ⇒ 每个 IMGUI 事件（Layout 之外的每一种）
    //   ⇒ 13 个按钮 × 一遍 get_Item/get_Worker/get_Disabled/hotKey/get_KeyDownEvent」这条路径上。
    // ── 点名路径：本条点名 3 条 —— `MainButtonsOnGUI`（成本本体，本模块整段消除其扫描部分）、
    //   `DoButtons`（**本模块刻意不动**：它是绘制本体，跳过它等于底栏不画，见下方部分覆盖判定）、
    //   `Verse.UnityGUIBugsFixer::MouseDrag`（**证据成员，非成本点**：实测全文 16 条指令，只是
    //   `IsSteamDeckOrLinuxBuild && Event.type==3 && button==arg` 的一个判定helper，本身不含任何逐帧成本）。
    //   ⚠ **本条属部分覆盖**：消除的是「热键循环全表求值」，**没有**消除「底栏 DoButtons 全款」——
    //   后者要靠按事件类型跳过 DoButtons，而 DoButtons → `MainButtonWorker::DoButton` →
    //   `Verse.Widgets::ButtonTextSubtle` 是 Unity IMGUI 控件事件投递链，跳过 MouseDrag/ScrollWheel 会让
    //   底栏按钮的 hotControl 按下态错位（玩家可见），**行为风险 HIGH**。
    //   ⇒ 按部分覆盖判定，**本条目只算部分覆盖，不得记为已完成；模块仍照常登记**。
    // ── 安全阀：形态命中 ≠1 / 目标签名变 / 目标方法体出现异常处理子句 / 注入指令目标解析不到
    //   ⇒ Validate 非 null ⇒ Gate Block，永不安装。转译器自身任何异常 ⇒ **原样 `return src`**，
    //   fail-closed 一字节不改；锚点找不到同样原样放行。⛔ 绝不 `return null`（那等于删掉整个方法）。
    // ── 生效性：判据是 **IMGUI 事件类型**（与帧/时间无关），每帧每个事件都判一次 ⇒ 恒生效，
    //   **不含**任何时间窗/节奏门/计数门 ⇒ 与 1.7 的 tick 节奏常量完全解耦，不需要「窗口 > 节奏」的证明。
    //
    // ⚠ 行为面（存在非零行为风险）：
    //   ① 逐字等价的三条已在上面列全（get_KeyDownEvent 首条件短路 / get_Disabled 纯读 / get_Worker 时机不变）；
    //   ② **对第三方 mod 的已知交互面**：若某个 mod 覆写了 `RimWorld.MainButtonWorker::get_Disabled`
    //      （它是 virtual，全程序集已有 2 个派生覆写：`MainButtonWorker_ToggleMechTab::get_Disabled` 与
    //      其 `get_Visible`），并在覆写体里**做副作用**（播音效/写状态），那么非 KeyDown 事件上
    //      这 13 次调用会消失。本模块只保证**原版语义**逐字不变，不保证「mod 在 getter 里做副作用」这种写法。
    
    //      **完全交还原版**（前缀 return true），热键激活路径一行未动。
    //
    // ⚠ 挂载面：本模块只挂 `RimWorld.MainButtonsRoot::MainButtonsOnGUI` 一个目标，与其他模块不重叠。
    [LeanModule("G2369", "MainButtonsOnGUI 非 KeyDown 事件不再空跑 13 次热键扫描（逐字等价的纯插入守卫）", 2, HostGen.V17), HarmonyPatch]
    public static class G2369
    {
        public static ModuleState State;
        public const string ContractId = "G2369.MainButtonsRoot.MainButtonsOnGUI.keydown-guard.v1";

        public const string ContractDescription =
            "本模块消除以下成本中的【热键循环全表 KeyDownEvent 求值】这一部分：" +
            "RimWorld.MainButtonsRoot::MainButtonsOnGUI 在每个非 Layout 的 IMGUI 事件上都对全部底栏按钮跑一遍热键扫描，" +
            "而 Verse.KeyBindingDef::get_KeyDownEvent 的前 4 条指令就是 Event.current.type != keyDown 即返回 false，" +
            "因此该扫描在非 KeyDown 事件上只读、不写、不 Use 事件、不激活接口。1.7 IL 实读：MainButtonsOnGUI " +
            "public、void、零异常处理子句、49 条指令，唯一早退是 EventType.Layout(8) 判断，并调用 DoButtons。 " +
            "机制：纯插入型转译器 —— 在 call DoButtons 之后插入 call Event::get_current / callvirt Event::get_type / " +
            "ldc.i4.4 / bne.un（长分支，5 字节：守卫到方法尾的距离实测 106 字节，本处保守起见仍用长分支（短分支未实测拒绝）），" +
            "跳转目标 = 方法体末尾 ret 之前新增的占位 Nop（标签经 ILGenerator.DefineLabel 声明后挂在该 Nop 上），" +
            "共 5 条（4 条守卫 + 1 条占位 Nop）；非 keyDown 跳到末尾 ret（跳过热键扫描），keyDown 落回原版循环。" +
            "一条原版指令都不删不改不换序。 " +
            "锚点：MainButtonsOnGUI 必须 public/void/非 static/非 virtual/零异常处理子句/声明在 Assembly-CSharp.dll；" +
            "其 IL 头 5 条（Event::get_current / Event::get_type / ldc.i4.8 / bne.un.s / ret）必须恰好命中 1 处；" +
            "call MainButtonsRoot::DoButtons 必须恰好 1 处。任一 ≠1 即 Block，永不安装。 " +
            "好处：非 KeyDown 的每个 IMGUI 事件省去对全部 13 个底栏按钮的热键扫描一遍求值；代价：转译后方法体多 5 条守卫指令（4 条守卫 + 1 条占位 Nop），且全部收益以 IL 头 Layout 早退形态与 call DoButtons 各恰好 1 处为前提，锚点漂移即 Block 不安装；安全网：转译器任何异常原样返回未改指令副本（fail-closed），KeyDown 事件完全交还原版。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2369.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long applied, skipped, faults;
        // ★ RimLean 特敏探针：纯 Transpiler 安装期改写、无模块自身每调用点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                MethodInfo m = AccessTools.Method(typeof(RimWorld.MainButtonsRoot), "MainButtonsOnGUI",
                                                new Type[0], null);
                if (m == null) return new MethodBase[0];
                return new MethodBase[] { m };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsMethod(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            return true;
        }
        /// <summary>
        /// 判断一条指令是不是「把整数常量 v 压栈」。
        /// 短格式常量（ldc.i4.m1 / ldc.i4.0~8）无操作数，须按 opcode 名判定；
        /// 长格式（Ldc_I4 / Ldc_I4_S）读 operand 数值；
        /// 两者都覆盖，判据才完整。
        /// （锚点判据曾因漏判短格式而恒 0 命中。）
        /// </summary>
        private static bool IsLdcI4(CodeInstruction ci, int v)
        {
            if (ci == null) return false;
            OpCode op = ci.opcode;
            if (op.OperandType == System.Reflection.Emit.OperandType.InlineNone)
            {
                switch (op.Name)
                {
                    case "ldc.i4.m1": return v == -1;
                    case "ldc.i4.0": return v == 0;
                    case "ldc.i4.1": return v == 1;
                    case "ldc.i4.2": return v == 2;
                    case "ldc.i4.3": return v == 3;
                    case "ldc.i4.4": return v == 4;
                    case "ldc.i4.5": return v == 5;
                    case "ldc.i4.6": return v == 6;
                    case "ldc.i4.7": return v == 7;
                    case "ldc.i4.8": return v == 8;
                    default: return false;
                }
            }
            if (op != OpCodes.Ldc_I4 && op != OpCodes.Ldc_I4_S) return false;
            if (ci.operand == null) return false;
            try { return Convert.ToInt32(ci.operand) == v; } catch (Exception) { return false; }
        }

        // ── 锚点形态 A：方法头 5 条 —— 唯一的 EventType.Layout(8) 早退 ──
        
        private static bool LayoutGuardAt(List<CodeInstruction> il, int k)
        {
            if (il == null || k < 0 || k + 4 >= il.Count) return false;
            if (!IsMethod(il[k], "UnityEngine.Event", "get_current")) return false;
            if (il[k].opcode != OpCodes.Call) return false;
            if (!IsMethod(il[k + 1], "UnityEngine.Event", "get_type")) return false;
            if (il[k + 1].opcode != OpCodes.Callvirt) return false;
            if (!IsLdcI4(il[k + 2], 8)) return false;                 // 8 = EventType.Layout（枚举实测）
            if (il[k + 3].opcode != OpCodes.Bne_Un_S && il[k + 3].opcode != OpCodes.Bne_Un) return false;
            if (il[k + 4].opcode != OpCodes.Ret) return false;
            return true;
        }
        private static int CountLayoutGuard(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) { if (LayoutGuardAt(il, i)) n++; }
            return n;
        }

        // ── 锚点形态 B：call DoButtons（插入点）必须恰好 1 处 ──
        private static bool IsDoButtonsCall(CodeInstruction ci)
        {
            return ci != null && ci.opcode == OpCodes.Call
                && IsMethod(ci, "RimWorld.MainButtonsRoot", "DoButtons");
        }
        private static int CountDoButtonsCall(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) { if (IsDoButtonsCall(il[i])) n++; }
            return n;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions, ILGenerator __generator)
        {
            // ⛔ 绝不 `return null`：转译器返回 null 会让 Harmony 发射出空方法体（等于删掉原方法）。
            if (__instructions == null) return new List<CodeInstruction>();
            // 先 IL.Copy 快照再改副本（Core.cs IL.Copy 同款），禁止就地改写入参指令对象；
            //   失败路径一律返回未改副本（catch 回 IL.Copy(__instructions)）。
            List<CodeInstruction> src = IL.Copy(__instructions);
            try
            {
                // 守卫⓪：模块被框架 Block（依赖冲突等）时不应改写 ⇒ 原样放行。
                //   ⚠ 只判 State==null || State.Blocked（**不判 Active**：Harmony 在 Patch() 期调转译器，
                //   那一刻 State.Active 默认 false ⇒ 查 Active 会恒放行、装成零效果的空补丁）。
                if (State == null || State.Blocked) { skipped++; return src; }
                
                MethodBody mb = __original == null ? null : __original.GetMethodBody();
                if (mb != null && mb.ExceptionHandlingClauses.Count != 0) { skipped++; return src; }

                // 守卫②：注入指令的操作数必须解析得到，否则发射即崩 ⇒ 原样放行。
                MethodInfo evGetCurrent = AccessTools.PropertyGetter(typeof(Event), "current");
                MethodInfo evGetType = AccessTools.PropertyGetter(typeof(Event), "type");
                if (evGetCurrent == null || evGetType == null) { skipped++; return src; }

                // 锚点：两个形态都必须恰好 1 处，否则形态不唯一 / 已变 ⇒ 原样放行（永不安装由 Validate 兜底）。
                if (CountLayoutGuard(src) != 1) { skipped++; return src; }
                if (CountDoButtonsCall(src) != 1) { skipped++; return src; }

                int at = -1;
                for (int i = 0; i < src.Count; i++) { if (IsDoButtonsCall(src[i])) { at = i; break; } }
                if (at < 0) { skipped++; return src; }

                
                
                
                
                //   keyDown 落回原版热键循环（一个字节没改）。
                int exitIdx = src.Count - 1;
                if (exitIdx < 0 || src[exitIdx].opcode != OpCodes.Ret) { skipped++; return src; }
                if (exitIdx <= at) { skipped++; return src; }     // 跳转落点必须在插入点之后

                // 标签经 ILGenerator.DefineLabel 声明后配对，不再用裸 new Label()
                //   （裸标签配对依赖当前发射器的 Label 相等匹配语义）；取不到生成器 ⇒ 返回未改副本，绝不发射未声明标签。
                if (__generator == null) { skipped++; return src; }
                Label skipLabel = __generator.DefineLabel();

                List<CodeInstruction> outIl = new List<CodeInstruction>(src.Count + 5);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == exitIdx)
                    {
                        CodeInstruction lab = new CodeInstruction(OpCodes.Nop);
                        // ⚠ Harmony 3.0 的 CodeInstruction **没有** ctor(Label)，且标签字段名是小写 `labels`。
                        lab.labels.Add(skipLabel);
                        outIl.Add(lab);
                    }
                    outIl.Add(src[i]);
                    if (i != at) continue;

                    // ★ 在 call DoButtons 之后插入 4 条，一条原版指令都不动：
                    
                    //   Event.current.type == keyDown  ⇒  落回原版热键循环（一个字节没改）
                    
                    
                    outIl.Add(new CodeInstruction(OpCodes.Call, evGetCurrent));
                    outIl.Add(new CodeInstruction(OpCodes.Callvirt, evGetType));
                    outIl.Add(new CodeInstruction(OpCodes.Ldc_I4_4));        // 4 = EventType.keyDown（枚举实测）
                    outIl.Add(new CodeInstruction(OpCodes.Bne_Un, skipLabel));
                }
                applied++;
                return outIl;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G2369转译异常/" + Gate.Desc(ex); } catch { }
                return IL.Copy(__instructions);      // fail-closed：返回未改副本，绝不半改
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2369要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2369宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：靶方法签名。
            MethodInfo m = AccessTools.Method(typeof(RimWorld.MainButtonsRoot), "MainButtonsOnGUI",
                                            new Type[0], null);
            if (m == null) return "G2369锚点①失败：RimWorld.MainButtonsRoot::MainButtonsOnGUI 解析不到";
            if (m.DeclaringType != typeof(RimWorld.MainButtonsRoot))
                return "G2369锚点①失败：靶方法的 DeclaringType 是 " + m.DeclaringType.FullName;
            if (!m.IsPublic) return "G2369锚点①失败：MainButtonsOnGUI 不再是 public";
            if (m.IsStatic) return "G2369锚点①失败：MainButtonsOnGUI 变成静态方法，__instance 语义已变";
            if (m.IsVirtual) return "G2369锚点①失败：MainButtonsOnGUI 变成 virtual，基类补丁拦不到派生体";
            if (m.ReturnType != typeof(void) || m.GetParameters().Length != 0)
                return "G2369锚点①失败：MainButtonsOnGUI 签名变了";
            if (m.Module.Name != "Assembly-CSharp.dll")
                return "G2369锚点①失败：靶方法所属模块是 " + m.Module.Name;
            MethodBody body = m.GetMethodBody();
            if (body == null) return "G2369锚点①失败：MainButtonsOnGUI 没有方法体";
            if (body.ExceptionHandlingClauses.Count != 0)
                return "G2369锚点①失败：MainButtonsOnGUI 出现异常处理子句，插 ret 会破坏 EH 结构";

            
            List<CodeInstruction> il = Insns(m);
            if (il == null) return "G2369锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            int guard = CountLayoutGuard(il);
            if (guard != 1)
                return "G2369锚点②失败：EventType.Layout 早退形态命中=" + guard + "，要求恰好 1（1.7 实测 1）；≠1 判据不唯一，绝不安装";

            // 锚点③：插入点 call DoButtons 必须恰好 1 处。
            int dc = CountDoButtonsCall(il);
            if (dc != 1)
                return "G2369锚点③失败：call DoButtons 命中=" + dc + "，要求恰好 1（1.7 实测 1）；≠1 插入点不唯一，绝不安装";

            // 锚点④：被跳过的原版热键循环必须仍然是「get_Disabled / hotKey / get_KeyDownEvent」三件套，
            //         否则「非 KeyDown 事件上空转」的前提不成立（防止宿主换代后循环体变成有副作用的东西）。
            int kh = 0;
            for (int i = 0; i < il.Count; i++)
                if (IsMethod(il[i], "Verse.KeyBindingDef", "get_KeyDownEvent")) kh++;
            if (kh != 1)
                return "G2369锚点④失败：热键循环内 get_KeyDownEvent 调用数=" + kh + "，要求恰好 1（1.7 实测 1）";
            if (AccessTools.PropertyGetter(typeof(Event), "current") == null ||
                AccessTools.PropertyGetter(typeof(Event), "type") == null)
                return "G2369锚点④失败：UnityEngine.Event 的 current / type 解析不到";

            // 锚点⑤：DoButtons 本体必须仍是 MainButtonsRoot 上的 private void 实例方法
            //         （本模块把它当锚点之一核对；它自身不被补丁，只被 Validate 引用）。
            MethodInfo db = AccessTools.Method(typeof(RimWorld.MainButtonsRoot), "DoButtons", new Type[0], null);
            if (db == null) return "G2369锚点⑤失败：RimWorld.MainButtonsRoot::DoButtons 解析不到";
            if (db.IsStatic || db.ReturnType != typeof(void))
                return "G2369锚点⑤失败：DoButtons 签名变了";

            
            if (il.Count < 6) return "G2369锚点⑥失败：指令表过短";
            if (il[il.Count - 1].opcode != OpCodes.Ret)
                return "G2369锚点⑥失败：方法体最后一条不是 ret（跳转落点无法确定）";
            int doIdx = -1;
            for (int i = 0; i < il.Count; i++) if (IsDoButtonsCall(il[i])) { doIdx = i; break; }
            if (doIdx < 0) return "G2369锚点⑥失败：call DoButtons 定位失败";
            if (doIdx >= il.Count - 1) return "G2369锚点⑥失败：call DoButtons 不在末尾 ret 之前";

            
            //         （守卫只允许跳过这一段；get_KeyDownEvent 必须落在该区间内）。
            int khIdx = -1;
            for (int i = doIdx + 1; i < il.Count; i++)
                if (IsMethod(il[i], "Verse.KeyBindingDef", "get_KeyDownEvent")) { khIdx = i; break; }
            if (khIdx < 0)
                return "G2369锚点⑦失败：get_KeyDownEvent 不在 call DoButtons 之后的区间内";

            // 锚点⑧：标签配对探针 —— Transpiler 签名必须含 ILGenerator 形参（标签经 DefineLabel 声明而非裸 new Label()）。
            //   说明：下列模拟计数探针不调用本类 Transpiler、不验其真实输出——
            //   仅在il副本上手工插入同形carrier(Nop+probeLabel)与Bne_Un(probeLabel)后数carrier/branch各1及承载点位置,
            //   只能证明这组手工插入形态自洽,不能证明Transpiler内DefineLabel声明点、carrier.labels.Add与Bne_Un操作数
            //   (Transpiler段三处同一Label对象)已配对;将来改Transpiler时本探针仍可能绿,真实配对靠该段静态同对象核对。
            MethodInfo trM = null;
            foreach (MethodInfo cand in typeof(G2369).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (cand.Name != "Transpiler") continue;
                ParameterInfo[] cps = cand.GetParameters();
                for (int i = 0; i < cps.Length; i++)
                    if (cps[i].ParameterType == typeof(ILGenerator)) trM = cand;
            }
            if (trM == null)
                return "G2369锚点⑧失败：Transpiler 无 ILGenerator 形参，跳转标签无法经 DefineLabel 声明，绝不安装";
            {
                DynamicMethod dm8 = new DynamicMethod("g2369_probe", typeof(void), new Type[0]);
                ILGenerator gen8 = dm8.GetILGenerator();
                Label probeLabel = gen8.DefineLabel();
                List<CodeInstruction> sim = IL.Copy(il);
                int simDo = -1;
                for (int i = 0; i < sim.Count; i++) if (IsDoButtonsCall(sim[i])) { simDo = i; break; }
                if (simDo < 0 || sim.Count < 2 || sim[sim.Count - 1].opcode != OpCodes.Ret)
                    return "G2369锚点⑧失败：配对探针定位失败（call DoButtons / 末尾 ret）";
                CodeInstruction carrier = new CodeInstruction(OpCodes.Nop);
                carrier.labels.Add(probeLabel);
                sim.Insert(sim.Count - 1, carrier);
                // 探针对象身份比对。原写法按 Label 值相等数 carrier/branch，
                //   而 1.7.5041 的 MainButtonsOnGUI 副本里已存在同 id 的既有标签（Label 是 (id, kind) 值类型），
                //   新建 probeLabel 的 id 与之撞号 ⇒ 被误数成 carrier=2。改为按插入对象引用计数（只数本次插入的那两条）。
                CodeInstruction probeBranch = new CodeInstruction(OpCodes.Bne_Un, probeLabel);
                sim.Insert(simDo + 1, probeBranch);
                int nCarrier = 0, carrierIdx = -1, nBranch = 0;
                for (int i = 0; i < sim.Count; i++)
                {
                    if (object.ReferenceEquals(sim[i], carrier)) { nCarrier++; carrierIdx = i; }
                    if (object.ReferenceEquals(sim[i], probeBranch)) nBranch++;
                }
                if (nCarrier != 1 || nBranch != 1)
                    return "G2369锚点⑧失败：探针标签配对数 carrier=" + nCarrier + " branch=" + nBranch + "，要求各 1";
                if (carrierIdx != sim.Count - 2 || sim[carrierIdx + 1].opcode != OpCodes.Ret)
                    return "G2369锚点⑧失败：探针标签承载点不在末尾 ret 之前（carrierIdx=" + carrierIdx + "）";
            }

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.MainButtonsRoot::MainButtonsOnGUIZZZ2369",
                "RimWorld.MainButtonsRoot::DoButtonsZZZ2369",
                "RimWorld.MainButtonsRootZZZ2369::MainButtonsOnGUI",
                "RimWorld.MainButtonWorkerZZZ2369::get_Disabled"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0], null) != null)
                    return "G2369负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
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
                DynamicMethod dm = new DynamicMethod("g2369_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2369 纯转译(无每调用点)｜已应用=" + applied + "｜跳过=" + skipped + "｜故障=" + faults;
        }

        public static string Stats()
        {
            return "applied=" + applied + " skipped=" + skipped + " faults=" + faults
                 + " targets=" + Targets().Length;
        }
    }
}
