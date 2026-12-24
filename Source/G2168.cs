using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    
    //
    // 本模块消除的成本：RimWorld.Planet.World::WorldOnGUI() 在**同一个 OnGUI 事件内被调用两遍**，
    // 而它的全部内容就是对 WorldComponentUtility::WorldComponentOnGUI(world) 的一次转发
    // ——后者遍历全部 WorldComponent 并逐个执行带 try/catch 的虚 OnGUI 钩子。
    //   ⇒ 每个 GUI 事件（每帧至少 Layout + Repaint 两次）全部世界组件的 OnGUI 钩子跑两遍，
    //     成本随世界组件数（含 mod 注册组件）线性放大一倍。
    //
    // 1.7 IL 实读（本文件自带解码器，见文末）：
    
    
    
    
    //   ⇒ 纯转发，3 条指令，没有别的副作用。
    //
    
    
    
    
    
    
    
    
    //
    
    
    
    //     ...（GameInfoOnGUI / WorldInterfaceOnGUI / MapInterfaceOnGUI_* /
    //          MainButtonsOnGUI / AlertsReadoutOnGUI / TutorOnGUI）...
    
    
    
    
    
    
    //
    // 为什么是「重入守卫前缀」而不是 transpiler（按设计优先序：观测 → 精确锚点 → 避让 → 改写）：
    //   ① postfix 只能观测、不能省掉调用 ⇒ 不行；
    //   ② 精确锚点可以做到（本模块只挂一个方法，Validate 逐条断言）⇒ 做到；
    //   ③ 避开第三方 mod 的既有挂载点：**必须避**——
    //      既有第三方挂载点清单已核对：目标方法不在其列；
    
    //      ——若在派生类 UIRoot_Play 上做 transpiler，就正好压在它们的活挂载点上。
    //      因此本模块改挂**成本本体** `RimWorld.Planet.World::WorldOnGUI`，该方法不在其列。
    //   ④ transpiler 仅当前三者都做不到才用 ⇒ 本模块**完全不用 transpiler**，
    //      一个 transpiler 字都没写，也就不存在 coreclr JIT 下未验证的改写面。
    //
    // 机制为什么等价于「删掉第二次调用」：
    //   1.7 上 World::WorldOnGUI 的调用链是 UIRoot_Play → base.UIRoot → WorldOnGUI(#1) → … → WorldOnGUI(#2)。
    //   本模块在 WorldOnGUI 自身上加一个**重入深度守卫**：
    
    //     已经在里面时（depth > 0）⇒ 这就是那第二次冗余调用，跳过方法体。
    
    //   不触碰 WorldComponent 集合），所以「第二次」正是深度 ≥1 时到达的那一次 ⇒ 逐位等价。
    //   ⛔ 刻意**不用 Time.frameCount 做记忆键**：Unity IMGUI 的 Layout / Repaint / MouseDown 等
    //   多个 OnGUI 事件**共享同一个 frameCount**，按 frameCount 去重会把 Repaint 那一趟整个吃掉，
    //   世界组件只布局不重绘 —— 那是比原缺陷严重得多的回归。守卫只认「调用栈里是否已经在 WorldOnGUI 内」。
    //
    // R1（看路径不看方法名）：点名 5 条路径，成本实际只发生在 World::WorldOnGUI / WorldComponentOnGUI 这一处。
    // R2（逐路径的目标成本）：
    //   ①Verse.UIRoot::UIRootOnGUI()        —— 承载第 1 次调用。本模块**不动基类**，第 1 次照常执行。
    
    //       而是在被调方把这次调用的**方法体**跳过，等效消除其成本。
    //   ③RimWorld.Planet.World::WorldOnGUI() —— 成本本体，本模块的补丁目标。
    //   ④RimWorld.Planet.WorldComponentUtility::WorldComponentOnGUI(World) —— 实际遍历体，
    //       由 WorldOnGUI 转发，深度守卫使它每事件只跑一次。
    //   ⑤Verse.UIRoot_Entry::UIRootOnGUI() —— **最终结论明文排除**：「Entry 场景的 UIRoot_Entry.UIRootOnGUI
    //       只经基类调一次，未复此问题」⇒ 按范围界定不计入本条目标成本，本模块也不需要碰它
    //       （实读 UIRoot_Entry::UIRootOnGUI 的调用集合里确无 WorldOnGUI，与最终结论一致）。
    //   ⇒ 计入的 4 条全部覆盖，无缺口。
    //
    // R3（安全阀）见 ContractDescription 末段。
    // R4（生效性闸）：本模块**没有**时间窗口、不数次数、不设冷却、没有任何节奏常量。
    
    //   与 1.7 的 tick/帧节奏完全解耦 ⇒ 不存在「窗口小于节奏导致机制一次都不触发」的静默空转。
    [LeanModule("G2168", "WorldOnGUI 同事件重入守卫：消除 WorldComponent.OnGUI 钩子的第二次冗余遍历", 2, HostGen.V17)]
    public static class G2168
    {
        public static ModuleState State;
        public const string ContractId = "G2168.D1.1.worldongui-reentrancy-guard.v1";

        public const string ContractDescription =
            "消除的成本（D1.1-DQ1-012）：游玩场景每个 OnGUI 事件里\n" +
            "RimWorld.Planet.World::WorldOnGUI 被基类与 UIRoot_Play 各调用一次，导致全部 WorldComponent\n" +
            "（含 mod 注册组件）的 OnGUI 钩子每事件执行两遍。\n" +
            "1.7 IL 实读：WorldOnGUI 全文 3 条指令 =\n" +
            "  IL ldarg.0 / IL call WorldComponentUtility::WorldComponentOnGUI(world) / IL ret（纯转发）。\n" +
            "第 1 次调用在基类 Verse.UIRoot::UIRootOnGUI 的 IL 中；\n" +
            "第 2 次调用在 RimWorld.UIRoot_Play::UIRootOnGUI 的 IL 中，其间无任何状态变化。\n" +
            "改什么：在**成本本体** World::WorldOnGUI 上加一个重入深度守卫，不改任何方法体的指令表。\n" +
            "  · 最外层进入（depth 0→1）：放行原方法体，WorldComponent::OnGUI 钩子照常逐个执行。\n" +
            "  · 已在其中（depth ≥1）：判定为那一次冗余调用，跳过方法体（void 方法 ⇒ 前缀返回 false 即跳体，\n" +
            "    不存在 __result，也就不存在「跳体却不写 __result 导致调用方拿到 default」这一类错误）。\n" +
            "  · 守卫 / 未命中 / catch 一律返回 true 放行原版；catch 分支同时把 depth 归零，\n" +
            "    避免一次异常把该对象永久钉死（这是本工程已实证的错误形状）。\n" +
            "好处：WorldComponentUtility::WorldComponentOnGUI 的全量遍历从每事件 2 次降到 1 次，\n" +
            "  成本随世界组件数线性减半；本模块自身只多两次整型比较。\n" +
            "代价与行为差异面：全部 WorldComponent（含 mod 组件）的 OnGUI 钩子从每事件 2 次变 1 次。\n" +
            "  · 原版组件是 IMGUI 即时绘制，同一事件内重复绘制同一屏幕区域，视觉结果与绘制一次一致。\n" +
            "  · 若某个 mod 的 WorldComponent.OnGUI 里有累积型副作用（计数、往列表里追加），\n" +
            "    它会看到回调次数减半。⚠ 这正是本条点名要消除的缺陷本身（原文：「mod 注入的组件逻辑与副作用\n" +
            "    （同一帧内两次回调的时序诡异）双倍」），不是本模块额外引入的行为变化。\n" +
            "覆盖边界：本条点名 5 条路径。第 5 条 Verse.UIRoot_Entry::UIRootOnGUI 被明文排除，\n" +
            "  实读其调用集合也确无 WorldOnGUI ⇒ 不计入目标成本，本模块不触碰菜单场景，Entry 行为一字未改。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块无累计放行次数、无冷却计数，是「深度守卫命中就跳体、其余一律放行」的无状态二选一。\n" +
            "  · 超时熔断：无需超时。判据是调用栈深度，无挂起状态。\n" +
            "  · 生效形态限制：仅对 RimWorld.Planet.World::WorldOnGUI 生效。\n" +
            "  · Validate 锚点断言五项（见下），任一不符 ⇒ 自我 Block，绝不半改写。\n" +
            "  · Gate.CanUse 为假（降级/退避生效）⇒ 前缀直接 return true 放行原版，成本复现但语义不变。\n" +
            "  · catch 内 return true 放行原版，并把 depth 归零，杜绝「一次异常永久钉死该节点」。\n" +
            "  · 不写任何 UnityEngine 专属 API 面（只用 System 整型），不依赖 UnityStubs 的任何成员。\n" +
            "R4 生效性闸：机制不含时间窗口，与 1.7 节奏常量解耦；IL 那一条调用点恒定存在于每次游玩态 OnGUI，\n" +
            "  故守卫 100% 触发，不存在静默空转。\n";

        
        
        //   `/warnaserror+` 会把它当未使用字段报错（CS0169）。原始目标身份
        //   （Verse.RimWorld.Planet.World::WorldOnGUI, 0 参）在 Targets() 上方注释与
        

        // 重入深度：0 = 不在 WorldOnGUI 内；≥1 = 已在其中。
        private static int depth;
        private static long outermost, suppressed, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针：停用零挂载：Targets() 无条件空数组、Validate 恒返回已退役，Retired_Prefix/Postfix 仅存档从未挂载 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        // ── Targets ────────────────────────────────────────────────────────────
        
        //   本模块的机制是 WorldOnGUI 上的**重入深度守卫**，前提是「第二次调用是嵌套到达」。
        
        
        //   两次是**前后相继**而非嵌套 ⇒ 第一次结束时 Postfix 已把 depth 归零
        //   ⇒ 第二次进来时 depth == 0 ⇒ 守卫条件为假 ⇒ 原体照跑 ⇒ **本模块消除的成本为零**。
        //   源码原注释（本文件 61-62 行）把前提论证反了：正因为中间没有守卫状态，深度才回到 0。
        //
        //   停用的理由不只是「没用」：若原体抛异常导致 Postfix 未执行，depth 会**泄漏成 ≥1**，
        //   之后每一次 WorldOnGUI 都会被跳过 ⇒ 存在把世界组件 OnGUI 整体掐死的潜在失效模式。
        //   停用后运行期零挂载，与原状态在正常路径上逐位等价。
        //
        
        
        //     并配一个能证明「第二次调用确实没执行」的可失败判据 ——
        //     本模块的锚点判据只断言「两个调用点仍存在」，从不断言第二次被挡住，形态本身无效。
        //   文件保留未删未移未改名，全部证据可审计；登记见
        
        
        public static MethodBase[] Targets()
        {
            return new MethodBase[0];   // 已停用：机制不生效，零挂载（见上）
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：五项形状锚点，任一不符即自我 Block ────────────────────────
        public static string Validate()
        {
            return "G2168已退役（Targets()=0，不挂载）";
        }

        // ── 重入守卫前缀 ────────────────────────────────────────────────────────
        // ⚠ 极性：本方法返回 void ⇒ 前缀返回 false = 跳过原方法体，不存在 __result。
        //   「命中（深度≥1，判定为冗余那一次）」= false 跳体；
        //   「守卫/未命中/降级/catch」一律 true 放行原版。catch 绝不返回 false。
        
        // ⚠ 实测依据：Targets() 已返回空数组（1.7 锚点解析不出来），但只要本类里**还存在
        //   名字叫 Prefix / Postfix / Transpiler / Finalizer / ILManipulator 的方法**，
        //   Harmony 3.0.0.0 就会把它当成补丁方法 —— **不需要任何 Harmony 特性**。
        //   本机实测（带特性 / 完全不带特性，两种都抛
        //   `Undefined target method for patch method`）。
        //   ⇒ 光「去掉 [HarmonyPrefix] 特性」修不掉，必须**改方法名**。
        //   同批实测：改名成 Retired_Prefix / Retired_Postfix 后
        //   `CreateClassProcessor(...).Patch()` 干净返回、装 0 个补丁、不抛异常。
        // ⚠ 方法体逐字保留（历史判据可审计），⛔ 文件未删未移未改名。
        [HarmonyPriority(Priority.First)]
        private static bool Retired_Prefix()
        {
            try
            {
                if (!Gate.CanUse(State)) { bypassed++; return true; }
                if (depth > 0) { suppressed++; return false; }   // 嵌套 = 那第二次冗余调用
                depth++;
                outermost++;
                return true;
            }
            catch (Exception e)
            {
                faults++;
                depth = 0;                                          // ⛔ 绝不在 catch 里 return false
                Gate.Block(State, "G2168.重入守卫/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 配对收尾 ────────────────────────────────────────────────────────────
        // ⚠ Harmony 在前缀 return false 跳体后**仍会执行同靶 Postfix**（已实测确认），
        //   所以这里对「被跳过的嵌套那一次」也会进来一次；用 depth>0 才递减的写法，
        //   两条路径（嵌套跳体 + 最外层正常）合计恰好把 depth 归零。
        [HarmonyPriority(Priority.Last)]
        private static void Retired_Postfix()
        {
            try { if (depth > 0) depth--; }
            catch { /* 见证器永不阻断主流程 */ }
        }

        public static void Clear() { depth = 0; outermost = suppressed = bypassed = faults = 0; }

        public static string Report()
        {
            return "G2168 已退役零挂载｜最外层调用=" + outermost + "｜被守卫跳过=" + suppressed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜当前深度=" + depth;
        }

        public static string Diagnostics()
        {
            return "G2168 WorldOnGUI最外层调用=" + outermost +
                "｜被守卫跳过的冗余调用=" + suppressed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜当前深度=" + depth;
        }

        
        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int StepOfWidth(int opcodeSize, int operandWidth)
        {
            return opcodeSize + operandWidth;
        }

        private const short LdcI4S = 0x1F;
        private const short LdcI4 = 0x20;

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = StepOfWidth(1, 4);
            t[0x1F] = StepOfWidth(1, 1);
            t[256 + 0x06] = 6; t[256 + 0x07] = 6; t[256 + 0x15] = 6; t[256 + 0x16] = 6; t[256 + 0x1B] = 6;
            t[256 + 0x09] = 4; t[256 + 0x0A] = 4; t[256 + 0x0B] = 4; t[256 + 0x0C] = 4;
            t[256 + 0x0D] = 4; t[256 + 0x0E] = 4;
            t[256 + 0x12] = 3; t[256 + 0x19] = 3;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] ilb = body == null ? null : body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                switch (standaloneLdc ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountMemberCall(List<DecodedInsn> body, MethodBase want)
        {
            if (body == null || want == null) return -1;
            string[] pnames = new string[want.GetParameters().Length];
            ParameterInfo[] wp = want.GetParameters();
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                DecodedInsn c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Newobj) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != pnames.Length) continue;
                bool same = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != pnames[k]) { same = false; break; }
                if (same) n++;
            }
            return n;
        }
    }
}
