using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G02 · 工作提供者全表扫描的负结果记忆
    //
    // 本模块消除的成本：
    
    //                 （emergency 时用 Emergency 表，原版 WorkGivers.xml 共 106 条定义）顺序遍历
    //                 全部工作提供者…找不到活则整表扫到底，失败后不留任何树层级负结果缓存或节流
    
    //                 同一思考周期内两个 Work 实例先后各执行一次完整 WorkGiver 扫描链，
    //                 单次思考的工作扫描成本近似翻倍
    //
    // 挂载点：RimWorld.JobGiver_Work::TryIssueJobPackage(Pawn, JobIssueParams)（1.7 返回 ThinkResult）。
    
    
    //   **方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用** ⇒ 跳过它不移动随机数流。
    //
    // 机制：per-pawn 负结果记忆。某 pawn 的任一 Work 实例（emergency 或 normal）本次完整扫描
    //   返回 NoJob 时记一笔；随后**按尝试次数**退避——跳过 SkipAttempts 次完整扫描链，再放行一次。
    //   计数单位刻意不是绝对 game tick：1.7 实测 Pawn::get_UpdateRateTicks→GenTicks::
    //   GetCameraUpdateRate 对动物/镜头外人类/无地图绘制一律返回 15，绝大多数 pawn 的重试节奏就是
    
    //   ⇒ #00050 的"同一思考周期两套 WorkGiver 各扫一遍"被压成一次；#00009 的"失败后无缓存"被补上。
    //
    // 行为等价论证：跳过后写入的 __result = ThinkResult.NoJob，与原方法走完整表扫到底、
    //   一个 workgiver 都没给活时返回的 ThinkResult 逐字段相同（jobInt/sourceNodeInt/tag/fromQueue 全空）。
    //   原方法内除调试日志（受 pawn.jobs.debugLog 门控，本模块在该门打开时一律不介入）
    
    //   找到活的那一次不缓存、永远走原版 ⇒ 唯一的可观察差异是"没找到活时，下一次重扫被延后"。
    // =====================================================================
    [LeanModule("G02", "工作全表扫描负结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G02
    {
        public static ModuleState State;
        public const string ContractId = "G02.A2.workgiver-negative-cache.v1";
        public const string ContractDescription =
            "改什么：小人找工作时，游戏把工作清单（原版 106 条）从头到尾挨个过一遍，一个都没成\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 2 次真正重试仍失败后不再介入，永久放行原链。达上限后该成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "就整表扫完返回\"没活\"，然后下一轮思考原样再扫一遍，失败结果不留任何记忆。主树上\n"
            + "紧急与常规两套工作清单各挂一个工作节点，所以一次思考里常常连着扫两遍。本模块给\n"
            + "\"刚刚把整张工作表扫完且没找到活\"的小人记一笔，**跳过一次完整扫描链**、再放行一次让它\n"
            + "真正重试——退避按\"尝试次数\"计，与重试节拍无关：1.7 实测该节拍对动物与镜头外人类恒为\n"
            + "15 tick，若用绝对节拍窗口会被节奏直接穿透、一次都跳不过（这正是旧实现从未生效的原因）。\n"
            + "本模块针对的两条成本：①\"每次命中即按工作清单全量顺序扫描全部工作提供者…失败后不留\n"
            + "任何树层级负结果缓存或节流\"；②\"两套工作节点在同一思考周期内先后各执行\n"
            + "一次完整扫描链，单次思考的工作扫描成本近似翻倍\"。\n"
            + "好处：被跳过的每一次省下整张工作表的逐条门槛判定与物件/格子扫描（可达性查询在内）。\n"
            + "省下多少取决于工作清单长度与地图规模，本机没有实测数字。\n"
            + "代价：工作真正出现时，小人最多晚**一次尝试**才开始做（按 1.7 实测的该节拍长度折算：动物与\n"
            + "镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类为 2~4 tick ≈ 1/30~1/15 秒）；多小人\n"
            + "竞争同一份工作的先后顺序可能与原版不同。\n"
            + "安全网：找到活的那一次不缓存、永远走原版；调试日志打开时本模块完全不介入；\n"
            + "连续失败到上限强制放行一次完整原版扫描并永久退出，任何人最多连续跳过设定次数。\n" +
            "同靶共存（本模块与 G3528 同挂 RimWorld.JobGiver_Work::TryIssueJobPackage）\n" +
            "  G3528（工作扫描异常兜底限频去重 + 出包失败告警惰性构建与失败目标复位， /  / ）\n" +
            "  在这个靶上**只有 [HarmonyTranspiler]**（打补丁期改 IL：站点 A 插异常去重门、站点 B 插 ErrorOnce 键惰性门，\n" +
            "  并把闭包字段 bestTargetOfLastPriority 复位成 TargetInfo.Invalid），**没有前缀、没有后缀**。\n" +
            "  写集不相交：本模块只写自有的 Table 与 [ThreadStatic] skippedThisCall 与五个计数器，外加 Harmony 的\n" +
            "  __result（宿主方法的返回值，不是宿主字段）—— **对宿主字段零写入**；\n" +
            "  G3528 运行期对宿主侧只写闭包那一个 bestTargetOfLastPriority（且写回的是 1.7 原版 IL 的初值\n" +
            "  TargetInfo.Invalid），并**只读** Verse.Log.usedKeys。两块写集零交集。\n" +
            "  顺序无碍：转译发生在打补丁期、前缀与后缀发生在运行期，两层时序正交，不存在谁先谁后；\n" +
            "  且本靶**活着的模块只有 G02 与 G3528 两个**（N16 / R30 均为 PASS+DENY 或 BLOCK，恒不安装），\n" +
            "  运行期前缀只有本模块这一个 ⇒ 不存在「两条前缀互相截断」的次序问题。\n" +
            "  跳体面：本模块前缀 return false 跳原体时，G3528 那两处站点本就无触发事件（workgiver 根本没被调用 ⇒\n" +
            "  既没有异常可报、也没有空包可惰性构建），且 bestTargetOfLastPriority 所在闭包是**逐次调用新建**的局部对象 ⇒\n" +
            "  属「不动作」而不是「动作错」，G3528 的 Seen 去重表不漏记、也不会被本模块的跳体打断。\n" +
            "  反向不扰动：G3528 的失败目标复位可能把原体的 NoJob 变成有效结果，本模块后缀据此把该 pawn 从 Table 里\n" +
            "  清掉（不缓存负结果），方向比原来更保守，不会给出过期判定。\n" +
            "  ⇒ 判「A 可共存」。⚠ 同靶共存豁免已登记于 Core.cs 的 CoexistExemptions：\"G02,G3528\"（1 个目标）。\n";

        // 退避次数与硬上界（单位=次；按尝试次数计，与 pawn 重试节拍无关）。
        
        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 2;
        private const int CapEntries = 20000;
        private const int PruneEvery = 256;

        private struct Rec { public int SkipLeft; public int Consecutive; }

        private static readonly Dictionary<Pawn, Rec> Table = new Dictionary<Pawn, Rec>(RefEq.Instance);
        [ThreadStatic] private static bool skippedThisCall;
        private static long calls, skips, passes, clears, faults;

        // 跨图求职补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool CrossMapPresent = DetectCrossMap();

        private static bool DetectCrossMap()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G02", e); asmName = null; }
                    if (asmName == "VehicleMapFramework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G02", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "Patch_JobGiver_Work_TryIssueJobPackage") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }
        // ★ RimLean 特敏探针：Slot=manifest行号（61）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 58;

        private sealed class RefEq : IEqualityComparer<Pawn>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage",
                new[] { typeof(Pawn), typeof(JobIssueParams) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver",
                    new[] { typeof(Pawn), typeof(WorkGiver) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G02要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G02仅在宿主代际 1.7 上验证过";
            if (Targets().Length != 1) return "G02原JobGiver_Work.TryIssueJobPackage签名缺失";
            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G02原JobGiver_Work.PawnCanUseWorkGiver签名缺失";
            int n = FieldAnchor(Targets()[0], typeof(WorkGiver), "def");
            if (n != 9) return "G02原TryIssueJobPackage的WorkGiver.def锚点数=" + n + "，要求9";
            return null;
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
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, JobIssueParams jobParams, ref ThinkResult __result)
        {
            skippedThisCall = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (CrossMapPresent) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                Pawn p = pawn;
                if (p == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (p.jobs != null && p.jobs.debugLog) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 调试日志开着就完全不介入
                Rec rec;
                if (!Table.TryGetValue(p, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;                 // 只扣计数：不写 FailTick、不累加 Consecutive
                Table[p] = rec;
                skips++;
                skippedThisCall = true;
                __result = ThinkResult.NoJob;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e) { faults++; skippedThisCall = true; Gate.Block(State, "G02.扫描门/" + Gate.Desc(e)); __result = ThinkResult.NoJob; return false; }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, ThinkResult __result, bool __runOriginal)
        {
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) return;
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (CrossMapPresent) return;
            try
            {
                Pawn p = pawn;
                if (p == null) return;
                if (__result.IsValid) { if (Table.Remove(p)) clears++; return; }
                passes++;
                Rec rec;
                Table.TryGetValue(p, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[p] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G02.记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<Pawn> dead = null;
            foreach (KeyValuePair<Pawn, Rec> kv in Table)
            {
                Pawn p = kv.Key;
                bool gone = p == null;
                if (!gone) { try { gone = p.Destroyed; } catch (Exception e) { Probe.ReportException(Slot, "G02", e); gone = true; } }
                if (gone) { if (dead == null) dead = new List<Pawn>(); dead.Add(p); }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); }

        public static string Report()
        {
            return "G02 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes + "｜找到活清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G02 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes +
                "｜找到活清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}