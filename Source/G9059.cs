// ============================================================================
// G9059 · RimWorld.TimeControls::DoTimeControlsGUI(UnityEngine.Rect) 的热键提示串记忆化


//














//   无外部分支跳入块内；块后仅用 loc5，loc4/6/7/8/9 不再被读取；块入口仅顺序落入（原指令 21 Beq 跳过 Ultrafast）。
//
// ── 机制────────────────────────────────────────────────────

//   TooltipFor：按原块顺序先取 bindingFor=GetBindingFor(speed) → 判 SteamDeck.IsSteamDeckInNonKeyboardMode；
//   · 设备非键盘分支：逐字复刻原 if 分支（def!=null ? GetKeyBindingLabel(def) : "?"，等于 "?" 返回 null），
//     不缓存、不读 KeyPrefsData；
//   · 普通键盘分支：沿用记忆化（KeyPrefsData 实例 + BindingSlot.A 实际 KeyCode + activeLanguage 实例校验，60 帧 TTL），
//     未命中用与原 else 分支逐字相同的 C# 表达式重算后入表。

//
// ── 严格等价性（重核）─────────────────────────────────────────────

//   控制流一致：块内 5 条分支目标逐一由标签核验（MatchesBlock + BlockSafe），仅出口 +59，无外部跳入。
//   值与副作用一致：取 bindingFor 次数、SteamDeck 模式判定次数与顺序、KeyPrefsData/GetBoundKeyCode 读取顺序、
//   翻译与插值表达式、异常传播（含 def==null 时 GetBoundKeyCode 的行为）全部与原块一致；
//   设备模式每次调用先判定 ⇒ 缓存不会跨模式误用。
//   键位映射、ForcePaused 分支、TogglePaused/CurTimeSpeed、BeginGroup/EndGroup 配对、主线程、
//   存档语义一律未触碰（本模块不写任何字段、不调任何 setter）。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────
//   形状/位置/分支目标/标签/异常块任一不符 ⇒ 交还原指令列表（模块退化为不做任何改动）。
//   缓存校验抛异常 ⇒ 计数后回落原表达式；原表达式本身抛异常时照原样抛出（不吞异常）。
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
    [LeanModule("G9059", "时间控制条热键提示按绑定状态记忆化，消除每事件重复解析与插值分配", 1, HostGen.V17)]
    public static class G9059
    {
        public static ModuleState State;

        // ★ RimLean 高敏探针：Slot=manifest行号（657）；打点见 TooltipFor/TryHit（Transpiler 织入的运行时回调）（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=守卫拒绝 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 656;

        public const string ContractId = "G9059.VC-RH-HUD.timecontrols-hotkey-tooltip-memo.v1";

        public const string ContractDescription =
            "承载簇 VC-RH-HUD_OVERLAY_STRING_FORMAT：RimWorld.TimeControls::DoTimeControlsGUI(UnityEngine.Rect)\n" +
            "每趟 OnGUI 事件对每个时间速度重算「热键提示串」（键位解析 + 键名可读化 + 翻译 + 插值分配），\n" +
            "而这些结果在同一趟事件/同一帧内完全不变。\n" +
            "实测读数：codeSize=1057 / 308 条 / call+callvirt=126 / newobj=0 / 异常处理器=0；目标段 = 指令表 [22..80]（59 条）\n" +
            "  bindingFor = GetBindingFor(timeSpeed)；若 SteamDeck.IsSteamDeckInNonKeyboardMode：text = bindingFor!=null ?\n" +
            "  SteamDeck.GetKeyBindingLabel(bindingFor) : \"?\"，text != \"?\" 时 tooltip = Translate(\"HotKeyTip\") + \": \" + text（否则 null）；\n" +
            "  否则 tooltip = Translate(\"HotKeyTip\") + \": \" + ToStringReadable(KeyPrefsData.GetBoundKeyCode(bindingFor, BindingSlot.A))。\n" +
            "机制：单块 IL 替换 —— [22..80] 整段换成「ldloc.3 ; call G9059.TooltipFor(TimeSpeed) ; 原 stloc.s 5」；\n" +
            "普通键盘分支按 (KeyPrefsData 实例, BindingSlot.A 绑定 KeyCode, 语言实例) 校验记忆化，60 帧 TTL 兜底；\n" +
            "Steam Deck 非键盘分支逐字复刻原分支、不缓存（不读 KeyPrefsData，标签为 \"?\" 时返回 null）。\n" +
            "严格等价性：替换块前后栈型一致；块内 5 条分支目标逐一核验（仅出口到块后首条，无外部跳入）；\n" +
            "未命中执行的就是原表达式，命中返回同一输入下原表达式的必然结果（string 不可变，共享安全）；不写任何字段、不调任何 setter。\n" +
            "失效源：键位重绑（KeyCode 变）、KeyPrefsData 实例被换、语言切换、SteamDeck 模式切换（每次调用先判定）、60 帧 TTL。\n" +
            "安全阀：形状/位置/分支目标/标签/异常块任一不符 ⇒ 交还原指令列表；缓存校验异常 ⇒ 计数后回落原表达式。\n" +
            "部分覆盖自审：只消普通键盘提示串构造这一段；设备分支与按钮绘制、TickManager 读取、按键分支本身未消。\n" +
            "补丁目标：RimWorld.TimeControls::DoTimeControlsGUI(UnityEngine.Rect)（单块 IL 替换 + 记忆化辅助方法）。";

        
        private const int TargetInsns = 308;      // 指令条数实测
        private const int TargetCodeSize = 1057;  // codeSize 实测
        private const int TargetCallOps = 126;    
        private const int BlockIndex = 22;        
        private const int BlockLength = 59;       
        private const string TargetNormSha16 = "6594e1622742930d"; 
        private const int MemoSlots = 5;          // Verse.TimeSpeed 实测 5 个成员（Paused..Ultrafast）
        private const int RefreshFrames = 60;     // TTL：兜住无法廉价观测的外部输入（键盘布局等）
        private const int ShadowLimit = 32;       // 影子比对次数上限（仅 DevMode 下）
        private const string HandlerType = "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler";

        private struct Memo
        {
            public string Text;
            public KeyCode Code;
            public KeyPrefsData Data;
            public object Lang;
            public int Frame;
            public bool Valid;
        }

        private static readonly Memo[] memo = new Memo[MemoSlots];
        private static long hits, rebuilds, guarded, faults, shadowChecks, shadowMismatch;

        private static MethodInfo targetMethod;
        private static MethodInfo miTooltipFor;
        private static MethodInfo miGetBindingFor;
        private static Func<TimeSpeed, KeyBindingDef> bindingOf;
        private static bool resolved;
        private static string normIl;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(TimeControls), "DoTimeControlsGUI", new[] { typeof(Rect) });
                miGetBindingFor = AccessTools.Method(typeof(TimeControls), "GetBindingFor", new[] { typeof(TimeSpeed) });
                if (miGetBindingFor != null && miGetBindingFor.IsStatic && !miGetBindingFor.ContainsGenericParameters)
                    bindingOf = (Func<TimeSpeed, KeyBindingDef>)Delegate.CreateDelegate(
                        typeof(Func<TimeSpeed, KeyBindingDef>), miGetBindingFor);
                miTooltipFor = AccessTools.Method(typeof(G9059), "TooltipFor", new[] { typeof(TimeSpeed) });
            }
            catch (Exception)
            {
                targetMethod = null;
                miTooltipFor = null;
                bindingOf = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9059), "Transpiler");
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // ── 记忆化入口（被转译后的 IL 调用）──────────────────────────────────
        public static string TooltipFor(TimeSpeed speed)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.MainThread || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return Build(speed); }
            int slot = (int)speed;
            if (slot < 0 || slot >= memo.Length) { guarded++; if (meter) ModuleProbe.Miss(Slot); return Build(speed); }
            // 原块先取 bindingFor，再判 SteamDeck 模式（每次调用都判，模式切换立即改变分支）。
            KeyBindingDef def = bindingOf(speed);
            if (Verse.Steam.SteamDeck.IsSteamDeckInNonKeyboardMode)
            {
                // 设备非键盘分支：逐字复刻原 if 分支、不缓存（不读 KeyPrefsData；标签为 "?" 时原块留 null）。
                guarded++;
                if (meter) ModuleProbe.Miss(Slot);
                return BuildSteamDeck(def);
            }
            string hit;
            if (TryHit(slot, def, out hit))
            {
                ShadowCheck(speed, hit);
                return hit;
            }
            string fresh = BuildKeyboard(def);   // 与原 else 分支同一表达式；异常照原样抛出
            Store(slot, def, fresh);
            return fresh;
        }

        private static bool TryHit(int slot, KeyBindingDef def, out string text)
        {
            text = null;
            bool meter = Probe.S2SlotsReady;
            try
            {
                Memo m = memo[slot];
                if (!m.Valid) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (RealTime.frameCount - m.Frame > RefreshFrames) { if (meter) ModuleProbe.Miss(Slot); return false; }
                KeyPrefsData data = KeyPrefs.KeyPrefsData;
                if (data == null || !ReferenceEquals(data, m.Data)) { if (meter) ModuleProbe.Miss(Slot); return false; }
                object lang = LanguageDatabase.activeLanguage;
                if (!ReferenceEquals(lang, m.Lang)) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A) != m.Code) { if (meter) ModuleProbe.Miss(Slot); return false; }
                text = m.Text;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception)
            {
                faults++;
                text = null;
                return false;
            }
        }

        private static void Store(int slot, KeyBindingDef def, string text)
        {
            try
            {
                KeyPrefsData data = KeyPrefs.KeyPrefsData;
                if (data == null) return;
                if (def == null) return;
                Memo m;
                m.Text = text;
                m.Code = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
                m.Data = data;
                m.Lang = LanguageDatabase.activeLanguage;
                m.Frame = RealTime.frameCount;
                m.Valid = true;
                memo[slot] = m;
                rebuilds++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        /// <summary>普通键盘分支：与原 else 分支逐字相同的表达式；异常照原样抛出（不吞、不改结果）。</summary>
        private static string BuildKeyboard(KeyBindingDef def)
        {
            KeyPrefsData data = KeyPrefs.KeyPrefsData;
            string keyText = GenText.ToStringReadable(data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A));
            return $"{Translator.Translate("HotKeyTip")}: {keyText}";
        }

        /// <summary>设备非键盘分支：与原 if 分支逐字相同；text=="?" 时原块保留 tooltip=null。</summary>
        private static string BuildSteamDeck(KeyBindingDef def)
        {
            string text = (def != null) ? Verse.Steam.SteamDeck.GetKeyBindingLabel(def) : "?";
            if (text != "?")
                return $"{Translator.Translate("HotKeyTip")}: {text}";
            return null;
        }

        /// <summary>整块逐字复刻入口（guard 假 / 越界 / 影子比对用）：读取与异常顺序同原块。</summary>
        private static string Build(TimeSpeed speed)
        {
            KeyBindingDef def = bindingOf(speed);   // Validate() 已保证 bindingOf 非 null 才允许挂载
            if (Verse.Steam.SteamDeck.IsSteamDeckInNonKeyboardMode)
                return BuildSteamDeck(def);
            return BuildKeyboard(def);
        }

        /// <summary>影子比对：仅 DevMode 且未超次数上限时重算一次并逐字符比对，差值只计数不上报行为。</summary>
        private static void ShadowCheck(TimeSpeed speed, string cachedText)
        {
            if (!Prefs.DevMode) return;
            if (shadowChecks >= ShadowLimit) return;
            shadowChecks++;
            string fresh = Build(speed);
            if (!string.Equals(fresh, cachedText, StringComparison.Ordinal)) shadowMismatch++;
        }

        // ── 单块 IL 替换 ────────────────────────────────────────────────────
        //   修复要点：orig/result 分离——先 IL.Copy 快照原流，删插只发生在独立工作副本 result 上；
        //   形状不符与任何异常一律返回未触碰的 orig 快照（旧实现 catch 返回正在改写的工作列表，
        //   RemoveRange 后、InsertRange 前抛异常时交还的是已删原块又未插替换的半改写流）。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null;
            try
            {
                orig = IL.Copy(instructions);
                List<CodeInstruction> result = IL.Copy(orig);
                Resolve();
                if (miTooltipFor == null) return orig;
                int start = LocateBlock(result);
                if (start != BlockIndex) return orig;
                int end = start + BlockLength - 1;
                if (!BlockSafe(result, start, end)) return orig;
                List<CodeInstruction> repl = new List<CodeInstruction>(3);
                repl.Add(new CodeInstruction(OpCodes.Ldloc_3));
                repl.Add(new CodeInstruction(OpCodes.Call, miTooltipFor));
                repl.Add(result[end]);                 
                result.RemoveRange(start, BlockLength);
                result.InsertRange(start, repl);
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9059", e);
                // orig 尚未建成时入参从未被改写，直接交还原流。
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions;
            }
        }

        
        private static int LocateBlock(List<CodeInstruction> list)
        {
            int found = -1;
            for (int i = 0; i + BlockLength <= list.Count; i++)
            {
                if (!MatchesBlock(list, i)) continue;
                if (found >= 0) return -1;
                found = i;
            }
            return found;
        }

        private static bool Loc(CodeInstruction ci, OpCode op, int idx)
        {
            return ci.opcode == op && LocalIndex(ci) == idx;
        }

        private static bool IsLdstr(CodeInstruction ci, string s)
        {
            return ci.opcode == OpCodes.Ldstr && string.Equals(ci.operand as string, s, StringComparison.Ordinal);
        }

        
        private static bool MatchesBlock(List<CodeInstruction> list, int i)
        {
            if (list[i + 0].opcode != OpCodes.Ldloc_3) return false;
            if (!IsCall(list[i + 1], "RimWorld.TimeControls", "GetBindingFor")) return false;
            if (!Loc(list[i + 2], OpCodes.Stloc_S, 4)) return false;
            if (list[i + 3].opcode != OpCodes.Ldnull) return false;
            if (!Loc(list[i + 4], OpCodes.Stloc_S, 5)) return false;
            if (!IsCall(list[i + 5], "Verse.Steam.SteamDeck", "get_IsSteamDeckInNonKeyboardMode")) return false;
            if (list[i + 6].opcode != OpCodes.Brfalse_S) return false;
            if (!Loc(list[i + 7], OpCodes.Ldloc_S, 4)) return false;
            if (list[i + 8].opcode != OpCodes.Brtrue_S) return false;
            if (!IsLdstr(list[i + 9], "?")) return false;
            if (list[i + 10].opcode != OpCodes.Br_S) return false;
            if (!Loc(list[i + 11], OpCodes.Ldloc_S, 4)) return false;
            if (!IsCall(list[i + 12], "Verse.Steam.SteamDeck", "GetKeyBindingLabel")) return false;
            if (!Loc(list[i + 13], OpCodes.Stloc_S, 6)) return false;
            if (!Loc(list[i + 14], OpCodes.Ldloc_S, 6)) return false;
            if (!IsLdstr(list[i + 15], "?")) return false;
            if (!IsCall(list[i + 16], "System.String", "op_Inequality")) return false;
            if (list[i + 17].opcode != OpCodes.Brfalse) return false;
            if (!Loc(list[i + 18], OpCodes.Ldloca_S, 7)) return false;
            if (list[i + 19].opcode != OpCodes.Ldc_I4_2) return false;
            if (list[i + 20].opcode != OpCodes.Ldc_I4_2) return false;
            if (!IsCall(list[i + 21], HandlerType, ".ctor")) return false;
            if (!Loc(list[i + 22], OpCodes.Ldloca_S, 7)) return false;
            if (!IsLdstr(list[i + 23], "HotKeyTip")) return false;
            if (!IsCall(list[i + 24], "Verse.Translator", "Translate")) return false;
            if (!IsCall(list[i + 25], HandlerType, "AppendFormatted")) return false;
            if (!Loc(list[i + 26], OpCodes.Ldloca_S, 7)) return false;
            if (!IsLdstr(list[i + 27], ": ")) return false;
            if (!IsCall(list[i + 28], HandlerType, "AppendLiteral")) return false;
            if (!Loc(list[i + 29], OpCodes.Ldloca_S, 7)) return false;
            if (!Loc(list[i + 30], OpCodes.Ldloc_S, 6)) return false;
            if (!IsCall(list[i + 31], HandlerType, "AppendFormatted")) return false;
            if (!Loc(list[i + 32], OpCodes.Ldloca_S, 7)) return false;
            if (!IsCall(list[i + 33], HandlerType, "ToStringAndClear")) return false;
            if (!Loc(list[i + 34], OpCodes.Stloc_S, 5)) return false;
            if (list[i + 35].opcode != OpCodes.Br_S) return false;
            if (!IsCall(list[i + 36], "Verse.KeyPrefs", "get_KeyPrefsData")) return false;
            if (!Loc(list[i + 37], OpCodes.Ldloc_S, 4)) return false;
            if (list[i + 38].opcode != OpCodes.Ldc_I4_0) return false;
            if (!IsCall(list[i + 39], "Verse.KeyPrefsData", "GetBoundKeyCode")) return false;
            if (!IsCall(list[i + 40], "Verse.GenText", "ToStringReadable")) return false;
            if (!Loc(list[i + 41], OpCodes.Stloc_S, 8)) return false;
            if (!Loc(list[i + 42], OpCodes.Ldloca_S, 9)) return false;
            if (list[i + 43].opcode != OpCodes.Ldc_I4_2) return false;
            if (list[i + 44].opcode != OpCodes.Ldc_I4_2) return false;
            if (!IsCall(list[i + 45], HandlerType, ".ctor")) return false;
            if (!Loc(list[i + 46], OpCodes.Ldloca_S, 9)) return false;
            if (!IsLdstr(list[i + 47], "HotKeyTip")) return false;
            if (!IsCall(list[i + 48], "Verse.Translator", "Translate")) return false;
            if (!IsCall(list[i + 49], HandlerType, "AppendFormatted")) return false;
            if (!Loc(list[i + 50], OpCodes.Ldloca_S, 9)) return false;
            if (!IsLdstr(list[i + 51], ": ")) return false;
            if (!IsCall(list[i + 52], HandlerType, "AppendLiteral")) return false;
            if (!Loc(list[i + 53], OpCodes.Ldloca_S, 9)) return false;
            if (!Loc(list[i + 54], OpCodes.Ldloc_S, 8)) return false;
            if (!IsCall(list[i + 55], HandlerType, "AppendFormatted")) return false;
            if (!Loc(list[i + 56], OpCodes.Ldloca_S, 9)) return false;
            if (!IsCall(list[i + 57], HandlerType, "ToStringAndClear")) return false;
            if (!Loc(list[i + 58], OpCodes.Stloc_S, 5)) return false;
            
            if (!BranchTo(list, i + 6, i + 36)) return false;
            if (!BranchTo(list, i + 8, i + 11)) return false;
            if (!BranchTo(list, i + 10, i + 13)) return false;
            if (!BranchTo(list, i + 17, i + 59)) return false;
            if (!BranchTo(list, i + 35, i + 59)) return false;
            return true;
        }

        private static bool BranchTo(List<CodeInstruction> list, int at, int target)
        {
            CodeInstruction ci = list[at];
            if (ci == null || !IsBranch(ci)) return false;
            if (!(ci.operand is Label)) return false;
            Label lbl = (Label)ci.operand;
            if (target < 0 || target >= list.Count) return false;
            List<Label> tl = list[target].labels;
            return tl != null && tl.Contains(lbl);
        }

        private static int LabelOwner(List<CodeInstruction> list, Label lbl)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].labels != null && list[i].labels.Contains(lbl)) return i;
            return -1;
        }

        // 块安全闸（块内含 5 条分支）：块内仅允许形状核验过的 5 条分支；块内出现的所有标签必须来自这 5 条；
        
        private static bool BlockSafe(List<CodeInstruction> list, int start, int end)
        {
            if (end + 1 >= list.Count) return false;
            int[] brOffsets = { 6, 8, 10, 17, 35 };
            int[] brTargets = { start + 36, start + 11, start + 13, end + 1, end + 1 };
            List<Label> innerLabels = new List<Label>(brOffsets.Length);
            for (int k = 0; k < brOffsets.Length; k++)
            {
                CodeInstruction br = list[start + brOffsets[k]];
                if (!IsBranch(br) || !(br.operand is Label)) return false;
                Label lbl = (Label)br.operand;
                if (LabelOwner(list, lbl) != brTargets[k]) return false;
                innerLabels.Add(lbl);
            }
            for (int i = start; i <= end; i++)
            {
                if (list[i].blocks != null && list[i].blocks.Count > 0) return false;
                if (list[i].labels != null)
                {
                    for (int k = 0; k < list[i].labels.Count; k++)
                        if (!innerLabels.Contains(list[i].labels[k])) return false;
                }
                if (IsBranch(list[i]))
                {
                    bool allowed = false;
                    for (int k = 0; k < brOffsets.Length; k++) if (i == start + brOffsets[k]) { allowed = true; break; }
                    if (!allowed) return false;
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (i >= start && i <= end) continue;
                if (!IsBranch(list[i])) continue;
                if (list[i].operand is Label)
                {
                    int t = LabelOwner(list, (Label)list[i].operand);
                    if (t >= start && t <= end) return false;
                }
                else if (list[i].operand is Label[])
                {
                    Label[] ls = (Label[])list[i].operand;
                    for (int k = 0; k < ls.Length; k++)
                    {
                        int t = LabelOwner(list, ls[k]);
                        if (t >= start && t <= end) return false;
                    }
                }
            }
            return true;
        }

        private static bool IsCall(CodeInstruction ci, string typeFullName, string methodName)
        {
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != methodName) return false;
            return mb.DeclaringType != null && mb.DeclaringType.FullName == typeFullName;
        }

        private static bool IsBranch(CodeInstruction ci)
        {
            OperandType ot = ci.opcode.OperandType;
            return ot == OperandType.InlineBrTarget || ot == OperandType.ShortInlineBrTarget
                || ot == OperandType.InlineSwitch;
        }

        private static int LocalIndex(CodeInstruction ci)
        {
            object o = ci.operand;
            if (o is int) return (int)o;
            LocalVariableInfo lv = o as LocalVariableInfo;
            if (lv != null) return lv.LocalIndex;
            return -1;
        }

        private static int CountCall(List<CodeInstruction> il, string typeFullName, string methodName)
        {
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != methodName) continue;
                if (mb.DeclaringType == null || mb.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi;
                    break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g9059_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9059要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9059宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 当前版本取证过";
            if (targetMethod == null)
                return "G9059目标缺失：RimWorld.TimeControls::DoTimeControlsGUI(UnityEngine.Rect)";
            if (!targetMethod.IsStatic) return "G9059锚点失败：目标不再是静态方法";
            MethodInfo tmi = targetMethod as MethodInfo;
            if (tmi == null || tmi.ReturnType != typeof(void)) return "G9059锚点失败：目标返回类型不是 void";
            ParameterInfo[] tps = targetMethod.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(Rect)) return "G9059锚点失败：目标签名漂移";
            if (bindingOf == null)
                return "G9059锚点失败：TimeControls::GetBindingFor(TimeSpeed) 无法绑定（private static 反射失败）";
            if (miTooltipFor == null) return "G9059锚点失败：辅助方法 TooltipFor(TimeSpeed) 解析不到";

            // 缓存键依赖的成员必须实际存在且极性正确
            PropertyInfo kp = AccessTools.Property(typeof(KeyPrefs), "KeyPrefsData");
            if (kp == null || kp.GetGetMethod(true) == null || kp.PropertyType != typeof(KeyPrefsData))
                return "G9059锚点失败：Verse.KeyPrefs::KeyPrefsData 属性缺失或类型变了";
            MethodInfo gbk = AccessTools.Method(typeof(KeyPrefsData), "GetBoundKeyCode",
                new[] { typeof(KeyBindingDef), typeof(KeyPrefs.BindingSlot) });
            if (gbk == null || !gbk.IsPublic)
                return "G9059锚点失败：KeyPrefsData::GetBoundKeyCode(KeyBindingDef, BindingSlot) 缺失";
            MethodInfo tsr = AccessTools.Method(typeof(GenText), "ToStringReadable", new[] { typeof(KeyCode) });
            if (tsr == null || !tsr.IsStatic) return "G9059锚点失败：GenText::ToStringReadable(KeyCode) 缺失或不再是静态";
            MethodInfo trl = AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) });
            if (trl == null || !trl.IsStatic) return "G9059锚点失败：Translator::Translate(string) 缺失或不再是静态";
            FieldInfo lang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (lang == null || !lang.IsStatic) return "G9059锚点失败：LanguageDatabase::activeLanguage 静态字段缺失";
            
            PropertyInfo sdMode = AccessTools.Property(typeof(Verse.Steam.SteamDeck), "IsSteamDeckInNonKeyboardMode");
            if (sdMode == null || sdMode.GetGetMethod(true) == null || !sdMode.GetGetMethod(true).IsStatic || sdMode.PropertyType != typeof(bool))
                return "G9059锚点失败：Verse.Steam.SteamDeck::IsSteamDeckInNonKeyboardMode 属性缺失或形态变了";
            MethodInfo sdLabel = AccessTools.Method(typeof(Verse.Steam.SteamDeck), "GetKeyBindingLabel", new[] { typeof(KeyBindingDef) });
            if (sdLabel == null || !sdLabel.IsStatic || sdLabel.ReturnType != typeof(string))
                return "G9059锚点失败：Verse.Steam.SteamDeck::GetKeyBindingLabel(KeyBindingDef) 缺失或形态变了";

            
            List<CodeInstruction> il = Insns(targetMethod);
            if (il == null) return "G9059锚点失败：IL 解码失败（PatchProcessor 未返回指令）";
            if (il.Count != TargetInsns) return "G9059锚点失败：指令数=" + il.Count + "，实测308";
            int calls = 0, newobjs = 0;
            for (int i = 0; i < il.Count; i++)
            {
                OpCode op = il[i].opcode;
                if (op == OpCodes.Call || op == OpCodes.Callvirt) calls++;
                else if (op == OpCodes.Newobj) newobjs++;
            }
            if (calls != TargetCallOps) return "G9059锚点失败：call+callvirt=" + calls + "，实测126";
            if (newobjs != 0) return "G9059锚点失败：newobj=" + newobjs + "，实测0";
            if (CountCall(il, "Verse.KeyPrefs", "get_KeyPrefsData") != 1)
                return "G9059锚点失败：KeyPrefs::get_KeyPrefsData 调用数≠1";
            if (CountCall(il, "RimWorld.TimeControls", "GetBindingFor") != 1)
                return "G9059锚点失败：GetBindingFor 调用数≠1";
            if (CountCall(il, "Verse.KeyPrefsData", "GetBoundKeyCode") != 1)
                return "G9059锚点失败：GetBoundKeyCode 调用数≠1";
            if (CountCall(il, "Verse.GenText", "ToStringReadable") != 1)
                return "G9059锚点失败：ToStringReadable 调用数≠1";
            if (CountCall(il, "Verse.Translator", "Translate") != 2)
                return "G9059锚点失败：Translate 调用数≠2（双分支各 1 处）";
            if (CountCall(il, HandlerType, "ToStringAndClear") != 2)
                return "G9059锚点失败：ToStringAndClear 调用数≠2（双分支各 1 处）";
            if (CountCall(il, "Verse.Steam.SteamDeck", "get_IsSteamDeckInNonKeyboardMode") != 1)
                return "G9059锚点失败：SteamDeck::get_IsSteamDeckInNonKeyboardMode 调用数≠1";
            if (CountCall(il, "Verse.Steam.SteamDeck", "GetKeyBindingLabel") != 1)
                return "G9059锚点失败：SteamDeck::GetKeyBindingLabel 调用数≠1";
            if (CountCall(il, "System.String", "op_Inequality") != 1)
                return "G9059锚点失败：String::op_Inequality 调用数≠1";
            if (CountCall(il, HandlerType, "AppendLiteral") != 2)
                return "G9059锚点失败：AppendLiteral 调用数≠2（双分支各 1 处）";
            if (CountCall(il, HandlerType, "AppendFormatted") != 4)
                return "G9059锚点失败：AppendFormatted 调用数≠4（双分支各 2 处）";
            int at = LocateBlock(il);
            if (at != BlockIndex)
                return "G9059锚点失败：提示串单块形状不唯一或位置漂移（定位=" + at + "，实测22）";

            int cs;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out cs, out sha, out err))
                return "G9059锚点失败：归一化 IL 指纹不可用（" + (err ?? "unknown") + "）";
            if (cs != TargetCodeSize || sha != TargetNormSha16)
                return "G9059锚点失败：归一化 IL 指纹漂移（cs=" + cs + " norm=" + (sha ?? "null") + "，要求 cs=" + TargetCodeSize + " norm=" + TargetNormSha16 + "）";
            normIl = sha;

            // 负对照：编造的成员名必须解析为 null，否则判据空转
            if (AccessTools.Method(typeof(TimeControls), "DoTimeControlsGUIZZZ9059") != null)
                return "G9059负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(typeof(KeyPrefsData), "GetBoundKeyCodeZZZ9059") != null)
                return "G9059负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(typeof(LanguageDatabase), "activeLanguageZZZ9059") != null)
                return "G9059负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        public static string Report()
        {
            return "G9059 hits=" + hits + " rebuilds=" + rebuilds + " guarded=" + guarded + " faults=" + faults
                 + " shadowChecks=" + shadowChecks + " shadowMismatch=" + shadowMismatch
                 + " targets=" + Targets().Length + " normIl=" + (normIl ?? "n/a");
        }

        public static void Clear()
        {
            hits = rebuilds = guarded = faults = shadowChecks = shadowMismatch = 0;
            Array.Clear(memo, 0, memo.Length);
        }
    }
}
