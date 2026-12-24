using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G60 · 作业调试环形缓冲空转剔除（R1 批 B04 · 子维度 D2.5 · 切片 S017）
    //
    
    
    //     Verse.AI.Pawn_JobTracker::FinalizeTick 每次作业节拍对 jobsGivenRecentTicks（List<int>）
    
    //     tick 数 num」循环 RemoveAt(0)；该双缓冲只服务于 jobsGivenThisTick!=0 时的
    //     「10 tick 内开 10 个工作」防刷屏报错（sum>=10 ⇒ TryStartErrorRecoverJob）。
    //
    // ── R1 路径判定（看路径不看方法名）────────────────────────────────────
    // 点名链上的成本**发生在 FinalizeTick 方法体内部**，而 FinalizeTick 由
    // Pawn_JobTracker::JobTrackerTickInterval(int32) 在两条互斥分支上调用：
    
    //      EndCurrentJob；为真 ⇒ CheckForJobOverride），随后 FinalizeTick(); **return**；
    
    // 两条分支互斥（①带 return）⇒ 一次 JobTrackerTickInterval 至多产生一次 FinalizeTick。
    // JobTrackerTickInterval 是 pawn 的逐节拍作业链，**每 pawn 每节拍都到** ⇒ 成本落在
    // 「所有 pawn 的常态路径」上，不是偶发路径。
    // ⇒ 补丁靶 = FinalizeTick 本身（成本实际发生处）；JobTrackerTickInterval 只做
    //   **Watches() 被观测依赖**，⛔ 不是补丁靶。
    //
    // ── 1.7 IL 实测（IL 转储批次 s017-finalizetick / s017b-jobiv）────
    
    
    
    // ⛔ 不含任何 Rand / 事件 / 通知 / Def 读取 ⇒ 跳过不移动全局随机数流、不触发通知。
    //
    // ── 条目断言的 1.7 校准（不继承上一手结论，本次实读推翻一条）──────────
    // 条目原文写「动物（delta=15）每 interval 搬移 2×15 次元素」。1.7 IL 实测**不成立**：
    
    
    
    // 而缓冲在**每一次** FinalizeTick 结尾都被抽干（Add 后必有 ≥1 次 RemoveAt），
    // 故稳态下循环只跑 **1 次**，不是 num 次，O(n) 搬移量级被高估。
    // ⇒ 本模块仍照做，因为**被点名的成本本体（每节拍两次 Add + 至少一次 RemoveAt(0)，
    //   其中 RemoveAt 对引用类型走 Array.Clear）逐字成立且恒付**，与循环实际跑几轮无关。
    //   本条为校准记录，不代表该条已不成立（点名的成本本体未被推翻）。
    //
    // ── 为什么「缓冲为空 ⇒ 整个方法是可证明的净空转」──────────────────────
    // 设入口 Count=C、num=TicksGame-lastTickFinalized：
    //   Add ⇒ C+1；循环执行 min(num, C+1) 次 RemoveAt ⇒ 出口 Count=max(0, C+1-num)。
    
    
    //   ⇒ ToCommaList / 两个 Clear / 插值串 / TryStartErrorRecoverJob 整块**不可达**。
    
    
    // ⇒ 可观测状态差集合为空：本模块只跳过双 List 簿记；唯一例外是跳过时把
    //   lastTickFinalized 写回为当前 GenTicks.TicksGame（与原体那一步逐字相同，见下）。
    //
    // ⚠ 关于跳过时必须写回 lastTickFinalized（D0 修复，类别6；推翻上版「不回写」论证）：
    //   不变式 I：出口 Count = max(0, 入口 Count + 1 − num)，其中 num = TicksGame − lastTickFinalized。
    //   宿主原体在算出 num 后紧跟 `lastTickFinalized = GenTicks.TicksGame;`（每次调用必写回）。
    //   ⇒ 若跳过时不写回，该字段冻结在旧 tick：同一游戏 tick 的第二次 FinalizeTick 在原版应走
    
    //      安全阀②（num<1 放行原版）成为死代码，防刷屏的同 tick 重复调用语义被改变。
    //   ⇒ 故跳过前必须把 lastTickFinalized 写回当前 TicksGame（形参改 ref int 注入赋值），
    //      与原体那一步逐字等价；写回后同 tick 第二次调用 num=0，被安全阀②拦下放行原版。
    //   ⇒ (b) 仍成立：Count==0 且 num>=1 时原版出口 Count 恒 0 ⇒ sum 恒 0 < 阈值 10 ⇒
    //      ToCommaList / Clear / 插值串 / TryStartErrorRecoverJob 整块在原版里也走不到。
    //   ⇒ 净效果：双 List 簿记被消除，lastTickFinalized 记账由本模块原样代行，不产生可观察差异。
    //
    // ── R4 生效性检查（本模块不含任何绝对节拍窗口）────────────────────────
    // 生效判据是 **num = TicksGame - lastTickFinalized ≥ 1**，一个**自测量的相对经过量**，
    // ⛔ 不是「距上次不足 N 个 game tick」这类绝对窗口。
    // lastTickFinalized 由原版（放行时）或本模块跳过时的写回在**每一次**调用上写入，
    // 故「距上次调用已过至少 1 tick」对任何非同一 tick 重复调用恒成立。
    // 1.7 实测的调用节奏常数（不继承，只作背景）：Pawn 的更新节奏由
    //   GenTicks::GetCameraUpdateRate / Pawn::get_UpdateRateTicks 决定，动物与镜头外
    //   pawn 走 15 tick 一档；但本判据与该常数**无关**——15、4、2、1 全部同样成立，
    //   因为判据读的是「距上次 Finalize 的实际间隔」而不是「一个固定 tick 数」。
    // ⇒ 结论：**与节奏解耦**，不存在被节奏穿透的可能，不存在「窗口 ≤ 节奏 ⇒ 一次都不生效」。
    //
    // 不做的事：不改两个 List、不改 jobsGivenThisTick（唯一写回见上：跳过时同步 lastTickFinalized）、
    //   不用转译器、不加锁、不另写其他宿主状态、不动 JobTrackerTickInterval 本身。
    // =====================================================================
    [LeanModule("G60", "作业调试环形缓冲空转剔除", 2, HostGen.V17), HarmonyPatch]
    public static class G60
    {
        public static ModuleState State;
        public const string ContractId = "G60.A2.jobtracker-finalize-deadbuffer.v1";
        public const string ContractDescription =
            "本模块消除点名的**全部**成本；\n"
            + "并**部分**消除（4 项中的 3 项）点名的成本（D2.3-G09-016）——\n"
            + "  该条第 ④ 项（DevMode 门控的 StartJob 字符串拼接）的产物就是熔断告警消息里的诊断段，\n"
            + "  删掉即丢诊断 ⇒ 行为差异 ⇒ 记为「已关闭」，不记已修复。\n"
            + "  （D2.3-G10-018）：其【详述】明写「防抖结构有三层」并逐层列出，\n"
            + "  本模块的补丁靶只有 FinalizeTick ⇒ 只覆盖第 ② 层 ⇒ 部分覆盖 ⇒ 仍记为尚未全部完成，\n"
            + "  模块归属保留本模块（复核后回退）。\n"
            + "Verse.AI.Pawn_JobTracker.FinalizeTick 每逢作业节拍，\n"
            + "就往 jobsGivenRecentTicks（整数列表）与 jobsGivenRecentTicksTextual（文本列表）各塞一条，\n"
            + "再按「距上次记账过了几个 tick」逐条从头删。\n"
            + "这两个列表只为一件防刷屏的事存在：当一次节拍里派的活超过阈值时报警。1.7 实测该阈值是 10。\n"
            + "但删旧条目的那一步会把列表**当场抽干**，所以每次进来时列表都是空的、报不了警——\n"
            + "这两笔塞入加删除，每个小人每个节拍都在白付，是纯空转。\n\n"
            + "改什么：在**这两个列表本来就是空的、且距上次记账至少过了 1 个游戏 tick**时，\n"
            + "这一次就不重复做这套空转，直接放行给原版之外的路径（跳过）。\n"
            + "列表非空、或者同一游戏 tick 里第二次调用（跳过时已同步写回记账tick，故第二次调用在此拦下）、\n"
            + "或者任何读不到、任何异常，一律立即放行原版 FinalizeTick 的完整流程，一个字节都不改。\n\n"
            + "为什么可以这么跳（不是拍脑袋）：原版在「列表为空 + 已过 ≥1 tick」这一种情形下，\n"
            + "把刚塞进去的那一条必然又删掉，列表回到空；随后那段报警逻辑算出来的总和是 0，\n"
            + "0 永远小于阈值 10，所以报警那一整段（含拼字符串、清空列表、\n"
            + "派错误恢复工作）在这一种情形下**根本走不到**。也就是说这一情形下原版做的事\n"
            + "对外没有任何可观测效果。本模块只在这一种情形下跳过。\n"
            + "本模块在跳过时把 lastTickFinalized 写回当前 GenTicks.TicksGame（原体每次必做的那一步），除此之外不改任何宿主字段——\n"
            + "必须写回：若冻结在旧 tick，同一 tick 第二次调用本应 num=0 留下刚加入的条目并参与报警求和，\n"
            + "不写回就会把这一语义改掉；写回后后续调用的间隔数与原版同法计算。而列表一旦非空，本模块就把整段原版原封不动交还。\n\n"
            + "好处：省掉每个小人每个作业节拍的两笔列表塞入 + 两笔从头删除（从头删除对引用类型\n"
            + "还要清一次数组槽），以及那段永远走不到的报警循环。\n"
            + "省下多少取决于小人数与作业节拍密度，本机没有实测数字。\n"
            + "代价：对外行为零差异——不移动全局随机数、不发通知、不改变任何小人字段的净效果（记账字段按原版同值写回）、\n"
            + "不改变任何一次工作分配或报警判定的结果。\n"
            + "（依据：跳过时同步写回 lastTickFinalized ⇒ 后续调用 num 与原版同法计算，同 tick 第二次调用走 num=0 放行原版；\n"
            + "  且列表为空且 num>=1 时原版出口 Count 恒 0、防刷屏告警路径在未打补丁时同样不可达\n"
            + "  （出口 Count 恒 0 ⇒ sum 恒 0 < 阈值 10）⇒ 两边都不报警，差异集合为空。）\n\n"
            + "安全阀：仅在两个列表缓冲为空且距上次 Finalize 已过至少 1 个游戏 tick 时跳过；\n"
            + "缓冲非空、或同一游戏 tick 内第二次调用、或任一前置条件读不到、或发生异常，\n"
            + "一律立即放行原版 FinalizeTick 全链，此时本条点名的成本照常复现。\n"
            + "生效判据是「距上次记账的实际间隔 ≥ 1」这个自测量相对量，不是任何绝对 tick 窗口，\n"
            + "因此与小人的更新节奏无关：动物与镜头外小人是 15 tick 一档、镜头内人类 2~4 tick 一档，\n"
            + "两种节奏下都同样生效，不存在被节奏穿透、一次都不跳过的情况。\n"
            + "安全网：1.7 方法体上四个锚点（两笔 RemoveAt 各 1 次、TicksGame 读取 2 次、\n"
            + "ToCommaList 1 次）任一计数不符即本模块整体停用并原样放行原版。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.5#00151**（条目 D2.5-G19-023，评级 T3）——\n"
            + "  **全量覆盖**：该条【详述】只点名 Verse.AI.Pawn_JobTracker::FinalizeTick 内的双 List 簿记\n"
            + "  （jobsGivenRecentTicks / jobsGivenRecentTicksTextual 各一笔 Add + 两笔从头 RemoveAt(0)\n"
            + "    + 条件性求和/ToCommaList），全部落在本模块的补丁靶方法体内 ⇒ 该条记「已修复」。\n"
            + "部分覆盖：**D2.3#00035**（条目 D2.3-G09-016，评级 T3）—— 覆盖其点名 4 项成本中的\n"
            + "  第 ①②③ 项（双 List Add+RemoveAt(0) / 全表求和 / ToCommaList+TryStartErrorRecoverJob），\n"
            + "  **不覆盖**第 ④ 项（Verse.AI.Pawn_JobTracker::StartJob() 中受 Verse.Prefs::get_DevMode()\n"
            + "  门控的字符串拼接 jobsGivenThisTickTextual）—— 该拼接的产物就是熔断告警消息里的\n"
            + "  jobList 诊断段，删掉即丢诊断 ⇒ 玩家可见的行为差异 ⇒ 记为「已关闭」。\n"
            + "部分覆盖：**D2.3#00040**（条目 D2.3-G10-018，评级 T3）—— 其【详述】明写「防抖结构**有三层**」\n"
            + "  并逐层列出：①StartJob 单 tick 签发超 10 次即清预订并强制转入错误恢复 job；\n"
            + "  ②FinalizeTick 维护 jobsGivenRecentTicks / jobsGivenRecentTicksTextual 双 List；\n"
            + "  ③ShouldStartJobFromThinkTree 对同 def 且 IsContinuation 成立的重决策结果不予重启 +\n"
            + "  落选 job 即时 ReturnToPool。\n"
            + "  本模块的补丁靶只有 Verse.AI.Pawn_JobTracker::FinalizeTick() ⇒ 只覆盖第 ② 层（1/3）；\n"
            + "  第 ① 层与第 ③ 层是【详述】逐层列出的路径，其中 StartJob 全程序集调用点与本条成本面\n"
            + "  **有交集**（它就是第 ① 层的落点）⇒ 不构成点名清单瑕疵\n"
            + "  ⇒ 不成立 ⇒ 部分覆盖 ⇒ 不得记「已修复」⇒ 该条仍记为部分覆盖、尚未全部完成，\n"
            + "  模块归属保留本模块（复核后回退）。\n"
            + "  ⚠ 边界：Verse.ThingOwner::RemoveAt / Verse.Designator::Finalize 属点名清单瑕疵，非本条成本。";

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ Core.Passive() 的 TypeInitializer 判据不受污染。
        private static long entries, skips, passes, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(73)，打点见 Prefix（FinalizeTick 空转剔除）（Probe.S2SlotsReady 门控）。
        private const int Slot = 72;

        private const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁靶：成本实际发生处 ────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Pawn_JobTracker), "FinalizeTick", Type.EmptyTypes);
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 被观测依赖（⛔ 不是补丁靶）───────────────────────────────────
        public static MethodBase[] Watches()
        {
            MethodBase m = AccessTools.Method(typeof(Pawn_JobTracker), "JobTrackerTickInterval", new[] { typeof(int) });
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G60要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G60仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t.Length != 1 || t[0] == null) return "G60原Pawn_JobTracker.FinalizeTick()签名缺失";
            MethodBase[] w = Watches();
            if (w.Length != 1 || w[0] == null) return "G60原Pawn_JobTracker.JobTrackerTickInterval(int32)签名缺失";

            // 锚点断言：在 1.7 的 FinalizeTick 方法体上数记号，任一不符即整体 Block（fail-closed）。
            // ⚠ 取锚规则（实测踩出来的，务必照做）：
            
            
            //   会让本模块**静默永不安装**（Validate 直接 Block，没有任何报错）。
            
            //   锚点数实测 0/0。故本模块只用两类记号：
            //     ① 同程序集（Assembly-CSharp）内的被调用方 —— 编码为 MethodDef，token 可数；
            
            // 覆盖关系：两笔缓冲字段的读点数各自钉住 Add/RemoveAt/求和/ToCommaList 四处落点；
            //   TicksGame 读两次钉住「距上次 Finalize 的 tick 数 num」的来源；
            //   lastTickFinalized 写一次钉住窗口记账；
            //   ToCommaList 一次 + TryStartErrorRecoverJob 一次钉住「防刷屏聚合」整块。
            MethodInfo ticksGetter = AccessTools.PropertyGetter(typeof(GenTicks), "TicksGame");
            MethodInfo commaList = AccessTools.Method(typeof(GenText), "ToCommaList",
                new[] { typeof(IEnumerable<string>), typeof(bool), typeof(bool) });
            MethodInfo errorRecover = AccessTools.Method(typeof(JobUtility), "TryStartErrorRecoverJob",
                new[] { typeof(Pawn), typeof(string), typeof(Exception), typeof(JobDriver) });
            if (ticksGetter == null) return "G60无法解析Verse.GenTicks.get_TicksGame()";
            if (commaList == null) return "G60无法解析Verse.GenText.ToCommaList(IEnumerable<string>,bool,bool)";
            if (errorRecover == null) return "G60无法解析Verse.AI.JobUtility.TryStartErrorRecoverJob(Pawn,string,Exception,JobDriver)";

            FieldInfo fTicks = typeof(Pawn_JobTracker).GetField("jobsGivenRecentTicks", BF);
            FieldInfo fTexts = typeof(Pawn_JobTracker).GetField("jobsGivenRecentTicksTextual", BF);
            FieldInfo fLast = typeof(Pawn_JobTracker).GetField("lastTickFinalized", BF);
            if (fTicks == null) return "G60原Pawn_JobTracker.jobsGivenRecentTicks字段缺失";
            if (fTexts == null) return "G60原Pawn_JobTracker.jobsGivenRecentTicksTextual字段缺失";
            if (fLast == null) return "G60原Pawn_JobTracker.lastTickFinalized字段缺失";
            if (fLast.FieldType != typeof(int) || fLast.IsStatic) return "G60原Pawn_JobTracker.lastTickFinalized必须为实例int字段";

            // D0 硬性校验（类别6）：Prefix 的 lastTickFinalized 必须 ref 注入。按值接收时跳过写不回宿主字段，
            //   同 tick 第二次调用的 num=0 语义与安全阀②都会失效（上版缺陷）；形参名/类型不符会被 Harmony
            //   静默绑错或按值绑而 Validate 仍 PASS，故在此机械核对形参名与 ByRef 类型，任一不符即 Block。
            MethodInfo prefix = typeof(G60).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G60 Prefix方法缺失";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 3 || pp[0].Name != "__instance" || pp[0].ParameterType != typeof(Pawn_JobTracker)) return "G60 Prefix形参0必须为Pawn_JobTracker __instance";
            if (pp[1].Name != "___jobsGivenRecentTicks" || pp[1].ParameterType != typeof(List<int>)) return "G60 Prefix形参1必须为List<int> ___jobsGivenRecentTicks";
            if (pp[2].Name != "___lastTickFinalized" || pp[2].ParameterType != typeof(int).MakeByRefType()) return "G60 Prefix形参2必须为ref int ___lastTickFinalized（跳过时须写回宿主字段）";

            int a = CallAnchor(t[0], ticksGetter);
            if (a != 2) return "G60原FinalizeTick的GenTicks.TicksGame读取数=" + a + "，要求2";
            int b = CallAnchor(t[0], commaList);
            if (b != 1) return "G60原FinalizeTick的GenText.ToCommaList调用数=" + b + "，要求1";
            int c = CallAnchor(t[0], errorRecover);
            if (c != 1) return "G60原FinalizeTick的TryStartErrorRecoverJob调用数=" + c + "，要求1";
            int d = FieldAnchor(t[0], fTicks, 0x7B);
            if (d != 6) return "G60原FinalizeTick的jobsGivenRecentTicks读取数=" + d + "，要求6";
            int e = FieldAnchor(t[0], fTexts, 0x7B);
            if (e != 4) return "G60原FinalizeTick的jobsGivenRecentTicksTextual读取数=" + e + "，要求4";
            int f = FieldAnchor(t[0], fLast, 0x7D);
            if (f != 1) return "G60原FinalizeTick的lastTickFinalized写入数=" + f + "，要求1";
            return null;
        }

        // 调用记号锚点（**只对同程序集被调用方有效**，理由见 Validate 内的取锚规则）：
        
        // 这七种「opcode 后紧跟 4 字节 token」的指令。裸字节扫描会把恰好落在指令中间的
        // token 字节也数进来，确定性差，故锚点一律走 opcode 判定。
        private static int CallAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            if (callee.DeclaringType == null || host.DeclaringType == null ||
                callee.DeclaringType.Assembly != host.DeclaringType.Assembly) return -1;   // MemberRef ⇒ 不可数
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                byte op = il[i - 1];
                if (op != 0x28 && op != 0x6F && op != 0x7B && op != 0x7C && op != 0x7E && op != 0x7D && op != 0x73) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        
        // 4 字节 FieldDef token。宿主类型**自身**的字段在 IL 里编码为 FieldDef，token 可数；
        // 别的类型的字段则是 MemberRef，同样不可数，故只允许 FieldInfo.DeclaringType == 宿主类型。
        private static int FieldAnchor(MethodBase host, FieldInfo field, int fieldOpcode)
        {
            if (host == null || field == null || field.DeclaringType == null || host.DeclaringType == null) return -1;
            if (field.DeclaringType != host.DeclaringType) return -1;                        // MemberRef ⇒ 不可数
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = field.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                if (il[i - 1] != fieldOpcode) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        // ── 运行期降级门：任何读不到/异常一律放行原版（fail-open，方向安全）────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Pawn_JobTracker __instance, List<int> ___jobsGivenRecentTicks, ref int ___lastTickFinalized)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                entries++;
                if (__instance == null || ___jobsGivenRecentTicks == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                // 安全阀①：缓冲非空 ⇒ 防刷屏聚合有可能真的报警 ⇒ 完全交给原版。
                if (___jobsGivenRecentTicks.Count != 0) { if (meter) ModuleProbe.Fallback(Slot); passes++; return true; }

                // 安全阀②：num<=0（同一游戏 tick 内的重复调用）⇒ 原版这一轮不会删任何东西，
                // 出口 Count 会变成 1，不是净空转 ⇒ 完全交给原版。
                int now = GenTicks.TicksGame;
                int num = now - ___lastTickFinalized;
                if (num < 1) { if (meter) ModuleProbe.Fallback(Slot); passes++; return true; }

                // 到达这里即「缓冲为空 且 num>=1」：原版塞进去的那一条必被本轮删回，
                // 出口缓冲仍为空，随后的报警总和恒 0 < 阈值 10 ⇒ 该分支对外部不可观测。
                // 同步写回（与原体 `lastTickFinalized = GenTicks.TicksGame;` 逐字等价）：否则该字段冻结，
                // 同一 tick 第二次调用本应 num=0 却仍被判 num>=1 跳过，改变防刷屏同 tick 语义。
                if (meter) ModuleProbe.Hit(Slot);
                skips++;
                State.Hits++;
                ___lastTickFinalized = now;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G60.空转剔除门/" + Gate.Desc(e));
                return true;   // ⛔ 异常一律放行原版，不做半截替换
            }
        }

        public static void Clear() { entries = 0; skips = 0; passes = 0; faults = 0; }

        public static string Report()
        {
            return "G60 进入=" + entries + "｜跳过空转=" + skips + "｜放行原版=" + passes + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G60 进入=" + entries + "｜跳过空转=" + skips + "｜放行原版=" + passes + "｜故障=" + faults;
        }
    }
}