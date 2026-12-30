// ============================================================================
// G9265 · RimWorld.CompReportWorkSpeed::CompInspectStringExtra()
//   工作速度检视串：每次悬停检视整表扫描全部 StatDef x StatPart 置四个标志，再拼译文与设施标签
//   频率 ON_DEMAND


//

//   类型 RimWorld.CompReportWorkSpeed : Verse.ThingComp（tdPublic=True）
//     get_Props 返回 RimWorld.CompProperties_ReportWorkSpeed（public 实例）


//   CompProperties_ReportWorkSpeed.workSpeedStat：public 实例字段 RimWorld.StatDef

//   RimWorld.StatDef：public 实例字段 parts = List<RimWorld.StatPart>（fdPublic）；
//     get_Worker 返回 RimWorld.StatWorker（public 实例非虚）；
//     RimWorld.StatWorker.IsDisabledFor(Verse.Thing) 为 public virtual bool
//   Verse.DefDatabase<T0>::get_AllDefsListForReading 返回 System.Collections.Generic.List<T0>
//   RimWorld.StatUtility.GetStatOffsetFromList(List<RimWorld.StatModifier>, RimWorld.StatDef)

//     public 实例字段 List<RimWorld.StatModifier>

//   Verse.ThingComp.parent 为 public 实例字段 Verse.ThingWithComps

//     StatPart_WorkTableOutdoors.Applies(ThingDef, Map, IntVec3) 及 Applies(Thing) 两重载、
//     StatPart_WorkTableTemperature.Applies(Thing)（另有三参重载，本方法取一参重载）、
//     StatPart_WorkTableUnpowered.Applies(Thing)、StatPart_WorkTableRoomRole.Applies(Thing)
//   RimWorld.CompAffectedByFacilities.LinkedFacilitiesListForReading 为 public List<Verse.Thing>

//


//   flag/flag2/flag3/flag4 全表扫描：遍历 DefDatabase<StatDef>.AllDefsListForReading，
//     跳过 parts==null 或 Worker.IsDisabledFor(parent) 的 StatDef，其余 parts 按类型置位：
//       StatPart_WorkTableOutdoors|StatPart_Outdoors -> flag,     StatPart_WorkTableTemperature -> flag2,
//       StatPart_WorkTableUnpowered -> flag3,                     StatPart_WorkTableRoomRole -> flag4
//     （逐 part 的 if/else-if 链，一个 part 至多落一位）






//   四段译文按 num/flag5/flag6/flag7 依次追加到 text2（Outdoors/BadTemperature/NoPower/
//     NotInRoomRole，末段以 parent.def.building.workTableRoomRole.label 为翻译参数）；
//   设施段：comp=parent.GetComp<CompAffectedByFacilities>()，遍历 LinkedFacilitiesListForReading，
//     对 statOffsets.GetStatOffsetFromList(statDef)!=0 的设施把其 def.label 追加到 text2；

//

//   1) 影子索引：一次性全表扫描建成 Dictionary<StatDef,int> 位图（位定义同上 if/else-if 链）
//      与相关 StatDef 列表（位图非零者，预计个位数到十几项）。便宜版本戳 = AllDefs.Count、
//      首尾 StatDef 引用哈希、ModsConfig.ActiveModsInLoadOrder 的 PackageId 序列哈希、
//      StatDefOf.WorkTableWorkSpeedFactor 引用哈希；戳变才整表重建影子。
//   2) 每次 Prefix 只对相关列表现算 flag：逐项 Worker.IsDisabledFor(parent)（与原版同一谓词、
//      同一 parent 现态，不缓存该谓词结果），非禁用者位图 OR，即为原版四标志。
//   3) 终串缓存：ConditionalWeakTable<CompReportWorkSpeed, DynState> 按实例存上次原生终串，
//      键 = 影子版本、parent 与 parent.def 引用、statDef 引用、flag 四位、四段 Applies 结果、
//      LabelCap 显示文本、百分比显示串、activeLanguage/defaultLanguage 引用、CurrentCulture

