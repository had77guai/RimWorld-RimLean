// ============================================================================
// G9020 · 调用树重建后的选中项解析：三趟 displayRows 线性扫合并为一趟
//   原批 Batch_02 [037/165] · 簇 VC-RH-PROFILER_CALLTREE_FLAMEGRAPH · 频率 WARM_TICK
//   ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerCallTreeTable::

//   Tier: S2（中等耦合型） · 本模块 ID: G9020
//

//   Verse.ProfilerUI.ProfilerCallTreeTable::ResolveSelectionAfterRebuild()

//     返回 int · 无形参 · 非泛型



//   经局部变量与字段指纹核对，它就是 List<ProfilerTreeModel.Row>）：













































//
//   被调方逐字摘录（同宿主，供等价性核对）：
//     MatchesSearch(Row row)  cs=58







//     ⇒ 纯读：只读行字段与会话搜索模型，不写本表字段、不改 rows。

//      ⇒ 每次重建只调一次，跨调用的记忆化在窗口内恒未命中。
//
// ---- 二、成本本体 -----------------------------------------------------------
//   重建后（Refresh 末尾）为定位选中项，最多走三趟对 DisplayRows 的线性扫：




//
// ---- 三、改法（Prefix 接管整个方法体，返回 false 后原体不再执行）-------------
//   1. 前提全不成立时（pendingSelectKey==0、!selectFirstMatchOnRebuild、
//      previousSelectionLabelId 无值）：三趟扫都不会跑，原版只剩最后一行

//   2. search 块不会执行时（!selectFirstMatchOnRebuild）：把趟1与趟3合并成一趟。
//      循环里先比 pathKey（8 字节无符号整型比较，当前签名 U8），只有 pathKey 命中才调用 op_Equality；
//      一旦 pendingSelectKey 命中即 break（原版此处立刻 return，后面的行不会被读）。
//   3. selectFirstMatchOnRebuild 为真 ⇒ 一律 return true 交还原版
//      （趟2 的 MatchesSearch 调用次数与顺序原样保留，不接管）。
//
// ---- 四、行为等价性论证 -----------------------------------------------------
//   · 分支 1：三趟都跑不了是原版的结构事实（三个 if 的守卫全假），剩余语句只有最后一行；
//     Mathf.Min 仍调用同一个 UnityEngine.Mathf::Min（不是自己写的取小）。
//   · 分支 2：原版趟1命中 ⇒ 置 pendingSelectKey=0、View.RequestReveal()、

//     趟1未命中 ⇒ 仅当 EmittedRequest==SubmittedRequest 时清 pendingSelectKey，亦原样重放。
//     趟3只读行字段与 previousSelectionPathKey，不读 pendingSelectKey，
//     故「先算趟3、后清 pending」与原版「先清 pending、后扫趟3」结果相同。

//   · 异常语义：任一步抛异常 ⇒ catch 一律 return true，原版照常执行，
//     异常由原版抛出（本模块不吞异常、不改异常来源）。
//   · 零 RNG、主线程、无存档写入、无对象外泄；不新建任何容器。
//


//   previousSelectionLabelId、searchIsActive 等调用态）。当前实际情形使该设计不成立：

