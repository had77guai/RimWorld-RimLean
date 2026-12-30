// ============================================================================



//


//   局部变量 3 个: V0 float, V1 float, V2 UnityEngine.Rect（取自本方法自己的 LocalVarSig）
















//   调用点合计 11 = get_LabelCap 1 + op_Implicit 1 + CalcSize 1 + get_Icon 1 + op_Inequality 1
//                   + get_Count 1 + Mathf::Max 2 + set_width 1 + get_LineHeight 1 + set_height 1

//     ⇒ 同一帧里同一个 IdeoPresetDef 的矩形至少被求两次，而它每帧都不变。
//

//   (b) Verse.Text::CalcSize 做一次真实文本测量（内部 GUIStyle.CalcSize 原生调用）。
// 机制：Prefix 查「按 IdeoPresetDef 的字典」；命中即写 __result 并 return false 跳过原体。
//   未命中就 return true 让原体照常算，Postfix 把原体算出的 Rect 原样存进缓存（绝不自己重算几何）。
// 失效面：Text.Font / Text.Anchor / Text.WordWrap / Prefs.UIScale /
//   LanguageDatabase.activeLanguage 任一变化 ⇒ 整体清空重建。
//   （LabelCap 随语言变；CalcSize 与 LineHeight 随字体样式、对齐、换行、缩放变。）
// Dev 模式旁路；字典有硬上限，超限即清空，内存有界。
// 严格等价：命中返回的是原体在同一组失效面上亲自算出的值；未命中、旁路、异常一律走原体。
// 安全阀：Gate.CanUse 为假、ideo 为 null、Dev 模式、任何异常 ⇒ return true 交还原生执行。
// ============================================================================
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
    [LeanModule("G9123", "意象预设图标矩形缓存", 1, HostGen.V17)]
    public static class G9123
    {
        public static ModuleState State;
        private const int Slot = 659;
        // ★ RimLean 探针：Slot=清单第662行，计数约定（Entered 入口 / guard 记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。

        public const string ContractId = "G9123.GUI.rectforideo-cache.v1";

        public const string ContractDescription =
            "挂 RimWorld.Page_ChooseIdeoPreset::RectForIdeo(IdeoPresetDef)@0x0600BF9B（Prefix + Postfix）。\n" +
            "消除的成本：每次调用都做 Def::get_LabelCap -> TaggedString::op_Implicit（string 分配）-> Text::CalcSize（文本测量）。\n" +
            "做法：按 IdeoPresetDef 缓存原体算出的 Rect；命中即写 __result 并跳体；未命中让原体照常算，Postfix 原样存回。\n" +
            "失效面：Text.Font / Text.Anchor / Text.WordWrap / Prefs.UIScale / LanguageDatabase.activeLanguage 任一变化即整体清空。\n" +
            "等价依据：命中值是原体在同一失效面上亲自算出的值，绝不自行重算几何；异常一律 return true 回落原生执行。";

        // 字典硬上限：超出即清空（有界正面缓存，绝不无限增长）。
        private const int MaxEntries = 1024;

        private sealed class PresetRefComparer : IEqualityComparer<IdeoPresetDef>
        {
            public static readonly PresetRefComparer Instance = new PresetRefComparer();

            public bool Equals(IdeoPresetDef a, IdeoPresetDef b)
            {
                return ReferenceEquals(a, b);
            }

            public int GetHashCode(IdeoPresetDef preset)
            {
                return preset == null ? 0 : RuntimeHelpers.GetHashCode(preset);
            }
        }

        private static readonly Dictionary<IdeoPresetDef, Rect> Cache =
            new Dictionary<IdeoPresetDef, Rect>(64, PresetRefComparer.Instance);

        private static MethodInfo targetMethod;
        private static FieldInfo languageField;
        private static PropertyInfo languageProperty;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long bypassed;
        private static long fallbacks;

        private static bool pendingStore;
        private static IdeoPresetDef pendingKey;

        private static bool genValid;
        private static int genFont;
        private static int genAnchor;
        private static int genWordWrap;
        private static float genScale;
        private static object genLanguage;

        private static OpCode[] opTable;

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                targetMethod = AccessTools.Method(typeof(Page_ChooseIdeoPreset), "RectForIdeo",
                    new Type[] { typeof(IdeoPresetDef) });
                Type langType = AccessTools.TypeByName("Verse.LanguageDatabase");
                if (langType != null)
                {
                    languageField = langType.GetField("activeLanguage",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (languageField == null)
                        languageProperty = langType.GetProperty("activeLanguage",
                            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                resolved = targetMethod != null && (languageField != null || languageProperty != null);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9123", e);
                targetMethod = null;
                languageField = null;
                languageProperty = null;
                resolved = false;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9123).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9123).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        private static object ReadLanguage()
        {
            try
            {
                if (languageField != null) return languageField.GetValue(null);
                if (languageProperty != null) return languageProperty.GetValue(null, null);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9123", e);
                return null;
            }
            return null;
        }

        // 失效面同步：任一输入变化即整体清空重建。
        private static void SyncGeneration()
        {
            int font = (int)Text.Font;
            int anchor = (int)Text.Anchor;
            int wrap = Text.WordWrap ? 1 : 0;
            float scale = Prefs.UIScale;
            object lang = ReadLanguage();
            if (genValid && font == genFont && anchor == genAnchor && wrap == genWordWrap
                && scale == genScale && ReferenceEquals(lang, genLanguage))
                return;
            if (Cache.Count > 0) Cache.Clear();
            genFont = font;
            genAnchor = anchor;
            genWordWrap = wrap;
            genScale = scale;
            genLanguage = lang;
            genValid = true;
        }

        // 形参名必须与宿主逐字一致：Harmony 按名字绑定，名字不符会静默挂 0 个。
        private static bool Prefix(IdeoPresetDef ideo, ref Rect __result)
        {
            pendingStore = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                
                if (ideo == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (Prefs.DevMode) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                SyncGeneration();
                Rect cached;
                if (Cache.TryGetValue(ideo, out cached))
                {
                    __result = cached;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                pendingKey = ideo;
                pendingStore = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9123", e);
                fallbacks++;
                pendingStore = false;
                return true;
            }
        }

        // 只把原体算出的值写回缓存：不写 __result、不碰任何宿主状态。
        private static void Postfix(IdeoPresetDef ideo, ref Rect __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!pendingStore) return;
            pendingStore = false;
            try
            {
                if (!ReferenceEquals(ideo, pendingKey)) return;
                pendingKey = null;
                if (Cache.Count >= MaxEntries) Cache.Clear();
                Cache[ideo] = __result;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9123", e);
                fallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9123 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9123 目标方法缺失：RimWorld.Page_ChooseIdeoPreset::RectForIdeo(IdeoPresetDef)";
            if (targetMethod.IsStatic)
                return "G9123 目标极性错误：RectForIdeo 应为实例方法";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9123 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(Rect))
                return "G9123 目标返回类型异常：" + mi.ReturnType;
            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 1 || hostParams[0].ParameterType != typeof(IdeoPresetDef))
                return "G9123 目标签名异常：要求 (IdeoPresetDef)";
            if (languageField == null && languageProperty == null)
                return "G9123 失效面成员缺失：Verse.LanguageDatabase.activeLanguage";

            MethodInfo pre = typeof(G9123).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9123 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 2
                || pp[0].ParameterType != typeof(IdeoPresetDef)
                || pp[1].ParameterType != typeof(Rect).MakeByRefType())
                return "G9123 Prefix 签名异常：要求 bool Prefix(IdeoPresetDef ideo, ref Rect __result)";
            if (pp[0].Name != hostParams[0].Name)
                return "G9123 Prefix 形参名 '" + pp[0].Name + "' 与宿主 '" + hostParams[0].Name
                    + "' 不符（Harmony 按名绑定，会静默挂 0 个）";
            MethodInfo post = typeof(G9123).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null)
                return "G9123 Postfix 方法缺失";
            ParameterInfo[] po = post.GetParameters();
            if (post.ReturnType != typeof(void) || po.Length != 3
                || po[0].ParameterType != typeof(IdeoPresetDef)
                || po[1].ParameterType != typeof(Rect).MakeByRefType()
                || po[2].ParameterType != typeof(bool) || po[2].Name != "__runOriginal")
                return "G9123 Postfix 签名异常：要求 Postfix(IdeoPresetDef ideo, ref Rect __result, bool __runOriginal)";
            if (po[0].Name != hostParams[0].Name)
                return "G9123 Postfix 形参名 '" + po[0].Name + "' 与宿主 '" + hostParams[0].Name + "' 不符";

            List<Insn> body;
            string why;
            if (!TryDecode(mi, out body, out why))
                return "G9123 RectForIdeo IL 解码失败：" + why;
            if (body.Count < 2)
                return "G9123 RectForIdeo 指令数=" + body.Count + "，过短（方法形态已变）";

            MethodBody mb = mi.GetMethodBody();
            IList<LocalVariableInfo> locals = mb != null ? mb.LocalVariables : null;
            if (locals == null || locals.Count != 3)
                return "G9123 局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求 3";
            if (locals[0].LocalType != typeof(float) || locals[1].LocalType != typeof(float)
                || locals[2].LocalType != typeof(Rect))
                return "G9123 局部变量类型异常：" + locals[0].LocalType + "/" + locals[1].LocalType + "/" + locals[2].LocalType;
            int rectLocal = -1;
            for (int i = 0; i < locals.Count; i++)
                if (locals[i].LocalType == typeof(Rect)) { rectLocal = i; break; }
            if (rectLocal < 0)
                return "G9123 局部变量里没有 Rect 槽（方法形态已变）";

            if (body[body.Count - 1].Op != OpCodes.Ret)
                return "G9123 末条指令不是 ret";
            Insn tail = body[body.Count - 2];
            if (!IsLoadLocal(tail) || LocalIndex(tail) != rectLocal)
                return "G9123 末条 ret 之前不是 ldloc 取 Rect 槽 V" + rectLocal + "（返回形态已变）";

            // 锚点订正（旧期望 -> 实测值 -> 依据）：
            
            
            
            
            
            
            //     所以「紧邻」是错判据，正确判据是：每条 setter 各自找到一个未被别处共用、
            
            int initRect = 0;
            int widthSets = 0;
            int heightSets = 0;
            int addrPushes = 0;
            HashSet<int> usedAddr = new HashSet<int>();
            for (int i = 0; i < body.Count; i++)
            {
                Insn cur = body[i];
                if (IsLoadLocalAddr(cur) && LocalIndex(cur) == rectLocal) addrPushes++;
                if (cur.Op == OpCodes.Initobj && cur.Token != 0 && ResolveTypeName(mi.Module, cur.Token) == "UnityEngine.Rect")
                {
                    initRect++;
                    if (i == 0 || !IsLoadLocalAddr(body[i - 1]) || LocalIndex(body[i - 1]) != rectLocal)
                        return "G9123 initobj Rect 之前不是 ldloca V" + rectLocal + "（矩形初始化形态已变）";
                }
                if (cur.Op != OpCodes.Call) continue;
                string callee = ResolveMethodName(mi.Module, cur.Token);
                if (callee != "set_width" && callee != "set_height") continue;
                int push = -1;
                for (int k = i - 1; k >= 0; k--)
                {
                    if (IsLoadLocalAddr(body[k]) && LocalIndex(body[k]) == rectLocal) { push = k; break; }
                    if (DiscardsStack(body[k])) break;
                }
                if (push < 0)
                    return "G9123 " + callee + " 之前找不到可用的 ldloca V" + rectLocal + "（矩形写入形态已变）";
                if (usedAddr.Contains(push))
                    return "G9123 " + callee + " 与另一处写入共用同一个 ldloca V" + rectLocal + "（形态已变）";
                usedAddr.Add(push);
                for (int k = push + 1; k < i; k++)
                {
                    if (DiscardsStack(body[k]) || IsControlFlow(body[k]))
                        return "G9123 " + callee + " 与其 ldloca V" + rectLocal + " 之间出现 " + body[k].Op.Name
                            + "（地址可能已被丢弃或被跳转绕过）";
                }
                if (callee == "set_width") widthSets++;
                else heightSets++;
            }
            if (initRect != 1)
                return "G9123 initobj Rect 次数=" + initRect + "，要求 1";
            if (widthSets != 1 || heightSets != 1)
                return "G9123 set_width=" + widthSets + " / set_height=" + heightSets + "，要求各 1";
            if (addrPushes != 1 + widthSets + heightSets)
                return "G9123 ldloca V" + rectLocal + " 次数=" + addrPushes
                    + "，要求 1+set_width+set_height=" + (1 + widthSets + heightSets);

            int nLabel = CountCalls(mi.Module, body, "get_LabelCap", "Def");
            int nImpl = CountCalls(mi.Module, body, "op_Implicit", "TaggedString");
            int nCalc = CountCalls(mi.Module, body, "CalcSize", "Text");
            int nIcon = CountCalls(mi.Module, body, "get_Icon", "IdeoPresetDef");
            int nIneq = CountCalls(mi.Module, body, "op_Inequality", null);
            int nMemes = CountCalls(mi.Module, body, "get_Count", typeof(List<>).Name);
            int nMax = CountCalls(mi.Module, body, "Max", "Mathf");
            int nWidth = CountCalls(mi.Module, body, "set_width", "Rect");
            int nHeight = CountCalls(mi.Module, body, "set_height", "Rect");
            int nLine = CountCalls(mi.Module, body, "get_LineHeight", "Text");

            if (nLabel != 1) return "G9123 锚点失败：Def::get_LabelCap 调用数=" + nLabel + "，要求 1";
            if (nImpl != 1) return "G9123 锚点失败：TaggedString::op_Implicit 调用数=" + nImpl + "，要求 1";
            if (nCalc != 1) return "G9123 锚点失败：Text::CalcSize 调用数=" + nCalc + "，要求 1";
            if (nIcon != 1) return "G9123 锚点失败：IdeoPresetDef::get_Icon 调用数=" + nIcon + "，要求 1";
            if (nIneq != 1) return "G9123 锚点失败：Texture::op_Inequality 调用数=" + nIneq + "，要求 1";
            if (nMemes != 1) return "G9123 锚点失败：List<MemeDef>::get_Count 调用数=" + nMemes + "，要求 1";
            if (nMax != 2) return "G9123 锚点失败：Mathf::Max 调用数=" + nMax + "，要求 2";
            if (nWidth != 1) return "G9123 锚点失败：Rect::set_width 调用数=" + nWidth + "，要求 1";
            if (nHeight != 1) return "G9123 锚点失败：Rect::set_height 调用数=" + nHeight + "，要求 1";
            if (nLine != 1) return "G9123 锚点失败：Text::get_LineHeight 调用数=" + nLine + "，要求 1";

            // 自校准：方法体的全部调用点必须被上面逐名计数完全解释（不多不少）。
            int named = nLabel + nImpl + nCalc + nIcon + nIneq + nMemes + nMax + nWidth + nHeight + nLine;
            int actual = CountCallSites(body);
            if (actual != named)
                return "G9123 锚点失败：调用点总数=" + actual + "，逐名累计=" + named
                    + "（有未归名的调用，方法体已变）";

            // 正对照：每个调用 token 都必须能解析成真实方法，否则是解码器缺陷而非 IL 判负。
            for (int i = 0; i < body.Count; i++)
            {
                OpCode op = body[i].Op;
                if (op != OpCodes.Call && op != OpCodes.Callvirt && op != OpCodes.Newobj) continue;
                if (ResolveMethodSafe(mi.Module, body[i].Token) == null)
                    return "G9123 正对照失败：调用点 @" + body[i].Offset + " token 解析不到方法（判为解码器缺陷）";
            }

            // 负对照：编造的方法名必须精确 0 命中。
            if (CountCalls(mi.Module, body, "RectForIdeoFabricatedG9123", null) != 0)
                return "G9123 负对照异常：编造方法名命中≠0，匹配判据不可信";

            return null;
        }

        public static void Clear()
        {
            hits = misses = bypassed = fallbacks = 0;
            pendingStore = false;
            pendingKey = null;
            genValid = false;
            genLanguage = null;
            Cache.Clear();
        }

        public static string Report()
        {
            return "G9123 hits=" + hits + " misses=" + misses + " bypassed=" + bypassed
                + " fallbacks=" + fallbacks + " entries=" + Cache.Count;
        }

        
        private struct Insn
        {
            public int Offset;
            public OpCode Op;
            public int Token;
            public int VarIndex;
        }

        private static OpCode[] BuildOpTable()
        {
            OpCode[] table = new OpCode[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                if (oc.Size == 0) continue;
                int v = ((ushort)oc.Value) & 0xFFFF;
                table[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = oc;
            }
            return table;
        }

        private static int OperandBytes(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return 4;
            }
        }

        private static bool TryDecode(MethodBase m, out List<Insn> body, out string why)
        {
            body = null;
            why = null;
            try
            {
                MethodBody mb = m.GetMethodBody();
                if (mb == null) { why = "无方法体"; return false; }
                byte[] il = mb.GetILAsByteArray();
                if (il == null || il.Length == 0) { why = "IL 为空"; return false; }
                OpCode[] table = opTable;
                if (table == null) { table = BuildOpTable(); opTable = table; }
                List<Insn> list = new List<Insn>(il.Length);
                int pos = 0;
                while (pos < il.Length)
                {
                    int start = pos;
                    int b = il[pos++];
                    OpCode op;
                    if (b == 0xFE)
                    {
                        if (pos >= il.Length) { why = "0xFE 前缀截断 @" + start; return false; }
                        op = table[256 + il[pos++]];
                    }
                    else
                    {
                        op = table[b];
                    }
                    if (op.Size == 0) { why = "未知操作码 @" + start; return false; }
                    int n = OperandBytes(op.OperandType);
                    if (op.OperandType == OperandType.InlineSwitch)
                    {
                        if (pos + 4 > il.Length) { why = "switch 计数越界 @" + start; return false; }
                        int cnt = BitConverter.ToInt32(il, pos);
                        if (cnt < 0) { why = "switch 计数为负 @" + start; return false; }
                        n = 4 + 4 * cnt;
                    }
                    if (pos + n > il.Length) { why = "操作数越界 @" + start; return false; }
                    Insn ins = new Insn();
                    ins.Offset = start;
                    ins.Op = op;
                    switch (op.OperandType)
                    {
                        case OperandType.InlineMethod:
                        case OperandType.InlineField:
                        case OperandType.InlineType:
                        case OperandType.InlineTok:
                        case OperandType.InlineString:
                        case OperandType.InlineSig:
                            ins.Token = BitConverter.ToInt32(il, pos);
                            break;
                        case OperandType.ShortInlineVar:
                            ins.VarIndex = il[pos];
                            break;
                        case OperandType.InlineVar:
                            ins.VarIndex = BitConverter.ToUInt16(il, pos);
                            break;
                    }
                    pos += n;
                    list.Add(ins);
                }
                if (pos != il.Length) { why = "解码消耗 " + pos + " != IL 长度 " + il.Length; return false; }
                body = list;
                return true;
            }
            catch (Exception e)
            {
                why = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private static int OpValue(Insn ins)
        {
            return ((ushort)ins.Op.Value) & 0xFFFF;
        }

        private static bool IsLoadLocal(Insn ins)
        {
            int v = OpValue(ins);
            return (v >= 0x06 && v <= 0x09) || v == 0x11 || v == 0xFE0C;
        }

        private static bool IsLoadLocalAddr(Insn ins)
        {
            int v = OpValue(ins);
            return v == 0x12 || v == 0xFE0D;
        }

        private static int LocalIndex(Insn ins)
        {
            int v = OpValue(ins);
            if (v >= 0x06 && v <= 0x09) return v - 0x06;
            if (v == 0x11 || v == 0x12 || v == 0xFE0C || v == 0xFE0D) return ins.VarIndex;
            return -1;
        }

        private static bool DiscardsStack(Insn ins)
        {
            OpCode op = ins.Op;
            return op == OpCodes.Stloc || op == OpCodes.Stloc_S || op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1
                || op == OpCodes.Stloc_2 || op == OpCodes.Stloc_3 || op == OpCodes.Starg || op == OpCodes.Starg_S
                || op == OpCodes.Pop;
        }

        private static bool IsControlFlow(Insn ins)
        {
            FlowControl fc = ins.Op.FlowControl;
            return fc == FlowControl.Branch || fc == FlowControl.Cond_Branch
                || fc == FlowControl.Return || fc == FlowControl.Throw;
        }

        private static MethodBase ResolveMethodSafe(Module mod, int token)
        {
            try
            {
                if (mod == null) return null;
                int table = (token >> 24) & 0xFF;
                if (table != 0x06 && table != 0x0A && table != 0x2B) return null;
                return mod.ResolveMethod(token, null, null);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9123", e);
                return null;
            }
        }

        private static string ResolveMethodName(Module mod, int token)
        {
            MethodBase mb = ResolveMethodSafe(mod, token);
            return mb == null ? null : mb.Name;
        }

        private static string ResolveTypeName(Module mod, int token)
        {
            try
            {
                if (mod == null) return null;
                int table = (token >> 24) & 0xFF;
                if (table != 0x01 && table != 0x02 && table != 0x1B) return null;
                Type t = mod.ResolveType(token, null, null);
                return t == null ? null : t.FullName;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9123", e);
                return null;
            }
        }

        private static int CountCallSites(List<Insn> body)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode op = body[i].Op;
                if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj) n++;
            }
            return n;
        }

        private static int CountCalls(Module mod, List<Insn> body, string name, string declaringSimpleName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode op = body[i].Op;
                if (op != OpCodes.Call && op != OpCodes.Callvirt && op != OpCodes.Newobj) continue;
                MethodBase mb = ResolveMethodSafe(mod, body[i].Token);
                if (mb == null || mb.Name != name) continue;
                if (declaringSimpleName != null)
                {
                    Type dt = mb.DeclaringType;
                    if (dt == null || dt.Name != declaringSimpleName) continue;
                }
                n++;
            }
            return n;
        }
    }
}
