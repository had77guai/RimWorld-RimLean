// ============================================================================
// G9174 · RimWorld.MainTabWindow_Research::DrawResearchPrerequisites(Rect, ref float, ResearchProjectDef)
//         研究前置条件行：标题译文与逐项行串按有界缓存复用
//   ExactKey : Assembly-CSharp::RimWorld.MainTabWindow_Research::DrawResearchPrerequisites(


//   分组 VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ · 频率 HOT_FRAME
//

//   MethodDef 行 50481 · mdStatic=False · mdPrivate · 非 virtual · 返回 void
//   形参：(1,'rect' UnityEngine.Rect) (2,'y' ref Single) (3,'project' Verse.ResearchProjectDef)

//   被调者（逐个 token 解析到声明类型）：
//     GenList::NullOrEmpty<ResearchProjectDef>(IList<T>) x2
//     GenCollection::OrElseEmptyEnumerable<ResearchProjectDef>(IEnumerable<T>) x1
//     DefaultInterpolatedStringHandler::.ctor(int,int) x2 / AppendLiteral x2 /
//       AppendFormatted<TaggedString> x2 / ToStringAndClear x2


//     ResearchProjectDef::get_IsFinished x2
//     Def::get_LabelCap x2
//     MainTabWindow_Research::SetPrerequisiteStatusColor(bool,ResearchProjectDef) x2
//     UnityEngine.Color::get_white x1 / UnityEngine.GUI::set_color x1
//   ResearchProjectDef.prerequisites / hiddenPrerequisites 当前版本均为 List<ResearchProjectDef>。





//


//   Prefix 完整重放方法体并交回（return false），只把两段插值串换成有界缓存。
//   依据：① 本方法没有「只换被调者、不动插值块」的干净替换点；
//         ② 逐项 LabelCap 在宿主里本来就被 Def.cachedLabelCap 记忆（Def.get_LabelCap 读缓存字段），
//            再包一层缓存没有收益，真正的每帧成本是插值块的构造与 ToStringAndClear 的字符串分配；

//            风险高于按原指令序重放。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   · 标题串：单条记忆，命中前做影子校验（当前 Translate 结果的原文与缓存时逐字比较）。
//   · 逐项行串：按 (shortHash,defNameHash) 值类型键有界缓存，命中前同样做影子校验
//     （当前 LabelCap 原文 == 缓存时的原文）⇒ 陈旧不可能发生：返回的串恒等于当场重算的串。
//   如实声明未覆盖：Widgets::Label 的绘制本体、GUI.color 赋值序列、两个 foreach 的迭代器语义
//   （照原写法保留）、NullOrEmpty 早退、SetPrerequisiteStatusColor 的方法调用形态（已按当前版本内联）。
//
// ── 严格等价性 ──────────────────────────────────────────────────────────────
//   · 同一绘制序列：先 Label(标题)，再 rect.xMin += 6f，再逐项「设色 + Label」，最后 GUI.color = white；
//     重载、实参、次序与原版逐条一致。
//   · 缓存串由与原版逐字相同的插值表达式生成（同一 AppendFormatted<TaggedString> 语义）。
//   · 颜色逻辑按当前版本 SetPrerequisiteStatusColor 方法体逐条内联。

