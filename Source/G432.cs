using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //   Verse.LongEventHandler::ExecuteToExecuteWhenFinished() 循环体里，
    //   每次执行一条延迟委托都**无条件**构造
    //     toExecuteWhenFinished[i].Method.DeclaringType.ToString() + " -> " + toExecuteWhenFinished[i].Method.ToString()
    //   再传给 Verse.DeepProfiler::Start(String)。
    //   C# 实参先求值后调用 ⇒ 即使 DeepProfiler 在 LogVerbose=false 时**立即 return**，
    //   两次反射 Object::ToString() 与一次 String::Concat 的堆分配也**照常发生**。
    
    //
    // ── 1.7 IL 实证（自建反汇编取证；sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    //   Verse.LongEventHandler::ExecuteToExecuteWhenFinished() = 223 字节 / **67 条指令** / ENDOFF==ILBYTES
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //     ---- 块结束 ----
    
    
    //
    //   受灾方的开关条件（1.7 IL 实证，DeepProfiler::Start 10 条 / End 9 条，**两处完全同构**）：
    
    
    //   ⇒ DeepProfiler.Start 真正干活的充要条件 = **enabled && LogVerbose**。
    //   正常游玩下 enabled=false ⇒ Start 是空操作 ⇒ 那 3 次分配 100% 是净浪费。
    //
    // ── 为什么非要 transpiler（前三种替代方案都做不到）──
    //   ① postfix 观测：分配发生在**原方法体内部、调用之前**，postfix 跑在原体之后，够不着。
    //   ② 精确锚点：锚点解决「挂哪个方法」，不解决「方法体内那次分配」——不改写体就消不掉。
    //   ③ 既有兼容挂载面：已核对兼容挂载清单，
    //      无 LongEventHandler / DeepProfiler / ExecuteToExecuteWhenFinished 任何一条 ⇒ 本靶不在该挂载面。
    //   ⇒ 只剩 ④ transpiler，且强制带「锚点找不到 → 原样放行」安全降级。
    //
    // ── 为什么是「重定向到 helper」而不是「原地插分支」──
    
    //   而守卫本身有两条路径（enabled/LogVerbose 真假）——出错即产出不可验证的 IL 流。
    
    //     · 栈效应不变（进 2 出 1，与 String::Concat 的「进 3 出 1」等价）；
    //     · 守卫完全搬进托管 helper，不在 IL 流里造分支；
    
    //
    // ── MakeTag 与原实参求值**逐条等价**的论证 ──
    //   enabled && LogVerbose 为假 ⇒ 原实参照样算完再传给 Start，Start 第一件事就是 return，
    //   字符串**从未被读取** ⇒ 传 null 与传真串在 Start 内部**完全不可区分** ⇒ 行为按位相同。
    //   为真 ⇒ MakeTag 走与原来**逐字相同**的 ToString/Concat 表达式，标签串照常出现在 profiler 里。
    
    //
    // 看路径：命中的就是「延迟队列整批执行」这一条路径（低频/事件驱动，非 tick 热面）。
    
    //   ExecuteWhenFinished / ParseHelper::FromString）。本模块逐条判定并全部消除。
    // 安全阀（fail-closed，完整写入 ContractDescription）：
    //   锚点命中数 ≠ 1 / 方法解析失败 / Decode 失败 / Gate 不可用 / CanUse 为假
    //   ⇒ 一律 `return body`（**原样放行 = NOP 放行**）并 Gate.Block，绝不产出半改写的 IL。
    
    //   因此不存在「窗口 < 节奏 ⇒ 静默空转」这一失败模式；执行频次由宿主自身的长事件队列决定，
    //   本模块不读也不改任何节奏常量。
    [LeanModule("G432", "延迟队列 DeepProfiler 标签串的开关前求值分配消除", 2, HostGen.V17), HarmonyPatch]
    public static class G432
    {
        public static ModuleState State;
        public const string ContractId = "G432.D13.1.leh-deepprofiler-tag-preeval.v1";

        public const string ContractDescription =
            "覆盖条目说明（跨模块双向绑定复核）：该条目由本模块与 G752 共同承载。\n" +
            "  该条 6 条点名路径 = 本模块这 3 条 LongEventHandler 路径（ExecuteToExecuteWhenFinished 的\n" +
            "  「开关前求值」本体 + ExecuteWhenFinished 入队即冲刷 + LongEventsUpdate 每帧可达）\n" +
            "  + G752 侧的 3 条（DeepProfiler::Start / PatchOperation::Apply / QuestNode::Run）\n" +
            "  ⇒ 跨模块共同承载，模块清单里并列 G432 与 G752。\n" +
            "  本模块消除的是其中 LongEventHandler 侧本体：ExecuteToExecuteWhenFinished 循环体那 13 条\n" +
            "  （2 次 Object::ToString + 1 次 String::Concat）被换成 3 条 + 托管 MakeTag。\n" +
            "  ⚠ 本模块此前的合同从未逐字点名该条目，而模块清单已列本模块\n" +
            "    ⇒ 双向绑定不成立；本段只补声明，机制与覆盖面一字未动。\n" +
            "本模块消除该条目点名的这段成本\n" +
            "Verse.LongEventHandler::ExecuteToExecuteWhenFinished 的循环体里，每执行一条延迟委托\n" +
            "都**无条件**构造 DeclaringType.ToString + \" -> \" + Method.ToString 再传给\n" +
            "Verse.DeepProfiler::Start(String)。C# 实参先求值后调用，故 DeepProfiler 早退也照配。\n" +
            "1.7 IL 实证（sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  ExecuteToExecuteWhenFinished ... 字节 / 67 条指令 / ENDOFF==ILBYTES\n" +
            "    循环体 IL 段 = 13 条，即那 2 次 Object::ToString + 1 次 String::Concat\n" +
            "    IL 才 call DeepProfiler::Start ⇒ 分配发生在调用之前，开关前求值坐实\n" +
            "    IL ldstr 常量 + IL call Start 是**另一处**，实参为常量串不分配，**不动**\n" +
            "  DeepProfiler::Start(10 条)/End(9 条) 的门条件完全同构\n" +
            "    IL ldsfld enabled / IL brfalse → ret / IL get_LogVerbose / IL brtrue → 活\n" +
            "    ⇒ Start 真正干活的充要条件 = enabled && LogVerbose\n" +
            "机制：transpiler 把那 13 条替换成 3 条 —— 原样 ldsfld toExecuteWhenFinished + 原样 ldloc + \n" +
            "  call G432.MakeTag(List<Action>,int)；MakeTag 先查 enabled && LogVerbose，为假直接 return null，\n" +
            "  为真走与原表达式逐字相同的拼接。栈效应「进 2 出 1」与原「进 3 出 1」等价。\n" +
            "为什么只能 transpiler：postfix 跑在原体之后够不着体内分配；精确锚点只解决挂哪个方法；\n" +
            "  已核对既有兼容挂载清单，无 LongEventHandler/DeepProfiler 任何一条。\n" +
            "循环回边 IL blt 51 正好跳到块首 IL ⇒ 改写时把 old[0] 的 Label 搬到 rep[0]，\n" +
            "  回边仍落在同一条 ldsfld 上，语义不变。\n" +
            "安全阀（fail-closed）：锚点命中数 ≠ 1 / 方法解析失败 / IL 解码失败 / Gate 不可用 / CanUse 为假\n" +
            "  ⇒ 一律原样 return body（NOP 放行）并 Gate.Block，绝不产出半改写的 IL 流。\n" +
            "  异常安全：Transpiler 先 IL.Copy 快照 pristine、只改副本，异常返回 pristine 并计数；\n" +
            "  MakeTag 异常时 faults++ 并回落原版逐字构造标签（仍抛则向上抛，与原内联求值同语义），不再吞成 null。\n" +
            "本机制不含任何时间窗/节奏门/计数门，故不存在「窗口 < 节奏 ⇒ 静默空转」。\n" +
                        "  · 本模块点名的路径：全覆盖 ⇒ 本条目记「已修复」。\n" +
                        "  · 跨模块并列的路径：全覆盖 ⇒ 本条目记「已修复」。\n" +
            "Start/End 配对未被触碰（End 仍是原样的 call），profiler 嵌套栈不会失衡。";

        // ── 计数器 ──
        private static int anchored, redirected, faults;
        private const int Slot = 101;

        public static MethodBase Target;
        public static MethodInfo MMakeTag;

        
        private const int BlockLen = 13;

        /// <summary>1.7 实测指令数（Validate 锚点之一，自测同时校验该锚点）。</summary>
        private const int ExpectedInstr = 67;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets()：逐字挂载，解析失败即返回空数组 ⇒ 模块不装 ──
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(LongEventHandler), "ExecuteToExecuteWhenFinished", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 托管侧 helper：把「开关」搬进托管，IL 流里不造分支 ──
        /// <summary>
        /// 等价替代 LongEventHandler 循环体里
        /// queue[i].Method.DeclaringType.ToString() + " -> " + queue[i].Method.ToString()。
        /// DeepProfiler 关着时返回 null（Start 会立刻丢弃，行为不可区分）。
        /// </summary>
        // 原版逐字构造（异常回落路径）：与宿主内联表达式逐字相同
        //   queue[index].Method.DeclaringType.ToString() + " -> " + queue[index].Method.ToString()
        // 若异常本身就来自这条构造（队列越界 / Method 为空等），此处会再次抛同类异常并向上抛，
        // 与原版在调用点内联求值时抛出的异常语义一致（由宿主循环决定去向）。
        private static string BuildTagOriginal(List<Action> queue, int index)
        {
            MethodInfo m = queue[index].Method;
            return m.DeclaringType.ToString() + " -> " + m.ToString();
        }

        public static string MakeTag(List<Action> queue, int index)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                
                if (!DeepProfiler.enabled) { skipped++; if (meter) ModuleProbe.Hit(Slot); return null; }
                if (!Prefs.LogVerbose) { skipped++; if (meter) ModuleProbe.Hit(Slot); return null; }
                MethodInfo m = queue[index].Method;
                if (m == null) { skipped++; if (meter) ModuleProbe.Hit(Slot); return null; }
                if (meter) ModuleProbe.Miss(Slot);
                return m.DeclaringType.ToString() + " -> " + m.ToString();
            }
            catch (Exception e)
            {
                // 异常处理修复：原 catch 吞异常 return null，DeepProfiler.Start 收到 null 标签
                
                // 改为计数 + Block 后回落原版逐字构造；构造本身即异常源时向上抛，与原版语义一致。
                faults++;
                if (State != null) { try { Gate.Block(State, "G432.MakeTag/" + Gate.Desc(e)); } catch { } }
                return BuildTagOriginal(queue, index);
            }
        }

        private static int skipped;

        // ── Validate()：锚点断言 + 自带负对照 ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G432要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G432宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MMakeTag = AccessTools.Method(typeof(G432), "MakeTag",
                new Type[] { typeof(List<Action>), typeof(int) }) as MethodInfo;
            if (MMakeTag == null) return "G432托管侧 helper G432.MakeTag(List<Action>,int) 解析失败，无替代目标";

            MethodBase self = AccessTools.Method(typeof(LongEventHandler), "ExecuteToExecuteWhenFinished", new Type[0]);
            if (self == null) return "G432原 Verse.LongEventHandler.ExecuteToExecuteWhenFinished() 缺失，本版本挂载点失效";
            Target = self;

            // 负对照 0：AccessTools 按 (类型,名,形参) 三元组解析，防串到同名成员
            if (self.DeclaringType != typeof(LongEventHandler))
                return "G432目标解析异常：补丁靶宿主=" +
                       (self.DeclaringType == null ? "null" : self.DeclaringType.FullName) + "，要求 Verse.LongEventHandler";
            if (self.Name != "ExecuteToExecuteWhenFinished")
                return "G432目标解析异常：补丁靶方法名=" + self.Name + "，要求 ExecuteToExecuteWhenFinished";
            MethodInfo selfMi = self as MethodInfo;
            if (selfMi == null || !selfMi.IsStatic || selfMi.ReturnType != typeof(void) || selfMi.GetParameters().Length != 0)
                return "G432目标解析异常：要求 static void 无参，实得=" + (selfMi == null ? "null" : "非预期签名");

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G432原 ExecuteToExecuteWhenFinished IL 解码失败：" + why;

            // ★锚点 1：指令总数（自测同时校验该锚点）
            if (body.Count != ExpectedInstr)
                return "G432原 ExecuteToExecuteWhenFinished 指令数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 67 条；说明本版本漂移，模块不自证）";

            // ★锚点 2：三参 String.Concat 必须**恰好 1 处**（这就是待消除块的收尾）
            MethodInfo concat3 = Concat3();
            MethodInfo concat2 = Concat2();
            MethodInfo dpStart = AccessTools.Method(typeof(DeepProfiler), "Start", new Type[] { typeof(string) }) as MethodInfo;
            if (concat3 == null) return "G432无法解析 System.String::Concat(String,String,String)";
            if (dpStart == null) return "G432无法解析 Verse.DeepProfiler::Start(String)";

            int nConcat3 = CountCall(body, concat3);
            if (nConcat3 != 1)
                return "G432锚点「call String::Concat(String,String,String)」命中数=" + nConcat3 + "，要求1（补丁锚点）";

            // ★自带负对照：两参 Concat 必须**恰好 1 处且不是锚点**——
            //   证明本判据是按重载签名区分的，不是「见 Concat 就算」。
            int nConcat2 = CountCall(body, concat2);
            if (nConcat2 != 1)
                return "G432负对照失效：两参 String::Concat 命中数=" + nConcat2 + "，要求1；" +
                       "说明本版本的重载分布变了，三参/两参判据不再可靠，模块不自证";
            int idx2 = IndexOfCall(body, concat2);
            int idx3 = IndexOfCall(body, concat3);
            if (idx2 == idx3)
                return "G432负对照失效：两参与三参 Concat 解析到同一处，重载区分失效";

            
            int start = idx3 - BlockLen + 1;
            if (start < 0) return "G432锚点：三参 Concat 之前不足 " + BlockLen + " 条指令，块形状与 1.7 不符";
            FieldInfo queueField = AccessTools.Field(typeof(LongEventHandler), "toExecuteWhenFinished");
            if (queueField == null) return "G432原 LongEventHandler.toExecuteWhenFinished 字段缺失";
            if (queueField.FieldType != typeof(List<Action>))
                return "G432原 toExecuteWhenFinished 字段类型=" + queueField.FieldType + "，要求 List<System.Action>";
            if (!(body[start].opcode == OpCodes.Ldsfld && (FieldInfo)body[start].operand == queueField))
                return "G432锚点：块首不是 ldsfld LongEventHandler.toExecuteWhenFinished";

            // ★锚点 4：紧随其后必须是 DeepProfiler::Start（证明这确实是「开关前求值」那一处）
            int after = idx3 + 1;
            if (after >= body.Count) return "G432锚点：三参 Concat 之后没有指令";
            if (!(body[after].opcode == OpCodes.Call && (MethodInfo)body[after].operand == dpStart))
                return "G432锚点：三参 Concat 之后不是 call DeepProfiler::Start(String)，说明实参并非开关前求值";

            // ★锚点 5：块内两条 Object::ToString 必须**各恰好 1 处**（两次反射取名的成本本体）
            MethodInfo objToString = AccessTools.Method(typeof(object), "ToString", new Type[0]) as MethodInfo;
            if (objToString == null) return "G432无法解析 System.Object::ToString()";
            int nToString = 0;
            for (int i = start; i <= idx3; i++)
                if (body[i].opcode == OpCodes.Callvirt && (MethodInfo)body[i].operand == objToString) nToString++;
            if (nToString != 2)
                return "G432锚点：块内 Object::ToString 命中数=" + nToString + "，要求2（两次反射取名）";

            // ★锚点 6：块内必须含 Delegate::get_Method 与 MemberInfo::get_DeclaringType（证明来源就是反射标签）
            MethodInfo delGetMethod = AccessTools.Method(typeof(Delegate), "get_Method", new Type[0]) as MethodInfo;
            MethodInfo declType = AccessTools.PropertyGetter(typeof(MemberInfo), "DeclaringType");
            bool hasMethod = false, hasDecl = false;
            for (int i = start; i <= idx3; i++)
            {
                MethodInfo mi = body[i].operand as MethodInfo;
                if (mi == null) continue;
                if (mi == delGetMethod) hasMethod = true;
                if (mi == declType) hasDecl = true;
            }
            if (!hasMethod || !hasDecl)
                return "G432锚点：块内缺 Delegate::get_Method(" + hasMethod + ") 或 MemberInfo::get_DeclaringType(" + hasDecl + ")，" +
                       "该块不是反射标签构造";

            return null;
        }

        
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 异常安全：先 IL.Copy 快照 pristine（逐指令拷贝，未改副本），只在 body 副本上改写；
            // 任何异常都返回 pristine 并计数，绝不就地改写入参、绝不返回半改写流。
            List<CodeInstruction> body = IL.Copy(instructions);
            List<CodeInstruction> pristine = IL.Copy(body);
            try
            {
                if (MMakeTag == null || (State != null && State.Blocked)) return body;     // 运行时降级门（运行时不可用 ⇒ 原样放行）

                MethodInfo concat3 = Concat3();
                if (concat3 == null) return body;

                int count = 0, hitAt = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode == OpCodes.Call && (MethodInfo)body[i].operand == concat3) { count++; hitAt = i; }
                }
                // 命中数必须恰为 1：≠1 ⇒ Block 自己 + 原样放行（安全降级，不改写）
                if (!IL.One(State, count)) return body;

                int start = hitAt - BlockLen + 1;
                if (start < 0) return body;
                if (!(body[start].opcode == OpCodes.Ldsfld)) return body;
                if (!(body[start + 1].opcode == OpCodes.Ldloc || body[start + 1].opcode == OpCodes.Ldloc_S)) return body;
                if (hitAt + 1 >= body.Count) return body;

                anchored++;

                
                List<CodeInstruction> old = body.GetRange(start, BlockLen);
                // 被丢弃块内除首条外的指令不得携带标签或异常块，否则锚点已被第三方改写 ⇒ 原样放行。
                for (int k = 1; k < BlockLen; k++)
                {
                    if ((old[k].labels != null && old[k].labels.Count > 0)
                        || (old[k].blocks != null && old[k].blocks.Count > 0))
                    { faults++; return body; }
                }
                CodeInstruction c0 = new CodeInstruction(old[0]); c0.labels.Clear();
                CodeInstruction c1 = new CodeInstruction(old[1]); c1.labels.Clear();
                CodeInstruction call = new CodeInstruction(OpCodes.Call, MMakeTag); call.labels.Clear();
                List<CodeInstruction> rep = new List<CodeInstruction> { c0, c1, call };

                
                // 不搬 Label 的话该分支会指向一条已被删掉的指令 ⇒ 必须把标签搬到 rep[0]。
                List<Label> moved = new List<Label>();
                if (old[0].labels != null) { moved.AddRange(old[0].labels); old[0].labels.Clear(); }
                foreach (Label l in moved) rep[0].labels.Add(l);

                body.RemoveRange(start, BlockLen);
                body.InsertRange(start, rep);

                redirected++;
                State.Hits++;
                return body;
            }
            catch (Exception ex)
            {
                faults++;
                try { Gate.Block(State, "G432.Transpiler/" + Gate.Desc(ex)); } catch { }
                return pristine;
            }
        }

        public static void Clear() { anchored = redirected = skipped = faults = 0; }

        public static string Diagnostics()
        {
            return "G432 锚点命中=" + anchored + " 改写=" + redirected + " 开关跳过=" + skipped + " 异常=" + faults;
        }

        public static string Report()
        {
            return "G432 锚点命中=" + anchored + "｜改写=" + redirected + "｜开关跳过=" + skipped + "｜异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 工具 ──
        /// <summary>
        /// 精确解析 String.Concat 的【指定重载】。
        /// ⚠⚠ 本模块第一版栽在这里（已被 fail-closed 抓住并 blocked，属可喜的失败）：
        
        
        ///   GetMethods 的返回顺序**无保证**，按「名字 + 参数个数」取第一个会拿到
        ///   Concat(Object,Object,Object) ⇒ 判据命中数恒 0 ⇒ 模块永不安装。
        ///   ⇒ 必须按**参数类型**逐位比，不能只比参数个数。
        /// </summary>
        private static MethodInfo ResolveConcat(params Type[] paramTypes)
        {
            MethodInfo byExact = AccessTools.Method(typeof(string), "Concat", paramTypes);
            if (byExact != null) return byExact;
            foreach (MethodInfo m in typeof(string).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Concat") continue;
                if (m.IsGenericMethodDefinition) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != paramTypes.Length) continue;
                bool same = true;
                for (int i = 0; i < ps.Length; i++)
                    if (ps[i].ParameterType != paramTypes[i]) { same = false; break; }
                if (same) return m;
            }
            return null;
        }

        private static MethodInfo Concat3()
        { return ResolveConcat(typeof(string), typeof(string), typeof(string)); }

        private static MethodInfo Concat2()
        { return ResolveConcat(typeof(string), typeof(string)); }

        private static int CountCall(List<Ins> body, MethodInfo want)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Call && (MethodInfo)body[i].operand == want) n++;
            return n;
        }

        private static int IndexOfCall(List<Ins> body, MethodInfo want)
        {
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Call && (MethodInfo)body[i].operand == want) return i;
            return -1;
        }

        
        
        //    步进宽度一律由 OperandType 推导（不写死字节步进表）。──
        internal sealed class Ins
        {
            public OpCode opcode;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        private static readonly int[] StepTable = BuildStep();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            return d;
        }

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.ShortInlineR: o = 4; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (KeyValuePair<short, OpCode> kv in OpByValue)
            {
                int v = kv.Key & 0xFFFF;
                t[kv.Value.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(kv.Value);
            }
            return t;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G432", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G432", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码被截断 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }

                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : (int)il[i]];
                if (len <= 0) { err = "步进宽度非法 @" + start; return false; }
                if (start + len > il.Length) { err = "指令越界 @" + start; return false; }

                Ins ci = new Ins();
                ci.opcode = oc;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(il, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(il, opnd); break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long tail = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || tail > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)tail - start;
                        }
                        break;
                    case OperandType.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd)); } catch (Exception e) { Probe.ReportException(Slot, "G432", e); ci.operand = "<str?>"; }
                        break;
                    case OperandType.InlineSig:
                        try { ci.operand = mod.ResolveSignature(BitConverter.ToInt32(il, opnd)); } catch (Exception e) { Probe.ReportException(Slot, "G432", e); ci.operand = "<sig?>"; }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法解析失败 @" + start + ":" + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段解析失败 @" + start + ":" + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型解析失败 @" + start + ":" + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "成员解析失败 @" + start + ":" + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }
    }
}
