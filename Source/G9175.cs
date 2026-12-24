// ============================================================================
// G9175 · RimWorld.MainTabWindow_Research::DrawRightRect(Rect, float)
//         研究右栏：溢出页签高度与未发现页提示译文按有界记忆复用
//   ExactKey : Assembly-CSharp::RimWorld.MainTabWindow_Research::DrawRightRect(


//   分组 VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ · 频率 HOT_FRAME
//

//   MethodDef 行 50477 · mdStatic=False · mdPrivate · 非 virtual · 返回 void
//   形参：(1,'rightOutRect' UnityEngine.Rect) (2,'maxTabX' Single)

//   本模块关心的调用点：






//   TabDrawer::GetOverflowTabHeight 当前方法体（纯函数，逐个 token 实读）：



//     ⇒ 输入面只有 tabs.Count、minTabWidth、baseRect.width（maxTabWidth 未被读；
//       Rect 只调了一次 get_width，没有 get_x/get_y/get_height 等其它读取）。
//


//   改为**局部调用替换型 Transpiler**，理由：本方法 345 条指令、9 层栈深，且带真实副作用
//   （绘制页签、滚动视图、调 ListProjects、写 editMode / rightScrollPosition / draggingTabs），
//   把整个方法体手抄成 Prefix 重放，任何一处次序/重载/局部变量抄错都会当场改坏 UI；
//   而本模块的 Transpiler 只做**同签名同栈型的 call 就地替换**（原地改 operand，不增不删不重排、
//   不搬标签），控制流与控件序列 100% 未动，栈平衡由构造保证。

//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   · TabDrawer::GetOverflowTabHeight<T>(Rect,List<T>,float,float) → G9175::OverflowTabHeightCached<T>
//     键 = (tabs.Count, baseRect.width 位, minTabWidth 位, maxTabWidth 位)，全部按 IEEE-754 位比较；
//     未命中时调用**同一个原函数**取值 ⇒ 值必然同值，不存在陈旧窗口（纯函数，无需失效钩子）。

//     键 = 键原文；失效源 = LanguageDatabase.activeLanguage 引用变化 或 Prefs.DevMode 翻转 ⇒ 整表清空。
//   如实声明未覆盖：DrawTabsOverflow / DrawMenuSection / ScrollHorizontal / BeginScrollView /
//   ListProjects / ScrollPositioner 等全部绘制与宿主状态写入原样保留；DevMode 分支的 LINQ 原样保留。
//
// ── 严格等价性 ──────────────────────────────────────────────────────────────
//   · 控制流：一条指令都没增删重排；被替换的 call 原地改 operand（opcode 仍是 call）。
//   · 返回值：GetOverflowTabHeight 是 (Count,width,minWidth) 的纯函数，键相等 ⇒ 值相等；
//     Translate 由 (key, 语言对象, DevMode) 决定，三者进键或触发清表。
//   · 副作用：替换函数除自身静态缓存外不写任何宿主状态；零随机、零存档写入、仅主线程。
//   · 若某次替换的处数与扫描到的总处数不等（有该换没换的），整份原指令原样交回，绝不半改。
//   · 任何异常：Transpiler 内 catch 交回新鲜未改副本（IL.Copy），替换函数内 catch 回落原生调用。
//   · 修复：Transpiler 开头先 IL.Copy 出 pristine 快照、只改另一份副本 src，
//     所有回退路径一律交 pristine 未改副本，入参指令对象不再被就地改写。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为实例方法 / 形参名型逐字 /


