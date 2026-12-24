using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //   历史实测为 .NET Framework 4.8 + 0Harmony 2.4.1；1.7 现役宿主为 .NET 10 CoreCLR + 0Harmony 3.0.0.0，
    //   Postfix 在异常路径不执行的行为结论按现役口径保留：原方法抛异常时 Harmony 不执行 Postfix，因此早期 R19.Postfix 的 depth=0 复位在异常路径被跳过 → depth 悬置 1 → 下一次保存被误记重入
    //   并 Gate.Block 自停。本版把记账复位的位置从 [HarmonyPostfix] 改为 [HarmonyFinalizer]（同仓先例 R18）：
    //   异常路径只做 depth 回落与原异常重抛（return __exception），不吞异常、不改异常类型、不记样本；
    //   成功路径的记账逻辑不变（计数、判定、日志全不动）。真实重入检测（Prefix 的
    //   depth!=0 判定）原样保留，Gate.Block 语义不变。
    //
    // 补丁目标与回退路径（每个补丁方法一行；游戏程序集 = Assembly-CSharp.dll，哈希常量见 Core.cs 的宿主指纹常量）：
    // Verse.SafeSaver｜Save｜R19.Prefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    
    //
    // 原版保存路径的关键步骤（按执行顺序）：
    
    //   无旧档时直接写目标路径；有旧档时先写 .new
    //   随后把旧档换名为 .old、再把 .new 原子换名为目标文件
    //   leaveOldFile 为 false 时才删掉 .old
    //   失败路径弹 Unity 错误对话框（ProblemSavingFile）
    //   DoSave 的骨架：InitSaving → saveAction() → FinalizeSaving
    //   InitSaving 在目标路径上新建 FileStream（Create / Write / 独占）
    //   保存期间 Scribe 的写入器直挂该文件流
    //   （这些步骤顺序固定，本模块只观测不改写）
    
    //   FinalizeSaving：writer.Flush() —— 真磁盘 flush 位于序列化段内部
    //   FinalizeSaving：再 Flush 并 Close 文件流
    //   FinalizeSaving：内部异常时 ForceStop 并抛异常 —— Scribe 的错误终止语义
    
    //   SafeSaver.Save 拿到的是存档文件路径、"savegame" 节点名与一个委托
    
    //   存档走同步长事件（doAsynchronously: false）
    
    //   只有异步事件形态才起 eventThread
    [LeanModule("R19", "保存停顿分段计量与移窗证书核验", 2), HarmonyPatch]
    public static class R19
    {
        public static ModuleState State;
        public const string ContractId = "R19.A2.save-pause-segment-meter.v1";
        public const string ContractDescription = "改什么：给每次存档分两段计时——Scribe 序列化与 XmlWriter 向文件流的写出为序列段，SafeSaver 的旧档清理、存在判断与两次原子换名为外围段；同时顺带记录把收尾移到后台所需的几项证据：样本数、保存是否重入、是否发生在主线程、原版写盘能否与序列化分开。本模块形态不移动任何写入。\n好处：产出此前缺失的序列段与外围段耗时比例，用于判断移窗值不值得做；计时之外一行不改，保存结果、错误报告与原子换名全部走原版。\n代价：每次存档多几次计时读数，不写入也不改变任何文件内容；本模块形态不缩短保存停顿，开启只得到数据。序列段占大头时，只把写盘移到后台换不来停顿下降。\n安全网：保存重入会立即停用本模块并弹信指明 R19；移窗所需的四项证据（样本数、是否重入、是否在主线程、写盘能否与序列化分离）只累计记录并由判定结论给出，不在本形态下触发任何写入；后台形态的风险是未写盘却向玩家显示保存成功，本模块形态不启用后台写入，该风险不成立，后续形态必须先解决它才允许开启。";

        // 先测序列段与外围段的比例；两者均未实测，本形态只做测量，不做移窗。
        
        private static readonly bool MovementEnabled = false;
        private const int MinSamples = 3;
        private const string GameNodeName = "savegame";

        private static long total0, captureMark0, captureTicks;
        private static int depth;
        private static long samples, captureSamples, gameSaves, otherSaves, offThread, reentrant, faults;
        private static double captureSum, outsideSum, maxCapture, maxOutside, lastCapture, lastOutside;
        private static string lastPath = "";

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        { return new MethodBase[] { AccessTools.Method(typeof(SafeSaver), "Save") }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 只做依赖审计面：这些方法一旦被外部补丁改变，Gate 就把 R19 整体 Block 掉。
        // R19 不补丁这些方法，因此它们不进 Targets()，也不出现在补丁回退列里。
        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(ScribeSaver), "InitSaving"),
                AccessTools.Method(typeof(ScribeSaver), "FinalizeSaving"),
                AccessTools.Method(typeof(ScribeSaver), "ForceStop"),
                AccessTools.Method(typeof(GameDataSaveLoader), "SaveGame"),
                AccessTools.Method(typeof(Scribe), "ForceStop") };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R19要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R19游戏二进制版本未认证";
            if (Targets()[0] == null) return "R19原SafeSaver.Save签名缺失";
            MethodBase[] watch = Watches();
            for (int i = 0; i < watch.Length; i++) if (watch[i] == null) return "R19原依赖签名缺失序号" + i;
            if (MovementEnabled)
            {
                string missing = Stage2Certificates();
                if (missing != null) return "R19移窗证书未闭合：" + missing;
            }
            return null;
        }

        // 移窗的四项前置条件。任意一项未满足，Validate 就返回失败把 R19 Block 掉。
        // 存档安全压倒一切：宁可整条线停掉，也不许带着未满足的条件去动写入。
        public static string Stage2Certificates()
        {
            if (samples < MinSamples) return "未取得序列段与外围段的实测比例";
            if (reentrant != 0) return "保存存在重入，单 owner 前提不成立";
            if (offThread != 0) return "保存曾不在主线程，主线程单 owner 前提不成立";
            if (!FlushIsSeparable) return "XmlWriter 直挂 FileStream，写盘 flush 位于序列化段内部，I/O 段不可分离";
            return null;
        }

        // InitSaving 把 XmlWriter 建在 FileStream 上。
        // 真 flush/Close 发生在 FinalizeSaving 里，属于被包裹的 saveAction 内部。
        // 结论：原保存停顿里序列化与写出在源码层面交织，不存在现成的「序列化后的字节缓冲」可直接搬走。
        
        public static readonly bool FlushIsSeparable = false;

        // 计量插槽。Slot = 模块清单第 45 行（R19），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   执行路径 = Prefix / Finalizer 这一对。RunMeasured 是 Prefix 注入的委托体，
        //   它就是**被测对象**（原版保存动作）本身，在它上面打点会把探针计到原版代码上 ⇒ 不插。
        private const int Slot = 45;

        private static double Ms(long ticks)
        { return (double)ticks * 1000.0 / (double)Stopwatch.Frequency; }

        private static void RunMeasured(Action inner)
        {
            if (!Gate.CanUse(State) || inner == null) { if (inner != null) inner(); return; }
            long t0 = Stopwatch.GetTimestamp();
            try { inner(); }
            finally { captureTicks += Stopwatch.GetTimestamp() - t0; captureSamples++; }
        }

        
        //   1) Prefix 的 depth=1（置位）与 catch 里的 depth=0：异常自愈，Prefix 自身抛错即复位，无需改。
        //   2) 早期 Postfix 的 depth=0：原方法抛异常时整段被 Harmony 跳过，现由 Finalizer 兜住。
        //   3) Clear() 的 depth=0：人工复位，无条件执行，不受影响。
        //   RunMeasured 不触碰 depth。depth 只在「Prefix 置 1」与「Finalizer 回落」两处变化，两条路径
        //   （正常返回 / 任意异常上抛）都保证回落。
        [HarmonyPrefix]
        public static void Prefix(string path, string documentElementName, ref Action saveAction, bool leaveOldFile)
        {
            // 计量插槽。Slot = 模块清单第 45 行（R19），从 ModuleProbe.Manifest[] 顺序实数得出。
            //   执行路径 = Prefix / Finalizer 这一对（保存动作的包裹与收尾）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State != null && State.Active && !Gate.MainThread) { if (meter) ModuleProbe.Fallback(Slot); offThread++; return; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (depth != 0)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                reentrant++;
                Gate.Block(State, "R19.保存前置/ReentrantSave");
                return;
            }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                depth = 1;
                total0 = Stopwatch.GetTimestamp();
                captureMark0 = captureTicks;
                Action inner = saveAction;
                if (inner != null) saveAction = delegate { RunMeasured(inner); };
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                depth = 0;
                faults++;
                Gate.Block(State, "R19.保存前置/" + Gate.Desc(e));
            }
        }

        
        //   异常路径（__exception != null）：只做 depth 回落与原样重抛 —— return __exception 即同一异常实例
        //   继续上抛（Harmony 语义：finalizer 返回非 null 异常则抛出该实例，返回 null 才是吞掉；此处永不
        //   返回 null-on-exception，故不吞、不改类型、不记账）。
        //   成功路径（__exception == null）：guard、复位与记账逻辑不变；末尾汇总本次样本。
        
        [HarmonyFinalizer]
        public static Exception Finalizer(string path, string documentElementName, bool leaveOldFile, Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__exception != null)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                if (depth == 1) depth = 0;
                return __exception;
            }
            if (depth != 1) { if (meter) ModuleProbe.Fallback(Slot); return null; }
            if (meter) ModuleProbe.Hit(Slot);
            depth = 0;
            try
            {
                double total = Ms(Stopwatch.GetTimestamp() - total0);
                double capture = Ms(captureTicks - captureMark0);
                double outside = total - capture;
                if (outside < 0.0) outside = 0.0;
                samples++;
                captureSum += capture;
                outsideSum += outside;
                lastCapture = capture;
                lastOutside = outside;
                if (capture > maxCapture) maxCapture = capture;
                if (outside > maxOutside) maxOutside = outside;
                if (documentElementName == GameNodeName) gameSaves++; else otherSaves++;
                lastPath = path == null ? "" : path;
                State.Hits++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "R19.保存计量/" + Gate.Desc(e));
            }
            return null;
        }

        public static void Clear()
        {
            depth = 0;
            total0 = 0; captureMark0 = 0; captureTicks = 0;
            samples = 0; captureSamples = 0; gameSaves = 0; otherSaves = 0;
            offThread = 0; reentrant = 0; faults = 0;
            captureSum = 0.0; outsideSum = 0.0; maxCapture = 0.0; maxOutside = 0.0;
            lastCapture = 0.0; lastOutside = 0.0; lastPath = "";
        }

        // 判定按实测累计值给出，样本不足就说样本不足，不做任何秒数承诺。
        public static string Verdict()
        {
            if (samples < MinSamples) return "样本不足（需" + MinSamples + "次，已采" + samples + "次）";
            if (captureSum >= outsideSum) return "序列段占优：仅移动写盘不足以降低停顿";
            return "外围段占优：移窗具备研究价值";
        }

        public static string Report()
        {
            return "R19 样本=" + samples + "｜存档=" + gameSaves + "｜其它=" + otherSaves + "｜计量委托=" + captureSamples + "｜非主线程=" + offThread + "｜重入=" + reentrant + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R19 样本=" + samples + "｜存档=" + gameSaves + "｜其它=" + otherSaves +
                "｜序列段累计=" + captureSum.ToString("0.0") + "ms｜外围段累计=" + outsideSum.ToString("0.0") + "ms" +
                "｜末次序列=" + lastCapture.ToString("0.0") + "ms｜末次外围=" + lastOutside.ToString("0.0") + "ms" +
                "｜峰值序列=" + maxCapture.ToString("0.0") + "ms｜峰值外围=" + maxOutside.ToString("0.0") + "ms" +
                "｜非主线程=" + offThread + "｜重入=" + reentrant + "｜故障=" + faults +
                "｜计量委托=" + captureSamples + "｜末次文件=" + lastPath +
                "｜移窗=" + (MovementEnabled ? "已开" : "未开") + "｜判定=" + Verdict();
        }
    }
}