//      跳过原方法；不等则放行，Postfix 以同一快照存入新终串。statBases==null 时不介入、
//      不缓存，原生直接返回 null（输出等价）。
//


//     变化会使终串改变，故增设施快照键，否则会回填缺设施标签的旧串。

//     而是全 StatDef parts 类型与 Worker.IsDisabledFor(parent) 的合取；按 ThingDef 缓存会把
//     随 parent 现态变化的禁用判定冻死。故改按 StatDef 位图 + 相关列表，IsDisabledFor 现算。

//     ActiveModsInLoadOrder），改以该加载序列的 PackageId 指纹代之，语义同为模组集合序列。

//     Ordinal 入键，加严不放宽；statBases==null 的 null 结果不缓存（放行原生即得同一 null）。
//
// ---- 严格等价论证 ---------------------------------------------------------
//   1 返回串逐字等：键覆盖终串的全部可变量（四标志由同一谓词同一现态现算、statDef 与声明
//     文本、GetStatValue 的显示串、四段 Applies 结果、四段译文的语言/文化/DevMode 维、
//     设施段逐项三元组），键同则逐项输入同则终串同；任一不等即全量回落原生构建。
//   2 无随机无存档：目标方法无 Rand、无 ExposeData；本模块只读宿主状态，不写宿主字段、
//     不改任何 def 集合（影子是自有字典与列表的派生只读快照）。
//   3 命中期不付全表扫描：只遍历相关列表并现算禁用谓词；GetStatValue 与四段 Applies 仍按
//     原版短路次序现算（第一段三参重载与其余三段单参重载与实际调用逐字对应）。
//   4 失败即回落：解析失败、成员缺失、设施属性为空、任何异常一律 return true 交还原生。
//
// ---- 覆盖边界（不夸大）----------------------------------------------------
//   省掉的是全 StatDef x StatPart 双重枚举（数百项 StatDef）、四段译文与拼接重建、设施段
//     文本重拼；命中期仍付相关列表的禁用判定、GetStatValue 求值、四段 Applies、百分比与

//     首尾引用、StatDefOf 引用）的情况下就地改写某 StatDef.parts 内容不在影子覆盖内——

// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9265", "工作速度检视字符串缓存", 2, HostGen.V17)]
    public static class G9265
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(772），四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 769;

        public const string ContractId = "G9265.CompReportWorkSpeed.InspectStringMemo.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompReportWorkSpeed::CompInspectStringExtra@0x0600A2DE"
            + "（实测：实例 virtual 无参返回 string / fat 头 codeSize 855 / token 逐字吻合）。"
            + "消除的成本：每次检视遍历全部 StatDef 并内层枚举 StatPart 置四标志、两段枚举器的构造与释放、"
            + "四段译文拼接与设施标签重拼。做法：Per-StatDef 影子位图加相关列表（版本戳不变期间不重扫），"
            + "每次只对相关 StatDef 现算禁用谓词得四标志；终串按实例缓存（ConditionalWeakTable），"
            + "键含四标志、statDef 引用与 LabelCap 文本、百分比显示串、四段 Applies 结果、语言/文化/DevMode、"
            + "设施快照三元组，全等才回填终串跳过原方法，不等放行并由 Postfix 存新终串；"
            + "statBases 为空时不介入。严格等价依据：四标志与原文同一谓词同一现态、键覆盖全部可变量、"
            + "被调面无 Rand 无存档写入；失败或异常一律回落原生执行。触发条件：检视面板读取工作速度说明（ON_DEMAND）。";

        private static MethodInfo targetMethod;
        private static FieldInfo statBasesField;
        private static FieldInfo workSpeedStatField;
        private static FieldInfo statDefOfField;
        private static FieldInfo languageField;
        private static MethodInfo appliesOutdoorsMethod;
        private static MethodInfo appliesTemperatureMethod;
        private static MethodInfo appliesUnpoweredMethod;
        private static MethodInfo appliesRoomRoleMethod;
        private static bool resolved;

        private sealed class DynState
        {
            public bool HasResult;
            public string Cached;
            public int ShadowVersion;
            public int Flags;
            public ThingWithComps ParentThing;
            public ThingDef ParentDef;
            public StatDef StatDefRef;
            public string LabelText;
            public string ShownText;
            public bool Num;
            public bool F5;
            public bool F6;
            public bool F7;
            public object Language;
            public object DefaultLanguage;
            public CultureInfo Culture;
            public bool DevMode;
            public ThingDef[] FacDefs;
            public bool[] FacIncluded;
            public string[] FacLabels;
            public int FacCount = -1;
        }

        private static readonly object syncLock = new object();
        private static readonly ConditionalWeakTable<CompReportWorkSpeed, DynState> Cache =
            new ConditionalWeakTable<CompReportWorkSpeed, DynState>();

        private static Dictionary<StatDef, int> shadowBits;
        private static List<StatDef> shadowRelevant;
        private static long shadowStamp;
        private static int shadowVersion;

        private static long hits;
        private static long misses;
        private static long stores;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，由 Validate 报缺失
            try
            {
                targetMethod = AccessTools.Method(typeof(CompReportWorkSpeed), "CompInspectStringExtra", Type.EmptyTypes, null);
                statBasesField = AccessTools.Field(typeof(ThingDef), "statBases");
                workSpeedStatField = AccessTools.Field(typeof(CompProperties_ReportWorkSpeed), "workSpeedStat");
                statDefOfField = AccessTools.Field(typeof(StatDefOf), "WorkTableWorkSpeedFactor");
                languageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                appliesOutdoorsMethod = AccessTools.Method(typeof(StatPart_WorkTableOutdoors), "Applies",
                    new Type[] { typeof(ThingDef), typeof(Map), typeof(IntVec3) }, null);
                appliesTemperatureMethod = AccessTools.Method(typeof(StatPart_WorkTableTemperature), "Applies",
                    new Type[] { typeof(Thing) }, null);
                appliesUnpoweredMethod = AccessTools.Method(typeof(StatPart_WorkTableUnpowered), "Applies",
                    new Type[] { typeof(Thing) }, null);
                appliesRoomRoleMethod = AccessTools.Method(typeof(StatPart_WorkTableRoomRole), "Applies",
                    new Type[] { typeof(Thing) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                statBasesField = null;
                workSpeedStatField = null;
                statDefOfField = null;
                languageField = null;
                appliesOutdoorsMethod = null;
                appliesTemperatureMethod = null;
                appliesUnpoweredMethod = null;
                appliesRoomRoleMethod = null;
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
            try
            {
                Resolve();
                if (harmony == null || targetMethod == null) return;
                MethodInfo pre = typeof(G9265).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo post = typeof(G9265).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (pre == null || post == null)
                {
                    guardedFallbacks++;
                    return;
                }
                harmony.Patch(targetMethod,
                    prefix: new HarmonyMethod(pre),
                    postfix: new HarmonyMethod(post));
            }
            catch (Exception)
            {
                guardedFallbacks++;
            }
        }

        // 便宜版本戳：模组序列指纹 + def 计数 + 首尾 def 引用 + StatDefOf 引用（常数级读取，不遍历 StatDef 的 parts）。
        private static long ComputeStamp()
        {
            unchecked
            {
                long h = 1469598103934665603L;
                List<StatDef> all = DefDatabase<StatDef>.AllDefsListForReading;
                int count = all == null ? 0 : all.Count;
                h = (h * 31) + count;
                if (all != null && all.Count > 0)
                {
                    h = (h * 31) + RuntimeHelpers.GetHashCode(all[0]);
                    h = (h * 31) + RuntimeHelpers.GetHashCode(all[all.Count - 1]);
                }
                IEnumerable<ModMetaData> mods = ModsConfig.ActiveModsInLoadOrder;
                int modCount = 0;
                if (mods != null)
                {
                    foreach (ModMetaData mod in mods)
                    {
                        modCount++;
                        string pid = mod == null ? null : mod.PackageId;
                        h = (h * 31) + (pid == null ? 0 : pid.GetHashCode());
                    }
                }
                h = (h * 31) + modCount;
                StatDef fallback = StatDefOf.WorkTableWorkSpeedFactor;
                h = (h * 31) + (fallback == null ? 0 : RuntimeHelpers.GetHashCode(fallback));
                return h;
            }
        }

        // 影子构建：与原版逐 item 的 if/else-if 类型链逐字同序，位定义即原版四标志的来源。
        private static void EnsureShadow(out int version)
        {
            long stamp = ComputeStamp();
            lock (syncLock)
            {
                if (shadowRelevant != null && stamp == shadowStamp)
                {
                    version = shadowVersion;
                    return;
                }
                Dictionary<StatDef, int> bits = new Dictionary<StatDef, int>();
                List<StatDef> relevant = new List<StatDef>();
                List<StatDef> all = DefDatabase<StatDef>.AllDefsListForReading;
                if (all != null)
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        StatDef sd = all[i];
                        if (sd == null || sd.parts == null) continue;
                        int b = 0;
                        List<StatPart> parts = sd.parts;
                        for (int j = 0; j < parts.Count; j++)
                        {
                            StatPart part = parts[j];
                            if (part == null) continue;
                            if (part is StatPart_WorkTableOutdoors || part is StatPart_Outdoors) b |= 1;
                            else if (part is StatPart_WorkTableTemperature) b |= 2;
                            else if (part is StatPart_WorkTableUnpowered) b |= 4;
                            else if (part is StatPart_WorkTableRoomRole) b |= 8;
                        }
                        if (b != 0)
                        {
                            bits[sd] = b;
                            relevant.Add(sd);
                        }
                    }
                }
                shadowBits = bits;
                shadowRelevant = relevant;
                shadowStamp = stamp;
                shadowVersion++;
                version = shadowVersion;
            }
        }

        // 四标志现算：只遍历相关列表，逐项以原版同一谓词和同一 parent 现态判定（禁用结果不缓存）。
        private static int ComputeFlags(ThingWithComps parent)
        {
            List<StatDef> relevant = shadowRelevant;
            Dictionary<StatDef, int> bits = shadowBits;
            if (relevant == null || bits == null)
                throw new InvalidOperationException("G9265 shadow not built");
            int flags = 0;
            for (int i = 0; i < relevant.Count; i++)
            {
                StatDef sd = relevant[i];
                StatWorker worker = sd.Worker;
                if (worker == null)
                    throw new InvalidOperationException("G9265 worker missing");
                if (worker.IsDisabledFor(parent)) continue;
                int b;
                if (bits.TryGetValue(sd, out b)) flags |= b;
            }
            return flags;
        }

        private static DynState GetEntry(CompReportWorkSpeed instance)
        {
            DynState entry;
            if (Cache.TryGetValue(instance, out entry)) return entry;
            lock (syncLock)
            {
                if (!Cache.TryGetValue(instance, out entry))
                {
                    entry = new DynState();
                    Cache.Add(instance, entry);
                }
            }
            return entry;
        }

        private static bool Prefix(CompReportWorkSpeed __instance, ref string __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            
            // 命中、任一前置守卫、异常三类情况都为 false，Postfix 不会写入错键终串。
            __state = false;
if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (__instance == null || targetMethod == null || statBasesField == null)
                {
                    guardedFallbacks++;
                    return true;
                }
                ThingWithComps parent = __instance.parent;
                if (parent == null)
                {
                    guardedFallbacks++;
                    return true;
                }
                ThingDef parentDef = parent.def;
                if (parentDef == null) return true;
                // 与原版同一早退：statBases 为空原生返回 null，本模块不介入也不缓存 null。
                if (statBasesField.GetValue(parentDef) == null) return true;
                CompProperties_ReportWorkSpeed props = __instance.Props;
                if (props == null) return true;
                StatDef statDef = props.workSpeedStat;
                if (statDef == null) statDef = StatDefOf.WorkTableWorkSpeedFactor;
                if (statDef == null) return true;

                int shadowVer;
                EnsureShadow(out shadowVer);
                int flags = ComputeFlags(parent);

                float statValue = parent.GetStatValue(statDef);
                string shown = statValue.ToStringPercent();
                string labelText = statDef.LabelCap.ToString();

                bool num = (flags & 1) != 0 && StatPart_WorkTableOutdoors.Applies(parentDef, parent.Map, parent.Position);
                bool flag5 = (flags & 2) != 0 && StatPart_WorkTableTemperature.Applies(parent);
                bool flag6 = (flags & 4) != 0 && StatPart_WorkTableUnpowered.Applies(parent);
                bool flag7 = (flags & 8) != 0 && StatPart_WorkTableRoomRole.Applies(parent);

                // 设施快照先算进局部数组：中途异常时实例快照保持原样，绝不半更新。
                ThingDef[] facDefs = null;
                bool[] facIncluded = null;
                string[] facLabels = null;
                int facCount = 0;
                CompAffectedByFacilities facComp = parent.GetComp<CompAffectedByFacilities>();
                if (facComp != null)
                {
                    List<Thing> linked = facComp.LinkedFacilitiesListForReading;
                    if (linked == null)
                    {
                        guardedFallbacks++;
                        return true;
                    }
                    facCount = linked.Count;
                    if (facCount > 0)
                    {
                        facDefs = new ThingDef[facCount];
                        facIncluded = new bool[facCount];
                        facLabels = new string[facCount];
                        for (int i = 0; i < facCount; i++)
                        {
                            Thing facility = linked[i];
                            if (facility == null || facility.def == null)
                            {
                                guardedFallbacks++;
                                return true;
                            }
                            CompProperties_Facility facProps = facility.def.GetCompProperties<CompProperties_Facility>();
                            if (facProps == null || facProps.statOffsets == null)
                            {
                                guardedFallbacks++;
                                return true;
                            }
                            float offset = StatUtility.GetStatOffsetFromList(facProps.statOffsets, statDef);
                            facDefs[i] = facility.def;
                            facIncluded[i] = offset != 0f;
                            facLabels[i] = facility.def.label;
                        }
                    }
                }

                object language = LanguageDatabase.activeLanguage;
                object defaultLanguage = LanguageDatabase.defaultLanguage;
                CultureInfo culture = CultureInfo.CurrentCulture;
                bool devMode = Prefs.DevMode;

                DynState entry = GetEntry(__instance);
                lock (syncLock)
                {
                    bool same = entry.HasResult
                        && entry.ShadowVersion == shadowVer
                        && entry.Flags == flags
                        && object.ReferenceEquals(entry.ParentThing, parent)
                        && object.ReferenceEquals(entry.ParentDef, parentDef)
                        && object.ReferenceEquals(entry.StatDefRef, statDef)
                        && entry.Num == num
                        && entry.F5 == flag5
                        && entry.F6 == flag6
                        && entry.F7 == flag7
                        && string.Equals(entry.LabelText, labelText, StringComparison.Ordinal)
                        && string.Equals(entry.ShownText, shown, StringComparison.Ordinal)
                        && object.ReferenceEquals(entry.Language, language)
                        && object.ReferenceEquals(entry.DefaultLanguage, defaultLanguage)
                        && object.ReferenceEquals(entry.Culture, culture)
                        && entry.DevMode == devMode
                        && entry.FacCount == facCount;
                    if (same)
                    {
                        for (int i = 0; i < facCount; i++)
                        {
                            if (!object.ReferenceEquals(entry.FacDefs[i], facDefs[i])
                                || entry.FacIncluded[i] != facIncluded[i]
                                || !string.Equals(entry.FacLabels[i], facLabels[i], StringComparison.Ordinal))
                            {
                                same = false;
                                break;
                            }
                        }
                    }
                    if (same)
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        __result = entry.Cached;
                        return false;
                    }
                    // 快照换新但终值仍旧：先作废，由 Postfix 以本轮原生终串重新点亮；
                    // 原方法若抛异常 Postfix 不执行，下次必 miss 重算，绝不回填陈旧终串。
                    entry.ShadowVersion = shadowVer;
                    entry.Flags = flags;
                    entry.ParentThing = parent;
                    entry.ParentDef = parentDef;
                    entry.StatDefRef = statDef;
                    entry.LabelText = labelText;
                    entry.ShownText = shown;
                    entry.Num = num;
                    entry.F5 = flag5;
                    entry.F6 = flag6;
                    entry.F7 = flag7;
                    entry.Language = language;
                    entry.DefaultLanguage = defaultLanguage;
                    entry.Culture = culture;
                    entry.DevMode = devMode;
                    entry.FacDefs = facDefs;
                    entry.FacIncluded = facIncluded;
                    entry.FacLabels = facLabels;
                    entry.FacCount = facCount;
                    entry.Cached = null;
                    entry.HasResult = false;
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    __state = true;
                    return true;
                }
            }
            catch (Exception)
            {
                guardedFallbacks++;
                __state = false;
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        private static void Postfix(CompReportWorkSpeed __instance, bool __state, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!__state || __instance == null) return;
            try
            {
                if (__result == null) return;
                DynState entry = GetEntry(__instance);
                lock (syncLock)
                {
                    entry.Cached = __result;
                    entry.HasResult = true;
                    stores++;
                }
            }
            catch (Exception)
            {
                guardedFallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9265 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9265 目标方法缺失：CompReportWorkSpeed::CompInspectStringExtra()";
            if (t.DeclaringType != typeof(CompReportWorkSpeed))
                return "G9265 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9265 目标极性错误：实读 CompInspectStringExtra 为实例方法";
            if (t.ReturnType != typeof(string))
                return "G9265 目标返回类型异常：" + t.ReturnType.FullName + "，实读 System.String";
            if (t.GetParameters().Length != 0)
                return "G9265 目标形参异常：实读零形参";
            
            
            // 上方声明类型/极性/签名锁定；改归一化指纹校验（Gate.TryComputeNormalizedIlSha16），
            // 常量为 5041 实测真值（cs=855）。
            if (!Gate.TryComputeNormalizedIlSha16(t, out int normCs, out string normSha, out string normErr))
                return "G9265 目标归一化指纹计算失败：" + normErr;
            if (normCs != 855)
                return "G9265 目标 codeSize=" + normCs + "，要求 ...（宿主 IL 已漂移）";
            if (normSha != "cd4f1e387dec7f1a")
                return "G9265 目标归一化指纹=" + normSha + "，要求 cd4f1e387dec7f1a（宿主 IL 已漂移）";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9265 目标不在 Assembly-CSharp.dll";
            if (statBasesField == null)
                return "G9265 字段缺失：Verse.ThingDef.statBases";
            if (statBasesField.IsStatic)
                return "G9265 字段极性错误：statBases 当前为实例字段";
            if (workSpeedStatField == null)
                return "G9265 字段缺失：CompProperties_ReportWorkSpeed.workSpeedStat";
            if (workSpeedStatField.IsStatic || workSpeedStatField.FieldType != typeof(StatDef))
                return "G9265 workSpeedStat 字段异常：当前应为实例字段 StatDef";
            if (statDefOfField == null)
                return "G9265 字段缺失：StatDefOf.WorkTableWorkSpeedFactor";
            if (!statDefOfField.IsStatic || statDefOfField.FieldType != typeof(StatDef))
                return "G9265 WorkTableWorkSpeedFactor 字段异常：当前应为静态字段 StatDef";
            if (languageField == null)
                return "G9265 字段缺失：LanguageDatabase.activeLanguage";
            if (!languageField.IsStatic)
                return "G9265 字段极性错误：activeLanguage 当前为静态字段";
            if (languageField.FieldType != typeof(LoadedLanguage))
                return "G9265 activeLanguage 类型异常：" + languageField.FieldType.FullName + "，实读 Verse.LoadedLanguage";
            if (appliesOutdoorsMethod == null || !appliesOutdoorsMethod.IsStatic
                || appliesOutdoorsMethod.ReturnType != typeof(bool))
                return "G9265 成员缺失：StatPart_WorkTableOutdoors::Applies(ThingDef, Map, IntVec3)";
            if (appliesTemperatureMethod == null || !appliesTemperatureMethod.IsStatic
                || appliesTemperatureMethod.ReturnType != typeof(bool))
                return "G9265 成员缺失：StatPart_WorkTableTemperature::Applies(Thing)";
            if (appliesUnpoweredMethod == null || !appliesUnpoweredMethod.IsStatic
                || appliesUnpoweredMethod.ReturnType != typeof(bool))
                return "G9265 成员缺失：StatPart_WorkTableUnpowered::Applies(Thing)";
            if (appliesRoomRoleMethod == null || !appliesRoomRoleMethod.IsStatic
                || appliesRoomRoleMethod.ReturnType != typeof(bool))
                return "G9265 成员缺失：StatPart_WorkTableRoomRole::Applies(Thing)";

            string ilErr = CheckIlAnchors();
            if (ilErr != null) return ilErr;

            MethodInfo pre = AccessTools.Method(typeof(G9265), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9265 Prefix 方法缺失或签名异常";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3
                || pps[0].ParameterType != typeof(CompReportWorkSpeed) || pps[0].Name != "__instance"
                || pps[1].ParameterType != typeof(string).MakeByRefType() || pps[1].Name != "__result"
                || pps[2].ParameterType != typeof(bool).MakeByRefType() || pps[2].Name != "__state" || !pps[2].IsOut)
                return "G9265 Prefix 形参异常：须 (CompReportWorkSpeed __instance, ref string __result, out bool __state)";
            MethodInfo post = AccessTools.Method(typeof(G9265), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void))
                return "G9265 Postfix 方法缺失或签名异常";
            ParameterInfo[] qps = post.GetParameters();
            if (qps.Length != 4
                || qps[0].ParameterType != typeof(CompReportWorkSpeed) || qps[0].Name != "__instance"
                || qps[1].ParameterType != typeof(bool) || qps[1].Name != "__state"
                || qps[2].ParameterType != typeof(string).MakeByRefType() || qps[2].Name != "__result" || qps[3].ParameterType != typeof(bool) || qps[3].Name != "__runOriginal")
                return "G9265 Postfix 形参异常：须 (CompReportWorkSpeed __instance, bool __state, ref string __result, bool __runOriginal)";

            if (AccessTools.Method(typeof(CompReportWorkSpeed), "CompInspectStringExtra_G9265_FABRICATED", Type.EmptyTypes, null) != null)
                return "G9265 负对照失败：伪造方法名被解析到";
            return null;
        }

        
        // 配对来自方法体内部结构：全表读取与禁用判定同循环各一处、求值与显示格式各一处、
        
        private static string CheckIlAnchors()
        {
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null)
                    return "G9265 锚点失败：目标方法体缺失";
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0)
                    return "G9265 锚点失败：目标 IL 为空";
            int allDefs = 0, isDisabled = 0, statValue = 0, applies = 0, translate = 0;
            int percent = 0, labelCap = 0, linked = 0, statOffset = 0, propsGetter = 0;
            int specCalls = 0, statBasesLoads = 0, workSpeedLoads = 0;
            HashSet<Type> isinstTypes = new HashSet<Type>();
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = targetMethod.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (targetMethod.IsGenericMethod) _methodArgs = targetMethod.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(targetMethod, null, out _body) || _body == null || _body.Instructions == null)
                return "G9265 锚点失败：IL 扫描异常";
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                ushort op = _ins.OpCode;
                if (op != 0x28 && op != 0x6F && op != 0x7B && op != 0x75) continue;
                int token = _ins.Token;
                if (op == 0x28 || op == 0x6F)
                {
                    if (((token >> 24) & 0xFF) == 0x2B)
                    {
                        specCalls++;
                        continue;
                    }
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                    MethodBase mb = _member as MethodBase;
                    if (mb == null || mb.DeclaringType == null) continue;
                    Type dt = mb.DeclaringType;
                    string n = mb.Name;
                    if (n == "get_AllDefsListForReading") allDefs++;
                    else if (n == "IsDisabledFor" && dt == typeof(StatWorker)) isDisabled++;
                    else if (n == "GetStatValue" && dt == typeof(StatExtension)) statValue++;
                    else if (n == "Applies" && (dt == typeof(StatPart_WorkTableOutdoors)
                        || dt == typeof(StatPart_WorkTableTemperature)
                        || dt == typeof(StatPart_WorkTableUnpowered)
                        || dt == typeof(StatPart_WorkTableRoomRole))) applies++;
                    else if (n == "Translate" && (dt == typeof(Translator) || dt == typeof(TranslatorFormattedStringExtensions))) translate++;
                    else if (n == "ToStringPercent" && dt == typeof(GenText)) percent++;
                    else if (n == "get_LabelCap") labelCap++;
                    else if (n == "get_LinkedFacilitiesListForReading") linked++;
                    else if (n == "GetStatOffsetFromList" && dt == typeof(StatUtility)) statOffset++;
                    else if (n == "get_Props" && dt == typeof(CompReportWorkSpeed)) propsGetter++;
                }
                else if (op == 0x7B)
                {
                    MemberInfo _memberF; string _errF;
                    if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _memberF, out _errF)) continue;
                    FieldInfo fi = _memberF as FieldInfo;
                    if (fi == null || fi.DeclaringType == null) continue;
                    if (fi.Name == "statBases" && fi.DeclaringType.IsAssignableFrom(typeof(ThingDef))) statBasesLoads++;
                    else if (fi.Name == "workSpeedStat" && fi.DeclaringType == typeof(CompProperties_ReportWorkSpeed)) workSpeedLoads++;
                }
                else
                {
                    MemberInfo _memberT; string _errT;
                    if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _memberT, out _errT)) continue;
                    Type tt = _memberT as Type;
                    if (tt != null) isinstTypes.Add(tt);
                }
            }
                if (allDefs < 1 || isDisabled != allDefs)
                    return "G9265 锚点失败：AllDefs 读取 " + allDefs + " / IsDisabledFor " + isDisabled + " 不配对（全表扫描循环形态已漂移）";
                if (statValue != allDefs)
                    return "G9265 锚点失败：GetStatValue " + statValue + " != AllDefs 读取 " + allDefs + "（statDef 求值点已漂移）";
                if (applies < 4 || applies != translate)
                    return "G9265 锚点失败：Applies " + applies + " / Translate " + translate + " 不配对（四段条件译文形态已漂移）";
                if (percent != statValue || percent < 1)
                    return "G9265 锚点失败：ToStringPercent " + percent + " / GetStatValue " + statValue + " 不配对（百分比显示点已漂移）";
                if (labelCap < 1)
                    return "G9265 锚点失败：方法体内已无 LabelCap 读取（声明文本形态已漂移）";
                if (linked < 1 || linked != statOffset)
                    return "G9265 锚点失败：设施列表读取 " + linked + " / GetStatOffsetFromList " + statOffset + " 不配对（设施后缀段已漂移）";
                if (propsGetter < 1 || workSpeedLoads < 1)
                    return "G9265 锚点失败：Props 读取 " + propsGetter + " / workSpeedStat 读取 " + workSpeedLoads + "（statDef 解析形态已漂移）";
                if (statBasesLoads < 1)
                    return "G9265 锚点失败：方法体内已无 statBases 读取（空基早退形态已漂移）";
                if (specCalls < 1)
                    return "G9265 锚点失败：未识别到泛型被调（设施组件解析或插值格式化形态已漂移）";
                Type[] needTypes = new Type[]
                {
                    typeof(StatPart_WorkTableOutdoors), typeof(StatPart_Outdoors),
                    typeof(StatPart_WorkTableTemperature), typeof(StatPart_WorkTableUnpowered),
                    typeof(StatPart_WorkTableRoomRole)
                };
                for (int i = 0; i < needTypes.Length; i++)
                {
                    if (!isinstTypes.Contains(needTypes[i]))
                        return "G9265 锚点失败：isinst 类型缺失 " + needTypes[i].FullName + "（四标志类型链已漂移）";
                }
                return null;
            }
            catch (Exception)
            {
                return "G9265 锚点失败：IL 扫描异常";
            }
        }

        public static string Report()
        {
            return "G9265 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length
                + " shadowRelevant=" + (shadowRelevant == null ? -1 : shadowRelevant.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
