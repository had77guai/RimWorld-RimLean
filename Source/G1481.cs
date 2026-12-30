using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本（**这部分成本中可避免的冗余重复，成因唯一**）：
    //   受伤闪红期间，肖像缓存被**每个渲染帧**重新标脏，导致每个展示位**每个渲染帧**
    //   都走一次「保存相机状态 → SetTargetBuffers → Camera.Render 整相机渲染 →
    //   RenderCache 渲染树 EnsureInitialized + ParallelPreDraw + RenderPawnInternal 全树求值」。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15622656 B；
    //    解码核对：两个程序集 92297 个方法中 91292 个可解码，共 2364143 条指令。
    
    //
    // 【闭环的诞生点】——这是本条成本的真正成因：
    //   PortraitsCacheUpdate()  3 条指令
    
    
    
    //   SetAnimatedPortraitsDirty()  **89 条指令**          ← 本模块的补丁靶之一
    //     外层 foreach cachedPortraits → 内层 foreach：
    
    
    
    
    
    //   Get(Pawn, …13 参)  85 条指令
    
    
    
    
    
    //   ⚠⚠ **闭环**：`Get` 重渲完把 Dirty **清回 false**，下一帧 SetAnimatedPortraitsDirty 又标回 true。
    //     ⇒ 只要 pawn 还在闪红窗口内，**每个渲染帧**必然重复一次完整相机级重渲。
    //
    // 【为什么这些重渲是冗余的 —— 本模块合法性的全部依据】
    //   闪红着色是**游戏 tick 的纯函数**，与渲染帧无关：
    //     DamageFlasher::get_DamageFlashTicksLeft()  8 条指令
    
    
    //       ⇒ 过期余量 = lastDamageTick + 16 − TicksGame
    //     DamageFlasher::get_FlashingNowOrRecently()  7 条指令 → DamageFlashTicksLeft >= 0
    //       ⇒ 闪红窗口 = 受击后 **17 tick**（16 + 当前 tick），与既有分析「16+1≈17」一致
    //     DamageFlasher::get_CurColor()  9 条指令
    
    //       → Color.Lerp(white, DamagedMatStartingColor, 余量/16f)   ← **烘进肖像的着色**
    //     着色真正进入肖像的两处：
    
    
    
    
    //   ⇒ **同一个 TicksGame 值下，渲染输出逐位相同**：重渲第二次与第一次没有区别。
    //     本模块只在「(TicksGame, 新伤害代号) 与上一次实际执行时相同」时跳过，
    //     因此省掉的重渲**严格是冗余的那一份**，像素结果不变。
    //
    // 【为什么门必须多一个「新伤害代号」轴 —— 完整性论证】
    //   若只按 TicksGame 判定，会漏掉「本 tick 内先标脏、后受伤」的 pawn，闪红晚一个 tick 出现。
    //   普查（全程序集字段普查，两程序集 73270 方法，分母非零）：
    
    
    //   正对照 flasher 命中 4 处（扫描器活着）。
    //   ⇒ 闪红状态**只可能**由 Notify_DamageApplied 改变 ⇒ 在它上面挂一个自增代号，
    //     本模块的门就是**完备**的，不依赖「大概没有别的入口」这种假设。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    //   SetAnimatedPortraitsDirty 的 **Prefix**（不改任何 IL、不用 Transpiler）：
    //     读 (TicksGame, 新伤害代号)；与上一次**实际放行**时完全相同 ⇒ return false 跳过方法体。
    //   DamageFlasher::Notify_DamageApplied 的 **Postfix**：自增「新伤害代号」。
    //   ⇒ 门**自适应**：渲染帧数 ≤ tick 数时省不到（本来就没有冗余），
    //     渲染帧数 > tick 数时每 tick 只重渲一次，其余渲染帧全部 O(1) 返回。
    //   ⛔ **不用固定时间窗** —— 这是本模块与本工程此前 7 个「窗口 < 节奏 ⇒ 静默空转」模块的
    //     **根本区别**：本门没有窗口，冗余不存在时它自动常开，永远不会空转。
    //
    // ── R1 / R2（逐路径点名）：9 个点名方法逐条交代 ─────────────────────────
    
    //     门关闭的那些帧上，它下游的 SetAnimatedPortraitsDirty 退化成 O(1)。
    //   ② PortraitsCache::PortraitsCacheUpdate()  3 条指令。改它的**第二个调用**
    
    //   ③ PortraitsCache::SetAnimatedPortraitsDirty()  **补丁靶本体**，被门整体控住。
    
    //     调用次数随之从「每渲染帧」降到「每 tick」。
    
    //     冗余标脏被去掉 ⇒ 同一 tick 内的重复调用随之消失。
    
    //   ⑦ PawnRenderer::RenderCache(…10 参)  全树求值的所在，上同。
    //   ⑧ PawnRenderTree::ParallelPreDraw(PawnDrawParms)  上同。
    //   ⑨ PawnRenderer::RenderPawnInternal(PawnDrawParms)  5 条指令薄转发，上同。
    //   ⇒ 本条点名的成本是「**每渲染帧**重复一次完整相机级重渲」；
    //     本模块把频率从「每渲染帧」降到「每 tick」，而**同一 tick 内的重复是逐位冗余的**。
    //     剩下每 tick 一次的重渲**不是浪费**：闪红着色确实每个 tick 都在变，
    //     少渲一次玩家就会看到闪烁被冻住 ⇒ 那会缩小原有功能，是不允许的。
    //   ⚠ **明确不覆盖**（不得据此把下列条目记已修复）：
    
    //       每 tick 一次的 O(组数×条目数) 遍历仍在（Get/IsAnimated 一条未少）⇒ 仍属未覆盖部分；
    
    //       每 tick 成本 —— 那是**非闪红**条目也付的钱，本模块一个字节未碰 ⇒ 仍属未覆盖部分；
    //     · 非闪红来源的标脏（PortraitsCache::SetDirty 的 14 处调用点）**完全未触碰**。
    //
    // ── R3（安全阀）见 ContractDescription「安全阀」段 ─────────────────────
    //
    // ── R4（生效性闸）───────────────────────────────────────────────────────
    //   本机制**不含任何固定时间窗口 / 节奏门 / 计数门**，判据是两个状态量的相等性
    //   （TicksGame、新伤害代号），与节奏常量**完全解耦**，因此**结构上不可能**
    //   出现本工程此前的「窗口 < 节奏 ⇒ 一次都不触发」。
    //   为留档仍读出 1.7 的真实节奏常量（全部来自 IL，不是抄文档）：
    //     闪红窗口     = lastDamageTick + **16** − TicksGame ≥ 0 ⇒ **17 tick**
    
    //                    ⇒ 60 tps 下约 17/60 = **0.283 秒游戏时**
    
    //                    ⇒ 基准 **60 tick/秒**（正常速度）
    
    //     每 tick 触发次数 = 渲染帧数 / tick 数（自适应，不固定）
    //   ⚠ **收益说明必须如实写清**：本模块省下的是「每 tick 多出来的那些渲染帧」，
    //     即 收益比 = (渲染帧数/tick数 − 1)。在 **60 fps / 60 tps** 下
    //     TickManagerUpdate 走平滑分支（|deltaTime − CurTimePerTick| < 0.1×CurTimePerTick）
    //     每帧恰好推 1 tick ⇒ 渲染帧数/tick数 = 1 ⇒ **该配置下收益≈0**；
    //     在 144 Hz / 60 tps 下 ≈ 2.4 帧/tick ⇒ 省掉约 **58%**；240 Hz 下约 **75%**。
    //     本模块**不承诺**帧率收益，它只承诺「不把逐位冗余的重渲再做一遍」。
    [LeanModule("G1481", "肖像闪红同刻内重复标脏去重（着色是 tick 的纯函数，同 tick 内重渲逐位冗余）", 2, HostGen.V17), HarmonyPatch]
    public static class G1481
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号。
        private const int Slot = 176;
        public const string ContractId = "G1481.D8.5.portrait-flash-same-tick-dirty-dedup.v1";

        public const string ContractDescription =
            "本模块消除的重复成本\n" +
            "受伤闪红窗口内，RimWorld.PortraitsCache.SetAnimatedPortraitsDirty 每个渲染帧把闪红 pawn\n" +
            "从字典移除重插并标 Dirty=true；而 Get 在 Dirty 分支做完整相机级重渲后又把 Dirty\n" +
            "**清回 false**。两者构成闭环 ⇒ 只要还在闪红窗口，每个渲染帧必然重复一次\n" +
            "（保存相机状态 → SetTargetBuffers → Camera.Render 整相机渲染 →\n" +
            "  RenderCache 渲染树 EnsureInitialized + ParallelPreDraw + RenderPawnInternal 全树求值）。\n" +
            "覆盖条目（逐条点名，逐条交代）\n" +
            "   —— 这部分重复成本是「**每渲染帧**重复一次完整相机级重渲」，成因唯一（上述闭环）。\n" +
            "1.7 IL 实读（宿主 sha256=a97a01c4…b4e751 / 15622656 B）\n" +
            "  Verse.Root::Update                     58 条指令：IL call PortraitsCacheUpdate（每渲染帧）\n" +
            "  PortraitsCache::PortraitsCacheUpdate    3 条指令：call RemoveExpired + IL call SetAnimatedDirty\n" +
            "  SetAnimatedPortraitsDirty              89 条指令（补丁靶）\n" +
            "    IL call IsAnimated → IL call CachedPortrait::get_Dirty → IL Add(pawn)\n" +
            "    IL Remove(pawn) → IL **ldc.i4.1** → new CachedPortrait(rt, **Dirty=true**, …)\n" +
            "  PortraitsCache::Get(13 参)             85 条指令\n" +
            "    IL call get_Dirty → IL call RenderPortrait（整相机重渲）\n" +
            "    → IL Remove → IL **ldc.i4.0** → new CachedPortrait(rt, **Dirty=false**, …)\n" +
            "  ⇒ Get 消费掉 Dirty 标记 ⇒ 下一帧又被重新标脏 ⇒ **每渲染帧**闭环重演。\n" +
            "合法性依据 —— 闪红着色是 TicksGame 的纯函数（同一 tick 内重渲逐位冗余）\n" +
            "  DamageFlasher::get_DamageFlashTicksLeft  8 条指令\n" +
            "    IL ldfld lastDamageTick → **IL ldc.i4.s 16** + TicksGame → sub\n" +
            "  DamageFlasher::get_FlashingNowOrRecently 7 条指令 → 余量 >= 0 ⇒ 窗口 = **17 tick**\n" +
            "  DamageFlasher::get_CurColor             9 条指令\n" +
            "    IL call get_DamageFlashTicksLeft → ldc.r4 16 → div → Color.Lerp(white, 受击色, 余量/16f)\n" +
            "  着色进入肖像的两处（都被上面同一个余量驱动）\n" +
            "    PawnRenderer::GetDrawParms  IL ldfld flasher → IL get_CurColor\n" +
            "      → IL stfld **PawnDrawParms::tint**\n" +
            "    PawnRenderer::OverrideMaterialIfNeeded IL ldfld flasher → IL **GetDamagedMat(Material)**\n" +
            "改什么（Prefix / Postfix，不改任何 IL、不用 Transpiler）\n" +
            "  SetAnimatedPortraitsDirty 的 **Prefix**：读 (TicksGame, 新伤害代号)；\n" +
            "    与上一次**实际放行**时完全相同 ⇒ return false 跳过整个方法体（O(1) 返回）；\n" +
            "    不同 ⇒ 记录这一对值并 return true 放行原实现。\n" +
            "  DamageFlasher::Notify_DamageApplied 的 **Postfix**：自增「新伤害代号」。\n" +
            "为什么必须有第二个轴（完备性）：全程序集字段普查 lastDamageTick ——\n" +
            "  命中 2 处 = ldfld(get_DamageFlashTicksLeft) + **stfld(Notify_DamageApplied IL，唯一写点)**；\n" +
            "  正对照 flasher 命中 4 处（扫描器活着）。\n" +
            "  ⇒ 闪红状态只可能由 Notify_DamageApplied 改变 ⇒ 挂它即可保证门完备，\n" +
            "    不必假设「大概没有别的入口」。\n" +
            "**明确不覆盖**（不得据此把下列条目记已修复）\n" +
            "  ·  每帧双遍扫描的**每条目**那半：本模块只砍冗余帧，每 tick 一次的\n" +
            "    O(组数×条目数) 遍历仍在（桶内 get_Expired / IsAnimated 一条未少）⇒ 仍属未覆盖部分；\n" +
            "  （Get 内 PortraitParams 构造 + Remove/Add）的每 tick 成本\n" +
            "    那是**非闪红**条目也在付的钱，本模块一字未碰 ⇒ 仍属未覆盖部分；\n" +
            "  · 非闪红来源的标脏（PortraitsCache::SetDirty 的 14 处调用点）完全未触碰。\n" +
            "行为差异面（点名会变的东西）\n" +
            "  ① **玩家可见面：无。** 同一 TicksGame 下 CurColor 与 GetDamagedMat 的入参完全相同，\n" +
            "     渲染树状态也没变 ⇒ 被跳过的那些帧，原版重渲出来的 RT 与上一帧**逐位相同**，\n" +
            "     跳过重渲只是不再把同样的像素写一遍。跨 tick 时门必然打开，闪红淡出照常。\n" +
            "  ② 受击瞬间：本 tick 内若先标脏后受伤，「新伤害代号」变化 ⇒ 门立刻重新打开，\n" +
            "     当帧即被标脏 ⇒ 闪红**不会出现任何延迟**（这是加第二个轴的全部理由）。\n" +
            "  ③ 暂停：TicksGame 冻结 ⇒ 门保持关闭；但暂停时 IsAnimated 恒为假\n" +
            "     （Current.ProgramState != 2，IsAnimated IL ldc.i4.2 bne），原版也标不了任何人，\n" +
            "     两边一致。恢复后 TicksGame 继续推进或代号已变，门自然重新打开。\n" +
            "  ④ 缓存结构：本模块**不删不加**任何缓存条目，只是不重复写 Dirty 位。\n" +
            "     内存占用、RenderTexture 数量、玩家存档字段、Def：**一个字节都没变**。\n" +
            "安全阀\n" +
            "  1. 补丁靶缺失 / SetAnimatedPortraitsDirty 指令条数 != 89 / PortraitsCacheUpdate 指令条数 != 3\n" +
            "     ⇒ Validate 返回非 null ⇒ Block 自己，模块不装；\n" +
            "  2. 成本本体指纹：SetAnimatedPortraitsDirty 内 IsAnimated 恰 1 次、CachedPortrait::get_Dirty\n" +
            "     恰 1 次、PortraitsCacheUpdate 内 SetAnimatedPortraitsDirty 恰 1 次；任一不符即 Block；\n" +
            "  3. 合法性指纹（着色确为 tick 的纯函数）：get_CurColor 内 get_DamageFlashTicksLeft 恰 1 次、\n" +
            "     get_DamageFlashTicksLeft 内 TickManager::get_TicksGame 恰 1 次；不符即 Block\n" +
            "     （一旦上游把闪红改成按帧取值，本模块的前提消失，必须停装而不是继续跑）；\n" +
            "  4. ★判据自带负对照（证明判据能失败，不是恒真）\n" +
            "     get_DamageFlashTicksLeft 在 SetAnimatedPortraitsDirty 内必须为 **0**、\n" +
            "     而在 get_CurColor 内必须为 **1** —— 同一成员在两处一零一非零；\n" +
            "     且对照方法必须解出非空指令表（避免「解不出来所以恒 0」的假阴性）；\n" +
            "  5. 门未开（Gate.CanUse 假，含非主线程）⇒ Prefix 立刻 return true 放行原实现，\n" +
            "     一个字段都不碰；Find.TickManager 取不到 ⇒ 同样放行，并把记忆位复位（自愈）；\n" +
            "  6. Prefix 内**任何**异常都被吞掉并 Gate.Block，绝不向游戏主循环抛出\n" +
            "     （异常路径一律 fail-open = 放行原实现，成本复现而非行为改变）。";

        // ── 1.7 实测指纹（全部来自本轮 IL 实读，非抄文档）────────────────────
        private const int ExpectedSetAnimatedInstrs = 89;   // SetAnimatedPortraitsDirty()
        private const int ExpectedCacheUpdateInstrs = 3;    // PortraitsCacheUpdate()
        private const int ExpectedFlasherDamageInstrs = 9;  // DamageFlasher.Notify_DamageApplied()
        private const int FlashTicksTotalFromIl = 16;       

        private const string DamageFlasherTypeName = "Verse.DamageFlasher";

        private static MethodBase TargetSetAnimated, TargetDamageNotify;
        private static MethodBase MIsAnimated, MGetDirty, MGetCurColor, MGetTicksLeft, MGetTicksGame;

        // 门的记忆。s_lastTick 用 int.MinValue 作「从未执行过」的哨兵：
        
        private static int s_lastTick = int.MinValue;
        private static int s_lastEpoch = int.MinValue;
        private static int s_damageEpoch;
        private static long s_ran, s_skipped, s_damageEvents, s_faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>(2);
            TargetSetAnimated = AccessTools.Method(typeof(RimWorld.PortraitsCache),
                "SetAnimatedPortraitsDirty", new Type[0]);
            if (TargetSetAnimated != null) list.Add(TargetSetAnimated);

            Type flasher = typeof(Verse.DamageFlasher);
            if (flasher != null)
            {
                TargetDamageNotify = AccessTools.Method(flasher,
                    "Notify_DamageApplied", new Type[] { typeof(Verse.DamageInfo) });
                if (TargetDamageNotify != null) list.Add(TargetDamageNotify);
            }
            return list.ToArray();
        }

        // ⚠ 2026-10-20：类级 [HarmonyTargetMethods] 已移除（改由各补丁方法用方法级
        //   [HarmonyPatch] 声明自己的靶）—— 实测二者不能并存（挂载实测）。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。

        // ── Validate：锚点断言 + 负对照，**不依赖 Targets() 已跑过** ────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1481要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1481宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(RimWorld.PortraitsCache),
                "SetAnimatedPortraitsDirty", new Type[0]);
            if (self == null) return "G1481原RimWorld.PortraitsCache.SetAnimatedPortraitsDirty()缺失（补丁靶不存在）";
            TargetSetAnimated = self;

            Type flasher = typeof(Verse.DamageFlasher);
            if (flasher == null) return "G1481原" + DamageFlasherTypeName + "类型解析失败（闪红轴失效）";
            MethodBase dmg = AccessTools.Method(flasher, "Notify_DamageApplied",
                new Type[] { typeof(Verse.DamageInfo) });
            if (dmg == null) return "G1481原DamageFlasher.Notify_DamageApplied(DamageInfo)缺失（闪红轴失效）";
            TargetDamageNotify = dmg;

            // 闪红链上的三个读方法：合法性锚点要用
            MGetCurColor = AccessTools.Method(flasher, "get_CurColor", new Type[0]);
            if (MGetCurColor == null) return "G1481原DamageFlasher.get_CurColor缺失（着色轴失效）";
            MGetTicksLeft = AccessTools.Method(flasher, "get_DamageFlashTicksLeft", new Type[0]);
            if (MGetTicksLeft == null) return "G1481原DamageFlasher.get_DamageFlashTicksLeft缺失（着色轴失效）";

            MethodBase cacheUpdate = AccessTools.Method(typeof(RimWorld.PortraitsCache),
                "PortraitsCacheUpdate", new Type[0]);
            if (cacheUpdate == null) return "G1481原PortraitsCache.PortraitsCacheUpdate()缺失（驱动面不可验证）";

            MIsAnimated = AccessTools.Method(typeof(RimWorld.PortraitsCache), "IsAnimated",
                new Type[] { typeof(Verse.Pawn) });
            if (MIsAnimated == null) return "G1481原PortraitsCache.IsAnimated(Pawn)缺失（成本本体锚点不可构造）";

            Type cachedPortrait = NestedType("CachedPortrait");
            if (cachedPortrait == null) return "G1481原嵌套类型 PortraitsCache+CachedPortrait 解析失败";
            MGetDirty = AccessTools.Method(cachedPortrait, "get_Dirty", new Type[0]);
            if (MGetDirty == null) return "G1481原CachedPortrait.get_Dirty缺失（成本本体锚点不可构造）";

            MGetTicksGame = AccessTools.Method(typeof(Verse.TickManager), "get_TicksGame", new Type[0]);
            if (MGetTicksGame == null) return "G1481原TickManager.get_TicksGame缺失（tick 轴失效）";

            // ── 指纹①：补丁靶的方法体 ─────────────────────────────────────────
            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1481原SetAnimatedPortraitsDirty IL 解码失败：" + why;
            if (body.Count != ExpectedSetAnimatedInstrs)
                return "G1481原SetAnimatedPortraitsDirty 指令条数=" + body.Count + "，要求"
                    + ExpectedSetAnimatedInstrs + "（1.7 实测 89；不符说明方法体已变，须重新取证）";

            List<G240.Ins> upd; string why2;
            if (!TryDecode(cacheUpdate, out upd, out why2)) return "G1481原PortraitsCacheUpdate IL 解码失败：" + why2;
            if (upd.Count != ExpectedCacheUpdateInstrs)
                return "G1481原PortraitsCacheUpdate 指令条数=" + upd.Count + "，要求"
                    + ExpectedCacheUpdateInstrs + "（1.7 实测 3；不符说明驱动面已变）";
            if (CountCall(upd, self) != 1)
                return "G1481锚点失败：PortraitsCacheUpdate 内 SetAnimatedPortraitsDirty 命中数="
                    + CountCall(upd, self) + "，要求1（驱动面唯一性）";

            List<G240.Ins> dmgBody; string why3;
            if (!TryDecode(dmg, out dmgBody, out why3)) return "G1481原Notify_DamageApplied IL 解码失败：" + why3;
            if (dmgBody.Count != ExpectedFlasherDamageInstrs)
                return "G1481原Notify_DamageApplied 指令条数=" + dmgBody.Count + "，要求"
                    + ExpectedFlasherDamageInstrs + "（1.7 实测 9；闪红唯一写点已变）";

            // ── 指纹②：成本本体（闭环保留下来的那两处判据）────────────────────
            int nAnim = CountCall(body, MIsAnimated);
            if (nAnim != 1)
                return "G1481锚点失败：SetAnimatedPortraitsDirty 内 IsAnimated 命中数=" + nAnim + "，要求1";
            int nDirty = CountCall(body, MGetDirty);
            if (nDirty != 1)
                return "G1481锚点失败：SetAnimatedPortraitsDirty 内 CachedPortrait::get_Dirty 命中数="
                    + nDirty + "，要求1";

            // ── 指纹③：★合法性 —— 闪红着色确为 TicksGame 的纯函数 ─────────────
            List<G240.Ins> curColor; string why4;
            if (!TryDecode(MGetCurColor, out curColor, out why4)) return "G1481原get_CurColor IL 解码失败：" + why4;
            int nLeftInCur = CountCall(curColor, MGetTicksLeft);
            if (nLeftInCur != 1)
                return "G1481合法性锚点失败：get_CurColor 内 get_DamageFlashTicksLeft 命中数="
                    + nLeftInCur + "，要求1（着色不再由闪红余量驱动 ⇒ 本模块前提消失，必须停装）";

            List<G240.Ins> ticksLeft; string why5;
            if (!TryDecode(MGetTicksLeft, out ticksLeft, out why5)) return "G1481原get_DamageFlashTicksLeft IL 解码失败：" + why5;
            int nTickInLeft = CountCall(ticksLeft, MGetTicksGame);
            if (nTickInLeft != 1)
                return "G1481合法性锚点失败：get_DamageFlashTicksLeft 内 TickManager::get_TicksGame 命中数="
                    + nTickInLeft + "，要求1（闪红余量不再读 TicksGame ⇒ 同一 tick 内可能重渲出不同像素，必须停装）";

            // ★负对照：同一成员 get_DamageFlashTicksLeft 在补丁靶内必须为 0，
            //   而在 get_CurColor 内为 1 —— 一零一非零，证明判据真的会失败。
            int nLeftHere = CountCall(body, MGetTicksLeft);
            if (nLeftHere != 0)
                return "G1481负对照失败：SetAnimatedPortraitsDirty 内 get_DamageFlashTicksLeft 命中数="
                    + nLeftHere + "，要求0";
            // 对照表本身必须非空，避免「解不出来所以恒 0」的假阴性
            if (ticksLeft.Count == 0 || curColor.Count == 0)
                return "G1481负对照失败：对照方法解出 0 条指令，对照无效";

            // ── 目标解析未被同名成员顶替 ─────────────────────────────────────
            if (self.Name != "SetAnimatedPortraitsDirty" || self.DeclaringType != typeof(RimWorld.PortraitsCache))
                return "G1481目标解析异常：补丁靶=" + (self.DeclaringType == null ? "null" : self.DeclaringType.FullName)
                    + "::" + self.Name;
            if (dmg.DeclaringType == null || dmg.DeclaringType.Name != "DamageFlasher")
                return "G1481目标解析异常：闪红轴靶=" + (dmg.DeclaringType == null ? "null" : dmg.DeclaringType.FullName)
                    + "::" + dmg.Name;

            return null;
        }

        // ── 补丁体：三个补丁方法，各挂各的靶 ────────────────────────────────────
        // ⚠ 2026-10-20 修（真程序集挂载实测：patched=0 静默零挂载）：
        //   ① 补丁体原本在**嵌套类**里（SetAnimatedPatch / SetAnimatedPost / DamageNotifyPatch），
        //      而 Core.cs:3695 的 `CreateClassProcessor(s.PatchClass).Patch()` **只处理外层类型、
        //      不递归扫描嵌套类型** ⇒ 三个嵌套类里的补丁体一次都没被看见 ⇒ 零挂载且不报错。
        //      ⇒ 三个补丁体**提到顶层类 G1481**（宿主类型名一个都没改：
        //      RimWorld.PortraitsCache / Verse.DamageFlasher 原样）。
        //   ② 顶层类 G1481 的类级特性是**裸** [HarmonyPatch] ⇒ Harmony 会**按名字**捞名为
        //      "Prefix"/"Postfix" 的方法（挂载实测）。故三个补丁方法
        //      **刻意不叫** Prefix/Postfix（改成 Xxx_Prefix / Xxx_Postfix），
        //      只由 [HarmonyPrefix]/[HarmonyPostfix] 标记这一条路径被认领。
        //   ③ 形参：两个靶都是 void 且本模块只用到 tick/纪数（不用入参）⇒ 补丁方法无参，
        //      不存在形参名不匹配的风险。
        //      靶形状已由独立 IL 实读核对：
        //      PortraitsCache.SetAnimatedPortraitsDirty 282 字节/89 条（静态 void，无参）；
        //      DamageFlasher.Notify_DamageApplied 31 字节/9 条（实例 void，入参 DamageInfo dinfo）。
        
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。
        [HarmonyPatch(typeof(RimWorld.PortraitsCache), "SetAnimatedPortraitsDirty")]
        [HarmonyPrefix]
        public static bool SetAnimatedPortraitsDirty_Prefix() { return G1481.SetAnimatedPrefix(); }

        [HarmonyPatch(typeof(RimWorld.PortraitsCache), "SetAnimatedPortraitsDirty")]
        [HarmonyPostfix]
        // 只在真正放行的那一帧记账（跳过时 Prefix 已 return false，此 Postfix 不会跑）
        public static void SetAnimatedPortraitsDirty_Postfix() { G1481.OnRan(); }

        // ── Prefix：与上一次实际放行时同键 ⇒ 跳过（同一 tick 内的重复渲染逐位冗余）──
        private static bool SetAnimatedPrefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 门未开 → 放行原实现
            try
            {
                if (Current.Game == null)
                {
                    // 主菜单期无局：Find.TickManager getter 自身解引用 Current.Game 会抛
                    // NullReferenceException（下面的 tm==null 判断够不着）⇒ 先判空、复位记忆、放行原实现
                    s_lastTick = int.MinValue;
                    s_lastEpoch = int.MinValue;
                    return true;
                }
                Verse.TickManager tm = Find.TickManager;
                if (tm == null)
                {
                    // 主菜单 / 未开局：读不到 tick 就无法证明冗余 ⇒ 放行，并把记忆复位（自愈）
                    s_lastTick = int.MinValue;
                    s_lastEpoch = int.MinValue;
                    return true;
                }
                int tick = tm.TicksGame;
                if (tick == s_lastTick && s_damageEpoch == s_lastEpoch)
                {
                    if (State != null) State.Hits++;
                    s_skipped++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // ★跳过整个方法体：本次标脏与上次同键 ⇒ 重渲逐位冗余
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 键变了（tick 推进了 / 有新伤害）→ 放行，Postfix 记账
            }
            catch (Exception ex)
            {
                s_faults++;
                Gate.Block(State, "G1481.闪红同刻去重/" + Gate.Desc(ex));
                s_lastTick = int.MinValue;   // fail-open：记忆复位，下帧重新放行
                s_lastEpoch = int.MinValue;
                return true;
            }
        }

        private static void OnRan()
        {
            try
            {
                if (Current.Game == null) return;   // 主菜单期无局：静默早退，不碰 Find.TickManager、不记异常账
                Verse.TickManager tm = Find.TickManager;
                if (tm == null) return;
                s_lastTick = tm.TicksGame;
                s_lastEpoch = s_damageEpoch;
                s_ran++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1481", e); /* 记账失败不影响已放行的原实现 */ }
        }

        // ⚠ DamageFlasher 已实测为 **public**（运行期访问性普查：IsPublic=True，
        
        [HarmonyPatch(typeof(Verse.DamageFlasher), "Notify_DamageApplied")]
        [HarmonyPostfix]
        public static void Notify_DamageApplied_Postfix() { G1481.OnDamage(); }

        private static void OnDamage()
        {
            
            
            unchecked { s_damageEpoch++; }
            s_damageEvents++;
        }

        public static void Clear()
        {
            s_ran = s_skipped = s_damageEvents = s_faults = 0;
            s_lastTick = int.MinValue;
            s_lastEpoch = int.MinValue;
            s_damageEpoch = 0;
        }

        public static string Report()
        {
            return "G1481 放行=" + s_ran + "｜同刻跳过=" + s_skipped + "｜新伤害事件=" + s_damageEvents + "｜判据故障=" + s_faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1481 放行=" + s_ran + "｜同刻跳过=" + s_skipped + "｜新伤害事件=" + s_damageEvents
                + "｜判据故障=" + s_faults + "｜指令条数指纹=" + ExpectedSetAnimatedInstrs
                + "｜闪红窗口常量(IL 实读)=" + FlashTicksTotalFromIl + "+1 tick";
        }

        // 按名字解析嵌套类型（不写死嵌套类型名，兼容其可见性）
        private static Type NestedType(string name)
        {
            foreach (Type t in typeof(RimWorld.PortraitsCache)
                         .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                if (t.Name == name) return t;
            return null;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want)
        {
            int n = 0;
            foreach (G240.Ins c in body)
                if ((c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && c.operand is MethodBase mb && mb == want) n++;
            return n;
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                d[(short)v] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1481", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1481", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G1481", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G1481", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G1481", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
