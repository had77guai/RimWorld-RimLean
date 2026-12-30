// G7500 · ThingOwnerUtility.ContentsSuspended 帧内重复 ParentHolder 链上溯判定收敛为每帧一次

// 合同：G7500.D1.3.contentssuspended-frame-memo.v1
//
// 一、本模块消除的成本（L93 逐字引用）
//   "ContentsSuspended 在每次 holder 递归前沿 ParentHolder 链逐级上溯做类型匹配，结果从不缓存——
//    深嵌套容器每 tick 重复走同一父链"：DoTick 递归内容物前调 ThingOwnerUtility.ContentsSuspended，
//   实现沿 ParentHolder 逐级 while 上溯，每级 is Building_CryptosleepCasket 与 ISuspendableThingHolder
//   模式匹配（命中即停）；深嵌套结构每物每刻重复走同一 O(深度) 上溯，"判定结果在同一嵌套拓扑下不变却无缓存"。
//
// 二、1.7 IL 实读（v17live.bodies.tsv 精确命中 + 临时文件/S084/s084_il_dump.txt 逐指令，





//
// 三、覆盖度
//   条目只涉及 1 个方法 ContentsSuspended，本模块完整覆盖 ⇒ 本条由 G7500 覆盖。

//
// 四、R3 安全阀 / 行为差异面
//   形态、codeSize、参数类型、返回类型、静态性任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；
//   运行期任何守卫失败/异常 ⇒ prefix return true 放行原实现（fail-safe，宁可多上溯一次绝不给错值）。
//   catch 分支绝不 return false。跨帧绝不缓存：帧号变即重算。
//   同帧内 holder.ParentHolder 被改动的窄窗口有一帧滞后（与 G2406/G2381/G2394/G7400 帧级缓存同形）。
//
// 五、T21 停用决策（2026-12-28 复核，Validate 安全停用；上文一至四为停用前历史描述）
//   宿主原版 ContentsSuspended 经 ilspycmd 只读实读（现盘 1.7 Assembly-CSharp.dll，
//   Verse.ThingOwnerUtility）：while 沿 ParentHolder 逐级上溯，每级仅空判定与至多
//   两项类型匹配（Building_CryptosleepCasket / ISuspendableThingHolder 且内容已挂起），
//   深度即嵌套层数，零分配零反射，属极廉价直算。
//   旧单槽帧级记忆实测 2,701,660 次重算、0 命中：同帧同 holder 复访无证据；
//   而旧路径每次调用仍付拦截调度 + Postfix 反射读帧（装箱返回）税，
//   100% 未命中下拦截净负。多键方案虽可去反射税，但命中率无正证据、多键探测对
//   浅深度原体亦无净正把握，故不造更慢的优化，按任务书口径优先安全停用。
//   停用三件套：Targets() 空数组零挂载、Validate() 恒返回停用原因、
//   反射读帧与单槽记忆代码整体移除；Manifest 槽位与 Bind 保持不变。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G7500", "ThingOwnerUtility.ContentsSuspended 帧内重复 ParentHolder 链上溯判定收敛为每帧一次（帧级记忆+holder引用键）", 2, HostGen.V17)]
    public static class G7500
    {
        public static ModuleState State;
        public const string ContractId = "G7500.D1.3.contentssuspended-frame-memo.v1";

        public static string ContractDescription =
            "消除的成本（D1.3-DD-041）： " +
            "DoTick 递归内容物前每刻调用 ThingOwnerUtility.ContentsSuspended(IThingHolder)， " +
            "该方法沿 ParentHolder 逐级 while 上溯并逐级 isinst 类型匹配，深嵌套容器每物每刻重复走同一 O(深度) 链， " +
            "判定结果在拓扑不变时恒定。1.7 IL 实读 codeSize=43/21 指令、零写入零副作用，可帧级缓存。 " +
            "已停用，不生效。开启也不会生效，本模块不提供优化。T21 复核停用：原体逐级类型匹配极廉价、零分配，单槽记忆实测重算 2,701,660 次 0 命中（同帧复访无证据），拦截调度与反射读帧成本超过直算成本、拦截净负，故 Validate 安全停用、Targets 零挂载，槽位保留待重设计。";

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：停用后无每调用打点，Report 仍读槽位计数。
        private const int Slot = 432;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            // 已停用（T21）：零挂载。原体仅沿 ParentHolder 链逐级类型匹配、深度即
            // 嵌套层数、零分配，宿主直算极廉；旧单槽记忆实测 2,701,660 次重算
            // 0 命中，同帧复访无证据，拦截净负。反射读帧与单槽记忆已整体移除。
            // 依据与实证见类头「五、T21 停用决策」。槽位与 Bind 保持不变。
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 已停用、不挂载（Targets() 空数组）：仅保留恒放行形态供审计参考。
        // 即使被误安装，Prefix 恒 return true 放行原实现，绝不看缓存、绝不给错值。
        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, IThingHolder holder, out int __state)
        {
            __state = 0;
            return true;
        }

        // 已停用、不挂载：空转保留供审计参考，误安装时零写入、零缓存副作用。
        [HarmonyPostfix]
        private static void Postfix(ref bool __result, IThingHolder holder, int __state, Exception __exception)
        {
        }

        public static void Clear()
        {
            // 已停用：无缓存可清，保留空实现供外部清理路径调用（幂等）。
            hits = misses = faults = 0;
        }

        public static string Validate()
        {
            return "G7500已停用（Targets()=0，不挂载；原体极廉价、拦截净负：ContentsSuspended 沿 ParentHolder 逐级类型匹配、零分配直算极廉，单槽记忆实测重算 2,701,660 次 0 命中、无同帧复访证据，继续拦截只付调度与反射税）";
        }

        public static string Report()
        {
            return "G7500 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜状态=已停用零挂载｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G7500 已停用零挂载 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 状态=安全停用（Validate 恒拦截、Targets()=0；停用前计量：重算 2,701,660、命中 0）";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " disabled=true targets=" + Targets().Length;
        }
    }
}
