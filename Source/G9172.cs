// ============================================================================
// G9172 · RimWorld.InspectPaneFiller::DoPaneContentsForStorageGroup(StorageGroup, Rect)
//         存储组检视页：译文查表与首字母大写结果按有界缓存复用


//   关联契约族：VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ · 调用频率：每帧高频
//


//   形参：(RimWorld.StorageGroup, UnityEngine.Rect)    返回 void

//   方法体要点（逐条核对 IL）：Widgets::BeginGroup(rect) → 三段 DefaultInterpolatedStringHandler
//     （AppendLiteral("\n") + Translator::Translate("StorageGroupLabel") + AppendFormatted<TaggedString>


//     StorageGroup::get_MemberCount 分支：>1 → Translate("NumBuildings", NamedArgument(count))，
//     否则 → Translate("OneBuilding")，两支各再拼一段 handler + String::Concat →
//     InspectPaneFiller::DrawInspectString(text, GenUI::AtZero(rect)) → Widgets::EndGroup()


//     StorageGroup::get_RenamableLabel cs=17；StorageGroup::get_MemberCount cs=12。
//


//   (labelHash,memberCount,langHash) 单帧版本戳缓存」。本模块按当前版本证据改为**局部调用替换型
//   Transpiler**，理由有三：
//     ① 原方法的三段插值走的是 DefaultInterpolatedStringHandler（AppendFormatted<TaggedString>

//        Prefix 手抄整个方法体等于重写宿主，错一处即静默改坏检视面板。
//     ② 把整个 text 做成缓存，其键必须由 RenamableLabel 与 MemberCount 算出，而取这两个值本身
//        就要调用宿主 getter（属待消除成本的一部分），且 text 还依赖两组分支与语言状态，
//        键的覆盖面一旦漏项就是陈旧串（玩家可见错误）。
//     ③ 局部调用替换只换被调者、不增删不重排指令，控制流与控件序列 100% 未动（见下）。

//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   把两类纯函数调用原地换成有界缓存版本：

//         键=key 原文；失效源=LanguageDatabase.activeLanguage 引用变化、Prefs.DevMode 翻转、
//         CultureInfo.CurrentCulture 引用变化（Translate 的伪翻译分支读 DevMode，
//         CapitalizeFirst 的 ToUpper 走当前文化）。


//   如实声明未覆盖：DefaultInterpolatedStringHandler 的 ctor/Append/ToStringAndClear、

//   StorageGroup 的两个 getter 均原样保留。
//
// ── 严格等价性 ──────────────────────────────────────────────────────────────
//   · 控制流：一条指令都没增删重排；被替换的 call 原地改成 call 到同签名函数。
//   · 返回值：Translate 的返回 TaggedString 仅由 (key, 语言, DevMode) 决定；

//   · 副作用：替换函数除自身静态缓存外不写任何宿主状态；零随机、零存档写入、仅主线程。
//   · 若某次替换的处数与扫描到的总处数不等，整份原指令原样交回，绝不半改。
//   · 任何异常：Transpiler 内 catch 交还原指令；替换函数内 catch 回落原生调用。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标方法唯一且为静态方法 / 形参类型逐字 / 返回 void /

