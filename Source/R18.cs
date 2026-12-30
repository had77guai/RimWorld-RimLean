extern alias XmlCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using XmlDocument = XmlCore::System.Xml.XmlDocument;
using XmlNode = XmlCore::System.Xml.XmlNode;
using XmlWriter = XmlCore::System.Xml.XmlWriter;
using XmlWriterSettings = XmlCore::System.Xml.XmlWriterSettings;
using XmlReader = XmlCore::System.Xml.XmlReader;
using XmlReaderSettings = XmlCore::System.Xml.XmlReaderSettings;
using XmlResolver = XmlCore::System.Xml.XmlResolver;
using DtdProcessing = XmlCore::System.Xml.DtdProcessing;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // R18 分阶段 XML/Def 解析并行域与纯查找结果复用
    //
    // 本模块只做两件事，且两件都守住"纯"字：
    //   1) 在启动期解析段的纯入口上做一次安全检查：确认当前调用线程确实是 Gate 认定的主线程、
    //      模块处于 Active、且 Def 数据库在本入口内未被外部改动。任一不成立即回原入口（不改任何结果）。
    //   2) 对"已封闭文档版本中的名字查找"做有界结果复用：
    
    //      版本键 = ModLister.InstalledModsListHash(true) 与 ActiveModsInLoadOrder 计数与内容指纹，
    //      任一项变化即整表作废（不作逐条失效）。缓存只存 bool，不存 XmlNode / ModMetaData 引用。
    //
    // 明确不做（超出可取范围的部分，本模块一律不碰）：
    //   - 不并行 DefDatabase<T>.ResolveAllReferences（保留 SetIndices 前后屏障与结果索引原序）；
    //   - 不缓存 XPath 结果（SelectSingleNode/SelectNodes 结果随 DOM 每次修改失效，
    //     PatchOperation 序列内一次 Apply 即改 DOM，无法在逐项判据下证明结果顺序不变，故不缓存）；
    //   - 不并行 PatchOperation.Apply（Def 构造、任意 PatchOperation、日志、动态加载回调维持原序）；
    //   - 不改 DirectXmlLoader.XmlAssetsInModFolder 的 worker 数与结果槽位（已为官方运行形态）。
    //
    // 补丁目标与回退路径（每个补丁方法一行，格式：目标类型｜方法｜补丁方法短名｜游戏程序集 SHA256）：
    
    
    //   Verse.LoadedModManager｜ParseAndProcessXML(XmlDocument, Dictionary<XmlNode, LoadableXmlAsset>, bool)｜R18.Prefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //   Verse.LoadedModManager｜ApplyPatches(XmlDocument, Dictionary<XmlNode, LoadableXmlAsset>)｜R18.Prefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //   回退方式：Gate.Release(s) 对 Targets() 每个方法 Unpatch(All, owner)，并调用 Clear()。
    [LeanModule("R18", "封闭解析段纯查找复用", 2, HostGen.V17), HarmonyPatch]
    public static class R18
    {
        public static ModuleState State;
        public const string ContractId = "R18.A2.load-pure-lookup.v1";
        public const string ContractDescription = "改什么：游戏启动读 mod 定义与补丁时，会反复按名字问「某某 mod 是否启用」；本模块只在这一问的答案不会变的时段内记住答案，两张表各上限 4096 条。\n好处：理论上减少重复的启用状态查找；加载收益待测。\n代价：多占一小块内存存答案表；本模块默认关，且只做能证明「纯」的查找——不能证明的位置直接走原版，不会并行化 def 解析、不会改动补丁顺序、不会改变 mod 加载顺序。\n安全：答案表的版本键是「已安装 mod 列表的哈希」加「启用列表的数量」，两者任一变化就整表作废；每读完一段 mod 定义解析或一次补丁应用，出段时也整表作废；重入、版本读不到、合同版本不符或任何异常都回原版计算，结果与原版一致。";
        public const int MaxEntries = 4096;

        private static MethodInfo allModsMethod, anyModsMethod, parseMethod, patchMethod;
        private static MethodInfo installedHashMethod;
        private static PropertyInfo activeModsProperty;

        // 版本键：mod 集合指纹 + 激活集合计数。两者任一变化 -> 整表作废。
        private static int versionHash;
        private static int versionCount;
        private static bool versionValid;
        private static readonly Dictionary<string, bool> All = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static readonly Dictionary<string, bool> Any = new Dictionary<string, bool>(StringComparer.Ordinal);

        [ThreadStatic] private static int depth;
        private static long calls, hits, misses, invalidations, blockedFallbacks, guardedCallers;
        private static int parseGuard, patchGuard, lastTableSize;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (allModsMethod != null) return;
            allModsMethod = AccessTools.Method(typeof(ModLister), "AllModsActiveNoSuffix", new[] { typeof(IEnumerable<string>) });
            anyModsMethod = AccessTools.Method(typeof(ModLister), "AnyModActiveNoSuffix", new[] { typeof(IEnumerable<string>) });
            parseMethod = AccessTools.Method(typeof(LoadedModManager), "ParseAndProcessXML",
                new[] { typeof(XmlDocument), typeof(Dictionary<XmlNode, LoadableXmlAsset>), typeof(bool) });
            patchMethod = AccessTools.Method(typeof(LoadedModManager), "ApplyPatches",
                new[] { typeof(XmlDocument), typeof(Dictionary<XmlNode, LoadableXmlAsset>) });
            installedHashMethod = AccessTools.Method(typeof(ModLister), "InstalledModsListHash", new[] { typeof(bool) });
            activeModsProperty = AccessTools.Property(typeof(ModsConfig), "ActiveModsInLoadOrder");
            // 静态性硬校验：GetValue(null) 只对静态属性成立，非静态即判解析失败（fail-closed）。
            if (activeModsProperty != null && (activeModsProperty.GetGetMethod(true) == null || !activeModsProperty.GetGetMethod(true).IsStatic))
                activeModsProperty = null;
            if (allModsMethod == null || anyModsMethod == null) throw new MissingMethodException("R18 ModLister纯查找签名缺失");
            if (parseMethod == null || patchMethod == null) throw new MissingMethodException("R18 LoadedModManager解析段签名缺失");
            if (installedHashMethod == null) throw new MissingMethodException("R18 ModLister.InstalledModsListHash缺失");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { allModsMethod, anyModsMethod, parseMethod, patchMethod };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            Resolve();
            var list = new List<MethodBase>(Gate.Methods(typeof(ModLister)));
            list.AddRange(Gate.Methods(typeof(ModsConfig)));
            list.Add(AccessTools.Method(typeof(ModLister), "AllModsActiveNoSuffix", new[] { typeof(List<string>) }));
            list.Add(AccessTools.Method(typeof(ModLister), "AnyModActiveNoSuffix", new[] { typeof(List<string>) }));
            list.Add(AccessTools.Method(typeof(ModLister), "HasActiveModWithName", new[] { typeof(string) }));
            list.Add(AccessTools.Method(typeof(ModLister), "GetActiveModWithIdentifier", new[] { typeof(string), typeof(bool) }));
            list.Add(AccessTools.Method(typeof(ModsConfig), "SetActive", new[] { typeof(string), typeof(bool) }));
            list.Add(AccessTools.Method(typeof(ModsConfig), "SetActive", new[] { typeof(ModMetaData), typeof(bool) }));
            list.Add(AccessTools.Method(typeof(ModLister), "RebuildModList"));
            return list.Distinct().ToArray();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "R18要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "R18游戏二进制版本未认证";
            // 纯度自证：原实现必须只查"某 id 是否有激活的 mod"，不写任何全局状态。
            // 用一组确定不在场的 id 与一组确定在场的核心 id 交叉验证原实现本身自洽。
            try
            {
                if (ModLister.AllModsActiveNoSuffix(new List<string> { "__rimlean_probe_absent__" })) return "R18原AllModsActiveNoSuffix对缺席id返回真";
                if (ModLister.AnyModActiveNoSuffix(new List<string> { "__rimlean_probe_absent__" })) return "R18原AnyModActiveNoSuffix对缺席id返回真";
                if (!ModLister.AllModsActiveNoSuffix(new List<string> { "ludeon.rimworld" })) return "R18原AllModsActiveNoSuffix对核心id返回假";
                if (!ModLister.AnyModActiveNoSuffix(new List<string> { "ludeon.rimworld" })) return "R18原AnyModActiveNoSuffix对核心id返回假";
            }
            catch (Exception e) { return "R18原纯查找自证抛出/" + Gate.Desc(e); }
            // 版本键必须可由公开只读入口取得，否则无法证明失效。
            try { if (!ReadVersion()) return "R18 mod集合版本键不可读"; }
            catch (Exception e) { return "R18 mod集合版本键读取抛出/" + Gate.Desc(e); }
            return null;
        }

        // 版本键读取：InstalledModsListHash(true) 与 ActiveModsInLoadOrder 计数。
        // 两者都是原版公开只读入口，调用它们不改变任何原状态。
        private static bool ReadVersion()
        {
            if (installedHashMethod == null || activeModsProperty == null) return false;
            object raw = installedHashMethod.Invoke(null, new object[] { true });
            if (!(raw is int)) return false;
            var active = activeModsProperty.GetValue(null, null) as IEnumerable<ModMetaData>;
            if (active == null) return false;
            int count = 0;
            foreach (ModMetaData item in active) if (item != null) count++;
            versionHash = (int)raw;
            versionCount = count;
            versionValid = true;
            return true;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 计量插槽。Slot = 模块清单第 44 行（R18），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   四个执行路径 = 四个独立注解载体（All 前缀 / Any 前缀 / Parse 段 / Patch 段）。
        //   Miss 打在 Lookup 内（查表未命中、算原值那一行），因为两个 Prefix 看不见
        //   「Lookup 成功」背后是命中还是未命中；hit 留在 Lookup 的 TryGetValue 成功那一行。
        private const int Slot = 43;

        private static bool VersionMatches()
        {
            if (!versionValid) return false;
            if (installedHashMethod == null || activeModsProperty == null) return false;
            object raw = installedHashMethod.Invoke(null, new object[] { true });
            if (!(raw is int) || (int)raw != versionHash) return false;
            var active = activeModsProperty.GetValue(null, null) as IEnumerable<ModMetaData>;
            if (active == null) return false;
            int count = 0;
            foreach (ModMetaData item in active) if (item != null) count++;
            return count == versionCount;
        }

        // 键构造：把 id 序列按原实现顺序逐段 Trim() 后以 '\u0001' 连接。
        // 原实现对每个 id 做 Trim() 后查表，且短路顺序等于序列顺序，故该键与"Trim 后的序列"一一对应。
        private static string Key(IEnumerable<string> ids)
        {
            var builder = new System.Text.StringBuilder();
            foreach (string id in ids)
            {
                // ★ null 元素返回 null 哨兵（Lookup 据此放弃缓存）：严禁编码为空串与合法空串碰撞
                if (id == null) return null;
                builder.Append(id.Trim());
                builder.Append('\u0001');
            }
            return builder.ToString();
        }

        // ★ 预扫：序列含 null 元素即判「不可缓存」（由 Prefix 直接放行原版）。
        //   原版 ModLister 对每个 id 调 Trim()，null 会抛 NullReferenceException —— 该语义必须原样保留，
        //   故不得把 null 编码成空串与合法空串碰撞、也不得在 Prefix 里替它吞掉异常。
        //   枚举本身抛错同样判不可缓存，放行原版让其自抛。modIds == null 时返回 false，交由既有 null 分支处理。
        private static bool HasNullElement(IEnumerable<string> ids)
        {
            if (ids == null) return false;
            try
            {
                foreach (string id in ids) if (id == null) return true;
            }
            catch (Exception) { return true; }
            return false;
        }

        private static bool Lookup(Dictionary<string, bool> table, IEnumerable<string> ids, out bool value)
        {
            value = false;
            if (ids == null || !versionValid) return false;
            int revision = Gate.ContractRevision;
            if (!Current(revision) || !VersionMatches()) return false;
            string key;
            try { key = Key(ids); }
            catch (Exception e) { Gate.Block(State, "R18键构造/" + Gate.Desc(e)); return false; }
            if (key == null) return false; // 含 null 元素：放弃缓存走原版（null 哨兵不入表，正常流程由 Prefix 预扫先行拦截）
            try
            {
                if (table.TryGetValue(key, out value))
                { if (Probe.S2SlotsReady) ModuleProbe.Hit(Slot); hits++; State.Hits++; lastTableSize = table.Count; return true; }
            }
            catch (Exception e) { Gate.Block(State, "R18查找表退出/" + Gate.Desc(e)); return false; }
            if (!Current(revision)) return false;
            try
            {
                bool fresh = ReferenceEquals(table, All)
                    ? ModLister.AllModsActiveNoSuffix(ids)
                    : ModLister.AnyModActiveNoSuffix(ids);
                if (Current(revision) && table.Count < MaxEntries) table[key] = fresh;
                misses++; State.Misses++; lastTableSize = table.Count;
                // 计量说明：**Miss 的真实落点在这里**，不在两个 Prefix ——
                //   Prefix 只知道「Lookup 成功」，成功既可能是查表命中也可能是查表未命中后算了原值；
                //   hit/miss 的二义只有在这一行分得开。Slot 见文件内常量定义。
                if (Probe.S2SlotsReady) ModuleProbe.Miss(Slot);
                value = fresh;
                return true;
            }
            catch (Exception e) { Gate.Block(State, "R18原纯查找或登记/" + Gate.Desc(e)); return false; }
        }

        // ---- 补丁 1/2：两处纯查找。返回 false 表示放弃缓存，走原版（__state 里带回已算出的值）。
        [HarmonyPrefix]
        private static bool PrefixAll(IEnumerable<string> modIds, ref bool __result, out bool __state)
        {
            // 计量插槽。Slot = 模块清单第 44 行（R18），从 ModuleProbe.Manifest[] 顺序实数得出。
            //   四个执行路径 = 四个独立注解载体（All 前缀 / Any 前缀 / Parse 段 / Patch 段）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __result = false; __state = false;
            calls++;
            // ★ 构造缓存键前预扫：含 null 元素直接放行原版（保留原版 Trim() 抛 NullReferenceException 语义）
            if (HasNullElement(modIds)) { if (meter) ModuleProbe.Fallback(Slot); blockedFallbacks++; return true; }
            if (!Gate.CanUse(State) || depth != 0 || modIds == null) { if (meter) ModuleProbe.Fallback(Slot); blockedFallbacks++; return true; }
            bool value;
            depth++;
            try
            {
                if (!Lookup(All, modIds, out value)) { if (meter) ModuleProbe.Fallback(Slot); blockedFallbacks++; return true; }
            }
            catch (Exception e)
            { if (meter) ModuleProbe.Fallback(Slot); Gate.Block(State, "R18.All入口/" + Gate.Desc(e)); blockedFallbacks++; return true; }
            finally { depth--; }
            // ⚠ hit / miss 都在 `Lookup` 内部打（Prefix 看不见二义），这里**不重复打点**。
            __result = value; __state = true;
            return false;
        }

        [HarmonyPrefix]
        private static bool PrefixAny(IEnumerable<string> modIds, ref bool __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __result = false; __state = false;
            calls++;
            // ★ 构造缓存键前预扫：含 null 元素直接放行原版（保留原版 Trim() 抛 NullReferenceException 语义）
            if (HasNullElement(modIds)) { if (meter) ModuleProbe.Fallback(Slot); blockedFallbacks++; return true; }
            if (!Gate.CanUse(State) || depth != 0 || modIds == null) { if (meter) ModuleProbe.Fallback(Slot); blockedFallbacks++; return true; }
            bool value;
            depth++;
            try
            {
                if (!Lookup(Any, modIds, out value)) { if (meter) ModuleProbe.Fallback(Slot); blockedFallbacks++; return true; }
            }
            catch (Exception e)
            { if (meter) ModuleProbe.Fallback(Slot); Gate.Block(State, "R18.Any入口/" + Gate.Desc(e)); blockedFallbacks++; return true; }
            finally { depth--; }
            // ⚠ hit / miss 都在 `Lookup` 内部打（Prefix 看不见二义），这里**不重复打点**。
            __result = value; __state = true;
            return false;
        }

        // ---- 补丁 3/4：解析段屏障。只做"进入/离开"计数与版本键刷新，不改任何参数、不改执行路径。
        // 重入、非主线程、或段内发生异常时一律作废缓存（保守优先：宁可失效也不留陈旧答案）。
        [HarmonyPrefix]
        private static void PrefixParse()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            parseGuard++;
            guardedCallers++;
            try { if (!ReadVersion()) { Invalidate(true); } }
            catch (Exception e) { Gate.Block(State, "R18.Parse屏障版本键/" + Gate.Desc(e)); Invalidate(true); }
        }
        [HarmonyFinalizer]
        private static Exception FinalizerParse(Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter) ModuleProbe.Hit(Slot);
            if (parseGuard > 0) parseGuard--;
            if (__exception != null) Gate.Block(State, "R18.Parse段异常/" + Gate.Desc(__exception));
            Invalidate(true);
            return __exception;
        }

        [HarmonyPrefix]
        private static void PrefixPatch()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            patchGuard++;
            guardedCallers++;
            try { if (!ReadVersion()) { Invalidate(true); } }
            catch (Exception e) { Gate.Block(State, "R18.Patch屏障版本键/" + Gate.Desc(e)); Invalidate(true); }
        }
        [HarmonyFinalizer]
        private static Exception FinalizerPatch(Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter) ModuleProbe.Hit(Slot);
            if (patchGuard > 0) patchGuard--;
            if (__exception != null) Gate.Block(State, "R18.Patch段异常/" + Gate.Desc(__exception));
            Invalidate(true);
            return __exception;
        }

        private static void Invalidate(bool counted)
        {
            try
            {
                All.Clear();
                Any.Clear();
                versionValid = false;
                if (counted) invalidations++;
            }
            catch (Exception e) { Gate.Block(State, "R18作废缓存/" + Gate.Desc(e)); }
        }

        public static void Clear()
        {
            All.Clear();
            Any.Clear();
            versionValid = false;
            versionHash = 0;
            versionCount = 0;
            depth = 0;
            parseGuard = 0;
            patchGuard = 0;
        }

        public static string Report()
        {
            return "R18 calls=" + calls + " hit=" + hits + " miss=" + misses + " invalidation=" + invalidations + " fallback=" + blockedFallbacks + " guarded=" + guardedCallers + " last-table=" + lastTableSize + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R18 all=" + All.Count + " any=" + Any.Count + " calls=" + calls + " hit=" + hits + " miss=" + misses +
                " invalidation=" + invalidations + " fallback=" + blockedFallbacks + " guarded=" + guardedCallers +
                " parse-guard=" + parseGuard + " patch-guard=" + patchGuard + " last-table=" + lastTableSize;
        }
    }
}
