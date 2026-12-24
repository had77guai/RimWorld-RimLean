// ============================================================================
// G9178 · RimWorld.PawnColumnWorker_Outfit::DoCell(Rect, Pawn, PawnTable)
//         装备列单元格：截断串与译文按内容键有界复用
//   ExactKey : Assembly-CSharp::RimWorld.PawnColumnWorker_Outfit::DoCell(


//   触发热路径：OnGUI 布局/重绘阶段，每帧调用。
//


//   形参：(0,'rect' UnityEngine.Rect) (1,'pawn' Verse.Pawn) (2,'table' RimWorld.PawnTable)

//     [0] <>c__DisplayClass3_0  [1] Rect  [2] bool  [3] Rect  [4] Rect
//     [5] System.Nullable<UnityEngine.TextAnchor>






//     call GenUI::SplitVerticallyWithMargin(Rect,out Rect,out Rect,float)
//     call QuestUtility::IsQuestLodger(Pawn)


//     call Widgets::Label(Rect,TaggedString)




//     call Widgets::Dropdown<Pawn,ApparelPolicy>(...)



//     call Mouse::IsOver(Rect)


//     call TooltipHandler::TipRegion(Rect,TipSignal)
//   被本模块替换的两个纯函数（按当前宿主方法体逐条指令实读）：


//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────


//   · Translator::Translate(key) → TranslateCached：键 = 键原文；失效源 = 语言对象引用变化或
//     Prefs.DevMode 翻转 ⇒ 整表清空，上限 256。
//   · pawn.outfits / forcedHandler / CurrentApparelPolicy.label 各只取一次（原版重复取值）。

//   如实声明未覆盖：Dropdown / ButtonText / Label / TipRegion 的绘制本身、tip 闭包
//   （约束：跨帧持有，不缓存）、Button_GenerateMenu 迭代器内部与 Text.Anchor 写入原样保留。
//


//      的有界缓存：键已含全部输入，跨帧也不会陈旧，不必依赖帧号清零（帧号方案在 OnGUI 的
//      Layout/Repaint 两次回调里会命中同一帧的不同视觉状态，反而更弱）。

//      理由：该串在 ButtonText 点击 Reset() 之后才求值（原版是惰性委托），单帧缓存会把点击前的
//      旧值端上来，属行为不等价；且它是悬停时才构造的短串，收益小、风险大。

//
// ── 严格等价性 ──────────────────────────────────────────────────────────────
//   · 返回值：void；绘制顺序、GUI.color、Text.Anchor 两次写入、Rect 值全部逐句保留。

