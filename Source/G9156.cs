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
    // G9156 · 燃油自动开关提示文案缓存
    //
    // 目标方法：RimWorld.Gizmo_SetFuelLevel 的私有实例方法 RefuelTip()，返回 string。
    //
    // 机制：ConditionalWeakTable<Gizmo_SetFuelLevel, CacheEntry> 每实例一槽；
    //   Prefix 先算全键（allowAutoRefuel、TargetFuelLevel 精确位、绑定 KeyCode、
    //   KeyPrefsData 实例、KeyBindingDef 实例、LoadedLanguage 实例、DevMode、
    //   refuelable 实例、TipSectionTitleColor、SteamDeck 非键盘模式），
    //   全等即复用缓存串（命中 O(1)），任一变更即按原表达式逐字重建；
    //   命中路径不触发原体的任何翻译、格式化或拼接。
    //   消除的成本：每次 Tip 的 4 次 Translate、格式化 Resolve、Colorize、
    //   UncapitalizeFirst/Named 以及字符串拼接与插值处理器分配。
    //
    // 调用点计数：Translator.Translate=4、格式化 Translate=1、Resolve=1、
    //   Colorize=1、UncapitalizeFirst=1、Named=1。
    //
    // 宿主成员一律经 AccessTools 解析出的 FieldInfo/MethodInfo 读取，不直点私有成员。
    //
    // SteamDeck 非键盘模式为真时直接返回 head+desc（跳过尾随空行与热键段）；
    //   热键段以 TaggedString op_Addition 拼接。
    // 等价性：返回 string 不可变，调用方 DrawHeader 经 TipRegion 委托同帧瞬时读取；
    //   重建表达式与原体逐段相同（当前版本 IL 254B / 74 条实读，含 Colorize 段与 SteamDeck 分支）。
    //   该模式参与缓存键，且 BuildTip 在同一分支返回相同串。
    //
    // 无 RNG、无线程切换、不入存档、无对象身份外泄。
    // 影子校验：每 256 次调用放行一次原体，Postfix 把原版返回值与本模块预测做 Ordinal 比对，
    //   不一致即 Gate.Block。
    // 安全阀：Gate.CanUse 为假 / refuelable 或键位数据为 null / 任何异常 => 计数 fallback 并 return true 交还原体执行。
    [LeanModule("G9156", "燃油自动开关提示文案缓存", 2, HostGen.V17)]
    public static class G9156
    {
        public static ModuleState State;
        private const int Slot = 589;

        public const string ContractId = "G9156.GizmoSetFuelLevel.refueltip-cwtcache.v1";

        public const string ContractDescription =
            "对 RimWorld.Gizmo_SetFuelLevel 的私有实例方法 RefuelTip 打 Prefix 补丁（ConditionalWeakTable 按实例缓存返回值）。\n" +
            "消除的成本：悬停时每帧 Tip 的 4 次 Translate、格式化 Translate+Resolve、Colorize、UncapitalizeFirst+Named、多次 Concat 与插值 handler 分配。\n" +
            "做法：Prefix 先算全键（allowAutoRefuel、TargetFuelLevel 精确浮点位、绑定 KeyCode、KeyPrefsData 与 KeyBindingDef 实例、LoadedLanguage 实例、DevMode、refuelable 实例、TipSectionTitleColor、SteamDeck 非键盘模式），全等复用缓存串，任一变更按原表达式逐字重建。\n" +
            "等价依据：返回 string 不可变、调用方为 DrawHeader 经 TipRegion 委托同帧瞬时读取；重建表达式与原体逐段相同（当前版本 IL 254B/74条实读，含原体 Colorize 段与 SteamDeck 分支，该模式入缓存键且 BuildTip 在该分支返回同一串）。\n" +
            "影子校验：每 256 次放行原体一次，Postfix 逐字符比对预测与原版返回值，不一致即 Block。\n" +
            "安全阀：Gate.CanUse 为假 / 宿主对象或键位数据为 null / 任何异常 => 记 fallback 并 return true 交还原体。\n" +
            "锚点：codeSize=254、74 条指令、call+callvirt=27、Translate=4、格式化Translate/Resolve/Colorize/GetBoundKeyCode 各=1、ldfld refuelable=2、SteamDeck 非键盘模式 getter=1、TaggedString op_Addition=3（当前版本解码实测；原 235B/62条，当前版本新增 SteamDeck 分支与热键 TaggedString 拼接）。";

        private const int ShadowEvery = 256;

        private sealed class CacheEntry
        {
            public string Text;
            public bool Valid;
            public bool Allow;
            public int TargetBits;
            public KeyCode BoundCode;
            public KeyPrefsData Data;
            public KeyBindingDef Def;
            public LoadedLanguage Lang;
            public bool DevMode;
            public CompRefuelable Refuelable;
            public Color TipColor;
            public bool SteamDeckNonKeyboard;
        }

        private static readonly ConditionalWeakTable<Gizmo_SetFuelLevel, CacheEntry> Cache =
            new ConditionalWeakTable<Gizmo_SetFuelLevel, CacheEntry>();

        private static Type hostType;
        private static MethodInfo targetMethod;
        private static FieldInfo refuelableField;
        private static FieldInfo langField;
        private static MethodInfo steamDeckGetter;
        private static bool resolved;

        private static long hits;
        private static long rebuilds;
        private static long fallbacks;
        private static long bypassed;
        private static long shadowChecks;
        private static long shadowMismatch;
        private static int shadowTick;
        private static string normIl;

        [ThreadStatic] private static bool shadowHas;
        [ThreadStatic] private static string shadowPredicted;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                hostType = typeof(Gizmo_SetFuelLevel);
                
                MethodInfo[] cands = hostType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                for (int i = 0; i < cands.Length; i++)
                {
                    MethodInfo m = cands[i];
                    if (m.Name != "RefuelTip") continue;
                    if (m.IsStatic) continue;
                    if (m.ReturnType != typeof(string)) continue;
                    if (m.GetParameters().Length != 0) continue;
                    targetMethod = m;
                    break;
                }
                refuelableField = AccessTools.Field(hostType, "refuelable");
                langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                Type steamDeckType = AccessTools.TypeByName("Verse.Steam.SteamDeck");
                steamDeckGetter = steamDeckType == null ? null : AccessTools.PropertyGetter(steamDeckType, "IsSteamDeckInNonKeyboardMode");
            }
            catch (Exception)
            {
                targetMethod = null;
                refuelableField = null;
                langField = null;
                steamDeckGetter = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9156), "Prefix");
            MethodInfo post = AccessTools.Method(typeof(G9156), "Postfix");
            if (pre == null || post == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        // 与原体逐段相同的表达式；boundCode 由 Prefix 已算好（与键比较共用同一取值，避免二次求值漂移）
        private static string BuildTip(CompRefuelable refuelable, KeyCode boundCode, bool steamDeckNonKeyboard)
        {
            string head = "CommandToggleAllowAutoRefuel".Translate() + "\n\n";
            string onOff = refuelable.allowAutoRefuel ? "On".Translate() : "Off".Translate();
            string targetText = refuelable.TargetFuelLevel.ToString("F0").Colorize(ColoredText.TipSectionTitleColor);
            string desc = "CommandToggleAllowAutoRefuelDesc".Translate(targetText, onOff.UncapitalizeFirst().Named("ONOFF")).Resolve();
            string hotKey = "HotKeyTip".Translate() + ": " + boundCode.ToStringReadable();
            
            if (steamDeckNonKeyboard) return string.Concat(head, desc);
            return string.Concat(head, desc, "\n\n", hotKey);
        }

        private static bool Prefix(Gizmo_SetFuelLevel __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            shadowHas = false;
            shadowPredicted = null;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (refuelableField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CompRefuelable refuelable = refuelableField.GetValue(__instance) as CompRefuelable;
                if (refuelable == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                KeyBindingDef def = KeyBindingDefOf.Command_ItemForbid;
                KeyPrefsData data = KeyPrefs.KeyPrefsData;
                if (def == null || data == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                KeyCode boundCode = data.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
                bool allow = refuelable.allowAutoRefuel;
                int targetBits = BitConverter.SingleToInt32Bits(refuelable.TargetFuelLevel);
                bool devMode = Prefs.DevMode;
                Color tipColor = ColoredText.TipSectionTitleColor;
                if (steamDeckGetter == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool steamDeckNonKeyboard = (bool)steamDeckGetter.Invoke(null, null);

                // 影子抽样：放行原体一次，Postfix 与预测对拍
                if (++shadowTick >= ShadowEvery)
                {
                    shadowTick = 0;
                    shadowPredicted = BuildTip(refuelable, boundCode, steamDeckNonKeyboard);
                    shadowHas = true;
                    shadowChecks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                CacheEntry entry = Cache.GetValue(__instance, CreateEntry);
                if (entry.Valid
                    && entry.Allow == allow
                    && entry.TargetBits == targetBits
                    && entry.BoundCode == boundCode
                    && ReferenceEquals(entry.Data, data)
                    && ReferenceEquals(entry.Def, def)
                    && ReferenceEquals(entry.Lang, lang)
                    && entry.DevMode == devMode
                    && ReferenceEquals(entry.Refuelable, refuelable)
                    && entry.TipColor == tipColor
                    && entry.SteamDeckNonKeyboard == steamDeckNonKeyboard)
                {
                    __result = entry.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                string built = BuildTip(refuelable, boundCode, steamDeckNonKeyboard);
                entry.Text = built;
                entry.Allow = allow;
                entry.TargetBits = targetBits;
                entry.BoundCode = boundCode;
                entry.Data = data;
                entry.Def = def;
                entry.Lang = lang;
                entry.DevMode = devMode;
                entry.Refuelable = refuelable;
                entry.TipColor = tipColor;
                entry.SteamDeckNonKeyboard = steamDeckNonKeyboard;
                entry.Valid = true;
                rebuilds++;
                __result = built;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                fallbacks++;
                shadowHas = false;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        private static CacheEntry CreateEntry(Gizmo_SetFuelLevel key)
        {
            return new CacheEntry();
        }

        private static void Postfix(ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!shadowHas) return;
            shadowHas = false;
            string predicted = shadowPredicted;
            shadowPredicted = null;
            if (!string.Equals(predicted, __result, StringComparison.Ordinal))
            {
                shadowMismatch++;
                Gate.Block(State, "G9156 影子校验不一致：前缀重建与原版 RefuelTip 返回值不同");
            }
        }

        // IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）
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
                DynamicMethod dm = new DynamicMethod("g9156_ilgen", typeof(void), new Type[0]);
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

        private static int CountFieldOp(List<CodeInstruction> il, OpCode op, string typeFullName, string fieldName)
        {
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != op) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != fieldName) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9156 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (hostType == null)
                return "G9156 目标类型缺失：RimWorld.Gizmo_SetFuelLevel";
            if (targetMethod == null)
                return "G9156 目标方法缺失：Gizmo_SetFuelLevel::RefuelTip() 实例无参 string";
            if (targetMethod.IsStatic)
                return "G9156 目标极性错误：RefuelTip 应为实例方法（实测 IsStatic=false）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9156 目标返回类型异常：" + targetMethod.ReturnType;
            if (targetMethod.GetParameters().Length != 0)
                return "G9156 目标签名漂移：RefuelTip 应为无参";
            if (refuelableField == null || refuelableField.IsStatic)
                return "G9156 反射成员缺失或极性错误：Gizmo_SetFuelLevel::refuelable 应为实例字段";
            if (refuelableField.FieldType != typeof(CompRefuelable))
                return "G9156 反射成员类型漂移：refuelable 应为 CompRefuelable，现为 " + refuelableField.FieldType;
            if (langField == null || !langField.IsStatic)
                return "G9156 语言锚点缺失：LanguageDatabase::activeLanguage 应为静态字段";
            if (steamDeckGetter == null || !steamDeckGetter.IsStatic || steamDeckGetter.ReturnType != typeof(bool))
                return "G9156 锚点失败：Verse.Steam.SteamDeck::IsSteamDeckInNonKeyboardMode 应为静态 bool 属性 getter（原体新增分支的锚点）";

            // 缓存键依赖的宿主成员必须在当前版本中存在且极性正确
            FieldInfo allowField = AccessTools.Field(typeof(CompRefuelable), "allowAutoRefuel");
            if (allowField == null || allowField.IsStatic || allowField.FieldType != typeof(bool))
                return "G9156 锚点失败：CompRefuelable::allowAutoRefuel 应为 public 实例 bool 字段";
            PropertyInfo targetProp = AccessTools.Property(typeof(CompRefuelable), "TargetFuelLevel");
            if (targetProp == null || targetProp.PropertyType != typeof(float) || targetProp.GetGetMethod(true) == null)
                return "G9156 锚点失败：CompRefuelable::TargetFuelLevel 应为 float 属性且有 getter";
            PropertyInfo kp = AccessTools.Property(typeof(KeyPrefs), "KeyPrefsData");
            if (kp == null || kp.GetGetMethod(true) == null || kp.PropertyType != typeof(KeyPrefsData))
                return "G9156 锚点失败：Verse.KeyPrefs::KeyPrefsData 属性缺失或类型变了";
            MethodInfo gbk = AccessTools.Method(typeof(KeyPrefsData), "GetBoundKeyCode",
                new[] { typeof(KeyBindingDef), typeof(KeyPrefs.BindingSlot) });
            if (gbk == null || !gbk.IsPublic)
                return "G9156 锚点失败：KeyPrefsData::GetBoundKeyCode(KeyBindingDef, BindingSlot) 缺失";
            MethodInfo tsr = AccessTools.Method(typeof(GenText), "ToStringReadable", new[] { typeof(KeyCode) });
            if (tsr == null || !tsr.IsStatic)
                return "G9156 锚点失败：GenText::ToStringReadable(KeyCode) 缺失或不再是静态";
            MethodInfo trl = AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) });
            if (trl == null || !trl.IsStatic)
                return "G9156 锚点失败：Translator::Translate(string) 缺失或不再是静态";
            FieldInfo tipColorField = AccessTools.Field(typeof(ColoredText), "TipSectionTitleColor");
            if (tipColorField == null || !tipColorField.IsStatic || tipColorField.FieldType != typeof(Color))
                return "G9156 锚点失败：ColoredText::TipSectionTitleColor 应为静态 Color 字段（原体确有 Colorize 段）";
            if (AccessTools.Property(typeof(Prefs), "DevMode") == null)
                return "G9156 锚点失败：Prefs::DevMode 属性缺失";

            
            List<CodeInstruction> il = Insns(targetMethod);
            if (il == null) return "G9156 锚点失败：IL 解码失败（PatchProcessor 未返回指令）";
            if (il.Count != 74) return "G9156 锚点失败：指令数=" + il.Count + "，当前版本实测74";
            int calls = 0, newobjs = 0;
            for (int i = 0; i < il.Count; i++)
            {
                OpCode op = il[i].opcode;
                if (op == OpCodes.Call || op == OpCodes.Callvirt) calls++;
                else if (op == OpCodes.Newobj) newobjs++;
            }
            if (calls != 27) return "G9156 锚点失败：call+callvirt=" + calls + "，当前版本实测27";
            if (newobjs != 0) return "G9156 锚点失败：newobj=" + newobjs + "，当前版本实测0";
            // 语义锚点：缓存键覆盖的每个外部决定项调用点必须仍在且不多不少（当前版本实测）
            if (CountCall(il, "Verse.Translator", "Translate") != 4)
                return "G9156 锚点失败：Translator::Translate 调用数≠4（当前版本实测）";
            if (CountCall(il, "Verse.TranslatorFormattedStringExtensions", "Translate") != 1)
                return "G9156 锚点失败：格式化 Translate 调用数≠1";
            if (CountCall(il, "Verse.TaggedString", "Resolve") != 1)
                return "G9156 锚点失败：TaggedString::Resolve 调用数≠1";
            if (CountCall(il, "Verse.ColoredText", "Colorize") != 1)
                return "G9156 锚点失败：ColoredText::Colorize 调用数≠1（原体确有该段）";
            if (CountCall(il, "Verse.GenText", "UncapitalizeFirst") != 1)
                return "G9156 锚点失败：GenText::UncapitalizeFirst 调用数≠1";
            if (CountCall(il, "Verse.NamedArgumentUtility", "Named") != 1)
                return "G9156 锚点失败：NamedArgumentUtility::Named 调用数≠1";
            if (CountCall(il, "Verse.KeyPrefs", "get_KeyPrefsData") != 1)
                return "G9156 锚点失败：KeyPrefs::get_KeyPrefsData 调用数≠1";
            if (CountCall(il, "Verse.KeyPrefsData", "GetBoundKeyCode") != 1)
                return "G9156 锚点失败：GetBoundKeyCode 调用数≠1";
            if (CountCall(il, "Verse.GenText", "ToStringReadable") != 1)
                return "G9156 锚点失败：ToStringReadable 调用数≠1";
            if (CountCall(il, "RimWorld.CompRefuelable", "get_TargetFuelLevel") != 1)
                return "G9156 锚点失败：get_TargetFuelLevel 调用数≠1";
            if (CountCall(il, "System.String", "Concat") != 3)
                return "G9156 锚点失败：String.Concat 调用数≠3（当前版本实测）";
            if (CountCall(il, "Verse.Steam.SteamDeck", "get_IsSteamDeckInNonKeyboardMode") != 1)
                return "G9156 锚点失败：SteamDeck 非键盘模式 getter 调用数≠1（新增分支锚点）";
            if (CountCall(il, "Verse.TaggedString", "op_Addition") != 3)
                return "G9156 锚点失败：TaggedString::op_Addition 调用数≠3（热键拼接锚点）";
            if (CountFieldOp(il, OpCodes.Ldfld, "RimWorld.Gizmo_SetFuelLevel", "refuelable") != 2)
                return "G9156 锚点失败：ldfld refuelable 调用数≠2（当前版本实测）";
            if (CountFieldOp(il, OpCodes.Ldsfld, "Verse.ColoredText", "TipSectionTitleColor") != 1)
                return "G9156 锚点失败：ldsfld TipSectionTitleColor 调用数≠1";

            // Prefix/Postfix 签名必须存在（安装形态自查：本模块走 Install 手动 Patch）
            MethodInfo mPre = typeof(G9156).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null)
                return "G9156 Prefix 方法签名异常";
            MethodInfo mPost = typeof(G9156).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPost == null)
                return "G9156 Postfix 方法签名异常";

            int cs;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out cs, out sha, out err))
                return "G9156 锚点失败：归一化 IL 指纹不可用（" + (err ?? "unknown") + "）";
            if (cs != 254) return "G9156 锚点失败：codeSize=" + cs + "，当前版本实测254";
            if (!string.Equals(sha, "b79b07e9f5b82c99", StringComparison.Ordinal))
                return "G9156 锚点失败：归一化 IL 指纹=" + sha + "，实测 b79b07e9f5b82c99";
            normIl = sha;

            // 负对照：编造的成员名必须解析为 null，否则判据空转
            if (AccessTools.Method(hostType, "RefuelTipZZZ9156") != null)
                return "G9156 负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(hostType, "refuelableZZZ9156") != null)
                return "G9156 负对照失败：编造字段名竟然解析到了（判据空转）";
            if (AccessTools.Method(typeof(KeyPrefsData), "GetBoundKeyCodeZZZ9156") != null)
                return "G9156 负对照失败：编造方法名竟然解析到了（判据空转）";

            return null;
        }

        public static string Report()
        {
            return "G9156 hits=" + hits + " rebuilds=" + rebuilds + " fallbacks=" + fallbacks + " bypassed=" + bypassed
                + " shadowChecks=" + shadowChecks + " shadowMismatch=" + shadowMismatch
                + " targets=" + Targets().Length + " normIl=" + (normIl ?? "n/a");
        }
    }
}
