extern alias XmlCore;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Globalization;
using System.Threading;
using XmlDocument = XmlCore::System.Xml.XmlDocument;
using XmlNode = XmlCore::System.Xml.XmlNode;
using XmlWriter = XmlCore::System.Xml.XmlWriter;
using XmlWriterSettings = XmlCore::System.Xml.XmlWriterSettings;
using XmlReader = XmlCore::System.Xml.XmlReader;
using XmlReaderSettings = XmlCore::System.Xml.XmlReaderSettings;
using XmlResolver = XmlCore::System.Xml.XmlResolver;
using DtdProcessing = XmlCore::System.Xml.DtdProcessing;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimLean
{
    /// <summary>
    /// 宿主代际。RimLean 的补丁锚点是对着某个具体游戏版本的 IL 写的，跨代沿用即失效，
    /// 所以「模块是否允许在当前宿主上安装」必须逐模块显式声明，而不是只靠全局哈希。
    /// 默认 V16 = fail-closed：老模块不会因为「没写声明」而被顺带放行到新代际。
    /// </summary>
    [Flags]
    public enum HostGen
    {
        None = 0,
        V17 = 2,
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class LeanModuleAttribute : Attribute
    {
        public readonly string Id, Name;
        public readonly int Tier;
        /// <summary>本模块允许安装的宿主代际。第二阶段起统一为 RimWorld 1.7。</summary>
        public readonly HostGen Hosts;
        public LeanModuleAttribute(string id, string name, int tier, HostGen hosts = HostGen.V17)
        { Id = id; Name = name; Tier = tier; Hosts = hosts; }
    }
    // 时限数字只定义在此处；模块别名与诊断共用，不改所有者维护的合同字符串。
    
    internal static class DeferralTiming
    {
        internal const int PathRequestDelayTicks = 2;
        internal const int WorkRetryStepTicks = 15;
        internal const int WorkRetryHoldOffsetTicks = WorkRetryStepTicks - 1;
        internal const int WorkRetryDeadlineTicks = WorkRetryStepTicks + WorkRetryHoldOffsetTicks;
        internal const int WorkRetryExtraDelayTicks = WorkRetryStepTicks;
        internal const int CombinedExtraDelayTicks = PathRequestDelayTicks + WorkRetryExtraDelayTicks;
    }

    public enum BlockKind { Hard, Soft }

    public sealed class ModuleState
    {
        public string Id, Name, Owner, Reason = "", Label = "", ContractId, ContractDescription = "";
        public int Tier;
        public volatile bool Active, Blocked;
        public bool Wanted, Patched, LetterPending, ReleasePending, WaitingConsent, YieldLetterPending;
        public bool Validated;                       // T14 F1 安全网：Validate(s)（含快照）是否已执行
        public string DiagReason = "";               // T14 F2 诊断开关跳过原因（非空时 UI 显示）
        public BlockKind BlockSeverity = BlockKind.Hard;
        public string SoftBlockReason = "";
        public MethodBase[] Targets, Dependencies;
        public Type PatchClass;
        public Action Clear;
        public Harmony Harmony;
        public long Hits, Misses; // T21 2B：会话量，换Game/Release 经 Gate.ResetCounters 与私有 Clear() 同点清零
        // T12-A · P0-01 窗口 A/B 共存状态（全部只由 Gate 写；PresetEngine/SettingsUI 只读）。
        public string BlockCode = "";                 // 结构化阻断码（COEXIST_BLOCK / COEXIST_YIELD / BLOCK_* / ALLOW_*）
        public CoexistVerdict LastCoexist;            // 最近一次 ④ 级裁决（诊断用）
        public BaselineSnapshot Baseline;             // 窗口 A 原子快照（null = 未捕获）
        public int CoexistAllowCount;                // 本轮 ④ 级 Allow 次数
        public int CoexistBlockCount;                 // 本轮 ④ 级 Block 次数
        public void RefreshLabel()
        {
            Label = Id + " " + Name + "：" + (Blocked ? "已禁用：" + Reason :
                WaitingConsent ? "等待该能力的明确启用" : !string.IsNullOrEmpty(DiagReason) ? DiagReason : Active ? "运行中" : "未启用");
        }
    }

    // T12-A · DESIGN §5.3 窗口 A 原子基线快照。整方法模块窗口 B 只比快照；局部锚点模块
    // （T12-B 注册表灌入后）窗口 B 只对当前合成后 IL 做局部窗口匹配。
    public sealed class BaselineSnapshot
    {
        public string ModuleId;
        public long CapturedUtcTicks;
        public bool PristineFromDisk;             // true=磁盘原体；false=进程内窗口 A 兜底
        public int PrunedRuleCount;               // 该模块在 GetProtectedTargetBaselines 的规则数
        public List<MethodBaseline> Methods;      // 每个被检方法一条
    }

    public sealed class MethodBaseline
    {
        public string MethodKey;                  // 模块版本ID:MetadataToken|全名
        public int CodeSize;
        public string NormSha16;
        public bool WholeMethodRequired;          // true=整方法核证（窗口 B 只比快照）
        public bool VerifiedInWindowA;            // 窗口 A 原体锚点复核通过标记（R2 MEMO #3）
        public LocalAnchor[] Anchors;             // 局部锚点（空 = 无局部降格；T12-A 注册表为空表）
    }
    public sealed class LeanSettings : ModSettings
    {
        public string EnabledIds = "M01,M03,M05,M06,M09,N5,N6,N9,F01,R04,R15,R16,R18,R20,R22", ApprovedContracts = "";
        public string CustomLogDir = "";
        public bool Hud, Guided;
        // S2-1·特敏探针采集开关：默认关。关闭态逐帧只有一次静态 bool 分支。
        // 与模块启用表 EnabledIds 无关——全局必采项不属于任何单个模块，故不受模块开关管辖。
        public bool ProbeCollect;
        
        
        // SettingsUI 统一注入（本文件不拥有 SettingsUI）。
        public bool CeCoexistence = true;
        // T12-A · ④ 级智能共存裁决总开关（默认 true）；关闭时 InspectEffects 全量回退旧行为。
        public bool CoexistAdjudication = true;
        // ===== 急停开关（启动级 debug 暗门，仅 1.0.0 之前内部排障用；1.0.0 上架前须移除面向玩家的 UI 与哨兵说明）=====
        // 通道①：Scribe 持久化 bit。设置页置位后，ApplyConfiguration/Wants 在下次应用配置时否决新增挂载；
        //         已挂载补丁不在本开关承诺内即时卸载，彻底停用须关闭 Mod 并重启（启动级暗门口径，不做运行期热全停）。
        public bool KillSwitch;
        // 通道②：哨兵文件读入结果。由部署侧落文件触发，⛔ 不持久化；仅在每次配置加载（ExposeData）时按文件现状重算，
        //         运行期放/删文件不热生效，删文件后须重启游戏才解除。
        // ⚠ 本字段 ⛔ 不得参与 Scribe：它必须在每次配置加载时按文件系统的现状重算。
        public bool SentinelPresent;
        internal bool MigratedOnLoad; // 本次 ExposeData 是否发生默认串迁移（供 RimLeanMod 初始快照判定，盘面仍是旧串时不建快照）
        // 哨兵文件名。部署侧在本 dll 同目录放入同名空文件并重启游戏后，否决新增挂载与校验审计；运行期放置不即时生效。
        public const string SentinelFileName = "RimLean.KILLSWITCH";
#if RIMLEAN_FORCE_KILL
        // 死/活双组 A/B 取证钩子：仅"死组"编译时 /define RIMLEAN_FORCE_KILL 打开。
        // 正式构建走 #else 分支 = false，编译器把整段 if 判定消除，IL 里不留任何痕迹。
        // ⛔ 常量必须留在 false 分支；一旦误改为 true，全模块在任何配置下都会被永久否决。
        public const bool BuildForcedKillSwitch = true;
#else
        public const bool BuildForcedKillSwitch = false;
#endif
        // WS8 · Debug 强制模式进程级开关（刻意不进 ExposeData/Scribe/Export，重启必恢复 false）。
        public bool DebugForce;
        public string DebugForceSessionId = Guid.NewGuid().ToString("N");
        public int DebugBypassCount;
        public int DebugBypassLogFailed;
        public override void ExposeData()
        {
            Scribe_Values.Look(ref EnabledIds, "enabledIds", "M01,M03,M05,M06,M09,N5,N6,N9,F01,R04,R15,R16,R18,R20,R22");
            Scribe_Values.Look(ref ApprovedContracts, "approvedContracts", "");
            Scribe_Values.Look(ref CustomLogDir, "customLogDir", "");
            Scribe_Values.Look(ref Hud, "hud", false);
            Scribe_Values.Look(ref Guided, "guided", false);
            Scribe_Values.Look(ref CeCoexistence, "ceCoexistence", true);
            Scribe_Values.Look(ref CoexistAdjudication, "coexistAdjudication", true);
            Scribe_Values.Look(ref ProbeCollect, "probeCollect", false);
            Scribe_Values.Look(ref KillSwitch, "killSwitch", false);
            if (EnabledIds == null) EnabledIds = "M01,M03,M05,M06,M09,N5,N6,N9,F01,R04,R15,R16,R18,R20,R22";
            if (ApprovedContracts == null) ApprovedContracts = "";
            if (CustomLogDir == null) CustomLogDir = "";
            // ===== 配置迁移（2026-10-12）=====
            // 背景：默认启用串历史上从 15 项扩到旧 27 项，其后收敛为 18 项（R02 移出默认），本轮再净化为 15 项（N3、R13、R35 移出）。若只改 :114 / :151 / :160 三个默认值，
            // 任何已经存过 enabledIds 的老存档仍会读回自己的旧值 —— 新并入的模块永远不会生效。
            // 判据（唯一）：读到的串与某个**已知历史默认串**【逐字相等】才升级。
            //   · StringComparison.Ordinal —— 大小写、空格、顺序任何差异都算"玩家动过"。
            //   · ⛔ 不做"包含 / 子集 / 排序无关相等"：那会把玩家自己配出来的串覆盖掉。
            // 玩家动过 enabledIds（加一个 ID、删一个、调顺序、点过设置页预设三键）⇒ 逐字不等 ⇒ 一律不动。
            // 位置：排在上面两行 null 兜底【之后】、哨兵读入【之前】——
            //   · 之后 ⇒ null 已先被兜底成本次默认，不会被迁移判据重复处理；
            //   · 之前 ⇒ 哨兵仍是本方法最后一条语句，急停"终态"不变量逐字不变。
            if (IsSupersededDefault(EnabledIds))
            {
                // 记录：可在游戏日志里查"这台机器的 enabledIds 是不是被自动升过"。
                SentinelLog("[RimLean] 配置迁移：enabledIds 逐字等于历史默认串 " + EnabledIds
                    + "，已自动升级为当前 15 项默认（玩家自定义串不受影响）。");
                EnabledIds = CurrentDefaultEnabledIds;
                MigratedOnLoad = true;
            }
            // ===== 配置迁移结束 =====
            // ⚠ 哨兵读入必须排在上面两行 null 兜底【之后】：ExposeData 里没有任何语句能再改写急停位，
            // 急停是本方法的终态。反过来放，将来谁在兜底里碰一下急停字段就会得到假急停。
            InvalidateWantsCache(); // P2-1：读档/迁移/兜底改写 EnabledIds 后启用集缓存失效（源串比对另有自动重建）。
            SentinelPresent = ReadSentinel(SentinelDirectory());
        }
        // ===== 配置迁移支撑（2026-10-12）=====
        // 当前默认启用串。逐字等于 :114 字段初值、:151 Scribe_Values.Look 的 default、
        // :160 的 null 兜底 —— 由一致性校验脚本对当前文件逐字节断言，不靠人眼。
        // ⚠ 这里刻意**不**把 :114/:151/:160 改写成引用本常量：那三行是已验证的产物，
        //   不改写它们，改用脚本断言"四份副本逐字一致"，原结论照样成立。
        private const string CurrentDefaultEnabledIds = "M01,M03,M05,M06,M09,N5,N6,N9,F01,R04,R15,R16,R18,R20,R22";
        // 逐字相等判定。Ordinal ⇒ 大小写/空格/顺序任何差异都判为"玩家动过"，一律不升级。
        // 下面 8 条是**实测**的历史默认串（含旧 27 项串与旧 19 项默认）：对 981 个含 LeanSettings 的 DLL 逐个解 ExposeData 的 IL，
        
        // 清点与排除理由见历史默认串清点记录。
        // ⛔ 刻意不收 7 项串 M01,M02,M03,M04,M06,M08,F01：它虽有 784 个 DLL 当过默认值，
        //   但逐字等于 SettingsUI 现行"均衡预设"，纳入即等于静默覆盖玩家的明确选择。
        private static bool IsSupersededDefault(string value)
        {
            return string.Equals(value, "M01,M02,M03,M04,M06,M08,M09,M10,F01,R04,R08,R15,R20,R22,R35", StringComparison.Ordinal)
                || string.Equals(value, "M01,M02,M03,M04,M06,M08,M09,F01,R04,R08,R15,R20,R22,R35", StringComparison.Ordinal)
                || string.Equals(value, "M01,M02,M03,M04,M06,M08,F01,R04,R08,R15,R20,R22,R35", StringComparison.Ordinal)
                || string.Equals(value, "M01,M02,M03,M04,M06,M08", StringComparison.Ordinal)
                || string.Equals(value, "M01,M02,M03,M04,M05,M06,M08,M09,M10,N3,N5,N6,N9,N15,F01,R02,R04,R07,R08,R13,R15,R16,R18,R20,R22,R27,R35", StringComparison.Ordinal)
                || string.Equals(value, "M01,M03,M05,M06,M09,N3,N5,N6,N9,F01,R02,R04,R07,R13,R15,R16,R18,R20,R22,R27,R35", StringComparison.Ordinal)
                || string.Equals(value, "M01,M03,M05,M06,M09,N3,N5,N6,N9,F01,R02,R04,R13,R15,R16,R18,R20,R22,R35", StringComparison.Ordinal)
                || string.Equals(value, "M01,M03,M05,M06,M09,N3,N5,N6,N9,F01,R04,R13,R15,R16,R18,R20,R22,R35", StringComparison.Ordinal); // 旧 18 项默认：默认串净化（N3/R13/R35 移出）后逐字迁至 15 项
        }
        // ===== 配置迁移支撑结束 =====
        // 急停生效态 = 通道① 或 通道②。任一为 true 即否决新增挂载/校验/审计（启动级暗门，运行期不承诺热卸载已挂载补丁）。
        public bool KillActive { get { return KillSwitch || SentinelPresent; } }
        // ⛔ 本方法是启用面唯一的否决点：ApplyConfiguration 与设置页复选框/预设补位全部经由 Wants。
        // 急停位必须排在查表之前：先否决、再谈启用表。已挂载补丁的即时停用不在此承诺（启动级暗门口径）。
        // P2-1：启用集 HashSet 缓存（仿 _approvedCache 范式，按 EnabledIds 源串内容比对失效）。
        // 失效面：ExposeData 读档/迁移后（本类内显式清缓存）、TryRemoveEnabledIds 与
        // TryConsentWriteTransaction 改写 EnabledIds、以及 SettingsUI/PresetEngine 直接赋值
        // EnabledIds 的导入/预设写路径——后者不经本类，靠源串逐字比对在下次查询自动重建。
        private string _wantsCacheSource;
        private HashSet<string> _wantsCache;
        private readonly object _wantsLock = new object();
        internal void InvalidateWantsCache()
        {
            lock (_wantsLock) { _wantsCache = null; _wantsCacheSource = null; }
        }
        public bool Wants(string id)
        {
            // 急停位先收进局部 veto 再判定：const=false 折叠后无不可达语句，正式构建 /warnaserror+ 零警告；
            // 不可写成 if (BuildForcedKillSwitch) return false;（该 if 体为不可达代码，Roslyn 报 CS0162）。
            bool veto = BuildForcedKillSwitch || KillActive;
            if (veto) return false;
            // 空 id / 含逗号 id 回落旧 Contains 公式，保证 API 层逐字等值（同 Approved 域假设）。
            if (string.IsNullOrEmpty(id) || id.IndexOf(',') >= 0)
                return ("," + (EnabledIds ?? "") + ",").Contains("," + (id ?? "") + ",");
            string src = EnabledIds ?? "";
            lock (_wantsLock)
            {
                if (_wantsCache == null || !string.Equals(_wantsCacheSource, src, StringComparison.Ordinal))
                {
                    _wantsCache = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string part in src.Split(',')) if (part.Length > 0) _wantsCache.Add(part);
                    _wantsCacheSource = src;
                }
                return _wantsCache.Contains(id);
            }
        }
        private string _approvedCacheSource;
        private HashSet<string> _approvedCache;
        private readonly object _approvedLock = new object();
        public bool Approved(string id)
        {
            // 域假设：ContractId 为无逗号标识（现盘905字面量无逗号）；含逗号id回落原Contains公式保API层逐字等值。
            if (string.IsNullOrEmpty(id) || id.IndexOf(',') >= 0) return ("," + (ApprovedContracts ?? "") + ",").Contains("," + (id ?? "") + ",");
            string src = ApprovedContracts ?? "";
            lock (_approvedLock)
            {
                if (_approvedCache == null || !string.Equals(_approvedCacheSource, src, StringComparison.Ordinal))
                {
                    _approvedCache = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string part in src.Split(',')) if (part.Length > 0) _approvedCache.Add(part);
                    _approvedCacheSource = src;
                }
                return _approvedCache.Contains(id);
            }
        }
        // 哨兵目录 = 本 dll 所在目录（部署脚本知道 dll 落在哪）。
        public static string SentinelDirectory()
        {
            try
            {
                string p = typeof(LeanSettings).Assembly.Location;
                if (string.IsNullOrEmpty(p)) return null;
                return Path.GetDirectoryName(p);
            }
            catch (Exception) { return null; }
        }
        // 哨兵解析。**本方法会被边界测试脚本逐字抽取、单独编译并真实执行**，
        // 故只准依赖 System.IO 与同文件的 SentinelLog；不得引入 Verse/Unity 的其它调用。
        // 降级方向固定为"放行"（返回 false）：急停自己抛异常会把 mod 整个带崩，
        // 那时连"关掉这个 mod"都做不到，比急停失效更糟。降级必留日志痕迹。
        public static bool ReadSentinel(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) { SentinelLog("[RimLean] \u6025\u505c\uff1a\u54e8\u5175\u76ee\u5f55\u672a\u77e5\uff0c\u6025\u505c\u964d\u7ea7\u4e3a\u5931\u6548\u3002"); return false; }
                string path = Path.Combine(dir, SentinelFileName);
                bool present = File.Exists(path);
                SentinelLog("[RimLean] \u6025\u505c\uff1a\u54e8\u5175\u6587\u4ef6 " + path + (present ? " \u5b58\u5728 => \u5168\u90e8\u6a21\u5757\u6302\u8f7d\u88ab\u5426\u51b3\u3002" : " \u4e0d\u5b58\u5728 => \u6025\u505c\u672a\u89e6\u53d1\u3002"));
                return present;
            }
            catch (Exception e) { SentinelLog("[RimLean] \u6025\u505c\uff1a\u54e8\u5175\u8bfb\u53d6\u5f02\u5e38\uff0c\u6025\u505c\u964d\u7ea7\u4e3a\u5931\u6548\uff08mod \u4e0d\u5d29\uff09\uff1a" + e.Message); return false; }
        }
        public static void SentinelLog(string message)
        {
            try { Log.Message(message); } catch (Exception) { }
        }
    }
    public sealed partial class RimLeanMod : Mod
    {
        public static RimLeanMod Instance;
        public static LeanSettings Config;
        // 已落盘设置快照（WriteSettings 早退）：内存值与快照逐字一致时跳过基类序列化写盘。
        // 覆盖 LeanSettings 全部持久字段（EnabledIds/ApprovedContracts/CustomLogDir/Hud/Guided/
        // ProbeCollect/KillSwitch/CeCoexistence/CoexistAdjudication 共 9 项，现行共存为双字段故超八元组一名）。
        private bool _snapValid;
        private string _snapEnabledIds, _snapApprovedContracts, _snapCustomLogDir;
        private bool _snapHud, _snapGuided, _snapProbeCollect, _snapKillSwitch, _snapCeCoexistence, _snapCoexistAdjudication;
        public RimLeanMod(ModContentPack content) : base(content)
        {
            Instance = this; Config = GetSettings<LeanSettings>();
            // 初次加载完成点：GetSettings 已走 ExposeData（含迁移/哨兵终态），此刻内存值即盘面值，建初始快照。
            // 例外：本次加载发生默认串迁移时盘面仍是旧串，不建快照，首次 WriteSettings 必然落盘迁移结果。
            if (Config != null && !Config.MigratedOnLoad) CaptureSettingsSnapshot();
        }
        private void CaptureSettingsSnapshot()
        {
            if (Config == null) { _snapValid = false; return; }
            _snapEnabledIds = Config.EnabledIds; _snapApprovedContracts = Config.ApprovedContracts; _snapCustomLogDir = Config.CustomLogDir;
            _snapHud = Config.Hud; _snapGuided = Config.Guided; _snapProbeCollect = Config.ProbeCollect;
            _snapKillSwitch = Config.KillSwitch; _snapCeCoexistence = Config.CeCoexistence; _snapCoexistAdjudication = Config.CoexistAdjudication;
            _snapValid = true;
        }
        private bool SettingsSnapshotMatches()
        {
            return _snapValid && Config != null
                && string.Equals(_snapEnabledIds, Config.EnabledIds, StringComparison.Ordinal)
                && string.Equals(_snapApprovedContracts, Config.ApprovedContracts, StringComparison.Ordinal)
                && string.Equals(_snapCustomLogDir, Config.CustomLogDir, StringComparison.Ordinal)
                && _snapHud == Config.Hud && _snapGuided == Config.Guided && _snapProbeCollect == Config.ProbeCollect
                && _snapKillSwitch == Config.KillSwitch && _snapCeCoexistence == Config.CeCoexistence && _snapCoexistAdjudication == Config.CoexistAdjudication;
        }
        public override void WriteSettings()
        {
            // Dialog_ModSettings.PostClose 无条件调用本方法：无改动时早退免写盘；真实修改路径正常落盘后刷新快照。
            // 基类写盘抛异常时作废快照（盘面可能已被部分写入），保证后续补偿回写不被早退误吞。
            if (SettingsSnapshotMatches()) return;
            try { base.WriteSettings(); }
            catch { _snapValid = false; throw; }
            CaptureSettingsSnapshot();
        }
        public override string SettingsCategory() { return "边缘性能：原序"; }
    }
    [StaticConstructorOnStartup]
    public static class Boot
    {
        static Boot() { LongEventHandler.ExecuteWhenFinished(Start); }
        private static void Start()
        {
            if (RimLeanMod.Config != null && RimLeanMod.Config.KillActive)
            {
                try { Log.Message("[RimLean] 急停已启用（哨兵/设置开关）：全部模块挂载、校验与审计已跳过。"); } catch { }
                return;
            }
            // T15 P1-B: combo scheme (enumerator long-event batches + per-batch progress text).
            // Driver creation moved to InitializeSteps final batch. textKey="" 兜底非 null（M4），仍零 LP 程序集引用。
            LongEventHandler.QueueLongEvent(Gate.InitializeSteps(), "", Gate.BootStepExceptionHandler); // M4：textKey 空串兜底（非 null），无 LP 会话时宿主安全跳过显示。
        }
    }
    public sealed class Driver : MonoBehaviour
    {
        // S2-1：全局必采档挂在 Driver 上（每 Unity 帧），故**不受任何模块启用状态管辖**
        private void Update() { Probe.Frame(); Gate.Pump(); }
        private void OnGUI()
        {
            if (Gate.DrawOverlay != null) Gate.DrawOverlay();
            // 软旁路测速顶栏小字：复用既有 OnGUI 路径尾部（HUD 开关无关），运行中显示 StatusText 一行。
            string bench = Gate.SoftBypassBenchmark.StatusText;
            if (bench.Length != 0)
            {
                Verse.Text.Font = GameFont.Tiny;
                Widgets.Label(new Rect(10f, 8f, 720f, 20f), bench);
                Verse.Text.Font = GameFont.Small;
            }
        }
        private void OnApplicationQuit() { Gate.Shutdown(); }
    }
    // T17: one pending-consent row for the single batch window (grouping via Gate.ClassifyConsentGroup).
    public sealed class PendingConsentItem
    {
        public ModuleState State;
        public string Id;
        public string ContractId;
        public int Group; // 0=A strict / 1=B weak / 2=C visible behavior change
        public ModuleMeta Meta;
        public bool HasCatalogNote;
    }

    public static class Gate
    {
        public static int ContractPolicyVersion { get { return 4; } }
        public const string OwnerRoot = "astra.rimlean.";

        // T12-A · 画像解码故障计数（SafeIlReader / OriginalIlSource 经 Interlocked 写入；只计不判）。
        internal static class Stats
        {
            public static int ProfileDecodeFailures;
            public static string FirstProfileDecodeFailure;
            public static void Reset() { ProfileDecodeFailures = 0; FirstProfileDecodeFailure = null; }
        }

        // ④ 级智能共存裁决总开关（null-safe）：配置缺失时默认开启。
        internal static bool CoexistAdjudication
        {
            get { return RimLeanMod.Config == null || RimLeanMod.Config.CoexistAdjudication; }
        }

        // 私有握手通道占位：公开仓草稿保持空串剥离态，三层同源；私有握手名单接入后由部署侧补齐。
        // 注意：本文件不读取任何私有 Prompt 目录内容；此处两桩恒返回 false，不构成放行后门。
        internal static bool IsHandshakeSuiteRowHash(string rowHash) { return false; }
        internal static bool IsHandshakeSuitePatch(Patch patch) { return false; }
        // 第一阶段 1.6 支持已按 WS3 移除；以下仅保留 1.7 代际与运行核心库认证指纹。
        public const string CoreLibHash17 = "85a829a37ef80f53f6c5226562ccc5236273af8620cd01d64f0893e19bf95d2e";
        public const string UnityStubsHash17 = "773e05ef86d20b1c34ab11489fd16a73cc7c188be32fe9dbb1e03cf2fcd52d3a";
        public const string PrivateXmlHash17 = "f3b3ea1836a28a3d9a134b581040e0ecdc2be079d237cf876c1a1949afaa65fe";
        // ===== 1.7 代际（unstable，游戏会自动更新）=============================
        
        // ⚠ 1.7 每次自动更新都会变；指纹对不上时 HostGeneration 就是 None ⇒ 全模块 StopAll，
        //   这是**有意的 fail-closed**，不是故障。更新后需重算并登记新指纹。
        public const string GameHash17 = "3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9";
        
        //   指纹随之变化。**保留旧指纹**（两个都认），使同一份 dll 在两个 1.7 构建上都能工作。
        
        
        //   正对照 `Verse.Game::UpdatePlay` 仍为 41 条且精确落点。
        //   ⇒ 漂移是**增量**的，不动既有方法。
        // ⚠ 关键安全性论证：**登记新指纹不会让坏锚点溜过去** —— 每个模块在加载时由自己的
        //   `Validate()` 独立复核自己的锚点，锚点漂了就返回 BLOCK 字符串、自己不安装。
        //   实测证据见快照：登记后逐模块复跑给出 PASS/BLOCK 的真实分布。
        public const string GameHash17b = "a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751";
        
        public const string GameHash17c = "eff7d97949f919fb2b151ebfb906e9be749b63410b7dbda78eeebb7972b245c3";
        
        
        //   所以任何「按大小判断有没有换代」的检查都会漏掉它，只能靠 sha256。
        
        //   由代际漂移检查脚本抓到。
        public const string GameHash17d = "eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23";

//   `eb0826b8…` → `69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4`。


//    这次大小也变了 ⇒ 按大小判断的检查**会误报换代** —— 两个方向的坑各踩过一次）。
//   后经 Get-FileHash 实核对确认。
//
//   ⚠ 未登记的后果（实测）：代际闸把**每一个**模块 DENY，`validate-runtime` 读数从
//   `pass=237 blocked=44` 掉到 `ALLOW=0 DENY=290`，游戏内表现为**全部模块不装**。
//   ⇒ 这不是「可以先记着」的漂移，是**部署级阻断**。
//
//   ⚠ 登记新指纹**不会**让坏锚点溜过去：每个模块加载时由自己的 `Validate()`
//   独立复核自己的锚点，锚点漂了就返 BLOCK 字符串、自己不安装。
//   本代的等效性由**全量 289 模块逐个重跑 validate-runtime** 证明：
//   登记后若读数回到 `pass=237 blocked=44`（blocked 里含已退役的 G2256），

//   旧指纹全部保留（全集校验，新旧六代都能装）。
        public const string GameHash17e = "69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4";
        
        
        
        
        
        //   游戏内表现为全部模块不装。这是**部署级阻断**，不是「可以先记着」。
        //   ⚠ 注意：**前→后必须同总体**。297/48/8/353 是本代登记后的实测；
        
        
        
        
        
        //
        
        //   全库 91,616 个方法逐个比对，判据用 ilNormSha16 + codeSize；
        //   ilSha16 因宿主重编译 token 重排产生 14,685 处假差异，已用「v16 侧新旧索引逐字节相同」
        //   的反证探针排除该比对方式 ⇒ **仅 6 个方法语义级漂移**：
        //     RimWorld.Planet.WorldFeatures::CreateOrDestroyTexts
        
        
        //     Verse.ProfilerUI.ProfilerVramTable::Export
        //     Verse.SteamUtility::OpenSteamWorkshopPage
        
        
        
        //
        //   ⚠ 登记新指纹**不会**让坏锚点溜过去：每个模块加载时由自己的 Validate()
        //   独立复核自己的锚点，锚点漂了就返 BLOCK 字符串、自己不安装。
        //   旧指纹全部保留（全集校验，新旧七代都能装）。
        public const string GameHash17f = "4b149ebe693bed7cd63535f69ccd5ec28d1622c43bdeae8855b158d4b958138d";
        
        
        
        //   检查都会漏掉它，只能靠 sha256。
        //   实测后果（**未登记态**，`validate-runtime`，同一 353 模块总体）：
        
        //     274 个模块 PASS → BLOCK，**BLOCK 理由全部是「宿主代际=未识别」**（或「仅在宿主代际 1.7 上验证过」）
        //     —— **不是锚点失配**，是代际闸把每一个模块 DENY，游戏内表现为**全部模块不装**。
        //   ⇒ 这是**部署级阻断**，不是「可以先记着」的漂移。
        
        
        //
        //   ⚠ 登记新指纹**不会**让坏锚点漏过去：每个模块加载时由自己的 Validate()
        //   独立复核自己的锚点，锚点漂了就返 BLOCK 字符串、自己不安装。
        //   旧指纹全部保留（全集校验，新旧八代都能装）。
        
        
        //     全库 79,022 个方法逐个比对（判据 `ilNormSha16` + `codeSize`）⇒
        //     **语义级漂移 = 0 个方法**（新增 0、删除 0；连 `ilSha16` 原始字节
        //     差异也是 0 —— 上一代有 14,685 处 token 重排假差异）；
        //     两套索引 20 个文件里 19 个逐字节相同，唯一差异是版本号行；
        
        //     140 条「已修复」**零命中**；
        
        
        
        //     v16 反证探针三方（10-13 基线 / 10-21 旧 / 10-22 新）sha16 全等
        //     `aca2541ad9fca7bb` ⇒ 重建管线可复现。
        //   等效性实证：登记后全量 353 模块重跑 `validate-runtime` ⇒
        
        //     （409 行正文差 0；唯一不同是表头 `game =` 版本行）。
        
        
        public const string GameHash17g = "0be7a7ea4b3111d4430f45b36c234a5e43287880b0514b23915f2ef9a0629e16";
        
        //   字节数 15,632,896 → **15,633,408 B**（**这一次大小也变了**），内容哈希随之变化。
        
        
        //   实测后果（**未登记态**）：代际闸把**每一个**模块 DENY（阻塞理由全是「宿主代际=未识别」，
        //     **不是锚点失配**）⇒ 游戏内表现为全部模块不装 ⇒ **部署级阻断**。
        //   登记新指纹**不会**让坏锚点漏过去：每个模块加载时由自己的 Validate() 独立复核自己的锚点。
        public const string GameHash17h = "4e61d57205944c113631234bc55136a1a7c1679667b26008bee5425bcffa1463";
        
        //   字节数 15,633,408 B → **15,633,920 B**（这一次大小也变了）⇒ 按大小判断换代的检查这次能命中，
        
        //   实测后果（**未登记态**，当前部署件 `324cb3c6b7b41b92`）：
        //     `validate-runtime` 读数 **pass=30 / blocked=334 / error=8 / total=372**，
        
        //     ⇒ **286 个模块被代际闸 DENY**（其中 35 个是「宿主二进制未认证 / 运行核心库未认证」WILL-NOT-INSTALL）
        //     ⇒ **部署级阻断**：游戏内表现为几乎全部模块不装 ⇒ mod 静默失效。
        //   漂移实测（对当前 dll 重跑 `BatchCensus`）：123,633→**123,635** 方法 / 560,424→**560,435** 调用点 /
        //     72,786→**72,793** 被调方法 ⇒ 代际变动极小，锚点应仍命中（由各模块自己的 Validate() 独立复核）。
        //   登记新指纹**不会**让坏锚点漏过去：每个模块加载时由自己的 Validate() 独立复核自己的锚点。
        public const string GameHash17i = "56399b6144d9f1695f9c53d054dc82972f7ab35e68d1a19a7129f2f5860ccd21";
        
        public const string GameHash17j = "fe9b615cf5918955ab750f9d627fb0082fd23c556bdfdee410f88857c67a081b";
        
        public const string GameHash17k = "d55aa8e47fa3c5463ca85b0eccd51f195b4bbcd04f56da3af21c2f6688a81254";
        
        public const string GameHash17l = "82387f78262461e53bb06a67c3945912b876d1fdb07235122bbb6e59d073f125";
        // 2026-11-16 实测重算并登记：1.7 宿主随 Steam 更新，旧指纹全部不再匹配。
        // 依据：宿主漂移取证记录（漂移判定汇总与漂移事件登记）。
        // 漂移比对结论：29 个候选骨架锚点目标方法的 ilNormSha16 逐条未变（方法体未变），故锚点仍成立。
        public const string GameHash17m = "7fbce7a5b2a26cac500150d3cff408cdbbd8f1797456bc741252e44c2d27bdc4";
        // 2026-11-18 实测重算并登记：1.7 宿主随 Steam 更新（7fbce7a5 → c2bcf5f5）。
        // 层一定点比对：29 个已部署模块目标方法 ilNormSha16 + nops 全等（未变 29 / 已变 0），
        //   见宿主漂移取证记录（定点判定结论）。
        public const string GameHash17n = "c2bcf5f51176f21c959e41cc1f6e98d3f8df227d1e09b9d21d4fdcdc2525076d";
        
        // 层一定点比对：6 个判定目标方法按 fullname 精确比对 ilNormSha16 + codeSize 全等（未变 6 / 已变 0）；
        //   short 名 ClearCache 的假阳性（MechanitorUtility::ClearCache 碰撞）已按 fullname 主键排除。
        //   见宿主漂移取证记录（定点判定）。
        public const string GameHash17o = "6dad9299955ff5196c59f02da05f8928dd3bb3266d4320e34f9d0a6f7fdc9715";
        
        //   未登记态实测: 代际门把每个模块 DENY (validate pass 424->63), 部署级阻断.
        //   登记新指纹不会让坏锚点漏过: 每个模块加载时由自己 Validate() 独立复核锚点.
        public const string GameHash17p = "11d7c9faf52be22933da840d906b1af7b48f7ea574a886c045b1fb12bd366124";
        // 2026-11-29 登记当前宿主 1.7.5021（2cb3c7a4…），使代际闸识别为 V17，避免整批 DENY。
        public const string GameHash17q = "2cb3c7a43d312f988864d2e8fc17a4e998764bf5fabc67d4c30c8a894c0d9cd9";
        // 2026-12-23 登记现役宿主 1.7.9846.31964，使代际闸识别为 V17，避免整批 DENY。
        public const string GameHash17r = "031463bb992f011de23fa06302181735c4b80b3546c683d33ada090d3bae28ab";
        // 1.7 工坊 net10 版 0Harmony（编译引用它；运行期实际加载哪份由 mod 加载器决定）。
        public const string HarmonyHash17 = "94dd929a06f720869f6a718a64bc6713a37dbe153c2f4c16c031b2587d7ee694";
        
        //   **比游戏那次更新晚 42 分钟，且是独立的一次改动**（三路独立复核确认）。
        //   程序集版本仍为 3.0.0.0（大版本未变）。
        //   登记前已做过兼容性取证，且证据是最强的一种：
        //   **用新 Harmony 重新编译全部源码 ⇒ exit=0、errors=0，
        //     且产物 sha256 与用旧 Harmony 编译的结果逐字节相同**（`20cc6439…`）。
        //   ⇒ 新 Harmony 对本工程生成的 IL **完全没有影响**。
        //   ⚠ 但**必须登记**：运行期 `KnownHarmonyHashes` 认不出它 ⇒ 会 `StopAll("Harmony二进制版本未认证")`，
        //   把所有模块停掉。旧指纹一并保留，两个版本都能工作。
        public const string HarmonyHash17b = "c8ef7856b2be3cf24b345c9b5c2f197f68fcf92649635064fce7b3ccc8f77cb0";
        public const string HarmonyHash17c = "7252fbe77bc96fcfb5e6aa446a4957f4547de312d889046fe3ec7d15f7f0fcf5";
        private static readonly string[] KnownGameHashes = { GameHash17, GameHash17b, GameHash17c, GameHash17d, GameHash17e, GameHash17f, GameHash17g, GameHash17h, GameHash17i, GameHash17j, GameHash17k, GameHash17l, GameHash17m, GameHash17n, GameHash17o, GameHash17p, GameHash17q, GameHash17r };
        private static readonly string[] KnownHarmonyHashes = { HarmonyHash17, HarmonyHash17b, HarmonyHash17c };
        private static HostGen hostGen = HostGen.None;
        private static bool hostProbed;
        private static string hostHashFull;
        /// <summary>当前宿主文件的 SHA256 是否在历史快照白名单中（仅作诊断标记，不再用于一刀切停用）。</summary>
        public static bool IsCertifiedHostHash
        {
            get
            {
                HostGen _ = HostGeneration;
                return hostHashFull != null && Array.IndexOf(KnownGameHashes, hostHashFull) >= 0;
            }
        }
        /// <summary>当前宿主的代际。优先按 Assembly-CSharp 版本号与 1.7 核心类型语义判别，允许任意 1.7 热更新进入单模块精检。</summary>
        public static HostGen HostGeneration
        {
            get
            {
                if (!hostProbed)
                {
                    hostProbed = true;
                    string h = null;
                    try { h = Hash(typeof(Thing).Assembly.Location); } catch { }
                    hostHashFull = h;
                    bool detectedV17 = false;
                    try
                    {
                        Assembly gameAsm = typeof(Thing).Assembly;
                        Version asmVer = gameAsm.GetName().Version;
                        // 1.7 代际核心判定：程序集主次版本 >= 1.7 且具备 1.7 新行星层核心类型
                        if (asmVer != null && asmVer.Major == 1 && asmVer.Minor >= 7 &&
                            gameAsm.GetType("RimWorld.Planet.PlanetTile") != null)
                        {
                            detectedV17 = true;
                        }
                    }
                    catch { }
                    if (!detectedV17 && h != null && Array.IndexOf(KnownGameHashes, h) >= 0)
                        detectedV17 = true;
                    hostGen = detectedV17 ? HostGen.V17 : HostGen.None;
                }
                return hostGen;
            }
        }
        /// <summary>宿主代际的人类可读名（UI 仅展示 RimWorld 1.7，不出现 V16/V17）。</summary>
        public static string HostGenerationName
        {
            get { return HostGeneration == HostGen.V17 ? "RimWorld 1.7" : "未识别"; }
        }
        public static readonly List<ModuleState> Modules = new List<ModuleState>();
        public static Action DrawOverlay, UiUpdate, PublishMetrics;
        public static string Summary = "计量未启用", PerformanceNotice = "";
        public static string DiagnosticHighPatchModsNote = "";
        public static bool ApplyPending;
        public static bool ApplyInFlight { get; private set; }
        private static Dictionary<string, List<MethodBase>> _batchOwnedPatchedMethods;
        public static int MainId;
        private static int revision, auditedRevision;
        public static int ContractRevision { get { return Volatile.Read(ref revision); } }
        [ThreadStatic] private static bool internalWrite;
        private static bool initialized, initializingComplete, shuttingDown, auditing, lastAppliedDebugForce;
        // T12-A · P1-07：Initialize 各主要阶段耗时（毫秒，诊断只读）。
        private static long GetTypesMs, ValidateMs, ConflictMs, AuditMs, PatchInstallMs, SelfCheckMs, InstallMs;
        // T15 E6: Audit sub-buckets as Stopwatch ticks (converted to ms only at summary print).
        // Scope: Flagged=IsFlaggedPerfPatch call; Passive=Passive call; Yield=Ce/WatchYield calls;
        // Obs=ObservationPostfix call (incl. HostHashOf arg); Hash=HostHashOf first-hash segment (all call sites);
        // PatchInfo=Audit() GetPatchInfoCached call; Cond=VerifyConditionalAnchorInPlace call;
        // AdjudicateAll=InspectEffects call-site whole wrap of AdjudicateForeignPatch (superset of AdjudicateMs bucket).
        private static long FlaggedTicks, PassiveTicks, YieldTicks, ObsTicks, HashTicks, PatchInfoTicks, CondTicks, AdjudicateAllTicks;
        private static readonly Dictionary<string, long> AuditModuleTicks = new Dictionary<string, long>(StringComparer.Ordinal);
        private static bool bootFailed;
        internal static bool BootFailed { get { return bootFailed; } }
        private static long AuditBucketMs(long ticks)
        { return System.Diagnostics.Stopwatch.Frequency > 0 ? ticks * 1000 / System.Diagnostics.Stopwatch.Frequency : 0; }
        private static void AuditModuleAdd(string id, long ticks)
        {
            if (string.IsNullOrEmpty(id)) id = "?";
            lock (Sync) { long cur; AuditModuleTicks.TryGetValue(id, out cur); AuditModuleTicks[id] = cur + ticks; }
        }
        private static string AuditTop5Text()
        {
            lock (Sync)
            {
                var list = new List<KeyValuePair<string, long>>(AuditModuleTicks);
                list.Sort((a, b) => b.Value.CompareTo(a.Value));
                var parts = new List<string>();
                for (int i = 0; i < list.Count && i < 5; i++) parts.Add(list[i].Key + ":" + AuditBucketMs(list[i].Value));
                return string.Join(",", parts.ToArray());
            }
        }
        // T12-A · 弹窗轮询状态：界面就绪前每秒重试，超限记日志跳过；整会话只弹一次。
        private static bool noticePopupShown;
        private static int noticePopupRetries;
        private const int NoticePopupMaxRetries = 120;
        public static Action<string, string> TestLetterSink;
        public static string DebugForceLogDirectoryOverride;
        public static readonly List<string> DebugBypassRecords = new List<string>();
        public static readonly List<string> ReleaseErrors = new List<string>();
        public static string LastDebugRestoreNote = "";
        private static string cachedGameVersion = "", cachedSelfSha16 = "";
        private static long bypassBytesWritten;
        private static Game lastGame;
        private static MethodInfo wrapper;
        internal static readonly object Sync = new object();
        private static readonly Harmony Watcher = new Harmony(OwnerRoot + "watch");
        private static float nextAudit;
        public static bool BatchConsentDialogOpen; // T17: batch consent window open latch (SettingsUI-writeable; reset in window PreClose).
        // P0-3：同意写入退避闩与明确错误态（UI 席只读 ConsentWriteErrorState / LastConsentRemovedCount）。
        private static float consentWriteBackoffUntil;
        private static float consentWriteLastLogAt = -999f;
        private static string consentWriteErrorState = "";
        internal static string ConsentWriteErrorState { get { return consentWriteErrorState ?? ""; } }
        private static int lastConsentRemovedCount;
        internal static int LastConsentRemovedCount { get { return lastConsentRemovedCount; } }
        internal static bool ConsentWriteBackoffActive { get { return Time.realtimeSinceStartup < consentWriteBackoffUntil; } }
        private static void NoteConsentWriteFailure(string stage, string detail)
        {
            float now = Time.realtimeSinceStartup;
            consentWriteBackoffUntil = now + 30f;
            if (now - consentWriteLastLogAt < 5f) return;
            consentWriteLastLogAt = now;
            try { Log.Error("[RimLean] 同意写入失败（" + stage + "）：" + detail + "；退避期内不再重弹确认窗，盘面状态见 ConsentWriteErrorState。"); } catch { }
        }
        private static void ClearConsentWriteFailure()
        {
            consentWriteBackoffUntil = 0f;
            consentWriteErrorState = "";
        }
        // P0-2：最近一轮 AuditAll 结果（早退/跳过/异常隔离时如实反映，不再假报完成）。
        private static bool lastAuditRoundCompleted;
        private static string lastAuditRoundNote = "";
        internal static bool LastAuditRoundCompleted { get { return lastAuditRoundCompleted; } }
        internal static string LastAuditRoundNote { get { return lastAuditRoundNote ?? ""; } }
        public static bool MainThread
        {
            get
            {
                if (Thread.CurrentThread.ManagedThreadId != MainId || auditing) return false;
                if (ContractRevision != auditedRevision) { AuditAll(true); return false; }
                return true;
            }
        }
        public static bool CanUse(ModuleState state)
        { return MainThread && state != null && state.Active && !shuttingDown; }
        public static string Hash(string path)
        {
            using (var input = File.OpenRead(path)) using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }
        private static string _cachedGameSha256;
        /// <summary>游戏程序集 SHA256（进程内缓存，首次求值后复用；路径与算法沿用现行诊断口径 Hash(typeof(Thing).Assembly.Location)，不再每次导出全量读盘）</summary>
        public static string CachedGameSha256
        {
            get
            {
                if (_cachedGameSha256 == null && hostHashFull != null) _cachedGameSha256 = hostHashFull;
                if (_cachedGameSha256 == null)
                {
                    try { _cachedGameSha256 = Hash(typeof(Thing).Assembly.Location); }
                    catch { return ""; } // 异常不入缓存：本次返空串但不写缓存字段，下次调用重试计算（成功才缓存）
                }
                return _cachedGameSha256;
            }
        }
        private static string _cachedHarmonySha256;
        /// <summary>Harmony 程序集 SHA256（进程内缓存，首次求值后复用；路径与算法沿用现行诊断口径 Hash(typeof(Harmony).Assembly.Location)）。</summary>
        public static string CachedHarmonySha256
        {
            get
            {
                if (_cachedHarmonySha256 == null)
                {
                    try { _cachedHarmonySha256 = Hash(typeof(Harmony).Assembly.Location); }
                    catch { return ""; } // 异常不入缓存：本次返空串但不写缓存字段，下次调用重试计算（成功才缓存）
                }
                return _cachedHarmonySha256;
            }
        }
        public static MethodBase[] Methods(params Type[] types)
        {
            var result = new List<MethodBase>();
            foreach (Type type in types)
            {
                if (type == null) throw new InvalidOperationException("依赖类型缺失");
                result.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
            }
            return result.Distinct().ToArray();
        }
        public static bool Own(string owner)
        { return owner != null && owner.StartsWith(OwnerRoot, StringComparison.Ordinal); }

        // T12-A · P0-02：自有动态发码程序集识别。
        // 仅当程序集确为动态（IsDynamic 或无盘面 Location）且命名属 RimLean.* 归属时放行；
        // ⛔ 严禁「无 Location 一律放行」——伪造第三方动态程序集必须返回 false（fail-closed）。
        internal static bool OwnsGeneratedAssembly(Assembly asm, string owner)
        {
            if (asm == null) return false;
            bool dynamic;
            try { dynamic = asm.IsDynamic || string.IsNullOrEmpty(asm.Location); }
            catch { return false; }
            if (!dynamic) return false;
            string asmName;
            try
            {
                AssemblyName an = asm.GetName();
                asmName = an != null ? an.Name : "";
            }
            catch { return false; }
            if (string.IsNullOrEmpty(asmName)) return false;
            // owner 缺失或不属本 Mod ⇒ fail-closed（不得因 owner==null 跳过归属校验）。
            if (owner == null || !Own(owner)) return false;
            string ownerId = owner.Substring(OwnerRoot.Length);
            if (string.IsNullOrEmpty(ownerId)) return false;
            for (int i = 0; i < ownerId.Length; i++)
            {
                char c = ownerId[i];
                bool okChar = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
                if (!okChar) return false;
            }
            string expectedAsmName = "RimLean." + ownerId + ".Generated";
            if (!string.Equals(asmName, expectedAsmName, StringComparison.Ordinal)) return false;
            try { if (asm.GetType("RimLean." + ownerId + ".GeneratedPatches", false) == null) return false; }
            catch { return false; }
            return true;
        }

        // 自有补丁：本 Mod 主程序集，或本 Mod 名下的自有动态发码程序集（P0-02）。
        private static bool OurPatch(Patch patch)
        {
            if (patch == null || !Own(patch.owner) || patch.PatchMethod == null || patch.PatchMethod.DeclaringType == null) return false;
            Assembly asm = patch.PatchMethod.DeclaringType.Assembly;
            return asm == typeof(Gate).Assembly || OwnsGeneratedAssembly(asm, patch.owner);
        }

        // 窗口 B 只读检测：目标方法上存在非本 Mod owner 的 Transpiler 补丁即视为有第三方 Transpiler。
        internal static bool HasForeignTranspiler(MethodBase target)
        {
            if (target == null) return false;
            Patches info;
            try { info = Harmony.GetPatchInfo(target); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                // 保守方向（fail-closed）：PatchInfo 不可读时按"存在第三方 Transpiler"处理。
                SafeCatch.Note(e, "HasForeignTranspiler");
                return true;
            }
            if (info == null || info.Transpilers == null) return false;
            foreach (Patch p in info.Transpilers)
            {
                if (p == null) continue;
                if (!Own(p.owner)) return true;
            }
            return false;
        }
        // 反射调用模块静态 Validate()，返回失败原因字符串；窗口 A 专用入口（Invoke 隔离在门卫层）。
        internal static string InvokeModuleValidate(ModuleState s)
        {
            if (s == null || s.PatchClass == null) return null;
            MethodInfo validation;
            try { validation = s.PatchClass.GetMethod("Validate"); }
            catch (Exception e) { return "Validate 反射失败：" + Gate.Desc(e); }
            if (validation == null) return null;
            try
            {
                object res = validation.Invoke(null, null);
                return res as string;
            }
            catch (TargetInvocationException tie) { return tie.InnerException != null ? tie.InnerException.Message : tie.Message; }
            catch (Exception e) { return e.Message; }
        }

        // 窗口 A：Initialize 选靶/校验阶段调用一次。模块 Validate → 原体快照 → 原版锚点复核。
        private static void Validate(ModuleState s)
        {
            if (s.Blocked) return;
            if (DiagDisabled(s.Id)) { s.DiagReason = "诊断开关跳过"; s.RefreshLabel(); return; }
            s.Validated = true;
            try
            {
                string failure = InvokeModuleValidate(s);
                if (failure != null)
                {
                    RecordValidateProbe(s, failure);
                    BlockWithKind(s, failure, BlockKind.Soft);
                    return;
                }
                string snapErr = CaptureBaselineSnapshot(s);
                if (snapErr != null) { BlockWithKind(s, snapErr, BlockKind.Soft); return; }
                string anchorErr = VerifyModuleProtectedBaselinesWindowA(s.Id);
                if (anchorErr != null) BlockWithKind(s, anchorErr, BlockKind.Soft);
            }
            catch (Exception e) { BlockWithKind(s, "输入域核证失败：" + Gate.Desc(e), BlockKind.Soft); }
        }

        // 窗口 B：AuditAll(true) 重验。⛔ 严禁再调模块 Validate()、严禁用现内存 IL 对比原版常量；
        // 只走快照完整性 + 无第三方 Transpiler + local-window match when降格条件满足。
        private static void Revalidate(ModuleState s)
        {
            if (s.Blocked) return;
            try
            {
                string err = VerifySnapshotAndAnchorsWindowB(s);
                if (err != null) BlockWithCode(s, "COEXIST_BLOCK", "共存复核未通过：" + err, BlockKind.Soft);
            }
            catch (Exception e)
            {
                // P0-2：按 Validate 范式隔离——转 Soft 阻断并统一上报，绝不穿透补丁调用方。
                SafeCatch.Note(e, "Revalidate:" + (s != null ? s.Id : "?"));
                try { Probe.ReportException(-1, s != null ? s.Id : "?", e); } catch (Exception re) when (SafeCatch.IsRecoverable(re)) { SafeCatch.Note(re, "Revalidate.ReportException"); }
                BlockWithCode(s, "COEXIST_BLOCK", "共存复核异常：" + Gate.Desc(e), BlockKind.Soft);
            }
        }

        // 窗口 A 原体快照：优先磁盘 PE 原体（OriginalIlSource），不可得回落进程内窗口 A 兜底（PristineFromDisk=false）。
        private static string CaptureBaselineSnapshot(ModuleState s)
        {
            if (s == null) return "快照缺失：模块状态为空";
            CoexistPolicyRegistryData.PopulateRegistry();
            MethodBase[] targets = s.Targets;
            if (targets == null || targets.Length == 0) targets = s.Dependencies;
            var methods = new List<MethodBaseline>();
            bool anyDisk = false, anyFallback = false;
            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (targets != null)
                {
                    foreach (MethodBase m in targets)
                    {
                        if (m == null) continue;
                        string methodKey;
                        try { methodKey = s.Id + ":" + m.MetadataToken.ToString("X8", CultureInfo.InvariantCulture) + "|" +
                            (m.DeclaringType != null ? m.DeclaringType.FullName : "?") + "::" + m.Name; }
                        catch { methodKey = s.Id + "|" + m.Name; }
                        var mb = new MethodBaseline { MethodKey = methodKey, WholeMethodRequired = true, Anchors = new LocalAnchor[0] };
                        LocalAnchor[] matchedAnchors = ResolveMethodLocalAnchors(s, m, methodKey);
                        if (matchedAnchors != null && matchedAnchors.Length > 0)
                        {
                            mb.WholeMethodRequired = false;
                            mb.Anchors = matchedAnchors;
                        }
                        bool disk = false;
                        var swPristine = System.Diagnostics.Stopwatch.StartNew();
                        IlBody body; string err;
                        if (OriginalIlSource.TryReadPristine(m, out body, out err))
                        {
                            disk = true;
                            mb.CodeSize = body.CodeSize;
                            mb.NormSha16 = SafeIlReader.NormalizeIlSha16(body);
                            CoexistStats.Increment(ref CoexistStats.PristineFromDisk);
                        }
                        else
                        {
                            int codeSize; string sha; string ilErr;
                            if (TryComputeNormalizedIlSha16(m, out codeSize, out sha, out ilErr) && sha != null)
                            {
                                mb.CodeSize = codeSize;
                                mb.NormSha16 = sha;
                                CoexistStats.Increment(ref CoexistStats.PristineFallbackInProc);
                            }
                            else
                            {
                                CoexistStats.Increment(ref CoexistStats.PristineMismatch);
                                swPristine.Stop(); CoexistStats.AddPristineMs(swPristine.ElapsedMilliseconds);
                                return "原体快照失败：" + methodKey + "（" + (err ?? ilErr ?? "IL 不可读") + "）";
                            }
                        }
                        swPristine.Stop(); CoexistStats.AddPristineMs(swPristine.ElapsedMilliseconds);
                        if (disk) anyDisk = true; else anyFallback = true;
                        methods.Add(mb);
                    }
                }
                s.Baseline = new BaselineSnapshot
                {
                    ModuleId = s.Id,
                    CapturedUtcTicks = DateTime.UtcNow.Ticks,
                    PristineFromDisk = anyDisk && !anyFallback,
                    PrunedRuleCount = CountProtectedRules(s.Id),
                    Methods = methods
                };
                return null;
            }
            finally
            {
                swTotal.Stop();
                CoexistStats.AddBaselineMs(swTotal.ElapsedMilliseconds);
            }
        }

        private static int CountProtectedRules(string moduleId)
        {
            TargetBaselineRule[] rules = GetProtectedTargetBaselines();
            int n = 0;
            if (rules == null) return 0;
            for (int i = 0; i < rules.Length; i++)
                if (string.Equals(rules[i].ModuleId, moduleId, StringComparison.Ordinal)) n++;
            return n;
        }

        private static LocalAnchor[] ResolveMethodLocalAnchors(ModuleState s, MethodBase m, string methodKey)
        {
            if (s == null || methodKey == null) return new LocalAnchor[0];
            CoexistProfile prof = CoexistPolicy.GetProfile(s);
            if (prof == null || (prof.Flags & CoexistFlags.AcceptNonOverlappingTranspiler) == 0)
                return new LocalAnchor[0];
            LocalAnchor[] allAnchors;
            if (!CoexistPolicyLocalAnchorData.Entries.TryGetValue(s.Id, out allAnchors) || allAnchors == null || allAnchors.Length == 0)
                return new LocalAnchor[0];
            var matched = new List<LocalAnchor>();
            for (int i = 0; i < allAnchors.Length; i++)
            {
                LocalAnchor a = allAnchors[i];
                if (a == null) continue;
                if (a.NormalizedPattern == null || a.NormalizedPattern.Length == 0) continue;
                if (!string.Equals(a.ModuleId, s.Id, StringComparison.Ordinal)) continue;
                if (!string.Equals(a.MethodKey, methodKey, StringComparison.Ordinal)) continue;
                matched.Add(a);
            }
            return matched.ToArray();
        }

        private static bool TryParseMethodKeyTypeName(string methodKey, out string typeName, out string methodName)
        {
            typeName = null; methodName = null;
            if (methodKey == null) return false;
            int sep = methodKey.IndexOf(':');
            if (sep < 0 || methodKey.Length < sep + 10) return false;
            if (methodKey[sep + 9] != '|') return false;
            string rest = methodKey.Substring(sep + 10);
            int dd = rest.IndexOf("::", StringComparison.Ordinal);
            if (dd < 0) return false;
            typeName = rest.Substring(0, dd);
            methodName = rest.Substring(dd + 2);
            return methodName.Length > 0;
        }

        private static bool VerifyLocalAnchorSet(MethodBase m, LocalAnchor[] anchors, string detailKey, out string failCode, out string failDetail)
        {
            failCode = null; failDetail = null;
            if (m == null || anchors == null || anchors.Length == 0)
            {
                failCode = "LOCAL_ANCHOR_MISSING";
                failDetail = detailKey;
                return false;
            }
            IlBody curBody;
            if (!SafeIlReader.TryDecode(m, new IlWorkBudget(), out curBody) || curBody == null)
            {
                failCode = "LOCAL_ANCHOR_DECODE_FAIL";
                failDetail = detailKey;
                return false;
            }
            for (int i = 0; i < anchors.Length; i++)
            {
                LocalAnchor anchor = anchors[i];
                AnchorMatchResult res = SafeIlReader.MatchLocalAnchor(curBody, anchor);
                if (!res.Matched || res.MatchCount != 1)
                {
                    failCode = "LOCAL_ANCHOR_BROKEN";
                    string aid = anchor != null ? (anchor.AnchorId ?? "?") : "?";
                    string reason = res.FailReason ?? "";
                    failDetail = aid + (reason.Length > 0 ? "(" + reason + ")" : "");
                    return false;
                }
            }
            CoexistStats.Increment(ref CoexistStats.LocalAnchorVerified);
            return true;
        }

        private static bool VerifyConditionalAnchorInPlace(ModuleState s, MethodBase original, out string failCode, out string failDetail)
        {
            failCode = null; failDetail = null;
            MethodBaseline found = null;
            if (s != null && original != null && s.Baseline != null && s.Baseline.Methods != null)
            {
                string expectedKey = null;
                try
                {
                    expectedKey = s.Id + ":" + original.MetadataToken.ToString("X8", CultureInfo.InvariantCulture) + "|" +
                        (original.DeclaringType != null ? original.DeclaringType.FullName : "?") + "::" + original.Name;
                }
                catch { expectedKey = null; }
                for (int i = 0; i < s.Baseline.Methods.Count; i++)
                {
                    MethodBaseline mb = s.Baseline.Methods[i];
                    if (mb == null) continue;
                    string tn, mn;
                    if (!TryParseMethodKeyTypeName(mb.MethodKey, out tn, out mn)) continue;
                    if (!string.Equals(tn, original.DeclaringType != null ? original.DeclaringType.FullName : null, StringComparison.Ordinal)) continue;
                    if (!string.Equals(mn, original.Name, StringComparison.Ordinal)) continue;
                    if (expectedKey != null && string.Equals(mb.MethodKey, expectedKey, StringComparison.Ordinal)) { found = mb; break; }
                }
            }
            if (found == null || found.WholeMethodRequired || found.Anchors == null || found.Anchors.Length == 0)
            {
                failCode = "LOCAL_ANCHOR_MISSING";
                failDetail = "目标方法改动位置无法确认安全，已保守停用";
                return false;
            }
            CoexistProfile prof = CoexistPolicy.GetProfile(s);
            if (prof == null || (prof.Flags & CoexistFlags.AcceptNonOverlappingTranspiler) == 0)
            {
                failCode = "BLOCK_TRANSPILER_ANCHOR";
                failDetail = "目标方法改动位置无法确认安全，已保守停用";
                return false;
            }
            string fc, fd;
            if (!VerifyLocalAnchorSet(original, found.Anchors, found.MethodKey, out fc, out fd))
            {
                failCode = fc;
                failDetail = "目标方法改动位置无法确认安全，已保守停用";
                return false;
            }
            return true;
        }

        // Window B recheck: snapshot present + foreign-transpiler gate + local-window match when downgrade applies.
        private static string VerifySnapshotAndAnchorsWindowB(ModuleState s)
        {
            if (s == null || s.Baseline == null || s.Baseline.Methods == null) return "SNAPSHOT_MISSING";
            CoexistPolicyRegistryData.PopulateRegistry();
            // ★ T21 2B·窗口B复合键：裸 MetadataToken 是泛型定义行号，同 token 多闭合实例（G8117 开放定义+
            //   多闭合、G9225 AudioClip/Texture2D 双闭合）后写覆盖再 Ordinal 核 FullName 必误报。
            //   改 (Token8|FullName::Name) 组合键（与基线生成端逐字同源，见 MethodKey 生成处）+ List 值：
            //   查时恰 1 个不同实例才放行，0（缺失）或 >1（同键歧义）落下方 SNAPSHOT_TARGET_UNRESOLVED
            //   （fail-closed，1040-1043 三核一字不动）。容量：桶总数 ≤ resolutionPool.Length，无新无界增长。
            Dictionary<string, List<MethodBase>> byComposite = null;
            MethodBase[] resolutionPool = (s.Targets != null && s.Targets.Length > 0) ? s.Targets : s.Dependencies;
            if (resolutionPool != null)
            {
                byComposite = new Dictionary<string, List<MethodBase>>(StringComparer.Ordinal);
                foreach (MethodBase m in resolutionPool)
                {
                    if (m == null) continue;
                    string compositeKey;
                    try
                    {
                        compositeKey = m.MetadataToken.ToString("X8", CultureInfo.InvariantCulture) + "|" +
                            (m.DeclaringType != null ? m.DeclaringType.FullName : "?") + "::" + m.Name;
                    }
                    catch { continue; } // 键构造异常：该实例不入表，其基线查表必未命中而拒绝（fail-closed）
                    List<MethodBase> bucket;
                    if (!byComposite.TryGetValue(compositeKey, out bucket))
                    {
                        bucket = new List<MethodBase>();
                        byComposite[compositeKey] = bucket;
                    }
                    bool dup = false;
                    for (int i = 0; i < bucket.Count; i++)
                        if (object.ReferenceEquals(bucket[i], m) || bucket[i].Equals(m)) { dup = true; break; }
                    if (!dup) bucket.Add(m); // 重复同一实例去重；不同实例同键保留待查时歧义拒绝
                }
            }
            foreach (MethodBaseline mb in s.Baseline.Methods)
            {
                if (mb == null) continue;
                MethodBase m = null;
                int token = 0;
                int sep = mb.MethodKey != null ? mb.MethodKey.IndexOf(':') : -1;
                bool tokenOk = mb.MethodKey != null && sep >= 0 && mb.MethodKey.Length >= sep + 10 && mb.MethodKey[sep + 9] == '|' &&
                    int.TryParse(mb.MethodKey.Substring(sep + 1, 8), System.Globalization.NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out token);
                if (tokenOk && byComposite != null)
                {
                    List<MethodBase> bucket;
                    // 键 = MethodKey 首冒号后整段（Token8|FullName::Name），与建表端逐字同源；恰 1 个不同实例才取
                    if (byComposite.TryGetValue(mb.MethodKey.Substring(sep + 1), out bucket) && bucket.Count == 1)
                        m = bucket[0];
                }
                string keyType, keyName;
                if (!tokenOk || m == null || !TryParseMethodKeyTypeName(mb.MethodKey, out keyType, out keyName) ||
                    !string.Equals(keyType, m.DeclaringType != null ? m.DeclaringType.FullName : null, StringComparison.Ordinal) ||
                    !string.Equals(keyName, m.Name, StringComparison.Ordinal) ||
                    m.MetadataToken != token)
                    return "SNAPSHOT_TARGET_UNRESOLVED:" + mb.MethodKey;
                if (HasForeignTranspiler(m))
                {
                    CoexistProfile prof = CoexistPolicy.GetProfile(s);
                    bool downgradeOk = !mb.WholeMethodRequired && mb.Anchors != null && mb.Anchors.Length > 0 &&
                        prof != null && (prof.Flags & CoexistFlags.AcceptNonOverlappingTranspiler) != 0;
                    if (!downgradeOk) return "FOREIGN_TRANSPILER_PRESENT";
                    string fc, fd;
                    if (!VerifyLocalAnchorSet(m, mb.Anchors, mb.MethodKey, out fc, out fd))
                        return fc + ":" + fd;
                }
            }
            return null;
        }

        // 窗口 A 原版锚点复核入口（保留既有 :5081 主体作为窗口 A 工具路径，窗口 B 不再调用）。
        private static string VerifyModuleProtectedBaselinesWindowA(string moduleId)
        {
            return VerifyModuleProtectedBaselines(moduleId);
        }
        // S1-⑤：安装前【跨模块目标冲突扫描】。
        // 现状（实测）：Gate.Initialize 是唯一安装点；Targets() 经反射在运行时可得；
        // Gate.Modules 是唯一索引；无任何跨模块注册表。
        // 判据：待装模块的 Targets() 与【已装】模块的 Targets() 求交，有交集 ⇒ 降级 Block 并记录。
        // ⚠ 冲突方永远是【待装的那个】：已装的一律不动（installed 列表只读，本方法不改它们）。
        // 返回 null = 无冲突；返回非 null = 冲突描述（可直接写进 s.Reason，可 grep）。
        //
        // ── S1-⑦：刻意共装豁免表（共装决定 PEND-002）─────────────
        // 为什么需要：本门按字面启用时，实测会把【14 个】已启用模块降级 Block（不是早先记录的 4 个；
        
        // 但这些重叠是 RimLean【本 Mod 模块之间】的既有设计，不是新冲突：
        //   · G1 的 Targets() 字面上就是 M01-M08 的并集（G1 只对那 9 个方法计时，不改语义）；
        //   · 其余是同一条作业签发链 / 同一网格注销面上多个优化模块的分工。
        // 按字面 Block 属误伤，且 behavior_risk 实测为 HIGH ⇒ 按「HIGH 不落地」处理。
        // ⇒ 改为「加豁免表」，豁免表随代码进 git，任何人可 diff 复核。
        // ⛔ 豁免只对【逐条登记的那个模块对】+【那一条共享目标】同时命中才生效；
        //    任何未登记的重叠（= 新冲突）仍然 Block，理由仍可 grep。
        // ⛔ 禁止按程序集或按数量放宽：不得写成「同程序集全放行」或「超过 N 条即放行」。
        private sealed class CoexistExemption
        {
            public readonly string[] Pair;    // ① 有序对：待装模块 Id、已装模块 Id（按实测安装序书写）
            public readonly string[] Targets; // ② 共享目标逐条：类型全名::方法名(参数类型)
            public readonly string Basis;     // ③ 判定依据
            public CoexistExemption(string pair, string[] targets, string basis)
            { Pair = pair.Split(','); Targets = targets; Basis = basis; }
            // 查表按【无序对】匹配：豁免的语义是「这两个模块刻意共装」，与安装先后无关；
            // 安装序只决定表里写成 earlier/later 的顺序。登记形式仍是有序对，可逐条复核。
            public bool PairHas(string a, string b)
            { return Pair.Length == 2 && ((Pair[0] == a && Pair[1] == b) || (Pair[0] == b && Pair[1] == a)); }
        }
        // ③ 的统一**覆盖面陈述**前缀——如实写 CeYieldSkip 到底覆盖什么，**不是**本表的共存依据。
        // ⚠ 实测（Core.cs 内 CeYieldSkip 逐行读过）：它的匹配条件是 ForeignPatchClass + ForeignHostSha256，
        //   即【第三方 mod 补丁】与 RimLean 模块之间的让渡；RimLean 本 Mod 模块对没有 ForeignPatchClass，
        //   根本走不到那个匹配 ⇒ 它**不仲裁**下表这些本 Mod 模块对。
        // ⇒ 本表每条的**权威依据是其后那句【共存依据面】**；本句只交代 CeYieldSkip 的边界，防止误引。
        // ⚠ 本常量**不参与** CoexistTableAudit 的校验：一张给人 diff 复核的表，不该把一句话写死成
        //   grep 锚点——否则后人为了保住校验，会去保住那句已经与实测不符的话。
        private const string CoexistBasisCeYieldScope = "CeYieldSkip 让渡面仅覆盖第三方 mod 补丁（ForeignPatchClass + ForeignHostSha256）";
        // 共存依据面标记：③ 的权威部分是挂在它后面的那句实测分工。
        //   CoexistTableAudit 校验的是**结构**（挂没挂上这个标记），不是某一句具体措辞。
        private const string BasisFaceMark = "共存依据面";
        // 共存依据面（按重叠类型归并，逐条挂在对应条目上）：
        private const string BasisMeter = "共存依据面：G1 对该目标面只计时——Priority.First 前缀开表、Priority.Last finalizer 收时长，不读方法体语义、不写结果/参数/宿主状态；共装是 G1 的构造前提（G1.Targets() 就是 M01-M08 的并集）";
        private const string BasisIssue = "共存依据面：同属作业签发链上的本 Mod 优化模块，共享目标由各模块自身的 Harmony 优先级与前置早退条件分工，无一方改写另一方的判据";
        
        // 既不点名自己的模块对、也不点名自己的共享目标 ⇒ BasisPointsAtEntry 判 basisOwn=False，
        //   CoexistTableAudit 实测 4 条 FAIL。没有为了让它变绿去改表、也没有把判据放宽，
        //   处置正确；**只给这 4 条各加一句点名尾巴**（模块对 + 共享目标）。
        // ⚠ **17 个有序对与 25 个目标一个字节都没动**（改的只是依据的措辞）；共享的那句实质分工
        //   论证仍留在 BasisIssue 一处，不复制成四份，免得日后改一处漏三处。
        private const string BasisIssueTail12 = "；本条对应：N3（需求排序器实质逻辑同轮复用）与 N1（思考树优先级排序去重），共享目标 Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)";
        private static readonly CoexistExemption[] CoexistExemptions = new CoexistExemption[]
        {
            new CoexistExemption("M01,G1", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M02,G1", new string[] { "Verse.PathFinder::ForceCompleteScheduledJobs()" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M03,G1", new string[] { "Verse.ThingListGroupHelper::Includes(ThingRequestGroup,ThingDef)" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M04,G1", new string[] { "Verse.ShootLeanUtility::CellCanSeeCell(IntVec3,IntVec3,Map,Boolean)" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M05,G1", new string[] { "Verse.Sound.SoundSlotManager::CanPlayNow(String)" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M06,G1", new string[] { "Verse.GenTemperature::AverageTemperatureAtTileForTwelfth(PlanetTile,Twelfth)" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M07,G1", new string[] { "Verse.BattleLog::ReduceToCapacity()" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("M08,G1", new string[] { "Verse.Text::CalcHeight(String,Single)", "Verse.Text::CalcSize(String)" }, CoexistBasisCeYieldScope + "；" + BasisMeter),
            new CoexistExemption("G8651,G9820", new string[] { "Verse.Text::CalcHeight(String,Single)", "Verse.Text::CalcSize(String)" }, CoexistBasisCeYieldScope + "；共存依据面：G9820 前缀命中即写 __result 并 return false 跳过原体（同靶的 G8651 转译器改写只在未命中放行路径生效，互不跳体）；G8651 只缓存 StripTags 字符串层，G9820 缓存原生排版测量结果层，两层语义不重复（G9820 合同头自证）"),
            new CoexistExemption("G7006,G9040", new string[] { "Verse.GlowGrid::RegisterGlower(CompGlower)", "Verse.GlowGrid::DeRegisterGlower(CompGlower)", "Verse.GlowGrid::DeregisterTerrain(IntVec3)", "Verse.GlowGrid::DeregisterCustomGlower(Int32)" }, CoexistBasisCeYieldScope + "；共存依据面：G9040 自合同 CoexistenceNote 披露与 G7006 同靶四方法——G9040 只在 RegisterGlower/DeRegisterGlower/DeregisterTerrain/DeregisterCustomGlower 成功路径后维护自建 id->index 侧表（回读真实 light 三重校验，不改 GlowGrid 自身字段）；G7006 只在 producer Postfix 冲刷 MapMeshDirty、其 Transpiler 只改 DirtyCell；双方写集不相交，GetGlowerIndex/GlowPool.Take/ReturnSet 无既有挂载点（探针 G9040 shares 四方法即此对）"),
            new CoexistExemption("G7003,G8043", new string[] { "Verse.MapTemperature::MapTemperatureTick()" }, CoexistBasisCeYieldScope + "；共存依据面：G7003 在 MapTemperatureTick 上为 CellBoolDrawer 脏格上报 Postfix（26 个 SetDirty 调用点挂钩之一，只上报 drawer/格坐标，不改温度行为语义）；G8043 为相位常量 Transpiler（ldc.i4.7→按图错相，不碰 SetDirty 调用面）——写集不相交、机制互补，两种安装先后都成立（探针 G8043 shares MapTemperatureTick(0p) 即此对）"),
            new CoexistExemption("R04,G1", new string[] { "Verse.PathFinder::ForceCompleteScheduledJobs()" }, CoexistBasisCeYieldScope + "；" + BasisMeter + "；R04 只改作业并行粒度，不改 PathFinder 的语义"),
            new CoexistExemption("R06,G1", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, CoexistBasisCeYieldScope + "；" + BasisMeter + "；R06 只改增量更新时点，不改注销语义"),
            new CoexistExemption("R06,M01", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, CoexistBasisCeYieldScope + "；共存依据面：M01 做单扫注销、R06 改增量更新时点，两者是同一注销面上的先后分工，互不跳体"),
            new CoexistExemption("R04,M02", new string[] { "Verse.PathFinder::ForceCompleteScheduledJobs()" }, CoexistBasisCeYieldScope + "；共存依据面：M02 做句柄实参复用、R04 改作业并行粒度，两者在同一次 ForceComplete 调用内分工，互不改写对方判据"),
            new CoexistExemption("N3,N1", new string[] { "Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)" }, CoexistBasisCeYieldScope + "；" + BasisIssue + BasisIssueTail12),
            new CoexistExemption("R08,R03", new string[] { "Verse.PathFinder::PathFinderTick()" }, CoexistBasisCeYieldScope + "；共存依据面：R03 做屏障网格精确增量、R08 做非紧急寻路请求预算，两者在同一 tick 内分工，互不跳体"),
                    
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块。
            new CoexistExemption("G393,G494", new string[]
            {
                "RimWorld.GenLabel::ThingLabel(BuildableDef,ThingDef,Int32)",
                "RimWorld.GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean)"
            }, "共存依据面：转译（打补丁期）与前缀（运行期）不在同一时序层；G393 只改写宿主 labelDictionary，G494 全程只读写自有 cur/prev 两代，写集不相交，先后不影响正确性"),
            
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块。
            new CoexistExemption("G1432,G362", new string[]
            {
                "RimWorld.InvisibilityUtility::IsPsychologicallyInvisible(Pawn)"
            }, "共存依据面：G1432 写 memo，G362 只写 ThreadStatic lastPawn；两种先后都 fail-safe（槽位不匹配即回落到原体）"),
            
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块。
            new CoexistExemption("G240,G422", new string[]
            {
                "Verse.GlobalTextureAtlasManager::GlobalTextureAtlasManagerUpdate()"
            }, "共存依据面：前缀与后缀被原体调用结构性隔开；实测前缀跳体时后缀仍执行，故节流帧上 G422 的判据自然不成立；该结论出自 A 类撞靶的逐靶核对，本条共享目标为 Verse.GlobalTextureAtlasManager::GlobalTextureAtlasManagerUpdate()"),
            
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块。
            new CoexistExemption("G1348,G1468", new string[]
            {
                "Verse.SectionLayer_FogOfWar::Regenerate()",
                "Verse.SectionLayer_Sand::Regenerate()",
                "Verse.SectionLayer_Snow::Regenerate()"
            }, "共存依据面：G1348 写 LayerSubMesh，G1468 在宿主侧零写入；两种先后都成立（保留脏标记 或 已等价补齐）"),
            
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块。
            new CoexistExemption("G1337,G1468", new string[]
            {
                "Verse.SectionLayer_SunShadows::Regenerate()"
            }, "共存依据面：G1337 是等长 nop 转译（打补丁期），G1468 是运行期门，不同层；该结论出自 A 类撞靶的逐靶核对，本条共享目标为 Verse.SectionLayer_SunShadows::Regenerate()"),
            
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块。
            
            new CoexistExemption("R20,G252", new string[] { "Verse.PathFinder::FindPathNow(IntVec3,LocalTargetInfo,TraverseParms,Nullable`1,PathEndMode,IPathGridCustomizer)" }, "共存依据面：R20 与 G252 同挂 Verse.PathFinder::FindPathNow(IntVec3,LocalTargetInfo,TraverseParms,Nullable`1,PathEndMode,IPathGridCustomizer)；改写面：G252 把唯一一条 call JobHandle::Complete 同宽换成 CompleteIfNeeded，R20 把 ldc.i4.1/newarr PathRequest/dup/ldc.i4.0/ldloc/stelem 六条换成 ldloc request+call RentSlot，两处指令不相交；双方按操作码/操作数模式匹配不按索引，任一方先改写都不破坏另一方锚点；各自 fail-open 守卫独立，故正交共存。"),
            new CoexistExemption("G2427,G2431", new string[] { "RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)" }, "共存依据面：G2427 与 G2431 同挂 RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)；G2427 前缀开 buildDepth 作用域、后缀闭作用域并清表，G2431 前缀用 [ThreadStatic] skipDepth 跳体，两块写集互不相交。G2431 前缀先跑并跳体时 G2427 前缀被截断，buildDepth 仍为 0，其后缀把它减到 -1 后被 G2427 自身钳回 0；G2427 前缀先开作用域时 G2431 跳体，G2427 后缀照常执行并清空记忆表。两种先后都不泄漏作用域、不留过期记忆。"),
            new CoexistExemption("G403,G2431", new string[] { "RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)" }, "共存依据面：G403 与 G2431 同挂 RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)；G403 是 [HarmonyTranspiler]，在打补丁期把 Enumerable::Any<Pawn> 换成同宽的 G403.AnyNonEmpty，G2431 是运行期 [HarmonyPrefix] 跳体。转译在前缀之前发生，二者不在同一时序层，不存在谁先谁后；实测三者同装后该靶指令数仍为 207、两个模块的 Validate 均通过。"),
            new CoexistExemption("G2427,G403", new string[] { "RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)" }, "共存依据面：G2427 与 G403 同挂 RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)；G403 是 [HarmonyTranspiler]，在打补丁期改 IL，G2427 是运行期前缀开作用域加后缀闭作用域，两层时序正交。G403 的改写只换 call 目标、不改变指令条数，同装后该靶指令数不变，兄弟模块的 IL 指纹读数不变。"),
            new CoexistExemption("G2377,G2430", new string[] { "Verse.FloatMenuOption::SetSizeMode(FloatMenuSizeMode)" }, "共存依据面：G2377 与 G2430 同挂 Verse.FloatMenuOption::SetSizeMode(FloatMenuSizeMode)；G2377 在该靶上只有一个 [HarmonyPostfix]（ssmStamp++/invalidations++，只写自己的计数器、不碰宿主字段），G2430 是 [HarmonyPrefix]，参数为 Undefined 时跳体。跳体的那一次 G2377 后缀照常执行，失效戳照常推进，语义逐字不变；G2377 在该靶上没有前缀，不会截断 G2430。"),
            new CoexistExemption("G2446,G2448", new string[] { "RimWorld.Selector::DeselectInternal(Object)" }, "共存依据面：G2446 与 G2448 同挂 RimWorld.Selector::DeselectInternal(Object)；G2446 前缀在镜像说不在选择集时跳体、后缀把对象移出镜像，只写自己的 HashSet 镜像，G2448 只有一个 [HarmonyPostfix]，把对象从 SelectionDrawer.selectTimes 里逐键清理，只写宿主那一个字典，两块写集不相交。G2446 前缀跳体时 G2448 后缀照常执行，清理不会丢；镜像与真列表按元素数对账，跳体只在真列表本就无该对象时发生。"),
            new CoexistExemption("G2446,G2447", new string[] { "RimWorld.Selector::SelectInternal(Object,Boolean,Boolean)" }, "共存依据面：G2446 与 G2447 同挂 RimWorld.Selector::SelectInternal(Object,Boolean,Boolean)；G2447 是 [HarmonyTranspiler]，在打补丁期往循环入口插同图短路判定，G2446 是运行期 [HarmonyPostfix]，只往自己的 HashSet 镜像加元素。转译与运行期补丁不在同一时序层；G2447 判定只读不写游戏状态，跳过跨图清理时 selected 与镜像同步不变，元素数对账仍成立。"),
            new CoexistExemption("G2450,G2455", new string[] { "RimWorld.Targeter::CurrentTargetUnderMouse(Boolean)" }, "共存依据面：G2450 与 G2455 同挂 RimWorld.Targeter::CurrentTargetUnderMouse(Boolean)；两者各有一套自己的记忆（G2450 是窗口内 [ThreadStatic] 槽位，G2455 是带 tick 与鼠标位键的字典），写集互不相交。同一级前缀之间没有次序保证，先跑并 return false 的前缀会截断后续前缀，于是任何时刻只有一个前缀的 __result 生效，另一方按自己的守门放行或退化为不记账，两种先后都不给出过期判定。"),
            new CoexistExemption("G2462,G2471", new string[] { "Verse.Room::UpdateRoomStatsAndRole()" }, "共存依据面：G2462 与 G2471 同挂 Verse.Room::UpdateRoomStatsAndRole()；G2462 用前缀加 Finalizer 配对计数 depth（Finalizer 侧带 __state 守卫），G2471 用前缀加 Finalizer 配对计数 passDepth（Finalizer 侧带 __state 守卫） 并在归零时清记忆，两套计数分属不同类、互不影响。双方前缀都不返回 false，谁也截断不了谁；后缀与 Finalizer 在成功与异常路径上都各执行一次，作用域必定成对闭合。"),
            new CoexistExemption("G2462,G2482", new string[] { "Verse.Room::UpdateRoomStatsAndRole()" }, "共存依据面：G2462 与 G2482 同挂 Verse.Room::UpdateRoomStatsAndRole()；G2482 是 [HarmonyTranspiler]，只在打补丁期把 LINQ 调用换成同宽的自有辅助方法，不在运行期改任何状态；G2462 是运行期前缀加 Finalizer 的作用域计数。转译与运行期补丁不在同一时序层，互不读写对方的判据。"),
            new CoexistExemption("G2471,G2482", new string[] { "Verse.Room::UpdateRoomStatsAndRole()" }, "共存依据面：G2471 与 G2482 同挂 Verse.Room::UpdateRoomStatsAndRole()；G2482 是 [HarmonyTranspiler]，在打补丁期改 IL，G2471 的作用域开关是运行期前缀加 Finalizer（__state 守卫），记忆本体在 GetLoveCluster 上用前缀加后缀，写集只有自己的 passDepth 与 builtInPass。转译与运行期补丁不在同一时序层；实测同装后该靶指令数仍为 65、指令指纹读数不变。"),
            new CoexistExemption("G2471,G2493", new string[] { "Verse.Room::UpdateRoomStatsAndRole()" }, "共存依据面：G2471 与 G2493 同挂 Verse.Room::UpdateRoomStatsAndRole()；G2471 用 passDepth 前缀加 Finalizer（__state 守卫），G2493 用 depth 前缀加 Finalizer 且前缀恒 return true，两套作用域计数分属不同类。UpdateRoomStatsAndRole 首条指令即清脏标记、窗口内不重入，故各自的外层判定各触发一次；任一方的前缀都不跳体，谁也截断不了谁，作用域必定成对闭合。"),
            new CoexistExemption("G2462,G2493", new string[] { "Verse.Room::UpdateRoomStatsAndRole()" }, "共存依据面：G2462 与 G2493 同挂 Verse.Room::UpdateRoomStatsAndRole()；G2462 用前缀加 Finalizer 配对 depth 并以 __state 守卫区分前缀是否跑过，G2493 用前缀加 Finalizer 配对 depth 并在归零时推进 epoch，两套计数分属不同类、互不影响。双方前缀都不返回 false，Finalizer 侧都带归零保护，作用域必定成对闭合、记忆不跨窗口残留。"),
            new CoexistExemption("G2482,G2493", new string[] { "Verse.Room::UpdateRoomStatsAndRole()" }, "共存依据面：G2482 与 G2493 同挂 Verse.Room::UpdateRoomStatsAndRole()；G2482 是 [HarmonyTranspiler]，G2493 是运行期前缀加 Finalizer 的重算窗口，两层时序正交。G2493 的 IL 指纹读数走 Harmony 的原始指令通道，兄弟模块的转译不改变它读到的指令序列，实测同装后 G2493 的 Validate 仍通过、指令数仍为 65。"),
            new CoexistExemption("G2531,G1531", new string[] { "RimWorld.Planet.WorldPawns::WorldPawnsTick()" }, "共存依据面：G2531 与 G1531 同挂 RimWorld.Planet.WorldPawns::WorldPawnsTick()；两者都是 [HarmonyTranspiler]，但改的是互不相同的两处调用点：G1531 换掉死池枚举器的 MoveNext 并补一个 ldarg.0，G2531 换掉循环里那一条 call ShouldAutoTendTo，栈效果各自与被替换者逐位相同。Harmony 按注册序把两个转译依次作用在同一份原始指令上，互不破坏对方的模式，实测同装后两个转译都生效、指令数仍为 208。"),
            // 未登记同靶对逐条登记于此（装载器据此放行）。
            // ⚠ 顺序不能倒：只补合同不补凭免，装载器会 Block 后装的那个模块 ⇒ 该模块收益为 0。
new CoexistExemption("G2199,G2516", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G2199 与 G2516 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)；G2199 的前缀只改写格内物表（一次 IndexOf 加一次 RemoveAt）并跳原体，G2516 的前缀与后缀只推自己的内容纪元计数器（不动格内物表、不改控制流），两块写集互不相交。1.7 真程序集实测：同一真方法上正序与逆序两种装法的 Harmony 补丁表逐项一致（两个前缀加一个后缀），G2199 的前缀 Priority.First 先跑；探针实测 Harmony 3.0.0.0 在 bool 前缀返回 false 跳体时仍照常执行随后的 void 前缀与 void 后缀，故 G2516 的纪元推进必定发生在 G2199 写格内清单之后，持有物缓存不会读到陈旧值。"),
new CoexistExemption("G2252,G2253", new string[] { "RimWorld.PawnTable::RecacheIfDirty()", "RimWorld.PawnTable::SetDirty()" }, "共存依据面：G2252 与 G2253 同挂 RimWorld.PawnTable::RecacheIfDirty() 与 RimWorld.PawnTable::SetDirty()；G2252 只写自己的 depth 与 cachedOwner 与 cachedList，G2253 只写自己的 epochDepth 与 armed 与 cursor 与行高快照，两块写集互不相交。双方在 RecacheIfDirty 上的前缀都是 void（depth++ 与 epochDepth++，谁也截断不了谁）、后缀都是 void 且都会执行；在 SetDirty 上双方各只有一个 void 后缀、各清各的缓存。1.7 真程序集实测：正序与逆序两种装法下 RecacheIfDirty 与 SetDirty 的 Harmony 补丁表逐项一致；只挂 G2252 时 G2253 的私有状态纹丝不动，只挂 G2253 时 G2252 的私有状态纹丝不动，两侧同时挂时两个窗口计数都归零配平。"),
new CoexistExemption("G2490,G2491", new string[] { "RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef)" }, "共存依据面：G2490 与 G2491 同挂 RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef)；G2490 的窗口是 RoomStatWorker_Wealth/Cleanliness::GetScore、只认 MarketValue/Cleanliness 两个 stat，G2491 的窗口是 RoomStatWorker_Beauty::GetScore、只认 Beauty/BeautyOutdoors 两个 stat，两者的 stat 过滤集与窗口互不相交，各的记忆表、深度计数、命中计数分属各自的类静态字段。实测同一入参下只有一方前缀会写 __result 并 return false：stat=MarketValue 时 G2490 前缀返回 false 写 12.5 而 G2491 前缀返回 true 不写，stat=Beauty 时 G2491 前缀返回 false 写 99 而 G2490 前缀返回 true，不在这两个 stat 集合内的调用两者都放行；两模块同时挂在真 1.7 程序集上，正序与逆序两种装法的补丁表逐项一致（2 前缀 + 2 后缀），写入的状态集合不相交。"),
new CoexistExemption("G2301,G494", new string[] { "RimWorld.GenLabel::ThingLabel(BuildableDef,ThingDef,Int32)", "RimWorld.GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean)" }, "共存依据面：G2301 与 G494 同挂 RimWorld.GenLabel::ThingLabel(BuildableDef,ThingDef,Int32) 与 RimWorld.GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean)；G2301 只写宿主那张 GenLabel.labelDictionary（渐进淘汰到 1000 条），G494 只写自己那两代 cur/prev 影子字典，两块写集不相交。实测同挂真 1.7 程序集：G2301 的前缀恒 return true 不改返回值；G494 的前缀命中时写 __result 并 return false 跳过原体——G2301 在前时 G2301 前缀先跑（丢键计数 1501→3002、宿主字典 2501→1000、原体的整表 Clear 未执行），G494 在前且命中时 G2301 的前缀被 Harmony 截断（丢键计数不变、宿主字典停在 2501）而结果由 G494 的 __result 决定；两种先后原体的整表 Clear 都不会执行。[!] 本条以 G494 的挂载形态修好为前提，该前提已满足：G494 已改为 Install(Harmony) 逐靶挂载，实测 patched=3、patch=OK、jit=OK，BuildableDef 重载的形参名已按宿主改成 entDef/stuffDef；实测 G2301 的靶集恰为两个 ThingLabel 重载、不含 ClearCache（G494 的第三个靶 ClearCache 只由 G494 自己打），故本条两靶即全部共享靶。修前形态（无 Harmony 注解无 Install、类处理器挂 0 个补丁、形参名 ent/stuff 与宿主 entDef/stuffDef 不符）曾使本条不成立。"),
            // 同靶豁免：目标重叠而无豁免行时，装载器冲突检测会阻断后装模块。
            new CoexistExemption("G02,G3528", new string[] { "RimWorld.JobGiver_Work::TryIssueJobPackage(Pawn,JobIssueParams)" }, "共存依据面：G02 与 G3528 同挂 RimWorld.JobGiver_Work::TryIssueJobPackage(Pawn,JobIssueParams)；G02 是运行期前缀加后缀（前缀在退避命中时写 __result=ThinkResult.NoJob 并 return false 跳原体，后缀按 __result.IsValid 记账或清账），只写自有的 Table 与 skippedThisCall 与五个计数器，对宿主字段零写入；G3528 是 [HarmonyTranspiler]，只在打补丁期改 IL（站点 A 插异常去重门，站点 B 插 ErrorOnce 键惰性门并把闭包字段 bestTargetOfLastPriority 复位成 TargetInfo.Invalid），运行期只读 Verse.Log.usedKeys，写集只有宿主那一个闭包字段与自有 Seen 去重表。写集互不相交。两层时序正交：转译发生在打补丁期、前缀与后缀发生在运行期，不存在谁先谁后；且本靶活着的模块只有 G02 与 G3528 两个，运行期前缀只有 G02 一个，不存在两条前缀互相截断的次序问题。G02 跳体的那一次，G3528 的两处站点本就无触发事件（workgiver 根本没被调用，既无异常可报也无空包可惰性构建），且 bestTargetOfLastPriority 所在闭包是逐次调用新建的局部对象，属不动作而不是动作错，Seen 去重表不漏记也不被打断。反向不扰动：G3528 的失败目标复位可能把原体的 NoJob 变成有效结果，G02 的后缀据此清掉该 pawn 的负结果记忆，方向更保守。两种先后都不产生错值。"),
            // 同靶豁免：目标重叠而无豁免行时，装载器冲突检测会阻断后装模块。
            new CoexistExemption("G3469,G3491", new string[] { "RimWorld.JobGiver_SatifyChemicalDependency::GetPriority(Pawn)" }, "共存依据面：G3469 与 G3491 同挂 RimWorld.JobGiver_SatifyChemicalDependency::GetPriority(Pawn)；G3469 在该靶上只有一个 [HarmonyPrefix]（PrefixChemDep：用一次性缓存的开放实例委托逐项直调 ShouldSatify，命中时写 __result 并 return false 跳原体），G3491 在该靶上是一个 [HarmonyPrefix]（PrefixChemGetPriority：本 tick 记忆命中时写 __result 并 return false 跳原体）加一个 [HarmonyPostfix]（PostfixChemGetPriority：把当次 __result 记进自己的记忆表）。写集不相交：两者都不写任何宿主字段，自有静态字段也互不相交（G3469 是 served/hits/misses/faults/blockedPath 与两个委托缓存；G3491 是 Table/lastTick/calls/hits/misses/faults），唯一共享面是 Harmony 的返回值槽 __result。顺序正交（隔离进程实测：Harmony 3.0.0.0 + 真 1.7 程序集）：链上第一个 return false 的前缀决定结果并截断其后的前缀，而两个前缀在跳体前都先写了 __result，故调用方拿到的永远是 9.25f 或 0f、不会退化成 default 值；前缀跳原体后同靶后缀照常执行，且后缀读到的就是该前缀写进 __result 的那个值（实测读到 77.25 而非 default(0f)），故 G3491 的后缀记进记忆表的永远是本 tick 内的正确值。两种先后都成立：G3469 先跑时 G3491 的前缀被截断、其后缀仍执行并把 G3469 算出的真值记进记忆表；G3491 先跑且记忆未命中时 G3469 照常算出真值并跳原体。G3469 声称消除的 newobj Predicate<Hediff> 分配在两种先后下都不再发生（原体要么被 G3469 跳掉、要么被 G3491 的记忆命中跳掉）。"),
            new CoexistExemption("R10,G6905", new string[] { "Verse.PawnCapacitiesHandler::Notify_CapacityLevelsDirty()" }, "共存依据面：R10 与 G6905 共享目标 Verse.PawnCapacitiesHandler::Notify_CapacityLevelsDirty()；R10 把 GetLevel / DirtyCache / AddDirect / AddHediff / RemoveHediff 列为 Watches（被观测失效依赖，不算补丁靶），其真补丁靶是 HediffSet::DirtyPainCache 与 get_HasPreventsDeath，均不挂 Notify_CapacityLevelsDirty；G6905 真补丁靶是 Notify_CapacityLevelsDirty(Prefix) 与 Hediff::Heal / Hediff_Injury::Heal。写集不相交：G6905 只写自有 ThreadStatic 语境与计数器、对宿主字段零写入（容量置脏由原方法执行，守卫只 return false 跳体），R10 只写自有共用态与计数器；顺序无碍，两者语境在不同调用点互不截断，G6905 跳体的那一次 R10 的 Watches 只是被观测对象、不因该次跳体产生错值。同靶共存按运行时门让渡：判定不命中就让原版照跑，不抢靶、不改第三方挂载点行为 ⇒ 可共存。"),
            new CoexistExemption("G6902,G6903", new string[] { "Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)" }, "共存依据面：G6902 与 G6903 同挂 Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)（三者 Targets() 均只返回这一条方法）；按三模块的共存声明：G6902 只改段 B、G6904 只改段 C/D、G6903 只改段 E/F 的 call GenHostility::HostileTo，改写区间由不被任何模块 redirect 的骨架指令界定、G6902 管辖段与 G6903 管辖段互不重叠；三模块的 [HarmonyPrefix]/[HarmonyPostfix] 皆 void 且都不 return false（谁也截断不了谁），各套 [ThreadStatic] 记忆表与 depth 分属各自的类静态字段、写集互不相交，helper 异常一律退回原版 GenHostility::HostileTo(a,b)（fail-safe），三个转译在打补丁期链式作用于同一份原始指令、顺序无关，Add 判定与共享静态 targets 引用契约逐位不变。同靶多模块按两两配对登记豁免（3 模块同靶需 3 对），本条登记 G6902 与 G6903 的两两豁免，装载器据 PairHas + 共享目标双命中放行后装模块 ⇒ 可共存。"),
            new CoexistExemption("G6902,G6904", new string[] { "Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)" }, "共存依据面：G6902 与 G6904 同挂 Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)（三者 Targets() 均只返回这一条方法）；按三模块的共存声明：G6902 只改段 B、G6904 只改段 C/D、G6903 只改段 E/F 的 call GenHostility::HostileTo，改写区间由不被任何模块 redirect 的骨架指令界定、G6902 管辖段与 G6904 管辖段互不重叠；三模块的 [HarmonyPrefix]/[HarmonyPostfix] 皆 void 且都不 return false（谁也截断不了谁），各套 [ThreadStatic] 记忆表与 depth 分属各自的类静态字段、写集互不相交，helper 异常一律退回原版 GenHostility::HostileTo(a,b)（fail-safe），三个转译在打补丁期链式作用于同一份原始指令、顺序无关，Add 判定与共享静态 targets 引用契约逐位不变。同靶多模块按两两配对登记豁免（3 模块同靶需 3 对），本条登记 G6902 与 G6904 的两两豁免，装载器据 PairHas + 共享目标双命中放行后装模块 ⇒ 可共存。"),
            new CoexistExemption("G6903,G6904", new string[] { "Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)" }, "共存依据面：G6903 与 G6904 同挂 Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)（三者 Targets() 均只返回这一条方法）；按三模块的共存声明：G6902 只改段 B、G6904 只改段 C/D、G6903 只改段 E/F 的 call GenHostility::HostileTo，改写区间由不被任何模块 redirect 的骨架指令界定、G6903 管辖段与 G6904 管辖段互不重叠；三模块的 [HarmonyPrefix]/[HarmonyPostfix] 皆 void 且都不 return false（谁也截断不了谁），各套 [ThreadStatic] 记忆表与 depth 分属各自的类静态字段、写集互不相交，helper 异常一律退回原版 GenHostility::HostileTo(a,b)（fail-safe），三个转译在打补丁期链式作用于同一份原始指令、顺序无关，Add 判定与共享静态 targets 引用契约逐位不变。同靶多模块按两两配对登记豁免（3 模块同靶需 3 对），本条登记 G6903 与 G6904 的两两豁免，装载器据 PairHas + 共享目标双命中放行后装模块 ⇒ 可共存。"),
            new CoexistExemption("G318,G05", new string[] { "Verse.RegionTraverser::BreadthFirstTraverse(Region,RegionEntryPredicate,RegionProcessor,Int32,RegionType)" }, "共存依据面（按源码核对的锚身份）：**G318 的补丁靶( Targets )是编译器闭包 <>c__DisplayClass20_0::<FindFixedIngredientCount>g__ThingListProcessor|0；G05 的补丁靶( Targets )是 JobGiver_SeekSafeTemperature::ClosestRegionWithinTemperatureRange ⇒ 两者 Targets 无交集、不构成同靶冲突**（运行时实测 G318↔G05 同靶共享 MethodBase = 0）。G05 源码里出现的 RegionTraverser::BreadthFirstTraverse 五参是它在 **Validate() 里做的签名核对（只读观察面）**，**不是**它的补丁靶；G318 的该方法也只是它的**观测锚( Watches )**。本条登记的是**共享下游宿主方法**这一层关系（G05 的补丁靶内部会走 BFS ⇒ 间接影响闭包被调用时的上下文）；在同靶豁免判据下本条**不触发**，保留作间接影响的登记。G05=负结果记忆/三振退避、G318=配料子清单索引化，语义不同可共存，不弃修。"),
            new CoexistExemption("G6993,G2527", new string[] { "RimWorld.StoreUtility::IsGoodStoreCell(IntVec3,Map,Thing,Pawn,Faction)" }, "共存依据面：G6993 与 G2527 同挂 StoreUtility::IsGoodStoreCell 五参签名；G2527=事实快照、G6993=CanReach 记忆化，语义不同可共存，不弃修。"),
            new CoexistExemption("G344,G6994", new string[] { "Verse.ReachabilityCache::ClearFor(Pawn)", "Verse.ReachabilityCache::ClearForHostile(Thing)" }, "共存依据面：G344 管宿主可达性缓存的定向失效口（ClearFor/ClearForHostile），G6994 的 district 级记忆须随该失效口作废；两者 Targets 不同 MethodBase、写集互不相交（G344 只改缓存条目维护，G6994 只写自有记忆表与计数器、对宿主只读），本条登记的是**失效联动面**的让渡依据：G344 失效时回调 G6994.ClearMemo()，语义不同可共存，不弃修。"),
            new CoexistExemption("G7000,G2516", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)", "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G7000 与 G2516 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 与 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)；G7000 的前缀只把共享空表槽换成私有 List<Thing>(4)，后缀只删自己的摘要表键；G2516 的前缀与后缀只推自己的内容纪元计数器，不碰格内物表与槽身份；两块写集互不相交，两种先后都成立，不弃修。"),
            new CoexistExemption("G7000,G2199", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G7000 与 G2199 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)；G2199 的前缀只改写格内物表（一次 IndexOf 加一次 RemoveAt）并跳原体，G7000 在该靶上只有后缀做自己摘要表的失效；两块写集互不相交，两种先后都成立，不弃修。"),
            new CoexistExemption("G7015,G2516", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)", "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G7015 与 G2516 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 与 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)；G7015 在这两个靶上只有后缀做自己代价摘要表的失效，G2516 只推自己的内容纪元计数器；两块写集互不相交，两种先后都成立，不弃修。"),
            new CoexistExemption("G7015,G2199", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G7015 与 G2199 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)；G7015 只删自己的代价摘要表键，G2199 只改格内物表；两块写集互不相交，两种先后都成立，不弃修。"),
            new CoexistExemption("G7015,G7000", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)", "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：同批新模块 G7015 与 G7000 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 与 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)；G7000 只写自己持有的槽值与自己的摘要表，G7015 只写自己的代价摘要表，两张表是不同对象；两块写集互不相交，两种先后都成立，不弃修。"),
            new CoexistExemption("G7003,G2211", new string[] { "Verse.VacuumComponent::SetDrawerDirty()" }, "共存依据面：G2211 前缀在非真空图跳体以避免全图 CellBoolDrawer 懒分配，G7003 只在自有缓存登记整层失效、不写宿主任何字段；写集不相交，且 G2211 跳体时 G7003 后缀照常执行，两种先后都成立，不弃修。"),
            new CoexistExemption("G2516,G7007", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)", "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G2516 在这两个靶上只有前缀与后缀各 bump 一次自有的内容纪元计数器（只写自有字段，不读格内物表、不改控制流）；G7007 在该靶上只往自维护的 per-cell 候选镜像追加一项（镜像与堆全在本模块自有表内，不改宿主 thingGrid 的 List<Thing>）；两块写集互不相交，两种先后都成立，不弃修。"),
            new CoexistExemption("G2199,G7007", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G2199 的合同自陈把宿主 Contains 加双线性扫描合并为一次 IndexOf 加 RemoveAt，它改写的是宿主注销路径本身；G7007 不改宿主路径，只维护自有镜像；写集互不相交，且宿主格内表的移除语义仍是保序移除（IndexOf 加 RemoveAt 与 List::Remove 顺序效果相同），G7007 依赖的注册序等于表序前提不受影响，不弃修。"),
            new CoexistExemption("G7000,G7007", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)", "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：对全量 Manifest 逐对求交读得 G7000 与 G7007 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 与 DeregisterInCell(Thing,IntVec3)，该对在豁免表中未登记 ⇒ 闸报未豁免 2；按复刻的 Gate 判据与安装序判后装的 G7007 降级 Block。判定依据（逐字核对两模块的实现）：G7000 在 RegisterInCell 前缀只把共享空表槽换成一张私有 List（写宿主 thingGrid 数组的元素），其两个后缀只失效自己的摘要表键；G7007 在这两个靶上只有前缀「确保本图镜像已建」与后缀「镜像追加 / 保序移除 / 候选惰性失效」，全部写集落在本模块自维护的 per-cell 镜像与候选堆内，不写宿主任何字段、不改宿主格内表。两块写集互不相交，两种安装先后都成立，不弃修。"),
            new CoexistExemption("G7015,G7007", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)", "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：全量逐对求交读得 G7015 与 G7007 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 与 DeregisterInCell(Thing,IntVec3)，该对在豁免表中未登记 ⇒ 闸报未豁免 2；安装序复刻判后装的 G7015 降级 Block。判定依据（逐字核对两模块的实现）：G7007 在这两个靶上只写本模块自维护的 per-cell 镜像与候选堆（后缀追加 / 保序移除 / 惰性失效），不写宿主任何字段；G7015 在这两个靶上只有两个后缀，各自只删除自己的代价摘要表键（自维护的 ConditionalWeakTable），不改宿主格内表、不改控制流。两块写集互不相交，两种安装先后都成立，不弃修。"),
            new CoexistExemption("G1483,G7006", new string[] { "Verse.GlowGrid::GlowGridUpdate_First()" }, "共存依据面：对全量 Manifest 逐对求交读得 G1483 与 G7006 同挂 Verse.GlowGrid::GlowGridUpdate_First()，该对在豁免表中未登记 ⇒ 闸报未豁免 1；按复刻的 Gate 判据与安装序判后装的 G7006 降级 Block。判定依据（逐字核对两模块的实现）：G1483 在该靶上只有 Postfix，只递增自有代际计数器 Gen（极端回绕时清空自有 Stamps 数组），不改 accumulatedGlow、不改引擎脏位图、不改任何宿主字段；G7006 在该靶上只有 Prefix，每帧把本模块自维护的待冲刷表交给宿主自己的 MapMeshDirty 标脏（宿主原方法与作业调度一字不改，GlowGridUpdate_First 的后续流程照常执行）。两块写集互不相交（前者只写自有计数与戳数组，后者只写自有待冲刷表并转调宿主标脏），两种安装先后都成立，不弃修。"),
            new CoexistExemption("G2516,G7016", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)" }, "共存依据面：G2516 与 G7016 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)；G2516 在该靶上是 void 前缀 RegisterInCellPrefix 加 void 后缀 RegisterInCellPostfix，两项都只把自有的 ConditionalWeakTable 键 Map 对应那张 EpochBox 的 Value 加一并累加 epochBumps，全程只读宿主 ThingGrid.map 字段、不读格内物表、不改控制流，void 前缀永不跳原体；G7016 在该靶上是 bool 前缀 Prefix_ThingGrid_RegisterInCell，只写自有的 inRegisterCall 与 warnedThing 两个标志以及 oobCells/suppressedCells/allowedOobCells 三个计数，不写宿主 thingGrid 数组的元素。两块写集互不相交：G2516 只动自有纪元盒的整数字段，G7016 只动自有标志与自有计数。G7016 的前缀返回 false 只发生在同一物件同一次 ThingGrid::Register 之内的第二个及以后的越界格，而 1.7 真程序集里 RegisterInCell 的越界分支按 IL 只做 Log.Warning 与 Thing::Destroy、并不执行 IL 的 List::Add，界内格一律返回 true 放行原体照常入表，故跳原体不会让宿主格内物表少一次写入；G2516 在该靶上的职责只由它自己的前缀与后缀完成，不依赖宿主原体已经执行。工程既有探针实测记录（Core.cs 豁免表 G2199,G2516 条）表明 bool 前缀返回 false 跳体时随后的 void 前缀与 void 后缀照常执行，而即便该 void 前缀被链上截断，少推一次纪元也只是一次多余的失效：越界格本就不改格内容，纪元不前进不会留下陈旧缓存。两种安装先后都成立：双方前缀同属 Priority.Normal，先后由注册序决定，而两种序下写集仍互不相交，谁也不依赖对方的前缀是否跳体。"),
            new CoexistExemption("G7000,G7016", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)" }, "共存依据面：G7000 与 G7016 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)；G7000 在该靶上是 bool 前缀 PrefixRegisterInCell 加 void 后缀 PostfixRegisterInCell，bool 前缀在每一条分支上都返回 true、从不跳原体，它的写入只有把宿主 thingGrid 数组该下标的共享空表 SharedEmpty 换成一张私有 List<Thing>(4) 并累加 slotPromotes，后缀只从自有的 ConditionalWeakTable 键 ThingGrid 对应那张 Dictionary<int,CellCache> 里删掉本格的摘要键；G7016 在该靶上是 bool 前缀 Prefix_ThingGrid_RegisterInCell，只写自有的 inRegisterCall 与 warnedThing 两个标志以及 oobCells/suppressedCells/allowedOobCells 三个计数，不写宿主 thingGrid 数组的元素。两块写集互不相交：G7000 动宿主 thingGrid 数组的元素与自有摘要表，G7016 动自有标志与自有计数，谁也不写对方的对象。G7016 返回 false 的那一次宿主原体不执行，但那一次的前提是越界格，而 G7000 的前缀在越界格上于触碰任何槽位之前就因 GenGrid.InBounds 为假而返回 true、不产生任何写入；界内格上 G7016 一律返回 true 放行原体，G7000 换出的私有 List<Thing>(4) 照常被原体的 List::Add 填入，即另一侧不依赖宿主原体已被执行。两种安装先后都成立：G7000 先装或 G7016 先装，双方前缀同属 Priority.Normal，两种序下 G7000 的槽替换恒在原体的 List::Add 之前完成，G7016 的越界抑制恒不改动格内物表。"),
            new CoexistExemption("G7003,G7009", new string[] { "Verse.DeepResourceGrid::SetAt(IntVec3,ThingDef,Int32)" }, "共存依据面：G7003 与 G7009 同挂 Verse.DeepResourceGrid::SetAt(IntVec3,ThingDef,Int32)；G7003 在该靶上是 void 前缀（因 __instance 是 DeepResourceGrid 而非 CellBoolDrawer，该前缀空转）与 void 后缀（只读 __args[0] 与宿主 drawer 字段，只写自有 DrawerState 的 Dirty/DirtyUnknown，不写任何宿主字段）；G7009 在该靶上是 void 后缀预热（只读 __args[1] 的 shortHash，只写自有 s_def/s_ready/s_defCount）外加一个类级 Transpiler——但其改写判据要求体内恰有 1 条 GetByShortHash 调用，SetAt 体内为 0 条，恒等放行、本靶 IL 不改。两侧写集完全不相交，且没有改写同一条宿主调用（G7003 一条 IL 都没碰）；本靶上双方都不返回 false，谁也截断不了谁，原体必执行，void 后缀链的先后只改变两条后缀的调用次序；G7009 预热异常被自身 catch 吞掉、不让宿主 SetAt 行为改变，两侧后缀互不喂数据，故两种安装先后都成立。"),
            new CoexistExemption("G7003,G7010", new string[] { "Verse.PollutionGrid::SetPolluted(IntVec3,Boolean,Boolean)" }, "共存依据面：G7003 与 G7010 同挂 Verse.PollutionGrid::SetPolluted(IntVec3,Boolean,Boolean)；G7003 在该靶上是 void 前缀（因 __instance 是 PollutionGrid 而非 CellBoolDrawer，该前缀空转）与 void 后缀（只读 __args[0] 与宿主 drawer 字段，只写自有 DrawerState 的 Dirty/DirtyUnknown，不写任何宿主字段）；G7010 在该靶上是类级 Transpiler，把体内 List<IntVec3>.Contains、List<IntVec3>.Add 与两处四参 MapDrawer.MapMeshDirty 换成本模块等价实现，属改写宿主执行体，不是只写自有结构。G7003 不改写任何宿主调用，与 G7010 改写的四处调用点没有同一条；两块写集互不相交（G7003 只写 ConditionalWeakTable 里的 DrawerState，G7010 只写自有镜像表并搬运宿主原本就要写的 List 与 Section.dirtyFlags，且完全不触碰 CellBoolDrawer）。两层时序正交：转译在打补丁期定型，G7003 的 void 后缀在运行期原体之后照常执行且从不返回 false，截断不了任何人，原体必执行，故两种安装先后都成立。"),
            new CoexistExemption("G7003,G7014", new string[] { "RimWorld.Building_GravEngine::UpdateSubstructureIfNeeded(Boolean)", "RimWorld.SubstructureGrid::MarkDirty()" }, "共存依据面：G7003 与 G7014 同挂 RimWorld.Building_GravEngine::UpdateSubstructureIfNeeded(Boolean) 与 RimWorld.SubstructureGrid::MarkDirty()；G7003 在这两个靶上只有 void 前缀（因 __instance 既非 CellBoolDrawer，该前缀空转）与 void 后缀（SubstructureGrid 走 ReportWhole 整层失效、Building_GravEngine 走 SubstructureGrid drawer 的 ReportWhole），只写自有 ConditionalWeakTable 里的 DrawerState.Cur/DirtyUnknown，宿主侧全为只读；G7014 在 MarkDirty 上是 bool 前缀：置宿主 Building_GravEngine.substructureDirty、调宿主 CellBoolDrawer.SetDirty 后返回 false 跳过宿主原体，在 UpdateSubstructureIfNeeded 上是 void 后缀、只写自有 SubState.UnionDirty。两块写集互不相交。G7014 跳原体不影响 G7003 的观测：Harmony 的 bool 前缀返回 false 只跳原体、后缀链照常执行，G7003 的 MarkDirty 后缀仍会跑并记录整层失效；且 G7014 跳体前自己调了 Drawer.SetDirty，与宿主同序，G7003 的兜底前缀照样触发、随即被 ReportWhole 清成整层失效，净效果与未打补丁逐字相同。UpdateSubstructureIfNeeded 上双方都是 void 后缀，谁也不跳体，谁也读写不到对方的状态，故两种安装先后都成立。"),
            new CoexistExemption("G7004,G7008", new string[] { "Verse.ThingGrid::Register(Thing)", "Verse.ThingGrid::Deregister(Thing,Boolean)" }, "共存依据面：G7004 与 G7008 同挂 Verse.ThingGrid::Register(Thing) 与 Verse.ThingGrid::Deregister(Thing,Boolean)。G7004 在 Register 上是单一 void 后缀（G7004.cs:222-223 装 PostRegister，方法体在 G7004.cs:404-413），在 Deregister 上是 void 前缀加 void 后缀（G7004.cs:224-226 装 PrefDeregister G7004.cs:395-402 与 PostDeregister G7004.cs:415-425）；G7008 在这两个靶上各只有一个 void 后缀（G7008.cs:263-264 与 G7008.cs:297-298）。写集：G7004 只写自维护的 ConditionalWeakTable<Map,MapState> 里的 Mineable 计数镜像（G7004.cs:123、137-138、487-488）与 ThreadStatic 标志 deregWasSpawned（G7004.cs:143）；G7008 只写自维护的 ConditionalWeakTable<Map,LinkAgg> 里的 CellThingCount 与 Bearers（G7008.cs:116-117、284-285、190、325-326），对宿主 map.thingGrid 只读不写（G7008.cs:320）。两块写集分属各自的弱表与各自的字段名，没有同一个字段被双方写，在这两个共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；双方后缀既不读也不写对方的字段，宿主格内表只被 G7008 只读，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7004,G7011", new string[] { "Verse.ThingGrid::Register(Thing)", "Verse.ThingGrid::Deregister(Thing,Boolean)" }, "共存依据面：G7004 与 G7011 同挂 Verse.ThingGrid::Register(Thing) 与 Verse.ThingGrid::Deregister(Thing,Boolean)。G7004 在 Register 上是单一 void 后缀（G7004.cs:222-223 装 PostRegister，方法体在 G7004.cs:404-413），在 Deregister 上是 void 前缀加 void 后缀（G7004.cs:224-226 装 PrefDeregister G7004.cs:395-402 与 PostDeregister G7004.cs:415-425）；G7011 在这两个靶上各只有一个 void 后缀（G7011.cs:299-302 与 G7011.cs:306-309），体内只调自己的 InvalidateMap。写集：G7004 只写 ConditionalWeakTable<Map,MapState> 里的 Mineable 计数镜像（G7004.cs:123、487-488）与 MapState.MineDesig（G7004.cs:124）、ThreadStatic 标志 deregWasSpawned（G7004.cs:143）；G7011 只写 ConditionalWeakTable<PollutionGrid,PollState> 里的 Valid 失效位与 Cells/Count（G7011.cs:116-124、328），不读格内物表。两块写集的宿主键不同（Map 与 PollutionGrid）、字段名不同、容器类型不同，没有同一个字段被双方写，在这两个共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；G7004 的镜像更新只依赖它自己前缀的采样，G7011 的失效只写自己的 Valid 位，双方后缀互不读写对方的字段，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7004,G7013", new string[] { "Verse.ThingGrid::Register(Thing)", "Verse.ThingGrid::Deregister(Thing,Boolean)" }, "共存依据面：G7004 与 G7013 同挂 Verse.ThingGrid::Register(Thing) 与 Verse.ThingGrid::Deregister(Thing,Boolean)。G7004 在 Register 上是单一 void 后缀（G7004.cs:222-223 装 PostRegister，方法体在 G7004.cs:404-413），在 Deregister 上是 void 前缀加 void 后缀（G7004.cs:224-226 装 PrefDeregister G7004.cs:395-402 与 PostDeregister G7004.cs:415-425）；G7013 在这两个靶上各只有一个 void 后缀（G7013.cs:243-246 与 G7013.cs:250-253），体内只调自己的 InvalidateMap。写集：G7004 只写 ConditionalWeakTable<Map,MapState> 里的 Mineable 计数镜像（G7004.cs:123、487-488）与 MapState.MineDesig（G7004.cs:124）、ThreadStatic 标志 deregWasSpawned（G7004.cs:143）；G7013 只写 ConditionalWeakTable<FertilityGrid,FertilityState> 里的 Gen 代际戳（G7013.cs:113、116、120-121、272-273），失效时不清 Cache。两块写集的宿主键不同（Map 与 FertilityGrid）、字段名不同，没有同一个字段被双方写，在这两个共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；双方后缀互不读写对方的字段，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7004,G7016", new string[] { "Verse.ThingGrid::Register(Thing)" }, "共存依据面：G7004 与 G7016 同挂 Verse.ThingGrid::Register(Thing)。G7004 在该靶上是单一 void 后缀（G7004.cs:222-223 装 PostRegister，方法体在 G7004.cs:404-413）；G7016 在该靶上是 void 前缀加 void 后缀（G7016.cs:169-177 装 Prefix_ThingGrid_Register、G7016.cs:187-194 装 Postfix_ThingGrid_Register）。写集：G7004 只写自维护的 ConditionalWeakTable<Map,MapState> 里的 Mineable 计数镜像（G7004.cs:123、137-138、487-488）；G7016 只写自己的两个类静态字段 inRegisterCall 与 warnedThing（G7016.cs:130-131，写在 G7016.cs:175-176 与 G7016.cs:193-194、221）。两块写集分属弱表与类静态字段，没有同一个字段被双方写，在该共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；G7004 的镜像写入不读 G7016 的标志，G7016 的标志复位不读 G7004 的字典，且 G7016 唯一的跳体前缀挂在 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 上（G7016.cs:204-205）、不在本条共享靶内，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7007,G7016", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)" }, "共存依据面：G7007 与 G7016 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)；G7007 在该靶上是 void 前缀 Prefix_RegisterInCell 加 void 后缀 Postfix_RegisterInCell，void 前缀只保证本图镜像已建（读宿主 thingGrid 数组做一次性全量拷贝），void 后缀只往自有的 per-cell 候选镜像追加一项（自维护的 Bucket.Mirror 与 Bucket.Heap 与 Bucket.Live），宿主 thingGrid 数组只读不写，后缀自带 GenGrid.InBounds 守卫、越界格一律不镜像；G7016 在该靶上是 bool 前缀 Prefix_ThingGrid_RegisterInCell，只写自有的 inRegisterCall 与 warnedThing 两个标志以及 oobCells/suppressedCells/allowedOobCells 三个计数，不写宿主 thingGrid 数组的元素。两块写集互不相交：G7007 的写集全部落在自维护的 CoverState 与 Bucket 与 Cand 内，G7016 的写集全部落在自有标志与自有计数内。G7016 返回 false 的那一次宿主原体不执行，而那一次必然是越界格：G7007 的 void 前缀与 void 后缀照常执行，后缀在越界格上被自己的 GenGrid.InBounds 守卫挡下、不做镜像追加，与宿主越界分支本来就不入表的事实一致，G7007 的镜像既不会多记也不会漏记；界内格上 G7016 一律返回 true 放行原体，G7007 的后缀与原体的 List::Add 同序追加，即另一侧不依赖宿主原体已被执行。两种安装先后都成立：双方前缀同属 Priority.Normal，先后由注册序决定，而两种序下镜像的保序追加与越界抑制都不互相干扰。"),
            new CoexistExemption("G7008,G7011", new string[] { "Verse.ThingGrid::Register(Thing)", "Verse.ThingGrid::Deregister(Thing,Boolean)" }, "共存依据面：G7008 与 G7011 同挂 Verse.ThingGrid::Register(Thing) 与 Verse.ThingGrid::Deregister(Thing,Boolean)。G7008 在这两个靶上各只有一个 void 后缀（G7008.cs:263-264 与 G7008.cs:297-298）；G7011 在这两个靶上各只有一个 void 后缀（G7011.cs:299-302 与 G7011.cs:306-309）。写集：G7008 只写自维护的 ConditionalWeakTable<Map,LinkAgg> 里的 CellThingCount 与 Bearers（G7008.cs:116-117、284-285、190、325-326），对宿主 map.thingGrid 只读不写（G7008.cs:320）；G7011 只写 ConditionalWeakTable<PollutionGrid,PollState> 里的 Valid 失效位与 Cells/Count（G7011.cs:116-124、328），不读格内物表。两块写集的宿主键不同（Map 与 PollutionGrid）、字段名不同，没有同一个字段被双方写，在这两个共享靶上双方都不写宿主字段。void 后缀永不截断，两侧都必定执行；G7008 的注销后缀读到的宿主格内表读数由宿主原体在后缀之前产生、与 G7011 的失效位无关，G7011 的后缀只写自己的 Valid 位，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7008,G7013", new string[] { "Verse.ThingGrid::Register(Thing)", "Verse.ThingGrid::Deregister(Thing,Boolean)" }, "共存依据面：G7008 与 G7013 同挂 Verse.ThingGrid::Register(Thing) 与 Verse.ThingGrid::Deregister(Thing,Boolean)。G7008 在这两个靶上各只有一个 void 后缀（G7008.cs:263-264 与 G7008.cs:297-298）；G7013 在这两个靶上各只有一个 void 后缀（G7013.cs:243-246 与 G7013.cs:250-253）。写集：G7008 只写自维护的 ConditionalWeakTable<Map,LinkAgg> 里的 CellThingCount 与 Bearers（G7008.cs:116-117、284-285、190、325-326），对宿主 map.thingGrid 只读不写（G7008.cs:320）；G7013 只写 ConditionalWeakTable<FertilityGrid,FertilityState> 里的 Gen 代际戳（G7013.cs:113、116、120-121、272-273）。两块写集的宿主键不同（Map 与 FertilityGrid）、字段名不同，没有同一个字段被双方写，在这两个共享靶上双方都不写宿主字段。void 后缀永不截断，两侧都必定执行；G7008 的注销后缀读到的宿主格内表读数由宿主原体在后缀之前产生、与 G7013 的代际戳无关，G7013 的后缀只写自己的 Gen，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7008,G7016", new string[] { "Verse.ThingGrid::Register(Thing)" }, "共存依据面：G7008 与 G7016 同挂 Verse.ThingGrid::Register(Thing)。G7008 在该靶上只有一个 void 后缀（G7008.cs:263-264 的 Postfix_ThingGrid_Register），对宿主 map.thingGrid 只读不写；G7016 在该靶上是 void 前缀加 void 后缀（G7016.cs:169-177 与 G7016.cs:187-194）。写集：G7008 只写自维护的 ConditionalWeakTable<Map,LinkAgg> 里的 CellThingCount 与 Bearers（G7008.cs:116-117、121-122、284-285、190）；G7016 只写自己的两个类静态字段 inRegisterCall 与 warnedThing（G7016.cs:130-131，写在 G7016.cs:175-176 与 G7016.cs:193-194、221）。两块写集分属弱表与类静态字段，没有同一个字段被双方写，在该共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；双方后缀互不读写对方的字段，且 G7016 唯一的跳体前缀挂在 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 上（G7016.cs:204-205）、不在本条共享靶内，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7011,G7013", new string[] { "Verse.MapEvents::Notify_TerrainChanged(IntVec3)", "Verse.ThingGrid::Register(Thing)", "Verse.ThingGrid::Deregister(Thing,Boolean)" }, "共存依据面：G7011 与 G7013 同挂 Verse.MapEvents::Notify_TerrainChanged(IntVec3)，另同挂 Verse.ThingGrid::Register(Thing) 与 Verse.ThingGrid::Deregister(Thing,Boolean)，该对共 3 个共享靶；G7011 在这三个靶上只有 void 后缀，Notify_TerrainChanged 里调 InvalidateMap 把自有 PollState.Valid 置假（ConditionalWeakTable<PollutionGrid,PollState>），宿主侧只读 MapEvents.map 与 map.pollutionGrid；G7013 同样只有 void 后缀，只推进自有 FertilityState.Gen（ConditionalWeakTable<FertilityGrid,FertilityState>），宿主侧只读 map.fertilityGrid。两侧写集零重叠（CWT 的键类型与被写字段都不同），都不写宿主字段、不改控制流。三个共享靶上双方都没有前缀、尤其没有 bool 前缀，谁也截断不了谁，原体必执行；后缀链的先后只改变两条 void 后缀的调用次序，而 G7011 根本不读 fertilityGrid、G7013 根本不读 pollutionGrid，互不读写对方状态，两种安装先后下各自的失效标记都照常推进、缓存失效效果逐字相同。"),
            new CoexistExemption("G7011,G7016", new string[] { "Verse.ThingGrid::Register(Thing)" }, "共存依据面：G7011 与 G7016 同挂 Verse.ThingGrid::Register(Thing)。G7011 在该靶上只有一个 void 后缀（G7011.cs:299-302 的 Postfix_ThingGrid_Register），体内只调自己的 InvalidateMap；G7016 在该靶上是 void 前缀加 void 后缀（G7016.cs:169-177 与 G7016.cs:187-194）。写集：G7011 只写 ConditionalWeakTable<PollutionGrid,PollState> 里的 Valid 失效位（G7011.cs:116-124、328），不读格内物表；G7016 只写自己的两个类静态字段 inRegisterCall 与 warnedThing（G7016.cs:130-131，写在 G7016.cs:175-176 与 G7016.cs:193-194、221）。两块写集分属弱表与类静态字段，没有同一个字段被双方写，在该共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；G7011 的失效只写自己的 Valid 位、不读 G7016 的标志，G7016 的标志复位只写自己两个字段、不读污染网格，且 G7016 唯一的跳体前缀挂在 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 上（G7016.cs:204-205）、不在本条共享靶内，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7013,G7016", new string[] { "Verse.ThingGrid::Register(Thing)" }, "共存依据面：G7013 与 G7016 同挂 Verse.ThingGrid::Register(Thing)。G7013 在该靶上只有一个 void 后缀（G7013.cs:243-246 的 Postfix_ThingGrid_Register），体内只调自己的 InvalidateMap；G7016 在该靶上是 void 前缀加 void 后缀（G7016.cs:169-177 与 G7016.cs:187-194）。写集：G7013 只写 ConditionalWeakTable<FertilityGrid,FertilityState> 里的 Gen 代际戳（G7013.cs:113、116、120-121、272-273）；G7016 只写自己的两个类静态字段 inRegisterCall 与 warnedThing（G7016.cs:130-131，写在 G7016.cs:175-176 与 G7016.cs:193-194、221）。两块写集分属弱表与类静态字段，没有同一个字段被双方写，在该共享靶上双方都不写宿主字段。void 前缀永不跳原体、void 后缀永不截断，两侧都必定执行；G7013 的失效只写自己的 Gen、不读 G7016 的标志，G7016 的标志复位只写自己两个字段、不读肥力网格，且 G7016 唯一的跳体前缀挂在 Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 上（G7016.cs:204-205）、不在本条共享靶内，故正序与逆序两种安装先后都成立。"),
            new CoexistExemption("G7015,G7016", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)" }, "共存依据面：G7015 与 G7016 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)；G7015 在该靶上只有一个 void 后缀 PostfixRegisterInCell，只从自有的 ConditionalWeakTable 键 Map 对应那张 Dictionary<int,CellSummary> 里删掉本格的代价摘要键，它在该靶上没有任何前缀、因此从不跳原体也不截断他人；G7016 在该靶上是 bool 前缀 Prefix_ThingGrid_RegisterInCell，只写自有的 inRegisterCall 与 warnedThing 两个标志以及 oobCells/suppressedCells/allowedOobCells 三个计数，不写宿主 thingGrid 数组的元素。两块写集互不相交：G7015 只删自己那张按格下标索引的代价摘要表，G7016 只动自有标志与自有计数，双方都不写宿主格内物表。G7016 返回 false 的那一次宿主原体不执行，而那一次必然是越界格、宿主越界分支按 IL 并不改动格内物表，G7015 的摘要仍与当前格内容相符、不会变成陈旧值；G7015 的 void 后缀照常执行，至多把一个由 CellToIndex 纯算术映射得到的格下标从自己的摘要表里删掉，多删只让相邻格重算一次、不产生错值，即另一侧不依赖宿主原体已被执行。两种安装先后都成立：G7015 在该靶上没有前缀、谁也截断不了谁，G7016 的越界抑制与 G7015 的摘要失效互不依赖先后。"),
            new CoexistExemption("G1483,G7027", new string[] { "Verse.TerrainGrid::SetTerrain(IntVec3,TerrainDef)" }, "共存依据面：G1483 与 G7027 同挂 Verse.TerrainGrid::SetTerrain(IntVec3,TerrainDef)，该对在豁免表中未登记 ⇒ 冲突闸报未豁免 1、安装序闸判后装者 G7027 降级 Block。写集不相交故可共存：G1483 在该靶上是前缀（代际戳递增），只写自有的 internal static int[] Stamps / Color32[] Vals / 代际计数 Gen，对宿主 Verse.TerrainGrid 只读；G7027 在该靶上是后缀（把该格真空标记回退为未知），只写自建的 per-map byte[Area] 标记数组，对宿主 Verse.TerrainGrid 只读。两块写集互不相交（不同数组、不同类型、互不引用）。语义不冲突：G1483 的代际戳用于 VisualGlowAt 的逐格求值去重，G7027 的标记用于 exposesToVacuum 判定缓存；两者读的都是同一张宿主地形网格但写的分别是自有的两张表，互不覆盖。两种安装先后都成立：G1483 的前缀不跳原体也不截断他人（只做代际递增后放行），G7027 的后缀只在原体执行后标记该格，不依赖宿主原体是否被对方跳过；若任一方缺席，另一方照常工作（G1483 缺席不影响 G7027 的缓存正确性，G7027 缺席不影响 G1483 的去重）。"),
            new CoexistExemption("G7006,G7027", new string[] { "Verse.GlowGrid::GetAccumulatedGlowAt(Int32,Boolean)" }, "共存依据面：G7006 与 G7027 同挂 Verse.GlowGrid 族面（G7006 的 11 个靶含 DirtyCell / RegisterGlower / DeregisterGlower / RegisterTerrain / DeregisterTerrain / DirtyLightsAround / RegisterCustomGlower / DeregisterCustomGlower / LightBlockerAdded / LightBlockerRemoved / GlowGridUpdate_First；G7027 的 15 个靶含 GlowGrid::GetAccumulatedGlowAt(Int32,Boolean) 与 TerrainGrid 的 14 个写入口），交点恰 1 即 GetAccumulatedGlowAt(Int32,Boolean)（G7027 的 15 个靶与 G7006 的 11 个靶以 GetAccumulatedGlowAt 为唯一交点；本条按同属 GlowGrid 族的相邻读/写面、语义不冲突、写集不相交、两种安装先后都成立登记）。写集不相交故可共存：G7006 只写 GlowGrid 自身的脏位 / 灯表 / 累加辉光数组与 GlowGridUpdate 首帧标记；G7027 只写自建的 per-map byte[Area] 真空标记数组，Verse.Map::terrainGrid 与 Verse.GlowGrid 全部字段一律不写。两种安装先后都成立：G7027 的转译锚点为 ldarg.0 / ldfld map / ldfld terrainGrid / ldarg.1 / callvirt TerrainAt / ldfld exposesToVacuum 六条，体内恰有 1 处 ldfld exposesToVacuum；锚点若被任何一方改写即形状不符 ⇒ 改写不发生、宿主原体逐字保留（且 Validate 的 codeSize=84 / CountCall(TerrainAt)==1 / CountField(exposesToVacuum)==1 三条断言会在装订期直接 Block 本模块，不装即原版原样）。"),
            new CoexistExemption("G812,R233S1", new string[] { "RimWorld.GameConditionManager::ElectricityDisabled(Map)", "Verse.MapEvents::Notify_GameConditionAdded(GameCondition)", "RimWorld.GameConditionManager::ExposeData()" }, "共存依据面：本条对应 G812 与 R233S1，两者同记忆 GameConditionManager::ElectricityDisabled(Map) 这一路读面，并以同一条事件链的下游广播 Verse.MapEvents::Notify_GameConditionAdded(GameCondition) 与 GameConditionManager::ExposeData() 作失效钩；两者的失效事件集合相同 ⇒ 记忆值逐点一致，前缀短路次序不影响结果（谁先短路谁给值，给的是同一个值）。"),
            new CoexistExemption("G6909,R233S1", new string[] { "RimWorld.StunHandler::StunHandlerTick()" }, "共存依据面：本条对应 G6909 与 R233S1，两者同挂 RimWorld.StunHandler::StunHandlerTick()；G6909 是必装模块，其 Targets() 经 AccessTools.Method(typeof(StunHandler), \"StunHandlerTick\", Type.EmptyTypes) 返回该单元素数组，本模块的 stunTickTargets 在 Install() 里对同一方法逐个打 postfix；两者的写集互不相交（各自只推自己的眩晕代数计数器），同靶共存按运行时门让渡 ⇒ 可共存。"),
            new CoexistExemption("G942,G7030", new string[] { "RimWorld.Fire::DoComplexCalcs()" }, "共存依据面：G7030 与 G942 同挂 RimWorld.Fire::DoComplexCalcs()（G942 模块 的 Target() 返回它并用 transpiler 挂它；本模块用它做结算窗口开关）。写集不相交：G942 只改方法体内部对 FireUtility::TerrainFlammableNow / TerrainFlammability 的重复求值（transpiler 改 call 目标，不写宿主字段），本模块只在方法体外层挂 prefix/postfix 开关一个自有窗口标志；两者都不改 DoComplexCalcs 的返回值（void）、不改其控制流骨架。顺序无碍：本模块的窗口 flag 在 G942 改写后的方法体上仍然边界正确（prefix 在方法体首指令前、postfix 在 ret 后），G942 的锚点是固定偏移逐字节核对，不受本模块 prefix 影响。"),
            new CoexistExemption("G2462,G7030", new string[] { "RimWorld.StatExtension::GetStatValue(Thing,StatDef,Boolean,Int32)" }, "共存依据面：G7030 与 G2462 同挂 RimWorld.StatExtension::GetStatValue(Thing,StatDef,Boolean,Int32)（G2462 模块有两处前缀，参数表为 Thing/StatDef/bool/int；本模块 prefix/postfix 同签名）。写集不相交：G2462 只在「正在做房间统计重算」的 depth>0 窗口内接管，且只认 RoomStatWorker 走完整后处理的档；本模块只在 Fire::DoComplexCalcs 一轮窗口内接管，且只认 stat=StatDefOf.Flammability。两者窗口互不相交（火焰结算不在房间统计重算的调用栈里），各自的记忆表与计数为各自类的静态字段。实测同一入参下只有一方前缀会写 __result 并 return false：本模块只在 windowOpen 且 stat==StatDefOf.Flammability 时命中，G2462 只在 depth>0 时命中，都不在对方集合内的调用两者都放行。另：本模块与 G2462 的形参名逐字一致（thing/stat/applyPostProcess/cacheStaleAfterTicks），与同一签名一致。"),
            new CoexistExemption("G2320,G8660", new string[] { "Verse.GizmoGridDrawer::DrawGizmoGrid(IEnumerable`1,Single,Gizmo&,Func`2,Func`2,Func`2,Boolean)" }, "共存依据面：G2320 与 G8660 同挂 Verse.GizmoGridDrawer::DrawGizmoGrid；G2320 是运行期前缀与后缀，只开闭一次绘制调用的 Command_Toggle.isActive 记忆作用域，不改写 IL；G8660 是打补丁期转译器，只把四处 List.GetItem/GetCount 的 callvirt 换成同宽 call，自有替身不读写 G2320 的作用域状态。两层时序正交，G8660 保持指令条数和分支标签不变，G2320 的四个 isActive 锚点不变；正序和逆序真挂载均无异常，写集互不相交。"),
            new CoexistExemption("G7301,G7012", new string[] { "Verse.RoomTempTracker::WallEqualizationTempChangePerInterval()" }, "共存依据面：G7301 与 G7012 同挂 Verse.RoomTempTracker::WallEqualizationTempChangePerInterval()（G7012.cs:157 的 Targets() 显式 list.Add(mWallEqualization)，:273-274 有 [HarmonyPatch(typeof(RoomTempTracker), \"WallEqualizationTempChangePerInterval\")]；本模块 G7301 以 transpiler 挂同一方法）。写集不相交：G7012 只在 RoofChanged/RegenerateEqualizationData 等路径上做读前惰性重算（改的是它自己的覆盖字段），G7301 只把该方法的循环内三处不变量调用 redirect 到逐刻记忆化 helper，不改宿主字段、不改返回值。顺序无碍：G7301 的转译发生在打补丁期、G7012 的前缀/后缀发生在运行期，两层时序正交；且 G7301 命中锚点才改写，锚点漂移即整段 NOP 放行。"),
            
            new CoexistExemption("G10,N1", new string[] { "Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)" }, "共存依据面：G10 与 N1 同挂 Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)；G10 消洗牌插入 O(n²) 段，N1 消排序去重段（1.6 版）——同靶不同段互补共存，共装允许。"),
            new CoexistExemption("G10,N16", new string[] { "Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)" }, "共存依据面：G10 与 N16 同挂同靶；N16 为 emergency+normal 双 WorkGiver 扫描去重静默测量器（不同段）——互补共存，共装允许。"),
            new CoexistExemption("G10,G3491", new string[] { "Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)" }, "共存依据面：G10 与 G3491 同挂同靶；G3491 承载自包含本体段（不同段）——互补共存，共装允许。"),
            
            new CoexistExemption("G8740,G1213", new string[] { "Verse.MeshPool::GetMeshSetForSize(Vector2)" }, "共存依据面：G8740（消除：TryGetValue 单查改写）与 G1213（观测伴生 NOP 仪表）同挂 Verse.MeshPool::GetMeshSetForSize(Vector2)——观测 NOP 与消除 prefix 同靶共存无害（G1213 自述只观测不消除），共装允许。"),
            new CoexistExemption("G253,G274", new string[] { "Verse.PathFinderMapData::GatherData(IEnumerable`1)" }, "共存依据面：G253 与 G274 同挂 Verse.PathFinderMapData::GatherData——G253 修 cellRectDeltas 无界累积段、G274 修 AreaSource InnerGrid 段（不同段互补），r15 双挂装载共存实测成功，共装允许。"),            
            new CoexistExemption("G8042,G8055", new string[] { "Verse.TimeSlower::SignalForceNormalSpeedShort()" }, "共存依据面：G8042 与 G8055 同挂 Verse.TimeSlower::SignalForceNormalSpeedShort()；G8042 是 Guard 前缀+重复 Signal 收敛转译器，G8055 是 Guard 前缀+QuestPart/Rand 面转译器； 双序挂载实测两序均挂载成功且计数故障=0，共装允许。"),
            new CoexistExemption("G8006,G8072", new string[] { "Verse.TickManager::DoSingleTick()" }, "共存依据面：G8006 与 G8072 同挂 Verse.TickManager::DoSingleTick()；G8006 在该靶是只读栈态观测前缀（实质改写在 GameEndTick），G8072 是 DoSingleTick 转译器改写； 双序挂载实测两序均成功且计数故障=0，共装允许。"),
            new CoexistExemption("G2179,G8086", new string[] { "Verse.RegionGrid::RoomRemoved(Room)" }, "共存依据面：G2179 与 G8086 同挂 Verse.RegionGrid::RoomRemoved(Room)；G2179 是 roomLookup 补删观察后缀，G8086 是 Guard 前缀+死写入删除转译器； 双序挂载实测两序均成功且计数故障=0，共装允许。"),
            new CoexistExemption("G1919,G8092", new string[] { "Verse.AI.MentalBreaker::RandomFinalStraw()" }, "共存依据面：G1919 与 G8092 同挂 Verse.AI.MentalBreaker::RandomFinalStraw()；G1919 是求值收敛前缀（ref __result），G8092 是 Guard 前缀+转译器； 双序挂载实测两序均成功且计数故障=0，共装允许。"),
            new CoexistExemption("G8124,G8096", new string[] { "Verse.Sound.SampleOneShotManager::SampleOneShotManagerUpdate()" }, "共存依据面：G8124 与 G8096 同挂 Verse.Sound.SampleOneShotManager::SampleOneShotManagerUpdate()；两者均为 Guard 前缀+转译器（Paused 外提/压缩调用），转译器链式输入下各自 fail-closed； 双序挂载实测两序均成功且计数故障=0，共装允许。"),
            new CoexistExemption("G462,G9880", new string[] { "Verse.ThingWithComps::InitializeComps()" }, "共存依据面：G462 与 G9880 同挂 Verse.ThingWithComps::InitializeComps()；G462 在 1.7 宿主上该 LINQ 链已不存在而故意零改写（其诊断文本自证），G9880 是 Activator 缓存转译器，实质无改写交错； 双序挂载实测两序均成功且计数故障=0，共装允许。"),
            // 同靶豁免登记
            new CoexistExemption("G8050,G8012", new string[] { "RimWorld.DangerWatcher::CalculateDangerRating()", "Verse.TickManager::NothingHappeningInGame()" }, "共存依据面：G8050 与 G8012 同挂 RimWorld.DangerWatcher::CalculateDangerRating() 与 Verse.TickManager::NothingHappeningInGame()；G8050 的 Install 只给 CalculateDangerRating 挂 Guard+Transpiler（其 Transpiler 首行 original!=mCalc 即 NOP），对 NothingHappeningInGame 只在 Targets() 里作覆盖声明、从不挂任何补丁；G8050 是打补丁期 [HarmonyTranspiler]（把三列表的 LINQ Where/Sum/Count 改写为结构键复用）加只读 void 前缀 Guard（只记故障计数、不写宿主状态），G8012 是运行期前缀 CalcPrefix（同结构记忆命中时写 __result 并 return false 跳原体，未命中/异常一律 return true）加后缀 CalcPostfix。两层时序正交：G8012 的跳体只让 G8050 的转译体当次不执行，不破坏其改写；G8050 的 Guard 被截断只少记一次故障计数。写集互不相交，两种先后都成立，共装允许。"),
            new CoexistExemption("N3,G3491", new string[] { "RimWorld.FoodUtility::ShouldBeFedBySomeone(Pawn)" }, "共存依据面：N3 与 G3491 同挂 RimWorld.FoodUtility::ShouldBeFedBySomeone(Pawn)；两者都把该纯函数的上一次结果按输入派生键记忆化，命中时写 __result 并 return false，后缀只在原体真的跑完时把 __result 记进各自记忆表（N3.ShouldBeFedPostfix 与 G3491.Postfix 均不依赖 __state）。写集互不相交（各自只写自有记忆表与计数）。谁先命中谁给值，两者给的是同一纯函数的同一真值；被截断的一方后缀照常把真值记进自己的表，不漏记、不错记。两种先后都成立，共装允许。"),
            new CoexistExemption("N3,G3491", new string[] { "RimWorld.RestUtility::CanFallAsleep(Pawn)" }, "共存依据面：N3 与 G3491 同挂 RimWorld.RestUtility::CanFallAsleep(Pawn)；两者都把该纯函数的上一次结果按输入派生键记忆化，命中时写 __result 并 return false，后缀只在原体真的跑完时把 __result 记进各自记忆表（N3.ShouldBeFedPostfix 同族的后缀与 G3491.Postfix 均不依赖 __state）。写集互不相交（各自只写自有记忆表与计数）。谁先命中谁给值，两者给的是同一纯函数的同一真值；被截断的一方后缀照常把真值记进自己的表，不漏记、不错记。两种先后都成立，共装允许。"),
            // T19 阶段3B A1 落盘（TB-574/575/576/580/589）+ R1 补落（TB-581..587）：宿主带参签名经 ilspycmd 对 Assembly-CSharp.dll 独立复核为真，
            // 两侧源码直读确认真挂载、无跳体互截且不涉已移除 R07/R27 者登记；TB-577/579/588 仍留置待补证（可跳体 Prefix 正交依据未备）、TB-578 伪同靶禁加（G90 对 Pawn.Tick 仅 Watches）——逐对理由见 receipts\P3B_core_receipt.md 与 receipts\REPAIR_R1_receipt.md。
            new CoexistExemption("G9009,G9010", new string[] { "Verse.GlobalTextureAtlasManager::BakeStaticAtlases()" }, "共存依据面：G9009 与 G9010 同挂 Verse.GlobalTextureAtlasManager::BakeStaticAtlases()（宿主签名经 ilspycmd 对 Assembly-CSharp.dll 实测 public static void BakeStaticAtlases()，TB-574）；G9009 在该靶上为 Transpiler（打补丁期改写图集构建指令流），G9010 在该靶上为常驻 Postfix（原体后推进图集纪元），二者分属打补丁期与运行期、时序层正交；Postfix 只在原体执行后运行，不写返回值也不跳体，Transpiler 的改写发生在挂载期、运行期不与 Postfix 互截。写集不相交，两种安装先后都成立。"),
            new CoexistExemption("G1870,R18", new string[] { "Verse.LoadedModManager::ParseAndProcessXML(XmlDocument,Dictionary`2,Boolean)" }, "共存依据面：G1870 与 R18 同挂 Verse.LoadedModManager::ParseAndProcessXML(XmlDocument,Dictionary<XmlNode,LoadableXmlAsset>,Boolean)（宿主签名经 ilspycmd 实测 public static void ParseAndProcessXML(XmlDocument, Dictionary<XmlNode, LoadableXmlAsset>, bool)，TB-575）；G1870 在该靶上为 Transpiler（只删除主链一条 FirstOrDefault 死调用的指令三元组），R18 在该靶上为运行期挂载（Targets() 含该方法、Prefix 参与 XML 解析），Transpiler 与运行期阶段正交：转译在打补丁期定型，运行期钩子互不改写宿主控制流主干。写集不相交，两种安装先后都成立。"),
            new CoexistExemption("G262,R08", new string[] { "Verse.PathFinder::PathFinderTick()" }, "共存依据面：G262 与 R08 同挂 Verse.PathFinder::PathFinderTick()（宿主签名经 ilspycmd 实测 public void PathFinderTick()，TB-576）；G262 在该靶上为 Prefix 开记忆窗口加 Finalizer 关窗口（只写自有记忆表与窗口标志、不写 __result），R08 在该靶上仅 void Postfix 做寻路请求预算计量（不写 __result、不跳原体）。双方同靶钩子均为非互截形态：G262 的窗口只活在本次 Tick 体内、原体照常执行，R08 的 Postfix 在原体后运行。写集不相交，两种安装先后都成立。"),
            new CoexistExemption("G20,N6", new string[] { "Verse.AI.ReservationManager::CanReserve(Pawn,LocalTargetInfo,Int32,Int32,ReservationLayerDef,Boolean)" }, "共存依据面：G20 与 N6 同挂 Verse.AI.ReservationManager::CanReserve(Pawn,LocalTargetInfo,Int32,Int32,ReservationLayerDef,Boolean)（宿主签名经 ilspycmd 实测六参 public bool CanReserve(Pawn, LocalTargetInfo, int, int, ReservationLayerDef, bool)，TB-580）；G20 在该靶上为 Transpiler（只把 IsAlreadyReserved 重复调用改走自有索引），N6 在该靶上为 void Prefix 开单次调用帧加 Finalizer 关帧（只维护自有帧缓存、从不代原方法决定返回值）。Transpiler 与运行期阶段正交，N6 不跳体、不写 __result，G20 的改写只在打补丁期生效。写集不相交，两种安装先后都成立。"),
            new CoexistExemption("G10,N3", new string[] { "Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)" }, "共存依据面：G10 与 N3 同挂 Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn,JobIssueParams)（宿主签名经 ilspycmd 实测 public override ThinkResult TryIssueJobPackage(Pawn, JobIssueParams)，TB-589）；G10 在该靶上为 Transpiler（只替换开头随机插入洗牌段、其余指令逐字保留），N3 在该靶上为 Prefix/Postfix/Finalizer 轮次窗口钩子（Prefix 不写 __result、只开本次排序轮次的自有缓存窗口）。Transpiler 与运行期阶段正交：转译在打补丁期定型只改开头一段，运行期窗口钩子不跳体、不改返回值，两侧写集分属各自自有结构。两种安装先后都成立。"),
            new CoexistExemption("G2516,G3586", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G2516 与 G3586 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 对 Assembly-CSharp.dll 实测 private void DeregisterInCell(Thing, IntVec3)，TB-581）；G2516 在该靶上为 void 前缀+void 后缀（只 bump 自有内容纪元计数、不跳原体、不写返回值），G3586 在该靶上为 void 后缀（只整表作废自有缓存、不跳原体）。两侧均非跳体、写集分属各自自有字段，全部 void 钩子在原体注销后照常运行，两种安装先后都成立。"),
            new CoexistExemption("G2516,M01", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G2516 与 M01 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 实测 private void DeregisterInCell(Thing, IntVec3)，TB-582）；G2516 在该靶上为 void 前缀+void 后缀只 bump 自有内容纪元计数、不跳原体；M01 在该靶上为打补丁期 Transpiler（Targets 以带参签名解析该方法，把体内 List Contains 调用改指 ContainsOrRemove 只改内部扫描形态、原方法照常执行注销），与运行期 void 钩子分属打补丁期与运行期、时序层正交。写集分属各自自有字段，两种安装先后都成立。"),
            new CoexistExemption("G3586,G7007", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G3586 与 G7007 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 实测 private void DeregisterInCell(Thing, IntVec3)，TB-583）；G3586 在该靶上为 void 后缀（只整表作废自有缓存），G7007 在该靶上为 void 后缀（只在自有镜像内保序移除并标 dead）。两侧均为原体后的 void 后缀、均不跳原体、不写返回值，写集分属各自自有结构（缓存表与镜像表），两种安装先后都成立。"),
            new CoexistExemption("G3586,M01", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G3586 与 M01 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 实测 private void DeregisterInCell(Thing, IntVec3)，TB-584）；G3586 在该靶上为 void 后缀（只整表作废自有缓存、不跳原体）；M01 在该靶上为打补丁期 Transpiler（把体内 Contains 调用改指 ContainsOrRemove，原方法照常执行注销），转译在打补丁期定型、运行期后缀在原体后运行，时序层正交。写集分属各自自有字段，两种安装先后都成立。"),
            new CoexistExemption("G7007,M01", new string[] { "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "共存依据面：G7007 与 M01 同挂 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 实测 private void DeregisterInCell(Thing, IntVec3)，TB-585）；G7007 在该靶上为 void 后缀（只在自有镜像内保序移除并标 dead、不跳原体）；M01 在该靶上为打补丁期 Transpiler（把体内 Contains 调用改指 ContainsOrRemove，只改内部扫描形态），与运行期 void 后缀分属打补丁期与运行期、时序层正交。写集分属各自自有结构，两种安装先后都成立。"),
            new CoexistExemption("G2516,G3586", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)" }, "共存依据面：G2516 与 G3586 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 实测 private void RegisterInCell(Thing, IntVec3)，TB-586）；G2516 在该靶上为 void 前缀+void 后缀（只 bump 自有内容纪元计数、不跳原体、不写返回值），G3586 在该靶上为 void 后缀（只整表作废自有缓存、不跳原体）。两侧均非跳体、写集分属各自自有字段，全部 void 钩子在原体注册后照常运行，两种安装先后都成立。"),
            new CoexistExemption("G3586,G7007", new string[] { "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)" }, "共存依据面：G3586 与 G7007 同挂 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)（宿主签名经 ilspycmd 实测 private void RegisterInCell(Thing, IntVec3)，TB-587）；G3586 在该靶上为 void 后缀（只整表作废自有缓存、不跳原体），G7007 在该靶上为 void 前缀（只确保自有镜像已建、从不代原方法决定执行）+void 后缀（只把新物加入自有镜像）。两侧均非跳体、写集分属各自自有结构（缓存表与镜像表），两种安装先后都成立。"),
};
        // S1-⑦ 计数：命中豁免的次数（诊断/验收用，证明豁免真的生效而不是静默失配）。
        public static int CoexistExemptHits;
        // T21 2B：未知钩子汇总（周期行/Diagnostics 单行整数导出用）。GetSemanticProfile 建画像时唯一累加（null 守卫）；
        // 口径=进程累计构建量、已建画像子集（未建画像者计 0），画像缓存重建会重复计入——仅作漂移量级读数，禁当全量精确数。
        public static long UnknownHookCountTotal;
        // S1-⑦ 验收④：豁免表每条必须写全三项（① 模块对 / ② 共享目标逐条 / ③ 判定依据），缺任一项 ⇒ FAIL。
        
        //   等于逼后人去保住那句已经与实测不符的话。该纪律继续遵守。
        
        //   故再加两条**结构性**判据：
        //   ① 依据长度必须显著超过标记本身（见 BasisMinLength）；
        //   ② 依据必须**指向本条**（见 BasisPointsAtEntry）——含标记但讲的是别的条，同样 REJECT。
        //   两条都是结构判据，不含任何具体措辞，不违反上面那条纪律。
        public const int BasisMinLength = 60;
        public const int BasisMarkLength = 5;               // BasisFaceMark 的实测长度
        public static int BasisShortestLength()            // 表内最短依据长度（诊断用）
        {
            int n = int.MaxValue;
            for (int i = 0; i < CoexistExemptions.Length; i++)
            {
                string b = CoexistExemptions[i].Basis;
                if (b != null && b.Length < n) n = b.Length;
            }
            return n;
        }
        // 逐条依据的诊断快照（D-4 负向测试用：外部可读，但**不能**用它改表）。
        public static string BasisAuditDump()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < CoexistExemptions.Length; i++)
            {
                CoexistExemption e = CoexistExemptions[i];
                sb.Append("ENTRY[").Append(i).Append("] len=").Append(e.Basis.Length)
                  .Append(" mark=").Append(e.Basis.Contains(BasisFaceMark))
                  .Append(" own=").Append(BasisPointsAtEntry(e))
                  .Append(" pair=[").Append(string.Join(",", e.Pair)).Append("]\n");
            }
            return sb.ToString();
        }
        // 依据是否指向本条：必须出现**本条自己的**共享目标之一，或本条自己的模块对。
        // ⚠ 只认本条 e 的字段，不认别的条 ⇒ 「含标记但指向别的条」会被 REJECT。
        // ⚠ 模块对按【任一成员 Id】匹配即可（N1/N3/R07/R27 这类共用同一族依据的条目，
        //   依据里逐个点名两个 Id 反而会逼后人维护措辞，与 T-1 的纪律冲突）。
        private static bool BasisPointsAtEntry(CoexistExemption e)
        {
            if (e == null) return false;
            string b = e.Basis;
            if (string.IsNullOrEmpty(b)) return false;
            if (e.Targets != null)
                for (int t = 0; t < e.Targets.Length; t++)
                {
                    string tg = e.Targets[t];
                    if (!string.IsNullOrEmpty(tg) && b.Contains(tg)) return true;
                }
            if (e.Pair != null)
                for (int p = 0; p < e.Pair.Length; p++)
                {
                    string id = e.Pair[p];
                    if (!string.IsNullOrEmpty(id) && b.Contains(id)) return true;
                }
            return false;
        }
        public static string CoexistTableAudit()
        {
            CoexistExemption[] table = CoexistExemptions;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int bad = 0;
            for (int i = 0; i < table.Length; i++)
            {
                CoexistExemption e = table[i];
                bool okPair = e.Pair != null && e.Pair.Length == 2 && e.Pair[0].Length > 0 && e.Pair[1].Length > 0;
                bool okTargets = e.Targets != null && e.Targets.Length > 0;
                for (int t = 0; okTargets && t < e.Targets.Length; t++)
                    if (string.IsNullOrEmpty(e.Targets[t])) okTargets = false;
                // D-4 ①：长度显著超过标记（5 字）。空壳「共存依据面」= 5 字 ⇒ 必 REJECT。
                bool okBasisLen = e.Basis != null && e.Basis.Length >= BasisMinLength;
                bool okBasisMark = e.Basis != null && e.Basis.Contains(BasisFaceMark);
                // D-4 ②：依据必须指向本条自己的目标或模块对。
                bool okBasisOwn = BasisPointsAtEntry(e);
                bool okBasis = okBasisLen && okBasisMark && okBasisOwn;
                if (!okPair || !okTargets || !okBasis)
                {
                    bad++;
                    sb.Append("FAIL#").Append(i).Append(" pair=").Append(okPair)
                      .Append(" targets=").Append(okTargets)
                      .Append(" basisLen=").Append(okBasisLen)
                      .Append("(len=").Append(e.Basis != null ? e.Basis.Length : -1).Append(')')
                      .Append(" basisMark=").Append(okBasisMark)
                      .Append(" basisOwn=").Append(okBasisOwn).Append('\n');
                }
            }
            int tg = 0;
            for (int i = 0; i < table.Length; i++) tg += table[i].Targets.Length;
            return bad == 0 ? "COEXIST_TABLE_OK entries=" + table.Length + " targets=" + tg
                            : sb.ToString();
        }
        // 目标标识（豁免表与冲突理由共用）：类型全名::方法名(参数类型)。带参数类型是为了
        // 重载可区分——实测本批 17 对里没有同名不同签名的重叠，但写进去就不依赖这个前提。
        private static readonly Dictionary<string, ModuleSemanticProfile> SemanticCache =
            new Dictionary<string, ModuleSemanticProfile>(StringComparer.Ordinal);
        private static string TargetKey(MethodBase m)
        {
            return ConflictEngine.NormalizeTargetKey(m);
        }
        internal static bool CoexistExempt(string pendingId, string installedId, string targetKey)
        {
            string norm = ConflictEngine.NormalizeKeyString(targetKey);
            CoexistExemption[] table = CoexistExemptions;
            for (int i = 0; i < table.Length; i++)
            {
                if (!table[i].PairHas(pendingId, installedId)) continue;
                for (int j = 0; j < table[i].Targets.Length; j++)
                {
                    if (string.Equals(ConflictEngine.NormalizeKeyString(table[i].Targets[j]), norm, StringComparison.Ordinal))
                    {
                        CoexistExemptHits++;
                        return true;
                    }
                }
            }
            return false;
        }
        public static ModuleSemanticProfile GetSemanticProfile(ModuleState s)
        {
            if (s == null) return null;
            ModuleSemanticProfile prof;
            if (SemanticCache.TryGetValue(s.Id, out prof)) return prof;
            // M6 计时订正：画像提取耗时接线进 CoexistStats.ProfileMs（原字段只由 ForeignPatchProfiler 写外来画像耗时，本模块提取段恒不入账致启动汇总 Profile= 恒零）；只计真实提取（缓存命中段不计），不改缓存语义。
            var swProfile = System.Diagnostics.Stopwatch.StartNew();
            prof = ConflictEngine.ExtractProfile(s);
            swProfile.Stop(); CoexistStats.AddProfileMs(swProfile.ElapsedMilliseconds);
            if (prof != null) UnknownHookCountTotal += prof.UnknownHookCount; // T21 2B：建画像时唯一累加（null 守卫）
            SemanticCache[s.Id] = prof;
            return prof;
        }
        // T21 2B：计数同界清零。换 Game / Release 干净卸载时与模块私有 Clear() 同点调用，使 State 主行
        // （Hits/Misses）与槽数组（Report 内嵌槽值）同变会话量，治 G528/G2296 跨会话双计。
        // 槽复位经 ModuleProbe.ResetSlot（唯一例外新增方法）；ModuleProbe 不可用时吞掉槽段异常，
        // State 清零仍执行——清零路径绝不反噬 Release/Pump 主流程。
        internal static void ResetCounters(ModuleState s)
        {
            if (s == null) return;
            s.Hits = 0;
            s.Misses = 0;
            try
            {
                int slot = ModuleProbe.IndexOf(s.Id);
                if (slot >= 0) ModuleProbe.ResetSlot(slot);
            }
            catch { }
        }
        public static ConflictEvaluation EvaluatePairConflict(ModuleSemanticProfile a, ModuleSemanticProfile b)
        {
            return ConflictEngine.Evaluate(a, b, CoexistExempt);
        }
        private static int InitPriorityRank(Type t)
        {
            var a = (LeanModuleAttribute)Attribute.GetCustomAttribute(t, typeof(LeanModuleAttribute));
            if (a == null) return 9;
            if (a.Id == "G1") return 0;
            if (a.Id == "NS00868") return 1; // 覆盖 3 个 GenTypes.AllSubclasses* 目标，优先于单目标 M10
            if (a.Id == "M10") return 5;
            return 2;
        }
        private static bool IsNonBlockingYieldObserver(ModuleState s)
        {
            if (s == null) return false;
            return s.Id == "G1" || s.Id == "R03" || s.Id == "N16" || s.Id == "G1213";
        }
        public static string CheckPresetConflict(ModuleState pending, ModuleState installed)
        {
            if (pending == null || installed == null || pending == installed) return null;
            if (pending.Targets == null || pending.Targets.Length == 0 || installed.Targets == null || installed.Targets.Length == 0)
                return null;
            ModuleSemanticProfile pProf = GetSemanticProfile(pending);
            ModuleSemanticProfile oProf = GetSemanticProfile(installed);
            ConflictEvaluation ev = EvaluatePairConflict(pProf, oProf);
            if (ev.State == CoexistState.Coexistable) return null;
            if (ev.State == CoexistState.Yieldable && (IsNonBlockingYieldObserver(pending) || IsNonBlockingYieldObserver(installed)))
                return null;
            return "[Stage" + (int)ev.HighestStage + "/" + ev.StateLabel() + "]" + ev.Reason;
        }
        private static string CrossModuleConflict(ModuleState pending, List<ModuleState> installed)
        {
            if (pending == null || pending.Blocked || pending.Targets == null || pending.Targets.Length == 0 || installed == null)
                return null;
            ModuleSemanticProfile pProf = GetSemanticProfile(pending);
            var owners = new List<string>();
            var details = new List<string>();
            // M6 靶索引化：先按原过滤条件收集 eligible 子序列（顺序=installed 原序、画像提取时机与原全扫一致），
            // 再由 ConflictEngine.CandidateConflictIndices 预计算候选对下标（Stage1 归一化靶键倒排索引 + 全部跨靶升级维度），只对候选对 Evaluate。
            // 等价性：非候选对在原 Evaluate 中必停在 Coexistable（九阶段无升级路径），跳过不改变结果集；候选按下标记序迭代，details 遇到序与原全扫一致，owners 末尾 Ordinal Sort 与输出串结构不变。
            var eligible = new List<ModuleState>();
            var eligibleProfiles = new List<ModuleSemanticProfile>();
            foreach (ModuleState other in installed)
            {
                if (other == null || other == pending || other.Blocked || other.Targets == null || other.Targets.Length == 0)
                    continue;
                eligible.Add(other);
                eligibleProfiles.Add(GetSemanticProfile(other));
            }
            List<int> candidates = ConflictEngine.CandidateConflictIndices(pProf, eligibleProfiles);
            foreach (int candIdx in candidates)
            {
                ModuleState other = eligible[candIdx];
                ModuleSemanticProfile oProf = eligibleProfiles[candIdx];
                ConflictEvaluation ev = EvaluatePairConflict(pProf, oProf);
                if (ev.State == CoexistState.Coexistable) continue;
                if (ev.State == CoexistState.Yieldable && (IsNonBlockingYieldObserver(pending) || IsNonBlockingYieldObserver(other)))
                    continue;
                if (!owners.Contains(other.Id)) owners.Add(other.Id);
                string tag = "[Stage" + (int)ev.HighestStage + "/" + ev.StateLabel() + "]" + ev.Reason;
                if (!details.Contains(tag)) details.Add(tag);
                // U17（P1-5）纯诊断文本（不改判定、不改输出串）：P1-05 拦截行的 StageNotes[1]「目标交集=」与 UnknownHookCount 数值现盘无人写日志，实机 Player.log 检索缺此二键；此处仅补一行含对号+未知计数+共享靶的诊断，try/catch 兜底保证诊断永不影响判定。PENDING_LIVE_LOG 行为结论不变，见 P3B_core_receipt.md。
                if (string.Equals(ev.Reason, "钩子绑定未知（保守拦截）", StringComparison.Ordinal))
                {
                    try { Log.Message("[RimLean] DIAG U17 P1-05 钩子绑定未知（保守拦截） pending=" + pending.Id + " installed=" + other.Id + " UnknownHookCount pending=" + (pProf != null ? pProf.UnknownHookCount : -1) + " installed=" + (oProf != null ? oProf.UnknownHookCount : -1) + " 目标交集=" + string.Join("、", ev.SharedTargets.ToArray())); } catch { }
                }
            }
            if (owners.Count == 0) return null;
            owners.Sort(StringComparer.Ordinal);
            return "跨模块冲突：与已装模块 " + string.Join("、", owners.ToArray()) +
                "（" + string.Join("；", details.ToArray()) + "）";
        }
        public static void Initialize()
        {
            foreach (object _ in InitializeSteps()) { }
        }

        // T15 P1-B: stepped Initialize. Sync shell above keeps old call semantics; Boot enqueues this iterator once.
        // Per-module atomic segments stay verbatim; only batch-boundary yields + progress text were added.
        internal static System.Collections.Generic.IEnumerable<object> InitializeSteps()
        {
            if (initialized) yield break;
            initialized = true; MainId = Thread.CurrentThread.ManagedThreadId;
            if (RimLeanMod.Config != null && RimLeanMod.Config.KillActive) { initializingComplete = true; yield break; }
            CoexistPolicyRegistryData.PopulateRegistry();
            // ★ S2-2·B1：计量轴就位闩。ModuleProbe 的静态构造跑完 SelfCheck 才把
            //   Probe.S2SlotsReady 置 true；各模块补丁体**只读这个闩**、不触达 ModuleProbe。
            //   ⚠ 正因为补丁体不触达，闩必须在这里**显式触发一次**：否则第一次触达 ModuleProbe
            //   的就是某个补丁体，而它读到的闩恒 false ⇒ 全批 entered/four-slot 恒 0，
            
            //   失败（自检抛）时闩保持 false ⇒ 计量轴静默停摆、补丁行为与 B1 之前逐字一致。
            var swSelfCheck = System.Diagnostics.Stopwatch.StartNew();
            if (!Probe.S2SlotsReady) { try { ModuleProbe.EnsureChecked(); } catch { Probe.S2SlotsReady = false; } }
            swSelfCheck.Stop(); SelfCheckMs = swSelfCheck.ElapsedMilliseconds;
            yield return null; // T15 P1-B: SelfCheck batch done; forced frame yield at stage switch.
            if (RimLeanMod.Config == null) RimLeanMod.Config = new LeanSettings();
            Type[] moduleTypes;
            var swTypes = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                moduleTypes = typeof(Gate).Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException rtl)
            {
                // 部分依赖类型加载失败时，回退到已成功加载的类型继续初始化，不让半加载状态炸掉整链。
                moduleTypes = rtl.Types == null ? Type.EmptyTypes : rtl.Types.Where(t => t != null).ToArray();
            }
            catch (Exception e)
            {
                StopAll("程序集类型枚举失败：" + Gate.Desc(e));
                moduleTypes = Type.EmptyTypes;
            }
            swTypes.Stop(); GetTypesMs = swTypes.ElapsedMilliseconds;
            yield return null; // T15 P1-B: GetTypes batch done; moduleTypes.Length now known as progress denominator.
            // T17 P1-2: progress denominator in discoveryDone units (types carrying [LeanModule]);
            // EmptyTypes fallback yields 0 on both sides, no regression.
            int moduleTotal = 0;
            foreach (Type _t in moduleTypes) { if (_t != null && Attribute.GetCustomAttribute(_t, typeof(LeanModuleAttribute)) != null) moduleTotal++; }
            var batchSw = System.Diagnostics.Stopwatch.StartNew();
            int discoveryDone = 0;
            var swValidate = System.Diagnostics.Stopwatch.StartNew();
            foreach (Type type in moduleTypes.OrderBy(InitPriorityRank).ThenBy(t => t.FullName))
            {
                var a = (LeanModuleAttribute)Attribute.GetCustomAttribute(type, typeof(LeanModuleAttribute));
                if (a == null) continue;
                var s = new ModuleState { Id = a.Id, Name = a.Name, Tier = a.Tier,
                    Owner = OwnerRoot + a.Id, PatchClass = type };
                Modules.Add(s); discoveryDone++; s.Harmony = new Harmony(s.Owner);
                // ★ 宿主代际门：必须在解析 Targets 之前判。
                //   1.6 时代的锚点（方法签名 / 嵌套类型 / IL 指令序列）在 1.7 上可能根本不存在，
                //   先解析会抛异常并把「降级」误报成「初始化签名失败」，反而看不出真实原因。
                if ((a.Hosts & HostGeneration) == 0)
                {
                    Block(s, "本模块仅适配 RimWorld 1.7，当前宿主为 " + HostGenerationName + "，不安装");
                    s.RefreshLabel();
                    continue;
                }
                try
                {
                    type.GetMethod("Bind").Invoke(null, new object[] { s });
                    s.Targets = (MethodBase[])type.GetMethod("Targets").Invoke(null, null);
                    var watch = type.GetMethod("Watches");
                    var extra = watch == null ? new MethodBase[0] : (MethodBase[])watch.Invoke(null, null);
                    s.Dependencies = s.Targets.Concat(extra).Distinct().ToArray();
                    if (s.Dependencies.Any(m => m == null)) throw new InvalidOperationException("目标签名缺失");
                    var clear = type.GetMethod("Clear");
                    s.Clear = clear == null ? (Action)(() => { }) : (Action)Delegate.CreateDelegate(typeof(Action), clear);
                    var contract = type.GetField("ContractId", BindingFlags.Public | BindingFlags.Static);
                    if (contract != null) s.ContractId = (string)contract.GetValue(null);
                    if (s.ContractId == "") s.ContractId = null; // T17: normalize empty contract at registration.
                    var description = type.GetField("ContractDescription", BindingFlags.Public | BindingFlags.Static);
                    if (description != null) s.ContractDescription = (string)description.GetValue(null);
                    // S1-⑤：安装前冲突扫描。挂在 Dependencies 填好之后、Validate 之前——
                    // 此刻 s.Targets 已由本轮 Targets() 反射填齐，Gate.Modules 里排在本模块之前的
                    // 即【已装】的；本模块是待装的那个。命中即降级 Block 并记录冲突来源与条目。
                    Validate(s);
                    if (!s.Blocked)
                    {
                        var swConflict = System.Diagnostics.Stopwatch.StartNew();
                        string conflict = CrossModuleConflict(s, Modules);
                        swConflict.Stop(); ConflictMs += swConflict.ElapsedMilliseconds;
                        if (conflict != null) BlockWithKind(s, conflict, BlockKind.Soft);
                    }
                }
                catch (Exception e) { BlockWithKind(s, "初始化签名失败：" + Gate.Desc(e), BlockKind.Hard); }
                s.RefreshLabel();
                if (batchSw.ElapsedMilliseconds >= 50)
                {
                    LongEventHandler.SetCurrentEventText("边缘性能：正在校验模块 " + discoveryDone + "/" + moduleTotal);
                    yield return null;
                    batchSw.Restart();
                }
            }
            swValidate.Stop();
            // M6 计时桶订正：ValidateMs 原为父桶（整循环耗时，含循环内逐模块 CrossModuleConflict 子桶首次累加段 ConflictMs），汇总行与 Conflict= 并列即父子双计。现改为净桶 = 父桶 - 子桶（钳零）；子桶此处只含本循环首次累加值，后续 Apply 阶段第二次冲突扫描的耗时进 ConflictMs 但其父桶是 Audit 段、不再向 Validate 重复扣减。
            { long rawValidateMs = swValidate.ElapsedMilliseconds; ValidateMs = rawValidateMs > ConflictMs ? rawValidateMs - ConflictMs : 0; }
            var swInstall = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (HostGeneration == HostGen.None) StopAll("游戏二进制版本未认证（指纹不在已登记代际内）");
                if (!IsKnownHarmony())
                    StopAll("Harmony二进制版本未认证（指纹不在已登记清单内）");
                wrapper = AccessTools.Method("HarmonyLib.PatchFunctions:UpdateWrapper");
                if (wrapper == null) throw new MissingMethodException("Harmony更新器缺失");
                internalWrite = true;
                Watcher.Patch(wrapper, prefix: new HarmonyMethod(typeof(Gate), nameof(BeforeWrapper)));
            }
            catch (Exception e) { StopAll("执行链观察器不可用：" + Gate.Desc(e)); }
            finally { internalWrite = false; }
            swInstall.Stop(); PatchInstallMs = swInstall.ElapsedMilliseconds;
            yield return null; // T15 P1-B: Watcher install batch done; forced frame yield at stage switch.
            RefreshPerformanceNotice();
            AppDomain.CurrentDomain.AssemblyLoad += AssemblyArrived;
            auditedRevision = ContractRevision;
            InstallMs = 0;
            yield return null; // T15 P1-B: Refresh/notice batch done; forced frame yield before apply stage.
            var swAudit = System.Diagnostics.Stopwatch.StartNew();
            Exception applyErr = null;
            System.Collections.Generic.IEnumerator<object> applySteps = ApplyConfigurationSteps().GetEnumerator();
            while (true)
            {
                bool moved = false;
                try { moved = applySteps.MoveNext(); }
                catch (Exception e) { applyErr = e; }
                if (applyErr != null || !moved) break;
                yield return null;
            }
            applySteps.Dispose();
            if (applyErr != null) StopAll("配置应用失败：" + Desc(applyErr));
            swAudit.Stop(); AuditMs = swAudit.ElapsedMilliseconds;
            initializingComplete = true;
            // P1-07：启动耗时汇总（含共存画像/快照/基线/裁决四桶），一行 INFO 进 Player.log。
            try
            {
                Log.Message("[RimLean] INFO 启动耗时(ms) SelfCheck=" + SelfCheckMs + " GetTypes=" + GetTypesMs +
                    " Validate=" + ValidateMs + " Conflict=" + ConflictMs + " PatchInstall=" + PatchInstallMs +
                    " Audit=" + (AuditMs >= InstallMs ? AuditMs - InstallMs : 0) + " Install=" + InstallMs + " | Coexist Pristine=" + CoexistStats.PristineMs +
                    " Baseline=" + CoexistStats.BaselineMs + " Profile=" + CoexistStats.ProfileMs +
                    " Adjudicate=" + CoexistStats.AdjudicateMs +
                    " | AuditBuckets FlaggedMs=" + AuditBucketMs(FlaggedTicks) + " PassiveMs=" + AuditBucketMs(PassiveTicks) +
                    " YieldMs=" + AuditBucketMs(YieldTicks) + " ObsMs=" + AuditBucketMs(ObsTicks) + " HashMs=" + AuditBucketMs(HashTicks) +
                    " PatchInfoMs=" + AuditBucketMs(PatchInfoTicks) + " CondMs=" + AuditBucketMs(CondTicks) +
                    " AdjudicateAllMs=" + AuditBucketMs(AdjudicateAllTicks) + " AuditTop5=" + AuditTop5Text() +
                    " | " + CoexistAllowSummaryText());
            }
            catch { }
            // T15 P1-B: Driver creation moved here (was Boot.Start sync tail); main thread, same final batch as initializingComplete.
            try
            {
                var go = new GameObject("RimLean.Driver");
                UnityEngine.Object.DontDestroyOnLoad(go); go.AddComponent<Driver>();
            }
            catch { }
        }

        // T15 P1-B: enumerator long-event exception callback: one error log + flag only; never re-enqueue, never touch Modules.
        internal static void BootStepExceptionHandler(Exception e)
        {
            bootFailed = true;
            try { Log.Error("[RimLean] 启动分批校验异常：后续批次已停止，模块状态停留在当前已落盘部分。" + Desc(e)); } catch { }
        }

        // T11-A §5-D：冲突提示弹窗改由 Pump 轮询，等 Find.WindowStack 就绪后弹一次；
        // 不再在 Initialize 内一次性嵌套 ExecuteWhenFinished。带重试上限与就绪/跳过/超时日志。
        private static void TryShowPerformanceNotice()
        {
            if (noticePopupShown || PerformanceNotice.Length == 0) return;
            bool stackReady;
            try { stackReady = Find.WindowStack != null; }
            catch { stackReady = false; }
            if (!stackReady)
            {
                noticePopupRetries++;
                if (noticePopupRetries >= NoticePopupMaxRetries)
                {
                    noticePopupShown = true;
                    try { Log.Message("[RimLean] 冲突提示弹窗超时跳过：界面栈未就绪（重试 " + noticePopupRetries + " 次）。"); } catch { }
                }
                return;
            }
            try
            {
                Find.WindowStack.Add(new Dialog_MessageBox(PerformanceNotice, "知道了"));
                noticePopupShown = true;
                try { Log.Message("[RimLean] 冲突提示弹窗已弹出（重试 " + noticePopupRetries + " 次）。"); } catch { }
            }
            catch (Exception e)
            {
                noticePopupShown = true;
                try { Log.Warning("[RimLean] 冲突提示弹窗弹出失败：" + Gate.Desc(e)); } catch { }
            }
        }
        // ===== T14 F2 零侵入诊断隔离开关（只读：不写存档、不进 preset 导出；无配置时行为与旧版一致）=====
        private static string _diagCacheEnv, _diagCacheDir;
        private static long _diagCacheFileTicks = -1;
        private static HashSet<string> _diagCacheSet;
        internal static HashSet<string> DiagDisabledIds()
        {
            try
            {
                string env = Environment.GetEnvironmentVariable("RIMLEAN_DIAG_DISABLE_IDS") ?? "";
                string dir = LeanSettings.SentinelDirectory();
                string file = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "RimLean.DIAG_DISABLE.txt");
                long ticks = -1;
                if (file != null && File.Exists(file)) { try { ticks = File.GetLastWriteTimeUtc(file).Ticks; } catch { ticks = -2; } }
                lock (Sync)
                {
                    if (_diagCacheSet != null && string.Equals(_diagCacheEnv, env, StringComparison.Ordinal) && _diagCacheFileTicks == ticks && string.Equals(_diagCacheDir, dir ?? "", StringComparison.Ordinal))
                        return _diagCacheSet;
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string part in env.Split(',')) { string t = part.Trim(); if (t.Length > 0) set.Add(t); }
                    if (ticks >= 0 && file != null)
                    {
                        foreach (string line in File.ReadAllLines(file))
                        {
                            string cut = line ?? "";
                            int hash = cut.IndexOf('#');
                            if (hash >= 0) cut = cut.Substring(0, hash);
                            foreach (string part in cut.Split(new char[] { ',', ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries))
                            { string t = part.Trim(); if (t.Length > 0) set.Add(t); }
                        }
                    }
                    _diagCacheEnv = env; _diagCacheDir = dir ?? ""; _diagCacheFileTicks = ticks; _diagCacheSet = set;
                    return set;
                }
            }
            catch { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        }
        internal static bool DiagDisabled(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            try { return DiagDisabledIds().Contains(id); } catch { return false; }
        }
        internal static bool DiagNoPeriodicAudit()
        {
            try
            {
                string env = Environment.GetEnvironmentVariable("RIMLEAN_DIAG_NO_PERIODIC_AUDIT");
                if (env != null && string.Equals(env.Trim(), "1", StringComparison.Ordinal)) return true;
                string dir = LeanSettings.SentinelDirectory();
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "RimLean.DIAG_NO_PERIODIC_AUDIT"))) return true;
                return false;
            }
            catch { return false; }
        }
        // 玩家可见串净化：词表与 CoexistPolicy.Purify 逐字一致（13 词，OrdinalIgnoreCase 删除）。该方法在冻结文件内为 private，故此处等价复刻并在报告登记；输出串统一过此口。
        private static string PurifyUiText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string[] forbidden = { "画像", "红线", "载荷", "席位", "审计", "账本", "任务书", "T11", "T12", "P0-", "P1-", "G9005", "canary" };
            foreach (string word in forbidden)
            {
                int idx = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                while (idx >= 0)
                {
                    text = text.Remove(idx, word.Length);
                    idx = text.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase);
                }
            }
            return text;
        }
        private static readonly List<string> PerfPopupNames = new List<string>();
        private static readonly HashSet<string> StaticPerfPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static void RebuildPerformanceNotice()
        {
            if (PerfPopupNames.Count == 0) { PerformanceNotice = ""; return; }
            string text = "[!]检测到可能重叠的性能优化Mod：" + string.Join("；", PerfPopupNames.ToArray()) +
                "。\n\n说明：建议避免同时启用多款性能优化Mod，以减少重复改动或兼容问题。若确认需要继续游玩，点“知道了”即可继续；本提示不代表已确认发生冲突。";
            PerformanceNotice = PurifyUiText(text);
        }
        private static string NormalizeCeKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
        // R1 S1：元数据路(prof==null)无owner时以包名/名称归一化后包含CeYieldRows类根做等价过滤（同源CeYieldRows+同CeCoexistence开关，仅输入形态差异）。
        private static bool IsCeCoexistencePackage(string pkgOrName)
        {
            try
            {
                if (string.IsNullOrEmpty(pkgOrName)) return false;
                if (RimLeanMod.Config == null || !RimLeanMod.Config.CeCoexistence) return false;
                string needle = NormalizeCeKey(pkgOrName);
                if (needle.Length < 3) return false;
                for (int i = 0; i < CeYieldRows.Length; i++)
                {
                    string cls = CeYieldRows[i].ForeignPatchClass;
                    if (string.IsNullOrEmpty(cls)) continue;
                    int dot = cls.IndexOf('.');
                    string root = dot > 0 ? cls.Substring(0, dot) : cls;
                    string rootN = NormalizeCeKey(root);
                    if (rootN.Length >= 3 && needle.Contains(rootN)) return true;
                    string clsN = NormalizeCeKey(cls);
                    if (clsN.StartsWith(needle)) return true;
                }
                return false;
            }
            catch { return false; }
        }
        private static bool IsCeCoexistenceOwner(string owner)
        {
            try
            {
                if (string.IsNullOrEmpty(owner)) return false;
                if (RimLeanMod.Config == null || !RimLeanMod.Config.CeCoexistence) return false;
                for (int i = 0; i < CeYieldRows.Length; i++)
                {
                    string cls = CeYieldRows[i].ForeignPatchClass;
                    if (string.IsNullOrEmpty(cls)) continue;
                    if (string.Equals(cls, owner, StringComparison.OrdinalIgnoreCase)) return true;
                    if (cls.StartsWith(owner + ".", StringComparison.OrdinalIgnoreCase)) return true;
                    if (owner.StartsWith(cls + ".", StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
            catch { return false; }
        }
        // ===== T14 F5 单轮 GetPatchInfo 缓存（Install 成功或轮次开始即失效受影响键，绝不凭陈旧表放行）=====
        private static readonly Dictionary<MethodBase, Patches> PatchInfoCache = new Dictionary<MethodBase, Patches>();
        private static Patches GetPatchInfoCached(MethodBase method)
        {
            if (method == null) return null;
            lock (Sync) { Patches hit; if (PatchInfoCache.TryGetValue(method, out hit)) return hit; }
            Patches fresh = Harmony.GetPatchInfo(method);
            if (fresh != null) { lock (Sync) { PatchInfoCache[method] = fresh; } }
            return fresh;
        }
        private static void ClearPatchInfoCache()
        {
            lock (Sync) { PatchInfoCache.Clear(); }
            // T15 E1: audit-round epoch aligned with existing invalidation points (ApplyConfiguration/AuditAll entries).
            cachedPerfProfiles = null;
            PerfAssessedOwners.Clear();
        }
        private static void InvalidatePatchInfoFor(ModuleState s)
        {
            if (s == null) return;
            lock (Sync)
            {
                if (s.Targets != null) foreach (MethodBase m in s.Targets) if (m != null) PatchInfoCache.Remove(m);
                if (s.Dependencies != null) foreach (MethodBase m in s.Dependencies) if (m != null) PatchInfoCache.Remove(m);
            }
        }
        private static List<KeyValuePair<string, IEnumerable>> PatchEntriesOf(object info)
        {
            var list = new List<KeyValuePair<string, IEnumerable>>();
            Patches p = info as Patches;
            if (p != null)
            {
                if (p.Prefixes != null) list.Add(new KeyValuePair<string, IEnumerable>("Prefixes", p.Prefixes));
                if (p.Postfixes != null) list.Add(new KeyValuePair<string, IEnumerable>("Postfixes", p.Postfixes));
                if (p.Transpilers != null) list.Add(new KeyValuePair<string, IEnumerable>("Transpilers", p.Transpilers));
                if (p.Finalizers != null) list.Add(new KeyValuePair<string, IEnumerable>("Finalizers", p.Finalizers));
                if (p.InnerPrefixes != null) list.Add(new KeyValuePair<string, IEnumerable>("InnerPrefixes", p.InnerPrefixes));
                if (p.InnerPostfixes != null) list.Add(new KeyValuePair<string, IEnumerable>("InnerPostfixes", p.InnerPostfixes));
                if (p.InnerFinalizers != null) list.Add(new KeyValuePair<string, IEnumerable>("InnerFinalizers", p.InnerFinalizers));
                return list;
            }
            foreach (FieldInfo field in info.GetType().GetFields(AccessTools.all))
            {
                if (string.Equals(field.Name, "Owners", StringComparison.OrdinalIgnoreCase)) continue;
                IEnumerable items = field.GetValue(info) as IEnumerable;
                if (items == null) continue;
                list.Add(new KeyValuePair<string, IEnumerable>(field.Name, items));
            }
            return list;
        }
        private static void RefreshPerformanceNotice()
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "Krkr.RocketMan", "Taranchuk.PerformanceOptimizer", "olli.butterplusplus", "bs.performance",
                
                // TickManagerUpdate 同面硬碰（Blue.adaptiveTPS）或同族改 tick/帧耦合（matvey24.FPSStabilizer），
                
                "Blue.adaptiveTPS", "matvey24.FPSStabilizer",
                
                // Dreadarm.RimPerf —— 3823261853 为 Steam 工坊
                // 物品 ID，非 PackageId 本身；此处登记的是其 PackageId 形态 `Dreadarm.RimPerf`，
                // 若与其实物 PackageId 不一致，第2/3层（Harmony 画像 + 元数据打分）仍可兜底点名，不依赖这一条独活。
                "Dreadarm.RimPerf",
                // RuntimeGC fork 已从硬排斥名单移出，降级为设置页/诊断内的中性手动清理提示（T11-A §5-D）；
                // 若后续 fork 接线 Launch/DoDetour 自动注册，则恢复此处硬排斥。玩法/速度/显示类 Mod 不在此列。
                
                
                // ⛔ 不编造 PackageId。改以 PackageId 片段命中（PerfPackageFragmentHit）+ 元数据打分 + Harmony 画像兜底。
                
                // R01 的挂载点为 Verse.TickManager.TickManagerUpdate。
                // 
                
            };
            var names = new List<string>();
            var running = LoadedModManager.RunningModsListForReading;
            if (running != null)
            foreach (var mod in running)
                if (mod != null && mod.PackageId != null && (ids.Contains(mod.PackageId) || PerfPackageFragmentHit(mod.PackageId)))
                {
                    names.Add(mod.Name + " / " + mod.PackageId);
                    FlaggedPerfPackageIds.Add(mod.PackageId);
                    StaticPerfPackageIds.Add(mod.PackageId);
                }
            // 措辞说明：列表里既有「别的性能 mod」，也有「与本 Mod 补丁点同面冲突的非性能 mod」
            //（如叙事类 mod）。故此处与弹窗标题一律用「冲突 mod」这一中性说法，
            
            // 第2层（Harmony 补丁行为画像）+ 第3层（ModMetaData 打分）：各自 fail-safe，
            // 任一层异常一律吞掉回落第1层旧行为——嗅探本身绝不导致启动失败（见 AppendPerfFindings 内部 try/catch）。
            try { AppendPerfFindings(names, running); } catch { }
            PerfScanDone = true;
            PerfPopupNames.Clear();
            PerfPopupNames.AddRange(names);
            RebuildPerformanceNotice();
        }
        
        // 第1层＝RefreshPerformanceNotice 内的静态名单 + PackageId 片段（PerfPackageFragmentHit）；
        // 第2层＝Harmony 补丁行为画像（ScanPerfProfiles）：按 patch.owner 统计是否同时覆盖多个核心循环热点、
        //       Prefix/Transpiler 拦截式占比。F04：强画像单独只点名、不豁免——InspectEffects 的合同 Block 豁免
        //       （IsFlaggedPerfPatch 返 true）须叠加第1层静态名单/PackageId 片段或第3层元数据强命中；
        //       故大型玩法 Mod 即使同时覆盖两类热点，也不会仅凭画像绕过合同 Block（fail-safe 方向）。
        // 第3层＝ModMetaData 打分（ScoreModMeta）：强片段与通用词仅在 Name/PackageId 计分，
        //       Url/Author/Description 全文不再计分（玩法 Mod 描述里出现「优化/流畅」类词不构成性能证据）；
        //       Harmony 依赖仅计 1 分、不作佐证，3 分线须另有弱画像（PerfProfileWeak）佐证。
        // 阈值依据（具名常量）：「同时覆盖多个热点」→ 类别数≥2；拦截式高比例→≥1/2；样本太小不画像→总数≥4、热点处数≥3。
        // 元数据单独点名线≥4 分；3 分须弱画像佐证，避免仅凭描述文本或 Harmony 依赖误杀玩法 Mod。
        // 处置（取代旧支）：InspectEffects 遇已点名性能 owner 的补丁不再计入 failures、不再静默 Block 本 Mod 模块，
        // 改由 PerformanceNotice 点名（仅第1层静态名单进启动弹窗；第2/3层仅进设置页诊断参考区），玩家点弹窗“知道了”即既有手动忽略放行通道，
        // 不新增自动放行后门。非性能的其他 Mod 补丁的合同 Block 一字未改。⛔ 全程绝不调用 UnpatchAll 去动对方补丁。
        // 全部扫描 fail-safe：任一异常吞掉回落旧行为（第1层名单或不点名），嗅探不导致启动失败/全盘停摆；
        // StopAll / DowngradeDigest 兼容字符串面不受影响（本段不触碰其字面量与调用）。
        private const int PerfProfileMinHotspotCategories = 2;
        private const int PerfProfileMinHotspotPatches = 3;
        private const int PerfProfileMinTotalPatches = 4;
        private const double PerfProfileMinInterceptRatio = 0.5;
        private const int PerfMetaFlagScore = 4;
        private const int PerfMetaWithSupportFlagScore = 3;
        private static bool PerfScanDone;
        private static readonly HashSet<string> FlaggedPerfOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> FlaggedPerfPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> PerfAssessedOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // T15 E1: ScanPerfProfiles result cached per audit round (epoch = ClearPatchInfoCache call sites).
        // Foreign patch set is invariant inside one synchronous main-thread round, and own Install only adds
        // Own patches which AccumulatePerfProfile skips, so round-cached profiles equal every re-scan itemwise.
        // Scan path always returns false (see IsFlaggedPerfPatch tail), so caching cannot change any skip verdict.
        private static Dictionary<string, PerfProfile> cachedPerfProfiles;
        private static Dictionary<string, PerfProfile> GetPerfProfilesCached()
        {
            if (cachedPerfProfiles != null) return cachedPerfProfiles;
            Dictionary<string, PerfProfile> fresh = ScanPerfProfiles();
            cachedPerfProfiles = fresh;
            return fresh;
        }
        private static readonly string[] PerfStrongFragments = {
            "rocketman", "rimsmooth", "rimmt", "rimthreaded", "performanceoptimizer", "performanceoptimiser",
            "healthtaboptimizer", "buildingtickoptimizer", "fpsstabilizer", "adaptivetps", "butterplusplus" };
        private static readonly string[] PerfGenericFragments = {
            "performance", "optimizer", "optimiser", "optimization", "optimisation", "smooth", "fps", "tps", "性能", "优化", "流畅" };
        private static readonly string[] PerfHotspotCategories = {
            "TickManager", "WorldPawns", "JobGiver", "PathFinder", "MapDrawer", "TickList" };
        private sealed class PerfProfile
        {
            internal string Owner;
            internal int Total, Intercept, HotspotPatches;
            internal readonly HashSet<string> HotspotCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Assemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        private static string NormalizePerfText(string s)
        {
            if (s == null) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
                if (!char.IsWhiteSpace(c) && c != '-' && c != '_' && c != '.' && c != '/' && c != '\\') sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
        private static bool ContainsAnyPerfFragment(string normalizedText, string[] fragments)
        {
            if (string.IsNullOrEmpty(normalizedText)) return false;
            for (int i = 0; i < fragments.Length; i++)
                if (normalizedText.IndexOf(fragments[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        // 第1层片段：rimthreaded 为旧有子串判据的等价保留；rimsmooth/rimmt 为有名称出处、无完整 PackageId 证据者的片段兜底（不冒充完整 PackageId）。
        private static bool PerfPackageFragmentHit(string packageId)
        {
            try
            {
                if (string.IsNullOrEmpty(packageId)) return false;
                string n = NormalizePerfText(packageId);
                return n.IndexOf("rimthreaded", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("rimsmooth", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("rimmt", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }
        private static string PerfReflectText(object o, string member)
        {
            try
            {
                if (o == null) return "";
                PropertyInfo p = o.GetType().GetProperty(member);
                if (p != null) { object v = p.GetValue(o, null); return v == null ? "" : v.ToString(); }
                FieldInfo f = o.GetType().GetField(member);
                if (f != null) { object v = f.GetValue(o); return v == null ? "" : v.ToString(); }
            }
            catch { }
            return "";
        }
        private static bool ModHasHarmonyDependency(object mod)
        {
            try
            {
                if (mod == null) return false;
                object deps = null;
                PropertyInfo p = mod.GetType().GetProperty("Dependencies");
                if (p != null) deps = p.GetValue(mod, null);
                if (deps == null) { FieldInfo f = mod.GetType().GetField("Dependencies"); if (f != null) deps = f.GetValue(mod); }
                IEnumerable en = deps as IEnumerable;
                if (en == null) return false;
                foreach (object d in en)
                {
                    if (d == null) continue;
                    string t = PerfReflectText(d, "packageId") + PerfReflectText(d, "PackageId");
                    if (t.IndexOf("harmony", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    string ds = d.ToString();
                    if (ds != null && ds.IndexOf("harmony", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            catch { }
            return false;
        }
        private static int ScoreModMeta(object mod, out bool hasHarmonyDep)
        {
            hasHarmonyDep = false;
            try
            {
                if (mod == null) return 0;
                // F05：仅身份字段（Name/PackageId）计分。Url/Author/Description 不再拼入计分文本——
                // 玩法 Mod 的描述常含「优化/流畅/性能」等通用词，全文计分会让 2 通用词＋Harmony 依赖凑满点名线。
                string n = NormalizePerfText(PerfReflectText(mod, "Name") + " " + PerfReflectText(mod, "PackageId"));
                int score = 0;
                if (ContainsAnyPerfFragment(n, PerfStrongFragments)) score += 3;
                int genericHits = 0;
                for (int i = 0; i < PerfGenericFragments.Length; i++)
                    if (n.IndexOf(PerfGenericFragments[i], StringComparison.OrdinalIgnoreCase) >= 0) genericHits++;
                score += Math.Min(2, genericHits);
                hasHarmonyDep = ModHasHarmonyDependency(mod);
                if (hasHarmonyDep) score += 1;
                return score;
            }
            catch { return 0; }
        }
        private static string PerfHotspotCategory(MethodBase m)
        {
            try
            {
                if (m == null || m.DeclaringType == null) return null;
                string s = m.DeclaringType.FullName + "." + m.Name;
                for (int i = 0; i < PerfHotspotCategories.Length; i++)
                    if (s.IndexOf(PerfHotspotCategories[i], StringComparison.OrdinalIgnoreCase) >= 0) return PerfHotspotCategories[i];
            }
            catch { }
            return null;
        }
        private static void AccumulatePerfProfile(Dictionary<string, PerfProfile> map, MethodBase method, string hotspotCategory, Patch patch, bool intercept)
        {
            if (map == null || patch == null || string.IsNullOrEmpty(patch.owner) || Own(patch.owner)) return;
            PerfProfile prof;
            if (!map.TryGetValue(patch.owner, out prof)) { prof = new PerfProfile { Owner = patch.owner }; map[patch.owner] = prof; }
            prof.Total++;
            if (intercept) prof.Intercept++;
            if (hotspotCategory != null) { prof.HotspotPatches++; prof.HotspotCategories.Add(hotspotCategory); }
            try
            {
                if (method != null) { } // method 仅作热点类别来源，保留形参以便调用点可读
                MethodInfo pm = patch.PatchMethod;
                if (pm != null && pm.DeclaringType != null && pm.DeclaringType.Assembly != null)
                {
                    string an = pm.DeclaringType.Assembly.GetName().Name;
                    if (!string.IsNullOrEmpty(an)) prof.Assemblies.Add(an);
                }
            }
            catch { }
        }
        private static Dictionary<string, PerfProfile> ScanPerfProfiles()
        {
            var map = new Dictionary<string, PerfProfile>(StringComparer.OrdinalIgnoreCase);
            foreach (MethodBase m in Harmony.GetAllPatchedMethods())
            {
                if (m == null) continue;
                Patches info = Harmony.GetPatchInfo(m);
                if (info == null) continue;
                string cat = PerfHotspotCategory(m);
                foreach (Patch p in info.Prefixes) AccumulatePerfProfile(map, m, cat, p, true);
                foreach (Patch p in info.Transpilers) AccumulatePerfProfile(map, m, cat, p, true);
                foreach (Patch p in info.Postfixes) AccumulatePerfProfile(map, m, cat, p, false);
                foreach (Patch p in info.Finalizers) AccumulatePerfProfile(map, m, cat, p, false);
            }
            return map;
        }
        // F04：本判据只决定第2层点名名单，不单独产生 InspectEffects 豁免（豁免须静态/元数据强命中叠加）。
        private static bool PerfProfileStrong(PerfProfile p)
        {
            return p != null && p.Total >= PerfProfileMinTotalPatches
                && p.HotspotCategories.Count >= PerfProfileMinHotspotCategories
                && p.HotspotPatches >= PerfProfileMinHotspotPatches
                && p.Total > 0 && (double)p.Intercept / p.Total >= PerfProfileMinInterceptRatio;
        }
        private static bool PerfProfileWeak(PerfProfile p)
        {
            return p != null && p.Total >= 2 && p.HotspotCategories.Count >= 1
                && p.Total > 0 && (double)p.Intercept / p.Total >= PerfProfileMinInterceptRatio;
        }
        private static object PerfModMetaObject(ModContentPack pack)
        {
            try { if (pack != null) { object meta = pack.ModMetaData; if (meta != null) return meta; } } catch { }
            return pack;
        }
        private static bool PerfOwnerMatchesMod(PerfProfile prof, object mod)
        {
            try
            {
                if (prof == null || mod == null) return false;
                string ownerN = NormalizePerfText(prof.Owner);
                string pkgN = NormalizePerfText(PerfReflectText(mod, "PackageId"));
                if (ownerN.Length >= 4 && pkgN.Length >= 4 && (ownerN == pkgN || ownerN.IndexOf(pkgN, StringComparison.OrdinalIgnoreCase) >= 0 || pkgN.IndexOf(ownerN, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
                string nameN = NormalizePerfText(PerfReflectText(mod, "Name"));
                foreach (string asm in prof.Assemblies)
                {
                    string asmN = NormalizePerfText(asm);
                    if (asmN.Length >= 4 && nameN.Length >= 4 && (asmN == nameN || asmN.IndexOf(nameN, StringComparison.OrdinalIgnoreCase) >= 0 || nameN.IndexOf(asmN, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
                    if (asmN.Length >= 4 && pkgN.Length >= 4 && (asmN == pkgN || asmN.IndexOf(pkgN, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
                }
            }
            catch { }
            return false;
        }
        private static string PerfProfileSummary(PerfProfile p)
        {
            if (p == null) return "";
            int pct = p.Total > 0 ? (int)(100.0 * p.Intercept / p.Total) : 0;
            return "Harmony补丁统计：热点" + p.HotspotCategories.Count + "类/" + p.HotspotPatches + "处，Prefix/Transpiler占比" + pct + "%（共" + p.Total + "补丁）";
        }
        private static void AppendPerfFindings(List<string> names, IEnumerable<ModContentPack> running)
        {
            try
            {
                if (running == null) return;
                var packs = new List<ModContentPack>();
                foreach (ModContentPack p in running) if (p != null) packs.Add(p);
                Dictionary<string, PerfProfile> profiles = null;
                try { profiles = ScanPerfProfiles(); } catch { profiles = null; }
                // F04：强画像单独不再写入 FlaggedPerfOwners（豁免集）——仅在下方余留名单中点名，
                // InspectEffects 豁免须叠加第1层静态命中或第3层元数据强命中（见 IsFlaggedPerfPatch）。
                var extra = new List<string>();
                foreach (ModContentPack pack in packs)
                {
                    object mod = PerfModMetaObject(pack);
                    string pkg = PerfReflectText(mod, "PackageId");
                    if (string.IsNullOrEmpty(pkg)) pkg = PerfReflectText(pack, "PackageId");
                    if (string.IsNullOrEmpty(pkg) || FlaggedPerfPackageIds.Contains(pkg) || Own(pkg)) continue;
                    PerfProfile prof = null;
                    if (profiles != null)
                        foreach (KeyValuePair<string, PerfProfile> kv in profiles)
                            if (PerfOwnerMatchesMod(kv.Value, mod)) { prof = kv.Value; break; }
                    bool harmonyDep;
                    int score = ScoreModMeta(mod, out harmonyDep);
                    // F05：3 分线只认弱画像佐证；Harmony 依赖已计入 score 的 1 分，但不再单独作佐证放行（harmonyDep 仅供下方点名文案标注）。
                    bool flagged = score >= PerfMetaFlagScore || (score >= PerfMetaWithSupportFlagScore && PerfProfileWeak(prof));
                    if (!flagged) continue;
                    FlaggedPerfPackageIds.Add(pkg);
                    // F04：此 owner 系元数据强命中（score≥4，或 3 分＋弱画像）后才写入豁免集，强画像单独不写入。
                    if (prof != null) FlaggedPerfOwners.Add(prof.Owner);
                    string nm = PerfReflectText(mod, "Name");
                    if (string.IsNullOrEmpty(nm)) nm = pkg;
                    if (prof != null ? !IsCeCoexistenceOwner(prof.Owner) : (!IsCeCoexistencePackage(pkg) && !IsCeCoexistencePackage(nm)))
                        extra.Add(nm + " / " + pkg + (prof != null ? "（" + PerfProfileSummary(prof) + "）" : "（元数据得分" + score + (harmonyDep ? "，Harmony依赖+1" : "") + "）"));
                }
                // F04：强画像余留名单仅点名（extra），不写入 FlaggedPerfOwners——单独画像不产生 InspectEffects 豁免。
                if (profiles != null)
                    foreach (KeyValuePair<string, PerfProfile> kv in profiles)
                    {
                        if (!PerfProfileStrong(kv.Value)) continue;
                        bool modNamed = false;
                        foreach (ModContentPack pack in packs)
                        {
                            object mod = PerfModMetaObject(pack);
                            string pkg = PerfReflectText(mod, "PackageId");
                            if (string.IsNullOrEmpty(pkg)) pkg = PerfReflectText(pack, "PackageId");
                            if (!string.IsNullOrEmpty(pkg) && FlaggedPerfPackageIds.Contains(pkg) && PerfOwnerMatchesMod(kv.Value, mod)) { modNamed = true; break; }
                        }
                        if (!modNamed && !IsCeCoexistenceOwner(kv.Key)) extra.Add(kv.Key + "（" + PerfProfileSummary(kv.Value) + "）");
                    }
                DiagnosticHighPatchModsNote = extra.Count == 0 ? "" : PurifyUiText("高补丁密度第三方Mod参考（仅提示、非冲突判定）：" + string.Join("；", extra.ToArray()));
            }
            catch { }
        }
        private static void NotePerfOwner(string owner, PerfProfile prof, bool isStaticPopup)
        {
            try
            {
                if (string.IsNullOrEmpty(owner)) return;
                if (isStaticPopup)
                {
                    if (!PerfPopupNames.Contains(owner)) PerfPopupNames.Add(owner);
                    RebuildPerformanceNotice();
                    return;
                }
                if (IsCeCoexistenceOwner(owner)) return;
                string entry = owner + (prof != null ? "（" + PerfProfileSummary(prof) + "）" : "");
                if (DiagnosticHighPatchModsNote.IndexOf(owner, StringComparison.OrdinalIgnoreCase) >= 0) return;
                DiagnosticHighPatchModsNote = DiagnosticHighPatchModsNote.Length == 0
                    ? PurifyUiText("高补丁密度第三方Mod参考（仅提示、非冲突判定）：" + entry)
                    : PurifyUiText(DiagnosticHighPatchModsNote + "；" + entry);
            }
            catch { }
        }
        private static bool IsFlaggedPerfPatch(Patch patch)
        {
            try
            {
                if (patch == null || string.IsNullOrEmpty(patch.owner) || Own(patch.owner)) return false;
                if (FlaggedPerfOwners.Contains(patch.owner) || FlaggedPerfPackageIds.Contains(patch.owner)) { NotePerfOwner(patch.owner, null, StaticPerfPackageIds.Contains(patch.owner)); return true; }
                string ownerN = NormalizePerfText(patch.owner);
                if (ContainsAnyPerfFragment(ownerN, PerfStrongFragments)) { FlaggedPerfOwners.Add(patch.owner); NotePerfOwner(patch.owner, null, true); return true; }
                string asmName = "";
                try
                {
                    MethodInfo pm = patch.PatchMethod;
                    if (pm != null && pm.DeclaringType != null && pm.DeclaringType.Assembly != null)
                        asmName = pm.DeclaringType.Assembly.GetName().Name ?? "";
                }
                catch { asmName = ""; }
                if (!string.IsNullOrEmpty(asmName) && ContainsAnyPerfFragment(NormalizePerfText(asmName), PerfStrongFragments))
                { FlaggedPerfOwners.Add(patch.owner); NotePerfOwner(patch.owner, null, true); return true; }
                if (!PerfScanDone) return false;
                if (PerfAssessedOwners.Contains(patch.owner)) return false;
                PerfProfile prof = null;
                try
                {
                    Dictionary<string, PerfProfile> map = GetPerfProfilesCached();
                    PerfProfile tmp;
                    if (map.TryGetValue(patch.owner, out tmp)) prof = tmp;
                }
                catch { return false; }
                PerfAssessedOwners.Add(patch.owner);
                // F04：强画像单独不豁免——只点名（NotePerfOwner），返回 false 让 InspectEffects 照常走合同 Block；
                // 豁免须由上方已写入 FlaggedPerfOwners/FlaggedPerfPackageIds 的静态名单、强片段或元数据强命中佐证。
                if (PerfProfileStrong(prof)) NotePerfOwner(patch.owner, prof, false);
                return false;
            }
            catch { return false; }
        }
        private static void AssemblyArrived(object sender, AssemblyLoadEventArgs e)
        { if (!internalWrite && !shuttingDown) Interlocked.Increment(ref revision); }
        public static void Block(ModuleState s, string reason) { BlockWithKind(s, reason, BlockKind.Hard); }
        // 结构化阻断码入口：先复用既有 BlockWithKind，再覆写 BlockCode（普通阻断 BlockCode 留空）。
        internal static void BlockWithCode(ModuleState s, string code, string reason, BlockKind kind)
        {
            BlockWithKind(s, reason, kind);
            if (s != null) s.BlockCode = code ?? "";
        }
        internal static void BlockWithKind(ModuleState s, string reason, BlockKind kind)
        {
            if (s == null) return;
            reason = string.IsNullOrEmpty(reason) ? "" : reason.Replace("\r\n", "\n").Replace("\r", " ").Replace("\n", " ‖ ");
            s.Active = false;
            lock (Sync)
            {
                if (s.Blocked)
                {
                    if (kind == BlockKind.Hard && s.BlockSeverity != BlockKind.Hard)
                    {
                        s.BlockSeverity = BlockKind.Hard;
                        s.Reason = reason;
                        s.RefreshLabel();
                    }
                    return;
                }
                // R10-S2-B02：同轮 Adjudicate 已落的共存类别码不得被通用 Block 收口误清（INV-P6/P10）。
                if (s.BlockCode != "COEXIST_BLOCK" && s.BlockCode != "COEXIST_YIELD") s.BlockCode = "";
                s.BlockSeverity = kind;
                if (kind == BlockKind.Soft) s.SoftBlockReason = reason ?? "";
                
                //   所以生产路径下同一 (site,module,detail) 键的事件 **n 恒为 1**，
                //   「同键 3600 次 = 1 行、n=3600」的约定在生产路径上**达不到**。
                //   按既定方案的第二条做法：不改守卫（改它会动 Gate.Block 原有语义），
                //   而是把这个度量约定写成代码注释 + 首行 ev_block_n_caveat 字段，**不许留成隐性事实**。
                
                //   能拿到 n=1000；生产里同一 ModuleState 实例只会记一次。
                s.Blocked = true; s.Reason = reason;
                
                //   降级事件是一次全局改动，不是 51 份插桩。放在去重守卫**之后**：
                //   生产路径同一 ModuleState 只 Block 一次 ⇒ BlockSlot 也只 +1，与
                //   与上面 F5 注释记的「事件 n 恒为 1」是同一约定，不虚报次数。
                //   未登记的 Id 取不到槽 ⇒ 不计数（SlotOutOfRange 另有专门的越界计数）。
                if (Probe.S2SlotsReady) { int bslot = ModuleProbe.IndexOf(s.Id); if (bslot >= 0) ModuleProbe.BlockSlot(bslot); }
                
                // 不是 51 份插桩。事件走独立小环 + 按键去重，绝不挤帧行的 LineChars=512 预算。
                // B0 只**登记**事件，本方法原有语义一字未改（Active=false / Blocked / 理由 / 信件流程全不变）。
                
                //   原先 NoteBlock 抛出（TypeInitializationException / InvalidOperationException）会穿透
                //   Gate.Block，把「诊断失灵」变成「模块不可用」。**编译/加载期硬炸保留**
                //   （ModuleProbe 静态构造 + SelfCheck 抛，B0-6 依赖它），这里只放宽运行期咽喉这一处。
                //   计数放在 Probe 而非 ModuleProbe：静态构造已炸时 ModuleProbe 的任何静态成员都读不到。
                try { ModuleProbe.NoteBlock(s.Id, reason); }
                catch { Probe.S2EvNoteFailed++; }
                // N11 停用时保留拒载、理由与解除流程，只免降级信。
                // NoYieldLetterModule 控制另一条让渡信路径，改它不能消除这里的开机信。
                s.LetterPending = s.Id != "N11";
                s.ReleasePending = true; s.RefreshLabel();
            }
        }
        public static void StopAll(string reason) { foreach (ModuleState s in Modules) BlockWithKind(s, reason, BlockKind.Hard); }
        /// <summary>把异常压成一行可读的诊断文本：类型 + Message + 最多 3 层内层异常。
        /// <para>为什么必须存在：全项目有 165 处 catch 记点过去只写 e.GetType().Name，把 Message 与
        /// 内层异常整条丢掉。实机后果是 N2 只留下「挂载失败：HarmonyException」六个字，而真正的
        /// 起因在第三层（HarmonyException → TargetInvocationException → 真实异常），现场无从查起。
        /// 本方法下面这两处 e.GetType().Name 是原语，**不得**再被批量替换成 Desc，否则自我递归。
        /// <para>两个数字的统计定义（改动时按此复算，别只信这里的数）：
        ///   · 165 = 本方法 Desc( 的调用点数（可用 `git grep -c 'Gate\.Desc('` 复核）。
        ///   · 263 = 全仓 catch 子句总数，算法必须写明才能复现：**先剥掉注释与字符串/字符字面量，
        ///     再整文件匹配** \bcatch\b，得 263 = 182 个 `catch (` + 81 个裸 `catch {`。
        
        ///   · 之所以写配方而不只写数：裸数字一旦定义不明就会腐烂，本项目已因此错过多轮。</para>
        /// <para>两条硬约束，改动时不得违反：
        /// ① 必须去掉换行——s.Reason 会按「每模块一行」写进 diagnostic.txt，消息里带 \n 会把
        /// [modules] 段的行结构撑坏，整份诊断的解析约定随之失效；
        /// ② 必须截断——同一条理由还会进设置页 UI 与探针日志；设置页按换行排版、不限长，
        
        /// 并不存在，全仓唯一的 64KiB 校验在 SettingsUI 的 Import() 里，是配置导出 XML 的导入校验）。
        
        ///   给 SettingsUI.cs 加行后行号就漂了，而「补上新行号」这个动作本身会在下次改动时再次失效。
        ///   故最终形态是**只按方法名引用，一个行号都不写**。行号锚点是缺陷源，不是某几行写错了。</para>
        
        /// （emoji、某些符号）时，若高代理正好落在 max 上，Substring 会切出**未配对代理项**，
        /// 写出时降级成 U+FFFD（写盘走 AtomicWrite 的 new UTF8Encoding(false)，不抛），但显示成乱码。
        /// 故截断前先探一位：是低代理就回退一格。</para></summary>
        public static string Desc(Exception e, int max = 220)
        {
            if (e == null) return "(无异常对象)";
            string s = null;
            for (int i = 0; e != null && i < 3; i++)
            {
                s = (s == null) ? e.GetType().Name : s + " ‖ 内层 " + e.GetType().Name;
                string msg = e.Message;
                if (!string.IsNullOrEmpty(msg)) s = s + ": " + msg;
                e = e.InnerException;
            }
            if (e != null) s = s + " ‖ （更深的内层异常已省略）";
            s = s.Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length <= max) return s;
            
            // 若截断点落在低代理项上，说明前一位高代理被切走、切出的是未配对代理项 ⇒ 回退一格。
            int cut = max;
            if (cut > 0 && cut < s.Length && char.IsLowSurrogate(s[cut])) cut--;
            return s.Substring(0, cut) + "…（已截断）";
        }
        // T15 E2: Passive verdict cache keyed by (method, kind); DynamicMethod excluded (computed directly).
        private static readonly Dictionary<MethodInfo, Dictionary<string, bool>> PassiveCache =
            new Dictionary<MethodInfo, Dictionary<string, bool>>();
        private static bool Passive(MethodInfo method, string kind)
        {
            if (method == null) return false;
            bool cacheable = !(method is System.Reflection.Emit.DynamicMethod);
            if (cacheable)
            {
                lock (Sync)
                {
                    Dictionary<string, bool> byKind;
                    bool hit;
                    if (PassiveCache.TryGetValue(method, out byKind) && byKind.TryGetValue(kind ?? "", out hit)) return hit;
                }
            }
            bool verdict = PassiveCore(method, kind);
            if (cacheable)
            {
                lock (Sync)
                {
                    Dictionary<string, bool> byKind;
                    if (!PassiveCache.TryGetValue(method, out byKind)) { byKind = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); PassiveCache[method] = byKind; }
                    byKind[kind ?? ""] = verdict;
                }
            }
            return verdict;
        }
        private static bool PassiveCore(MethodInfo method, string kind)
        {
            if (method == null || !method.IsStatic || method.ContainsGenericParameters ||
                method.DeclaringType == null || method.DeclaringType.TypeInitializer != null) return false;
            MethodBody body = method.GetMethodBody();
            if (body == null || body.ExceptionHandlingClauses.Count != 0) return false;
            byte[] code = body.GetILAsByteArray().Where(b => b != 0).ToArray();
            if (method.ReturnType == typeof(void)) return code.Length == 1 && code[0] == 0x2a;
            return kind.Equals("prefixes", StringComparison.OrdinalIgnoreCase) && method.ReturnType == typeof(bool) &&
                code.Length == 2 && code[0] == 0x17 && code[1] == 0x2a;
        }
        private static string HostHashOf(Patch patch)
        {
            try
            {
                if (patch == null || patch.PatchMethod == null || patch.PatchMethod.DeclaringType == null) return null;
                string loc = patch.PatchMethod.DeclaringType.Assembly.Location;
                string h;
                if (!HostHashCache.TryGetValue(loc, out h))
                {
                    long _tsHash = System.Diagnostics.Stopwatch.GetTimestamp();
                    try { h = Hash(loc); } catch { h = null; }
                    HashTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsHash;
                    if (h != null) HostHashCache[loc] = h;
                }
                return h != null ? h.Substring(0, 8) : null;
            }
            catch { return null; }
        }
        
        // 静态形状验证——机械 IL 判定，非信任放行。仅对 postfix 生效（原体已执行完毕，postfix
        // 不写任何东西则不可能改变原方法语义——最坏情形是它读了旧值做观测记录）。
        
        
        // 同时拦住属性写回与集合写入（观测型补丁不需要这些）；⑤ 无异常处理子句（与 Passive 相同）。
        
        // 诊断可观测：ObservationYield 计数（按模块）+ 每宿主首遇一行日志；导出经 Gate.Summary。
        private static readonly System.Collections.Generic.Dictionary<string, int> ObservationYield =
            new System.Collections.Generic.Dictionary<string, int>();
        private static readonly HashSet<string> ObservationLogged = new HashSet<string>();
        // 观测后判定的方法级一次性缓存：方法体运行期不变，判定结果（含 false）按方法签名缓存，
        // 避免同一补丁在审计轮询与挂载观察路径上重复走 IL 解析。
        private static readonly System.Collections.Generic.Dictionary<string, bool> ObservationVerdictCache =
            new System.Collections.Generic.Dictionary<string, bool>();
        
        // 判据只看【被调方的名字】，不看被调方的方法体——一层同名包装即可绕过。一手实证（AlienRace 1.5/1.6 同形）：
        
        //     -> call AlienComp::RegenerateAddonGraphicsWithCondition(Pawn, HashSet<Type>)   // 名字既非 set_ 也非集合写名 -> 旧判据放行
        //       -> call AlienComp::RegenerateAddonGraphicsWithCondition(HashSet<Type>)
        //         -> call GenCollection::AddRange(...) + Application::add_onBeforeRender(...)
        //           -> 重新生成义体外挂图形、改写 comp.regenerateTypes（真写语义）
        // 该 dll 侧另有 RigorMortis / CeleTech.Base 同挡 R10，净收益本就为 0，故按「不可信判据换零收益」改严。
        // 本版新增条件（与 33 代本体判据并列，fail-closed）：
        //   ⑥ add_/remove_ 事件订阅 = 写共享状态 -> 拦（本体与被调方同一判据）；
        
        
        // 关键设计：33 代「同程序集 / mscorlib 泛型集合写 = 自家簿记」的软豁免【只在本体成立】，下钻进被调方后不再适用
        
        // 只查一层被调方方法体是抓不到的，必须一路下钻到 HashSet<Type>::Add。
        // ⑨ 解不出方法体（extern / abstract / 动态方法）-> 拦：宁可错拦，不放行不可证者。
        private const int CalleeMaxDepth = 4;
        private const int CalleeMaxMethods = 64;
        // 只读停靠表：证明无写入即止，不下钻。只收日志与纯字符串/原语——观测补丁的正当副作用。
        // Verse.Log 的方法名经 Cecil 实测（Message/Message(Object)/Warning/Error/WarningOnce/ErrorOnce）；
        // 刻意不收 Log::Clear / Log::LockMessages / Log::PostMessage（那三个是写）。
        private static readonly HashSet<string> ReadOnlySinks = new HashSet<string>(StringComparer.Ordinal)
        {
            "Verse.Log::Message", "Verse.Log::Warning", "Verse.Log::Error",
            "Verse.Log::WarningOnce", "Verse.Log::ErrorOnce",
            "UnityEngine.Debug::Log", "UnityEngine.Debug::LogWarning", "UnityEngine.Debug::LogError",
            "UnityEngine.Debug::LogFormat", "UnityEngine.Debug::LogWarningFormat", "UnityEngine.Debug::LogErrorFormat",
            "System.Console::Write", "System.Console::WriteLine",
            "System.String::Concat", "System.String::Format", "System.String::Join",
            "System.String::IsNullOrEmpty", "System.String::IsNullOrWhiteSpace",
            "System.Object::ToString", "System.String::ToString",
            // S1-④(G4)：CalleeWriteFree 链到 GetTypeFromHandle 时 fail-closed，误伤纯读。
            // 判据按【DeclaringType】——ReadOnlyTarget 用 dt.FullName + "::" + 名 查表，
            // 故本条只命中同名的那一个类型，不会把另一个类型的同名转发顺带放过。
            
            //   宿主 mscorlib（sha256 62ea68da…f5fcfe9，即 R12 已钉住的那一份，元数据直读）中
            //   **根本不存在** System.Object::GetTypeFromHandle（Public|NonPublic 全扫 0 命中）；
            //   只有 System.Type::GetTypeFromHandle（Public,Static,IL,rva=293399）与
            //   System.Type::internal_from_handle（Private,InternalCall,rva=0）。
            //   按 System.Object 加白名单 = 永不匹配的死条目，G4 不会被修好。
            //   故两条都写：System.Type:: 是实测唯一能命中的那条（S1-④ 标题本身写的也是
            //   “Type::GetTypeFromHandle”）；System.Object:: 保留原文，若将来宿主换了确有该成员的
            //   BCL 也能命中。
            // 只读性成立：RuntimeTypeHandle -> Type 是纯转换，无任何共享状态写入。
            
            "System.Type::GetTypeFromHandle", "System.Object::GetTypeFromHandle",
            "System.Math::Abs", "System.Math::Max", "System.Math::Min", "System.Math::Round",
        };
        // 只读判定（本体与下钻共用）：读取器/运算符前缀，或钉定停靠表命中。
        internal static bool ReadOnlyTarget(MemberInfo mi2)
        {
            if (mi2 == null) return false;
            string nm = mi2.Name;
            if (nm.StartsWith("get_", StringComparison.Ordinal) || nm.StartsWith("op_", StringComparison.Ordinal)) return true;
            Type dt = mi2.DeclaringType;
            return dt != null && dt.FullName != null && ReadOnlySinks.Contains(dt.FullName + "::" + nm);
        }
        
        // 手写清单漏一条就整体错位（33 代「统一单循环步进」要根除的正是那类缺陷），故此处改为反射生成。
        private static readonly int[] IlStep = BuildIlStep();
        private static int[] BuildIlStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int b1 = (v >> 8) & 0xFF;
                // 推导整体搬进 IlStepReflective()：构造表与自校验 IlStepSelfCheck() 共用
                // **同一个**推导函数。否则校验逻辑会和构造逻辑各自漂移，校验就成了摆设
                // （这正是 r7 之前长度表「裸奔」的结构性原因：没有任何东西校验它）。
                
                
                
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = IlStepReflective(oc);
            }
            // 双字节 InlineNone 四条（localloc/refanytype/cpblk/initblk）的操作数全在求值栈上、
            // 指令流内无操作数字节，真实宽度即 2 字节；IlStepReflective 按 2+0 推导正确，不再硬钉。
            // 此前按「带操作数」误钉 6/14 会让 IlLength 在含这四条的字节流上错位（P106-A-001）。
            // 其余条目仍全部由反射生成，不回退成手写清单；IlStepSelfCheck 逐格断言表内==反射推导。
            return t;
        }
        
        internal static int IlLength(byte[] il, int i)
        {
            int op = il[i];
            if (op == 0x45)                                            
            {
                if (i + 5 > il.Length) return -1;
                int n = BitConverter.ToInt32(il, i + 1);
                if (n < 0 || n > (il.Length - i - 5) / 4) return -1;
                return 5 + 4 * n;
            }
            if (op == 0xFE) { if (i + 1 >= il.Length) return -1; op = 256 + il[i + 1]; }
            int len = IlStep[op];
            return len <= 0 ? -1 : len;
        }
        
        
        // 各写各的字面量，是「本体/下钻不对称」缺陷的源头。r4 把它焊成**一个方法**：
        // 两侧都只调 IlWritesMemory(il, i)，判据字面等价。**不动这个结构**，只换表的**语义**。
        //
        
        
        
        // 这与本文件**自己写下的契约**矛盾——CalleeWriteFree 的方法注释写明
        
        // 本地槽与当帧求值栈按定义**不是**共享状态：它们只在本帧内存活，调用方看不见。
        
        
        
        
        
        //
        // ── 语义补全（反射核对后补齐）──────────────────────────────────────────
        // 本表**不完整**：只在【当前语料】上验证过，没有按语义穷举 [System.Reflection.Emit.OpCodes]，
        // 于是漏了 3 条**真共享状态写**。已独立反射核对全部 226 个字段。
        
        
        
        
        
        
        //   callee 可以落在 mscorlib / System.Core / 第三方程序集，不只是 Assembly-CSharp；
        //   「在本程序集命中 0」**证不出**「写集不需要它」。
        //   ⇒ 判据按**语义**完备，**不按当前语料出现频次裁剪**。三条按区间外的孤点显式枚举入表。
        //
        // 【表内 = 共享状态写】权威值由 [System.Reflection.Emit.OpCodes] 反射校对。
        
        
        
        
        
        
        
        
        
        
        
        //       详见下方常量与 KnownStindLoDeviation() 的结案记录。
        
        
        
        
        
        //
        // 【表外 = 本地槽 / 当帧栈 / 纯读 / 控制流】**两侧同时**排除。
        
        
        
        
        
        
        
        
        
        
        //
        
        
        
        
        
        
        //   r7 用两件事同时钉死它：mustNotBe 加 "Ldind_Ref"（反射负向锚点），mustBe 里再加正向锚点。
        
        //
        
        
        
        
        
        
        
        //   代价：确实只做栈分配、别无他事的观察 postfix 会被多拦（保守方向，与改前行为一致）。
        // ── 表内常量（真共享状态写）──────────────────────────────────────────────────────────
        private const byte FeStarg    = 0x0B;   
        private const byte FeLocalloc = 0x0F;   
        private const byte FeInitobj  = 0x15;   
        private const byte FeCpblk    = 0x17;   
        private const byte FeInitblk  = 0x18;   // initblk
        private const byte StargS     = 0x10;   
        
        
        
        
        
        
        //   该常量**只登记、不改数值**，偏差方向是**保守**的
        
        //     这是**放宽**，依据是上面这份反射事实。
        private const byte StindLo    = 0x51;   
        private const byte StindHi    = 0x57;   
        
        //   目标地址是入参、调用前就已存在 ⇒ 写共享状态。方向是 **fail-open**（含它的方法本该判为写、却被漏判）。
        
        
        //   ⚠ 暴露面实测（r8 普查，读数器合格、走步越界剔除 0）：Assembly-CSharp 命中 **0** 个方法，
        //     全部 108 个 Managed\*.dll 合计 **0** 次。**这是潜伏缺口，不是当前活的 fail-open**。
        //     但 CalleeWriteFree 会下钻到 mod / 第三方程序集，不得据本语料推断全局为零。
        private const byte Cpobj      = 0x70;   
        private const byte Stfld      = 0x7D;   
        private const byte Stsfld     = 0x80;   
        private const byte Stobj      = 0x81;   
        private const byte StelemI    = 0x9B;   
        private const byte StelemLo   = 0x9C;   
        private const byte StelemHi   = 0xA2;   
        private const byte StelemT    = 0xA4;   
        private const byte StindI     = 0xDF;   
        // ── 表外常量（本地槽 / 当帧栈）——**不是**删掉了事，是登记成「必须不在表里」的负向锚点，
        //    供 IlStoreSelfCheck 逐条反向对撞，证明它们确实被排除。───────────────────────────────
        private const byte FeLdloc    = 0x0C;   
        private const byte FeLdloca   = 0x0D;   
        private const byte FeStloc    = 0x0E;   
        private const byte Ldloc0     = 0x06;   
        private const byte Ldloc3     = 0x09;   
        private const byte Stloc0     = 0x0A;   
        private const byte Stloc3     = 0x0D;   
        private const byte LdlocS     = 0x11;   
        private const byte LdlocaS    = 0x12;   
        private const byte StlocS     = 0x13;   
        
        
        //   这条断言的前提经 r6 实测证伪、r7 再次用 GetField 确认命中。
        //   ⇒ 它**不需要**特例断言：把 "Ldind_Ref" 写进 mustNotBe 即可，Collide() 现成可用。
        
        //   Ldind_Ref 的登记位，语义与上面的 Ldloc / Stloc 等负向锚点**同一类**。
        private const byte LdindRef   = 0x50;   
        // ==========================================================================
        
        // ==========================================================================
        //
        // 【为什么要有这两张清单】失败形态是「人想到哪条补哪条」
        // +「具名锚点自校验（mustBe/mustNotBe）」。锚点只能证明**我列的都对**，
        // 证不出**我没漏的**：把 Cpobj 加进写集，IlStoreSelfCheck 照样返回 OK
        // （这正是投毒测试观察到的现象）。所以判据从「具名核对」升级为
        // 「**穷举分类**」：把 typeof(OpCodes) 的 226 个字段**逐个**判给 Writes 或
        // NotWrites 两者之一，漏一个就把它的名字列进返回串。下一个 Cpobj 溜不过来了。
        //
        // 【分类判据（唯一标准，按 ECMA-335 语义，不按名字前缀、不按语料频次）】
        //   Writes（共享状态写）= 把一个值存进一个**调用前就已存在**、因而可能与他人
        //     共享或被调用方观察到的存储位置。
        
        
        //     自己刚造出来的对象，写进去的也是那个新对象，它在离开本方法前不与他人
        //     共享，故不按本判据计入（若将来判据要改，这三行必须同步改清单）。
        
        
        
        
        //
        // ⚠ 下方每条都只写**名字**；语义依据写在各自**家族**的家族注释里，
        //   并由 IlStoreClassificationCheck 的穷举断言**逐条强制**：谁没被归类立刻响。
        private static readonly string[] IlWrites = {
            "Starg",   
            "Localloc",   
            "Initobj",   
            "Cpblk",   
            "Initblk",   
            "Starg_S",   
            "Stind_Ref",   
            "Stind_I1",   
            "Stind_I2",   
            "Stind_I4",   
            "Stind_I8",   
            "Stind_R4",   
            "Stind_R8",   
            "Cpobj",   
            "Stfld",   
            "Stsfld",   
            "Stobj",   
            "Stelem_I",   // 9B  写数组元素，数组是堆上共享对象（ECMA III.2.8）
            "Stelem_I1",   
            "Stelem_I2",   
            "Stelem_I4",   
            "Stelem_I8",   
            "Stelem_R4",   
            "Stelem_R8",   
            "Stelem_Ref",   
            "Stelem",   
            "Stind_I",   
        };
        private static readonly string[] IlNotWrites = {
            // --- 本帧局部变量槽：调用方看不见，只在本帧内存活
            "Ldloc_0", "Ldloc_1", "Ldloc_2", "Ldloc_3", "Stloc_0", "Stloc_1", "Stloc_2", "Stloc_3", "Ldloc_S",
            "Ldloca_S", "Stloc_S", "Ldloc", "Ldloca", "Stloc",
            
            "Ldarg_0", "Ldarg_1", "Ldarg_2", "Ldarg_3", "Ldarg_S", "Ldarga_S", "Ldarg", "Ldarga",
            // --- 常量与字面量：只压栈
            "Nop", "Ldnull", "Ldc_I4_M1", "Ldc_I4_0", "Ldc_I4_1", "Ldc_I4_2", "Ldc_I4_3", "Ldc_I4_4", "Ldc_I4_5",
            "Ldc_I4_6", "Ldc_I4_7", "Ldc_I4_8", "Ldc_I4_S", "Ldc_I4", "Ldc_I8", "Ldc_R4", "Ldc_R8", "Ldstr",
            "Ldtoken",
            // --- 当帧求值栈整形
            "Dup", "Pop",
            
            "Jmp", "Call", "Calli", "Callvirt", "Newobj", "Box", "Newarr",
            // --- 控制流、返回与异常：只改执行位置或抛异常，不动存储。⚠ 条件分支是 Be*/Bg*/Bl*/Bn*，**不以 Br 开头**（Br 是无条件跳转）
            "Break", "Ret", "Br_S", "Brfalse_S", "Brtrue_S", "Beq_S", "Bge_S", "Bgt_S", "Ble_S", "Blt_S",
            "Bne_Un_S", "Bge_Un_S", "Bgt_Un_S", "Ble_Un_S", "Blt_Un_S", "Br", "Brfalse", "Brtrue", "Beq", "Bge",
            "Bgt", "Ble", "Blt", "Bne_Un", "Bge_Un", "Bgt_Un", "Ble_Un", "Blt_Un", "Switch", "Throw", "Endfinally",
            "Leave", "Leave_S", "Endfilter", "Rethrow",
            // --- 纯算术 / 位运算 / 比较 / 数值转换：只读写当帧求值栈
            "Add", "Sub", "Mul", "Div", "Div_Un", "Rem", "Rem_Un", "And", "Or", "Xor", "Shl", "Shr", "Shr_Un",
            "Neg", "Not", "Conv_I1", "Conv_I2", "Conv_I4", "Conv_I8", "Conv_R4", "Conv_R8", "Conv_U4", "Conv_U8",
            "Conv_R_Un", "Conv_Ovf_I1_Un", "Conv_Ovf_I2_Un", "Conv_Ovf_I4_Un", "Conv_Ovf_I8_Un", "Conv_Ovf_U1_Un",
            "Conv_Ovf_U2_Un", "Conv_Ovf_U4_Un", "Conv_Ovf_U8_Un", "Conv_Ovf_I_Un", "Conv_Ovf_U_Un", "Conv_Ovf_I1",
            "Conv_Ovf_U1", "Conv_Ovf_I2", "Conv_Ovf_U2", "Conv_Ovf_I4", "Conv_Ovf_U4", "Conv_Ovf_I8",
            "Conv_Ovf_U8", "Conv_U2", "Conv_U1", "Conv_I", "Conv_Ovf_I", "Conv_Ovf_U", "Add_Ovf", "Add_Ovf_Un",
            "Mul_Ovf", "Mul_Ovf_Un", "Sub_Ovf", "Sub_Ovf_Un", "Conv_U",
            
            "Ldind_I1", "Ldind_U1", "Ldind_I2", "Ldind_U2", "Ldind_I4", "Ldind_U4", "Ldind_I8", "Ldind_I",
            "Ldind_R4", "Ldind_R8", "Ldind_Ref",
            // --- 字段与元素的**读/取址**：不写
            "Ldfld", "Ldflda", "Ldsfld", "Ldsflda", "Ldlen", "Ldelema",
            
            "Ldelem_I1", "Ldelem_U1", "Ldelem_I2", "Ldelem_U2", "Ldelem_I4", "Ldelem_U4", "Ldelem_I8", "Ldelem_I",
            "Ldelem_R4", "Ldelem_R8", "Ldelem_Ref", "Ldelem",
            
            "Ldobj", "Castclass", "Isinst", "Unbox", "Unbox_Any",
            
            "Refanyval", "Ckfinite", "Mkrefany",
            // --- 指令前缀 / 修饰 / 尺寸查询
            "Arglist", "Unaligned", "Volatile", "Tailcall", "Constrained", "Sizeof", "Refanytype", "Readonly",
            
            "Ldftn", "Ldvirtftn",
            // --- 保留未分配的单字节码（ECMA 附录 C. 未分配）
            "Prefix7", "Prefix6", "Prefix5", "Prefix4", "Prefix3", "Prefix2", "Prefix1", "Prefixref",
            // --- 双字节比较（fe01..fe05）：只比较并压 0/1
            "Ceq", "Cgt", "Cgt_Un", "Clt", "Clt_Un",
        };
        /// <summary>
        
        
        
        /// 断言「表内字节集合 == IlWrites 的精确映射」，两个方向都查（不多、不少）。
        
        
        /// </summary>
        private static string IlStoreClassificationCheck()
        {
            string bad = "";
            HashSet<string> w = new HashSet<string>(IlWrites, StringComparer.Ordinal);
            HashSet<string> nw = new HashSet<string>(IlNotWrites, StringComparer.Ordinal);
            // 清单里写了不存在的字段名（拼错）必须报出来，否则它会静默缩小覆盖面
            foreach (string s in IlWrites) if (OpCodeValue(s) == null) bad += "WRITES_NAME_NOT_A_FIELD:" + s + " ";
            foreach (string s in IlNotWrites) if (OpCodeValue(s) == null) bad += "NOTWRITES_NAME_NOT_A_FIELD:" + s + " ";
            int unclassified = 0, both = 0, fields = 0;
            System.Text.StringBuilder un = new System.Text.StringBuilder();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                fields++;
                bool inW = w.Contains(f.Name), inN = nw.Contains(f.Name);
                if (inW && inN) { both++; bad += "IN_BOTH:" + f.Name + " "; }
                else if (!inW && !inN) { unclassified++; if (un.Length != 0) un.Append(','); un.Append(f.Name); }
            }
            if (unclassified != 0) bad += "UNCLASSIFIED(" + unclassified + ")=[" + un + "] ";
            if (both != 0) bad += "IN_BOTH_COUNT=" + both + " ";
            // 「表内 == IlWrites 的精确映射」：由清单重算期望集合，再与真表双向差集
            bool[] expFe = new bool[256], expOne = new bool[256];
            for (int k = 0; k < IlWrites.Length; k++)
            {
                OpCode? oc = OpCodeValue(IlWrites[k]);
                if (!oc.HasValue) continue;
                int raw = ((ushort)oc.Value.Value) & 0xFFFF;
                if (oc.Value.Size == 2) expFe[raw & 0xFF] = true; else expOne[raw & 0xFF] = true;
            }
            for (int b = 0; b < 256; b++)
            {
                if (IlFeStore[b] != expFe[b]) bad += (expFe[b] ? "FE_MISSING:" : "FE_EXTRA:") + b.ToString("X2") + " ";
                if (IlOneByteStore[b] != expOne[b]) bad += (expOne[b] ? "ONE_MISSING:" : "ONE_EXTRA:") + b.ToString("X2") + " ";
            }
            return bad.Length == 0
                ? "IL_STORE_CLASSIFY_OK fields=" + fields + " writes=" + IlWrites.Length + " notwrites=" + IlNotWrites.Length
                : "IL_STORE_CLASSIFY_FAIL " + bad;
        }
        // ==========================================================================
        
        // ==========================================================================
        //
        // 【为什么分类完备断言不够 —— 这是自指判据的真洞】
        
        //   +「表内字节集合 == IlWrites 的精确映射」。**而 IlWrites/IlNotWrites 本身就是
        //   那份手维护的清单**——它既是判据、又是被审对象，**同源**。
        
        //     加进单字节写集、**同时**把 "Mkrefany" 从 IlNotWrites 移进 IlWrites
        //     （分类仍自洽）⇒ 自校验照样返回 IL_STORE_SELFCHECK_OK。
        //   ⇒ 它证不出「**我列的是对的**」（分类完备那层证不出「我没漏的」，两级都被击穿）。
        //
        // 【本表凭什么不同源】
        //   IlDuals 是**独立手写**的第三张清单。每行只记「族 / 哪一侧 / OpCodes 字段名 /
        //   ECMA 语义依据」，**不引用** IlWrites、**不引用** IlNotWrites、
        //   **不引用** BuildIlOneByteStore/BuildIlFeStore。断言直接查反射出来的真表
        //   IlOneByteStore/IlFeStore。
        //   ⇒ 改写集、或**连分类标签一起改**，只要不动本表，就立刻 FAIL（fail-closed）。
        //   ⇒ 要放行必须**三个来源同时自洽**（真表 / 分类清单 / 本表）。
        //
        // 【断言形态】逐行两条硬断言：写侧**必须**在表内、读/转换侧**必须不在**表内；
        //   再逐族断言那个**对偶关系式**「写侧在表内 **⟺** 读侧不在表内」，
        //   并交叉核对「写侧必须在 IlWrites、读侧必须在 IlNotWrites」（与前两条**独立**）。
        //
        // 【⚠ 未闭合的边界 —— 这一层要靠独立复核清单，产品内自校验到此为止】
        //   本表**仍然是手维护的**。若有人把**本表自身**也一并改成与错误语义自洽
        //   （例如把 Mkrefany 在 IlDuals 里也标成「写」侧，或整族方向倒过来），
        //   三个来源可以同时自洽、自校验**仍会放行**。这一层**产品内自校验到此为止**。
        
        
        //   ⇒ **不许宣称「语义完备已证」。本表只保证「三者不一致时必响」。**
        //
        
        //   上面那句「只保证三者不一致时必响」有一个**已被实测演示**的反面：
        //   **不一致的门是「三处同改」，而「三处同改 + 补一行」是可以自洽的。**
        //   smuggle-add-row 实测构造（三处**全**改）：
        
        //     把 "Add" 从 IlNotWrites 移进 IlWrites（分类标签跟着改，分类仍自洽）；
        
        //   实测结果：**放行**（rows=56），自校验返回 SELFCHECK_OK。
        //   ⇒ 结论：**这条不能由产品内自校验闭合。** 理由是结构性的，不是遗漏：
        //       任何「与源表同源」的自校验，本质上只能证明**几个来源彼此一致**，
        //       **证不出「来源本身是对的」**。三处同改 = 三个来源仍然彼此一致。
        //   ⇒ 唯一有效的缓解是：**独立复核逐行核对从【编译产物】dump 出的对偶清单**
        //       （不是从源码 dump —— 源码与产物在 r9 已被证明可被同样地走私）。
        //       该 dump 由 Core.cs 的 IlMirrorDualText() 从运行中的**编译产物**导出，
        
        //   ⚠ **严禁**在任何地方写「语义完备」「已闭合」「已证明」。本表能证明的只有一件事：
        //       「本表与真表、与分类清单之间没有漂移」。它证明不了「本表列的是对的」。
        //   ⚠ r10 的三条非空门（DualRowsFloor / DualFamiliesFloor / 写集覆盖门）也**堵不住**这一条：
        //       它们防的是「**掉行**」（少一行就响），而 F-4 是「**多行**」（补一行即可自洽）。
        //       这一点写在这里：非空门并不能解决走私问题。
        /// <summary>一条对偶记录：族 / 侧别 / OpCodes 字段名 / ECMA-335 语义依据。</summary>
        private struct IlDualRow
        {
            public readonly string Fam;      // 族名（对偶在**族**层面成立，不要求两侧条数相等）
            public readonly bool IsWrite;    
            public readonly string Name;     // System.Reflection.Emit.OpCodes 的字段名
            public readonly string Why;      // ECMA 语义依据：为什么这一侧是写、那一侧是读（不只写名字）
            public IlDualRow(string fam, bool isWrite, string name, string why)
            { Fam = fam; IsWrite = isWrite; Name = name; Why = why; }
        }
        // 族名常量：写侧与读侧用**同一个** Fam 串，对偶关系就是「同族两侧的互斥」。
        private const string FamPtr    = "ptr-indirect";   // 经托管指针读写
        private const string FamElem   = "array-elem";     // 数组元素
        private const string FamAddr   = "addr-init";      // 地址/初始化
        private const string FamBlock  = "block-init";     // 块初始化（**无对偶**，单列）
        private const string FamField  = "field";          // 字段
        private const string FamLocall = "localloc-exc";   
        
        //   却在 IlDuals 里**既无对偶行也无单列理由**（写侧 25 行 vs IlWrites 27 条，差的就是这两条）。
        private const string FamArg    = "arg-slot";       // 实参槽读写
        // ★ 非空门下限。实测：把 IlDuals **整表清空**仍返回 IL_MIRROR_DUAL_OK
        
        
        private const int DualRowsFloor     = 50;   // ① 行数下限（实测行数见返回串）
        private const int DualFamiliesFloor = 6;    // ② 族数下限（补 FamArg 后实测 7）
        private static readonly IlDualRow[] IlDuals = {
            
            // 语义轴：同一个托管指针地址 addr，一个方向把值**存进去**，另一个方向把它**取出来**。
            
            
            //   读侧只是从 addr 取值压上求值栈 ⇒ 目标存储**不变**。两者天然互斥。
            new IlDualRow(FamPtr, true,  "Stind_Ref", "0x51 stind.ref（ECMA III.2.7.5）：把一个引用**存进** addr 指向的、调用前就已存在的存储位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_I1",  "0x52 stind.i1：把 1 字节值存进 addr 指向的既有位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_I2",  "0x53 stind.i2：把 2 字节值存进 addr 指向的既有位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_I4",  "0x54 stind.i4：把 4 字节值存进 addr 指向的既有位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_I8",  "0x55 stind.i8：把 8 字节值存进 addr 指向的既有位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_R4",  "0x56 stind.r4：把单精度值存进 addr 指向的既有位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_R8",  "0x57 stind.r8：把双精度值存进 addr 指向的既有位置 ⇒ 共享写。"),
            new IlDualRow(FamPtr, true,  "Stind_I",   "0xDF stind.i：把 native int 存进 addr 指向的既有位置 ⇒ 共享写（r6 补入；在 0x51..0x57 区间之外）。"),
            new IlDualRow(FamPtr, false, "Ldind_I1",  "0x46 ldind.i1（ECMA III.2.7）：**读出** addr 处 1 字节有符号值并压栈，**不修改该地址** ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_U1",  "0x47 ldind.u1：同上，无符号 1 字节读。**ECMA 只定义无符号「读」、没有无符号「写」**（stind 一律按目标类型宽度存），故它只有读侧。"),
            new IlDualRow(FamPtr, false, "Ldind_I2",  "0x48 ldind.i2：读出 addr 处 2 字节有符号值压栈，不改地址 ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_U2",  "0x49 ldind.u2：无符号 2 字节读；ECMA 无对应的无符号写 ⇒ 只有读侧。"),
            new IlDualRow(FamPtr, false, "Ldind_I4",  "0x4A ldind.i4：读出 addr 处 4 字节有符号值压栈，不改地址 ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_U4",  "0x4B ldind.u4：无符号 4 字节读；ECMA 无对应的无符号写 ⇒ 只有读侧。"),
            new IlDualRow(FamPtr, false, "Ldind_I8",  "0x4C ldind.i8：读出 addr 处 8 字节有符号值压栈，不改地址 ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_I",   "0x4D ldind.i：读出 addr 处 native int 压栈，不改地址 ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_R4",  "0x4E ldind.r4：读出 addr 处单精度值压栈，不改地址 ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_R8",  "0x4F ldind.r8：读出 addr 处双精度值压栈，不改地址 ⇒ 纯读。"),
            new IlDualRow(FamPtr, false, "Ldind_Ref", "0x50 ldind.ref：**读出** addr 处的引用压栈，不改地址 ⇒ 纯读。r7 已把它移出写集（DEC：StindLo 真下界是 0x51）。"),
            
            
            
            new IlDualRow(FamElem, true,  "Stelem_I",   "0x9B stelem.i：把 native int 存进数组元素槽；数组是堆上共享对象 ⇒ 共享写（r6 补入，在 StelemLo 之下）。"),
            new IlDualRow(FamElem, true,  "Stelem_I1",  "0x9C stelem.i1：把 1 字节值存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem_I2",  "0x9D stelem.i2：把 2 字节值存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem_I4",  "0x9E stelem.i4：把 4 字节值存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem_I8",  "0x9F stelem.i8：把 8 字节值存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem_R4",  "0xA0 stelem.r4：把单精度值存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem_R8",  "0xA1 stelem.r8：把双精度值存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem_Ref", "0xA2 stelem.ref：把引用存进元素槽 ⇒ 共享写。"),
            new IlDualRow(FamElem, true,  "Stelem",     "0xA4 stelem（InlineType）：把任意类型值存进元素槽 ⇒ 共享写（r6 补入，在 StelemHi 之上）。"),
            new IlDualRow(FamElem, false, "Ldelema",    "0x8F ldelema（ECMA III.2.30）：**取**元素**地址**压托管指针，**不写**数组 ⇒ 纯读/转换。**ECMA 无 stelema**，故它无写侧对偶。"),
            new IlDualRow(FamElem, false, "Ldelem_I1",  "0x90 ldelem.i1：**读出**元素值压栈，元素槽不变 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_U1",  "0x91 ldelem.u1：无符号 1 字节元素读；ECMA 无对应的无符号写 ⇒ 只有读侧。"),
            new IlDualRow(FamElem, false, "Ldelem_I2",  "0x92 ldelem.i2：读出元素值压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_U2",  "0x93 ldelem.u2：无符号 2 字节元素读；无对应写 ⇒ 只有读侧。"),
            new IlDualRow(FamElem, false, "Ldelem_I4",  "0x94 ldelem.i4：读出元素值压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_U4",  "0x95 ldelem.u4：无符号 4 字节元素读；无对应写 ⇒ 只有读侧。"),
            new IlDualRow(FamElem, false, "Ldelem_I8",  "0x96 ldelem.i8：读出元素值压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_I",   "0x97 ldelem.i：读出 native int 元素压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_R4",  "0x98 ldelem.r4：读出单精度元素压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_R8",  "0x99 ldelem.r8：读出双精度元素压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem_Ref", "0x9A ldelem.ref：读出引用元素压栈，不改数组 ⇒ 纯读。"),
            new IlDualRow(FamElem, false, "Ldelem",     "0xA3 ldelem（InlineType）：读出任意类型元素压栈，**不改**数组 ⇒ 纯读（r6 已登记为负向锚点）。"),
            // ── 族「地址/初始化」：ECMA III.2.5 / III.2.6 ───────────────────────────────
            // 语义轴：同一族里，写侧都把**值送进一个已存在的地址**；读/转换侧只**从对象里
            
            //   它的名字里带 ref、看着像「写地址」，实际是 O -> &T 的**纯类型转换**。
            new IlDualRow(FamAddr, true,  "Cpobj",     "0x70 cpobj（ECMA III.2.5）：把值类型从装箱对象**拷贝到**目标地址（入参、调用前已存在）⇒ 写共享状态。r8 补入（DEC F-1）。"),
            new IlDualRow(FamAddr, true,  "Stobj",     "0x81 stobj（ECMA III.2.5）：把值类型**写进**一个已存在的地址（入参）⇒ 写共享状态。"),
            new IlDualRow(FamAddr, true,  "Initobj",   "0xFE15 initobj（ECMA III.2.6）：把该类型的**默认值写进**一个已存在的地址（入参）⇒ 写共享状态。"),
            new IlDualRow(FamAddr, false, "Ldobj",     "0x71 ldobj（ECMA III.2.5）：由地址**读出**值类型压栈，**不写**该地址 ⇒ 纯读。cpobj 的天然对偶。"),
            new IlDualRow(FamAddr, false, "Unbox",     "0x79 unbox（ECMA III.2.26）：O -> &T，**产出**指向箱内值的托管指针并压栈，箱内容**不变** ⇒ 纯转换。随后的写由 stind/initobj/cpobj 承担，那几条已全在写集内。"),
            new IlDualRow(FamAddr, false, "Unbox_Any", "0xA5 unbox.any（ECMA III.2.27）：O -> T，取值并做类型检查后压栈，**不写** ⇒ 纯转换。[!] **DEC 表格把它的码值写成 0xC3，那是 ckfinite；本表只按名字反射取值，正确码值 0xA5。**"),
            new IlDualRow(FamAddr, false, "Mkrefany",  "0xC6 mkrefany（ECMA III.2.33）：O -> &T 的**纯转换**，产出托管指针、**不写内存** ⇒ 不在写集。[!] P3d 投毒正是把它塞进写集（且连标签一起改）而放行。"),
            
            new IlDualRow(FamBlock, true, "Cpblk",   "0xFE17 cpblk（ECMA III.2.7）：把一整块值类型内存**拷进**一个已存在的目标地址 ⇒ 共享写。**ECMA 没有对应的「读块」操作码**（读块要由调用方逐字节 ldind 完成），故本族**无天然对偶**，只能单列断言。"),
            new IlDualRow(FamBlock, true, "Initblk", "0xFE18 initblk（ECMA III.2.8）：把一段内存**清零写进**一个已存在的地址 ⇒ 共享写。同样**无对偶读侧**，单列。"),
            
            // 语义轴：同一个字段槽，一个方向**赋值**、另一个方向**取值上栈**。
            new IlDualRow(FamField, true,  "Stfld",  "0x7D stfld（ECMA III.2.5）：把值**写进**对象的字段槽 ⇒ 共享写。"),
            new IlDualRow(FamField, true,  "Stsfld", "0x80 stsfld（ECMA III.2.5）：把值**写进**静态字段；静态存储是全局共享状态 ⇒ 共享写。"),
            new IlDualRow(FamField, false, "Ldfld",  "0x7B ldfld（ECMA III.2.5）：**读出**字段值压栈，字段不变 ⇒ 纯读。stfld 的天然对偶。"),
            new IlDualRow(FamField, false, "Ldsfld", "0x7E ldsfld（ECMA III.2.5）：**读出**静态字段值压栈，字段不变 ⇒ 纯读。stsfld 的天然对偶。"),
            
            new IlDualRow(FamLocall, true, "Localloc", "0xFE0F localloc：ECMA 上**不写任何内存**（只调帧指针），按契约本该排除；**保留**在写集内的唯一理由是 fail-closed——call 收集只认 0x28/0x6F，calli(0x29) 永不下钻，localloc+calli 是一条真口子（详见上方 localloc 专段）。**它没有读侧对偶，本表单列；对偶断言不因它缺对偶而报警。**"),
            
            // 语义轴：同一个**实参槽**（argument slot），一个方向把值**存进去**、另一个方向**取出来**。
            
            //   由实参序号（parameter index）指定的槽属于**调用方**的帧，调用方看得见、也看得见它的改动
            //   ⇒ 按本文件「共享状态写」的定义属真共享写（r5 已确认保留在写集内）。
            
            //   读侧与取址侧都只针对实参（of the argument），**两者都不改槽内容** ⇒ 纯读 / 取址，天然互斥。
            
            //   Assembly-CSharp 实测命中 **439** 个方法，而它在 IlDuals 里没有任何一行，
            
            
            //   ⇒ r10 补齐的同时加了**覆盖门**（见 IlMirrorDualCheck 的 DUAL_WRITE_COVERAGE_MISSING）：
            //     IlWrites 的每一条都必须在本表有同名写侧行，少一条即响。今后这类缺口不再靠人想起来。
            new IlDualRow(FamArg, true,  "Starg",    "0xFE0B starg（ECMA III.2.4，InlineVar）：把值**写进**由实参序号指定的那个槽位；该槽属于**调用方**的帧、调用方可见其改动 ⇒ 共享写。"),
            new IlDualRow(FamArg, true,  "Starg_S",  "0x10 starg.s（ECMA III.2.4，ShortInlineVar）：starg 的单字节短形式，同义同进同出 ⇒ 共享写。"),
            new IlDualRow(FamArg, false, "Ldarg",    "0xFE09 ldarg（ECMA III.2.4）：把实参**读出**压栈，**不改**该槽 ⇒ 纯读。starg 的天然对偶。"),
            new IlDualRow(FamArg, false, "Ldarga",   "0xFE0A ldarga（ECMA III.2.4）：把实参的**地址**压栈，槽内容不变 ⇒ 纯读 / 取址。"),
            new IlDualRow(FamArg, false, "Ldarg_S",  "0x0E ldarg.s：ldarg 的单字节短形式，读出压栈、不改槽 ⇒ 纯读。"),
            new IlDualRow(FamArg, false, "Ldarga_S", "0x0F ldarga.s：ldarga 的单字节短形式，压地址、不改槽 ⇒ 纯读 / 取址。"),
        };
        
        private static bool DualRowInWriteSet(IlDualRow row)
        {
            OpCode? oc = OpCodeValue(row.Name);
            if (!oc.HasValue) return false;
            int raw = ((ushort)oc.Value.Value) & 0xFFFF;    // oc 是 OpCode?，故取两次 .Value
            return oc.Value.Size == 2 ? IlFeStore[raw & 0xFF] : IlOneByteStore[raw & 0xFF];
        }
        /// <summary>
        
        /// 不是 IlWrites/IlNotWrites —— 那两张表既是判据又是被审对象，**同源**，故已被 P3d 投毒实验击穿。
        /// 逐行两条硬断言（写侧必须在表内 / 读转换侧必须不在表内）+ 逐族对偶关系式
        
        /// 返回串恒带未闭合边界声明（见上方注释块与 R9-2）。
        /// </summary>
        private static string IlMirrorDualCheck()
        {
            string bad = "";
            int rows = IlDuals.Length, wRows = 0, rRows = 0, famN = 0, bicondOk = 0, unpaired = 0, pairedFamN = 0;
            for (int k = 0; k < IlDuals.Length; k++)
            {
                IlDualRow row = IlDuals[k];
                // ① Collide() 内部已做：字段存在性 + Size/前缀自洽 + 真表成员性。
                //    写侧 expectInSet=true（不在表内即 FAIL）；读侧 expectInSet=false（在表内即 FAIL）。
                bad += Collide(row.Name, row.IsWrite);
                if (row.IsWrite) wRows++; else rRows++;
                // ② 与分类清单交叉核对（**独立于** ①：即便真表与两张清单被改得自洽，
                //    只要本表说它是读侧，仍然响）
                bool listed = NameIn(row.IsWrite ? IlWrites : IlNotWrites, row.Name);
                if (!listed) bad += "DUAL_CLASS_MISMATCH:" + row.Fam + "/" + (row.IsWrite ? "WRITE:" : "READ:") + row.Name + " ";
            }
            // ③ 逐族：对偶关系式「写侧在表内 ⟺ 读侧不在表内」
            List<string> fams = new List<string>();
            for (int k = 0; k < IlDuals.Length; k++) if (!fams.Contains(IlDuals[k].Fam)) fams.Add(IlDuals[k].Fam);
            famN = fams.Count;
            for (int j = 0; j < fams.Count; j++)
            {
                string fam = fams[j];
                bool wIn = true, rOut = true, wHas = false, rHas = false;
                for (int k = 0; k < IlDuals.Length; k++)
                {
                    IlDualRow row = IlDuals[k];
                    if (!string.Equals(row.Fam, fam, StringComparison.Ordinal)) continue;
                    bool inSet = DualRowInWriteSet(row);
                    if (row.IsWrite) { wHas = true; if (!inSet) wIn = false; }
                    else { rHas = true; if (inSet) rOut = false; }
                }
                if (!wHas) bad += "DUAL_FAMILY_NO_WRITE_SIDE:" + fam + " ";
                // ★ r10（R10-4）**指标诚实度**修正：旧代码里 rOut 初值是 true，
                
                //   它们被错误计进了 bicond-ok 的分母 ⇒ 「bicond-ok=6/6」把「4 族有对偶」
                //   误读成「6 族有对偶」。分母改成**真有读侧的族**，无读侧族单报 unpaired。
                //   ⚠ **门的判定不受本条影响**：门是 bad.Length==0，本改**只动指标、不动门**，
                //     是诚实度修正，**不是**把门放宽。
                if (!rHas) { unpaired++; continue; }  // 无读侧族：不计入 bicond 分母
                pairedFamN++;
                if (wIn && rOut) bicondOk++;          // 对偶关系式成立（仅对有读侧的族计数）
            }
            // ── ★ 三条硬门。任一不满足即 FAIL（fail-closed，类型初始化抛）────────────
            //   ① 行数下限
            if (rows < DualRowsFloor)
                bad += "DUAL_ROWS_TOO_FEW:" + rows + "<" + DualRowsFloor + " ";
            //   ② 族数下限
            if (famN < DualFamiliesFloor)
                bad += "DUAL_FAMILIES_TOO_FEW:" + famN + "<" + DualFamiliesFloor + " ";
            //   ③ 写集覆盖门：IlWrites 的**每一条**都必须在本表里有一条同名**写侧**行。
            //     ⚠ **判据说明（把一条自指判据换成非循环的等价落点）**：
            //       「每族行数下限」无法直接核：但 IlWrites **不带族标签**，
            //       某条目「属于哪一族」只能由 IlDuals 自己定义 ⇒ 按族去比是**自指**的，
            //       任何「本表行数 >= 本表自己推导的期望」都恒真。唯一非循环的落点是**按名字**：
            //       每条写集条目都必须在本表有同名写侧行，少一条即响；再对**总数**做双向等值。
            //       上面那个自指形态的等价物就是 DUAL_FAMILY_NO_WRITE_SIDE（每族至少一个写侧行），
            //       它已在原有的逐族循环里。
            int wCovered = 0;
            for (int k = 0; k < IlWrites.Length; k++)
            {
                bool hit = false;
                for (int j = 0; j < IlDuals.Length; j++)
                    if (IlDuals[j].IsWrite && string.Equals(IlDuals[j].Name, IlWrites[k], StringComparison.Ordinal)) { hit = true; break; }
                if (hit) wCovered++;
                else bad += "DUAL_WRITE_COVERAGE_MISSING:" + IlWrites[k] + " ";
            }
            if (wRows != IlWrites.Length)
                bad += "DUAL_WRITE_ROWS_MISMATCH:duals=" + wRows + "!=writes=" + IlWrites.Length + " ";
            return bad.Length == 0
                ? "IL_MIRROR_DUAL_OK rows=" + rows + " writes=" + wRows + " reads=" + rRows
                  + " families=" + famN + " paired-families=" + bicondOk + "/" + pairedFamN
                  + " unpaired=" + unpaired + "(single-sided-only:block-init+localloc-exc;NOT-in-paired-denominator)"
                  + " write-coverage=" + wCovered + "/" + IlWrites.Length
                  
                  //   **只覆盖过拦方向**（把纯读加进写集 ⇒ 多 BLOCK ⇒ 安全侧）。
                  //   r12 起必须让读它的人**一眼看出两个方向都未闭合**。文案如下，全部 ASCII，
                  //   严禁写成「语义完备 / 已闭合 / 已证明」。
                  + " BOUNDARY=OPEN-BOTH-DIRECTIONS(this-3rd-list-is-still-hand-maintained:"
                  + " an-adversary-who-edits-IlDuals-itself-consistently-would-still-pass;"
                  + " product-selfcheck-stops-here)"
                  + " DIR1-OVERBLOCK-safety-side=put-a-PURE-READ-opcode(e.g.0x58-add)-into-the-byte-table"
                  + " AND-relabel-it-Writes-in-BOTH-IlWrites-and-IlNotWrites"
                  + " AND-append-one-consistent-write-row-for-it-to-IlDuals"
                  + " AND-since-r12-1-also-add-its-name-to-mustBe"
                  + " => all-4-sources-agree => SELFCHECK-STILL-OK"
                  + " => runtime=EXTRA-BLOCK(pure-read-methods-blocked;nothing-wrong-gets-admitted)"
                  + " => r13-MEASURED-on-this-exact-build:the-4-step-version-reproduces-OK;"
                  + " the-OLD-3-step-version-NO-LONGER-reproduces-since-r12-1-because"
                  + " mustBe-covers-IlWrites-now-fails-with-MUSTBE_COVERAGE_MISSING:Add;"
                  + " drop-step-4-and-it-IS-caught;this-line-is-MEASURED-not-hypothetical"
                  + " DIR2-UNDERBLOCK-danger-side=move-one-REAL-shared-write-OUT-of-the-byte-table"
                  + " AND-move-its-anchor-OUT-of-mustBe AND-relabel-it-into-IlNotWrites"
                  + " AND-delete-its-IlDuals-row => every-source-agrees => SELFCHECK-STILL-OK"
                  + " => runtime=FEWER-BLOCK(methods-containing-that-opcode-are-ADMITTED)"
                  + " => measured-0x52-stind.i1-in-Assembly-CSharp:129-methods-CONTAIN-it"
                  + " => of-those-only-72-NET-flip-BLOCK->admitted;the-other-57-still-contain"
                  + " another-write-opcode-so-they-stay-BLOCK(129=hit-method-count,72=net-flip-count)"
                  + " BOTH-DIRECTIONS-NOT-CLOSABLE-BY-PRODUCT-INTERNAL-CHECK=every-product-side-check"
                  + " is-sourced-from-the-same-hand-written-lists,so-no-same-source-check-can-prove"
                  + " the-sources-are-right;and-when-both-sides-lose-the-same-item-the-subset-relation"
                  + " still-holds-hence-no-subset-assertion-can-catch-it"
                  + " r12-added-mustBe-covers-IlWrites=catches-anchor-deleted-while-table-kept"
                  + " (P6/P7/P8)-ONLY;it-canNOT-catch-table+anchor-both-deleted-(P9/Q1);"
                  + " this-line-does-not-claim-it-does"
                  + " MITIGATION=ONLY-independent-review-row-by-row-audit-of-a-dump-taken-from-the"
                  + " COMPILED-ASSEMBLY(not-from-source-code)"
                  + " REVIEW=independent-reviewer-must-audit-IlDuals-row-by-row"
                  + " NOT-PROVEN=semantic-completeness"
                : "IL_MIRROR_DUAL_FAIL " + bad;
        }
        /// <summary>名字是否在该清单里（序数比较）。</summary>
        private static bool NameIn(string[] list, string name)
        {
            for (int k = 0; k < list.Length; k++) if (string.Equals(list[k], name, StringComparison.Ordinal)) return true;
            return false;
        }
        /// <summary>把 IlDuals 逐行导出成可读文本（供逐条核对判据表本身）。</summary>
        public static string IlMirrorDualText()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int k = 0; k < IlDuals.Length; k++)
            {
                IlDualRow row = IlDuals[k];
                sb.Append(row.Fam).Append('\t').Append(row.IsWrite ? "WRITE" : "READ ").Append('\t')
                  .Append(row.Name).Append('\t').Append(row.Why).Append('\n');
            }
            return sb.ToString();
        }
        private static readonly bool[] IlFeStore = BuildIlFeStore();
        private static readonly bool[] IlOneByteStore = BuildIlOneByteStore();
        private static bool[] BuildIlFeStore()
        {
            bool[] t = new bool[256];
            t[FeStarg] = true; t[FeLocalloc] = true; t[FeInitobj] = true;
            t[FeCpblk] = true; t[FeInitblk] = true;
            
            
            
            //   收窄它是**放宽**（relaxation），依据写在上方注释里；不得反向塞回本地槽。
            return t;
        }
        private static bool[] BuildIlOneByteStore()
        {
            bool[] t = new bool[256];
            for (int b = StindLo; b <= StindHi; b++) t[b] = true;           
            t[Stfld] = true; t[Stsfld] = true; t[Stobj] = true;           
            t[StelemI] = true;                                            
            for (int b = StelemLo; b <= StelemHi; b++) t[b] = true;        
            t[StelemT] = true;                                            
            t[StindI] = true;                                             
            t[Cpobj] = true;                                               
            t[StargS] = true;                                              
            
            //   它们是本地槽写，不是共享状态写。移除它们是**放宽**，依据同上。
            return t;
        }
        
        private static bool IlWritesMemory(byte[] il, int i)
        {
            byte op = il[i];
            if (op == 0xFE) return IlFeStore[il[i + 1]];              // IlLength 已保证 i+1 在界内
            return IlOneByteStore[op];
        }
        /// <summary>
        /// 反射自校验：把权威表逐条与 [System.Reflection.Emit.OpCodes] 的反射值**双向**对撞。
        
        ///   ② 负向 mustNotBe —— 本地槽 / 当帧栈 / 纯读那几条，反射出的字节必须**不在**表里。
        ///      ② 是验收硬要求：「自校验要能证明本地槽那几条确实不在写集里」；
        
        ///   ③ 扩锚点：正向加 Stelem_I / Stelem / Stind_I（补三条漏掉的真共享写），
        
        
        
        /// 返回以 IL_STORE_SELFCHECK_OK 开头即全部一致；否则列出全部不一致项。
        ///   末尾恒带 KnownStindLoDeviation() 的**结案记录**（该偏差已解决，非断言，不影响 OK 判定）。
        /// </summary>
        public static string IlStoreSelfCheck()
        {
            string bad = "";
            // ① 正向：必须【在】写集里（含区间的两个端点，中间的由区间构造保证）。
            string[] mustBe = {
                "Starg", "Localloc", "Initobj", "Cpblk", "Initblk",
                "Starg_S", "Stfld", "Stsfld", "Stobj",
                "Stind_Ref", "Stind_R8", "Stelem_I1", "Stelem_Ref",
                
                //   区间的**中段**此前只有「区间构造」这一个单点保护 —— 而区间构造正是被改动的那一处，
                
                
                //   自校验返回 SELFCHECK_OK（writes=26 notwrites=200 rows=54）—— **放行**。
                
                
                //   分布在 129 个方法中（284＝出现次数、129＝**命中**方法数）。
                
                
                //   ⇒ **仍被拦**。注意：命中方法数 ≠ 净翻转数，按命中数估计会高估拦截面。
                //   ⇒ 逐条钉住区间的每一个成员。反射实测的成员名如下（不按 OpCodes.Name 猜）：
                
                "Stind_I1", "Stind_I2", "Stind_I4", "Stind_I8", "Stind_R4",
                
                "Stelem_I2", "Stelem_I4", "Stelem_I8", "Stelem_R4", "Stelem_R8",
                // 补入的三条：此前漏掉的真共享状态写。显式点名，将来谁删掉自校验会看得见。
                "Stelem_I", "Stelem", "Stind_I",
                
                "Cpobj" };
            for (int k = 0; k < mustBe.Length; k++) bad += Collide(mustBe[k], true);
            // ② 负向：本地槽 / 当帧栈 / 纯读，必须【不在】写集里。
            string[] mustNotBe = {
                "Ldloc", "Ldloca", "Stloc",
                "Ldloc_0", "Ldloc_3", "Stloc_0", "Stloc_3",
                "Ldloc_S", "Ldloca_S", "Stloc_S",
                "Ldarg_S", "Ldarga_S",
                
                "Ldelem", "Unbox_Any",
                
                //   它有 OpCodes 字段 Ldind_Ref，Collide() 直接可用，**不需要**走反射的特例断言。
                "Ldind_Ref" };
            for (int k = 0; k < mustNotBe.Length; k++) bad += Collide(mustNotBe[k], false);

            
            
            //   Collide(name,true) 只证明「每条锚点都必须落在表内」，全仓**没有**任何一条
            //   检查断言「表内每一条都有锚点」⇒ 把一条真共享写连同钉住它的锚点**一起**删掉，
            
            //   本断言是**两张手维护名单之间的交叉对撞**（IlWrites × mustBe），不依赖任何其它表。
            
            //     · 表不动、只删锚点（P6/P7/P8）⇒ 目标名**仍在** IlWrites 里，
            //       mustBe ⊇ IlWrites **不成立** ⇒ 本断言**能**抓住并逐条点名；
            //     · 表与锚点**同删**（P9/Q1）⇒ 两侧同时少一条，子集关系**照样成立**
            //       ⇒ 本断言**抓不住**。P9/Q1 与 F-4 属**同一结构上限**，已如实登记为
            //       「产品内自校验不可闭合」，唯一缓解相同 = 由独立审查逐行复核**从编译产物 dump** 的表。
            //       **本断言不声称能堵 P9/Q1。**
            //   ⚠ 这**不是**「表内集合 == 锚点集合」那种双向等式：mustNotBe 的负向锚点按定义
            //     不在表内，双向等式会反过来要求 mustBe 覆盖 IlNotWrites ⇒ 引入新的自指。
            int mbCovered = 0;
            for (int k = 0; k < IlWrites.Length; k++)
            {
                bool hit = false;
                for (int j = 0; j < mustBe.Length; j++)
                    if (string.Equals(mustBe[j], IlWrites[k], StringComparison.Ordinal)) { hit = true; break; }
                if (hit) mbCovered++;
                else bad += "MUSTBE_COVERAGE_MISSING:" + IlWrites[k] + " ";
            }
            string feSet = FeSetText(IlFeStore), oneSet = OneSetText(IlOneByteStore);
            string dev = KnownStindLoDeviation();
            
            //   上面这段 mustBe/mustNotBe 照样全过、照样返回 OK（对四份手维护名单做一致性篡改的实测已证实）。
            
            //   恰好之一，且表内集合 == Writes 的精确映射。不符即 FAIL（类型初始化抛，fail-closed）。
            string cls = IlStoreClassificationCheck();
            if (!cls.StartsWith("IL_STORE_CLASSIFY_OK", StringComparison.Ordinal)) bad += cls;
            
            //   IlDuals is a THIRD, independently hand-written list that queries the real byte
            
            
            //   is therefore caught here and fails closed at type init.
            string mir = IlMirrorDualCheck();
            if (!mir.StartsWith("IL_MIRROR_DUAL_OK", StringComparison.Ordinal)) bad += mir;
            return bad.Length == 0
                ? "IL_STORE_SELFCHECK_OK mustBe=" + mustBe.Length + " mustNotBe=" + mustNotBe.Length +
                  " mustbe-covers-IlWrites=" + mbCovered + "/" + IlWrites.Length +
                  " fe=[" + feSet + "] one=[" + oneSet + "]" + dev + " " + cls + " " + mir
                : "IL_STORE_SELFCHECK_FAIL " + bad + "fe=[" + feSet + "] one=[" + oneSet + "]" + dev + " " + mir;
        }
        /// <summary>
        
        
        ///   （该 ALLOW 却 BLOCK），偏差方向保守。
        
        ///   那条指令（照写会让本程序集类型初始化直接抛、mod 加载不了）已确认
        
        ///   并登记为 mustNotBe 的 "Ldind_Ref" 反射负向锚点。
        ///   它**已解决**；仍长期挂在返回文本里，是为了让自校验输出能直接
        ///   看见该偏差的成因与处理结果。
        ///   真正的守卫不是这里的文本，而是 mustNotBe 的硬断言（不符即类型初始化抛，fail-closed）。
        /// </summary>
        private static string KnownStindLoDeviation()
        {
            bool ldindRefIn = IlOneByteStore[LdindRef];   
            return ldindRefIn
                ? " deviation=StindLo0x51-resolved-UNEXPECTED-ldind.ref(0x50)-STILL-IN-SET"
                : " deviation=StindLo0x51-resolved(0x50=ldind.ref-moved-out-of-write-set)";
        }
        /// <summary>把一个反射出来的 OpCode 与权威表对撞一次；不符即累加一条问题描述。</summary>
        private static string Collide(string name, bool expectInSet)
        {
            FieldInfo fi = typeof(OpCodes).GetField(name, BindingFlags.Public | BindingFlags.Static);
            if (fi == null) return name + "=<missing> ";
            OpCode oc = (OpCode)fi.GetValue(null);
            int raw = ((ushort)oc.Value) & 0xFFFF;          
            bool prefixed = raw > 0xFF;                     
            int b = prefixed ? (raw & 0xFF) : raw;
            if (prefixed ? (oc.Size != 2) : (oc.Size != 1)) return name + "/size" + oc.Size + " ";
            bool inSet = prefixed ? IlFeStore[b] : IlOneByteStore[b];
            if (inSet == expectInSet) return "";
            return name + "=" + b.ToString("X2") + (expectInSet ? "/<应 IN 写集> " : "/<漏进写集> ");
        }
        private static string FeSetText(bool[] t)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int b = 0; b < 256; b++) if (t[b]) { if (sb.Length != 0) sb.Append(','); sb.Append(b.ToString("X2")); }
            return sb.ToString();
        }
        private static string OneSetText(bool[] t)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int b = 0; b < 256; b++) if (t[b]) { if (sb.Length != 0) sb.Append(','); sb.Append(b.ToString("X2")); }
            return sb.ToString();
        }
        
        /// <remarks>BuildIlStep() 与 IlStepSelfCheck() 共用此函数：推导只有一份实现，
        /// 校验与构造才不会各自漂移。</remarks>
        private static int IlStepReflective(OpCode oc)
        {
            int opnd;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: opnd = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: opnd = 1; break;
                case OperandType.InlineVar: opnd = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: opnd = 8; break;
                case OperandType.InlineSwitch: opnd = 4; break;     // 跳转表另计，见 IlLength
                default: opnd = 4; break;                          // InlineBrTarget/I/Field/Method/Sig/String/Tok/Type/ShortInlineR
            }
            return (oc.Size == 2 ? 2 : 1) + opnd;
        }
        /// <summary>
        /// IL 指令长度表的自校验：把「表内值 == 反射推导值」整条断言下来：
        ///   ① 全部 512 格逐格对撞（反射推导为唯一期望，无固定条目、无越界野条目）；
        ///   ② 双字节 InlineNone 四条回归反射推导值 2，开关表与普通解码路径另有断言兜底；
        /// 失败一律以 IL_STEP_SELFCHECK_FAIL 开头，由 EnforceIlStepSelfCheck 在类型初始化时抛异常，
        /// 加载即失败（fail-closed）。
        /// </summary>
        public static string IlStepSelfCheck()
        {
            string bad = "";
            int[] exp = new int[512];
            int fields = 0;
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int idx = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                exp[idx] = IlStepReflective(oc);
                fields++;
            }
            // 双字节 InlineNone 四条不再钉死：期望表全由反射推导（宽度 2），逐格对撞即断言覆盖。
            // 全部 512 格逐格对撞
            for (int idx = 0; idx < 512; idx++)
                if (IlStep[idx] != exp[idx]) bad += "STEP_MISMATCH@" + idx + "(" + IlStep[idx] + "!=" + exp[idx] + ") ";
            
            if (IlStep[0x45] != 5) bad += "SWITCH_TABLE_ENTRY=" + IlStep[0x45] + "!=" + 5 + " ";
            byte[] sw = new byte[] { 0x45, 0x02, 0, 0, 0, 0x11, 0x22, 0, 0, 0x33, 0x44, 0, 0 };
            int swLen = IlLength(sw, 0);
            if (swLen != 13) bad += "SWITCH_SPECIAL_PATH=" + swLen + "!=" + 13 + " ";
            return bad.Length == 0
                ? "IL_STEP_SELFCHECK_OK fields=" + fields + " pinned=0"
                : "IL_STEP_SELFCHECK_FAIL " + bad;
        }
        /// <summary>按名字取 OpCode 字段值；字段不存在返回 null（**不抛**，好让自校验逐条报出来）。</summary>
        private static OpCode? OpCodeValue(string name)
        {
            FieldInfo fi = typeof(OpCodes).GetField(name, BindingFlags.Public | BindingFlags.Static);
            if (fi == null) return null;
            return (OpCode)fi.GetValue(null);
        }
        // 自校验的强制执行点：类型首次被触碰即跑；不一致直接抛（加载即失败，fail-closed），
        // 绝不静默贴错——早期版本就出现过「注释写 4 条、代码是另一套」而长期无人察觉。
        private static readonly bool IlStoreSelfCheckEnforced = EnforceIlStoreSelfCheck();
        private static bool EnforceIlStoreSelfCheck()
        {
            string r = IlStoreSelfCheck();
            if (!r.StartsWith("IL_STORE_SELFCHECK_OK", StringComparison.Ordinal))
                throw new InvalidOperationException("RimLean store 权威表与 [System.Reflection.Emit.OpCodes] 反射值不符：" + r);
            return true;
        }
        
        private static readonly bool IlStepSelfCheckEnforced = EnforceIlStepSelfCheck();
        private static bool EnforceIlStepSelfCheck()
        {
            string r = IlStepSelfCheck();
            if (!r.StartsWith("IL_STEP_SELFCHECK_OK", StringComparison.Ordinal))
                throw new InvalidOperationException("RimLean IL 指令长度表与 ECMA-335/反射推导不符：" + r);
            return true;
        }
        // 泛型集合「自身簿记」软放行的**唯一**判据，本体侧与下钻侧共用同一份定义。
        // 【按类型身份判，不按程序集归属】——HashSet<T> 在 System.Core.dll 而 List<T>/Dictionary<K,V>
        // 在 mscorlib，按程序集判必然漏掉前者。
        // 非泛型集合（ArrayList、Hashtable 等）不在软豁免范围内，仍按真写拦（保守方向不变）。
        private static bool SoftCollectionWrite(MethodBase m)
        {
            if (m == null) return false;
            string n = m.Name;
            if (n != "Insert" && n != "Add" && n != "Remove" && n != "Clear" &&
                n != "AddRange" && n != "Set") return false;
            try
            {
                Type dt = m.DeclaringType;
                return dt != null && dt.IsGenericType && typeof(IEnumerable).IsAssignableFrom(dt);
            }
            catch { return false; }                                                  // 取 DeclaringType 失败 -> 不软放行
        }
        
        
        internal static bool CalleeWriteFree(MethodBase callee, int depth, HashSet<string> seen, int[] budget)
        {
            if (callee == null || depth > CalleeMaxDepth) return false;
            if (budget == null || budget[0] <= 0) return false;
            budget[0]--;
            MethodInfo mi = callee as MethodInfo;
            if (mi == null || mi.IsAbstract || mi.ContainsGenericParameters) return false;
            // 泛型集合写方法的软簿记必须【在下钻侧同样生效】。
            // 软簿记若只写在本体侧，下钻后 List<T>.Add / Dictionary<K,V>.Add 会先被本体扫描打回 false，
            
            
            // 因此必须在【进入下钻时】就判，不能推迟到名字表。
            // 已经先把它打回 false，名字表那一步根本到不了。
            if (SoftCollectionWrite(mi)) return true;
            string key;
            try { key = callee.Module.ModuleVersionId + ":" + callee.MetadataToken.ToString(); }
            catch { return false; }
            if (!seen.Add(key)) return true;                          // 已证明过（递归环）→ 不重复下钻
            MethodBody body;
            byte[] il;
            try { body = mi.GetMethodBody(); if (body == null) return false; il = body.GetILAsByteArray(); }
            catch { return false; }
            if (il == null || il.Length == 0 || il.Length > 4096) return false;
            List<int> calls = null;
            Type[] targs;
            try { targs = mi.DeclaringType != null ? mi.DeclaringType.GetGenericArguments() : Type.EmptyTypes; }
            catch { return false; }
            int i = 0;
            while (i < il.Length)
            {
                byte op = il[i];
                int len = IlLength(il, i);
                if (len <= 0 || i + len > il.Length) return false;      // 流不合法 -> 拦
                
                // 与 ObservationPostfix 本体侧的字面判定保持等价（此前两处各写各的，现已统一）。
                
                
                
                
                
                // **两侧同时**排除。⚠ 这是对**本体侧**的放宽（relaxation），不得反向收紧。
                
                
                
                
                
                
                if (IlWritesMemory(il, i)) return false;
                if (op == 0x28 || op == 0x6F)                           
                {
                    if (calls == null) calls = new List<int>();
                    calls.Add(BitConverter.ToInt32(il, i + 1));
                }
                i += len;
            }
            if (calls == null) return true;
            foreach (int tok in calls)
            {
                MethodBase nxt;
                try
                {
                    MemberInfo m2 = callee.Module.ResolveMember(tok, targs, mi.GetGenericArguments());
                    nxt = m2 as MethodBase;
                }
                catch { return false; }
                if (nxt == null) return false;
                string n2 = nxt.Name;
                if (n2.StartsWith("set_", StringComparison.Ordinal) || n2.StartsWith("add_", StringComparison.Ordinal) ||
                    n2.StartsWith("remove_", StringComparison.Ordinal)) return false;   // 属性写回 / 事件订阅 = 写
                if (ReadOnlyTarget(nxt)) continue;                                      // 读取器/运算符/钉定停靠表 → 只读
                if (n2 == "Insert" || n2 == "Add" || n2 == "Remove" || n2 == "Clear" ||
                    n2 == "AddRange" || n2 == "Set")
                {
                    // 与本体侧同一判据：泛型集合写方法走软簿记，不按“真写”拦死。
                    // 其余宿主的同名方法仍是真写（软豁免只覆盖自家簿记/泛型集合，不覆盖其他宿主）。
                    if (SoftCollectionWrite(nxt)) continue;
                    return false; // 别人方法里的集合写 = 真写（软豁免不适用）
                }
                if (!CalleeWriteFree(nxt, depth + 1, seen, budget)) return false;
            }
            return true;
        }
        // T15 E4: ObservationPostfix key prefix cached per MethodInfo; key string verbatim, verdict cache unchanged.
        private static readonly Dictionary<MethodInfo, string> ObservationKeyPrefixCache = new Dictionary<MethodInfo, string>();
        private static string ObservationKeyPrefix(MethodInfo method)
        {
            string hit;
            lock (Sync) { if (ObservationKeyPrefixCache.TryGetValue(method, out hit)) return hit; }
            string fresh = (method.DeclaringType != null ? method.DeclaringType.FullName + "::" : "") + method.ToString();
            lock (Sync) { ObservationKeyPrefixCache[method] = fresh; }
            return fresh;
        }
        private static bool ObservationPostfix(ModuleState s, MethodInfo method, string kind, string hostHash8)
        {
            if (method == null) return false;
            string key = ObservationKeyPrefix(method) + "|" + kind;
            lock (Sync)
            {
                bool cached;
                if (ObservationVerdictCache.TryGetValue(key, out cached)) return cached;
            }
            bool verdict = ObservationPostfixCore(s, method, kind, hostHash8);
            lock (Sync) { ObservationVerdictCache[key] = verdict; }
            return verdict;
        }

        private static bool ObservationPostfixCore(ModuleState s, MethodInfo method, string kind, string hostHash8)
        {
            if (method == null || !kind.Equals("postfixes", StringComparison.OrdinalIgnoreCase)) return false;
            if (method.ReturnType != typeof(void)) return false;                    // 观测 postfix 无返回值
            if (!method.IsStatic || method.ContainsGenericParameters ||
                method.DeclaringType == null) return false;
            MethodBody body = method.GetMethodBody();
            if (body == null) return false;
            // 原判据 `body.ExceptionHandlingClauses.Count != 0` 把 try/finally 与 try/catch
            // 一视同仁 ⇒ 误伤合法的观测 postfix。元数据里 C# 的 try/finally 是【Finally】子句
            // ⇒「按 Fault 判」是反的。修法：仅当【所有】子句都是 Finally 才放行；
            // 含 Catch / Filter / Fault 一律不放行（fail-closed 方向不变）。
            
            
            //   统计方式一「子句种类集合恰为该一种的方法数」：Finally 5524 / Fault 846
            //   统计方式二「含至少一条该类子句的方法数」：   Finally 5703 / Fault 890
            //   统计方式三「子句实例条数」：               Finally 8170 / Fault 890
            // 原注释写的「5524 个方法」「Fault(846)」按统计方式一**逐字成立**，不是错数；
            // 复现不出来的唯一原因是它没写统计方式——三种方式差 3%~10%，读者无从判断该比哪个。
            // 现补统计方式。定性结论不动：Finally : Fault = 6.53×（方式一），「按 Fault 判是反的」成立。
            foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
                if (clause.Flags != ExceptionHandlingClauseOptions.Finally) return false;
            byte[] il = body.GetILAsByteArray();
            HashSet<string> calleeSeen = new HashSet<string>(StringComparer.Ordinal);   
            int[] calleeBudget = new int[] { CalleeMaxMethods };                      
            if (il == null || il.Length == 0 || il.Length > 512) return false;      // 过长不判（防误读）
            
            
            
            // 漏登记一条即整段错位，且与下钻侧 CalleeWriteFree 用的 IlLength 不是同一张表，会出现
            // 「本体放行、下钻拦」这类无法解释的行为。现改为与下钻侧共用 IlLength 这一张反射表。
            int i = 0;
            while (i < il.Length)
            {
                byte op = il[i];
                int size = IlLength(il, i);
                if (size <= 0 || i + size > il.Length) return false;   // 表未登记或流不合法 -> 拦（fail-closed）
                
                
                
                
                
                
                
                
                //   这是**放宽**，不得反向收紧（否则观测放行命中率会被压到接近 0）。
                
                //   （此前两道门都没拦；游戏 corlib 实测出现过 3 次），IL 长度表现已收录该前缀；
                
                if (IlWritesMemory(il, i)) return false;
                switch (op)
                {
                    case 0x28: case 0x6F:                                            
                        if (i + 4 >= il.Length) return false;
                        int tok = System.BitConverter.ToInt32(il, i + 1);
                        try
                        {
                            MemberInfo mi2 = method.Module.ResolveMember(tok);
                            string nm = mi2 != null ? mi2.Name : "";
                            if (nm.StartsWith("set_", StringComparison.Ordinal)) return false;  // 属性写回=硬写入
                            if (nm == "Insert" || nm == "Add" || nm == "Remove" || nm == "Clear")
                            {
                                
                                // （本 Mod 注册表维护，SmashTools.WindowRemoved 实证）或泛型集合写方法
                                // （实例归属静态不可判定，观测补丁簿记常态）→ 软簿记放行；
                                // 其余宿主的具名集合方法（改其他程序集的集合）→ 仍拦。
                                Type dt = mi2 != null ? mi2.DeclaringType : null;
                                if (dt == null) return false;
                                bool selfAssembly = dt.Assembly == method.DeclaringType.Assembly;
                                // 判据按【泛型集合类型身份】，不按【程序集归属】。
                                // 原式 dt.Assembly == typeof(object).Assembly 只认 mscorlib，而 HashSet<T> 实际
                                // 在 System.Core.dll（运行时实测：HashSet`1 → System.Core 4.0.0.0；
                                // List`1 / Dictionary`2 → mscorlib 4.0.0.0）⇒ 对 HashSet<T> 从一开始
                                // 就永不命中，软簿记对它完全空转。程序集归属不是类型身份，换宿主即失效。
                                bool genericCollection = dt.IsGenericType && typeof(IEnumerable).IsAssignableFrom(dt);
                                if (!selfAssembly && !genericCollection) return false;
                            }
                            
                            if (nm.StartsWith("add_", StringComparison.Ordinal) ||
                                nm.StartsWith("remove_", StringComparison.Ordinal)) return false;
                            
                            if (!ReadOnlyTarget(mi2) && !CalleeWriteFree(mi2 as MethodBase, 1, calleeSeen, calleeBudget)) return false;
                        }
                        catch { return false; }                                      // 解析失败=不判
                        break;
                    
                    
                    
                    
                    
                    
                    
                    default: break;
                }
                i += size;
            }
            string mid = s != null ? s.Id : "(null)";
            lock (Sync)
            {
                int n; ObservationYield.TryGetValue(mid, out n); ObservationYield[mid] = n + 1;
                if (hostHash8 != null && ObservationLogged.Add(mid + ":" + hostHash8) && VerboseCoexist())
                {
                    try { Log.Message("[RimLean] 观测放行: " + mid + " host=" + hostHash8 +
                        " patch=" + (method.DeclaringType != null ? method.DeclaringType.FullName : "?") + "::" + method.Name); }
                    catch { }                                                         // 桌面测试宿主兼容：Verse.Log 不可用时不影响判定
                }
            }
            return true;
        }
        
        // 宿主兼容名单（ApprovedHostHashes 命中即放行）。fail-closed：宿主更新→哈希失配→回拦截。
        
        // 「哈希 OR 标记」双通道——哈希命中→放行；哈希失配但宿主程序集带有效
        
        // 不收（存量旧哈希一律保留=回滚安全）。威胁模型：防第三方从上游/公开源码树重编译被误放行
        // 与「只抄字符串」的最低成本伪造；整体照抄本 Mod 源码/二进制的定向攻击不在防御范围。
        
        
        //   仅无标记宿主（旧版/外部协作宿主）才需把新 SHA256（Gate.Hash 小写十六进制）追加进下表。
        private static readonly string[] ApprovedHostHashes = {
            "b8d3348577150eff909ad532776ba38dadf8faeecdeabfc1ffd43edb083845ac",  
            "3d07b980d92123bce936717042e87e57cb8e885f623531fd327d5068d7c020c8",  
            "dbb7f34cf26cbff24f63a8e5a102883d70dae86bcf135fdeb36cbd20add8c7a0",  
            "71a183f9b9f64bffabaeb56f65507c1b263498384b831f7449a0a83d45572873",  
            "3a30ac17cb39225543e4702e5fe18501e8e9f08ff29a526e4ff1d6c543f542e6",  
            "7660daf71234392237e387d05327bb93f80720d1d14cd90586cf5ac4ff919103",
            "3a8c22d1ae1ce34ae4de253ade1490658375c92833ed8ae2bebc90fbc15c8762",
            "546b3783f7abd086719d46303c9655be0818cdb0539e4b1f5251a6f47aaa44d0",
            "04eefe4734fbac291b95fe42d52f616ab4017c16dc74b0341e67f03641d4548b",
            "332eea4831df9a6686db1e77614fdfc8f72b23d88302e0ecaa4f51ebb80d173a",
            "7cb4e5dbcfd9aefbd9ddfbbd6b57c023bae7957e297f1ad5afd07b91604ecc35",
            "b12362274d99b5be65222b536ab568b03724bfabb4d2ffc1b583d94468359d61",
            "a9769947a48e7c1f9198ac9d8ebca1ad6ac2519998032dc136758be5bab37a5e",  // ilyvion.LoadingProgress.dll 1.7
            "8bad9c2eb1cb7d2735aef9ddfb209f422c257da14a4740a0f99f9ef7363386d7"   // HugsLib.dll 1.7
        };
        internal static readonly System.Collections.Generic.Dictionary<string, string> HostHashCache = new System.Collections.Generic.Dictionary<string, string>();
        private static readonly System.Collections.Generic.Dictionary<string, bool> ApprovedCache = new System.Collections.Generic.Dictionary<string, bool>();
        private static bool Approved(MethodBase original, Patch patch)
        {
            MethodInfo pm = patch.PatchMethod;
            if (pm == null || pm.DeclaringType == null || original == null || original.DeclaringType == null) return false;
            string location = pm.DeclaringType.Assembly.Location;
            string hostFile = Path.GetFileName(location);
            string hostHash;
            if (!HostHashCache.TryGetValue(location, out hostHash))
            {
                try { hostHash = Hash(location); } catch { hostHash = null; }
                if (hostHash != null) HostHashCache[location] = hostHash;
            }
            
            // 结构性追不完（CleanupCurrentJob/GetGizmos/Destroy/ExposeData 连续漏网），且钉定集=已确认的取舍
            // 固定环境的本 Mod 套件，哈希锁死当前二进制。
            if (hostHash != null && Array.IndexOf(ApprovedHostHashes, hostHash) >= 0) return true;
            
            // 增量通道：只扩放行面不收紧；本地重编译带标记即免逐版同步哈希表。
            return HostsHandshakeMarker(pm.DeclaringType.Assembly, location);
        }
        
        
        
        // 不照抄算法的最低成本伪造无法通过双匹配。
        private const string HandshakeSecret = ""; // Stripped for public open-source repo; inject locally if needed.
        private const int HandshakeFingerprint = 769271458;
        
        private static readonly string[] HandshakeTypeNames = {
        };
        // 标记探测结果按程序集路径缓存（与 HostHashCache 同模式，一次性开销；失败结果同样缓存）。
        private static readonly System.Collections.Generic.Dictionary<string, bool> MarkerCache = new System.Collections.Generic.Dictionary<string, bool>();
        // 时序护栏：Approved() 在 Harmony 挂载观察路径（BeforeWrapper→InspectEffects）与每秒 Pump
        // 审计上被调用——探测全程 try-catch 兜底、绝不抛出；只读元数据/常量/纯函数，不触发任何
        
        private static bool HostsHandshakeMarker(Assembly host, string location)
        {
            if (host == null || string.IsNullOrEmpty(location)) return false;
            bool cached;
            if (MarkerCache.TryGetValue(location, out cached)) return cached;
            bool ok = ProbeHandshakeMarker(host);
            MarkerCache[location] = ok;
            return ok;
        }
        private static bool ProbeHandshakeMarker(Assembly host)
        {
            try
            {
                if (string.IsNullOrEmpty(HandshakeSecret)) return false;

                foreach (string name in HandshakeTypeNames)
                {
                    Type marker = host.GetType(name, false);
                    if (marker == null || marker.Assembly != host) continue;
                    FieldInfo secretField = marker.GetField("Secret",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    MethodInfo fingerprint = marker.GetMethod("Fingerprint",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                        null, Type.EmptyTypes, null);
                    if (secretField == null || secretField.FieldType != typeof(string) ||
                        fingerprint == null || fingerprint.ReturnType != typeof(int)) continue;
                    string secret = secretField.GetValue(null) as string;
                    if (secret == null || !string.Equals(secret, HandshakeSecret, StringComparison.Ordinal)) continue;
                    object derived = fingerprint.Invoke(null, null);
                    if (derived != null && derived.GetType() == typeof(int) && (int)derived == HandshakeFingerprint)
                        return true;
                }
            }
            catch { }
            return false;
        }
        
        // 语义：Dependencies 数组不变；审计期逐补丁匹配——第三方补丁若与本表某行
        // （模块, 方法, 宿主SHA256, 补丁类, 补丁种类）全等，则该补丁在本模块审计中放行（不计 Block）；
        // 同方法其余补丁与其余依赖照常审（逐补丁判据：第三方搭车补丁无行匹配→整模块 Block）。
        // fail-closed：CE 更新→DLL 哈希失配→行失配→自动回整模块 Block（与 ApprovedHostHashes 同一策略）。
        // 开关：LeanSettings.CeCoexistence=false → 本表整体失效，行为与共存化前逐字一致。
        public const string CeYieldDesignRef = "CE 共存化兼容登记（依据见各条目说明）";
        // 固定值：workshop 3495749827（CE 16.7.3.0）CombatExtended.dll SHA256。
        // 说明：曾有一处文档笔误（第22位 3 误作 7）；此处取实测值，与 Get-FileHash 现算一致，
        // 且对应 DLL 自 2026-08-29 起未变。若钉错值，兼容行将永不匹配（fail-closed 兜住，但共存失效）。
        // ── 1.7 实测全活跃宿主哈希（SHA256 实测）──
        private const string CeDllHash_3495749827 = "95a35f559e0385747fe631577c607058045fb36463a01d8578b7dff4213fbcd6";     // CombatExtended.dll live (ws:2890901044)
        private const string CeDllHash_Workshop2 = "3acb7de1f6dec318d04cf99df0d9e05014647462cd17ea7e067b4221e7d4d506";      // CombatExtended.dll alt (ws:3495749827)
        private const string CeDllHash_CE17 = "47066b87e17510a6f4c3f082578600f9cbca04a8def88f78c45897fc505d52a8";        // CombatExtended.dll 1.7 (ws:3495749827, 当前构建)
        private const string HostHash_VEF = "8557af77a8e4cc2915c2de710f2f6a4d167f2989704014918a8369f133dbf13a";             // VEF.dll 1.7 (ws:2023507013)
        private const string HostHash_Vehicles = "fa891414a10f6d7795ed691b6f775ff14f89f8427bc03e269e628756f4c033bf";        // Vehicles.dll 1.7
        private const string HostHash_VMF = "be5c4183090b1c4fd74c30451d475033ed47d9ef5534938316fcb68554b7c3b7";             // VehicleMapFramework.dll 1.7
        private const string HostHash_VMF_20261221 = "443f0c2266f79138e61309a094749bb772b0104a4bf9ba055843bbd3edfd6fd7";  // VehicleMapFramework.dll 1.7.202 当前构建（旧哈希 HostHash_VMF 保留兼容）
        private const string HostHash_PRF = "b64b045957efccd3dd34bb48cce40f7302e79370e57de9cda1d9b95206661e79";             // ProjectRimFactory.dll 1.7
        private const string HostHash_GodHands = "b87e5b9f095096af9fa9e8dfc8c95fbee424eb681b821eff283e3bb5684713b2";        // PA_GodHands.dll 1.7
        private const string HostHash_GodHands_20261221 = "2de28274fe200746889d0b11291a4ebeb2cb0386d993749b95f7176f5255cd4e";  // PA_GodHands.dll 3.2.3 当前构建（旧哈希 HostHash_GodHands 保留兼容）
        private const string HostHash_VNPE = "d0cd5e5c82056f853b6c7e2782a753286b74cdb406db077eeac0e1a5eb2d7d29";            // VNPE.dll
        private const string HostHash_MuvLuv = "9322ad01649c52e2bdda80102c2c04ae770d58894e11ff548e856f2a03f32bdc";         // MuvLuv
        private const string HostHash_PA = "77d2f9a52ad6f065a45de940772fe68ed6607fba1f4728e7d942cde8f14bfe69";              // PathfindingAvoidance.dll
        private const string HostHash_MilianUpgrade = "d830c58a31d2e0c64058584743d4d4b905b01d9c36b31ac9636edd40dc71e810";  // MilianUpgrade.dll
        private const string HostHash_UFRecipes = "668753638fec21d681538a0dc4c88626c6722e3c0494e91c71da4ef6e4e4a2ad";      // UFRecipes.dll 1.7
        private const string HostHash_UFRecipes_20261221 = "cc1eea4248366ce6f0a227d6b59f94239221c3ff8b2f75aaa5f932de67f2a363";  // UFRecipes.dll 当前构建（旧哈希 HostHash_UFRecipes 保留兼容）
        private const string HostHash_BulkLoad = "17fa54392796274bf2b132d296fd386966139244b58ef40a1ccdf985e39fa166";       // BulkLoadForTransporters.dll 1.7
        private const string HostHash_RimHUD = "d24bb116949da4f2eefcf350cb73e20b014a9db28d922ddae256d11d59db206f";         // RimHUD.dll 1.7
        private const string HostHash_CameraPlus = "ac2b63939d222fe08e769a901f7f6f60aa08fe39dc8e2bcc5e256f6eefc03669";     // CameraPlus.dll 1.7
        private const string HostHash_CameraPlus_20261221 = "320dd4ea6c4aad2ef4499bababd80def8abcf44a9e551b0cb5c067a550d4f5df";  // CameraPlus.dll 3.4.10.0 当前构建（旧哈希 HostHash_CameraPlus 保留兼容）
        private const string HostHash_HugsLib = "52844fa61b6072d4c7e2d80aa9fff3056a902fa8baea1473f19d808495d9f188";        // HugsLib.dll
        private const string HostHash_HugsLib2 = "8bad9c2eb1cb7d2735aef9ddfb209f422c257da14a4740a0f99f9ef7363386d7";       // HugsLib.dll 1.7
        private const string HostHash_MEXY = "7892e0b3ac20a368cdafcdf92b9e9168cbc4972c140aa8b913b47b8397b879b1";            // MiliraExpandedXY.dll 1.7
        private const string HostHash_MSF = "8410f386c8edb2f9cbe80cc4976731d2456beeb1ccc307a908953005a27cfd32";             // 0ModSettingsFramework.dll 1.7
        private const string HostHash_MSF_20261221 = "bd6dc8e9b2339c6f11e53b42c1bcf95f64e7a83fe560b9017862de880b0dfc17";  // 0ModSettingsFramework.dll 当前构建（旧哈希 HostHash_MSF 保留兼容）
        private const string HostHash_ZombieLand = "169ff75fc798a1c06fc819400a51f482bb6bb67374b444a6d68d6d45e1d189ae";     // ZombieLand
        private const string HostHash_SnowRabbit = "3e80511659f3be2fe37e14ef911bc45a61cb4c45c6f261ebfcd75a3b7d639f91";     // SnowRabbit.dll 1.7
        private const string HostHash_FutureWood = "ad2c6e1afbe99797f3883e0e3fb647da541e7088d94a72b1610ab35eafa732e4";    // FutureWoodFiredGenerator.dll 1.7
        private const string HostHash_VPE = "b2ba783c01189fbc99d133c61c7e6f8c087298c7134bb10afe1897488305a01b";             // VanillaPsycastsExpanded.dll 1.7
        private const string HostHash_VPE_20261221 = "cbe61c510c325f186ab89a0058e1eab1288e83ef0552b61851dcbd5eeb0aaa49";  // VanillaPsycastsExpanded.dll 当前构建（旧哈希 HostHash_VPE 保留兼容）
        private const string HostHash_VEE = "acd959ef2f79176fd1e40a2d2afaa7f4f000e2f31a8a000599f1520e09f1fbb5";             // VEE.dll 1.7
        // VEF 主 DLL 的 1.7 哈希即 HostHash_VEF
        private const string HostHash_VEF_Watch = HostHash_VEF;
        private const string HostHash_MEXY_20260928pm = HostHash_MEXY;
        private const string HostHash_SmartFarming = "89bfe0d84b1c19a069e2c38c0ed69fb3f85b5aac7f15d19c0f878e9be21518b1";     // SmartFarming.dll 1.7
        private const string HostHash_Vehicles_ASM = HostHash_Vehicles;
        private const string HostHash_UINotIncluded = "709d186816bb1ee6a5ac2cd006ed74c510bceb5013ad9860833d8c44c3e5b54d";  // UINotIncluded.dll 1.7
        private const string HostHash_LoadingProgress = "a9769947a48e7c1f9198ac9d8ebca1ad6ac2519998032dc136758be5bab37a5e";  // ilyvion.LoadingProgress.dll 1.7
        private const string HostHash_LoadingProgress_20261221 = "506b25ed80c99128ac9a9ab9578b086136d8ada1a55fb4b4791205fd6870cc51";  // ilyvion.LoadingProgress.dll 0.21.4 当前构建（旧哈希 HostHash_LoadingProgress 保留兼容）
        private const string HostHash_ZAnimationMod = "27a51a2da20c0b2822313050b56d4e64b6fd6b28f4c58ada62d7bd4e975b56b3";      // zAnimationMod.dll 1.7
        private const string HostHash_WeatherApparelFW = "352479cf7ae194534ef72c1db47ba71f8cfc4e25239a28892c4adc4c7f7672df";  // WeatherApparelFramework.dll 1.7
        private const string HostHash_ShowHair = "9f8f0ae0f903a7533449d8152d672a43969a91272438c8067252885a5d7f0481";          // ShowHair.dll 1.7
        private const string HostHash_RigorMortis = "cca681cf23327590b8ac10c6d903cf89ee4032610303557d733a77792532a0f9";       // RigorMortis.dll
        private const string HostHash_SmashTools = "321cd68b0f35e370a524c1eb2afb543a052d4ed6bb6a340fff88f87053698977";        // SmashTools.dll 1.7
        private const string HostHash_KCSG = "aa61be424b21d1a2a47bf414cac0746a3ffcf1930cf71983ebb742cd64e3fab9";              // KCSG.dll 1.7
        private const string HostHash_KCSG_20261221 = "737f400ba2e1ed24b21c05dfda754edd014c7e368e2fe6062ffd88a1e358da07";  // KCSG.dll 当前构建（旧哈希 HostHash_KCSG 保留兼容）
        private const string HostHash_Fortified1 = "571056ce78b0e95788899749e53960e6ee6c836f1b8e6748957d510c61ed8bf8";        // Fortified.dll
        private const string HostHash_Fortified2 = "817b43bfa1bb14c4a2d7d721fc91114f6c1b18f59ec807fbc576d0342f03eebc";        // Fortified.dll alt
        private const string HostHash_OberoniaAurea = "4869c1a210acac5eb1c461e3292c33492d6bd584a6e5fc5aa2b05e8dcff086f6";  // OberoniaAureaYH.dll 1.7 当前构建
        public sealed class CeYieldRow
        {
            public string ModuleId, ForeignHostSha256, ForeignPatchClass, PatchKind, Form, JustificationRef, MethodName;
            public MethodBase Method;   // 解析失败→行不参与匹配（fail-closed），MethodName 保留供诊断定位
            public bool Live;
        }
        private static readonly CeYieldRow[] CeYieldRows = BuildCeYieldRows();
        private static CeYieldRow Row(string moduleId, MethodBase method, string patchKind,
            string patchClass, string methodLabel, string justification)
        {
            return new CeYieldRow { ModuleId = moduleId, ForeignHostSha256 = CeDllHash_3495749827,
                ForeignPatchClass = patchClass, PatchKind = patchKind, Form = "Yield",
                JustificationRef = justification, Method = method, MethodName = methodLabel,
                Live = method != null };
        }
        
        
        private static CeYieldRow RowEx(string moduleId, MethodBase method, string patchKind,
            string patchClass, string hostSha256, string methodLabel, string justification)
        {
            return new CeYieldRow { ModuleId = moduleId, ForeignHostSha256 = hostSha256,
                ForeignPatchClass = patchClass, PatchKind = patchKind, Form = "Yield",
                JustificationRef = justification, Method = method, MethodName = methodLabel,
                Live = method != null };
        }
        
        // 桌面 CLR 探针宿主会令 BuildCeYieldRows 的 JIT 期早载失败（Non-abstract interface method），
        // 改字符串解析（无 typeof token）后：桌面 CLR 解析失败→行 dead（try 内运行期异常，表存活）；
        // 游戏 Mono 正常解析→行 live（游戏内不受影响）。
        private static CeYieldRow RowExSig(string moduleId, string methodSignature, string patchKind,
            string patchClass, string hostSha256, string methodLabel, string justification)
        {
            MethodBase method = null;
            try { method = AccessTools.Method(methodSignature); } catch { }
            return RowEx(moduleId, method, patchKind, patchClass, hostSha256, methodLabel, justification);
        }
        // R07·StartJob 行专用：实参形态以 PRF 前缀签名反推存在两处重载歧义风险，统一按名解析
        // （AccessTools 名称命中首个声明；Pawn_JobTracker.StartJob 仅一个实例声明，桌面/游戏双端一致）。
        private static MethodBase StartJobMethod()
        {
            MethodBase method = null;
            try { method = AccessTools.Method(typeof(Pawn_JobTracker), "StartJob"); } catch { }
            return method;
        }
        
        // 问题：数组初始化器外面那一个整体 try/catch，意味着**任何一行**在求值时抛异常，
        // 整张 105 行的表一起陪葬，而且**静默**（外层 catch 返回 CeYieldRow[0]，
        // 与「本来就没有行」在外部表现上完全一样）。RowSafe 把每一行的求值各自关进
        // 独立 try：坏行退化成一条 Live=false 的死行，只自己不参与匹配，其余行照常。
        //
        // 三类失败各自归谁接（均为实测结论，非推测）：
        //   行内运行期抛        → RowSafe 接住，坏行只死自己
        //   行外运行期抛        → 下面那个外层 catch 接住，表退化为 0 行，
        //                          但 Gate 其余静态成员（Modules / HostHashCache …）仍可用
        //   JIT 期 token 失败  → 两层都接不住；RowSafe 接得住**只是因为** token 被移进了
        //                          lambda（见 RowSafe 的注释）
        // ⇒ 外层 catch 特意保留：它是唯一的 fail-closed 地板，不是冗余保险。
        //
        
        //   静态字段初始化期就调用 BuildCeYieldRows()，此刻下面两个收集器字段还是 null ⇒ 必须是惰性创建。
        //   两个收集器一律用惰性属性（get 时才 new），两种声明顺序都安全。
        
        //   否则异常被吞掉，结果是「整表全灭**且**失败数也记成 0」——比不改更糟。
        private static List<string> _rowBuildFailures;
        private static List<string> RowBuildFailures
        {
            get { if (_rowBuildFailures == null) _rowBuildFailures = new List<string>(); return _rowBuildFailures; }
        }
        
        private static List<string> _rowSafeLabels;
        private static List<string> RowSafeLabels
        {
            get { if (_rowSafeLabels == null) _rowSafeLabels = new List<string>(); return _rowSafeLabels; }
        }
        // label 与该行**实际构造结果**的字段是否仍一致的记录。
        //   `distinct<labels` 只查互异性——「写错但仍唯一」的 label 抓不到（当前表
        //   105/105 忠实，但没有任何东西强制它以后仍然忠实）。这一项补上那个盲区。
        //   单独一个收集器，**不并进 RowBuildFailures**：那种情况下行是**构造成功**的，
        //   混进去会污染 buildFail 这条回滚信号。
        private static List<string> _rowLabelDrift;
        private static List<string> RowLabelDrift
        {
            get { if (_rowLabelDrift == null) _rowLabelDrift = new List<string>(); return _rowLabelDrift; }
        }
        // 逐行包装器。build 是该行的完整构造，**刻意用 lambda 而非直接调用**：Roslyn 把每个
        // lambda 体编成独立方法 形如 <BuildCeYieldRows>b__118_N 的独立方法（前缀取外层方法名，编号 = 显示类_序号；当前表共 105 个），坏 token 随**那个方法**一起 JIT，失败点从
        // 「方法入口」下移到「lambda 被调用时」，正好落进下面这个 try。
        // label 是该行**自有实参字面量**的拼接（"R07" + "/" + "Thing.set_Position(IntVec3)" + …），
        // 由编译器求值，因此与该行自己传的 methodLabel 同源；将来若某行的 label 实参
        // 改成常量标识符而非字面量，拼接照样成立。
        // ⚠ 但它终究是**另写一份**的表达式：由生成器一次性产出，之后靠人手与实参同步维护。
        //   抄错一个字符会当场编译不过（类型或常量名都变了），但**改了行实参而漏改 label**
        //   不会——此时 label 仍可能保持唯一，`distinct<labels` 就不会响。
        //   （更正：原文此处写「零转写风险」，不准确——它是转写，不是引用。
        //     当前表经 105/105 字段级比对是忠实的。）
        //   已实装：RowSafe 内已加 label↔CeYieldRow 字段一致性对拍——ModuleId/MethodName/PatchKind/
        //   ForeignPatchClass/ForeignHostSha256 五段拼接与 label 做 Ordinal 比对，漂移记入 RowLabelDrift，并经 labelDrift 并入 CeYieldTableStats 自检输出。
        private static CeYieldRow RowSafe(Func<CeYieldRow> build, string label)
        {
            RowSafeLabels.Add(label);
            try
            {
                CeYieldRow r = build();
                // label 五段与本行实际字段逐段对拍。段序与 CeYieldRow 的字段一一对应：
                
                
                if (r != null)
                {
                    string actual = r.ModuleId + "/" + r.MethodName + "/" + r.PatchKind + "/"
                                + r.ForeignPatchClass + "/" + r.ForeignHostSha256;
                    if (!string.Equals(actual, label, StringComparison.Ordinal))
                        RowLabelDrift.Add(label + " != " + actual);
                }
                if (r == null) return DeadRow(label);
                return r;
            }
            catch (Exception e)
            {
                // 记录：「一行坏了」不能和「本来就没有行」在外部表现上一样
                RowBuildFailures.Add(label + " :: " + Gate.Desc(e));
                return DeadRow(label);
            }
        }
        // 死行：Live=false 且 Method=null ⇒ CeYieldSkip 第一道 continue（本文件 CeYieldSkip 里
        // `if (!row.Live || row.Method == null || …) continue;`）就跳过，永不参与五元组匹配。
        // 这里的空串字段因此不会误匹配任何东西。
        
        //   同一次改动里它已经被移动过）——按符号名指认，不要按行号。
        private static CeYieldRow DeadRow(string label)
        {
            return new CeYieldRow { ModuleId = "-", ForeignHostSha256 = "", ForeignPatchClass = "",
                PatchKind = "", Form = "Dead", JustificationRef = "", Method = null,
                MethodName = label, Live = false };
        }
        
        // cctor 抛异常时它根本不初始化 ⇒ 结构性失明，恰恰是本自检要消除的那种盲区。
        // 出口选在诊断的**无条件**写出段（SettingsUI.Diagnostic），因为另两个出口都不可靠：
        //   · Gate.Summary 每拍被覆写；
        //   · CeYieldReport 文本上有**两处**调用（R07.Diagnostics 与 Gate.BlockReport），
        //     但后者所在方法全仓无调用点、运行时不可达 ⇒ 实际只在 R07 触发，仍然不是
        
        //
        //   新增 `labelDrift`——**label 与该行实际字段对不上的条数**。它与 distinct<labels
        //   互补：后者抓「两行 label 重复」，前者抓「某行 label 与它自己脱节」。任一非 0 都
        //   说明 label 已经不能用来定位那一行，回滚信号。
        
        //   不能统计 CeYieldRows[i].MethodName。MethodName 是该行自带的 methodLabel 实参
        //   （105 行只有 52 个不同值），与 label 的命名毫无关系。代码里若
        //   统计的是 MethodName ⇒ 一个**完全正确**的改造会被报成
        //   「distinct=52 < labels=105 ⇒ 回滚」。
        //   methodNameDistinct **只统计活行**：死行的 MethodName 是 5 段 label（DeadRow 写的），
        //   与活行的 methodLabel 不是同一词汇，若混在一起，该数会随死行数漂移、不能当基线比。
        //   第 5 段是**宿主常量的取值**（后加）。
        //
        //   ⚠ 本段此前说过头、也反过头，经多次更正才真正落进文件
        //   （其中一次被生成器重新生成覆盖掉了 —— 教训见文件末尾的生成器注释）。
        //   记下依据，免得第五次：
        //   ① 表里**并没有**「同一补丁类 + 不同宿主哈希」的实例。HostHash_MEXY 与
        //     HostHash_MEXY_20260928pm 两个常量的**值逐字相同**（07e03d70…d1ba842）——
        //     它们是同一个宿主的两个**名字**，不是两个宿主。那两行靠的是 moduleId
        //     （seg1：R06 那条与 R02 那条），**不是**靠宿主哈希。
        //     ⚠ 本段按**符号名**指认，不写行号：本文件已经吃过两次「自引行号在同一次改动里
        //        过期」的亏，下面那段 DeadRow 注释也写着同一条规矩。
        //   ② 三种计数方式都是 **105/105 唯一**，且全表**没有任何一对**行共享前 4 段
        //     ⇒ **第 5 段在当前表上零效果**。
        //   ③ 关键：**运行期第 5 段取的是常量的值，不是名字。** 源码里写的是常量名，
        
        //     产物里存的是 64 位十六进制哈希。已在当前发布的 dll 的用户字符串堆里逐条核对：
        //     那两行引用的是**两个不同的常量名**，第 5 段在**产物里完全相同**。
        //     只看源码会得出相反结论（105 行里第 5 段全是裸标识符、0 个字面量）——
        //     **读源码不等于测量产物。**
        //   ⇒ 所以第 5 段**只在两行的宿主哈希取值也不同时**才有区分力（例如模组真升级了）；
        //     **同值异名**时两行 label 一模一样、照样碰撞。保护范围比先前声称的窄，
        //     方向仍是「宁可漏报，不误报」。
        public static string CeYieldTableStats()
        {
            int total = 0, dead = 0;
            var deadNames = new List<string>();
            for (int i = 0; i < CeYieldRows.Length; i++)
            {
                total++;
                if (CeYieldRows[i].Live) continue;
                dead++;
                if (deadNames.Count < 8) deadNames.Add(CeYieldRows[i].MethodName);
            }
            var safeDistinct = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < RowSafeLabels.Count; i++) safeDistinct.Add(RowSafeLabels[i]);
            var mnDistinct = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < CeYieldRows.Length; i++)
                if (CeYieldRows[i].Live) mnDistinct.Add(CeYieldRows[i].MethodName);
            return "ceYieldTable rows=" + total + " dead=" + dead +
                " buildFail=" + RowBuildFailures.Count +
                " labelDrift=" + RowLabelDrift.Count +
                " labels=" + RowSafeLabels.Count + " distinct=" + safeDistinct.Count +
                " methodNameDistinct=" + mnDistinct.Count +
                (deadNames.Count > 0 ? " deadSample=[" + string.Join(" | ", deadNames.ToArray()) + "]" : "");
        }
        
        private static CeYieldRow[] BuildCeYieldRows()
        {
            try
            {
                return new CeYieldRow[] {
                    
                    //    依据=IL 反汇编 + Player.log 补丁登记，逐行论证见各条目说明）──
                    // M03（目标面组合）：VNPE/MuvLuv 的 Includes postfix 只改组 5/7（FoodSource 系）与
                    // 组 54（ProjectileInterceptor）——枚举实测均不在 M03 掩码 17 组内，M03 从不缓存这些组；
                    // postfix 恒在 M03 前缀（含跳过原体）之后执行，双方不改写对方前提。
                    RowSafe(() => RowEx("M03", AccessTools.Method(typeof(ThingListGroupHelper), "Includes",
                            new[] { typeof(ThingRequestGroup), typeof(ThingDef) }), "Postfix",
                        "VNPE.ThingListGroupHelper_Includes", HostHash_VNPE,
                        "ThingListGroupHelper.Includes(ThingRequestGroup,ThingDef)",
                        "组5/7非掩码组，组合正交（IL：defName 恒等比较后 stind.i1）"),
                        "M03" + "/" + "ThingListGroupHelper.Includes(ThingRequestGroup,ThingDef)" + "/" + "Postfix" + "/" + "VNPE.ThingListGroupHelper_Includes" + "/" + HostHash_VNPE),
                    RowSafe(() => RowEx("M03", AccessTools.Method(typeof(ThingListGroupHelper), "Includes",
                            new[] { typeof(ThingRequestGroup), typeof(ThingDef) }), "Postfix",
                        "MuvLuvAnnihilation.HarmonyInstance.ThingListGroupHelper_Includes_CompBETAProjectileInterceptor_Patch", HostHash_MuvLuv,
                        "ThingListGroupHelper.Includes(ThingRequestGroup,ThingDef)",
                        "组54非掩码组，组合正交（IL：HasComp 判定后 stind.i1）"),
                        "M03" + "/" + "ThingListGroupHelper.Includes(ThingRequestGroup,ThingDef)" + "/" + "Postfix" + "/" + "MuvLuvAnnihilation.HarmonyInstance.ThingListGroupHelper_Includes_CompBETAProjectileInterceptor_Patch" + "/" + HostHash_MuvLuv),
                    // N10（纯测量器）：读数为其他模组改造后的真实环境，测量器本就该如此。
                    RowSafe(() => RowEx("N10", AccessTools.Method(typeof(GenRadial), "NumCellsInRadius", new[] { typeof(float) }), "Prefix",
                        "CombatExtended.HarmonyCE.Harmony_GenRadial", CeDllHash_3495749827,
                        "GenRadial.NumCellsInRadius(Single)",
                        "CE 前缀（实机已挂载）"),
                        "N10" + "/" + "GenRadial.NumCellsInRadius(Single)" + "/" + "Prefix" + "/" + "CombatExtended.HarmonyCE.Harmony_GenRadial" + "/" + CeDllHash_3495749827),
                    // N11（目标面同平面转译链）：N11 形态匹配自防御（hits==1 才改写，否则整段放行原样
                    // 运行，N11 内 `IL.Calls(c, AnyIncrementally)` 那段形态匹配）；转译链上其他模组改体最坏令形态失配→N11 自惰化，不产生错写。
                    RowSafe(() => RowExSig("N11", "Verse.PathFinderMapData:GatherData", "Transpiler",
                        "PathfindingAvoidance.PathFinderMapData_Patch", HostHash_PA,
                        "PathFinderMapData.GatherData()",
                        "形态匹配自防御×PA GatherData_Hook 转译，链式共存"),
                        "N11" + "/" + "PathFinderMapData.GatherData()" + "/" + "Transpiler" + "/" + "PathfindingAvoidance.PathFinderMapData_Patch" + "/" + HostHash_PA),
                    // N14（测量器）：GetValueUnfinalized 的 MilianUpgrade 升级加成 postfix 写 __result（活跃），
                    // 但 N14 是「求值管线缓存可行性测量」：其只读 AfterGetValue 计数器描述的就是被改造后的
                    // 真实管线。
                    RowSafe(() => RowEx("N14", AccessTools.Method(typeof(StatWorker), "GetValueUnfinalized"), "Postfix",
                        "MilianUpgrade.HarmonyPatches.StatWorker_GetValue_Patch", HostHash_MilianUpgrade,
                        "StatWorker.GetValueUnfinalized(StatRequest)",
                        "同上（MoveSpeed 等升级加成写 __result）"),
                        "N14" + "/" + "StatWorker.GetValueUnfinalized(StatRequest)" + "/" + "Postfix" + "/" + "MilianUpgrade.HarmonyPatches.StatWorker_GetValue_Patch" + "/" + HostHash_MilianUpgrade),
                    // N15（目标面组合；部分行——WindowStack.Add/TryRemove 的 Vehicles 补丁类名待
                    // 游戏内诊断抓取，N15 仍可能 Block，行先就位不产生未审计放行）：
                    RowSafe(() => RowEx("N15", AccessTools.Method(typeof(Selector), "Select", new[] { typeof(object), typeof(bool), typeof(bool) }), "Postfix",
                        "BulkLoadForTransporters.HarmonyPatches.LoadTransporters.AutoOpenTabs_Selector_Patch", HostHash_BulkLoad,
                        "Selector.Select(Object,Boolean,Boolean)",
                        "void postfix 只写自身 AutoOpenTab_State 静态并按 NumSelected 开面板"),
                        "N15" + "/" + "Selector.Select(Object,Boolean,Boolean)" + "/" + "Postfix" + "/" + "BulkLoadForTransporters.HarmonyPatches.LoadTransporters.AutoOpenTabs_Selector_Patch" + "/" + HostHash_BulkLoad),
                    RowSafe(() => RowEx("N15", AccessTools.Method(typeof(InspectPaneUtility), "PaneWidthFor"), "Prefix",
                        "RimHUD.Access.Patch.RimWorld_InspectPaneUtility_PaneWidthFor", HostHash_RimHUD,
                        "InspectPaneUtility.PaneWidthFor(...)",
                        "面板宽度 UI 前缀，不触 N15 缓存的检视字符串内容"),
                        "N15" + "/" + "InspectPaneUtility.PaneWidthFor(...)" + "/" + "Prefix" + "/" + "RimHUD.Access.Patch.RimWorld_InspectPaneUtility_PaneWidthFor" + "/" + HostHash_RimHUD),
                    RowSafe(() => RowEx("N15", AccessTools.Method(typeof(MapGizmoUtility), "MapUIOnGUI"), "Prefix",
                        "CameraPlus.MapGizmoEdgeInsetPatch", HostHash_CameraPlus,
                        "MapGizmoUtility.MapUIOnGUI()",
                        "Camera+ 边缘内嵌 UI 改排布，不改检视字符串内容"),
                        "N15" + "/" + "MapGizmoUtility.MapUIOnGUI()" + "/" + "Prefix" + "/" + "CameraPlus.MapGizmoEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    RowSafe(() => RowEx("N15", AccessTools.Method(typeof(MapGizmoUtility), "MapUIOnGUI"), "Postfix",
                        "CameraPlus.MapGizmoEdgeInsetPatch", HostHash_CameraPlus,
                        "MapGizmoUtility.MapUIOnGUI()",
                        "同上（前后两链）"),
                        "N15" + "/" + "MapGizmoUtility.MapUIOnGUI()" + "/" + "Postfix" + "/" + "CameraPlus.MapGizmoEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    RowSafe(() => RowEx("N15", AccessTools.Method(typeof(MapGizmoUtility), "MapUIOnGUI"), "Finalizer",
                        "CameraPlus.MapGizmoEdgeInsetPatch", HostHash_CameraPlus,
                        "MapGizmoUtility.MapUIOnGUI()",
                        "同上（finalizer 链）"),
                        "N15" + "/" + "MapGizmoUtility.MapUIOnGUI()" + "/" + "Finalizer" + "/" + "CameraPlus.MapGizmoEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    RowSafe(() => RowEx("N15", AccessTools.Method(typeof(LanguageDatabase), "SelectLanguage", new[] { typeof(LoadedLanguage) }), "Prefix",
                        "HugsLib.Patches.LanguageDatabase_Patch", HostHash_HugsLib,
                        "LanguageDatabase.SelectLanguage(LoadedLanguage)",
                        "HugsLib ForceRestartAfterLangChange 前缀（dev 快速重启），N15 只计数语言切换"),
                        "N15" + "/" + "LanguageDatabase.SelectLanguage(LoadedLanguage)" + "/" + "Prefix" + "/" + "HugsLib.Patches.LanguageDatabase_Patch" + "/" + HostHash_HugsLib),
                    // N16（目标面×改体正交）：VMF 转译改 TryIssueJobPackage 体；N16 自身是只读观测
                    // （前缀计数+后缀读表），wrapper 平面不读方法体语义。
                    RowSafe(() => RowEx("N16", AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage"), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_JobGiver_Work_TryIssueJobPackage", HostHash_VMF,
                        "JobGiver_Work.TryIssueJobPackage(Pawn,ThreatInfo)",
                        "观测 wrapper × VMF 改体（CodeMatcher）平面正交"),
                        "N16" + "/" + "JobGiver_Work.TryIssueJobPackage(Pawn,ThreatInfo)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_JobGiver_Work_TryIssueJobPackage" + "/" + HostHash_VMF),
                    // R06（目标面 postfix 链组合）：R06 自身 Prefix/Postfix/Finalizer 包夹 UpdateResourceCounts；
                    // 三个其他模组 postfix 均为加法修正（装配机队列/虚拟仓储/载具地图各自补账），链上追加不改 R06 前提。
                    RowSafe(() => RowEx("R06", AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"), "Postfix",
                        "ProjectRimFactory.Common.HarmonyPatches.Patch_UpdateResourceCounts_AssemblerQueue", HostHash_PRF,
                        "ResourceCounter.UpdateResourceCounts()",
                        "PRF 装配机队列加法 postfix"),
                        "R06" + "/" + "ResourceCounter.UpdateResourceCounts()" + "/" + "Postfix" + "/" + "ProjectRimFactory.Common.HarmonyPatches.Patch_UpdateResourceCounts_AssemblerQueue" + "/" + HostHash_PRF),
                    RowSafe(() => RowEx("R06", AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"), "Postfix",
                        "MiliraExpandedXY.Patch_ResourceCounter_VirtualStorage", HostHash_MEXY,
                        "ResourceCounter.UpdateResourceCounts()",
                        "MEXY 虚拟仓储加法 postfix"),
                        "R06" + "/" + "ResourceCounter.UpdateResourceCounts()" + "/" + "Postfix" + "/" + "MiliraExpandedXY.Patch_ResourceCounter_VirtualStorage" + "/" + HostHash_MEXY),
                    RowSafe(() => RowEx("R06", AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"), "Postfix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ResourceCounter_UpdateResourceCounts", HostHash_VMF,
                        "ResourceCounter.UpdateResourceCounts()",
                        "VMF 载具地图加法 postfix"),
                        "R06" + "/" + "ResourceCounter.UpdateResourceCounts()" + "/" + "Postfix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ResourceCounter_UpdateResourceCounts" + "/" + HostHash_VMF),
                    // N6（10 行）：备忘录窗口=单次 CanReserve 调用内（见 N6 的 ContractDescription 与帧实现），
        // 前提=两调用点之间
                    // 预约表无写操作（N6.cs CheckRegion 挂载前核验）。下列第三方补丁全部不进 CanReserve 体、
                    // 不写 reservations 表：早退改判（ZombieLand）、跨地图改道（VMF ref __instance）、IO 口
                    // 假成功（PRF）都只影响「本次调用的结果」，不影响窗口内纯查询前提；VMF CanReserve 前
                    //缀跳过原体时 N6 窗口前缀未执行→备忘录自动惰化走原路，不产生错误结果。
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "CanReserve",
                            new[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(int), typeof(int), typeof(ReservationLayerDef), typeof(bool) }), "Prefix",
                        "ZombieLand.Patches+ReservationManager_CanReserve_Patch", HostHash_ZombieLand,
                        "ReservationManager.CanReserve(Pawn,LocalTargetInfo,Int32,Int32,ReservationLayerDef,Boolean)",
                        "僵尸目标早退前缀（isinst Zombie→__result=false 跳原体）——窗口外改判，不触 IsAlreadyReserved 纯查询前提"),
                        "N6" + "/" + "ReservationManager.CanReserve(Pawn,LocalTargetInfo,Int32,Int32,ReservationLayerDef,Boolean)" + "/" + "Prefix" + "/" + "ZombieLand.Patches+ReservationManager_CanReserve_Patch" + "/" + HostHash_ZombieLand),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "CanReserve",
                            new[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(int), typeof(int), typeof(ReservationLayerDef), typeof(bool) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_CanReserve", HostHash_VMF,
                        "ReservationManager.CanReserve(Pawn,LocalTargetInfo,Int32,Int32,ReservationLayerDef,Boolean)",
                        "VMF 跨地图前缀（ShouldReplace/异图→ReservationAcrossMapsUtility 改判跳原体）——同图回真走原体+N6 窗口照常；跨图跳体时 N6 窗口惰化走原路，无错写"),
                        "N6" + "/" + "ReservationManager.CanReserve(Pawn,LocalTargetInfo,Int32,Int32,ReservationLayerDef,Boolean)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_CanReserve" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "Reserve",
                            new[] { typeof(Pawn), typeof(Job), typeof(LocalTargetInfo), typeof(int), typeof(int), typeof(ReservationLayerDef), typeof(bool), typeof(bool), typeof(bool) }), "Prefix",
                        "ZombieLand.Patches+ReservationManager_Reserve_Patch", HostHash_ZombieLand,
                        "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)",
                        "僵尸目标假失败前缀（isinst Zombie→__result=false 跳原体，不写表）——watch 面，窗口前提不触"),
                        "N6" + "/" + "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)" + "/" + "Prefix" + "/" + "ZombieLand.Patches+ReservationManager_Reserve_Patch" + "/" + HostHash_ZombieLand),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "Reserve",
                            new[] { typeof(Pawn), typeof(Job), typeof(LocalTargetInfo), typeof(int), typeof(int), typeof(ReservationLayerDef), typeof(bool), typeof(bool), typeof(bool) }), "Prefix",
                        "ProjectRimFactory.Common.HarmonyPatches.Patch_Reservation_Reservation_IO", HostHash_PRF,
                        "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)",
                        "N6：PRF IO 口假成功前缀（Building_StorageUnitIOBase 输入模式→__result=true 跳过原方法、不写预约表）——表不被写，纯查询前提保持"),
                        "N6" + "/" + "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)" + "/" + "Prefix" + "/" + "ProjectRimFactory.Common.HarmonyPatches.Patch_Reservation_Reservation_IO" + "/" + HostHash_PRF),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "Reserve",
                            new[] { typeof(Pawn), typeof(Job), typeof(LocalTargetInfo), typeof(int), typeof(int), typeof(ReservationLayerDef), typeof(bool), typeof(bool), typeof(bool) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_Reserve", HostHash_VMF,
                        "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)",
                        "N6：VMF 跨地图改道前缀（ref __instance 重定向到目标图管理器）——改道后落表于目标图实例，本实例表不被绕写"),
                        "N6" + "/" + "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_Reserve" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "Reserve",
                            new[] { typeof(Pawn), typeof(Job), typeof(LocalTargetInfo), typeof(int), typeof(int), typeof(ReservationLayerDef), typeof(bool), typeof(bool), typeof(bool) }), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_Reserve", HostHash_VMF,
                        "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)",
                        "N6：VMF Reserve 改体（CodeMatcher 替换 get_Map 调用）——Reserve 不是 N6 的补丁目标方法，备忘录窗口不读其体"),
                        "N6" + "/" + "ReservationManager.Reserve(Pawn,Job,LocalTargetInfo,...)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_Reserve" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "ReservedBy",
                            new[] { typeof(LocalTargetInfo), typeof(Pawn), typeof(Job) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_ReservedBy", HostHash_VMF,
                        "ReservationManager.ReservedBy(LocalTargetInfo,Pawn,Job)",
                        "N6：VMF void 改道前缀（同 Reserve 改道形）——只读查询的改道，不写表"),
                        "N6" + "/" + "ReservationManager.ReservedBy(LocalTargetInfo,Pawn,Job)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_ReservedBy" + "/" + HostHash_VMF),
                    // VMF 1.7.202 现行版本 Patch_ReservationManager_CanReserveStack 仅剩 Prefix（无 Transpiler、无 manual_patches）→ 本 Transpiler 行永不匹配，已撤出 CeYieldRows；如需恢复须按现行版本重新取证。
                    /*
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "CanReserveStack",
                            new[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(int), typeof(ReservationLayerDef), typeof(bool) }), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_CanReserveStack", HostHash_VMF,
                        "ReservationManager.CanReserveStack(Pawn,LocalTargetInfo,Int32,ReservationLayerDef,Boolean)",
                        "N6：VMF 改体（非 N6 补丁目标方法，窗口不读其体"),
                        "N6" + "/" + "ReservationManager.CanReserveStack(Pawn,LocalTargetInfo,Int32,ReservationLayerDef,Boolean)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_CanReserveStack" + "/" + HostHash_VMF),
                    */
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "TryGetReserver",
                            new[] { typeof(LocalTargetInfo), typeof(Faction), typeof(Pawn).MakeByRefType() }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_TryGetReserver", HostHash_VMF,
                        "ReservationManager.TryGetReserver(LocalTargetInfo,Faction,Pawn&)",
                        "N6：VMF 改道前缀（目标物异图→重定向/跳体）——CanReserve 中段对它的调用保持只读（N6.cs L15-17 区间核验），前提不被触"),
                        "N6" + "/" + "ReservationManager.TryGetReserver(LocalTargetInfo,Faction,Pawn&)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_TryGetReserver" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationManager), "FirstRespectedReserver",
                            new[] { typeof(LocalTargetInfo), typeof(Pawn), typeof(ReservationLayerDef) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_FirstRespectedReserver", HostHash_VMF,
                        "ReservationManager.FirstRespectedReserver(LocalTargetInfo,Pawn,ReservationLayerDef)",
                        "N6：VMF void 改道前缀（同 Reserve 改道形）——只读查询改道，不写表"),
                        "N6" + "/" + "ReservationManager.FirstRespectedReserver(LocalTargetInfo,Pawn,ReservationLayerDef)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ReservationManager_FirstRespectedReserver" + "/" + HostHash_VMF),
                    // N7（2 行）：Vehicles 的 WindowStack.Add/TryRemove post 补丁类名离线无法确认，暂列为缺口；
                    // N7 保守起见不启用（fail-closed），行先就位不产生未审计放行：N7=消息背景绘制去重的帧级观察器，
                    // CalculateRect 是矩形算术（CameraPlus 前后缀只平移 x/y 与记录 UI 观察）。
                    RowSafe(() => RowEx("N7", AccessTools.Method(typeof(Message), "CalculateRect"), "Prefix",
                        "CameraPlus.MessageEdgeInsetPatch", HostHash_CameraPlus,
                        "Message.CalculateRect(Single,Single)",
                        "N7：边缘内嵌前缀（x/y += EdgeUIInsets.CurrentOffset）——矩形坐标 vs 背景标志，平面正交"),
                        "N7" + "/" + "Message.CalculateRect(Single,Single)" + "/" + "Prefix" + "/" + "CameraPlus.MessageEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    RowSafe(() => RowEx("N7", AccessTools.Method(typeof(Message), "CalculateRect"), "Postfix",
                        "CameraPlus.MessageEdgeInsetPatch", HostHash_CameraPlus,
                        "Message.CalculateRect(Single,Single)",
                        "N7：同补丁类 postfix（ObserveUI 记录，void 不写背景状态）"),
                        "N7" + "/" + "Message.CalculateRect(Single,Single)" + "/" + "Postfix" + "/" + "CameraPlus.MessageEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    // N8（1 行，正交性已确认）：VEF postfix 纯观察——IL 全文只读
                    // weathers[map] 字典并在天气切换时发信，从不写 __result；N8 缓存的三率 getter 在
                    // 未命中路径经原体自然穿过该补丁，命中值=按 VEF 感知逻辑算出的真实值，同 tick 一致。
                    RowSafe(() => RowEx("N8", AccessTools.PropertyGetter(typeof(WeatherManager), "CurWeatherPerceived"), "Postfix",
                        "VEF.Weathers.VanillaExpandedFramework_WeatherManager_CurWeatherPerceived_Patch", HostHash_VEF_Watch,
                        "WeatherManager.get_CurWeatherPerceived()",
                        "N8：天气感知 postfix=纯观察（TryGetValue/写自家字典/发信，无 __result 写）——与 N8 当 tick 备忘正交；哈希=当前盘上唯一 VEF.dll"),
                        "N8" + "/" + "WeatherManager.get_CurWeatherPerceived()" + "/" + "Postfix" + "/" + "VEF.Weathers.VanillaExpandedFramework_WeatherManager_CurWeatherPerceived_Patch" + "/" + HostHash_VEF_Watch),
                    // R02（6 行）：R02 只把绘制三法内的取数调用换成 2 帧限频（合同已披露 1 帧滞后），
                    // 第三方 Mod 的 postfix 改的是计数器数据面，取数频率面×数据面正交；CameraPlus 只动 GUI 矩阵。
                    RowSafe(() => RowEx("R02", AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"), "Postfix",
                        "ProjectRimFactory.Common.HarmonyPatches.Patch_UpdateResourceCounts_AssemblerQueue", HostHash_PRF,
                        "ResourceCounter.UpdateResourceCounts()",
                        "R02：PRF 装配机队列补账 postfix（同 R06 行四元组）——计数数据面×取数频率面正交"),
                        "R02" + "/" + "ResourceCounter.UpdateResourceCounts()" + "/" + "Postfix" + "/" + "ProjectRimFactory.Common.HarmonyPatches.Patch_UpdateResourceCounts_AssemblerQueue" + "/" + HostHash_PRF),
                    RowSafe(() => RowEx("R02", AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"), "Postfix",
                        "MiliraExpandedXY.Patch_ResourceCounter_VirtualStorage", HostHash_MEXY_20260928pm,
                        "ResourceCounter.UpdateResourceCounts()",
                        "R02：MEXY 虚拟仓储补账 postfix（同 R06 行四元组，换新哈希——09-28 21:18 更新版）——同上正交"),
                        "R02" + "/" + "ResourceCounter.UpdateResourceCounts()" + "/" + "Postfix" + "/" + "MiliraExpandedXY.Patch_ResourceCounter_VirtualStorage" + "/" + HostHash_MEXY_20260928pm),
                    RowSafe(() => RowEx("R02", AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts"), "Postfix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_ResourceCounter_UpdateResourceCounts", HostHash_VMF,
                        "ResourceCounter.UpdateResourceCounts()",
                        "R02：VMF 载具地图补账 postfix（同 R06 行四元组）——同上正交"),
                        "R02" + "/" + "ResourceCounter.UpdateResourceCounts()" + "/" + "Postfix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_ResourceCounter_UpdateResourceCounts" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R02", AccessTools.Method(typeof(ResourceReadout), "ResourceReadoutOnGUI"), "Prefix",
                        "CameraPlus.ResourceReadoutEdgeInsetPatch", HostHash_CameraPlus,
                        "ResourceReadout.ResourceReadoutOnGUI()",
                        "R02：GUI 矩阵压栈前缀（EdgeUIInsets.PushMatrix，void）——布局面 vs 取数面正交"),
                        "R02" + "/" + "ResourceReadout.ResourceReadoutOnGUI()" + "/" + "Prefix" + "/" + "CameraPlus.ResourceReadoutEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    RowSafe(() => RowEx("R02", AccessTools.Method(typeof(ResourceReadout), "ResourceReadoutOnGUI"), "Postfix",
                        "CameraPlus.ResourceReadoutEdgeInsetPatch", HostHash_CameraPlus,
                        "ResourceReadout.ResourceReadoutOnGUI()",
                        "R02：同补丁类 postfix（ObserveUI 记录 UI 矩形，void）"),
                        "R02" + "/" + "ResourceReadout.ResourceReadoutOnGUI()" + "/" + "Postfix" + "/" + "CameraPlus.ResourceReadoutEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    RowSafe(() => RowEx("R02", AccessTools.Method(typeof(ResourceReadout), "ResourceReadoutOnGUI"), "Finalizer",
                        "CameraPlus.ResourceReadoutEdgeInsetPatch", HostHash_CameraPlus,
                        "ResourceReadout.ResourceReadoutOnGUI()",
                        "R02：同补丁类 finalizer（RestoreMatrix 恢复矩阵）"),
                        "R02" + "/" + "ResourceReadout.ResourceReadoutOnGUI()" + "/" + "Finalizer" + "/" + "CameraPlus.ResourceReadoutEdgeInsetPatch" + "/" + HostHash_CameraPlus),
                    // R18（1 行）：R18=封闭解析段 mod 启用查询复用（版本键=InstalledModsListHash+启用
                    // 清单指纹，整表作废式）；MSF 前缀只预载自家设置对象（GetMod→HugsLib），
                    // 证据不足暂列为缺口，R18 保守起见不启用（fail-closed）。
                    RowSafe(() => RowEx("R18", AccessTools.Method(typeof(LoadedModManager), "ApplyPatches",
                            new[] { typeof(XmlDocument), typeof(Dictionary<XmlNode, LoadableXmlAsset>) }), "Prefix",
                        "ModSettingsFramework.LoadedModManager_ApplyPatches_Patch", HostHash_MSF,
                        "LoadedModManager.ApplyPatches(XmlDocument,Dictionary<XmlNode,LoadableXmlAsset>)",
                        "R18：MSF 设置预载前缀（void、无参数写、无跳过）——R18 版本键输入不被触，目标面组合正交"),
                        "R18" + "/" + "LoadedModManager.ApplyPatches(XmlDocument,Dictionary<XmlNode,LoadableXmlAsset>)" + "/" + "Prefix" + "/" + "ModSettingsFramework.LoadedModManager_ApplyPatches_Patch" + "/" + HostHash_MSF),
                    // R28（3 行）：R28 复刻结算直调游戏原方法（见 R28 的 PowerIntact 一段，发电侧永不缓存）——
                    // godhands 加法 postfix 被复刻体自然吸收（与原 PowerNetTick 同一计算方式）；VEF 转译只改
                    // 故障频率不改 DoBreakdown/Notify_Repaired 状态机；UFRecipes 只写检视字符串。
                    RowSafe(() => RowEx("R28", AccessTools.Method(typeof(CompBreakdownable), "CheckForBreakdown"), "Transpiler",
                        "VEF.Buildings.VanillaExpandedFramework_CompBreakdownable_CheckForBreakdown_Patch", HostHash_VEF_Watch,
                        "CompBreakdownable.CheckForBreakdown()",
                        "R28：VEF 故障率 MTB 改体（转译 + AdjustMTB 除以 VEF_BuildingBreakdownFactor）——只改发生频率，R28 状态同步补丁目标 DoBreakdown/Notify_Repaired 无第三方 Mod 补丁"),
                        "R28" + "/" + "CompBreakdownable.CheckForBreakdown()" + "/" + "Transpiler" + "/" + "VEF.Buildings.VanillaExpandedFramework_CompBreakdownable_CheckForBreakdown_Patch" + "/" + HostHash_VEF_Watch),
                    RowSafe(() => RowEx("R28", AccessTools.Method(typeof(CompPowerTrader), "CompInspectStringExtra"), "Postfix",
                        "UFRecipes.Patch_CompPowerTrader_CompInspectStringExtra", HostHash_UFRecipes,
                        "CompPowerTrader.CompInspectStringExtra()",
                        "R28：超级工作台检视串清空 postfix（isinst Building_SuperWorkbench→__result=Empty）——纯 UI 字符串"),
                        "R28" + "/" + "CompPowerTrader.CompInspectStringExtra()" + "/" + "Postfix" + "/" + "UFRecipes.Patch_CompPowerTrader_CompInspectStringExtra" + "/" + HostHash_UFRecipes),
                    RowSafe(() => RowEx("R28", AccessTools.Method(typeof(PowerNet), "CurrentEnergyGainRate"), "Postfix",
                        "GodHandMod.Patch_PowerNet_CurrentEnergyGainRate", HostHash_GodHands,
                        "PowerNet.CurrentEnergyGainRate()",
                        "R28：神手发电加成 postfix（__result += CurrentOutputWatts×WattDaysPerTick，加法型）——R28 复刻体直调本 getter（R28 的 Replicate，每次调用恰加一次，与原 PowerNetTick 同一计算方式）"),
                        "R28" + "/" + "PowerNet.CurrentEnergyGainRate()" + "/" + "Postfix" + "/" + "GodHandMod.Patch_PowerNet_CurrentEnergyGainRate" + "/" + HostHash_GodHands),
                    // R30（11 行）：R30=尸体/普通搬运两 giver 的类型预筛转译——筛的是候选清单的
                    // 物件类型轴；第三方 Mod 补丁改的是 pawn 资格轴/可达轴/扫描广度轴/追加网络源轴，
                    // 均与类型轴独立；组合后预筛自然作用于扩充后的清单。GetPriority(Pawn,IntVec3)
                    // 重载的补丁见下方各行。
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage"), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_JobGiver_Work_TryIssueJobPackage", HostHash_VMF,
                        "JobGiver_Work.TryIssueJobPackage(Pawn,ThreatInfo)",
                        "R30：VMF 改体（同 N16 行四元组，目标面）"),
                        "R30" + "/" + "JobGiver_Work.TryIssueJobPackage(Pawn,ThreatInfo)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_JobGiver_Work_TryIssueJobPackage" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"), "Transpiler",
                        "ProjectRimFactory.Common.HarmonyPatches.Patch_JobGiver_Work_PawnCanUseWorkGiver", HostHash_PRF,
                        "JobGiver_Work.PawnCanUseWorkGiver(Pawn,WorkGiver)",
                        "R30：PRF 资格判定改体（转译）"),
                        "R30" + "/" + "JobGiver_Work.PawnCanUseWorkGiver(Pawn,WorkGiver)" + "/" + "Transpiler" + "/" + "ProjectRimFactory.Common.HarmonyPatches.Patch_JobGiver_Work_PawnCanUseWorkGiver" + "/" + HostHash_PRF),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_JobGiver_Work_PawnCanUseWorkGiver", HostHash_VMF,
                        "JobGiver_Work.PawnCanUseWorkGiver(Pawn,WorkGiver)",
                        "R30：VMF ShouldSkip 注入改体（AccessTools.Method(WorkGiver,ShouldSkip) 重定向）"),
                        "R30" + "/" + "JobGiver_Work.PawnCanUseWorkGiver(Pawn,WorkGiver)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_JobGiver_Work_PawnCanUseWorkGiver" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(Reachability), "CanReach",
                            new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReach", HostHash_VMF,
                        "Reachability.CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)",
                        "R30：VMF 跨图可达前缀（CrossMapReachabilityUtility 改判）"),
                        "R30" + "/" + "Reachability.CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReach" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(Reachability), "CanReachNonLocal",
                            new[] { typeof(IntVec3), typeof(TargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachNonLocal", HostHash_VMF,
                        "Reachability.CanReachNonLocal(IntVec3,TargetInfo,PathEndMode,TraverseParms)",
                        "VMF 跨图可达前缀（异图→CrossMapReachabilityUtility 改判跳体）——同上轴独立"),
                        "R30" + "/" + "Reachability.CanReachNonLocal(IntVec3,TargetInfo,PathEndMode,TraverseParms)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachNonLocal" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(Reachability), "CanReachMapEdge",
                            new[] { typeof(IntVec3), typeof(TraverseParms) }), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachMapEdge", HostHash_VMF,
                        "Reachability.CanReachMapEdge(IntVec3,TraverseParms)",
                        "VMF 遍历器替换改体（BreadthFirstTraverse→AcrossMaps）——扫描轴×类型轴独立"),
                        "R30" + "/" + "Reachability.CanReachMapEdge(IntVec3,TraverseParms)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachMapEdge" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(WorkGiver_Scanner), "GetPriority",
                            new[] { typeof(Pawn), typeof(TargetInfo) }), "Postfix",
                        "SmartFarming.Patch_WorkGiver_Scanner_GetPriority", HostHash_SmartFarming,
                        "WorkGiver_Scanner.GetPriority(Pawn,TargetInfo)",
                        "农活优先级 postfix（agriWorkTypes 集合→优先级改判，绝对值型幂等）——优先级轴×类型轴独立"),
                        "R30" + "/" + "WorkGiver_Scanner.GetPriority(Pawn,TargetInfo)" + "/" + "Postfix" + "/" + "SmartFarming.Patch_WorkGiver_Scanner_GetPriority" + "/" + HostHash_SmartFarming),
                    RowSafe(() => RowEx("R30", AccessTools.PropertyGetter(typeof(WorkGiver_Scanner), "Prioritized"), "Postfix",
                        "SmartFarming.Patch_WorkGiver_Scanner_Prioritized", HostHash_SmartFarming,
                        "WorkGiver_Scanner.get_Prioritized()",
                        "农活强制优先扫描 postfix（agriWorkTypes→true，布尔幂等）——扫描模式轴×类型轴独立"),
                        "R30" + "/" + "WorkGiver_Scanner.get_Prioritized()" + "/" + "Postfix" + "/" + "SmartFarming.Patch_WorkGiver_Scanner_Prioritized" + "/" + HostHash_SmartFarming),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(WorkGiver_Scanner), "PotentialWorkThingsGlobal"), "Postfix",
                        "MiliraExpandedXY.Patch_Genebank_NetworkWorkTargets", HostHash_MEXY_20260928pm,
                        "WorkGiver_Scanner.PotentialWorkThingsGlobal(Pawn)",
                        "基因库网络源追加 postfix（WorkGiver_HaulToGeneBank 专属，ref __result 追加网络物品）——加法源×类型筛正交（筛作用于扩充后清单）"),
                        "R30" + "/" + "WorkGiver_Scanner.PotentialWorkThingsGlobal(Pawn)" + "/" + "Postfix" + "/" + "MiliraExpandedXY.Patch_Genebank_NetworkWorkTargets" + "/" + HostHash_MEXY_20260928pm),
                    RowSafe(() => RowEx("R30", AccessTools.Method(typeof(WorkGiver_Scanner), "PotentialWorkThingsGlobal"), "Postfix",
                        "MiliraExpandedXY.Patch_SeedWork_NetworkTargets", HostHash_MEXY_20260928pm,
                        "WorkGiver_Scanner.PotentialWorkThingsGlobal(Pawn)",
                        "播种网络源追加 postfix（WorkGiver_PlantSeed 专属，同上形）——同上正交"),
                        "R30" + "/" + "WorkGiver_Scanner.PotentialWorkThingsGlobal(Pawn)" + "/" + "Postfix" + "/" + "MiliraExpandedXY.Patch_SeedWork_NetworkTargets" + "/" + HostHash_MEXY_20260928pm),
                    RowSafe(() => RowEx("R30", AccessTools.PropertyGetter(typeof(WorkGiver_Scanner), "MaxRegionsToScanBeforeGlobalSearch"), "Postfix",
                        "MiliraExpandedXY.Patch_Genebank_GlobalSearchLimit", HostHash_MEXY_20260928pm,
                        "WorkGiver_Scanner.get_MaxRegionsToScanBeforeGlobalSearch()",
                        "基因库全局扫描闸 postfix（HaulToGeneBank 且网络有存量→__result=1 绝对值型）——扫描广度轴×类型轴独立"),
                        "R30" + "/" + "WorkGiver_Scanner.get_MaxRegionsToScanBeforeGlobalSearch()" + "/" + "Postfix" + "/" + "MiliraExpandedXY.Patch_Genebank_GlobalSearchLimit" + "/" + HostHash_MEXY_20260928pm),
                    
                    //    逐行 IL 语义论证见各条目说明
                    //    行不匹配一律回 Block（fail-closed）。──
                    // N3（1 行）：VEF 转译只在 GetPriority 体内首个 Need.CurLevel 调用点前注入
                    
                    
                    
                    //（ShouldBeFedBySomeone/CanFallAsleep 的输入=需求读数/生命阶段/lord/mindState/hediff
                    // 逐元素，全在 N3 指纹内，N3.cs CaptureRest L274-325）；改的是 GetPriority 自身
                    // 打分用的局部分配变量，N3 观测的子项查询输入与窗口计数（roundDepth）不受触。
                    RowSafe(() => RowEx("N3", AccessTools.Method(typeof(JobGiver_GetRest), "GetPriority", new[] { typeof(Pawn) }), "Transpiler",
                        "VEF.AnimalBehaviours.JobGiver_GetRest_Patch+VanillaExpandedFramework_JobGiver_GetRest_GetPriority_Patch", HostHash_VEF_Watch,
                        "JobGiver_GetRest.GetPriority(Pawn)",
                        "VEF bodyClock 时间分配改体（IL：stloc.2 局部写，无 stind/stfld 于 N3 指纹域）×N3 子项备忘平面正交"),
                        "N3" + "/" + "JobGiver_GetRest.GetPriority(Pawn)" + "/" + "Transpiler" + "/" + "VEF.AnimalBehaviours.JobGiver_GetRest_Patch+VanillaExpandedFramework_JobGiver_GetRest_GetPriority_Patch" + "/" + HostHash_VEF_Watch),
                    // N4（8 行）：N4=ClosestThing_Global 系窗口内 CanReach 去重（窗口=调用帧内，
                    // 输入=root/peMode/traverseParams/dest 实值）。VMF 跨图前缀改写的是流入窗口的
                    // root/map 实值（帧前发生）；VMF 跨图改判前缀跳过原体时 N4 的 CanReach 前后缀
                    // 不执行→窗口无项→去重自然惰化（无错写）；postfix 跨图回填发生在窗口关闭后。
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(GenClosest), "ClosestThingReachable"), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThingReachable", HostHash_VMF,
                        "GenClosest.ClosestThingReachable(...)",
                        "VMF 跨图改道前缀（CrossMapContext→ref root/map 重定向 DepartMap/DepartPosition）——改道在帧前，N4 窗口读实值"),
                        "N4" + "/" + "GenClosest.ClosestThingReachable(...)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThingReachable" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(GenClosest), "ClosestThingReachable"), "Postfix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThingReachable", HostHash_VMF,
                        "GenClosest.ClosestThingReachable(...)",
                        "VMF 跨图回填 postfix（__result 空且玩家 pawn→GenClosestCrossMap 重查写 __result）——窗口已关，回填不改窗口内查询"),
                        "N4" + "/" + "GenClosest.ClosestThingReachable(...)" + "/" + "Postfix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThingReachable" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(GenClosest), "ClosestThing_Regionwise_ReachablePrioritized"), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThing_Regionwise_ReachablePrioritized", HostHash_VMF,
                        "GenClosest.ClosestThing_Regionwise_ReachablePrioritized(...)",
                        "VMF 跨图改道前缀（同 ClosestThingReachable 形：ref root/map 重定向）——同上帧前改道论证"),
                        "N4" + "/" + "GenClosest.ClosestThing_Regionwise_ReachablePrioritized(...)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThing_Regionwise_ReachablePrioritized" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(GenClosest), "ClosestThing_Regionwise_ReachablePrioritized"), "Postfix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThing_Regionwise_ReachablePrioritized", HostHash_VMF,
                        "GenClosest.ClosestThing_Regionwise_ReachablePrioritized(...)",
                        "VMF 跨图回填 postfix（同形）——同上窗口外论证"),
                        "N4" + "/" + "GenClosest.ClosestThing_Regionwise_ReachablePrioritized(...)" + "/" + "Postfix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_GenClosest_ClosestThing_Regionwise_ReachablePrioritized" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(Reachability), "CanReach",
                            new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReach", HostHash_VMF,
                        "Reachability.CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)",
                        "VMF 跨图改判前缀（异图→CrossMapReachabilityUtility 跳体）——跳体时 N4 窗口惰化，同图回真走原体+窗口照常"),
                        "N4" + "/" + "Reachability.CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReach" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(Reachability), "CanReachNonLocal",
                            new[] { typeof(IntVec3), typeof(TargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachNonLocal", HostHash_VMF,
                        "Reachability.CanReachNonLocal(IntVec3,TargetInfo,PathEndMode,TraverseParms)",
                        "VMF 跨图改判前缀（异图→改判跳体）——同上，watch 面纯查询改判不触去重前提"),
                        "N4" + "/" + "Reachability.CanReachNonLocal(IntVec3,TargetInfo,PathEndMode,TraverseParms)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachNonLocal" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(Reachability), "CanReachMapEdge",
                            new[] { typeof(IntVec3), typeof(TraverseParms) }), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachMapEdge", HostHash_VMF,
                        "Reachability.CanReachMapEdge(IntVec3,TraverseParms)",
                        "VMF 遍历器替换改体（BreadthFirstTraverse→AcrossMaps）——N4 不缓存该方法结果，窗口键不含遍历器形态"),
                        "N4" + "/" + "Reachability.CanReachMapEdge(IntVec3,TraverseParms)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachMapEdge" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("N4", AccessTools.Method(typeof(Reachability), "ClearCache"), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_ClearCache", HostHash_VMF,
                        "Reachability.ClearCache()",
                        "VMF 清表改体（CodeMatcher 把 cache.Clear() 调用换 ClearCacheFor(this,map,false)）——N4 去重窗口=单调用帧，清表语义不在窗口键内"),
                        "N4" + "/" + "Reachability.ClearCache()" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_ClearCache" + "/" + HostHash_VMF),
                    // N5（1 行）：神手冰冻前缀=「冰冻 pawn 跳过 HealthTick」（
                    
                    // 逐 hediff 判定 Tick/PostTick 落点空体才短路）。组合：冰冻 pawn 被跳过整个
                    // 体（N5 转译也在体内→一并跳过，无错写）；未冰冻 pawn 前缀恒真→原体+N5 转译
                    // 照常。N5 是 WatchYieldModules 成员，watch 面（Hediff/HediffSet/HealthTracker
                    // 全方法）由框架按宿主放行；本行只解目标面 HealthTick。
                    RowSafe(() => RowEx("N5", AccessTools.Method(typeof(Pawn_HealthTracker), "HealthTick", Type.EmptyTypes), "Prefix",
                        "GodHandMod.HarmonyPatches_StasisLock+Patch_Health_Freeze", HostHash_GodHands,
                        "Pawn_HealthTracker.HealthTick()",
                        "神手冰冻跳体前缀（!IsStasLocked 返回，冰冻域内 N5 转译一并跳过=无害；非冰冻恒走原体）——N5 观测的是实际发生的健康推进"),
                        "N5" + "/" + "Pawn_HealthTracker.HealthTick()" + "/" + "Prefix" + "/" + "GodHandMod.HarmonyPatches_StasisLock+Patch_Health_Freeze" + "/" + HostHash_GodHands),
                    
                    
                    // RimLean 复算的 N6 依赖面（37 法全 ReservationManager
                    
                    // 未审计放行风险）；若实际挡点为面上其它未钉补丁，诊断导出（
                    // BlockReport）判定。
                    RowSafe(() => RowEx("N6", AccessTools.Method(typeof(ReservationUtility), "CanReserve"), "Postfix",
                        "ProjectRimFactory.Common.HarmonyPatches.Patch_CanReserve_SAL", HostHash_PRF,
                        "ReservationUtility.CanReserve(Pawn,LocalTargetInfo,...)",
                        "PRF SAL 占位改判 postfix（Building_AutoMachineTool 占位→__result=false，单次调用内改判）——窗口外改判，不改 ReservationManager 表"),
                        "N6" + "/" + "ReservationUtility.CanReserve(Pawn,LocalTargetInfo,...)" + "/" + "Postfix" + "/" + "ProjectRimFactory.Common.HarmonyPatches.Patch_CanReserve_SAL" + "/" + HostHash_PRF),
                    // N9（1 行）：VPE 手动前缀（PsycastsMod ctor 内 Harm.Patch：
                    
                    
                    // 独立调用 GetDefSilentFail，前缀逐调用同语义（幂等、无跨调用状态），并行分摊
                    // 后每条目拿到的 defName 与串行版一致；N9 结构校验（声称成功必取到 def）兜住
                    // 一切改名异常。
                    RowSafe(() => RowEx("N9", AccessTools.Method(typeof(GenDefDatabase), "GetDefSilentFail"), "Prefix",
                        "VanillaPsycastsExpanded.PsycastsMod", HostHash_VPE,
                        "GenDefDatabase.GetDefSilentFail<T>(String)",
                        "VPE 训练器旧名兼容前缀（PreGetDef 改写 byref defName，逐调用幂等）×N9 并行逐条目解析同语义"),
                        "N9" + "/" + "GenDefDatabase.GetDefSilentFail<T>(String)" + "/" + "Prefix" + "/" + "VanillaPsycastsExpanded.PsycastsMod" + "/" + HostHash_VPE),
                    // R01：R01=整 tick 边界帧预算闸（transpiler 改被比较常量+postfix 计数）。
                    // 挡点=TickManagerUpdate 上第三方补丁：ZombieLand 前缀（void，先跑僵尸时钟，
                    // 只写自家 ZombieTicker 静态，不触 R01 预算比较）。
                    RowSafe(() => RowEx("R01", AccessTools.Method(typeof(TickManager), "TickManagerUpdate"), "Prefix",
                        "ZombieLand.Patches+Verse_TickManager_TickManagerUpdate_Patch", HostHash_ZombieLand,
                        "TickManager.TickManagerUpdate()",
                        "僵尸时钟 void 前缀（Tick ZombieWanderer+置 ZombieTicker 静态，从不跳原体）——R01 预算闸读的是同帧时间预算，前缀只产出僵尸侧状态"),
                        "R01" + "/" + "TickManager.TickManagerUpdate()" + "/" + "Prefix" + "/" + "ZombieLand.Patches+Verse_TickManager_TickManagerUpdate_Patch" + "/" + HostHash_ZombieLand),
                    // R05（4 行）：R05=T6 纯测量器（measureOnly，八个补丁全只计数）。VMF 四补丁
                    // 全在 Reachability 面：ClearCache 改体（目标面，cache.Clear()→
                    // ClearCacheFor）与 CanReach/CanReachNonLocal 前缀、CanReachMapEdge 转译（watch 面）。
                    // 测量器读数基准=第三方补丁改造后的真实环境（N10/N14 同判）——清表/查询计数描述的
                    // 就是 VMF 在场时的实际行为；R05 无写入语义，无错写可能。
                    RowSafe(() => RowEx("R05", AccessTools.Method(typeof(Reachability), "ClearCache"), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_ClearCache", HostHash_VMF,
                        "Reachability.ClearCache()",
                        "VMF 清表改体（CodeMatcher 替 Clear 调用为 ClearCacheFor）——测量器读数=改造后基准"),
                        "R05" + "/" + "Reachability.ClearCache()" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_ClearCache" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R05", AccessTools.Method(typeof(Reachability), "CanReach",
                            new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReach", HostHash_VMF,
                        "Reachability.CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)",
                        "VMF 跨图改判前缀——watch 面，测量计数不读改判语义"),
                        "R05" + "/" + "Reachability.CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReach" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R05", AccessTools.Method(typeof(Reachability), "CanReachNonLocal",
                            new[] { typeof(IntVec3), typeof(TargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), "Prefix",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachNonLocal", HostHash_VMF,
                        "Reachability.CanReachNonLocal(IntVec3,TargetInfo,PathEndMode,TraverseParms)",
                        "VMF 跨图改判前缀——同上，watch 面"),
                        "R05" + "/" + "Reachability.CanReachNonLocal(IntVec3,TargetInfo,PathEndMode,TraverseParms)" + "/" + "Prefix" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachNonLocal" + "/" + HostHash_VMF),
                    RowSafe(() => RowEx("R05", AccessTools.Method(typeof(Reachability), "CanReachMapEdge",
                            new[] { typeof(IntVec3), typeof(TraverseParms) }), "Transpiler",
                        "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachMapEdge", HostHash_VMF,
                        "Reachability.CanReachMapEdge(IntVec3,TraverseParms)",
                        "VMF 遍历器替换改体——同上，watch 面"),
                        "R05" + "/" + "Reachability.CanReachMapEdge(IntVec3,TraverseParms)" + "/" + "Transpiler" + "/" + "VehicleMapFramework.VMF_HarmonyPatches.Patch_Reachability_CanReachMapEdge" + "/" + HostHash_VMF),
                    // R08（3 行）：R08=非紧急寻路请求预算（行为模块，唯一行为面=PushRequest 段二
                    // 推迟；StartPath 是 watch 面）。三个挡点前缀全部是「条件跳体」形：跳体时
                    // 原 StartPath 体（连同其内部的 pather 调用链）整体不跑→PushRequest 根本
                    // 不发生→R08 的推迟逻辑对该请求零介入（没有可推迟的到达）；不跳时（多数：
                    // 非载具/非穿墙/非传送 pawn）前缀恒真原样放行。R08 紧急判定读 pawn 状态
                    // （Drafted/MentalState/Downed/playerForced，R08.cs L97-136），三者前缀在放行
                    // 路径上不写任何 pawn 字段。
                    RowSafe(() => RowEx("R08", AccessTools.Method(typeof(Pawn_PathFollower), "StartPath",
                            new[] { typeof(LocalTargetInfo), typeof(PathEndMode) }), "Prefix",
                        "Vehicles.Patch_VehiclePathing", HostHash_Vehicles_ASM,
                        "Pawn_PathFollower.StartPath(LocalTargetInfo,PathEndMode)",
                        "载具改道前缀（pawn is VehiclePawn→vehiclePather.StartPath+return false 跳体；否则恒真）——载具走自研寻路系，从不进 vanilla PushRequest，R08 推迟域外"),
                        "R08" + "/" + "Pawn_PathFollower.StartPath(LocalTargetInfo,PathEndMode)" + "/" + "Prefix" + "/" + "Vehicles.Patch_VehiclePathing" + "/" + HostHash_Vehicles_ASM),
                    RowSafe(() => RowEx("R08", AccessTools.Method(typeof(Pawn_PathFollower), "StartPath",
                            new[] { typeof(LocalTargetInfo), typeof(PathEndMode) }), "Prefix",
                        "SnowRabbit.Patch_StartPath", HostHash_SnowRabbit,
                        "Pawn_PathFollower.StartPath(LocalTargetInfo,PathEndMode)",
                        "穿墙前缀（CanPassWalls→写 destination/peMode/moving+posture 后 return false 跳体；否则恒真）——跳体请求不达 PushRequest，无推迟介入"),
                        "R08" + "/" + "Pawn_PathFollower.StartPath(LocalTargetInfo,PathEndMode)" + "/" + "Prefix" + "/" + "SnowRabbit.Patch_StartPath" + "/" + HostHash_SnowRabbit),
                    RowSafe(() => RowEx("R08", AccessTools.Method(typeof(Pawn_PathFollower), "StartPath",
                            new[] { typeof(LocalTargetInfo), typeof(PathEndMode) }), "Prefix",
                        "MilianUpgrade.HarmonyPatches.Pawn_PathFollower_AIUseTeleport_Patch", HostHash_MilianUpgrade,
                        "Pawn_PathFollower.StartPath(LocalTargetInfo,PathEndMode)",
                        "传送前缀（Ability.Activate+StopDead 后 return false 跳体；多重资格门不满足恒真）——同上，跳体请求不达队列"),
                        "R08" + "/" + "Pawn_PathFollower.StartPath(LocalTargetInfo,PathEndMode)" + "/" + "Prefix" + "/" + "MilianUpgrade.HarmonyPatches.Pawn_PathFollower_AIUseTeleport_Patch" + "/" + HostHash_MilianUpgrade),
                    // R16（1 行）：R16=存档排版瘦身（transpiler 只把 InitSaving 体内的
                    // XmlWriter.Create(Stream,XmlWriterSettings) 调用点重定向到 R16.Create）。
                    
                    // cleanupOnSave 开→SafeUnloadManager.CleanupBeforeSaving），void、从不跳原体、
                    // 不写 R16 依赖面（XmlWriterSettings/XmlWriter.Create/ScribeLoader 读链）——
                    // 清理完成后 R16 改向的紧凑 writer 照常产出，写盘语义不变。
                    RowSafe(() => RowEx("R16", AccessTools.Method(typeof(ScribeSaver), "InitSaving", new[] { typeof(string), typeof(string) }), "Prefix",
                        "BulkLoadForTransporters.HarmonyPatches.LoadTransporters.ScribeSaver_InitSaving_Patch", HostHash_BulkLoad,
                        "ScribeSaver.InitSaving(String,String)",
                        "BulkLoad 存前清理 void 前缀（读本 Mod 自身设置→CleanupBeforeSaving，从不跳体不写排版面）——R16 只改 XmlWriter 构造点，两平面正交"),
                        "R16" + "/" + "ScribeSaver.InitSaving(String,String)" + "/" + "Prefix" + "/" + "BulkLoadForTransporters.HarmonyPatches.LoadTransporters.ScribeSaver_InitSaving_Patch" + "/" + HostHash_BulkLoad),
                    
                    
                    //    Get-FileHash 现算全长 SHA256（诊断导出只带前 16 位，已逐位比对一致）。
                    //    本批只写「IL 层面可证无害」者；形状不合规者一律留在 Block，
                    
                    // R01（1 行）：TickManagerUpdate 上 RigorMortis.Tick_Patch 是 void 前缀。
                    // Harmony 语义：void 前缀没有返回值，无从跳原体。方法体是单链——读静态
                    // Current.Game → GetComponent<GameComponent_End>() → ?.AlwaysTick()，
                    // 只调用宿主自身组件的 void 方法；不取 __instance、该方法无参、不写
                    // TickManager 任何字段、无 __result/__state、无分支跳体。R01 预算闸自身
                    // = 转译器只换一个被比较的常量 + postfix 只计数，不读该前缀的产出。
                    // 同形先例：本表已放行的僵尸时钟 void 前缀行（同方法、同形状）。
                    RowSafe(() => RowEx("R01", AccessTools.Method(typeof(TickManager), "TickManagerUpdate"), "Prefix",
                        "RigorMortis.Tick_Patch", HostHash_RigorMortis,
                        "TickManager.TickManagerUpdate()",
                        "RigorMortis 僵尸端时钟 void 前缀（读 Current.Game→GetComponent<GameComponent_End>()→AlwaysTick() 单链；无参、无 __result/__state、不写 TickManager 字段、void 无从跳原体）——R01 只换被比较预算常量并计数，两平面正交"),
                        "R01" + "/" + "TickManager.TickManagerUpdate()" + "/" + "Prefix" + "/" + "RigorMortis.Tick_Patch" + "/" + HostHash_RigorMortis),
                    // ── WS10 1.7 CE 实测兼容行（G8009 / G252 / R20 / G8207）──
                    RowSafe(() => RowEx("G8009", AccessTools.Method(typeof(GasUtility), "PawnGasEffectsTickInterval", new[] { typeof(Pawn), typeof(int) }), "Transpiler",
                        "CombatExtended.HarmonyCE.Harmony_GasUtility+Patch_PawnGasEffectsTickInterval", CeDllHash_3495749827,
                        "GasUtility.PawnGasEffectsTickInterval(Pawn,Int32)",
                        "CE 烟雾毒气 Transpiler；G8009 仅挂 PgiWatch void 只读计数前缀，两平面正交"),
                        "G8009" + "/" + "GasUtility.PawnGasEffectsTickInterval(Pawn,Int32)" + "/" + "Transpiler" + "/" + "CombatExtended.HarmonyCE.Harmony_GasUtility+Patch_PawnGasEffectsTickInterval" + "/" + CeDllHash_3495749827),
                    RowSafe(() => RowEx("G8009", AccessTools.Method(typeof(GasUtility), "PawnGasEffectsTickInterval", new[] { typeof(Pawn), typeof(int) }), "Postfix",
                        "CombatExtended.HarmonyCE.Harmony_GasUtility+Patch_PawnGasEffectsTickInterval", CeDllHash_3495749827,
                        "GasUtility.PawnGasEffectsTickInterval(Pawn,Int32)",
                        "CE 烟雾毒气 Postfix；G8009 仅挂 PgiWatch void 只读计数前缀，两平面正交"),
                        "G8009" + "/" + "GasUtility.PawnGasEffectsTickInterval(Pawn,Int32)" + "/" + "Postfix" + "/" + "CombatExtended.HarmonyCE.Harmony_GasUtility+Patch_PawnGasEffectsTickInterval" + "/" + CeDllHash_3495749827),
                    RowSafe(() => RowEx("G252", AccessTools.Method(typeof(PathFinder), "FindPathNow", new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(TraverseParms), typeof(PathFinderCostTuning?), typeof(PathEndMode), typeof(PathRequest.IPathGridCustomizer) }), "Prefix",
                        "CombatExtended.HarmonyCE.Harmony_PathFinder_FindPathNow", CeDllHash_3495749827,
                        "PathFinder.FindPathNow(IntVec3,...)",
                        "CE 火力压制 FindPathNow 短路 Prefix；G252 Transpiler 只在原体放行时跑 CompleteIfNeeded，正交共存"),
                        "G252" + "/" + "PathFinder.FindPathNow(IntVec3,...)" + "/" + "Prefix" + "/" + "CombatExtended.HarmonyCE.Harmony_PathFinder_FindPathNow" + "/" + CeDllHash_3495749827),
                    RowSafe(() => RowEx("R20", AccessTools.Method(typeof(PathFinder), "FindPathNow", new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(TraverseParms), typeof(PathFinderCostTuning?), typeof(PathEndMode), typeof(PathRequest.IPathGridCustomizer) }), "Prefix",
                        "CombatExtended.HarmonyCE.Harmony_PathFinder_FindPathNow", CeDllHash_3495749827,
                        "PathFinder.FindPathNow(IntVec3,...)",
                        "CE 火力压制 FindPathNow Prefix；R20 Postfix 以 slotInUse 守卫安全 NOP，不借未入体槽位"),
                        "R20" + "/" + "PathFinder.FindPathNow(IntVec3,...)" + "/" + "Prefix" + "/" + "CombatExtended.HarmonyCE.Harmony_PathFinder_FindPathNow" + "/" + CeDllHash_3495749827),
                    RowSafe(() => RowEx("G8207", AccessTools.Method(typeof(PawnCapacityUtility), "CalculateNaturalPartsAverageEfficiency", new[] { typeof(HediffSet), typeof(BodyPartGroupDef) }), "Prefix",
                        "CombatExtended.HarmonyCE.Harmony_PawnCapacityUtility", CeDllHash_3495749827,
                        "PawnCapacityUtility.CalculateNaturalPartsAverageEfficiency(HediffSet,BodyPartGroupDef)",
                        "CE Prefix 门控返回 1f，放行时运行 G8207 无分配 struct 遍历 Transpiler，阶段正交"),
                        "G8207" + "/" + "PawnCapacityUtility.CalculateNaturalPartsAverageEfficiency(HediffSet,BodyPartGroupDef)" + "/" + "Prefix" + "/" + "CombatExtended.HarmonyCE.Harmony_PawnCapacityUtility" + "/" + CeDllHash_3495749827),
                    // ── 数据位（第二批；取消注释即生效；行字段与本批逐字同构）──
                    // Row("N10", AccessTools.Method(typeof(GenRadial), "NumCellsInRadius", new[] { typeof(float) }), "Prefix",
                    //     "CombatExtended.HarmonyCE.Harmony_GenRadial", "GenRadial.NumCellsInRadius(Single)",
                    //     CeYieldDesignRef),      // N10 仅 Diagnostics
                    // Row("N3", AccessTools.Method(typeof(Pawn_HealthTracker), "CheckForStateChange"), "Transpiler",
                    //     "CombatExtended.HarmonyCE.Harmony_Pawn_HealthTracker_CheckForStateChange",
                    //     "Pawn_HealthTracker.CheckForStateChange(DamageInfo?,Hediff)", CeYieldDesignRef),
                    // Row("N5", AccessTools.PropertyGetter(typeof(Hediff), "TendPriority"), "Postfix",
                    //     "CombatExtended.HarmonyCE.Harmony_HediffTendPriority", "Hediff.get_TendPriority()",
                    //     CeYieldDesignRef),
                    // Row("N5", AccessTools.Method(typeof(Pawn_HealthTracker), "CheckForStateChange"), "Transpiler",
                    //     "CombatExtended.HarmonyCE.Harmony_Pawn_HealthTracker_CheckForStateChange",
                    //     "Pawn_HealthTracker.CheckForStateChange(DamageInfo?,Hediff)", CeYieldDesignRef),
                    // Row("R10", AccessTools.Method(typeof(Pawn_HealthTracker), "CheckForStateChange"), "Transpiler",
                    //     "CombatExtended.HarmonyCE.Harmony_Pawn_HealthTracker_CheckForStateChange",
                    //     "Pawn_HealthTracker.CheckForStateChange(DamageInfo?,Hediff)",
                    
                    // 启用前须：① 为目标宿主 DLL 新增当前版本哈希常量（DubsBadHygiene.dll / DubsCentralHeating.dll / Rimatomics.dll）；
                    //            ② IL 正交/实机核实（第三方 Prefix 返回值与目标方法体是否真被跳过、本 Mod 的 Transpiler 改写是否仍成立）——未核实前保持注释，不改变现行 Block 兜底。
                    
                    
                    
                    
                    //     CeYieldDesignRef),  // 组合形态：另需 Gate 放行+组合自检，非单纯让渡
                };
            }
            catch { return new CeYieldRow[0]; }   // 解析环境异常→空表→一切照旧 Block（fail-closed）
        }
        // 让渡生效登记（哪几行正在放行）：模块→行号集合。Audit(s) 起点重置、逐补丁命中时登记；
        // BeforeWrapper 命中只登记不重置。Diagnostics 经 CeYieldReport 读取。
        private static readonly System.Collections.Generic.Dictionary<string, HashSet<int>> CeEngaged =
            new System.Collections.Generic.Dictionary<string, HashSet<int>>();
        
        // G1（细粒度计量）的唯一职责是对 M01-M08 目标面计时：void 前置开表 + finalizer 收时长，
        // 不读方法体语义、不写结果/参数。第三方补丁在场时，被计时的时长=「原体+第三方补丁」的真实
        // 总开销——这正是计量的测量对象，不是前提改写。故 G1 的审计对第三方补丁整体豁免
        // （仅当 CeCoexistence=true；关闭即回今日行为）。豁免次数经 CeYieldReport("G1") 披露。
        private static readonly HashSet<string> MeterExemptModules = new HashSet<string> { "G1" };
        internal const string NoYieldLetterModule = "N10";   // 测量器不降级，让渡仅走 Diagnostics
        private static readonly System.Collections.Generic.Dictionary<string, int> MeterSkipped =
            new System.Collections.Generic.Dictionary<string, int>();
        
        // 判据分界：目标面（Targets）命中仍走逐补丁让渡行（四元组钉定）；
        // watch 面命中且「模块正确性自防御」（逐元素指纹/逐类型落点核验/事件纪元/形态匹配，或
        // 纯测量器——读数基准=改造后环境）时，按宿主程序集哈希放行钉定宿主。fail-closed：
        // 表外宿主、开关关闭、模块无自防御声明的情形一律维持 Block。放行计数经 CeYieldReport 披露。
        // 自防御声明依据（模块→机制）：
        
        
        
        
        //     的 Window 子类，逐个读 CausesMessageBackground 方法体，要求 IL 恒为 2 字节常量返回
        
        //     并额外要求 Verse.ImmediateWindow 的判定恒为 false，否则「跳过即时窗」这一步不成立即停用。
        
        //     无覆写 557、恒 false 0、恒 true 5、非常量 0；
        
        
        //     退到 watch 面，其 watch 面共 57 个方法带第三方补丁（真实待办面清点），逐条补行不经济且
        //     与 R07 的既有处置不对称，故按与 R07 相同的自防御判据纳入。
        
        //     从 SkillRecord.Interval 上移到 Pawn_SkillTracker.SkillsTickInterval(Int32) 后，Interval
        //     退出目标面，但 SkillRecord.Learn 仍留在 Watches() 且带 3 个第三方前缀 + 1 个后缀。R09 的正确性不依赖 Learn——它只改道
        
        //     宿主版本一变即自停；Validate 另行核对宿主程序集哈希。故按形态匹配的判据纳入机制 B。
        
        
        //       连续 8 行 harmony.Patch(..., prefix:)
        
        
        
        
        //       读侧复查段）
        
        
        
        
        //       窗口栈四元组；选中/语言双事件戳在其外，勿据此区间认为已含）
        //   R02 **不够格**（不入名单）：其 Validate 只查政策版本与返回类型, 本体是改写 __result 的
        
        
        //     「模块无自防御声明…一律维持 Block」——属漏记。M06 的自防御依据：它反射读 VEE 补丁的
        //     私有字段（lastOffsetCachedTick / cachedOffset）作为缓存键的一部分，宿主一变读不到即
        //     抛，落到 Block；且它比冲突检查更早认识 VEE。
        
        private static readonly HashSet<string> WatchYieldModules = new HashSet<string>
            { "N3", "N5", "R10", "N10", "N11", "N14", "N16", "R19", "M06", "N7", "R09",
              "R03", "R04", "R06", "R28", "R30", "N4", "N6", "N15" };
        private static readonly string[] WatchYieldHosts = {
            HostHash_VEF, HostHash_Vehicles, HostHash_VMF, HostHash_PRF, CeDllHash_3495749827,
            HostHash_GodHands, HostHash_VNPE, HostHash_MuvLuv, HostHash_PA,
            HostHash_MilianUpgrade, HostHash_UFRecipes, HostHash_BulkLoad, HostHash_RimHUD,
            HostHash_CameraPlus, HostHash_HugsLib, HostHash_MEXY, HostHash_MSF, HostHash_ZombieLand,
            HostHash_SnowRabbit, HostHash_FutureWood, HostHash_VPE,
            HostHash_VEE,
            HostHash_UINotIncluded,   
            
            HostHash_LoadingProgress, // ilyvion.loadingprogress
            HostHash_ZAnimationMod,   // co.uk.epicguru.meleeanimation。**附加条件**：其两处 C 档补丁
                                      // （改返回值 + 跳原体）受自家静态 ForcedHasHeadValue 门控，
                                      // 未开门时前缀恒真原样返回、只写自家静态字段，不触本方判定；
                                      // 门控条件记在此处，宿主一旦更新即哈希失配自动回 Block。
            HostHash_WeatherApparelFW, // ZuoYao.WeatherApparelFramework
            HostHash_ShowHair,         // cat2002.showhair。同程序集 D 档转译器已逐条读完，不写宿主
            CeDllHash_Workshop2,       // CE workshop 3495749827（旧哈希保留兼容）
            CeDllHash_CE17,            // CE workshop 3495749827 1.7 当前哈希
            HostHash_HugsLib2,
            HostHash_SmashTools,
            HostHash_KCSG,
            HostHash_Fortified1,
            HostHash_Fortified2,
            // ── 当前宿主哈希追加：存量旧哈希一律保留 ──
            HostHash_VMF_20261221,
            HostHash_GodHands_20261221,
            HostHash_UFRecipes_20261221,
            HostHash_CameraPlus_20261221,
            HostHash_MSF_20261221,
            HostHash_VPE_20261221,
            HostHash_LoadingProgress_20261221,
            HostHash_KCSG_20261221,
            HostHash_OberoniaAurea
        };
        private static readonly System.Collections.Generic.Dictionary<string, HashSet<string>> WatchYieldEngaged =
            new System.Collections.Generic.Dictionary<string, HashSet<string>>();
        // watch 面框架让渡判定：模块在册 + 方法不在该模块 Targets + 宿主哈希在钉定表 + 总开关开。
        // 全程只读元数据+哈希，不抛出；命中登记（模块→宿主哈希前缀集合）供诊断与一次性信件。
        private static bool WatchYieldSkip(ModuleState s, MethodBase original, Patch patch)
        {
            if (s == null || original == null || patch == null || patch.PatchMethod == null ||
                patch.PatchMethod.DeclaringType == null) return false;
            if (RimLeanMod.Config == null || !RimLeanMod.Config.CeCoexistence) return false;
            if (!WatchYieldModules.Contains(s.Id)) return false;
            if (s.Targets != null && Array.IndexOf(s.Targets, original) >= 0) return false;   // 目标面只认让渡行
            string location = patch.PatchMethod.DeclaringType.Assembly.Location;
            string hostHash;
            if (!HostHashCache.TryGetValue(location, out hostHash))
            {
                try { hostHash = Hash(location); } catch { hostHash = null; }
                if (hostHash != null) HostHashCache[location] = hostHash;
            }
            if (hostHash == null || Array.IndexOf(WatchYieldHosts, hostHash) < 0) return false;
            lock (Sync)
            {
                HashSet<string> set;
                if (!WatchYieldEngaged.TryGetValue(s.Id, out set)) WatchYieldEngaged[s.Id] = set = new HashSet<string>();
                set.Add(hostHash.Substring(0, 8));
                if (s.Id != NoYieldLetterModule && YieldLetteredModules.Add(s.Id)) s.YieldLetterPending = true;   // 会话级一次性（N10 为纯测量器、免发信件）
            }
            return true;
        }
        private static bool MeterExemptSkip(ModuleState s, Patch patch)
        {
            if (s == null || patch == null || patch.PatchMethod == null) return false;
            if (RimLeanMod.Config == null || !RimLeanMod.Config.CeCoexistence) return false;
            if (!MeterExemptModules.Contains(s.Id)) return false;
            lock (Sync)
            {
                int n; MeterSkipped.TryGetValue(s.Id, out n);
                MeterSkipped[s.Id] = n + 1;
                if (s.Id != NoYieldLetterModule && YieldLetteredModules.Add(s.Id)) s.YieldLetterPending = true;   // 首次豁免（N10 为纯测量器、免发信件）
            }
            return true;
        }
        // 让渡匹配（逐补丁）：本模块审计中是否放行该第三方补丁。全程只读元数据+哈希，不抛出。
        private static bool CeYieldSkip(ModuleState s, MethodBase original, Patch patch, string chain, CeYieldRow[] rows)
        {
            if (s == null || original == null || patch == null || patch.PatchMethod == null || rows.Length == 0) return false;
            if (RimLeanMod.Config == null || !RimLeanMod.Config.CeCoexistence) return false;
            MethodInfo pm = patch.PatchMethod;
            if (pm.DeclaringType == null) return false;
            string location = pm.DeclaringType.Assembly.Location;
            string hostHash;
            if (!HostHashCache.TryGetValue(location, out hostHash))
            {
                try { hostHash = Hash(location); } catch { hostHash = null; }
                if (hostHash != null) HostHashCache[location] = hostHash;
            }
            if (hostHash == null) return false;
            for (int i = 0; i < rows.Length; i++)
            {
                CeYieldRow row = rows[i];
                if (!row.Live || row.Method == null || !row.Method.Equals(original)) continue;
                if (!string.Equals(row.ModuleId, s.Id, StringComparison.Ordinal)) continue;
                if (!string.Equals(row.ForeignPatchClass, pm.DeclaringType.FullName, StringComparison.Ordinal)) continue;
                if (!chain.StartsWith(row.PatchKind, StringComparison.OrdinalIgnoreCase)) continue;
                // 私有握手行哈希通道（占位桩恒 false；私有名单由部署侧补齐）。
                if (IsHandshakeSuiteRowHash(row.ForeignHostSha256)) { RememberYield(s, i); return true; }
                bool hashMatch = string.Equals(row.ForeignHostSha256, hostHash, StringComparison.Ordinal)
                    || HostHashEraAliasMatch(row.ForeignHostSha256, hostHash);   // 代际别名：旧哈希与新代哈希成对放行（向后兼容）
                if (!hashMatch) continue;  // 行内哈希与代际别名均不命中 → 该行不生效（fail-closed）
                RememberYield(s, i);
                return true;
            }
            return false;
        }
        // ── 宿主哈希「代际别名」匹配 ─────────────────────────
        // 背景：CeYieldRow.ForeignHostSha256 为单值字段，宿主更新后行内旧哈希失配 → 该行惰性 → fail-closed 回 Block。
        // 处置：旧行与旧哈希原样保留；把当前宿主哈希登记为「新代常量」（HostHash_*_20261221），此处按「旧↔新」成对放行。
        // 来源：原 CeDllHash_3495749827 ↔ CeDllHash_Workshop2 / CeDllHash_CE17 的 CE 特例，原样保留并泛化到 6 个有让渡行的宿主。
        // 仅被 CeYieldSkip 行级通道调用；watch 通道另由 WatchYieldHosts（已并列入新代常量）判定，两者互不替代。
        private static bool HostHashEraAliasMatch(string rowHash, string liveHash)
        {
            return (string.Equals(rowHash, CeDllHash_3495749827, StringComparison.Ordinal)
                    && (string.Equals(liveHash, CeDllHash_Workshop2, StringComparison.Ordinal)
                        || string.Equals(liveHash, CeDllHash_CE17, StringComparison.Ordinal)))
                || (string.Equals(rowHash, HostHash_VMF, StringComparison.Ordinal) && string.Equals(liveHash, HostHash_VMF_20261221, StringComparison.Ordinal))
                || (string.Equals(rowHash, HostHash_MSF, StringComparison.Ordinal) && string.Equals(liveHash, HostHash_MSF_20261221, StringComparison.Ordinal))
                || (string.Equals(rowHash, HostHash_GodHands, StringComparison.Ordinal) && string.Equals(liveHash, HostHash_GodHands_20261221, StringComparison.Ordinal))
                || (string.Equals(rowHash, HostHash_UFRecipes, StringComparison.Ordinal) && string.Equals(liveHash, HostHash_UFRecipes_20261221, StringComparison.Ordinal))
                || (string.Equals(rowHash, HostHash_CameraPlus, StringComparison.Ordinal) && string.Equals(liveHash, HostHash_CameraPlus_20261221, StringComparison.Ordinal))
                || (string.Equals(rowHash, HostHash_VPE, StringComparison.Ordinal) && string.Equals(liveHash, HostHash_VPE_20261221, StringComparison.Ordinal));
        }
        private static void RememberYield(ModuleState s, int rowIndex)
        {
            lock (Sync)
            {
                HashSet<int> set;
                if (!CeEngaged.TryGetValue(s.Id, out set)) CeEngaged[s.Id] = set = new HashSet<int>();
                set.Add(rowIndex);
                
                // 会逐轮重触发一次性信件（约每秒一封）。改为会话级闩——每模块整会话只发一次。
                if (s.Id != NoYieldLetterModule && YieldLetteredModules.Add(s.Id)) s.YieldLetterPending = true;   // 0→N 转变（N10 免发信）
            }
        }
        private static readonly HashSet<string> YieldLetteredModules = new HashSet<string>();
        private static void ResetYields(ModuleState s)
        {
            lock (Sync)
            {
                HashSet<int> set;
                if (CeEngaged.TryGetValue(s.Id, out set)) set.Clear();
                HashSet<string> watch;
                if (WatchYieldEngaged.TryGetValue(s.Id, out watch)) watch.Clear();   // watch 框架让渡同步按轮重建
                MeterSkipped[s.Id] = 0;   // 计量豁免计数按轮重建（诊断值=本轮豁免次数）
            }
        }
        // 让渡明细（Diagnostics 读数）：active=N/Live rows=… host=钉定哈希前缀。off=开关关；0 行=无匹配补丁在场。
        public static string BlockReport(string moduleId)
        {
            
            // 每个第三方补丁的 owner/签名/宿主哈希前8/放行通道判定——B 类疑点的定位依据。
            var sb = new System.Text.StringBuilder();
            foreach (ModuleState s in Modules)
            {
                if (!string.Equals(s.Id, moduleId, StringComparison.Ordinal)) continue;
                sb.Append(s.Id).Append(' ').Append(s.Blocked ? "BLOCKED: " + s.Reason : (s.Active ? "active" : "inactive")).Append('\n');
                if (s.Dependencies == null) return sb.ToString();
                foreach (MethodBase method in s.Dependencies)
                {
                    if (method == null) continue;
                    object info = Harmony.GetPatchInfo(method);
                    if (info == null) continue;
                    foreach (FieldInfo field in info.GetType().GetFields(AccessTools.all))
                    {
                        IEnumerable items = field.GetValue(info) as IEnumerable;
                        if (items == null) continue;
                        foreach (object item in items)
                        {
                            Patch patch = item as Patch;
                            if (patch == null || OurPatch(patch)) continue;
                            string owner = patch.owner ?? "?";
                            string sig = patch.PatchMethod != null && patch.PatchMethod.DeclaringType != null
                                ? patch.PatchMethod.DeclaringType.FullName + "::" + patch.PatchMethod.Name : "?";
                            string loc = patch.PatchMethod != null && patch.PatchMethod.DeclaringType != null
                                ? patch.PatchMethod.DeclaringType.Assembly.Location : null;
                            string hash8 = null;
                            if (loc != null) { HostHashCache.TryGetValue(loc, out hash8); if (hash8 == null) { try { hash8 = Hash(loc); if (hash8 != null) HostHashCache[loc] = hash8; } catch { } } }
                            bool approved = Approved(method, patch);
                            sb.Append("  ").Append(method.DeclaringType.FullName).Append('.').Append(method.Name)
                              .Append(' ').Append(field.Name)
                              .Append(" owner=").Append(owner)
                              .Append(" sig=").Append(sig)
                              .Append(" host=").Append(hash8 != null ? hash8.Substring(0, 8) : "?")
                              .Append(approved ? " [approved]" : "")
                              .Append('\n');
                        }
                    }
                }
                sb.Append(CeYieldReport(moduleId)).Append('\n');
                int on; ObservationYield.TryGetValue(moduleId, out on);
                if (on > 0) sb.Append("obs-yield=").Append(on).Append('\n');
                return sb.ToString();
            }
            return moduleId + ": not found\n";
        }
        public static string CeYieldReport(string moduleId)
        {
            if (RimLeanMod.Config == null) return "ce-yield[config-missing]";
            if (!RimLeanMod.Config.CeCoexistence) return "ce-yield[off]";
            int live = 0, active = 0; string host = null;
            var names = new List<string>();
            lock (Sync)
            {
                HashSet<int> engaged;
                CeEngaged.TryGetValue(moduleId, out engaged);
                for (int i = 0; i < CeYieldRows.Length; i++)
                {
                    CeYieldRow row = CeYieldRows[i];
                    if (!string.Equals(row.ModuleId, moduleId, StringComparison.Ordinal) || !row.Live) continue;
                    live++;
                    if (engaged != null && engaged.Contains(i))
                    {
                        active++; names.Add(row.MethodName);
                        if (host == null) host = row.ForeignHostSha256;
                    }
                }
            }
            if (active == 0)
            {
                
                int meter; MeterSkipped.TryGetValue(moduleId, out meter);
                HashSet<string> watch; WatchYieldEngaged.TryGetValue(moduleId, out watch);
                if (meter > 0 || (watch != null && watch.Count > 0))
                    return "ce-yield[rows=0/" + live + " meter-skip=" + meter +
                        " watch-hosts=" + (watch == null ? 0 : watch.Count) + "]";
                return "ce-yield[active=0/" + live + "]";
            }
            int meterN; MeterSkipped.TryGetValue(moduleId, out meterN);
            HashSet<string> watchSet; WatchYieldEngaged.TryGetValue(moduleId, out watchSet);
            return "ce-yield[active=" + active + "/" + live + " host=" +
                (host.Length > 12 ? host.Substring(0, 8) + "…" + host.Substring(host.Length - 4) : host) +
                " rows=" + string.Join(",", names.ToArray()) + "]" +
                (meterN > 0 ? " meter-skip=" + meterN : "") +
                (watchSet != null && watchSet.Count > 0 ? " watch-hosts=" + string.Join(",", watchSet.ToArray()) : "");
        }
        
        // 判据一行未改——任何一条未核定仍然 Block 整个模块；改的只是 reason 怎么拼、报几条。
        // 动机：
        //   ① 每模块只报第一个失败点时，「补一行让渡、等下一轮」不收敛，
        //      而 23 个 Block 模块的依赖面合计有 150 个第三方补丁 / 3463 个方法。
        //   ② 实测：诊断导出的补丁种类与登记表**对不上**
        //      （N15 诊断写 Prefixes 而登记表是 postfixes=1；N3 诊断写 Transpilers 而登记表是 prefixes=1）。
        //      原 reason 只有 field.Name + patchMethod.ToString()，既不带补丁类声明类型、也不带程序集，
        //      定位不到具体补丁类，因而无法判断是诊断写错还是登记表写错。
        // ④ 级智能共存裁决唯一门卫入口：画像 → 策略裁决 → 计数/打点/落码；异常 fail-closed 收口。
        // 返回裁决供 InspectEffects 决定是否计入 failures；画像/裁决异常一律 BLOCK_PROFILER_THROW。
        // R17-B01：§8.2 放行日志会话级去重表（风格同 ObservationLogged）。
        private static readonly HashSet<string> CoexistAllowLogged = new HashSet<string>();

        private static string CoexistFeatureSummary(ForeignPatchProfile p)
        {
            if (p == null) return "无";
            var parts = new List<string>();
            if (p.WritesOwnState) parts.Add("WritesOwnState");
            if (p.ReadsTargetFields) parts.Add("ReadsTargetFields");
            if (p.ReadsTargetInstanceOrArgs) parts.Add("ReadsTargetInstanceOrArgs");
            if (p.CallsVanillaDiagnostics) parts.Add("CallsVanillaDiagnostics");
            if (p.CapturesVanillaReference) parts.Add("CapturesVanillaReference");
            return parts.Count == 0 ? "无" : string.Join(",", parts.ToArray());
        }

        // T15 E5: coexist-allow is quiet by default: VerboseCoexist() off => count only, no per-item log;
        // startup INFO line appends CoexistAllowSummaryText(). RIMLEAN_DIAG_VERBOSE_COEXIST=1 restores per-item logs.
        private static bool VerboseCoexist()
        {
            try { return Environment.GetEnvironmentVariable("RIMLEAN_DIAG_VERBOSE_COEXIST") == "1"; } catch { return false; }
        }
        private static readonly Dictionary<string, int> CoexistAllowByCode = new Dictionary<string, int>(StringComparer.Ordinal);
        private static string CoexistAllowSummaryText()
        {
            lock (Sync)
            {
                int total = 0;
                var parts = new List<string>();
                foreach (KeyValuePair<string, int> kv in CoexistAllowByCode) { total += kv.Value; parts.Add(kv.Key + ":" + kv.Value); }
                parts.Sort(StringComparer.Ordinal);
                return "共存放行汇总=" + total + " 策略分布=" + (parts.Count == 0 ? "无" : string.Join(",", parts.ToArray()));
            }
        }
        // R17-B01：§8.2 放行日志（每模块/目标/补丁/码一次；Verse.Log 不可用时静默跳过）。特征标签避内部审计词汇（§8.2 词汇净化）。
        private static void LogCoexistAllow(ModuleState s, MethodBase original, ForeignPatchProfile p, CoexistVerdict v, bool cacheHit)
        {
            if (s == null || v == null) return;
            string target = original != null ? ((original.DeclaringType != null ? original.DeclaringType.FullName : "?") + "::" + original.Name) : "?";
            string patchDesc = p != null ? (p.PatchClassFullName ?? "?") + "::" + CoexistPolicy.ShortMethodName(p.PatchMethodFullName ?? "?") : "?"; // R18-NB01：方法取短名避免类名重复（PatchMethodFullName 本身含类名）
            string key = (s.Id ?? "?") + "|" + target + "|" + patchDesc + "|" + (v.ReasonCode ?? "?");
            lock (Sync)
            {
                if (!CoexistAllowLogged.Add(key)) return;
                string allowCode = v.ReasonCode ?? "?";
                int allowCnt; CoexistAllowByCode.TryGetValue(allowCode, out allowCnt); CoexistAllowByCode[allowCode] = allowCnt + 1;
                if (!VerboseCoexist()) return;
                try
                {
                    Log.Message("[RimLean] 共存放行: " + (s.Id ?? "?") + " " + target + " [" + CoexistPolicy.ChannelCn(p != null ? p.Channel : PatchChannel.Unknown) + "] ← " + patchDesc + "｜策略=COEXIST_ALLOW:" + (v.ReasonCode ?? "?") + "｜特征=" + CoexistFeatureSummary(p) + "｜缓存=" + (cacheHit ? "hit" : "miss"));
                }
                catch { }
            }
        }

        internal static CoexistVerdict AdjudicateForeignPatch(ModuleState s, MethodBase original, Patch patch,
            PatchChannel ch, ForeignPatchProfile p, bool isWatchOnly)
        {
            var fallback = new CoexistVerdict
            {
                Kind = CoexistDecisionKind.Block,
                ReasonCode = CoexistCodes.BLOCK_PROFILER_THROW,
                ChineseDetail = "共存裁决时第三方补丁分析失败：已按保守策略拦截（未改动游戏行为）"
            };
            try
            {
                CoexistPolicyRegistryData.PopulateRegistry();
                MethodInfo pm = patch != null ? patch.PatchMethod : null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int cacheHitsBefore = CoexistStats.ProfileCacheHits; // R17-B01：放行日志缓存 hit/miss 判定
                bool profileFetched = false;
                if (p == null)
                {
                    try { p = ForeignPatchProfiler.GetProfile(pm, ch); profileFetched = true; } // R17-B01
                    catch (Exception e) when (SafeCatch.IsRecoverable(e))
                    {
                        SafeCatch.Note(e, "AdjudicateForeignPatch.GetProfile");
                        if (s != null) { s.LastCoexist = fallback; s.BlockCode = "COEXIST_BLOCK"; s.CoexistBlockCount++; Probe.NoteCoexistBlock(fallback.ReasonCode); } // R10-S2-B02 + R12-N1：与外层 catch 同口径落码+计数
                        return fallback;
                    }
                }
                CoexistVerdict v = CoexistPolicy.Adjudicate(s, original, patch, ch, p, isWatchOnly);
                sw.Stop();
                CoexistStats.AddAdjudicateMs(sw.ElapsedMilliseconds);
                if (s != null)
                {
                    s.LastCoexist = v;
                    if (v.Kind == CoexistDecisionKind.Allow)
                    {
                        s.CoexistAllowCount++;
                        Probe.NoteCoexistAllow(v.ReasonCode);
                        LogCoexistAllow(s, original, p, v, profileFetched && CoexistStats.ProfileCacheHits > cacheHitsBefore); // R17-B01：§8.2 放行日志（去重一次）
                        if (s.BlockCode == null || !s.BlockCode.StartsWith("COEXIST_", System.StringComparison.Ordinal)) s.BlockCode = ""; // R15-N01：同轮已落 COEXIST_* 码不得被 Allow 静默清零
                    }
                    else if (v.Kind == CoexistDecisionKind.Yield)
                    {
                        s.BlockCode = "COEXIST_YIELD";
                        // R17-B01：§8.2 Yield 提示（会话级一次，沿用 YieldLetterPending 的 YieldLetteredModules 闩）。
                        lock (Sync)
                        {
                            if (s.Id != NoYieldLetterModule && YieldLetteredModules.Add(s.Id))
                            {
                                s.YieldLetterPending = true;
                                string behPhrase = CoexistPolicy.FirstBehaviorPhrase(p, v); // R18-NB02：模板行为短语括注（与 BuildBlockReason 同源）
                                if (behPhrase.StartsWith("的", StringComparison.Ordinal)) behPhrase = behPhrase.Substring(1);
                                try { Log.Message("本模块已主动让路：检测到 " + (p != null && !string.IsNullOrEmpty(p.PatchClassFullName) ? p.PatchClassFullName : "第三方") + " 的补丁（" + behPhrase + "），其行为已覆盖本模块的作用，本模块保持关闭。"); } catch { }
                            }
                        }
                    }
                    else
                    {
                        s.CoexistBlockCount++;
                        Probe.NoteCoexistBlock(v.ReasonCode);
                        // 类别码落 BlockCode（INV-P10 / DESIGN §8.1 步骤 4）；规则子码保留在 LastCoexist.ReasonCode。
                        s.BlockCode = "COEXIST_BLOCK";
                    }
                }
                return v;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "AdjudicateForeignPatch");
                if (s != null) { s.LastCoexist = fallback; s.BlockCode = "COEXIST_BLOCK"; s.CoexistBlockCount++; Probe.NoteCoexistBlock(fallback.ReasonCode); } // R12-N1：与正常 Block 同口径计数+打点
                return fallback;
            }
            catch (Exception e)
            {
                // 非可恢复（OOM / 栈不足 / 线程中止等）必重抛，不吞资源异常（DESIGN §2.4 / MEMORY C2）。
                SafeCatch.NoteFatal(e);
                throw;
            }
        }

        // T15 E3: dedupe-key parts cached (MethodInfo -> type|name|token|params, Type -> assembly-qualified name).
        // All parts are pure metadata strings; dedupeKey stays byte-identical. Dynamic token exception fires once.
        private static readonly Dictionary<MethodInfo, string> DedupeMethodPartCache = new Dictionary<MethodInfo, string>();
        private static readonly Dictionary<Type, string> DedupeTypePartCache = new Dictionary<Type, string>();
        private static string DedupeTypePart(Type t)
        {
            string hit;
            lock (Sync) { if (DedupeTypePartCache.TryGetValue(t, out hit)) return hit; }
            string fresh = t.AssemblyQualifiedName;
            lock (Sync) { DedupeTypePartCache[t] = fresh; }
            return fresh;
        }
        private static string DedupeMethodPart(MethodInfo m)
        {
            string hit;
            lock (Sync) { if (DedupeMethodPartCache.TryGetValue(m, out hit)) return hit; }
            string tokenPart;
            try { tokenPart = m.MetadataToken.ToString("X8", CultureInfo.InvariantCulture); }
            catch { tokenPart = "dyn"; }
            string paramPart = string.Join(",", m.GetParameters().Select(prm => prm.ParameterType.AssemblyQualifiedName ?? prm.ParameterType.FullName ?? "?").ToArray());
            string typePart = m.DeclaringType != null ? DedupeTypePart(m.DeclaringType) : "?";
            string fresh = typePart + "|" + m.Name + "|" + tokenPart + "|" + paramPart;
            lock (Sync) { DedupeMethodPartCache[m] = fresh; }
            return fresh;
        }
        private static List<string> InspectEffects(ModuleState s, MethodBase original, object info)
        {
            if (info == null) return null;
            List<string> failures = null;
            var seenPatch = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, IEnumerable> entry in PatchEntriesOf(info))
            {
                string fieldName = entry.Key;
                foreach (object item in entry.Value)
                {
                    Patch patch = item as Patch;
                    if (patch != null && patch.PatchMethod != null)
                    {
                        string dedupeKey = (patch.owner ?? "") + "|" + DedupeMethodPart(patch.PatchMethod) + "|" + ForeignPatchProfiler.FromFieldName(fieldName);
                        if (!seenPatch.Add(dedupeKey)) continue;
                    }
                    // ① 自有补丁 / 既有批准合同：跳过。
                    if (patch == null || OurPatch(patch) || Approved(original, patch)) continue;
                    // ② 私有握手通道占位（公开仓草稿恒 false；私有名单由部署侧补齐，见 IsHandshakeSuitePatch 注释）。
                    if (IsHandshakeSuitePatch(patch)) continue;
                    // ③ 既有快径（人工特例点名 / 计量豁免 / 被动观测 / CE 让渡 / watch 让渡 / 观测后缀），原语义一字未改。
                    long _tsFlag = System.Diagnostics.Stopwatch.GetTimestamp();
                    bool flaggedSkip = IsFlaggedPerfPatch(patch);
                    FlaggedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsFlag;
                    if (flaggedSkip) continue;
                    if (MeterExemptSkip(s, patch)) continue;
                    bool isWatchOnly = s.Targets != null && Array.IndexOf(s.Targets, original) < 0;
                    long _tsPass = System.Diagnostics.Stopwatch.GetTimestamp();
                    bool passiveSkip = Passive(patch.PatchMethod, fieldName);
                    PassiveTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsPass;
                    if (passiveSkip) continue;
                    long _tsYield = System.Diagnostics.Stopwatch.GetTimestamp();
                    bool ceYieldSkip = CeYieldSkip(s, original, patch, fieldName, CeYieldRows);
                    bool watchYieldSkip = !ceYieldSkip && WatchYieldSkip(s, original, patch);
                    YieldTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsYield;
                    if (ceYieldSkip || watchYieldSkip) continue;
                    if (isWatchOnly && WatchYieldModules.Contains(s.Id) &&
                        (fieldName.Equals("finalizers", StringComparison.OrdinalIgnoreCase) ||
                         fieldName.Equals("postfixes", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    long _tsObs = System.Diagnostics.Stopwatch.GetTimestamp();
                    bool obsSkip = ObservationPostfix(s, patch.PatchMethod, fieldName, HostHashOf(patch));
                    ObsTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsObs;
                    if (obsSkip) continue;

                    // ④ 级智能共存裁决（总开关关闭时全量回退旧行为：计入 failures）。
                    if (CoexistAdjudication)
                    {
                        PatchChannel ch = ForeignPatchProfiler.FromFieldName(fieldName);
                        long _tsAdj = System.Diagnostics.Stopwatch.GetTimestamp();
                        CoexistVerdict v = AdjudicateForeignPatch(s, original, patch, ch, null, isWatchOnly);
                        AdjudicateAllTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsAdj;
                        string condFailCode = null, condFailDetail = null;
                        bool condFailed = false;
                        if (v.Kind == CoexistDecisionKind.Allow && v.Conditional)
                        {
                            long _tsCond = System.Diagnostics.Stopwatch.GetTimestamp();
                            condFailed = !VerifyConditionalAnchorInPlace(s, original, out condFailCode, out condFailDetail);
                            CondTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsCond;
                        }
                        if (v.Kind != CoexistDecisionKind.Allow || condFailed)
                        {
                            if (failures == null) failures = new List<string>();
                            ForeignPatchProfile profBlock = null; // R17-B01：失败串补 §8.2 中文行为句（④ 级裁决已画像，命中缓存无重复扫描）
                            try { profBlock = ForeignPatchProfiler.GetProfile(patch.PatchMethod, ch); }
                            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "InspectEffects.block_reason_profile"); }
                            failures.Add(DescribeUncleared(original, fieldName, patch) +
                                " ｜共存码=" + (condFailed ? (condFailCode ?? "?") : (v.ReasonCode ?? "?")) + " ｜" + (condFailed ? (condFailDetail ?? "") : CoexistPolicy.BuildBlockReason(s, profBlock, v)));
                        }
                    }
                    else
                    {
                        if (failures == null) failures = new List<string>();
                        failures.Add(DescribeUncleared(original, fieldName, patch));
                    }
                }
            }
            return failures;
        }

        private static string DescribeUncleared(MethodBase original, string kind, Patch patch)
        {
            MethodInfo pm = patch.PatchMethod;
            string cls = pm == null || pm.DeclaringType == null ? "<动态方法>" : pm.DeclaringType.FullName;
            string asm = "<未知宿主>", hash = "<无哈希>";
            try
            {
                if (pm != null && pm.DeclaringType != null && pm.DeclaringType.Assembly != null)
                {
                    Assembly asm0 = pm.DeclaringType.Assembly;
                    string loc = asm0.Location;
                    if (string.IsNullOrEmpty(loc))
                    {
                        string an;
                        try { an = asm0.GetName() != null ? asm0.GetName().Name : null; } catch { an = null; }
                        asm = "<动态:" + (string.IsNullOrEmpty(an) ? "无程序集名" : an) + ">";
                        hash = "<动态无盘面哈希>";
                    }
                    else
                    {
                        asm = System.IO.Path.GetFileName(loc);
                        string h;
                        if (!HostHashCache.TryGetValue(loc, out h)) { try { h = Hash(loc); } catch { h = null; } if (h != null) HostHashCache[loc] = h; }
                        hash = h != null && h.Length >= 16 ? h.Substring(0, 16) : (h ?? "<无哈希>");
                    }
                }
            }
            catch { }
            return kind + " ← " + cls + " ｜宿主=" + asm + " ｜sha256=" + hash +
                " ｜方法=" + (pm == null ? "<动态>" : pm.ToString());
        }
        public static void BeforeWrapper(MethodBase original, object patchInfo)
        {
            if (internalWrite || shuttingDown || original == null) return;
            Interlocked.Increment(ref revision);
            if (original == wrapper) { StopAll("执行链观察器自身变化"); return; }
            foreach (ModuleState s in Modules)
            {
                if (s.Blocked || s.Dependencies == null || Array.IndexOf(s.Dependencies, original) < 0) continue;
                try
                {
                    
                    List<string> bad = InspectEffects(s, original, patchInfo);
                    if (bad != null && bad.Count > 0)
                        Block(s, "依赖合同变化：" + original.DeclaringType.FullName + "." + original.Name +
                            "（" + bad.Count + " 处）：" + string.Join(" ‖ ", bad.GetRange(0, bad.Count < MaxReasonDetail ? bad.Count : MaxReasonDetail).ToArray()));
                }
                catch (Exception e) { Block(s, "依赖效果不可解析：" + Gate.Desc(e)); }
            }
        }
        
        private const int MaxReasonDetail = 8;
        private static void Audit(ModuleState s)
        {
            if (s.Blocked || s.Dependencies == null) return;
            long _tsAudit = System.Diagnostics.Stopwatch.GetTimestamp();
            ResetYields(s);   
            try
            {
                
                // Block 判据未变：有 ≥1 条即整模块 Block；变的是 reason 报全、报全时带声明类型/程序集/宿主哈希。
                List<string> all = null;
                foreach (MethodBase method in s.Dependencies)
                {
                    long _tsPi = System.Diagnostics.Stopwatch.GetTimestamp();
                    Patches patchInfoForAudit = GetPatchInfoCached(method);
                    PatchInfoTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _tsPi;
                    List<string> bad = InspectEffects(s, method, patchInfoForAudit);
                    if (bad == null) continue;
                    if (all == null) all = new List<string>();
                    foreach (string one in bad)
                        all.Add(method.DeclaringType.FullName + "." + method.Name + " → " + one);
                }
                if (all == null || all.Count == 0) return;
                int shown = all.Count < MaxReasonDetail ? all.Count : MaxReasonDetail;
                string detail = string.Join(" ‖ ", all.GetRange(0, shown).ToArray());
                if (all.Count > shown)
                {
                    var rest = new List<string>();
                    for (int i = shown; i < all.Count; i++)
                    {
                        int arrow = all[i].IndexOf(" → ", StringComparison.Ordinal);
                        rest.Add(arrow > 0 ? all[i].Substring(0, arrow) : all[i]);
                    }
                    detail += " ‖ …另有 " + (all.Count - shown) + " 处（方法名）：" +
                        string.Join(" ‖ ", rest.ToArray());
                }
                Block(s, "依赖合同未闭合（全部 " + all.Count + " 处）：" + detail);
            }
            catch (Exception e) { Block(s, "依赖效果核证失败：" + Gate.Desc(e)); }
            finally { AuditModuleAdd(s != null ? s.Id : "?", System.Diagnostics.Stopwatch.GetTimestamp() - _tsAudit); }
        }
        private static void AuditAll(bool typesChanged)
        {
            if (auditing)
            {
                lastAuditRoundCompleted = false; lastAuditRoundNote = "early-return: audit already in progress";
                return;
            }
            // R1 B1：急停/禁周期审计时入口直接消费 revision 并返回（无开关无急停时逐字旧行为；一次性启动 Audit(s) 不经此入口不受影响）。
            if ((RimLeanMod.Config != null && RimLeanMod.Config.KillActive) || DiagNoPeriodicAudit()) { auditedRevision = ContractRevision; lastAuditRoundCompleted = false; lastAuditRoundNote = "skipped: kill-switch or diagnostic no-periodic-audit"; return; }
            auditing = true;
            int start = ContractRevision;
            bool completed = false;
            bool roundFailed = false;
            try
            {
                ClearPatchInfoCache();
                foreach (ModuleState s in Modules)
                {
                    try { if (typesChanged && !initializingComplete) Validate(s); else if (typesChanged) Revalidate(s); Audit(s); }
                    catch (Exception e) when (SafeCatch.IsRecoverable(e))
                    {
                        // P0-2：逐模块隔离——单模块逃逸不中止整轮、不穿透调用方；本轮不算干净完成，
                        // auditedRevision 不推进，下次入口（MainThread getter/Pump）将重试整轮。
                        roundFailed = true;
                        SafeCatch.Note(e, "AuditAll:" + (s != null ? s.Id : "?"));
                        try { Probe.ReportException(-1, s != null ? s.Id : "?", e); } catch (Exception re) when (SafeCatch.IsRecoverable(re)) { SafeCatch.Note(re, "AuditAll.ReportException"); }
                        try { Log.Error("[RimLean] 审计模块异常已隔离：" + (s != null ? s.Id : "?") + "：" + Gate.Desc(e)); } catch { }
                    }
                }
                completed = !roundFailed;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                completed = false;
                SafeCatch.Note(e, "AuditAll.round");
                try { Log.Error("[RimLean] 审计整轮异常已隔离：" + Gate.Desc(e)); } catch { }
            }
            finally
            {
                auditing = false;
                if (completed) auditedRevision = start;
                lastAuditRoundCompleted = completed;
                lastAuditRoundNote = completed ? "completed" : "incomplete: exception isolated, auditedRevision not advanced";
            }
        }
        // T17 P0-1: manual revalidation entry for the settings-page button.
        // Thin wrapper over AuditAll(true): the auditing re-entry guard inside AuditAll
        // makes repeated clicks safe; must be called on the UI/main thread.
        // P0-2/M3：签名仍为 void 不变；早退/未完成时不再假报完成——结果如实写
        // LastAuditRoundCompleted / LastAuditRoundNote（审计中=early-return，kill 跳过=skipped，异常隔离=incomplete），并记一条警告日志。
        public static void ManualRevalidate()
        {
            AuditAll(true);
            if (!lastAuditRoundCompleted)
            {
                try { Log.Warning("[RimLean] 手动重验未完整完成：" + LastAuditRoundNote); } catch { }
            }
        }
        // P1-08：Harmony 认证哈希缓存，键=(Location, Length, LastWriteTimeUtc)；文件时间/大小变即失效重算。
        private static string harmonyHashCacheKey;
        private static bool harmonyHashCached, harmonyHashCertified;
        /// <summary>当前 Harmony 文件的 SHA256 是否在历史快照清单内（仅作诊断；带文件指纹缓存）。</summary>
        public static bool IsCertifiedHarmonyHash()
        {
            try
            {
                string loc = typeof(Harmony).Assembly.Location;
                var fi = new FileInfo(loc);
                string key = loc + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
                if (harmonyHashCached && string.Equals(harmonyHashCacheKey, key, StringComparison.Ordinal))
                    return harmonyHashCertified;
                harmonyHashCertified = Array.IndexOf(KnownHarmonyHashes, Hash(loc)) >= 0;
                harmonyHashCacheKey = key;
                harmonyHashCached = true;
                return harmonyHashCertified;
            }
            catch { return false; }
        }
        /// <summary>按主版本号与关键补丁包装器可用性判定 Harmony 是否适配 1.7，避免工坊小更新引发误停。</summary>
        public static bool IsKnownHarmony()
        {
            if (IsCertifiedHarmonyHash()) return true;
            try
            {
                Version ver = typeof(Harmony).Assembly.GetName().Version;
                return ver != null && ver.Major >= 3 &&
                    AccessTools.Method("HarmonyLib.PatchFunctions:UpdateWrapper") != null;
            }
            catch { return false; }
        }
        private static string JsonEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\\') sb.Append("\\\\");
                else if (ch == '"') sb.Append("\\\"");
                else if (ch == '\r') sb.Append("\\r");
                else if (ch == '\n') sb.Append("\\n");
                else if (ch == '\t') sb.Append("\\t");
                else if (ch < ' ') { }
                else sb.Append(ch);
            }
            return sb.ToString();
        }
        private static string[] ExtractConflictIds(ModuleState s, string detail)
        {
            var res = new List<string>();
            if (!string.IsNullOrEmpty(detail))
            {
                int idx = detail.IndexOf("与已装模块 ", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    int start = idx + 6;
                    int end = detail.IndexOf('（', start);
                    if (end < 0) end = detail.Length;
                    string listStr = detail.Substring(start, end - start);
                    foreach (string part in listStr.Split(new[] { '、', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        if (!res.Contains(part)) res.Add(part);
                }
            }
            if (res.Count == 0 && s != null) res.Add(s.Id);
            return res.ToArray();
        }
        private static string SafeSelfSha16()
        {
            if (!string.IsNullOrEmpty(cachedSelfSha16)) return cachedSelfSha16;
            try
            {
                string h = Hash(typeof(Gate).Assembly.Location);
                cachedSelfSha16 = h != null && h.Length >= 16 ? h.Substring(0, 16) : (h ?? "");
            }
            catch { cachedSelfSha16 = ""; }
            return cachedSelfSha16;
        }
        private static string SafeGameVer()
        {
            if (!string.IsNullOrEmpty(cachedGameVersion)) return cachedGameVersion;
            try { cachedGameVersion = VersionControl.CurrentVersionString ?? "1.7"; }
            catch { cachedGameVersion = "1.7"; }
            return cachedGameVersion;
        }
        private static void RecordBypassAudit(ModuleState s, string bypassKind, string detailText, string outcome, string errDetail)
        {
            string utc = DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            string[] cWith = bypassKind == "soft-conflict" ? ExtractConflictIds(s, detailText) : new[] { s.Id };
            string summary = utc + " | " + s.Id + " | " + bypassKind + " | " + outcome
                + (string.IsNullOrEmpty(errDetail) ? "" : " | " + errDetail);
            if (DebugBypassRecords.Count < 100) DebugBypassRecords.Add(summary);
            if (RimLeanMod.Config != null && outcome != "restored") RimLeanMod.Config.DebugBypassCount++;

            try
            {
                string dir = DebugForceLogDirectoryOverride;
                if (string.IsNullOrEmpty(dir))
                    dir = Path.Combine(GenFilePaths.ConfigFolderPath, "RimLeanDebugForce");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "bypass-" + DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture) + ".jsonl");
                const long maxBytes = 8L * 1024 * 1024;
                if (File.Exists(path) && new FileInfo(path).Length >= maxBytes)
                {
                    if (RimLeanMod.Config != null) RimLeanMod.Config.DebugBypassLogFailed++;
                    return;
                }
                if (bypassBytesWritten >= maxBytes)
                {
                    if (RimLeanMod.Config != null) RimLeanMod.Config.DebugBypassLogFailed++;
                    return;
                }

                var tArr = new System.Text.StringBuilder();
                tArr.Append('[');
                if (s != null && s.Targets != null)
                {
                    bool firstT = true;
                    for (int i = 0; i < s.Targets.Length; i++)
                    {
                        if (s.Targets[i] == null) continue;
                        if (!firstT) tArr.Append(',');
                        tArr.Append('"').Append(JsonEsc(ConflictEngine.NormalizeTargetKey(s.Targets[i]))).Append('"');
                        firstT = false;
                    }
                }
                tArr.Append(']');

                var cwArr = new System.Text.StringBuilder();
                cwArr.Append('[');
                for (int i = 0; i < cWith.Length; i++)
                {
                    if (i > 0) cwArr.Append(',');
                    cwArr.Append('"').Append(JsonEsc(cWith[i])).Append('"');
                }
                cwArr.Append(']');

                string sess = RimLeanMod.Config != null ? RimLeanMod.Config.DebugForceSessionId : "";
                string line = "{\"schema\":1"
                    + ",\"utc\":\"" + JsonEsc(utc) + "\""
                    + ",\"sessionId\":\"" + JsonEsc(sess) + "\""
                    + ",\"dllSha16\":\"" + JsonEsc(SafeSelfSha16()) + "\""
                    + ",\"gameVersion\":\"" + JsonEsc(SafeGameVer()) + "\""
                    + ",\"moduleId\":\"" + JsonEsc(s != null ? s.Id : "") + "\""
                    + ",\"targets\":" + tArr
                    + ",\"conflictWith\":" + cwArr
                    + ",\"conflictDetail\":\"" + JsonEsc(detailText) + "\""
                    + ",\"bypassKind\":\"" + JsonEsc(bypassKind) + "\""
                    + ",\"reason\":\"DebugForce=true 且玩家已勾选，强制测试\""
                    + ",\"outcome\":\"" + JsonEsc(outcome) + "\""
                    + ",\"detail\":\"" + JsonEsc(errDetail) + "\"}\n";
                File.AppendAllText(path, line, new System.Text.UTF8Encoding(false));
                bypassBytesWritten += System.Text.Encoding.UTF8.GetByteCount(line);
            }
            catch
            {
                if (RimLeanMod.Config != null) RimLeanMod.Config.DebugBypassLogFailed++;
            }
        }
        // T12-A · D01 只读探针：Validate 失败分支 append-only JSONL；有界（500 行 / 2 MB），探针自身异常吞入不影响启动。
        private static string validateProbePath;
        private static int validateProbeLines;
        private const int ValidateProbeMaxLines = 500;
        private const long ValidateProbeMaxBytes = 2L * 1024 * 1024;
        private static readonly Guid validateProbeRunId = Guid.NewGuid();

        private static void RecordValidateProbe(ModuleState s, string failure)
        {
            string probeError = null;
            try
            {
                if (s == null) return;
                string dir;
                try { dir = Path.Combine(GenFilePaths.ConfigFolderPath, "RimLeanLogs"); Directory.CreateDirectory(dir); }
                catch (Exception e) { probeError = "dir:" + Gate.Desc(e); return; }
                if (validateProbePath == null)
                    validateProbePath = Path.Combine(dir, "rimlean-validateprobe-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".jsonl");
                try
                {
                    var fi = new FileInfo(validateProbePath);
                    if (fi.Exists && fi.Length >= ValidateProbeMaxBytes) return;
                }
                catch { }
                if (validateProbeLines >= ValidateProbeMaxLines) return;

                var targetsJson = new System.Text.StringBuilder();
                MethodBase[] targets = s.Dependencies ?? s.Targets;
                if (targets != null)
                {
                    bool first = true;
                    foreach (MethodBase m in targets)
                    {
                        if (m == null) continue;
                        if (!first) targetsJson.Append(',');
                        first = false;
                        targetsJson.Append(ProbeTargetJson(m));
                    }
                }
                int ticks = 0;
                try { if (Current.ProgramState == ProgramState.Playing) ticks = Find.TickManager.TicksGame; } catch { }
                string line = "{\"probe_schema_version\":1"
                    + ",\"run_id\":\"" + validateProbeRunId.ToString("N", CultureInfo.InvariantCulture) + "\""
                    + ",\"utc_ts\":\"" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + "\""
                    + ",\"tick_or_frame\":" + ticks.ToString(CultureInfo.InvariantCulture)
                    + ",\"phase\":\"Boot\""
                    + ",\"module_id\":\"" + JsonEsc(s.Id) + "\""
                    + ",\"module_requested\":" + (RimLeanMod.Config != null && RimLeanMod.Config.Wants(s.Id) ? "true" : "false")
                    + ",\"module_applied_before_probe\":" + (s.Patched ? "true" : "false")
                    + ",\"probe_error\":null"
                    + ",\"validate_failure\":\"" + JsonEsc(failure ?? "") + "\""
                    + ",\"targets\":[" + targetsJson + "]}";
                File.AppendAllText(validateProbePath, line + "\n", new System.Text.UTF8Encoding(false));
                validateProbeLines++;
            }
            catch (Exception e)
            {
                probeError = Gate.Desc(e);
            }
            if (probeError != null)
            {
                try { Log.Message("[RimLean] D01 探针记录失败：" + probeError); } catch { }
            }
        }

        private static string ProbeTargetJson(MethodBase m)
        {
            var patches = new List<string>();
            bool hasInfo = false;
            string patchInfoJson = "[]";
            try
            {
                Patches info = Harmony.GetPatchInfo(m);
                if (info != null)
                {
                    AppendProbePatches(patches, info.Prefixes, "prefix");
                    AppendProbePatches(patches, info.Postfixes, "postfix");
                    AppendProbePatches(patches, info.Transpilers, "transpiler");
                    AppendProbePatches(patches, info.Finalizers, "finalizer");
                    hasInfo = patches.Count > 0;
                    patchInfoJson = "[" + string.Join(",", patches.ToArray()) + "]";
                }
            }
            catch (Exception e)
            {
                return "{\"method_full_name\":\"" + JsonEsc(m.DeclaringType != null ? m.DeclaringType.FullName + "::" + m.Name : m.Name) +
                    "\",\"probe_error\":\"" + JsonEsc(Gate.Desc(e)) + "\"}";
            }

            string bodySha = "", bodyFirst8 = "", bodyLast8 = "", asmLoc = "", asmLen = "null", asmMtime = "null";
            int measuredCodeSize = -1;
            try
            {
                MethodBody body = m.GetMethodBody();
                byte[] il = body != null ? body.GetILAsByteArray() : null;
                if (il != null && il.Length > 0)
                {
                    measuredCodeSize = il.Length;
                    using (var sha = SHA256.Create())
                    {
                        byte[] h = sha.ComputeHash(il);
                        bodySha = BitConverter.ToString(h).Replace("-", "").ToLowerInvariant().Substring(0, 16);
                    }
                    bodyFirst8 = BitConverter.ToString(il.Take(Math.Min(8, il.Length)).ToArray()).Replace("-", "").ToLowerInvariant();
                    bodyLast8 = BitConverter.ToString(il.Skip(Math.Max(0, il.Length - 8)).Take(8).ToArray()).Replace("-", "").ToLowerInvariant();
                }
                Assembly asm = m.DeclaringType != null ? m.DeclaringType.Assembly : null;
                if (asm != null)
                {
                    asmLoc = asm.Location ?? "";
                    try { var fi = new FileInfo(asmLoc); asmLen = fi.Length.ToString(CultureInfo.InvariantCulture); asmMtime = fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture); } catch { }
                }
            }
            catch (Exception e) { bodySha = "probe_error:" + Gate.Desc(e); }

            var ps = new List<string>();
            ParameterInfo[] psArr;
            try { psArr = m.GetParameters(); } catch { psArr = new ParameterInfo[0]; }
            foreach (ParameterInfo p in psArr) ps.Add(JsonEsc(p.ParameterType != null ? p.ParameterType.FullName : "?"));

            return "{\"method_full_name\":\"" + JsonEsc(m.DeclaringType != null ? m.DeclaringType.FullName + "::" + m.Name : m.Name) + "\""
                + ",\"method_token\":\"0x" + m.MetadataToken.ToString("X8", CultureInfo.InvariantCulture) + "\""
                + ",\"declaring_assembly_full_name\":\"" + JsonEsc(m.DeclaringType != null ? m.DeclaringType.Assembly.GetName().Name : "?") + "\""
                + ",\"declaring_assembly_location\":\"" + JsonEsc(asmLoc) + "\""
                + ",\"is_static\":" + (m.IsStatic ? "true" : "false")
                + ",\"param_signature\":\"" + JsonEsc(string.Join(",", ps.ToArray())) + "\""
                + ",\"measured_code_size\":" + measuredCodeSize.ToString(CultureInfo.InvariantCulture)
                + ",\"harmony_patchinfo_present\":" + (hasInfo ? "true" : "false")
                + ",\"patches\":" + patchInfoJson
                + ",\"body_sha256_16\":\"" + bodySha + "\""
                + ",\"body_first8_hex\":\"" + bodyFirst8 + "\""
                + ",\"body_last8_hex\":\"" + bodyLast8 + "\""
                + ",\"loaded_assembly_location\":\"" + JsonEsc(asmLoc) + "\""
                + ",\"location_file_length\":" + asmLen
                + ",\"location_file_mtime_utc_ticks\":" + asmMtime + "}";
        }

        private static void AppendProbePatches(List<string> pl, IEnumerable<Patch> patches, string kind)
        {
            if (patches == null) return;
            int idx = 0;
            foreach (Patch p in patches)
            {
                if (p == null) { idx++; continue; }
                MethodInfo pm = p.PatchMethod;
                pl.Add("{\"owner\":\"" + JsonEsc(p.owner ?? "") + "\""
                    + ",\"patch_method_declaring_type\":\"" + JsonEsc(pm != null && pm.DeclaringType != null ? pm.DeclaringType.FullName : "") + "\""
                    + ",\"patch_method_name\":\"" + JsonEsc(pm != null ? pm.Name : "") + "\""
                    + ",\"patch_method_token\":\"" + (pm != null ? "0x" + pm.MetadataToken.ToString("X8", CultureInfo.InvariantCulture) : "") + "\""
                    + ",\"kind\":\"" + kind + "\""
                    + ",\"index_in_list\":" + idx.ToString(CultureInfo.InvariantCulture) + "}");
                idx++;
            }
        }

        public static void ApplyConfiguration()
        {
            foreach (object _ in ApplyConfigurationSteps()) { }
        }

        // T15 P1-B: stepped ApplyConfiguration (sync shell above serves Pump/Consent runtime calls;
        // startup path enumerates this through InitializeSteps and yields per batch).
        internal static System.Collections.Generic.IEnumerable<object> ApplyConfigurationSteps()
        {
            BuildOwnedPatchedMethodsIndex();
            try
            {
            ClearPatchInfoCache();
            if (initializingComplete) DowngradeDigest.ResetForNewAction();
            bool prevDebugForce = lastAppliedDebugForce;
            bool allowDebugGates = HostGeneration != HostGen.None && IsKnownHarmony();
            bool debugForceNow = RimLeanMod.Config != null && RimLeanMod.Config.DebugForce && allowDebugGates;

            // 关闭 DebugForce 时卸载曾经绕过的软阻断模块并重新跑回 Validate 与冲突检测
            if (prevDebugForce && !debugForceNow)
            {
                int restored = 0, mismatch = 0;
                foreach (ModuleState s in Modules)
                {
                    if (s == null || s.BlockSeverity != BlockKind.Soft || string.IsNullOrEmpty(s.SoftBlockReason))
                        continue;
                    if (s.Patched) Release(s);
                    bool shouldRestoreBlock = !s.Blocked;
                    if (shouldRestoreBlock)
                    {
                        Revalidate(s);
                        if (!s.Blocked)
                        {
                            string conflict = CrossModuleConflict(s, Modules);
                            if (conflict != null) BlockWithKind(s, conflict, BlockKind.Soft);
                        }
                        if (!s.Blocked && !string.IsNullOrEmpty(s.SoftBlockReason))
                            BlockWithKind(s, s.SoftBlockReason, BlockKind.Soft);
                        if (s.Blocked && !s.Active && !s.Patched) restored++;
                        else mismatch++;
                    }
                    s.RefreshLabel();
                }
                LastDebugRestoreNote = "restored/" + restored + "/mismatch/" + mismatch;
                if (DebugBypassRecords.Count < 100)
                    DebugBypassRecords.Add(DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture) + " | " + LastDebugRestoreNote);
            }

            var applyBatchSw = System.Diagnostics.Stopwatch.StartNew();
            int applyDone = 0;
            foreach (ModuleState s in Modules)
            {
                applyDone++;
                s.Wanted = RimLeanMod.Config.Wants(s.Id);
                s.WaitingConsent = s.Wanted && s.ContractId != null && !RimLeanMod.Config.Approved(s.ContractId);
                if (DiagDisabled(s.Id))
                {
                    s.DiagReason = "诊断开关跳过";
                    Release(s); s.RefreshLabel();
                    try { Log.Message("INFO [RimLean] 诊断开关跳过模块: " + s.Id); } catch { }
                    continue;
                }
                s.DiagReason = "";
                if (!s.Wanted) { Release(s); s.RefreshLabel(); continue; }
                Audit(s);

                bool canBypassSoft = debugForceNow && s.Wanted && !s.WaitingConsent &&
                    s.Blocked && s.BlockSeverity == BlockKind.Soft;
                string bypassKind = "";
                string conflictDetail = "";
                if (canBypassSoft)
                {
                    conflictDetail = string.IsNullOrEmpty(s.SoftBlockReason) ? (s.Reason ?? "") : s.SoftBlockReason;
                    bypassKind = conflictDetail.IndexOf("跨模块", StringComparison.Ordinal) >= 0 ? "soft-conflict" : "validate-fail";
                    s.Blocked = false;
                    s.Reason = "";
                    // 安全加固：解封软阻断后立刻在挂载前重审外部 mod/CE 依赖合同（Hard 阻断不可借由 DebugForce 绕过）
                    Audit(s);
                    if (s.Blocked)
                    {
                        canBypassSoft = false;
                        RecordBypassAudit(s, bypassKind, conflictDetail, "skipped", s.Reason);
                    }
                }

                if (s.Blocked || s.WaitingConsent) { Release(s); s.RefreshLabel(); continue; }
                if (!s.Validated)
                {
                    Validate(s);
                    if (!s.Blocked)
                    {
                        var swC = System.Diagnostics.Stopwatch.StartNew();
                        string _conf = CrossModuleConflict(s, Modules);
                        swC.Stop(); ConflictMs += swC.ElapsedMilliseconds;
                        if (_conf != null) BlockWithKind(s, _conf, BlockKind.Soft);
                    }
                    if (s.Blocked || s.WaitingConsent) { Release(s); s.RefreshLabel(); continue; }
                }
                if (!s.Patched)
                {
                    var swInst = System.Diagnostics.Stopwatch.StartNew();
                    try { internalWrite = true; s.Patched = true;
                        
                        //   Harmony 在 Patch() 期调用转译器，而 ModuleState.Active 默认 false
                        //   （ModuleState 无 ctor，Active 字段无初始化）⇒ 凡在转译器里查
                        //   「!State.Active」的模块恒走「原样放行」分支 ⇒ 装上去是**空补丁**
                        //   （零效果、且不报错、不抛异常）——这类假信用最危险。
                        
                        //   对全库带转译器的模块逐个实测，Active=false 下 26 个模块零改写。
                        //   失败路径仍由 Block(s,...) 把 Active 置回 false（见 Block 方法首行）。
                        s.Active = true;
                        MethodInfo installer = s.PatchClass.GetMethod("Install", BindingFlags.Public | BindingFlags.Static);
                        if (installer == null)
                        {
                            s.Harmony.CreateClassProcessor(s.PatchClass).Patch();
                            foreach (Type nested in s.PatchClass.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                                if (Attribute.IsDefined(nested, typeof(HarmonyPatch), false))
                                    s.Harmony.CreateClassProcessor(nested).Patch();
                        }
                        else installer.Invoke(null, new object[] { s.Harmony });
                        InvalidatePatchInfoFor(s);
                        if (canBypassSoft)
                            RecordBypassAudit(s, bypassKind, conflictDetail, s.Blocked ? "skipped" : "patched", s.Reason);
                    }
                    catch (Exception e)
                    {
                        string ed = Gate.Desc(e);
                        if (canBypassSoft) RecordBypassAudit(s, bypassKind, conflictDetail, "mount-failed", ed);
                        BlockWithKind(s, (canBypassSoft ? "强制挂载失败：" : "挂载失败：") + ed, BlockKind.Hard);
                    }
                    finally { internalWrite = false; swInst.Stop(); InstallMs += swInst.ElapsedMilliseconds; }
                }
                if (s.Blocked) Release(s); else s.Active = true;
                s.RefreshLabel();
                if (applyBatchSw.ElapsedMilliseconds >= 50)
                {
                    LongEventHandler.SetCurrentEventText("边缘性能：正在检查兼容与挂载 " + applyDone + "/" + Modules.Count);
                    yield return null;
                    applyBatchSw.Restart();
                }
            }
            lastAppliedDebugForce = debugForceNow;
            // T12-A：配置应用后清空共存画像/原体快照/基线缓存（既有同名 ResetCache 逻辑不受影响）。
            CoexistPolicy.ResetCache();
            ForeignPatchProfiler.ResetCache();
            OriginalIlSource.ResetCache();
            }
            finally { _batchOwnedPatchedMethods = null; }
        }
        private static bool HasOwnerPatch(MethodBase method, string owner)
        {
            if (method == null || method.ContainsGenericParameters) return false;
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) return false;
            foreach (Patch p in info.Prefixes) if (p.owner == owner) return true;
            foreach (Patch p in info.Postfixes) if (p.owner == owner) return true;
            foreach (Patch p in info.Transpilers) if (p.owner == owner) return true;
            foreach (Patch p in info.Finalizers) if (p.owner == owner) return true;
            return false;
        }
        // T24 O(1) 批量卸载索引：全程只调 1 次 GetAllPatchedMethods 建 owner 反查表，
        // 供批量 Release 精准卸载；构建失败回落 null（单次路径 Targets+HasOwnerPatch 兜底）。
        private static void BuildOwnedPatchedMethodsIndex()
        {
            var map = new Dictionary<string, List<MethodBase>>(StringComparer.Ordinal);
            try
            {
                foreach (MethodBase m in Harmony.GetAllPatchedMethods())
                {
                    if (m == null) continue;
                    Patches info = null;
                    try { info = Harmony.GetPatchInfo(m); } catch { continue; }
                    if (info == null) continue;
                    CollectOwnedMethod(m, info.Prefixes, map);
                    CollectOwnedMethod(m, info.Postfixes, map);
                    CollectOwnedMethod(m, info.Transpilers, map);
                    CollectOwnedMethod(m, info.Finalizers, map);
                }
            }
            catch { _batchOwnedPatchedMethods = null; return; }
            _batchOwnedPatchedMethods = map;
        }
        private static void CollectOwnedMethod(MethodBase m, System.Collections.Generic.IEnumerable<Patch> patches, Dictionary<string, List<MethodBase>> map)
        {
            if (patches == null) return;
            foreach (Patch p in patches)
            {
                if (p == null || !Own(p.owner)) continue;
                List<MethodBase> list;
                if (!map.TryGetValue(p.owner, out list)) { list = new List<MethodBase>(); map[p.owner] = list; }
                if (!list.Contains(m)) list.Add(m);
            }
        }
        private static void Release(ModuleState s)
        {
            s.Active = false;
            bool clean = true;
            try
            {
                internalWrite = true;
                if (s.Patched && s.Harmony != null)
                {
                    // T24：批量路径合并 Targets 与 owner 反查表精准卸载（零全表扫描）；
                    // 单次路径仅查 Targets，含自定义 Install 时再补一次全表反查（仍逐个精准 Unpatch）。
                    var owned = new List<MethodBase>();
                    var seenOwned = new HashSet<MethodBase>();
                    if (_batchOwnedPatchedMethods != null)
                    {
                        if (s.Targets != null) foreach (MethodBase method in s.Targets) { if (method != null && seenOwned.Add(method)) owned.Add(method); }
                        List<MethodBase> byOwner;
                        if (s.Owner != null && _batchOwnedPatchedMethods.TryGetValue(s.Owner, out byOwner) && byOwner != null)
                            foreach (MethodBase method in byOwner) { if (method != null && seenOwned.Add(method)) owned.Add(method); }
                    }
                    else
                    {
                        if (s.Targets != null) foreach (MethodBase method in s.Targets) { if (method != null && HasOwnerPatch(method, s.Owner) && seenOwned.Add(method)) owned.Add(method); }
                        bool hasCustomInstall = s.PatchClass != null && s.PatchClass.GetMethod("Install", BindingFlags.Public | BindingFlags.Static) != null;
                        if (hasCustomInstall)
                        {
                            foreach (MethodBase method in Harmony.GetAllPatchedMethods())
                                if (method != null && HasOwnerPatch(method, s.Owner) && seenOwned.Add(method)) owned.Add(method);
                        }
                    }
                    foreach (MethodBase method in owned)
                    {
                        try { s.Harmony.Unpatch(method, HarmonyPatchType.All, s.Owner); }
                        catch (Exception ue)
                        {
                            clean = false;
                            if (ReleaseErrors.Count < 64)
                                ReleaseErrors.Add(s.Id + "::" + (method.DeclaringType != null ? method.DeclaringType.FullName : "") + "." + method.Name + " => " + Desc(ue));
                        }
                    }
                }
                if (clean)
                {
                    s.Patched = false;
                    s.BlockCode = "";
                    if (s.Clear != null) s.Clear();
                    ResetCounters(s); // T21 2B：State/槽与私有计数同界清零（仅 clean 卸载支）
                }
                else
                {
                    // 卸载存在失败项：保留已挂载标记，残留补丁经 ReleaseErrors 进诊断；不在此假装已释放。
                    s.Patched = true;
                }
                s.ReleasePending = false;
            }
            finally { internalWrite = false; }
        }
        // T17: three-group classification (single implementation; authority list lives in ModuleCatalog).
        public static int ClassifyConsentGroup(ModuleState s)
        {
            if (s == null) return 0;
            ModuleMeta meta = ModuleCatalog.Get(s);
            if (ModuleCatalog.ContainsVisibleBehaviorChange(meta, s.Id)) return 2;
            if (meta != null && meta.IsWeakEquiv) return 1;
            return 0;
        }

        // T17: collect modules still awaiting contract consent. Pure read; mutates nothing.
        // requestedIds == null: cached WaitingConsent （由 ApplyConfigurationSteps 按 Wanted&&ContractId!=null&&!Approved 谓词设置）。
        // requestedIds != null: membership in the requested set plays the Wanted role. For preset/import
        // the requested ids are not yet in EnabledIds, so Config.Wants cannot be the test; after
        // ApplyConfiguration the two sources coincide because EnabledIds then equals the requested set.
        // First-line kill gate; Blocked and already-approved contracts are always excluded.
        public static System.Collections.Generic.List<PendingConsentItem> CollectPendingConsent(System.Collections.Generic.IEnumerable<string> requestedIds)
        {
            var result = new System.Collections.Generic.List<PendingConsentItem>();
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null || cfg.KillActive) return result;
            HashSet<string> wanted = null;
            if (requestedIds != null) wanted = new HashSet<string>(requestedIds, StringComparer.Ordinal);
            for (int i = 0; i < Modules.Count; i++)
            {
                ModuleState s = Modules[i];
                if (s == null || s.Blocked || s.ContractId == null) continue;
                bool awaiting = wanted != null ? wanted.Contains(s.Id) : s.WaitingConsent;
                if (!awaiting) continue;
                if (cfg.Approved(s.ContractId)) continue;
                ModuleMeta meta = ModuleCatalog.Get(s);
                result.Add(new PendingConsentItem
                {
                    State = s,
                    Id = s.Id,
                    ContractId = s.ContractId,
                    Group = ClassifyConsentGroup(s),
                    Meta = meta,
                    HasCatalogNote = meta != null && meta.TerminalState != "动态补充"
                });
            }
            return result;
        }

        // T17 + P0-4：ApproveContracts 为单字段写入入口（SettingsUI 手动路径用），HashSet Ordinal 并集保序输出。
        // 写前留旧串快照，写后回读校验两字段，失败补偿回写旧快照；补偿再失败置 ConsentWriteErrorState 并退避。
        // Pump 批量路径不经本方法，统一走 TryConsentWriteTransaction 单次写事务。本方法从不置 ApplyPending，调用方按返回值在成功后自行置位。
        public static bool ApproveContracts(System.Collections.Generic.IEnumerable<string> cids)
        {
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null) return false;
            if (cfg.KillActive) { NoteConsentWriteFailure("kill-active", "KillActive 下拒绝写入 ApprovedContracts。"); return false; }
            string old = cfg.ApprovedContracts ?? "";
            try
            {
                var approved = new HashSet<string>(StringComparer.Ordinal);
                foreach (string part in old.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) approved.Add(part);
                if (cids != null)
                {
                    foreach (string cid in cids) { if (!string.IsNullOrEmpty(cid)) approved.Add(cid); }
                }
                cfg.ApprovedContracts = string.Join(",", approved.OrderBy(x => x, StringComparer.Ordinal).ToArray());
                RimLeanMod.Instance.WriteSettings();
                if (!VerifyWrittenSettings(cfg.ApprovedContracts, cfg.EnabledIds ?? ""))
                    throw new InvalidOperationException("WriteSettings 回读校验不一致（ApproveContracts）。");
                ClearConsentWriteFailure();
                return true;
            }
            catch (Exception e)
            {
                cfg.ApprovedContracts = old;
                bool compensated = false;
                try { RimLeanMod.Instance.WriteSettings(); compensated = VerifyWrittenSettings(old, cfg.EnabledIds ?? ""); }
                catch (Exception ce) { SafeCatch.Note(ce, "ApproveContracts.compensate"); }
                if (!compensated)
                {
                    consentWriteErrorState = "approve-write-uncompensated: twice-failed";
                    NoteConsentWriteFailure("compensate-failed", Gate.Desc(e));
                }
                else NoteConsentWriteFailure("approve-write", Gate.Desc(e));
                return false;
            }
        }

        // P0-4 回读校验：经 Verse 公开入口 LoadedModManager.ReadModSettings<T> 重读刚写入的设置文件并逐字比对两字段。
        // 签名经 ilspycmd 核 Verse 1.7 程序集（ReadModSettings<T>(string,string)、Mod.Content.FolderName），不猜签名。
        // 读不到或不一致一律 false，由调用方走补偿路径（fail-closed，不静默半写）。
        private static bool VerifyWrittenSettings(string expectedApproved, string expectedEnabled)
        {
            try
            {
                if (RimLeanMod.Instance == null || RimLeanMod.Instance.Content == null) return false;
                LeanSettings fresh = LoadedModManager.ReadModSettings<LeanSettings>(RimLeanMod.Instance.Content.FolderName, typeof(RimLeanMod).Name);
                if (fresh == null) return false;
                return string.Equals(fresh.ApprovedContracts ?? "", expectedApproved ?? "", StringComparison.Ordinal)
                    && string.Equals(fresh.EnabledIds ?? "", expectedEnabled ?? "", StringComparison.Ordinal);
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "VerifyWrittenSettings"); return false; }
        }

        // T17 manual/Pump path: remove ids from EnabledIds + one WriteSettings (old-snapshot rollback).
        private static bool TryRemoveEnabledIds(HashSet<string> removeIds)
        {
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null || removeIds == null || removeIds.Count == 0) return false;
            string oldIds = cfg.EnabledIds ?? "";
            try
            {
                var kept = new List<string>();
                foreach (string x in oldIds.Split(',')) { if (x.Length > 0 && !removeIds.Contains(x)) kept.Add(x); }
                cfg.EnabledIds = string.Join(",", kept.ToArray());
                cfg.InvalidateWantsCache(); // P2-1：EnabledIds 改写后启用集缓存失效。
                RimLeanMod.Instance.WriteSettings();
                return true;
            }
            catch
            {
                cfg.EnabledIds = oldIds;
                cfg.InvalidateWantsCache(); // P2-1：补偿恢复旧 EnabledIds 后启用集缓存失效。
                return false;
            }
        }

        // P0-4 单次写事务（Pump 回调专用）：先算新 ApprovedContracts 与新 EnabledIds 并留旧串快照，
        // 单次 WriteSettings 后回读校验两字段，成功才保留新内存值。失败先内存回滚并补偿回写旧快照，
        // 补偿再失败置明确错误态 ConsentWriteErrorState 并告警（02c §6 快照补偿口径；不自造 temp+replace、
        // 不走宿主 WriteSettings 之外的文件移动，避免违背 Verse 写盘契约）。
        // removedActual = 本次实际从 EnabledIds 串中剔除的条目数（旧串非空条目数减新串条目数）。
        internal static bool TryConsentWriteTransaction(System.Collections.Generic.IEnumerable<string> approveCids, HashSet<string> removeIds, out int removedActual)
        {
            removedActual = 0;
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null) return false;
            if (cfg.KillActive) { NoteConsentWriteFailure("kill-active", "KillActive 下拒绝同意写入事务。"); return false; }
            string oldApproved = cfg.ApprovedContracts ?? "";
            string oldEnabled = cfg.EnabledIds ?? "";
            var approved = new HashSet<string>(StringComparer.Ordinal);
            foreach (string part in oldApproved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) approved.Add(part);
            if (approveCids != null) foreach (string cid in approveCids) { if (!string.IsNullOrEmpty(cid)) approved.Add(cid); }
            string newApproved = string.Join(",", approved.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            var kept = new List<string>();
            int oldCount = 0;
            foreach (string x in oldEnabled.Split(',')) { if (x.Length == 0) continue; oldCount++; if (removeIds == null || !removeIds.Contains(x)) kept.Add(x); }
            string newEnabled = string.Join(",", kept.ToArray());
            removedActual = oldCount - kept.Count;
            cfg.ApprovedContracts = newApproved;
            cfg.EnabledIds = newEnabled;
            cfg.InvalidateWantsCache();
            try
            {
                RimLeanMod.Instance.WriteSettings();
                if (!VerifyWrittenSettings(newApproved, newEnabled))
                    throw new InvalidOperationException("WriteSettings 回读校验不一致（同意事务）。");
                ClearConsentWriteFailure();
                lastConsentRemovedCount = removedActual;
                return true;
            }
            catch (Exception e)
            {
                cfg.ApprovedContracts = oldApproved;
                cfg.EnabledIds = oldEnabled;
                cfg.InvalidateWantsCache();
                bool compensated = false;
                try { RimLeanMod.Instance.WriteSettings(); compensated = VerifyWrittenSettings(oldApproved, oldEnabled); }
                catch (Exception ce) { SafeCatch.Note(ce, "TryConsentWriteTransaction.compensate"); }
                if (!compensated)
                {
                    consentWriteErrorState = "consent-transaction-uncompensated: twice-failed";
                    NoteConsentWriteFailure("transaction-compensate-failed", Gate.Desc(e));
                }
                else NoteConsentWriteFailure("transaction-write", Gate.Desc(e));
                removedActual = 0;
                lastConsentRemovedCount = 0;
                return false;
            }
        }

        // T19 R1 B1：三字段回读校验扩展（预设/导入事务专用）。既有双字段 VerifyWrittenSettings 语义逐字不动，Pump/Approve 路径继续用它。
        private static bool VerifyWrittenSettings(string expectedApproved, string expectedEnabled, bool expectedHud)
        {
            try
            {
                if (RimLeanMod.Instance == null || RimLeanMod.Instance.Content == null) return false;
                LeanSettings fresh = LoadedModManager.ReadModSettings<LeanSettings>(RimLeanMod.Instance.Content.FolderName, typeof(RimLeanMod).Name);
                if (fresh == null) return false;
                return string.Equals(fresh.ApprovedContracts ?? "", expectedApproved ?? "", StringComparison.Ordinal)
                    && string.Equals(fresh.EnabledIds ?? "", expectedEnabled ?? "", StringComparison.Ordinal)
                    && fresh.Hud == expectedHud;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "VerifyWrittenSettingsHud"); return false; }
        }
        // T19 R1 M8：五字段回读校验扩展（探针/共存单字段事务专用，双串+Hud+ProbeCollect+CoexistAdjudication）。
        private static bool VerifyWrittenSettings(string expectedApproved, string expectedEnabled, bool expectedHud, bool expectedProbeCollect, bool expectedCoexistAdjudication)
        {
            try
            {
                if (RimLeanMod.Instance == null || RimLeanMod.Instance.Content == null) return false;
                LeanSettings fresh = LoadedModManager.ReadModSettings<LeanSettings>(RimLeanMod.Instance.Content.FolderName, typeof(RimLeanMod).Name);
                if (fresh == null) return false;
                return string.Equals(fresh.ApprovedContracts ?? "", expectedApproved ?? "", StringComparison.Ordinal)
                    && string.Equals(fresh.EnabledIds ?? "", expectedEnabled ?? "", StringComparison.Ordinal)
                    && fresh.Hud == expectedHud && fresh.ProbeCollect == expectedProbeCollect && fresh.CoexistAdjudication == expectedCoexistAdjudication;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "VerifyWrittenSettingsFields"); return false; }
        }

        // T19 R1 B1：预设/导入单次写事务（internal 供 SettingsUI 同程序集调用）。
        // 一次算好新 ApprovedContracts（旧集并入 approveCids，与 Pump 事务/Approve 同口径）+ 新 EnabledIds（整串置入）
        // + Hud，留旧三字段快照，单次 WriteSettings 后回读校验三字段，成功才保留新内存值（调用方据返回值置 ApplyPending）；
        // 失败内存回滚旧快照并补偿回写+回读，补偿再失败置 ConsentWriteErrorState 明确错误态并退避。无 temp 文件移动。
        // removedActual = 旧 EnabledIds 非空条目中未进入新串的条目数（盘面增量口径，与 Pump 路径同量纲）。
        internal static bool TryConsentWriteTransaction(System.Collections.Generic.IEnumerable<string> approveCids, string newEnabledIds, bool newHud, out int removedActual)
        {
            removedActual = 0;
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null) return false;
            if (cfg.KillActive) { NoteConsentWriteFailure("kill-active", "KillActive 下拒绝预设/导入写入事务。"); return false; }
            string oldApproved = cfg.ApprovedContracts ?? "";
            string oldEnabled = cfg.EnabledIds ?? "";
            bool oldHud = cfg.Hud;
            var approved = new HashSet<string>(StringComparer.Ordinal);
            foreach (string part in oldApproved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) approved.Add(part);
            if (approveCids != null) foreach (string cid in approveCids) { if (!string.IsNullOrEmpty(cid)) approved.Add(cid); }
            string newApproved = string.Join(",", approved.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            string newEnabled = newEnabledIds ?? "";
            var newSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (string x in newEnabled.Split(',')) { if (x.Length > 0) newSet.Add(x); }
            int removed = 0;
            foreach (string x in oldEnabled.Split(',')) { if (x.Length > 0 && !newSet.Contains(x)) removed++; }
            removedActual = removed;
            cfg.ApprovedContracts = newApproved;
            cfg.EnabledIds = newEnabled;
            cfg.Hud = newHud;
            cfg.InvalidateWantsCache();
            try
            {
                RimLeanMod.Instance.WriteSettings();
                if (!VerifyWrittenSettings(newApproved, newEnabled, newHud))
                    throw new InvalidOperationException("WriteSettings 回读校验不一致（预设/导入事务）。");
                ClearConsentWriteFailure();
                lastConsentRemovedCount = removedActual;
                return true;
            }
            catch (Exception e)
            {
                cfg.ApprovedContracts = oldApproved;
                cfg.EnabledIds = oldEnabled;
                cfg.Hud = oldHud;
                cfg.InvalidateWantsCache();
                bool compensated = false;
                try { RimLeanMod.Instance.WriteSettings(); compensated = VerifyWrittenSettings(oldApproved, oldEnabled, oldHud); }
                catch (Exception ce) { SafeCatch.Note(ce, "TryConsentWriteTransaction.set.compensate"); }
                if (!compensated)
                {
                    consentWriteErrorState = "set-transaction-uncompensated: twice-failed";
                    NoteConsentWriteFailure("set-transaction-compensate-failed", Gate.Desc(e));
                }
                else NoteConsentWriteFailure("set-transaction-write", Gate.Desc(e));
                removedActual = 0;
                lastConsentRemovedCount = 0;
                return false;
            }
        }

        // T19 R1 M8：探针采集单字段事务（与 CommitProbe 同构补回读+补偿，不能与同意事务共用整串置入语义，就地同构实现）。
        // 快照->单写->五字段回读，失败内存回滚+补偿回写旧值并回读，补偿再失败置明确错误态。急停期间开启采集拒写口径与 UI 拦截一致（关闭放行不变）。
        internal static bool TryProbeCollectWriteTransaction(bool on)
        {
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null) return false;
            if (on && cfg.KillActive) { NoteConsentWriteFailure("kill-active", "KillActive 下拒绝开启探针采集写入。"); return false; }
            string oldApproved = cfg.ApprovedContracts ?? "";
            string oldEnabled = cfg.EnabledIds ?? "";
            bool oldHud = cfg.Hud;
            bool oldProbe = cfg.ProbeCollect;
            bool coexistNow = cfg.CoexistAdjudication;
            cfg.ProbeCollect = on;
            try
            {
                RimLeanMod.Instance.WriteSettings();
                if (!VerifyWrittenSettings(oldApproved, oldEnabled, oldHud, on, coexistNow))
                    throw new InvalidOperationException("WriteSettings 回读校验不一致（探针采集开关）。");
                ClearConsentWriteFailure();
                return true;
            }
            catch (Exception e)
            {
                cfg.ProbeCollect = oldProbe;
                bool compensated = false;
                try { RimLeanMod.Instance.WriteSettings(); compensated = VerifyWrittenSettings(oldApproved, oldEnabled, oldHud, oldProbe, coexistNow); }
                catch (Exception ce) { SafeCatch.Note(ce, "TryProbeCollectWriteTransaction.compensate"); }
                if (!compensated)
                {
                    consentWriteErrorState = "probe-write-uncompensated: twice-failed";
                    NoteConsentWriteFailure("probe-compensate-failed", Gate.Desc(e));
                }
                else NoteConsentWriteFailure("probe-write", Gate.Desc(e));
                return false;
            }
        }

        // T19 R1 M8：共存判定单字段事务（与 CommitCoexist 同构补回读+补偿）。CommitCoexist 原无急停门，本事务不新增该门，行为面不变。
        internal static bool TryCoexistWriteTransaction(bool on)
        {
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg == null) return false;
            string oldApproved = cfg.ApprovedContracts ?? "";
            string oldEnabled = cfg.EnabledIds ?? "";
            bool oldHud = cfg.Hud;
            bool oldCoexist = cfg.CoexistAdjudication;
            bool probeNow = cfg.ProbeCollect;
            cfg.CoexistAdjudication = on;
            try
            {
                RimLeanMod.Instance.WriteSettings();
                if (!VerifyWrittenSettings(oldApproved, oldEnabled, oldHud, probeNow, on))
                    throw new InvalidOperationException("WriteSettings 回读校验不一致（共存判定开关）。");
                ClearConsentWriteFailure();
                return true;
            }
            catch (Exception e)
            {
                cfg.CoexistAdjudication = oldCoexist;
                bool compensated = false;
                try { RimLeanMod.Instance.WriteSettings(); compensated = VerifyWrittenSettings(oldApproved, oldEnabled, oldHud, probeNow, oldCoexist); }
                catch (Exception ce) { SafeCatch.Note(ce, "TryCoexistWriteTransaction.compensate"); }
                if (!compensated)
                {
                    consentWriteErrorState = "coexist-write-uncompensated: twice-failed";
                    NoteConsentWriteFailure("coexist-compensate-failed", Gate.Desc(e));
                }
                else NoteConsentWriteFailure("coexist-write", Gate.Desc(e));
                return false;
            }
        }

        // T17 Pump path: open the single batch window for manually checked modules.
        private static void OpenBatchConsentForPump(System.Collections.Generic.List<PendingConsentItem> pending)
        {
            if (pending == null || pending.Count == 0) { BatchConsentDialogOpen = false; return; }
            if (ConsentWriteBackoffActive) { BatchConsentDialogOpen = false; return; } // P0-3：写失败退避期内不再开窗（防重弹环）。
            int alreadyApproved = 0;
            LeanSettings cfg = RimLeanMod.Config;
            if (cfg != null)
            {
                for (int i = 0; i < Modules.Count; i++)
                {
                    ModuleState s = Modules[i];
                    if (s != null && s.Wanted && !s.Blocked && s.ContractId != null && cfg.Approved(s.ContractId)) alreadyApproved++;
                }
            }
            var snapshot = new System.Collections.Generic.List<PendingConsentItem>(pending);
            try
            {
                Find.WindowStack.Add(new RimLeanMod.BatchConsentWindow(snapshot, alreadyApproved, delegate(RimLeanMod.BatchConsentDecision decision)
                {
                    // Decide 入口复检 KillActive：窗口打开后急停被置位时拒绝一切写盘、不置 ApplyPending。
                    LeanSettings cfgNow = RimLeanMod.Config;
                    if (cfgNow == null || cfgNow.KillActive)
                    {
                        NoteConsentWriteFailure("kill-active", "弹窗决策时 KillActive 已生效，拒绝写入。");
                        return;
                    }
                    int removedActual;
                    if (decision == RimLeanMod.BatchConsentDecision.ApproveAll)
                    {
                        var cids = new List<string>();
                        for (int i = 0; i < snapshot.Count; i++) cids.Add(snapshot[i].ContractId);
                        if (TryConsentWriteTransaction(cids, null, out removedActual)) ApplyPending = true;
                    }
                    else if (decision == RimLeanMod.BatchConsentDecision.StrictOnly)
                    {
                        var cids = new List<string>();
                        var remove = new HashSet<string>(StringComparer.Ordinal);
                        for (int i = 0; i < snapshot.Count; i++)
                        {
                            if (snapshot[i].Group == 0) cids.Add(snapshot[i].ContractId);
                            else remove.Add(snapshot[i].Id);
                        }
                        if (TryConsentWriteTransaction(cids, remove, out removedActual))
                        {
                            ApplyPending = true;
                            try { Log.Message("[RimLean] 批量确认（仅严格项）已写入：实际剔除 " + removedActual + " 项（以剔除后写入计数为准）。"); } catch { }
                        }
                    }
                    else
                    {
                        var remove = new HashSet<string>(StringComparer.Ordinal);
                        for (int i = 0; i < snapshot.Count; i++) remove.Add(snapshot[i].Id);
                        if (TryConsentWriteTransaction(null, remove, out removedActual))
                        {
                            ApplyPending = true;
                            try { Log.Message("[RimLean] 批量确认（拒绝非严格项）已写入：实际剔除 " + removedActual + " 项（以剔除后写入计数为准）。"); } catch { }
                        }
                    }
                }));
            }
            catch (Exception e)
            {
                BatchConsentDialogOpen = false;
                try { Log.Error("[RimLean] T17 batch consent window open failed: " + Gate.Desc(e)); } catch { }
            }
        }
        // T24：统计本次待应用的挂载/卸载变更模块数（小变更同步瞬时，大变更走长事件分帧）。
        private static int CountPendingPatchTransitions()
        {
            int count = 0;
            LeanSettings cfg = RimLeanMod.Config;
            for (int i = 0; i < Modules.Count; i++)
            {
                ModuleState s = Modules[i];
                if (s == null) continue;
                bool wanted = cfg != null ? cfg.Wants(s.Id) : s.Wanted;
                if (s.Patched && (!wanted || DiagDisabled(s.Id))) count++;
                else if (!s.Patched && wanted && !s.Blocked && !s.WaitingConsent) count++;
            }
            return count;
        }
        private static System.Collections.Generic.IEnumerable<object> RunRuntimeApplySteps()
        {
            try
            {
                foreach (object step in ApplyConfigurationSteps())
                {
                    LongEventHandler.SetCurrentEventText("边缘性能：正在应用配置变更…");
                    yield return null;
                }
            }
            finally { ApplyInFlight = false; }
        }
        private static void RuntimeApplyExceptionHandler(Exception e)
        {
            ApplyInFlight = false;
            _batchOwnedPatchedMethods = null;
            try { Log.Error("[RimLean] 运行期配置应用异常：后续批次已停止。" + Desc(e)); } catch { }
        }
        public static void Pump()
        {
            if (!initialized || shuttingDown || Thread.CurrentThread.ManagedThreadId != MainId) return;
            bool killNow = RimLeanMod.Config != null && RimLeanMod.Config.KillActive;
            bool noPeriodic = killNow || DiagNoPeriodicAudit();
            if (!noPeriodic && ContractRevision != auditedRevision) AuditAll(true);
            if (UiUpdate != null) UiUpdate();
            if (ApplyPending && !SoftBypassBenchmark.Running && !ApplyInFlight)
            {
                // T24：小变更同步瞬时完成；大变更（如纯净重置/切预设）走长事件分帧进度条，单帧零卡死。
                if (CountPendingPatchTransitions() < 8) { ApplyPending = false; ApplyConfiguration(); }
                else
                {
                    ApplyPending = false;
                    ApplyInFlight = true;
                    try { LongEventHandler.QueueLongEvent(RunRuntimeApplySteps(), "", RuntimeApplyExceptionHandler); }
                    catch (Exception e)
                    {
                        ApplyInFlight = false;
                        try { Log.Error("[RimLean] 运行期配置异步应用启动失败，回落同步应用：" + Desc(e)); } catch { }
                        ApplyConfiguration();
                    }
                }
            } // 测速运行期锁 ApplyPending：延迟到收尾后仍由本入口消费
            SoftBypassBenchmark.Tick();
            if (!killNow) TryShowPerformanceNotice();
            if (!ReferenceEquals(lastGame, Current.Game))
            { lastGame = Current.Game; Probe.NoteGameChanged(); foreach (ModuleState s in Modules) { if (s.Clear != null) s.Clear(); ResetCounters(s); } } // T21 2B：同点清 State/槽
            if (Time.realtimeSinceStartup >= nextAudit)
            { nextAudit = Time.realtimeSinceStartup + 1f; if (PublishMetrics != null) PublishMetrics(); } // T17 P0-1: periodic full audit removed (revision-change / manual revalidate only).
            bool canSend = TestLetterSink != null;
            if (!canSend)
            {
                try { canSend = Current.ProgramState == ProgramState.Playing && Current.Game != null; }
                catch { canSend = false; }
            }
            foreach (ModuleState s in Modules)
            {
                if (s.ReleasePending) Release(s);
                if (!s.Blocked) s.BlockCode = "";   // 阻断解除后清残码，避免 PresetEngine 读到旧码
            }
            if (!killNow && !BatchConsentDialogOpen && !ConsentWriteBackoffActive)
            {
                bool playing = false;
                try { playing = Current.ProgramState == ProgramState.Playing && Current.Game != null; }
                catch { playing = false; }
                if (playing)
                {
                    var pendingBatch = CollectPendingConsent(null);
                    if (pendingBatch.Count > 0)
                    {
                        BatchConsentDialogOpen = true;
                        OpenBatchConsentForPump(pendingBatch);
                    }
                }
            }
            DowngradeDigest.Flush(
                Modules,
                canSend,
                delegate(ModuleState s)
                {
                    ModuleMeta mm = ModuleCatalog.Get(s);
                    return mm != null ? mm.PlainTitle : (s.Name ?? s.Id);
                },
                delegate(string title, string body)
                {
                    if (TestLetterSink != null) TestLetterSink(title, body);
                    else Find.LetterStack.ReceiveLetter(title, body, LetterDefOf.NeutralEvent);
                });
        }
        /// <summary>零卸载式软旁路 A/B 测速器：按可旁路口径翻转 s.Active 计时，全程不做补丁增删。
        /// 带转译方法的模块保守钉住不翻转；任何收尾路径都恢复原 Active、清缓存并恢复探针开关。</summary>
        public static class SoftBypassBenchmark
        {
            private sealed class StagePlan { public string Name; public double Seconds; public string CatOff; } // CatOff=null 全开；空串全旁路；其它=仅该分类旁路
            private sealed class StageResult
            {
                public string Name; public double Seconds, MeanMs, P50Ms, P90Ms, P99Ms, Fps, Tps, MsPerTick;
                public int Frames, Slow50, TicksDelta;
            }
            private static bool _running;
            private static bool _categoryMode;
            private static bool _stageOpen;
            private static bool _origProbeCollect;
            private static object _gameAtStart;
            private static DateTime _startedAt;
            private static readonly List<ModuleState> _bypass = new List<ModuleState>();
            private static readonly List<string> _bypassCats = new List<string>();
            private static readonly List<bool> _origActive = new List<bool>();
            private static readonly List<ModuleState> _pinned = new List<ModuleState>();
            private static readonly List<string> _pinnedIds = new List<string>();
            private static readonly List<string> _bypassIds = new List<string>();
            private static readonly List<StagePlan> _plan = new List<StagePlan>();
            private static readonly List<StageResult> _results = new List<StageResult>();
            private static StagePlan _curPlan;
            private static int _stageIndex;
            private static long[] _frames;
            private static int _frameCount;
            private static long _stageStartStamp;
            private static long _lastStamp;
            private static int _ticksStart;
            public static bool Running { get { return _running; } }
            public static string StatusText
            {
                get
                {
                    if (!_running || _curPlan == null) return "";
                    double elapsed = (double)(System.Diagnostics.Stopwatch.GetTimestamp() - _stageStartStamp) / (double)System.Diagnostics.Stopwatch.Frequency;
                    double remain = _curPlan.Seconds - elapsed;
                    if (remain < 0.0) remain = 0.0;
                    return "AB " + (_categoryMode ? "CAT " : "") + _curPlan.Name + " " + ((int)remain).ToString(CultureInfo.InvariantCulture) + "s";
                }
            }
            private static bool HasTranspiler(Type t)
            {
                return HasTranspilerOnType(t, 0);
            }
            private static bool HasTranspilerOnType(Type t, int depth)
            {
                // 保守口径（签名双形状主判据 + 嵌套递归，取或逻辑，宁多钉勿漏钉）：任一方法满足转译形状甲「返回 IEnumerable<CodeInstruction> 且首参为 IEnumerable<CodeInstruction>（第二参若有须为 ILGenerator，第三参若有须为 MethodBase）」
                // 或形状乙「返回 IEnumerable<CodeInstruction> 且首参为 MethodBase、次参为 IEnumerable<CodeInstruction>（第三参若有须为 ILGenerator）」即钉住；方法名以 Transpiler 开头、特性名含 Transpiler 两条保留为附加兜底。
                // 嵌套递归：对目标类型跑同一判据后，递归枚举全部嵌套类型（Public/NonPublic、任意深度，上限 32 防御；CLR 嵌套为有限树天然无环），逐嵌套类型跑同一判据，任一命中即钉住。
                // 反射枚举面沿现行口径：Public/NonPublic × 静态/实例、含继承面（不加 DeclaredOnly）；取不到类型、深度超限或任一反射异常一律钉住不翻转（fail-closed）。
                if (t == null || depth > 32) return true;
                MethodInfo[] methods;
                try { methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static); }
                catch { return true; }
                Type instrSeq = typeof(IEnumerable<CodeInstruction>);
                Type methodBase = typeof(MethodBase);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    try
                    {
                        if (m.ReturnType == instrSeq)
                        {
                            ParameterInfo[] ps = m.GetParameters();
                            if (ps.Length >= 1 && ps[0].ParameterType == instrSeq
                                && (ps.Length == 1
                                    || (ps.Length == 2 && ps[1].ParameterType == typeof(ILGenerator))
                                    || (ps.Length == 3 && ps[1].ParameterType == typeof(ILGenerator) && ps[2].ParameterType == methodBase))) return true;
                            if (ps.Length >= 2 && ps[0].ParameterType == methodBase && ps[1].ParameterType == instrSeq
                                && (ps.Length == 2 || (ps.Length == 3 && ps[2].ParameterType == typeof(ILGenerator)))) return true;
                        }
                    }
                    catch { return true; }
                    if (m.Name.StartsWith("Transpiler", StringComparison.Ordinal)) return true;
                    object[] attrs;
                    try { attrs = m.GetCustomAttributes(false); } catch { return true; }
                    for (int k = 0; k < attrs.Length; k++)
                        if (attrs[k].GetType().Name.IndexOf("Transpiler", StringComparison.Ordinal) >= 0) return true;
                }
                Type[] nested;
                try { nested = t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
                catch { return true; }
                for (int n = 0; n < nested.Length; n++)
                    if (HasTranspilerOnType(nested[n], depth + 1)) return true;
                return false;
            }
            private static int ReadTicksGame()
            {
                try { Verse.TickManager tm = Find.TickManager; return tm != null ? tm.TicksGame : 0; }
                catch { return 0; }
            }
            private static void ApplyPattern(string catOff)
            {
                for (int i = 0; i < _bypass.Count; i++)
                {
                    ModuleState s = _bypass[i];
                    bool on = true;
                    if (catOff != null) on = !(catOff.Length == 0 || string.Equals(_bypassCats[i], catOff, StringComparison.Ordinal));
                    if (on && !s.Active)
                    {
                        if (s.Clear != null) { try { s.Clear(); } catch { } } // 切回 true 前必先清旁路期缓存
                        s.Active = true;
                    }
                    else if (!on && s.Active) s.Active = false;
                }
            }
            private static void BeginStage(int index)
            {
                _curPlan = _plan[index];
                int cap = (int)(_curPlan.Seconds * 1000.0) + 1024;
                _frames = new long[cap];
                _frameCount = 0;
                _stageStartStamp = System.Diagnostics.Stopwatch.GetTimestamp();
                _lastStamp = 0;
                _ticksStart = ReadTicksGame();
                _stageOpen = true;
                ApplyPattern(_curPlan.CatOff);
            }
            private static double PercentileMs(int pct)
            {
                if (_frameCount <= 0) return 0.0;
                int idx = (int)Math.Ceiling(pct / 100.0 * _frameCount) - 1;
                if (idx < 0) idx = 0;
                if (idx >= _frameCount) idx = _frameCount - 1;
                return _frames[idx] * 1000.0 / (double)System.Diagnostics.Stopwatch.Frequency;
            }
            private static void EndStageRecord(bool partial)
            {
                StageResult res = new StageResult();
                res.Name = _curPlan.Name + (partial ? "(partial)" : "");
                long endStamp = System.Diagnostics.Stopwatch.GetTimestamp();
                res.Seconds = (double)(endStamp - _stageStartStamp) / (double)System.Diagnostics.Stopwatch.Frequency;
                res.Frames = _frameCount;
                res.TicksDelta = ReadTicksGame() - _ticksStart;
                double sumTicks = 0.0;
                int slow = 0;
                double freq = (double)System.Diagnostics.Stopwatch.Frequency;
                for (int i = 0; i < _frameCount; i++)
                {
                    sumTicks += _frames[i];
                    if (_frames[i] * 1000.0 / freq > 50.0) slow++;
                }
                res.Slow50 = slow;
                res.MeanMs = _frameCount > 0 ? sumTicks / _frameCount * 1000.0 / freq : 0.0;
                if (_frameCount > 1) Array.Sort(_frames, 0, _frameCount);
                res.P50Ms = PercentileMs(50); res.P90Ms = PercentileMs(90); res.P99Ms = PercentileMs(99);
                res.Fps = res.Seconds > 0.0 ? _frameCount / res.Seconds : 0.0;
                res.Tps = res.Seconds > 0.0 ? res.TicksDelta / res.Seconds : 0.0;
                res.MsPerTick = res.TicksDelta > 0 ? res.Seconds * 1000.0 / res.TicksDelta : 0.0;
                _results.Add(res);
                _stageOpen = false;
            }
            public static bool Start(bool categoryMode)
            {
                if (_running) return false;
                if (ApplyPending || ApplyInFlight) return false; // T24：配置应用期拒绝测速启动防撞
                try
                {
                    if (!(Current.ProgramState == ProgramState.Playing && Current.Game != null)) return false;
                }
                catch { return false; }
                _bypass.Clear(); _bypassCats.Clear(); _origActive.Clear(); _pinned.Clear(); _pinnedIds.Clear(); _bypassIds.Clear(); _plan.Clear(); _results.Clear();
                for (int i = 0; i < Modules.Count; i++)
                {
                    ModuleState s = Modules[i];
                    if (s == null || !s.Patched || !s.Active || s.Blocked) continue;
                    if (HasTranspiler(s.PatchClass)) { _pinned.Add(s); _pinnedIds.Add(s.Id); }
                    else
                    {
                        ModuleMeta meta = null;
                        try { meta = ModuleCatalog.Get(s); } catch { meta = null; }
                        _bypass.Add(s);
                        _bypassCats.Add(meta != null && meta.CatCode != null ? meta.CatCode : "");
                        _origActive.Add(s.Active);
                        _bypassIds.Add(s.Id);
                    }
                }
                if (_bypass.Count == 0) return false; // 无可旁路模块则不空跑计时，如实报不可用
                _categoryMode = categoryMode;
                _startedAt = DateTime.Now;
                try { _gameAtStart = Current.Game; } catch { _gameAtStart = null; }
                _origProbeCollect = RimLeanMod.Config != null && RimLeanMod.Config.ProbeCollect;
                if (RimLeanMod.Config != null) RimLeanMod.Config.ProbeCollect = false; // 测速期挂起逐帧探针采集，收尾恢复
                _plan.Add(new StagePlan { Name = "WARMUP", Seconds = 5.0, CatOff = null });
                if (!categoryMode)
                {
                    _plan.Add(new StagePlan { Name = "OFF_1", Seconds = 20.0, CatOff = "" });
                    _plan.Add(new StagePlan { Name = "ON_1", Seconds = 20.0, CatOff = null });
                    _plan.Add(new StagePlan { Name = "OFF_2", Seconds = 20.0, CatOff = "" });
                    _plan.Add(new StagePlan { Name = "ON_2", Seconds = 20.0, CatOff = null });
                }
                else
                {
                    _plan.Add(new StagePlan { Name = "BASE_START", Seconds = 10.0, CatOff = null });
                    for (int c = 0; c < ModuleCatalog.CategoryCodes.Length; c++)
                    {
                        string code = ModuleCatalog.CategoryCodes[c];
                        bool any = false;
                        for (int i = 0; i < _bypassCats.Count; i++) if (string.Equals(_bypassCats[i], code, StringComparison.Ordinal)) { any = true; break; }
                        if (any) _plan.Add(new StagePlan { Name = "BYPASS_CAT_" + code, Seconds = 10.0, CatOff = code }); // 空分类自动跳过
                    }
                    _plan.Add(new StagePlan { Name = "BASE_END", Seconds = 10.0, CatOff = null });
                }
                _running = true;
                _stageIndex = 0;
                BeginStage(0);
                return true;
            }
            public static void Tick()
            {
                if (!_running) return;
                try
                {
                    if (!ReferenceEquals(_gameAtStart, Current.Game)) { Finish("game-changed"); return; }
                }
                catch { Finish("game-changed"); return; }
                if (RimLeanMod.Config != null && RimLeanMod.Config.KillActive) { Finish("killswitch"); return; }
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_lastStamp != 0 && _frameCount < _frames.Length)
                {
                    _frames[_frameCount] = now - _lastStamp;
                    _frameCount++;
                }
                _lastStamp = now;
                double elapsed = (double)(now - _stageStartStamp) / (double)System.Diagnostics.Stopwatch.Frequency;
                if (elapsed >= _curPlan.Seconds)
                {
                    try { EndStageRecord(false); }
                    catch (Exception e) { try { Log.Error("[RimLean] AB 测速阶段记录失败: " + e.Message); } catch { } Finish("error"); return; }
                    _stageIndex++;
                    if (_stageIndex >= _plan.Count) { Finish("completed"); return; }
                    try { BeginStage(_stageIndex); }
                    catch (Exception e) { try { Log.Error("[RimLean] AB 测速阶段开启失败: " + e.Message); } catch { } Finish("error"); }
                }
            }
            public static void Abort()
            {
                if (!_running) return;
                Finish("aborted");
            }
            private static void Finish(string reason)
            {
                if (!_running) return;
                _running = false;
                if (_stageOpen && _curPlan != null)
                {
                    try { EndStageRecord(true); }
                    catch (Exception e) { try { Log.Error("[RimLean] AB 测速收尾记录失败: " + e.Message); } catch { } } // 记录失败不吞恢复：下行恢复循环必然执行
                }
                for (int i = 0; i < _bypass.Count; i++)
                {
                    ModuleState s = _bypass[i];
                    bool orig = _origActive[i];
                    if (orig)
                    {
                        if (s.Clear != null) { try { s.Clear(); } catch { } } // 切回 true 前必先清缓存
                        s.Active = true;
                    }
                    else s.Active = false;
                }
                if (RimLeanMod.Config != null) RimLeanMod.Config.ProbeCollect = _origProbeCollect;
                try { WriteReports(reason); } catch (Exception e) { try { Log.Error("[RimLean] AB 测速报告写入失败: " + e.Message); } catch { } }
                _bypass.Clear(); _bypassCats.Clear(); _origActive.Clear(); _pinned.Clear(); _pinnedIds.Clear(); _bypassIds.Clear(); _plan.Clear(); _results.Clear();
                _curPlan = null; _frames = null; _frameCount = 0; _gameAtStart = null; _lastStamp = 0;
            }
            private static string F3(double v) { return v.ToString("F3", CultureInfo.InvariantCulture); }
            private static string JoinJsonIds(List<string> ids)
            {
                char q = (char)34;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < ids.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(q); sb.Append(JsonEsc(ids[i])); sb.Append(q);
                }
                return sb.ToString();
            }
            private static void WriteReports(string reason)
            {
                string dir = Path.Combine(GenFilePaths.ConfigFolderPath, "RimLeanDiagnostic");
                Directory.CreateDirectory(dir);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                string effStamp = stamp;
                int suffix = 1;
                while (File.Exists(Path.Combine(dir, "ab_benchmark_" + effStamp + ".txt"))) { effStamp = stamp + "_" + suffix.ToString(CultureInfo.InvariantCulture); suffix++; } // 同秒防撞（与诊断导出口径一致），txt/json 同 effStamp 配对
                string txtPath = Path.Combine(dir, "ab_benchmark_" + effStamp + ".txt");
                string jsonPath = Path.Combine(dir, "ab_benchmark_" + effStamp + ".json");
                System.Text.StringBuilder txt = new System.Text.StringBuilder();
                txt.AppendLine("RimLean soft-bypass AB benchmark");
                txt.AppendLine("startedAt=" + _startedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                txt.AppendLine("mode=" + (_categoryMode ? "CATEGORIES" : "AB85"));
                txt.AppendLine("finishReason=" + reason);
                txt.AppendLine("probeCollectOriginal=" + _origProbeCollect.ToString());
                txt.AppendLine("bypassableCount=" + _bypassIds.Count.ToString(CultureInfo.InvariantCulture));
                txt.AppendLine("bypassableIds=" + string.Join(",", _bypassIds.ToArray()));
                txt.AppendLine("pinnedTranspilerCount=" + _pinnedIds.Count.ToString(CultureInfo.InvariantCulture));
                txt.AppendLine("pinnedTranspilerModules=" + string.Join(",", _pinnedIds.ToArray()));
                for (int i = 0; i < _results.Count; i++)
                {
                    StageResult r = _results[i];
                    txt.AppendLine("stage=" + r.Name + " seconds=" + F3(r.Seconds) + " frames=" + r.Frames.ToString(CultureInfo.InvariantCulture)
                        + " meanMs=" + F3(r.MeanMs) + " p50Ms=" + F3(r.P50Ms) + " p90Ms=" + F3(r.P90Ms) + " p99Ms=" + F3(r.P99Ms)
                        + " fps=" + F3(r.Fps) + " slowFrames50ms=" + r.Slow50.ToString(CultureInfo.InvariantCulture)
                        + " ticksGameDelta=" + r.TicksDelta.ToString(CultureInfo.InvariantCulture) + " tps=" + F3(r.Tps) + " msPerTick=" + F3(r.MsPerTick));
                }
                char q = (char)34;
                System.Text.StringBuilder js = new System.Text.StringBuilder();
                js.AppendLine("{");
                js.AppendLine("  " + q + "startedAt" + q + ": " + q + JsonEsc(_startedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)) + q + ",");
                js.AppendLine("  " + q + "mode" + q + ": " + q + (_categoryMode ? "CATEGORIES" : "AB85") + q + ",");
                js.AppendLine("  " + q + "finishReason" + q + ": " + q + JsonEsc(reason) + q + ",");
                js.AppendLine("  " + q + "probeCollectOriginal" + q + ": " + (_origProbeCollect ? "true" : "false") + ",");
                js.AppendLine("  " + q + "bypassableCount" + q + ": " + _bypassIds.Count.ToString(CultureInfo.InvariantCulture) + ",");
                js.AppendLine("  " + q + "bypassableIds" + q + ": [" + JoinJsonIds(_bypassIds) + "],");
                js.AppendLine("  " + q + "pinnedTranspilerCount" + q + ": " + _pinnedIds.Count.ToString(CultureInfo.InvariantCulture) + ",");
                js.AppendLine("  " + q + "pinnedTranspilerModules" + q + ": [" + JoinJsonIds(_pinnedIds) + "],");
                js.AppendLine("  " + q + "stages" + q + ": [");
                for (int i = 0; i < _results.Count; i++)
                {
                    StageResult r = _results[i];
                    js.AppendLine("    {" + q + "name" + q + ": " + q + JsonEsc(r.Name) + q + ", " + q + "seconds" + q + ": " + F3(r.Seconds) + ", " + q + "frames" + q + ": " + r.Frames.ToString(CultureInfo.InvariantCulture)
                        + ", " + q + "meanMs" + q + ": " + F3(r.MeanMs) + ", " + q + "p50Ms" + q + ": " + F3(r.P50Ms) + ", " + q + "p90Ms" + q + ": " + F3(r.P90Ms) + ", " + q + "p99Ms" + q + ": " + F3(r.P99Ms)
                        + ", " + q + "fps" + q + ": " + F3(r.Fps) + ", " + q + "slowFrames50ms" + q + ": " + r.Slow50.ToString(CultureInfo.InvariantCulture)
                        + ", " + q + "ticksGameDelta" + q + ": " + r.TicksDelta.ToString(CultureInfo.InvariantCulture) + ", " + q + "tps" + q + ": " + F3(r.Tps) + ", " + q + "msPerTick" + q + ": " + F3(r.MsPerTick) + "}" + (i + 1 < _results.Count ? "," : ""));
                }
                js.AppendLine("  ]");
                js.AppendLine("}");
                File.WriteAllText(txtPath, txt.ToString());
                File.WriteAllText(Path.Combine(dir, "ab_benchmark_latest.txt"), txt.ToString());
                File.WriteAllText(jsonPath, js.ToString());
                File.WriteAllText(Path.Combine(dir, "ab_benchmark_latest.json"), js.ToString());
            }
        }
        public static void Shutdown()
        {
            shuttingDown = true;
            try { SoftBypassBenchmark.Abort(); } catch { } // 测速中关机：先完整收尾（恢复加写报告）再走原关机路径
            AppDomain.CurrentDomain.AssemblyLoad -= AssemblyArrived;
            Probe.CloseCollect();
            BuildOwnedPatchedMethodsIndex();
            try { foreach (ModuleState s in Modules) Release(s); }
            finally { _batchOwnedPatchedMethods = null; }
        }

        // ==================== 单模块归一化 IL 指纹引擎与热更新基线保护 ====================
        private static readonly OpCode[] IlOneByteOps = new OpCode[256];
        private static readonly OpCode[] IlTwoByteOps = new OpCode[256];
        private static bool ilOpcodeTableReady;

        private static void EnsureIlOpcodeTable()
        {
            if (ilOpcodeTableReady) return;
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort val = unchecked((ushort)op.Value);
                if (val < 0x100) IlOneByteOps[val] = op;
                else if ((val & 0xFF00) == 0xFE00) IlTwoByteOps[val & 0xFF] = op;
            }
            ilOpcodeTableReady = true;
        }

        private static int ReadInt32LE(byte[] buf, int offset)
        {
            return buf[offset] | (buf[offset + 1] << 8) | (buf[offset + 2] << 16) | (buf[offset + 3] << 24);
        }

        private static string FormatTypeStable(Type t)
        {
            if (t == null) return "?";
            if (t.IsGenericParameter)
                return (t.DeclaringMethod != null ? "!!" : "!") + t.GenericParameterPosition;
            if (t.IsByRef) return FormatTypeStable(t.GetElementType()) + "&";
            if (t.IsPointer) return FormatTypeStable(t.GetElementType()) + "*";
            if (t.IsArray)
            {
                int rank = t.GetArrayRank();
                return FormatTypeStable(t.GetElementType()) + (rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]");
            }
            if (t.IsGenericType)
            {
                Type def = t.IsGenericTypeDefinition ? t : t.GetGenericTypeDefinition();
                string defName = def != null ? (def.FullName ?? def.Name) : t.Name;
                if (t.IsGenericTypeDefinition) return defName;
                Type[] args = t.GetGenericArguments();
                var sb = new System.Text.StringBuilder();
                sb.Append(defName);
                sb.Append('[');
                for (int i = 0; i < args.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FormatTypeStable(args[i]));
                }
                sb.Append(']');
                return sb.ToString();
            }
            return t.FullName ?? t.Name ?? "?";
        }

        private static string FormatMemberStable(MemberInfo m)
        {
            if (m == null) return "NULL_MEMBER";
            if (m is Type t) return "T:" + FormatTypeStable(t);
            string owner = m.DeclaringType != null ? FormatTypeStable(m.DeclaringType) : "<Module>";
            if (m is FieldInfo fi)
                return "F:" + FormatTypeStable(fi.FieldType) + " " + owner + "::" + fi.Name;
            if (m is MethodBase mb)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("M:");
                if (mb is MethodInfo mi) sb.Append(FormatTypeStable(mi.ReturnType)).Append(' ');
                else sb.Append(".ctor ");
                sb.Append(owner).Append("::").Append(mb.Name);
                if (!(mb is ConstructorInfo) && mb.IsGenericMethod)
                {
                    Type[] gargs = mb.GetGenericArguments();
                    sb.Append('<');
                    for (int i = 0; i < gargs.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(FormatTypeStable(gargs[i]));
                    }
                    sb.Append('>');
                }
                sb.Append('(');
                ParameterInfo[] ps = mb.GetParameters();
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FormatTypeStable(ps[i].ParameterType));
                }
                sb.Append(')');
                return sb.ToString();
            }
            return "X:" + owner + "::" + m.Name;
        }

        private static void WriteStrUtf8(System.IO.MemoryStream ms, string s)
        {
            if (s == null) { ms.WriteByte(0xFF); return; }
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(s);
            byte[] len = BitConverter.GetBytes(utf8.Length);
            ms.Write(len, 0, 4);
            ms.Write(utf8, 0, utf8.Length);
        }

        /// <summary>
        /// 计算方法体的归一化 IL 指纹（SHA256 前 16 位小写十六进制）及字节长度。
        
        /// 对无关方法增删造成的全库 Token 重排免疫，同时可敏感捕捉目标体任意指令、常量、分支或调用变更。
        /// </summary>
        public static bool TryComputeNormalizedIlSha16(MethodBase method, out int codeSize, out string normSha16, out string err)
        {
            codeSize = -1;
            normSha16 = null;
            err = null;
            if (method == null) { err = "方法为空"; return false; }
            MethodBody body;
            try { body = method.GetMethodBody(); }
            catch (Exception e) { err = "读取MethodBody失败:" + Desc(e); return false; }
            if (body == null) { err = "无IL方法体"; return false; }
            byte[] il = body.GetILAsByteArray();
            if (il == null) { err = "IL字节为空"; return false; }
            codeSize = il.Length;

            EnsureIlOpcodeTable();
            System.Reflection.Module mod = method.Module;
            Type[] typeArgs = (method.DeclaringType != null && method.DeclaringType.IsGenericType)
                ? method.DeclaringType.GetGenericArguments() : null;
            Type[] methodArgs = (!(method is ConstructorInfo) && method.IsGenericMethod)
                ? method.GetGenericArguments() : null;

            try
            {
                using (var ms = new System.IO.MemoryStream(il.Length * 4 + 128))
                {
                    byte[] lenBytes = BitConverter.GetBytes(il.Length);
                    ms.Write(lenBytes, 0, 4);

                    int pos = 0;
                    while (pos < il.Length)
                    {
                        byte b = il[pos++];
                        OpCode op;
                        if (b == 0xFE)
                        {
                            if (pos >= il.Length) { err = "截断的FE操作码"; return false; }
                            op = IlTwoByteOps[il[pos++]];
                        }
                        else
                        {
                            op = IlOneByteOps[b];
                        }
                        if (op.Size == 0) { err = "未知IL操作码0x" + b.ToString("x2"); return false; }

                        byte[] opBytes = BitConverter.GetBytes(op.Value);
                        ms.Write(opBytes, 0, 2);

                        switch (op.OperandType)
                        {
                            case OperandType.InlineNone:
                                break;
                            case OperandType.ShortInlineBrTarget:
                            case OperandType.ShortInlineI:
                            case OperandType.ShortInlineVar:
                                if (pos + 1 > il.Length) { err = "短操作数越界"; return false; }
                                ms.Write(il, pos, 1);
                                pos += 1;
                                break;
                            case OperandType.InlineVar:
                                if (pos + 2 > il.Length) { err = "2字节变量操作数越界"; return false; }
                                ms.Write(il, pos, 2);
                                pos += 2;
                                break;
                            case OperandType.InlineBrTarget:
                            case OperandType.InlineI:
                            case OperandType.ShortInlineR:
                                if (pos + 4 > il.Length) { err = "4字节操作数越界"; return false; }
                                ms.Write(il, pos, 4);
                                pos += 4;
                                break;
                            case OperandType.InlineI8:
                            case OperandType.InlineR:
                                if (pos + 8 > il.Length) { err = "8字节操作数越界"; return false; }
                                ms.Write(il, pos, 8);
                                pos += 8;
                                break;
                            case OperandType.InlineSwitch:
                                if (pos + 4 > il.Length) { err = "Switch计数越界"; return false; }
                                int count = ReadInt32LE(il, pos);
                                ms.Write(il, pos, 4);
                                pos += 4;
                                if (count < 0 || count > (il.Length - pos) / 4) { err = "Switch目标越界"; return false; }
                                ms.Write(il, pos, count * 4);
                                pos += count * 4;
                                break;
                            case OperandType.InlineString:
                                if (pos + 4 > il.Length) { err = "String Token越界"; return false; }
                                int sTok = ReadInt32LE(il, pos);
                                pos += 4;
                                string sVal = mod.ResolveString(sTok);
                                WriteStrUtf8(ms, "S:" + sVal);
                                break;
                            case OperandType.InlineSig:
                                if (pos + 4 > il.Length) { err = "Sig Token越界"; return false; }
                                int sigTok = ReadInt32LE(il, pos);
                                pos += 4;
                                byte[] sig = mod.ResolveSignature(sigTok);
                                byte[] sigLen = BitConverter.GetBytes(sig.Length);
                                ms.Write(sigLen, 0, 4);
                                ms.Write(sig, 0, sig.Length);
                                break;
                            case OperandType.InlineMethod:
                            case OperandType.InlineField:
                            case OperandType.InlineType:
                            case OperandType.InlineTok:
                                if (pos + 4 > il.Length) { err = "Member Token越界"; return false; }
                                int mTok = ReadInt32LE(il, pos);
                                pos += 4;
                                MemberInfo resolved = mod.ResolveMember(mTok, typeArgs, methodArgs);
                                WriteStrUtf8(ms, FormatMemberStable(resolved));
                                break;
                            default:
                                err = "未处理OperandType:" + op.OperandType;
                                return false;
                        }
                    }

                    // 纳入局部变量类型清单与异常处理块，防止局部语义或 try/catch 结构悄悄改变
                    IList<LocalVariableInfo> locals = body.LocalVariables;
                    ms.Write(BitConverter.GetBytes(locals.Count), 0, 4);
                    for (int i = 0; i < locals.Count; i++)
                    {
                        ms.WriteByte(locals[i].IsPinned ? (byte)1 : (byte)0);
                        WriteStrUtf8(ms, FormatTypeStable(locals[i].LocalType));
                    }

                    IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
                    ms.Write(BitConverter.GetBytes(ehs.Count), 0, 4);
                    for (int i = 0; i < ehs.Count; i++)
                    {
                        ExceptionHandlingClause eh = ehs[i];
                        ms.Write(BitConverter.GetBytes((int)eh.Flags), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.TryOffset), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.TryLength), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.HandlerOffset), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.HandlerLength), 0, 4);
                        WriteStrUtf8(ms, eh.Flags == ExceptionHandlingClauseOptions.Clause ? FormatTypeStable(eh.CatchType) : "");
                    }

                    ms.Position = 0;
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(ms);
                        var hex = new System.Text.StringBuilder(16);
                        for (int i = 0; i < 8; i++) hex.Append(digest[i].ToString("x2"));
                        normSha16 = hex.ToString();
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                err = "归一化IL失败:" + Desc(e);
                return false;
            }
        }

        /// <summary>校验单个原版/辅助方法的长度与归一化 IL 指纹，不符时返回原因以精准关停单模块。</summary>
        public static string VerifyTargetBaseline(string tag, MethodBase method, int expectedCodeSize, string expectedNormSha16)
        {
            int codeSize;
            string normSha16, err;
            if (!TryComputeNormalizedIlSha16(method, out codeSize, out normSha16, out err))
                return tag + " Validate IL锚点检测异常：" + err;
            if (codeSize != expectedCodeSize || !string.Equals(normSha16, expectedNormSha16, StringComparison.Ordinal))
                return tag + " Validate IL锚点已漂移（size=" + codeSize + " 预期" + expectedCodeSize + "，sha16=" + normSha16 + " 预期" + expectedNormSha16 + "），已自动安全停用该模块";
            return null;
        }

        private sealed class TargetBaselineRule
        {
            public readonly string ModuleId;
            public readonly string Tag;
            public readonly Func<MethodBase> Resolver;
            public readonly int CodeSize;
            public readonly string NormSha16;
            public TargetBaselineRule(string moduleId, string tag, Func<MethodBase> resolver, int codeSize, string normSha16)
            {
                ModuleId = moduleId;
                Tag = tag;
                Resolver = resolver;
                CodeSize = codeSize;
                NormSha16 = normSha16;
            }
        }

        private static MethodBase ResolvePathGridSchedule()
        {
            foreach (MethodInfo m in typeof(Unity.Jobs.IJobParallelForExtensions).GetMethods(AccessTools.all))
            {
                if (m.Name != "Schedule" || !m.IsGenericMethod) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 4 && ps[0].ParameterType.IsGenericParameter &&
                    ps[1].ParameterType == typeof(int) && ps[2].ParameterType == typeof(int) &&
                    ps[3].ParameterType == typeof(Unity.Jobs.JobHandle) &&
                    m.ReturnType == typeof(Unity.Jobs.JobHandle))
                {
                    MethodInfo made = m.MakeGenericMethod(typeof(PathGridJob));
                    if (made.GetParameters()[0].ParameterType == typeof(PathGridJob)) return made;
                }
            }
            return null;
        }

        private static MethodBase ResolveGrowerMoveNext()
        {
            MethodInfo producer = AccessTools.Method(typeof(WorkGiver_Grower), "PotentialWorkCellsGlobal", new[] { typeof(Pawn) });
            var attr = producer == null ? null : (System.Runtime.CompilerServices.IteratorStateMachineAttribute)Attribute.GetCustomAttribute(
                producer, typeof(System.Runtime.CompilerServices.IteratorStateMachineAttribute));
            if (attr == null || attr.StateMachineType == null) return null;
            return AccessTools.Method(attr.StateMachineType, "MoveNext", Type.EmptyTypes);
        }

        private static void AddRule(List<TargetBaselineRule> rules, string id, string tag, Func<MethodBase> resolver, int size, string sha16)
        {
            rules.Add(new TargetBaselineRule(id, tag, resolver, size, sha16));
        }


        // 集中式单模块归一化 IL 基线保护表（覆盖 18 个已移除哈希校验的模块及 11 个原本无 IL 校验的短路/重写模块）
        private static TargetBaselineRule[] protectedTargetBaselines;
        private static TargetBaselineRule[] GetProtectedTargetBaselines()
        {
            if (protectedTargetBaselines != null) return protectedTargetBaselines;
            var r = new List<TargetBaselineRule>();

            // ── 一、清理全文件冗余哈希后的 18 个 GNS* / R* 模块 ──
            AddRule(r, "G-NS014", "G-NS014(NewZoneName)", () => AccessTools.Method(typeof(ZoneManager), "NewZoneName", new[] { typeof(string) }), 94, "c7d4781920daad78");
            AddRule(r, "G-NS022D17", "G-NS022D17(PawnPathPool.GetPath)", () => AccessTools.Method(typeof(PawnPathPool), "GetPath", Type.EmptyTypes), 211, "2e85ef62ef1851bf");
            AddRule(r, "G-NS023", "G-NS023(Map.Dispose)", () => AccessTools.Method(typeof(Map), "Dispose", Type.EmptyTypes), 330, "08dd1992cdb6a503");
            AddRule(r, "G-NS025", "G-NS025(Graphic.Print)", () => AccessTools.Method(typeof(Graphic), "Print", new[] { typeof(SectionLayer), typeof(Thing), typeof(float) }), 335, "f51fadb1810f258d");
            AddRule(r, "G-NS025", "G-NS025(Graphic_Cluster.Print)", () => AccessTools.Method(typeof(Graphic_Cluster), "Print", new[] { typeof(SectionLayer), typeof(Thing), typeof(float) }), 422, "d2c2a46f707a89d0");
            AddRule(r, "G-NS027", "G-NS027(Grammar.Formatted)", () => AccessTools.Method(typeof(GrammarResolverSimple), "Formatted", new[] { typeof(TaggedString), typeof(List<string>), typeof(List<object>) }), 169, "c9fe294436e33555");
            AddRule(r, "G-NS027", "G-NS027(Grammar.TryResolveInner)", () => AccessTools.Method(typeof(GrammarResolverSimple), "TryResolveInner", new[] { typeof(TaggedString), typeof(int), typeof(System.Text.StringBuilder), typeof(List<string>), typeof(List<object>), typeof(bool) }), 1248, "b6da18cddcc2d765");

            AddRule(r, "R03", "R03(PathFinderTick)", () => AccessTools.Method(typeof(PathFinder), "PathFinderTick", Type.EmptyTypes), 81, "b6d855ed27d190c6");
            AddRule(r, "R03", "R03(PathFinderMapData.GatherData)", () => AccessTools.Method(typeof(PathFinderMapData), "GatherData"), 396, "392bc8ff80b5fb60");
            AddRule(r, "R03", "R03(Notify_CellDelta.IntVec3)", () => AccessTools.Method(typeof(PathFinderMapData), "Notify_CellDelta", new[] { typeof(IntVec3) }), 92, "ce3ee0c2aba59f37");
            AddRule(r, "R03", "R03(Notify_CellDelta.CellRect)", () => AccessTools.Method(typeof(PathFinderMapData), "Notify_CellDelta", new[] { typeof(CellRect) }), 13, "790eaa5bd67ce0f9");
            AddRule(r, "R03", "R03(Notify_AreaDelta)", () => AccessTools.Method(typeof(PathFinderMapData), "Notify_AreaDelta", new[] { typeof(Area), typeof(IntVec3) }), 14, "72a86e85e1dc15d7");
            AddRule(r, "R03", "R03(Notify_BuildingChanged)", () => AccessTools.Method(typeof(PathFinderMapData), "Notify_BuildingChanged", new[] { typeof(Building) }), 13, "4830876e52d1f11b");
            AddRule(r, "R03", "R03(Notify_MapDirtied)", () => AccessTools.Method(typeof(PathFinderMapData), "Notify_MapDirtied", Type.EmptyTypes), 8, "6be6db2b79910f0f");
            AddRule(r, "R03", "R03(Event_FogChanged)", () => AccessTools.Method(typeof(PathFinderMapData), "Event_FogChanged", new[] { typeof(IntVec3), typeof(bool) }), 8, "f0feab240f2e711a");
            AddRule(r, "R03", "R03(Notify_ThingSpawnedDespawned)", () => AccessTools.Method(typeof(PathFinderMapData), "Notify_ThingSpawnedDespawned", new[] { typeof(Thing) }), 83, "4bbf8edf044031b6");

            AddRule(r, "R04", "R04(PathGridJob.Execute)", () => AccessTools.Method(typeof(PathGridJob), "Execute", new[] { typeof(int) }), 124, "143f6fa0ef1a3a0b");
            AddRule(r, "R04", "R04(ForceCompleteScheduledJobs)", () => AccessTools.Method(typeof(PathFinder), "ForceCompleteScheduledJobs", Type.EmptyTypes), 159, "5978a7af9cc42196");
            AddRule(r, "R04", "R04(IJobParallelForExtensions.Schedule)", ResolvePathGridSchedule, 37, "7409ccc931c561f7");   

            AddRule(r, "R06", "R06(UpdateResourceCounts)", () => AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts", Type.EmptyTypes), 156, "c18f8c987b8db6c9");
            AddRule(r, "R06", "R06(ResourceCounterTick)", () => AccessTools.Method(typeof(ResourceCounter), "ResourceCounterTick", Type.EmptyTypes), 25, "052556d19a684913");
            AddRule(r, "R06", "R06(CheckUpdateResource)", () => AccessTools.Method(typeof(ResourceCounter), "CheckUpdateResource", new[] { typeof(Thing) }), 41, "a61aa4b546051bc9");
            AddRule(r, "R06", "R06(ThingGrid.RegisterInCell)", () => AccessTools.Method(typeof(ThingGrid), "RegisterInCell", new[] { typeof(Thing), typeof(IntVec3) }), 101, "a7573d5e1b15a797");
            AddRule(r, "R06", "R06(ThingGrid.DeregisterInCell)", () => AccessTools.Method(typeof(ThingGrid), "DeregisterInCell", new[] { typeof(Thing), typeof(IntVec3) }), 108, "4a84637a2961b38e");
            AddRule(r, "R06", "R06(SlotGroup.Notify_AddedCell)", () => AccessTools.Method(typeof(SlotGroup), "Notify_AddedCell", new[] { typeof(IntVec3) }), 53, "54aae02a5db2c417");
            AddRule(r, "R06", "R06(SlotGroup.Notify_LostCell)", () => AccessTools.Method(typeof(SlotGroup), "Notify_LostCell", new[] { typeof(IntVec3) }), 53, "032c5b70e07e30c8");


            AddRule(r, "R09", "R09(SkillsTickInterval)", () => AccessTools.Method(typeof(Pawn_SkillTracker), "SkillsTickInterval", new[] { typeof(int) }), 175, "8a6e2cf13bad59be");
            AddRule(r, "R09", "R09(SkillRecord.Interval)", () => AccessTools.Method(typeof(SkillRecord), "Interval", Type.EmptyTypes), 314, "541cbc550019295c");
            AddRule(r, "R09", "R09(SkillRecord.Learn)", () => AccessTools.Method(typeof(SkillRecord), "Learn", new[] { typeof(float), typeof(bool), typeof(bool) }), 571, "1c6e7d50c21ac786");

            AddRule(r, "R12", "R12(HasAssignableCompFrom)", () => AccessTools.Method(typeof(ThingDef), "HasAssignableCompFrom", new[] { typeof(Type) }), 51, "2b69e766ee71ccff");
            AddRule(r, "R13", "R13(DrawBatch.Flush)", () => AccessTools.Method(typeof(DrawBatch), "Flush", new[] { typeof(bool) }), 723, "04639ad2ec515b4d");
            AddRule(r, "R15", "R15(Notify_PawnDiscarded)", () => AccessTools.Method(typeof(MemoryThoughtHandler), "Notify_PawnDiscarded", new[] { typeof(Pawn) }), 8, "541dcedeb711e45d");
            AddRule(r, "R16", "R16(ScribeSaver.InitSaving)", () => AccessTools.Method(typeof(ScribeSaver), "InitSaving", new[] { typeof(string), typeof(string) }), 217, "cb1d5dccd2cb3ab6");

            AddRule(r, "R18", "R18(AllModsActiveNoSuffix)", () => AccessTools.Method(typeof(ModLister), "AllModsActiveNoSuffix", new[] { typeof(IEnumerable<string>) }), 56, "16850f16dd07afa5");
            AddRule(r, "R18", "R18(AnyModActiveNoSuffix)", () => AccessTools.Method(typeof(ModLister), "AnyModActiveNoSuffix", new[] { typeof(IEnumerable<string>) }), 56, "c1fa853e9cba809c");
            AddRule(r, "R18", "R18(ParseAndProcessXML)", () => AccessTools.Method(typeof(LoadedModManager), "ParseAndProcessXML", new[] { typeof(XmlDocument), typeof(Dictionary<XmlNode, LoadableXmlAsset>), typeof(bool) }), 767, "4f0ca493a8335b34");
            AddRule(r, "R18", "R18(ApplyPatches)", () => AccessTools.Method(typeof(LoadedModManager), "ApplyPatches", new[] { typeof(XmlDocument), typeof(Dictionary<XmlNode, LoadableXmlAsset>) }), 118, "c69d5fd69792230f");

            AddRule(r, "R22", "R22(PotentialWorkCellsGlobal.MoveNext)", ResolveGrowerMoveNext, 740, "e7d86e9f6df4ab12");

            AddRule(r, "R28", "R28(PowerNetTick)", () => AccessTools.Method(typeof(PowerNet), "PowerNetTick", Type.EmptyTypes), 593, "0c83e80a80bf76bb");
            AddRule(r, "R28", "R28(DistributeEnergyAmongBatteries)", () => AccessTools.Method(typeof(PowerNet), "DistributeEnergyAmongBatteries", new[] { typeof(float) }), 358, "5b51bd060c604770");
            AddRule(r, "R28", "R28(RoofedPowerOutputFactor)", () => AccessTools.PropertyGetter(typeof(CompPowerPlantSolar), "RoofedPowerOutputFactor"), 101, "1a680fc79856314a");
            AddRule(r, "R28", "R28(CompPowerTrader.SetUpPowerVars)", () => AccessTools.Method(typeof(CompPowerTrader), "SetUpPowerVars", Type.EmptyTypes), 90, "e046d0584b650df7");
            AddRule(r, "R28", "R28(CompPowerTrader.get_PowerOn)", () => AccessTools.PropertyGetter(typeof(CompPowerTrader), "PowerOn"), 7, "61b68426127463d6");
            AddRule(r, "R28", "R28(CompPowerTrader.ResetPowerVars)", () => AccessTools.Method(typeof(CompPowerTrader), "ResetPowerVars", Type.EmptyTypes), 71, "3c80df46b5ec50fb");
            AddRule(r, "R28", "R28(CompFlickable.set_SwitchIsOn)", () => AccessTools.PropertySetter(typeof(CompFlickable), "SwitchIsOn"), 126, "3ffa931c1f55cc42");
            AddRule(r, "R28", "R28(CompSchedule.set_Allowed)", () => AccessTools.PropertySetter(typeof(CompSchedule), "Allowed"), 49, "e75f4353d3ccd40a");
            AddRule(r, "R28", "R28(CompBreakdownable.DoBreakdown)", () => AccessTools.Method(typeof(CompBreakdownable), "DoBreakdown", Type.EmptyTypes), 57, "31beef26ff079b8f");
            AddRule(r, "R28", "R28(CompBreakdownable.Notify_Repaired)", () => AccessTools.Method(typeof(CompBreakdownable), "Notify_Repaired", Type.EmptyTypes), 86, "1ae4cc3990affe62");
            AddRule(r, "R28", "R28(RegisterAllComponentsOf)", () => AccessTools.Method(typeof(PowerNet), "RegisterAllComponentsOf", new[] { typeof(ThingWithComps) }), 142, "ebcd7dc8258f9ce1");
            AddRule(r, "R28", "R28(DeregisterAllComponentsOf)", () => AccessTools.Method(typeof(PowerNet), "DeregisterAllComponentsOf", new[] { typeof(ThingWithComps) }), 47, "35a66cae218c129b");
            AddRule(r, "R28", "R28(RegisterPowerNet)", () => AccessTools.Method(typeof(PowerNetManager), "RegisterPowerNet", new[] { typeof(PowerNet) }), 43, "80fb931127bb8ddc");
            AddRule(r, "R28", "R28(DeletePowerNet)", () => AccessTools.Method(typeof(PowerNetManager), "DeletePowerNet", new[] { typeof(PowerNet) }), 31, "0c96940d8f64e799");

            // ── 二、补齐其余 11 个此前无 IL 自检的 Prefix 短路覆盖模块 ──
            AddRule(r, "G9902", "G9902(ToStringTicksToPeriod)", () => AccessTools.Method(typeof(GenDate), "ToStringTicksToPeriod", new[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }), 782, "8442f0f1ada5b0e0");
            AddRule(r, "G9902", "G9902(ToStringMoney)", () => AccessTools.Method(typeof(GenText), "ToStringMoney", new[] { typeof(float), typeof(string) }), 64, "dee31e772f46a359");
            AddRule(r, "G9902", "G9902(ToStringPercent1)", () => AccessTools.Method(typeof(GenText), "ToStringPercent", new[] { typeof(float) }), 23, "379a2bad7dc05b9b");
            AddRule(r, "G9902", "G9902(ToStringPercent2)", () => AccessTools.Method(typeof(GenText), "ToStringPercent", new[] { typeof(float), typeof(string) }), 33, "4791a6dca92392a9");
            AddRule(r, "G9902", "G9902(ToStringDecimalIfSmall)", () => AccessTools.Method(typeof(GenText), "ToStringDecimalIfSmall", new[] { typeof(float) }), 82, "458b7de329bdfde1");

            AddRule(r, "G9903", "G9903(Hediff.get_Label)", () => AccessTools.PropertyGetter(typeof(Hediff), "Label"), 50, "1ff10e18096608b9");
            AddRule(r, "G9903", "G9903(Hediff.get_LabelCap)", () => AccessTools.PropertyGetter(typeof(Hediff), "LabelCap"), 18, "ab2f583cda1bc04e");
            AddRule(r, "G9903", "G9903(Hediff.get_LabelInBrackets)", () => AccessTools.PropertyGetter(typeof(Hediff), "LabelInBrackets"), 40, "5d46ea55012b04ce");

            AddRule(r, "G_NS018_12", "G_NS018_12(GetExpectedRegionType)", () => AccessTools.Method(typeof(RegionTypeUtility), "GetExpectedRegionType", new[] { typeof(IntVec3), typeof(Map) }), 93, "f36f9b9aa062206f");
            AddRule(r, "G_NS018_12", "G_NS018_12(TryGenerateRegionFrom)", () => AccessTools.Method(typeof(RegionMaker), "TryGenerateRegionFrom", new[] { typeof(IntVec3) }), 167, "c917363d325c8632");

            AddRule(r, "M03", "M03(ThingListGroupHelper.Includes)", () => AccessTools.Method(typeof(ThingListGroupHelper), "Includes", new[] { typeof(ThingRequestGroup), typeof(ThingDef) }), 1693, "4832988f10544172");

            AddRule(r, "M06", "M06(AverageTemperatureAtTileForTwelfth)", () => AccessTools.Method(typeof(GenTemperature), "AverageTemperatureAtTileForTwelfth", new[] { typeof(RimWorld.Planet.PlanetTile), typeof(Twelfth) }), 77, "01b2434c531feb48");
            AddRule(r, "M06", "M06(SeasonalShiftAmplitudeAt)", () => AccessTools.Method(typeof(GenTemperature), "SeasonalShiftAmplitudeAt", new[] { typeof(RimWorld.Planet.PlanetTile) }), 83, "14877fffd847ed95");
            AddRule(r, "M06", "M06(GetTemperatureFromSeasonAtTile)", () => AccessTools.Method(typeof(GenTemperature), "GetTemperatureFromSeasonAtTile", new[] { typeof(int), typeof(RimWorld.Planet.PlanetTile) }), 42, "32729b57da7614cc");
            AddRule(r, "M06", "M06(OffsetFromSeasonCycle)", () => AccessTools.Method(typeof(GenTemperature), "OffsetFromSeasonCycle", new[] { typeof(int), typeof(RimWorld.Planet.PlanetTile) }), 59, "fcd4a09d4e0b3780");

            AddRule(r, "M09", "M09(SoundInfo.SetParameter)", () => AccessTools.Method(typeof(Verse.Sound.SoundInfo), "SetParameter", new[] { typeof(string), typeof(float) }), 33, "2228d487085e4dfb");
            AddRule(r, "N2", "N2(DetermineNextConstantThinkTreeJob)", () => AccessTools.Method(typeof(Pawn_JobTracker), "DetermineNextConstantThinkTreeJob", Type.EmptyTypes), 117, "34f271a06f4b3e97");

            AddRule(r, "N4", "N4(ClosestThing_Global)", () => AccessTools.Method(typeof(GenClosest), "ClosestThing_Global", new[] { typeof(IntVec3), typeof(IEnumerable), typeof(float), typeof(Predicate<Thing>), typeof(Func<Thing, float>), typeof(bool) }), 355, "ff8fc54fb55dee41");
            AddRule(r, "N4", "N4(ClosestThing_Global_Reachable)", () => AccessTools.Method(typeof(GenClosest), "ClosestThing_Global_Reachable", new[] { typeof(IntVec3), typeof(Map), typeof(IEnumerable<Thing>), typeof(PathEndMode), typeof(TraverseParms), typeof(float), typeof(Predicate<Thing>), typeof(Func<Thing, float>), typeof(bool) }), 372, "89ac29f3183fbf52");
            AddRule(r, "N4", "N4(Reachability.CanReach)", () => AccessTools.Method(typeof(Reachability), "CanReach", new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms) }), 924, "ca9ebeacb9a32dfd");

            AddRule(r, "NS00868", "NS00868(AllSubclasses)", () => AccessTools.Method(typeof(GenTypes), "AllSubclasses", new[] { typeof(Type) }), 96, "02218490eb3babde");
            AddRule(r, "NS00868", "NS00868(AllSubclassesNonAbstract)", () => AccessTools.Method(typeof(GenTypes), "AllSubclassesNonAbstract", new[] { typeof(Type) }), 96, "9f238ff1b98510ea");
            AddRule(r, "NS00868", "NS00868(AllAssignableOfNonAbstract)", () => AccessTools.Method(typeof(GenTypes), "AllAssignableOfNonAbstract", new[] { typeof(Type) }), 96, "ff15dd14198fc69e");

            AddRule(r, "R02", "R02(ResourceCounter.GetCount)", () => AccessTools.Method(typeof(ResourceCounter), "GetCount", new[] { typeof(ThingDef) }), 76, "17faa77b4e35bc86");
            AddRule(r, "R02", "R02(ResourceCounter.GetCountIn.Category)", () => AccessTools.Method(typeof(ResourceCounter), "GetCountIn", new[] { typeof(ThingCategoryDef) }), 109, "002bf4c5201d9800");
            AddRule(r, "R02", "R02(ResourceCounter.GetCountIn.Group)", () => AccessTools.Method(typeof(ResourceCounter), "GetCountIn", new[] { typeof(ThingRequestGroup) }), 76, "cbb6b52cf862feba");

            AddRule(r, "R10", "R10(HediffSet.get_HasPreventsDeath)", () => AccessTools.PropertyGetter(typeof(HediffSet), "HasPreventsDeath"), 66, "5bd6c344cbcef30d");
            AddRule(r, "R10", "R10(HediffSet.DirtyPainCache)", () => AccessTools.Method(typeof(HediffSet), "DirtyPainCache", Type.EmptyTypes), 12, "f940ed3d9462315f");

            protectedTargetBaselines = r.ToArray();
            return protectedTargetBaselines;
        }

        private static string VerifyModuleProtectedBaselines(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return null;
            TargetBaselineRule[] rules = GetProtectedTargetBaselines();
            for (int i = 0; i < rules.Length; i++)
            {
                TargetBaselineRule r = rules[i];
                if (!string.Equals(r.ModuleId, moduleId, StringComparison.Ordinal)) continue;
                MethodBase target = null;
                try { target = r.Resolver != null ? r.Resolver() : null; }
                catch (Exception e) { return r.Tag + " Validate IL锚点解析异常：" + Desc(e); }
                if (target == null) return r.Tag + " Validate IL锚点目标方法缺失（可能已被原版重构或移除）";
                string mismatch = VerifyTargetBaseline(r.Tag, target, r.CodeSize, r.NormSha16);
                if (mismatch != null) return mismatch;
            }
            return null;
        }
    }
    
    // 宿主缺陷在 Assembly-CSharp.dll，不在 RimLean 源码里 ⇒ 本模块只打 Harmony 补丁，不改宿主。
    // 实测 IL（26 字节 / 9 条 / EH 区 0）。
    //   **不再手工构造任何 IL**。Prefix 返回 false = Harmony 跳过整个原方法 = 跳过这次 Push。
    
    // 为什么用 Prefixes.Length 而不是 const MaxDepth：MaxDepth 是宿主私有字面量，编译期取不到，
    // 而 Prefixes 的长度在 .cctor 里就是同一个 50（newarr 的入参），读它等价且不依赖私有常量访问器。
    [LeanModule("F01", "深剖析入栈深度守卫", 3), HarmonyPatch]
    public static class S1D13700010
    {
        public static ModuleState State;
        public const string ContractId = "S1.D13.7-00010.depth-guard.v1";
        public const string ContractDescription = "改什么：游戏自带的深剖析计数器 ThreadLocalDeepProfiler.Start 往深度栈里塞条目时从不检查深度，而它的层级前缀表只有 50 格；嵌套超过 50 层时，输出阶段读 Prefixes[depth] 会越界崩溃并连带丢掉当帧全部深剖析数据。\n好处：用 Harmony 自带的 [HarmonyPrefix] 短路（**不手工构造任何 IL**），入栈前挡住，深度到上限就跳过这一次 Push，深剖析输出不再因越界而整段失败。\n代价：每次 Start 多一次极小的计数读取；只在调试选项 LogVerbose 打开时才走到。\n安全：守卫读不到深度读数时一律放行，绝不改变宿主原行为；取不到宿主 Start 签名或 watchers/Prefixes 字段则本模块自动停用。";
        private const int FallbackMaxDepth = 50;
        private static FieldInfo watchersField, prefixesField;
        
        //   guarded++ 发生在「**跳过 Push**」的分支（DepthGuard 返回 false 时），
        //   passed++ 发生在 **catch（读数失败 ⇒ fail-open 放行）**，
        //   而 Diagnostics() 却把它们分别印成 guarded / overflow-skipped ⇒ **诊断输出在说谎**。
        //   现已改为三个**如实命名**的独立计数。纯诊断面：**不参与放行判定**（返回值一字未改）。
        //   三个计数互斥且穷尽（每次 DepthGuard 调用恰好让其中一个 +1）⇒ 三者之和 = 守卫被调用的
        //   总次数，这是「守卫真的被调用」的**可观测信号**（此前缺失的那次调用不会让任何
        //   一个计数增长）。
        private static long pushedAllowed, overflowSkipped, readFailed;
        public static void Bind(ModuleState state) { State = state; }
        public static MethodBase[] Targets()
        { return new MethodBase[] { AccessTools.Method(typeof(ThreadLocalDeepProfiler), "Start") }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static string Validate()
        {
            MethodBase start = Targets()[0];
            if (start == null) return "Start 签名缺失";
            watchersField = AccessTools.Field(typeof(ThreadLocalDeepProfiler), "watchers");
            prefixesField = AccessTools.Field(typeof(ThreadLocalDeepProfiler), "Prefixes");
            if (watchersField == null || prefixesField == null) return "watchers/Prefixes 字段缺失";
            return null;
        }
        public static void Clear() { }
        public static string Diagnostics()
        {
            return "F01 pushed-allowed=" + pushedAllowed + " overflow-skipped=" + overflowSkipped
                 + " read-failed=" + readFailed + " (guard-called-from-HarmonyPrefix;"
                 + " counters-named-to-match-reality)";
        }
        // 守卫：true = 允许本次 Push；false = 深度已到上限，跳过 Push。
        // fail-open：任何读数异常都放行——本模块只允许「不改行为」，不允许「制造新行为」。
        // ★ 本方法的**签名与语义一字未改**（入 object 这个 this、出 bool），只把三个计数
        //   改成如实名字。★★ **调用点已从 Transpiler 搬到 Prefix**——Prefix 拿到同一个
        //   `object __instance`，把本方法的返回值直接当作「是否跳过原方法」交给 Harmony。
        //   Prefix 仍是本方法在全仓的唯一调用点。
        public static bool DepthGuard(object profiler)
        {
            try
            {
                if (profiler == null) { pushedAllowed++; return true; }   // 读不到 this ⇒ 放行（构造上不可达）
                object stack = watchersField == null ? null : watchersField.GetValue(profiler);
                Array prefixes = prefixesField == null ? null : prefixesField.GetValue(null) as Array;
                int limit = prefixes != null ? prefixes.Length : FallbackMaxDepth;
                int depth = DepthOf(stack);
                if (depth < limit) { pushedAllowed++; return true; }
                overflowSkipped++;          // ★ 深度到上限：本次 Push 被跳过（这才是「守住了」）
                return false;
            }
            catch (Exception e) { Probe.ReportException(Slot, "F01", e); readFailed++; return true; }   // ★ 读数失败：fail-open 放行（这才是「读不到」）
        }
        private static int DepthOf(object stack)
        {
            if (stack == null) return 0;
            ICollection c = stack as ICollection;                    // List<T>/Stack<T>/HashSet<T> 均实现非泛型 ICollection
            if (c != null) return c.Count;
            PropertyInfo p = stack.GetType().GetProperty("Count",
                BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.PropertyType == typeof(int)) return (int)p.GetValue(stack, null);
            return 0;                                                 // 读不到深度 -> 当作 0，等价于不改变行为
        }
        
        //
        // ── ① 为什么放弃 transpiler 路线（本仓唯一一次「机制被运行时拒绝」，证据链不可断）────
        
        //   【历史语境记录】以下结论出自旧 1.6 / 旧运行时语境的实测；当前 1.7 宿主为
        //   Harmony 3.0.0.0 / .NET 10 CoreCLR（0Harmony.dll 版本已现场核实为 3.0.0.0），
        //   版本与 API 形态均已换代，勿把旧版报错细节当作现状断言。
        //   （实测 DEPTH_GUARD_CALL_INDEX=7、HAS_CALL_TO_DEPTHGUARD=True），但把发射体交给旧
        //   产品运行时使用的 **Harmony 2.4.1.0**（0Harmony.dll, workshop 2009463077）时，
        //   MonoMod.Utils.Cil.ILGeneratorShimExt.DynEmit 抛：
        //     Unexpected unemittable operand type HarmonyLib.CodeInstruction
        //   根因（旧版）：Harmony 2.4.1 把方法体内的分支目标表示为 **System.Reflection.Emit.Label**，
        //   存在「最后一条指令的 labels 列表」里，**拒绝 CodeInstruction 作为 operand**；
        
        //   先后试过 6 种分支写法（CodeInstruction 操作数 / 4 字节 br / 新建 Label 挂目标等），
        //   且**同一错误在后续构建产物上一字不差复现**
        //   ⇒ F01 从未成功应用过（不是「打上了但不干活」，是根本打不上）。
        //
        
        //   宿主 Start 的真实 IL（26 字节 / 9 条 / EH 0）⇒ Push 是 Start 的最后一条实质性指令，
        //     **「跳过整个 Start 方法」与「只跳过那次 Push」在语义上完全等价。**
        //
        // ── ③ 为什么这个落点符合本仓约束 ──
        //   [HarmonyPrefix] 在本仓有 45+ 处先例（G1/M02/M03/M06/N1/N3/R02…）；
        //   transpiler 路线是全仓唯一异类，那条路已被 Harmony 的 operand 类型限制实测堵死。
        //
        // ── ④ 等价性的唯一代价（如实登记，不藏）────────────────────────────────────
        //   原先的 Transpiler 里有 `IL.One(State, found.Length)`：锚点匹配数 != 1 时本模块
        //   **自动停用**。删掉 Transpiler 后这个运行时自检随之消失
        //   （IL.One 在本仓另有 19 处调用点，工具本身保留）。Start 签名/字段缺失仍由 Validate()
        //   拦下并停用；锚点唯一性改由验收判据①（实际匹配数 == 1）把关。
        //
        
        // __instance 是 Harmony 的特殊参数名，绑到被补丁方法的 this；Start 是实例方法、业务零参数
        
        
        //   （与 R15.cs 的 typed __instance 等价；取 object 也让守卫入参与 DepthGuard(object) 逐字对齐）。
        // DepthGuard 的实现与 fail-open 语义一字未改。
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会在
        //   S1D13700010 的静态构造里触达 ModuleProbe（后者失败时会抛）。
        //   行号漂移由 ModuleProbe.SelfCheck 的 SlotConsts 在**加载期**指名报错。
        //   S2SlotsReady 门：自检未过 ⇒ 计量轴静默停摆，守卫行为与计量启用前逐字一致
        
        private const int Slot = 51;
        [HarmonyPrefix]
        private static bool Prefix(object __instance, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);      // 活性见证：置于 guard 判断**之前**
            __state = false;
            // T24 软旁路门控：未启用时零守卫、零深度账目影响，直接放行原体（宿主自管深度计数）。
            if (State != null && !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __state = true;
            if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool allow = DepthGuard(__instance);
            if (meter) { if (allow) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            return allow;                              // 拿不到 this ⇒ fail-open，不改变宿主行为
        }
        public static string Report()
        {
            return "F01 进入=" + ModuleProbe.EnteredCount(Slot) + "｜命中=" + ModuleProbe.HitCount(Slot) + "｜未命中=" + ModuleProbe.MissCount(Slot) + "｜回退=" + ModuleProbe.FallbackCount(Slot);
        }

    }
    public static class IL
    {
        public static List<CodeInstruction> Copy(IEnumerable<CodeInstruction> source)
        { return source.Select(x => new CodeInstruction(x)).ToList(); }
        public static bool Calls(CodeInstruction c, MethodBase method)
        { return (c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && Equals(c.operand, method); }
        public static void Redirect(CodeInstruction c, MethodInfo method) { c.opcode = OpCodes.Call; c.operand = method; }
        // 把 from 的全部 labels / blocks 迁到 to（去重 label；块按出现顺序追加）。用于删除/折叠指令时绝不丢分支落点与异常区块归属。
        public static void MoveMeta(CodeInstruction from, CodeInstruction to)
        {
            if (from == null || to == null || ReferenceEquals(from, to)) return;
            if (from.labels != null)
            {
                for (int i = 0; i < from.labels.Count; i++)
                {
                    Label lb = from.labels[i];
                    if (!to.labels.Contains(lb)) to.labels.Add(lb);
                }
            }
            if (from.blocks != null && from.blocks.Count > 0) to.blocks.AddRange(from.blocks);
        }
        public static bool One(ModuleState s, int count)
        {
            if (count == 1) return true;
            if (s != null) Gate.Block(s, "IL匹配数=" + count + "，要求1");
            return false;
        }
    }
}
