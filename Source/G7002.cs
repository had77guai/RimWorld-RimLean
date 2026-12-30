using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「GasGrid 门控依赖每 600 tick 一次的 RecalculateEverHadGas 全图 uint 数组线性扫描，
    //     粗粒度锁存造成窗口期空转」
    //
    // 成本说明首句（逐字，禁写「预计提升 X%」）：
    
    //   对 gasDensity 线性扫描以判定 anyGasEverAdded 门控的成本面。
    //
    // ── 1.7 宿主实测（IL 六元组，只读探针自跑实读）──
    
    
    
    
    
    
    
    
    
    //
    //   字段面（IL 实读）：gasDensity = Private uint32[]；anyGasEverAdded = Private bool。
    //
    // ── 写点闭包（IL 实读 + Validate 运行时机检）──
    
    
    
    
    
    
    //   路由面（不写数组，只转发）：SetDirect(IntVec3,UInt32) → (1)；SetDirect(IntVec3,Byte×4) → (2)；
    
    //   第六个写点：ExposeData 的读档 setter 闭包 ExposeData>b__50_1 —— **声明在 Verse.GasGrid 本体上的实例方法**
    //     （1.7 实读：真加载器打印的写点全名无嵌套显示类前缀；C# 对「不捕获局部变量的 lambda」即生成外层类实例方法），
    //     由 ExposeData 后缀整表重算兜住。
    //   ⇒ 只挂 5 个叶写者（不挂路由面、不挂读档闭包）⇒ 无重复计数；Validate 用「扫描 GasGrid 本体 + 其嵌套显示类」
    //     的写点闭包机检，任何未登记写点出现即 Block（不装 ⇒ 原版行为原样）。
    //
    // ── 消除手段 ──
    //   每个 GasGrid 实例维护一个非零格计数器（O(1) 判定）：
    //     · 叶写者前缀读旧值、后缀读新值，按 0↔非0 做增减（读数组实际值，不复制宿主的 DLC 位掩码逻辑）；
    //     · RecalculateEverHadGas 前缀直接写 anyGasEverAdded = (计数器 > 0) 并跳体 ⇒ 全图扫描整面消除；
    //     · ExposeData 后缀读档后一次性 O(N) 重算计数器（仅读档付一次）。
    //   计数器不可信（数组实例被换且未过 ExposeData、越界索引、计数下溢、异常）⇒ doubt=true ⇒ 前缀放行原体
    //   ⇒ 行为逐字回到原版（宁可无收益，不可让气体停止生成）。
    //
    // ── 不得改变项 ──
    //   (1) anyGasEverAdded 的末态取值（= 存在非零格）逐字等价；
    //   (2) SetDirect(Int32,UInt32) 里 anyGasEverAdded=1 的写入不动（本模块只改 RecalculateEverHadGas 的结果）；
    //   (3) 宿主对 gasDensity 的写入内容、位掩码、DLC 门控、MapMeshDirty(Gas) 全部一字不改；
    //   (4) RNG 消耗、事件通知、格序、广播面一律不碰。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) 计数器一旦漂移，漂移方向决定后果：漏记「写非零」⇒ 误判空 ⇒ 门控关闭 ⇒ 气体不再生成；
    //       故本模块用三层护栏：(1) Validate 运行时写点闭包机检（未登记写点 ⇒ 不装）；
    //       (2) doubt 态一律放行原体；(3) 计数器下溢立即转 doubt。
    //   (b) 读档后有一次 O(N) 重算（仅读档一次）。
    //   (c) coreclr JIT 下 prefix/postfix 的运行期行为无人验证 ⇒ 运行期是否生效以真加载器实测为准。
    // =====================================================================
    [LeanModule("G7002", "GasGrid anyGasEverAdded 门控 O(1) 判定（非零格计数器替掉每 600 tick 全图扫描）", 2, HostGen.V17)]
    public static class G7002
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(408)，四槽打点见 Prefix_RecalculateEverHadGas（Probe.S2SlotsReady 门控）。
        private const int Slot = 405;
        public const string ContractId = "G7002.D1.5.00027.gasgrid-anygas-o1-counter.v1";

        public const string ContractDescription =
            "本模块消除性能条目点名的『GasGrid 每 600 tick 对 gasDensity 全图 uint 数组线性扫描以判定 anyGasEverAdded 门控』成本面。\n" +
            "How：每个 GasGrid 实例维护一个非零格计数器；**5 个叶写者**（SetDirect(Int32,UInt32) / SetDirect(Int32,Byte×4) /\n" +
            "  ClearCellUnsafe(IntVec3) / Debug_ClearAll / Notify_ThingSpawned(Thing)）前缀读旧值、后缀读新值，按 0↔非0 增减\n" +
            "  （Notify_ThingSpawned 是多格写 0 面：前缀逐格记旧值、后缀逐格比新值）；\n" +
            "  RecalculateEverHadGas 前缀直接写 anyGasEverAdded = (计数器 > 0) 并跳体 ⇒ 全图 ldelem.u4 扫描整面消除；\n" +
            "  ExposeData 后缀在读档后一次性 O(N) 重算计数器。\n" +
            "Why 等价：宿主 RecalculateEverHadGas 的末态语义 = 「anyGasEverAdded := 存在非零格」（先清零、首个非零即置真并早退）；\n" +
            "  本模块以计数器给出同一取值，且计数只依据数组实际值的 0↔非0 变化，不复制宿主的 DLC 位掩码。\n" +
            "安全阀：计数器不可信（数组实例被换、索引越界、计数下溢、异常）⇒ doubt=true ⇒ 前缀放行原体（逐字回到原版行为）。\n" +
            "写点闭包：只挂 5 个叶写者（路由面 SetDirect(IntVec3,…) / Debug_FillAll / AddGas / Overflow 不挂，避免重复计数）；\n" +
            "  Validate 运行时扫描 GasGrid 本体 + 嵌套显示类的数组写点，出现未登记写点即 Block（不装 ⇒ 原版原样）。\n" +
            "不得改变：anyGasEverAdded 末态取值；SetDirect(Int32,UInt32) 内的 anyGasEverAdded=1 写入；宿主对 gasDensity 的\n" +
            "  写入内容与位掩码；DLC 门控；MapMeshDirty(Gas)；RNG 消耗与事件通知。\n" +
            "残留差异（behavior_risk = MEDIUM）：计数器漂移若漏记「写非零」会导致门控误关（气体不再生成），\n" +
            "  故以写点闭包机检 + doubt 放行原体 + 下溢转 doubt 三层护栏兜住；读档后有一次 O(N) 重算；JIT 未实机验证。\n" +
            "边界：本模块为纯源码实现；未编译、未部署（编译与验证在集成阶段统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】性能条目 #00027（DD11）—— 成本本体单面：\n" +
            "  Verse.GasGrid::RecalculateEverHadGas()（codeSize=46 / insns=27）内「全图 uint 数组线性扫描」。\n" +
            "  消除：非零格计数器 ⇒ O(1) 判定 ⇒ 该方法体内 ldelem.u4 计数归零（检验见下）。\n" +
            "  同段的另一个子句「粗粒度锁存造成窗口期空转」：锁存字段 anyGasEverAdded 的写入点与语义一字未改\n" +
            "  （SetDirect(Int32,UInt32) 仍无条件置真、Debug_ClearAll 仍显式置假），故本模块只改「判定代价」，不改「锁存粒度」。\n" +
            "  该子句若要另消（把粗锁存改成细粒度），须另立条目 —— 不在本模块承诺内。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsRecalculate = 46;
        private const int CsSetDirectU32 = 51;
        private const int CsSetDirectBytes = 46;
        private const int CsClearCellUnsafe = 31;
        private const int CsDebugClearAll = 62;
        private const int CsExposeData = 77;
        private const int CsNotifyThingSpawned = 142;
        private const string SyntheticMember = "RecalculateEverHadGas_G7002_SYNTHETIC_zzz";

        // ── 锚点句柄 ──
        private static MethodInfo mRecalculate, mSetDirectU32, mSetDirectBytes, mClearCellUnsafe, mDebugClearAll, mExposeData,
            mNotifyThingSpawned;
        private static FieldInfo fGasDensity, fAnyGasEverAdded, fMap;
        // TB-136：强类型字段委托（FieldRefAccess），热路径直读直写，消除逐写反射往返。
        private static AccessTools.FieldRef<GasGrid, uint[]> dGasDensity;
        private static AccessTools.FieldRef<GasGrid, bool> wAnyGasEverAdded;
        private static AccessTools.FieldRef<GasGrid, Map> dMapRef;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long writeEvents, recomputes, fallbacks, faults, doubtEvents;

        private sealed class GasState
        {
            public int NonZeroCount;
            public uint[] ArrayRef;
            public bool Doubt;
            // TB-136：单值槽替代 List 往返。叶写无重入时栈深恒为 1；深度大于 1（重入或槽滞留）转疑态放行原体，见 PushPendingOld。
            public uint PendingOldValue;
            public bool PendingOldValid;
            public int PendingOldDepth;
            public readonly List<KeyValuePair<int, uint>> PendingCells = new List<KeyValuePair<int, uint>>();
        }

        private static readonly ConditionalWeakTable<GasGrid, GasState> States =
            new ConditionalWeakTable<GasGrid, GasState>();

        private static GasState StateOf(GasGrid g)
        {
            if (g == null) return null;
            return States.GetValue(g, delegate { return new GasState(); });
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实靶面）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mRecalculate = AccessTools.Method(typeof(GasGrid), "RecalculateEverHadGas", new Type[0]);
            mSetDirectU32 = AccessTools.Method(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(uint) });
            mSetDirectBytes = AccessTools.Method(typeof(GasGrid), "SetDirect",
                new Type[] { typeof(int), typeof(byte), typeof(byte), typeof(byte), typeof(byte) });
            mClearCellUnsafe = AccessTools.Method(typeof(GasGrid), "ClearCellUnsafe", new Type[] { typeof(IntVec3) });
            mDebugClearAll = AccessTools.Method(typeof(GasGrid), "Debug_ClearAll", new Type[0]);
            mExposeData = AccessTools.Method(typeof(GasGrid), "ExposeData", new Type[0]);
            mNotifyThingSpawned = AccessTools.Method(typeof(GasGrid), "Notify_ThingSpawned", new Type[] { typeof(Thing) });
            if (mRecalculate != null) list.Add(mRecalculate);
            if (mSetDirectU32 != null) list.Add(mSetDirectU32);
            if (mSetDirectBytes != null) list.Add(mSetDirectBytes);
            if (mClearCellUnsafe != null) list.Add(mClearCellUnsafe);
            if (mDebugClearAll != null) list.Add(mDebugClearAll);
            if (mExposeData != null) list.Add(mExposeData);
            if (mNotifyThingSpawned != null) list.Add(mNotifyThingSpawned);
            return list.ToArray();
        }

        // ── 反射句柄 ──
        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGasDensity = AccessTools.Field(typeof(GasGrid), "gasDensity");
                fAnyGasEverAdded = AccessTools.Field(typeof(GasGrid), "anyGasEverAdded");
                fMap = AccessTools.Field(typeof(GasGrid), "map");
                if (fGasDensity == null || fAnyGasEverAdded == null || fMap == null)
                {
                    resolveDiagnostic = "GasGrid 私有字段缺失（gasDensity/anyGasEverAdded/map）";
                    resolved = 2; return false;
                }
                if (fGasDensity.FieldType != typeof(uint[]))
                {
                    resolveDiagnostic = "gasDensity 字段类型异常：" + fGasDensity.FieldType.ToString();
                    resolved = 2; return false;
                }
                if (fAnyGasEverAdded.FieldType != typeof(bool))
                {
                    resolveDiagnostic = "anyGasEverAdded 字段类型异常：" + fAnyGasEverAdded.FieldType.ToString();
                    resolved = 2; return false;
                }
                // TB-136：三字段强类型委托一次构造；任一为空即 Block（不装），不留反射慢路径回退。
                dGasDensity = AccessTools.FieldRefAccess<GasGrid, uint[]>(fGasDensity);
                wAnyGasEverAdded = AccessTools.FieldRefAccess<GasGrid, bool>(fAnyGasEverAdded);
                dMapRef = AccessTools.FieldRefAccess<GasGrid, Map>(fMap);
                if (dGasDensity == null || wAnyGasEverAdded == null || dMapRef == null)
                {
                    resolveDiagnostic = "FieldRefAccess 强类型委托构造失败（gasDensity/anyGasEverAdded/map）";
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (AmbiguousMatchException ame)
            {
                resolveDiagnostic = "AmbiguousMatchException: " + ame.Message;
                resolved = 2; return false;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        private static uint[] GasDensityOf(GasGrid g)
        {
            // TB-136：直读委托；委托未构造（未过 Validate）时回 null，调用方一律转疑态放行原体。
            if (g == null || dGasDensity == null) return null;
            return dGasDensity(g);
        }

        // ── 计数器维护 ──
        private static void Recompute(GasState st, uint[] arr)
        {
            int n = 0;
            for (int i = 0; i < arr.Length; i++) if (arr[i] != 0) n++;
            st.NonZeroCount = n;
            st.ArrayRef = arr;
            st.Doubt = false;
            // TB-136：全量重算即同步点，单值槽滞留（异常路径未弹）一并清零防深度锁死；Pop 已先取走本值时深度已归零无影响。
            st.PendingOldDepth = 0;
            st.PendingOldValid = false;
            recomputes++;
        }

        // TB-136 单值槽入槽：深度 1 时落标量；深度大于 1 视为重入或槽滞留，标量无法表达后进先出，立即转疑态（放行原体），深度仍计数以平衡弹出。
        private static void PushPendingOld(GasState st, uint oldValue)
        {
            st.PendingOldDepth++;
            if (st.PendingOldDepth == 1)
            {
                st.PendingOldValue = oldValue;
                st.PendingOldValid = true;
            }
            else
            {
                st.Doubt = true; doubtEvents++;
            }
        }

        private static void PushOld(GasGrid g, int index)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                GasState st = StateOf(g);
                if (st == null) return;
                uint[] arr = GasDensityOf(g);
                if (arr == null) { st.Doubt = true; doubtEvents++; return; }
                if (!ReferenceEquals(arr, st.ArrayRef)) Recompute(st, arr);
                if (index < 0 || index >= arr.Length)
                {
                    st.Doubt = true; doubtEvents++; PushPendingOld(st, 0u); return;
                }
                PushPendingOld(st, arr[index]);
                writeEvents++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.写点前置/" + Gate.Desc(e));
            }
        }

        private static void PopAndApply(GasGrid g, int index)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                GasState st = StateOf(g);
                if (st == null) return;
                if (st.PendingOldDepth <= 0 || !st.PendingOldValid)
                {
                    // 槽空：与原 List 空栈同路，前缀入槽未成功即转疑态放行。
                    st.Doubt = true; doubtEvents++; return;
                }
                st.PendingOldDepth--;
                if (st.PendingOldDepth > 0)
                {
                    // 嵌套弹出：内层入槽已转疑态，本次不应用增量，仅平衡深度（计数不可信由疑态放行原体兜住）。
                    return;
                }
                uint old = st.PendingOldValue;
                st.PendingOldValid = false;
                uint[] arr = GasDensityOf(g);
                if (arr == null) { st.Doubt = true; doubtEvents++; return; }
                if (!ReferenceEquals(arr, st.ArrayRef)) Recompute(st, arr);
                if (index < 0 || index >= arr.Length) { st.Doubt = true; doubtEvents++; return; }
                uint neu = arr[index];
                if (old == 0u && neu != 0u) st.NonZeroCount++;
                else if (old != 0u && neu == 0u)
                {
                    st.NonZeroCount--;
                    if (st.NonZeroCount < 0) { st.NonZeroCount = 0; st.Doubt = true; doubtEvents++; }
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.写点后置/" + Gate.Desc(e));
            }
        }

        // ── 补丁 1：门控判定（整面消除全图扫描）──
        [HarmonyPatch(typeof(GasGrid), "RecalculateEverHadGas", new Type[0])]
        private static bool Prefix_RecalculateEverHadGas(GasGrid __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                GasState st = StateOf(__instance);
                if (st == null || st.Doubt) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                uint[] arr = GasDensityOf(__instance);
                if (arr == null) { st.Doubt = true; doubtEvents++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(arr, st.ArrayRef)) Recompute(st, arr);
                wAnyGasEverAdded(__instance) = st.NonZeroCount > 0; // TB-136：ref 写回字段，语义同 SetValue
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳过 O(N) 全图扫描
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.门控判定/" + Gate.Desc(e));
                return true;    // 原样放行
            }
        }

        // ── 补丁 2：叶写者 SetDirect(Int32,UInt32)（宿主内的 anyGasEverAdded=1 写入不动）──
        [HarmonyPatch(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(uint) })]
        private static void Prefix_SetDirectU32(GasGrid __instance, int index)
        {
            if (!Gate.CanUse(State)) return;
            PushOld(__instance, index);
        }

        // 修复（异常路径）：PopAndApply 改走 Finalizer 收口——原体抛异常时 Postfix 不运行，PendingOld 条目会滞留栈底；
        // Finalizer 在成功与异常路径均恰执行一次（绝不可与 Postfix 并存，否则双弹栈），并原样回传 __exception。
        [HarmonyPatch(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(uint) })]
        [HarmonyFinalizer]
        private static Exception Finalizer_SetDirectU32(GasGrid __instance, int index, Exception __exception)
        {
            if (!Gate.CanUse(State)) return __exception;
            PopAndApply(__instance, index);
            return __exception;
        }

        // ── 补丁 3：叶写者 SetDirect(Int32,Byte×4)（位组装写点）──
        [HarmonyPatch(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(byte), typeof(byte), typeof(byte), typeof(byte) })]
        private static void Prefix_SetDirectBytes(GasGrid __instance, int index)
        {
            if (!Gate.CanUse(State)) return;
            PushOld(__instance, index);
        }

        [HarmonyPatch(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(byte), typeof(byte), typeof(byte), typeof(byte) })]
        [HarmonyFinalizer]
        private static Exception Finalizer_SetDirectBytes(GasGrid __instance, int index, Exception __exception)
        {
            if (!Gate.CanUse(State)) return __exception;
            PopAndApply(__instance, index);
            return __exception;
        }

        // ── 补丁 4：叶写者 ClearCellUnsafe(IntVec3)（写 0）──
        [HarmonyPatch(typeof(GasGrid), "ClearCellUnsafe", new Type[] { typeof(IntVec3) })]
        private static void Prefix_ClearCellUnsafe(GasGrid __instance, IntVec3 cell)
        {
            if (!Gate.CanUse(State)) return;
            PushOld(__instance, IndexOf(__instance, cell));
        }

        [HarmonyPatch(typeof(GasGrid), "ClearCellUnsafe", new Type[] { typeof(IntVec3) })]
        [HarmonyFinalizer]
        private static Exception Finalizer_ClearCellUnsafe(GasGrid __instance, IntVec3 cell, Exception __exception)
        {
            if (!Gate.CanUse(State)) return __exception;
            PopAndApply(__instance, IndexOf(__instance, cell));
            return __exception;
        }

        // ── 补丁 5：叶写者 Debug_ClearAll()（整表写 0 ⇒ 计数归零）──
        [HarmonyPatch(typeof(GasGrid), "Debug_ClearAll", new Type[0])]
        private static void Postfix_DebugClearAll(GasGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                GasState st = StateOf(__instance);
                if (st == null) return;
                uint[] arr = GasDensityOf(__instance);
                if (arr == null) { st.Doubt = true; doubtEvents++; return; }
                Recompute(st, arr);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.Debug_ClearAll 后置/" + Gate.Desc(e));
            }
        }

        // ── 补丁 6：Notify_ThingSpawned（**第 5 个叶写者**：多格「写 0」面）──
        
        
        
        
        
        
        
        
        //   ⇒ 本模块必须一并处理：漏记 ⇒ 计数器偏大 ⇒ 门控多扫全图（安全方向），但会与
        //     「真实非零格数」永久漂移 ⇒ 能失败的检验③会 FAIL ⇒ 故按前值/后值逐格计入。
        //   ⇒ 判定只依据**数组实际前后值**（不复制宿主的 Fillage/AnyGasAt 判定语义）：
        //     前缀记录「宿主会清零的格 + 其旧值」，后缀逐格比对实际新值，旧≠0 且 新==0 ⇒ 计数减 1。
        [HarmonyPatch(typeof(GasGrid), "Notify_ThingSpawned", new Type[] { typeof(Thing) })]
        private static void Prefix_NotifyThingSpawned(GasGrid __instance, Thing thing)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                GasState st = StateOf(__instance);
                if (st == null || thing == null) return;
                uint[] arr = GasDensityOf(__instance);
                if (arr == null) { st.Doubt = true; doubtEvents++; return; }
                if (!ReferenceEquals(arr, st.ArrayRef)) Recompute(st, arr);
                st.PendingCells.Clear();
                Map map = dMapRef == null ? null : dMapRef(__instance); // TB-136：直读委托
                if (map == null) { st.Doubt = true; doubtEvents++; return; }
                if (!thing.Spawned) return;
                ThingDef def = thing.def;
                if (def == null || def.Fillage != FillCategory.Full) return;   // 宿主只处理 FillCategory.Full
                CellRect rect = GenAdj.OccupiedRect(thing);
                foreach (IntVec3 cell in rect)
                {
                    if (!__instance.AnyGasAt(cell)) continue;                  // 宿主只清有气的格
                    int idx = CellIndicesUtility.CellToIndex(cell, map.Size.x);
                    if (idx < 0 || idx >= arr.Length) { st.Doubt = true; doubtEvents++; continue; }
                    st.PendingCells.Add(new KeyValuePair<int, uint>(idx, arr[idx]));
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.Notify_ThingSpawned 前缀/" + Gate.Desc(e));
            }
        }

        [HarmonyPatch(typeof(GasGrid), "Notify_ThingSpawned", new Type[] { typeof(Thing) })]
        private static void Postfix_NotifyThingSpawned(GasGrid __instance, Thing thing)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                GasState st = StateOf(__instance);
                if (st == null) return;
                if (st.PendingCells.Count == 0) return;
                uint[] arr = GasDensityOf(__instance);
                if (arr == null) { st.Doubt = true; doubtEvents++; st.PendingCells.Clear(); return; }
                if (!ReferenceEquals(arr, st.ArrayRef)) Recompute(st, arr);
                for (int i = 0; i < st.PendingCells.Count; i++)
                {
                    int idx = st.PendingCells[i].Key;
                    uint old = st.PendingCells[i].Value;
                    if (idx < 0 || idx >= arr.Length) { st.Doubt = true; doubtEvents++; continue; }
                    uint neu = arr[idx];
                    if (old != 0u && neu == 0u)
                    {
                        st.NonZeroCount--;
                        if (st.NonZeroCount < 0) { st.NonZeroCount = 0; st.Doubt = true; doubtEvents++; }
                    }
                }
                st.PendingCells.Clear();
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.Notify_ThingSpawned 后缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 7：ExposeData（读档后一次性重算）──
        [HarmonyPatch(typeof(GasGrid), "ExposeData", new Type[0])]
        private static void Postfix_ExposeData(GasGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                GasState st = StateOf(__instance);
                if (st == null) return;
                uint[] arr = GasDensityOf(__instance);
                if (arr == null) { st.Doubt = true; doubtEvents++; return; }
                Recompute(st, arr);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7002.ExposeData 后置/" + Gate.Desc(e));
            }
        }

        private static int IndexOf(GasGrid g, IntVec3 cell)
        {
            Map map = (g == null || dMapRef == null) ? null : dMapRef(g); // TB-136：直读委托
            if (map == null) return -1;
            return CellIndicesUtility.CellToIndex(cell, map.Size.x);
        }

        // ── Validate：锚点断言 + 写点闭包机检；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7002要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7002仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 7)
                return "G7002 anchor fail: Targets()=" + tg.Length + "，要求7（RecalculateEverHadGas / SetDirect×2 / ClearCellUnsafe / Debug_ClearAll / ExposeData / Notify_ThingSpawned）";
            if (!EnsureResolved()) return "G7002 anchor fail: " + resolveDiagnostic + "，Block.";
            if (dGasDensity == null || wAnyGasEverAdded == null || dMapRef == null)
                return "G7002 anchor fail: FieldRefAccess 强类型委托未构造（TB-136），Block.";

            if (S062IlScan.CodeSize(mRecalculate) != CsRecalculate)
                return "G7002 anchor fail: RecalculateEverHadGas codeSize=" + S062IlScan.CodeSize(mRecalculate) + "，要求" + CsRecalculate + "，Block.";
            if (S062IlScan.CodeSize(mSetDirectU32) != CsSetDirectU32)
                return "G7002 anchor fail: SetDirect(Int32,UInt32) codeSize=" + S062IlScan.CodeSize(mSetDirectU32) + "，要求" + CsSetDirectU32 + "，Block.";
            if (S062IlScan.CodeSize(mSetDirectBytes) != CsSetDirectBytes)
                return "G7002 anchor fail: SetDirect(Int32,Byte×4) codeSize=" + S062IlScan.CodeSize(mSetDirectBytes) + "，要求" + CsSetDirectBytes + "，Block.";
            if (S062IlScan.CodeSize(mClearCellUnsafe) != CsClearCellUnsafe)
                return "G7002 anchor fail: ClearCellUnsafe codeSize=" + S062IlScan.CodeSize(mClearCellUnsafe) + "，要求" + CsClearCellUnsafe + "，Block.";
            if (S062IlScan.CodeSize(mDebugClearAll) != CsDebugClearAll)
                return "G7002 anchor fail: Debug_ClearAll codeSize=" + S062IlScan.CodeSize(mDebugClearAll) + "，要求" + CsDebugClearAll + "，Block.";
            if (S062IlScan.CodeSize(mExposeData) != CsExposeData)
                return "G7002 anchor fail: ExposeData codeSize=" + S062IlScan.CodeSize(mExposeData) + "，要求" + CsExposeData + "，Block.";
            if (S062IlScan.CodeSize(mNotifyThingSpawned) != CsNotifyThingSpawned)
                return "G7002 anchor fail: Notify_ThingSpawned codeSize=" + S062IlScan.CodeSize(mNotifyThingSpawned) + "，要求" + CsNotifyThingSpawned + "，Block.";

            
            if (S062IlScan.CountOp(mRecalculate, "ldelem.u4") != 1)
                return "G7002 anchor fail: RecalculateEverHadGas 体内 ldelem.u4=" + S062IlScan.CountOp(mRecalculate, "ldelem.u4") + "，要求1（扫描本体变了），Block.";

            
            if (S062IlScan.CountOp(mSetDirectU32, "stelem.i4") != 1)
                return "G7002 anchor fail: SetDirect(Int32,UInt32) 体内 stelem.i4≠1，Block.";
            if (S062IlScan.CountOp(mSetDirectBytes, "stelem.i4") != 1)
                return "G7002 anchor fail: SetDirect(Int32,Byte×4) 体内 stelem.i4≠1，Block.";
            if (S062IlScan.CountOp(mClearCellUnsafe, "stelem.i4") != 1)
                return "G7002 anchor fail: ClearCellUnsafe 体内 stelem.i4≠1，Block.";
            if (S062IlScan.CountOp(mDebugClearAll, "stelem.i4") != 1)
                return "G7002 anchor fail: Debug_ClearAll 体内 stelem.i4≠1，Block.";
            if (S062IlScan.CountOp(mNotifyThingSpawned, "stelem.i4") != 1)
                return "G7002 anchor fail: Notify_ThingSpawned 体内 stelem.i4≠1（多格写 0 面变了），Block.";
            if (S062IlScan.CountCall(mNotifyThingSpawned, "get_Fillage", "ThingDef") != 1)
                return "G7002 anchor fail: Notify_ThingSpawned 体内 get_Fillage≠1（FillCategory.Full 门变了），Block.";
            if (S062IlScan.CountCall(mNotifyThingSpawned, "AnyGasAt", "GasGrid") < 1)
                return "G7002 anchor fail: Notify_ThingSpawned 体内无 AnyGasAt 判定（只清有气格的语义变了），Block.";

            // 写点闭包机检：GasGrid 本体 + 其嵌套显示类里，所有对 gasDensity 的元素写点必须落在
            // 「5 个已登记叶写者」∪「ExposeData 的读档 setter 闭包」之内（合计 **6 个写点**）；出现任何未登记写点 ⇒ Block。
            List<MethodBase> writers;
            string why;
            writers = FindGasDensityWriters(out why);
            if (writers == null) return "G7002 anchor fail: 写点闭包扫描失败：" + why + "，Block.";
            List<MethodBase> allowed = new List<MethodBase>();
            allowed.Add(mSetDirectU32);
            allowed.Add(mSetDirectBytes);
            allowed.Add(mClearCellUnsafe);
            allowed.Add(mDebugClearAll);
            allowed.Add(mNotifyThingSpawned);
            for (int i = 0; i < writers.Count; i++)
            {
                MethodBase w = writers[i];
                bool ok = false;
                for (int j = 0; j < allowed.Count; j++) if (allowed[j] == w) { ok = true; break; }
                if (!ok && IsExposeDataSetter(w)) ok = true;
                if (!ok)
                    return "G7002 anchor fail: 出现未登记的 gasDensity 写点 " + Describe(w) + "，Block.";
            }
            for (int j = 0; j < allowed.Count; j++)
            {
                bool found = false;
                for (int i = 0; i < writers.Count; i++) if (writers[i] == allowed[j]) { found = true; break; }
                if (!found)
                    return "G7002 anchor fail: 已登记叶写者 " + Describe(allowed[j]) + " 未在写点集合中（形状变了），Block.";
            }

            // 负对照：编造成员名必须解析不到（判据空转检测）。
            if (AccessTools.Method(typeof(GasGrid), SyntheticMember, new Type[0]) != null)
                return "G7002 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        private static bool IsExposeDataSetter(MethodBase mb)
        {
            MethodInfo mi = mb as MethodInfo;
            if (mi == null) return false;
            Type dt = mi.DeclaringType;
            if (dt == null) return false;
            // ⚠ 两种形态都必须接受（1.7 实测命中的是**本体**形态）：
            //   (1) 声明类型**就是** Verse.GasGrid —— C# 给「不捕获局部变量的 lambda」生成的闭包
            //       就是**外层类的实例方法**（名字 <ExposeData>b__50_1），其 DeclaringType == GasGrid，
            //       而 typeof(GasGrid).DeclaringType 是 null（GasGrid 是顶层类型）
            //       ⇒ 初版只判 (2) ⇒ 把 (1) 误判成「未登记写点」⇒ 真加载器 Block（2026-11-14 复验）。
            //   (2) 声明类型是 Verse.GasGrid 的**嵌套显示类**（捕获局部变量的 lambda）。
            // 护栏强度不变：名称前缀 <ExposeData> ＋ 参数签名 (IntVec3,uint) ＋ 声明类型属于 GasGrid 本体或其嵌套类，
            //   三条须**同时**成立才算「已登记的读档 setter」；穷举判据未放宽。
            bool onGasGridBody = (dt == typeof(GasGrid));
            bool inGasGridNested = (dt.DeclaringType == typeof(GasGrid));
            if (!onGasGridBody && !inGasGridNested) return false;
            if (!mi.Name.StartsWith("<ExposeData>", StringComparison.Ordinal)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 2 && ps[0].ParameterType == typeof(IntVec3) && ps[1].ParameterType == typeof(uint);
        }

        private static string Describe(MethodBase mb)
        {
            if (mb == null) return "(null)";
            MethodInfo mi = mb as MethodInfo;
            if (mi == null) return mb.Name;
            ParameterInfo[] pars = mi.GetParameters();
            string[] names = new string[pars.Length];
            for (int i = 0; i < names.Length; i++) names[i] = pars[i].ParameterType.Name;
            return (mi.DeclaringType != null ? mi.DeclaringType.FullName : "?") + "::" + mi.Name + "(" + string.Join(",", names) + ")";
        }

        /// <summary>扫描 GasGrid 本体及其嵌套显示类，找出会写入 gasDensity 元素的所有方法。</summary>
        private static List<MethodBase> FindGasDensityWriters(out string why)
        {
            why = null;
            var res = new List<MethodBase>();
            var types = new List<Type>();
            types.Add(typeof(GasGrid));
            Type[] nested = typeof(GasGrid).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++) types.Add(nested[i]);
            for (int t = 0; t < types.Count; t++)
            {
                MethodInfo[] all = types[t].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    List<S062IlScan.Ins> body; string err;
                    if (!S062IlScan.TryDecode(all[i], out body, out err))
                    {
                        why = "IL 解码失败 " + Describe(all[i]) + "：" + err;
                        return null;
                    }
                    if (WritesGasDensity(body)) res.Add(all[i]);
                }
            }
            return res;
        }

        
        private static bool WritesGasDensity(List<S062IlScan.Ins> body)
        {
            for (int i = 0; i < body.Count; i++)
            {
                string op = body[i].Op.Name;
                bool store = op.StartsWith("stelem", StringComparison.Ordinal);
                bool arrayCall = false;
                if (!store && (op == "call" || op == "callvirt"))
                {
                    MethodBase mb = body[i].Operand as MethodBase;
                    if (mb != null && mb.DeclaringType == typeof(Array) &&
                        (mb.Name == "Clear" || mb.Name == "Copy"))
                        arrayCall = true;
                }
                if (!store && !arrayCall) continue;
                for (int j = i - 1; j >= 0 && j >= i - 16; j--)
                {
                    FieldInfo fi = body[j].Operand as FieldInfo;
                    if (fi == null) continue;
                    if (fi.Name == "gasDensity" && fi.DeclaringType == typeof(GasGrid)) return true;
                }
            }
            return false;
        }

        public static void Clear()
        {
            writeEvents = recomputes = fallbacks = faults = doubtEvents = 0;
        }

        public static string Diagnostics()
        {
            return "G7002 写点事件=" + writeEvents + "｜整表重算=" + recomputes + "｜退回原体=" + fallbacks +
                   "｜疑态=" + doubtEvents + "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7002 写点事件=" + writeEvents + "｜整表重算=" + recomputes + "｜退回原体=" + fallbacks +
                   "｜疑态=" + doubtEvents + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 能失败的检验用读数（供外部验证）──
        /// <summary>返回该 GasGrid 的真实非零格数（直接扫数组）。</summary>
        public static int TrueNonZeroCount(GasGrid grid)
        {
            uint[] arr = GasDensityOf(grid);
            if (arr == null) return -1;
            int n = 0;
            for (int i = 0; i < arr.Length; i++) if (arr[i] != 0) n++;
            return n;
        }

        /// <summary>返回本模块维护的计数器值；-1 = 无该实例状态；-2 = 疑态（已放行原体）。</summary>
        public static int TrackedNonZeroCount(GasGrid grid)
        {
            if (grid == null) return -1;
            GasState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return -1;
            return st.Doubt ? -2 : st.NonZeroCount;
        }

        /// <summary>疑态读数：true = 计数器不可信（本模块已放行原体）。</summary>
        public static bool IsDoubt(GasGrid grid)
        {
            if (grid == null) return true;
            GasState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return true;
            return st.Doubt;
        }

        // 【需上层登记】（本模块不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行（形态同 G6996 那一行）：
        //     new ManifestRow("G7002", typeof(G7002), nameof(G7002.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7002.Bind"),
        //  2) build-17.rsp 追加行（带双引号绝对路径，形态同 G6995）：
        
        //  3) Core.cs 共存表：本模块无同靶（运行时全量机械闸读数：6 个目标方法的同靶模块均为空）。
        

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7002);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(GasGrid), "RecalculateEverHadGas", new Type[0]);
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_RecalculateEverHadGas", BF)));
            MethodBase t1 = AccessTools.Method(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(uint) });
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("Prefix_SetDirectU32", BF)), finalizer: new HarmonyMethod(self.GetMethod("Finalizer_SetDirectU32", BF)));
            MethodBase t2 = AccessTools.Method(typeof(GasGrid), "SetDirect", new Type[] { typeof(int), typeof(byte), typeof(byte), typeof(byte), typeof(byte) });
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("Prefix_SetDirectBytes", BF)), finalizer: new HarmonyMethod(self.GetMethod("Finalizer_SetDirectBytes", BF)));
            MethodBase t3 = AccessTools.Method(typeof(GasGrid), "ClearCellUnsafe", new Type[] { typeof(IntVec3) });
            if (t3 != null) harmony.Patch(t3, prefix: new HarmonyMethod(self.GetMethod("Prefix_ClearCellUnsafe", BF)), finalizer: new HarmonyMethod(self.GetMethod("Finalizer_ClearCellUnsafe", BF)));
            MethodBase t4 = AccessTools.Method(typeof(GasGrid), "Debug_ClearAll", new Type[0]);
            if (t4 != null) harmony.Patch(t4, postfix: new HarmonyMethod(self.GetMethod("Postfix_DebugClearAll", BF)));
            MethodBase t5 = AccessTools.Method(typeof(GasGrid), "Notify_ThingSpawned", new Type[] { typeof(Thing) });
            if (t5 != null) harmony.Patch(t5, prefix: new HarmonyMethod(self.GetMethod("Prefix_NotifyThingSpawned", BF)), postfix: new HarmonyMethod(self.GetMethod("Postfix_NotifyThingSpawned", BF)));
            MethodBase t6 = AccessTools.Method(typeof(GasGrid), "ExposeData", new Type[0]);
            if (t6 != null) harmony.Patch(t6, postfix: new HarmonyMethod(self.GetMethod("Postfix_ExposeData", BF)));
        }
    }
}
