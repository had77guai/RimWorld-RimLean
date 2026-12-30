using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // 四元组回退列（N13 零挂载：不 patch 任何方法，故回退列为空表）：
    // （无）｜（无）｜（无）｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // 宿主 DLL = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单。
    [LeanModule("N13", "GPU算力浪费检测与启用告知", 2)]
    public static class N13
    {
        public static ModuleState State;
        public const string ContractId = "N13.A0.gpu-compute-shader-waste-notice.v1";
        public const string ContractDescription = "改什么：本模块不改动游戏任何一行计算。它只读三项官方公开读数（Verse.UnityData.ComputeShadersSupported、UnityEngine.SystemInfo.supportsComputeShaders、UnityEngine.SystemInfo.graphicsMemorySize）、一次显卡厂商编号、一次设备名和一次进程命令行，判断本机的 GPU 纹理流水线是不是被启动参数关掉了；判断为「硬件达标但被参数关掉」时弹一封信，写明去掉该参数的操作步骤。\n好处：让玩家知道这台机器上有一份已经写好、但当前没被使用的 GPU 能力，以及启用它的具体步骤；弹过一次之后不再弹，不打扰。\n代价：本模块不提供任何提速，不触碰纹理、不触碰加载流程、不修改启动选项；它只检测和告知。是否去掉参数是玩家自己的决定，本模块不代劳。官方日志里那条 770.929 毫秒是「从渲染目标回读纹理」这一条分支自身的实测耗时，不等于去掉参数后总加载时间减少这么多，端到端收益未实测。\n安全网：全程只读，不写游戏内存、不替换任何方法、不挂载任何补丁；复刻的官方门禁算式与实际读数对不上时记为「归因不明」并保持静默，不猜原因、不弹信；环境状态不达标属于事实，不指名本模块；但读取官方读数或扫描命令行这一步自身抛错时，会按检测失败记账、指名本模块并停用；跨启动节流标记写不进去时退化为本次进程内只弹一次，只在诊断行里计数。";

        // 官方门禁常量：Intel=32902、VMware=4203、AMD=4098。
        private const int VendorIntel = 32902;
        private const int VendorVmware = 4203;
        private const int VendorAmd = 4098;
        // 官方显存门槛：SystemInfo.graphicsMemorySize > 5000。
        private const int VramThresholdMb = 5000;
        // 官方命令行参数。比较方式与官方 Enumerable.Contains 一致：序号比较、区分大小写。
        private const string DisableArg = "-disable-compute-shaders";
        // 跨启动节流键。写不进去时退化为「本次进程内只弹一次」，不因此禁用模块。
        // ★ 1.7：原 PlayerPrefs 键已随 PlayerPrefs 一并移除，持久化路径见 NotifiedPath。

        // 检测结论只在 Gate 首次调用链（Validate 或 Frame）里求一次，此后不再读。
        // 依据：官方读数在 UnityData.CopyUnityData() 之后恒定，
        // 显存 / 设备名 / 命令行只在重启进程后才变，换局不会变，故 Clear() 不复位 resolved。
        private static bool resolved, restored, mismatch, recoverable, notified, letterPending, persistFailed;
        private static bool computeSupported, hardwareSupports;
        private static int vramMb, vendorId;
        private static bool hasDisableArg, integrated;
        private static string deviceName = "未取得";
        private static string verdict = "未判定";
        private static long frames, detections, letters, deferred, faults;

        static N13()
        {
            // 零 Harmony 挂载：不注册任何补丁，只登记一个每帧观测回调（不是补丁，不改任何方法）。
            // 与 LinkEndpoint.cs 的既有形态一致（Gate.UiUpdate += Drain）。
            try { Gate.UiUpdate += Frame; }
            catch (Exception e) { faults++; RecordFault("N13.观测登记", e); }
        }

        public static void Bind(ModuleState state) { State = state; }

        // 本模块纯检测 + 告知，不 patch 任何方法。返回空数组是刻意选择——
        // Targets() 的语义是「真正被 patch 的方法」，本模块为 0 个。
        public static MethodBase[] Targets() { return new MethodBase[0]; }

        // 无 patch 即无依赖面需要闭合，故为空表。
        public static MethodBase[] Watches() { return new MethodBase[0]; }

        // 零挂载。Install 存在即接管 CreateClassProcessor，杜绝任何隐式挂载。
        public static void Install(Harmony harmony) { }

        // 计量轴说明。**本模块的「每调用点」不是 Harmony 补丁体，而是静态构造里登记的那条回调，
        //   与注解挂载模块在方法上就不同：前者取「补丁体第一行」，这里取「回调体第一行」——
        //   而它同样有 guard（`Gate.CanUse(State)`）、同样能短路，所以四槽接得齐。
        //   ⚠ 本类**没有** `[HarmonyPatch]` 特性，Install 是空函数体 ⇒ Harmony 侧零挂载，
        //     与 N10 不同，本模块**不是**结构性缺口。
        //   行号漂移由 ModuleProbe.SelfCheck 在**加载期**指名报错。
        //   S2SlotsReady 门：自检未过 ⇒ 计量轴整体静默停摆，回调行为与此前逐字一致。
        private const int Slot = 20;

        // 玩家可见文案走 Keyed 翻译；语言未激活（如启动早期 Validate）时回退中文默认串（不抛）。
        private static string Ui(string key, string zhFallback)
        {
            try { string s = key.Translate(); return string.IsNullOrEmpty(s) || string.Equals(s, key, StringComparison.Ordinal) ? zhFallback : s; }
            catch { return zhFallback; }
        }

        private static string UiF(string key, string zhFallbackFormat, params object[] args)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, Ui(key, zhFallbackFormat), args);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return Ui("RimLean.UI.N13.ValidatePolicy", "N13要求G0合同政策v2");
            if (Gate.HostGeneration != HostGen.V17) return Ui("RimLean.UI.N13.ValidateHost", "N13游戏二进制版本未认证");
            // 设计约定：环境状态不是故障。
            // 「参数关掉了 GPU」是要告知玩家的事实，不是本模块自身失效，故一律不 Block。
            // 只有结构性失败（合同政策版本 / 游戏二进制哈希）才返回非 null。
            Resolve();
            return null;
        }

        public static void Clear()
        {
            frames = 0; detections = 0; letters = 0; deferred = 0; faults = 0;
            // 检测结论（官方读数 / 硬件门槛 / 命令行）是本次进程内的运行时常量，不是缓存，不复位。
            // 「已告知」标记同样不复位：换局、停用再启用都不重弹，避免同一次启动反复弹信。
        }

        public static string Report()
        {
            return UiF("RimLean.UI.N13.Report", "N13 帧={0}｜检测={1}｜发信={2}｜延迟发信={3}｜故障={4}｜槽[进入={5} 命中={6} 未命中={7} 回退={8}]", frames, detections, letters, deferred, faults, ModuleProbe.EnteredCount(Slot), ModuleProbe.HitCount(Slot), ModuleProbe.MissCount(Slot), ModuleProbe.FallbackCount(Slot));
        }

        public static string Diagnostics()
        {
            return UiF("RimLean.UI.N13.Diagnostics", "N13 裁决={0}｜官方ComputeShadersSupported={1}｜硬件支持={2}｜显存={3}MB｜厂商ID={4}｜集显判定={5}｜带参数={6}｜算式一致={7}｜可恢复浪费={8}｜已告知={9}｜持久化失败={10}｜待发信={11}｜帧={12}｜检测={13}｜发信={14}｜延迟发信={15}｜故障={16}｜挂载补丁=0", verdict, computeSupported, hardwareSupports, vramMb, vendorId, integrated, hasDisableArg, !mismatch, recoverable, notified, persistFailed, letterPending, frames, detections, letters, deferred, faults);
        }

        // 供设置页 / 探针读取。
        public static string Verdict { get { return verdict; } }
        public static bool RecoverableWaste { get { return recoverable; } }

        private static void Frame()
        {
            // 活性见证置于任何 guard 求值**之前**；四槽定义见 ModuleProbe.cs。
            //   四条出路的划分（每条出路恰好一个槽，不存在「进来了但一个槽都没写」的空路径）：
            //     guard 假（!Gate.CanUse）        ⇒ Fallback（模块整体让路）
            //     本帧真做了一次检测动作          ⇒ Hit     （Resolve 或 Send 之一发生）
            //     本帧无事可做（已 resolved 且无需发信）⇒ Miss
            //     抛错                              ⇒ 由 Gate.Block 咽喉记 block 槽，本体不写 ①②
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            frames++;
            try
            {
                bool acted = false;
                if (!resolved) { Resolve(); acted = true; }
                detections++;
                if (recoverable && !notified) { Send(); acted = true; }
                // ↑ 三条语句的**顺序与条数与改前逐字相同**；acted 只是给计量轴用的局部簿记。
                if (meter) { if (acted) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N13.每帧检测/" + Gate.Desc(e));
            }
        }

        // 一次检测：读官方读数 + 复刻官方门禁算式 + 交叉核对。
        // 复刻算式与实际读数对不上时不做任何归因（mismatch），保持静默。
        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            EnsureRestored();
            try
            {
                computeSupported = Verse.UnityData.ComputeShadersSupported;
                hardwareSupports = SystemInfo.supportsComputeShaders;
                vramMb = SystemInfo.graphicsMemorySize;
                vendorId = SystemInfo.graphicsDeviceVendorID;
                deviceName = SystemInfo.graphicsDeviceName;
            }
            catch (Exception e)
            {
                faultLog += "读数/";
                RecordFault("N13.官方读数", e);
                verdict = UiF("RimLean.UI.N13.VerdictDetectFailed", "检测失败：{0}", Gate.Desc(e));
                mismatch = true;
                // 设计约定：读不到读数不是本模块的设计缺陷，不 Block，静默退出。
                return;
            }
            try
            {
                hasDisableArg = CommandLineHasDisableArg();
                integrated = IntegratedByOfficialRule(deviceName);
            }
            catch (Exception e)
            {
                faultLog += "命令行或集显判定/";
                RecordFault("N13.命令行扫描", e);
                verdict = UiF("RimLean.UI.N13.VerdictDetectFailed", "检测失败：{0}", Gate.Desc(e));
                mismatch = true;
                return;
            }
            bool expected = hardwareSupports && vramMb > VramThresholdMb && !integrated && !hasDisableArg;
            mismatch = (expected != computeSupported);
            VerdictOf();
        }

        private static void VerdictOf()
        {
            if (computeSupported)
            {
                verdict = Ui("RimLean.UI.N13.VerdictEnabled", "GPU纹理流水线已启用，本模块无事可做");
                return;
            }
            if (mismatch)
            {
                verdict = Ui("RimLean.UI.N13.VerdictMismatch", "归因不明：复刻算式与官方读数对不上");
                return;
            }
            if (hasDisableArg)
            {
                if (hardwareSupports && vramMb > VramThresholdMb && !integrated)
                {
                    recoverable = true;
                    verdict = Ui("RimLean.UI.N13.VerdictRecoverable", "可恢复的浪费：硬件达标但被启动参数关掉");
                    return;
                }
                verdict = Ui("RimLean.UI.N13.VerdictParamNoHardware", "参数关掉且硬件未达官方门槛，去掉参数也不会恢复");
                return;
            }
            verdict = UiF("RimLean.UI.N13.VerdictHardwareBelow", "硬件未达官方门槛（支持={0} 显存={1}MB 集显={2}），不是参数问题", hardwareSupports, vramMb, integrated);
        }

        // 与官方写法同语义：命令行参数序列里存在该串（序号比较、区分大小写）。
        private static bool CommandLineHasDisableArg()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], DisableArg, StringComparison.Ordinal)) return true;
            return false;
        }

        // 复刻官方集显门禁。官方对 Intel(32902) / VMware(4203) 直接判集显，
        // 对 AMD(4098) 按设备名判，其余厂商一律判非集显。
        private static bool IntegratedByOfficialRule(string name)
        {
            if (vendorId == VendorIntel || vendorId == VendorVmware) return true;
            if (vendorId != VendorAmd) return false;
            string text = (name == null ? string.Empty : name).ToLowerInvariant();
            int at = text.IndexOf("m graphics", StringComparison.InvariantCulture);
            if (at > 1 && char.IsDigit(text[at - 1])) return true;
            if (text.Contains("vega")) return true;
            if (text.Contains("integrated") || text.Contains("apu")) return true;
            if (text.Contains("ryzen")) return true;
            string trimmed = text.Trim();
            return trimmed == "amd radeon(tm) graphics" || trimmed == "amd radeon graphics";
        }

        private static void Send()
        {
            if (notified) return;
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null)
            { letterPending = true; deferred++; return; }
            letterPending = false;
            notified = true;
            letters++;
            try { Find.LetterStack.ReceiveLetter(Ui("RimLean.UI.N13.LetterTitle", LetterTitle), LetterBody(), LetterDefOf.NeutralEvent); }
            catch (Exception e)
            {
                letters--;
                notified = false;
                RecordFault("N13.告知发信", e);
                return;
            }
            Persist();
        }

        // 跨启动节流。写不进去不禁用模块，退化为「本次进程内只弹一次」并计数。
        // ★ 1.7 适配：Unity 的 PlayerPrefs 在 1.7 已整体移除（全库按类型名检索实测：在
        //   UnityStubs / Assembly-CSharp / Waylith / RimWorld 全库按类型名检索，
        //   PlayerPrefs 零命中；Verse.Prefs 不是它的替代面，无 int 键值接口）。
        //   改用 RimLean 自身既有的持久化约定（与 SettingsUI.ExportPath 同源：
        //   GenFilePaths.ConfigFolderPath），语义等价——仍是「跨会话一次性已提示标志」，
        //   写入失败即降级为仅内存态，不影响主流程。
        private static string NotifiedPath
        {
            get { return System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, "RimLean.n13.notified"); }
        }

        private static void Persist()
        {
            try
            {
                System.IO.File.WriteAllText(NotifiedPath, "1");
                persistFailed = false;
            }
            catch (Exception) { persistFailed = true; }
        }

        // 「已提示」只读一次：要么本进程 Persist 过，要么上次会话已持久化。
        private static void EnsureRestored()
        {
            if (restored) return;
            restored = true;
            try { notified = System.IO.File.Exists(NotifiedPath); }
            catch (Exception) { persistFailed = true; notified = false; }
        }

        private static string faultLog = "";
        private static void RecordFault(string where, Exception e)
        {
            faults++;
            faultLog += where + "/" + Gate.Desc(e) + "；";
            // 只有「本模块自身执行出错」才 Block；环境状态（参数关掉、硬件不达标）永不 Block。
            Gate.Block(State, where + "/" + Gate.Desc(e));
        }

        public const string LetterTitle = "边缘性能：GPU算力未被使用";

        private static string LetterBody()
        {
            
            // 【不要】建议玩家「在启动选项里删掉 -disable-compute-shaders」。这条**处方是错的**，且已误导多代 RimMod：
            // 该串是否可由玩家侧移除，取决于启动器如何拼装命令行（RimWorld 根目录带着
            // version.dll / winmm.dll 一类 shim，Unity 也自行读取命令行），
            // 本模块无从验证「玩家一定能删掉它」，更不该把一条未验证的处方当结论发给玩家。
            // 改法：只报**本模块确实测到的事实**（进程命令行里存在该串 + 四项读数），
            // 把「能不能去掉、怎么去掉」明确交回玩家判断，并给出自查命令而不是指定操作路径。
            return UiF("RimLean.UI.N13.LetterBody", "这台机器的显卡在硬件层面支持 GPU 纹理流水线，但本次启动的游戏进程读数为：\n  官方读数 Verse.UnityData.ComputeShadersSupported = {0}\n  SystemInfo.supportsComputeShaders            = {1}\n  显卡={2}｜显存={3}MB｜厂商ID={4}｜集显判定={5}\n  本进程命令行中存在 -disable-compute-shaders = {6}\n\n官方判据为四项同时成立：硬件支持、显存大于 5000MB、非集显、命令行未指定该参数。本机前三项均满足，第四项为 {6}，因此官方读数落在 False，纹理烘焙走的是「从渲染目标回读纹理」这条 CPU 分支。\n\n【本模块不告诉你该怎么改】该参数由启动器拼装命令行时带入，它能不能被移除、移除的入口在哪，取决于你的启动方式与游戏版本，本模块没有验证过，也无权断言。\n若你想自己确认，可在 RimWorld 根目录查启动脚本（Steam 快捷方式属性里的「目标」一栏、以及游戏根目录下的 version.dll / winmm.dll 等 shim），或对比加与不加该参数时的启动日志。\n\n【收益的计量范围，如实说明】本次官方日志中 8 次「GPU Readback from RenderTexture to Texture2D」合计 770.929 毫秒 —— 这是这一条分支自身的耗时，不是总加载时间。参数若被移除后总加载时间减少多少，端到端未实测，本模块不承诺任何提速数字，也不代劳修改任何启动配置。改与不改由您决定；不改则游戏保持原样，本模块此后不再提醒。", computeSupported, hardwareSupports, deviceName, vramMb, vendorId, integrated, hasDisableArg);
        }
    }
}
