// ============================================================================
// G9169 · RimWorld.ITab_Pawn_Visitor::DoPrisonerTab(bool, Listing_Standard)
//         囚犯检视页：译文查表与逃逸天数日期串按有界缓存复用


//   簇 VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ · 频率 HOT_FRAME
//


//   形参：wildMan（bool）、listing（Verse.Listing_Standard）· 返回 void

//   与本模块相关的被调者（逐个 token 解析）：

//     TranslatorFormattedStringExtensions::Translate      x8 + x1（带实参的重载，不碰）
//     Verse.GenDate::ToStringTicksToPeriod                 x1（6 个形参：
//                                                 numTicks, allowSeconds, shortForm,
//                                                 canUseDecimals, allowYears, canUseDecimalsShortForm）
//     Verse.GenText::ToStringByStyle                      x6（不碰：枚举形参类型未在本模块解析）
//     Verse.TaggedString::op_Addition                     x53（不碰：红线 1，不缓存引用型结果）
//     System.String::Concat                               x3（不碰）
//     ITab::get_SelPawn                                   x37（不碰，理由见下）
//     System.Linq.Enumerable::Where / OrderBy              x2 / x2（不碰：改写 LINQ 链风险过高）

//     但其中多处夹在按钮点击分支之间——点击可能在同一帧内改变选中对象，
//     跨整方法缓存会让原版本会读到的新值变旧值，违反严格等价。故本模块不做 SelPawn 缓存。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   局部调用替换型 Transpiler：只换被调者，不增删、不重排、不搬标签。

//   · 译文表：失效源 = LanguageDatabase.activeLanguage 引用变化 或 Prefs.DevMode 翻转。

