using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // =====================================================================
    // G06 · 自愿加入领主：全表 lords 遍历的负结果记忆（R1 批 B01 · 子维度 D2.1）
    //
    // 消除的成本：
    
    //                 列表并逐个虚调用 VoluntaryJoinPriorityFor…即使场上不存在任何
    //                 VoluntarilyJoinable lord 也照付全表遍历，缺失"无候选即跳过"的廉价前置检查
    //
    
    //   ① RimWorld.ThinkNode_JoinVoluntarilyJoinableLord::JoinVoluntarilyJoinableLord(Pawn)（1.7 返回 void）
    //   ② RimWorld.ThinkNode_JoinVoluntarilyJoinableLord::CheckLeaveCurrentVoluntarilyJoinableLord(Pawn)（1.7 返回 void）
    
    
    
    //     LordJob_VoluntarilyJoinable::VoluntaryJoinPriorityFor x2；
    //     **方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用**。
    
    //     （不是嵌套），先后各跑一次，因此两个挂载点会共享同一张 per-pawn 表。
    
    //     LordUtility::GetLord x1（O(1)）、get_LordJob x1、VoluntaryJoinPriorityFor x1、
    //     LordJob_VoluntarilyJoinable::Notify_PawnLost x1。
    //     ⚠ **该方法体里没有任何 LordManager::lords 字段读取，也没有全表循环**
    
    //     「主树两处挂载点即至少两遍」这一说法被 IL 证伪：第二遍并不遍历全表）。
    
    //
    // ── 为什么 ② 仍然挂、且只在可证明无副作用时跳 ─────────────────────────
    
    // 但 ② 的原方法体**不是纯读**：当该领主是 LordJob_VoluntarilyJoinable 且优先级 ≤ 0 时，
    // 它会调 Notify_PawnLost 通知领主（进而影响该领主里其他所有人）。无条件跳过它＝吞掉一次状态变更。
    // 因此本模块给 ② 加了一条**只在可证明无副作用时才跳**的前置守卫：
    //   只有当上一次求值（后缀记录）已确认"该小人当时的领主不是 LordJob_VoluntarilyJoinable"，
    
    //   **纯读、零副作用**，跳过与执行完全等价。
    //   反之（当时正处在可加入的领主里）一律放行，绝不吞 Notify_PawnLost。
    //   领主身份变化由既有的 rec.LordBefore 比对负责判失效。
    
    //   **不是**被点名的全表遍历成本（那条成本只存在于 ①，本模块早已消除）。
    //
    // 机制：per-pawn 负结果记忆 + 全表未变校验。前缀先读 LordUtility.GetLord(pawn)（O(1)）作为
    //   「本次调用前小人所属的领主」快照；若上一次调用后该快照未变（即本次没有任何加入/离开动作）、
    //   且 lords 列表对象与其长度都与上次相同、且退避缓冲尚未用完、且连续失败未达上限 ⇒ 跳过。
    //   后缀重读 GetLord(pawn)，与前缀快照相同即记失败（并按次数重新武装退避），不同即清账
    //   （说明这次真的加了/离了人）。退避单位是**尝试次数**而非绝对 game tick：1.7 实测
    //   Pawn::get_UpdateRateTicks→GenTicks::GetCameraUpdateRate 对动物/镜头外人类/无地图绘制一律返回
    //   15，绝大多数 pawn 的重试节奏就是 15 tick ⇒ 旧的 WaitTicks=10 窗口恒被穿透（15 ≥ 10），
    //   旧实现在这些 pawn 上一次都没跳过，却曾被当作已消除该成本。
    //
    // 行为等价论证：两个方法都返回 void，跳过不写任何返回值。原方法 ① 在「lords 为空或无任何
    //   VoluntarilyJoinable lord」时遍历零次即返回——但它仍会付 List.get_Count 与一次
    //   get_LordJob 虚调用；本模块把这些全表读取一并省掉。领主成员发生变化时（NewPawn/退出）
    //   lords 列表长度会变或 GetLord 结果会变 ⇒ 两个条件都把缓存判失效，强制放行原版。
    //   唯一残留风险：① 某次调用对【另一个】领主做了 Notify_PawnLost 而 GetLord(pawn) 前后不变。
    //   此时最多多延后 MaxConsecutive 次退避才重试一次原版遍历，量级由次数封死。
    //   ② 不承担该风险（见上，可证明无副作用才跳）。
    // =====================================================================
    [LeanModule("G06", "自愿加入领主全表遍历负结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G06
    {
        public static ModuleState State;
        public const string ContractId = "G06.A2.joinable-lord-negative-cache.v1";
        public const string ContractDescription =
            "改什么：主树上有两处节点会\"要不要自愿加入某个领主\"。每次求值它都把全图的领主表\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 3 次真正重试仍失败后不再介入，永久放行原链。达上限后本条点名的成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "从头到尾走一遍，对每个领主逐个问一次优先级——哪怕场上一个可加入的领主都没有，\n"
            + "也要先把整张表数一遍。本模块给\"刚刚走完整张领主表、结果是什么都没发生\"的小人记一笔，\n"
            + "**跳过一次完整遍历**、再放行一次让它真正重试——退避按\"尝试次数\"计，与重试节拍无关\n"
            + "1.7 实测该节拍对动物与镜头外人类恒为 15 tick，旧的 10 tick 窗口会被节奏直接穿透、\n"
            + "一次都跳不过（这正是旧实现从未生效的原因）。同时记住当时那张表的身份与长度；表变了\n"
            + "或小人真的换了领主，记忆立刻失效、走原版。\n"
            + "对应问题：\"每次求值无条件遍历全图 lords 列表并逐个虚调用优先级判定…\n"
            + "即使场上不存在任何可加入领主也照付全表遍历，缺失无候选即跳过的廉价前置检查\"。\n"
            + "本模块挂载两个方法：主的那处（真正做全表遍历）与入口处那个同族方法。二者由 1.7 实测\n"
            + "确认为**并列**调用（先同族、后主），因此共用同一张 per-pawn 记录表，不会把状态分成两份。\n"
            + "如实说明：那处同族方法经 1.7 IL 复核**并不含全表遍历**（它只做一次 O(1) 的按小人查领主），\n"
            + "所以挂它省下的是一次查表与一次虚调用，不是被点名的遍历成本；遍历成本只存在于主的那处。\n"
            + "同族方法唯一的副作用是\"通知该领主某人已不可加入\"。本模块**只在能证明这一次求值是纯读时**\n"
            + "才跳过它（上次已确认该小人当时不在任何可加入领主里）；处在可加入领主里时一律放行，\n"
            + "绝不吞掉那次通知。\n"
            + "好处：被跳过的每一次省下一整张领主表的遍历与逐领主优先级判定（该判定内部还含关系、\n"
            + "情境、成员与位置统计）。领主越多省得越多；没有领主时原本就便宜，本模块收益有限。\n"
            + "省下多少取决于同时存在的领主数量与思考频率，本机没有实测数字。\n"
            + "代价：新领主出现或小人真的换了领主时，最坏晚**一次尝试**才被看到\n"
            + "（按 1.7 实测的该节拍长度折算：动物与镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类\n"
            + "为 2~4 tick ≈ 1/30~1/15 秒）。\n"
            + "安全网：领主表对象或其长度一变、小人所属领主一变、或连续失败到上限，一律立刻放行\n"
            + "原版遍历并永久退出；本模块只跳过\"什么都没发生\"的那次调用，任何发生实际加入/离开的调用都不缓存。";

        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 3;
        private const int CapEntries = 8000;
        private const int PruneEvery = 128;

        private struct Rec
        {
            public int SkipLeft, Consecutive;
            public List<Lord> LordsRef;
            public int LordsCount;
            public Lord LordBefore;
            // 后缀记录：本次求值结束时该小人所处领主是否为 LordJob_VoluntarilyJoinable。
            // 供同族方法 CheckLeaveCurrentVoluntarilyJoinableLord 的前缀做"可证明无副作用"守卫。
            public bool LordJoinable;
        }

        private static readonly Dictionary<Pawn, Rec> Table = new Dictionary<Pawn, Rec>(RefEq.Instance);
        [ThreadStatic] private static bool skippedThisCall;
        [ThreadStatic] private static Lord lordBeforeThisCall;
        
        [ThreadStatic] private static bool isLeaveCheck;
        // 主/同族挂载点的方法句柄与判别键（Targets() 内解析赋值，Validate 与打补丁期 HarmonyTargetMethods 共用同一赋值点），
        // 供前缀判定"本次进入的是哪一个并列调用"。判别不用 ReferenceEquals：打补丁期与 Validate 期是两次独立解析，
        // 反射对象 interning 不受 ECMA 保证，引用相等可能恒 false ⇒ 同族调用被当主挂载点记账并可能吞掉 Notify_PawnLost。
        // 故前缀改用 MethodBase.Equals 或 MetadataToken+Name+DeclaringType 比对（SameMethod），两键任一命中即认定；
        // 两挂载点都认不出时按未知挂载点处理：放行原版并停用本模块（unknownThisCall），绝不猜测归属（fail-safe）。
        private static MethodBase JoinMethod;
        private static MethodBase LeaveMethod;
        private static int JoinToken;
        private static int LeaveToken;
        [ThreadStatic] private static bool unknownThisCall;
        private static long calls, skips, passes, clears, faults;
        private static long leaveCalls, leaveSkips;
        // 探针槽位：Slot = 模块清单行号（65）；记录位置见本模块的补丁决策方法（Entered=门控前入口 / Fallback=门控未启用而放行原方法 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 62;

        private sealed class RefEq : IEqualityComparer<Pawn>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase a = AccessTools.Method(typeof(ThinkNode_JoinVoluntarilyJoinableLord), "JoinVoluntarilyJoinableLord",
                new[] { typeof(Pawn) });
            MethodBase b = AccessTools.Method(typeof(ThinkNode_JoinVoluntarilyJoinableLord),
                "CheckLeaveCurrentVoluntarilyJoinableLord", new[] { typeof(Pawn) });
            List<MethodBase> l = new List<MethodBase>(2);
            if (a != null) { JoinMethod = a; JoinToken = SafeToken(a); l.Add(a); }
            if (b != null) { LeaveMethod = b; LeaveToken = SafeToken(b); l.Add(b); }
            return l.ToArray();
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(LordUtility), "GetLord", new[] { typeof(Pawn) }),
            };
        }

        private static int SafeToken(MethodBase m)
        {
            try { return m == null ? 0 : m.MetadataToken; }
            catch (Exception e) { Probe.ReportException(Slot, "G06", e); return 0; }
        }

        // 挂载点归属判别：MethodBase.Equals 或 MetadataToken+Name+DeclaringType 任一命中即认定同一方法，
        // 不依赖两次 AccessTools.Method 解析结果的引用相等（interning 不受 ECMA 保证）。
        private static bool SameMethod(MethodBase m, MethodBase expected, int expectedToken)
        {
            if (m == null || expected == null) return false;
            if (m.Equals(expected)) return true;
            try
            {
                return expectedToken != 0
                    && m.MetadataToken == expectedToken
                    && string.Equals(m.Name, expected.Name, StringComparison.Ordinal)
                    && m.DeclaringType == expected.DeclaringType;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G06", e); return false; }
        }

        private static bool IsJoinMethod(MethodBase m) { return SameMethod(m, JoinMethod, JoinToken); }
        private static bool IsLeaveMethod(MethodBase m) { return SameMethod(m, LeaveMethod, LeaveToken); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G06要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G06仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t.Length != 2) return "G06原JoinVoluntarilyJoinableLord/CheckLeaveCurrentVoluntarilyJoinableLord签名缺失（要求2个）";
            LeaveMethod = t[1];
            JoinMethod = t[0];
            JoinToken = SafeToken(t[0]);
            LeaveToken = SafeToken(t[1]);
            // 挂载点判别键硬断言：主/同族两方法的 MetadataToken 必须非零且互异、方法名与声明类型必须与预期逐字一致、
            // 且判别辅助函数对 t[0]/t[1] 必须正反判定正确；任一不符即停用，绝不在判别键不可信时放行（防止 Validate 误判为通过）。
            if (JoinMethod == null || LeaveMethod == null || JoinToken == 0 || LeaveToken == 0 || JoinToken == LeaveToken)
                return "G06挂载点判别键缺失或冲突（要求主/同族MetadataToken非零且互异）";
            if (!string.Equals(t[0].Name, "JoinVoluntarilyJoinableLord", StringComparison.Ordinal)
                || !string.Equals(t[1].Name, "CheckLeaveCurrentVoluntarilyJoinableLord", StringComparison.Ordinal))
                return "G06挂载点方法名与预期不符";
            if (t[0].DeclaringType != typeof(ThinkNode_JoinVoluntarilyJoinableLord)
                || t[1].DeclaringType != typeof(ThinkNode_JoinVoluntarilyJoinableLord))
                return "G06挂载点声明类型与预期不符";
            if (!IsJoinMethod(t[0]) || IsJoinMethod(t[1]) || !IsLeaveMethod(t[1]) || IsLeaveMethod(t[0]))
                return "G06挂载点判别自检失败（主/同族判定正反不一致）";
            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G06原LordUtility.GetLord签名缺失";
            // 锚点①：主方法上的全表遍历入口 LordManager.lords，实测 x1
            int n = FieldAnchor(t[0], typeof(LordManager), "lords");
            if (n != 1) return "G06原JoinVoluntarilyJoinableLord的LordManager.lords锚点数=" + n + "，要求1";
            
            // 记号出现数必须为 1；不等于 1 说明 1.7 已改写该方法 ⇒ Block（fail-closed）。
            MethodInfo gu = AccessTools.Method(typeof(LordUtility), "GetLord", new[] { typeof(Pawn) });
            if (gu == null) return "G06原LordUtility.GetLord解析失败";
            int m = MethodAnchor(t[1], gu);
            if (m != 1) return "G06原CheckLeaveCurrentVoluntarilyJoinableLord的GetLord调用记号数=" + m + "，要求1";
            return null;
        }

        
        
        // 裸字节扫描会把落在指令中间的 token 字节误计，故走 opcode 判定。
        internal static int MethodAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                byte op = il[i - 1];
                if (op != 0x28 && op != 0x6F && op != 0x7B && op != 0x7C && op != 0x7E && op != 0x73) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        internal static int FieldAnchor(MethodBase host, Type owner, string fieldName)
        {
            if (host == null || owner == null) return -1;
            FieldInfo f = owner.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = f.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        [HarmonyPrefix]
        private static bool Prefix(MethodBase __originalMethod, Pawn pawn)
        {
            skippedThisCall = false;
            lordBeforeThisCall = null;
            unknownThisCall = false;
            isLeaveCheck = IsLeaveMethod(__originalMethod);
            unknownThisCall = !isLeaveCheck && !IsJoinMethod(__originalMethod);
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                // 未知挂载点（主/同族都认不出）：绝不猜测归属。本次放行原版（不跳、不记账），并停用本模块，
                // 避免同族调用被当主挂载点吞掉 Notify_PawnLost 之类的静默误判（fail-safe 方向）。
                if (unknownThisCall) { faults++; Gate.Block(State, "G06.挂载点判别失败/未知__originalMethod"); { if (meter) ModuleProbe.Miss(Slot); return true; } }
                
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 先取 O(1) 的「本次调用前小人所属领主」快照：后缀靠它判定这次是否真的换了主。
                Lord before = LordUtility.GetLord(pawn);
                lordBeforeThisCall = before;
                Rec rec;
                if (!Table.TryGetValue(pawn, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 缓冲已用完 ⇒ 放行一次，让它真正重试
                // ⚠ 同族挂载点的副作用闸：CheckLeaveCurrentVoluntarilyJoinableLord 在"当前领主是
                
                //   那是一次真实的状态变更，不能吞。上一次求值已确认当时不在可加入领主里 ⇒
                
                if (isLeaveCheck)
                {
                    leaveCalls++;
                    if (rec.LordJoinable) { if (meter) ModuleProbe.Miss(Slot); return true; }           // 处在可加入领主里 ⇒ 一律放行
                    if (!ReferenceEquals(rec.LordBefore, before)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    // ⚠ 同族挂载点**绝不消耗共享的退避预算**（实测校正）：
                    //   遍历只发生在「无领主」或「处在可加入领主」两种情形，而本守卫只在
                    //   「**不**处在可加入领主」时通过 —— 两者**正好错开**。
                    //   若这里也 `rec.SkipLeft--`，轮到主遍历挂载点时预算已空 ⇒
                    //   全表遍历这部分成本的有效跳过率从 50% 掉到 **0%**。
                    //   本方法体 26 指令、无 lords 字段、无循环（1.7 IL 已证），
                    //   它**不承载这部分成本**，只守「跳过是否吞掉 Notify_PawnLost」这一个副作用。
                    leaveSkips++;
                    skips++;
                    skippedThisCall = true;
                    lordBeforeThisCall = null;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }
                Map map = pawn.Map;
                if (map == null || map.lordManager == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Lord> lords = map.lordManager.lords;
                if (lords == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 全表未变校验：表对象与长度都与上次相同 ⇒ 上次遍历看到的候选集没有增减。
                if (!ReferenceEquals(rec.LordsRef, lords) || rec.LordsCount != lords.Count) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(rec.LordBefore, before)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // ⚠ 扣减必须落在【全部】守卫之后：领主表变了/换主 的那次是放行，不是跳过，
                //   绝不能顺手吃掉一次退避缓冲。全表未变 ⇒ 这次确实要跳 ⇒ 只扣计数：
                //   不写 FailTick、不累加 Consecutive、也不动 LordsRef/LordsCount/LordBefore 快照。
                rec.SkipLeft = rec.SkipLeft - 1;
                Table[pawn] = rec;
                skips++;
                skippedThisCall = true;
                lordBeforeThisCall = null;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e) { faults++; skippedThisCall = true; Gate.Block(State, "G06.领主遍历门/" + Gate.Desc(e)); return false; }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, bool __runOriginal)
        {
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) { unknownThisCall = false; return; }
            if (unknownThisCall) { unknownThisCall = false; isLeaveCheck = false; return; }
            if (!__runOriginal || !Gate.CanUse(State)) return;
            bool leave = isLeaveCheck;
            isLeaveCheck = false;
            try
            {
                if (pawn == null) return;
                Lord before = lordBeforeThisCall;
                lordBeforeThisCall = null;
                Lord after = LordUtility.GetLord(pawn);
                bool joinable = after != null && after.LordJob is LordJob_VoluntarilyJoinable;
                if (!ReferenceEquals(before, after)) { if (Table.Remove(pawn)) clears++; return; }
                
                //   若同族也走一遍"失败计数+1"，同一次主树求值会把 Consecutive 加两次、
                //   三振阀两倍速耗尽。因此记账**只由主挂载点做**，同族只负责"换主即清账"
                //   与刷新 LordJobJoinable 快照 —— 两处仍共用同一张 per-pawn 表，不分状态。
                if (leave) { RefreshJoinable(pawn, after, joinable); return; }
                passes++;
                Map map = pawn.Map;
                List<Lord> lords = map == null || map.lordManager == null ? null : map.lordManager.lords;
                Rec rec;
                Table.TryGetValue(pawn, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                rec.LordsRef = lords;
                rec.LordsCount = lords == null ? -1 : lords.Count;
                rec.LordBefore = after;
                rec.LordJoinable = joinable;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[pawn] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G06.记账/" + Gate.Desc(e)); }
        }

        // 同族挂载点专用：只刷新 LordJobJoinable 快照，不动 SkipLeft / Consecutive。
        private static void RefreshJoinable(Pawn pawn, Lord after, bool joinable)
        {
            Rec rec;
            if (!Table.TryGetValue(pawn, out rec))
            {
                // 主挂载点尚未建立记录时不要凭空造一条（否则同族会给一个从未求值过的 pawn 开退避窗口）。
                if (after == null || !joinable) return;
                rec = new Rec();
                rec.SkipLeft = 0;
                rec.Consecutive = 0;
            }
            rec.LordJoinable = joinable;
            Table[pawn] = rec;
        }

        private static void Prune()
        {
            List<Pawn> dead = null;
            foreach (KeyValuePair<Pawn, Rec> kv in Table)
            {
                bool gone = kv.Key == null || kv.Key.Destroyed;
                if (gone) { if (dead == null) dead = new List<Pawn>(); dead.Add(kv.Key); }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); }

        public static string Report()
        {
            return "G06 进入=" + calls + "｜跳过=" + skips + "（其中同族=" + leaveSkips + "）｜主挂载点放行并记账=" + passes + "｜同族进入=" + leaveCalls + "｜实际换主清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G06 进入=" + calls + "｜跳过=" + skips + "（其中同族=" + leaveSkips + "）｜主挂载点放行并记账=" + passes +
                "｜同族进入=" + leaveCalls + "｜实际换主清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}