//   tabs.Count、baseRect.width、minTabWidth）/ 替换函数签名逐字 / 负对照。任一不成立即不挂载。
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
    [LeanModule("G9175", "研究右栏溢出页签高度与提示译文记忆", 1, HostGen.V17)]
    public static class G9175
    {
        public static ModuleState State;

        private const int Slot = 748;

        public const string ContractId = "G9175.MainTabWindow_Research.draw-right-rect.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.MainTabWindow_Research::DrawRightRect(UnityEngine.Rect,float)。\n"
            + "消除的成本项：每帧重绘时对 TabDrawer::GetOverflowTabHeight 的重复求值（页签数与宽度不变时结果恒定），"
            + "以及未发现页提示的 Translator::Translate 重复查表。\n"
            + "做法：局部调用替换型 Transpiler，把这两类纯函数 call 原地换成同签名的有界记忆版本；"
            + "溢出高度按 IEEE-754 位键记忆，译文按语言对象与 DevMode 失效。\n"
            + "严格等价依据：指令不增删重排、标签不搬动，替换函数与原函数同参数同返回类型；"
            + "未命中时调用同一个原函数取值；零随机、零存档写入、仅主线程。\n"
            + "如实声明：ListProjects / 页签与滚动视图绘制等其余成本面原样保留，属部分覆盖。\n"
            + "安全阀：任一替换处数不符即整份交还原指令；异常一律回落原生；译文缓存上限 256。\n"
            + "触发生效条件：HOT_FRAME，研究窗口右侧面板每次 OnGUI 重绘触发。";

        private const int SlotCount = 16;
        private const int TranslateLimit = 256;

        private static MethodInfo targetMethod;
        private static MethodInfo openOverflow;
        private static MethodInfo translateMethod;
        private static bool resolved;

        private struct SlotEntry
        {
            public bool Valid;
            public int Count;
            public int WidthBits;
            public int MinBits;
            public int MaxBits;
            public float Value;
        }

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static SlotEntry[] slots;
        private static Dictionary<string, TaggedString> translateCache;
        private static object cacheLanguage;
        private static bool cacheDevMode;

        private static long applied;
        private static long skipped;
        private static long faults;
        private static long ovHits;
        private static long ovMisses;
        private static long ovFaults;
        private static long trHits;
        private static long trMisses;
        private static long trFaults;
        private static long lastOverflow;
        private static long lastTranslate;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(MainTabWindow_Research), "DrawRightRect",
                    new Type[] { typeof(Rect), typeof(float) });
                openOverflow = null;
                foreach (MethodInfo m in typeof(TabDrawer).GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name == "GetOverflowTabHeight" && m.IsGenericMethodDefinition) { openOverflow = m; break; }
                }
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9175", e);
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
            MethodInfo tp = typeof(G9175).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        // ── 替换体 1：溢出页签高度（纯函数：键 = 全部输入位）────────────────────────
        public static float OverflowTabHeightCached<T>(Rect baseRect, List<T> tabs, float minTabWidth, float maxTabWidth) where T : TabRecord
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (tabs != null)
            {
                int count = tabs.Count;
                int widthBits = BitConverter.SingleToInt32Bits(baseRect.width);
                int minBits = BitConverter.SingleToInt32Bits(minTabWidth);
                int maxBits = BitConverter.SingleToInt32Bits(maxTabWidth);
                bool hit = false;
                float cached = 0f;
                try
                {
                    if (slots == null) slots = new SlotEntry[SlotCount];
                    int h = Mix(count, widthBits, minBits, maxBits) & (SlotCount - 1);
                    SlotEntry s = slots[h];
                    if (s.Valid && s.Count == count && s.WidthBits == widthBits
                        && s.MinBits == minBits && s.MaxBits == maxBits)
                    {
                        hit = true;
                        cached = s.Value;
                    }
                }
                catch (Exception e) {
                    Probe.ReportException(Slot, "G9175", e);
                    ovFaults++;
                }
                if (hit)
                {
                    ovHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return cached;
                }
                // 未命中：调用同一个原函数（这一句永远在我们的 try 之外，异常语义与原版一致）。
                float v = TabDrawer.GetOverflowTabHeight(baseRect, tabs, minTabWidth, maxTabWidth);
                try
                {
                    int h2 = Mix(count, widthBits, minBits, maxBits) & (SlotCount - 1);
                    SlotEntry s2 = slots[h2];
                    s2.Valid = true;
                    s2.Count = count;
                    s2.WidthBits = widthBits;
                    s2.MinBits = minBits;
                    s2.MaxBits = maxBits;
                    s2.Value = v;
                    slots[h2] = s2;
                    if (meter) ModuleProbe.Miss(Slot);
                    ovMisses++;
                }
                catch (Exception e) {
                    Probe.ReportException(Slot, "G9175", e);
                    ovFaults++;
                }
                return v;
            }
            if (meter) ModuleProbe.Miss(Slot);
            return TabDrawer.GetOverflowTabHeight(baseRect, tabs, minTabWidth, maxTabWidth);
        }

        private static int Mix(int a, int b, int c, int d)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)a) * 16777619u;
                h = (h ^ (uint)b) * 16777619u;
                h = (h ^ (uint)c) * 16777619u;
                h = (h ^ (uint)d) * 16777619u;
                return (int)(h & 0x7FFFFFFF);
            }
        }

        // ── 替换体 2：译文查表（失效源 = 语言对象引用 + DevMode）──────────────────
        public static TaggedString TranslateCached(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
                EnsureFresh();
                TaggedString v;
                if (translateCache.TryGetValue(key, out v))
                {
                    trHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return v;
                }
                v = Translator.Translate(key);
                if (translateCache.Count >= TranslateLimit) translateCache.Clear();
                translateCache[key] = v;
                if (meter) ModuleProbe.Miss(Slot);
                trMisses++;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9175", e);
                trFaults++;
                return Translator.Translate(key);
            }
        }

        private static void EnsureFresh()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            if (translateCache == null)
            {
                translateCache = new Dictionary<string, TaggedString>();
                cacheLanguage = lang;
                cacheDevMode = dev;
                return;
            }
            if (ReferenceEquals(lang, cacheLanguage) && dev == cacheDevMode) return;
            translateCache.Clear();
            cacheLanguage = lang;
            cacheDevMode = dev;
        }

        public static void Clear()
        {
            slots = null;
            translateCache = null;
            cacheLanguage = null;
            cacheDevMode = false;
            applied = skipped = faults = ovHits = ovMisses = ovFaults = trHits = trMisses = trFaults = 0;
            lastOverflow = 0;
            lastTranslate = 0;
        }

        public static string Report()
        {
            return "G9175 转译生效=" + applied + "｜跳过=" + skipped + "｜异常=" + faults
                 + "｜上轮替换 溢出高度=" + lastOverflow + " 译文=" + lastTranslate
                 + "｜溢出高度 命中/未命中/异常=" + ovHits + "/" + ovMisses + "/" + ovFaults
                 + "｜译文 命中/未命中/异常=" + trHits + "/" + trMisses + "/" + trFaults;
        }

        // ── 调用点判定 ────────────────────────────────────────────────────────────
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

        private static bool IsGenericOf(MethodInfo callee, MethodInfo open)
        {
            if (callee == null || open == null) return false;
            if (!callee.IsGenericMethod) return false;
            MethodInfo def = callee.GetGenericMethodDefinition();
            if (def == null) return false;
            return def.MetadataToken == open.MetadataToken && Equals(def.Module, open.Module);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 修复：先 IL.Copy 出 pristine 快照（逐条 new CodeInstruction，Core.cs IL.Copy 同款），
            // 一切未命中/计数不符/异常回退都交回这份未改副本；实际改写只落在另一份副本 src 上，
            // 入参指令对象全程不被就地改写。原实现以浅拷贝列表直接改写与入参共享的指令对象，
            // 改写中途的 return 与 catch 会交回半改写流。
            List<CodeInstruction> pristine = IL.Copy(instructions);
            try
            {
                Resolve();
                if (targetMethod == null || openOverflow == null || translateMethod == null) return pristine;
                // 替换函数必须 public：转译后的 call 落在宿主程序集里，跨程序集调 private 成员会被 JIT 拒。
                MethodInfo helperOv = typeof(G9175).GetMethod("OverflowTabHeightCached", BindingFlags.Static | BindingFlags.Public);
                MethodInfo helperTr = typeof(G9175).GetMethod("TranslateCached", BindingFlags.Static | BindingFlags.Public);
                if (helperOv == null || helperTr == null || !helperOv.IsGenericMethodDefinition) return pristine;

                List<CodeInstruction> src = IL.Copy(pristine);
                int totalOv = 0;
                int totalTr = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodInfo callee = src[i].operand as MethodInfo;
                    if (callee == null) continue;
                    if (IsGenericOf(callee, openOverflow)) totalOv++;
                    else if (SameMethod(callee, translateMethod)) totalTr++;
                }
                if (totalOv + totalTr == 0) return pristine;

                int doneOv = 0;
                int doneTr = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodInfo callee = src[i].operand as MethodInfo;
                    if (callee == null) continue;
                    if (IsGenericOf(callee, openOverflow))
                    {
                        Type[] ga = callee.GetGenericArguments();
                        if (ga.Length != 1) return pristine;   // 改写中途回退仍交未改快照，绝不交半改写 src
                        MethodInfo closed = helperOv.MakeGenericMethod(ga);
                        if (closed == null) return pristine;
                        src[i].operand = closed;      // opcode 仍是 call，栈型不变
                        doneOv++;
                    }
                    else if (SameMethod(callee, translateMethod))
                    {
                        src[i].operand = helperTr;
                        doneTr++;
                    }
                }
                // 只要有一处该换没换（或数不对），整份原样交回，绝不半改。
                if (doneOv != totalOv || doneTr != totalTr) return pristine;
                lastOverflow = doneOv;
                lastTranslate = doneTr;
                applied++;
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9175", e);
                faults++;
                return IL.Copy(instructions);   // 新鲜未改副本，绝不交回已部分改写的 src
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
            public readonly List<OpCode> Ops = new List<OpCode>();
            public readonly List<object> Operands = new List<object>();
            public readonly Dictionary<string, int> Named = new Dictionary<string, int>();

            public int Count(string key)
            {
                int c;
                return Named.TryGetValue(key, out c) ? c : 0;
            }
        }

        // 逐指令实读方法体：返回 null 表示解码通过，否则是失败原因。
        private static string ScanIl(MethodBase m, Scan scan)
        {
            if (m == null) return "靶为空";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "IL 字节为空";
            Module module = m.Module;
            if (!EnsureOps()) return "操作码表不可用：" + opsError;
            // 泛型上下文：List<T>::get_Count 这类 MemberRef 的父类型是含方法泛型参数的 TypeSpec（List<!T>），
            
            Type[] gTypeArgs = (m.DeclaringType != null && m.DeclaringType.IsGenericType)
                ? m.DeclaringType.GetGenericArguments() : null;
            Type[] gMethodArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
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

                object operand = null;
                int token = 0;
                if (size == 4)
                    token = il[operandPos] | (il[operandPos + 1] << 8) | (il[operandPos + 2] << 16) | (il[operandPos + 3] << 24);
                try
                {
                    if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
                    {
                        MethodBase callee = module.ResolveMethod(token, gTypeArgs, gMethodArgs);
                        operand = callee;
                        if (callee == null || callee.DeclaringType == null)
                            return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                        string name = callee.DeclaringType.Name + "::" + callee.Name;
                        int seen;
                        scan.Named.TryGetValue(name, out seen);
                        scan.Named[name] = seen + 1;
                    }
                    else if (op.Value == OpCodes.Ldfld.Value || op.Value == OpCodes.Ldsfld.Value
                          || op.Value == OpCodes.Stfld.Value || op.Value == OpCodes.Ldflda.Value)
                    {
                        operand = module.ResolveField(token, gTypeArgs, gMethodArgs);
                    }
                    else if (op.Value == OpCodes.Ldc_R4.Value)
                    {
                        operand = BitConverter.ToSingle(il, operandPos);
                    }
                    else if (op.Value == OpCodes.Ldstr.Value)
                    {
                        operand = module.ResolveString(token);
                    }
                }
                catch (Exception e)
                {
                    return "解析 token 0x" + token.ToString("X8") + " 失败：" + e.GetType().Name
                         + "（泛型上下文 typeArgs=" + (gTypeArgs == null ? "无" : gTypeArgs.Length.ToString())
                         + " methodArgs=" + (gMethodArgs == null ? "无" : gMethodArgs.Length.ToString()) + "）";
                }
                scan.Ops.Add(op);
                scan.Operands.Add(operand);
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count
                     + "，首个不吻合偏移 IL_" + pos.ToString("X4");
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9175 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9175 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(MainTabWindow_Research)) return "G9175 锚点声明类型异常";
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9175 锚点不是方法";
            if (mi.IsStatic) return "G9175 锚点应为实例方法（当前版本 mdStatic=False）";
            if (mi.ReturnType != typeof(void)) return "G9175 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 2) return "G9175 锚点形参数=" + hp.Length + "，要求 2（重载或签名已变）";
            if (hp[0].Name != "rightOutRect" || hp[0].ParameterType != typeof(Rect))
                return "G9175 形参0 期望 Rect rightOutRect，现=" + hp[0].ParameterType.Name + " " + hp[0].Name;
            if (hp[1].Name != "maxTabX" || hp[1].ParameterType != typeof(float))
                return "G9175 形参1 期望 float maxTabX，现=" + hp[1].ParameterType.Name + " " + hp[1].Name;

            if (openOverflow == null) return "G9175 锚点：TabDrawer::GetOverflowTabHeight 泛型定义解析不到";
            if (!openOverflow.IsGenericMethodDefinition || openOverflow.GetGenericArguments().Length != 1)
                return "G9175 锚点：GetOverflowTabHeight 不再是单泛型参数的定义";
            if (translateMethod == null) return "G9175 锚点：Translator::Translate(string) 解析不到";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9175 锚点方法体解码失败：" + err;

            FieldInfo tabsField = AccessTools.Field(typeof(MainTabWindow_Research), "tabs");
            if (tabsField == null || tabsField.IsStatic || !tabsField.FieldType.IsGenericType
                || tabsField.FieldType.GetGenericTypeDefinition() != typeof(List<>))
                return "G9175 锚点：MainTabWindow_Research.tabs 缺失或不再是 List<T>";
            Type tabElem = tabsField.FieldType.GetGenericArguments()[0];

            int overflowSites = 0;
            int translateSites = 0;
            for (int i = 0; i < scan.Ops.Count; i++)
            {
                MethodInfo callee = scan.Operands[i] as MethodInfo;
                if (callee == null) continue;
                if (IsGenericOf(callee, openOverflow))
                {
                    overflowSites++;
                    Type[] ga = callee.GetGenericArguments();
                    if (ga.Length != 1 || ga[0] != tabElem)
                        return "G9175 锚点：调用点泛型实参 != tabs 的元素类型（挂载点已变）";
                    if (i < 4) return "G9175 锚点：GetOverflowTabHeight 调用点前序不足 4 条";
                    if (scan.Ops[i - 4] != OpCodes.Ldarg_0) return "G9175 锚点：调用点前 4 条不是 ldarg.0";
                    FieldInfo f = scan.Operands[i - 3] as FieldInfo;
                    if (f == null || f.Name != "tabs" || f.DeclaringType != typeof(MainTabWindow_Research))
                        return "G9175 锚点：调用点前 3 条不是 ldfld MainTabWindow_Research::tabs";
                    if (scan.Ops[i - 2] != OpCodes.Ldc_R4 || scan.Ops[i - 1] != OpCodes.Ldc_R4)
                        return "G9175 锚点：调用点前 2 条不是两个 ldc.r4（最小/最大页签宽）";
                    float minW = (float)scan.Operands[i - 2];
                    float maxW = (float)scan.Operands[i - 1];
                    if (!(minW > 0f) || !(maxW >= minW))
                        return "G9175 锚点：最小/最大页签宽不合理 " + minW + "/" + maxW;

                    // 键完备性前提：被调用函数本体的输入面只有 tabs.Count、baseRect.width、minTabWidth。
                    Scan os = new Scan();
                    string err2 = ScanIl(callee, os);
                    if (err2 != null) return "G9175 被调用函数方法体解码失败：" + err2;
                    int rectReads = 0;
                    int rectWidth = 0;
                    for (int k = 0; k < os.Ops.Count; k++)
                    {
                        MethodBase inner = os.Operands[k] as MethodBase;
                        if (inner == null || inner.DeclaringType != typeof(Rect)) continue;
                        rectReads++;
                        if (inner.Name == "get_width") rectWidth++;
                    }
                    if (rectWidth != 1 || rectReads != 1)
                        return "G9175 键完备性前提变了：GetOverflowTabHeight 对 Rect 的读取不再只有一次 get_width（实读 "
                             + rectReads + " 次，其中 get_width " + rectWidth + " 次）";
                    if (os.Count("Mathf::CeilToInt") != 1)
                        return "G9175 键完备性前提变了：GetOverflowTabHeight 不再恰好一次 Mathf::CeilToInt";
                }
                else if (SameMethod(callee, translateMethod))
                {
                    translateSites++;
                }
            }
            if (overflowSites < 1) return "G9175 锚点：DrawRightRect 内已无 GetOverflowTabHeight 调用（结构已变）";
            if (translateSites != 1) return "G9175 锚点：Translator::Translate 调用=" + translateSites + "，要求 1";

            // ── 替换函数签名逐字核 ──
            MethodInfo helperOv = null;
            foreach (MethodInfo h in typeof(G9175).GetMethods(BindingFlags.Static | BindingFlags.Public))
            {
                if (h.Name == "OverflowTabHeightCached" && h.IsGenericMethodDefinition) { helperOv = h; break; }
            }
            if (helperOv == null) return "G9175 替换函数 OverflowTabHeightCached<T> 缺失";
            ParameterInfo[] ovp = helperOv.GetParameters();
            if (ovp.Length != 4 || ovp[0].ParameterType != typeof(Rect)
                || !ovp[1].ParameterType.IsGenericType || ovp[1].ParameterType.GetGenericTypeDefinition() != typeof(List<>)
                || ovp[2].ParameterType != typeof(float) || ovp[3].ParameterType != typeof(float)
                || helperOv.ReturnType != typeof(float))
                return "G9175 替换函数 OverflowTabHeightCached 签名与宿主被替换者不一致";
            if (helperOv.GetGenericArguments()[0].BaseType != typeof(TabRecord))
                return "G9175 替换函数 OverflowTabHeightCached 的 T 约束不再是 TabRecord";
            MethodInfo helperTr = typeof(G9175).GetMethod("TranslateCached", new Type[] { typeof(string) });
            if (helperTr == null || helperTr.ReturnType != ((MethodInfo)translateMethod).ReturnType)
                return "G9175 替换函数 TranslateCached 缺失或返回类型与宿主不一致";

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            if (scan.Count("MainTabWindow_Research::ListProjects") != 1)
                return "G9175 负对照失守：本方法应当恰好调用一次 ListProjects（现="
                     + scan.Count("MainTabWindow_Research::ListProjects") + "）";
            if (AccessTools.Method(typeof(MainTabWindow_Research), "DrawRightRectZZZ9175",
                    new Type[] { typeof(Rect), typeof(float) }) != null)
                return "G9175 负对照失败：编造方法名竟然解析到了（判据空转）";
            return null;
        }
    }
}
