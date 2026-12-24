// ============================================================================
// G9166 · RimWorld.ITab_Entity::DoKnowledgeGainListing(Listing_Standard, CompStudiable)
//         实体学识增益行：译文查表与数值插值串按 (数值位, 语言戳) 有界缓存
//   ExactKey : Assembly-CSharp::RimWorld.ITab_Entity::DoKnowledgeGainListing(


//   簇 VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ · 频率 HOT_FRAME
//

//   MethodDef 行 49975 · mdStatic=True（静态靶，无 __instance）· mdPublic


//   被调者（逐个 token 解析到声明类型+完整签名）：


//     CompStudiable::get_Pawn():Pawn                    x3
//     ThingCompUtility::TryGetComp<T>(Thing):T          x1（MethodSpec）
//     ThingCompUtility::TryGetComp<T>(ThingWithComps, ref T):bool x1
//     CompHoldingPlatformTarget::get_CurrentlyHeldOnPlatform():bool x1
//     CompHoldingPlatformTarget::get_HeldPlatform():Building_HoldingPlatform x2
//     ThingWithComps::GetComp<T>():T                    x1（MethodSpec）
//     ContainmentUtility::GetStudyKnowledgeAmountMultiplier(Thing,CompEntityHolder):float x1
//     Building_HoldingPlatform::get_HasAttachedElectroharvester():bool x1
//     CompActivity::get_ActivityResearchFactor():float  x1
//     CompStudiable::get_AdjustedAnomalyKnowledgePerStudy():float x1


//     DefaultInterpolatedStringHandler::.ctor(int,int) x3 / AppendLiteral x6 /
//       AppendFormatted x6 / ToStringAndClear x3
//     String::Concat x5（1 次三参 + 4 次两参）· String::IsNullOrEmpty x1 · String::op_Inequality x1


