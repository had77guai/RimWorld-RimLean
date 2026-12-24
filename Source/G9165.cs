// ============================================================================
// G9165 · 服装架内容页签：分隔行译文按语言复用
//   ExactKey : Assembly-CSharp::RimWorld.ITab_ContentsOutfitStand::ListContainedApparel(


//   类别：ITab 主页签 OnGUI 布局 LINQ · 调用频率：HOT_FRAME（每帧热路径）
//

//   private instance（mdStatic=False ⇒ 实例靶；本模块的替换函数是静态的，不需要 __instance）
//   形参：(1,'inRect' Rect) (2,'apparel' IList`1<Thing>) (3,'curY' float32&)   返回 void

//   局部变量 3 个（bool / int32 / Thing，最高索引 2）
//   结构（逐指令）：
//     GUI::BeginGroup(inRect)

//     Widgets::ListSeparator(ref curY, inRect.width,




//     GUI::EndGroup()
//   成本项（逐 token 解析）：

//     TaggedString::op_Implicit          ×1
//     Rect::get_width                   ×3
//     IList`1<Thing>::get_Item           ×1 · ICollection`1<Thing>::get_Count ×1
//     ITab_ContentsOutfitStand::DoRow   ×1 · Widgets::ListSeparator ×1 · Widgets::NoneLabel ×1
//     GUI::BeginGroup                   ×1 · GUI::EndGroup       ×1
//


//   要把方法体重放成 Prefix，就必须在补丁类里调用 DoRow（private 实例方法）并读取
//   containedItemsKey（基类 ITab_ContentsBase 的非公开字段）——按本工程纪律只能用已解析的
//   MethodInfo/FieldInfo 反射调用，而 MethodInfo.Invoke 每次都要装箱实参、分配 object[]，
//   每帧每行一次的反射开销会直接吃掉缓存省下的那点成本，且 GUI 分组必须严格配对。
//   相反，本模块只做**同签名同栈型的 call 替换**（在 IL.Copy 快照副本上改 operand，不新增、不删除、不重排、
//   不搬标签，入参对象不触碰）：控制流、GUI 分组、ref float 步进、逐行 DoRow 全部原样。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────

