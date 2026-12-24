// ============================================================================
// G9164 · 健康卡概览页：译文查表按语言复用
//   ExactKey : Assembly-CSharp::RimWorld.HealthCardUtility::DrawOverviewTab(


//   类别：ITab 主页签 OnGUI 布局 LINQ · 调用频率：HOT_FRAME（每帧热路径）
//


//   形参：(1,'rect' Rect) (2,'pawn' Pawn) (3,'curY' float32)        返回 float32


//   成本项（逐 token 解析，只列与本模块相关的）：

//     TranslatorFormattedStringExtensions::Translate  ×3
//     TaggedString::op_Implicit                       ×4
//     DefDatabase`1<PawnCapacityDef>::get_AllDefs     ×5
//     Enumerable::Where                               ×5
//     Func`2<PawnCapacityDef,bool>::.ctor              ×5
//     Enumerable::OrderBy                             ×1
//


//   理由：本方法 698 条指令、29 个局部变量、11 层栈深，整段是 IMGUI 绘制序列（Text/GUI 状态、
//   Rect 步进、FloatMenu 下拉、局部函数 TipGetter 的委托与 TipSignal）。把整个方法体手抄成

//   探针，错的代价不可测。本模块的 Transpiler 只做**同签名同栈型的 call 指令替换**
//   （在 IL.Copy 快照副本上改 operand，不新增、不删除、不重排、不搬标签，入参对象不触碰），控制流与控件序列 100% 未动；
//   替换函数与被替换函数逐参数、逐返回类型相同 ⇒ 栈平衡由构造保证。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────


//     · 失效源按当前游戏程序集 Translate 的依赖面写全：LanguageDatabase.activeLanguage（语言数据本体，
//       切语言即换对象）与 Prefs.DevMode（伪翻译分支）。两者任一变化 ⇒ 整表清空。
//     · 语言数据尚未装载（activeLanguage == null）时直接直算、不入缓存，
//       避免把「尚未装载」的结果永久缓存。
//     · 表上限 256，超限整体清空（有界、不增长）。
//   如实声明未覆盖：TranslatorFormattedStringExtensions::Translate（3 处，带 NamedArgument 实参）、
//   TaggedString::op_Implicit、Where/OrderBy 的迭代器与委托分配、逐个 capacity 的
//   GetLabelFor(pawn).CapitalizeFirst()、以及全部 IMGUI 绘制。它们依赖随游戏态变化的输入或
//   属绘制本体，本模块不碰。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 控制流：一条指令都没增删重排；被替换的 call 在快照副本上换成 call 到同签名函数。
//   · 返回值：Translate 的返回 TaggedString 仅由 (key, 语言数据, DevMode) 决定。
//   · 副作用：替换函数除自身静态缓存外不写任何宿主状态；零随机、零存档写入、仅主线程。
//   · 若某次替换的处数与扫描到的总处数不等（有该换没换的），返回未改的快照副本，绝不半改。
//   · 任何异常：Transpiler 内 catch 交回未改的快照副本（快照未建成时入参未被触碰、回落入参）；替换函数内 catch 回落原生调用。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且静态 / 返回 float 且形参逐字 /
//   替换函数与宿主被替换者逐参逐返回类型对齐 / 当前宿主 IL 结构自校准

