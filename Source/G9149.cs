// ============================================================================
// G9149 · 上传确认窗：译文查表复用

//   成本分组：对话框 OnGUI 翻译与布局 · 频率：HOT_FRAME（每帧热点）
//   ExactKey : Assembly-CSharp::RimWorld.Dialog_ConfirmModUpload::DoWindowContents(

//


//   形参：(1,'inRect' UnityEngine.Rect)      返回 void


//     Dialog_MessageBox::DoWindowContents(Rect)            ← 基类绘制
//     Rect::get_x / Rect::get_height / Rect::get_width
//     Vector2::.ctor
//     Widgets::Checkbox(Vector2,ref bool,float,bool,bool,Texture2D,Texture2D)
//     Text::get_LineHeight

//     Widgets::Label(Rect,TaggedString)
//     Dialog_ConfirmModUpload::AssetPackOption(...)  ×2

//   字段访问：mod（本类 private 实例字段 ModMetaData）·
//             ModMetaData::translationMod / uploadBuildAssetPack / uploadSkipSourceTextures（均 public 实例字段）
//


//     未命中再查 defaultLanguage；Prefs.DevMode 为真时还要过 PseudoTranslated 并重建 TaggedString）。
//     本方法每帧每开一次窗口就调它一次，而实参是同一个常量 "TagAsTranslation"。

//     = 一次数组读。按当前程序集证据**不缓存**：收益仅一次数组读，却要自担 lineHeights 重建后的陈旧风险。
//     （同组姊妹模块 G9148 对同一成员给出同一判定，判据一致。）
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────


//   labels / blocks / 异常块全部原样保留，指令条数一条不增不减。


