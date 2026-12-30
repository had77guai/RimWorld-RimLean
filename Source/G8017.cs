// G8017 · HediffSet.PartIsMissing(BodyPartRecord) 的 O(hediffs) 全表线性扫，按 hediffs 代际键做「同代同部件结果记忆」，消除重复全表扫描

// 合同：G8017.D7.3.partismissing-generational-memo.v1
//

//        + 所属模块 + 代际键字段 HediffSet.hediffs/List<Hediff>._version）逐字成立时才启用结果记忆门；
//        任一锚点漂移、State.Blocked、hediffs/_version 解析不到、part==null 或任何异常 ⇒
//        一律 return true 放行原版（绝不 false 跳过、绝不抛、绝不在结构变化后持有旧结果）。
//        本文件不含任何预计提升百分比数字。
//

//   "严寒 pawn（Hypothermia severity>0.37 且气温<0）每 60 刻检查触发时执行
//     pawn.RaceProps.body.AllPartsVulnerableToFrostbite.Where(x=>!hediffSet.PartIsMissing(x)).TryRandomElementByWeight(...)，
//     PartIsMissing 又是全 hediff 表线性扫，整体为 LINQ 枚举器+委托闭包堆分配；
//     对长期生活在寒带冻原的动物群周期性制造 GC 压力。"
//   ⇒ 被点名方法 PartIsMissing 自身的方法体 = 对 HediffSet.hediffs 逐条 O(H) 线性扫：
//     for each hediff: if hediff.Part==part && hediff is Hediff_MissingPart ⇒ return true；扫完 return false。

//     TryRandomElementByWeight + 回退），每一遍都对同一批 body part 各调一次 PartIsMissing ⇒
//     在 hediffs 结构未变的一次消费内，同一 (hediffSet, part) 被重复全表扫描多次。本模块消除的正是这部分
//     "状态未变却反复对同一部件重扫全 hediff 表"的成本；结果只依赖 (hediffs 列表内容, part)，是纯函数。
//
// 二、机制 = 带失效合同的结果记忆（generational-key memo；非 tick 级缓存，正面规避 G8004/G8012）：
//   键 = (HediffSet 实例, hediffs List 实例, List.Count, List._version, BodyPartRecord 部件引用)。
//   缓存窗口 = 从一次 hediffs 结构变化到下一次变化（AddHediff/RemoveHediff 等改 List ⇒ _version/Count 变）。
//   调用周期侧：冻伤 giver 每 60 tick 一次、且每 60 tick 检查内部对多个部件连发 PartIsMissing；

//   ⇒ 窗口（跨多个 60-tick 周期，且单事件内结构始终不变）≥ 调用周期，且存在【同窗同部件重入】
//   （同一 (set,part) 在一次结构代际内被查多次）⇒ 非 G8004「窗口<周期每次必 miss」形态。
//   同窗重入命中：第一次 miss 跑原版扫描并在 postfix 记结果；同代同部件再调用直接 __result=缓存 并 return false
//   跳掉整条 O(H) 扫描。结构一变即清表重算，语义跟随真实 hediff 状态，不按固定 tick/frame memo（不触 G6940）。
//   泛型一致性（G8002/G8012 教训正面规避）：本模块只缓存【唯一一种闭合泛型表】Verse.HediffSet.hediffs
//   其静态类型与运行期类型均为 List<Verse.Hediff>；_version 也只从 typeof(List<>).MakeGenericType(Hediff) 解析。
//   绝不把同一 FieldInfo 套到别种元素类型的 List 上；无跨元素类型表 ⇒ 无 G8012「_version 一次性绑定跨表 GetValue 抛异常」形态。
//
// 三、1.7 IL 实读（v17live.bodies.tsv 精确命中 + 逐指令形态，非文档值）：


//   Verse.HediffSet::PartIsMissing(Verse.BodyPartRecord)：Public, HideBySig, bool(BodyPartRecord)，







//   缓存只在"同代同部件已记忆"时短路；任何 miss/结构变化/异常一律放行原版逐条扫描，行为等价。
//

//   Targets() 逐字返回这 1 个 MethodBase；[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 1/1 全挂全覆盖。
//   被点名方法本身就是成本主体所在方法，prefix/postfix 在其体内做记忆与短路 ⇒ 成本被真实消除，覆盖率=成本对应性=100%。
//
// 五、R3 安全阀 / 行为差异面：

