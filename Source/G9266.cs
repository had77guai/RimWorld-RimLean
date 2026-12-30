using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9266 · 腐烂检视文本缓存
    //
    
    
    
    
    //
    
    
    
    //   (float)PropsRot.TicksToRotStart - RotProgress > 0 时：
    
    
    
    
    //   否则 Append(".") ; return ToString()
    //   调用直方图：get_Active×1 get_Stage×1 Translate×6 Append×5 AppendTagged×2
    //     get_PropsRot×1 get_TicksToRotStart×1 get_RotProgress×1 get_AmbientTemperature×1
    //     RoundToInt×1 RotRateAtTemperature×1 get_TicksUntilRotAtCurrentTemp×1
    
    
    //   本模块不锚分支数，只锚上表语义计数，依据为逐指令实读。
    //
    
    //   Prefix 先以 (Active, Stage, 剩余>0?, 速率分档, 周期显示串, 语言, DevMode) 为键查缓存，
    //   命中直接返回缓存串（省掉 StringBuilder 新建、两次以上 Translate、插值临时串与
    //   AppendTagged 处理）；未命中（含 Active=false 的 null 分支）一律放行原方法，
    //   Postfix 再以同一键把原方法刚算出的串回填。缓存用 ConditionalWeakTable 按实例存放，
    //   实例被回收即自动消失，容量天然有界，不入存档。
    //   速率分档与原方法同一组阈值（<0.001 冻结 / <0.999 冷藏 / 其余未冷藏），
    //   周期串取 TicksUntilRotAtCurrentTemp.ToStringTicksToPeriod() 的实际显示串本身作键：
    //   原方法输出只依赖该显示串，不依赖未格式化的 ticks 原值，故按显示串缓存严格等价且命中更高。
    
    
    //
    // 等价性：键里的每个取值都是原方法本来就要读的纯 getter（Stage/RotProgress/PropsRot/
    //   AmbientTemperature/TicksUntilRotAtCurrentTemp/周期格式化均无副作用），且与原方法在
    //   同一次调用内读到同一值（主线程、原方法不改实例状态）；输出只依赖这些键维度与语言/
    //   DevMode，逐字相同。未命中路径完全走原方法；任何异常一律回落原方法（Prefix 返回 true、
    //   Postfix 静默跳过），结果与原生一致。Stage 越界值（枚举外整数）的原样行为由整键
    //   miss→原方法→回填自然覆盖，不做特判。
    // =====================================================================
    [LeanModule("G9266", "腐烂检视文本缓存", 2, HostGen.V17)]
    public static class G9266
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(773），四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 770;

        public const string ContractId = "G9266.CompRottable.CompInspectStringExtra.Cache.v1";

        public const string ContractDescription =
            "改什么：物品的腐烂检视文本每次被查看都重新拼一遍（新建缓冲、三次状态翻译、按温度算速率再拼后缀）。本模块按实例缓存拼好的文本，条件未变时直接复用。"
            + "好处：同一物品在条件不变期间的反复查看不再新建缓冲、不再重复翻译与拼串，减少这类即时文本的托管堆分配。"
            + "证据：1.7 Assembly-CSharp.dll 逐指令实读，该方法 450 字节 / 143 条指令 / 47 次调用 / 一次新建缓冲，翻译调用共 6 次（实测）。"
            + "等价性：缓存键取的是原方法本来就要读的只读属性（腐烂阶段、是否还未开始腐烂、温度速率分档、剩余时间显示串、当前语言、开发者模式），键全等时原输出必然逐字相同；未命中完全走原方法计算再回填，任何异常都回落原方法。"
            + "降级：模块未启用、条件不命中或取键过程任何异常，一律放行原方法，行为与原生完全一致；缓存按实例弱持有，实例回收即消失，不写入存档。";

        
        private const int AnchorIlBytes = 450;
        private const int AnchorInsns = 143;
        private const int AnchorNewobj = 1;
        private const int AnchorTranslateCalls = 6;
        private const int AnchorRotRateCalls = 1;
        private const int AnchorTicksUntilCalls = 1;
        private const int AnchorPeriodCalls = 2;
        private const int AnchorAppendTaggedCalls = 2;

        // 速率分档（与原方法同一组浮点阈值逐字对应）与无剩余时间哨兵。
        private const int BandFrozen = 0;
        private const int BandRefrigerated = 1;
        private const int BandUnrefrigerated = 2;
        private const int BandNoRemaining = -1;

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static string resolveFault;

        private sealed class CachedText
        {
            public int Stage;
            public int Band;
            public string Period;
            public string Lang;
            public bool Dev;
            public string Text;
        }

        // 按实例弱持有已拼文本：实例被回收即自动消失，主线程使用（检视文本恒在主线程求值）。
        private static readonly ConditionalWeakTable<CompRottable, CachedText> Cache =
            new ConditionalWeakTable<CompRottable, CachedText>();

        // 严格支持存档中途启用（Lazy 初始化）：缓存表与计数均为普通静态字段，
        // 不在静态初始化期读任何世界/地图/语言运行态。
        private static long hits;
        private static long stores;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            // 同名方法可能有重载：逐个核静态属性与参数表，不按方法名假定单一形态。
            MethodInfo[] ms = typeof(CompRottable).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic
                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int sameName = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "CompInspectStringExtra") continue;
                sameName++;
                if (ms[i].IsStatic) continue;
                if (ms[i].GetParameters().Length != 0) continue;
                if (ms[i].ReturnType != typeof(string)) continue;
                hit = ms[i];
            }
            if (sameName != 1) resolveFault = "CompInspectStringExtra 重载数=" + sameName + "，要求恰好 1";
            else if (hit == null) resolveFault = "CompInspectStringExtra 不是「实例 / 无参 / 返回 string」的形态";
            else targetMethod = hit;
        }

        public static void Bind(ModuleState s) { State = s; }

        // 框架安装入口：本模块没有类级补丁标注，必须自己给出 Install，
        // 否则框架会走类处理器安装并因无补丁类标注而抛异常。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new InvalidOperationException("G9266 安装前提缺失：Harmony 为空");
            if (targetMethod == null) throw new InvalidOperationException("G9266 安装前提缺失：目标方法为空（" + (resolveFault ?? "") + "）");
            MethodInfo pre = typeof(G9266).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9266).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) throw new InvalidOperationException("G9266 安装前提缺失：Prefix 方法为空");
            if (post == null) throw new InvalidOperationException("G9266 安装前提缺失：Postfix 方法为空");
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 缓存键 = 原方法输出的全部输入维度（见文件头等价性）。全程只读纯 getter，
        // 任一为 null / 抛异常由调用方接住并回落原方法。
        private static bool TryBuildKey(CompRottable c, out int stage, out int band, out string period,
            out string lang, out bool dev)
        {
            stage = (int)c.Stage;
            // 与原方法同一表达式逐字复刻（含 float 提升与严格大于），不换算术顺序。
            bool remaining = (float)c.PropsRot.TicksToRotStart - c.RotProgress > 0f;
            if (remaining)
            {
                // 与原方法同一调用逐字复刻：先四舍五入到整数温度再算速率。
                float rate = GenTemperature.RotRateAtTemperature(Mathf.RoundToInt(c.parent.AmbientTemperature));
                if (rate < 0.001f) band = BandFrozen;
                else if (rate < 0.999f) band = BandRefrigerated;
                else band = BandUnrefrigerated;
                period = c.TicksUntilRotAtCurrentTemp.ToStringTicksToPeriod();
            }
            else
            {
                band = BandNoRemaining;
                period = null;
            }
            LoadedLanguage active = LanguageDatabase.activeLanguage;
            lang = active != null ? active.folderName : null;
            dev = Prefs.DevMode;
            return true;
        }

        private static bool Matches(CachedText e, int stage, int band, string period, string lang, bool dev)
        {
            return e.Stage == stage && e.Band == band && e.Dev == dev
                && string.Equals(e.Period, period, StringComparison.Ordinal)
                && string.Equals(e.Lang, lang, StringComparison.Ordinal);
        }

        private static bool Prefix(CompRottable __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                
                if (!__instance.Active)
                {
                    __result = null;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                int stage, band;
                string period, lang;
                bool dev;
                if (!TryBuildKey(__instance, out stage, out band, out period, out lang, out dev))
                    return true;
                CachedText entry;
                if (Cache.TryGetValue(__instance, out entry) && entry.Text != null
                    && Matches(entry, stage, band, period, lang, dev))
                {
                    __result = entry.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9266", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        private static void Postfix(CompRottable __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__result == null) return;
                if (!__instance.Active) return;
                int stage, band;
                string period, lang;
                bool dev;
                if (!TryBuildKey(__instance, out stage, out band, out period, out lang, out dev))
                    return;
                CachedText entry = Cache.GetValue(__instance, key => new CachedText());
                entry.Stage = stage;
                entry.Band = band;
                entry.Period = period;
                entry.Lang = lang;
                entry.Dev = dev;
                entry.Text = __result;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9266", e);
                guardedFallbacks++;
            }
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9266 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            Resolve();
            if (targetMethod == null)
                return "G9266 目标方法缺失：" + (resolveFault == null ? "CompInspectStringExtra 解析失败" : resolveFault);
            if (targetMethod.IsStatic)
                return "G9266 锚点失败：CompInspectStringExtra 应为实例方法（实测 IsStatic=false）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9266 锚点失败：CompInspectStringExtra 参数个数应为 0";
            if (targetMethod.ReturnType != typeof(string))
                return "G9266 锚点失败：CompInspectStringExtra 返回类型应为 string";
            if (targetMethod.DeclaringType != typeof(CompRottable))
                return "G9266 锚点失败：CompInspectStringExtra 声明类型应为 CompRottable";

            // 结构自校准：两条独立计数路径（字节长 vs 解码后指令数）必须同时等于实测值，
            // 且语义调用计数必须与实测直方图一致；任一漂移即安全停用该模块（fail-closed）。
            int size = S062IlScan.CodeSize(targetMethod);
            if (size != AnchorIlBytes)
                return "G9266 IL 锚点已漂移（codeSize=" + size + "，预期 " + AnchorIlBytes + "），已自动安全停用该模块";
            int insns = S062IlScan.CountInstructions(targetMethod);
            if (insns != AnchorInsns)
                return "G9266 指令数=" + insns + "，要求 " + AnchorInsns;
            int newobjs = S062IlScan.CountOp(targetMethod, "newobj");
            if (newobjs != AnchorNewobj)
                return "G9266 newobj 数=" + newobjs + "，要求 " + AnchorNewobj + "（新建缓冲面已变）";
            int translates = S062IlScan.CountCall(targetMethod, "Translate", null);
            if (translates != AnchorTranslateCalls)
                return "G9266 Translate 调用数=" + translates + "，要求恰好 " + AnchorTranslateCalls + "（状态三文案+后缀三文案的结构已变）";
            int rotRates = S062IlScan.CountCall(targetMethod, "RotRateAtTemperature", "GenTemperature");
            if (rotRates != AnchorRotRateCalls)
                return "G9266 RotRateAtTemperature 调用数（声明类型 GenTemperature）=" + rotRates + "，要求恰好 " + AnchorRotRateCalls;
            int ticksUntil = S062IlScan.CountCall(targetMethod, "get_TicksUntilRotAtCurrentTemp", "CompRottable");
            if (ticksUntil != AnchorTicksUntilCalls)
                return "G9266 TicksUntilRotAtCurrentTemp 读取数=" + ticksUntil + "，要求恰好 " + AnchorTicksUntilCalls;
            int periods = S062IlScan.CountCall(targetMethod, "ToStringTicksToPeriod", "GenDate");
            if (periods != AnchorPeriodCalls)
                return "G9266 ToStringTicksToPeriod 调用数（声明类型 GenDate）=" + periods + "，要求恰好 " + AnchorPeriodCalls;
            int tagged = S062IlScan.CountCall(targetMethod, "AppendTagged", null);
            if (tagged != AnchorAppendTaggedCalls)
                return "G9266 AppendTagged 调用数=" + tagged + "，要求恰好 " + AnchorAppendTaggedCalls;
            int actives = S062IlScan.CountCall(targetMethod, "get_Active", "CompRottable");
            if (actives != 1)
                return "G9266 get_Active 读取数=" + actives + "，要求恰好 1（null 短路门已变）";
            int stages = S062IlScan.CountCall(targetMethod, "get_Stage", "CompRottable");
            if (stages != 1)
                return "G9266 get_Stage 读取数=" + stages + "，要求恰好 1（阶段分发表已变）";
            // 负对照：编造的成员必须 0 命中，否则计数判据区分不了真假成员。
            if (S062IlScan.CountCall(targetMethod, "Translate_fabricated_G9266", null) != 0)
                return "G9266 负对照失败：编造的被调者竟然命中";

            MethodInfo pre = typeof(G9266).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9266 Prefix 方法签名异常";
            MethodInfo post = typeof(G9266).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9266 Postfix 方法签名异常";
            // 文件内独立 IL 解码锚（不经 S062IlScan）：现场从方法体解码计数
            // GenTemperature.RotRateAtTemperature 调用，与帮助类计数互比对；
            // 任一失配返回失败串，整模块不挂载（fail-closed）。
            string ilBad = CheckKeyCallIlAnchor();
            if (ilBad != null) return ilBad;
            return null;
        }

        // 独立 IL 解码锚：用运行时 OpCodes 表逐指令走步（双字节前缀重查表、InlineSwitch
        // 按跳转数动态步长、ceq 双字节自证），统计对 GenTemperature.RotRateAtTemperature 的调用数；消费字节须恰等于
        // IL 总长，且与 S062IlScan 同名计数互比对、与期望值 1 一致；任一失配返回失败串
        // （fail-closed）。调用身份按 ResolveMethod 解析后的名字+声明类型比对，不拿裸
        // MetadataToken 当主键（跨表编号空间不同，同名成员可能落在不同表段）。
        private static string CheckKeyCallIlAnchor()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9266", e); return "G9266 目标方法 IL 不可读（GetMethodBody 异常）"; }
            if (body == null) return "G9266 目标方法 IL 不可读（无方法体）";
            byte[] il;
            try { il = body.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9266", e); return "G9266 目标方法 IL 不可读（GetILAsByteArray 异常）"; }
            if (il == null || il.Length == 0) return "G9266 目标方法 IL 为空";

            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                map[oc.Value] = oc;
            }
            OpCode probe;
            if (!map.TryGetValue(OpCodes.Nop.Value, out probe) || probe.OperandType != OperandType.InlineNone)
                return "G9266 运行时操作码表不可用（Nop 自证失败）";
            if (!map.TryGetValue(OpCodes.Call.Value, out probe) || probe.OperandType != OperandType.InlineMethod
                || !map.TryGetValue(OpCodes.Ceq.Value, out probe) || probe.Size != 2)
                return "G9266 运行时操作码表不可用（Call/Ceq 自证失败）";

            int keyCalls = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length) return "G9266 目标方法 IL 尾部截断（双字节前缀无第二字节）";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op)) return "G9266 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
                int operandStart = pos + (twoByte ? 2 : 1);
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        size = 0;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        size = 1;
                        break;
                    case OperandType.InlineVar:
                        size = 2;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (operandStart + 4 > il.Length) return "G9266 目标方法 IL 跳转表越界";
                        int caseCount = BitConverter.ToInt32(il, operandStart);
                        if (caseCount < 0) return "G9266 目标方法 IL 跳转表计数为负";
                        size = 4 + 4 * caseCount;
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (operandStart + size > il.Length) return "G9266 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9266", e); callee = null; }
                    if (callee != null && callee.Name == "RotRateAtTemperature" && callee.DeclaringType == typeof(GenTemperature))
                        keyCalls++;
                }
                pos = operandStart + size;
            }
            if (pos != il.Length)
                return "G9266 目标方法 IL 解码未守恒（消费 " + pos + " / 总长 " + il.Length + "）";
            if (keyCalls != 1)
                return "G9266 目标方法 GenTemperature.RotRateAtTemperature 调用数=" + keyCalls + "，要求 1（IL 实测）";
            int helperCalls = S062IlScan.CountCall(targetMethod, "RotRateAtTemperature", "GenTemperature");
            if (helperCalls != keyCalls)
                return "G9266 目标方法 IL 双解码计数不一致（文件内=" + keyCalls + "，IlScan=" + helperCalls + "）";
            return null;
        }

        public static string Report()
        {
            return "G9266 hits=" + hits + " stores=" + stores + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