//     最高局部索引+1 == 局部变量数）。任一不成立 ⇒ 整模块不挂载。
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
    [LeanModule("G9164", "健康卡概览页译文查表复用", 1, HostGen.V17)]
    public static class G9164
    {
        public static ModuleState State;
        private const int Slot = 741;

        public const string ContractId = "G9164.HealthCardUtility.draw-overview-tab.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.HealthCardUtility::DrawOverviewTab("
            + "UnityEngine.Rect,Verse.Pawn,float)。\n"
            + "消除的成本：每帧重绘里 5 次 Translator::Translate(string) 查表。\n"
            + "做法：局部调用替换型 Transpiler，把这 5 处 call 在快照副本上换成同签名的有界缓存版本；"
            + "语言对象或 DevMode 变化即整表清空，语言未装载时不入缓存。\n"
            + "严格等价依据：指令不增删重排、标签不搬动，替换函数与原函数同参数同返回类型；"
            + "Translate 是 (key, 语言数据, DevMode) 的纯函数；零随机、零存档写入、仅主线程。\n"
            + "如实声明：带 NamedArgument 的 Translate 重载、TaggedString::op_Implicit、"
            + "Where/OrderBy 的迭代器与委托分配、逐个 capacity 的标签串、全部 IMGUI 绘制均原样保留，属部分覆盖。\n"
            + "安全阀：任一替换处数不符即返回未改的快照副本；异常一律回落原生；缓存上限 256、超限整体清空。\n"
            + "触发生效条件：HOT_FRAME，选中生物的健康卡概览页打开期间每帧重绘。";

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
                targetMethod = AccessTools.Method(typeof(HealthCardUtility), "DrawOverviewTab",
                    new Type[] { typeof(Rect), typeof(Pawn), typeof(float) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9164", e);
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
            MethodInfo tp = typeof(G9164).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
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
                Probe.ReportException(Slot, "G9164", e);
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
            return "G9164 进入=" + calls + "｜缓存命中=" + hits + "｜回落原生=" + fallbacks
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
                MethodInfo tr = typeof(G9164).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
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
                Probe.ReportException(Slot, "G9164", e);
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
            public int TranslateAfterLdstr;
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
            OpCode prev = OpCodes.Nop;
            bool hasPrev = false;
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
                    string name = callee.DeclaringType.Name + "::" + callee.Name;
                    int seen;
                    scan.Named.TryGetValue(name, out seen);
                    scan.Named[name] = seen + 1;

                    if (SameMethod(callee, translateMethod))
                    {
                        scan.Translate++;
                        if (prevWasLdstr) scan.TranslateAfterLdstr++;
                    }
                }

                prev = op;
                hasPrev = true;
            }
            if (pos != count) return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9164 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9164 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(HealthCardUtility))
                return "G9164 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!string.Equals(t.Name, "DrawOverviewTab", StringComparison.Ordinal))
                return "G9164 锚点方法名异常：" + t.Name;
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9164 锚点不是方法";
            // 当前宿主 mdStatic=True：静态靶，不得照搬实例靶的 __instance 绑定。
            if (!mi.IsStatic) return "G9164 锚点应为静态方法（当前宿主 mdStatic=True），不得按实例靶用 __instance";
            if (mi.ReturnType != typeof(float)) return "G9164 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            Type[] want = new Type[] { typeof(Rect), typeof(Pawn), typeof(float) };
            if (hp.Length != want.Length) return "G9164 锚点形参数=" + hp.Length + "，要求" + want.Length + "（重载或签名已变）";
            for (int i = 0; i < want.Length; i++)
                if (hp[i].ParameterType != want[i])
                    return "G9164 锚点形参" + i + "类型=" + hp[i].ParameterType + "，期望 " + want[i];

            if (translateMethod == null) return "G9164 未解析到 Translator::Translate(string)";
            MethodInfo tr = typeof(G9164).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
            if (tr == null) return "G9164 替换函数 TranslateCached 缺失";
            if (tr.ReturnType != ((MethodInfo)translateMethod).ReturnType)
                return "G9164 TranslateCached 返回类型=" + tr.ReturnType + "，宿主=" + ((MethodInfo)translateMethod).ReturnType;
            ParameterInfo[] htp = translateMethod.GetParameters();
            ParameterInfo[] mtp = tr.GetParameters();
            if (htp.Length != mtp.Length) return "G9164 TranslateCached 形参数与宿主不符";
            for (int i = 0; i < htp.Length; i++)
                if (htp[i].ParameterType != mtp[i].ParameterType)
                    return "G9164 TranslateCached 形参" + i + "类型与宿主不符";
            MethodInfo tp = typeof(G9164).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9164 Transpiler 方法缺失";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9164 锚点方法体解码失败：" + err;
            if (scan.Translate < 1) return "G9164 锚点：方法体里已无 Translator::Translate 调用（结构已变）";
            if (scan.TranslateAfterLdstr != scan.Translate)
                return "G9164 锚点：Translate 调用 " + scan.Translate + " 处，其中前一条为 ldstr 的仅 "
                     + scan.TranslateAfterLdstr + " 处（键不在栈上，替换不安全）";
            int allDefs = scan.Count("DefDatabase`1::get_AllDefs");
            int where = scan.Count("Enumerable::Where");
            if (where != allDefs)
                return "G9164 锚点：Where=" + where + " 与 AllDefs=" + allDefs + " 不再一一配对（LINQ 段结构已变）";
            if (scan.Count("Enumerable::OrderBy") < 1)
                return "G9164 锚点：已无 OrderBy 调用（能力行排序段已变）";
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (scan.MaxLocal + 1 != localCount)
                return "G9164 锚点：最高局部索引+1=" + (scan.MaxLocal + 1) + "，与当前宿主局部变量数 " + localCount + " 不符";
            return null;
        }
    }
}