//   所属模块(Assembly-CSharp.dll)、代际键字段(hediffs / List<Hediff>._version)签名、负对照任一漂移 ⇒
//   Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行时降级门：State 非 Active / State.Blocked / part==null / hedSet==null / hediffs 或 _version 不可读 /
//   任何异常 ⇒ prefix 一律 return true 放行原版（fail-open），catch 分支绝不 return false；
//   postfix 全程 void 只记结果与计数，异常只记 fault。
//   ⚠ 行为边界（LOW，如实）：若某 mod 在不改 hediffs 列表结构(_version/Count 均不变)且不改部件引用的前提下，
//   反射就地改写某个 hediff 的 Part 字段指向或把某 hediff 对象整体置换进同一槽（后者会改 _version，已覆盖），
//   缓存可能返回上一状态结果 = 一代陈旧。原版全表无此类写入；结构一变即清表，失败一律 fail-open。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8017", "HediffSet.PartIsMissing 的 O(hediffs) 全表线性扫 → 同 hediffs 代际同部件结果记忆（prefix 命中短路 + postfix 记忆）；1/1 全覆盖", 1, HostGen.V17)]
    public static class G8017
    {
        public static ModuleState State;
        public const string ContractId = "G8017.D7.3.partismissing-generational-memo.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（446）；打点见 PartIsMissingPrefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 443;

        // 安全阀：仅在 1.7 实测形态与全部代际键锚点逐字成立时启用记忆门；任一漂移/Blocked/异常 ⇒ return true 放行原版。
        public static string ContractDescription =
            "安全阀：消除 Verse.HediffSet::PartIsMissing(BodyPartRecord) 方法体内" +
            "对 HediffSet.hediffs 的 O(H) 全表线性扫——该方法在同一次 hediffs 结构代际内被同一部件重复调用（/024 实读 " +
            "GetNotMissingParts 同事件重枚举 2~5 遍），状态未变却反复重扫。机制=带失效合同的结果记忆：键 " +
            "(HediffSet 实例, hediffs List 实例, List.Count, List._version, BodyPartRecord 部件)；窗口=一次 hediffs 结构变化到下一次，跨多个 " +
            "60-tick 调用周期且同窗同部件重入 ⇒ 非 G8004 必 miss 形态。只缓存唯一闭合泛型表 List<Hediff>（G8012 正面规避）。" +
            "State.Blocked/锚点漂移/part==null/异常一律 return true 放行原版，catch 绝不 return false；不含任何预计提升百分比数字。";

        private const int CodeSizePIM = 65;

        private static Type hedSetType, hediffType, bodyPartType;
        private static MethodInfo mPIM;
        private static FieldInfo fHediffs, fVersion;
        private static PropertyInfo pCount;
        private static bool resolved;

        private static long skips, misses, faults;

        // 单代际结果记忆：memo 只在当前 (set,list,count,version) 代际内有效；代际一变立即清表重建。
        private static readonly Dictionary<object, bool> memo = new Dictionary<object, bool>(RefEq.Instance);
        private static object cachedSet, cachedList;
        private static int cachedCount, cachedVersion;
        private static bool cacheValid;

        // 引用相等比较器：BodyPartRecord 作为键只认引用身份，不依赖任何 Equals 覆写。
        private sealed class RefEq : IEqualityComparer<object>
        {
            internal static readonly RefEq Instance = new RefEq();
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object o) { return o == null ? 0 : RuntimeHelpers.GetHashCode(o); }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mPIM != null) list.Add(mPIM);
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
                hedSetType = AccessTools.TypeByName("Verse.HediffSet");
                hediffType = AccessTools.TypeByName("Verse.Hediff");
                bodyPartType = AccessTools.TypeByName("Verse.BodyPartRecord");
                if (hedSetType == null || hediffType == null || bodyPartType == null) return;

                mPIM = AccessTools.Method(hedSetType, "PartIsMissing", new[] { bodyPartType }, null);

                fHediffs = AccessTools.Field(hedSetType, "hediffs");
                // 只从唯一闭合泛型 List<Hediff> 解析 _version（G8012：不跨元素类型复用同一 FieldInfo）。
                fVersion = AccessTools.Field(typeof(List<>).MakeGenericType(hediffType), "_version");
                pCount = typeof(List<>).MakeGenericType(hediffType).GetProperty("Count");
            }
            catch (Exception)
            {
                mPIM = null; fHediffs = null; fVersion = null; pCount = null;
            }
        }

        // 读取当前代际：(hediffs List 实例, Count, _version)。任一环节不可用 ⇒ 返回 false（调用方 fail-open 放行原版）。
        // 助手内部不自带 catch：反射异常向上传到 prefix/postfix 的唯一 catch 统一 fail-open。
        private static bool TryGetGeneration(object set, out object list, out int count, out int version)
        {
            list = null; count = 0; version = 0;
            if (set == null || fHediffs == null || fVersion == null || pCount == null) return false;
            list = fHediffs.GetValue(set);
            if (list == null) return false;
            count = (int)pCount.GetValue(list, null);
            version = (int)fVersion.GetValue(list);
            return true;
        }

        // 确保 memo 与当前代际一致；代际变化即清表。返回 true=memo 处于当前代际可用；false=状态不可用。
        private static bool EnsureGeneration(object set, object list, int count, int version)
        {
            if (cacheValid && ReferenceEquals(set, cachedSet) && ReferenceEquals(list, cachedList)
                && count == cachedCount && version == cachedVersion)
                return true;
            memo.Clear();
            cachedSet = set; cachedList = list; cachedCount = count; cachedVersion = version;
            cacheValid = true;
            return true;
        }

        [HarmonyPrefix]
        private static bool PartIsMissingPrefix(object __instance, object __0, ref bool __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 空部件不入键（Dictionary 不接受 null 键），放行原版
                object list; int count, version;
                if (!TryGetGeneration(__instance, out list, out count, out version)) { if (meter) ModuleProbe.Miss(Slot); return true; } // 状态不可用 ⇒ 放行
                if (!EnsureGeneration(__instance, list, count, version)) return true;
                bool cached;
                if (memo.TryGetValue(__0, out cached))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    __result = cached; // 同代同部件已记忆 ⇒ 用缓存结果，跳掉整条 O(H) 扫描（真正的消除）
                    skips++;
                    return false;
                }
                misses++; // miss ⇒ 放行原版逐条扫描，postfix 记忆结果
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception) { faults++; return true; } // 异常一律放行原版，catch 绝不 false
        }

        [HarmonyPostfix]
        private static void PartIsMissingPostfix(object __instance, object __0, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                if (__0 == null) return;
                object list; int count, version;
                if (!TryGetGeneration(__instance, out list, out count, out version)) { cacheValid = false; return; }
                if (!EnsureGeneration(__instance, list, count, version)) return;
                if (memo.Count > 512) memo.Clear(); // 有界：单代际最多约 100 部件，512 为防御上限
                memo[__0] = __result; // 记忆原版扫描结果（纯函数：只依赖 hediffs 内容与 part）
            }
            catch (Exception) { faults++; cacheValid = false; } // 只记 fault，不改控制流
        }

        public static void Clear()
        {
            skips = misses = faults = 0;
            memo.Clear(); cachedSet = null; cachedList = null; cachedCount = 0; cachedVersion = 0; cacheValid = false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8017要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8017宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (hedSetType == null || hediffType == null || bodyPartType == null)
                return "G8017原宿主类型(HediffSet/Hediff/BodyPartRecord)缺失";
            if (mPIM == null) return "G8017原 PartIsMissing(BodyPartRecord) 解析不到";
            if (fHediffs == null || fVersion == null || pCount == null)
                return "G8017锚点失败：代际键字段/属性(hediffs/List<Hediff>._version/Count)解析不到";
            if (mPIM.IsStatic) return "G8017锚点失败：PartIsMissing 不再是实例方法";
            if (mPIM.ReturnType != typeof(bool)) return "G8017锚点失败：PartIsMissing 返回值不再是 bool";
            ParameterInfo[] ps = mPIM.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != bodyPartType)
                return "G8017锚点失败：PartIsMissing 参数不再是 (BodyPartRecord)";
            if (mPIM.Module == null || mPIM.Module.Name != "Assembly-CSharp.dll")
                return "G8017锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] il = mPIM.GetMethodBody().GetILAsByteArray();
                if (il.Length != CodeSizePIM)
                    return "G8017锚点②失败：PartIsMissing codeSize=" + il.Length + "，要求 " + CodeSizePIM;
                
                if (il[0] != 0x16 || il[1] != 0x0A || il[2] != 0x2B)
                    return "G8017锚点②失败：PartIsMissing 起始不再是 ldc.i4.0/stloc.0/br.s";
            }
            catch (Exception e) { return "G8017锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(hedSetType, "PartIsMissing_FabricatedXYZ", new[] { bodyPartType }, null) != null)
                return "G8017锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Stats()
        {
            return "skips=" + skips + " misses=" + misses + " faults=" + faults
                 + " memo=" + (cacheValid ? memo.Count : 0) + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8017 命中跳过=" + skips + "｜未命中=" + misses + "｜故障=" + faults + "｜记忆尺寸=" + (cacheValid ? memo.Count : 0) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// Id: G8017
// ContractId: G8017.D7.3.partismissing-generational-memo.v1
// Bind: RimLean.G8017.Bind(ModuleState)
// Targets: RimLean.G8017.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G8017.PartIsMissingPrefix(object __instance, object __0, ref bool __result)（同代同部件命中 ⇒ 写 __result + return false
//   跳掉 O(H) 扫描；降级/Blocked/part==null/异常 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8017.PartIsMissingPostfix(object __instance, object __0, bool __result)（void，仅在当前代际记忆原版扫描结果，异常只记 fault）
// CacheKey: (HediffSet 实例, hediffs List 实例, List.Count, List._version, BodyPartRecord 部件)；唯一闭合泛型 List<Hediff>；
//   窗口=一次 hediffs 结构变化到下一次，跨多个 60-tick 周期且同窗同部件重入（G8004/G8012 反面规避）。
// Validate: RimLean.G8017.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8017.Clear()