//   CapitalizeFirst 前一条必是 get_RenamableLabel、最高局部索引小于局部变量数、
//   指令流 == codeSize）+ 负对照（DrawInspectString/BeginGroup/EndGroup 各恰好 1 次）。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9172", "存储组检视页译文与首字母大写复用", 1, HostGen.V17)]
    public static class G9172
    {
        public static ModuleState State;

        private const int Slot = 746;

        public const string ContractId = "G9172.InspectPaneFiller.storage-group.v1";

        public const string ContractDescription =
            "承载目标方法：Assembly-CSharp::RimWorld.InspectPaneFiller::DoPaneContentsForStorageGroup(RimWorld.StorageGroup,UnityEngine.Rect)。\n"
            + "消除的成本路径：每帧重绘里 2 次 Translator::Translate(string) 查表与 1 次 GenText::CapitalizeLabel 串构造（CapitalizeFirst 当前版本 145B/59 指令/2 次 ReadOnlySpan 分配）。\n"
            + "做法：局部调用替换型 Transpiler，把这两类纯函数 call 原地换成同签名的有界缓存版本；"
            + "语言对象、DevMode 或当前文化变化即整表清空，键含全部实参。\n"
            + "严格等价依据：指令不增删重排、标签不搬动，替换函数与原函数同参数同返回类型；零随机、零存档写入、仅主线程。\n"
            + "如实声明：插值 handler、String::Concat、NamedArgument 装箱与 Translate(string,NamedArgument) 其余成本面原样保留，属部分覆盖。\n"
            + "安全阀：任一替换处数不符即整份交还原指令；异常一律回落原生；缓存各上限 512。\n"
            + "触发生效条件：存储组检视面板打开期间每帧调用。";

        private const int CacheLimit = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo capitalizeMethod;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> translateCache;
        private static Dictionary<string, string> capitalizeCache;
        private static object cacheLanguage;
        private static object cacheCulture;
        private static bool cacheDevMode;

        private static long calls;
        private static long hits;
        private static long fallbacks;
        private static long lastReplacedTranslate;
        private static long lastReplacedCapitalize;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(InspectPaneFiller), "DoPaneContentsForStorageGroup",
                    new Type[] { typeof(StorageGroup), typeof(Rect) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                capitalizeMethod = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9172", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 安装序：有 Install(Harmony) 就只调它 ⇒ 本模块不带 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tp = typeof(G9172).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        // ── 替换体 1：译文查表 ────────────────────────────────────────────────
        public static TaggedString TranslateCached(string key)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
                EnsureFresh();
                TaggedString v;
                if (translateCache.TryGetValue(key, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                if (meter) ModuleProbe.Miss(Slot);
                v = Translator.Translate(key);
                if (translateCache.Count >= CacheLimit) translateCache.Clear();
                translateCache[key] = v;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9172", e);
                fallbacks++;
                return Translator.Translate(key);
            }
        }

        
        public static string CapitalizeFirstCached(string s)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (string.IsNullOrEmpty(s)) { if (meter) ModuleProbe.Miss(Slot); return GenText.CapitalizeFirst(s); }
                EnsureFresh();
                string v;
                if (capitalizeCache.TryGetValue(s, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                if (meter) ModuleProbe.Miss(Slot);
                v = GenText.CapitalizeFirst(s);
                if (capitalizeCache.Count >= CacheLimit) capitalizeCache.Clear();
                capitalizeCache[s] = v;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9172", e);
                fallbacks++;
                return GenText.CapitalizeFirst(s);
            }
        }

        private static void EnsureFresh()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            object culture = CultureInfo.CurrentCulture;
            if (translateCache == null)
            {
                translateCache = new Dictionary<string, TaggedString>();
                capitalizeCache = new Dictionary<string, string>();
                cacheLanguage = lang;
                cacheDevMode = dev;
                cacheCulture = culture;
                return;
            }
            if (ReferenceEquals(lang, cacheLanguage) && dev == cacheDevMode && ReferenceEquals(culture, cacheCulture)) return;
            translateCache.Clear();
            capitalizeCache.Clear();
            cacheLanguage = lang;
            cacheDevMode = dev;
            cacheCulture = culture;
        }

        public static void Clear()
        {
            translateCache = null;
            capitalizeCache = null;
            cacheLanguage = null;
            cacheCulture = null;
            cacheDevMode = false;
            calls = 0;
            hits = 0;
            fallbacks = 0;
            lastReplacedTranslate = 0;
            lastReplacedCapitalize = 0;
        }

        public static string Report()
        {
            return "G9172 进入=" + calls + "｜缓存命中=" + hits + "｜回落原生=" + fallbacks
                 + "｜上轮替换 译文=" + lastReplacedTranslate + " 大写=" + lastReplacedCapitalize;
        }

        private static bool SameMethod(MethodBase a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal)) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 已修复：先 IL.Copy 快照（original，未改副本），改写只作用于另一份
            // IL.Copy 工作副本（src）；计数不符与 catch 一律返回未改写的 original，
            // 禁止就地改写入参 instruction 对象（旧实现为浅拷贝，失败回退拿到半改写流）。
            List<CodeInstruction> original = IL.Copy(instructions);
            List<CodeInstruction> src = IL.Copy(original);
            try
            {
                Resolve();
                if (targetMethod == null || translateMethod == null || capitalizeMethod == null) return original;
                // 替换函数必须 public：转译后的 call 落在宿主程序集里，跨程序集调 private 成员会被 JIT 拒。
                MethodInfo tr = typeof(G9172).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
                MethodInfo cp = typeof(G9172).GetMethod("CapitalizeFirstCached", BindingFlags.Static | BindingFlags.Public);
                if (tr == null || cp == null) return original;

                int totalTr = 0;
                int totalCp = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodBase callee = src[i].operand as MethodBase;
                    if (SameMethod(callee, translateMethod)) totalTr++;
                    else if (SameMethod(callee, capitalizeMethod)) totalCp++;
                }
                if (totalTr == 0 && totalCp == 0) return original;

                int doneTr = 0;
                int doneCp = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    if (ci.opcode != OpCodes.Call) continue;
                    MethodBase callee = ci.operand as MethodBase;
                    if (SameMethod(callee, translateMethod)) { ci.opcode = OpCodes.Call; ci.operand = tr; doneTr++; }
                    else if (SameMethod(callee, capitalizeMethod)) { ci.opcode = OpCodes.Call; ci.operand = cp; doneCp++; }
                }
                // 只要有一处该换没换（或数不对），整份交回未改写的 original 快照，绝不半改。
                if (doneTr != totalTr || doneCp != totalCp) return original;
                lastReplacedTranslate = doneTr;
                lastReplacedCapitalize = doneCp;
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9172", e);
                return original;
            }
        }

        
        private static readonly OpCode[] OneByteOps = new OpCode[256];
        private static readonly OpCode[] TwoByteOps = new OpCode[256];
        private static bool opsReady;
        private static string opsError;

        private static bool EnsureOps()
        {
            if (opsReady) return true;
            try
            {
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    if (op.Size == 0) continue;
                    
                    
                    int v = ((int)op.Value) & 0xFFFF;
                    if (v <= 0xFF) OneByteOps[v] = op;
                    else if ((v & 0xFF00) == 0xFE00) TwoByteOps[v & 0xFF] = op;
                    else { opsError = "操作码值超出已知段 0x" + v.ToString("X4"); return false; }
                }
                if (OneByteOps[0x00].Value != OpCodes.Nop.Value
                    || OneByteOps[0x28].Value != OpCodes.Call.Value
                    || TwoByteOps[0x01].Value != OpCodes.Ceq.Value)
                {
                    opsError = "操作码表自校准失败（nop/call/ceq 不对位）";
                    return false;
                }
                opsReady = true;
                return true;
            }
            catch (Exception e)
            {
                opsError = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private static int LocalIndex(OpCode op, byte[] il, int operandPos)
        {
            int v = op.Value;
            if (v >= OpCodes.Ldloc_0.Value && v <= OpCodes.Ldloc_3.Value) return v - OpCodes.Ldloc_0.Value;
            if (v >= OpCodes.Stloc_0.Value && v <= OpCodes.Stloc_3.Value) return v - OpCodes.Stloc_0.Value;
            if (op.OperandType == OperandType.ShortInlineVar
                && (v == OpCodes.Ldloc_S.Value || v == OpCodes.Stloc_S.Value || v == OpCodes.Ldloca_S.Value))
                return il[operandPos];
            if (op.OperandType == OperandType.InlineVar
                && (v == OpCodes.Ldloc.Value || v == OpCodes.Stloc.Value || v == OpCodes.Ldloca.Value))
                return il[operandPos] | (il[operandPos + 1] << 8);
            return -1;
        }

        private sealed class Scan
        {
            public int Insns;
            public int MaxLocal = -1;
            public int Translate;
            public int TranslateAfterLdstr;
            public int Capitalize;
            public int CapitalizeAfterLabel;
            public int Draw;
            public int BeginGroup;
            public int EndGroup;
        }

        private static string ScanIl(MethodBase m, Scan scan)
        {
            if (m == null) return "目标方法为空";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "IL 字节为空";
            Module module = m.Module;
            if (!EnsureOps()) return "操作码表不可用：" + opsError;
            OpCode prev = OpCodes.Nop;
            bool hasPrev = false;
            string prevCallee = null;
            int pos = 0;
            int count = il.Length;
            while (pos < count)
            {
                int start = pos;
                byte first = il[pos];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos + 1 >= count) return "截断的双字节操作码 @IL_" + start.ToString("X4");
                    op = TwoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = OneByteOps[first];
                    pos += 1;
                }
                if (op.Size == 0) return "未知操作码 @IL_" + start.ToString("X4");
                scan.Insns++;
                int operandPos = pos;
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok: size = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > count) return "switch 计数越界 @IL_" + start.ToString("X4");
                        int n = il[pos] | (il[pos + 1] << 8) | (il[pos + 2] << 16) | (il[pos + 3] << 24);
                        if (n < 0 || n > (count - pos - 4) / 4) return "switch 目标越界 @IL_" + start.ToString("X4");
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @IL_" + start.ToString("X4");
                }
                if (pos + size > count) return "操作数越界 @IL_" + start.ToString("X4");
                int li = LocalIndex(op, il, operandPos);
                if (li > scan.MaxLocal) scan.MaxLocal = li;
                bool prevWasLdstr = hasPrev && prev.Value == OpCodes.Ldstr.Value;
                string thisCallee = null;
                if ((op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value) && size == 4)
                {
                    int token = il[operandPos] | (il[operandPos + 1] << 8) | (il[operandPos + 2] << 16) | (il[operandPos + 3] << 24);
                    MethodBase callee;
                    try
                    {
                        callee = module.ResolveMethod(token);
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + e.GetType().Name;
                    }
                    if (callee == null || callee.DeclaringType == null)
                        return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                    thisCallee = callee.DeclaringType.Name + "::" + callee.Name;
                    if (SameMethod(callee, translateMethod))
                    {
                        scan.Translate++;
                        if (prevWasLdstr) scan.TranslateAfterLdstr++;
                    }
                    else if (SameMethod(callee, capitalizeMethod))
                    {
                        scan.Capitalize++;
                        if (prevCallee == "StorageGroup::get_RenamableLabel") scan.CapitalizeAfterLabel++;
                    }
                    else if (thisCallee == "InspectPaneFiller::DrawInspectString") scan.Draw++;
                    else if (thisCallee == "Widgets::BeginGroup") scan.BeginGroup++;
                    else if (thisCallee == "Widgets::EndGroup") scan.EndGroup++;
                }
                pos += size;
                prev = op;
                hasPrev = true;
                prevCallee = thisCallee;
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9172 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9172 目标方法未解析到（数量=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(InspectPaneFiller)) return "G9172 锚点声明类型异常";
            if (!string.Equals(t.Name, "DoPaneContentsForStorageGroup", StringComparison.Ordinal))
                return "G9172 锚点方法名异常：" + t.Name;
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9172 锚点不是方法";
            // 当前版本 mdStatic=True：静态目标方法，两个形参占 __0/__1、this 不占位；不得按实例目标方法绑 __instance。
            if (!mi.IsStatic) return "G9172 锚点应为静态方法（当前版本 mdStatic=True），不得按实例目标方法绑 __instance";
            if (mi.ReturnType != typeof(void)) return "G9172 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 2) return "G9172 锚点形参数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(StorageGroup)) return "G9172 锚点形参0类型异常：" + hp[0].ParameterType;
            if (hp[1].ParameterType != typeof(Rect)) return "G9172 锚点形参1类型异常：" + hp[1].ParameterType;

            if (translateMethod == null) return "G9172 未解析到 Translator::Translate(string)";
            if (capitalizeMethod == null) return "G9172 未解析到 GenText::CapitalizeFirst(string)";

            // 替换函数与宿主被替换者逐参逐返回类型对齐（否则栈不平、运行期必炸）。
            MethodInfo tr = typeof(G9172).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
            MethodInfo cp = typeof(G9172).GetMethod("CapitalizeFirstCached", BindingFlags.Static | BindingFlags.Public);
            if (tr == null) return "G9172 替换函数 TranslateCached 缺失";
            if (cp == null) return "G9172 替换函数 CapitalizeFirstCached 缺失";
            if (tr.ReturnType != ((MethodInfo)translateMethod).ReturnType)
                return "G9172 TranslateCached 返回类型=" + tr.ReturnType + "，宿主=" + ((MethodInfo)translateMethod).ReturnType;
            if (cp.ReturnType != ((MethodInfo)capitalizeMethod).ReturnType)
                return "G9172 CapitalizeFirstCached 返回类型=" + cp.ReturnType + "，宿主=" + ((MethodInfo)capitalizeMethod).ReturnType;
            ParameterInfo[] htp = translateMethod.GetParameters();
            ParameterInfo[] mtp = tr.GetParameters();
            if (htp.Length != mtp.Length) return "G9172 TranslateCached 形参数与宿主不符";
            for (int i = 0; i < htp.Length; i++)
                if (htp[i].ParameterType != mtp[i].ParameterType)
                    return "G9172 TranslateCached 形参" + i + "类型与宿主不符";
            ParameterInfo[] hcp = capitalizeMethod.GetParameters();
            ParameterInfo[] mcp = cp.GetParameters();
            if (hcp.Length != mcp.Length) return "G9172 CapitalizeFirstCached 形参数与宿主不符";
            for (int i = 0; i < hcp.Length; i++)
                if (hcp[i].ParameterType != mcp[i].ParameterType)
                    return "G9172 CapitalizeFirstCached 形参" + i + "类型与宿主不符";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9172 锚点方法体解码失败：" + err;
            if (scan.Translate < 1) return "G9172 锚点：方法体里已无 Translator::Translate(string) 调用（结构已变）";
            if (scan.TranslateAfterLdstr != scan.Translate)
                return "G9172 锚点：Translate 调用 " + scan.Translate + " 处，其中前一条为 ldstr 的仅 "
                     + scan.TranslateAfterLdstr + " 处（键不在栈上，替换不安全）";
            if (scan.Capitalize < 1) return "G9172 锚点：方法体里已无 GenText::CapitalizeFirst(string) 调用（结构已变）";
            if (scan.CapitalizeAfterLabel != scan.Capitalize)
                return "G9172 锚点：CapitalizeFirst 调用 " + scan.Capitalize
                     + " 处，其中前一条为 get_RenamableLabel 的仅 " + scan.CapitalizeAfterLabel + " 处";
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (scan.MaxLocal >= localCount)
                return "G9172 锚点：最高局部索引=" + scan.MaxLocal + "，不小于当前版本局部变量数 " + localCount;
            // 负对照：判据必须能失败，否则判据恒真、形同虚设。
            if (scan.Draw != 1) return "G9172 负对照失守：DrawInspectString 调用应为 1，现=" + scan.Draw;
            if (scan.BeginGroup != 1) return "G9172 负对照失守：BeginGroup 调用应为 1，现=" + scan.BeginGroup;
            if (scan.EndGroup != 1) return "G9172 负对照失守：EndGroup 调用应为 1，现=" + scan.EndGroup;
            return null;
        }
    }
}
