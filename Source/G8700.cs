using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // G8700 · Verse.AI.GenAI::EnemyIsNear —— 把最廉价的距离判据提到最贵的谓词链之前
    
    // 合同：G8700.D63.enemyisnear-distance-prefilter.v1
    //
    
    //   "EnemyIsNear 语义是判断半径内是否有敌人，但实现对 GetPotentialTargetsFor 返回的敌方全集逐个执行
    //    ThreatDisabled+Fogged+（可选）GenSight.LineOfSightToThing 再做距离过滤——**距离这个最廉价的判据
    //    被放在最贵的一批谓词之后**"
    //   "受惊动物群/逃跑人群规模大时，逃跑类 think 的每次评估都触发全集扫描+**逐目标射线**"
    //   "G07 补充：每次都是 O(敌对目标数) 加每目标至多一条视线射线"
    //
    // ── 二、1.7 真 IL 实读（宿主 Assembly-CSharp.dll sha16=11d7c9faf52be229 / 15,648,256 B） ──
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 距离判据确实是循环体的**最后**一道；绝大多数候选（半径外）会先白付
    //     「ThreatDisabled 十余分支链 + Fogged + 一整条 LOS 射线」。
    //
    // ── 三、纯度证明（重排前置条件：被跳过的谓词必须无副作用） ────────────────────────
    
    
    
    
    
    
    //                                              x/z 字段写（DDA 走格器的本地副本），非共享状态
    
    //   ⇒ 循环体里被新顺序跳过的判定**全部无副作用** ⇒ 纯合取的重排不改变返回值。
    //
    // ── 四、改写方式（为什么是「插入」而不是「搬移」） ──────────────────────────────
    
    
    
    //   之所以用「插入」而不是「搬移」：
    //     ① 搬移要改「近战排除分支 → 距离块」那条跳转的落点，需要新增 Label（Label 必须是 Harmony 自己分配的，
    //        new Label() 两次 default 构造会相等 ⇒ 多分支塌成同一落点 ⇒ 栈下溢，见 G1483/G1568 教训）；
    //     ② 插入是**纯追加**：原方法的每一条跳转距离都保持不变（插入点之后的指令整体后移 30 字节，
    
    //        两者本就是长分支（5 字节），不溢出）。
    
    //     插入点到 continue 落点约 170 字节 > 短分支 ±127 上限 ⇒ 短形式会发射失败。
    //
    // ── 五、行为等价面（逐条写明，不得含糊） ───────────────────────────────────────
    //   · 半径外候选：原版 = 付 ThreatDisabled 链 + Fogged(+LOS) 后 continue；新版 = 付 1 次距离判定后 continue。
    //     由于三条谓词已证无副作用 ⇒ **返回值逐字相同**，只是不再白付那三段。
    //   · 半径内候选：新版先付距离判定（结果与原版末尾那次相同），再照原序付 ThreatDisabled/Fogged/LOS，
    //     原末尾那次距离判定仍原样保留 ⇒ 判定次数多一次（廉价），结果相同。
    
    
    //   · 残留差异面：**求值次数**变了（LOS 射线与 ThreatDisabled 链的调用次数减少），返回值不变；
    //     若第三方 mod 靠「统计 EnemyIsNear 的 LOS 调用次数」做行为，那属于外部观测面，本模块不承诺。
    //
    // ── 六、覆盖度 ──────────────────────────────────────────────────────────────
    
    //   GridsUtility::Fogged / GenSight::LineOfSightToThing / HealthAIUtility::CanRescueNow。
    //   本模块消掉的是「**距离判据排在最贵谓词之后**」这一段（逐目标 ThreatDisabled 链 + Fogged + LOS 射线）。
    //   **未**消掉的：「对 GetPotentialTargetsFor 返回的共享静态列表做全量遍历」这一段本体
    //   （成本描述里的「全集扫描」「O(敌对目标数)」仍逐字成立）——
    //   该段要消必须把共享静态列表换成按距离分桶的索引，那是缓存面的结构改造，不在本模块范围内。
    //   ⇒ 只消一部分 ⇒ 不记已修复：**整体优化仍属部分覆盖**，本模块照建并保留，
    //     待后续把「全集遍历」也消掉（或另立维度）再一并收口。
    //
    // ── 七、安全阀 / 降级门 ────────────────────────────────────────────────────────
    //   · 加载期 Validate()：纯静态形态锚（不引用运行时 State、不加 Gate）。锚点共 9 条判据，
    //     全部由**同一个 Analyze() 函数**产出（Validate 与 Transpiler 同源，杜绝「Validate 绿但转译器恒等」）。
    //     任一条不成立 ⇒ Validate 返回非 null ⇒ 框架 Block 自己 ⇒ 永不安装。
    //   · **负对照**：同一 Analyze() 必须在 3 参重载 GenAI::EnemyIsNear(Pawn,float32,bool) 上**失败**
    //     （该重载体内无 ThreatDisabled 调用）⇒ 证明判据能失败、不是恒真。
    
    //   · 运行时降级门：Targets() 交 Harmony 的 Target ⇒ Core 把 Targets 并入 s.Dependencies
    //     （Core.cs Initialize：s.Dependencies = s.Targets ∪ Watches）⇒ Core 的 BeforeWrapper →
    //     InspectEffects → Passive()/ObservationPostfix() 形状判定对该补丁目标生效：
    //     **任何第三方对该补丁目标挂非被动/非观测型补丁 ⇒ 本模块被判「依赖合同变化」而 Block（降级）**。
    //   · 本机制是纯 IL 改写、没有运行期组件，故运行期门采用「转译期 fail-closed + 依赖合同降级」两段，
    //     与本工程既有同型模块 G20（CanReserve 重复扫描消冗）逐字同形。
    //
    // ── 八、manifest 登记（由主流程统一接线；本文件只登记不自行改 ModuleProbe.cs） ──────────
    //   new ManifestRow("G8700", typeof(G8700), nameof(G8700.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8700.Bind"),
    //   —— 追加到 ModuleProbe.Manifest[] 末尾，并把 ManifestRows 常量由 500 同步 +1（=501）。
    
    
    
    
    
    
    //   降级=转译期形状不符 ⇒ 原样放行（成本复现）；第三方对该补丁目标挂非被动补丁 ⇒ 依赖合同变化 ⇒ Block
    //
    // ⚠ 本文件不含任何「预计提升 X%」式数字；收益是「半径外候选不再白付 ThreatDisabled 链 + LOS 射线」。
    [LeanModule("G8700", "GenAI.EnemyIsNear 距离判据前置（廉价的 InHorDistOf 提到 ThreatDisabled/迷雾/视线之前）", 2, HostGen.V17), HarmonyPatch]
    public static class G8700
    {
        public static ModuleState State;
        public const string ContractId = "G8700.D63.enemyisnear-distance-prefilter.v1";
        public const string ContractDescription =
            "本模块消除的目标成本中的「距离判据排在最贵谓词之后」这一段\n" +
            "Verse.AI.GenAI::EnemyIsNear(Pawn,float32,Thing&,bool,bool) 的循环体把最廉价的距离判定\n" +
            "（Thing::get_Position + InHorDistOf）放在**最后**一道，而 ThreatDisabled 十余分支谓词链、\n" +
            "目标 Fogged 判定、GenSight::LineOfSightToThing 射线都在它之前 ⇒ 半径外的候选白付这三段。\n" +
            "1.7 IL 实读（循环体 61 条指令）：距离块才是循环体末尾，ThreatDisabled、\n" +
            "Fogged、LOS 射线全部排在距离判定之前。\n" +
            "纯度前提已逐条实证：Pawn/Building_Turret/Hive 三实现的 ThreatDisabled 与 GenSight 的\n" +
            "LineOfSightToThing/LineOfSight/Fogged 的 IL 共享写点均为 0（LineOfSight 的 2 处是本地 Vector3\n" +
            "结构体的 x/z 写，非共享状态）⇒ 被跳过的谓词无副作用，重排不改变返回值。\n" +
            "改什么：在循环体首部插入一份宿主自己的距离块（9 条原指令逐字复用，含同一 local 槽与同一 call，\n" +
            "浮点语义与原版逐位相同）+ 一条长 brfalse 跳回 continue。纯追加 ⇒ 原方法每条跳转距离不变\n" +
            "（跨插入点的两条长跳转距离各 +30，本就是长分支，不溢出）。\n" +
            "行为面：返回值逐字相同（out 参数只在命中分支写，本模块不碰）；半径内候选多一次廉价距离判定；\n" +
            "半径外候选不再白付 ThreatDisabled 链/Fogged/LOS 射线。\n" +
            "覆盖度：本项点名 5 个方法，本模块消掉其中「次序倒置」这一段；\n" +
            "**未**消掉 GetPotentialTargetsFor 共享静态列表的「全量遍历」本体（O(敌对目标数) 仍成立）\n" +
            "⇒ 属部分覆盖 ⇒ 不记已修复，本模块照建并保留。";

        private static MethodBase mTarget;
        private static MethodBase mControl;
        private static long validations, rewrites, skipped, faults;
        // ★ RimLean 诊断打点（纯 Transpiler 型）：只有安装期 Transpiler、无 helper 每调用点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────────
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
            if (mTarget != null) return;
            try
            {
                mTarget = AccessTools.Method(typeof(GenAI), "EnemyIsNear",
                    new[] { typeof(Pawn), typeof(float), typeof(Thing).MakeByRefType(), typeof(bool), typeof(bool) });
                // 负对照：3 参重载（薄封装），其体内无 ThreatDisabled ⇒ Analyze 必须失败。
                mControl = AccessTools.Method(typeof(GenAI), "EnemyIsNear",
                    new[] { typeof(Pawn), typeof(float), typeof(bool) });
            }
            catch (Exception) { mTarget = null; }
        }

        // ── Validate：纯静态形态锚（不引用 State、不加 Gate） ─────────────────────────
        public static string Validate()
        {
            validations++;
            if (Gate.ContractPolicyVersion < 4) return "G8700要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8700仅在宿主代际 1.7 上验证过，当前=" + Gate.HostGenerationName;
            Resolve();
            if (mTarget == null) return "G8700原Verse.AI.GenAI.EnemyIsNear(Pawn,float,Thing&,bool,bool)签名缺失";
            if (mControl == null) return "G8700负对照目标 GenAI.EnemyIsNear(Pawn,float,bool)缺失";

            List<CodeInstruction> body = ReadInstructions(mTarget);
            if (body == null) return "G8700原EnemyIsNear 指令表不可读（Harmony 3 取原指令失败）";
            Shape s;
            string why;
            if (!Analyze(body, out s, out why)) return "G8700锚点失败：" + why;

            // ★ 负对照：同一 Analyze 必须在对照方法上失败（证明判据能失败，不是恒真）。
            List<CodeInstruction> cbody = ReadInstructions(mControl);
            Shape cs;
            string cwhy;
            if (cbody == null) return "G8700负对照目标指令表不可读";
            if (Analyze(cbody, out cs, out cwhy))
                return "G8700负对照失败：3 参重载 GenAI.EnemyIsNear 竟然通过了同一套锚点判据（判据空转）";
            return null;
        }

        // ── Transpiler：纯插入式改写（失败即原样放行） ───────────────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            List<CodeInstruction> body = IL.Copy(__instructions);
            Shape s;
            string why;
            if (!Analyze(body, out s, out why))
            {
                skipped++;
                if (State != null) Gate.Block(State, "G8700转译期锚点失败：" + why);
                foreach (CodeInstruction c in body) yield return c;
                yield break;
            }

            
            List<CodeInstruction> ins = new List<CodeInstruction>();
            for (int i = 0; i < Shape.DistCount; i++)
            {
                CodeInstruction src = body[s.DistStart + i];
                ins.Add(new CodeInstruction(src.opcode, src.operand));
            }
            
            ins.Add(new CodeInstruction(OpCodes.Brfalse, s.Continue));

            List<CodeInstruction> outp = new List<CodeInstruction>(body.Count + ins.Count);
            for (int i = 0; i < body.Count; i++)
            {
                if (i == s.InsertAt) outp.AddRange(ins);
                outp.Add(body[i]);
            }
            if (s.InsertAt >= body.Count) outp.AddRange(ins);
            rewrites++;
            foreach (CodeInstruction c in outp) yield return c;
        }

        public static void Clear() { validations = rewrites = skipped = faults = 0; }

        public static string Stats()
        {
            return "validations=" + validations + " rewrites=" + rewrites +
                   " skipped=" + skipped + " faults=" + faults;
        }

        public static string Diagnostics()
        {
            return "G8700 EnemyIsNear 距离判据前置｜" + Stats();
        }

        public static string Report()
        {
            return "G8700 纯转译(无每调用点)｜校验=" + validations + "｜改写成功=" + rewrites + "｜未改写放行=" + skipped + "｜转译故障=" + faults;
        }

        // ── 锚点分析（Validate 与 Transpiler **同源**：两者都只认这一个函数的产出） ───────
        private sealed class Shape
        {
            public const int DistCount = 9;
            public int InsertAt;      
            public int DistStart;      // 距离块起点（9 条）
            public Label Continue;     
        }

        private static bool Analyze(List<CodeInstruction> il, out Shape shape, out string why)
        {
            shape = null; why = null;
            if (il == null) { why = "指令表为空"; return false; }

            
            int iThreat = -1, nThreat = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "ThreatDisabled") continue;
                nThreat++; iThreat = i;
            }
            if (nThreat != 1) { why = "EnemyIsNear 内 ThreatDisabled 调用数=" + nThreat + "，要求1"; return false; }

            
            if (iThreat + 1 >= il.Count) { why = "ThreatDisabled 之后没有下一条指令"; return false; }
            CodeInstruction br = il[iThreat + 1];
            if (br.opcode != OpCodes.Brtrue) { why = "ThreatDisabled 之后不是长 brtrue（continue 标签锚点失效）"; return false; }
            // ⚠ System.Reflection.Emit.Label 是**结构体** ⇒ 不能用 `as Label`（编译期 CS0039/CS0077）。
            //   这里用 is 模式判定后再拆箱取出；Harmony 把分支落点以「装箱的 Label」放在 operand 里。
            if (!(br.operand is Label)) { why = "长 brtrue 的操作数不是 Label（Harmony 形态不符）"; return false; }
            Label cont = (Label)br.operand;

            // ③ InHorDistOf（call）必须恰好 1 处。
            int iDist = -1, nDist = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "InHorDistOf") continue;
                nDist++; iDist = i;
            }
            if (nDist != 1) { why = "EnemyIsNear 内 InHorDistOf 调用数=" + nDist + "，要求1"; return false; }

            // ④ 距离块 9 条的形状必须逐条吻合（不吻合 ⇒ 宿主形状已变 ⇒ 弃装）。
            if (iDist - Shape.DistCount + 1 < 0) { why = "InHorDistOf 之前不足 9 条指令，距离块形状不成立"; return false; }
            int d0 = iDist - Shape.DistCount + 1;
            if (il[d0].opcode != OpCodes.Ldarg_0) { why = "距离块第1条不是 ldarg.0（pawn）"; return false; }
            if (!IsGetPosition(il[d0 + 1])) { why = "距离块第2条不是 Thing::get_Position"; return false; }
            if (!IsStoreLocal(il[d0 + 2])) { why = "距离块第3条不是 stloc（pawn 位置落槽）"; return false; }
            if (!IsAddrLocal(il[d0 + 3])) { why = "距离块第4条不是 ldloca（距离判据的 this）"; return false; }
            if (!IsLdloc3(il[d0 + 4])) { why = "距离块第5条不是 ldloc.3（当前候选）"; return false; }
            if (il[d0 + 5].opcode != OpCodes.Castclass) { why = "距离块第6条不是 castclass"; return false; }
            Type ct = il[d0 + 5].operand as Type;
            if (ct == null || ct.FullName != "Verse.Thing") { why = "距离块第6条不是 castclass Verse.Thing"; return false; }
            if (!IsGetPosition(il[d0 + 6])) { why = "距离块第7条不是 Thing::get_Position（目标位置）"; return false; }
            if (il[d0 + 7].opcode != OpCodes.Ldarg_1) { why = "距离块第8条不是 ldarg.1（半径）"; return false; }
            if (il[d0 + 8].opcode != OpCodes.Call) { why = "距离块第9条不是 call InHorDistOf"; return false; }

            
            
            
            
            
            //       Validate 恒 BLOCK、真加载报 WILL-NOT-INSTALL。）
            int iIns = iThreat - 2;
            if (iIns < 3) { why = "ThreatDisabled 之前没有足够指令（循环头形状不成立）"; return false; }
            if (!IsLdloc3(il[iIns])) { why = "ThreatDisabled 前一条不是 ldloc.3（当前候选）"; return false; }
            if (!IsStoreLocal(il[iIns - 1])) { why = "ldloc.3 之前不是 stloc.3（循环头未把候选落槽）"; return false; }
            if (il[iIns - 2].opcode != OpCodes.Callvirt) { why = "循环头 stloc 之前不是 callvirt get_Item"; return false; }

            shape = new Shape();
            shape.InsertAt = iIns;
            shape.DistStart = d0;
            shape.Continue = cont;
            return true;
        }

        private static bool IsGetPosition(CodeInstruction c)
        {
            if (c.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = c.operand as MethodBase;
            return mb != null && mb.Name == "get_Position";
        }
        private static bool IsStoreLocal(CodeInstruction c)
        {
            
            
            return c.opcode == OpCodes.Stloc || c.opcode == OpCodes.Stloc_S ||
                   c.opcode == OpCodes.Stloc_0 || c.opcode == OpCodes.Stloc_1 ||
                   c.opcode == OpCodes.Stloc_2 || c.opcode == OpCodes.Stloc_3;
        }
        private static bool IsAddrLocal(CodeInstruction c)
        {
            return c.opcode == OpCodes.Ldloca || c.opcode == OpCodes.Ldloca_S;
        }
        private static bool IsLdloc3(CodeInstruction c)
        {
            if (c.opcode == OpCodes.Ldloc_3) return true;
            if (c.opcode != OpCodes.Ldloc && c.opcode != OpCodes.Ldloc_S) return false;
            int v = c.operand as int? ?? -1;
            return v == 3;
        }

        // ── Harmony 3：没有 AccessTools.GetInstructions，取原指令走 PatchProcessor ─────
        private static List<CodeInstruction> ReadInstructions(MethodBase m)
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
                DynamicMethod dm = new DynamicMethod("g8700_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { faults++; return null; }
        }
    }
}
