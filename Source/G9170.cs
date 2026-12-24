
// 模块契约：G9170.VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ.slavetab-memo.v1
//
// ── 本模块针对的成本（ExactKey）──────────────────────────────────────────────────




//   当前调用面（节选）：ITab::get_SelPawn ×24、TaggedString::op_Addition ×36、
//     Translator::Translate ×21、GenText::ToStringPercent ×9、
//     Enumerable::OrderBy/OrderByDescending/Select/Any ×5、GenText::ToLineList ×2。
//
// ── 为什么选窄锚点 Transpiler 而不是手写 Prefix ─────────────────────────────

//   「Prefix 分段缓存更稳」。当前程序集实读后判断相反：2239B / 620 指令 / 218 次调用 / 43 个分支的
//   IMGUI 方法体，手写 Prefix 整段复现无法在本模块可靠自证，一旦有静默逻辑偏差就是页签行为错误
//   （违反「严格等价」红线）；而把**纯函数调用原地换成等价记忆化调用**是栈中性、控制流零改动

//
// ── 本模块做什么（只替换纯函数被调者，不动控制流）───────────────────────────

//      按（语言目录名, 开发模式）为版本键做有界 Ordinal 字典记忆化，版本变即清空。

//      按浮点值精确匹配的有界字典记忆化（Dictionary<float,...> 不做近似、不取哈希当键）。
//      值为 0f 时（含 -0.0f，两者相等而译文可能不同）直接走原方法、不记忆化。

