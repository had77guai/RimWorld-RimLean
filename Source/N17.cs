using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块是静默测量器：零挂载、零写效应、零 patch。
    // 它不实现任何优化，只把「为什么 A4 不成立」的证据固化在代码里，
    // 当前没有宿主调用观测入口；历史证据与本次零样本分开报告，供后续接入复核。
    //
    // ---------------------------------------------------------------------------
    // 结论（静态实验全部真实执行）
    //
    //   1. **A4 的调参目标经本模块无可达入口**。
    //      A4 方案的依据是原版 `ThreadPool.QueueUserWorkItem(_DeflateOne, workItem)`，
    //      该调用位于 `Ionic.Zlib.ParallelDeflateOutputStream`。
    //      本模块只陈述自身范围内的结论，不对宿主程序集内
    //      该类型的存在或引用情况作断言：
    //        - 本模块零挂载、没有可达调用入口；
    //        - 因此调它的并行度没有经由本模块的可达路径。
    //      => 放弃 A4 的并行度调参；存档链路本身的
    //         瓶颈结论见下文第 2 至 4 点。
    //
    //   2. **存档主链路根本不压缩**。
    //      原版：`saveStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);`
    //      原版：`writer = XmlWriter.Create(saveStream, xmlWriterSettings);`
    //       => 明文 XML 直接写入文件。真实 .rws 文件头实测为 `<?xml`。
    //
    //   3. **真正经过 Deflate 的字节只占 2.0~3.3%**。
    //      唯一压缩点是 `DataExposeUtility.LookByteArray` → `CompressUtility.Compress`
    //      → Base64 内联为 `<xxxDeflate>`。对 5 个真实 .rws 实测：
    //        - Deflate 块数 71~102，压缩后字节 3.51~3.61 MB
    //        - 占文件总量 **2.01% / 2.81% / 3.09% / 3.19% / 3.30%**
    //
    //   4. **两段耗时占比（真实字节标定）**：
    //        166MB: scribe=81.51%  deflate=18.49%
    //        119MB: scribe=77.76%  deflate=22.24%
    //        111MB: scribe=72.78%  deflate=27.22%
    //      => **Scribe 遍历/序列化才是瓶颈**，符合去留判据
    //         「若 Scribe 遍历才是瓶颈 → 放弃本项」。
    //
    //   5. **即便强行并行，收益也不足以支撑改造**：
    //      真实 Deflate 块并行（73 块，13.57MB 原始字节）实测
    
    //      字节一致性 **全部 diffs=0（PASS）** —— 一致性红线本可通过；
    //      但按 Deflate 占比 18.5~27.2% 换算，sp@8=2.34x 只能省总存档时间
    //        **10.6% ~ 15.6%**，且代价是新增并行改造并触碰存档字节。
    //      （计算方式：saving = D × (1 − 1/sp)；取实测 sp@8=2.34x）
    //
    //   => **放弃 A4 Deflate 并行度调参**。本模块转为纯测量器。
    //
    // ---------------------------------------------------------------------------
    // 与 N10 的对照（同为「测出负/微收益后放弃」）：
    //   N10 测出 LOS 批量并行净收益仅占单帧预算 0.178%、多数档位净亏损 → 放弃。
    //   N17 测出压缩不是瓶颈 + 调参目标经本模块无可达入口 → 放弃。形态一致。
    //
    // 契约：本模块不改变任何游戏行为，不写任何游戏内存，不挂载任何 patch。
    //   Targets() 返回空数组；Release 无副作用；Validate() 恒返回 null。
    //
    // 四元组（全为「无」）：
    //   目标类型：无 ｜ 方法：无 ｜ 补丁方法短名：无 ｜ 宿主 DLL SHA256：无
    [LeanModule("N17", "A4存档Deflate压缩并行度调参——判定放弃，转纯测量器", 2), HarmonyPatch]
    public static class N17
    {
        public static ModuleState State;
        
        //   **不得**声明 `Slot` 字段（SelfCheck 双向对账会抛）。
    //   依据（逐行复核，非转述）：
        //     · 契约自述「不挂载任何 patch」；`Targets()` 返回空数组；
        //       `TargetMethods()` 为 `yield break`。
        //     · `Validate()`「纯测量器无前置依赖，恒通过」⇒ 恒返回 null。
        //     · 它身上的 `[HarmonyPatch]` 与 N11 同型，是**残留特性**。
        //   ⇒ 结构上零挂载，四槽对它全部结构性不适用（不是「漏插桩」）。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "N17.A0.save-deflate-parallel-probe.v1";
        public const string ContractDescription = "改什么：本模块不做任何改造，也不挂载任何补丁，只把存档链路的只读观测入口与「A4 不成立」的实测依据固化在代码内。文中全部占比与加速比都是本机静态实测的固化常量，不是运行期读数：模块零挂载且没有调用方，观测入口没有被调用过时计数恒为零。\n实测依据四条：一、A4 的调参目标 Ionic.Zlib.ParallelDeflateOutputStream 经本模块无可达调用入口，本模块零挂载、不对其并行度作任何改造；二、存档主链路不压缩，直接 new FileStream、XmlWriter.Create，真实 .rws 文件头为 <?xml 明文；三、唯一压缩点 DataExposeUtility.LookByteArray 走 CompressUtility.Compress 后 Base64 内联，实测仅占存档文件 2.01% 到 3.30%；四、真实字节标定下 Scribe 遍历占 72.78% 到 81.51%，Deflate 仅占 18.49% 到 27.22%，Scribe 才是瓶颈。\n即便强行并行：真实 73 个 Deflate 块实测加速比 DOP8 为 2.34 倍、DOP28 为 5.15 倍，逐块字节一致性全部 diffs=0，一致性红线本可通过；但按实测占比换算，DOP8 只能省总存档时间 10.6% 到 15.6%，不足以支撑改动存档字节的风险。\n结论：按去留判据（若 Scribe 遍历才是瓶颈则放弃本项），放弃 A4 Deflate 并行度调参。本模块只提供观测入口，不干预。\n安全边界：全模块只读，不写游戏内存，不修改任何字段，不替换任何方法，启用核验恒通过、目标集合为空，可被安全解除；观测入口内的异常一律计入故障计数，其中计时入口记录后原样上抛给调用方，字节入口记录后在此吞掉。";

    // ---- 实测常量（供后续复核，全部来自真实静态实测）----

    // 5 个真实 .rws 中 Deflate 字节占文件总量的比例区间
        public const double MinDeflateShareOfFile = 0.0201;   // 2.01%（166MB 档）
        public const double MaxDeflateShareOfFile = 0.0330;   // 3.30%（108MB 档）

    // 真实字节标定后的两段占比（Scribe / Deflate）
        public const double MinScribeShare = 0.7278;          // 72.78%（111MB 档）
        public const double MaxScribeShare = 0.8151;          // 81.51%（166MB 档）
        public const double MinDeflateShare = 0.1849;         // 18.49%（166MB 档）
        public const double MaxDeflateShare = 0.2722;         // 27.22%（111MB 档）

    // 真实 Deflate 块并行实测加速比
        public const double SpeedupAt8 = 2.34;
        public const double SpeedupAt28 = 5.15;

    // 本模块保存的 ParallelDeflateOutputStream 外部引用记录值
        public const int ExternalIlReferences = 0;

        // 判据阈值：若 Deflate 占比低于此值，则判定「压缩不是瓶颈」
        public const double BottleneckThreshold = 0.50;

        private static long savesObserved;
        private static long bytesObserved;
        private static long deflateBytesObserved;
        private static double lastSaveMs;
        private static double totalSaveMs;
        private static double maxSaveMs;
        private static int lastBlocks;
        private static long faults;
        private static string faultLog = "";
        private static bool reasonWritten;

        public static void Bind(ModuleState state)
        {
            State = state;
            WriteReason();
        }

        private static void WriteReason()
        {
            if (reasonWritten || State == null) return;
            reasonWritten = true;
            State.Reason = "N17历史离线档案（非本次实测，运行期观测未接入）；放弃A4：调参目标ParallelDeflateOutputStream经本模块无可达入口；"
                + "存档主链路明文XML不压缩；Deflate仅占文件"
                + (MinDeflateShareOfFile * 100).ToString("F2") + "%~" + (MaxDeflateShareOfFile * 100).ToString("F2")
                + "%；Scribe占" + (MinScribeShare * 100).ToString("F2") + "%~" + (MaxScribeShare * 100).ToString("F2")
                + "%是瓶颈";
        }

        // 零挂载：本模块是纯测量器，不 patch 任何方法。
        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield break;
        }

        public static string Validate()
        {
            // 纯测量器无前置依赖，恒通过。
            WriteReason();
            return null;
        }

        // ---- 只读观测 API ----
        //
        // 供主链路在存档边界调用（若宿主接入）。全程只读：只累计计时与计数，
        // 不写任何游戏状态、不改任何字段、不替换任何方法。

        /// <summary>
        /// 观测一次存档的耗时。只计时，不干预。
        /// </summary>
        public static void ObserveSave(Action body)
        {
            if (body == null) { faults++; return; }
            if (!Gate.CanUse(State)) { body(); return; }
            try
            {
                var watch = Stopwatch.StartNew();
                body();
                watch.Stop();
                double ms = watch.Elapsed.TotalMilliseconds;
                lastSaveMs = ms;
                totalSaveMs += ms;
                if (ms > maxSaveMs) maxSaveMs = ms;
                savesObserved++;
            }
            catch (Exception e)
            {
                faults++;
                faultLog += "N17.ObserveSave/" + Gate.Desc(e) + ";";
                throw;
            }
        }

        /// <summary>
        /// 观测一次存档的字节构成。bytesTotal=存档总字节，deflateBytes=其中经过 Deflate 的字节。
        /// 只累计，不干预。
        /// </summary>
        public static void ObserveBytes(long bytesTotal, long deflateBytes, int blocks)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                bytesObserved += bytesTotal;
                deflateBytesObserved += deflateBytes;
                lastBlocks = blocks;
            }
            catch (Exception e)
            {
                faults++;
                faultLog += "N17.ObserveBytes/" + Gate.Desc(e) + ";";
            }
        }

        /// <summary>
        /// 判定：按累计实测，压缩是否构成存档瓶颈。
        /// 只读计算，不产生任何副作用。
        /// </summary>
        public static bool IsDeflateBottleneck()
        {
            if (bytesObserved <= 0) return false;
            double share = (double)deflateBytesObserved / (double)bytesObserved;
            return share >= BottleneckThreshold;
        }

        public static void Clear()
        {
            savesObserved = 0;
            bytesObserved = 0;
            deflateBytesObserved = 0;
            lastSaveMs = 0;
            totalSaveMs = 0;
            maxSaveMs = 0;
            lastBlocks = 0;
            faults = 0;
            faultLog = "";
            reasonWritten = false;
        }

        public static string Report()
        {
            return "N17 saves=" + savesObserved + "｜bytes=" + bytesObserved + "｜deflateBytes=" + deflateBytesObserved + "｜lastBlocks=" + lastBlocks + "｜faults=" + faults;
        }

        public static string Diagnostics()
        {
            var sb = new StringBuilder();
            sb.Append("N17 数据来源=历史离线档案（非本次实测）");
            sb.Append("，历史Deflate文件占比=").Append((MinDeflateShareOfFile * 100).ToString("F2"))
              .Append('%').Append('~').Append((MaxDeflateShareOfFile * 100).ToString("F2")).Append('%');
            sb.Append("，saves=").Append(savesObserved);
            if (savesObserved > 0)
            {
                sb.Append("，运行期计时样本=有，lastMs=").Append(lastSaveMs.ToString("F2"));
                sb.Append("，totalMs=").Append(totalSaveMs.ToString("F2"));
                sb.Append("，maxMs=").Append(maxSaveMs.ToString("F2"));
            }
            else sb.Append("，运行期计时样本=无，lastMs=N/A，totalMs=N/A，maxMs=N/A");
            if (bytesObserved > 0)
            {
                sb.Append("，运行期字节样本=有，bytes=").Append(bytesObserved);
                sb.Append("，deflateBytes=").Append(deflateBytesObserved);
                sb.Append("，deflateShare=")
                  .Append(((double)deflateBytesObserved / (double)bytesObserved * 100.0).ToString("F2")).Append('%');
                sb.Append("，lastBlocks=").Append(lastBlocks);
                sb.Append("，bottleneck=").Append(IsDeflateBottleneck() ? "YES" : "NO");
                sb.Append("（字节比例判据，非耗时判据）");
            }
            else sb.Append("，运行期字节样本=无可用分母，bytes=N/A，deflateShare=N/A，bottleneck=N/A");
            sb.Append("，faults=").Append(faults);
            if (faultLog.Length > 0) sb.Append("，log=").Append(faultLog);
            return sb.ToString();
        }
    }
}
