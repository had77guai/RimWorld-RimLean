using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI.Group;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Lord.LordTick 每 tick 开头无条件执行的「世界名册一致性自检」——
    //   ticksInToil % 60 == 0 时遍历全部 ownedPawns，对每个 pawn 调 RimWorld.Planet.WorldPawns.GetSituation，
    //   命中 Free（枚举值 1）才以 Log.ErrorOnce 报一条「lord 占有自由世界 pawn」的错误日志。
    //   这条检查的**全部**产出就是那一条日志字符串；正常运行永不触发，却常驻生产热路径。
    //
    // 1.7 IL 实读（反汇编脚本 + 带常量渲染的内存走步器，两份指令数逐条相等：
    
    
    
    
    
    
    
    
    
    //   即整段自检可以整体摘掉，玩法推进一字不改。
    //
    // GetSituation 的 61 条指令（IL 实读，12 个出口全是常量返回）：
    
    //   普通地图 pawn（raider、 colonists 等非世界 pawn）在第 3 条指令就退出；
    //   pawn 确属世界名册才继续走 IsFactionLeader / IsKidnappedPawn / IsCaravanMember /
    //   IsReservedByQuestOrQuestBeingGenerated / IsBorrowedByAnyFaction /
    //   IsTravelingInTransportPodWorldObject / ForSaleBySettlement / teleporting 这条十余段判定链。
    //   ⇒ 本条点名的 IsKidnappedPawn、IsCaravanMember、IsReservedByQuestOrQuestBeingGenerated、
    
    //     它们的成本源头就是 LordTick 每 60 tick 把每个成员喂进 GetSituation。摘掉自检即整条链不再发生。
    //
    // 改什么：只在「ticksInToil % 60 == 0 且玩家没开开发模式」时跳过上面那一整段自检。
    // 开发模式（Verse.Prefs.DevMode，1.7 实测存在 get_DevMode）打开时**原样执行原版全段**，
    // 报错日志一字不少 —— 也就是说 mod 作者用来发现「lord 占有自由世界 pawn」的工具被完整保留。
    // 唯一被摘掉的是「非开发模式下重复执行同一段诊断」的这一次调用。
    //
    // R1（看路径不看方法名）：本条点名的 9 个方法里，成本实际发生在**同一条路径**上：
    //   Lord.LordTick -> (每 60 tick) -> WorldPawns.GetSituation -> {IsKidnappedPawn,
    //   CaravanUtility.IsCaravanMember, QuestUtility.IsReservedByQuestOrQuestBeingGenerated,
    //   QuestUtility.IsBorrowedByAnyFaction, PawnUtility.ForSaleBySettlement} -> 插值串 -> Log.ErrorOnce。
    //   本模块挂 Lord.LordTick 本身 = 挂在这条路径的**源头**，是 R1 意义上唯一的正确补丁靶。
    //   ⚠ Ionic.Zlib.InflateBlocks::Free() 是点名明细里的**误配**（"Free" 被解析到了 zlib 的 Free，
    
    //     该方法不在这条路径上、也与本条无关，不构成覆盖缺口，也不需要补丁。
    //
    // R2（逐路径所列成本）：本条点名 9 个方法，全部落在这**同一条**路径上：
    //   LordTick（源头，本模块补丁点）→ GetSituation → 上列五个判定 → ErrorOnce（串的终点）。
    //   逐条点名：LordTick✓ / GetSituation✓ / IsKidnappedPawn✓ / IsCaravanMember✓ /
    //   IsReservedByQuestOrQuestBeingGenerated✓ / IsBorrowedByAnyFaction✓ / ForSaleBySettlement✓ /
    //   Log::ErrorOnce✓ —— 八条随自检整段一并消失。
    //   第九个 Ionic.Zlib.InflateBlocks::Free() 是上述误配，不在本路径上（见 R1 注）。
    //   ⇒ 单路径全覆盖，无部分覆盖。
    //
    // R3（安全阀写进合同）：见 ContractDescription 末段，逐字写明「无退避上限」与 DevMode 例外。
    //
    // R4（生效性闸）：本模块的「窗口」不是时间窗口，而是玩家开关 —— 它与 1.7 的节奏常量**解耦**：
    
    //   不照抄原文）；本机制不看 tick 数、不数次数、不设冷却，故不存在
    //   「窗口 <= 节奏导致机制一次都没触发」的失效模式：只要 DevMode 为假，
    //   每一次命中 60 tick 周期的自检都会被跳过（100% 触发），不是靠窗口赌触发率。
    //   对照：1.7 实测的 pawn 重试节奏为 15 tick（Pawn::get_UpdateRateTicks 动物分支），
    //   与本机制无关——本模块根本不读该节奏。
    
    // 旧实现用 [HarmonyPrefix] 返回 false 来「跳过自检段」，但 Harmony 的 prefix 返回 false
    
    // CheckTransitionOnSignal / ticksInToil++ 一并跳过 ⇒ 每 60 tick 静默停掉 lord 全部行为推进，
    
    // 「进入自检 for 循环」的 br 处注入 DevMode 门——DevMode 开⇒跳回循环跑原版全段；
    // DevMode 关⇒改跳到玩法段标签，自检块整体不可达。不新建 Label，栈平衡，锚点不唯一即放行原版。
    [LeanModule("G210", "lord 世界名册一致性自检的诊断段摘除", 2, HostGen.V17), HarmonyPatch]
    public static class G210
    {
        public static ModuleState State;
        public const string ContractId = "G210.D2.6.lordtick-60tick-situation-diagnostic.v1";

        public const string ContractDescription =
            "本模块消除的成本（D2.6-G01-002）：lord 每 tick 无条件执行、每 60 tick 命中一次的\n" +
            "\"lord 是否占有了自由世界 pawn\"一致性自检——它遍历 lord 的全部成员、对每个成员跑一遍世界名册处境查询\n" +
            "(先问在不在世界名册里，再看是不是派系领袖、有没有被绑、在不在商队、有没有被任务预留、是否被借调、\n" +
            "是否在运输舱世界对象里、是否被定居点挂牌出售、是否正在传送)，全部为真都不成立时只为拼一条错误日志字符串。\n" +
            "1.7 IL 实读：Lord.LordTick 开头 ldfld ticksInToil / ldc.i4.s 60 / rem / brtrue，余数为 0 才进 ownedPawns\n" +
            "全表遍历；该整段自检与玩法推进（LordJobTick/LordToilTick/CheckTransitionOnSignal）\n" +
            "控制流上互不相干，可整段摘除。GetSituation 对非世界 pawn 在第 3 条指令就返回 None，普通 raider 极快退出。\n" +
            "改什么：只在 DevMode 关闭时跳过这一整段自检。DevMode 打开时一字不差跑原版全段，\n" +
            "mod 作者用来发现数据损坏的那条 ErrorOnce 日志被完整保留。\n" +
            "好处：省掉每 60 tick × 每个 lord × 每个成员的一次处境查询；大型袭击 lord 成员上百、世界名册基数数百时线性受益。\n" +
            "代价：新增开销仅为一次静态 bool 属性读取与一次取模比较（同一段本来就要取的模，顺序未变）。\n" +
            "安全阀\n" +
            "  · 退避上限：本格本模块无退避上限可写——本模块不做按次数/按时间的退避，\n" +
            "    它是一个**无状态**的二选一（DevMode 真=走原版，假=跳自检），没有\"累计放行次数\"可被耗尽。\n" +
            "  · 超时熔断：无需超时。判据是玩家开关本身，任何时刻改开关立即生效，不存在挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.AI.Group.Lord.LordTick 生效；其他触发 LordTick 的路径不受影响。\n" +
            "  · 上述任一锚点/字段/开关读不到，或出现任何异常 ⇒ 立即放行原版全段并自我 Block（fail-closed），成本复现。\n" +
            "  · DevMode 为真时本模块**完全不介入**，成本原样复现（这是刻意保留的 mod 作者诊断通道）。\n" +
            "R4 生效性闸：本机制不含时间窗口，与 1.7 节奏常量**解耦**。节奏常量实读为 60 tick\n" +
            "  (IL ldc.i4.s 60)；本模块不读 tick 数、不数次数、不设冷却，\n" +
            "  因此不存在\"窗口小于节奏导致机制一次都没触发\"的失效模式：DevMode 为假时每次命中 60 tick 周期的自检都被跳过。\n";

        // ---- 1.7 上本段自检的唯一把门常量：ticksInToil % 60 == 0 ----
        
        // 写成锚点断言而非硬编码分支：若 1.8 把它改成别的周期，命中数不符即自我 Block。
        private const int DiagnosticPeriod = 60;

        
        private static MethodBase Target;
        private static MethodBase MGetSituation;
        private static MethodBase MErrorOnce;
        private static MethodInfo DevModeGetter;

        private static long calls, hits, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：纯Transpiler（模板型二）：仅安装期改写LordTick注入Prefs.get_DevMode门，无自身运行时回调/替换方法⇒ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // 无参实例方法 LordTick()，1.7 上唯一同名候选。
            Target = AccessTools.Method(typeof(Lord), "LordTick", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不得依赖 Targets() 已跑过** ──────────────────
        // 真程序集自检脚本直接调 Validate()，此时 Targets() 尚未执行；
        // 上一代模块在这里栽过（Validate 依赖 Targets 先跑 ⇒ 永不安装），故逐项自带解析。
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G210要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G210宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // ★ 自行解析，不依赖 Targets()
            MethodBase self = AccessTools.Method(typeof(Lord), "LordTick", new Type[0]);
            if (self == null) return "G210原Verse.AI.Group.Lord.LordTick()缺失";

            MGetSituation = AccessTools.Method(typeof(RimWorld.Planet.WorldPawns), "GetSituation",
                new[] { typeof(Pawn) });
            if (MGetSituation == null) return "G210原WorldPawns.GetSituation(Pawn)签名缺失（自检段的被调方）";

            MErrorOnce = AccessTools.Method(typeof(Verse.Log), "ErrorOnce", new[] { typeof(string), typeof(int) });
            if (MErrorOnce == null) return "G210原Verse.Log.ErrorOnce(string,int32)签名缺失（自检段唯一产出）";

            
            // 只认这一个 —— 不用 Debug.isDebugBuild 之类的近似开关，避免「安全阀开着的那个模式」判错。
            DevModeGetter = AccessTools.PropertyGetter(typeof(Verse.Prefs), "DevMode");
            if (DevModeGetter == null) return "G210原Verse.Prefs.DevMode读取器缺失（安全阀失效即 Block）";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(self, out body, out why)) return "G210原Lord.LordTick IL 解码失败：" + why;

            // 锚点①：自检段的周期常量必须是 60，且必须伴随 ticksInToil 的取模。
            
            int periodHits = 0;
            for (int i = 0; i + 2 < body.Count; i++)
            {
                
                if (body[i].opcode != OpCodes.Ldfld || !body[i + 1].standaloneLdc ||
                    body[i + 1].raw != LdcI4S ||
                    body[i + 2].opcode != OpCodes.Rem) continue;
                if (!SameField(body[i].operand, "Verse.AI.Group.Lord", "ticksInToil")) continue;
                // ⚠ 走步器把 ShortInlineI 的值存成 sbyte（1 字节有符号），所以这里必须按 sbyte 拆箱。
                //   首版写成 `v is int` 恒为 false ⇒ 锚点命中数 0 ⇒ 模块永不安装，
                //   是真程序集自检当场抓出来的（静态读代码看不出来）。
                object v = body[i + 1].operand;
                int period = (v is sbyte) ? (int)(sbyte)v :
                             (v is int) ? (int)v : int.MinValue;
                if (period == DiagnosticPeriod) periodHits++;
            }
            if (periodHits != 1)
                return "G210原Lord.LordTick 的 ticksInToil%60 形状命中数=" + periodHits + "，要求1（自检周期锚点）";

            // ★ 走步器自检：本文件的解码器被真程序集自检抓出过一次「按 int 拆箱 sbyte ⇒ 命中 0」的错误。
            //   这里对**已知非零锚点**证明解码器确实读出了 60 这个值，
            //   避免把「解码器坏了」误当成「这段 IL 变了」而下错判负。
            {
                int saw60 = 0, sawOtherLdcS = 0;
                for (int k = 0; k < body.Count; k++)
                {
                    if (!body[k].standaloneLdc || body[k].raw != LdcI4S) continue;
                    object ov = body[k].operand;
                    int p = (ov is sbyte) ? (int)(sbyte)ov : (ov is int) ? (int)ov : int.MinValue;
                    if (p == DiagnosticPeriod) saw60++;
                    else sawOtherLdcS++;
                }
                if (saw60 == 0)
                    return "G210解码器自检失败：LordTick 内读不出 ldc.i4.s " + DiagnosticPeriod +
                           "（读到 ldc.i4.s 常量 " + sawOtherLdcS + " 个但都不是该值）——判定为解码器缺陷，不作 IL 判负";
            }

            // 锚点②：自检段把每个 ownedPawn 喂进 GetSituation。该调用数必须恰为 1。
            int nSit = CountMemberCall(body, MGetSituation);
            if (nSit != 1)
                return "G210原Lord.LordTick 的 WorldPawns.GetSituation 调用数=" + nSit + "，要求1（自检段锚点）";

            // 锚点③：自检段唯一产出是一条 ErrorOnce。恰为 1。
            int nErr = CountMemberCall(body, MErrorOnce);
            if (nErr != 1)
                return "G210原Lord.LordTick 的 Log.ErrorOnce 调用数=" + nErr + "，要求1（自检段产出锚点）";

            return null;
        }

        
        // 不再用 prefix 返回 false（那会跳过整个方法）。改为等价 IL 改写：
        
        
        
        // DevMode 开 ⇒ 原样跑自检段（保留 mod 作者诊断通道）；关 ⇒ 整段自检不可达，玩法段照走。
        // 任一锚点不唯一 / 读不到 / 异常 ⇒ 原样放行 + 自我 Block（fail-closed，成本复现）。
        private static int FindLabelTarget(List<HarmonyLib.CodeInstruction> body, Label lab)
        {
            for (int i = 0; i < body.Count; i++)
                if (body[i].labels != null && body[i].labels.Contains(lab)) return i;
            return -1;
        }

        private static bool IsOwnedPawnsField(HarmonyLib.CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Ldfld) return false;
            FieldInfo fi = ci.operand as FieldInfo;
            return fi != null && fi.Name == "ownedPawns" && fi.DeclaringType != null &&
                   fi.DeclaringType.FullName == "Verse.AI.Group.Lord";
        }

        [HarmonyTranspiler]
        public static IEnumerable<HarmonyLib.CodeInstruction> Transpiler(IEnumerable<HarmonyLib.CodeInstruction> instructions)
        {
            
            //   改写只动工作副本 body（IL.Copy(pristine)）；catch 与全部守卫分支一律交回
            //   pristine，绝不交回已被 RemoveAt 改动过的半改写流。入参指令对象只读、
            //   全程不就地改写（Core.cs:5218-5219 IL.Copy 同款：new CodeInstruction(x) 逐条拷贝）。
            List<HarmonyLib.CodeInstruction> pristine = IL.Copy(instructions);
            List<HarmonyLib.CodeInstruction> body = IL.Copy(pristine);
            calls++;
            try
            {
                if (State != null && State.Blocked) return pristine;
                if (DevModeGetter == null)
                {
                    faults++;
                    if (State != null) { State.Blocked = true; State.Reason = "G210.DevMode读取器缺失(安全阀失效)"; }
                    return pristine;
                }

                
                int nRem = 0; bool haveGame = false; Label gameLabel = default(Label);
                for (int i = 0; i + 1 < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Rem) continue;
                    OpCode br = body[i + 1].opcode;
                    if (br != OpCodes.Brtrue && br != OpCodes.Brtrue_S) continue;
                    nRem++;
                    if (body[i + 1].operand is Label) { gameLabel = (Label)body[i + 1].operand; haveGame = true; }
                }

                
                int brIdx = -1, nBr = 0; Label loopLabel = default(Label);
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Br || !(body[i].operand is Label)) continue;
                    Label lab = (Label)body[i].operand;
                    int t = FindLabelTarget(body, lab);
                    if (t < 0 || t + 1 >= body.Count) continue;
                    if (body[t].opcode != OpCodes.Ldarg_0 || !IsOwnedPawnsField(body[t + 1])) continue;
                    brIdx = i; loopLabel = lab; nBr++;
                }

                if (nRem != 1 || !haveGame || nBr != 1 || brIdx < 0)
                {
                    faults++;
                    if (State != null)
                    {
                        State.Blocked = true;
                        State.Reason = "G210锚点不唯一 rem=" + nRem + " br=" + nBr + " ⇒ 放行原版";
                    }
                    return pristine;
                }

                
                //   新指令数组先构造完毕再 RemoveAt，收窄「已删原 br、新指令未插入」的窗口；
                //   即便此处仍抛异常，catch 交回的是 pristine 快照而非半改写 body。
                List<Label> carried = body[brIdx].labels;
                HarmonyLib.CodeInstruction callDev = new HarmonyLib.CodeInstruction(OpCodes.Call, DevModeGetter);
                if (carried != null) callDev.labels.AddRange(carried);
                if (body[brIdx].blocks != null) callDev.blocks.AddRange(body[brIdx].blocks);   // 异常块归属一并搬到首条新指令
                HarmonyLib.CodeInstruction[] insert = new HarmonyLib.CodeInstruction[]
                {
                    callDev,
                    new HarmonyLib.CodeInstruction(OpCodes.Brtrue, loopLabel),
                    new HarmonyLib.CodeInstruction(OpCodes.Br, gameLabel)
                };
                body.RemoveAt(brIdx);
                body.InsertRange(brIdx, insert);
                hits++;
                if (State != null) State.Hits++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) { State.Blocked = true; State.Reason = "G210.Transpiler异常/" + Gate.Desc(e); }
                return pristine;           // fail-closed：交回从未改写的快照副本，绝不交半改写流
            }
        }

        public static void Clear() { calls = hits = faults = 0; }

        public static string Report()
        {
            return "G210 LordTick改写调用=" + calls + "｜命中改写=" + hits + "｜故障=" + faults + "｜诊断周期=" + DiagnosticPeriod;
        }

        public static string Diagnostics()
        {
            return "G210 LordTick改写=" + calls + "｜命中=" + hits +
                "｜故障=" + faults + "｜周期常量=" + DiagnosticPeriod;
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

        
        // 只能用 unchecked 的 OpCode 字节布局造出等值实例（只用于值比对与宽度，名称读不出）。
        
        
        // internal，外部无法造出等值 OpCode 实例。
        // ⇒ 走步器改为**按原始字节**识别这两条（宽度取自 StepTable，操作数按 ECMA 有符号语义读），
        //   CodeInstruction 用一个自有的合成值标记它们，Validate 里只与该标记比对。
        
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
            
            // 静态字段，且 OpCode 无公开构造器，故按 ECMA-335 手工登记这两条的名称与宽度。
            
            t[0x20] = StepOfWidth(1, 4);        
            t[0x1F] = StepOfWidth(1, 1);        
            t[0xFE] = t[0xFE];
            // 双字节里带 4 字节 token 的几个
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
            
            // 故走步时对这两个单字节值单独识别（宽度来自上面的 StepTable，值按 ECMA 有符号语义读）。
            return d;
        }

        private sealed class CodeInstruction
        {
            public OpCode opcode;
            
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public CodeInstruction(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            List<CodeInstruction> list = new List<CodeInstruction>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;      // 名称不可得，占位即可：下方按 standaloneLdc 分支处理
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start])];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                switch (standaloneLdc ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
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

        private static int CountMemberCall(List<CodeInstruction> body, MethodBase want)
        {
            if (body == null || want == null) return -1;
            string[] pnames = new string[want.GetParameters().Length];
            ParameterInfo[] wp = want.GetParameters();
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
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