using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // =====================================================================
    // G1911 — 派对 LordToil 每 tick 把「在场判定」算两遍：
    //        基类 LordToil_Gathering.LordToilTick 逐 pawn 调一次
    //        GatheringsUtility.InGatheringArea 记 presentForTicks；
    //        覆写 LordToil_Party.LordToilTick 紧接着**再遍历同一批 pawn、
    //        用同一组实参**再调一次，只为了决定要不要 GainJoy。
    //        本模块把第二次调用换成复用第一次的结果 ⇒ 每 tick 每参与者
    //        2 次 InGatheringArea（含 GetRoom / GetEdifice / Reachability.CanReach）
    //        降为 1 次，其余逐字不动。
    //        模块号段 G1911-G1914 · 本文件是其中一员的 IL 取证说明
    //
    // 对应优化条目（**仅此一条**）：
    
    //   标题：「聚会/派对/仪式类 LordToil_Gathering 每 tick 逐 pawn 判定 InGatheringArea
    //         （含 GetRoom/可达性查询）并维护 presentForTicks 字典，Party 叠加第二轮逐 pawn GainJoy」
    //
    // ⚠⚠ 本模块的终态说明 = **部分覆盖（不记已修复）**，不是「已修复」。
    //    条目描述列出三笔成本，本模块只消掉其中「重复的第二遍在场判定」这一半：
    //      (a) 每 tick 逐 pawn 判 InGatheringArea   → **仍在**（基类那一次必须保留）
    //      (b) presentForTicks 字典维护              → **仍在**（它是存档字段，见下）
    //      (c) Party 叠加第二轮                     → **判定次数减半，GainJoy 一次不少**
    //    部分覆盖规则：只消除一部分条目所列成本 ⇒ 条目不记「已修复」，按部分覆盖处理。
    //
    // ── 宿主与工具（本次实测，非抄文档）──────────────────────────────────
    //   Assembly-CSharp.dll（1.7 宿主）
    //     sha256 eff7d97949f919fb2b151ebfb906e9be749b63410b7dbda78eeebb7972b245c3
    //     = Core.cs 的 GameHash17c（**当场 Get-FileHash 实算比对通过**）
    //   Harmony 0Harmony.dll 2,532,864 B
    //     sha256 c8ef7856b2be3cf24b345c9b5c2f197f68fcf92649635064fce7b3ccc8f77cb0
    
    //     阳性对照 Alert_SlaveRebellionLikely::GetMostRebelliousPawn = 81 B / 25 指令
    
    
    
    
    //
    // ── 1.7 IL 实证（逐条可核）────────────────────────────────────────────
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    //
    //   RimWorld.GatheringsUtility::InGatheringArea(IntVec3,IntVec3,Map)
    
    //     GetEdifice + TraverseParms.For + Map.reachability.CanReach + NeedsToPassDoor。
    
    //     ⇒ 同 tick、同 pawn、同实参调用两次，第二次必然是第一次的缓存命中，
    //       **返回值逐位相同**，且不改任何游戏状态。
    //
    // ── ★ 等价性论证（逐条机械可核）────────────────────────────────────────
    //   ① **实参逐项相同**：两遍都取 `lord.ownedPawns[i].Position`、`this.spot`、`this.Map`，
    
    
    //   ② **两遍之间没有移动**：基类 LordToilTick 的循环体只做
    //      `InGatheringArea` + `presentForTicks` 的 ContainsKey/Add/get/set
    
    //      因此第二遍读到的 Position 与第一遍**逐 tick 相同**。
    //   ③ **判定函数是纯查询**：`InGatheringArea` 体内无随机数、无写、无堆分配
    //      （`Reachability.CanReach` 只读区域缓存；第二遍本来也只是命中缓存）。
    //      ⇒ 同实参 ⇒ 同返回值。
    //   ④ **控制流逐条对齐**：本模块把第一遍结果存进复用的 `bool[]`，
    
    
    //      与原版完全一致。
    //   ⑤ **随机流**：`InGatheringArea` 与 `Need_Joy::GainJoy`（92 B / 36 指令，
    //      见 IL 取证记录）**都不含任何随机数调用**，
    //      本模块也不引入 ⇒ 随机数消耗次数与顺序不变 ⇒ **联机不会因此失同步**。
    //
    // ── 为什么本模块**只记部分覆盖**（不记已修复）────────────────────
    //   条目描述列出三笔，本模块只消掉「重复的第二遍判定」这一半：
    //     (a) 每 tick 逐 pawn 判 InGatheringArea → **仍在**。基类那一遍是
    //         presentForTicks 的唯一写入点，不能省。
    //     (b) 维护 presentForTicks 字典 → **仍在**，且**不能省**：
    //         IL 实读 LordToilData_Gathering::ExposeData 含
    
    //         且被 LordJob_Ritual::ApplyOutcome / LordJob_Joinable_Party::ApplyOutcome /
    //         LordJob_BestowingCeremony::FinishCeremony / RitualUtility::TargetOfRitual
    //         等**读取来决定仪式结局**。省它 = 改玩法，不是改性能。
    //     (c) Party 叠加第二轮 → 判定次数 2N→N，**GainJoy 一次不少**。
    //   ⇒ 机制只消除一部分条目所列成本，条目不记「已修复」（按部分覆盖处理），本模块不宣称 (a)(b) 已被处理。
    //
    // ── 安全阀（fail-closed，完整写入本段）──────────────────────────────
    //   目标解析失败 / 声明类型不符 / 非实例 / 参数数 ≠ 0 / 返回类型 ≠ void /
    
    //   或被调方法名漂移 / 基类方法体非 149 B 且非 58 指令 /
    //   `LordToil_Gathering::spot` 或 `LordToil_Party::joyPerTick` 字段缺失 /
    //   `LordToilData_Gathering::presentForTicks` 类型不符 / 负对照命中数 ≠ 0
    //   ⇒ Validate() 返回非 null ⇒ Gate Block，**永不安装**。
    //   运行期降级门：
    //     · **纯读阶段（A）**任何异常 ⇒ `return true` 放行原实现
    //       （此刻**尚未改动任何游戏状态**，放行绝不产生重复计数）；
    //     · **写阶段（B）刻意不加 try/catch** —— 原版这两个循环也没有 try/catch，
    //       异常应当照原样向外传播；这里若吞掉再 `return true`，会让原体重跑一遍
    //       已经写过的 presentForTicks 计数 ⇒ **重复计数**。故宁可不包。
    //     · `lord` / `ownedPawns` / `Data` / `presentForTicks` 任一为 null
    //       ⇒ `return true` 交还原实现，**绝不代劳**原版会抛的 NullReferenceException。
    //
    // ── 生效性检查 ────────────────────────────────────────────────────────
    //   本机制**不含任何时间窗 / 节奏门 / 计数门**：`LordToil_Party::LordToilTick`
    //   由 `Lord.LordTick` **每 tick** 调一次（1.7 IL 实读 LordManagerTick 第一循环
    
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
    //   本模块**不读也不改**任何节奏常量。
    //
    // ── 设计优先序────────────────────────────────────────────
    //   ① postfix 观测：改写体内那一次调用 ⇒ 不可（postfix 不能阻止原调用）。
    //   ② 精确锚点：只挂 `RimWorld.LordToil_Party::LordToilTick()` 一个方法。
    //   ③ 兼容挂载点核查：既有兼容清单
    //      只含 `LordManager::AddLord` / `LordManager::RemoveLord`，**与本模块目标不同**。
    //   ④ transpiler：不需要。prefix 跳过原体即可。
    //
    // ── 目标声明（开工前手工核对了两张表）──────────────────────────────
    //   本模块只碰 `RimWorld.LordToil_Party::LordToilTick()` **一个方法**。
    //   ⚠ 同批相邻模块（G1907，目标 LordToil_AssaultThings::UpdateAllDuties）
    //     与本模块的键集互不相交，不涉及。
    // =====================================================================
    [LeanModule("G1911", "派对 LordToil 每 tick 重复的在场判定：第二遍 InGatheringArea 复用第一遍结果", 2, HostGen.V17)]
    public static class G1911
    {
        public static ModuleState State;
        public const string ContractId = "G1911.D2.6.gathering-party-single-inarea.v1";

        public const string ContractDescription =
            "本模块优化派对聚会的在场判定：同一 tick 内每个参加者只判定一次，第二遍复用第一遍的结果。\n" +
            "**本条终态 = 部分覆盖（不记已修复）。**\n" +
            "\n" +
            "改什么：玩家开派对时，游戏每 tick 都要问一遍「每个参加的人还在不在派对范围内」。\n" +
            "1.7 实读 `LordToil_Party.LordToilTick` 发现这个问题**在同一 tick 里被问了两遍**\n" +
            "先由基类 `LordToil_Gathering.LordToilTick` 问一遍并把答案累加进出席计数，\n" +
            "紧接着覆写方法**再遍历同一批人、用完全相同的实参**问第二遍，第二遍的答案只用来\n" +
            "决定「要不要给他加一点快乐值」。本模块让第二遍直接复用第一遍的结果。\n" +
            "\n" +
            "消掉的（1.7 IL 实测，逐条可核）：每个参加者每 tick 少一次\n" +
            "`GatheringsUtility.InGatheringArea`（方法体 239 字节 / 90 指令），\n" +
            "该函数内部会做 1~2 次 `GridsUtility.GetRoom`，或一次 `GetEdifice` +\n" +
            "`Reachability.CanReach` + `NeedsToPassDoor`。\n" +
            "⇒ 每 tick 每参加者的在场判定从 **2 次降为 1 次**。\n" +
            "\n" +
            "为什么结果和原版一样（逐条可核，不是「应该没事」）\n" +
            "  · 两遍的三个实参逐项相同：同一个 `lord.ownedPawns[i].Position`、同一个\n" +
            "    `spot`、同一个 `Map`，同样的下标升序、同样的循环上界。\n" +
            "  · 两遍之间没有任何东西移动人：基类那个循环只写 `presentForTicks`，\n" +
            "    不调任何 Pawn/Thing 的写方法。\n" +
            "  · `InGatheringArea` 是**纯查询**（无随机数、无写、无堆分配；局部变量被编译成\n" +
            "    栈上 display class），同实参必得同返回值。\n" +
            "  · `GainJoy` 的调用**次数、顺序、`joy == null` 判空**与原版完全一致。\n" +
            "  · 随机流：这两段代码都不含随机数，本模块也不引入 ⇒ **联机不会失同步**。\n" +
            "\n" +
            "为什么只记部分覆盖（标题列出三笔，这里只消掉其中重复的一半）\n" +
            "  · 「每 tick 逐 pawn 判 InGatheringArea」→ **仍在**。基类那一遍是出席计数的\n" +
            "    唯一写入点，省不得。\n" +
            "  · 「维护 presentForTicks 字典」→ **仍在，且不能省**。IL 实读\n" +
            "    `LordToilData_Gathering.ExposeData` 里有 `ldstr \"presentForTicks\"`\n" +
            "    ⇒ 它是**存档字段**；`LordJob_Ritual.ApplyOutcome`、\n" +
            "    `LordJob_Joinable_Party.ApplyOutcome`、`LordJob_BestowingCeremony.FinishCeremony`、\n" +
            "    `RitualUtility.TargetOfRitual` 都读它来决定**仪式的结局**。\n" +
            "    省它 = 改玩法，不是改性能。\n" +
            "  · 「Party 叠加第二轮」→ 判定次数减半，但 GainJoy 一次不少。\n" +
            "\n" +
            "行为差异面（逐字写明，不写「改行为」三个字）\n" +
            "  · **玩家看到的**：谁加了多少快乐值、谁被记了多少出席 tick —— 与原版**逐位相同**。\n" +
            "  · **存档字段**：本模块**一个存档字段都不写**。`presentForTicks` 的每一次\n" +
            "    ContainsKey / Add / get / set 都与原版在同一 tick、同一顺序发生。\n" +
            "  · **判空时机**：`p.needs.joy` 的取法照抄原版 IL —— 原版**只判 joy 是否为 null、\n" +
            "    不判 needs 是否为 null**；本模块照抄（`p.needs.joy`），needs 为 null 时照原样抛\n" +
            "    NullReferenceException，不代劳也不吞掉。\n" +
            "  · **内存**：新增 1 个静态 `bool[]`（在场结果暂存），长度按最大party规模增长后\n" +
            "    不再增长；不随人数线性累积。\n" +
            "  · **异常时机**：纯读阶段失败一律交还原实现（此刻尚未写任何状态，\n" +
            "    不会出现重复计数）；写阶段**刻意不包 try/catch** —— 原版两个循环也没有，\n" +
            "    若这里吞掉异常再 `return true`，原体会重跑并把出席计数**多加一遍**。\n" +
            "\n" +
            "安全阀\n" +
            "  · Validate 十三道判据（目标解析 / 声明类型 / 实例无参 / 返回 void /\n" +
            "    方法体恰 ... 字节 / 恰 41 条指令 / 五个锚点偏移的 opcode 与被调方法名逐个对上 /\n" +
            "    体内 InGatheringArea 命中数 = 1 / 基类方法体恰 149 字节且恰 58 条指令且\n" +
            "    体内 InGatheringArea 命中数 = 1 / `spot` 与 `joyPerTick` 字段存在且非静态 /\n" +
            "    `presentForTicks` 字段类型为 Dictionary<Pawn,int> / 负对照 6 项精确 0 命中），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · `lord` / `ownedPawns` / `Data` / `presentForTicks` 任一为 null ⇒ 一律 `return true`\n" +
            "    交还原实现，**绝不**代劳原版会抛的 NullReferenceException。\n" +
            "\n" +
            "生效性：本机制**不含任何时间窗 / 节奏门 / 计数门**，对 `LordToilTick` 的\n" +
            "每一次调用都生效；该方法由 `LordManagerTick` 第一循环每 tick 调一次\n" +
            "⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。本模块不读也不改任何节奏常量。\n" +
            "\n" +
            "挂载点（一个，Targets 如实返回，供冲突检查按真实身份比对）\n" +
            "  1. RimWorld.LordToil_Party::LordToilTick\n" +
            "     —— Prefix：`return true` 放行原实现；正常路径 `return false` 跳过原体，\n" +
            "        由本模块复现同两遍循环，但第二遍读第一遍的结果。\n" +
            "目标声明：只碰上述**一个方法**；不碰 `LordToil_Gathering::LordToilTick`、\n" +
            "  `GatheringsUtility::InGatheringArea`、`Need_Joy::GainJoy` 本体、\n" +
            "  任何 `LordManager` 成员，也不碰 `LordToil_Ritual::UpdateAllDuties`（G1912 的目标方法）。";

        // ── 1.7 实测指纹（变异对照只改这里；改坏任一 ⇒ Validate 由 PASS 转 blocked）──
        /// <summary>LordToil_Party::LordToilTick() 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 106;
        /// <summary>1.7 实测指令数。</summary>
        private const int ExpectInstrs = 41;
        
        private const int IlBaseCall = 0x01;
        
        private const int IlSpotField = 0x23;
        
        private const int IlGetMapCall = 0x29;
        
        private const int IlInAreaCall = 0x2E;
        
        private const int IlGainJoyCall = 0x57;
        
        private const int IlLoopBr = 0x67;
        /// <summary>基类 LordToil_Gathering::LordToilTick 的 1.7 实测方法体字节数。</summary>
        private const int BaseMethodBodyCodeSize = 149;
        /// <summary>基类方法的 1.7 实测指令数。</summary>
        private const int BaseExpectInstrs = 58;
        
        
        ///   （Validate 报「(非call)」⇒ BLOCK ⇒ 永不安装）。
        
        
        
        
        private const int BaseIlInAreaCall = 0x28;

        private static MethodBase cachedTarget;
        private static FieldInfo spotField;
        private static FieldInfo joyField;

        // ── 在场结果暂存：复用，绝不每次新建 ──────────────────────────────────
        private static bool[] inArea = new bool[0];

        private static long hits, skips, faults;
        // ★ 探针：Slot=清单行号(232)，进入/命中/未命中/回退四个计数点见 Prefix。
        private const int Slot = 231;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            cachedTarget = null; spotField = null; joyField = null;
            hits = 0; skips = 0; faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1911 合并在场判定=" + hits + "｜放行原实现=" + skips + "｜故障=" + faults +
                   "｜暂存长度=" + inArea.Length;
        }

        public static string Report()
        {
            return "G1911 合并在场判定=" + hits + "｜放行原实现=" + skips + "｜故障=" + faults + "｜暂存长度=" + inArea.Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 目标方法 ────────────────────────────────────────────────────────────
        public static MethodBase Target()
        {
            if (cachedTarget != null) return cachedTarget;
            cachedTarget = null;
            try
            {
                Type t = AccessTools.TypeByName("RimWorld.LordToil_Party");
                if (t == null) return null;
                MethodInfo m = AccessTools.Method(t, "LordToilTick", Type.EmptyTypes);
                if (m != null && !m.IsStatic && m.ReturnType == typeof(void) &&
                    m.DeclaringType == t)
                    cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1911 解析 LordToilTick 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            return cachedTarget;
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            if (m.Length != 1) return;
            harmony.Patch(m[0], prefix: new HarmonyMethod(AccessTools.Method(typeof(G1911), "Prefix")));
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate()：锚点 + 负对照（判据必须能 fail→restore）
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1911要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1911宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1911原RimWorld.LordToil_Party.LordToilTick未解析到";
            if (t.DeclaringType == null ||
                t.DeclaringType.FullName != "RimWorld.LordToil_Party")
                return "G1911锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G1911锚点：LordToilTick 变成静态方法，1.7 实测为实例方法";
            if (t.GetParameters().Length != 0) return "G1911锚点：LordToilTick 参数数漂移，1.7 实测为 0";

            MethodInfo m = t as MethodInfo;
            if (m == null) return "G1911锚点：解析到的不是 MethodInfo";
            if (m.ReturnType != typeof(void))
                return "G1911锚点：返回类型=" + m.ReturnType.FullName + "，1.7 实测为 System.Void";

            MethodBody body = m.GetMethodBody();
            if (body == null) return "G1911锚点：LordToilTick 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1911锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G1911锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";

            int nIns = S065IlScan.CountInstructions(m);
            if (nIns < 0) return "G1911锚点：方法体不可读（IL 解码失败）";
            if (nIns != ExpectInstrs)
                return "G1911锚点：指令数=" + nIns + "，1.7 实测 " + ExpectInstrs + "（★成本形态变了）";

            // ★ 本模块消掉的正是「第二遍」—— 体内必须恰有 1 处 InGatheringArea
            //   （第一遍在基类方法里，不在本方法内）。
            int nInArea = S065IlScan.CountCall(m, "InGatheringArea", "RimWorld.GatheringsUtility");
            if (nInArea != 1)
                return "G1911锚点：LordToil_Party.LordToilTick 体内 InGatheringArea 命中数=" + nInArea +
                       "，1.7 实测 1（★「第二遍重复判定」这个前提变了）";
            int nGainJoy = S065IlScan.CountCall(m, "GainJoy", "RimWorld.Need_Joy");
            if (nGainJoy != 1)
                return "G1911锚点：体内 Need_Joy.GainJoy 命中数=" + nGainJoy + "，1.7 实测 1";

            
            string bc = CallTargetName(m, IlBaseCall);
            if (bc != "RimWorld.LordToil_Gathering:LordToilTick")
                return "G1911锚点：IL 调用的是 " + (bc == null ? "(非call)" : bc) +
                       "，1.7 实测 LordToil_Gathering.LordToilTick（★第一遍判定的前提变了）";
            string ia = CallTargetName(m, IlInAreaCall);
            if (ia != "RimWorld.GatheringsUtility:InGatheringArea")
                return "G1911锚点：IL 调用的是 " + (ia == null ? "(非call)" : ia) +
                       "，1.7 实测 GatheringsUtility.InGatheringArea";
            string gm = CallTargetName(m, IlGetMapCall);
            if (gm != "Verse.AI.Group.LordToil:get_Map")
                return "G1911锚点：IL 调用的是 " + (gm == null ? "(非call)" : gm) +
                       "，1.7 实测 LordToil.get_Map";
            string gj = CallTargetName(m, IlGainJoyCall);
            if (gj != "RimWorld.Need_Joy:GainJoy")
                return "G1911锚点：IL 调用的是 " + (gj == null ? "(非call)" : gj) +
                       "，1.7 实测 Need_Joy.GainJoy";
            if (!IsBranchShortAt(m, IlLoopBr))
                return "G1911锚点：IL 不是短分支（★第二遍循环的遍历条件变了）";

            // 本模块读的第二遍实参 2（spot）与 GainJoy 的 joyPerTick —— 字段必须真的在
            string sp = FieldRefOf(m, IlSpotField);
            if (sp != "RimWorld.LordToil_Gathering:spot:Verse.IntVec3")
                return "G1911锚点：IL 读取的是 " + (sp == null ? "(非ldfld)" : sp) +
                       "，1.7 实测 RimWorld.LordToil_Gathering:spot:Verse.IntVec3";

            Type partyType = AccessTools.TypeByName("RimWorld.LordToil_Party");
            if (partyType == null) return "G1911锚点：无法解析 RimWorld.LordToil_Party";
            joyField = AccessTools.Field(partyType, "joyPerTick");
            if (joyField == null)
                return "G1911锚点：LordToil_Party.joyPerTick 字段缺失（★GainJoy 的实参取不到）";
            if (joyField.IsStatic)
                return "G1911锚点：joyPerTick 变成静态字段，1.7 实测为实例字段";
            if (joyField.FieldType != typeof(float))
                return "G1911锚点：joyPerTick 类型=" + joyField.FieldType.FullName + "，1.7 实测 System.Single";

            Type gatheringToil = AccessTools.TypeByName("RimWorld.LordToil_Gathering");
            if (gatheringToil == null) return "G1911锚点：无法解析 RimWorld.LordToil_Gathering";
            if (!gatheringToil.IsAssignableFrom(partyType))
                return "G1911锚点：LordToil_Party 不再继承 LordToil_Gathering（★基类第一遍的前提变了）";
            spotField = AccessTools.Field(gatheringToil, "spot");
            if (spotField == null)
                return "G1911锚点：LordToil_Gathering.spot 字段缺失（★第二遍实参取不到）";
            if (spotField.IsStatic)
                return "G1911锚点：spot 变成静态字段，1.7 实测为实例字段";

            // ★★ 基类方法体也要钉住：本模块的「第一遍结果」完全依赖它仍是
            //   「每 tick 逐 pawn 判一次 InGatheringArea 并写 presentForTicks」。
            MethodInfo baseTick = AccessTools.Method(gatheringToil, "LordToilTick", Type.EmptyTypes);
            if (baseTick == null) return "G1911锚点：找不到基类 LordToil_Gathering::LordToilTick";
            if (baseTick.DeclaringType != gatheringToil)
                return "G1911锚点：LordToil_Gathering.LordToilTick 的声明类型=" +
                       (baseTick.DeclaringType == null ? "(null)" : baseTick.DeclaringType.FullName);
            byte[] bil = null;
            try { MethodBody bb2 = baseTick.GetMethodBody(); if (bb2 != null) bil = bb2.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G1911", e); }
            if (bil == null) return "G1911锚点：基类 LordToilTick 取不到 IL";
            if (bil.Length != BaseMethodBodyCodeSize)
                return "G1911锚点：基类方法体长度=" + bil.Length + "，1.7 实测 " + BaseMethodBodyCodeSize;
            int bIns = S065IlScan.CountInstructions(baseTick);
            if (bIns != BaseExpectInstrs)
                return "G1911锚点：基类指令数=" + bIns + "，1.7 实测 " + BaseExpectInstrs;
            int bInArea = S065IlScan.CountCall(baseTick, "InGatheringArea", "RimWorld.GatheringsUtility");
            if (bInArea != 1)
                return "G1911锚点：基类体内 InGatheringArea 命中数=" + bInArea + "，1.7 实测 1";
            string bia = CallTargetName(baseTick, BaseIlInAreaCall);
            if (bia != "RimWorld.GatheringsUtility:InGatheringArea")
                return "G1911锚点：基类 IL 调用的是 " + (bia == null ? "(非call)" : bia) +
                       "，1.7 实测 GatheringsUtility.InGatheringArea";

            // 本模块写 presentForTicks —— 字段必须存在且类型不变（它是存档字段）
            Type dataType = AccessTools.TypeByName("RimWorld.LordToilData_Gathering");
            if (dataType == null) return "G1911锚点：无法解析 RimWorld.LordToilData_Gathering";
            FieldInfo pft = AccessTools.Field(dataType, "presentForTicks");
            if (pft == null)
                return "G1911锚点：LordToilData_Gathering.presentForTicks 字段缺失（★写入目标不存在）";
            if (pft.IsStatic)
                return "G1911锚点：presentForTicks 变成静态字段，1.7 实测为实例字段";
            if (pft.FieldType != typeof(Dictionary<Pawn, int>))
                return "G1911锚点：presentForTicks 类型=" + pft.FieldType.FullName +
                       "，1.7 实测 System.Collections.Generic.Dictionary`2[Verse.Pawn,System.Int32]";

            // 本模块调用的判定函数必须仍是「3 参、静态、返回 bool」
            Type guType = AccessTools.TypeByName("RimWorld.GatheringsUtility");
            if (guType == null) return "G1911锚点：无法解析 RimWorld.GatheringsUtility";
            MethodInfo iga = AccessTools.Method(guType, "InGatheringArea",
                new Type[] { typeof(IntVec3), typeof(IntVec3), typeof(Map) });
            if (iga == null)
                return "G1911锚点：找不到 InGatheringArea(IntVec3,IntVec3,Map)（★判定函数解析不到）";
            if (!iga.IsStatic) return "G1911锚点：InGatheringArea 变成实例方法，1.7 实测为静态";
            if (iga.ReturnType != typeof(bool))
                return "G1911锚点：InGatheringArea 返回类型=" + iga.ReturnType.FullName + "，1.7 实测 System.Boolean";

            // 负对照：6 个刻意编造的成员必须精确 0 命中（证明判据不是恒真）
            if (AccessTools.Field(gatheringToil, "spotX") != null)
                return "G1911负对照失守：编造字段 LordToil_Gathering.spotX 竟然存在（判据空转）";
            if (AccessTools.Field(partyType, "joyPerTickX") != null)
                return "G1911负对照失守：编造字段 LordToil_Party.joyPerTickX 竟然存在（判据空转）";
            if (AccessTools.Field(dataType, "presentForTicksX") != null)
                return "G1911负对照失守：编造字段 presentForTicksX 竟然存在（判据空转）";
            if (AccessTools.Method(partyType, "LordToilTickX", Type.EmptyTypes) != null)
                return "G1911负对照失守：编造方法 LordToilTickX 竟然解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.LordToil_Partyx") != null)
                return "G1911负对照失守：编造类型 LordToil_Partyx 竟然存在（判据空转）";
            if (S065IlScan.CountCall(m, "InGatheringAreaX", "RimWorld.GatheringsUtility") != 0)
                return "G1911负对照失守：编造被调成员 InGatheringAreaX 的命中数不为 0（判据空转）";

            return null;
        }

        
        private static bool IsBranchShortAt(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1911", e); return false; }
            if (il == null || ilOffset < 0 || ilOffset >= il.Length) return false;
            byte op = il[ilOffset];
            return op >= 0x2C && op <= 0x37;
        }

        
        private static string CallTargetName(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1911", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            if (il[ilOffset] != 0x28 && il[ilOffset] != 0x6F && il[ilOffset] != 0x73) return null;
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            MethodBase called;
            try { called = owner.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G1911", e); return null; }
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        /// <summary>
        
        /// ⚠ 必须把**声明类型**与**字段类型**都带上：只比名字会漏掉同名字段。
        /// </summary>
        private static string FieldRefOf(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1911", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            if (il[ilOffset] != 0x7B) return null;                 
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            FieldInfo f;
            try { f = owner.Module.ResolveField(token); } catch (Exception e) { Probe.ReportException(Slot, "G1911", e); return null; }
            if (f == null || f.DeclaringType == null || f.FieldType == null) return null;
            return f.DeclaringType.FullName + ":" + f.Name + ":" + f.FieldType.FullName;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 前缀：第一遍算一次在场，第二遍复用结果。
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**；守卫一律 return true。
        // ══════════════════════════════════════════════════════════════════════
        private static bool Prefix(LordToil_Party __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (spotField == null || joyField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

            Lord lord = __instance.lord;
            if (lord == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            List<Pawn> owned = lord.ownedPawns;
            if (owned == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            LordToilData_Gathering data = __instance.Data;
            if (data == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

            int n = owned.Count;
            if (n == 0) { hits++; if (State != null) State.Misses++; if (meter) ModuleProbe.Hit(Slot); return false; }

            if (inArea.Length < n) inArea = new bool[n];
            bool[] flags = inArea;

            IntVec3 spot;
            Map map;
            try
            {
                spot = (IntVec3)spotField.GetValue(__instance);
                map = __instance.Map;

                // ── 阶段 A（纯读）：此刻**尚未改动任何游戏状态** ──────────────
                for (int i = 0; i < n; i++)
                {
                    Pawn p = owned[i];
                    
                    //   p 为 null 时原版抛 NRE；这里照抛，异常被接住后交还原实现，
                    //   由原体在同一处抛出同一个 NRE。
                    flags[i] = GatheringsUtility.InGatheringArea(p.Position, spot, map);
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1911", e);
                faults++;
                skips++;
                return true;                      // fail-closed：交还原实现，绝不重复写
            }

            // ── 阶段 B（写）：**刻意不包 try/catch** ────────────────────────
            //   原版这两个循环也没有 try/catch，异常应照原样向外传播。
            //   若这里吞掉异常再 return true，原体会从头重跑并把 presentForTicks
            //   的计数**多加一遍** ⇒ 比不装补丁更糟。
            Dictionary<Pawn, int> dict = data.presentForTicks;
            if (dict == null) { skips++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 让原体照原样抛 NRE

            for (int i = 0; i < n; i++)                    // 第一遍：记出席
            {
                if (!flags[i]) continue;
                Pawn p = owned[i];
                if (!dict.ContainsKey(p)) dict.Add(p, 0);
                dict[p] = dict[p] + 1;
            }

            float joyPerTick = (float)joyField.GetValue(__instance);
            for (int i = 0; i < n; i++)                    // 第二遍：发放 joy（判定复用 flags）
            {
                if (!flags[i]) continue;
                Pawn p = owned[i];
                
                Need_Joy joy = p.needs.joy;
                if (joy == null) continue;                
                joy.GainJoy(joyPerTick, JoyKindDefOf.Social);
            }

            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            if (State != null) State.Misses++;
            return false;                                  // 跳过原体
        }
    }
}