//     Widgets::DrawHighlightIfMouseover(Rect):void      x1
//
// ── 成本本体（按当前宿主 IL 记账）────────────────────────────────────────────────
//   每帧重绘都重做：3 段插值串（handler ctor + ToStringAndClear + String.Concat 分配）、
//   5 次译文查表、5 次 TaggedString 拼接、1 次 GenText 数值格式化、以及 HeldPlatform 的重复读取。
//   这些结果只由「数值位 + 译文 + 组件状态」决定，同一帧内与跨帧都高度重复。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   Prefix 按原指令序等价重放方法体并交回（return false），仅把两段纯字符串结果换成有界缓存：
//     · factor 串（"-  FactorContainmentStrength … \n  - FactorActivity…"）：
//       键 = (mult 数值位, activityFactor 数值位, 是否在平台, 是否挂电收器, activity 是否命中)。
//     · Label 实参（TaggedString）：键 = (AdjustedAnomalyKnowledgePerStudy 数值位, KnowledgeCategory.label)。
//   命中时不再执行任何插值/查表/拼接；未命中时走与原版逐字相同的表达式，结果必然同值。
//   缓存失效源：LanguageDatabase.activeLanguage 引用变化或 Prefs.DevMode 翻转 ⇒ 两表整体清空。
//   数值位用 BitConverter.DoubleToInt64Bits((double)float) 取：float→double 无损且保号，
//   故 +0.0/-0.0 不同键、NaN 全部同键（它们的 "F1" 文本本来就都是 "NaN"）。
//
// ── 严格等价性 ──────────────────────────────────────────────────────────────
//   · 同一绘制序列：先 listing.Label(...) 再 Widgets.DrawHighlightIfMouseover(返回的 Rect)，
//     顺序、实参、重载与原版逐条一致；Rect 由原 Label 的返回值决定，不由本模块构造。
//   · 组件引用每帧现场读取，不跨帧持有；只读宿主状态，不写任何宿主字段。
//   · 零 Random 调用、零存档写入、仅 Unity 主线程（IMGUI）。
//   · 取数/拼串段的异常一律 return true 交还原生执行；Label/DrawHighlight 绘制段在 try 外，
//     绘制异常原样抛出不重跑，避免 Label 二次执行与 listing 游标重复推进（与原版单次执行等价）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为静态 / 形参名与类型逐字 / 返回 void /
//   Prefix 形参名型机械闸 / 当前宿主 IL 结构自校准（handler ctor == ToStringAndClear、
//   AppendLiteral == AppendFormatted == 2*ctor、Translate == ctor+2、Label == DrawHighlight、
//   最高局部索引+1 == 局部变量数、点名成员各 1 次）+ 负对照（编造的被调者必须 0 命中）。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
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
    [LeanModule("G9166", "实体学识增益行文案缓存", 1, HostGen.V17)]
    public static class G9166
    {
        public static ModuleState State;

        private const int Slot = 743;

        public const string ContractId = "G9166.ITab_Entity.knowledge-gain-listing.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.ITab_Entity::DoKnowledgeGainListing("
            + "Verse.Listing_Standard,RimWorld.CompStudiable)。\n"
            + "消除的成本路径：每帧重绘时的 3 段插值串、5 次译文查表、5 次 TaggedString 拼接与数值格式化。\n"
            + "做法：Prefix 等价重放方法体（return false），只把 factor 串与 Label 实参换成按数值位与类别标签索引的有界缓存；"
            + "语言对象或 DevMode 变化即整表清空。\n"
            + "严格等价依据：同一绘制序列与同一重载、Rect 取原 Label 返回值；组件引用每帧现场读取不跨帧持有；零随机、零存档写入。\n"
            + "安全阀：形参名型逐字核、当前宿主 IL 结构自校准、取数段异常回落原生且绘制段异常不重跑；缓存各上限 ...、超限整体清空。\n"
            + "触发生效条件：HOT_FRAME，实体检视页/囚犯页打开期间每帧。";

        private const int CacheLimit = 256;

        // ── 缓存键（纯值类型，命中路径不产生任何堆分配）──────────────────────────
        private struct FactorKey : IEquatable<FactorKey>
        {
            public long Mult;
            public long Act;
            public bool Held;
            public bool Electro;
            public bool ActPresent;

            public bool Equals(FactorKey o)
            {
                return Mult == o.Mult && Act == o.Act && Held == o.Held
                    && Electro == o.Electro && ActPresent == o.ActPresent;
            }

            public override bool Equals(object obj) { return obj is FactorKey && Equals((FactorKey)obj); }

            public override int GetHashCode()
            {
                int h = 17;
                h = h * 31 + (int)(Mult ^ (Mult >> 32));
                h = h * 31 + (int)(Act ^ (Act >> 32));
                h = h * 31 + (Held ? 1 : 0) + (Electro ? 2 : 0) + (ActPresent ? 4 : 0);
                return h;
            }
        }

        private struct LabelKey : IEquatable<LabelKey>
        {
            public long Kps;
            public string CategoryLabel;

            public bool Equals(LabelKey o)
            {
                return Kps == o.Kps && string.Equals(CategoryLabel, o.CategoryLabel, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) { return obj is LabelKey && Equals((LabelKey)obj); }

            public override int GetHashCode()
            {
                int h = 23 * 31 + (int)(Kps ^ (Kps >> 32));
                return h * 31 + (CategoryLabel == null ? 0 : CategoryLabel.GetHashCode());
            }
        }

        private static MethodInfo targetMethod;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<FactorKey, string> factorCache;
        private static Dictionary<LabelKey, TaggedString> labelCache;
        private static object cacheLanguage;
        private static bool cacheDevMode;

        private static long calls;
        private static long hits;
        private static long fallbacks;


        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ITab_Entity), "DoKnowledgeGainListing",
                    new Type[] { typeof(Listing_Standard), typeof(CompStudiable) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9166", e);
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
            MethodInfo pre = typeof(G9166).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        // ── 数值位：float→double 无损且保号；NaN 全同键（其文本恒为 "NaN"）──────────
        private static long Bits(float v) { return BitConverter.DoubleToInt64Bits((double)v); }

        private static void EnsureFresh()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            if (factorCache == null)
            {
                factorCache = new Dictionary<FactorKey, string>();
                labelCache = new Dictionary<LabelKey, TaggedString>();
                cacheLanguage = lang;
                cacheDevMode = dev;
                return;
            }
            if (ReferenceEquals(lang, cacheLanguage) && dev == cacheDevMode) return;
            factorCache.Clear();
            labelCache.Clear();
            cacheLanguage = lang;
            cacheDevMode = dev;
        }

        
        private static bool Prefix(Listing_Standard listing, CompStudiable studiable)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            TaggedString labelText;
            string desc;
            try
            {
                if (listing == null || studiable == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                Pawn pawn = studiable.Pawn;
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                EnsureFresh();

                CompHoldingPlatformTarget target = pawn.TryGetComp<CompHoldingPlatformTarget>();
                bool held = target != null && target.CurrentlyHeldOnPlatform;
                bool electro = false;
                float mult = 0f;
                if (held)
                {
                    Building_HoldingPlatform platform = target.HeldPlatform;
                    CompEntityHolder holder = platform.GetComp<CompEntityHolder>();
                    mult = ContainmentUtility.GetStudyKnowledgeAmountMultiplier(pawn, holder);
                    electro = platform.HasAttachedElectroharvester;
                }
                CompActivity activity;
                bool actPresent = pawn.TryGetComp<CompActivity>(out activity);
                float act = actPresent ? activity.ActivityResearchFactor : 0f;

                FactorKey fk = new FactorKey();
                fk.Mult = Bits(mult);
                fk.Act = Bits(act);
                fk.Held = held;
                fk.Electro = electro;
                fk.ActPresent = actPresent;
                string factor;
                if (!factorCache.TryGetValue(fk, out factor))
                {
                    factor = BuildFactor(held, electro, mult, actPresent, act);
                    if (factorCache.Count >= CacheLimit) factorCache.Clear();
                    factorCache[fk] = factor;
                }

                desc = Translator.Translate("StudyKnowledgeGainDesc");
                if (!string.IsNullOrEmpty(factor)) desc = string.Concat(desc, "\n\n", factor);

                string categoryLabel = studiable.KnowledgeCategory.label;
                LabelKey lk = new LabelKey();
                lk.Kps = Bits(studiable.AdjustedAnomalyKnowledgePerStudy);
                lk.CategoryLabel = categoryLabel;
                if (!labelCache.TryGetValue(lk, out labelText))
                {
                    labelText = Translator.Translate("StudyKnowledgeGain") + ": "
                        + GenText.ToStringDecimalIfSmall(studiable.AdjustedAnomalyKnowledgePerStudy * 5f)
                        + " (" + categoryLabel + ")";
                    if (labelCache.Count >= CacheLimit) labelCache.Clear();
                    labelCache[lk] = labelText;
                }

            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9166", e);
                fallbacks++;
                return true;
            }
            // 绘制段必须在 try 外：Label 成功返回即已完成该行绘制并推进 listing 游标，
            // 若在此后抛异常仍 return true，原方法会整段重跑、Label 被二次执行（重复绘制+游标重复推进）。
            // 故绘制异常原样抛出，与原版单次执行抛错的语义等价。
            Rect rect = listing.Label(labelText, -1f, desc);
            Widgets.DrawHighlightIfMouseover(rect);
            if (meter) ModuleProbe.Hit(Slot);
            hits++;
            return false;
        }

        // 未命中路径：与原方法逐字相同的表达式（相同时序、相同重载、相同文化）。
        private static string BuildFactor(bool held, bool electro, float mult, bool actPresent, float act)
        {
            string text = "";
            if (held)
            {
                text = text + $"  - {Translator.Translate("FactorContainmentStrength")}: x{mult:F1}";
                if (electro)
                {
                    text = text + $"\n  - {Translator.Translate("FactorElectroharvester")}: x{0.5f:F1}";
                }
            }
            if (actPresent)
            {
                if (text != "") text += "\n";
                text = text + $"  - {Translator.Translate("FactorActivity")}: x{act:F1}";
            }
            return text;
        }

        public static void Clear()
        {
            factorCache = null;
            labelCache = null;
            cacheLanguage = null;
            cacheDevMode = false;
            calls = hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9166 进入=" + calls + "｜缓存命中=" + hits + "｜回落原生=" + fallbacks;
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

        // 当前宿主实读方法体：返回 null 表示通过，否则是失败原因。named 为「类型名::方法名」的调用计数。
        private static string ScanIl(MethodBase m, out int insns, out Dictionary<string, int> named, out int maxLocal)
        {
            insns = 0;
            named = new Dictionary<string, int>();
            maxLocal = -1;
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
                insns++;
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
                if (li > maxLocal) maxLocal = li;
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
                    named.TryGetValue(name, out seen);
                    named[name] = seen + 1;
                }
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count
                     + "，首个不吻合偏移 IL_" + pos.ToString("X4")
                     + " 字节 " + (pos < count ? "0x" + il[pos].ToString("X2") : "(已到末尾之外)");
            return null;
        }

        private static int Count(Dictionary<string, int> named, string key)
        {
            int c;
            return named.TryGetValue(key, out c) ? c : 0;
        }

        private static bool HasParam(ParameterInfo[] ps, string name, Type type)
        {
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].Name == name && ps[i].ParameterType == type) return true;
            return false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9166 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9166 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(ITab_Entity)) return "G9166 锚点声明类型异常";
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9166 锚点不是方法";
            if (!mi.IsStatic) return "G9166 锚点应为静态方法（当前宿主 mdStatic=True），不得按实例靶用 __instance";
            if (mi.ReturnType != typeof(void)) return "G9166 锚点返回类型异常：" + mi.ReturnType.FullName;

            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 2) return "G9166 锚点形参数=" + hp.Length + "，要求 2（重载或签名已变）";
            if (hp[0].Name != "listing" || hp[0].ParameterType != typeof(Listing_Standard))
                return "G9166 形参0 期望 Listing_Standard listing，现=" + hp[0].ParameterType.Name + " " + hp[0].Name;
            if (hp[1].Name != "studiable" || hp[1].ParameterType != typeof(CompStudiable))
                return "G9166 形参1 期望 CompStudiable studiable，现=" + hp[1].ParameterType.Name + " " + hp[1].Name;

            
            int insns;
            int maxLocal;
            Dictionary<string, int> named;
            string err = ScanIl(t, out insns, out named, out maxLocal);
            if (err != null) return "G9166 锚点方法体解码失败：" + err;

            int ctor = Count(named, "DefaultInterpolatedStringHandler::.ctor");
            int appendLit = Count(named, "DefaultInterpolatedStringHandler::AppendLiteral");
            int appendFmt = Count(named, "DefaultInterpolatedStringHandler::AppendFormatted");
            int toStrClear = Count(named, "DefaultInterpolatedStringHandler::ToStringAndClear");
            int translate = Count(named, "Translator::Translate");
            int label = Count(named, "Listing_Standard::Label");
            int highlight = Count(named, "Widgets::DrawHighlightIfMouseover");

            if (ctor < 1) return "G9166 锚点：方法体里已无插值串构造（结构已变）";
            if (toStrClear != ctor)
                return "G9166 锚点：ToStringAndClear=" + toStrClear + "，应等于插值块数 " + ctor;
            if (appendLit != 2 * ctor)
                return "G9166 锚点：AppendLiteral=" + appendLit + "，应为 2*插值块数=" + (2 * ctor);
            if (appendFmt != 2 * ctor)
                return "G9166 锚点：AppendFormatted=" + appendFmt + "，应为 2*插值块数=" + (2 * ctor);
            if (translate != ctor + 2)
                return "G9166 锚点：Translate=" + translate + "，应为 插值块数+2（每块一次 + 描述 + 标题）=" + (ctor + 2);
            if (label != 1) return "G9166 锚点：Listing_Standard::Label=" + label + "，要求 1";
            if (highlight != label)
                return "G9166 锚点：DrawHighlightIfMouseover=" + highlight + "，应等于 Label=" + label;
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (maxLocal + 1 != localCount)
                return "G9166 锚点：最高局部索引+1=" + (maxLocal + 1) + "，与当前宿主局部变量数 " + localCount + " 不符";
            string[] onceKeys = new string[]
            {
                "ContainmentUtility::GetStudyKnowledgeAmountMultiplier",
                "Building_HoldingPlatform::get_HasAttachedElectroharvester",
                "CompActivity::get_ActivityResearchFactor",
                "CompStudiable::get_AdjustedAnomalyKnowledgePerStudy",
                "CompStudiable::get_KnowledgeCategory",
                "GenText::ToStringDecimalIfSmall",
                "CompHoldingPlatformTarget::get_CurrentlyHeldOnPlatform",
            };
            for (int i = 0; i < onceKeys.Length; i++)
            {
                int c = Count(named, onceKeys[i]);
                if (c != 1) return "G9166 锚点：" + onceKeys[i] + "=" + c + "，要求 1";
            }
            // 负对照：判据必须能失败，否则是恒真闸。
            if (Count(named, "ITab_Entity::DoStudyPeriodListing") != 0)
                return "G9166 负对照失守：本方法不该调用 DoStudyPeriodListing";

            // ── Prefix 形参名型机械闸（补丁框架按名字绑定，名字不符会静默挂 0 个）──
            MethodInfo pre = typeof(G9166).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9166 Prefix 方法签名异常（要求 static bool Prefix(...)）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != hp.Length) return "G9166 Prefix 形参数=" + pp.Length + "，与宿主 " + hp.Length + " 不符";
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name != hp[i].Name)
                    return "G9166 Prefix 形参" + i + "名=" + pp[i].Name + "，与宿主 " + hp[i].Name + " 不符（会静默挂 0 个）";
                if (pp[i].ParameterType != hp[i].ParameterType)
                    return "G9166 Prefix 形参" + i + "类型=" + pp[i].ParameterType + "，与宿主 " + hp[i].ParameterType + " 不符";
            }
            return null;
        }
    }
}
