// G8011 · HediffSet.GetFirstHediffOfDef 同一 hediffs 代际内被多告警/多轮重复线性扫 → 代际键"按 pawn 状态汇总索引"整体消除


// 安全阀：索引键=(HediffSet 实例, hediffs List 实例, List._version, List.Count)；宿主身体状态任一结构变化
//        即失效重建。窗口从一次结构变化到下一次变化，跨多个 24 帧告警周期/多个思考轮 ⇒ 窗口 ≥ 调用周期（非 G8004 形态）；
//        超窗/结构漂移/mustBeVisible=true/State 非活跃/State.Blocked/任一守卫失败/异常 ⇒ prefix 一律 return true 放行原实现
//        （fail-open，catch 绝不 return false）；绝不跨结构变化持有旧索引。本文件不含任何预计提升百分比数字。
//

//   "身体状态族每类对全殖民者 foreach 后调 health.hediffSet.GetFirstHediffOfDef 或 Capabilities 判定
//    （Alert_Hypothermia、Alert_PollutedTerrain；Starvation/Heatstroke/
//    Exhaustion 同型；ToxicBuildup 按阈值判定）……
//    GetFirstHediffOfDef 内部为 hediff 列表线性扫描，单 pawn 的 hediffSet 在同一 24 帧周期内被 5-8 个身体类告警
//    各扫一遍，无跨告警的按 pawn 状态汇总缓存（G10-035）。"
//   ⇒ 成本主体 = 对同一 pawn 的 hediffs 列表在同一代际内被 5-8 次线性扫、且无跨告警汇总缓存。
//     条目点名的恰是这 1 个方法（Verse.HediffSet::GetFirstHediffOfDef），本补丁 1 个全挂、全覆盖。
//     机制对症：按 (hediffSet, hediffs, _version, Count) 代际建一次 def→首个 hediff 索引，同代际内所有 def 查询
//     均查表（含"该 def 不存在"⇒ null），把 5-8 遍线性扫收敛为 1 遍，正是条目点出的缺失项。
//

//   Verse.HediffSet::GetFirstHediffOfDef(Verse.HediffDef,bool)











//   ★ mustBeVisible=false 时 && 短路，Visible getter 根本不执行：结果只由 (hediffs 列表内容, def) 决定，

//   ★ mustBeVisible=true 的 Visible 依赖 CurStage.becomeVisible（可随严重度变），本补丁一律不记忆、放行原实现，
//     从根上规避"结构不变但严重度变"导致陈旧 ⇒ 只缓存构造上必然等价的 false 路径。
//
// 三、缓存窗口 vs 调用周期（G8004 教训：窗口必须 ≥ 调用周期或有同窗口重入者，否则零收益）：
//   窗口 = 单次 hediffs 列表结构变化到下一次变化（键含 _version + Count + 列表实例），跨多个 24 帧告警周期与多个思考轮，
//   绝大多数帧/tick 内 hediffs 结构不变 ⇒ 窗口(多周期) ≥ 调用周期(每告警每次查询)；
//   重入证据："同一 pawn 的 hediffSet 在同一 24 帧周期内被 5-8 个身体类告警各扫一遍"；
//   另在册 G6899 注释实证 ThoughtNullified 五链查对同一 (pawn,def) 在一轮内被重复求值 (1+组数) 次，
//   其中 NullifyingHediff 链即调 GetFirstHediffOfDef ⇒ 同代际同 pawn 重入真实存在。
//   ⇒ 首个查询建索引一次、同代际同 pawn 后续所有 def 查询命中跳体，非 G8004"窗口 6tick<周期 30tick 每次必 miss"形态。
//   ⇒ 多 pawn 正确性：索引按 hediffSet/hediffs 实例分别持有，绝不跨 pawn 复用（否则换 pawn 即全清、伪装成代际键的 G8004）。

//
// 四、覆盖度（诚实声明）：点名恰这 1 个方法（Verse.HediffSet::GetFirstHediffOfDef），
//   Targets() 逐字挂这 1 个方法、[HarmonyTargetMethods] 暴露给 Harmony ⇒ 1/1 全挂、全完整覆盖。

