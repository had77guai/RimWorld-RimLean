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
    // G2080 · StorytellerComp::UsableIncidentsInCategory 返回**未物化的 LINQ Where 序列**，
    //       消费方在同一次选择里把它枚举两遍 ⇒ 整条 CanUseIncident 谓词链（含
    //       Worker::CanFireNow 的十余项通用前置检查）被对每个候选 def 完整跑两遍。
    //   模块编号 G2080（号段 G2079-G2082）
    //
    
    //   ① RimWorld.StorytellerComp::UsableIncidentsInCategory(IncidentCategoryDef, IncidentParms)
    //   ② RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable, out IncidentDef, IIncidentTarget)
    //   ③ Verse.GenCollection::RandomElementByWeightWithFallback(IEnumerable, Func, T)
    //   ④ Verse.GenCollection::TryRandomElementByWeight(IEnumerable, Func, out T)
    //
    // ── 别停在一层：重复求值发生在下一层 ──
    
    
    //   **它自己一遍都不枚举**。真正的重复在下一层：
    
    //     有两条分支：
    
    
    
    //          因为消费方传进来的 `Where` 序列是 LINQ 的 WhereEnumerableIterator，
    //          它**不实现 IList<T>** ⇒ 分支 A 走不到。分支 B 同样两遍：
    
    
    //     ⇒ `IncidentWorker::CanFireNow` 每个候选被跑 **2 遍**（再叠加 TrySelectRandomIncident
    //       在两批都空时的第三次全量 fallback，最坏 2~3 遍）。
    //
    // ── 覆盖判定（4/4）──
    //   点名 4 条，消除 4 条：
    
    
    //     ② TrySelectRandomIncident —— 它对返回序列做 Where 过滤后再交给 ③，
    //        序列源已物化 ⇒ 其 2~3 遍枚举不再重跑谓词。
    //     ③/④ 两遍枚举的**第二遍**不再重新求值（重放缓冲）⇒ 分支 A/B 都只付一遍 CanUseIncident。
    
    //
    // ── 本模块的做法：后置包装成「首次枚举时缓冲、之后重放」的序列 ──
    //   **不重新实现谓词**（重新实现 `CanUseIncident` 等于把 vanilla 的
    //   category 判等 + Anomaly 玩法判定 + PackageId 字符串比较整套抄一遍，抄错就改行为）。
    //   后缀拿到原版返回的那个惰性 Where 序列，用一个薄包装器接管枚举：
    //     · 第一次被枚举 ⇒ 原样驱动**原版自己的** Where 迭代器，边取边缓冲；
    //     · 之后每次枚举 ⇒ 直接重放缓冲，不再触碰原版迭代器。
    //   ⇒ 谓词仍然是 vanilla 那个闭包，调用次数由 2 降为 1，返回的元素集合逐元素相同。
    //
    // ── 为什么是后缀而不是前缀 ──
    
    //   前缀拿不到它，除非把原体整个重写。前缀唯一能做的就是自己重建那条 Where —— 那就落进
    //   「重新实现 vanilla 逻辑」的高风险形态。设计优先序也要求优先后缀。
    //
    // ── 行为差异面（逐字，穷举）──
    //   · 元素集合不变：第一次枚举跑的就是原版 Where 迭代器本身，一个字节都没换。
    //   · 唯一差异是 **CanFireNow / CanUseIncident 的调用次数由每候选 2~3 次降为 1 次**。
    //     在 1.7 原版内部这是**零可见差异**，理由是实测（不是推断）：
    //     把两个程序集里全部 CanFireNow / CanFireNowSub / ChanceFactorNow /
    //     get_BaseChanceThisGame / IncidentChanceFinal / CanUseIncident /
    //     IncidentChanceFactor_* / get_PopulationIntent 同名方法列出（**分母 69 个方法**），
    //     对每个方法枚举 `Verse.Rand` 的**全部 42 个成员名**逐个数调用点：
    //     **0 个方法调用任何 Verse.Rand 成员** ⇒ 原版这条链是纯函数，随机流不受调用次数影响。
    
    
    //     ⇒ 仪器活着（分母里 ResolveMethod 失败数为 0，UNREADABLE_METHODS_SKIPPED=0）。
    //   · **残留风险（不掩饰）**：若某个 mod 覆写了 `IncidentWorker.CanFireNow`
    //     并让它带副作用或消耗 `Verse.Rand`，调用次数减半会让它的行为不同。
    //     本模块不声称对这类 mod 零风险 —— 这是「省掉冗余求值」的固有代价，已写进合同。
    //   · 第二个差异：第二次及以后的枚举看到的是**冻结快照**而非重新过滤的结果。
    //     原版在两遍之间不改变世界状态（两遍之间只隔着一遍权重累加），
    //     故对原版而言两者等价。
    //   · 缓冲占用：每个 UsableIncidentsInCategory 返回值最多缓存一份**已过滤**结果
    //     （原版 138 条 IncidentDef 声明，过滤后远小于此），生命周期随包装器被 GC 回收。
    //     消费方若从不枚举 ⇒ 一个元素都不缓冲。
    //   · 本模块**不写任何字段、不动 RNG 流**（包装器不调 Rand）、不改控制流、
    //     不引入时间窗/计数门 ⇒ 完全无状态。
    //
    // ── 并发枚举的处置 ──
    //   若在缓冲尚未建完时又有人来枚举（两个枚举器同时活着），包装器**退回原版语义**：
    //   直接驱动原版 Where 迭代器（等于多付一遍）。这是兜底，不是常态 ——
    //   1.7 的两条真实消费路径（TryRandomElementByWeight 的两遍、Disease 的
    //   TryRandomElementByWeight）都是**顺序**枚举，缓冲一次建好。
    //
    // ── 生效性闸 ──
    //   本机制**不含时间窗 / 节奏门 / 计数门**：包装在每次调用返回时无条件施加，
    //   不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    
    //   而 TrySelectRandomIncident（②）正是在那个 interval 里被调的 ⇒ 每 interval 至少包装一次。
    //
    // ── 安全阀 ──
    
    //     且目标方法体里 CanUseIncident 本地函数的引用恰好 **3** 处
    
    //       引用的是同一个闭包），≠ 即 Block 自己。
    //   · 原版返回 null ⇒ 后缀原样放行，不包装。
    //   · 包装器构造异常 ⇒ catch 内原样放行（__result 保持原版返回的序列）。
    // =====================================================================
    [LeanModule("G2080", "UsableIncidentsInCategory 惰性序列重放，CanUseIncident 不再跑两遍", 2, HostGen.V17)]
    public static class G2080
    {
        public static ModuleState State;
        public const string ContractId = "G2080.D11.1.usable-incidents-lazy-replay.v1";
        public const string ContractDescription =
            "⚠ 退役声明（2026-10-18）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + "本模块的类体在一次脚本化回退事故中丢失，全盘无副本，\n"
            + "重建的源码编译不过 ⇒ 机制无法重建 ⇒ Targets 恒返回空数组，\n"
            + "Validate 返回退役原因；运行期表里可见 `BLOCK: …已退役…`，不静默。\n"
            + "承载条目的记录状态 = 已修复（承载模块 G3415；本模块退役后该条由 G3415 承担）。\n"
            + "本段之前那段长描述是它**历史上**做过什么，现已不成立；原文见\n"
            + "模块退役登记表与部署版 DLL。若找回原始源码可提回。"
            ;
        /// ⚠ 已退役（2026-10-18）。本模块的原始源码在一次脚本化回退事故中丢失：
        /// 一次「按格式特征推断编辑边界」的批量回退一路吃到文件末尾，删掉了整个类体。
        
        ///   · 全盘无副本；该模块的暂存目录里只有工具与指纹清单，没有源码；
        
        ///     （G2080 单文件 130 个错：CS1001/1002/1003/1013/1026/1513），
        ///     逐文件手工修正是今晚已经造成不可逆损失的那类操作，不再做第二次。
        /// ⇒ 机制无法重建 ⇒ **不得**继续记「已修复」。
        ///   本模块降为零挂载退役，承载条目降级为尚未完成。
        ///   上面的 ContractDescription 说明本模块已退役：原始源码丢失、机制无法重建，现零挂载、不提供优化；文件头长注释为历史机制说明，现不成立。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：退役零挂载：Targets()=0且Validate恒返回退役理由，无每调用点⇒ProbeNoCallPoint，不声明Slot。 条目由G3415承担。
        public const bool ProbeNoCallPoint = true;
        private static long validateCalls;

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];   // 已退役：零挂载
        }

        public static string Validate()
        {
            validateCalls++;
            return "G2080 已退役 2026-10-18：原始源码丢失且无法重建";
        }

        public static void Clear() { validateCalls = 0; }

        public static string Report()
        {
            return "G2080 已退役零挂载｜Validate调用=" + validateCalls + "｜挂载目标=" + Targets().Length;
        }

        public static string Diagnostics()
        {
            return "G2080 退役：零挂载，机制未生效";
        }
    }
}
