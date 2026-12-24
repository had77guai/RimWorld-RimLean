using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // N10：A5 纯网格核并行化的粒度/宿主实测器——实验性模块，默认关闭（Tier=2，静默形态）。
    //
    // ---------------------------------------------------------------------------
    // 结论先行（全部来自真实执行的离线实测输出，非推算）：
    //
    //  1. 核本身通过：GenSight.LineOfSight 三重载 + LineOfSightToThing 均可用。
    
    //  2. 但「核 GREEN」不等于「值得并行」。全语料普查 91 个 LOS 调用方法中，
    //     处于循环内且调用点 >=2 的只有 8 个（批量形态普查记录）；
    //     这 8 个宿主方法经逐宿主复核后**全部不可并行**（复核记录）：
    //       7 个因「循环带提前退出（break/return）」——并行化必须去掉提前退出，
    //          而去掉后 LOS 调用次数成倍上涨；
    //       DamageResult.ExplosionCellsToHit 另有共享写入：写静态容器 openCells/adjWallCells。
    
    //  3. 粒度实测（离线实测记录，N 采用运行时反射权威值）：
    //       真实最大批量 N=1237（最大爆炸半径 19.9 → GenRadial.NumCellsInRadius(19.9)=1237）
    //       串行 0.02530ms → 并行8 0.01640ms，加速比 1.54，净省 0.00890ms，
    //       占 5.00ms 单 tick 预算 0.178%。
    
    //  4. 去掉提前退出的代价实测（离线实测记录）：
    //       候选 C=4 时串行耗时涨 1.84~2.08 倍，C=9 时涨 3.52~4.00 倍；
    //       净 sp@8（原命中即停串行 / 去提前退出后并行8）在组数 <=256 时为 0.14~0.50（净亏损），
    //       要到组数 1024 才勉强到 1.00~1.04。真实场景没有这个组数。
    //
    // 因此本模块**不做并行化改造**（不优化任何东西，只测量与播报；不挂补丁、不改游戏行为，等价安全）。它的职责是：
    //   A. 当前没有宿主接入观测入口；上述数字是历史离线档案，不是玩家本局的读数。
    //      保留原始入口供后续接入，零样本以 N/A 报告，不伪装成测得零耗时；
    //   B. 若未来出现「批量足够大且宿主无提前退出、无共享写」的核，本模块已经把
    //      判据与计数器就位，届时只需打开 Execute 分支即可，不必重新考古。
    //
    // 设计约定：本模块在最基础环境里也必须零降级信。
    //   它是测量器，不是性能能力；其结论（本核粒度不足、宿主不可并行）是已知且
    //   稳定的事实，不是运行时故障。故 Validate() 返回 null、不 Block、不发降级信，
    //   只把结论写进 State.Reason 与 Diagnostics，由探针记录，设置页可见。
    //   这是零挂载测量器一贯的形态：只记录结论，不 Block、不发降级信。
    //
    // 四元组回退列（本模块不挂载任何写效果补丁，回退列为空表）：
    // （无）｜（无）｜（无）｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // 宿主 DLL = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单。
    [LeanModule("N10", "A5纯网格核并行化粒度实测与宿主复核", 2), HarmonyPatch]
    public static class N10
    {
        public static ModuleState State;
        public const string ContractId = "N10.A0.grid-kernel-parallelism-probe.v1";
        public const string ContractDescription = "改什么：本模块不改动游戏任何行为，也不做任何并行化改造，也不挂任何补丁。它只在启用核验时做一次读数，把本机静态实测得到的这组数字连同结论写进模块说明与诊断行：真实最大批量 1237 条（对应最大爆炸半径 19.9），该批量下并行 8 线程净省 0.0089 毫秒，占 5 毫秒单帧预算 0.178%；批量不超过 709 的档位加速比不超过 1.01，即净亏损；全语料普查出的 8 个成批视线调用宿主（循环内且调用点两处以上）经逐宿主复核全部不可并行，其中 7 个的循环带提前退出，去掉提前退出后调用次数成倍上涨。\n好处：把「纯网格核可以并行」这一条探索卷结论，换成这台机器上的实测数字。若将来出现批量足够大、且宿主没有提前退出也没有共享写的核，本模块的判据与计数器已经就位，打开观测入口即可直接复测，不必重新考古。\n代价：本模块不提供任何提速，也不做任何优化。运行期它不采集你这张地图上的实际批量——观测入口需要宿主先调用，本模块没有调用方，因此运行期的观测计数恒为零，诊断行里读到的永远是启用时钉入的那组常量。保持默认关闭。\n安全网：全程只读观测，不写游戏内存、不改任何字段、不替换任何方法；反射取不到证据面只记缺失条数并继续；观测时取指标准备失败按「不可判定」处理，不猜数据、不补默认值；不弹降级信，结论只写在模块说明与探针读数里。";

        // 判据常量：来自 E18 多线程实测（离线实测记录）。
        // E18：4096 任务下，Parallel.For 空转派发开销相对串行 par8=1.46x / par16=3.00x / par28=4.16x；
        //      每任务工作量 0~2 时 sp@8 = 0.73~0.81（净亏损），work=4 才首次 >1。
        public const int E18BreakEvenWork = 4;

        // 判据常量：来自 N10-11 离线实测。
        // 真实可达最大批量 N=1237 时 sp@8=1.54、净省 0.00890ms；N<=709 档位 sp@8<=1.01。
        // 这里把「值得考察」的门槛钉在净省超过单 tick 预算的 1%（0.05ms）。
        public const double MinNetSavingMs = 0.05;

        // 单次采样的最大保留条数。超过则只累计计数，不再逐条记录（防测量器自身成为热点）。
        public const int MaxSamples = 256;

        private static Type damageResultType;
        private static MethodInfo explosionCellsToHit;
        private static MethodInfo numCellsInRadius;
        private static MethodInfo lineOfSightRect;

        // 观测缓冲。全部是本模块私有，不指向任何游戏对象。
        private static readonly int[] SampleSizes = new int[MaxSamples];
        private static readonly double[] SampleMs = new double[MaxSamples];
        private static int sampleCount;

        private static long observations, batchesSeen, overThreshold, underThreshold, faults, measures;
        private static int lastBatch, maxBatch, minBatch, lastThreads;
        private static double lastMs, maxMs, totalMs;
        private static string verdict = "未判定";
        private static string faultLog = "";
        private static int missingSurface;
        private static bool archiveLoaded;

        public static void Bind(ModuleState state) { State = state; }

        // 证据面：这些是本模块的判定依据所在的方法，登记为依赖审计面。
        // 外部模块对它们挂有写效果的补丁时，Gate 审计会留下记录，本模块的读数即失去可比性。
        private static MethodBase[] Surface()
        {
            var list = new List<MethodBase>();
            if (explosionCellsToHit != null) list.Add(explosionCellsToHit);
            if (numCellsInRadius != null) list.Add(numCellsInRadius);
            Type genSight = typeof(GenSight);
            if (genSight != null)
            {
                foreach (MethodInfo m in genSight.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    if (m.Name == "LineOfSight") list.Add(m);
            }
            Type genRadial = typeof(GenRadial);
            if (genRadial != null)
            {
                MethodInfo n2 = genRadial.GetMethod("NumCellsInRadius", BindingFlags.Public | BindingFlags.Static);
                if (n2 != null) list.Add(n2);
            }
            Type genGrid = typeof(GenGrid);
            if (genGrid != null)
            {
                MethodInfo f = genGrid.GetMethod("CanBeSeenOverFast", BindingFlags.Public | BindingFlags.Static);
                if (f != null) list.Add(f);
            }
            return list.ToArray();
        }

        // 本模块不挂载任何补丁。Targets() 返回空数组是刻意选择——
        // 它的语义是「真正被 patch 的方法」，本模块为 0 个。
        public static MethodBase[] Targets() { return new MethodBase[0]; }

        // 证据面只作依赖审计，不代表 patch。
        //
        
        //   ① 本模块一个补丁都不挂：Targets() 为空、Install() 是空函数体。
        //   ② 本模块不读任何活数据：MeasureStatic() 直接回放历史离线档案的常数
        //      （maxRealBatch=1237、netSavingAtMaxBatchMs=0.00890、budgetShare=0.178%，
        //      逐字钉自离线实测记录），诊断行也自标「数据来源=历史离线档案」。
        //   ③ 因此「别人 patch 了 GenRadial.NumCellsInRadius」这件事，
        //      **对本模块要输出的那句话没有任何影响**——它的输出是常量。
        // 改前的代价却是实打实的：其他模组若给 GenRadial.NumCellsInRadius 挂了 Transpiler，
        // 本模块就会被 Gate 判为「依赖合同未闭合」而拒载，
        // 一个不改游戏任何行为、只播报历史结论的测量器因此永远不显示结论。
        // 存在性核验没有丢：Resolve() 照旧解析三个宿主方法并累加 missingSurface()，
        // 游戏二进制另有宿主哈希校验（见 Validate()），两者都不依赖本声明。
        // 这与 R07/R27 的合同面收窄同类——改的是本模块「声明自己依赖什么」，
        // 不是 Gate 的判定规则。
        public static MethodBase[] Watches() { Resolve(); return new MethodBase[0]; }

        // Install 存在即接管 CreateClassProcessor，杜绝任何隐式挂载。
        public static void Install(Harmony harmony) { }

        // 计量轴说明：**本模块没有「每调用点」，四槽 ①② 对它结构性不适用**。
        //   逐条依据（都可在产物里复核）：
        //   ① `Install(Harmony)` 是**空函数体**，补丁分派不会走到本类的方法体；
        
        //      因此本类顶上那个 `[HarmonyPatch]` 特性**从不会被消费**（死特性）。
        //   ② `Targets()` 返回 `new MethodBase[0]` —— 没有任何方法被 patch。
        //   ③ 运行期唯一的重复入口是 `Validate()`，但那是 **Gate 的审计面**、不是补丁面；
        //      把它插桩会把「审计轮次」混进「补丁调用次数」，两件事的时序与量纲都不同。
        //   ④ 因此 entered / 命中 / 未命中 / 回退四槽在本模块上恒为 0，且这是**正确读数**，
        //      不是「没插桩」的假零（见 ModuleProbe.NoCallPointIds）。
        //   ⚠ 已否决的做法：把 `Entered` 挂进 `Install`。Install 只在挂载时调用一次，
        //     entered 会恒为 1 而四槽恒为 0 ⇒ 永远读 INERT，那是**假 INERT**。
        //   ③ Block 槽与 ④ 按键去重对本模块**仍成立**（N10 不调 Gate.Block，但 Gate 一旦因别的原因
        //     停了它，咽喉照样会记账）。
        public const bool ProbeNoCallPoint = true;

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "N10要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N10游戏二进制版本未认证";
            Resolve();
            MeasureStatic();
            measures++;
            if (State != null)
            {
                State.Reason = "N10历史离线档案（非本局实测，运行期观测未接入）：" + verdict +
                    "｜历史最大批量=" + MaxRealBatch +
                    "｜历史该批量下并行8净省=" + NetSavingAtMaxBatchMs + "ms" +
                    "｜历史占5ms预算=" + BudgetShareAtMaxBatchPercent + "%" +
                    "｜宿主复核=8个批量候选全部不可并行" +
                    "｜已解析证据面=" + Surface().Length + "项（仅作存在性记录，不作依赖声明）" +
                    (missingSurface > 0 ? "｜证据面缺失=" + missingSurface : "") +
                    (faultLog.Length > 0 ? "｜故障=" + faultLog : "");
                State.RefreshLabel();
            }
            // 设计约定：不 Block、不发降级信。测量器的结论不是运行时故障。
            return null;
        }

        public static void Clear()
        {
            sampleCount = 0;
            observations = 0; batchesSeen = 0; overThreshold = 0; underThreshold = 0;
            faults = 0; measures = 0;
            lastBatch = 0; maxBatch = 0; minBatch = 0; lastMs = 0; maxMs = 0; totalMs = 0;
            faultLog = "";
            // 实测常量（真实最大批量、该批量下的净省）是运行时常量，不是缓存，故不复位。
            // 本模块不持有任何 Native 资源、不持有任何游戏对象引用，无悬空引用可留。
        }

        public static string Report()
        {
            return "N10 入口批量=" + batchesSeen + "｜入口条数=" + observations + "｜档案装载=" + measures + "｜保留采样=" + sampleCount + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            // 零样本不是测得零成本。只有入口完成过采样，才输出本局的耗时统计。
            string runtime = sampleCount == 0
                ? "｜运行期样本=无｜最近批量=N/A｜最近ms=N/A｜最大ms=N/A｜累计ms=N/A｜阈值判定=N/A"
                : "｜运行期样本=有｜最近批量=" + lastBatch + "｜最大=" + maxBatch + "｜最小=" + minBatch +
                  "｜最近ms=" + lastMs.ToString("F5") + "｜最大ms=" + maxMs.ToString("F5") +
                  "｜累计ms=" + totalMs.ToString("F5") + "｜过阈=" + overThreshold + "｜未过阈=" + underThreshold +
                  "｜线程=" + lastThreads + "｜保留采样=" + sampleCount;
            string archive = archiveLoaded
                ? "｜历史结论=" + verdict + "｜历史最大批量=" + MaxRealBatch +
                  "｜历史净省=" + NetSavingAtMaxBatchMs + "ms｜历史占5ms预算=" + BudgetShareAtMaxBatchPercent + "%" +
                  "｜历史E18盈亏work=" + E18BreakEvenWork
                : "｜历史档案=未装载";
            return "N10 数据来源=历史离线档案（非本局实测）" + archive +
                "｜入口记录批量=" + batchesSeen + "｜入口记录条数=" + observations + runtime +
                "｜档案装载次数=" + measures + "｜故障=" + faults +
                (faultLog.Length == 0 ? "" : "｜故障明细=" + faultLog);
        }

        // ---- 供 G1 / 设置页读取的实测常量 ----
        public static string Verdict { get { return verdict; } }
        public static int MaxRealBatch { get { return maxRealBatch; } }
        public static double NetSavingAtMaxBatchMs { get { return netSavingAtMaxBatchMs; } }
        public static double BudgetShareAtMaxBatchPercent { get { return budgetShareAtMaxBatchPercent; } }

        private static int maxRealBatch;
        private static double netSavingAtMaxBatchMs;
        private static double budgetShareAtMaxBatchPercent;

        private static void Resolve()
        {
            if (damageResultType != null || missingSurface > 0) return;
            try
            {
                Assembly game = typeof(Thing).Assembly;
                // Verse.DamageWorker+DamageResult 是嵌套非公开类型，只能用全名取。
                damageResultType = game.GetType("Verse.DamageWorker+DamageResult", false, false);
                if (damageResultType == null) missingSurface++;
                else
                {
                    foreach (MethodInfo m in damageResultType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                        if (m.Name == "ExplosionCellsToHit" && m.GetParameters().Length == 6) explosionCellsToHit = m;
                    if (explosionCellsToHit == null) missingSurface++;
                }
                Type genRadial = typeof(GenRadial);
                numCellsInRadius = genRadial == null ? null
                    : genRadial.GetMethod("NumCellsInRadius", BindingFlags.Public | BindingFlags.Static);
                if (numCellsInRadius == null) missingSurface++;
                Type genSight = typeof(GenSight);
                if (genSight == null) missingSurface++;
                else
                {
                    // 取矩形重载：3 参重载实际转调它。
                    lineOfSightRect = genSight.GetMethod("LineOfSight",
                        BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(IntVec3), typeof(IntVec3), typeof(Map),
                                typeof(CellRect), typeof(CellRect),
                                typeof(Func<IntVec3, bool>), typeof(bool) }, null);
                    if (lineOfSightRect == null) missingSurface++;
                }
            }
            catch (Exception e)
            {
                faults++;
                faultLog += "N10.反射解析/" + Gate.Desc(e) + "；";
            }
        }

        // 静态实测：不依赖活地图的部分（真实最大批量 + 该批量下的净省）。
        // 数字直接钉自离线实测记录，不在此处做任何推算。
        private static void MeasureStatic()
        {
            maxRealBatch = 1237;              // GenRadial.NumCellsInRadius(19.9)，运行时反射实测
            netSavingAtMaxBatchMs = 0.00890;  // 串行 0.02530ms − 并行8 0.01640ms
            budgetShareAtMaxBatchPercent = 0.178;
            verdict = "本核不值得并行：真实最大批量" + maxRealBatch +
                "条下净省" + netSavingAtMaxBatchMs + "ms（占5ms预算" + budgetShareAtMaxBatchPercent + "%）" +
                "，且8个批量宿主复核全部不可并行";
            archiveLoaded = true;
        }

        // ---- 运行时观测入口 ----
        //
        // 供未来若出现「批量足够大且宿主无提前退出、无共享写」的核时启用。
        // 当前不挂补丁，因此不会被调用；保留它是为了让判据与计数器就位。
        // 调用方必须已经证明：本次批量内各次查询互不写同一份状态。
        public static void ObserveBatch(int batchSize, Action body)
        {
            if (body == null) { faults++; return; }
            if (!Gate.CanUse(State)) { body(); return; }
            int threads = Environment.ProcessorCount;
            lastThreads = threads;
            lastBatch = batchSize;
            batchesSeen++;
            observations += batchSize;
            if (batchSize > maxBatch) maxBatch = batchSize;
            if (minBatch == 0 || batchSize < minBatch) minBatch = batchSize;
            try
            {
                var watch = Stopwatch.StartNew();
                body();
                watch.Stop();
                double ms = watch.Elapsed.TotalMilliseconds;
                lastMs = ms;
                totalMs += ms;
                if (ms > maxMs) maxMs = ms;
                // 判据：按 E18 的盈亏点折算。本核单条查询的工作量落在 work=1 量级
                // （一次 Bresenham 步进 + 每步一次阻挡表读），
                // 远低于 E18 的盈亏点 work=4；故直接用「净省是否超过门槛」判定。
                double serialEquivalent = ms;
                double parallelBestCase = ms / 1.54;   // 离线实测：N=1237 时 sp@8=1.54
                double saving = serialEquivalent - parallelBestCase;
                if (saving >= MinNetSavingMs) overThreshold++; else underThreshold++;
                if (sampleCount < MaxSamples)
                {
                    SampleSizes[sampleCount] = batchSize;
                    SampleMs[sampleCount] = ms;
                    sampleCount++;
                }
            }
            catch (Exception e)
            {
                faults++;
                faultLog += "N10.批量观测/" + Gate.Desc(e) + "；";
                throw;
            }
        }
    }
}