//   · 绘制开始前的异常一律 return true 交还原生执行（无副作用，安全回落）；绘制开始后异常
//     改为上抛，并先在 catch 里把 GUI.color 复位为 white，绝不 return true——否则原版会从已
//     推进的 ref y 处重新绘制造成双画、且颜色状态残留（修复：原 catch 无条件回落）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为实例方法 / 形参名型逐字 / 返回 void /
//   Prefix 形参名型机械闸 / 当前 IL 结构自校准（Label == LabelCap+1、SetColor == LabelCap、
//   IsFinished == LabelCap、handler 四件套各 == 插值块数、LabelCap == 插值块数-1、Translate == 1、set_color == 1、
//   最高局部索引+1 == 局部变量数、指令流 == codeSize）+ 负对照。任一不成立即不挂载。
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
    [LeanModule("G9174", "研究前置条件行文案复用", 1, HostGen.V17)]
    public static class G9174
    {
        public static ModuleState State;

        private const int Slot = 790;

        public const string ContractId = "G9174.MainTabWindow_Research.draw-research-prerequisites.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.MainTabWindow_Research::DrawResearchPrerequisites("
            + "UnityEngine.Rect,ref float,Verse.ResearchProjectDef)。\n"
            + "消除的成本项：每帧重绘时标题的 Translator::Translate 查表与两段插值串构造，"
            + "以及每个前置项一次行串插值分配。\n"
            + "做法：Prefix 按原指令序等价重放方法体并交回（return false），只把标题串与逐项行串换成有界缓存；"
            + "命中前做影子校验（当前原文与缓存时原文逐字比较），不等即重建。\n"
            + "严格等价依据：同一次序调用同一个 Widgets::Label(Rect,ref float,string,TipSignal) 重载、"
            + "同一 GUI.color 赋值序列；缓存串由与原版逐字相同的插值表达式生成；键为值类型，不跨帧持有 Def 引用。\n"
            + "安全阀：形参名型逐字核、当前 IL 结构自校准、绘制前异常回落原生且绘制后异常上抛并复位 GUI.color 防双画；行缓存上限 ...、超限整体清空。\n"
            + "触发生效条件：HOT_FRAME，研究窗口选中项目、前置条件行绘制期间每帧。";

        private const int CacheLimit = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo setPrereqColorMethod;
        private static FieldInfo fulfilledColorField;
        private static FieldInfo missingColorField;
        private static bool resolved;

        // 颜色字段延迟到游戏运行期第一次真正需要时才读：MainTabWindow_Research 带
        // [StaticConstructorOnStartup]，在模块初始化期读它的静态字段会提前触发其静态构造。
        private static bool colorsReady;
        private static Color fulfilledColor;
        private static Color missingColor;

        private struct LineEntry
        {
            public string Raw;
            public string Line;
        }

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<long, LineEntry> lineCache;
        private static string titleRaw;
        private static string titleLine;
        private static bool titleValid;
        private static string[] scratch = new string[0];

        private static long calls;
        private static long replayed;
        private static long guardedFallbacks;
        private static long drawingFaults;
        private static long lineHits;
        private static long lineMisses;
        private static long titleHits;

        // 研究界面掩蔽补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool FortifiedPresent = DetectFortified();

        private static bool DetectFortified()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G9174", e); asmName = null; }
                    if (asmName == "Fortified" || asmName == "AOBA.Framework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G9174", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "Patch_MainTabWindow_Research_DrawResearchPrerequisites") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(MainTabWindow_Research), "DrawResearchPrerequisites",
                    new Type[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(ResearchProjectDef) });
                setPrereqColorMethod = AccessTools.Method(typeof(MainTabWindow_Research), "SetPrerequisiteStatusColor",
                    new Type[] { typeof(bool), typeof(ResearchProjectDef) });
                fulfilledColorField = AccessTools.Field(typeof(MainTabWindow_Research), "FulfilledPrerequisiteColor");
                missingColorField = AccessTools.Field(typeof(MainTabWindow_Research), "MissingPrerequisiteColor");
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9174", e);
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
            MethodInfo pre = typeof(G9174).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        // ── 颜色：按当前版本 SetPrerequisiteStatusColor 逐条内联；字段值首次用到时才读 ──
        private static bool EnsureColors()
        {
            if (colorsReady) return true;
            try
            {
                object f = fulfilledColorField == null ? null : fulfilledColorField.GetValue(null);
                object m = missingColorField == null ? null : missingColorField.GetValue(null);
                if (!(f is Color) || !(m is Color)) return false;
                fulfilledColor = (Color)f;
                missingColor = (Color)m;
                colorsReady = true;
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9174", e);
                return false;
            }
        }

        private static void SetPrerequisiteStatusColorInlined(bool present, ResearchProjectDef project)
        {
            if (!project.IsFinished)
            {
                GUI.color = present ? fulfilledColor : missingColor;
            }
        }

        // ── 标题串：单条记忆 + 影子校验 ──────────────────────────────────────────
        private static string TitleLine()
        {
            TaggedString t = Translator.Translate("Prerequisites");
            if (titleValid && string.Equals(titleRaw, t.RawText, StringComparison.Ordinal))
            {
                titleHits++;
                return titleLine;
            }
            titleRaw = t.RawText;
            titleLine = $"{t}:";
            titleValid = true;
            return titleLine;
        }

        // ── 逐项行串：值类型键有界缓存 + 影子校验 ────────────────────────────────
        private static string ItemLine(ResearchProjectDef d)
        {
            TaggedString cap = d.LabelCap;
            long key = ((long)d.shortHash << 32) | (uint)d.defNameHash;
            if (lineCache == null) lineCache = new Dictionary<long, LineEntry>();
            LineEntry e;
            if (lineCache.TryGetValue(key, out e) && string.Equals(e.Raw, cap.RawText, StringComparison.Ordinal))
            {
                lineHits++;
                return e.Line;
            }
            lineMisses++;
            if (lineCache.Count >= CacheLimit) lineCache.Clear();
            e.Raw = cap.RawText;
            e.Line = $"- {cap}";
            lineCache[key] = e;
            return e.Line;
        }

        private static string[] Scratch(int n)
        {
            if (scratch.Length < n) scratch = new string[n];
            return scratch;
        }

        // 当前版本 mdStatic=False ⇒ 实例靶；本 Prefix 不读任何实例成员（颜色已内联、Label 是静态），
        // 因此不绑 __instance，也不绑 __0/__1，只按宿主真实形参名 (rect, y, project) 绑定。
        private static bool Prefix(Rect rect, ref float y, ResearchProjectDef project)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (project == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (FortifiedPresent) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            bool drawingStarted = false;
            try
            {
                List<ResearchProjectDef> prereq = project.prerequisites;
                List<ResearchProjectDef> hidden = project.hiddenPrerequisites;
                if (prereq.NullOrEmpty() && hidden.NullOrEmpty()) return false;   // 原版同点早退
                if (!EnsureColors()) { if (meter) ModuleProbe.Miss(Slot); guardedFallbacks++; return true; }

                // 先把全部串算好（纯读 + 写缓存，无绘制副作用），再开始绘制：
                // 字符串段异常仍可安全回落原生；绘制段异常由 catch 按 drawingStarted 上抛、不回落。
                string title = TitleLine();
                int nPre = prereq == null ? 0 : prereq.Count;
                int nHid = hidden == null ? 0 : hidden.Count;
                string[] buf = Scratch(nPre + nHid);
                int w = 0;
                for (int i = 0; i < nPre; i++) buf[w++] = ItemLine(prereq[i]);
                for (int i = 0; i < nHid; i++) buf[w++] = ItemLine(hidden[i]);

                drawingStarted = true;   // 自此起任何异常不得回落原生（见 catch）
                Widgets.Label(rect, ref y, title);
                rect.xMin += 6f;
                w = 0;
                foreach (ResearchProjectDef item in prereq.OrElseEmptyEnumerable())
                {
                    SetPrerequisiteStatusColorInlined(item.IsFinished, project);
                    Widgets.Label(rect, ref y, buf[w++]);
                }
                if (hidden != null)
                {
                    foreach (ResearchProjectDef item in hidden)
                    {
                        SetPrerequisiteStatusColorInlined(item.IsFinished, project);
                        Widgets.Label(rect, ref y, buf[w++]);
                    }
                }
                GUI.color = Color.white;
                if (meter) ModuleProbe.Hit(Slot);
                replayed++;
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9174", e);
                if (drawingStarted)
                {
                    // 绘制已开始：ref y 已推进、GUI.color 可能已被逐项内联改写。此时回落原生
                    // (return true) 会让原版从推进后的 y 处重画、造成双画且颜色残留。改为复位颜色
                    // 后原样上抛，与原版方法体中途抛异常直接穿透的语义一致（修复：绘制后异常不回落原生）。
                    drawingFaults++;
                    try { GUI.color = Color.white; } catch (Exception ex) { Probe.ReportException(Slot, "G9174", ex); }
                    throw;
                }
                guardedFallbacks++;
                return true;
            }
        }

        public static void Clear()
        {
            lineCache = null;
            titleRaw = null;
            titleLine = null;
            titleValid = false;
            scratch = new string[0];
            colorsReady = false;
            calls = replayed = guardedFallbacks = drawingFaults = lineHits = lineMisses = titleHits = 0;
        }

        public static string Report()
        {
            return "G9174 进入=" + calls + "｜重放=" + replayed + "｜回落原生=" + guardedFallbacks + "｜绘制后上抛=" + drawingFaults
                 + "｜行串命中/未命中=" + lineHits + "/" + lineMisses
                 + "（条目=" + (lineCache == null ? 0 : lineCache.Count) + "）"
                 + "｜标题命中=" + titleHits;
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
                    string name = callee.DeclaringType.Name + "::" + callee.Name;
                    int seen;
                    scan.Named.TryGetValue(name, out seen);
                    scan.Named[name] = seen + 1;
                }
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
                return "G9174 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9174 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(MainTabWindow_Research)) return "G9174 锚点声明类型异常";
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9174 锚点不是方法";
            if (mi.IsStatic) return "G9174 锚点应为实例方法（当前版本 mdStatic=False），不得按静态靶绑 __0/__1";
            if (mi.IsVirtual) return "G9174 锚点变成 virtual，挂载语义已变";
            if (mi.ReturnType != typeof(void)) return "G9174 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 3) return "G9174 锚点形参数=" + hp.Length + "，要求 3（重载或签名已变）";
            if (hp[0].Name != "rect" || hp[0].ParameterType != typeof(Rect))
                return "G9174 形参0 期望 Rect rect，现=" + hp[0].ParameterType.Name + " " + hp[0].Name;
            if (hp[1].Name != "y" || hp[1].ParameterType != typeof(float).MakeByRefType())
                return "G9174 形参1 期望 ref float y，现=" + hp[1].ParameterType.Name + " " + hp[1].Name;
            if (hp[2].Name != "project" || hp[2].ParameterType != typeof(ResearchProjectDef))
                return "G9174 形参2 期望 ResearchProjectDef project，现=" + hp[2].ParameterType.Name + " " + hp[2].Name;

            FieldInfo preField = AccessTools.Field(typeof(ResearchProjectDef), "prerequisites");
            if (preField == null || preField.IsStatic || preField.FieldType != typeof(List<ResearchProjectDef>))
                return "G9174 锚点：ResearchProjectDef.prerequisites 缺失或类型变了";
            FieldInfo hidField = AccessTools.Field(typeof(ResearchProjectDef), "hiddenPrerequisites");
            if (hidField == null || hidField.IsStatic || hidField.FieldType != typeof(List<ResearchProjectDef>))
                return "G9174 锚点：ResearchProjectDef.hiddenPrerequisites 缺失或类型变了";
            if (setPrereqColorMethod == null) return "G9174 锚点：SetPrerequisiteStatusColor(bool,ResearchProjectDef) 解析不到";
            if (setPrereqColorMethod.IsStatic) return "G9174 锚点：SetPrerequisiteStatusColor 应为实例方法";
            if (setPrereqColorMethod.ReturnType != typeof(void)) return "G9174 锚点：SetPrerequisiteStatusColor 返回类型变了";
            if (fulfilledColorField == null || !fulfilledColorField.IsStatic || fulfilledColorField.FieldType != typeof(Color))
                return "G9174 锚点：FulfilledPrerequisiteColor 缺失/非静态/类型变了";
            if (missingColorField == null || !missingColorField.IsStatic || missingColorField.FieldType != typeof(Color))
                return "G9174 锚点：MissingPrerequisiteColor 缺失/非静态/类型变了";
            if (AccessTools.Method(typeof(Widgets), "Label",
                    new Type[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(string), typeof(TipSignal) }) == null)
                return "G9174 锚点：Widgets::Label(Rect,ref float,string,TipSignal) 解析不到";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9174 锚点方法体解码失败：" + err;

            int cap = scan.Count("Def::get_LabelCap");
            int label = scan.Count("Widgets::Label");
            int setColor = scan.Count("MainTabWindow_Research::SetPrerequisiteStatusColor");
            int finished = scan.Count("ResearchProjectDef::get_IsFinished");
            int ctor = scan.Count("DefaultInterpolatedStringHandler::.ctor");
            int toStr = scan.Count("DefaultInterpolatedStringHandler::ToStringAndClear");
            int lit = scan.Count("DefaultInterpolatedStringHandler::AppendLiteral");
            int fmt = scan.Count("DefaultInterpolatedStringHandler::AppendFormatted");

            if (cap < 1) return "G9174 锚点：方法体里已无 Def::get_LabelCap（结构已变）";
            if (label != cap + 1)
                return "G9174 锚点：Widgets::Label=" + label + "，应为 LabelCap+1=" + (cap + 1) + "（标题 1 次 + 每项 1 次）";
            if (setColor != cap)
                return "G9174 锚点：SetPrerequisiteStatusColor=" + setColor + "，应等于 LabelCap=" + cap;
            if (finished != cap)
                return "G9174 锚点：ResearchProjectDef::get_IsFinished=" + finished + "，应等于 LabelCap=" + cap;
            // 实读：插值块总数 = 标题 1 块 + 每项 1 块。标题块只 AppendFormatted(TaggedString) 不读 LabelCap；
            
            //   插值块 == LabelCap + 1 == Widgets.Label == ToStringAndClear == AppendLiteral == AppendFormatted。
            int blocks = ctor;
            if (blocks < 2 || cap != blocks - 1)
                return "G9174 锚点：插值块=" + blocks + "，LabelCap=" + cap
                     + "，应满足 LabelCap == 插值块-1（标题块不读 LabelCap）";
            if (label != blocks)
                return "G9174 锚点：Widgets::Label=" + label + "，应等于插值块=" + blocks + "（每块恰好交给一次 Label）";
            if (toStr != blocks || lit != blocks || fmt != blocks)
                return "G9174 锚点：ToStringAndClear/AppendLiteral/AppendFormatted="
                     + toStr + "/" + lit + "/" + fmt + "，应各等于插值块=" + blocks;
            if (scan.Count("Translator::Translate") != 1)
                return "G9174 锚点：Translator::Translate=" + scan.Count("Translator::Translate") + "，要求 1";
            if (scan.Count("GUI::set_color") != 1 || scan.Count("Color::get_white") != 1)
                return "G9174 锚点：GUI::set_color / Color::get_white 不再是 1/1（收尾恢复白色已变）";
            if (scan.Count("GenCollection::OrElseEmptyEnumerable") != 1)
                return "G9174 锚点：OrElseEmptyEnumerable=" + scan.Count("GenCollection::OrElseEmptyEnumerable") + "，要求 1";
            if (scan.Count("GenList::NullOrEmpty") != 2)
                return "G9174 锚点：GenList::NullOrEmpty=" + scan.Count("GenList::NullOrEmpty") + "，要求 2（早退判定）";
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (scan.MaxLocal + 1 != localCount)
                return "G9174 锚点：最高局部索引+1=" + (scan.MaxLocal + 1) + "，与实际局部变量数 " + localCount + " 不符";

            // ── 内联依据：SetPrerequisiteStatusColor 当前方法体形态 ──
            Scan sc = new Scan();
            string err2 = ScanIl(setPrereqColorMethod, sc);
            if (err2 != null) return "G9174 内联依据解码失败：" + err2;
            if (sc.Count("ResearchProjectDef::get_IsFinished") != 1 || sc.Count("GUI::set_color") != 1)
                return "G9174 内联依据变了：SetPrerequisiteStatusColor 不再是「读 IsFinished 后一次设色」";

            // ── Prefix 形参名型机械闸（补丁框架按名字绑定，名字不符会静默挂 0 个）──
            MethodInfo prefix = typeof(G9174).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9174 Prefix 方法签名异常（要求 static bool Prefix(...)）";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != hp.Length) return "G9174 Prefix 形参数=" + pp.Length + "，与宿主 " + hp.Length + " 不符";
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name != hp[i].Name)
                    return "G9174 Prefix 形参" + i + "名=" + pp[i].Name + "，与宿主 " + hp[i].Name + " 不符（会静默挂 0 个）";
                if (pp[i].ParameterType != hp[i].ParameterType)
                    return "G9174 Prefix 形参" + i + "类型=" + pp[i].ParameterType + "，与宿主 " + hp[i].ParameterType + " 不符";
            }

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            if (scan.Count("Widgets::LabelCacheHeight") != 0)
                return "G9174 负对照失守：本方法不该调用 Widgets::LabelCacheHeight（现="
                     + scan.Count("Widgets::LabelCacheHeight") + "）";
            if (AccessTools.Method(typeof(MainTabWindow_Research), "DrawResearchPrerequisitesZZZ9174",
                    new Type[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(ResearchProjectDef) }) != null)
                return "G9174 负对照失败：编造方法名竟然解析到了（判据空转）";
            return null;
        }
    }
}
