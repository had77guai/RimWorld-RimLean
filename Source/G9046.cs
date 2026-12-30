using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9046 - Verse.ProfilerUI.ProfilerFlamechartWidget::TryGetFrameEntryIndexByOrdinal(Int32, Int32&)
    
    //   频率簇: HOT_FRAME / VC-RH-FLAMECHART_HITTEST_SCAN
    //
    // -- 1.7 IL 实证（对 Assembly-CSharp.dll 做纯元数据只读解析，不加载程序集、不执行任何游戏代码）--
    //   实例方法（MethodAttributes 无 Static）; 返回 Boolean; 参数 (System.Int32, System.Int32&)
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   该方法挂在 RebuildSelectionRects 绘制路径上，每次调用都要对 frameEntries 做一次 O(n) 倒序线性扫描
    //   （n = 历史帧条目数，随采集时长增长）。本模块记住「本帧列表版本内某个 captureOrdinal 的查询结果」：
    
    //     未命中/版本不符 => 放行原体，由 Postfix 把原方法自己的结果记账。
    
    //
    // -- 严格等价性论证 --
    //   1. 键值：只缓存 (ordinal -> frameIndex/false) 这一对原方法的真实输出，命中路径逐字写回。
    //   2. 失效：缓存只在 frameEntries 列表身份、Count、List<T>._version 三者全同的时间窗内复用；
    //      _version 在 Add/AddRange/Insert/Remove/RemoveAt/RemoveRange/Clear/Sort/Reverse 等一切结构性变更上自增，
    //      因此「滚动窗口里一删一增导致 Count 不变」这种最容易漏的情形同样会失效。
    
    //   4. 随机数/存档：本模块不调用任何随机数、不读写 Scribe 字段、不改枚举顺序。
    //   5. 线程：缓存字段全部 [ThreadStatic]，即使被非主线程调用也各用各的，无竞态。
    //
    // -- 已知残差（如实声明，不掩盖）--
    //   List<T>._version 只在结构性变更时自增；若将来出现 frameEntries[i] = ... 这类原地改写，
    
    //   且 frameEntries 是私有字段、外部无法持有其引用改写。本模块不写存档、不跨会话，最坏情形只影响一帧绘制。
    //   另：读 _version 走 FieldInfo.GetValue，每次调用会装箱一个 int（远小于被消除的 O(n) 扫描）。
    //
    
    
    //      铺满要 O(n) 次装箱分配，若列表每帧都变（滚动窗口）反而比原扫描更贵；只记账则开销恒为 O(1)，
    //      任何情况下都不会比原方法更差，且条目值天然来自原方法。
    
    //      这类变更更强，而元素引用复核每次命中都要装箱取元素，反而更慢。
    
    // =====================================================================
    [LeanModule("G9046", "火焰图命中测试：选区帧下标按序数缓存", 1, HostGen.V17)]
    public static class G9046
    {
        public static ModuleState State;
        private const int Slot = 818;
        public const string ContractId = "G9046.VC-RH-FLAMECHART_HITTEST_SCAN.ordinal-index-cache.v1";
        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::TryGetFrameEntryIndexByOrdinal(int,ref int)@0x06003D5B（1.7 实测 59 字节 / 32 指令 / 实例方法）。\n" +
            "消除的成本：该方法在 RebuildSelectionRects 绘制路径上每次对 frameEntries 做倒序线性扫描（O(n)，n=历史帧条目数），逐项取 snapshot.captureOrdinal 与目标序数比较。\n" +
            "行为严格等价依据：只缓存原方法自身的真实输出（Prefix 命中即跳过原体并逐字写回，未命中一律放行原体、由 Postfix 记账）；缓存仅在 frameEntries 列表身份、Count 与 List<T>._version 全同的时间窗内复用，_version 覆盖一切结构性变更。\n" +
            "安全阀：Gate 关闭、实例为空、字段未解析、版本不符、任一反射异常 => return true 交还原生执行。\n" +
            "触发条件：同一帧列表版本内同一 captureOrdinal 被第二次及以后查询。";

        // -- 1.7 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 59;
        private const int IlFrameEntriesLoad = 0x01;    
        private const int IlCountCall = 0x06;           
        private const int IlItemCall = 0x17;            
        private const int IlSnapshotField = 0x1C;       
        private const int IlCaptureOrdinalField = 0x21; 

        private const int MaxCachedOrdinals = 8192;

        private static Type widgetType;
        private static MethodInfo targetMethod;
        private static FieldInfo frameEntriesField;
        private static FieldInfo listVersionField;
        private static bool resolved;

        // -- 每线程一份的查询记忆：不跨存档、不增长无界、不参与 Scribe --
        [ThreadStatic] private static Dictionary<int, int> ordinalIndex;
        [ThreadStatic] private static object cachedList;
        [ThreadStatic] private static int cachedCount;
        [ThreadStatic] private static int cachedVersion;
        [ThreadStatic] private static bool epochValid;

        private static long hits, misses, recorded, invalidations, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                Type t = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
                if (t == null) return;
                MethodInfo m = AccessTools.Method(t, "TryGetFrameEntryIndexByOrdinal",
                    new Type[] { typeof(int), typeof(int).MakeByRefType() });
                FieldInfo fe = AccessTools.Field(t, "frameEntries");
                if (m == null || fe == null) return;
                FieldInfo ver = AccessTools.Field(fe.FieldType, "_version");
                widgetType = t;
                targetMethod = m;
                frameEntriesField = fe;
                listVersionField = ver;
                resolved = true;
            }
            catch (Exception ex)
            {
                if (State != null) State.Reason = "G9046 解析失败/" + Gate.Desc(ex);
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
            MethodInfo pre = AccessTools.Method(typeof(G9046), "Prefix");
            MethodInfo post = AccessTools.Method(typeof(G9046), "Postfix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre),
                postfix: post != null ? new HarmonyMethod(post) : null);
        }

        // =================================================================
        
        // =================================================================
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9046要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9046宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            Resolve();
            Type wt = widgetType;
            MethodInfo t = targetMethod;
            if (wt == null) return "G9046锚点：Verse.ProfilerUI.ProfilerFlamechartWidget 类型未解析到";
            if (t == null) return "G9046锚点：TryGetFrameEntryIndexByOrdinal(Int32,Int32&) 未解析到";
            if (t.DeclaringType != wt)
                return "G9046锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G9046锚点：目标变成静态方法，1.7 实测为实例方法（需 __instance 取 frameEntries）";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(int) || ps[1].ParameterType != typeof(int).MakeByRefType())
                return "G9046锚点：参数签名漂移，1.7 实测 (System.Int32, System.Int32&)";
            if (t.ReturnType != typeof(bool))
                return "G9046锚点：返回类型=" + t.ReturnType.FullName + "，1.7 实测 System.Boolean";

            byte[] il = IlOf(t);
            if (il == null) return "G9046锚点：取不到 IL 字节数组";
            if (il.Length != TargetCodeSize)
                return "G9046锚点：方法体长度=" + il.Length + "，1.7 实测 " + TargetCodeSize + " 字节（宿主换代或改版则本模块不自证）";

            Module module = t.Module;
            string e = ExpectField(il, module, IlFrameEntriesLoad, "frameEntries", wt.FullName);
            if (e != null) return "G9046锚点：" + e;
            e = ExpectListCall(il, module, IlCountCall, "get_Count");
            if (e != null) return "G9046锚点：" + e;
            e = ExpectListCall(il, module, IlItemCall, "get_Item");
            if (e != null) return "G9046锚点：" + e;
            e = ExpectFieldName(il, module, IlSnapshotField, "snapshot");
            if (e != null) return "G9046锚点：" + e;
            e = ExpectFieldName(il, module, IlCaptureOrdinalField, "captureOrdinal");
            if (e != null) return "G9046锚点：" + e;

            FieldInfo feField = frameEntriesField;
            if (feField == null) return "G9046锚点：frameEntries 字段缺失";
            if (feField.IsStatic) return "G9046锚点：frameEntries 是静态字段，1.7 实测为实例字段";
            Type feType = feField.FieldType;
            if (!feType.IsGenericType || feType.GetGenericTypeDefinition() != typeof(List<>))
                return "G9046锚点：frameEntries 类型=" + feType.FullName + "，1.7 实测 List<FrameEntry>";
            FieldInfo verField = listVersionField;
            if (verField == null) return "G9046锚点：List<T>._version 字段缺失（无法证明缓存失效源完备）";
            if (verField.IsStatic) return "G9046锚点：List<T>._version 是静态字段，实测应为实例字段";
            if (verField.FieldType != typeof(int)) return "G9046锚点：List<T>._version 类型=" + verField.FieldType.FullName + "，实测应为 System.Int32";

            MethodInfo pre = typeof(G9046).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9046 Prefix 方法签名异常";
            MethodInfo post = typeof(G9046).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9046 Postfix 方法签名异常";

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(wt, "TryGetFrameEntryIndexByOrdinalX",
                    new Type[] { typeof(int), typeof(int).MakeByRefType() }) != null)
                return "G9046负对照失守：编造方法竟然存在（判据空转）";
            if (AccessTools.Field(wt, "frameEntriesX") != null)
                return "G9046负对照失守：编造字段 frameEntriesX 竟然存在（判据空转）";
            if (CallAt(il, module, 0x0000, out _) != null)
                return "G9046负对照失守：IL 竟然解析出调用（判据空转）";
            return null;
        }

        private static byte[] IlOf(MethodBase owner)
        {
            try
            {
                MethodBody body = owner.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9046", e); return null; }
        }

        private static int TokenAt(byte[] il, int offset)
        {
            return il[offset + 1] | (il[offset + 2] << 8) | (il[offset + 3] << 16) | (il[offset + 4] << 24);
        }

        private static string CallAt(byte[] il, Module module, int offset, out MethodBase called)
        {
            called = null;
            if (il == null || module == null || offset < 0 || offset + 4 >= il.Length) return null;
            byte op = il[offset];
            if (op != 0x28 && op != 0x6F && op != 0x73) return null;
            try
            {
                MethodBase m = module.ResolveMethod(TokenAt(il, offset));
                if (m == null) return null;
                called = m;
                Type dt = m.DeclaringType;
                string tn;
                if (dt == null) tn = "(null)";
                else if (dt.IsGenericType) tn = dt.GetGenericTypeDefinition().FullName;
                else tn = dt.FullName;
                return tn + ":" + m.Name;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9046", e); return null; }
        }

        private static FieldInfo FieldAt(byte[] il, Module module, int offset)
        {
            if (il == null || module == null || offset < 0 || offset + 4 >= il.Length) return null;
            byte op = il[offset];
            if (op != 0x7B && op != 0x7E) return null;
            try { return module.ResolveField(TokenAt(il, offset)); }
            catch (Exception e) { Probe.ReportException(Slot, "G9046", e); return null; }
        }

        private static string ExpectField(byte[] il, Module module, int offset, string wantName, string wantDeclaring)
        {
            FieldInfo f = FieldAt(il, module, offset);
            if (f == null)
                return "偏移 IL_" + offset.ToString("x4") + " 期望字段 " + wantDeclaring + ":" + wantName + "，实测 (非 ldfld/ldsfld 或解析失败)";
            string dt = f.DeclaringType == null ? "(null)" : f.DeclaringType.FullName;
            if (f.Name == wantName && dt == wantDeclaring) return null;
            return "偏移 IL_" + offset.ToString("x4") + " 期望字段 " + wantDeclaring + ":" + wantName + "，实测 " + dt + ":" + f.Name;
        }

        private static string ExpectFieldName(byte[] il, Module module, int offset, string wantName)
        {
            FieldInfo f = FieldAt(il, module, offset);
            if (f == null)
                return "偏移 IL_" + offset.ToString("x4") + " 期望字段 " + wantName + "，实测 (非 ldfld/ldsfld 或解析失败)";
            if (f.Name == wantName) return null;
            string dt = f.DeclaringType == null ? "(null)" : f.DeclaringType.FullName;
            return "偏移 IL_" + offset.ToString("x4") + " 期望字段 " + wantName + "，实测 " + dt + ":" + f.Name;
        }

        private static string ExpectListCall(byte[] il, Module module, int offset, string want)
        {
            MethodBase m;
            string got = CallAt(il, module, offset, out m);
            if (m != null && m.Name == want && m.DeclaringType != null && m.DeclaringType.IsGenericType &&
                m.DeclaringType.GetGenericTypeDefinition() == typeof(List<>))
                return null;
            return "偏移 IL_" + offset.ToString("x4") + " 期望 List<T>::" + want + "，实测 " + (got == null ? "(非 call/callvirt 或解析失败)" : got);
        }

        // =================================================================
        // 版本戳：列表身份 + Count + List<T>._version 三者全同才算同一窗
        // =================================================================
        private static Dictionary<int, int> Cache()
        {
            Dictionary<int, int> d = ordinalIndex;
            if (d == null) { d = new Dictionary<int, int>(64); ordinalIndex = d; }
            return d;
        }

        private static bool SyncEpoch(object list, out Dictionary<int, int> cache)
        {
            cache = null;
            FieldInfo verField = listVersionField;
            if (list == null || verField == null) return false;
            int count = ((ICollection)list).Count;
            int version = (int)verField.GetValue(list);
            if (epochValid && ReferenceEquals(list, cachedList) && count == cachedCount && version == cachedVersion)
            {
                cache = Cache();
                return true;
            }
            cachedList = list;
            cachedCount = count;
            cachedVersion = version;
            epochValid = true;
            if (ordinalIndex != null) ordinalIndex.Clear();
            invalidations++;
            return false;
        }

        // =================================================================
        // Prefix：只接管「同一版本窗内已经查过」的序数
        // =================================================================
        private static bool Prefix(object __instance, int __0, ref int __1, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                FieldInfo feField = frameEntriesField;
                if (feField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object list = feField.GetValue(__instance);
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Dictionary<int, int> cache;
                if (!SyncEpoch(list, out cache)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int index;
                if (cache.TryGetValue(__0, out index))
                {
                    __1 = index;
                    __result = index >= 0;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9046", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // =================================================================
        // Postfix：原版跑完后把它的真实输出记进当前版本窗
        // =================================================================
        private static void Postfix(object __instance, int __0, ref int __1, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !Gate.CanUse(State)) return;
            if (__instance == null) return;
            try
            {
                FieldInfo feField = frameEntriesField;
                if (feField == null) return;
                object list = feField.GetValue(__instance);
                if (list == null) return;
                Dictionary<int, int> cache;
                if (!SyncEpoch(list, out cache)) return;
                if (cache.ContainsKey(__0)) return; // Prefix 命中跳体时无需重复记账
                if (cache.Count >= MaxCachedOrdinals) cache.Clear();
                cache[__0] = __result ? __1 : -1;
                recorded++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9046", e);
                fallbacks++;
            }
        }

        public static void Clear()
        {
            widgetType = null;
            targetMethod = null;
            frameEntriesField = null;
            listVersionField = null;
            resolved = false;
            ordinalIndex = null;
            cachedList = null;
            cachedCount = 0;
            cachedVersion = 0;
            epochValid = false;
            hits = 0;
            misses = 0;
            recorded = 0;
            invalidations = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            Dictionary<int, int> d = ordinalIndex;
            return "G9046 命中=" + hits + "｜未命中=" + misses + "｜登记=" + recorded + "｜版本失效=" + invalidations +
                   "｜故障回落=" + fallbacks + "｜缓存条目=" + (d == null ? 0 : d.Count);
        }
    }
}
