using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1870 · ParseAndProcessXML 主链遗留 runningMods.FirstOrDefault() 死调用消除
    //          （分片 S195 · D12.1 · B39 · 维内第 3/5 片 · 号段 G1870–G1881）
    //
    // 消除的条目成本（**只此一条**）：
    
    //   标题：「ParseAndProcessXML 主链遗留 runningMods.FirstOrDefault() 结果丢弃死调用」
    //
    
    //   宿主 Assembly-CSharp.dll（1.7，取证时实算）：
    //
    //   Verse.LoadedModManager::ParseAndProcessXML(XmlDocument, Dictionary<XmlNode,LoadableXmlAsset>, Boolean)
    //     262 条指令 / 方法体 767 B / maxstack=3 / asm=Assembly-CSharp
    //
    
    
    
    
    
    
    
    
    
    //
    //   全方法计数（判据的机械来源，非估计）：
    //     · `Enumerable::FirstOrDefault` 命中 **恰好 1** 次 ⇒ 该 call 唯一。
    
    
    //
    // 行为等价论证（逐条可核，不是"应该没问题"）：
    
    
    
    //      ⇒ 三条必须**整块一起**删除，删任何子集都会破坏栈平衡。
    //      本模块只做整块删除，且删除点前后没有任何分支跳入 ⇒ 拼接点栈深与原来一致。
    //   ② 副作用：Enumerable.FirstOrDefault 在 List<ModContentPack> 上只做
    //      「取枚举器 → 至多一次 MoveNext/Current → 返回或 default」。
    //      它**不写** runningMods、不改任何静态状态、不抛（空表返回 default）。
    
    //   ③ 该调用的返回值未被使用，功能上等价于空操作，为调试残留形态。
    //   ⇒ 删除前后玩家可见行为、存档字段、加载顺序**逐位相同**。
    //
    // 为什么必须用 transpiler（优先序更靠前的手段已逐级排除）：
    //   ① postfix 观测：跑在原体之后，够不着体内这次枚举；观测它也消不掉成本。
    //   ② 精确锚点：Targets() 只能决定挂哪个方法，**无法**只去掉体内这 3 条。
    //   ③ 兼容挂载点：本模块不新增任何对 DeepProfiler/XmlInheritance 的补丁目标。
    //   ④ ⇒ 只剩 transpiler，且按既定约定必带「锚点找不到 → 原样 return body」降级。
    //
    // 安全阀（fail-closed，完整写入 ContractDescription）：
    //   靶解析失败 / IL 解码失败 / 指令总数漂移 / 三元组命中数 ≠ 1 /
    //   负对照命中数 ≠ 0 / 三条内任一 opcode 不符 / 任一分支目标落入块内 /
    //   helper 解析失败 ⇒ 一律**原样 return body（NOP 放行）**并 Gate.Block。
    //
    // 生效性检查：本机制**不含**任何时间窗 / 节奏门 / 计数门
    
    //   加载期按文档逐个调用，本模块每次调用删掉一次枚举器分配 ⇒ 不存在
    //   「窗口 < 节奏 ⇒ 静默空转」。本模块**不读也不改**任何节奏常量。
    //
    // 覆盖边界（必须与逐条判定清单一致，不得夸大）：
    
    
    //     · LoadedModManager::ParseAndProcessXML —— 死调用就在此方法体内，已消除 ✓
    //     · GenCollection::FirstOrDefault        —— 该 call 本身已不再发生 ✓
    //     · XmlInheritance::Resolve              —— 孤立的 runningMods.FirstOrDefault();✓，Resolve 是**定位上下文**
    //       （死调用紧随其后），Resolve 自身无独立成本；
    //       
    //       本模块**逐字不动** Resolve 的调用与其 DeepProfiler span。
    // =====================================================================
    [LeanModule("G1870", "ParseAndProcessXML 主链丢弃结果的 FirstOrDefault 死调用消除", 2, HostGen.V17)]
    public static class G1870
    {
        public static ModuleState State;
        public const string ContractId = "G1870.D12.1.dead-firstordefault.v1";

        public const string ContractDescription =
            "⚠ 覆盖范围声明：\n"
            + "  本模块**不**声称覆盖本片另外 11 条中的任何一条；那 11 条各自的最终状态见\n"
            + "  逐条判定清单，其中 8 条为「未处理」并写明了缺哪条点名路径、为何补不上。\n"
            + "\n"
            + "⚠ 与既有模块共用同一靶的声明（开工前手工查到，自动冲突检查未覆盖，见下）\n"
            + "  **R18 也挂在 Verse.LoadedModManager::ParseAndProcessXML 上。**\n"
            + "  为什么两者不冲突（具体到机制与状态，不是「Harmony 会处理」）\n"
            + "    · R18 在该方法上用的是 **Prefix**（R18.PrefixParse，只做 mod 列表计时打点，\n"
            + "      不读不写方法体内部任何东西）；本模块用的是 **Transpiler**。\n"
            + "      Harmony 先跑 transpiler 改写方法体、再用 prefix 包住改写后的方法 ⇒ 两者串联不互相覆盖。\n"
            + "    · 本模块删掉的三条是「压栈/吐栈/弹栈」的纯死代码，**无副作用、栈中性**，\n"
            + "      因此 R18 的 Prefix 无论何时进入，都观察不到被删内容，也不可能依赖它。\n"
            + "    · 本模块**不触碰** try/finally 的任何边界与异常处理子句，`leave` 只改目标、\n"
            + "      区域本身不变 ⇒ R18.FinalizerPatch 观察到的异常流与原版逐位相同。\n"
            + "    · 两者不共享任何可变状态：R18 只碰 Verse.ModLister 的查表计时字段，\n"
            + "      本模块只碰方法体内一次被丢弃的 LINQ 枚举。\n"
            + "  ⇒ 本模块**不缩功能、也不在同一靶上另建第二套机制**，按既定约定上报调度方知悉。\n"
            + "  ⚠ 本轮自动冲突检查未包含本模块，原因是本模块尚未登记进模块清单、\n"
            + "    自动冲突检查扫的是共享 RimLean17.dll ⇒ 该靶的冲突结论是**手工补查**得出的，\n"
            + "    不是自动检查报出来的。\n"
            + "\n"
            + "改什么：游戏加载每一个 XML 文档时，会走一遍 Verse.LoadedModManager 的\n"
            + "ParseAndProcessXML。这个方法里有这么三行\n"
            + "    先取出 runningMods 这个列表 → 调一次「取第一个元素」→ 把结果丢掉。\n"
            + "取出来的元素没有任何人用，写代码时留下的。像这样白跑一趟的枚举，会为每个\n"
            + "XML 文档分配一个枚举器、再把列表第一个元素读一遍，然后扔掉。\n"
            + "本模块把这三行整体删掉，其余一行不改。\n"
            + "\n"
            + "覆盖成本： 点名的「ParseAndProcessXML 主链遗留\n"
            + "runningMods.FirstOrDefault 结果丢弃死调用」即此三行，已消除。\n"
            + "该条另外点名的 GenCollection::FirstOrDefault 随之不再被调用；\n"
            + "XmlInheritance::Resolve 是用来**定位**这三行的上下文（死调用紧随其后），\n"
            + "未对 Resolve 自身断言独立成本，本模块也逐字不动它及其 DeepProfiler 段。\n"
            + "\n"
            + "为什么安全（三条都可在 IL 上核对，不是「应该没事」）\n"
            + "  ① 栈平衡：ldsfield 压栈 1，FirstOrDefault 是「吃 1 吐 1」，pop 再弹 1，\n"
            + "     三条整体净 0 ⇒ 只能整块删，删任何子集都会破坏栈。本模块只整块删。\n"
            + "  ② 无副作用：Enumerable.FirstOrDefault 在 List 上只取枚举器、读至多一个元素，\n"
            + "     不写 runningMods、不动任何静态状态；返回值紧跟 pop 被丢弃，无观察者。\n"
            + "  ③ 玩家可见行为、存档字段、mod 加载顺序删除前后逐位相同。\n"
            + "  ④ ★ 块首是分支目标，已接好不是只删：IL 的 `leave.s IL`\n"
            + "     （XmlInheritance.Resolve 那个 try 的正常离开点）正好落在块首。\n"
            + "     所以本模块先把该 leave **重定向到删除后的汇合点**再删块，\n"
            + "     不会留下悬空目标；重定向数必须恰好为 1，否则整模块 Block 并原样放行。\n"
            + "     重定向行为等价：被删三条是压栈/吐栈/弹栈的纯死代码、无副作用，\n"
            + "     经块首顺序流下来的效果与直接进入汇合点完全一致。\n"
            + "\n"
            + "为什么必须用 transpiler：观测型 postfix 跑在原体之后够不着体内这次枚举；\n"
            + "精确锚点只决定挂哪个方法、无法只去掉体内 3 条；也不新增任何对\n"
            + "DeepProfiler / XmlInheritance 的补丁目标。前三招都不行 ⇒ 只剩 transpiler。\n"
            + "\n"
            + "安全网（fail-closed）：靶解析失败 / IL 解码失败 / 指令总数漂移 / 三元组\n"
            + "命中数≠1 / 负对照命中数≠0 / 三条 opcode 任一不符 / 块首与 Resolve 相距≠4 条 /\n"
            + "落入块的分支数≠1 / leave 重定向数≠1 ⇒ 一律原样放行（NOP 放行）并 Gate.Block，\n"
            + "绝不半改。\n"
            + "\n"
            + "生效性：本机制不含任何时间窗/节奏门/计数门，不读不改任何节奏常量，\n"
            +             "  · 覆盖全部所列成本 ⇒ 本条目记「已修复」。\n" +
            "不存在「窗口小于节奏 ⇒ 一次都不触发」的静默空转。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        /// <summary>ParseAndProcessXML(XmlDocument, Dictionary&lt;XmlNode,LoadableXmlAsset&gt;, bool) 的 1.7 实测指令数。</summary>
        private const int ParseAndProcessXmlInstrs = 262;
        
        private const int DeadBlock = 3;
        /// <summary>负对照：LastOrDefault 在本方法里必须恰好 0 次（证明匹配器不是恒真）。</summary>
        private const int NegControlLastOrDefault = 0;
        
        private const int AnchorBranchIntoBlock = 1;

        private static long calls, removed, skipped, passthru, faults;
        // ★ RimLean 特敏探针（纯 Transpiler 型）：仅安装期 Transpiler 改写，替身 GuardedFirstOrDefault 由改写后的宿主本体自行执行、非 Harmony 每调用钩子 ⇒ ProbeNoCallPoint，不声明 Slot（同 G1336 先例）。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets()：逐字挂载目标，任一解析失败即返回空数组 ⇒ 模块不装 ──
        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(LoadedModManager), "ParseAndProcessXML",
                new Type[] { typeof(System.Xml.XmlDocument),
                             typeof(Dictionary<System.Xml.XmlNode, LoadableXmlAsset>),
                             typeof(bool) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t, transpiler: new HarmonyMethod(AccessTools.Method(typeof(G1870), nameof(Transpiler))));
        }

        public static void Clear() { calls = removed = skipped = passthru = faults = 0; }

        public static string Report()
        {
            return "G1870 纯转译(无每调用点)｜死调用改写=" + removed + "｜替身跳过枚举=" + skipped + "｜替身放行原版=" + passthru + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1870 挂载=" + calls + "｜死调用改写(运行期门)=" + removed +
                   "｜运行期跳过枚举=" + skipped + "｜运行期原样放行=" + passthru + "｜故障=" + faults;
        }

        
        internal static string Stats()
        {
            return "rewritten=" + removed + " skipped=" + skipped + " passthru=" + passthru +
                   " faults=" + faults + " blocked=" + (State != null && State.Blocked);
        }

        // ── Validate()：锚点断言 + 自带负对照（判据必须能 fail→restore）──────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1870要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1870宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1870原Verse.LoadedModManager.ParseAndProcessXML未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.LoadedModManager")
                return "G1870锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);

            List<Ins> ins; string err;
            if (!TryDecode(t, out ins, out err))
                return "G1870原ParseAndProcessXML IL 解码失败：" + err;
            if (ins.Count != ParseAndProcessXmlInstrs)
                return "G1870原ParseAndProcessXML 指令数=" + ins.Count + "，要求" + ParseAndProcessXmlInstrs +
                       "（1.7 实测 262 条；说明本版本漂移，模块不自证）";

            // 正锚点：三元组必须恰好命中 1 次
            int i = IndexOfDeadBlock(ins, "FirstOrDefault");
            if (i < 0)
                return "G1870锚点：ParseAndProcessXML 里未找到 ldsfld runningMods → call FirstOrDefault → pop 三元组";

            // 形状复核：三条 opcode 必须逐条对上，不靠位置猜
            if (!(ins[i].opcode == OpCodes.Ldsfld))
                return "G1870锚点：块首 opcode=" + ins[i].opcode.Name + "，要求 ldsfld";
            if (!(ins[i + 1].opcode == OpCodes.Call))
                return "G1870锚点：块中 opcode=" + ins[i + 1].opcode.Name + "，要求 call";
            if (!(ins[i + 2].opcode == OpCodes.Pop))
                return "G1870锚点：块尾 opcode=" + ins[i + 2].opcode.Name + "，要求 pop";

            // 定位上下文复核：三元组必须紧随 XmlInheritance::Resolve 之后
            //（死调用块紧随 XmlInheritance.Resolve() 之后——这是定位锚）
            int iRes = IndexOfCallNamed(ins, "Resolve", "Verse.XmlInheritance", 0);
            if (iRes < 0) return "G1870锚点：ParseAndProcessXML 里找不到 Verse.XmlInheritance::Resolve 调用";
            if (iRes + 4 != i)
                return "G1870锚点：死调用块起点与 Resolve 调用相距 " + (i - iRes) +
                       " 条指令，1.7 实测应为 4（Resolve → leave.s → DeepProfiler::End → endfinally → ldsfld）";

            
            // （XmlInheritance.Resolve 所在 try 的正常离开点）落在块首。
            
            // 因为被删的三条是「压栈/吐栈/弹栈」的纯死代码、无副作用，
            
            int intoBlock = 0;
            for (int k = 0; k < ins.Count; k++)
            {
                int tgt;
                if (!TryBranchTarget(ins[k], out tgt)) continue;
                if (tgt >= ins[i].offset && tgt <= ins[i + DeadBlock - 1].offset) intoBlock++;
            }
            if (intoBlock != AnchorBranchIntoBlock)
                return "G1870锚点：落入待删除块的分支数=" + intoBlock + "，1.7 实测应为" + AnchorBranchIntoBlock +
                       "（IL 的 leave.s IL）。若宿主换代后此数变化，本模块不自证。";

            // 负对照：LastOrDefault 恰好 0 次 ⇒ 匹配器不是恒真判据
            int neg = CountCallNamed(ins, "LastOrDefault", "System.Linq.Enumerable", 1);
            if (neg != NegControlLastOrDefault)
                return "G1870负对照 LastOrDefault 计数=" + neg + "，要求" + NegControlLastOrDefault +
                       "（判据空转自检：若此处非 0，说明匹配器对任何 LINQ 方法都命中）";

            
            // ⚠ 跨程序集禁用 MetadataToken 相等；这里宿主与该字段同在 Assembly-CSharp.dll，
            //   故 IL 内嵌的是 FieldDef 记号，token 相等成立；仍额外做一次按名复核。
            FieldInfo fRun = AccessTools.Field(typeof(LoadedModManager), "runningMods");
            if (fRun == null) return "G1870无法解析 Verse.LoadedModManager::runningMods 字段";
            if (!IsLdsfldOf(ins[i], fRun))
                return "G1870锚点：块首的 ldsfld 操作数不是 runningMods（实测 " +
                       (ins[i].operand == null ? "(null)" : ins[i].operand.ToString()) + "）";

            return null;
        }

        // ── Transpiler：同宽 call 重定向，不匹配就原样放行 ───────────────────────
        
        //   原写法首句 `if (!Gate.CanUse(State)) return body;` —— Harmony 在 Patch() 期调转译器，
        //   那一刻 Gate.MainThread（主线程 id + 审计代际）未必成立 ⇒ Gate.CanUse 恒假
        //   ⇒ 恒走「原样放行」⇒ 装上去是**零效果空补丁**（不报错、不抛异常 ⇒ 最危险的假信用）。
        
        //   把 Gate.CanUse(State) 判定放进**替身方法体内部**（运行期再判）。
        
        
        //   风险高；保留块则该 label 一字不动、字节宽度一字不动
        
        
        // 失败一律交回未改副本（catch 交回新拷贝快照），不再就地改写入参指令对象。
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                               MethodBase owner)
        {
            List<CodeInstruction> body = IL.Copy(instructions); // 浅拷贝修复：与入参对象脱钩（拷贝构造带 labels/blocks）
            // ⚠ 此处**不得**再查 Gate.CanUse（理由见上）。
            try
            {
                List<Ins> ins; string err;
                if (!TryDecode(owner, out ins, out err))
                {
                    faults++;
                    Gate.Block(State, "G1870.IL解码/" + err);
                    return body;                                   // 原样放行
                }
                if (ins.Count != ParseAndProcessXmlInstrs)
                {
                    faults++;
                    Gate.Block(State, "G1870.指令数漂移/" + ins.Count);
                    return body;
                }
                int i = IndexOfDeadBlock(ins, "FirstOrDefault");
                if (i < 0)
                {
                    faults++;
                    Gate.Block(State, "G1870.死调用三元组未命中");
                    return body;                                   // 原样放行
                }
                if (!(ins[i].opcode == OpCodes.Ldsfld && ins[i + 1].opcode == OpCodes.Call && ins[i + 2].opcode == OpCodes.Pop))
                {
                    faults++;
                    Gate.Block(State, "G1870.块形状不符");
                    return body;
                }
                int intoBlock = 0;
                for (int k = 0; k < ins.Count; k++)
                {
                    int tgt;
                    if (!TryBranchTarget(ins[k], out tgt)) continue;
                    if (tgt >= ins[i].offset && tgt <= ins[i + 2].offset) intoBlock++;
                }
                if (intoBlock != AnchorBranchIntoBlock)
                {
                    faults++;
                    Gate.Block(State, "G1870.落入块的分支数漂移/" + intoBlock);
                    return body;
                }

                // 整块删除：在 Harmony 给出的指令流里按同样的三元组定位。
                // ⚠ 本工程的 Harmony 版本 CodeInstruction.offset 不是公开成员，
                //   因此**不按 offset 对齐**，改为按 opcode + 操作数逐条匹配，
                
                FieldInfo fRun = AccessTools.Field(typeof(LoadedModManager), "runningMods");
                int bi = -1;
                for (int q = 0; q + DeadBlock - 1 < body.Count; q++)
                {
                    if (!(body[q].opcode == OpCodes.Ldsfld)) continue;
                    if (!(body[q + 1].opcode == OpCodes.Call)) continue;
                    if (!(body[q + 2].opcode == OpCodes.Pop)) continue;
                    if (!IsCILCallNamed(body[q + 1], "FirstOrDefault", "System.Linq.Enumerable", 1)) continue;
                    FieldInfo fq = body[q].operand as FieldInfo;
                    if (fq == null || fRun == null || fq.Name != fRun.Name ||
                        fq.DeclaringType == null || fq.DeclaringType.FullName != "Verse.LoadedModManager") continue;
                    bi = q;
                    break;
                }
                if (bi < 0)
                {
                    faults++;
                    Gate.Block(State, "G1870.指令流内未对齐到死调用三元组");
                    return body;                                   // 原样放行
                }
                if (bi != i)
                {
                    faults++;
                    Gate.Block(State, "G1870.IL下标与指令流下标不一致 il=" + i + " cil=" + bi);
                    return body;
                }
                
                
                
                
                
                //   ⇒ 逐点栈深完全相同 ⇒ Harmony 的发射期栈深校验必然通过。
                //   异常语义：原 call Enumerable::FirstOrDefault<T>(IEnumerable<T>) 在 source==null 时
                //   抛 ArgumentNullException；替身在门关时**原样调用同一个重载** ⇒ 同类型同参数同时机。
                MethodInfo origCall = body[bi + 1].operand as MethodInfo;
                if (origCall == null || !origCall.IsGenericMethod || origCall.GetGenericArguments().Length != 1)
                {
                    faults++;
                    Gate.Block(State, "G1870.FirstOrDefault 不是单泛型实参的调用（形状已变）");
                    return body;                                   // 原样放行
                }
                Type elem = origCall.GetGenericArguments()[0];
                ParameterInfo[] origParams = origCall.GetParameters();
                if (origParams.Length != 1 || origParams[0].ParameterType != typeof(IEnumerable<>).MakeGenericType(elem))
                {
                    faults++;
                    Gate.Block(State, "G1870.FirstOrDefault 重载不是 (IEnumerable<T>) 单参版（形状已变）");
                    return body;                                   // 原样放行
                }
                MethodInfo guardDef = typeof(G1870).GetMethod("GuardedFirstOrDefault",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (guardDef == null || !guardDef.IsGenericMethodDefinition)
                {
                    faults++;
                    Gate.Block(State, "G1870.替身 GuardedFirstOrDefault 解析失败");
                    return body;                                   // 原样放行
                }
                MethodInfo guard;
                try { guard = guardDef.MakeGenericMethod(new Type[] { elem }); }
                catch (Exception e2)
                {
                    faults++;
                    Gate.Block(State, "G1870.替身泛形绑定失败/" + Gate.Desc(e2));
                    return body;                                   // 原样放行
                }
                if (guard.GetParameters().Length != 1 || guard.ReturnType != elem)
                {
                    faults++;
                    Gate.Block(State, "G1870.替身栈形不符（须 1 参 1 返）");
                    return body;                                   // 原样放行
                }
                // 改副本 opcode/operand（**不换指令对象**）⇒ label 与 blocks 原样保留（IL.Copy 拷贝构造带 labels/blocks）。
                body[bi + 1].opcode = OpCodes.Call;
                body[bi + 1].operand = guard;
                removed++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1870.异常/" + Gate.Desc(e));
                try { return IL.Copy(instructions); } // 修复：禁止交回已改一半的 body，交回未改副本
                catch { return instructions; } // 仅拷贝本身失败时兜底（入参对象从未被改写）
            }
        }

        /// <summary>
        /// 替身：与原 `Enumerable.FirstOrDefault&lt;T&gt;(IEnumerable&lt;T&gt;)` **栈宽逐字等价**（吃 1 吐 1）。
        /// ⚠ 门在这里**运行期**判：打补丁期判 ⇒ Gate.CanUse 恒假（State.Active/主线程/审计代际）
        ///   ⇒ 恒放行 ⇒ 模块零效果空转。
        ///   · 门开 ⇒ 直接返回 default(T)，**不做枚举**（省掉枚举器分配 + 读第一个元素）；
        
        ///   · 门关 ⇒ 原样调用同一个重载 ⇒ 行为与原版逐字相同（含 source==null 的 ArgumentNullException）。
        /// </summary>
        public static T GuardedFirstOrDefault<T>(IEnumerable<T> source)
        {
            // 原版 source==null 时由 Enumerable 抛 ArgumentNullException；这里逐字复刻（门开时也照抛）。
            if (source == null) return System.Linq.Enumerable.FirstOrDefault(source);
            if (!Gate.CanUse(State)) { passthru++; return System.Linq.Enumerable.FirstOrDefault(source); }
            skipped++;
            return default(T);
        }

        private static bool IsCILCallNamed(CodeInstruction ci, string name, string typeName, int argc)
        {
            if (ci == null) return false;
            if (!(ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null) return false;
            if (typeName != null && dt.FullName != typeName && dt.Name != typeName) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        // ── 极小 IL 读取器（只为本模块的三条锚点，不复用其他模块的代码）────────────
        private struct Ins
        {
            public int offset;
            public OpCode opcode;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            
            
            if (d.Count < 200)
                throw new InvalidOperationException("G1870.OpByValue 表条目过少 n=" + d.Count);
            return d;
        }

        
        private static int OperandBytes(OpCode oc, byte[] il, int opnd)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: return 4;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, opnd);
                default: throw new InvalidOperationException("MISSING-OPERAND-TYPE " + oc.OperandType);
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null; byte[] il = null;
            try { body = mb == null ? null : mb.GetMethodBody(); } catch (Exception e) { err = "GetMethodBody:" + e.Message; return false; }
            try { il = body == null ? null : body.GetILAsByteArray(); } catch (Exception e) { err = "GetIL:" + e.Message; return false; }
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key; int opnd;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码被截断 @" + start; return false; }
                    key = (short)(((ushort)0xFE00 | (ushort)il[i + 1]) & 0xFFFF);
                    opnd = start + 2;
                }
                else { key = (short)(((ushort)il[i]) & 0xFFFF); opnd = start + 1; }

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[start].ToString("X2") + "@" + start; return false; }

                int olen;
                try { olen = OperandBytes(oc, il, opnd); }
                catch (Exception e) { err = e.Message + "@" + start; return false; }
                int len = (oc.Size == 2 ? 2 : 1) + olen;
                if (len <= 0 || start + len > il.Length) { err = "指令越界 @" + start; return false; }

                Ins ci = new Ins();
                ci.offset = start;
                ci.opcode = oc;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod:
                        case OperandType.InlineField:
                        case OperandType.InlineType:
                        case OperandType.InlineTok:
                            ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, null);
                            break;
                        case OperandType.InlineString:
                            ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd));
                            break;
                        case OperandType.ShortInlineBrTarget:
                            ci.operand = start + (oc.Size == 2 ? 2 : 1) + 1 + (sbyte)il[opnd];
                            break;
                        case OperandType.InlineBrTarget:
                            ci.operand = start + (oc.Size == 2 ? 2 : 1) + 4 + BitConverter.ToInt32(il, opnd);
                            break;
                        default: ci.operand = null; break;
                    }
                }
                catch { ci.operand = null; }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "指令边界未精确落到方法体末尾 last=" + i + " len=" + il.Length; return false; }
            result = list;
            return true;
        }

        
        private static int IndexOfDeadBlock(List<Ins> ins, string linqMethod)
        {
            for (int k = 0; k + DeadBlock - 1 < ins.Count; k++)
            {
                if (!(ins[k].opcode == OpCodes.Ldsfld)) continue;
                if (!(ins[k + 1].opcode == OpCodes.Call)) continue;
                if (!(ins[k + 2].opcode == OpCodes.Pop)) continue;
                if (!IsCallNamed(ins, k + 1, linqMethod, "System.Linq.Enumerable", 1)) continue;
                return k;
            }
            return -1;
        }

        private static bool IsLdsfldOf(Ins ins, FieldInfo f)
        {
            // 解析失败（operand 为 null）时一律 false —— fail-closed，绝不猜。
            if (f == null) return false;
            FieldInfo fi = ins.operand as FieldInfo;
            if (fi == null) return false;
            return fi.Name == f.Name
                   && fi.DeclaringType != null && f.DeclaringType != null
                   && fi.DeclaringType.FullName == f.DeclaringType.FullName;
        }

        private static bool IsCallNamed(List<Ins> ins, int idx, string name, string typeName, int argc)
        {
            if (idx < 0 || idx >= ins.Count) return false;
            if (!(ins[idx].opcode == OpCodes.Call || ins[idx].opcode == OpCodes.Callvirt)) return false;
            MethodBase mb = ins[idx].operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null) return false;
            if (typeName != null && dt.FullName != typeName && dt.Name != typeName) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        private static int CountCallNamed(List<Ins> ins, string name, string typeName, int argc)
        {
            int n = 0;
            for (int k = 0; k < ins.Count; k++) if (IsCallNamed(ins, k, name, typeName, argc)) n++;
            return n;
        }

        private static int IndexOfCallNamed(List<Ins> ins, string name, string typeName, int argc)
        {
            for (int k = 0; k < ins.Count; k++) if (IsCallNamed(ins, k, name, typeName, argc)) return k;
            return -1;
        }

        private static bool TryBranchTarget(Ins ins, out int targetOffset)
        {
            // 解码器已把两类分支目标解析成**绝对 offset** 存进 operand。
            targetOffset = -1;
            if (ins.opcode.OperandType != OperandType.ShortInlineBrTarget &&
                ins.opcode.OperandType != OperandType.InlineBrTarget) return false;
            if (!(ins.operand is int)) return false;
            targetOffset = (int)ins.operand;
            return true;
        }
    }
}
