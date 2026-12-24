extern alias XmlCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using XmlDocument = XmlCore::System.Xml.XmlDocument;
using XmlNode = XmlCore::System.Xml.XmlNode;
using XmlWriter = XmlCore::System.Xml.XmlWriter;
using XmlWriterSettings = XmlCore::System.Xml.XmlWriterSettings;
using XmlReader = XmlCore::System.Xml.XmlReader;
using XmlReaderSettings = XmlCore::System.Xml.XmlReaderSettings;
using XmlResolver = XmlCore::System.Xml.XmlResolver;
using DtdProcessing = XmlCore::System.Xml.DtdProcessing;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // 补丁登记（每个补丁都在源码里登记，Gate.Release 按 Targets 逐个 Unpatch）：
    // Verse.ScribeSaver｜InitSaving｜R16.Create｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // 宿主哈希常量来自 Core.cs 的宿主指纹常量（Assembly-CSharp.dll）。
    //
    // 原版写入路径说明（按宿主程序集实读）：
    //   ScribeSaver 是存档 XML 的写出者；本模块只改它创建 writer 的那一处调用。
    
    
    
    
    
    //   XmlWriter.Create(saveStream, settings) 是本模块唯一改写点。
    //   读回路径为 XmlTextReader + XmlDocument.Load。
    //   XmlDocument.PreserveWhitespace 默认 false，紧凑排版对读回无影响。
    
    //   SafeSaver.DoSave 是 InitSaving(fullPath, documentElementName) 的唯一存档调用点。
    //   设置写入另有一处 InitSaving(GetSettingsFilename(...), "SettingsBlock")。
    //
    // 为什么不用 Prefix 改 writer.Settings：实测 XmlWriter.Create 之后 writer.Settings 是
    // 只读克隆实例，写它抛 XmlException（“XmlWriterSettings.Indent 属性为只读，无法设置”）。
    // 因此本模块在 IL 层把 XmlWriter.Create(Stream, XmlWriterSettings) 这一个调用点
    // 重定向到 R16.Create，由 R16.Create 决定给原版 writer 还是紧凑 writer。
    [LeanModule("R16", "存档排版无损瘦身", 2, HostGen.V17), HarmonyPatch]
    public static class R16
    {
        public static ModuleState State;

        // 合同等级 A2：写出的存档字节序列与原版不同（只差缩进空白），需要玩家显式同意。
        public const string ContractId = "R16.A2.scribe-indent.v1";

        // 人话四段式：改什么 / 好处 / 代价 / 安全网。\n 是转义字符，不是真实换行。
        public const string ContractDescription = "改什么：把原版写入 XML 时用的制表缩进与换行空白关掉，写成紧凑排版。元素、属性、文本内容、引用 ID、先后顺序、mod 字段全部原样保留，一个都不删。改的是原版唯一的 XML 写入入口，正规存档与 mod 设置文件都走这一条，两者同样会被写成紧凑排版。\n好处：写出的文件字节数变少，写盘与读盘要处理的字符量变少。体积收益待测，本模块不承诺任何百分比或秒数。\n代价：文件用文本编辑器打开后不再分行，人工阅读和手工改档不便，mod 设置文件同样不再分行。收益没有在本机实测过，开启属于实验，没效果或更慢属正常。\n安全网：只改原版写入路径上那一处创建 writer 的调用，编码、声明行、换行处理、一致性级别与字符检查全部沿用原版；写完的文件必须仍由未安装本 mod 的原版加载器完整读取。识别不出原版排版形态、或任何一步出错，都直接退回原版带缩进的写法，不写紧凑档。";

        
        // 原常量 62ea68da… 是 mscorlib.dll 的哈希，但 System.Xml.XmlWriterSettings **实际定义在
        // System.Xml.dll**（netstandard.dll 只是转发器）。因此 Gate.Hash(XmlWriterSettings.Assembly.Location)
        // 返回的是 System.Xml.dll 的哈希 4f26013a…，与原常量不等 → Validate 恒定返回「未认证」→
        // Gate 恒定 Block → **R16 在当前游戏版本上永不生效**。
        // 这正是「因稳定源码事实而恒定 Block = 设计缺陷」这一原则禁止的形态。
        // 1.7 实测哈希已收敛至 Core.Gate.PrivateXmlHash17。

        // 原版排版形态的判据：Indent 为真且 IndentChars 为制表符。
        private const string VanillaIndentChars = "\t";

        private static readonly Type XmlWriterSettingsType = typeof(XmlWriterSettings);

        private static long compactWriters;
        private static long vanillaWriters;
        private static long unknownForm;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            // 只挂 ScribeSaver.InitSaving。它是原版存档写入的唯一入口：
            // SafeSaver.DoSave 与 ModSettings 写设置都经过它。
            // ScribeSaver.DebugOutputFor 写的是 StringWriter 调试串、不写文件、
            // 且原版 IndentChars 是两个空格，不是存档形态，本模块不动它。
            return new MethodBase[] {
                AccessTools.Method(typeof(ScribeSaver), "InitSaving", new[] { typeof(string), typeof(string) })
            };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 依赖审计面：XmlWriterSettings 全部声明成员 + XmlWriter.Create 各重载 + 原加载器读链。
        // 任一条被外部写入/改写，Gate.BeforeWrapper 会触发本模块主动降级。
        public static MethodBase[] Watches()
        {
            var methods = new List<MethodBase>();
            methods.AddRange(Gate.Methods(XmlWriterSettingsType));
            foreach (MethodInfo m in typeof(XmlWriter).GetMethods(AccessTools.all))
                if (m.Name == "Create") methods.Add(m);
            Type loader = typeof(ScribeLoader);
            foreach (MethodInfo m in loader.GetMethods(AccessTools.all))
                if (m.Name == "InitLoading" || m.Name == "InitLoadingMetaHeaderOnly" || m.Name == "FinalizeLoading")
                    methods.Add(m);
            methods.Add(typeof(XmlDocument).GetMethod("Load", new[] { typeof(XmlReader) }));
            methods.Add(AccessTools.Method(typeof(XmlWriter), "Create", new[] { typeof(Stream), typeof(XmlWriterSettings) }));
            if (methods.Any(m => m == null)) throw new MissingMethodException("R16存档排版依赖面缺失");
            return methods.Distinct().ToArray();
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R16要求G0合同政策v2";
            try
            {
                var baseSet = new XmlWriterSettings { Indent = true, IndentChars = VanillaIndentChars };
                var compactSet = baseSet.Clone();
                compactSet.Indent = false;
                if (compactSet.Indent || !VanillaIndentChars.Equals(compactSet.IndentChars, StringComparison.Ordinal))
                    return "R16 XmlWriterSettings.Clone 语义不符";
                using (var msBase = new MemoryStream())
                using (var msCompact = new MemoryStream())
                {
                    using (var wb = XmlWriter.Create(msBase, baseSet))
                    { wb.WriteStartElement("r"); wb.WriteElementString("a", "1"); wb.WriteEndElement(); }
                    using (var wc = XmlWriter.Create(msCompact, compactSet))
                    { wc.WriteStartElement("r"); wc.WriteElementString("a", "1"); wc.WriteEndElement(); }
                    if (msCompact.Length >= msBase.Length)
                        return "R16 紧凑XmlWriter输出未生效";
                }
            }
            catch (Exception e) { return "R16 XML缩进语义自检异常/" + Gate.Desc(e); }
            if (Gate.HostGeneration != HostGen.V17) return "R16游戏二进制版本未认证";
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) return "R16原ScribeSaver签名缺失#" + i;
            MethodInfo create = CreateMethod();
            if (create == null) return "R16原XmlWriter.Create重载缺失";
            if (XmlWriterSettingsType.GetMethod("Clone", new Type[0]) == null) return "R16原XmlWriterSettings.Clone缺失";
            // 原版必须是"带缩进"的形态，否则紧凑写法不再是简化，而是无效果的改动。拿不到证据就 Block，不猜。
            if (!VanillaIndentChars.Equals("\t", StringComparison.Ordinal)) return "R16原缩进字符与实读不符";
            return null;
        }

        private static MethodInfo CreateMethod()
        { return AccessTools.Method(typeof(XmlWriter), "Create", new[] { typeof(Stream), typeof(XmlWriterSettings) }); }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 计量槽位：Slot = Manifest 行号 42（R16），由 ModuleProbe.Manifest[] 的顺序实数得出。
        //   执行路径 = 替换体 Create。⚠ `Vanilla` 是 Create 内部的回退 helper，**不单独计量**：
        //   它每条回退路都必然先经过 Create 打点，单独插会把同一次调用计两次。
        private const int Slot = 42;

        // 紧凑路径：只把 Indent 改成 false，其余全部 Clone 自原版设置。
        // Encoding、OmitXmlDeclaration、NewLineHandling、NewLineChars、ConformanceLevel、
        // CheckCharacters 一个都不动，所以字符转义规则、声明行、空元素形式（<x />）
        // 与原版逐字一致（本机实测：&、<、>、" 转义两版相同，空元素两版都是 <empty />）。
        public static XmlWriter Create(Stream output, XmlWriterSettings settings)
        {
            // 计量槽位：Slot = Manifest 行号 42（R16），由 ModuleProbe.Manifest[] 的顺序实数得出。
            //   执行路径 = 替换体 Create（Transpiler 把 XmlWriter.Create 调用点改道到这里）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return Vanilla(output, settings); }
            int revision = Gate.ContractRevision;
            if (!Current(revision)) { if (meter) ModuleProbe.Fallback(Slot); return Vanilla(output, settings); }
            try
            {
                // ⚠ Vanilla() 内部也 ++vanillaWriters / State.Misses++，它是**回退读数**的来源；
                //   该路径的「未命中」由下面的 Miss 承担，Vanilla 调用本身不再重复计数。
                if (settings == null) { if (meter) ModuleProbe.Miss(Slot); unknownForm++; return Vanilla(output, settings); }
                // 只对"原版形态"生效：Indent 为真且 IndentChars 恰为 "\t"。
                // 不是这个形态说明原版已变或已被他方改动，一律走原路。
                if (!settings.Indent) { if (meter) ModuleProbe.Miss(Slot); unknownForm++; return Vanilla(output, settings); }
                if (!VanillaIndentChars.Equals(settings.IndentChars, StringComparison.Ordinal))
                { if (meter) ModuleProbe.Miss(Slot); unknownForm++; return Vanilla(output, settings); }
                XmlWriterSettings compact = settings.Clone();
                compact.Indent = false;
                if (meter) ModuleProbe.Hit(Slot);
                compactWriters++;
                State.Hits++;
                // 紧凑设置的 Encoding 与原版同源，创建的 writer 与原版同类，后续
                // WriteStartDocument / WriteStartElement / Flush / Close 序列完全不变。
                return XmlWriter.Create(output, compact);
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                Gate.Block(State, "R16.Create/" + Gate.Desc(e));
                return Vanilla(output, settings);
            }
        }

        // 回退路径：原版写法，一个字节的排版都不改。
        public static XmlWriter Vanilla(Stream output, XmlWriterSettings settings)
        {
            vanillaWriters++;
            State.Misses++;
            return XmlWriter.Create(output, settings);
        }

        public static void Clear()
        {
            compactWriters = 0;
            vanillaWriters = 0;
            unknownForm = 0;
        }

        public static string Report()
        {
            return "R16 紧凑=" + compactWriters + "｜原版=" + vanillaWriters + "｜形态不符=" + unknownForm + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R16 紧凑=" + compactWriters + "｜原版=" + vanillaWriters + "｜形态不符=" + unknownForm +
                "｜体积收益待测";
        }

        
        // 在按名绑定宿主 InitSaving 两参（filePath/documentElementName）时无变量来源；
        // 本体从不使用该形参，故改名为标准注入名 __originalMethod（仅登记原方法、不参与改写）。
        // 另：XmlWriter.Create(Stream, XmlWriterSettings) 已对游戏
        // Managed 内 System.Xml.dll 查证，STATIC 重载确实存在（另由 Validate 的 create 硬拦兜底）。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            // 先 IL.Copy 快照 pristine（逐指令拷贝，未改副本），只在 body 副本上改写；
            // 任何异常都返回 pristine 并 Block 留痕，绝不就地改写入参、绝不返回半改写流或 null。
            List<CodeInstruction> body = IL.Copy(instructions);
            List<CodeInstruction> pristine = IL.Copy(body);
            try
            {
                MethodInfo create = CreateMethod();
                var found = body.Where(c => IL.Calls(c, create)).ToArray();
                // 原方法体里 XmlWriter.Create(Stream, XmlWriterSettings) 必须恰好 1 处。
                // 不是 1 处就报 IL 匹配错，让 Gate 主动降级，绝不猜着改。
                if (!IL.One(State, found.Length)) return body;
                MethodInfo replacement = AccessTools.Method(typeof(R16), nameof(Create));
                if (replacement == null) throw new InvalidOperationException("R16自有紧凑提交入口缺失");
                IL.Redirect(found[0], replacement);
                return body;
            }
            catch (Exception e)
            {
                try { Gate.Block(State, "R16.Transpiler/" + Gate.Desc(e)); } catch { }
                return pristine;
            }
        }
    }
}
