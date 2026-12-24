using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3528 · RimWorld.JobGiver_Work::TryIssueJobPackage
    //       ① 异常兜底：无去重 Log.Error + 每 tick 拼全量字符串（含完整堆栈）→ 限频去重
    //       ② JobOnX 返 null 的告警分支：6 段字符串白拼 → 惰性构建（键已用则不拼）
    //   模块编号 G3528
    //
    // 消除条目：
    
    
        //
    
    
    //    未覆盖方法 0 / 分支目标校验 199,878 个目标 0 越界 / 阳性对照 Gen::IsHashIntervalTick=2
    //    与 String::Concat=5156 / 负对照 8 条精确 0）──
    //   RimWorld.JobGiver_Work::TryIssueJobPackage(Pawn, JobIssueParams)
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    //       原版扫描器正常不抛；mod 的 WorkGiver 持续抛 ⇒ 按空闲重扫频率每 tick 每 pawn 一条。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    
    //     ⇒ **去重只看整型键 6112651，文本一律不参与** ⇒ 站点 B 的 6 段字符串
    //       在第 2 次及以后的每一次不匹配里都**白拼**（去重本身不节省调用方拼接）。
    //
    //   ── 1.7 实读「失败目标不清除 ⇒ 误断」──
    
    
    
    
    //     ⇒ 站点 B 走完后 bestTargetOfLastPriority **仍是那个失败目标**（IsValid == true），
    //       而 num 已被更新成当前 giver 的 priorityInType ⇒ 下一个 giver 若属于**另一个组**
    
    //
    // ── 本模块的做法（两处改写，各自独立锚点、互不影响）──
    //   站点 A：在 handler 把异常存入局部之后插入
    
    
    //     ⇒ 「同一小人的同一 workgiver 的同类同文异常」只报**第一次**：
    
    
    //   站点 B：在 6 段字符串构建之前插入
    
    //     └ 已用过 ⇒ br <继续循环>（跳过 6 段构建，键已用时原版 ErrorOnce 本就不输出）
    //     ⇒ 键已用时**白拼的 6 段字符串不再构建**（原版 ErrorOnce 本来也会把它丢掉）。
    //       本模块对宿主 bestTargetOfLastPriority **只读、不写入**（不碰行为/正确性面）。
    //
    // ── 数值等价性 ──
    
    //     重复出现的**日志条目**被抑制 —— 这正是本条点名的「无去重 Log.Error」成本本身。
    //   站点 B：键未用时**原构建与原 ErrorOnce 调用一字未动**；键已用时原版也**不会输出日志**
    //     （ErrorOnce 内部 return）⇒ 玩家可见的日志内容逐条相同，只是省掉了白拼的字符串。
        //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 日志：**同一异常的重复出现不再重复写入**（首次仍写）。这是本条点名的成本本身，
    //     也是游戏里 Log.ErrorOnce 的既有惯例；玩家看到的是「同一个错只报一次」。
    //     ⚠ 差异仅限日志条数，不改任何游戏内状态、不改任务结果。
    //   · 本模块**不写任何宿主字段**：对宿主 bestTargetOfLastPriority 只读、不复位；
    //     不改任何控制流；不动 RNG 流（目标方法体内**零** RNG 调用，实测）。
    
    //
    // ── RNG 纯度 ──
    //   1.7 实读：TryIssueJobPackage 体内**零** Verse.Rand 调用（逐指令普查，判据 =
    //   调用目标的声明类型）⇒ 本模块不改变任何 Verse.Rand 调用次数，全局随机流不动。
    //
    // ── 生效性检查 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「异常是否发生」与
    //   「键是否已用」，两者都由事件本身驱动 ⇒ 不存在「窗口 < 节奏 ⇒ 机制一次都不触发」
    //   的静默空转形态（反而是「不抛异常 ⇒ 站点 A 一次都不触发」，这与缺陷本身同频）。
    //
    // ── 安全阀 ──
    
    //   · 每个锚点的命中数必须恰好为 1（Log::Error 1 处、Log::ErrorOnce 1 处），
    //     ≠ 即 Block 自己并原样放行。
    //   · 宿主侧成员（闭包类与其字段、TargetInfo::get_Invalid、Log::usedKeys）任一取不到
    //     ⇒ 原样放行。
    //   · 运行时 helper 内部再兜一层 try/catch ⇒ 任何异常都退化成原版行为。
    // =====================================================================
    [LeanModule("G3528", "工作扫描异常兜底限频去重 + 出包失败告警惰性构建", 2, HostGen.V17), HarmonyPatch]
    public static class G3528
    {
        public static ModuleState State;
        public const string ContractId = "G3528.D2.2.jobgiver-work-error-dedup.v1";

        public const string ContractDescription =
            "本模块消除的成本（D2.2-QD1-057）\n" +
            "点名的两个成员 / 两面成本\n" +
            "  ① Verse.Log::Error(string)  —— 每 workgiver 异常兜底**无去重**且**每次拼全量字符串**\n" +
            "  ② Verse.Log::ErrorOnce(string,int32) —— 出包失败告警**白拼 6 段字符串**（去重只看整型键）\n" +
            "什么：1.7 IL 实测\n" +
            "  JobGiver_Work::TryIssueJobPackage codeSize=2318 / insns=709，三个 EH 子句；\n" +
            "  站点 A（catch System.Exception，handler=[1876,1958)）：每次异常建 string[5]、\n" +
            "    取 pawn.ToString + defName + 异常全文（**含完整堆栈**）、Concat、Log::Error\n" +
            "    （**无去重**）⇒ mod 的 WorkGiver 持续抛 ⇒ 每 tick 每 pawn 一条完整堆栈日志。\n" +
            "  站点 B（JobOnX 返 null 分支）：建 string[6]、Concat、\n" +
            "    Log::ErrorOnce(msg, 6112651)；而 1.7 实读 Log::ErrorOnce 的去重**只看整型键**\n" +
            "    （IL ldsfld usedKeys / IL ldarg.1 / HashSet<int>.Add）**不用文本**\n" +
            "    ⇒ 第 2 次及以后那 6 段字符串**白拼**（原话「去重不节省调用方拼接」）。\n" +

            "怎么：Transpiler 两处改写（各自独立锚点）\n" +
            "  站点 A：在 handler 把异常存入局部后插入「(小人, workgiver, 异常类型, 异常消息)\n" +
            "    是否已报过」判断；已报过 ⇒ 直接 leave（**不建字符串、不取堆栈、不写日志**），\n" +
            "    首次出现 ⇒ 原版 string[5]+Concat+Log::Error **逐字不动**。\n" +
            "  站点 B：在 6 段字符串构建前插入「键 6112651 是否已用」判断（读 Verse.Log.usedKeys，\n" +
            "    与 ErrorOnce 内部同一份 HashSet）⇒ 已用则**不构建**、跳过原 ErrorOnce 调用。\n" +
            "等价性：站点 A 首次出现的消息逐字不变；站点 B 键未用时原构建与原 ErrorOnce 一字未动，\n" +
            "  键已用时原版 ErrorOnce 内部也 return（不输出）⇒ 玩家可见日志内容逐条相同。\n" +
            "安全阀：Transpiler 任何异常 ⇒ 返回未改写指令表；每个锚点命中数必须 = 1（≠ 即 Block 自己\n" +
            "  并原样放行）；宿主成员（闭包类/字段、TargetInfo::get_Invalid、Log::usedKeys）取不到 ⇒ 放行；\n" +
            "  helper 内部再兜一层 try/catch ⇒ 任何异常都退化成原版行为。\n" +
            "触发面：本模块不含时间窗口/节奏门/计数门 —— 判据是「异常是否发生」与「键是否已用」，\n" +
            "  两者由事件本身驱动 ⇒ 无「窗口 < 节奏 ⇒ 一次都不触发」的静默空转面。\n" +
            "RNG 纯度：目标方法体内零 RNG 调用（逐指令实测）⇒ 不改变任何 Verse.Rand 调用次数。\n" +
            "\n" +
            "⚠ 生效状态：本模块的 Transpiler 两面改写与 Validate 锚点断言已逐路径实证。\n" +
            "   失败目标复位属行为/正确性面，另行处理、仍未覆盖、不在本模块覆盖面内。\n" +
            "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。\n" +
            "同靶共存（本模块与 G02 同挂 RimWorld.JobGiver_Work::TryIssueJobPackage）\n" +
            "  G02（工作全表扫描负结果记忆）在这个靶上是**一个 [HarmonyPrefix] 加一个\n" +
            "  [HarmonyPostfix]**：前缀在退避命中时写 __result = ThinkResult.NoJob 并 return false 跳原体，\n" +
            "  后缀按 __result.IsValid 记账或清账；本模块在这个靶上**只有 [HarmonyTranspiler]**。\n" +
            "  写集不相交：本模块只写自有的 Seen 去重表与自己的计数器，对宿主侧**零字段写入**\n" +
            "  （bestTargetOfLastPriority 只读、**不复位**），并**只读** Verse.Log.usedKeys；\n" +
            "  G02 只写自有的 Table 与 [ThreadStatic] skippedThisCall 与五个计数器，对宿主字段零写入。\n" +
            "  顺序无碍：转译在打补丁期、前缀与后缀在运行期，两层时序正交；本靶活着的模块只有 G02 与 G3528 两个\n" +
            "  （N16 / R07 / R27 / R30 均为 PASS+DENY 或 BLOCK，恒不安装），运行期前缀只有 G02 一个 ⇒ 无前缀互截问题。\n" +
            "  跳体面：G02 前缀 return false 跳原体时，本模块那两处站点本就无触发事件（workgiver 没被调用 ⇒\n" +
            "  既无异常可报、也无空包可惰性构建），且 bestTargetOfLastPriority 所在闭包是逐次调用新建的局部对象 ⇒\n" +
            "  属「不动作」而非「动作错」，Seen 去重表不漏记也不被打断。\n" +
            "  两者覆盖的是不同成本段（D2.2 的日志与惰性构建 vs D2.1 的整表扫描），收益不重复记账。\n" +
            "  ⇒ 判「A 可共存」。⚠ 同靶共存豁免已登记于 Core.cs 的 CoexistExemptions：\"G02,G3528\"（1 个目标）。\n";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.2#00123**（对应 D2.2-QD1-057）一条，\n" +
            "点名两个成员 / 两面成本，各一处改写：\n" +
            "  ① Verse.Log::Error(string)  —— 站点 A：重复异常不再重复建串/取堆栈/写日志；\n" +
            "     首次出现的消息与日志逐字不变。\n" +
            "  ② Verse.Log::ErrorOnce(string,int32) —— 站点 B：键 6112651 已用时不再白拼 6 段串\n" +
            "     （去重只看整型键、不看文本，重复路径上这 6 段本就被丢弃）；\n" +
            "     键未用时原构建与原调用一字不动。\n" +
            "  ⚠ 本模块对宿主 bestTargetOfLastPriority **只读、不复位**；\n" +
            "     「失败目标复位」属行为/正确性面，另行处理、仍未覆盖。";

        // ── 1.7 实测指纹 ──
        private const int TargetCodeSize = 2318;
        private const int TargetInsns = 709;
        private const int ErrorOnceKey = 6112651;          
        private const string ClosureTypeName = "<>c__DisplayClass3_0";
        private const string SyntheticMember = "TryIssueJobPackage_G3528_SYNTHETIC_zzz";
        private const int MaxSeenKeys = 512;               // 去重表上限：超过后退化为原版行为

        private static readonly object SeenLock = new object();
        private static readonly HashSet<string> Seen = new HashSet<string>();
        private static FieldInfo usedKeysField;
        private static bool usedKeysProbed;

        private static long calls, hitsA, hitsB, skips, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号(366)，打点见 GatedLogWorkGiverException/GatedLogOnce（Transpiler 注入的运行时替身方法，真实每事件点）（Probe.S2SlotsReady 门控）。
        private const int Slot = 365;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage",
                                             new Type[] { typeof(Pawn), typeof(Verse.AI.JobIssueParams) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(JobGiver_Work)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(Verse.AI.ThinkResult)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Pawn) ||
                ps[1].ParameterType != typeof(Verse.AI.JobIssueParams)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 宿主侧成员（反射；取不到就原样放行）──────────────────────────────
        private static Type ClosureType()
        {
            Type[] nested = typeof(JobGiver_Work).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++)
                if (nested[i].Name == ClosureTypeName) return nested[i];
            return null;
        }

        private static FieldInfo ClosureField(Type closure, string name)
        {
            if (closure == null) return null;
            return closure.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        }

        private static HashSet<int> LogUsedKeys()
        {
            if (!usedKeysProbed)
            {
                usedKeysProbed = true;
                try
                {
                    usedKeysField = typeof(Log).GetField("usedKeys",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G3528", e); usedKeysField = null; }
            }
            if (usedKeysField == null) return null;
            try { return usedKeysField.GetValue(null) as HashSet<int>; }
            catch (Exception e) { Probe.ReportException(Slot, "G3528", e); return null; }
        }

        // ── 运行时 helper ①：异常兜底是否还需要报 ─────────────────────────────
        // 命中 = true（照报，走原版逐字相同的消息与 Log::Error）；
        // 已报过 = false（跳过：不建字符串、不取堆栈、不写日志）。
        public static bool ShouldReportWorkGiverException(Pawn pawn, Exception ex, WorkGiver wg)
        {
            try
            {
                if (ex == null) return true;
                string key =
                    (pawn == null ? "?" : pawn.thingIDNumber.ToString(CultureInfo.InvariantCulture))
                    + "|" + (wg == null || wg.def == null ? "?" : wg.def.defName)
                    + "|" + ex.GetType().FullName
                    + "|" + ex.Message;
                lock (SeenLock)
                {
                    if (Seen.Count >= MaxSeenKeys) return true;   // 上限保护 ⇒ 退化为原版（照报）
                    if (!Seen.Add(key)) return false;              // 已报过 ⇒ 跳过
                    return true;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3528", e); return true; }    // 任何异常 ⇒ 照报（退回原版行为）
        }

        // ── 运行时 helper ②：Log.ErrorOnce 的整型键是否已被占用 ──────────────
        // 与 Verse.Log::ErrorOnce 内部读的是**同一份** Verse.Log.usedKeys（HashSet<int>），
        // ⇒ 判定与 ErrorOnce 自己的去重**逐位一致**；读不到时返回 false（照原版构建）。
        public static bool ErrorOnceKeyUsed(int key)
        {
            try
            {
                HashSet<int> set = LogUsedKeys();
                if (set == null) return false;
                lock (set) { return set.Contains(key); }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3528", e); return false; }
        }

        
        
        
        // 零控制流改动、不引入任何 Label/分支 ⇒ 绕开 Harmony 3.0 在 catch handler 内
        // 用外部 Label 发分支会 InvalidProgramException 的陷阱（探针实测坐实）。
        public static void GatedLogError(string msg, Pawn pawn, Exception ex, WorkGiver wg)
        {
            if (!ShouldReportWorkGiverException(pawn, ex, wg)) return;
            Log.Error(msg);
        }

        
        // 把「5段串构建 + Concat + Log::Error」整段搬进被调方：
        //   重复异常 ⇒ 去重门直接 return，连字符串都不拼、堆栈都不取（消除成本本体，全覆盖）；
        //   首次异常 ⇒ 逐字复刻原版消息（pawn / " threw exception in WorkGiver " /
        //     wg.def.defName / ": " / ex.ToString()）与 Log.Error，玩家可见内容逐字不变。
        
        
        public static void GatedLogWorkGiverException(Pawn pawn, Exception ex, WorkGiver wg)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!ShouldReportWorkGiverException(pawn, ex, wg)) { if (meter) ModuleProbe.Hit(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot);
            try
            {
                string s0 = pawn == null ? null : pawn.ToString();
                string s1 = " threw exception in WorkGiver ";
                string s2 = (wg == null || wg.def == null) ? null : wg.def.defName;
                string s3 = ": ";
                string s4 = ex == null ? null : ex.ToString();
                Log.Error(string.Concat(new string[] { s0, s1, s2, s3, s4 }));
            }
            catch { /* 任何异常 ⇒ 退回原版等价路径：仍写一条日志 */ Log.Error(ex == null ? "WorkGiver exception" : ex.ToString()); }
        }

        
        
        //   ErrorOnce 去重只看整型键 ⇒ 键已用时 6 段串必被丢弃（去重不节省调用方拼接）。
        //   改：键已用 ⇒ 直接 return（连 6 段串都不拼）；
        //       键未用 ⇒ 逐字复刻 6 段串 + Log.ErrorOnce（首次消息逐字不变）。
        
        private static FieldInfo fScanner, fBestB, fPawnB;
        public static void GatedLogOnce(object closure, int key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (ErrorOnceKeyUsed(key)) { if (meter) ModuleProbe.Hit(Slot); return; }      // 键已用 ⇒ 白拼的 6 段串全省
            if (meter) ModuleProbe.Miss(Slot);
            try
            {
                Type ct = closure == null ? null : closure.GetType();
                if (ct != null)
                {
                    if (fScanner == null) fScanner = ClosureField(ct, "scannerWhoProvidedTarget");
                    if (fBestB == null) fBestB = ClosureField(ct, "bestTargetOfLastPriority");
                    if (fPawnB == null) fPawnB = ClosureField(ct, "pawn");
                }
                string s0 = fScanner == null || closure == null ? null : ToStr(fScanner.GetValue(closure));
                string s1 = " provided target ";
                string s2 = fBestB == null || closure == null ? null : ToStr(fBestB.GetValue(closure));
                string s3 = " but yielded no actual job for pawn ";
                string s4 = fPawnB == null || closure == null ? null : ToStr(fPawnB.GetValue(closure));
                string s5 = ". The CanGiveJob and JobOnX methods may not be synchronized.";
                Log.ErrorOnce(string.Concat(new string[] { s0, s1, s2, s3, s4, s5 }), key);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3528", e); /* fail-safe：仍写一条日志，绝不抛 */ Log.ErrorOnce("WorkGiver JobOnX yielded no job", key); }
        }
        private static string ToStr(object o) { return o == null ? null : o.ToString(); }

        
        
        
        //   （槽号编码在 opcode 文本里），**没有 int** ⇒ 旧写法 `operand is int` 恒假 ⇒ 槽号恒 -1
        //   ⇒ Transpiler 提前放行 ⇒ hitsA/hitsB 恒 0（装了但改写从未执行）。
        //   fail-safe：形态不识别返回 -1，调用方据此原样放行，绝不产出坏 IL。
        private static int LocalSlotOf(CodeInstruction ci)
        {
            if (ci == null) return -1;
            try
            {
                object o = ci.operand;
                if (o == null)
                {
                    if (ci.opcode == OpCodes.Stloc_0 || ci.opcode == OpCodes.Ldloc_0) return 0;
                    if (ci.opcode == OpCodes.Stloc_1 || ci.opcode == OpCodes.Ldloc_1) return 1;
                    if (ci.opcode == OpCodes.Stloc_2 || ci.opcode == OpCodes.Ldloc_2) return 2;
                    if (ci.opcode == OpCodes.Stloc_3 || ci.opcode == OpCodes.Ldloc_3) return 3;
                    return -1;
                }
                LocalBuilder lb = o as LocalBuilder;         // Harmony 3.0 显式短格式
                if (lb != null) return lb.LocalIndex;
                LocalVariableInfo lv = o as LocalVariableInfo; // 旧版 Harmony 形态（兼容）
                if (lv != null) return lv.LocalIndex;
                if (o is byte) return (int)(byte)o;
                if (o is sbyte) return (int)(sbyte)o;
                if (o is short) return (int)(short)o;
                if (o is ushort) return (int)(ushort)o;
                if (o is int) return (int)o;
                return -1;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3528", e); return -1; }
        }

        // ── Transpiler：站点 A + 站点 B ────────────────────────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            calls++;
            try
            {
                MethodInfo mLogError = AccessTools.Method(typeof(Log), "Error", new Type[] { typeof(string) });
                MethodInfo mLogOnce = AccessTools.Method(typeof(Log), "ErrorOnce", new Type[] { typeof(string), typeof(int) });
                MethodInfo mInvalid = AccessTools.Method(typeof(TargetInfo), "get_Invalid", new Type[0]);
                MethodInfo mShould = AccessTools.Method(typeof(G3528), "ShouldReportWorkGiverException",
                    new Type[] { typeof(Pawn), typeof(Exception), typeof(WorkGiver) });
                if (mLogError == null || mLogOnce == null || mInvalid == null || mShould == null) return body;

                Type closure = ClosureType();
                if (closure == null) return body;
                FieldInfo fBest = ClosureField(closure, "bestTargetOfLastPriority");
                FieldInfo fPawn = ClosureField(closure, "pawn");
                if (fBest == null || fPawn == null) return body;
                if (fBest.FieldType != typeof(TargetInfo) || fPawn.FieldType != typeof(Pawn)) return body;

                
                int closureLocal = -1;
                for (int i = 0; i + 1 < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Newobj) continue;
                    ConstructorInfo ctor = body[i].operand as ConstructorInfo;
                    if (ctor == null || ctor.DeclaringType != closure) continue;
                    CodeInstruction st = body[i + 1];
                    if (st.opcode == OpCodes.Stloc_0) { closureLocal = 0; break; }
                    if (st.opcode == OpCodes.Stloc_S || st.opcode == OpCodes.Stloc)
                    { closureLocal = LocalSlotOf(st); break; }
                }
                if (closureLocal < 0) return body;

                // ── 站点 A：catch handler 里的 Log::Error（必须恰好 1 处）──
                int errIdx = -1, errCount = 0;
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], mLogError)) { errCount++; errIdx = i; }
                if (!IL.One(State, errCount)) return body;          // ≠1 ⇒ Block 自己 + 原样放行
                

                
                int newarrA = -1;
                for (int i = errIdx - 1; i >= 0; i--)
                    if (body[i].opcode == OpCodes.Newarr) { newarrA = i; break; }
                if (newarrA < 2) return body;
                if (body[newarrA - 1].opcode != OpCodes.Ldc_I4_5) return body;
                CodeInstruction stEx = body[newarrA - 2];
                if (stEx.opcode != OpCodes.Stloc_S && stEx.opcode != OpCodes.Stloc) return body;
                int exLocal = LocalSlotOf(stEx);
                if (exLocal < 0) return body;

                
                int wgLocal = -1;
                for (int i = newarrA; i < errIdx && wgLocal < 0; i++)
                {
                    if (body[i].opcode != OpCodes.Ldfld) continue;
                    FieldInfo fi = body[i].operand as FieldInfo;
                    if (fi == null || fi.Name != "def" || fi.DeclaringType != typeof(WorkGiver)) continue;
                    CodeInstruction ld = body[i - 1];
                    if (ld.opcode != OpCodes.Ldloc_S && ld.opcode != OpCodes.Ldloc) continue;
                    wgLocal = LocalSlotOf(ld);
                }
                if (wgLocal < 0) return body;

                // ── 全覆盖改写：把「5段串构建 + Concat」整段搬进 helper ──
                
                
                
                
                //   + call GatedLogWorkGiverException(Pawn,Exception,WorkGiver)（3参,void⇒栈空平衡）。
                
                MethodInfo mFull = AccessTools.Method(typeof(G3528), "GatedLogWorkGiverException",
                    new Type[] { typeof(Pawn), typeof(Exception), typeof(WorkGiver) });
                if (mFull == null) return body;
                int buildStart = newarrA - 1;              
                int buildEnd = errIdx - 1;                 // String::Concat
                if (buildEnd < buildStart) return body;
                // 硬锚断言：区间两端形态必须与设计一致，否则原样放行（不产出坏 IL）
                if (body[buildStart].opcode != OpCodes.Ldc_I4_5) return body;
                if (!IL.Calls(body[buildEnd], AccessTools.Method(typeof(string), "Concat",
                        new Type[] { typeof(string[]) }))) return body;
                var repl = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldloc, closureLocal),
                    new CodeInstruction(OpCodes.Ldfld, fPawn),
                    new CodeInstruction(OpCodes.Ldloc, exLocal),
                    new CodeInstruction(OpCodes.Ldloc, wgLocal),
                    new CodeInstruction(OpCodes.Call, mFull)
                };
                
                int removeCount = errIdx - buildStart + 1;
                body.RemoveRange(buildStart, removeCount);
                body.InsertRange(buildStart, repl);
                hitsA++;

                
                // ⚠ 站点A 已 RemoveRange 删区间 ⇒ 索引全变，这里基于【新 body】重新定位。
                MethodInfo mOnce = AccessTools.Method(typeof(Log), "ErrorOnce",
                    new Type[] { typeof(string), typeof(int) });
                MethodInfo mGatedOnce = AccessTools.Method(typeof(G3528), "GatedLogOnce",
                    new Type[] { typeof(object), typeof(int) });
                if (mOnce == null || mGatedOnce == null) return body;
                int onceIdx = -1, onceCount = 0;
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], mOnce)) { onceCount++; onceIdx = i; }
                if (!IL.One(State, onceCount)) return body;   // ≠1 ⇒ 原样放行
                int newarrB = -1;
                for (int i = onceIdx - 1; i >= 0; i--)
                    if (body[i].opcode == OpCodes.Newarr) { newarrB = i; break; }
                if (newarrB < 1) return body;
                int bStart = newarrB - 1;                     
                
                
                if (body[bStart].opcode != OpCodes.Ldc_I4_6) return body;
                if (!IL.Calls(body[onceIdx - 2], AccessTools.Method(typeof(string), "Concat",
                        new Type[] { typeof(string[]) }))) return body;
                if (body[onceIdx - 1].opcode != OpCodes.Ldc_I4) return body;
                if (!IL.Calls(body[onceIdx], mOnce)) return body;
                var replB = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldloc, closureLocal),   // 闭包对象
                    new CodeInstruction(OpCodes.Ldc_I4, ErrorOnceKey),
                    new CodeInstruction(OpCodes.Call, mGatedOnce)        // (object,int)→void,栈平衡
                };
                int removeB = onceIdx - bStart + 1;   // 含 call ErrorOnce 那条
                body.RemoveRange(bStart, removeB);
                body.InsertRange(bStart, replB);
                hitsB++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3528.工作扫描改写/" + Gate.Desc(e));
                return IL.Copy(instructions);   // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3528要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3528仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3528锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || n != TargetInsns)
                return "G3528锚点失败：TryIssueJobPackage 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 站点 A 锚点：Log::Error 恰好 1 处
            if (S062IlScan.CountCall(t, "Error", "Log") != 1)
                return "G3528锚点失败：目标方法内 Log::Error 命中=" + S062IlScan.CountCall(t, "Error", "Log") +
                       "，要求 1，必须 Block。";

            // ③ 站点 B 锚点：Log::ErrorOnce 恰好 1 处
            if (S062IlScan.CountCall(t, "ErrorOnce", "Log") != 1)
                return "G3528锚点失败：目标方法内 Log::ErrorOnce 命中=" + S062IlScan.CountCall(t, "ErrorOnce", "Log") +
                       "，要求 1，必须 Block。";

            // ④ 两处 Concat（异常兜底 1 + 告警分支 1）
            if (S062IlScan.CountCall(t, "Concat", "String") != 2)
                return "G3528锚点失败：目标方法内 String::Concat 命中=" + S062IlScan.CountCall(t, "Concat", "String") +
                       "，要求 2，必须 Block。";

            // ⑤ 断点判据锚点：priorityInType 恰好 2 处（比较 1 + 每轮末更新 num 1）、
            //    bestTargetOfLastPriority 恰好 8 处（初值 1 + 断点判据 1 + 覆写 1 +
            //    IsValid 1 + HasThing 1 + Thing 1 + Cell 1 + 告警文本 1）
            if (S062IlScan.CountField(t, "priorityInType", "WorkGiverDef") != 2)
                return "G3528锚点失败：目标方法内 WorkGiverDef::priorityInType 命中=" +
                       S062IlScan.CountField(t, "priorityInType", "WorkGiverDef") + "，要求 2，必须 Block。";
            int nBest = S062IlScan.CountField(t, "bestTargetOfLastPriority", ClosureTypeName);
            if (nBest != 8)
                return "G3528锚点失败：目标方法内 bestTargetOfLastPriority 命中=" + nBest +
                       "，要求 8（1.7 实测：初值 1 + 断点判据 1 + 覆写 1 + IsValid 1 + HasThing 1 + Thing 1 + Cell 1 + 告警文本 1），必须 Block。";

            // ⑥ 正对照（形状不同的第二条锚点）：JobOnThing / JobOnCell 各恰好 1 处
            if (S062IlScan.CountCall(t, "JobOnThing", "WorkGiver_Scanner") != 1)
                return "G3528锚点失败：目标方法内 WorkGiver_Scanner::JobOnThing 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "JobOnCell", "WorkGiver_Scanner") != 1)
                return "G3528锚点失败：目标方法内 WorkGiver_Scanner::JobOnCell 命中≠1，必须 Block。";

            // ⑦ 宿主侧成员：闭包类与其两个字段、TargetInfo::get_Invalid
            Type closure = ClosureType();
            if (closure == null)
                return "G3528锚点失败：宿主闭包类型 JobGiver_Work+" + ClosureTypeName + " 不存在，必须 Block。";
            if (ClosureField(closure, "bestTargetOfLastPriority") == null)
                return "G3528锚点失败：闭包字段 bestTargetOfLastPriority 缺失，必须 Block。";
            if (ClosureField(closure, "pawn") == null)
                return "G3528锚点失败：闭包字段 pawn 缺失，必须 Block。";
            if (AccessTools.Method(typeof(TargetInfo), "get_Invalid", new Type[0]) == null)
                return "G3528锚点失败：Verse.TargetInfo::get_Invalid 缺失，必须 Block。";

            // ⑧ 负对照：合成成员名必须查不到
            if (AccessTools.Method(typeof(JobGiver_Work), SyntheticMember,
                    new Type[] { typeof(Pawn), typeof(Verse.AI.JobIssueParams) }) != null)
                return "G3528锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            
            
            //   这是能失败的检验：改坏 helper ⇒ 这里返回非 null ⇒ 模块永不安装。
            if (LocalSlotOf(new CodeInstruction(OpCodes.Stloc_0)) != 0 ||
                LocalSlotOf(new CodeInstruction(OpCodes.Ldloc_3)) != 3 ||
                LocalSlotOf(new CodeInstruction(OpCodes.Ldloc_S, 8)) != 8 ||
                LocalSlotOf(new CodeInstruction(OpCodes.Stloc_S, 25)) != 25)
                return "G3528锚点失败：LocalSlotOf 解析器自检未通过，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            lock (SeenLock) { Seen.Clear(); }
            calls = hitsA = hitsB = skips = faults = 0;
        }

        public static string Report()
        {
            return "G3528 工作扫描异常去重：进入=" + calls + "，站点A改写=" + hitsA + "，站点B改写=" + hitsB + "，跳过=" + skips + "，异常=" + faults + "，去重表=" + Seen.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3528 工作扫描异常去重：进入=" + calls + "，站点A改写=" + hitsA +
                   "，站点B改写=" + hitsB + "，跳过=" + skips + "，异常=" + faults +
                   "，去重表=" + Seen.Count;
        }
    }
}
