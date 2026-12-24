// G9250 · RimWorld.Building_Storage::GetInspectString 指纹记忆化（Tier 1 · 预配模块）

// 簇：VC-RH-BUILDING_ZONE_INSPECT_STRING（ON_DEMAND：选中的仓储建筑，检查面板每帧反复问同一个串）
//
// 一、成本本体（1.7 Assembly-CSharp.dll 只读实读，不抄历史读数）


//     原体在同一方法里连取两次（一次喂 Any、一次喂 Select），再叠上 Select / Distinct 两层迭代器，
//     最后 ToCommaList 再物化一遍。
//   · 存储组一段：两处默认插值字符串处理器 + 翻译 + 首字母大写 + 两次 StringBuilder 拼接。
//   · 结尾 StringBuilder::ToString 再落一个完整字符串。
//
// 二、机制（前缀记忆化 + 只读后缀）
//   前缀按「指纹」比对上一次结果。指纹闭合 = base 检查串（ThingWithComps.GetInspectString 的结果，
//   防 base 源变化漏刷）+ Spawned + 存储组名 + 成员数 + 当前语言目录名 + 去重后的存储物短标签序列。
//   全部相等 ⇒ 写 __result 并跳体；否则放行原体，后缀把「本次指纹 + 本次结果」存进
//   ConditionalWeakTable<Building_Storage, Entry>（随实例被 GC 回收，无泄漏、不需要手工清理）。
//   指纹侧用定长循环 + HashSet 替代 Any / Select / Distinct / ToCommaList：先按引用去重（廉价谓词优先）
//   再算短标签，标签按首次出现序入表（与原版 Distinct 的顺序语义一致）。
//
// 三、行为等价性
//   原体输出只由上述指纹分量决定；Validate 把这一点做成可执行断言：目标方法体里出现任何
//   「未登记的被调者或字段」即自 Block，而不是静默给出陈旧串。语言目录名入指纹 ⇒ 切语言立即失效；
//   base 检查串入指纹 ⇒ 组件文本变化立即失效。任何异常或不满足的守卫 ⇒ return true 交还原生执行。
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
    [LeanModule("G9250", "仓储检查串按指纹记忆化：存储物、显示文本与语言未变时复用上次结果，命中期不再付查询枚举与拼串开销", 1, HostGen.V17)]
    public static class G9250
    {
        public static ModuleState State;
        private const int Slot = 608;

        public const string ContractId = "G9250.Demand.building-storage-inspect-memo.v1";

        public const string ContractDescription =
            "承载：仓储建筑（货架/储藏区）被选中时的检查串 RimWorld.Building_Storage.GetInspectString。" +
            "消除成本路径：该方法每次被问都重新取两遍存储物集合（SlotGroup.get_HeldThings 是迭代器，每次调用都新建状态机），" +
            "再叠 Any / Select / Distinct / ToCommaList 四层查询枚举与两段插值拼串，最后落一个完整字符串。" +
            "做法：前缀按指纹（base 检查串 + 是否已生成 + 存储组名 + 成员数 + 语言目录名 + 去重后的存储物短标签序列）" +
            "比对上次结果，相等即直接写回并跳过原体；不等则放行原体，后缀把新指纹与新结果存进按实例弱引用的表（随建筑被回收）。" +
            "行为严格等价依据：原体输出只由这些指纹分量决定，且 Validate 对目标方法体做「被调者/字段允许清单闭包」断言，" +
            "宿主一旦引入未登记的依赖就自我禁用而不是给陈旧串；切语言、改存储组名、增删或改标签、组件文本变化都会让指纹失配。" +
            "安全阀：任何异常、解析失败或不满足的守卫一律回落原生执行；补丁只在模块启用且处于运行态时生效。";

        // ── 反射解析 ──────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static MethodInfo baseInspectMethod;
        private static Func<ThingWithComps, string> baseInspect;
        private static bool resolved;

        // ── 运行读数（Report 用真实计数）─────────────────────────────────────
        private static long hits;
        private static long misses;
        private static long faults;
        private static long bypasses;

        // ── 指纹缓存：键随实例一起被 GC 回收 ──────────────────────────────────
        private sealed class Entry
        {
            public string BaseText;
            public bool Spawned;
            public string GroupLabel;
            public int MemberCount;
            public string LangId;
            public string[] Labels;
            public string Result;
        }

        private static readonly ConditionalWeakTable<Building_Storage, Entry> Cache =
            new ConditionalWeakTable<Building_Storage, Entry>();

        // 每次调用复用，避免热路径自己制造垃圾（按线程隔离，不跨线程共享）
        [ThreadStatic] private static List<string> scratchLabels;
        [ThreadStatic] private static HashSet<Thing> scratchThings;
        [ThreadStatic] private static HashSet<string> scratchLabelSet;
        // base 调用若被宿主分派回本方法，立刻永久旁路，绝不递归、绝不缓存
        [ThreadStatic] private static bool inBaseCall;
        [ThreadStatic] private static bool baseCallReentered;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Building_Storage), "GetInspectString", Type.EmptyTypes, null);
                baseInspectMethod = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", Type.EmptyTypes, null);
                if (baseInspectMethod != null && !baseInspectMethod.IsStatic && baseInspectMethod.ReturnType == typeof(string))
                {
                    // 开放实例委托：对 ThingWithComps 的原始实现做非虚调用，等同原体里的 base.GetInspectString()
                    baseInspect = (Func<ThingWithComps, string>)Delegate.CreateDelegate(
                        typeof(Func<ThingWithComps, string>), baseInspectMethod);
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9250", e);
                targetMethod = null;
                baseInspectMethod = null;
                baseInspect = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // ── 补丁：前缀比对，后缀记录 ─────────────────────────────────────────
        [HarmonyPatch(typeof(Building_Storage), "GetInspectString")]
        [HarmonyPrefix]
        private static bool Prefix(Building_Storage __instance, ref string __result, ref Entry __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (baseCallReentered) { if (meter) ModuleProbe.Miss(Slot); bypasses++; return true; }
            if (inBaseCall) { if (meter) ModuleProbe.Miss(Slot); baseCallReentered = true; bypasses++; return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Resolve();
                if (baseInspect == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                string baseText;
                inBaseCall = true;
                try { baseText = baseInspect(__instance); }
                finally { inBaseCall = false; }
                if (baseCallReentered) { if (meter) ModuleProbe.Miss(Slot); return true; }

                bool spawned = __instance.Spawned;
                StorageGroup group = __instance.storageGroup;
                string groupLabel = group == null ? null : group.RenamableLabel;
                int memberCount = group == null ? 0 : group.MemberCount;
                LoadedLanguage language = LanguageDatabase.activeLanguage;
                string langId = language == null ? null : language.folderName;

                List<string> labels = null;
                if (spawned)
                {
                    SlotGroup slots = __instance.slotGroup;
                    if (slots == null) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 原体会空引用，交还原版保持逐位一致
                    IEnumerable<Thing> held = slots.HeldThings;
                    if (held == null) { if (meter) ModuleProbe.Miss(Slot); return true; }       // 同上
                    labels = CollectLabels(held);
                }

                Entry cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null && cached.Result != null
                    && Matches(cached, baseText, spawned, groupLabel, memberCount, langId, labels))
                {
                    __result = cached.Result;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                Entry fresh = new Entry();
                fresh.BaseText = baseText;
                fresh.Spawned = spawned;
                fresh.GroupLabel = groupLabel;
                fresh.MemberCount = memberCount;
                fresh.LangId = langId;
                fresh.Labels = labels == null ? null : labels.ToArray();
                __state = fresh;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9250", e);
                faults++;
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        [HarmonyPatch(typeof(Building_Storage), "GetInspectString")]
        [HarmonyPostfix]
        private static void Postfix(Building_Storage __instance, string __result, Entry __state)
        {
            if (__state == null || __instance == null || __result == null) return;
            try
            {
                __state.Result = __result;
                Cache.Remove(__instance);
                Cache.Add(__instance, __state);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9250", e);
                faults++;
            }
        }

        // ── 指纹侧：定长循环 + HashSet，替代 Any / Select / Distinct / ToCommaList ──
        // 先按引用去重（廉价谓词优先），只对未重复的物算短标签；标签按首次出现序入表，
        // 与原版 Distinct 的顺序语义一致，不重排、不部分覆盖。
        private static List<string> CollectLabels(IEnumerable<Thing> held)
        {
            List<string> list = scratchLabels;
            if (list == null) { list = new List<string>(); scratchLabels = list; }
            list.Clear();
            HashSet<Thing> seenThings = scratchThings;
            if (seenThings == null) { seenThings = new HashSet<Thing>(); scratchThings = seenThings; }
            seenThings.Clear();
            HashSet<string> seenLabels = scratchLabelSet;
            if (seenLabels == null) { seenLabels = new HashSet<string>(StringComparer.Ordinal); scratchLabelSet = seenLabels; }
            seenLabels.Clear();
            foreach (Thing t in held)
            {
                if (!seenThings.Add(t)) continue;
                string label = t.LabelShortCap;
                if (seenLabels.Add(label)) list.Add(label);
            }
            return list;
        }

        private static bool Matches(Entry e, string baseText, bool spawned, string groupLabel, int memberCount, string langId, List<string> labels)
        {
            if (!string.Equals(e.BaseText, baseText, StringComparison.Ordinal)) return false;
            if (e.Spawned != spawned) return false;
            if (!string.Equals(e.GroupLabel, groupLabel, StringComparison.Ordinal)) return false;
            if (e.MemberCount != memberCount) return false;
            if (!string.Equals(e.LangId, langId, StringComparison.Ordinal)) return false;
            string[] want = e.Labels;
            int have = labels == null ? 0 : labels.Count;
            int expect = want == null ? 0 : want.Length;
            if (have != expect) return false;
            for (int i = 0; i < have; i++)
            {
                if (!string.Equals(want[i], labels[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        // ── Validate：宿主代际、目标方法与反射成员极性、前缀签名、IL 结构闭包 ──────
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9250 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9250 目标方法 RimWorld.Building_Storage.GetInspectString 解析不到";
            if (targetMethod.IsStatic || targetMethod.ReturnType != typeof(string) || targetMethod.DeclaringType != typeof(Building_Storage))
                return "G9250 目标方法形态异常：须为 Building_Storage 上的实例方法且返回 string";
            if (baseInspectMethod == null || baseInspectMethod.IsStatic || baseInspectMethod.DeclaringType != typeof(ThingWithComps))
                return "G9250 base 调用锚点异常：ThingWithComps.GetInspectString 解析不到或极性不符";
            if (baseInspect == null)
                return "G9250 base 调用委托创建失败";

            MethodInfo pre = typeof(G9250).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9250 Prefix 方法签名异常";
            ParameterInfo[] preParams = pre.GetParameters();
            if (preParams.Length != 3
                || preParams[0].ParameterType != typeof(Building_Storage)
                || preParams[1].ParameterType != typeof(string).MakeByRefType()
                || preParams[2].ParameterType != typeof(Entry).MakeByRefType())
                return "G9250 Prefix 形参异常：须为 (Building_Storage, ref string, ref Entry)";
            MethodInfo post = typeof(G9250).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null)
                return "G9250 Postfix 方法签名异常";

            // 安装形态：两个补丁方法都必须自带目标特性，否则框架会抛 Patching exception in method null
            if (pre.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || pre.GetCustomAttributes(typeof(HarmonyPrefix), true).Length == 0)
                return "G9250 安装形态异常：Prefix 缺 [HarmonyPatch] 目标或 [HarmonyPrefix]";
            if (post.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || post.GetCustomAttributes(typeof(HarmonyPostfix), true).Length == 0)
                return "G9250 安装形态异常：Postfix 缺 [HarmonyPatch] 目标或 [HarmonyPostfix]";

            // 反射成员极性：本模块读的都是实例成员，语言库字段必须是静态
            FieldInfo fGroup = AccessTools.Field(typeof(Building_Storage), "storageGroup");
            FieldInfo fSlot = AccessTools.Field(typeof(Building_Storage), "slotGroup");
            if (fGroup == null || fGroup.IsStatic || fGroup.FieldType != typeof(StorageGroup))
                return "G9250 Building_Storage.storageGroup 字段缺失或极性异常";
            if (fSlot == null || fSlot.IsStatic || fSlot.FieldType != typeof(SlotGroup))
                return "G9250 Building_Storage.slotGroup 字段缺失或极性异常";
            MethodInfo mHeld = AccessTools.Method(typeof(SlotGroup), "get_HeldThings", Type.EmptyTypes, null);
            if (mHeld == null || mHeld.IsStatic || mHeld.ReturnType != typeof(IEnumerable<Thing>))
                return "G9250 SlotGroup.get_HeldThings 缺失、静态化或返回类型已变";
            FieldInfo fLang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (fLang == null || !fLang.IsStatic || fLang.FieldType != typeof(LoadedLanguage))
                return "G9250 LanguageDatabase.activeLanguage 字段缺失或极性异常";
            FieldInfo fFolder = AccessTools.Field(typeof(LoadedLanguage), "folderName");
            if (fFolder == null || fFolder.IsStatic || fFolder.FieldType != typeof(string))
                return "G9250 LoadedLanguage.folderName 字段缺失或极性异常";

            return ValidateIl();
        }

        
        private sealed class IlStats
        {
            public int Calls;
            public int Linq;
            public int HeldThings;
            public int BaseInspect;
            public int ToComma;
            public int SbToString;
            public int Spawned;
            public int AppendLine;
            public int Translate;
            public int GroupLabel;
            public int MemberCount;
            public int DelegateCtors;
            public int TaggedStringConv;
        }

        private static string ValidateIl()
        {
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9250 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9250 目标方法 IL 为空";

            Module module = targetMethod.Module;
            IlStats st = new IlStats();
            List<MethodBase> lambdas = new List<MethodBase>();
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode oc;
                if (!ReadOpcode(il, ref pos, out oc))
                    return "G9250 IL 解码失败：未知操作码 @" + start;
                int operandPos = pos;
                int size = OperandSize(oc, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9250 IL 解码失败：操作数越界 @" + start;
                if (oc == OpCodes.Call || oc == OpCodes.Callvirt || oc == OpCodes.Newobj)
                {
                    MethodBase callee;
                    try { callee = module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { return "G9250 IL 方法标记解析失败 @" + start + "：" + e.GetType().Name; }
                    string why = ClassifyCallee(callee, st);
                    if (why != null) return why;
                    st.Calls++;
                }
                else if (oc == OpCodes.Ldftn || oc == OpCodes.Ldvirtftn)
                {
                    MethodBase lam;
                    try { lam = module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { return "G9250 IL 委托标记解析失败 @" + start + "：" + e.GetType().Name; }
                    if (lam == null) return "G9250 IL 委托标记无法解析 @" + start;
                    lambdas.Add(lam);
                }
                else if (oc == OpCodes.Ldfld || oc == OpCodes.Ldflda || oc == OpCodes.Ldsfld
                      || oc == OpCodes.Ldsflda || oc == OpCodes.Stfld || oc == OpCodes.Stsfld)
                {
                    FieldInfo field;
                    try { field = module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { return "G9250 IL 字段标记解析失败 @" + start + "：" + e.GetType().Name; }
                    string why = ClassifyField(field);
                    if (why != null) return why;
                }
                pos = operandPos + size;
            }
            if (pos != il.Length) return "G9250 IL 走步未对齐（解码器自校准失败）";

            if (st.BaseInspect != 1) return "G9250 正对照失败：base 检查串调用数=" + st.BaseInspect + "（要求恰好 1）";
            if (st.HeldThings < 1) return "G9250 正对照失败：存储物集合读取数=" + st.HeldThings;
            if (st.Linq < 1) return "G9250 正对照失败：查询枚举调用数=" + st.Linq;
            if (st.ToComma < 1) return "G9250 正对照失败：逗号列表调用数=" + st.ToComma;
            if (st.SbToString != 1) return "G9250 正对照失败：结果串写出调用数=" + st.SbToString;
            if (st.Spawned != 1) return "G9250 正对照失败：Spawned 读取数=" + st.Spawned;
            if (st.AppendLine < 1) return "G9250 正对照失败：换行拼接调用数=" + st.AppendLine;
            if (st.Translate < 1) return "G9250 正对照失败：翻译调用数=" + st.Translate;
            if (st.GroupLabel < 1) return "G9250 正对照失败：存储组名读取数=" + st.GroupLabel;
            if (st.MemberCount < 1) return "G9250 正对照失败：存储组成员数读取数=" + st.MemberCount;
            if (st.DelegateCtors != 1) return "G9250 正对照失败：投影委托构造数=" + st.DelegateCtors;
            if (st.TaggedStringConv < 1) return "G9250 正对照失败：标记串转字符串调用数=" + st.TaggedStringConv;

            // 投影锚点：原体 Select 的 lambda 必须恰好一个，且它只做 LabelShortCap。
            // 本模块的指纹按 LabelShortCap 建；宿主投影一旦换成别的标签，键就不再比输出细。
            if (lambdas.Count != 1) return "G9250 投影锚点失败：ldftn 目标数=" + lambdas.Count + "（要求恰好 1）";
            List<MethodBase> lamCalls;
            string err;
            if (!CollectCallees(lambdas[0], out lamCalls, out err))
                return "G9250 投影方法不可解码：" + err;
            if (lamCalls.Count != 1)
                return "G9250 投影锚点失败：投影方法调用数=" + lamCalls.Count + "（要求恰好 1）";
            MethodBase proj = lamCalls[0];
            if (proj.DeclaringType != typeof(Entity) || proj.Name != "get_LabelShortCap")
                return "G9250 投影锚点失败：投影方法=" + (proj.DeclaringType == null ? "?" : proj.DeclaringType.FullName) + "." + proj.Name;
            return null;
        }

        private static string ClassifyCallee(MethodBase m, IlStats st)
        {
            if (m == null) return "G9250 目标方法里出现无法解析的被调者";
            Type dt = m.DeclaringType;
            string name = m.Name;
            if (dt == typeof(StringBuilder))
            {
                if (name == "ToString") st.SbToString++;
                return null;
            }
            if (dt == typeof(ThingWithComps) && name == "GetInspectString") { st.BaseInspect++; return null; }
            if (dt == typeof(Thing) && name == "get_Spawned") { st.Spawned++; return null; }
            if (dt == typeof(GenString) && name == "AppendLineIfNotEmpty") { st.AppendLine++; return null; }
            if (dt == typeof(Translator) && name == "Translate") { st.Translate++; return null; }
            if (dt == typeof(TranslatorFormattedStringExtensions)) return null;
            if (dt == typeof(NamedArgument)) return null;
            if (dt == typeof(TaggedString) && name == "op_Implicit")
            {
                
                
                // 本体只做 ColoredText.StripTags(get_RawText())（纯字符串变换、不读任何游戏状态），
                // 输出仅由翻译文本决定，已由指纹里的语言目录名覆盖 ⇒ 只登记这一个重载。
                MethodInfo conv = m as MethodInfo;
                ParameterInfo[] convParams = m.GetParameters();
                if (conv != null && conv.ReturnType == typeof(string)
                    && convParams.Length == 1 && convParams[0].ParameterType == typeof(TaggedString))
                {
                    st.TaggedStringConv++;
                    return null;
                }
                return "G9250 未登记的标记串转换重载：" + m;
            }
            if (dt == typeof(GenText) && name == "CapitalizeFirst") return null;
            if (dt == typeof(GenText) && name == "ToCommaList") { st.ToComma++; return null; }
            if (dt == typeof(StorageGroup) && name == "get_RenamableLabel") { st.GroupLabel++; return null; }
            if (dt == typeof(StorageGroup) && name == "get_MemberCount") { st.MemberCount++; return null; }
            if (dt == typeof(SlotGroup) && name == "get_HeldThings") { st.HeldThings++; return null; }
            if (dt != null && dt.Name == "DefaultInterpolatedStringHandler") return null;
            if (dt != null && dt.FullName == "System.Linq.Enumerable") { st.Linq++; return null; }
            if (dt == typeof(object) && name == "ToString")
            {
                
                // （MemberRef 父类型=System.Object、name=ToString），接收者为静态 sb、紧跟末次
                
                // 按声明类型只认 StringBuilder 会恒漏计此点 ⇒ 正对照 SbToString 恒 0、Validate fail-closed。
                // 故把该形态计入 SbToString：全方法仅此一处，出现两次即触发 ==1 正对照 Block（fail-closed 不放松）。
                st.SbToString++;
                return null;
            }
            if (m is ConstructorInfo && dt != null && dt.Namespace == "System")
            {
                Type[] ga = dt.IsGenericType ? dt.GetGenericArguments() : null;
                if (ga != null && ga.Length == 2 && ga[0] == typeof(Thing) && ga[1] == typeof(string))
                {
                    st.DelegateCtors++;
                    return null;
                }
            }
            return "G9250 目标方法出现未登记的被调者：" + (dt == null ? "?" : dt.FullName) + "." + name
                + "（输出可能依赖未指纹化的输入，先登记再启用）";
        }

        private static string ClassifyField(FieldInfo f)
        {
            if (f == null) return "G9250 目标方法里出现无法解析的字段";
            Type dt = f.DeclaringType;
            if (dt == typeof(Building_Storage))
            {
                if (f.Name == "storageGroup" && !f.IsStatic && f.FieldType == typeof(StorageGroup)) return null;
                if (f.Name == "slotGroup" && !f.IsStatic && f.FieldType == typeof(SlotGroup)) return null;
                if (f.Name == "sb" && f.IsStatic && f.FieldType == typeof(StringBuilder)) return null;
            }
            if (!string.IsNullOrEmpty(f.Name) && f.Name.StartsWith("<>", StringComparison.Ordinal)) return null;
            return "G9250 目标方法出现未登记的字段：" + (dt == null ? "?" : dt.FullName) + "." + f.Name;
        }

        private static bool CollectCallees(MethodBase method, out List<MethodBase> result, out string err)
        {
            result = null;
            err = null;
            MethodBody body = method == null ? null : method.GetMethodBody();
            if (body == null) { err = "无方法体"; return false; }
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "IL 为空"; return false; }
            List<MethodBase> list = new List<MethodBase>();
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode oc;
                if (!ReadOpcode(il, ref pos, out oc)) { err = "未知操作码 @" + start; return false; }
                int operandPos = pos;
                int size = OperandSize(oc, il, operandPos);
                if (size < 0 || operandPos + size > il.Length) { err = "操作数越界 @" + start; return false; }
                if (oc == OpCodes.Call || oc == OpCodes.Callvirt || oc == OpCodes.Newobj)
                {
                    MethodBase callee;
                    try { callee = method.Module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { err = "标记解析失败 @" + start + "：" + e.GetType().Name; return false; }
                    if (callee != null) list.Add(callee);
                }
                pos = operandPos + size;
            }
            result = list;
            return true;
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
            return "G9250 hits=" + hits + " misses=" + misses + " faults=" + faults + " bypass=" + bypasses;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            faults = 0;
            bypasses = 0;
            baseCallReentered = false;
        }
    }
}
