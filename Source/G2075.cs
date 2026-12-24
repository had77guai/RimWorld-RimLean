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
    // G2075 · StorytellerComp_SingleOnceFixed 的「全 pawn 列表重建」被放在几乎恒假的
    //       interval 门限之前 —— 用一条**无状态单调闩**把门限提前判掉。
    //   模块编号 G2075（号段 G2075-G2078）
    //
    
    //   ① RimWorld.StoryState::GetTicksFromColonistCount(Int32)
    //   ② RimWorld.Pawn_RoyaltyTracker::MainTitle()
    //
    // ── 别停在一层：真正的成本在编译器的状态机里 ──
    //   RimWorld.StorytellerComp_SingleOnceFixed::MakeIntervalIncidents 本体只有
    //   **22 字节 / 9 条指令**，全部内容就是：
    
    
    
    
    
    //   真正的算法在 **<MakeIntervalIncidents>d__4::MoveNext（417 字节 / 148 条指令）**。
    //   只看外层 9 条指令会误判成「只是转发、没有成本」。
    //
    // ── MoveNext 的真实控制流（1.7 实读 IL，逐条对应）──
    
    
    
    
    
    
    
    
    //                                                      -> if (num != C) 跳过整段
    
    
    
    //
    //   ⛔ 条目描述没有写任何排除句（已对【详述】跑 `除/例外/低频/不计入/除外` 词表，命中 0）
    //      ⇒ 不适用所列成本排除口径，2 条所列成本全部计入，必须逐条消除。
    //
    // ── 缺陷成立（条目描述的断言在 1.7 IL 上逐条对上）──
    //   条目描述主张「判定顺序倒置：先取列表后比对 interval，num==fireAfterDaysPassed*60 门限
    //   游戏全程只命中一次 ⇒ 99.9% 的 interval 白付一次全 pawn 重建」。
    
    
    //
    // ── 本模块的做法：把门限提前判掉，而不是去修 pawn 列表 ──
    //   门限等价于   cur - G/1000 == C        （C = fireAfterDaysPassed*60，cur = TicksGame/1000）
    //   即           cur == C + G/1000
    //   cur 单调不减（TicksGame 只增），而 G 一旦被游戏自己写进 colonistCountTicks 就**永不再变**
    //   ⇒ cur > C + G/1000 时，门限**在本档及以后每一次求值都为假**，原体必然走不到 yield。
    
    //
    // ── 「同一记忆窗口内确实重复求值」逐条点名（不是「都经过它」）──
    //   ① StoryState::GetTicksFromColonistCount —— 1.7 实读 16 条指令：
    
    
    //      Add 之前必有 ContainsKey 守卫 ⇒ **该键写入后永不改写** ⇒ 对固定 (StoryState, n)
    //      返回值是常量。本模块只在该键**已存在**时读它（见下「为什么不自己调它」），
    //      于是 ① 从「每 interval 一次」降为「每 (StoryState,n) 一次」= 同一窗口内不再重复求值。
    
    
    //      本模块把「门限为假」提前到进方法体之前判掉 ⇒ ② 连「进门限那一次」也不会再付。
    //
    // ── 为什么本模块不自己去调 GetTicksFromColonistCount（关键的一条正确性论证）──
    //   那个方法的 Add 记录的是「**首次被问到时**的 TicksGame」，也就是「殖民地达到 n 人时的 tick」。
    
    //   就会把这条记录**提前到本不该记的那一拍**，别的调用方随后读到的天数会变 ⇒ 行为差异。
    //   ⇒ 本模块**只在 `colonistCountTicks.ContainsKey(n)` 为真时才读**，绝不写入；
    //     键不存在时一律 `return true` 放行原版，让原体自己去决定写不写。
    //
    // ── 覆盖判定（2/2）──
    //   点名 2 条，消除 2 条：
    //     ① StoryState::GetTicksFromColonistCount —— 已消除（门限判据只用只读方式取 G，
    //        且仅在游戏自己已经写过该键时取；之后每次求值都直接判门限，不再进原体）；
    //     ② Pawn_RoyaltyTracker::MainTitle —— 已消除（门限为假时整段不进；门限为真时
    //        与原版逐指令同路径）。
    
    //
    // ── 行为差异面（逐字，穷举）──
    //   · 玩家可见结果**完全不变**：跳体只在 `cur > C + G/1000` 时发生，此时原体的门限
    //     `num != C` 必然为真 ⇒ 原体本来就一个 `yield return` 都不会产生。调用方拿到空枚举
    //     与原版 `yield break` 在 `foreach` 下不可区分。
    //   · 唯一被跳过的有副作用的东西是 `PawnsFinder.get_..._FreeColonists` 那次
    //     **缓存重建**。该 getter 每次访问都会自行 Clear+重建，下一个访问者会重新建，
    //     因此跳过一次不会让任何人读到陈旧列表（条目描述记的正是这个 getter）。
    //   · 本模块**不写任何字段**：不写 colonistCountTicks、不写任何缓存表、不改 RNG 流
    //     （这条路径全程不调 Rand）。
    //   · 无状态：没有记忆表、没有时间窗、没有计数门 ⇒ 不存在失效/清表问题。
    //     换档（StoryState 是新实例、字典是新的）、改 fireAfterDaysPassed、改 minColonistCount
    //     都自动生效，因为 C 与 G 都是每次现读。
    //
    // ── 生效性闸 ──
    //   本机制**不含时间窗 / 节奏门 / 计数门**：判据是一步单调不等式
    //   `TicksGame/1000 > C + G/1000`，只在「严格大于」时跳体，等号时一律放行。
    
    //   故本判据在该节奏下每个 interval 都被求值一次，不存在「窗口 < 节奏 ⇒ 一次都不触发」。
    //   跳体率的上界由条目描述自身给出：门限全程只命中一次 ⇒ 其后每个 interval 都命中本闩。
    //
    // ── 安全阀 ──
    //   · Validate() 断言 1.7 目标方法体里 `StoryState::GetTicksFromColonistCount` 的调用锚点
    //     恰好 1 处，≠1 即 Block 自己；并断言 colonistCountTicks 字段唯一可解析。
    //   · 取不到 Props / StoryState / 字段 / 键不存在 ⇒ 一律 return true 放行原版。
    //   · catch 分支**必须 return true**：若在 catch 里 return false 而不写 __result，
    //     调用方会拿到 default(T)（此处是 null 枚举 ⇒ foreach 直接 NullReferenceException）。
    // =====================================================================
    [LeanModule("G2075", "SingleOnceFixed 门限前置：无状态单调闩", 2, HostGen.V17)]
    public static class G2075
    {
        public static ModuleState State;
        public const string ContractId = "G2075.D11.1.single-once-fixed-gate-latch.v1";
        public const string ContractDescription =
            "⚠ 退役声明（2026-10-18）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + "本模块的类体在一次脚本化回退事故中丢失，全盘无副本，\n"
            + "重建的源码编译不过 ⇒ 机制无法重建 ⇒ Targets 恒返回空数组，\n"
            + "Validate 返回退役原因；运行期表里可见 `BLOCK: …已退役…`，不静默。\n"
            + "承载条目已由「已修复」降级为尚未完成。\n"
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
        // ★ RimLean 特敏探针：退役零挂载：Targets()=0且Validate恒返回退役理由，无每调用点⇒ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;
        private static long validateCalls;

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];   // 已退役：零挂载
        }

        public static string Validate()
        {
            validateCalls++;
            return "G2075 已退役 2026-10-18：原始源码丢失且无法重建";
        }

        public static void Clear() { validateCalls = 0; }

        public static string Report()
        {
            return "G2075 已退役零挂载｜Validate调用=" + validateCalls + "｜挂载目标=" + Targets().Length;
        }

        public static string Diagnostics()
        {
            return "G2075 退役：零挂载，机制未生效";
        }
    }
}