//   · 零随机、零存档写入、仅主线程、不跨帧持有任何游戏对象（弱表不延长 worker 生命周期）。
//   · 阶段一（只读计算）有任何异常 ⇒ return true 交还原生；阶段二（绘制）原样不捕获，
//     异常语义与原版逐点一致，绝不会「画了一半再交还原生」导致重绘。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为实例方法 / 形参类型逐字 / Prefix 签名 /
//   当前宿主 IL 自校准（局部变量数与最高局部索引互为推导、每个 Truncate 调用点前必是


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
    [LeanModule("G9178", "装备列单元格截断串与译文复用", 1, HostGen.V17)]
    public static class G9178
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（752）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 751;

        public const string ContractId = "G9178.PawnColumnWorker_Outfit.do-cell.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.PawnColumnWorker_Outfit::DoCell(UnityEngine.Rect,Verse.Pawn,RimWorld.PawnTable)。\n"
            + "消除的成本路径：Pawn 列表装备列单元格每次 OnGUI 重绘时对同一标签串的重复 GenText::Truncate 求值、"
            + "重复 Translator::Translate 查表，以及 pawn.outfits / forcedHandler / CurrentApparelPolicy.label 的重复取值、"
            + "菜单生成委托的每帧分配。\n"
            + "做法：Harmony Prefix 逐句复现原方法分支（不改控件树、像素位置与 curY 步进），"
            + "只把上述纯查询换成内容键有界缓存；未命中时调用同一个原函数取值。\n"
            + "严格等价依据：绘制序列、Text.Anchor 两次写入、TipSignal 惰性委托与所有宿主状态写入原样保留；"
            + "缓存仅存不可变 string，零随机、零存档写入、仅主线程、无跨帧对象持有。\n"
            + "如实声明：Dropdown / ButtonText / Label / TipRegion 的绘制本身未消除，属部分覆盖。\n"
            + "安全阀：阶段一（只读）异常一律回落原生；语言对象或 DevMode 变化即清译文表；缓存有上限。\n"
            + "触发生效条件：HOT_FRAME，装备列每个 Pawn 单元格每次重绘触发。";

        private const int TranslateLimit = 256;
        private const int TruncateLimit = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo menuGenMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long trHits;
        private static long trMisses;
        private static long trFaults;
        private static long tnHits;
        private static long tnMisses;
        private static long tnFaults;
        private static long menuFaults;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> translateCache;
        private static Dictionary<TruncKey, string> truncateCache;
        private static object cachedLanguage;
        private static bool cachedDevMode;

        private static readonly ConditionalWeakTable<PawnColumnWorker_Outfit, MenuGenBox> MenuGens =
            new ConditionalWeakTable<PawnColumnWorker_Outfit, MenuGenBox>();

        // 原版 <>c::<>9__3_0 是静态缓存的一次性委托；这里同形，只分配一次。
        private static readonly Func<Pawn, ApparelPolicy> PayloadOf = Payload;

        private sealed class MenuGenBox
        {
            public Func<Pawn, IEnumerable<Widgets.DropdownMenuElement<ApparelPolicy>>> Fn;
        }

        private struct TruncKey : IEquatable<TruncKey>
        {
            public string Text;
            public float Width;

            public bool Equals(TruncKey other)
            {
                return Width == other.Width && string.Equals(Text, other.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is TruncKey && Equals((TruncKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Text == null ? 0 : Text.GetHashCode();
                    return (h * 397) ^ Width.GetHashCode();
                }
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(PawnColumnWorker_Outfit), "DoCell",
                    new Type[] { typeof(Rect), typeof(Pawn), typeof(PawnTable) });
                menuGenMethod = AccessTools.Method(typeof(PawnColumnWorker_Outfit), "Button_GenerateMenu",
                    new Type[] { typeof(Pawn) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                targetMethod = null;
                menuGenMethod = null;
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
            MethodInfo prefix = typeof(G9178).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        // ── 复现体：与原生逐句同构，只把纯查询换成有界缓存 ────────────────────────
        private static bool Prefix(PawnColumnWorker_Outfit __instance, Rect rect, Pawn pawn, PawnTable table)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            Resolve();
            if (targetMethod == null || menuGenMethod == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }

            Pawn_OutfitTracker outfits;
            try
            {
                outfits = pawn.outfits;      // pawn 为 null 时与原版同点抛 NRE，下面只回落、不改语义
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                guardedFallbacks++;
                return true;
            }

            if (outfits == null)
            {
                hits++;                      
                if (meter) ModuleProbe.Hit(Slot); return false;
            }

            // 阶段一：全部只读计算，尚未绘制任何东西 ⇒ 任何异常都可安全回落原生。
            Rect inner;
            Rect top;
            Rect bottom;
            OutfitForcedHandler forcedHandler;
            bool somethingForced;
            bool questLodger;
            Func<Pawn, IEnumerable<Widgets.DropdownMenuElement<ApparelPolicy>>> menuGen;
            try
            {
                inner = GenUI.ContractedBy(rect, 0f, 2f);
                forcedHandler = outfits.forcedHandler;
                somethingForced = forcedHandler.SomethingIsForced;
                top = inner;
                bottom = default(Rect);
                if (somethingForced)
                {
                    GenUI.SplitVerticallyWithMargin(inner, out top, out bottom, 4f);
                }
                questLodger = QuestUtility.IsQuestLodger(pawn);
                menuGen = MenuGenerator(__instance);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                guardedFallbacks++;
                return true;
            }
            if (menuGen == null)
            {
                guardedFallbacks++;
                if (meter) ModuleProbe.Fallback(Slot); return true;
            }

            // 阶段二：只做绘制与宿主状态写入，不捕获异常（与原版逐点同语义，绝不半画后重绘）。
            if (questLodger)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(top, GenText.Truncate(TranslateCached("Unchangeable"), top.width, null));
                TooltipHandler.TipRegionByKey(top, "QuestRelated_Outfit");
                Text.Anchor = TextAnchor.UpperLeft;
            }
            else
            {
                ApparelPolicy policy = outfits.CurrentApparelPolicy;
                string label = policy.label;
                Widgets.Dropdown<Pawn, ApparelPolicy>(top, pawn, PayloadOf, menuGen,
                    TruncateCached(label, top.width), null, label, null, null, true);
                if (somethingForced)
                {
                    if (Widgets.ButtonText(bottom, TranslateCached("ClearForcedApparel"), true, true, true, null))
                    {
                        forcedHandler.Reset();
                    }
                    if (Mouse.IsOver(bottom))
                    {
                        TooltipHandler.TipRegion(bottom,
                            new TipSignal(new Func<string>(() => ForcedApparelTip(pawn)), pawn.GetHashCode() * 612));
                    }
                }
            }
            hits++;
            if (meter) ModuleProbe.Hit(Slot); return false;
        }

        private static ApparelPolicy Payload(Pawn p)
        {
            return p.outfits.CurrentApparelPolicy;
        }

        // 与原版 <>c__DisplayClass3_0::<DoCell>b__1 的方法体逐句一致（只把 Translate 换成缓存版）。
        private static string ForcedApparelTip(Pawn pawn)
        {
            TaggedString tagged = Translator.Translate("ForcedApparel");
            tagged = tagged + ":\n";
            string text = tagged;
            foreach (Apparel apparel in pawn.outfits.forcedHandler.ForcedApparel)
            {
                text = string.Concat(text, "\n   ", apparel.LabelCap);
            }
            return text;
        }

        private static Func<Pawn, IEnumerable<Widgets.DropdownMenuElement<ApparelPolicy>>> MenuGenerator(
            PawnColumnWorker_Outfit worker)
        {
            try
            {
                if (worker == null || menuGenMethod == null) return null;
                MenuGenBox box = MenuGens.GetValue(worker, MakeMenuGenBox);
                return box == null ? null : box.Fn;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                menuFaults++;
                return null;
            }
        }

        private static MenuGenBox MakeMenuGenBox(PawnColumnWorker_Outfit worker)
        {
            MenuGenBox box = new MenuGenBox();
            try
            {
                box.Fn = (Func<Pawn, IEnumerable<Widgets.DropdownMenuElement<ApparelPolicy>>>)Delegate.CreateDelegate(
                    typeof(Func<Pawn, IEnumerable<Widgets.DropdownMenuElement<ApparelPolicy>>>),
                    worker, menuGenMethod);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                box.Fn = null;
            }
            return box;
        }

        // ── 缓存 1：截断串（键 = 原串逐字 + 宽度位）────────────────────────────────
        private static string TruncateCached(string text, float width)
        {
            try
            {
                if (text == null) return GenText.Truncate(text, width, null);
                if (truncateCache == null) truncateCache = new Dictionary<TruncKey, string>();
                TruncKey key = new TruncKey();
                key.Text = text;
                key.Width = width;
                string cached;
                if (truncateCache.TryGetValue(key, out cached))
                {
                    tnHits++;
                    return cached;
                }
                string value = GenText.Truncate(text, width, null);
                if (truncateCache.Count >= TruncateLimit) truncateCache.Clear();
                truncateCache[key] = value;
                tnMisses++;
                return value;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                tnFaults++;
                return GenText.Truncate(text, width, null);
            }
        }

        // ── 缓存 2：译文（失效源 = 语言对象引用 + DevMode）────────────────────────
        private static TaggedString TranslateCached(string key)
        {
            try
            {
                if (key == null) return Translator.Translate(key);
                object language = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;
                if (translateCache == null)
                {
                    translateCache = new Dictionary<string, TaggedString>();
                    cachedLanguage = language;
                    cachedDevMode = devMode;
                }
                else if (!ReferenceEquals(language, cachedLanguage) || devMode != cachedDevMode)
                {
                    translateCache.Clear();
                    cachedLanguage = language;
                    cachedDevMode = devMode;
                }
                TaggedString cached;
                if (translateCache.TryGetValue(key, out cached))
                {
                    trHits++;
                    return cached;
                }
                TaggedString value = Translator.Translate(key);
                if (translateCache.Count >= TranslateLimit) translateCache.Clear();
                translateCache[key] = value;
                trMisses++;
                return value;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9178", e);
                trFaults++;
                return Translator.Translate(key);
            }
        }

        public static void Clear()
        {
            translateCache = null;
            truncateCache = null;
            cachedLanguage = null;
            cachedDevMode = false;
            hits = guardedFallbacks = trHits = trMisses = trFaults = 0;
            tnHits = tnMisses = tnFaults = menuFaults = 0;
        }

        public static string Report()
        {
            return "G9178 接管=" + hits + "｜回落=" + guardedFallbacks
                 + "｜截断串 命中/未命中/异常=" + tnHits + "/" + tnMisses + "/" + tnFaults
                 + "｜译文 命中/未命中/异常=" + trHits + "/" + trMisses + "/" + trFaults
                 + "｜菜单委托异常=" + menuFaults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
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
                    else
                    {
                        opsError = "操作码值超出已知段 0x" + v.ToString("X4");
                        return false;
                    }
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

        private sealed class IlScan
        {
            public int Insns;
            public int MaxLocal = -1;
            public readonly List<OpCode> Ops = new List<OpCode>();
            public readonly List<object> Operands = new List<object>();
            public readonly Dictionary<string, int> Calls = new Dictionary<string, int>();

            public int Count(string key)
            {
                int c;
                return Calls.TryGetValue(key, out c) ? c : 0;
            }

        }

        private static string ScanIl(MethodBase m, IlScan scan)
        {
            if (m == null) return "靶为空";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "IL 字节为空";
            if (!EnsureOps()) return "操作码表不可用：" + opsError;
            Type[] typeArgs = (m.DeclaringType != null && m.DeclaringType.IsGenericType)
                ? m.DeclaringType.GetGenericArguments() : null;
            Type[] methodArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (il[pos] == 0xFE)
                {
                    if (pos + 1 >= il.Length) return "双字节操作码截断 @IL_" + start.ToString("X4");
                    op = TwoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = OneByteOps[il[pos]];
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
                        if (pos + 4 > il.Length) return "switch 计数越界 @IL_" + start.ToString("X4");
                        int n = il[pos] | (il[pos + 1] << 8) | (il[pos + 2] << 16) | (il[pos + 3] << 24);
                        if (n < 0 || n > (il.Length - pos - 4) / 4) return "switch 目标越界 @IL_" + start.ToString("X4");
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @IL_" + start.ToString("X4");
                }
                if (pos + size > il.Length) return "操作数越界 @IL_" + start.ToString("X4");
                int local = LocalIndex(op, il, operandPos);
                if (local > scan.MaxLocal) scan.MaxLocal = local;
                pos += size;

                object operand = null;
                int token = 0;
                if (size == 4)
                {
                    token = il[operandPos] | (il[operandPos + 1] << 8) | (il[operandPos + 2] << 16) | (il[operandPos + 3] << 24);
                }
                try
                {
                    if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value
                        || op.Value == OpCodes.Newobj.Value || op.Value == OpCodes.Ldftn.Value)
                    {
                        MethodBase callee = m.Module.ResolveMethod(token, typeArgs, methodArgs);
                        operand = callee;
                        if (callee == null || callee.DeclaringType == null)
                            return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                        string name = callee.DeclaringType.Name + "::" + callee.Name;
                        int seen;
                        scan.Calls.TryGetValue(name, out seen);
                        scan.Calls[name] = seen + 1;
                    }
                    else if (op.Value == OpCodes.Ldfld.Value || op.Value == OpCodes.Ldsfld.Value
                          || op.Value == OpCodes.Stfld.Value || op.Value == OpCodes.Ldflda.Value)
                    {
                        operand = m.Module.ResolveField(token, typeArgs, methodArgs);
                    }
                    else if (op.Value == OpCodes.Ldstr.Value)
                    {
                        operand = m.Module.ResolveString(token);
                    }
                    else if (op.Value == OpCodes.Ldc_R4.Value)
                    {
                        operand = BitConverter.ToSingle(il, operandPos);
                    }
                    else if (op.Value == OpCodes.Ldc_I4.Value || op.Value == OpCodes.Ldc_I4_S.Value)
                    {
                        operand = token;
                    }
                }
                catch (Exception e)
                {
                    return "解析 token 0x" + token.ToString("X8") + " 失败：" + e.GetType().Name;
                }
                scan.Ops.Add(op);
                scan.Operands.Add(operand);
            }
            if (pos != il.Length)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + il.Length;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9178 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9178 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(PawnColumnWorker_Outfit)) return "G9178 锚点声明类型异常";
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9178 锚点不是方法";
            if (mi.IsStatic) return "G9178 锚点应为实例方法（当前宿主 mdStatic=False）";
            if (mi.ReturnType != typeof(void)) return "G9178 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 3) return "G9178 锚点形参数=" + hp.Length + "，要求 3（重载或签名已变）";
            if (hp[0].ParameterType != typeof(Rect) || hp[0].Name != "rect")
                return "G9178 形参0 期望 Rect rect，现=" + hp[0].ParameterType.Name + " " + hp[0].Name;
            if (hp[1].ParameterType != typeof(Pawn) || hp[1].Name != "pawn")
                return "G9178 形参1 期望 Pawn pawn，现=" + hp[1].ParameterType.Name + " " + hp[1].Name;
            if (hp[2].ParameterType != typeof(PawnTable) || hp[2].Name != "table")
                return "G9178 形参2 期望 PawnTable table，现=" + hp[2].ParameterType.Name + " " + hp[2].Name;

            MethodInfo prefix = typeof(G9178).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9178 Prefix 方法签名异常";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 4 || pp[0].ParameterType != typeof(PawnColumnWorker_Outfit) || pp[0].Name != "__instance"
                || pp[1].ParameterType != typeof(Rect) || pp[2].ParameterType != typeof(Pawn)
                || pp[3].ParameterType != typeof(PawnTable))
                return "G9178 Prefix 形参形态异常（必须 __instance + rect + pawn + table）";
            if (prefix.ReturnType != typeof(bool)) return "G9178 Prefix 必须返回 bool";

            // ── 被复现/被替换的宿主成员必须仍在、且极性正确 ──
            FieldInfo outfitsField = AccessTools.Field(typeof(Pawn), "outfits");
            if (outfitsField == null || outfitsField.IsStatic || outfitsField.FieldType != typeof(Pawn_OutfitTracker))
                return "G9178 锚点：Pawn.outfits 缺失或不再是实例字段 Pawn_OutfitTracker";
            FieldInfo forcedHandlerField = AccessTools.Field(typeof(Pawn_OutfitTracker), "forcedHandler");
            if (forcedHandlerField == null || forcedHandlerField.IsStatic || forcedHandlerField.FieldType != typeof(OutfitForcedHandler))
                return "G9178 锚点：Pawn_OutfitTracker.forcedHandler 缺失或类型已变";
            FieldInfo policyLabelField = AccessTools.Field(typeof(Policy), "label");
            if (policyLabelField == null || policyLabelField.IsStatic || policyLabelField.FieldType != typeof(string))
                return "G9178 锚点：Policy.label 缺失或不再是 string 实例字段";
            MethodInfo currentPolicy = AccessTools.PropertyGetter(typeof(Pawn_OutfitTracker), "CurrentApparelPolicy");
            if (currentPolicy == null || currentPolicy.ReturnType != typeof(ApparelPolicy))
                return "G9178 锚点：Pawn_OutfitTracker.CurrentApparelPolicy 缺失或返回类型已变";
            MethodInfo somethingForced = AccessTools.PropertyGetter(typeof(OutfitForcedHandler), "SomethingIsForced");
            if (somethingForced == null || somethingForced.ReturnType != typeof(bool))
                return "G9178 锚点：OutfitForcedHandler.SomethingIsForced 缺失或不再返回 bool";
            MethodInfo forcedApparel = AccessTools.PropertyGetter(typeof(OutfitForcedHandler), "ForcedApparel");
            if (forcedApparel == null) return "G9178 锚点：OutfitForcedHandler.ForcedApparel 缺失";
            if (AccessTools.Method(typeof(OutfitForcedHandler), "Reset", new Type[0]) == null)
                return "G9178 锚点：OutfitForcedHandler.Reset() 缺失";
            if (menuGenMethod == null) return "G9178 锚点：PawnColumnWorker_Outfit::Button_GenerateMenu(Pawn) 解析不到";

            // ── 当前宿主 IL 自校准（期望值全部从方法体本身推出，不钉历史计数）──
            IlScan scan = new IlScan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9178 锚点方法体解码失败：" + err;
            MethodBody body = t.GetMethodBody();
            if (body == null) return "G9178 锚点无方法体";
            int localCount = body.LocalVariables.Count;
            if (localCount <= 0) return "G9178 锚点无局部变量（结构已变）";
            
            if (scan.MaxLocal != localCount - 1)
                return "G9178 自校准失守：IL 最高局部索引 " + scan.MaxLocal + " != 局部变量数-1 " + (localCount - 1);

            // 关系式：每个 Truncate 调用点必须紧邻「取宽度 + 空缓存」，否则键不再覆盖全部输入。
            int truncateSites = 0;
            for (int i = 0; i < scan.Ops.Count; i++)
            {
                MethodBase callee = scan.Operands[i] as MethodBase;
                if (callee == null || callee.DeclaringType != typeof(GenText) || callee.Name != "Truncate") continue;
                truncateSites++;
                if (i < 2) return "G9178 锚点：Truncate 调用点前序不足 2 条";
                if (scan.Ops[i - 1].Value != OpCodes.Ldnull.Value)
                    return "G9178 键完备性前提变了：Truncate 的第三实参不再是 null（外部记忆容器）";
                MethodBase widthGetter = scan.Operands[i - 2] as MethodBase;
                if (widthGetter == null || widthGetter.DeclaringType != typeof(Rect) || widthGetter.Name != "get_width")
                    return "G9178 键完备性前提变了：Truncate 的宽度不再直接取自 Rect.get_width";
            }
            if (truncateSites < 1) return "G9178 锚点：方法体内已无 GenText.Truncate 调用（结构已变）";

            // 关系式：两次 Text.Anchor 写入必须把 Label 与 TipRegionByKey 夹在中间（锚点保存/恢复语义）。
            int anchorWrites = 0;
            int firstAnchor = -1;
            int secondAnchor = -1;
            for (int i = 0; i < scan.Ops.Count; i++)
            {
                MethodBase callee = scan.Operands[i] as MethodBase;
                if (callee == null || callee.DeclaringType != typeof(Text) || callee.Name != "set_Anchor") continue;
                anchorWrites++;
                if (anchorWrites == 1) firstAnchor = i;
                else if (anchorWrites == 2) secondAnchor = i;
            }
            if (anchorWrites != 2) return "G9178 锚点：Text.Anchor 写入 " + anchorWrites + " 次，要求 2 次（保存/恢复结构已变）";
            int labelIdx = -1;
            int tipKeyIdx = -1;
            for (int i = 0; i < scan.Ops.Count; i++)
            {
                MethodBase callee = scan.Operands[i] as MethodBase;
                if (callee == null) continue;
                if (callee.DeclaringType == typeof(Widgets) && callee.Name == "Label" && labelIdx < 0) labelIdx = i;
                if (callee.DeclaringType == typeof(TooltipHandler) && callee.Name == "TipRegionByKey" && tipKeyIdx < 0) tipKeyIdx = i;
            }
            if (labelIdx < 0 || tipKeyIdx < 0) return "G9178 锚点：未找到 Label / TipRegionByKey";
            if (!(firstAnchor < labelIdx && labelIdx < tipKeyIdx && tipKeyIdx < secondAnchor))
                return "G9178 锚点：Text.Anchor 不再把 Label 与 TipRegionByKey 夹在中间（锚点恢复语义已变）";

            
            List<string> keys = new List<string>();
            for (int i = 0; i < scan.Ops.Count; i++)
            {
                if (scan.Ops[i].Value != OpCodes.Ldstr.Value) continue;
                string s = scan.Operands[i] as string;
                if (s == null) return "G9178 锚点：ldstr 解析不到";
                if (!keys.Contains(s)) keys.Add(s);
            }
            if (keys.Count != 3 || !keys.Contains("Unchangeable") || !keys.Contains("QuestRelated_Outfit")
                || !keys.Contains("ClearForcedApparel"))
                return "G9178 锚点：译文键已变 [" + string.Join(",", keys.ToArray()) + "]";

            // 关系式：每个绘制步骤在方法体里恰好一次（复现体一一对应，多一个即漏复现）。
            string[] once = new string[]
            {
                "Widgets::Dropdown", "Widgets::Label", "Widgets::ButtonText", "TooltipHandler::TipRegionByKey",
                "TooltipHandler::TipRegion", "Mouse::IsOver", "QuestUtility::IsQuestLodger",
                "GenUI::SplitVerticallyWithMargin", "GenUI::ContractedBy"
            };
            for (int i = 0; i < once.Length; i++)
            {
                int c = scan.Count(once[i]);
                if (c != 1) return "G9178 锚点：" + once[i] + " 调用 " + c + " 次，要求 1 次（复现体已不对应）";
            }
            if (scan.Count("PawnColumnWorker_Outfit::Button_GenerateMenu") < 1)
                return "G9178 锚点：Dropdown 的菜单生成器已不再指向 Button_GenerateMenu";

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            if (AccessTools.Method(typeof(PawnColumnWorker_Outfit), "DoCellZZZ9178",
                    new Type[] { typeof(Rect), typeof(Pawn), typeof(PawnTable) }) != null)
                return "G9178 负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(typeof(Pawn), "outfitsZZZ9178") != null)
                return "G9178 负对照失败：编造字段名竟然解析到了（判据空转）";
            return null;
        }
    }
}
