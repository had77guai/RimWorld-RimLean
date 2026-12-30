using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("P10", "特敏探针框架", 2), HarmonyPatch]
    public static class Probe
    {
        static Probe() { CoexistPolicyRegistryData.PopulateRegistry(); }
        public static ModuleState State;
        public const string ContractId = "P10.A0.probe-framework.v1";
        public const string ContractDescription = "这是随行记录器：开启后把各模块的运行情况写进日志（每个会话一个文件，放在存档 Config 文件夹的 RimLeanLogs 里），出问题时留下排查线索。\n对游戏的影响：无——它只在禁用、周期与退出三个关口上追加日志行，不改任何游戏内容；文件通道出问题时它自己静默停用，其它模块不受影响。\n代价：极小的写日志开销；每个会话的日志写到 8MB 就停写，只保留最近 8 个会话文件，超限自动删除最旧。\n适合常开；本项默认关闭。";
        private const int PeriodTicks = 2000;
        private const float PeriodSeconds = 30f;
        private const long MaxFileBytes = 8L * 1024 * 1024;
        public const int MaxP10HistoryFiles = 8;
        public const long MaxErrorLogBytes = 8L * 1024 * 1024;
        public const int MaxErrorDistinctKeys = 128;
        public const string DefaultLogFolderName = "RimLeanLogs";
        public static string SeamLogRoot;
        private static readonly object Sync = new object();
        private static string sessionId;
        private static string filePath;
        private static StreamWriter writer;
        private static long fileBytes;
        private static bool fileDead;
        private static bool quietReported;
        private static bool[] lastActive, lastBlocked;
        private static long[] lastHits, lastMisses;
        private static int lastTicks;
        private static float nextRealtime;
        private static readonly Dictionary<string, MethodInfo> DetailCache = new Dictionary<string, MethodInfo>();
        private static readonly HashSet<string> s_detailFailed = new HashSet<string>(StringComparer.Ordinal);
        private static string s_logDirCache;
        private static string s_logDirFallbackReason = "";
        private static readonly string[] OwnLogPrefixes = new[] { "rimlean-probe-", "RimLean_探针_", "RimLeanExceptions" };
        private static readonly Dictionary<string, int> s_errCounts = new Dictionary<string, int>();
        private static int s_errTotal, s_errWritten, s_errSuppressed, s_errOverflow, s_errWriteFail, s_errReentrant;
        [ThreadStatic] private static bool s_reportBusy;
        // T12-A §8.3：共存码本地有界计数（按码 top3 展示用）。聚合真值在 CoexistStats（W5），
        // 本档只保留「哪个放行/拦截/让渡规则码出现过几次」，供周期行/细行 top 序列输出。
        private const int CoexistCodeCap = 64;
        private static readonly Dictionary<string, int> s_coexistAllowCodes = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> s_coexistBlockCodes = new Dictionary<string, int>(StringComparer.Ordinal);

        public static void Bind(ModuleState s) { State = s; }
        // ★ RimLean 特敏探针(串行执行·P10 装置)：本类计量轴本体(S2采样/Post*观察Gate事件)，无模块级Hit/Miss语义分支 ⇒ ProbeNoCallPoint，不声明Slot、不自指计数(防装置自证)。
        public const bool ProbeNoCallPoint = true;
        private static MethodInfo GateMethod(string name)
        { return AccessTools.Method(typeof(Gate), name) ?? throw new MissingMethodException("RimLean.Gate", name); }
        public static MethodBase[] Targets()
        { return new MethodBase[] { GateMethod("Block"), GateMethod("Pump"), GateMethod("Shutdown") }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            harmony.Patch(GateMethod("Block"), postfix: new HarmonyMethod(typeof(Probe), nameof(PostBlock)));
            harmony.Patch(GateMethod("Pump"), postfix: new HarmonyMethod(typeof(Probe), nameof(PostPump)));
            harmony.Patch(GateMethod("Shutdown"), postfix: new HarmonyMethod(typeof(Probe), nameof(PostShutdown)));
        }
        
        // 自动绑定命名集（Prefix/Postfix/...）内——若本类被 PatchAll/注解路径处理将静默零挂载（R08 族）。
        // 现挂载全靠 Install()（实测成功）。三个方法本体处补裸 [HarmonyPostfix]（不指定目标）：
        // 类级 TargetMethods + 裸方法注解 = 32 代挂载语义家族表确认的安全标准形态——注解路径若被走到
        // 也能正确绑定，双通道冗余；Install 语义不变。
        public static MethodBase[] Watches() { return Targets(); }
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "P10要求G0合同政策v2";
            return null;
        }
        public static void Clear()
        {
            lock (Sync) { CloseFile(); lastActive = null; lastBlocked = null; lastHits = null; lastMisses = null; DetailCache.Clear(); s_detailFailed.Clear(); }
        }
        public static string Report()
        {
            return "P10 session=" + (sessionId ?? "未开启") + "｜字节=" + fileBytes + "｜S2帧=" + S2Frames + "｜写入行=" + S2WrittenLines + "｜丢行=" + S2DroppedLines + "｜长帧丢弃帧=" + S2DroppedLongFrames + "｜长帧丢弃us=" + (long)(S2DroppedLongSec * 1000000.0);
        }

        public static string Diagnostics()
        {
            lock (Sync)
            {
                string head = "P10 session=" + (sessionId ?? "未开启") + " file=" + (fileDead ? "不可用" : (filePath == null ? "未开启" : Path.GetFileName(filePath)))
                    + " bytes=" + fileBytes + " dead=" + fileDead
                    + " | S2 collect=" + Collect + " frames=" + S2Frames
                    + " tick(排定/实完)=" + S2TicksScheduled + "/" + S2TicksCompleted
                    + " 欠帧=" + S2UnderrunFrames + " 末帧ms=" + S2LastFrameMs.ToString("0.###", CultureInfo.InvariantCulture)
                    + " 长帧丢弃=" + S2DroppedLongFrames + "/" + (long)(S2DroppedLongSec * 1000000.0) + "us"
                    + " 元探针=" + MetaNanosPerFrame.ToString("0.##", CultureInfo.InvariantCulture) + "ns/帧"
                    + " 写入(文件操作/写/flush)=" + S2FileOps + "/" + S2Writes + "/" + S2Flushes
                    + " 行=" + S2WrittenLines + " 丢行=" + S2DroppedLines + "(丢批=" + S2DroppedBatches + ") 轮换=" + S2Rotations
                    + " 收尾失败=" + S2CloseFailures + " 事件登记失败=" + S2EvNoteFailed
                    + " jsonl=" + (S2Path ?? "未开启") + " dead=" + S2Dead + " err=" + (S2LastError.Length == 0 ? "无" : S2LastError)
                    + " mult读取点=" + MultReadPoint
                    + " 禁用项=" + OfficialTickTimingNote;
                // 计量轴（ModuleProbe）段单独取。ModuleProbe 一旦在加载期抛过，本进程内该类型
                // 永久不可用（此后任何静态成员触达都抛 TypeInitializationException）⇒ 这一段
                
                // 降级时返回可读文本而不是抛出；正常路径的拼接顺序与内容逐字不变。
                string tail;
                try { tail = MeterAxisTail(); }
                catch (Exception e) { tail = MeterAxisTailDegraded(e); }
                return head + tail;
            }
        }

        /// <summary>计量轴（ModuleProbe）段。正常路径下本方法返回的串主体与修前的内联表达式（T21 2B 尾部追加常显段，既有字段序不动）
        /// <b>逐字一致</b>（同一串操作数、同一顺序），只是搬进了方法体 ⇒ 正常宿主上
        /// <c>Diagnostics()</c> 的输出不因加了保护而改变（负控制判据）。</summary>
        private static string MeterAxisTail()
        {
            // T21 2B：尾部追加常显段（S2SlotsReady/Active/豁免命中/未知钩子/29根因短签），既有字段序逐字不动。
            // ⚠ 这段 hex 只代表 6 个掩码字里的**第 0 个**（bit 0..63）；第 1-5 字在
            //   ModuleProbe.ProbeAbMaskHi / ProbeAbMask2..5。位计数请看括号里的 MaskBits()。
            return " | AB mask=0x" + Hex16(ModuleProbe.ProbeAbMask) + "(" + ModuleProbe.MaskBits() + "/" + ModuleProbe.Manifest.Length + ")"
                    + " 锚点自检=" + (ModuleProbe.AnchorChecked ? ModuleProbe.AnchorRows + "行" : "未过")
                    + " sidefx(P/I/U)=" + ModuleProbe.CountSideFx(ProbeSideFx.PURE) + "/" + ModuleProbe.CountSideFx(ProbeSideFx.IMPURE) + "/" + ModuleProbe.CountSideFx(ProbeSideFx.UNKNOWN)
                    + " 未登记命中=" + ModuleProbe.SideFxMismatchHits + " 越界槽=" + ModuleProbe.SlotOutOfRange
                    + " 事件(行/去重命中/建键/表满/截断)=" + ModuleProbe.EvRows + "/" + ModuleProbe.EvDedupHits + "/" + ModuleProbe.EvDedupMisses + "/" + ModuleProbe.EvTableFull + "/" + ModuleProbe.EvTruncated
                    + " S2SlotsReady=" + (S2SlotsReady ? "true" : "false") + " Active=" + ActiveCount()
                    + " 豁免命中=" + Gate.CoexistExemptHits + " 未知钩子=" + Gate.UnknownHookCountTotal
                    + " 主行>0=State写点∩Active(29精确待部署产物对齐);";
        }

        /// <summary>降级段：自检真炸时返回可读文本而不是让整个「导出诊断」失败。
        /// <para><b>降级时仍可得</b>：本类（P10 探针）自己的全部读数（session / 文件通道 / S2 采集
        /// 计数 / jsonl 通道 / mult 读取点 / 禁用项）、闩 <c>S2SlotsReady</c>、以及自检失败原因
        /// （剥到根因异常后报「类型全名: 消息」）。<para><b>降级时不可得</b>：计量轴那一整段 ——
        /// AB mask / 掩码位数 / manifest 行数 / 锚点自检 / sidefx(P·I·U) / 未登记命中 / 越界槽 /
        /// 事件(行·去重命中·建键·表满·截断) 五个计数。它们全在 ModuleProbe 上，而类型初始化失败后
        /// 该类型本进程内不可再取，<b>不是漏报而是物理上取不到</b>（本段已如实标注，不是读数）。
        /// <para>本方法与 <see cref="MeterAxisCause"/> 自身都不抛：诊断路径上任何一次抛，
        /// 都会把「唯一能定位原因的那条路」再堵一次。
        /// <para><b>异常捕获说明</b>：本方法的 <c>catch (Exception e)</c> 捕获的是**任何**异常，而
        /// <c>MeterAxisTail()</c> 读的是 <c>ModuleProbe</c> 的一串静态成员
        /// （<c>MaskBits()</c> / <c>CountSideFx()</c> 等）。因此「ModuleProbe 已永久不可用 /
        /// 静态构造抛 ⇒ TypeInitializationException」只是**一种**成因（当前唯一可达路径确实如此），
        
        /// 确切成因由 <see cref="MeterAxisCause"/> 剥到根因后随文报出。</summary>
        private static string MeterAxisTailDegraded(Exception e)
        {
            return " | 计量轴自检未过：本段失败 ⇒ ModuleProbe 大概率不可用；确切原因见下"
                    + " 闩S2SlotsReady=" + (S2SlotsReady ? "true" : "false")
                    + " 自检失败原因=" + MeterAxisCause(e)
                    + " || 计量轴读数不可得：AB mask / 掩码位数 / manifest行数 / 锚点自检 / sidefx(P·I·U) / 未登记命中 / 越界槽 / 事件(行·去重命中·建键·表满·截断)"
                    + "（以上为降级说明，不是读数；正常宿主不会走到本分支）"
                    + GateSummarySafe(); // T21 2B：降级段自身不抛（Gate 读数经安全助手）
        }

        /// <summary>剥到根因异常再报，避免只看到 TypeInitializationException 那层壳。
        /// 自身不抛：连「读取原因」这一步都要兜底，否则诊断面自己会先断。</summary>
        // T21 2B：降级段专用 Gate 读数（自身不抛；Gate 不可用时回占位短横）
        private static string GateSummarySafe()
        {
            try { return " 豁免命中=" + Gate.CoexistExemptHits + " 未知钩子=" + Gate.UnknownHookCountTotal; }
            catch { return " 豁免命中=- 未知钩子=-"; }
        }
        private static string MeterAxisCause(Exception e)
        {
            try
            {
                Exception x = e;
                while (x.InnerException != null
                       && (x is TypeInitializationException || x is TargetInvocationException)) x = x.InnerException;
                return x.GetType().FullName + ": " + x.Message;
            }
            catch { return "(原因文本不可读)"; }
        }

        private static void SelfQuiet(string where)
        {
            if (quietReported) return;
            quietReported = true;
            fileDead = true;
            try { Log.Warning("[边缘性能] 探针文件通道不可用（" + where + "），探针静默自禁至下次会话；宿主模块不受影响。"); } catch { }
        }

        private static void CloseFile()
        {
            if (writer != null) { try { writer.Flush(); writer.Dispose(); } catch { } writer = null; }
        }

        private static bool EnsureFile()
        {
            if (writer != null) return true;
            if (fileDead) return false;
            try
            {
                sessionId = "P10-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string dir = CurrentLogDir();
                if (dir == null) { SelfQuiet("日志目录不可用"); return false; }
                Directory.CreateDirectory(dir);
                filePath = Path.Combine(dir, "RimLean_探针_" + sessionId + ".log");
                writer = new StreamWriter(filePath, false, new UTF8Encoding(false));
                fileBytes = 0;
                string game = GameVersionString(), modsHash = "-", cfgHash = "-";
                try { modsHash = Hash16(string.Join("|", LoadedModManager.RunningModsListForReading.Select(m => m.PackageId).OrderBy(x => x, StringComparer.Ordinal).ToArray())); } catch { }
                try
                {
                    var cfg = RimLeanMod.Config;
                    if (cfg != null) cfgHash = Hash16((cfg.EnabledIds ?? "") + "|" + (cfg.ApprovedContracts ?? ""));
                }
                catch { }
                string ver = typeof(Probe).Assembly.GetName().Version.ToString();
                Emit("会话头｜游戏=" + game + "｜RimLean=" + ver + "｜mod列表哈希=" + modsHash + "｜配置哈希=" + cfgHash + "｜" + RateField() + "｜UTC=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                TrimOldP10();
                return true;
            }
            catch { SelfQuiet("会话文件建立"); return false; }
        }

        private static string Hash16(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static void Emit(string body)
        {
            lock (Sync)
            {
                if (fileDead || !EnsureFile()) return;
                try
                {
                    string line = "【探针｜" + body + "】";
                    writer.WriteLine(line);
                    fileBytes += Encoding.UTF8.GetByteCount(line) + 2;
                    writer.Flush();
                    if (fileBytes > MaxFileBytes) { EmitRaw("文件已达 8MB 上限，本会话写入到此为止"); fileDead = true; CloseFile(); }
                }
                catch { SelfQuiet("写入"); }
            }
        }

        private static void EmitRaw(string text)
        {
            try { writer.WriteLine(text); fileBytes += Encoding.UTF8.GetByteCount(text) + 2; writer.Flush(); } catch { }
        }

        private static string TickField()
        { try { return GenTicks.TicksGame.ToString(CultureInfo.InvariantCulture); } catch { return "-"; } }

        
        /// 动机：玩家平时到底跑在 mult=1 还是更高，直接影响帧率结论，
        /// 而原探针只记各模块的状态/合同/Hits/Misses，从不记倍率 —— 玩一小时存档，日志里
        /// 没有任何"我当时跑在几倍速"的证据。HUD 在设置页能看到，但那不是随行记录。
        /// **必须读属性本身，不能读 HUD 上的速档名字符串**：激活的 SmartSpeed 会改写
        /// TickRateMultiplier 的返回值，速档名只是静态档表，对激活态不成立。
        /// 纯被动：只读两个 public 属性，只写本探针自己的日志文件，不改任何游戏状态。</summary>
        private static string RateField()
        {
            try
            {
                var tm = Find.TickManager;
                if (tm == null) return "倍率=-";
                return "倍率=" + tm.TickRateMultiplier.ToString("0.###", CultureInfo.InvariantCulture)
                     + "｜每帧tick=" + tm.TicksThisFrame.ToString(CultureInfo.InvariantCulture);
            }
            catch { return "倍率=-"; }
        }

        private static string StateField(ModuleState m)
        { return m.Blocked ? "已禁用" : m.Active ? "运行中" : "未启用"; }

        [HarmonyPostfix]
        private static void PostBlock(ModuleState s, string reason)
        {
            if (State == null || !State.Active || fileDead) return;
            if (s == null) return;
            try
            {
                string why = reason ?? "";
                why = why.Replace('｜', '/').Replace('\r', ' ').Replace('\n', ' ');
                Emit(s.Id + "｜" + sessionId + "｜" + TickField() + "｜事件类型=降级｜" + StateField(s) + "｜原因=" + why + "｜Hits=" + s.Hits + "｜Misses=" + s.Misses);
            }
            catch { SelfQuiet("降级行"); }
        }

        [HarmonyPostfix]
        private static void PostPump()
        {
            if (State == null || !State.Active || fileDead) return;
            try
            {
                int count = Gate.Modules.Count;
                if (lastActive == null || lastActive.Length != count)
                {
                    lastActive = new bool[count]; lastBlocked = new bool[count];
                    lastHits = new long[count]; lastMisses = new long[count];
                    for (int i = 0; i < count; i++)
                    {
                        ModuleState m = Gate.Modules[i];
                        lastActive[i] = m.Active; lastBlocked[i] = m.Blocked;
                        lastHits[i] = m.Hits; lastMisses[i] = m.Misses;
                        if (m.Active) EmitModuleStart(m);
                    }
                    lastTicks = GenTicks.TicksGame;
                    nextRealtime = Time.realtimeSinceStartup + PeriodSeconds;
                    return;
                }
                for (int i = 0; i < count; i++)
                {
                    ModuleState m = Gate.Modules[i];
                    if (m.Active && !lastActive[i]) EmitModuleStart(m);
                    else if (!m.Active && lastActive[i]) EmitModuleSummary(m);
                    lastActive[i] = m.Active; lastBlocked[i] = m.Blocked;
                    lastHits[i] = m.Hits; lastMisses[i] = m.Misses;
                }
                int ticks = GenTicks.TicksGame;
                float now = Time.realtimeSinceStartup;
                if (ticks < lastTicks) { lastTicks = ticks; nextRealtime = now + PeriodSeconds; return; }
                if (ticks - lastTicks >= PeriodTicks || now >= nextRealtime)
                { EmitPeriodic(ticks); lastTicks = ticks; nextRealtime = now + PeriodSeconds; }
            }
            catch { SelfQuiet("周期扫描"); }
        }

        private static void EmitModuleStart(ModuleState m)
        {
            string contract = m.ContractId ?? "-";
            Emit(m.Id + "｜" + sessionId + "｜" + TickField() + "｜事件类型=激活｜" + StateField(m)
                + "｜Tier=" + m.Tier + "｜合同=" + contract + "｜Hits=0｜Misses=0");
        }

        private static void EmitModuleSummary(ModuleState m)
        {
            Emit(m.Id + "｜" + sessionId + "｜" + TickField() + "｜事件类型=摘要｜" + StateField(m)
                + "｜调用计数=" + (m.Hits + m.Misses) + "｜Hits=" + m.Hits + "｜Misses=" + m.Misses
                + "｜G0事件=" + (m.Blocked ? m.Reason.Replace('｜', '/') : "无"));
        }

        // T12-A §8.3：共存码打点入口（由 Core/W7 的 Adjudicate 路径调用）；有界 64 键、锁保护，只计不判。
        public static void NoteCoexistAllow(string code) { NoteCoexistCode(s_coexistAllowCodes, code); }
        public static void NoteCoexistBlock(string code) { NoteCoexistCode(s_coexistBlockCodes, code); }

        private static void NoteCoexistCode(Dictionary<string, int> table, string code)
        {
            if (string.IsNullOrEmpty(code)) return;
            lock (Sync)
            {
                int n;
                if (table.TryGetValue(code, out n)) table[code] = n + 1;
                else if (table.Count < CoexistCodeCap) table[code] = 1;
            }
        }

        // top3 "CODE:n" 以 "," 连接；空表返回 "-"。
        private static string TopCodes(Dictionary<string, int> table)
        {
            List<KeyValuePair<string, int>> top;
            lock (Sync) { top = table.ToList(); }
            if (top.Count == 0) return "-";
            top.Sort((a, b) => b.Value.CompareTo(a.Value));
            int n = Math.Min(3, top.Count);
            var parts = new List<string>(n);
            for (int i = 0; i < n; i++) parts.Add(top[i].Key + ":" + top[i].Value.ToString(CultureInfo.InvariantCulture));
            return string.Join(",", parts.ToArray());
        }

        // 该模块在本会话的异常总次数（只计不判；键前缀 moduleId｜typeName）。
        private static int ErrCountOf(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return 0;
            string prefix = moduleId + "｜";
            int total = 0;
            lock (Sync)
            {
                foreach (var kv in s_errCounts)
                {
                    if (kv.Key != null && kv.Key.StartsWith(prefix, StringComparison.Ordinal)) total += kv.Value;
                }
            }
            return total;
        }

        // 周期行＝各模块状态/计数快照；细行＝模块自身 Diagnostics() 文本。两行口径独立，不互为因果。
        // T21 2B：Active 计数（29/903 第二层分母——周期行只遍历 Active 模块）。
        private static int ActiveCount()
        {
            int n = 0;
            try { for (int i = 0; i < Gate.Modules.Count; i++) if (Gate.Modules[i].Active) n++; } catch { }
            return n;
        }
        private static void EmitPeriodic(int ticks)
        {
            // T21 2B 口径订正：周期行 Hits/Misses 为【会话累计】（换 Game / Release 经 Gate.ResetCounters
            // 与私有 Clear() 同点清零），不是窗口差分——旧注释「本窗口计数」与实读背离，已订正。
            // 读数为 0 只表示本会话该通道无事件，不等于模块未运行；未运行与否以 StateField 为准。
            // 29/903 书面根因（第一层双通道+第二层 Active 分母，精确 29 待部署产物对齐，不得当定案超界）：
            // 主行只读 State.Hits/Misses（仅有 State 写点的模块才非零），细行/槽读模块私有计数器与
            // ModuleProbe 槽数组，两通道写点/门控各异（S2SlotsReady 只门控槽通道）；周期行又只遍历
            // Active 模块——29≈State写点∩Active∩被调集。S2SlotsReady/Active 已在速率行与常显段导出。
            Emit("速率｜" + sessionId + "｜" + ticks.ToString(CultureInfo.InvariantCulture)
                + "｜事件类型=速率样本｜" + RateField()
                + "｜S2SlotsReady=" + (S2SlotsReady ? "true" : "false") + "｜Active=" + ActiveCount()
                + "｜豁免命中=" + Gate.CoexistExemptHits + "｜未知钩子=" + Gate.UnknownHookCountTotal);
            for (int i = 0; i < Gate.Modules.Count; i++)
            {
                ModuleState m = Gate.Modules[i];
                if (!m.Active || m.Id == "P10") continue;
                Emit(m.Id + "｜" + sessionId + "｜" + ticks.ToString(CultureInfo.InvariantCulture)
                    + "｜事件类型=周期｜" + StateField(m)
                    + "｜调用计数=" + (m.Hits + m.Misses) + "｜命中·回退=" + m.Hits + "/" + m.Misses
                    + "｜G0事件=" + (m.Blocked ? "已禁用:" + m.Reason.Replace('｜', '/') : "无")
                    + "｜异常计数=" + ErrCountOf(m.Id)
                    + "｜共存放行=" + CoexistStats.CoexistAllow
                    + "｜共存放行策略=" + TopCodes(s_coexistAllowCodes)
                    + "｜共存拦截=" + CoexistStats.CoexistBlock
                    + "｜共存让渡=" + CoexistStats.CoexistYield
                    + "｜分析ms=" + CoexistStats.ProfileMs
                    + "｜分析缓存=" + CoexistStats.ProfileCacheHits + "/" + CoexistStats.ProfileCacheMisses
                    + "｜局部锚点核验=" + CoexistStats.LocalAnchorVerified + "/" + CoexistStats.LocalAnchorFailed);
                EmitDetail(m);
            }
        }

        private static void EmitDetail(ModuleState m)
        {
            try
            {
                MethodInfo info;
                if (!DetailCache.TryGetValue(m.Id, out info))
                {
                    info = m.PatchClass != null ? m.PatchClass.GetMethod("Diagnostics", Type.EmptyTypes) : null;
                    DetailCache[m.Id] = info;
                }
                if (info == null) return;
                string text = info.Invoke(null, null) as string;
                if (string.IsNullOrEmpty(text)) return;
                text = text.Replace("\r", " ").Replace("\n", " ⏎ ").Replace('｜', '/');
                string coexistTail = "｜共存放行: " + TopCodes(s_coexistAllowCodes)
                    + "｜共存拦截: " + TopCodes(s_coexistBlockCodes) + "｜最近: " + (string.IsNullOrEmpty(m.BlockCode) ? "-" : m.BlockCode);
                Emit("细｜" + m.Id + "｜" + sessionId + "｜" + TickField() + "｜" + text + coexistTail);
            }
            catch (Exception e)
            {
                // P2-04：Diagnostics() 抛异常时落具名缺失占位行，不再静默置 null；失败模块只记一次，
                // 避免后续周期重复反射调用并反复抛异常。
                DetailCache[m.Id] = null;
                if (!s_detailFailed.Contains(m.Id))
                {
                    s_detailFailed.Add(m.Id);
                    string placeholder = ("诊断不可用：" + Gate.Desc(e)).Replace('｜', '/');
                    Emit("细｜" + m.Id + "｜" + sessionId + "｜" + TickField() + "｜" + placeholder);
                }
            }
        }

        [HarmonyPostfix]
        private static void PostShutdown()
        {
            if (State == null || !State.Active) return;
            try
            {
                for (int i = 0; i < Gate.Modules.Count; i++)
                {
                    ModuleState m = Gate.Modules[i];
                    if (m.Id == "P10") continue;
                    Emit(m.Id + "｜" + sessionId + "｜" + TickField() + "｜事件类型=退出摘要｜" + StateField(m)
                        + "｜调用计数=" + (m.Hits + m.Misses) + "｜Hits=" + m.Hits + "｜Misses=" + m.Misses);
                }
                Emit("P10｜" + sessionId + "｜-｜事件类型=会话结束｜文件=" + (filePath == null ? "-" : Path.GetFileName(filePath)));
            }
            catch { SelfQuiet("退出摘要"); }
            finally { lock (Sync) CloseFile(); }
        }

        // =====================================================================
        // S2-1 · 特敏探针全局必采档
        //
        // 本区与上方 P10 随行日志**并存不替换**：P10 是「模块状态随行记录」，
        // 本区是「全局必采项 + JSONL 写入」。两者字段、文件、开关互不干扰。
        //
        // 成本纪律（开关与成本）：
        //   · 计数器档**常开**，代价是「2 次 Stopwatch 读时 + 3 个纯属性读 + 若干 long++」，
        //     实测零分配（沙箱用 GC.GetAllocatedBytesForCurrentThread() 量）。
        //   · 采集档（采样行 / 写缓冲 / 写入）全部在 `if (!Collect) return;` **之后**，
        //     即关闭态逐帧只有这一个静态 bool 分支。
        //   · 开启态逐帧**零 File.\* 调用、零字符串分配**：数字全部手写 itoa 进
        //     预分配 char[] 环形缓冲，写入按 real 秒节流，**至多每秒一次**。
        // =====================================================================

        /// <summary>M3 禁用清单：`官方tick计时` 是构造量，游戏中不存在此量（明令禁用）。
        /// 显式登记成可 grep 的名字，防止后人"补全"出一个查不到出处的字段。</summary>
        public const string OfficialTickTimingNote = "官方tick计时=禁用：构造量，游戏中不存在（明令禁用）";
        public static readonly string[] ForbiddenMetrics = new string[] { "官方tick计时", "official_tick_timing" };

        
        // 首行同时写明 v2 与 v3 **不可 join**（字段集与 ab_schema 块都不兼容）。
        public const string SchemaVersion = "rimlean.probe.v4";
        public const string PendId = "PEND-001";
        public const string TrustMarker = "D13.7#00021";
        public const int MaxRotatedFiles = 8;
        
        //   · 实测 256K 字符只装 **2,077 行**（≈126 B/行）—— 2900 是按 88 B/行估的，与实测帧行不符。
        //   · **48s 是「环满」间隔，不是「容量轮换」间隔**；容量轮换实测 ≈1,133 s（≈18.9 min）。
        
        private const int RingChars = 1 << 18;   // 256K 字符 ≈ 2077 行（≈126 B/行）；环满≈48s@60fps，容量轮换≈18.9min。溢出只丢不写（见 S2DroppedLines）
        private const int LineChars = 512;

        // ---------- 常开计数器档（无 IO、无字符串分配） ----------
        /// <summary>★ S2-2·B1：**计量轴就位闩**。ModuleProbe 静态构造跑完 SelfCheck 才置 true。
        /// <para>为什么闩放在 Probe 而不是 ModuleProbe：ModuleProbe 的静态构造在自检失败时**抛**
        /// （B0-6 硬判据，不许退化成记一条日志），而静态构造抛过之后**任何** ModuleProbe 静态成员
        /// 访问都会抛 TypeInitializationException。各模块补丁体是**业务热路径**——在那里触达不到计量
        
        /// ⇒ 模块补丁体一律先读本字段：为 false 就一个字节都不碰计量轴，补丁体退化成与 B1 之前逐字一致。</para>
        /// <para>为什么不用 try/catch：补丁体加 try/catch 会改变 IL 形状并抬高异常路径成本，
        /// 且 Harmony 补丁体里的 catch 会吞掉本该冒泡的宿主异常。一个静态 bool 读足够。</para></summary>
        public static bool S2SlotsReady;
        public static long S2Frames, S2TicksScheduled, S2TicksCompleted, S2UnderrunFrames;
        public static float S2LastFrameMs, S2FrameMsSum;
        /// <summary>T21 2B 长帧记账：dt>=10s 被 <10s 样本口径丢弃的帧数（进程累计，HarnessReset 才清零；生产不复位）。</summary>
        public static long S2DroppedLongFrames;
        /// <summary>T21 2B 长帧记账：上行累计秒数（double 秒累加 dt；jsonl 汇总行换算微秒整数）。</summary>
        public static double S2DroppedLongSec;
        private static long s2sumBaseFrames; // T21 2B：jsonl 分片基线（EnsureOpen 打开时快照汇总行写本分片增量）
        private static double s2sumBaseSec;
        public static long MetaCalls, MetaTicks;
        /// <summary>文件通道是否已自我熔断（fail-closed 后不再尝试开文件）。</summary>
        public static bool S2Dead { get { return s2dead; } }
        private static long s2lastGameTicks;
        private static int s2lastScheduled;
        private static float s2lastRealtime;
        private static bool s2tickBaseSet;

        // ---------- 采集档 ----------
        public static bool Collect;
        public static long S2FileOps, S2Writes, S2Flushes, S2WrittenLines, S2Rotations;
        
        //   它是「**送进 ring 的行数**」，**不是**「落到盘上的行数」——计数点在 s2len = pos 之后，
        //   此时字符还在 char[] 里。故它**不得单独作为写入证据**（B0-20 已写明）。
        //   写入行数只能**数文件**；不改名的理由是改名会牵动 B0-20 的四项统计定义与已采日志字段。
        
        
        /// 原字段同名却只按「批次」+1（容量判在 Flush/CloseCollect，丢的是整批，实测 ≈60 行）
        /// ⇒ 实测低报 **60 倍**（应写−写出差 180 行 vs 计数 3）⇒ B0-20 第③项「丢行计数」
        /// 在产品里**根本不存在**。现在每条被丢的行都计入本计数器，
        /// 故它与「应写 − 写出（**数文件**）」的对账方式**同量级**。</summary>
        public static long S2DroppedLines;
        /// <summary>★ R1：**丢弃事件的发生次数**（丢一整批 = +1）。
        /// 与 <see cref="S2DroppedLines"/> 是**两个不同语义**（批 vs 行），必须分开命名；
        /// 混用就会重演 E-1 的「字段名承诺行、实现数批次」。</summary>
        public static long S2DroppedBatches;
        
        /// 与 <see cref="S2Writes"/> 严格区分：Writes 在 Write **之前**自增，
        /// 所以 Writes 大于实际成功写入次数是常态——**写入证据必须数文件，不信这两个计数器**（B0-20）。</summary>
        public static long S2CloseFailures;
        
        /// 刻意放在 Probe 而不是 ModuleProbe：ModuleProbe 静态构造一旦抛，
        /// 任何 ModuleProbe 静态成员访问都会再抛 TypeInitializationException，
        /// 计数器就永远读不到。Probe 无静态构造，故这条读数在诊断面失效时**仍然可报**。</summary>
        public static long S2EvNoteFailed;
        public static string S2Path;
        public static string S2LastError = "";
        private static StreamWriter s2writer;
        private static char[] s2ring;
        private static int s2len;
        private static long s2bytes;
        private static float s2nextFlush;
        private static int s2turn, s2gameToken = int.MinValue;
        private static bool s2rotatePending, s2dead;
        // F-3：M6 游戏版本属性的**一次性**缓存。解析过就不再查——AccessTools.TypeByName
        // 未命中时会遍历全部已加载程序集的全部类型，那是 LOH 级分配（见 GameVersionString 注释）。
        private static PropertyInfo s2vcProp;
        private static bool s2vcTried;
        
        private static long s2lastMetaCalls, s2lastMetaTicks;

        // ---------- 沙箱夹具缝：游戏内恒为 false，走 Verse 真读 ----------
        // 存在的唯一理由是让**生产代码本身**能在无游戏进程的环境里被真跑、真测量
        // （只替换 4 个叶子读取器 + 输出根目录，其余全是原样执行）。
        public static bool SeamOn;
        public static int SeamScheduled;
        public static long SeamTicksGame;
        public static float SeamRealtime;
        public static float SeamMult;
        public static string SeamContentRoot;
        public static string[] SeamModuleIds;

        /// <summary>元探针读数：探针每帧自身耗时（纳秒/帧）。开/关两态差值 &gt; 0 才说明它测得出自己。</summary>
        public static double MetaNanosPerFrame
        {
            get { return MetaCalls <= 0 ? 0d : (double)MetaTicks * 1e9d / (System.Diagnostics.Stopwatch.Frequency * MetaCalls); }
        }

        // ---------- M2 读取点：倍率只能从这里进 ----------
        // 明令：mult 必须**代码内读 TickRateMultiplier 属性**，禁从 HUD 速档名反推
        // （SmartSpeed 的前缀补丁会改写 __result，速档名只是静态档表，对激活态不成立）。
        // 全类不存在任何从速档名反推的路径；Diagnostic() 会打印本方法名作为取证锚点。
        public static string MultReadPoint { get { return "Probe.ReadTickRateMultiplier() → Verse.TickManager.get_TickRateMultiplier"; } }

        private static int ReadTicksThisFrame()
        {
            if (SeamOn) return SeamScheduled;
            return GameTicksThisFrame();
        }
        private static long ReadTicksGame()
        {
            if (SeamOn) return SeamTicksGame;
            return GameTicksGame();
        }
        private static float ReadRealtime()
        {
            if (SeamOn) return SeamRealtime;
            return GameRealtime();
        }
        /// <summary>M2：mult 的唯一来源。禁 HUD 速档名反推，见 <see cref="MultReadPoint"/>。</summary>
        public static float ReadTickRateMultiplier()
        {
            if (SeamOn) return SeamMult;
            try { TickManager tm = Find.TickManager; return tm == null ? 0f : tm.TickRateMultiplier; } catch { return 0f; }
        }

        /// <summary>逐帧唯一入口。由 Driver.Update() 在 Gate.Pump() 之前调用。
        /// 分派后进入 <see cref="FrameCore"/>——计数器/元探针/采集闸/采样都只存在于 FrameCore 一处，
        /// 因此「关闭态只有一个 bool 分支」这条不变式可以用一条代码路径证明，而不是两处各写一遍。</summary>
        public static void Frame()
        {
            if (SeamOn) { FrameCore(SeamScheduled, SeamTicksGame, SeamRealtime); return; }
            FrameCore(GameTicksThisFrame(), GameTicksGame(), GameRealtime());
        }

        // ↓↓↓ 这三个是全类**唯一**接触 Unity/Verse 运行期的叶子。
        // 单独成方法的唯一原因：UnityEngine.Time.get_realtimeSinceStartup 是 UnityEngine.CoreModule.dll 里的
        // InternalCall（**非**系统程序集的 ECall ⇒ 进程内 JIT 直接抛 SecurityException「ECall methods must be
        // packaged into a system module」，沙箱实测）。把 Unity 触点关进独立方法后，缝模式（SeamOn=true）
        // 永远不 JIT 它，因而沙箱能跑到**与生产完全相同**的 FrameCore 主体。
        private static int GameTicksThisFrame()
        {
            try { TickManager tm = Find.TickManager; return tm == null ? 0 : tm.TicksThisFrame; } catch { return 0; }
        }
        private static long GameTicksGame()
        {
            try { TickManager tm = Find.TickManager; return tm == null ? 0L : tm.TicksGame; } catch { return 0L; }
        }
        private static float GameRealtime()
        {
            try { return Time.realtimeSinceStartup; } catch { return 0f; }
        }

        private static void FrameCore(int sched, long ticks, float rt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int completed = 0, schedPrev = 0;
            if (!s2tickBaseSet) { s2tickBaseSet = true; s2lastGameTicks = ticks; s2lastRealtime = rt; }
            else if (ticks < s2lastGameTicks)
            {
                // 换档/读档：tick 计数回退 ⇒ 判别式基准作废，重置而不误报欠帧
                s2lastGameTicks = ticks; s2lastRealtime = rt; S2UnderrunFrames = 0;
            }
            else
            {
                completed = (int)(ticks - s2lastGameTicks);
                // 判别式用「上一帧排定 vs 上一帧实完」同帧配对，避开 Driver.Update 与
                // TickManager 实际 tick 之间天然差一帧的采样偏置。
                schedPrev = s2lastScheduled;
                float dt = rt - s2lastRealtime;
                if (dt >= 0f && dt < 10f) { S2LastFrameMs = dt * 1000f; S2FrameMsSum += S2LastFrameMs; }
                else if (dt >= 10f) { S2DroppedLongFrames++; S2DroppedLongSec += dt; } // T21 2B 唯一记账点（首帧/换档帧不走此支，dt<0 不计）
                S2TicksScheduled += schedPrev;
                S2TicksCompleted += completed;
                if (schedPrev > 0 && completed < schedPrev) S2UnderrunFrames++;   // 逐帧判别式，非窗均值
            }
            s2lastScheduled = sched; s2lastGameTicks = ticks; s2lastRealtime = rt;
            S2Frames++;
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg != null && Collect != cfg.ProbeCollect) Collect = cfg.ProbeCollect;   // SettingsUI 开关的唯一生效点
            // ★ 关闭态到此为止：单静态 bool 分支
            if (Collect)
            {
                if (s2rotatePending) { s2rotatePending = false; S2Rotations++; Rotate(); }
                Sample(ticks, schedPrev, completed);
            }
            // 元探针必须覆盖**整段**逐帧开销（含采样档），否则量的是"两态都一样的计数器段"，
            // 差值恒为 0 —— 早先版本把 MetaTicks 算在采集闸之前，两态读数 30.4 vs 26.1 就是这么来的。
            MetaCalls++; MetaTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        public static void NoteGameChanged() { s2gameToken++; s2rotatePending = true; }

        // ---------- 采集档：采样 + 手写 itoa（全程零字符串分配） ----------
        private static void Sample(long ticks, int schedPrev, int completed)
        {
            if (s2writer == null && !EnsureOpen()) return;
            if (s2ring == null) s2ring = new char[RingChars];
            int pos = s2len;
            // ★ R1：环满丢的是**恰好一行**（本帧），不是整批 ⇒ 只进行计数器。
            if (pos + LineChars > RingChars) { S2DroppedLines++; return; }   // 环满只丢不写：保住"至多每秒一次写入"不变式
            char[] d = s2ring;
            pos = PutLit(d, pos, "{\"k\":\"f\",\"rt_us\":"); pos = PutLong(d, pos, (long)(S2LastFrameMs * 1000f));
            pos = PutLit(d, pos, ",\"tick\":");        pos = PutLong(d, pos, ticks);
            pos = PutLit(d, pos, ",\"sch\":");         pos = PutInt(d, pos, schedPrev);
            pos = PutLit(d, pos, ",\"done\":");        pos = PutInt(d, pos, completed);
            pos = PutLit(d, pos, ",\"mult_milli\":");  pos = PutLong(d, pos, (long)(ReadTickRateMultiplier() * 1000f));
            pos = PutLit(d, pos, ",\"underrun\":");    pos = PutInt(d, pos, (schedPrev > 0 && completed < schedPrev) ? 1 : 0);
            
            //   「压根没在跑」与「健康满帧」——两种输入在 JSONL 上同形。idem=1 明确标出
            //   「本帧排定 0 个 tick」，于是三种输入各有各的签名：
            //   持续完成 tick = sch>0,underrun=0,idem=0｜必然欠帧 = sch>0,underrun=1,idem=0｜
            //   压根没在跑 = sch=0,underrun=0,idem=1。
            pos = PutLit(d, pos, ",\"idem\":");        pos = PutInt(d, pos, schedPrev == 0 ? 1 : 0);
            // ★ F-4：元探针读数进 JSONL。「探针自身开销（元探针）」列为**全局必采项**，
            //   而它原先只在 Diagnostics() 那个字符串里（属 P10 诊断面）⇒ 交付格式里根本拿不到，
            //   离线分析无从下手。
            //   统计方式是**增量**（MetaCalls/MetaTicks 的差）而不是自复位起的累计均值：
            
            
            //   MetaCalls/MetaTicks，所以本行写的是上一帧的读数。
            //   仍然全手写 itoa 进预分配 char[]：不引 StringBuilder/插值/格式化，
            //   「开启态逐帧零分配」这条不变式不动。
            pos = PutLit(d, pos, ",\"meta_ns\":");     pos = PutLong(d, pos, MetaStepNanos());
            pos = PutLit(d, pos, ",\"meta_tot_ns\":"); pos = PutLong(d, pos, MetaTotalNanos());
            pos = PutLit(d, pos, "}\n");
            s2len = pos; S2WrittenLines++;
            if (s2lastRealtime >= s2nextFlush) Flush();
        }

        // ★ S2-2·B0：以下四个手写 itoa 原语可见性放宽到 internal，供 ModuleProbe 的降级事件块
        // **复用同一套原语**（不另起一份 ⇒ 两条写出路径不可能漂）。
        internal static int PutLit(char[] d, int pos, string s)
        { for (int i = 0; i < s.Length; i++) d[pos + i] = s[i]; return pos + s.Length; }

        internal static readonly char[] NumTmp = new char[24];
        internal static int PutInt(char[] d, int pos, int v)
        {
            if (v < 0) { d[pos++] = '-'; v = -v; }
            int n = 0; do { NumTmp[n++] = (char)('0' + v % 10); v /= 10; } while (v != 0);
            while (n > 0) d[pos++] = NumTmp[--n];
            return pos;
        }
        internal static int PutLong(char[] d, int pos, long v)
        {
            if (v < 0) { d[pos++] = '-'; v = -v; }
            int n = 0; do { NumTmp[n++] = (char)('0' + (int)(v % 10L)); v /= 10L; } while (v != 0);
            while (n > 0) d[pos++] = NumTmp[--n];
            return pos;
        }
        /// <summary>零分配 JSON 字符串转义写入：\" \\ 逐字符双写，\r \n 一律折成空格（Gate.Desc 禁换行，这里同款），
        /// 超 max 截断。.NET Framework 的 StringBuilder/转义辅助每次都分配，故手写。</summary>
        internal static int PutEsc(char[] d, int pos, string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return pos;
            int n = 0;
            for (int i = 0; i < s.Length && n < max; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') { if (pos + 2 > d.Length) break; d[pos++] = '\\'; d[pos++] = c; n += 2; continue; }
                if (c == '\r' || c == '\n') c = ' ';
                if (pos >= d.Length) break;
                d[pos++] = c; n++;
            }
            return pos;
        }

        
        /// 环内只放**完整行**（帧行以 "}\n" 收尾、事件块逐行收尾），故 '\n' 个数 == 该区间行数。
        /// ⚠ 只在**丢弃路径**调用（每轮换 **≈18.9 min（≈1133 s）** 一次 + 收尾一次）⇒ 逐帧热路径零成本，不动 B0-11。
        
        ///   **48s 是「环满」间隔，被误抄成了「轮换」间隔**，两者差 ≈23 倍。
        ///   环满只是把 ring 塞满的时刻；容量轮换由 8 MiB 上限 / 每 flush ≈60 行决定，量级是一分钟级。</summary>
        private static int CountRingLines(int from, int len)
        {
            if (s2ring == null || len <= 0) return 0;
            if (from < 0) from = 0;
            if (from + len > s2ring.Length) len = s2ring.Length - from;
            int n = 0;
            for (int i = from; i < from + len; i++) if (s2ring[i] == '\n') n++;
            return n;
        }

        private static void Flush()
        {
            if (s2writer == null) return;
            // M7 容量上限：宁可不写这一批也不让文件超限（超限判在**写之前**，故文件大小恒 ≤ 上限）。
            // 丢弃的样本计入 S2DroppedLines，不静默。
            // 字节计量：采样行与首行都是 ASCII（UTF-8 下 1 字符 = 1 字节），故按字符数计字节。
            // 早先按 *2 计（按 UTF-16 计）会把有效上限压成 4MiB——沙箱实测 8MiB 上限下文件停在 4,192,908 B。
            // 容量触发的轮换原先**不计入** S2Rotations（直接调 Rotate() 而没 ++）⇒ 诊断串「轮换=0」为假。
            
            //   原先只给 S2DroppedLines +1 ⇒ 计数器数的是「批次」而名字承诺「行」。
            //   现在：批计数 +1，行计数 += 该批**实际行数**（环内每行以 \n 收尾）。
            if (s2bytes + s2len > MaxFileBytes) { S2DroppedBatches++; S2DroppedLines += CountRingLines(0, s2len); s2len = 0; S2Rotations++; Rotate(); return; }
            try
            {
                if (s2len > 0) { S2Writes++; s2writer.Write(s2ring, 0, s2len); s2bytes += s2len; s2len = 0; }
                s2writer.Flush(); S2Flushes++;
            }
            catch (Exception e) { S2LastError = (e.GetType().Name + ": " + e.Message).Replace('\r', ' ').Replace('\n', ' '); SelfQuiet("采集写入"); s2dead = true; }
            s2nextFlush = s2lastRealtime + 1f;
        }

        private static bool EnsureOpen()
        {
            if (s2writer != null) return true;
            if (s2dead) return false;
            string created = null;
            try
            {
                string dir = ProbeDir();
                if (dir == null) { S2LastError = "日志目录不可解析（自定义目录非法或默认目录不可用）"; SelfQuiet("日志目录不可解析"); s2dead = true; return false; }
                S2FileOps++; Directory.CreateDirectory(dir);
                s2turn++;
                // M9：文件名与首行一律本地时；不用 UtcNow（历史上曾把 UTC 时间戳当本地用）
                created = Path.Combine(dir, "rimlean-probe-"
                    + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-"
                    + s2turn.ToString(CultureInfo.InvariantCulture) + ".jsonl");
                S2Path = created;
                S2FileOps++; s2writer = new StreamWriter(S2Path, false, new UTF8Encoding(false));
                s2writer.NewLine = "\n";
                s2bytes = 0; s2len = 0; s2nextFlush = s2lastRealtime + 1f;
                s2sumBaseFrames = S2DroppedLongFrames; s2sumBaseSec = S2DroppedLongSec; // T21 2B：分片基线
                WriteHeader();
                TrimOld();
                return true;
            }
            catch (Exception e)
            {
                // fail-closed 必做三件事：关掉半开的句柄、删掉**本次刚建的**残文件（无首行的文件按规格作废）、
                // 清空对外路径。否则会留下"有行无首行"的坏文件，并让后续读到 null 路径。
                S2LastError = (e.GetType().Name + ": " + e.Message).Replace('\r', ' ').Replace('\n', ' ');
                try { if (s2writer != null) { s2writer.Dispose(); } } catch { }
                s2writer = null; s2len = 0; S2Path = null;
                if (created != null) { try { S2FileOps++; File.Delete(created); } catch { } }
                SelfQuiet("采集文件建立"); s2dead = true; return false;
            }
        }

        private static void Rotate()
        {
            CloseCollect();
            if (Collect) EnsureOpen();
        }

        public static void CloseCollect()
        {
            lock (Sync)
            {
                try
                {
                    if (s2writer != null)
                    {
                        // ★ F-1：CloseCollect 是**退出**（Gate.Shutdown ← Driver.OnApplicationQuit）
                        // 与**轮换**（Rotate）的共同路径，而它原先把 s2ring[0..s2len] 直接写出、
                        // **全程没有容量判定**（Flush() 有）⇒ 收尾那一次写能把文件推过 8MiB 上限。
                        // 改前产物沙箱实测：8 次收尾 **2 次超限**，最坏 8,390,299 B > 8,388,608 B（+1,691）。
                        // 计量方式与 Flush() **逐字同款**：超限则丢弃本批并计数，绝不写进已判满的文件。
                        // ⚠ 这里**不能**调 Rotate()：Rotate() 本身就调 CloseCollect() ⇒ 无限递归。
                        //   轮换后的新文件由调用方 Rotate() 在本方法返回后 EnsureOpen() 打开。
                        // ★ R1：同 Flush() 的计量方式 —— 丢整批 ⇒ 批计数 +1、行计数 += 实际行数。
                        if (s2len > 0 && s2bytes + s2len > MaxFileBytes) { S2DroppedBatches++; S2DroppedLines += CountRingLines(0, s2len); s2len = 0; }
                        // ★ S2-2·B0：降级事件块追加在本批之后，仍走**同一句判超限、同一把锁、同一个 writer**。
                        //   事件行**不是**帧行：帧行严格保持 10 键 / LineChars=512（B0-10 判据），
                        //   事件块有独立预算、独立写入点（会话收尾 / 轮换 / 退出，共用 CloseCollect 这一咽喉）。
                        int evn = ModuleProbe.BuildEventBlock(s2ring, s2len, RingChars);
                        if (evn > 0)
                        {
                            // ★ R1：这里丢的是**事件块** s2ring[s2len .. s2len+evn)，帧行本身仍会写出。
                            if (s2bytes + s2len + evn > MaxFileBytes) { S2DroppedBatches++; S2DroppedLines += CountRingLines(s2len, evn); }
                            else s2len += evn;
                        }
                        // T21 2B 长帧汇总行：本分片增量（当前值−分片基线），与事件块同一容量判；
                        // 超限计丢批+丢行。帧行 10 键不变式不动（独立行、独立写入点，共用 CloseCollect 咽喉）。
                        if (s2ring != null)
                        {
                            long dFrames = S2DroppedLongFrames - s2sumBaseFrames;
                            long dUs = (long)((S2DroppedLongSec - s2sumBaseSec) * 1000000.0);
                            if (dFrames < 0) dFrames = 0;
                            if (dUs < 0) dUs = 0;
                            if (s2len + 128 > RingChars || s2bytes + s2len + 128 > MaxFileBytes) { S2DroppedBatches++; S2DroppedLines++; }
                            else
                            {
                                int sp = s2len;
                                sp = PutLit(s2ring, sp, "{\"k\":\"sum\",\"dropped_long_frames\":");
                                sp = PutLong(s2ring, sp, dFrames);
                                sp = PutLit(s2ring, sp, ",\"dropped_long_sec_us\":");
                                sp = PutLong(s2ring, sp, dUs);
                                sp = PutLit(s2ring, sp, "}\n");
                                s2len = sp;
                            }
                        }
                        ModuleProbe.ResetEvents();
                        if (s2len > 0) { S2Writes++; s2writer.Write(s2ring, 0, s2len); s2bytes += s2len; s2len = 0; }
                        s2writer.Flush(); s2writer.Dispose();
                    }
                }
                
                // 静默吞掉 —— 实测该路径下一整批帧行消失、0 字节写入、writer 未 Dispose，
                // 而 S2Writes **仍报 1**（计数器在 Write 之前 ++，于是「没写成功」被读成「写成功」）。
                // 现在至少记一个失败计数并留一行可读原因，**不许静默**。
                catch (Exception e)
                {
                    S2CloseFailures++;
                    S2LastError = (e.GetType().Name + ": " + e.Message).Replace('\r', ' ').Replace('\n', ' ');
                    SelfQuiet("采集收尾");
                }
                s2writer = null; S2Path = null;
            }
        }

        /// <summary>日志/采集文件所在目录。统一由 <see cref="CurrentLogDir"/> 解析（含缝模式 SeamOn 语义）；
        /// 解析不出来就 fail-closed（不开文件通道），绝不去别处找地方写。</summary>
        public static string ProbeDir()
        {
            return CurrentLogDir();
        }

        // ---------- 日志目录统一解析与自家日志管理 ----------
        public static string DefaultLogDir()
        {
            if (SeamOn)
            {
                if (!string.IsNullOrEmpty(SeamLogRoot)) return SeamLogRoot;
                return null;
            }
            try { return Path.Combine(GenFilePaths.ConfigFolderPath, DefaultLogFolderName); }
            catch { return null; }
        }

        public static string ValidateLogDir(string candidate, out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(candidate)) { reason = "目录为空"; return null; }
            if (!Path.IsPathRooted(candidate)) { reason = "必须是绝对路径"; return null; }
            for (int i = 0; i < candidate.Length; i++)
            {
                char c = candidate[i];
                if (char.IsControl(c)) { reason = "含控制字符"; return null; }
                if (c == '"' || c == '<' || c == '>' || c == '|' || c == '*' || c == '?') { reason = "含非法字符"; return null; }
                if (c == ':' && i != 1) { reason = "冒号只允许出现在盘符位置"; return null; }
            }
            string full;
            try { full = Path.GetFullPath(candidate); }
            catch { reason = "路径无法规范化"; return null; }
            foreach (string seg in full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                if (seg == "..") { reason = "含上级目录段"; return null; }
            }
            string root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) && full.Equals(root, StringComparison.OrdinalIgnoreCase)) { reason = "不允许使用盘符根目录"; return null; }
            if (IsUnderSystemDir(full)) { reason = "不允许使用系统目录"; return null; }
            try
            {
                Directory.CreateDirectory(full);
                string probe = Path.Combine(full, "rimlean-dir-probe.tmp");
                File.WriteAllText(probe, "");
                File.Delete(probe);
            }
            catch { reason = "目录不可写或无权限"; return null; }
            return full;
        }

        public static string CurrentLogDir()
        {
            lock (Sync)
            {
                if (s_logDirCache != null) return s_logDirCache;
                string dir = null;
                string reason = null;
                if (SeamOn)
                {
                    if (!string.IsNullOrEmpty(SeamLogRoot)) dir = SeamLogRoot;
                    else if (!string.IsNullOrEmpty(SeamContentRoot)) dir = Path.Combine(SeamContentRoot, "probe");
                    else reason = "缝模式下无可用根目录";
                }
                else
                {
                    string custom = null;
                    try { var cfg = RimLeanMod.Config; custom = cfg == null ? null : cfg.CustomLogDir; } catch { custom = null; }
                    if (!string.IsNullOrEmpty(custom))
                    {
                        string validated = ValidateLogDir(custom, out reason);
                        if (validated != null) dir = validated;
                        else dir = DefaultLogDir();
                    }
                    else dir = DefaultLogDir();
                }
                if (dir == null)
                {
                    s_logDirFallbackReason = reason ?? "默认目录不可用";
                    return null;
                }
                s_logDirCache = dir;
                s_logDirFallbackReason = reason ?? "";
                return dir;
            }
        }

        public static void InvalidateLogDirCache()
        {
            lock (Sync) { s_logDirCache = null; s_logDirFallbackReason = ""; }
        }

        public static string LogDirFallbackReason { get { lock (Sync) { return s_logDirFallbackReason ?? ""; } } }

        public static string LogDirStatusLine()
        {
            string dir = CurrentLogDir();
            double mb = LogDirUsageBytes() / 1048576.0;
            int count = CountOwnLogFiles();
            string line = "日志目录=" + (dir ?? "不可用") + "｜占用=" + mb.ToString("0.00", CultureInfo.InvariantCulture) + " MB｜文件=" + count;
            string reason = LogDirFallbackReason;
            if (reason.Length > 0) line += "｜自定义目录已回退默认：" + reason;
            return line;
        }

        public static long LogDirUsageBytes()
        {
            long total = 0;
            try
            {
                foreach (string f in OwnLogFiles(CurrentLogDir()))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        public static int CountOwnLogFiles()
        {
            int n = 0;
            try { foreach (string f in OwnLogFiles(CurrentLogDir())) n++; } catch { }
            return n;
        }

        private static IEnumerable<string> OwnLogFiles(string dir)
        {
            if (string.IsNullOrEmpty(dir)) yield break;
            string[] files;
            try { files = Directory.GetFiles(dir); } catch { yield break; }
            foreach (string f in files)
            {
                string name = Path.GetFileName(f);
                foreach (string prefix in OwnLogPrefixes)
                {
                    if (name.StartsWith(prefix, StringComparison.Ordinal)) { yield return f; break; }
                }
            }
        }

        public static int ClearOwnLogs(out int failed)
        {
            failed = 0;
            int deleted = 0;
            lock (Sync)
            {
                CloseFile();
                if (s2writer != null)
                {
                    try { s2writer.Flush(); s2writer.Dispose(); } catch { }
                    s2writer = null;
                }
                s2bytes = 0; s2len = 0; S2Path = null; s2rotatePending = false;
                string dir = CurrentLogDir();
                if (dir == null) return 0;
                foreach (string f in OwnLogFiles(dir))
                {
                    try { File.Delete(f); deleted++; } catch { failed++; }
                }
            }
            return deleted;
        }

        public static bool OpenLogDir(out string error)
        {
            error = null;
            try
            {
                string dir = CurrentLogDir();
                if (dir == null) { error = "日志目录不可用"; return false; }
                Directory.CreateDirectory(dir);
                var psi = new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true };
                // 走反射调用 Process.Start：Process 继承 System.ComponentModel.Component，
                // 本仓编译引用集不含 System.ComponentModel.Primitives，直接静态引用会编译失败。
                Type pt = Type.GetType("System.Diagnostics.Process, System.Diagnostics.Process");
                if (pt == null) { error = "Process 类型不可用"; return false; }
                MethodInfo start = pt.GetMethod("Start", BindingFlags.Public | BindingFlags.Static, null,
                    new Type[] { typeof(System.Diagnostics.ProcessStartInfo) }, null);
                if (start == null) { error = "Process.Start 不可用"; return false; }
                start.Invoke(null, new object[] { psi });
                return true;
            }
            catch (Exception e) { error = (e.GetType().Name + ": " + e.Message).Replace('\r', ' ').Replace('\n', ' '); return false; }
        }

        public static bool SetCustomLogDir(string candidate, out string message)
        {
            message = "";
            lock (Sync)
            {
                var cfg = RimLeanMod.Config;
                if (cfg == null) { message = "配置不可用"; return false; }
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    cfg.CustomLogDir = "";
                    InvalidateLogDirCache();
                    message = "已恢复默认日志目录";
                    return true;
                }
                string reason;
                string validated = ValidateLogDir(candidate, out reason);
                if (validated == null)
                {
                    message = "目录无效：" + reason;
                    return false;
                }
                cfg.CustomLogDir = validated;
                InvalidateLogDirCache();
                message = "日志目录已设为：" + validated;
                return true;
            }
        }

        private static bool IsUnderSystemDir(string full)
        {
            string[] roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
            };
            foreach (string r in roots)
            {
                if (string.IsNullOrEmpty(r)) continue;
                string rn = Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar);
                if (full.Equals(rn, StringComparison.OrdinalIgnoreCase) || full.StartsWith(rn + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ---------- 统一例外上报器 ----------
        public static void ReportException(int slot, string moduleId, Exception e)
        {
            if (e == null) return;
            if (e is OutOfMemoryException || e is StackOverflowException)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw();
                return;
            }
            if (s_reportBusy) { s_errReentrant++; return; }
            try
            {
                s_reportBusy = true;
                try { ReportExceptionCore(slot, moduleId, e); }
                catch { s_errWriteFail++; }
            }
            finally { s_reportBusy = false; }
        }

        private static void ReportExceptionCore(int slot, string moduleId, Exception e)
        {
            string mod = string.IsNullOrEmpty(moduleId) ? ("slot#" + slot.ToString(CultureInfo.InvariantCulture)) : moduleId;
            string typeName = e.GetType().FullName ?? "未知类型";
            string key = mod + "｜" + typeName;
            bool first;
            int count;
            lock (Sync)
            {
                s_errTotal++;
                first = !s_errCounts.TryGetValue(key, out count);
                if (first)
                {
                    if (s_errCounts.Count >= MaxErrorDistinctKeys) { s_errOverflow++; return; }
                    count = 0;
                    s_errCounts[key] = 1;
                }
                else
                {
                    count++;
                    s_errCounts[key] = count;
                }
                if (first)
                {
                    WriteErrorLog(e.ToString());
                    s_errWritten++;
                }
                else if (count == 100 || count == 1000 || count == 10000 || (count > 10000 && count % 10000 == 0))
                {
                    WriteErrorLog("重复摘要：" + mod + " / " + typeName + " 第 " + count.ToString(CultureInfo.InvariantCulture) + " 次");
                    s_errWritten++;
                }
                else
                {
                    s_errSuppressed++;
                }
            }
            if (first)
            {
                string msg = (e.Message ?? "").Replace('\r', ' ').Replace('\n', ' ');
                if (msg.Length > 160) msg = msg.Substring(0, 160);
                try { Log.Warning("[边缘性能] 模块异常已记录（首次，完整堆栈见日志）：" + mod + " / " + typeName + "：" + msg); } catch { }
            }
        }

        private static void WriteErrorLog(string text)
        {
            string dir = CurrentLogDir();
            if (dir == null) { s_errWriteFail++; return; }
            try
            {
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "RimLeanExceptions.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxErrorLogBytes) RotateErrorLog(dir, path);
                using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    sw.WriteLine(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + " " + text);
                    sw.Flush();
                }
            }
            catch { s_errWriteFail++; }
        }

        private static void RotateErrorLog(string dir, string current)
        {
            try
            {
                string last = Path.Combine(dir, "RimLeanExceptions.log.7");
                if (File.Exists(last)) File.Delete(last);
                for (int i = 6; i >= 1; i--)
                {
                    string from = Path.Combine(dir, "RimLeanExceptions.log." + i);
                    string to = Path.Combine(dir, "RimLeanExceptions.log." + (i + 1));
                    if (File.Exists(from)) File.Move(from, to);
                }
                File.Move(current, Path.Combine(dir, "RimLeanExceptions.log.1"));
            }
            catch { }
        }

        private static void TrimOldP10()
        {
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (dir == null) return;
                string[] files = Directory.GetFiles(dir, "RimLean_探针_*.log");
                if (files.Length <= MaxP10HistoryFiles) return;
                Array.Sort(files, StringComparer.Ordinal);
                string keep = Path.GetFileName(filePath);
                int todo = files.Length - MaxP10HistoryFiles;
                for (int i = 0; i < files.Length && todo > 0; i++)
                {
                    if (string.Equals(Path.GetFileName(files[i]), keep, StringComparison.Ordinal)) continue;
                    try { File.Delete(files[i]); todo--; } catch { }
                }
            }
            catch { }
        }

        public static string ExceptionReportSummary()
        {
            lock (Sync)
            {
                string dir = CurrentLogDir();
                return "异常上报｜独立键=" + s_errCounts.Count.ToString(CultureInfo.InvariantCulture)
                    + "｜总次数=" + s_errTotal.ToString(CultureInfo.InvariantCulture)
                    + "｜已写=" + s_errWritten.ToString(CultureInfo.InvariantCulture)
                    + "｜去重抑制=" + s_errSuppressed.ToString(CultureInfo.InvariantCulture)
                    + "｜溢出=" + s_errOverflow.ToString(CultureInfo.InvariantCulture)
                    + "｜写失败=" + s_errWriteFail.ToString(CultureInfo.InvariantCulture)
                    + "｜递归拦截=" + s_errReentrant.ToString(CultureInfo.InvariantCulture)
                    + "｜错误日志路径=" + (dir == null ? "不可用" : Path.Combine(dir, "RimLeanExceptions.log"));
            }
        }

        private static void TrimOld()
        {
            // M7：轮换文件数上限。**只删本目录自己前缀的文件**，绝不碰旁人的文件。
            try
            {
                S2FileOps++;
                string dir = Path.GetDirectoryName(S2Path);
                string[] files = Directory.GetFiles(dir, "rimlean-probe-*.jsonl");
                if (files.Length <= MaxRotatedFiles) return;
                Array.Sort(files, StringComparer.Ordinal);
                string keep = Path.GetFileName(S2Path);
                // 要删的数量按总数算，删的过程中跳过当前文件——早先写成"遇到当前文件就 continue"，
                // 当最旧的文件恰好是当前文件时一轮没删成，总数卡在 MaxRotatedFiles+1（沙箱实测 9 > 8）。
                int todo = files.Length - MaxRotatedFiles;
                for (int i = 0; i < files.Length && todo > 0; i++)
                {
                    if (string.Equals(Path.GetFileName(files[i]), keep, StringComparison.Ordinal)) continue;
                    S2FileOps++; File.Delete(files[i]); todo--;
                }
            }
            catch { }
        }

        /// <summary>M6 游戏版本的**唯一**来源。原先有两份逐字重复的 Verse.VersionControl 查找
        /// （EnsureFile 与 WriteHeader 各一份），两处都错，且 WriteHeader 那处在**每开一个文件**时
        /// 都要付一次查找代价。
        ///
        /// F-2（真值）：<c>Verse.VersionControl</c> 在游戏里**根本不存在**。本轮用 PEReader 把
        /// Assembly-CSharp.dll 的全部类型定义枚举了一遍：TYPEDEFS=16158，名为 VersionControl 的类型
        /// **只有 1 个**，命名空间 Verse 命中 **0** 个、RimWorld 命中 **1** 个 ⇒ 真实名字是
        /// <c>RimWorld.VersionControl</c>。旧串让 game_version **恒为 "-"**，且在真游戏进程里也一样，
        /// 不是沙箱的环境边界。
        ///
        /// F-3（代价）：<c>AccessTools.TypeByName</c> 未命中时会遍历全部已加载程序集的全部类型。
        /// 沙箱实测（产品真实宿主 PS5.1/.NET Framework 4.8，36 个已加载程序集）：
        ///   未命中 <c>Verse.VersionControl</c>   1st = 3,894,888 B   2nd = 6,233,408 B（**无有效缓存**）
        ///   命中   <c>RimWorld.VersionControl</c> 1st =       776 B   2nd =       776 B
        ///   缓存住 PropertyInfo 后 <c>GetValue(null,null)</c> 稳态 = **0 B**，真值 <c>1.6.4871</c>
        /// ⇒ 修法 = 改名 **加** 一次性静态缓存：首次之后每次开文件 **0 次**类型查找、0 B 分配。
        ///
        
        /// （<c>getterStatic=True</c>）——静态类里的属性 Roslyn 不发 PropertyAttributes.Static 标志。
        /// 按 propStatic 去判「要不要传实例」会把真值改坏。以 getter 为准，<c>GetValue(null,null)</c> 正确。
        ///
        /// 只解析一次：调用点只有写入（EnsureFile / WriteHeader），都在 Unity 主循环里，
        /// 那时游戏程序集必然已加载，故不存在「查早了要重试」的场景。</summary>
        private static string GameVersionString()
        {
            if (!s2vcTried)
            {
                s2vcTried = true;
                try
                {
                    Type vc = AccessTools.TypeByName("RimWorld.VersionControl");
                    if (vc != null) s2vcProp = AccessTools.Property(vc, "CurrentVersionString");
                }
                catch { }
            }
            if (s2vcProp == null) return "-";
            try { return (s2vcProp.GetValue(null, null) as string) ?? "-"; }
            catch { return "-"; }
        }

        private static readonly long MetaFreq = System.Diagnostics.Stopwatch.Frequency;
        /// <summary>元探针**增量**读数：自上一条采样行以来的逐帧**平均**自身耗时（纳秒）。
        /// 稳态（一帧一行）下它就是上一帧的瞬时值——正是能暴露轮换帧 MB 级尖峰的粒度。
        /// 采集档刚被打开时窗口会跨过关闭期间的那些帧，此时它是那段的均值，仍是有效读数。</summary>
        private static long MetaStepNanos()
        {
            long c = MetaCalls, t = MetaTicks;
            long dc = c - s2lastMetaCalls;
            long ns = dc > 0 ? (long)((double)(t - s2lastMetaTicks) * 1e9 / MetaFreq) : 0L;
            s2lastMetaCalls = c; s2lastMetaTicks = t;
            return ns;
        }
        /// <summary>元探针**累计**总耗时（纳秒）。原始量而非均值，离线可据此重算任意统计方式。</summary>
        private static long MetaTotalNanos()
        { return (long)((double)MetaTicks * 1e9 / MetaFreq); }

        // ---------- 首行：M6 四要素 + M9 时区 + M10 可信度标注 ----------
        private static void WriteHeader()
        {
            string game = GameVersionString();
            string sha16 = "-";
            try { string h = Gate.Hash(typeof(Probe).Assembly.Location); if (h != null && h.Length >= 16) sha16 = h.Substring(0, 16); } catch { }
            // ★ S2-2·B0：ids 提出来给 ab_schema 块复用（manifest 未登记数必须在首行报出来）。
            string[] ids = SeamModuleIds ?? Gate.Modules.Select(m => m.Id).ToArray();
            string mods = string.Join(",", ids);
            TimeZoneInfo tz = TimeZoneInfo.Local;
            
            // 而且**两个宿主都抛**——本轮沙箱实测 PS5.1/.NET Framework 4.8 与 pwsh7/.NET 10
            
            
            // 手工拼是对的：它一旦抛就会把整个文件通道带走，故此处不依赖任何自定义格式串。
            int offMin = (int)tz.GetUtcOffset(DateTime.Now).TotalMinutes;
            int offAbs = offMin < 0 ? -offMin : offMin;
            string offs = (offMin < 0 ? "-" : "+")
                + (offAbs / 60).ToString("00", CultureInfo.InvariantCulture) + ":"
                + (offAbs % 60).ToString("00", CultureInfo.InvariantCulture);
            var sb = new StringBuilder(1024);
            sb.Append("{\"schema\":\"").Append(SchemaVersion).Append('"');
            sb.Append(",\"game_version\":\"").Append(Escape(game)).Append('"');
            sb.Append(",\"build_sha16\":\"").Append(sha16).Append('"');
            sb.Append(",\"modules\":\"").Append(mods).Append('"');
            sb.Append(",\"timezone\":\"").Append(Escape(tz.Id)).Append(" UTC").Append(offs).Append('"');
            sb.Append(",\"generated_local\":\"").Append(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)).Append('"');
            sb.Append(",\"trust\":\"limited\"");
            
            //   · PEND-001 曾是空壳编号；维护者认定 PEND-001=A =「TPS 读数从错值变真值」⇒ 对应 R35（SimpleMovingAverage
            //     warmup 谓词修正）。R35 已获准安装，但尚无实机读数证实 TPS 读数已变真值。
            
            //     TestMathPerf/RandTests/PerfTest 等调试工具均手动触发、零常驻成本；状态=已确认通过·观察，不是缺陷）。
            //   ⇒ trust=limited 继续保留（尚无实测证据），但把原先「未修」的模糊说法订正为上面这条准确说明。
            sb.Append(",\"pend_001\":\"").Append(PendId).Append(":").Append(TrustMarker)
              .Append(" trust=limited 保留：该编号条目已由维护者认定为已确认项（TPS 读数从错值变真值，对应 SimpleMovingAverage warmup 谓词修正；该修正已获准安装，但尚无实机读数证实）；该观察条目（Stopwatch 实例盘点，TickManager.clock 为唯一常驻实例、调试基准工具手动触发零常驻成本，非缺陷）\"");
            sb.Append(",\"forbidden_metrics\":\"").Append(Escape(string.Join(",", ForbiddenMetrics))).Append('"');
            
            // build_sha16/modules）**一个都没动**，本块是**追加**。
            
            //   否则维护者会把被污染的差值当因果（该决定的薄弱环节 #2）。
            sb.Append(",\"ab_schema_ver\":\"").Append(ModuleProbe.AbSchemaVer).Append('"');
            sb.Append(",\"ab_schema\":\"rot_order=slot-asc;window_unit=game_tick;agg=p50+p95;mean=forbidden;"
                + "timer_mode=" + ProbeTimerModeText() + ";fallback_def=" + ModuleProbe.FallbackDef
                + ";admission=manifest_registered AND sidefx_pure AND witness_paired;"
                + "any_fail=window_AB_default AND unpaired_reason_required;"
                
                
                //   不是从任何 schema 派生的。schema 行是首行唯一的自述块，
                //   不在这里定义，下一个读首行的人只能回头读源码。
                //   定义逐字对齐 ModuleProbe.Witness 的四态（见 ModuleProbe.WitnessText）：
                
                
                
                //   「应打点」= hit/miss/fallback 减去该模块在「本模块不适用」表里登记的槽。
                //   ⚠ witness 与 unpaired 是**两条独立的轴**：unpaired 先过 SideFx 闸，
                //     现值 353 行 SideFx **无一 PURE**（PURE=0 / IMPURE=3 / UNKNOWN=350） ⇒ unpaired 恒 R-BLOCK-SIDEFX-NOT-PURE（零信息量），
                //     **不可**用它反推见证态。
                + "witness_key=w;witness_states=UNENTERED|INERT|PARTIAL_INERT|PAIRED;"
                + "witness_inert_names_key=iv;witness_inert_names=nonempty_only_when_PARTIAL_INERT;"
                + "witness_applicable=hit,miss,fallback_minus_slot_not_applicable_table;"
                + "witness_reachable_def=any_manifest_row_sidefx_PURE(so_witness_reason_codes_reachable);"
                + "cross_module_contamination=ACCEPTED_RISK(not serial-exclusive);v2_join_with_v3=FORBIDDEN\"");
            
            
            //   现状实测 = false（现值 353 行 SideFx **无一 PURE**（PURE=0 / IMPURE=3 / UNKNOWN=350））⇒ 见证类原因码
            //   （WITNESS_INERT / WITNESS_PARTIAL / WITNESS_NONE）当前**不可达**。
            //   把它做成可测读数，「这件事就不必靠再读一遍源码才能发现」。
            
            sb.Append(",\"witness_reachable\":").Append(ModuleProbe.WitnessSideFxReachable() ? "true" : "false");
            
            //   Gate.Block 的 `if (s.Blocked) return;` 守卫在事件登记**之前**，同一 ModuleState
            //   实例只会记一次 ⇒ 设计承诺的「同键 3600 次 = 1 行、n=3600」在生产路径达不到。
            //   本字段把这条说明写进首行，**使它成为可见事实而不是隐性事实**；
            //   离线读数看到 n=1 时不必再怀疑去重失效。夹具每次 new ModuleState 时守卫不生效，
            //   故夹具里能拿到 n>1，那是夹具形态差异，不是生产读数。
            sb.Append(",\"ev_block_n_caveat\":\"production_path_n_always_1(Gate.Block_returns_early_on_s.Blocked_before_NoteBlock);"
                + "dedup_by_key_still_applies_but_same_ModuleState_blocks_only_once\"");
            sb.Append(",\"pend_010\":\"SchemaVersion v2→v3：PEND-010 尚无结论，按默认接受作废；v2 与 v3 不可 join\"");
            sb.Append(",\"coexist_policy_version\":\"").Append(CoexistPolicy.PolicyVersion).Append('"');
            sb.Append(",\"zero_not_inactive\":\"各计数字段为会话累计（换Game/Release清零）；读数 0 仅表示本会话该通道无对应事件，不等于模块未运行，未运行与否以 StateField（Active/Blocked）为准\"");
            sb.Append(",\"ab_mask_hex\":\"0x");
            // ⚠ ab_mask_hex 只装 6 个掩码字里的第 0 个（bit 0..63），不是全掩码；
            //   完整位计数见 ab_mask_bits。
            sb.Append(Hex16(ModuleProbe.ProbeAbMask));
            sb.Append("\",\"ab_mask_bits\":").Append(ModuleProbe.MaskBits().ToString(CultureInfo.InvariantCulture));
            // ★ F4 / B0-21③：取**实测长度**，不取常量 ManifestRows。
            //   取常量时，「常量忘了跟着表改」与「表多了一行」在首行上长得一模一样，
            //   离线读数无法分辨——而这正是 G2 删行静默通过的那条路。实测长度让两者立即分歧
            //   （且 SelfCheck 已先行抛错，正常根本走不到这里写出一个不一致的值）。
            sb.Append(",\"manifest_rows\":").Append(ModuleProbe.Manifest.Length.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"manifest_unregistered\":").Append(ModuleProbe.CountSideFxMismatch(ids).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sidefx_mismatch_hits\":").Append(ModuleProbe.SideFxMismatchHits.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sidefx_pure\":").Append(ModuleProbe.CountSideFx(ProbeSideFx.PURE).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sidefx_impure\":").Append(ModuleProbe.CountSideFx(ProbeSideFx.IMPURE).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sidefx_unknown\":").Append(ModuleProbe.CountSideFx(ProbeSideFx.UNKNOWN).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"anchors_checked\":").Append((ModuleProbe.AnchorChecked ? ModuleProbe.AnchorRows : 0).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"anchor_ref\":\"method-name-only(no line numbers)\"");
            sb.Append(",\"slots\":");
            ModuleProbe.AppendSlotReadings(sb);
            sb.Append(",\"max_bytes\":").Append(MaxFileBytes.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"max_files\":").Append(MaxRotatedFiles.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sum_keys\":\"k=sum;dropped_long_frames;dropped_long_sec_us\""); // T21 2B：仅声明键名，不写数值（彼时开局值）
            sb.Append('}');
            S2FileOps++; s2writer.WriteLine(sb.ToString());
            // 原先漏计首行末尾那个换行符（1 B）⇒ 潜伏 off-by-one，容量判定会白送 1 B 额度。
            s2bytes += Encoding.UTF8.GetByteCount(sb.ToString()) + s2writer.NewLine.Length;
        }

        
        private static string Hex16(ulong v)
        {
            const string Hex = "0123456789abcdef";
            var sb = new StringBuilder(16);
            for (int s = 60; s >= 0; s -= 4) sb.Append(Hex[(int)((v >> s) & 0xFUL)]);
            return sb.ToString();
        }
        /// <summary>timer_mode 的枚举定义，登记进首行（paired|ab|none）。B0 只登记定义，窗口机制是 B4。</summary>
        private static string ProbeTimerModeText() { return "paired|ab|none"; }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        }

        /// <summary>夹具用：复位采集档与计数（生产路径不会调用）。</summary>
        public static void HarnessReset()
        {
            CloseCollect();
            if (s2ring == null) s2ring = new char[RingChars];
            s2len = 0; s2bytes = 0; s2turn = 0; s2dead = false; s2rotatePending = false;
            S2FileOps = 0; S2Writes = 0; S2Flushes = 0; S2WrittenLines = 0; S2DroppedLines = 0; S2DroppedBatches = 0; S2Rotations = 0; S2CloseFailures = 0; S2EvNoteFailed = 0; S2Path = null; S2LastError = "";
            S2Frames = 0; S2TicksScheduled = 0; S2TicksCompleted = 0; S2UnderrunFrames = 0; S2FrameMsSum = 0f; S2LastFrameMs = 0f;
            S2DroppedLongFrames = 0; S2DroppedLongSec = 0.0; s2sumBaseFrames = 0; s2sumBaseSec = 0.0; // T21 2B 长帧记账复位（夹具用）
            s2tickBaseSet = false; s2lastGameTicks = 0; s2lastScheduled = 0; s2lastRealtime = 0f; s2nextFlush = 0f;
            MetaCalls = 0; MetaTicks = 0; s2lastMetaCalls = 0; s2lastMetaTicks = 0;
            s_errCounts.Clear(); s_errTotal = 0; s_errWritten = 0; s_errSuppressed = 0; s_errOverflow = 0; s_errWriteFail = 0; s_errReentrant = 0;
            s_coexistAllowCodes.Clear(); s_coexistBlockCodes.Clear();
        }
    }
}