//
// ── 行为等价性 ───────────────────────────────────────────────────────────
//   ① 控制流与指令序列逐条不变，只改 call 的操作数 ⇒ 分支、异常块、标签全部保持；
//   ② 被替换的两种方法的返回值对同一输入恒定（只依赖语言/开发模式与入参），缓存返回同一值；
//   ③ 缓存条目数有上界（512），满即整表清空，不会无界增长；
//   ④ 栈中性：替换方法与被替换方法的返回类型、参数类型逐字相同；
//   ⑤ 语言/开发模式变化即整表清空，不会返回旧语言译文；
//   ⑥ 匹配数为 0 或任何异常 ⇒ 返回原指令列表，原生语义完全不变。
//
// ── 安全阀 / 降级门 ──────────────────────────────────────────────────────
//   Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一锚点不符 ⇒ Block；
//   被调者解析不到 ⇒ Transpiler 原样返回。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9170", "奴隶页签译文与百分比串按语言代际记忆化", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9170
    {
        public static ModuleState State;

        private const int Slot = 671;

        public const string ContractId = "G9170.VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ.slavetab-memo.v1";

        public const string ContractDescription =
            "消除 ITab_Pawn_Visitor.DoSlaveTab(Listing_Standard) 每帧对同一批字符串的重复求值："
            + "该方法单次调用里 Translator.Translate(string) 出现 21 次、GenText.ToStringPercent(float) 9 次，"
            + "两者的返回值都只依赖（当前语言, 开发模式, 入参）。本模块用窄锚点 Transpiler 把这两类 call "
            + "的操作数原地换成同签名的记忆化替身，控制流、控件序列、LINQ 与分配点一律原样透传。"
            + "严格等价依据：替换前后参数与返回类型逐字相同（栈中性）、被替换者均为确定性纯函数、"
            + "语言或开发模式变化即整表清空、零值不记忆化（区分 +0/-0）、不增删随机数、不写存档、"
            + "不跨帧持有对象引用；匹配数为 0 或任何异常即返回原指令列表。任一锚点不符即 Block。";

        private const int MaxEntries = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo percentMethod;
        private static MethodInfo cachedTranslateMethod;
        private static MethodInfo cachedPercentMethod;
        private static bool resolved;

        private static readonly Dictionary<string, TaggedString> translateCache =
            new Dictionary<string, TaggedString>(MaxEntries, StringComparer.Ordinal);
        private static readonly Dictionary<float, string> percentCache = new Dictionary<float, string>(MaxEntries);

        private static string cachedLang;
        private static bool cachedDevMode;
        private static bool langKnown;

        private static long replacedCalls;
        private static long transpilerFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ITab_Pawn_Visitor), "DoSlaveTab", new[] { typeof(Listing_Standard) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) });
                percentMethod = AccessTools.Method(typeof(GenText), "ToStringPercent", new[] { typeof(float) });
                cachedTranslateMethod = typeof(G9170).GetMethod("CachedTranslate",
                    BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                cachedPercentMethod = typeof(G9170).GetMethod("CachedPercent",
                    BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(float) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                translateMethod = null;
                percentMethod = null;
                cachedTranslateMethod = null;
                cachedPercentMethod = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9170 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9170 目标方法缺失：ITab_Pawn_Visitor.DoSlaveTab(Listing_Standard)";
            if (targetMethod.IsStatic)
                return "G9170 形态异常：目标方法应为实例方法（当前 IsStatic=True）";
            if (targetMethod.DeclaringType != typeof(ITab_Pawn_Visitor))
                return "G9170 目标方法声明类型=" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                     + "，要求 RimWorld.ITab_Pawn_Visitor";
            if (targetMethod.ReturnType != typeof(void))
                return "G9170 目标方法返回值=" + targetMethod.ReturnType.Name + "，要求 Void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Listing_Standard))
                return "G9170 目标方法形参异常：要求恰好一个 Verse.Listing_Standard";

            MethodBody body = null;
            try { body = targetMethod.GetMethodBody(); } catch (Exception) { body = null; }
            if (body == null) return "G9170 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9170 目标方法 IL 读取失败";
            if (il.Length != 2239)
                return "G9170 目标方法 codeSize=" + il.Length + "，要求 2239（当前实测基线，方法体已漂移）";

            // 形态订正（实测）：旧假设「Translate/ToStringPercent 是实例方法」→ 当前元数据 mdStatic=True
            //（Verse.Translator 与 Verse.GenText 均为静态工具类型）→ 依据实测把断言改为「必须静态」，不是放宽而是改对。
            if (translateMethod == null || !translateMethod.IsStatic)
                return "G9170 被替换者异常：Verse.Translator.Translate(string) 缺失或非静态";
            if (percentMethod == null || !percentMethod.IsStatic)
                return "G9170 被替换者异常：Verse.GenText.ToStringPercent(float) 缺失或非静态";
            if (CountCallToken(il, translateMethod.MetadataToken) < 1)
                return "G9170 结构漂移：方法体内已找不到 call Translator.Translate(string)";
            if (CountCallToken(il, percentMethod.MetadataToken) < 1)
                return "G9170 结构漂移：方法体内已找不到 call GenText.ToStringPercent(float)";
            if (cachedTranslateMethod == null || !cachedTranslateMethod.IsStatic
                || cachedTranslateMethod.ReturnType != translateMethod.ReturnType)
                return "G9170 替身异常：CachedTranslate(string) 缺失、非静态或返回类型不符";
            if (cachedPercentMethod == null || !cachedPercentMethod.IsStatic
                || cachedPercentMethod.ReturnType != percentMethod.ReturnType)
                return "G9170 替身异常：CachedPercent(float) 缺失、非静态或返回类型不符";

            MethodInfo tp = typeof(G9170).GetMethod("Transpile", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9170 Transpiler 方法缺失";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tp.ReturnType))
                return "G9170 Transpiler 返回值异常：要求 IEnumerable<CodeInstruction>";
            ParameterInfo[] tps = tp.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9170 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";
            return null;
        }

        // 反汇编级粗略计数：只用于「该成本结构是否仍在」的存在性锚点，不用于精确判据。
        private static int CountCallToken(byte[] il, int token)
        {
            int count = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x28) continue;
                if (il[i + 1] != (byte)(token & 0xFF)) continue;
                if (il[i + 2] != (byte)((token >> 8) & 0xFF)) continue;
                if (il[i + 3] != (byte)((token >> 16) & 0xFF)) continue;
                if (il[i + 4] != (byte)((token >> 24) & 0xFF)) continue;
                count++;
            }
            return count;
        }

        private static bool IsSame(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (a.Equals(b)) return true;
            return a.Module == b.Module && a.MetadataToken == b.MetadataToken && a.DeclaringType == b.DeclaringType;
        }

        // 只换 call 的操作数：先 IL.Copy 快照（original，未改副本），改写只作用于另一份
        // IL.Copy 工作副本（list），并先整表比对（dry-run）确认有命中后才落改写；
        // 因此任何失败路径返回的 original 都未被污染（旧实现为浅拷贝，就地改写入参对象，
        // catch 返回的同一批对象已被半改写，见快照纪律注记）。IL.Copy 走拷贝构造，
        // labels/blocks 以新列表原样保留。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = IL.Copy(instructions);
            List<CodeInstruction> list = IL.Copy(original);
            try
            {
                Resolve();
                if (translateMethod == null || percentMethod == null
                    || cachedTranslateMethod == null || cachedPercentMethod == null)
                    return original;

                int match = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ins = list[i];
                    if (ins.opcode != OpCodes.Call && ins.opcode != OpCodes.Callvirt) continue;
                    MethodInfo callee = ins.operand as MethodInfo;
                    if (callee == null) continue;
                    if (IsSame(callee, translateMethod) || IsSame(callee, percentMethod)) match++;
                }
                if (match == 0) return original;

                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ins = list[i];
                    if (ins.opcode != OpCodes.Call && ins.opcode != OpCodes.Callvirt) continue;
                    MethodInfo callee = ins.operand as MethodInfo;
                    if (callee == null) continue;
                    if (IsSame(callee, translateMethod)) ins.operand = cachedTranslateMethod;
                    else if (IsSame(callee, percentMethod)) ins.operand = cachedPercentMethod;
                }
                replacedCalls += match;
                return list;
            }
            catch (Exception)
            {
                transpilerFallbacks++;
                return original;
            }
        }

        private static void EnsureLanguage()
        {
            string lang = Prefs.LangFolderName;
            bool dev = Prefs.DevMode;
            if (langKnown && cachedDevMode == dev && string.Equals(cachedLang, lang)) return;
            cachedLang = lang;
            cachedDevMode = dev;
            langKnown = true;
            translateCache.Clear();
            percentCache.Clear();
        }

        public static TaggedString CachedTranslate(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (key == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
            EnsureLanguage();
            TaggedString found;
            if (translateCache.TryGetValue(key, out found)) { if (meter) ModuleProbe.Hit(Slot); return found; }
            if (meter) ModuleProbe.Miss(Slot);
            TaggedString fresh = Translator.Translate(key);
            if (translateCache.Count >= MaxEntries) translateCache.Clear();
            translateCache[key] = fresh;
            return fresh;
        }

        public static string CachedPercent(float value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // +0.0f 与 -0.0f 相等但译文可能不同（"0%" vs "-0%"）⇒ 零值一律不记忆化。
            if (value == 0f) { if (meter) ModuleProbe.Miss(Slot); return GenText.ToStringPercent(value); }
            EnsureLanguage();
            string found;
            if (percentCache.TryGetValue(value, out found)) { if (meter) ModuleProbe.Hit(Slot); return found; }
            if (meter) ModuleProbe.Miss(Slot);
            string fresh = GenText.ToStringPercent(value);
            if (percentCache.Count >= MaxEntries) percentCache.Clear();
            percentCache[value] = fresh;
            return fresh;
        }

        public static string Report()
        {
            return "G9170 replaced=" + replacedCalls + " transpilerFallbacks=" + transpilerFallbacks
                   + " translateEntries=" + translateCache.Count + " percentEntries=" + percentCache.Count;
        }
    }
}