//     · 键 = key 原文（此处恒为 containedItemsKey 的串值）；缓存值 = TaggedString。
//     · 失效源：LanguageDatabase.activeLanguage 引用变化 或 Prefs.DevMode 翻转 ⇒ 整表清空；
//       语言数据未装载时直算、不入缓存。
//     · 表上限 256，超限整体清空（有界、不增长）。
//   如实声明未覆盖：TaggedString::op_Implicit、Rect::get_width、IList::get_Item、DoRow 的绘制本体、
//   ListSeparator / NoneLabel 的控件开销。它们不是纯查表或属绘制本体，本模块不碰。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 控制流：一条指令都没增删重排；被替换的 call 在快照副本上换成 call 到同签名函数。
//   · 返回值：无（void）；ref float curY 由原 ListSeparator / DoRow / NoneLabel 原样推进。
//   · 像素渲染顺序：GUI 分组、控件序列、Rect 参数全部未动。
//   · 副作用：替换函数除自身静态缓存外不写任何宿主状态；零随机、零存档写入、仅主线程。
//   · 若替换处数与扫描到的总处数不等，返回未改的快照副本，绝不半改。
//   · 任何异常：Transpiler 内 catch 交回未改的快照副本（快照未建成时入参未被触碰、回落入参）；替换函数内 catch 回落原生调用。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为实例方法 / 返回 void 且形参逐字 /
//   替换函数与宿主被替换者逐参逐返回类型对齐 / 当前宿主 IL 结构自校准
//   （Translate 唯一且前一条为 containedItemsKey 字段读、BeginGroup 与 EndGroup 配平、
//     ListSeparator 与 NoneLabel 各一、get_Item 与 DoRow 各一、最高局部索引+1 == 局部变量数）。
//   任一不成立 ⇒ 整模块不挂载。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9165", "服装架页签分隔行译文复用", 1, HostGen.V17)]
    public static class G9165
    {
        public static ModuleState State;
        private const int Slot = 742;

        public const string ContractId = "G9165.ITab_ContentsOutfitStand.list-contained-apparel.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.ITab_ContentsOutfitStand::ListContainedApparel("
            + "UnityEngine.Rect,System.Collections.Generic.IList`1<Verse.Thing>,ref float)。\n"
            + "消除的成本：每帧重绘里 1 次 Translator::Translate(string) 查表（键为 containedItemsKey）。\n"
            + "做法：局部调用替换型 Transpiler，把该 call 在快照副本上换成同签名的有界缓存版本；"
            + "语言对象或 DevMode 变化即整表清空，语言未装载时不入缓存。\n"
            + "严格等价依据：指令不增删重排、标签不搬动，替换函数与原函数同参数同返回类型；"
            + "Translate 是 (key, 语言数据, DevMode) 的纯函数；ref float 步进与 GUI 分组原样保留；零随机、零存档写入、仅主线程。\n"
            + "如实声明：TaggedString::op_Implicit、Rect::get_width、IList::get_Item、DoRow 与两个控件的绘制本体均原样保留，属部分覆盖。\n"
            + "安全阀：替换处数不符即返回未改的快照副本；异常一律回落原生；缓存上限 256、超限整体清空。\n"
            + "触发生效条件：HOT_FRAME，服装架内容页签打开期间每帧重绘。";

        private const int CacheLimit = 256;

        private static MethodInfo targetMethod;
        private static MethodInfo translateMethod;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> translateCache;
        private static object cacheLanguage;
        private static bool cacheDevMode;

        private static long calls;
        private static long hits;
        private static long fallbacks;
        private static long lastReplaced;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ITab_ContentsOutfitStand), "ListContainedApparel",
                    new Type[] { typeof(Rect), typeof(IList<Thing>), typeof(float).MakeByRefType() });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9165", e);
                targetMethod = null;
                translateMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 的安装序：有 Install(Harmony) 就只调它 ⇒ 本模块不带 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tp = typeof(G9165).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        // 替换体：译文查表（失效源 = 语言对象引用 + DevMode）。
        public static TaggedString TranslateCached(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(key); }
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
                if (!EnsureFresh()) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
                TaggedString v;
                if (translateCache.TryGetValue(key, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                v = Translator.Translate(key);
                if (translateCache.Count >= CacheLimit) translateCache.Clear();
                translateCache[key] = v;
                if (meter) ModuleProbe.Miss(Slot);
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9165", e);
                fallbacks++;
                return Translator.Translate(key);
            }
        }

        // 返回 false = 语言数据未就绪，本次不入缓存（直算）。
        private static bool EnsureFresh()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            if (lang == null)
            {
                translateCache = null;
                cacheLanguage = null;
                cacheDevMode = dev;
                return false;
            }
            if (translateCache != null && ReferenceEquals(lang, cacheLanguage) && dev == cacheDevMode) return true;
            if (translateCache == null) translateCache = new Dictionary<string, TaggedString>();
            else translateCache.Clear();
            cacheLanguage = lang;
            cacheDevMode = dev;
            return true;
        }

        public static void Clear()
        {
            translateCache = null;
            cacheLanguage = null;
            cacheDevMode = false;
            calls = 0;
            hits = 0;
            fallbacks = 0;
            lastReplaced = 0;
        }

        public static string Report()
        {
            return "G9165 进入=" + calls + "｜缓存命中=" + hits + "｜回落原生=" + fallbacks
                 + "｜上轮替换 译文=" + lastReplaced;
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
            // 修复：先用 IL.Copy 做快照（复制构造逐条建新对象、labels/blocks 另成新表），
            // 改写只落在快照的第二份副本上；入参 instructions 的对象全程不触碰，失败返回未改的快照副本。
            List<CodeInstruction> snapshot = null;
            try
            {
                snapshot = IL.Copy(instructions);
                Resolve();
                if (targetMethod == null || translateMethod == null) return snapshot;
                // 替换函数必须 public：转译后的 call 落在宿主程序集里，跨程序集调 private 成员会被 JIT 拒。
                MethodInfo tr = typeof(G9165).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
                if (tr == null) return snapshot;

                List<CodeInstruction> src = IL.Copy(snapshot);
                int total = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    if (SameMethod(src[i].operand as MethodBase, translateMethod)) total++;
                }
                if (total == 0) return snapshot;

                int done = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    if (ci.opcode != OpCodes.Call) continue;
                    if (!SameMethod(ci.operand as MethodBase, translateMethod)) continue;
                    ci.opcode = OpCodes.Call;
                    ci.operand = tr;
                    done++;
                }
                // 只要有一处该换没换（或数不对），返回未改的快照副本，绝不半改、绝不回交已部分改写的副本。
                if (done != total) return snapshot;
                lastReplaced = done;
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9165", e);
                // 快照未建成（IL.Copy 本身抛错）时 snapshot 仍为 null：此时入参未被触碰，回落入参等价于回落原指令；快照已建成则返回未改副本。
                return snapshot != null ? (IEnumerable<CodeInstruction>)snapshot : instructions;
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
                int declared = 0;
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    if (op.Size == 0) continue;
                    declared++;
                    
                    
                    int v = ((ushort)op.Value) & 0xFFFF;
                    if (v <= 0xFF) OneByteOps[v] = op;
                    else if ((v & 0xFF00) == 0xFE00) TwoByteOps[v & 0xFF] = op;
                    else { opsError = "操作码值超出已知段 0x" + v.ToString("X4"); return false; }
                }
                // 表条目数必须与运行时权威表声明数一致（防建表漏项、防符号扩展又悄悄吞掉一类）。
                int built = 0;
                for (int i = 0; i < 256; i++)
                {
                    if (OneByteOps[i].Size != 0) built++;
                    if (TwoByteOps[i].Size != 0) built++;
                }
                if (built != declared)
                {
                    opsError = "操作码表条目数=" + built + "，与 OpCodes 声明数 " + declared + " 不符";
                    return false;
                }
                if (OneByteOps[0x00].Value != OpCodes.Nop.Value
                    || OneByteOps[0x28].Value != OpCodes.Call.Value
                    || TwoByteOps[0x01].Value != OpCodes.Ceq.Value)
                {
                    opsError = "操作码表自校准失败（nop/call/ceq 不对位）";
                    return false;
                }
                
                if (OneByteOps[0x00].OperandType != OperandType.InlineNone
                    || OneByteOps[0x02].OperandType != OperandType.InlineNone
                    || OneByteOps[0x28].OperandType != OperandType.InlineMethod
                    || TwoByteOps[0x01].Size != 2)
                {
                    opsError = "操作码宽度自校准失败（nop/ldarg.0/call/ceq）";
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
            public int TranslateAfterKeyField;
            public readonly Dictionary<string, int> Named = new Dictionary<string, int>();

            public int Count(string key)
            {
                int c;
                return Named.TryGetValue(key, out c) ? c : 0;
            }
        }

        private static string ScanIl(MethodBase m, Scan scan)
        {
            if (m == null) return "靶为空";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "IL 字节为空";
            Module module = m.Module;
            if (!EnsureOps()) return "操作码表不可用：" + opsError;
            FieldInfo prevField = null;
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
                bool prevWasKeyField = prevField != null && string.Equals(prevField.Name, "containedItemsKey", StringComparison.Ordinal);
                pos += size;
                FieldInfo curField = null;

                int token = 0;
                if (size == 4 && (op.OperandType == OperandType.InlineField
                    || op.OperandType == OperandType.InlineMethod || op.OperandType == OperandType.InlineTok))
                    token = il[operandPos] | (il[operandPos + 1] << 8) | (il[operandPos + 2] << 16) | (il[operandPos + 3] << 24);

                if (op.OperandType == OperandType.InlineField && token != 0)
                {
                    try { curField = module.ResolveField(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9165", e); curField = null; }
                }

                if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
                {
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
                    string name = callee.DeclaringType.Name + "::" + callee.Name;
                    int seen;
                    scan.Named.TryGetValue(name, out seen);
                    scan.Named[name] = seen + 1;

                    if (SameMethod(callee, translateMethod))
                    {
                        scan.Translate++;
                        if (prevWasKeyField) scan.TranslateAfterKeyField++;
                    }
                }

                prevField = curField;
            }
            if (pos != count) return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9165 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9165 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(ITab_ContentsOutfitStand))
                return "G9165 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!string.Equals(t.Name, "ListContainedApparel", StringComparison.Ordinal))
                return "G9165 锚点方法名异常：" + t.Name;
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9165 锚点不是方法";
            // 当前宿主 mdStatic=False：实例靶。本模块的替换函数是静态的，不绑 __0/__1、也不需要 __instance。
            if (mi.IsStatic) return "G9165 锚点应为实例方法（当前宿主 mdStatic=False），不得按静态靶绑 __0/__1";
            if (mi.ReturnType != typeof(void)) return "G9165 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            Type[] want = new Type[] { typeof(Rect), typeof(IList<Thing>), typeof(float).MakeByRefType() };
            if (hp.Length != want.Length) return "G9165 锚点形参数=" + hp.Length + "，要求" + want.Length + "（重载或签名已变）";
            for (int i = 0; i < want.Length; i++)
                if (hp[i].ParameterType != want[i])
                    return "G9165 锚点形参" + i + "类型=" + hp[i].ParameterType + "，期望 " + want[i];

            if (translateMethod == null) return "G9165 未解析到 Translator::Translate(string)";
            MethodInfo tr = typeof(G9165).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
            if (tr == null) return "G9165 替换函数 TranslateCached 缺失";
            if (tr.ReturnType != ((MethodInfo)translateMethod).ReturnType)
                return "G9165 TranslateCached 返回类型=" + tr.ReturnType + "，宿主=" + ((MethodInfo)translateMethod).ReturnType;
            ParameterInfo[] htp = translateMethod.GetParameters();
            ParameterInfo[] mtp = tr.GetParameters();
            if (htp.Length != mtp.Length) return "G9165 TranslateCached 形参数与宿主不符";
            for (int i = 0; i < htp.Length; i++)
                if (htp[i].ParameterType != mtp[i].ParameterType)
                    return "G9165 TranslateCached 形参" + i + "类型与宿主不符";
            MethodInfo tp = typeof(G9165).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9165 Transpiler 方法缺失";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9165 锚点方法体解码失败：" + err;
            if (scan.Translate != 1)
                return "G9165 锚点：Translator::Translate 调用=" + scan.Translate + "，要求 1（结构已变）";
            if (scan.TranslateAfterKeyField != scan.Translate)
                return "G9165 锚点：Translate 前一条不是 containedItemsKey 字段读（键来源已变）";
            int begin = scan.Count("GUI::BeginGroup");
            int end = scan.Count("GUI::EndGroup");
            if (begin != 1 || end != begin)
                return "G9165 锚点：GUI 分组不配平 BeginGroup=" + begin + " EndGroup=" + end;
            if (scan.Count("Widgets::ListSeparator") != 1)
                return "G9165 锚点：ListSeparator=" + scan.Count("Widgets::ListSeparator") + "，要求 1";
            if (scan.Count("Widgets::NoneLabel") != 1)
                return "G9165 锚点：NoneLabel=" + scan.Count("Widgets::NoneLabel") + "，要求 1";
            if (scan.Count("IList`1::get_Item") != 1)
                return "G9165 锚点：IList::get_Item=" + scan.Count("IList`1::get_Item") + "，要求 1（逐项遍历已变）";
            if (scan.Count("ITab_ContentsOutfitStand::DoRow") != 1)
                return "G9165 锚点：DoRow=" + scan.Count("ITab_ContentsOutfitStand::DoRow") + "，要求 1";
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (scan.MaxLocal + 1 != localCount)
                return "G9165 锚点：最高局部索引+1=" + (scan.MaxLocal + 1) + "，与当前宿主局部变量数 " + localCount + " 不符";
            return null;
        }
    }
}
