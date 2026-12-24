using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("R05", "可达性缓存失效普查", 2), HarmonyPatch]
    public static class R05
    {
        public static ModuleState State;
        public const string ContractId = "R05.A0.reachability-cache.v1";
        public const string ContractDescription = "改什么：统计可达性缓存的清表与查询次数，空表清表、非空清表、按角色清表、按敌对清表、相邻重复查询分别计数；可达性判断走原版代码，本模块不给可达性返回值下结论。\n好处：为失效合并这条路线提供可裁定的原始计数；本模块自身不承诺任何毫秒收益，开启只是量测。\n代价：每次清表与查询多一次计数与反射开销，默认关闭。\n安全：本模块只计数，不改任何返回值，可达性结果与原版逐次一致；可达性缓存对象与它的计数读取器都是公开成员，域外补丁能直接读到物理表长，代际替换无法证明没有陈旧读，因此本模块恒为只计数形态，并在设置页写明这一条原因；任一观察方法签名变化时按标准安全网停用并弹信说明。";

        private static Type cacheType;
        private static FieldInfo cacheField, cacheDictField;
        private static MethodInfo countGetter;
        private static MethodInfo clearCache, cacheClear, cachedResultFor, addCachedResult, clearFor, clearForHostile;

        private static long clearCacheCalls, clearCacheEmpty, clearCacheNonEmpty, clearedEntries;
        private static int maxClearedEntries;
        private static long realClearCalls, realClearedEntries;
        private static int maxRealCleared;
        private static long clearForCalls, clearForScanned, clearForRemoved;
        private static long clearHostileCalls, clearHostileScanned, clearHostileRemoved;
        private static long queries, repeatQueries, inserts;
        private static long lastQueryKey;
        
        private static bool measureOnly = true;
        private static bool hasLastQuery;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (cacheType != null) return;
            cacheType = typeof(ReachabilityCache);
            cacheField = AccessTools.Field(typeof(Reachability), "cache");
            cacheDictField = AccessTools.Field(cacheType, "cacheDict");
            countGetter = AccessTools.PropertyGetter(cacheType, "Count");
            clearCache = AccessTools.Method(typeof(Reachability), "ClearCache");
            cacheClear = AccessTools.Method(cacheType, "Clear");
            cachedResultFor = AccessTools.Method(cacheType, "CachedResultFor",
                new[] { typeof(District), typeof(District), typeof(TraverseParms) });
            addCachedResult = AccessTools.Method(cacheType, "AddCachedResult",
                new[] { typeof(District), typeof(District), typeof(TraverseParms), typeof(bool) });
            clearFor = AccessTools.Method(cacheType, "ClearFor", new[] { typeof(Pawn) });
            clearForHostile = AccessTools.Method(cacheType, "ClearForHostile", new[] { typeof(Thing) });
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { clearCache, cacheClear, cachedResultFor, addCachedResult, clearFor, clearForHostile };
        }

        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 六个目标、八个补丁：用显式 Install 逐个挂，不走类级 HarmonyPatch 的属性推断，
        // 避免 Harmony 对「多目标 + 多补丁」的属性配对规则出现歧义。
        public static void Install(Harmony harmony)
        {
            // ★ 计量分档常量。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 6 个目标共 8 个挂载点（Core.cs 中的模块分派互斥 ——
            
            //   类级 `[HarmonyPatch]` / `[HarmonyTargetMethods]` 是**死特性**）
            //   ⇒ 插桩点落在下面 8 个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            MethodBase[] m = Targets();
            harmony.Patch(m[0], prefix: Patch(nameof(ClearCachePrefix)));                       // Reachability.ClearCache
            harmony.Patch(m[1], prefix: Patch(nameof(CacheClearPrefix)));                       // ReachabilityCache.Clear
            harmony.Patch(m[2], prefix: Patch(nameof(CachedResultForPrefix)));                  // CachedResultFor
            harmony.Patch(m[3], prefix: Patch(nameof(AddCachedResultPrefix)));                  // AddCachedResult
            harmony.Patch(m[4], prefix: Patch(nameof(ClearForPrefix)),
                postfix: Patch(nameof(ClearForPostfix)));                                       // ClearFor
            harmony.Patch(m[5], prefix: Patch(nameof(ClearForHostilePrefix)),
                postfix: Patch(nameof(ClearForHostilePostfix)));                                // ClearForHostile
        }

        // ★ S2-2·B3-B 计量轴常量。Slot = manifest 行号 33（**从 Manifest[] 顺序实数得出**，非抄）。
        private const int Slot = 33;
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(typeof(R05).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        public static MethodBase[] Watches()
        { return Gate.Methods(typeof(Reachability), typeof(ReachabilityCache), typeof(ReachabilityUtility)); }

        
        // 游戏一旦改动它，本模块的降级理由与收益判定都要重算，所以这里宁可停模块也不能沿用旧结论。
        private static bool CallsCount(MethodBase method, MethodBase target)
        {
            if (method == null || target == null) return false;
            byte[] code;
            try
            {
                MethodBody body = method.GetMethodBody();
                code = body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception) { return false; }
            if (code == null) return false;
            Module module = method.Module;
            int token = target.MetadataToken;
            for (int i = 0; i < code.Length; i++)
            {
                byte op = code[i];
                if (op == 0x28 || op == 0x6F || op == 0x73)
                {
                    if (i + 4 >= code.Length) break;
                    int raw = code[i + 1] | (code[i + 2] << 8) | (code[i + 3] << 16) | (code[i + 4] << 24);
                    MethodBase callee;
                    try { callee = module.ResolveMethod(raw); }
                    catch (Exception) { continue; }
                    if (callee != null && callee.MetadataToken == token) return true;
                }
                else if (op == 0xFE)
                {
                    if (i + 5 >= code.Length) break;
                    int raw = code[i + 2] | (code[i + 3] << 8) | (code[i + 4] << 16) | (code[i + 5] << 24);
                    MethodBase callee;
                    try { callee = module.ResolveMethod(raw); }
                    catch (Exception) { continue; }
                    if (callee != null && callee.MetadataToken == token) return true;
                }
            }
            return false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R05要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R05游戏二进制版本未认证";
            if (clearCache == null || cacheClear == null || cachedResultFor == null ||
                addCachedResult == null || clearFor == null || clearForHostile == null)
                return "R05可达性缓存方法签名缺失";
            if (cacheField == null || cacheDictField == null || countGetter == null)
                return "R05可达性缓存字段缺失";
            if (!cacheDictField.IsPrivate) return "R05.cacheDict可见性不符，写口未封闭";
            if (!CallsCount(clearCache, countGetter))
                return "R05空表早退前提变化：ClearCache不再调Count，本模块降级理由需重算";
            // 决定性出口：代际替换的前提是读者/写者/Count 口全部封闭。ReachabilityCache 与 Count 都是
            // public，模块外（含任意第三方 Harmony 补丁）能直接读到物理表长；代际替换让 Count 报物理长度而
            // 逻辑上已全部作废，两种判定标准分叉。此处无法证明无陈旧读，故停用代际替换、走原 clear。
            //
            
            // 原实现在此 `return "R05观察口未封闭：..."` —— Count 口 public 是**稳定的源码事实**，
            // 不是运行时故障，因此在最基础环境里会恒定 Block 并恒定弹「能力自动降级」信。
            // 已裁定：连最基础环境都要降级的模块，是设计缺陷。
            // 改为：本模块退化为「只计量的测量器」——不挂载任何会改变行为的补丁，
            // 不发降级信，只把计数写进 Diagnostics，供后续代实测裁定。
            if (cacheType.IsPublic && countGetter.IsPublic)
            {
                measureOnly = true;
                if (State != null)
                {
                    State.Reason = "R05候测不成立：观察口未封闭（ReachabilityCache与Count均public），代际替换无法证明无陈旧读；本模块仅计量";
                    State.RefreshLabel();
                }
                return null;
            }
            measureOnly = false;
            return null;
        }

        private static ReachabilityCache CacheOf(Reachability reachability)
        {
            if (reachability == null || cacheField == null) return null;
            return cacheField.GetValue(reachability) as ReachabilityCache;
        }

        private static int CountOf(ReachabilityCache cache)
        {
            if (cache == null || countGetter == null) return 0;
            object value = countGetter.Invoke(cache, null);
            return value is int ? (int)value : 0;
        }

        // 相邻重复查询的判定键。只用于给「重复纯查询」计一个下界，从不参与可达性判断：
        // 键缺少 TraverseParms 全字段比对意味着漏计，漏计只让这个数偏小、作为下界成立，
        // 不会让可达性结果变错。
        private static long QueryKey(District a, District b, TraverseParms parms)
        {
            int x = a == null ? -1 : a.ID;
            int y = b == null ? -1 : b.ID;
            if (x > y) { int t = x; x = y; y = t; }
            long key = ((long)x << 32) | (uint)y;
            return unchecked(key * 31 + parms.GetHashCode());
        }

        [HarmonyPrefix]
        private static void ClearCachePrefix(Reachability __instance)
        {
            // ★ B3-B：守卫假⇒Fallback；空表早退（清不到东西）⇒Miss；非空清表⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                clearCacheCalls++;
                int count = CountOf(CacheOf(__instance));
                if (count <= 0) { clearCacheEmpty++; if (meter) ModuleProbe.Miss(Slot); return; }
                clearCacheNonEmpty++;
                clearedEntries += count;
                if (count > maxClearedEntries) maxClearedEntries = count;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R05.ClearCache/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        // 只在上游 Count>0 早退放行后才到得了这里，所以本点记到的一律是真实非空清表。
        [HarmonyPrefix]
        private static void CacheClearPrefix(ReachabilityCache __instance)
        {
            // ★ B3-B：守卫假⇒Fallback；真实清表⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                realClearCalls++;
                int count = CountOf(__instance);
                realClearedEntries += count;
                if (count > maxRealCleared) maxRealCleared = count;
                if (State != null) State.Misses++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R05.Clear/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPrefix]
        private static void ClearForPrefix(ReachabilityCache __instance, Pawn p, out int __state)
        {
            // ★ B3-B：守卫假⇒Fallback；成功起表并扫描⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = -1;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                int count = CountOf(__instance);
                __state = count;
                clearForCalls++;
                clearForScanned += count;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { __state = -1; Gate.Block(State, "R05.ClearFor/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPostfix]
        private static void ClearForPostfix(ReachabilityCache __instance, int __state)
        {
            // ★ B3-B：独立「每调用点」。`__state < 0` ⇔ 前缀未起表（守卫假 / 前缀抛异常）
            //   ⇒ 无差值可算 ⇒ Fallback；起表成功⇒算差值⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state < 0 || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try { clearForRemoved += __state - CountOf(__instance); if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { Gate.Block(State, "R05.ClearFor后计/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPrefix]
        private static void ClearForHostilePrefix(ReachabilityCache __instance, Thing hostileTo, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = -1;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                int count = CountOf(__instance);
                __state = count;
                clearHostileCalls++;
                clearHostileScanned += count;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { __state = -1; Gate.Block(State, "R05.ClearForHostile/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPostfix]
        private static void ClearForHostilePostfix(ReachabilityCache __instance, int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state < 0 || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try { clearHostileRemoved += __state - CountOf(__instance); if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { Gate.Block(State, "R05.ClearForHostile后计/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPrefix]
        private static void CachedResultForPrefix(District A, District B, TraverseParms traverseParams)
        {
            // ★ B3-B：守卫假⇒Fallback；与上一次同键（重复查询）⇒Hit；新键⇒Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                queries++;
                long key = QueryKey(A, B, traverseParams);
                if (hasLastQuery && lastQueryKey == key) { repeatQueries++; if (meter) ModuleProbe.Hit(Slot); }
                else if (meter) ModuleProbe.Miss(Slot);
                lastQueryKey = key; hasLastQuery = true;
            }
            catch (Exception e) { Gate.Block(State, "R05.CachedResultFor/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPrefix]
        private static void AddCachedResultPrefix(District A, District B, TraverseParms traverseParams, bool reachable)
        {
            // ★ B3-B：守卫假⇒Fallback；登记一条缓存写入⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try { inserts++; if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { Gate.Block(State, "R05.AddCachedResult/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        public static void Clear()
        {
            clearCacheCalls = 0; clearCacheEmpty = 0; clearCacheNonEmpty = 0; clearedEntries = 0;
            maxClearedEntries = 0; realClearCalls = 0; realClearedEntries = 0; maxRealCleared = 0;
            clearForCalls = 0; clearForScanned = 0; clearForRemoved = 0;
            clearHostileCalls = 0; clearHostileScanned = 0; clearHostileRemoved = 0;
            queries = 0; repeatQueries = 0; inserts = 0;
            lastQueryKey = 0; hasLastQuery = false;
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            return "R05 " + status + "｜模式=" + (measureOnly ? "只计量(候测不成立)" : "全计量") +
                "｜ClearCache调用=" + clearCacheCalls +
                "｜空表早退=" + clearCacheEmpty + "此项节省按0计" +
                "｜非空=" + clearCacheNonEmpty +
                "｜非空条目累计=" + clearedEntries +
                "｜非空单次最大=" + maxClearedEntries +
                "｜真实清表=" + realClearCalls +
                "｜清表条目累计=" + realClearedEntries +
                "｜单次最大条目=" + maxRealCleared +
                "｜按角色清=" + clearForCalls + " 扫描=" + clearForScanned + " 移除=" + clearForRemoved +
                "｜按敌对清=" + clearHostileCalls + " 扫描=" + clearHostileScanned + " 移除=" + clearHostileRemoved +
                "｜查询=" + queries +
                "｜相邻重复=" + repeatQueries +
                "｜写入=" + inserts;
        }

        public static string Report()
        {
            return "R05 ClearCache调用=" + clearCacheCalls + "｜空表早退=" + clearCacheEmpty + "｜非空=" + clearCacheNonEmpty + "｜非空条目累计=" + clearedEntries + "｜真实清表=" + realClearCalls + "｜清表条目累计=" + realClearedEntries + "｜按角色清=" + clearForCalls + " 扫描=" + clearForScanned + " 移除=" + clearForRemoved + "｜按敌对清=" + clearHostileCalls + " 扫描=" + clearHostileScanned + " 移除=" + clearHostileRemoved + "｜查询=" + queries + "｜相邻重复=" + repeatQueries + "｜写入=" + inserts + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