//     · 失效源按当前版本 Translate 的依赖面写全：LanguageDatabase.activeLanguage（语言数据本体，
//       切语言即换对象）+ Prefs.DevMode（伪翻译分支）。任一变化 ⇒ 整表清空。
//     · 上限 64，超限整体清空（有界、不增长）。
//     · activeLanguage 尚未装载（null）时不入缓存，直算。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 绘制序列、Rect 坐标、GUI 颜色、Checkbox/Label/AssetPackOption/基类调用一字未动；
//     ref bool 字段的就地改写语义仍由原指令完成，缓存绝不碰宿主状态。
//   · 译文只在「语言与 DevMode 未变」时复用，而 Translate 当前只依赖这两项 + 实参。
//   · 只读宿主静态状态，不写任何宿主字段、不碰 Rand、不加锁；仅主线程（IMGUI）。
//   · Transpiler 任何异常 ⇒ 原样返回未改指令列表；CachedTranslate 任何异常 ⇒ 回落直调原生 Translate。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一且为实例方法 / 形参名与类型逐字 / 返回 void /
//   反射成员非空且极性正确 / Transpiler 签名 / 当前程序集 IL 结构自校准（调用点总数 == 逐名累计，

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
    [LeanModule("G9149", "上传确认窗译文查表复用", 1, HostGen.V17)]
    public static class G9149
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（739）；打点见本模块的补丁与替代方法（Entered=入口 / Fallback=guard 放行原版 / Hit=生效 / Miss=尝试未命中；异常路径不计）。
        private const int Slot = 738;

        public const string ContractId = "G9149.Dialog_ConfirmModUpload.tag-as-translation.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Dialog_ConfirmModUpload::DoWindowContents("
            + "UnityEngine.Rect)@0x0600C006。\n"
            + "消除的成本路径：每帧一次 Verse.Translator::Translate(string) 语言表查表（实参为常量）。\n"
            + "做法：Transpiler 只把指向 Translator::Translate(string) 的 call 指令的被调者换成有界缓存版；"
            + "opcode、栈形状、labels、异常块与其余全部指令原样保留。\n"
            + "失效源：LanguageDatabase.activeLanguage 或 Prefs.DevMode 变化即整表清空；缓存上限 64、超限清空。\n"
            + "严格等价依据：译文只在语言与 DevMode 未变时复用；ref bool 字段改写、Rect 坐标、绘制序列一字未动；"
            + "只读宿主状态、零 RNG、零存档写入。\n"
            + "安全阀：形参名与类型逐字核、实例极性核、当前版本 IL 结构自校准、调用点总数逐名可解释；任一不符即不挂载。\n"
            + "触发生效条件：HOT_FRAME，模组上传确认窗打开期间每帧。";

        // 有界正面缓存上限：超出即整体清空，绝不无限增长。
        private const int CacheLimit = 64;

        private static MethodInfo targetMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo cachedTranslateMethod;
        private static FieldInfo languageField;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> cache;
        private static object cacheLanguage;
        private static bool cacheDevMode;

        private static long lookups;
        private static long hits;
        private static long misses;
        private static long bypassed;
        private static long fallbacks;
        private static int rewrittenSites;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Dialog_ConfirmModUpload), "DoWindowContents",
                    new Type[] { typeof(Rect) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                cachedTranslateMethod = typeof(G9149).GetMethod("CachedTranslate",
                    BindingFlags.Static | BindingFlags.NonPublic);
                languageField = typeof(LanguageDatabase).GetField("activeLanguage",
                    BindingFlags.Static | BindingFlags.Public);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9149", e);
                targetMethod = null;
                translateMethod = null;
                cachedTranslateMethod = null;
                languageField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 的安装序：模块有 Install(Harmony) 就调用它 ⇒ 本模块不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || cachedTranslateMethod == null) return;
            MethodInfo tp = typeof(G9149).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9149 仅在宿主代际 1.7（HostGen.V17）上验证过，当前=" + Gate.HostGenerationName;

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9149 目标未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(Dialog_ConfirmModUpload))
                return "G9149 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null)
                return "G9149 锚点不是方法";
            // 当前程序集 mdStatic=False：实例方法，必须用 __instance 语义，不得照搬静态方法的 __0/__1。
            if (mi.IsStatic)
                return "G9149 锚点应为实例方法（当前 mdStatic=False），不得按静态方法绑定 __0/__1";
            if (mi.ReturnType != typeof(void))
                return "G9149 锚点返回类型异常：" + mi.ReturnType.FullName;

            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 1)
                return "G9149 锚点形参数=" + hostParams.Length + "，要求 1（重载或签名已变）";
            if (hostParams[0].Name != "inRect")
                return "G9149 锚点形参名=" + hostParams[0].Name + "，期望 inRect";
            if (hostParams[0].ParameterType != typeof(Rect))
                return "G9149 锚点形参类型=" + hostParams[0].ParameterType + "，期望 UnityEngine.Rect";

            if (translateMethod == null)
                return "G9149 反射成员缺失：Verse.Translator::Translate(string)";
            if (!translateMethod.IsStatic)
                return "G9149 反射成员极性异常：Translator::Translate 应为静态方法";
            if (cachedTranslateMethod == null || !cachedTranslateMethod.IsStatic)
                return "G9149 缓存替代方法缺失或非静态：CachedTranslate(string)";
            ParameterInfo[] cp = cachedTranslateMethod.GetParameters();
            if (cp.Length != 1 || cp[0].ParameterType != typeof(string)
                || cachedTranslateMethod.ReturnType != typeof(TaggedString))
                return "G9149 缓存替代方法签名异常：要求 static TaggedString CachedTranslate(string)";
            if (languageField == null)
                return "G9149 失效面成员缺失：Verse.LanguageDatabase.activeLanguage";
            if (!languageField.IsStatic)
                return "G9149 失效面成员极性异常：activeLanguage 应为静态字段";

            MethodInfo tp = typeof(G9149).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null)
                return "G9149 Transpiler 方法缺失";
            if (tp.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9149 Transpiler 返回类型异常：" + tp.ReturnType;
            ParameterInfo[] tpParams = tp.GetParameters();
            if (tpParams.Length != 1 || tpParams[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9149 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";

            // ── 当前程序集 IL 结构自校准（不钉历史计数，判的是关系是否仍成立）──
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9149 锚点方法体解码失败：" + err;

            int translate = S062IlScan.CountCall(t, "Translate", "Translator");
            int ldstrTag = S062IlScan.CountLdstr(t, "TagAsTranslation");
            int baseCall = S062IlScan.CountCall(t, "DoWindowContents", "Dialog_MessageBox");
            int checkbox = S062IlScan.CountCall(t, "Checkbox", "Widgets");
            int label = S062IlScan.CountCall(t, "Label", "Widgets");
            int asset = S062IlScan.CountCall(t, "AssetPackOption", "Dialog_ConfirmModUpload");
            int lineHeight = S062IlScan.CountCall(t, "get_LineHeight", "Text");
            int rectCtor = S062IlScan.CountCall(t, ".ctor", "Rect");
            int vec2Ctor = S062IlScan.CountCall(t, ".ctor", "Vector2");
            int rectX = S062IlScan.CountCall(t, "get_x", "Rect");
            int rectY = S062IlScan.CountCall(t, "get_height", "Rect");
            int rectW = S062IlScan.CountCall(t, "get_width", "Rect");
            if (translate < 0 || ldstrTag < 0 || baseCall < 0 || checkbox < 0 || label < 0 || asset < 0
                || lineHeight < 0 || rectCtor < 0 || vec2Ctor < 0 || rectX < 0 || rectY < 0 || rectW < 0)
                return "G9149 锚点方法体部分指令解析失败（计数返回 -1）";

            if (translate < 1)
                return "G9149 锚点内 Translator::Translate 调用数=0（本模块零收益，目标已不成立）";
            if (translate != ldstrTag)
                return "G9149 锚点 Translate=" + translate + " 而 \"TagAsTranslation\" 的 ldstr=" + ldstrTag
                    + "，调用点实参来源已变";
            if (translate != label)
                return "G9149 锚点 Translate=" + translate + " 与 Label=" + label + " 不等（译文不再直接喂给 Label）";
            if (baseCall != 1 || checkbox != 1)
                return "G9149 锚点基类调用=" + baseCall + " Checkbox=" + checkbox + "，要求各 1";
            if (asset != 2)
                return "G9149 锚点 AssetPackOption 调用数=" + asset + "，要求 2（两个上传选项行）";
            if (rectCtor != 1 || vec2Ctor != 1 || lineHeight != 1)
                return "G9149 锚点 Rect::.ctor=" + rectCtor + " Vector2::.ctor=" + vec2Ctor
                    + " LineHeight=" + lineHeight + "，要求各 1";

            // 自校准：方法体的全部调用点必须被上面的逐名计数完全解释（不多不少）。
            int named = translate + baseCall + checkbox + label + asset + lineHeight
                        + rectCtor + vec2Ctor + rectX + rectY + rectW;
            int callSites = CountCallSites(ins);
            if (callSites != named)
                return "G9149 锚点调用点总数=" + callSites + "，逐名累计=" + named
                    + "（有未归名的调用，方法体已变）";

            // 负对照：编造的方法名必须精确 0 命中，否则匹配判据不可信。
            if (S062IlScan.CountCall(t, "TagAsTranslationFabricatedG9149", null) != 0)
                return "G9149 负对照异常：编造方法名命中数≠0";
            return null;
        }

        private static int CountCallSites(List<S062IlScan.Ins> ins)
        {
            if (ins == null) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                OpCode op = ins[i].Op;
                if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj) n++;
            }
            return n;
        }

        // ── 补丁本体：只换被调者，绝不增删指令、绝不动 labels / blocks ──────────────
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            List<CodeInstruction> list;
            try
            {
                list = new List<CodeInstruction>(instructions);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9149", e);
                return instructions;
            }
            try
            {
                if (translateMethod == null || cachedTranslateMethod == null) return list;
                int replaced = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if (ci == null) continue;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (callee == null || callee.DeclaringType != typeof(Translator)) continue;
                    if (callee.Name != "Translate") continue;
                    ParameterInfo[] cp = callee.GetParameters();
                    if (cp.Length != 1 || cp[0].ParameterType != typeof(string)) continue;
                    
                    ci.operand = cachedTranslateMethod;
                    replaced++;
                }
                rewrittenSites = replaced;
                return list;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9149", e);
                return list;
            }
        }

        private static TaggedString CachedTranslate(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 模块被运行时禁用（或尚未绑定）时不继续优化：直调原生，行为与未打补丁一致。
            if (State == null || !State.Active)
            {
                bypassed++; if (meter) ModuleProbe.Fallback(Slot);
                return Translator.Translate(key);
            }
            lookups++;
            if (key == null)
            {
                bypassed++; if (meter) ModuleProbe.Miss(Slot);
                return Translator.Translate(key);
            }
            try
            {
                if (!EnsureCache())
                {
                    bypassed++; if (meter) ModuleProbe.Miss(Slot);
                    return Translator.Translate(key);
                }
                TaggedString value;
                if (cache.TryGetValue(key, out value))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return value;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                value = Translator.Translate(key);
                if (cache.Count >= CacheLimit) cache.Clear();
                cache[key] = value;
                return value;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9149", e);
                fallbacks++;
                return Translator.Translate(key);
            }
        }

        // 失效源同步：语言数据本体或 DevMode 变化 ⇒ 整表清空。语言未装载时不入缓存。
        private static bool EnsureCache()
        {
            object lang = LanguageDatabase.activeLanguage;
            if (lang == null) return false;
            bool dev = Prefs.DevMode;
            if (cache != null && object.ReferenceEquals(lang, cacheLanguage) && dev == cacheDevMode)
                return true;
            if (cache == null)
                cache = new Dictionary<string, TaggedString>();
            else
                cache.Clear();
            cacheLanguage = lang;
            cacheDevMode = dev;
            return true;
        }

        public static void Clear()
        {
            cache = null;
            cacheLanguage = null;
            cacheDevMode = false;
            lookups = hits = misses = bypassed = fallbacks = 0;
            rewrittenSites = 0;
        }

        public static string Report()
        {
            return "G9149 查表=" + lookups + "｜命中=" + hits + "｜未命中=" + misses
                 + "｜旁路=" + bypassed + "｜回落原生=" + fallbacks
                 + "｜条目=" + (cache == null ? 0 : cache.Count)
                 + "｜已改写调用点=" + rewrittenSites;
        }
    }
}
