// G9262 · RimWorld.CompMetalhorror::CompInspectStringExtra 指纹记忆化（Tier 2 · 预配模块）

// 簇：VC-RH-COMP_ACTIVITY_INSPECT_STRING（ON_DEMAND：选中带金属恐怖植入的 pawn 时，检查面板反复问同一个串）
//
// 一、成本本体（基于 1.7 Assembly-CSharp.dll 的只读实读，不抄历史读数）

//   · implantSource 为空直接返回 null；非空时新建 StringBuilder。
//   · emergedFrom 非空时拼一段「译文 + 短标签」并 AppendLine（插值处理器 1）。
//   · 接着拼 GetSourceDesc 经首字母大写后的文本（空则补空串）。
//   · 仅当开发模式与上帝模式同时开、且该 pawn 有 lord 时，再拼一段含血脉名与同批兄弟数的
//     动态调试段（插值处理器 2），最后 ToString 落串。
//   每次被问全额重付：新建 StringBuilder、两段插值处理器、多次翻译与拼串。
//
// 二、机制（前缀记忆化 + 只读后缀）
//   前缀按「指纹」比对上一次结果。指纹闭合 = 植入来源引用 + 显现者引用与其短标签 +
//   来源描述原文 + 当前语言目录名 + 开发模式/上帝模式开关 + 调试段门控通过时的
//   血脉名与兄弟数差值。全部相等 ⇒ 写 __result 并跳体（结果可为空串对应的 null 情形，
//   单独用 HasResult 区分「未缓存」与「缓存值就是 null」）；否则放行原体，后缀把
//   「本次指纹 + 本次结果」存进 ConditionalWeakTable<CompMetalhorror, Entry>
//   （随实例被 GC 回收，不强持有 pawn / lord，不入存档）。
//
// 三、行为等价性
//   原体输出只由上述指纹分量决定：调试段的两个动态分量（血脉名、兄弟数）只在门控
//   通过时才进入指纹，门控一翻转立即失配；来源描述原文入指纹 ⇒ 来源文案变化立即
//   失效；切语言立即失效。Validate 对目标方法体做「被调者/字段允许清单闭包」断言，
//   宿主一旦引入未登记的依赖就自我禁用而不是给陈旧串。任何异常或不满足的守卫 ⇒

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9262", "金属恐怖植入检查串按指纹记忆化：来源、显现者与调试开关未变时复用上次结果，命中期不再付拼串与翻译开销", 2, HostGen.V17)]
    public static class G9262
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(798），四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 797;

        public const string ContractId = "G9262.Demand.metalhorror-inspect-memo.v1";

        public const string ContractDescription =
            "承载：选中带金属恐怖植入的 pawn 时的附加检查串 RimWorld.CompMetalhorror.CompInspectStringExtra。" +
            "消除成本路径：该方法每次被问都新建 StringBuilder 与两段默认插值字符串处理器，" +
            "重新翻译固定标签、取显现者短标签、调用来源描述并首字母大写、逐段拼接后落一个完整字符串；" +
            "调试模式开启时还要多拼一段含血脉名与同批兄弟数的动态调试段。" +
            "做法：前缀按指纹（植入来源引用 + 显现者引用与短标签 + 来源描述原文 + 语言目录名 + " +
            "开发模式与上帝模式开关 + 调试段门控通过时的血脉名与兄弟数差值）比对上次结果，相等即直接写回并跳过原体；" +
            "不等则放行原体，后缀把新指纹与新结果存进按实例弱引用的表（随组件被回收，不入存档）。" +
            "行为严格等价依据：原体输出只由这些指纹分量决定，且 Validate 对目标方法体做「被调者/字段允许清单闭包」断言，" +
            "宿主一旦引入未登记的依赖就自我禁用而不是给陈旧串；换来源、改显现者或其标签、来源文案变化、切语言、" +
            "翻转任一调试开关、血脉名变化、同批兄弟数变化都会让指纹失配。" +
            "安全阀：任何异常、解析失败或不满足的守卫一律回落原生执行；补丁只在模块启用且处于运行态时生效。";

        // ── 反射解析 ──────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static bool resolved;

        // ── 运行读数（Report 用真实计数）─────────────────────────────────────
        private static long hits;
        private static long misses;
        private static long faults;

        // ── 指纹缓存：键随实例一起被 GC 回收 ──────────────────────────────────
        private sealed class Entry
        {
            public ImplantSource SrcRef;
            public Pawn EmergedRef;
            public string EmergedLabel;
            public string SourceDescRaw;
            public string LangId;
            public bool Dev;
            public bool GodMode;
            public bool DevPass;
            public string BiosigName;
            public int SiblingDelta;
            public string Result;
            public bool HasResult;
        }

        private static ConditionalWeakTable<CompMetalhorror, Entry> Cache =
            new ConditionalWeakTable<CompMetalhorror, Entry>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompMetalhorror), "CompInspectStringExtra", Type.EmptyTypes, null);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9262", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // ── 补丁：前缀比对，后缀落账 ─────────────────────────────────────────
        [HarmonyPatch(typeof(CompMetalhorror), "CompInspectStringExtra")]
        [HarmonyPrefix]
        private static bool Prefix(CompMetalhorror __instance, ref string __result, ref Entry __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) return true;
                Resolve();
                if (targetMethod == null) return true;

                ImplantSource srcRef = __instance.implantSource;
                if (srcRef == null)
                {
                    // 原体此刻直接返回 null，不读任何其他状态；缓存同样只认来源引用为空。
                    Entry nullCached;
                    if (Cache.TryGetValue(__instance, out nullCached) && nullCached != null
                        && nullCached.HasResult && nullCached.SrcRef == null)
                    {
                        __result = nullCached.Result;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                    __state = new Entry();
                    __state.SrcRef = null;
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                Pawn emergedRef = __instance.emergedFrom;
                string emergedLabel = emergedRef == null ? null : emergedRef.LabelShort;
                string sourceDescRaw = srcRef.GetSourceDesc();

                bool dev = Prefs.DevMode;
                bool godMode = dev && DebugSettings.godMode;

                bool devPass = false;
                string biosigName = null;
                int siblingDelta = 0;
                if (dev && godMode)
                {
                    // 与原体同样的三重门控：此处求值结果只进指纹，不改变原体的任何输出路径。
                    Verse.AI.Group.Lord lord = Verse.AI.Group.LordUtility.GetLord(__instance.Pawn);
                    if (lord != null)
                    {
                        devPass = true;
                        biosigName = __instance.BiosignatureName;
                        siblingDelta = lord.ownedPawns.Count - 1;
                    }
                }

                LoadedLanguage language = LanguageDatabase.activeLanguage;
                string langId = language == null ? null : language.folderName;

                Entry cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null
                    && cached.HasResult
                    && Matches(cached, srcRef, emergedRef, emergedLabel, sourceDescRaw, langId, dev, godMode, devPass, biosigName, siblingDelta))
                {
                    __result = cached.Result;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                Entry fresh = new Entry();
                fresh.SrcRef = srcRef;
                fresh.EmergedRef = emergedRef;
                fresh.EmergedLabel = emergedLabel;
                fresh.SourceDescRaw = sourceDescRaw;
                fresh.LangId = langId;
                fresh.Dev = dev;
                fresh.GodMode = godMode;
                fresh.DevPass = devPass;
                fresh.BiosigName = biosigName;
                fresh.SiblingDelta = siblingDelta;
                __state = fresh;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9262", e);
                faults++;
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        [HarmonyPatch(typeof(CompMetalhorror), "CompInspectStringExtra")]
        [HarmonyPostfix]
        private static void Postfix(CompMetalhorror __instance, string __result, Entry __state)
        {
            if (__state == null || __instance == null) return;
            try
            {
                // 结果允许为 null（来源为空的情形）：HasResult 才是「已缓存」的判据。
                __state.Result = __result;
                __state.HasResult = true;
                Cache.Remove(__instance);
                Cache.Add(__instance, __state);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9262", e);
                faults++;
            }
        }

        private static bool Matches(Entry e, ImplantSource srcRef, Pawn emergedRef, string emergedLabel,
            string sourceDescRaw, string langId, bool dev, bool godMode, bool devPass, string biosigName, int siblingDelta)
        {
            if (!object.ReferenceEquals(e.SrcRef, srcRef)) return false;
            if (srcRef == null) return true;
            if (!object.ReferenceEquals(e.EmergedRef, emergedRef)) return false;
            if (!string.Equals(e.EmergedLabel, emergedLabel, StringComparison.Ordinal)) return false;
            if (!string.Equals(e.SourceDescRaw, sourceDescRaw, StringComparison.Ordinal)) return false;
            if (!string.Equals(e.LangId, langId, StringComparison.Ordinal)) return false;
            if (e.Dev != dev || e.GodMode != godMode || e.DevPass != devPass) return false;
            if (devPass)
            {
                if (!string.Equals(e.BiosigName, biosigName, StringComparison.Ordinal)) return false;
                if (e.SiblingDelta != siblingDelta) return false;
            }
            return true;
        }

        // ── Validate：宿主代际、靶与反射成员极性、前缀签名、IL 结构闭包 ──────
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9262 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9262 目标方法 RimWorld.CompMetalhorror.CompInspectStringExtra 解析不到";
            if (targetMethod.IsStatic || targetMethod.ReturnType != typeof(string) || targetMethod.DeclaringType != typeof(CompMetalhorror))
                return "G9262 目标方法形态异常：须为 CompMetalhorror 上的实例方法且返回 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9262 目标方法形态异常：须为无参方法";

            MethodInfo pre = typeof(G9262).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9262 Prefix 方法签名异常";
            ParameterInfo[] preParams = pre.GetParameters();
            if (preParams.Length != 3
                || preParams[0].ParameterType != typeof(CompMetalhorror)
                || preParams[1].ParameterType != typeof(string).MakeByRefType()
                || preParams[2].ParameterType != typeof(Entry).MakeByRefType())
                return "G9262 Prefix 形参异常：须为 (CompMetalhorror, ref string, ref Entry)";
            MethodInfo post = typeof(G9262).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null)
                return "G9262 Postfix 方法签名异常";

            // 安装形态：两个补丁方法都必须自带目标特性，否则框架会抛 Patching exception in method null
            if (pre.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || pre.GetCustomAttributes(typeof(HarmonyPrefix), true).Length == 0)
                return "G9262 安装形态异常：Prefix 缺 [HarmonyPatch] 目标或 [HarmonyPrefix]";
            if (post.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || post.GetCustomAttributes(typeof(HarmonyPostfix), true).Length == 0)
                return "G9262 安装形态异常：Postfix 缺 [HarmonyPatch] 目标或 [HarmonyPostfix]";

            // 反射成员极性：指纹侧读的实例成员必须为实例、静态成员必须为静态
            FieldInfo fSrc = AccessTools.Field(typeof(CompMetalhorror), "implantSource");
            FieldInfo fEmerged = AccessTools.Field(typeof(CompMetalhorror), "emergedFrom");
            if (fSrc == null || fSrc.IsStatic || fSrc.FieldType != typeof(ImplantSource))
                return "G9262 CompMetalhorror.implantSource 字段缺失或极性异常";
            if (fEmerged == null || fEmerged.IsStatic || fEmerged.FieldType != typeof(Pawn))
                return "G9262 CompMetalhorror.emergedFrom 字段缺失或极性异常";
            MethodInfo mPawn = AccessTools.Method(typeof(CompMetalhorror), "get_Pawn", Type.EmptyTypes, null);
            if (mPawn == null || mPawn.IsStatic || mPawn.ReturnType != typeof(Pawn))
                return "G9262 CompMetalhorror.get_Pawn 缺失、静态化或返回类型已变";
            MethodInfo mBiosig = AccessTools.Method(typeof(CompMetalhorror), "get_BiosignatureName", Type.EmptyTypes, null);
            if (mBiosig == null || mBiosig.IsStatic || mBiosig.ReturnType != typeof(string))
                return "G9262 CompMetalhorror.get_BiosignatureName 缺失、静态化或返回类型已变";
            MethodInfo mLabel = AccessTools.Method(typeof(Entity), "get_LabelShort", Type.EmptyTypes, null);
            if (mLabel == null || mLabel.IsStatic || mLabel.ReturnType != typeof(string))
                return "G9262 Entity.get_LabelShort 缺失、静态化或返回类型已变";
            MethodInfo mDesc = AccessTools.Method(typeof(ImplantSource), "GetSourceDesc", Type.EmptyTypes, null);
            if (mDesc == null || mDesc.IsStatic || mDesc.ReturnType != typeof(string))
                return "G9262 ImplantSource.GetSourceDesc 缺失、静态化或返回类型已变";
            MethodInfo mLord = AccessTools.Method(typeof(Verse.AI.Group.LordUtility), "GetLord", new Type[] { typeof(Pawn) }, null);
            if (mLord == null || !mLord.IsStatic || mLord.ReturnType != typeof(Verse.AI.Group.Lord))
                return "G9262 LordUtility.GetLord(Pawn) 缺失、实例化或返回类型已变";
            FieldInfo fGod = AccessTools.Field(typeof(DebugSettings), "godMode");
            if (fGod == null || !fGod.IsStatic || fGod.FieldType != typeof(bool))
                return "G9262 DebugSettings.godMode 字段缺失或极性异常";
            MethodInfo mDev = AccessTools.Method(typeof(Prefs), "get_DevMode", Type.EmptyTypes, null);
            if (mDev == null || !mDev.IsStatic || mDev.ReturnType != typeof(bool))
                return "G9262 Prefs.get_DevMode 缺失、实例化或返回类型已变";
            FieldInfo fOwned = AccessTools.Field(typeof(Verse.AI.Group.Lord), "ownedPawns");
            if (fOwned == null || fOwned.IsStatic || fOwned.FieldType != typeof(List<Pawn>))
                return "G9262 Lord.ownedPawns 字段缺失或极性异常";
            FieldInfo fLang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (fLang == null || !fLang.IsStatic || fLang.FieldType != typeof(LoadedLanguage))
                return "G9262 LanguageDatabase.activeLanguage 字段缺失或极性异常";
            FieldInfo fFolder = AccessTools.Field(typeof(LoadedLanguage), "folderName");
            if (fFolder == null || fFolder.IsStatic || fFolder.FieldType != typeof(string))
                return "G9262 LoadedLanguage.folderName 字段缺失或极性异常";
            MethodInfo mCap = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) }, null);
            if (mCap == null || !mCap.IsStatic || mCap.ReturnType != typeof(string))
                return "G9262 GenText.CapitalizeFirst(string) 缺失、实例化或返回类型已变";
            MethodInfo mTranslate = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) }, null);
            if (mTranslate == null || !mTranslate.IsStatic || mTranslate.ReturnType != typeof(TaggedString))
                return "G9262 Translator.Translate(string) 缺失、实例化或返回类型已变";

            return ValidateIl();
        }

        
        private sealed class IlStats
        {
            public int SbCtor;
            public int HandlerCtor;
            public int HandlerFormatted;
            public int HandlerLiteral;
            public int HandlerToString;
            public int Translate;
            public int Capitalize;
            public int SourceDesc;
            public int LabelShort;
            public int DevModeGet;
            public int PawnGet;
            public int BiosigGet;
            public int GetLord;
            public int ListCount;
            public int SbAppendLine;
            public int SbAppend;
            public int ObjToString;
        }

        private static string ValidateIl()
        {
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9262 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9262 目标方法 IL 为空";

            Module module = targetMethod.Module;
            IlStats st = new IlStats();
            int srcField = 0;
            int emergedField = 0;
            int godField = 0;
            int ownedField = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode oc;
                if (!ReadOpcode(il, ref pos, out oc))
                    return "G9262 IL 解码失败：未知操作码 @" + start;
                int operandPos = pos;
                int size = OperandSize(oc, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9262 IL 解码失败：操作数越界 @" + start;
                if (oc == OpCodes.Call || oc == OpCodes.Callvirt || oc == OpCodes.Newobj)
                {
                    MethodBase callee;
                    try { callee = module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { return "G9262 IL 方法标记解析失败 @" + start + "：" + e.GetType().Name; }
                    string why = ClassifyCallee(callee, st);
                    if (why != null) return why;
                }
                else if (oc == OpCodes.Ldftn || oc == OpCodes.Ldvirtftn)
                {
                    return "G9262 IL 出现未登记的委托锚点 @" + start + "（指纹模型未覆盖委托回调，先登记再启用）";
                }
                else if (oc == OpCodes.Ldfld || oc == OpCodes.Ldflda || oc == OpCodes.Ldsfld
                      || oc == OpCodes.Ldsflda || oc == OpCodes.Stfld || oc == OpCodes.Stsfld)
                {
                    FieldInfo field;
                    try { field = module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { return "G9262 IL 字段标记解析失败 @" + start + "：" + e.GetType().Name; }
                    string why = ClassifyField(field, ref srcField, ref emergedField, ref godField, ref ownedField);
                    if (why != null) return why;
                }
                pos = operandPos + size;
            }
            if (pos != il.Length) return "G9262 IL 走步未对齐（解码器自校准失败）";

            // 正对照：计数全部由当前方法体本身推导，只判「结构仍等价」，不抄历史常量表。
            if (st.SbCtor != 1) return "G9262 正对照失败：StringBuilder 构造数=" + st.SbCtor + "（要求恰好 1）";
            if (st.HandlerCtor < 1) return "G9262 正对照失败：插值处理器构造数=" + st.HandlerCtor;
            if (st.HandlerFormatted < 1) return "G9262 正对照失败：插值格式化调用数=" + st.HandlerFormatted;
            if (st.HandlerLiteral < 1) return "G9262 正对照失败：插值字面量调用数=" + st.HandlerLiteral;
            if (st.HandlerToString < 1) return "G9262 正对照失败：插值落串调用数=" + st.HandlerToString;
            if (st.Translate != 1) return "G9262 正对照失败：翻译调用数=" + st.Translate + "（要求恰好 1）";
            if (st.Capitalize != 1) return "G9262 正对照失败：首字母大写调用数=" + st.Capitalize + "（要求恰好 1）";
            if (st.SourceDesc != 1) return "G9262 正对照失败：来源描述调用数=" + st.SourceDesc + "（要求恰好 1）";
            if (st.LabelShort != 1) return "G9262 正对照失败：显现者短标签读取数=" + st.LabelShort + "（要求恰好 1）";
            if (st.DevModeGet != 1) return "G9262 正对照失败：开发模式读取数=" + st.DevModeGet + "（要求恰好 1）";
            if (st.PawnGet < 1) return "G9262 正对照失败：pawn 读取数=" + st.PawnGet;
            if (st.BiosigGet != 1) return "G9262 正对照失败：血脉名读取数=" + st.BiosigGet + "（要求恰好 1）";
            if (st.GetLord < 1) return "G9262 正对照失败：lord 读取数=" + st.GetLord;
            if (st.ListCount != 1) return "G9262 正对照失败：计数读取数=" + st.ListCount + "（要求恰好 1）";
            if (st.SbAppendLine != 1) return "G9262 正对照失败：换行拼接调用数=" + st.SbAppendLine + "（要求恰好 1）";
            if (st.SbAppend < 1) return "G9262 正对照失败：拼接调用数=" + st.SbAppend;
            if (st.ObjToString != 1) return "G9262 正对照失败：结果串生成调用数=" + st.ObjToString + "（要求恰好 1）";
            if (srcField < 1) return "G9262 正对照失败：implantSource 读取数=" + srcField;
            if (emergedField < 1) return "G9262 正对照失败：emergedFrom 读取数=" + emergedField;
            if (godField != 1) return "G9262 正对照失败：godMode 读取数=" + godField + "（要求恰好 1）";
            if (ownedField != 1) return "G9262 正对照失败：ownedPawns 读取数=" + ownedField + "（要求恰好 1）";
            return null;
        }

        private static string ClassifyCallee(MethodBase m, IlStats st)
        {
            if (m == null) return "G9262 目标方法里出现无法解析的被调者";
            Type dt = m.DeclaringType;
            string name = m.Name;
            if (dt == typeof(StringBuilder))
            {
                if (name == ".ctor") { st.SbCtor++; return null; }
                if (name == "AppendLine") { st.SbAppendLine++; return null; }
                if (name == "Append") { st.SbAppend++; return null; }
                return "G9262 未登记的 StringBuilder 被调者：" + name;
            }
            if (dt != null && dt.Name == "DefaultInterpolatedStringHandler")
            {
                if (name == ".ctor") { st.HandlerCtor++; return null; }
                if (name == "AppendFormatted") { st.HandlerFormatted++; return null; }
                if (name == "AppendLiteral") { st.HandlerLiteral++; return null; }
                if (name == "ToStringAndClear") { st.HandlerToString++; return null; }
                return "G9262 未登记的插值处理器被调者：" + name;
            }
            if (dt == typeof(object) && name == "ToString") { st.ObjToString++; return null; }
            if (dt == typeof(Translator) && name == "Translate")
            {
                MethodInfo mi = m as MethodInfo;
                ParameterInfo[] ps = m.GetParameters();
                if (mi != null && mi.ReturnType == typeof(TaggedString)
                    && ps.Length == 1 && ps[0].ParameterType == typeof(string))
                {
                    st.Translate++;
                    return null;
                }
                return "G9262 未登记的翻译重载：" + m;
            }
            if (dt == typeof(GenText) && name == "CapitalizeFirst") { st.Capitalize++; return null; }
            if (dt == typeof(ImplantSource) && name == "GetSourceDesc") { st.SourceDesc++; return null; }
            if (dt == typeof(Entity) && name == "get_LabelShort") { st.LabelShort++; return null; }
            if (dt == typeof(Prefs) && name == "get_DevMode") { st.DevModeGet++; return null; }
            if (dt == typeof(CompMetalhorror) && name == "get_Pawn") { st.PawnGet++; return null; }
            if (dt == typeof(CompMetalhorror) && name == "get_BiosignatureName") { st.BiosigGet++; return null; }
            if (dt == typeof(Verse.AI.Group.LordUtility) && name == "GetLord")
            {
                MethodInfo mi = m as MethodInfo;
                ParameterInfo[] ps = m.GetParameters();
                if (mi != null && mi.ReturnType == typeof(Verse.AI.Group.Lord)
                    && ps.Length == 1 && ps[0].ParameterType == typeof(Pawn))
                {
                    st.GetLord++;
                    return null;
                }
                return "G9262 未登记的 GetLord 重载：" + m;
            }
            if (dt == typeof(List<Pawn>) && name == "get_Count") { st.ListCount++; return null; }
            return "G9262 目标方法出现未登记的被调者：" + (dt == null ? "?" : dt.FullName) + "." + name
                + "（输出可能依赖未指纹化的输入，先登记再启用）";
        }

        private static string ClassifyField(FieldInfo f, ref int srcField, ref int emergedField, ref int godField, ref int ownedField)
        {
            if (f == null) return "G9262 目标方法里出现无法解析的字段";
            Type dt = f.DeclaringType;
            if (dt == typeof(CompMetalhorror))
            {
                if (f.Name == "implantSource" && !f.IsStatic && f.FieldType == typeof(ImplantSource)) { srcField++; return null; }
                if (f.Name == "emergedFrom" && !f.IsStatic && f.FieldType == typeof(Pawn)) { emergedField++; return null; }
            }
            if (dt == typeof(DebugSettings))
            {
                if (f.Name == "godMode" && f.IsStatic && f.FieldType == typeof(bool)) { godField++; return null; }
            }
            if (dt == typeof(Verse.AI.Group.Lord))
            {
                if (f.Name == "ownedPawns" && !f.IsStatic && f.FieldType == typeof(List<Pawn>)) { ownedField++; return null; }
            }
            return "G9262 目标方法出现未登记的字段：" + (dt == null ? "?" : dt.FullName) + "." + f.Name;
        }

        
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> table = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                table[(short)oc.Value] = oc;
            }
            return table;
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode oc)
        {
            oc = default(OpCode);
            if (pos >= il.Length) return false;
            byte b = il[pos];
            if (b == 0xFE)
            {
                if (pos + 1 >= il.Length) return false;
                if (!OpByValue.TryGetValue((short)(0xFE00 | il[pos + 1]), out oc)) return false;
                pos += 2;
                return true;
            }
            if (!OpByValue.TryGetValue((short)b, out oc)) return false;
            pos += 1;
            return true;
        }

        private static int OperandSize(OpCode oc, byte[] il, int pos)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || n > (il.Length - pos - 4) / 4) return -1;
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        // ── 报告与清理 ───────────────────────────────────────────────────────
        public static string Report()
        {
            return "G9262 hits=" + hits + " misses=" + misses + " faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            faults = 0;
            Cache = new ConditionalWeakTable<CompMetalhorror, Entry>();
        }
    }
}