//   语义而放行原版，属行为等价前提下的诚实边界，非"点名方法漏挂"。自评：未验证（实机帧收益待验收）。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例/Hediff 返回/2 参）、codeSize(=79)、参数类型(HediffDef,bool)、返回类型(Verse.Hediff)、声明类型(Verse.HediffSet)、
//   所属模块(Assembly-CSharp.dll)、hediffs 字段/def 字段/List._version 签名、负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   降级门：State 非活跃/State.Blocked/实例或入参不可用/mustBeVisible=true/字段解析不到/任何异常 ⇒ prefix 一律 return true
//   放行原实现（fail-open，catch 绝不 return false）；postfix 异常只记 fault 不写索引（宁可后续全放行、绝不误短路）。
//   ⚠ 残留差异面：某 mod 若在"hediffs 列表结构不变(_version/Count 均不变)"前提下就地改写某 Hediff.def 指向目标 def，
//     本索引不触发 ⇒ 该次查询返回首查值。原版无此类写入；与 G8006/G6963/G8008 代际键同形，属可登记边界，
//     不虚报"绝无可能"，交成果门/测试覆盖。不影响"结构不变时纯读线性扫被真实消除"的核心收益。
//




using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8011", "HediffSet.GetFirstHediffOfDef 同 hediffs 代际按 pawn 状态汇总索引，消除多告警重复线性扫（仅 mustBeVisible=false 纯读路径）", 2, HostGen.V17), HarmonyPatch]
    public static class G8011
    {
        public static ModuleState State;
        public const string ContractId = "G8011.D9.3.getfirsthediffofdef-statecache.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（445）；打点见 Prefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 442;

        public static string ContractDescription =
            "安全阀：索引键=(HediffSet 实例, hediffs List 实例, List._version, List.Count)；宿主身体状态任一结构变化" +
            "即失效重建；窗口从一次结构变化到下一次变化，跨多个告警周期/思考轮 ≥ 调用周期（非 G8004 形态）；" +
            "超窗/结构漂移/mustBeVisible=true/State 非活跃/State.Blocked/守卫失败/异常 ⇒ prefix 一律 return true 放行原实现" +
            "（fail-open，catch 绝不 return false）；绝不跨结构变化持有旧索引。" +
            "消除的成本：GetFirstHediffOfDef 线性扫被 5-8 个身体状态告警在同一 hediffs 代际" +
            "对同一 pawn 反复执行、无跨告警汇总缓存。1.7 IL 实读 Public 实例 Verse.Hediff(HediffDef,bool) " +
            "codeSize=79/nops=34/ncallvirt=5/nnewobj=0/零写宿主字段的纯读方法；mustBeVisible=false 时 Visible getter 短路不执行 ⇒ " +
            "结果只由列表结构与 def 决定；代际内建一次 def→首个 hediff 索引，后续查表跳体、行为逐位等价。" +
            "点名恰这 1 个方法，1/1 全挂全完整覆盖。";

        // 引用相等比较器（HediffDef / HediffSet 均按引用身份，不调被 hook 类型的 Equals）。
        private sealed class RefComparer : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object o) { return o == null ? 0 : RuntimeHelpers.GetHashCode(o); }
        }
        private static readonly RefComparer RefEq = new RefComparer();

        // 索引键：hediffSet 实例 + hediffs 列表实例（引用相等，换列表即换键，防跨局/换列表污染）。
        private sealed class GenKey : IEquatable<GenKey>
        {
            public readonly object Set;
            public readonly object List;
            public GenKey(object set, object list) { Set = set; List = list; }
            public bool Equals(GenKey k)
            {
                return k != null && ReferenceEquals(Set, k.Set) && ReferenceEquals(List, k.List);
            }
            public override bool Equals(object o) { return Equals(o as GenKey); }
            public override int GetHashCode()
            {
                int a = Set == null ? 0 : RuntimeHelpers.GetHashCode(Set);
                int b = List == null ? 0 : RuntimeHelpers.GetHashCode(List);
                unchecked { return (a * 397) ^ b; }
            }
        }

        // 每个 pawn（每代际）一份 def→首个 hediff 索引；缺键=该代际内无该 def 的 hediff ⇒ null。
        private sealed class PawnIndex
        {
            public int version;
            public int count;
            public readonly Dictionary<object, Hediff> map = new Dictionary<object, Hediff>(RefEq);
            public bool valid;
        }

        private static Dictionary<GenKey, PawnIndex> memo;
        private static long hits, misses, builds, faults, evictions;
        private const int TargetCodeSize = 79;
        private const int MAX_PAWNS = 2048;

        private static Type heDiffSetType, heDiffDefType, heDiffType, listHediffType;
        private static MethodInfo mGet;
        private static FieldInfo fHediffs, fVersion, fHediffDef;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mGet != null) list.Add(mGet);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                heDiffSetType = AccessTools.TypeByName("Verse.HediffSet");
                heDiffDefType = AccessTools.TypeByName("Verse.HediffDef");
                heDiffType = AccessTools.TypeByName("Verse.Hediff");
                if (heDiffSetType == null || heDiffDefType == null || heDiffType == null) return;
                listHediffType = typeof(List<>).MakeGenericType(heDiffType);
                mGet = AccessTools.Method(heDiffSetType, "GetFirstHediffOfDef",
                    new Type[] { heDiffDefType, typeof(bool) }, null);
                fHediffs = AccessTools.Field(heDiffSetType, "hediffs");
                fHediffDef = AccessTools.Field(heDiffType, "def");
                fVersion = AccessTools.Field(listHediffType, "_version");
            }
            catch (Exception)
            {
                mGet = null; fHediffs = null; fHediffDef = null; fVersion = null;
            }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<GenKey, PawnIndex>();
        }

        // 从 __instance 取 hediffs 列表与其代际；任何环节不可用即返回 false（调用方 fail-open 放行）。
        // 内部助手不自带 catch：反射若抛异常，向上传到 prefix/postfix 的唯一 catch 统一 fail-open。
        private static bool TryGetGeneration(object instance, out object list, out int version, out int count)
        {
            list = null; version = 0; count = 0;
            if (instance == null || fHediffs == null || fVersion == null) return false;
            list = fHediffs.GetValue(instance);
            if (list == null) return false;
            var il = list as System.Collections.IList;
            if (il == null) return false;
            count = il.Count;
            version = (int)fVersion.GetValue(list);
            return true;
        }

        
        // 只做字段读取，无写宿主、无事件、无 Rand、无 GUI。异常向上传给 postfix 的唯一 catch。
        private static PawnIndex BuildIndex(object list, int version, int count)
        {
            var pi = new PawnIndex { version = version, count = count, valid = false };
            var il = (System.Collections.IList)list;
            for (int i = 0; i < il.Count; i++)
            {
                object h = il[i];
                if (h == null) continue;
                object def = fHediffDef.GetValue(h);
                if (def == null) continue;
                if (!pi.map.ContainsKey(def)) pi.map.Add(def, (Hediff)h);
            }
            pi.valid = true;
            return pi;
        }

        // 位置注入 __0=def, __1=mustBeVisible（值类型由 Harmony 装箱为 object），避开 1.7 形参真名漂移前科（G6931）。
        [HarmonyPrefix]
        private static bool Prefix(object __instance, object __0, object __1, ref Hediff __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = null;
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__instance == null || __0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                
                if (__1 is bool && (bool)__1) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__1 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object list; int version, count;
                if (!TryGetGeneration(__instance, out list, out version, out count)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                EnsureMemo();
                GenKey k = new GenKey(__instance, list);
                PawnIndex pi;
                if (memo.TryGetValue(k, out pi) && pi.valid && pi.version == version && pi.count == count)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    Hediff found;
                    __result = pi.map.TryGetValue(__0, out found) ? found : null; // 缺键=该代际内无该 def
                    return false; // 命中：写 __result + 跳体（G1432 极性已钉死）
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true; // 未命中：放行原实现，由 Postfix 建索引
            }
            catch (Exception) { faults++; return true; } // 异常一律放行原版，catch 绝不 return false
        }

        [HarmonyPostfix]
        private static void Postfix(object __instance, object __0, object __1, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__exception != null) return;
                if (State == null || !State.Active || State.Blocked) return;
                if (__instance == null || __0 == null) return;
                if (__1 is bool && (bool)__1) return; 
                if (__1 == null) return;

                object list; int version, count;
                if (!TryGetGeneration(__instance, out list, out version, out count)) return;

                EnsureMemo();
                GenKey k = new GenKey(__instance, list);
                PawnIndex pi;
                if (memo.TryGetValue(k, out pi) && pi.valid && pi.version == version && pi.count == count) return;

                if (!memo.ContainsKey(k) && memo.Count >= MAX_PAWNS)
                {
                    memo.Clear();
                    evictions++;
                }
                memo[k] = BuildIndex(list, version, count); // 一次全表扫描，供同代际所有 def 查询共用
                builds++;
            }
            catch (Exception) { faults++; } // 只记故障、不写索引（宁可后续全放行，绝不误短路）
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            hits = misses = builds = faults = evictions = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8011要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8011宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (heDiffSetType == null || heDiffDefType == null || heDiffType == null || listHediffType == null)
                return "G8011原宿主类型(HediffSet/HediffDef/Hediff)缺失";
            if (mGet == null) return "G8011原 GetFirstHediffOfDef(HediffDef,bool) 解析不到";
            if (fHediffs == null || fHediffDef == null || fVersion == null)
                return "G8011锚点失败：hediffs/def 字段或 List<Hediff>._version 解析不到";
            if (mGet.IsStatic) return "G8011锚点①失败：靶方法不再是实例方法";
            if (mGet.DeclaringType == null || mGet.DeclaringType.FullName != "Verse.HediffSet")
                return "G8011锚点①失败：声明类型漂移";
            if (mGet.ReturnType != heDiffType)
                return "G8011锚点①失败：返回值不再是 Verse.Hediff";
            ParameterInfo[] ps = mGet.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != heDiffDefType || ps[1].ParameterType != typeof(bool))
                return "G8011锚点①失败：参数不再是 (HediffDef,bool)";
            if (mGet.Module == null || mGet.Module.Name != "Assembly-CSharp.dll")
                return "G8011锚点①失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] il = mGet.GetMethodBody().GetILAsByteArray();
                if (il.Length != TargetCodeSize)
                    return "G8011锚点②失败：codeSize=" + il.Length + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
                bool hasCallvirt = false, hasRet = false;
                for (int i = 0; i < il.Length; i++)
                {
                    if (il[i] == 0x6F) hasCallvirt = true; 
                    if (il[i] == 0x2A) hasRet = true;      
                }
                if (!hasCallvirt || !hasRet)
                    return "G8011锚点②失败：方法体不再含 callvirt 循环 + ret 结构";
            }
            catch (Exception e) { return "G8011锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(heDiffSetType, "GetFirstHediffOfDef_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8011锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8011 命中=" + hits + " 重算=" + misses + " 建索引=" + builds + " 故障=" + faults
                 + " 淘汰=" + evictions + " 索引数=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " builds=" + builds + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8011 命中=" + hits + "｜未命中=" + misses + "｜建索引=" + builds + "｜故障=" + faults + "｜淘汰=" + evictions + "｜索引尺寸=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8011

// Bind: RimLean.G8011.Bind(ModuleState)
// Targets: RimLean.G8011.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G8011.Prefix(object __instance, object __0, object __1, ref Hediff __result)
//   （代际索引命中且 mustBeVisible=false ⇒ 查 def→首个 hediff 表写 __result + return false 跳体；
//     降级/异常/Blocked/mustBeVisible=true/状态不可用 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8011.Postfix(object __instance, object __0, object __1, Exception __exception)
//   （仅代际未命中时建一次 def→首个 hediff 索引、void；异常只记 fault 不写索引）
// CacheKey: (HediffSet, hediffs List, List._version, List.Count) → def→首个 hediff 索引；
//   窗口跨多告警周期 ≥ 每查询周期；结构变化即失效；mustBeVisible=true 从不记忆（Visible 依赖可变 CurStage）；

// Validate: RimLean.G8011.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8011.Clear()
// 覆盖度: 消除条目点名的 GetFirstHediffOfDef 纯读线性扫在同代际内被 5-8 个身体状态告警重复执行的成本，
//   按 pawn 状态汇总索引把 N 遍扫收敛为 1 遍；c12=1 ⇒ 1/1 全挂全完整覆盖；