//   · 日期串表：键 = 6 个实参逐位打包（int 与 5 个 bool 全部进键）⇒ 同键必然同值；切语言同样清表。
//   两表上限各 256，满了整表清空。
//   如实声明未覆盖：TaggedString 拼接、String::Concat、插值字符串处理器、ToStringByStyle、
//   LINQ 链、SelPawn 重复读取，以及 Label / TipRegion / DrawHighlightIfMouseover 等绘制成本。
//
// ── 严格等价性 ──────────────────────────────────────────────────────────────
//   · 控制流：一条指令都不增删重排；被替换的 call 原地只把操作数改成同栈型的替换函数。
//   · 返回值：Translate 的返回 TaggedString 只由 (key, 语言, DevMode) 决定；
//     日期串是 6 个实参的纯函数。
//   · 副作用：替换函数除自身静态缓存外不写任何宿主状态；零随机、零存档写入、仅主线程。
//   · 只要有一处该换没换（或数不对），整份原指令原样交回，绝不半改。
//   · 任何异常：Transpiler 内 catch 交还原指令；替换函数内 catch 回落原生调用。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主版本 V17 / 目标方法唯一且为实例方法、两形参类型逐字对齐 / 替换函数签名逐字对齐 /
//   当前 IL 自校准（指令流 == codeSize、最高局部索引不越界、两类站点全为 call 形态、
//   反向对照：至少一处调用本类型成员）。任一条不成立 ⇒ 整模块不安装（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9169", "囚犯检视页译文与日期串复用", 1, HostGen.V17)]
    public static class G9169
    {
        public static ModuleState State;

        private const int Slot = 745;

        public const string ContractId = "G9169.ITab_Pawn_Visitor.do-prisoner-tab.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.ITab_Pawn_Visitor::DoPrisonerTab(bool,Verse.Listing_Standard)。\n"
            + "消除的成本路径：囚犯页每帧重绘里 24 次 Translator::Translate 查表与 1 次 GenDate::ToStringTicksToPeriod 日期串构造。\n"
            + "做法：局部调用替换型 Transpiler，把这两类纯函数 call 原地换成同签名的有界缓存版本；"
            + "语言对象或 DevMode 变化即整表清空，日期串键含全部 6 个实参。\n"
            + "严格等价依据：指令不增删重排、标签不搬动，替换函数与原函数同参数同返回类型；"
            + "日期串是 6 个实参的纯函数；零随机、零存档写入、仅主线程。\n"
            + "如实声明：SelPawn 重复读取、LINQ 链、TaggedString 拼接、ToStringByStyle 与全部控件绘制成本原样保留，属部分覆盖。\n"
            + "安全阀：任一替换处数不符即整份交还原指令；异常一律回落原生；两表各上限 256。\n"
            + "触发生效条件：HOT_FRAME，囚犯/野人检视页打开期间每帧。";

        private const int CacheLimit = 256;

        private static MethodInfo targetMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo ticksMethod;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> translateCache;
        private static Dictionary<long, string> ticksCache;
        private static object cacheLanguage;
        private static bool cacheDevMode;

        private static long calls;
        private static long hits;
        private static long fallbacks;
        private static long lastReplacedTranslate;
        private static long lastReplacedTicks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ITab_Pawn_Visitor), "DoPrisonerTab",
                    new Type[] { typeof(bool), typeof(Listing_Standard) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                ticksMethod = AccessTools.Method(typeof(GenDate), "ToStringTicksToPeriod",
                    new Type[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9169", e);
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
            MethodInfo tp = typeof(G9169).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        // ── 替换体 1：译文查表（失效源 = 语言对象引用 + DevMode）──────────────────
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
                Probe.ReportException(Slot, "G9169", e);
                fallbacks++;
                return Translator.Translate(key);
            }
        }

        // ── 替换体 2：日期串（6 个实参全部进键 ⇒ 纯函数精确缓存）──────────────────
        public static string ToStringTicksToPeriodCached(int ticks, bool a, bool b, bool c, bool d, bool e)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                EnsureFresh();
                long key = ((long)ticks << 8)
                    | (uint)((a ? 1 : 0) | (b ? 2 : 0) | (c ? 4 : 0) | (d ? 8 : 0) | (e ? 16 : 0));
                string v;
                if (ticksCache.TryGetValue(key, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                if (meter) ModuleProbe.Miss(Slot);
                v = GenDate.ToStringTicksToPeriod(ticks, a, b, c, d, e);
                if (ticksCache.Count >= CacheLimit) ticksCache.Clear();
                ticksCache[key] = v;
                return v;
            }
            catch (Exception ex) {
                Probe.ReportException(Slot, "G9169", ex);
                fallbacks++;
                return GenDate.ToStringTicksToPeriod(ticks, a, b, c, d, e);
            }
        }

        private static void EnsureFresh()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            if (translateCache == null)
            {
                translateCache = new Dictionary<string, TaggedString>();
                ticksCache = new Dictionary<long, string>();
                cacheLanguage = lang;
                cacheDevMode = dev;
                return;
            }
            if (ReferenceEquals(lang, cacheLanguage) && dev == cacheDevMode) return;
            translateCache.Clear();
            ticksCache.Clear();
            cacheLanguage = lang;
            cacheDevMode = dev;
        }

        public static void Clear()
        {
            translateCache = null;
            ticksCache = null;
            cacheLanguage = null;
            cacheDevMode = false;
            calls = 0;
            hits = 0;
            fallbacks = 0;
            lastReplacedTranslate = 0;
            lastReplacedTicks = 0;
        }

        public static string Report()
        {
            return "G9169 进入=" + calls + "｜缓存命中=" + hits + "｜回落原生=" + fallbacks
                 + "｜上轮替换 译文=" + lastReplacedTranslate + " 日期串=" + lastReplacedTicks;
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
            // 快照纪律：先 IL.Copy 快照（逐条 new CodeInstruction(x)），
            // 只改副本 src；任一失败路径返回未改快照 original，禁止就地改写入参指令对象。
            List<CodeInstruction> original = IL.Copy(instructions);
            List<CodeInstruction> src = IL.Copy(original);
            try
            {
                Resolve();
                if (targetMethod == null || translateMethod == null || ticksMethod == null) return original;
                // 替换函数必须 public：转译后的 call 落在宿主程序集里，跨程序集调 private 成员会被 JIT 拒。
                MethodInfo tr = typeof(G9169).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
                MethodInfo tk = typeof(G9169).GetMethod("ToStringTicksToPeriodCached", BindingFlags.Static | BindingFlags.Public);
                if (tr == null || tk == null) return original;
                int totalTr = 0;
                int totalTk = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodBase callee = src[i].operand as MethodBase;
                    if (SameMethod(callee, translateMethod)) totalTr++;
                    else if (SameMethod(callee, ticksMethod)) totalTk++;
                }
                if (totalTr == 0 && totalTk == 0) return original;

                int doneTr = 0;
                int doneTk = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    if (ci.opcode != OpCodes.Call) continue;
                    MethodBase callee = ci.operand as MethodBase;
                    if (SameMethod(callee, translateMethod)) { ci.operand = tr; doneTr++; }
                    else if (SameMethod(callee, ticksMethod)) { ci.operand = tk; doneTk++; }
                }
                // 只要有一处该换没换（或数不对），整份原样交回，绝不半改。
                if (doneTr != totalTr || doneTk != totalTk) return original;
                lastReplacedTranslate = doneTr;
                lastReplacedTicks = doneTk;
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9169", e);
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
            public int TranslateNotCall;
            public int Ticks;
            public int TicksNotCall;
            public int OwnTypeCalls;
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
                pos += size;

                if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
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
                    if (SameMethod(callee, translateMethod))
                    {
                        scan.Translate++;
                        if (op.Value != OpCodes.Call.Value) scan.TranslateNotCall++;
                    }
                    else if (SameMethod(callee, ticksMethod))
                    {
                        scan.Ticks++;
                        if (op.Value != OpCodes.Call.Value) scan.TicksNotCall++;
                    }
                    else if (callee.DeclaringType == typeof(ITab_Pawn_Visitor))
                    {
                        scan.OwnTypeCalls++;
                    }
                }
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9169 仅在 RimWorld 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9169 目标方法未解析到（数量=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(ITab_Pawn_Visitor)) return "G9169 锚点声明类型异常";
            if (!string.Equals(t.Name, "DoPrisonerTab", StringComparison.Ordinal)) return "G9169 锚点方法名异常：" + t.Name;
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9169 锚点不是方法";
            // 当前元数据 mdStatic=False：实例方法，不得按静态方法绑定 __0/__1。
            if (mi.IsStatic) return "G9169 锚点应为实例方法（当前 mdStatic=False），不得按静态方法绑定 __0/__1";
            if (mi.ReturnType != typeof(void)) return "G9169 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 2) return "G9169 锚点应为 2 个形参，现=" + hp.Length;
            if (hp[0].ParameterType != typeof(bool)) return "G9169 锚点形参0 应为 bool，现=" + hp[0].ParameterType;
            if (hp[1].ParameterType != typeof(Listing_Standard)) return "G9169 锚点形参1 应为 Listing_Standard，现=" + hp[1].ParameterType;

            if (translateMethod == null) return "G9169 未解析到 Translator::Translate(string)";
            if (ticksMethod == null) return "G9169 未解析到 GenDate::ToStringTicksToPeriod(int,bool,bool,bool,bool,bool)";

            // 替换函数与宿主被替换者逐参逐返回类型对齐（否则栈不平、运行期必炸）。
            MethodInfo tr = typeof(G9169).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
            MethodInfo tk = typeof(G9169).GetMethod("ToStringTicksToPeriodCached", BindingFlags.Static | BindingFlags.Public);
            if (tr == null) return "G9169 替换函数 TranslateCached 缺失";
            if (tk == null) return "G9169 替换函数 ToStringTicksToPeriodCached 缺失";
            if (tr.ReturnType != translateMethod.ReturnType)
                return "G9169 TranslateCached 返回类型=" + tr.ReturnType + "，宿主=" + translateMethod.ReturnType;
            if (tk.ReturnType != ticksMethod.ReturnType)
                return "G9169 ToStringTicksToPeriodCached 返回类型=" + tk.ReturnType + "，宿主=" + ticksMethod.ReturnType;
            ParameterInfo[] htp = translateMethod.GetParameters();
            ParameterInfo[] mtp = tr.GetParameters();
            if (htp.Length != mtp.Length) return "G9169 TranslateCached 形参数与宿主不符";
            for (int i = 0; i < htp.Length; i++)
                if (htp[i].ParameterType != mtp[i].ParameterType)
                    return "G9169 TranslateCached 形参" + i + "类型与宿主不符";
            ParameterInfo[] hkp = ticksMethod.GetParameters();
            ParameterInfo[] mkp = tk.GetParameters();
            if (hkp.Length != mkp.Length) return "G9169 ToStringTicksToPeriodCached 形参数与宿主不符";
            for (int i = 0; i < hkp.Length; i++)
                if (hkp[i].ParameterType != mkp[i].ParameterType)
                    return "G9169 ToStringTicksToPeriodCached 形参" + i + "类型与宿主不符";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9169 锚点方法体解码失败：" + err;
            if (scan.MaxLocal < 0) return "G9169 锚点：方法体里一条局部变量访问都没解出（解码器可疑）";
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (scan.MaxLocal >= localCount)
                return "G9169 锚点：最高局部索引=" + scan.MaxLocal + "，超出当前局部变量数 " + localCount;
            if (scan.Translate < 1) return "G9169 锚点：方法体里已无 Translator::Translate 调用（结构已变）";
            if (scan.TranslateNotCall != 0)
                return "G9169 锚点：Translate 调用里有 " + scan.TranslateNotCall + " 处不是 call 形态";
            if (scan.Ticks < 1) return "G9169 锚点：方法体里已无 ToStringTicksToPeriod 调用（结构已变）";
            if (scan.TicksNotCall != 0)
                return "G9169 锚点：ToStringTicksToPeriod 有 " + scan.TicksNotCall + " 处不是 call 形态";
            // 反向对照：判据必须能失败，否则就是恒真断言。
            if (scan.OwnTypeCalls < 1)
                return "G9169 反向对照失守：本方法应当至少调用一次 ITab_Pawn_Visitor 自己的成员（现=0，疑解码器失效）";
            return null;
        }
    }
}
