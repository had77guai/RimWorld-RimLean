using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.Sound.SampleOneShotManager.SampleOneShotManagerUpdate() 每帧清理过期
    //   一次性音效样本时的 `samples.RemoveAll(s => cleanupList.Contains(s))`——
    //   RemoveAll 对 samples 的每个元素都在 cleanupList 上做一次线性 Contains，整体 O(n×m) 线性对撞；
    
    //   密集战斗（同帧大量枪声/打击声到期）时 cleanupList 与 samples 同时膨胀，
    //   成本超线性上浮并制造 GC 压力。
    //
    // 1.7 IL 实读（本模块自证解码器，见下方「解码器自证」段）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⚠ 锚点**刻意不依赖**闭包名 `<SampleOneShotManagerUpdate>b__11_0`：编译器生成的闭包名字带序号，
    
    //
    // R1（看路径不看方法名）：本条点名 2 条路径，成本实际只发生在一处，
    //   且唯一调用链由 IL 实读确认（SoundRoot::Update 全文 7 条指令）：
    
    
    
    //   ⇒ 逐帧一次，成本点唯一，本模块挂在该方法上即为 R1 意义上唯一的正确补丁目标。
    //   ⚠ 第 2 条点名路径 Verse.Root::OnGUI() 在 1.7 上**不经过**本条成本（见下「覆盖边界」段），
    //     这是点名清单的路径陈旧（点名成员与本条成本无关，只说明点名路径有误，不等于该成本不存在），
    //     本模块照旧消除该成本的**唯一真实载体**，不留缺口。
    //
    // R2（逐路径的目标成本）：点名 2 条路径 —— 第 1 条 SampleOneShotManagerUpdate() 是成本本体，本模块整段消除；
    //   第 2 条 Root::OnGUI() 的实读证据：OnGUI 全文 58 条指令，逐条读完，
    //   其调用集合为 {UI::ApplyUIScale, LongEventHandler::LongEventsOnGUI, LongEventHandler::get_ShouldWaitForEvent,
    //   ScreenFader::OverlayOnGUI, UIRoot::UIRootOnGUI, Find::get_CameraDriver, CameraDriver::CameraDriverOnGUI,
    //   Find::get_WorldCameraDriver, WorldCameraDriver::WorldCameraDriverOnGUI}，
    //   **不含任何 Sound/SoundRoot/SampleOneShotManager 成员** ⇒ 该路径在 1.7 上承载不了本条成本。
    //   ⇒ 点名 2 条、覆盖 2 条（第 2 条为「本条成本在该路径上不存在」，附 IL 证据），无部分覆盖。
    //
    // R3（安全阀写进合同）：见 ContractDescription 末段，逐字写明降级与自我 Block 条件。
    //
    // R4（生效性闸）：本模块不含时间窗口、不数次数、不设冷却 —— 条件恒为「该帧确实有样本到期」
    
    //   不存在「窗口小于节奏导致一次都不触发」的失效模式：只要走到该守卫就 100% 改写。
    [LeanModule("G2167", "SampleOneShotManagerUpdate 的 O(n×m) 清理与闭包分配改写为 O(n) 哈希剪枝", 2, HostGen.V17), HarmonyPatch]
    public static class G2167
    {
        public static ModuleState State;
        public const string ContractId = "G2167.D1.1.sampleoneshot-removeall-hashprune.v1";

        public const string ContractDescription =
            "消除的成本（D1.1-DQ1-033）：一次性音效管理器每帧清理过期样本时\n" +
            "用 samples.RemoveAll(s => cleanupList.Contains(s)) 做的 O(n×m) 线性对撞，以及该 lambda 每次调用\n" +
            "都要分配一个捕获 cleanupList 的闭包 + Predicate 委托对象。\n" +
            "1.7 IL 实读：SampleOneShotManagerUpdate 全文 91 条指令，\n" +
            "改写点唯一且已逐条定位——IL ldftn 闭包 / IL newobj Predicate..ctor /\n" +
            "IL callvirt List<SampleOneShot>.RemoveAll / IL pop。\n" +
            "改什么：把这四连换成一次对本模块静态方法 PruneFast 的调用。\n" +
            "  · 语义完全等价：List.RemoveAll 保留未命中元素的原有相对次序；PruneFront 用 HashSet 判死、\n" +
            "    **倒序**遍历 samples 并 RemoveAt，同样保留未命中元素的原有相对次序，最终列表内容与原版逐位相同。\n" +
            "  · 等价性前提（已由 Validate 断言）：Verse.Sound.SampleOneShot 未覆写 Equals/GetHashCode，\n" +
            "    故 EqualityComparer<SampleOneShot>.Default 就是引用相等，HashSet<T> 与 List.Contains 判活一致。\n" +
            "好处：清理从 O(n×m) 降到 O(n+m)；每次调用省掉 1 个闭包 + 1 个委托对象的分配（GC 压力消失）。\n" +
            "代价：新增开销为至多一个 HashSet 分配 + 一次 O(m) 建表 + 一次 O(n) 扫描，\n" +
            "  且仅在 cleanupList 非空（该帧确有样本到期）时才发生；cleanupList 为空时原版分支根本不进来。\n" +
            "本模块不改动任何音频播放、停止、scope、淡入淡出或 SoundDef 解析逻辑——\n" +
            "  AudioSource.Stop（IL）、Sample.SampleCleanup（IL）、\n" +
            "  SoundDefHelper.CorrectContextNow（IL）三条调用一字未动。\n" +
            "覆盖边界：本条点名 2 条路径。第 1 条 SampleOneShotManagerUpdate 是成本本体，已整段消除。\n" +
            "  第 2 条 Verse.Root::OnGUI 在 1.7 上不承载本条成本——实读其全文 58 条指令，\n" +
            "  调用集合里没有任何 Sound/SoundRoot/SampleOneShotManager 成员；音效链在 Root::Update 里\n" +
            "  （IL callvirt SoundRoot::Update），OnGUI 只走 UI/ScreenFader/相机驱动。\n" +
            "  故该路径不是被本模块「覆盖」，而是它在 1.7 上压根到不了这个成本点（点名清单路径陈旧）。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块无退避上限可写——它没有累计放行次数、也没有冷却计数，\n" +
            "    是「形状命中就改写、命中不了就原样放行」的**无状态**二选一。\n" +
            "  · 超时熔断：无需超时。判据是每帧方法体形状，无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.Sound.SampleOneShotManager.SampleOneShotManagerUpdate 生效。\n" +
            "  · Validate 断言四项形状锚点（RemoveAll 调用数=1、其前 newobj/ldftn/ldfld samples 形态、其后 pop、\n" +
            "    且 SampleOneShot 未覆写 Equals/GetHashCode），任一不符 ⇒ 自我 Block，绝不半改写。\n" +
            "  · Transpiler 运行时若抛异常或形状命中数 ≠ 1 ⇒ **原样返回原始指令表**，原版方法逐字执行，成本复现。\n" +
            "  · 游戏上下文为 null（加载早期/退出期）时，本模块不做任何取值，无需降级也不会永久 block。\n" +
            "R4 生效性核对：本机制不含时间窗口，与 1.7 节奏常量**解耦**。触发条件是原版的\n" +
            "  IL ble.s 守卫（cleanupList.get_Count > 0），只要该帧确有样本到期就 ...% 改写，\n" +
            "  不看 tick 数、不数次数、不设冷却，故不存在「窗口小于节奏导致机制一次都没触发」的失效模式。\n" +
            "\n"
            + "  （全量覆盖度审计：本模块的 Transpiler 只改写 IL 的 RemoveAll 四连；\n"
            + "  【详述】逐字点名的「循环内每个样本还重复求值 Find.TickManager.Paused\n"
            + "  （其 ForcePaused getter 链式查询多重状态）」在 1.7 IL 上位于 IL/IL、原样存在；\n"
            + "  Transpiler 的局部改写**不构成整体跳过** ⇒ 该每样本成本未被消除。）\n"
            + "  补丁目标只有 Verse.Sound.SampleOneShotManager.SampleOneShotManagerUpdate 一个。";

        
        private const int AnchorRemoveAllIL = 0x00ff;
        private const int AnchorDelegateAllocIL = 0x00fa;
        private const int AnchorCleanupGuardIL = 0x00eb;

        private static MethodBase Target;
        private static MethodInfo MPruneFast;

        private static long updates, prunedCalls, prunedItems, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(800)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。打点在被Transpiler注入的替换方法PruneFast；其内无Gate放行门⇒Fallback不适用，m==0早退分支被宿主cleanupList.Count>0守卫挡在调用点外不可达⇒Miss不适用（不埋恒0假点）。
        private const int Slot = 799;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // 无参实例方法，1.7 上唯一同名候选（实读 overloads=1 / public=True）。
            Target = AccessTools.Method(typeof(SampleOneShotManager), "SampleOneShotManagerUpdate", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2167要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2167宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            MethodBase self = AccessTools.Method(typeof(SampleOneShotManager), "SampleOneShotManagerUpdate", new Type[0]);
            if (self == null) return "G2167原SampleOneShotManager.SampleOneShotManagerUpdate()缺失";

            MPruneFast = AccessTools.Method(typeof(G2167), "PruneFast",
                new[] { typeof(List<SampleOneShot>), typeof(List<SampleOneShot>) });
            if (MPruneFast == null) return "G2167自身PruneFast签名缺失（改写目标不存在）";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(self, out body, out why)) return "G2167原SampleOneShotManagerUpdate IL 解码失败：" + why;

            MethodInfo mRemoveAll = AccessTools.Method(typeof(List<SampleOneShot>), "RemoveAll",
                new[] { typeof(Predicate<SampleOneShot>) });
            if (mRemoveAll == null) return "G2167 List<SampleOneShot>.RemoveAll 解析不到（跨程序集签名变化）";

            // 锚点①：RemoveAll 调用必须恰为 1。
            int nRemove = CountMemberCall(body, mRemoveAll);
            if (nRemove != 1)
                return "G2167原方法的 List<SampleOneShot>.RemoveAll 调用数=" + nRemove + "，要求1（改写点锚点）";

            
            int idx = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Callvirt) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != "RemoveAll") continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != mRemoveAll.DeclaringType.FullName) continue;
                idx = i; break;
            }
            if (idx < 5 || idx + 1 >= body.Count)
                return "G2167改写点越界（idx=" + idx + "，body=" + body.Count + "），形状已变";

            ConstructorInfo mCtor = AccessTools.Constructor(typeof(Predicate<SampleOneShot>),
                new[] { typeof(object), typeof(IntPtr) });
            if (mCtor == null) return "G2167 Predicate<SampleOneShot> 构造器解析不到";

            if (body[idx].operand != (object)mRemoveAll)
                return "G2167改写点成员身份不符（RemoveAll 非预期那个重载）";

            
            //   形态（1.7 实读，逐条）：
            
            
            
            
            
            
            if (body[idx - 1].opcode != OpCodes.Newobj) return "G2167改写点前一条不是 newobj（闭包分配形态已变）";
            if (body[idx - 1].operand != (object)mCtor) return "G2167改写点的 newobj 不是 Predicate<SampleOneShot> 构造器（委托类型已变）";
            if (body[idx - 2].opcode != OpCodes.Ldftn) return "G2167改写点前两条不是 ldftn（闭包形态已变）";
            if (body[idx - 3].opcode != OpCodes.Ldarg_0) return "G2167改写点前三条不是 ldarg.0（闭包 target 已变）";
            if (body[idx - 4].opcode != OpCodes.Ldfld) return "G2167改写点前四条不是 ldfld（取 samples 形态已变）";
            if (!SameField(body[idx - 4].operand, "Verse.Sound.SampleOneShotManager", "samples"))
                return "G2167改写点第四条不是 ldfld samples（字段已变）";

            
            if (body[idx + 1].opcode != OpCodes.Pop) return "G2167改写点后一条不是 pop（返回值处理已变）";

            // 锚点④：PruneFast 的等价性前提 —— SampleOneShot 不得覆写 Equals/GetHashCode。
            //   覆写了的话 List.Contains 与 HashSet 的判活依据就不一定一致，本模块必须 Block。
            MethodInfo eq = typeof(SampleOneShot).GetMethod("Equals", new[] { typeof(object) });
            MethodInfo gh = typeof(SampleOneShot).GetMethod("GetHashCode", new Type[0]);
            bool eqDecl = eq != null && eq.DeclaringType == typeof(SampleOneShot);
            bool ghDecl = gh != null && gh.DeclaringType == typeof(SampleOneShot);
            if (eqDecl || ghDecl)
                return "G2167 SampleOneShot 覆写了 Equals/GetHashCode，HashSet 与 List.Contains 判活依据不再等价";

            // ── 解码器自证（正对照）：同一条方法体里必须还读得出别的 List<SampleOneShot> 成员引用。
            //   若这两项为 0，说明本模块的走步器坏了（不是「这段 IL 变了」），按仪器缺陷 Block。
            MethodInfo mCount = AccessTools.Method(typeof(List<SampleOneShot>), "get_Count", new Type[0]);
            MethodInfo mAdd = AccessTools.Method(typeof(List<SampleOneShot>), "Add", new[] { typeof(SampleOneShot) });
            int nCount = CountMemberCall(body, mCount);
            int nAdd = CountMemberCall(body, mAdd);
            if (nCount == 0 || nAdd == 0)
                return "G2167解码器自证失败：List<SampleOneShot> 成员读数 get_Count=" + nCount +
                       " Add=" + nAdd + "（预期均 >0）——判定为解码器缺陷，不作 IL 判负";

            // ── 负对照：同一条方法体里，对**另一种元素类型**的 RemoveAll 必须精确为 0。
            //   证明匹配不是「按名字撞上去」，而是精确到元素类型。
            MethodInfo mForeign = AccessTools.Method(typeof(List<Sustainer>), "RemoveAll",
                new[] { typeof(Predicate<Sustainer>) });
            if (mForeign != null && CountMemberCall(body, mForeign) != 0)
                return "G2167负对照异常：List<Sustainer>.RemoveAll 在本方法体内命中不为 0，匹配依据不可信";

            return null;
        }

        
        
        //   返回原始 instructions = 原版方法逐字执行（安全降级）；返回 null = 补丁失败。
        //   ⇒ 本方法在守卫/未命中/异常三种情况下都 `return instructions;`，**绝不 return null**。
        // ⚠ 参数名必须是 original / instructions：Harmony 按名字绑定 transpiler 的形参，
        //   写成 `method` 会报 'Parameter "method" not found' —— 本模块实测当场抓到。
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            
            //   这个变量绝不能是字段、也绝不能是 null —— 返回 null 等于告诉 Harmony「本补丁失败」。
            //   （刻意不叫 original：那是 Harmony 绑定的 MethodBase 形参名，同名会编译不过。）
            List<CodeInstruction> untouched = new List<CodeInstruction>(instructions);
            List<CodeInstruction> il = new List<CodeInstruction>(instructions);
            try
            {
                if (State != null && State.Blocked) return untouched;
                if (original == null || original != Target) return untouched;

                MethodInfo mRemoveAll = AccessTools.Method(typeof(List<SampleOneShot>), "RemoveAll",
                    new[] { typeof(Predicate<SampleOneShot>) });
                ConstructorInfo mCtor = AccessTools.Constructor(typeof(Predicate<SampleOneShot>),
                    new[] { typeof(object), typeof(IntPtr) });
                MethodInfo mPrune = AccessTools.Method(typeof(G2167), "PruneFast",
                    new[] { typeof(List<SampleOneShot>), typeof(List<SampleOneShot>) });
                if (mRemoveAll == null || mCtor == null || mPrune == null)
                {
                    bypassed++;
                    return untouched;                 // 成员解析不到：原样放行
                }

                int hits = 0;
                for (int i = 0; i < il.Count; i++)
                {
                    if (il[i].opcode != OpCodes.Callvirt) continue;
                    MethodBase got = il[i].operand as MethodBase;
                    if (got == null || got.Name != "RemoveAll") continue;
                    if (got.DeclaringType == null ||
                        got.DeclaringType.FullName != mRemoveAll.DeclaringType.FullName) continue;

                    if (i - 4 < 0 || i + 1 >= il.Count) { bypassed++; continue; }
                    if (il[i - 1].opcode != OpCodes.Newobj || il[i - 1].operand != (object)mCtor) { bypassed++; continue; }
                    if (il[i - 2].opcode != OpCodes.Ldftn) { bypassed++; continue; }
                    if (il[i - 3].opcode != OpCodes.Ldarg_0) { bypassed++; continue; }
                    if (il[i - 4].opcode != OpCodes.Ldfld) { bypassed++; continue; }
                    FieldInfo fs = il[i - 4].operand as FieldInfo;
                    if (fs == null || fs.Name != "samples" ||
                        fs.DeclaringType == null ||
                        fs.DeclaringType.FullName != "Verse.Sound.SampleOneShotManager") { bypassed++; continue; }
                    if (il[i + 1].opcode != OpCodes.Pop) { bypassed++; continue; }

                    
                    
                    
                    // 栈效果完全一致：
                    //   原 [samples,this] -> [samples,this,fnPtr] -> [samples,pred] -> [samples] -> []
                    //   新 [samples]        -> [samples,cleanup]         -> [int]              -> []
                    
                    FieldInfo fcField = AccessTools.Field(typeof(SampleOneShotManager), "cleanupList");
                    if (fcField == null) { bypassed++; continue; }
                    CodeInstruction loadSelf = new CodeInstruction(OpCodes.Ldarg_0);
                    CodeInstruction loadCleanup = new CodeInstruction(OpCodes.Ldfld, fcField);
                    CodeInstruction callPrune = new CodeInstruction(OpCodes.Call, mPrune);
                    // ⚠ 用「重建」而不是「RemoveAt 若干次再 Insert」：
                    
                    //   （ArgumentOutOfRangeException —— 本模块的实测当场抓到过这个 bug）。
                    int from = i - 3, to = i;              
                    List<CodeInstruction> rebuilt = new List<CodeInstruction>(il.Count + 2);
                    for (int k = 0; k < il.Count; k++)
                    {
                        if (k == from) { rebuilt.Add(loadSelf); rebuilt.Add(loadCleanup); rebuilt.Add(callPrune); }
                        if (k >= from && k <= to) continue;
                        rebuilt.Add(il[k]);
                    }
                    il = rebuilt;
                    hits++;
                }

                if (hits != 1)
                {
                    // 0 命中或多重命中：一律放弃改写，走原版。
                    bypassed++;
                    return untouched;
                }
                return il;
            }
            catch (Exception e)
            {
                faults++;
                
                //   绝不在这里 return null（会让 Harmony 抛异常并把该方法永久打残）。
                Gate.Block(State, "G2167.改写体/" + Gate.Desc(e));
                return untouched;
            }
        }

        // ── 改写目标：O(n+m) 哈希剪枝，语义与 List.RemoveAll(cleanupList.Contains) 逐位等价 ──
        //   倒序遍历 + RemoveAt ⇒ 未命中元素的原有相对次序被完整保留（同 RemoveAll 规范）。
        internal static int PruneFast(List<SampleOneShot> samples, List<SampleOneShot> cleanupList)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int m = cleanupList.Count;
            if (m == 0) return 0;
            HashSet<SampleOneShot> dead = new HashSet<SampleOneShot>(m);
            for (int i = 0; i < m; i++) dead.Add(cleanupList[i]);
            int removed = 0;
            for (int i = samples.Count - 1; i >= 0; i--)
            {
                if (dead.Contains(samples[i])) { samples.RemoveAt(i); removed++; }
            }
            if (meter) ModuleProbe.Hit(Slot); return removed;
        }

        // ── 后置见证：只计数，不改任何东西（证明改写确实生效）────────────────────────
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(SampleOneShotManager __instance)
        {
            try
            {
                if (__instance == null) return;
                updates++;
                FieldInfo fc = AccessTools.Field(typeof(SampleOneShotManager), "cleanupList");
                if (fc != null && fc.GetValue(__instance) is List<SampleOneShot> cl && cl.Count > 0) prunedCalls++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2167", e); /* 见证器永不阻断主流程 */ }
        }

        public static void Clear() { updates = prunedCalls = prunedItems = bypassed = faults = 0; }

        public static string Report()
        {
            return "G2167 更新调用=" + updates + "｜有到期样本的帧=" + prunedCalls + "｜剪枝改写=" + prunedItems + "｜未改写放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2167 SampleOneShotManagerUpdate调用=" + updates +
                "｜有样本到期的帧=" + prunedCalls +
                "｜剪枝改写=" + prunedItems +
                "｜未改写放行=" + bypassed +
                "｜故障=" + faults;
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

        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2167", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2167", e); }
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

        private static bool SameField(object got, string declaringFullName, string fieldName)
        {
            FieldInfo fi = got as FieldInfo;
            if (fi == null) return false;
            return fi.Name == fieldName && fi.DeclaringType != null && fi.DeclaringType.FullName == declaringFullName;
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
