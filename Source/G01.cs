using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G01 · 无业/空转 pawn 求职重试有界等待
    //
    
    
    //                 没有工作的 pawn 会以接近每 tick 的频率反复走完整求职链：
    
    
    
    //                 每个 tick 间隔直调 TryFindAndStartJob→DetermineNextJob。
    
    
    
    //                    此前的判定曾误记为已消除，但当时缺少依据；
    
    //                    补丁目标 = TryFindAndStartJob + DetermineNextJob，正是该优化点涉及的后两个方法。
    //                    同一组方法的 IL 形态也已独立复算过。
    //
    // ── 补充挂载点：DetermineNextJob 进入 Targets() ────────────
    
    
    
    
    // ⇒ CheckForJobOverride **一次都不经过** TryFindAndStartJob，它直接调 DetermineNextJob。
    
    //   DetermineNextJob 同时是 EndCurrentJob / 作业到期等链的入口，故一并纳入。
    //
    // 挂载点（两个）：
    //   ① Verse.AI.Pawn_JobTracker::TryFindAndStartJob()   —— 无参，1.7 返回 void
    //   ② Verse.AI.Pawn_Tracker::DetermineNextJob(ref ThinkTreeDef, bool) —— 1.7 返回 ThinkResult
    
    
    //
    
    //   call DetermineNextJob x1，**方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random
    //   调用** ⇒ 跳过它不会移动全局随机数流。
    //
    // ── 为什么两个挂载点共用一张 per-pawn 表却不会重复记账 ────────────────────
    
    //   而非并列。若两者各自完整跑一遍前缀/后缀，一次 TFSJ 调用会把 Consecutive 累加 **两次**、
    //   SkipLeft 扣 **两次**，三振阀两倍速耗尽。
    // 因此引入链归属标记（ThreadStatic chainOwner）：
    //   chainOwner==0 ⇒ 当前没有任何求职链在栈上 ⇒ 本次进入的前缀**拥有**本链
    //   拥有者置 chainOwner 为自己的编号；嵌套进入的前缀发现 chainOwner!=0 ⇒ 立刻 return true，
    //   **既不扣 SkipLeft 也不记账**；只有拥有者的后缀做一次记账并释放 chainOwner。
    //   于是「一条求职链 ⇒ 至多一次 SkipLeft 扣减 + 至多一次 Consecutive 累加」，恒成立。
    // 释放时机覆盖全部出口：跳过时（后缀可能不跑）由前缀自己清、放行时由后缀清；
    //   宿主方法抛异常导致后缀缺失时，残留的 chainOwner 会在下一次调用时被读成
    //   「嵌套」而让位一次（多跑一次原版求值，方向安全），随后由该次后缀释放——自愈。
    //   ⚠ 2026-10-14 修正：两个后缀的释放条件已从 `owns && chainOwner==N` 改为**无条件**
    //   `chainOwner==N`。原条件在「宿主抛异常 ⇒ 后缀缺失 ⇒ 标记永久残留」时会永久卡死
    //   ⇒ 外层挂载点再也不会跳过 ⇒ 机制静默失效（与先前 WaitTicks 缺陷同一类）。
    // 两个挂载点各自的"是否跳过"用独立的 ThreadStatic 标记，避免互相覆盖。
    //
    // 机制：per-pawn 负结果记忆。某 pawn 上一次完整求职求值返回无 job（curJob 仍为 null）时记
    //   一笔；随后**按尝试次数**退避——跳过 SkipAttempts 次完整尝试链，再放行一次让它真正重试。
    //   计数单位刻意不是绝对 game tick：1.7 实测 Pawn::get_UpdateRateTicks→GenTicks::
    //   GetCameraUpdateRate 对动物、镜头外人类、无地图绘制/不在当前地图一律返回 15，即绝大多数
    //   pawn 的重试节奏就是 15 tick，任何 ≤10 的绝对 tick 窗口都会被下一次尝试直接穿透（旧实现在
    //   这些 pawn 上一次都没跳过，却对外申报已消除该成本）。
    //   连续失败计数达上限即强制放行一次原版全链 ⇒ **硬上界**：任何 pawn 最多连续跳过
    //   MaxConsecutive 次，之后必跑一次完整原版求值。计数或上限任一异常 → 一律放行。
    //
    // 行为等价（跳过 DetermineNextJob 路径）：
    //   ① 返回值：取 1.7 IL 递归闸分支自己写的那个值 —— Verse.AI.ThinkResult::NoJob
    //      （IL 实测 declaring type = Verse.AI.ThinkResult，get_NoJob 为 assembly 级静态）。
    //      解析不到就在 Validate 里直接判失败、不启用本模块，绝不拿 default(ThinkResult) 顶替。
    //   ② out 参数 tree：1.7 原递归闸分支写的是 null ⇒ 本模块同样写 null，逐字一致。
    //   ③ determiningNextJob 字段：原版只在方法体内置位/复位；跳过时方法体从未进入，
    //      该字段保持原值不变（它只是重入闸，观察者只在体内读）⇒ 不可观察差异。
    //   ④ 随机流：1.7 实测两个挂载点的方法体内均无 Rand 调用 ⇒ 跳过不移动全局随机数流。
    //   ⑤ 异常：DetermineNextJob 前缀异常时 **放行原版**（fail-open），不做半截替换；
    //      两个前缀异常时均放行原版（fail-open），Block 仅记录自停用、当次交还原生全链。
    //
    // 不做的事：不改常驻树 30 tick 节拍、不改 JobGiver_Work 扫描、不改任何宿主字段或静态状态、
    //   不用转译器、不加锁、不写宿主状态。
    // =====================================================================
    [LeanModule("G01", "无业pawn求职重试有界等待", 2, HostGen.V17), HarmonyPatch]
    public static class G01
    {
        public static ModuleState State;
        public const string ContractId = "G01.A2.jobless-retry-bounded-wait.v1";
        public const string ContractDescription =
            "改什么：小人身上没有工作时，游戏本来每个节拍都把常驻思考树与主思考树完整重走一遍；\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 3 次真正重试仍失败后不再介入，永久放行原链。达上限后该成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "找不到工作就下一次尝试立刻再走一遍，中间没有任何退避。本模块给\"刚刚整链求值过、\n"
            + "且没找到工作\"的小人记一笔，**跳过一次完整尝试链**、再放行一次让它真正重试——退避按\n"
            + "\"尝试次数\"计，与小人重试节拍无关：1.7 实测该节拍对动物与镜头外人类恒为 15 tick，若改用\n"
            + "绝对节拍窗口会被节奏直接穿透、一次都跳不过（这正是旧实现从未生效的原因）。\n"
            + "\n"
            + "挂载点有两处：一是没有工作时才会走的 TryFindAndStartJob，二是求职链内部真正干活的\n"
            + "DetermineNextJob。1.7 实测\"作业结束与到期触发\"那条路（CheckForJobOverride）**根本不经过**\n"
            + "TryFindAndStartJob、而是直接调 DetermineNextJob，所以只挂前者对这条路径等于零覆盖；\n"
            + "现在两处都在拦截，同一个小人共用同一张记录表。\n"
            + "两处是**嵌套**调用关系（前者会调用后者），所以本模块保证一条求职链里只有最外层那一处\n"
            + "扣退避次数、记一次失败；内层那次看见外层已在记账就直接放行，不会把同一个失败数两遍。\n"
            + "好处：被跳过的每一次都省下整条常驻树＋主树求值（含链尾的工作全表扫描）。省下多少取决于\n"
            + "实际连续空转长度，本机没有实测数字。\n"
            + "代价：真正出现新工作或新危险时，小人最多晚**一次尝试**才开始动作（按 1.7 实测的该节拍长度\n"
            + "折算：动物与镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类为 2~4 tick ≈ 1/30~1/15 秒）。\n"
            + "工作竞争先后顺序因此可能与原版不同。\n"
            + "安全网：任一前置条件读不到、记录异常、或连续失败达上限，一律立即放行原版全链；\n"
            + "本模块只跳过\"刚刚失败过\"的重试，不碰常驻树节拍、不碰工作扫描、不改任何宿主字段。";

        // ── 退避次数与硬上界（单位=次；按尝试次数计，与 pawn 重试节拍无关）────────
        
        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 3;
        private const int CapEntries = 20000;
        private const int PruneEvery = 256;

        private struct Rec { public int SkipLeft; public int Consecutive; }

        private static readonly Dictionary<Pawn, Rec> Table =
            new Dictionary<Pawn, Rec>(RefEq.Instance);

        // 链归属：0=无链 1=TryFindAndStartJob 拥有 2=DetermineNextJob 拥有
        [ThreadStatic] private static int chainOwner;
        [ThreadStatic] private static bool tfsjOwns;
        [ThreadStatic] private static bool dnjOwns;
        [ThreadStatic] private static bool skippedTfsjThisCall;
        [ThreadStatic] private static bool skippedDnjThisCall;

        private static bool noJobOk;
        private static ThinkResult NoJobValue;
        private static long calls, skips, passes, clears, faults;
        private static long dnjCalls, dnjSkips, dnjPasses;
        // ★ RimLean 特敏探针：Slot=manifest行号（60）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 59;

        private sealed class RefEq : IEqualityComparer<Pawn>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase a = AccessTools.Method(typeof(Pawn_JobTracker), "TryFindAndStartJob");
            MethodBase b = AccessTools.Method(typeof(Pawn_JobTracker), "DetermineNextJob",
                new[] { typeof(ThinkTreeDef).MakeByRefType(), typeof(bool) });
            List<MethodBase> l = new List<MethodBase>(2);
            if (a != null) l.Add(a);
            if (b != null) l.Add(b);
            return l.ToArray();
        }
        // ── 靶声明从类级改为方法级（已坐实原声明存在缺陷） ──────────
        // 根因：类级 [HarmonyTargetMethods] 返 2 个靶，而容器里有 4 个补丁方法。
        // Harmony 会把容器内**全部**补丁方法套到**每一个**靶上，于是 PrefixDetermine
        // 被套到 0 参的 TryFindAndStartJob 上 → "No parameter at requested index __0"，
        
        // 修法：去掉类级 TargetMethods，改由每个补丁方法各自用方法级 [HarmonyPatch] 声明自己的靶。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        // ⚠ 修法已实测：PATCHED-OK count=2（基线为 ArgumentException）。

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(Pawn_JobTracker), "CheckForJobOverride",
                    new[] { typeof(float), typeof(bool) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G01要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G01仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t.Length != 2) return "G01原TryFindAndStartJob/DetermineNextJob签名缺失（要求2个）";
            MethodBase[] w = Watches();
            if (w.Length != 1 || w[0] == null) return "G01原Pawn_JobTracker.CheckForJobOverride(float,bool)签名缺失";

            // 锚点断言：在 1.7 方法体上数 Pawn_JobTracker::pawn 这个字段记号的字节出现数，必须逐字等于
            // 离线实测值。任何一个对不上即本模块 Block（fail-closed），不做半截替换。
            int n0 = AnchorCount(t[0], typeof(Pawn_JobTracker), "pawn");
            if (n0 != 3) return "G01原TryFindAndStartJob的pawn字段锚点数=" + n0 + "，要求3";
            
            // 数字既不稳又无意义 ⇒ 这里改用**调用记号**锚：常量思考树那次求值必须逐字出现 1 次。
            // 这是本模块赖以成立的那一步（双思考根的常驻树那一根），少一次就说明 1.7 已改写该方法。
            MethodInfo constTree = AccessTools.Method(typeof(Pawn_JobTracker), "DetermineNextConstantThinkTreeJob");
            if (constTree == null) return "G01无法解析Pawn_JobTracker.DetermineNextConstantThinkTreeJob()";
            int n1 = CallAnchor(t[1], constTree);
            if (n1 != 1) return "G01原DetermineNextJob的DetermineNextConstantThinkTreeJob调用数=" + n1 + "，要求1";

            // NoJob 解析：ThinkResult.get_NoJob 是 assembly 级静态，源码不可直接引用。
            // 解析不到 ⇒ 本模块不启用（绝不拿 default(ThinkResult) 顶替跳过时的返回值）。
            try
            {
                MethodInfo g = AccessTools.Method(typeof(ThinkResult), "get_NoJob", Type.EmptyTypes);
                if (g == null) return "G01无法解析Verse.AI.ThinkResult.get_NoJob()（跳过路径返回值不可得）";
                object v = g.Invoke(null, null);
                if (!(v is ThinkResult)) return "G01解析ThinkResult.get_NoJob()返回值类型异常";
                NoJobValue = (ThinkResult)v;
                noJobOk = true;
            }
            catch (Exception e) { return "G01解析ThinkResult.get_NoJob()失败/" + Gate.Desc(e); }
            return null;
        }

        // 元数据记号字节序列在已加载方法体里的出现次数。token 取自同一个已加载程序集 ⇒ 自洽。
        private static int AnchorCount(MethodBase host, Type owner, string fieldName)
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

        
        // 「opcode 后紧跟 4 字节 token」的指令（与 G10::CountToken 同款）。裸字节扫描会把
        // 恰好落在指令中间的 token 字节也数进来，确定性差，故新锚一律走 opcode 判定。
        private static int CallAnchor(MethodBase host, MethodInfo callee)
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

        // ── 挂载点①：TryFindAndStartJob（无参，void）──────────────────────────
        [HarmonyPatch(typeof(Pawn_JobTracker), "TryFindAndStartJob")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool PrefixTryFind(Pawn ___pawn)
        {
            skippedTfsjThisCall = false;
            tfsjOwns = (chainOwner == 0);
            if (tfsjOwns) chainOwner = 1;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                Pawn p = ___pawn;
                if (p == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (p.CurJob != null) { if (meter) ModuleProbe.Miss(Slot); return true; }         // 有活在手 ⇒ 原版路径，不介入
                if (!tfsjOwns) { if (meter) ModuleProbe.Miss(Slot); return true; }                // 内层链已有人记账 ⇒ 本层不再扣计数
                Rec rec;
                if (!Table.TryGetValue(p, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;                 // 只扣计数：不累加 Consecutive
                Table[p] = rec;
                skips++;
                skippedTfsjThisCall = true;
                chainOwner = 0;                                 // 跳过 ⇒ 后缀可能不跑 ⇒ 自己释放
                if (meter) ModuleProbe.Hit(Slot); return false;                                   // 跳过整条求职链
            }
            catch (Exception e)
            {
                faults++;
                skippedTfsjThisCall = true;
                chainOwner = 0;
                Gate.Block(State, "G01.重试门/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(Pawn_JobTracker), "TryFindAndStartJob")]
        [HarmonyPostfix]
        private static void PostfixTryFind(Pawn_JobTracker __instance, Pawn ___pawn)
        {
            bool owns = tfsjOwns;
            tfsjOwns = false;
            // ⚠ 修正说明（原驳回理由不成立）：
            //   原来写的是 `if (owns && chainOwner == 1)`。但 PrefixTryFind 有 **6 条
            //   `return true` 的早退路径**都不释放标记，全部依赖本后缀；而宿主方法一旦抛异常，
            //   Harmony **不会**跑后缀 ⇒ chainOwner 永久卡在 1 ⇒ 之后每次 `tfsjOwns == false`
            //   ⇒ 外层挂载点再也不会跳过 ⇒ **机制永久死掉**（与先前 WaitTicks 缺陷同一类）。
            //   改为**无条件释放**：本后缀就是本挂载点设置 chainOwner 的对称出口，
            //   上一次异常残留的标记也会在这一次被清掉（多跑一次原版求值，方向安全）。
            if (chainOwner == 1) chainOwner = 0;
            if (!owns) return;                              // 内层：不重复记账
            // skippedThisCall 兜底：无论宿主 Harmony 版本在"前缀跳过"时是否仍跑后缀，
            // 被跳过的这一次都不得记账，否则空转小人的窗口会被无限续期、永远不再重跑原链。
            bool wasSkipped = skippedTfsjThisCall;
            skippedTfsjThisCall = false;
            if (wasSkipped) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                Pawn p = ___pawn;
                if (p == null) return;
                if (__instance != null && __instance.curJob != null)
                {
                    if (Table.Remove(p)) clears++;
                    return;
                }
                passes++;
                Rec rec;
                Table.TryGetValue(p, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[p] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G01.记账/" + Gate.Desc(e)); }
        }

        // ── 挂载点②：DetermineNextJob(ref ThinkTreeDef, bool) → ThinkResult ──
        // 1.7 上该方法是 Private；参数按位置绑定：__0 = ref thinkTree，__1 = ignoreQueue。
        // ⚠ 方法级 [HarmonyPatch] 这里只给「类型 + 方法名」，不带参数类型：
        //   C# attribute 参数是常量表达式，**无法**表达 typeof(X).MakeByRefType()（编译器报 CS0182）。
        //   之所以安全：实测（真程序集反射）Pawn_JobTracker 上 DetermineNextJob 与 TryFindAndStartJob
        //   各只有 **1 个**声明重载，按名解析无歧义；且 Validate() 已把本模块锁死在宿主代际 1.7。
        [HarmonyPatch(typeof(Pawn_JobTracker), "DetermineNextJob")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool PrefixDetermine(ref ThinkTreeDef __0, bool __1, ref ThinkResult __result, Pawn ___pawn)
        {
            skippedDnjThisCall = false;
            dnjOwns = (chainOwner == 0);
            if (dnjOwns) chainOwner = 2;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!noJobOk) { if (meter) ModuleProbe.Miss(Slot); return true; }                     // NoJob 不可得 ⇒ 放行（Validate 已拦，这里兜底）
                dnjCalls++;
                if (!dnjOwns) { if (meter) ModuleProbe.Miss(Slot); return true; }                     // 外层 TryFindAndStartJob 已记账 ⇒ 本层让位
                Pawn p = ___pawn;
                if (p == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (p.CurJob != null) { if (meter) ModuleProbe.Miss(Slot); return true; }             // 有活在手 ⇒ 原版路径，不介入
                Rec rec;
                if (!Table.TryGetValue(p, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }            // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;               // 只扣计数：不累加 Consecutive
                Table[p] = rec;
                dnjSkips++;
                skippedDnjThisCall = true;
                
                __0 = null;
                __result = NoJobValue;
                chainOwner = 0;                                // 跳过 ⇒ 后缀可能不跑 ⇒ 自己释放
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                faults++;
                skippedDnjThisCall = true;
                chainOwner = 0;
                Gate.Block(State, "G01.DetermineNextJob门/" + Gate.Desc(e));
                return true;                                   // 异常 ⇒ 放行原版，不做半截替换
            }
        }

        [HarmonyPatch(typeof(Pawn_JobTracker), "DetermineNextJob")]
        [HarmonyPostfix]
        private static void PostfixDetermine(Pawn_JobTracker __instance, Pawn ___pawn)
        {
            bool owns = dnjOwns;
            dnjOwns = false;
            if (chainOwner == 2) chainOwner = 0;    // 同上：无条件释放，防止宿主异常后标记永久残留
            if (!owns) return;                              // 嵌套在内层链里 ⇒ 不重复记账
            bool wasSkipped = skippedDnjThisCall;
            skippedDnjThisCall = false;
            if (wasSkipped) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                Pawn p = ___pawn;
                if (p == null) return;
                if (__instance != null && __instance.curJob != null)
                {
                    if (Table.Remove(p)) clears++;
                    return;
                }
                dnjPasses++;
                Rec rec;
                Table.TryGetValue(p, out rec);
                rec.SkipLeft = SkipAttempts;
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[p] = rec;
                if ((dnjPasses & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G01.DetermineNextJob记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<Pawn> dead = null;
            foreach (KeyValuePair<Pawn, Rec> kv in Table)
            {
                Pawn p = kv.Key;
                bool gone = p == null;
                if (!gone) { try { gone = p.Destroyed; } catch (Exception e) { Probe.ReportException(Slot, "G01", e); gone = true; } }
                if (gone) { if (dead == null) dead = new List<Pawn>(); dead.Add(p); }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); chainOwner = 0; tfsjOwns = false; dnjOwns = false; }

        public static string Report()
        {
            return "G01 TFSJ进入=" + calls + "｜TFSJ跳过=" + skips + "｜TFSJ放行并记账=" + passes + "｜DNJ进入=" + dnjCalls + "｜DNJ跳过=" + dnjSkips + "｜DNJ放行并记账=" + dnjPasses + "｜有活清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G01 TFSJ进入=" + calls + "｜TFSJ跳过=" + skips + "｜TFSJ放行并记账=" + passes +
                "｜DNJ进入=" + dnjCalls + "｜DNJ跳过=" + dnjSkips + "｜DNJ放行并记账=" + dnjPasses +
                "｜有活清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}