//      之后 Build/BuildFullTreeRows/ApplyBaseline 都是读同一实例原地增删
//      ⇒ 以引用身份判失效不可靠，也没有任何可观测的版本号能证明内容未变；
//   ② 唯一调用方 Refresh 每次重建只调一次，且方法自己就会改写键里的字段
//      （pendingSelectKey、selectFirstMatchOnRebuild、revealInFlamegraph）
//      ⇒ 键不变时必然是无副作用路径，缓存命中面极窄，却要承担失效漏判的风险。
//   按既定判据（「记忆化前先计数：窗口内调用次数≤1 ⇒ 不做」、
//   「缓存键由待消除成本本体算出即结构性假绿」），本模块不做跨调用缓存，
//   改做单次调用内的扫描合并——它不需要任何失效假设，等价性由构造保证。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    [LeanModule("G9020", "调用树重建后的选中项解析", 2, HostGen.V17)]
    public static class G9020
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（814）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 813;

        public const string ContractId = "G9020.VC-RH-PROFILER_CALLTREE_FLAMEGRAPH.resolve-selection-fused-scan.v1";

        public const string ContractDescription =
            "改什么：性能分析器的调用树每次重建后，都要在显示行列表里定位选中项；原版最多连走三趟线性扫"
            + "（按待选键扫、按搜索匹配扫、按上次选中标签与路径扫），最后一趟每行还要付一次标签相等运算。\n"
            + "本模块接管该方法：三趟前提都不成立时直接算出原版最后一行；搜索趟不会执行时把第一趟与第三趟合并成一趟，"
            + "先比路径键、只在路径键命中时才做标签相等运算。\n"
            + "行为严格等价：返回下标与原版逐条相同，副作用（清待选键、请求揭示、置火焰图揭示标志）按原顺序原样重放；"
            + "搜索趟可能执行时一律交还原版。\n"
            + "安全网：宿主代际不符、方法或成员解析不到、静态极性不符、返回类型/形参不符、方法体长度或结构指纹不符、"
            + "补丁自身抛异常时，一律走原版路径。\n"
            + "代价：每次调用多几次字段读取；开发模式下每 300 次抽一次影子校验（让原版自己跑一遍并逐位比对下标）。";

        // ── 1.7 实测锚点（宿主二进制决定）────────────────────────────────────
        private const int ExpectedCodeSize = 313;   // 当前方法体长度

        
        private const byte OpCall = 0x28;
        private const byte OpCallvirt = 0x6F;
        private const byte OpNewobj = 0x73;
        private const byte OpLdfld = 0x7B;
        private const byte OpStfld = 0x7D;
        private const byte OpLdsfld = 0x7E;
        private const byte OpStsfld = 0x80;

        private const long ShadowPeriod = 300;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static MethodInfo treeGetter;
        private static MethodInfo selectedIndexGetter;
        private static FieldInfo viewField;
        private static FieldInfo pendingField;
        private static FieldInfo selectFirstField;
        private static FieldInfo previousLabelField;
        private static FieldInfo previousPathField;
        private static FieldInfo revealField;
        private static FieldInfo displayRowsField;
        private static MethodInfo emittedGetter;
        private static MethodInfo submittedGetter;
        private static MethodInfo requestRevealMethod;
        private static FieldInfo rowPathKeyField;
        private static FieldInfo rowLabelIdField;
        private static bool resolved;

        // 影子校验：开发模式抽样时让原版自己跑一遍，期间禁止再次进入本 Prefix
        [ThreadStatic] private static bool inShadow;
        private static long shadowTick;

        // ── 真实运行时读数（Report）────────────────────────────────────────
        private static long hits;
        private static long fallbacks;
        private static long scannedRows;
        private static long fusedRuns;
        private static long shadowChecks;
        private static long shadowMismatches;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type table = typeof(ProfilerCallTreeTable);
                targetMethod = AccessTools.Method(table, "ResolveSelectionAfterRebuild", Type.EmptyTypes);
                treeGetter = AccessTools.PropertyGetter(table, "Tree");
                selectedIndexGetter = AccessTools.PropertyGetter(table, "selectedIndex");
                viewField = AccessTools.Field(table, "View");
                pendingField = AccessTools.Field(table, "pendingSelectKey");
                selectFirstField = AccessTools.Field(table, "selectFirstMatchOnRebuild");
                previousLabelField = AccessTools.Field(table, "previousSelectionLabelId");
                previousPathField = AccessTools.Field(table, "previousSelectionPathKey");
                revealField = AccessTools.Field(table, "revealInFlamegraph");
                displayRowsField = AccessTools.Field(typeof(ProfilerTreeModel), "DisplayRows");
                emittedGetter = AccessTools.PropertyGetter(typeof(ProfilerTreeModel), "EmittedRequest");
                submittedGetter = AccessTools.PropertyGetter(typeof(ProfilerTreeModel), "SubmittedRequest");
                requestRevealMethod = AccessTools.Method(typeof(ProfilerRowListView), "RequestReveal", Type.EmptyTypes);
                rowPathKeyField = AccessTools.Field(typeof(ProfilerTreeModel.Row), "pathKey");
                rowLabelIdField = AccessTools.Field(typeof(ProfilerTreeModel.Row), "labelId");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9020", e);
                targetMethod = null;
                treeGetter = null;
                selectedIndexGetter = null;
                viewField = null;
                pendingField = null;
                selectFirstField = null;
                previousLabelField = null;
                previousPathField = null;
                revealField = null;
                displayRowsField = null;
                emittedGetter = null;
                submittedGetter = null;
                requestRevealMethod = null;
                rowPathKeyField = null;
                rowLabelIdField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：补丁目标是运行期解析出的 MethodInfo，故显式挂补丁，
        // 不依赖 Harmony 类处理器（后者要求补丁类自带 HarmonyPatch 目标）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9020).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9020 仅支持 RimWorld 1.7";

            if (targetMethod == null)
                return "G9020 目标方法 ProfilerCallTreeTable::ResolveSelectionAfterRebuild() 未解析到";
            if (targetMethod.DeclaringType == null || targetMethod.DeclaringType.FullName != "Verse.ProfilerUI.ProfilerCallTreeTable")
                return "G9020 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9020 目标方法应为实例方法（STATIC 极性不符）";
            if (targetMethod.IsGenericMethodDefinition)
                return "G9020 目标方法是泛型方法定义，不能按单一形态绑定";
            if (targetMethod.ReturnType != typeof(int))
                return "G9020 目标方法返回类型不是 int（实测 " + targetMethod.ReturnType.Name + "）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9020 目标方法应为无参（实测 " + targetMethod.GetParameters().Length + " 个参数）";

            string bad;
            bad = CheckField(pendingField, "pendingSelectKey", typeof(ulong));
            if (bad != null) return bad;
            bad = CheckField(selectFirstField, "selectFirstMatchOnRebuild", typeof(bool));
            if (bad != null) return bad;
            bad = CheckField(previousLabelField, "previousSelectionLabelId", typeof(ProfilerLabelId?));
            if (bad != null) return bad;
            bad = CheckField(previousPathField, "previousSelectionPathKey", typeof(ulong));
            if (bad != null) return bad;
            bad = CheckField(revealField, "revealInFlamegraph", typeof(bool));
            if (bad != null) return bad;
            bad = CheckField(viewField, "View", typeof(ProfilerRowListView));
            if (bad != null) return bad;
            bad = CheckField(displayRowsField, "DisplayRows", null);
            if (bad != null) return bad;
            bad = CheckField(rowPathKeyField, "Row.pathKey", typeof(ulong));
            if (bad != null) return bad;
            bad = CheckField(rowLabelIdField, "Row.labelId", typeof(ProfilerLabelId));
            if (bad != null) return bad;

            if (!typeof(IList<ProfilerTreeModel.Row>).IsAssignableFrom(displayRowsField.FieldType))
                return "G9020 DisplayRows 不是 IList<ProfilerTreeModel.Row>（实测 " + displayRowsField.FieldType + "）";

            if (treeGetter == null) return "G9020 成员 get_Tree 未解析到";
            if (treeGetter.IsStatic) return "G9020 get_Tree 应为实例方法（STATIC 极性不符）";
            if (selectedIndexGetter == null) return "G9020 成员 get_selectedIndex 未解析到";
            if (selectedIndexGetter.IsStatic) return "G9020 get_selectedIndex 应为实例方法（STATIC 极性不符）";
            if (emittedGetter == null) return "G9020 成员 get_EmittedRequest 未解析到";
            if (emittedGetter.IsStatic) return "G9020 get_EmittedRequest 应为实例方法（STATIC 极性不符）";
            if (submittedGetter == null) return "G9020 成员 get_SubmittedRequest 未解析到";
            if (submittedGetter.IsStatic) return "G9020 get_SubmittedRequest 应为实例方法（STATIC 极性不符）";
            if (requestRevealMethod == null) return "G9020 成员 RequestReveal 未解析到";
            if (requestRevealMethod.IsStatic) return "G9020 RequestReveal 应为实例方法（STATIC 极性不符）";

            MethodInfo prefix = typeof(G9020).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || !prefix.IsStatic)
                return "G9020 Prefix 方法缺失或非静态";
            if (prefix.ReturnType != typeof(bool))
                return "G9020 Prefix 返回类型不是 bool";

            byte[] il = GetIl(targetMethod);
            if (il == null) return "G9020 目标方法没有 IL 方法体";
            if (il.Length != ExpectedCodeSize)
                return "G9020 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize + "（宿主 IL 已漂移）";

            // 结构指纹：每条都是「该成员在方法体里的语义调用点数」，不是魔法数
            int n;
            n = CountToken(il, treeGetter);
            if (n != 3) return "G9020 锚点失败：get_Tree 调用数=" + n + "，要求 3";
            n = CountToken(il, requestRevealMethod);
            if (n != 2) return "G9020 锚点失败：RequestReveal 调用数=" + n + "，要求 2";
            n = CountToken(il, pendingField);
            if (n != 4) return "G9020 锚点失败：pendingSelectKey 读写数=" + n + "，要求 4（2 读 2 写）";
            n = CountToken(il, revealField);
            if (n != 2) return "G9020 锚点失败：revealInFlamegraph 写入数=" + n + "，要求 2";
            n = CountToken(il, selectFirstField);
            if (n != 2) return "G9020 锚点失败：selectFirstMatchOnRebuild 读写数=" + n + "，要求 2";
            n = CountToken(il, previousLabelField);
            if (n != 1) return "G9020 锚点失败：previousSelectionLabelId 读取数=" + n + "，要求 1";
            n = CountToken(il, previousPathField);
            if (n != 1) return "G9020 锚点失败：previousSelectionPathKey 读取数=" + n + "，要求 1";
            n = CountToken(il, displayRowsField);
            if (n != 1) return "G9020 锚点失败：DisplayRows 读取数=" + n + "，要求 1";
            n = CountToken(il, viewField);
            if (n != 2) return "G9020 锚点失败：View 读取数=" + n + "，要求 2";
            n = CountToken(il, selectedIndexGetter);
            if (n != 1) return "G9020 锚点失败：get_selectedIndex 调用数=" + n + "，要求 1";
            n = CountToken(il, emittedGetter);
            if (n != 1) return "G9020 锚点失败：get_EmittedRequest 调用数=" + n + "，要求 1";
            n = CountToken(il, submittedGetter);
            if (n != 1) return "G9020 锚点失败：get_SubmittedRequest 调用数=" + n + "，要求 1";

            return null;
        }

        private static string CheckField(FieldInfo f, string name, Type expect)
        {
            if (f == null) return "G9020 成员 " + name + " 未解析到";
            if (f.IsStatic) return "G9020 成员 " + name + " 应为实例成员（STATIC 极性不符）";
            if (expect != null && f.FieldType != expect)
                return "G9020 成员 " + name + " 类型异常：" + f.FieldType + "（要求 " + expect + "）";
            return null;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9020", e); return null; }
        }

        
        private static int CountToken(byte[] il, MemberInfo member)
        {
            if (il == null || member == null) return -1;
            int token = member.MetadataToken;
            byte t0 = (byte)(token & 0xFF);
            byte t1 = (byte)((token >> 8) & 0xFF);
            byte t2 = (byte)((token >> 16) & 0xFF);
            byte t3 = (byte)((token >> 24) & 0xFF);
            bool isField = member is FieldInfo;
            int n = 0;
            for (int i = 0; i + 5 <= il.Length; i++)
            {
                byte op = il[i];
                if (isField)
                {
                    if (op != OpLdfld && op != OpStfld && op != OpLdsfld && op != OpStsfld) continue;
                }
                else
                {
                    if (op != OpCall && op != OpCallvirt && op != OpNewobj) continue;
                }
                if (il[i + 1] == t0 && il[i + 2] == t1 && il[i + 3] == t2 && il[i + 4] == t3) n++;
            }
            return n;
        }

        
        [HarmonyPrefix]
        private static bool Prefix(ProfilerCallTreeTable __instance, ref int __result)
        {
            ModuleState state = State;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (state == null || !state.Active || state.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || inShadow) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                ProfilerTreeModel tree = treeGetter.Invoke(__instance, null) as ProfilerTreeModel;
                if (tree == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                var rows = tree.DisplayRows;
                if (rows == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                ulong pending = (ulong)pendingField.GetValue(__instance);
                bool selectFirst = (bool)selectFirstField.GetValue(__instance);
                object previousLabelBoxed = previousLabelField.GetValue(__instance);
                bool hasPrevious = previousLabelBoxed != null;

                // 前提全不成立：三趟扫都不会跑，原版只剩最后一行
                if (pending == 0UL && !selectFirst && !hasPrevious)
                {
                    __result = UnityEngine.Mathf.Min((int)selectedIndexGetter.Invoke(__instance, null), rows.Count - 1);
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // search 块可能执行：不接管，保留 MatchesSearch 的次数与顺序
                if (selectFirst) { if (meter) ModuleProbe.Miss(Slot); return true; }

                ulong previousPath = (ulong)previousPathField.GetValue(__instance);
                ProfilerLabelId previousLabel = hasPrevious ? (ProfilerLabelId)previousLabelBoxed : default(ProfilerLabelId);

                int firstPending = -1;
                int firstPrevious = -1;
                int count = rows.Count;
                for (int i = 0; i < count; i++)
                {
                    ProfilerTreeModel.Row row = rows[i];
                    if (pending != 0UL && firstPending < 0 && row.pathKey == pending)
                    {
                        firstPending = i;
                        break;   // 原版此处立刻 return，后续行不会被读
                    }
                    if (hasPrevious && firstPrevious < 0 && row.pathKey == previousPath && row.labelId == previousLabel)
                        firstPrevious = i;
                }
                scannedRows += count;
                fusedRuns++;

                int candidate;
                bool clearPending = false;
                if (firstPending >= 0)
                {
                    candidate = firstPending;
                }
                else
                {
                    clearPending = pending != 0UL && tree.EmittedRequest == tree.SubmittedRequest;
                    candidate = (hasPrevious && firstPrevious >= 0)
                        ? firstPrevious
                        : UnityEngine.Mathf.Min((int)selectedIndexGetter.Invoke(__instance, null), rows.Count - 1);
                }

                // 影子校验：开发模式每 ShadowPeriod 次抽一次，让原版自己跑一遍再逐位比对。
                // 抽样时原版会自行施加全部副作用，故本模块直接用它的返回值，行为与未打补丁一致。
                if (Prefs.DevMode && (++shadowTick % ShadowPeriod) == 0L)
                {
                    shadowChecks++;
                    int original;
                    inShadow = true;
                    try { original = (int)targetMethod.Invoke(__instance, null); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9020", e); fallbacks++; return true; }
                    finally { inShadow = false; }
                    if (original != candidate) shadowMismatches++;
                    __result = original;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                if (firstPending >= 0)
                {
                    pendingField.SetValue(__instance, 0UL);
                    ProfilerRowListView view = viewField.GetValue(__instance) as ProfilerRowListView;
                    if (view != null) view.RequestReveal();
                    revealField.SetValue(__instance, true);
                }
                else if (clearPending)
                {
                    pendingField.SetValue(__instance, 0UL);
                }
                __result = candidate;
                hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9020", e);
                fallbacks++;
                return true;
            }
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
            scannedRows = 0;
            fusedRuns = 0;
            shadowChecks = 0;
            shadowMismatches = 0;
            shadowTick = 0;
        }

        public static string Report()
        {
            MethodInfo target = targetMethod;
            string shape = target == null
                ? "target=unresolved"
                : "target=" + target.DeclaringType.Name + "::" + target.Name + " static=" + target.IsStatic;
            return "G9020 hits=" + hits
                 + " fallbacks=" + fallbacks
                 + " rows-scanned=" + scannedRows
                 + " fused-runs=" + fusedRuns
                 + " shadow=" + shadowChecks
                 + " shadow-mismatch=" + shadowMismatches
                 + " " + shape;
        }
    }
}
