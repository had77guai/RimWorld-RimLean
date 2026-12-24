// G2454 · 附加 pawn 目标动词「同 tick 同参」记忆
//   —— 消除 Targeter::GetTargetingVerb 对每个附加 pawn 反复做装备/服饰动词全列表 FirstOrDefault 检索

// 合同：G2454.D9.5.targeter-gettargetingverb-memo.v1
//

// 「CurrentTargetUnderMouse的mustBeHittableNowIfNotMelee分支对targetingSourceAdditionalPawns逐个GetTargetingVerb
//   （先遍历equipment.AllEquipmentVerbs再apparel.AllApparelVerbs做FirstOrDefault(SameVerb)谓词匹配，
//   闭包捕获targetingSource每次分配）并对命中verb调CanHitTarget做完整弹道/射程/视线校验」
//
// ══ 二、1.7 程序集 IL 实读（实测）══

//   1.7 程序集 + Harmony 3.0 环境实读。
//   解码器自证：decode-failures=0、unknown-opcode=0

//
// ▓【成本本体】`RimWorld.Targeter::GetTargetingVerb(Verse.Pawn pawn)`（**30 条指令**，Private 实例方法）：
//     先取 `pawn.equipment?.AllEquipmentVerbs`

//                + `call System.Linq.Enumerable::FirstOrDefault/2`      ← **第一次全列表线性检索**（装备动词表）



//                + `call System.Linq.Enumerable::FirstOrDefault/2`      ← **第二次全列表线性检索**（服饰动词表）

//     闭包只捕获 `this`，**每次调用都重新分配**。
//
// ▓【谓词本体】`RimWorld.Targeter::<GetTargetingVerb>g__SameVerb|35_0`（**8 条指令**；经 `ITargetingSource.get_GetVerb` 取目标动词做比较）：



//   ⇒ 谓词的输入 = (候选动词, 目标动词的 verbProps)；目标动词的 verbProps **调用时**才从
//     `this.targetingSource.GetVerb()` 现读 ⇒ 谓词是**读时求值**的，没有捕获任何快照值。
//
// ▓【调用点普查】`GetTargetingVerb` 全程序集静态调用点 = **2**：
//     `RimWorld.Targeter::CurrentTargetUnderMouse`（每帧至多 6 次求值，每次对**每个附加 pawn** 调 1 次）
//     `RimWorld.Targeter::OrderVerbForceTarget`（**输入事件**路径，非每帧）
//   ⇒ 条目原文「多pawn集火瞄准时成本=附加pawn数×每帧扫描次数」的成本主体，
//     正是 CurrentTargetUnderMouse 附加 pawn 循环里那 N 次 GetTargetingVerb。
//
// ══ 三、机制 ══
//   **同 tick 同参记忆**。键 = (① tick 计数 ② pawn 实例 ③ 目标动词的 verbProps 引用)，值 = 该 pawn 的目标动词。
//   命中 ⇒ 写 `__result` 并 **return false**（两趟全列表线性扫描 + 2 次委托分配全部不执行）。
//   未命中 / 守卫不过 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ **tick 计数是「世界新鲜度」的唯一权威凭据**：pawn 的装备/服饰只会在 tick 里变

//     `TickManager::TickManagerUpdate`）⇒ tick 不变 ⇒ 该 pawn 的动词列表不变 ⇒ 答案不会过期。
//   ⚠ 目标动词的 verbProps 进键 ⇒ 玩家换动词 / 目标源换动词 ⇒ 立即重算。
//   ⚠ `GetVerb()` 返回 null 时**放行原实现**（原版此时会在 SameVerb 里 NPE；本模块不改变这一行为）。
//
// ══ 四、路径覆盖 / 点名成员 / 安全阀 / 生效性 ══
// ── 路径覆盖（看路径不看方法名）：成本只发生在
//    「Targeter 激活 → CurrentTargetUnderMouse 的附加 pawn 循环 → GetTargetingVerb(pawn)
//      → AllEquipmentVerbs / AllApparelVerbs 全列表 + Enumerable.FirstOrDefault」这条路径上。
//    本模块的补丁目标 `GetTargetingVerb` **就在这条路径上**（它就是成本本体），命中即整段不执行。
// ── 点名成员核对：该条点名 **3** 个成员，逐条核对：
//    ① `RimWorld.Targeter::GetTargetingVerb` —— 命中时**整个方法体不执行** ⇒ 被消除。
//    ② `Verse.GenCollection::FirstOrDefault()` —— ⚠ **点名成员瑕疵（如实记录，不据此关闭本条）**：
//       1.7 IL 实读显示该条真实调用的是 **`System.Linq.Enumerable::FirstOrDefault/2`**

//       —— 后者在全程序集有 136 个调用点，其中**没有** Targeter::GetTargetingVerb。
//       两趟全列表线性检索的**成本本体**确由本模块消除（它就在 GetTargetingVerb 方法体内），
//       故本条按「承载该条成本的成员」判定，不因方法名写错而关闭本条。
//    ③ `RimWorld.Targeter::IsPawnTargeting(Verse.Pawn)` —— **本模块未覆盖**：它是**输入事件**路径（玩家点击时）而不是每帧路径；

//       它的成本是附加 pawn 表的 O(N) 成员判定，
//       整轮多选下来是 O(N²) 次引用比较（N=20 时约 190 次）⇒ 相对每帧全图扫描可忽略。
//       ⚠ 原文把它与每帧放大写在同一段里，**属点名成员的归因瑕疵**（事实订正，不作为关闭依据）。
//    ⚠ 另：同段点名的 **`Verb::CanHitTarget` 完整弹道/射程/视线校验** 发生在 CurrentTargetUnderMouse 的附加 pawn 循环里，

//      而**不在** `GetTargetingVerb` 方法体内 ⇒ **本模块不消除它**。
//    ⇒ 按「所列路径缺一条即部分覆盖」的口径，该条目只算**部分覆盖**，其余部分尚未处理，模块归属仍为 G2454。
// ── 安全阀：① 表容量上限 64 条，超限整表清空并计数；② 键任一输入取不到（无 TickManager /
//      无 targetingSource / 目标动词为 null）⇒ 直接放行原实现；③ 任何异常 ⇒ catch 内 return true 放行原实现；
//      ④ 原体抛异常 ⇒ 后缀**不**记账（绝不用半成品结果覆盖）；⑤ 模块未 Active ⇒ 完全放行。
// ── 生效性：本机制**不含任何时间窗 / 节奏门 / 计数门**（记忆的存活期由 tick 计数与输入指纹决定，
//      不是「等 N tick」那种窗口）⇒ 「窗口 > 节奏」的证明**不适用**。
//      生效性另有结构证明：IL 实读显示 `CurrentTargetUnderMouse` 的附加 pawn 循环在**每次**求值里
//      对**每个**附加 pawn 调 1 次 GetTargetingVerb，而每帧至多 6 次求值 ⇒ 同一 tick 内同参重复 ≥5 次
//      ⇒ 键必然相同 ⇒ 命中必然发生。
//
// ══ 五、行为差异面（逐字，供复核对照）══
//   **命中时逐位无差异** —— 命中条件是「同一 tick 内、同一 pawn、同一目标 verbProps」；
//   而「该 pawn 的装备/服饰动词列表」与「目标动词的 verbProps」在**同一 tick 内**都不会变
//   （前者只在 tick 里变，后者由目标源在 BeginTargeting 时定下）⇒ 命中时返回的动词与原版重新检索的结果**逐位相同**。
//   ⚠ **唯一可观察差异（刻意接受、已量化）**：若第三方 mod 在**同一 tick 内**（即两次求值之间）
//     就给该 pawn 换装 / 脱衣，或换掉目标源的动词，原版会看到新值而本模块会沿用旧值。
//     1.7 原版在该区间内只有绘制与回调，没有 mod 可插入的换装回调点；
//     即便有，差异窗口 = **一个 tick 以内**（RimWorld 的换装走 JobDriver，在 tick 里做 ⇒ 必然换 tick）。
//   ⚠ 跨 tick 一律重算 ⇒ **不存在跨 tick 的过期答案**。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2454", "附加 pawn 目标动词同 tick 同参记忆（消除 GetTargetingVerb 对每个附加 pawn 反复做装备/服饰动词全列表检索）", 2, HostGen.V17)]
    public static class G2454
    {
        public static ModuleState State;
        public const string ContractId = "G2454.D9.5.targeter-gettargetingverb-memo.v1";

        public static string ContractDescription =
            "本模块消除的成本：\n" +
            "对每个附加 pawn 反复检索装备/服饰动词全列表的重复成本\n" +
            "多 pawn 集火瞄准时，游戏要为每个附加的殖民者找「他该用哪个动词打这个目标」——\n" +
            "做法是把他的装备动词表**整个扫一遍**找匹配，没找到再把服饰动词表**整个扫一遍**，\n" +
            "而**每一次瞄准求值都要重扫一遍**，一帧里最多重扫 6 轮、每个附加 pawn 各一轮。\n" +
            "1.7 IL 实读钉死：那个方法体就是「两趟全列表 FirstOrDefault + 每次重新分配一个闭包委托」。\n" +
            "机制：**同 tick 同参记忆**。键 = (tick 计数, pawn 实例, 目标动词的 VerbProperties)，值是找到的动词。\n" +
            "命中时直接作答并跳过原实现 ⇒ 两趟全列表扫描与委托分配都不再发生。\n" +
            "未命中/守卫不过/任何异常一律放行原实现，绝不吐默认值。\n" +
            "\n" +
            "   该条点名的 GetTargetingVerb 与其两趟全列表检索已被本模块完全消除；⚠ 但同条点名的\n" +
            "   Verse.GenCollection::FirstOrDefault 在 1.7 上真实调用的是 System.Linq.Enumerable::FirstOrDefault\n" +
            "   （成本本体已消除，仅方法名写错），而该条点名的 RimWorld.Targeter::IsPawnTargeting\n" +
            "   （实测只在输入事件路径上、非每帧）与 Verb::CanHitTarget 完整弹道校验（不在 GetTargetingVerb 方法体内）\n" +
            "   本模块均未消除 ⇒ 按「所列路径缺一条即部分覆盖」的口径，其余部分尚未处理。\n" +
            "安全阀：记忆表容量上限 64 条，超限整表清空并计数；键任一输入取不到（无 TickManager / 无目标源 /\n" +
            "   目标动词为空）⇒ 直接放行原实现；任何异常 ⇒ catch 内 return true 放行原实现；\n" +
            "   原体抛异常 ⇒ 后缀不记账（绝不用半成品结果覆盖）；模块未 Active ⇒ 完全放行。\n" +
            "   ⛔ 无时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦。\n" +
            "⚠ 行为差异面：命中时**逐位无差异** —— 命中条件含 tick 计数，而 pawn 的装备/服饰只在 tick 里变\n" +
            "   （Verse.Game::UpdatePlay → TickManager::TickManagerUpdate），tick 不变 ⇒ 动词列表不变 ⇒ 答案不会过期；\n" +
            "   目标动词的 VerbProperties 进键 ⇒ 换动词立即重算。唯一可观察差异：第三方 mod 若在**同一 tick 内**\n" +
            "   给该 pawn 换装或换掉目标源动词，本模块会沿用旧值（1.7 原版该区间内无可插入的换装回调点）。\n" +
            "   跨 tick 一律重算 ⇒ 不存在跨 tick 的过期答案。\n" +
            "补丁目标：RimWorld.Targeter::GetTargetingVerb（记忆本体，prefix 命中写 __result 并 return false）\n" +
            "      + 同靶 postfix（仅在原体真的跑完且未抛异常时记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2454.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（350）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 349;

        private static long hits, misses, faults, overflows, evals;

        // ── 记忆键 ────────────────────────────────────────────────
        private sealed class Key : IEquatable<Key>
        {
            public int Tick;
            public Pawn Pawn;
            public object TargetVerbProps;   // 目标动词的 Verse.VerbProperties 实例（比较用的是它）

            public bool Equals(Key o)
            {
                if (ReferenceEquals(o, null)) return false;
                if (ReferenceEquals(o, this)) return true;
                return Tick == o.Tick && ReferenceEquals(Pawn, o.Pawn)
                    && ReferenceEquals(TargetVerbProps, o.TargetVerbProps);
            }
            public override bool Equals(object o) { return Equals(o as Key); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Tick;
                    h = h * 31 + (Pawn == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Pawn));
                    h = h * 31 + (TargetVerbProps == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(TargetVerbProps));
                    return h;
                }
            }
        }

        private const int CapEntries = 64;
        private static readonly Dictionary<Key, Verb> Memo = new Dictionary<Key, Verb>(16);

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始实参，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static Key pendingKey;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type targeterType;
        private static MethodBase mGetTargetingVerb;
        private static FieldInfo fTargetingSource;
        private static MethodBase mITGetVerb;   // ITargetingSource::GetVerb（**非虚接口成员**，只能反射调）
        private static bool resolved;

        
        private const int GetTargetingVerbInsns = 30;
        private const int FirstOrDefaultCalls = 2;
        private const int AllEquipmentVerbsCalls = 1;
        private const int AllApparelVerbsCalls = 1;
        private const int SameVerbInsns = 8;
        private const int SameVerbGetVerbCalls = 1;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(1);
            if (mGetTargetingVerb != null) list.Add(mGetTargetingVerb);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targeterType = AccessTools.TypeByName("RimWorld.Targeter");
                if (targeterType != null)
                {
                    mGetTargetingVerb = AccessTools.Method(targeterType, "GetTargetingVerb", new Type[] { typeof(Pawn) }, null);
                    fTargetingSource = AccessTools.Field(targeterType, "targetingSource");
                }
                // ⚠ ITargetingSource.GetVerb 在 1.7 上是**非虚接口成员**（CS1955：不能通过接口类型引用直接调）
                //   ⇒ 只能反射调用，否则编不过。
                // ⚠ 它的 IL 名是 **get_GetVerb**（属性 getter），找 "GetVerb" 会解析不到（实测 Block）。
                Type its = AccessTools.TypeByName("RimWorld.ITargetingSource");
                if (its != null)
                {
                    mITGetVerb = AccessTools.Method(its, "get_GetVerb", Type.EmptyTypes, null);
                    if (mITGetVerb == null) mITGetVerb = AccessTools.Method(its, "GetVerb", Type.EmptyTypes, null);
                }
            }
            catch (Exception)
            {
                mGetTargetingVerb = null;
                fTargetingSource = null;
                mITGetVerb = null;
            }
        }

        // ══ 记忆本体：Targeter::GetTargetingVerb ═══════════════════════════════════

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（两趟全列表扫描 + 委托分配都不执行）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 本方法是**真判定**，沿用旧答案会让目标动词过期。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Targeter), "GetTargetingVerb")]
        [HarmonyPrefix]
        private static bool Prefix(RimWorld.Targeter __instance, Pawn pawn, ref Verb __result, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = 0;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                evals++;
                Key k = MakeKey(__instance, pawn);
                if (k == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Verb cached;
                if (Memo.TryGetValue(k, out cached))
                {
                    __result = cached;   // 写 __result + return false 才是「跳过原体并采用本值」
                    __state = 1;         // 标记「本次是跳体」⇒ 后缀不再记账
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                pendingValid = true;
                pendingKey = k;
                return true;
            }
            catch (Exception)
            {
                faults++;
                pendingValid = false;
                return true;            // fail-safe：宁可多重算一次，绝不给过期判定
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPatch(typeof(RimWorld.Targeter), "GetTargetingVerb")]
        [HarmonyPostfix]
        private static void Postfix(ref Verb __result, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (State == null || !State.Active) return;
                if (Memo.Count >= CapEntries) { Memo.Clear(); overflows++; }
                Memo[pendingKey] = __result;
            }
            catch (Exception) { faults++; }
        }

        private static Key MakeKey(RimWorld.Targeter inst, Pawn pawn)
        {
            if (inst == null || pawn == null) return null;
            TickManager tm = Find.TickManager;
            if (tm == null) return null;                       // 拿不到新鲜度凭据 ⇒ 放行
            int tick = tm.TicksGame;

            object source = fTargetingSource == null ? null : fTargetingSource.GetValue(inst);
            RimWorld.ITargetingSource src = source as RimWorld.ITargetingSource;
            if (src == null) return null;                      // 无目标源 ⇒ 原版会 NPE，放行让它照旧
            Verb targetVerb = GetTargetVerb(src);
            if (targetVerb == null) return null;               // 目标动词为空 ⇒ 原版会 NPE，放行让它照旧
            object props = targetVerb.verbProps;
            if (props == null) return null;

            return new Key { Tick = tick, Pawn = pawn, TargetVerbProps = props };
        }

        /// <summary>
        /// 取目标源的动词。⚠ ITargetingSource.GetVerb 在 1.7 上是**非虚接口成员** ⇒ 只能反射调（CS1955）。
        /// 任何异常 ⇒ 返回 null ⇒ 调用方放行原实现（绝不猜）。
        /// </summary>
        private static Verb GetTargetVerb(RimWorld.ITargetingSource src)
        {
            if (mITGetVerb == null) return null;
            try { return mITGetVerb.Invoke(src, null) as Verb; }
            catch (Exception) { return null; }
        }

        public static void Clear()
        {
            Memo.Clear();
            pendingValid = false;
            pendingKey = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2454要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2454宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (targeterType == null) return "G2454原 RimWorld.Targeter 类型解析不到";
            if (mGetTargetingVerb == null) return "G2454原 Targeter.GetTargetingVerb(Pawn) 解析不到";
            if (fTargetingSource == null) return "G2454原 Targeter.targetingSource 字段解析不到";
            if (mITGetVerb == null) return "G2454原 RimWorld.ITargetingSource.GetVerb 解析不到（1.7 上是非虚接口成员，必须反射调）";

            // 锚点①：靶方法形态（参数名必须逐字对上，否则 Harmony 绑不上 ⇒ 整模块挂不上）
            MethodInfo gtv = mGetTargetingVerb as MethodInfo;
            if (gtv == null) return "G2454锚点①失败：GetTargetingVerb 不是 MethodInfo";
            if (gtv.IsStatic) return "G2454锚点①失败：GetTargetingVerb 不再是实例方法";
            if (gtv.ReturnType != typeof(Verb))
                return "G2454锚点①失败：GetTargetingVerb 返回值类型变成 " + gtv.ReturnType.FullName;
            ParameterInfo[] rp = gtv.GetParameters();
            if (rp.Length != 1) return "G2454锚点①失败：GetTargetingVerb 参数数=" + rp.Length + "，要求 1";
            if (rp[0].ParameterType != typeof(Pawn))
                return "G2454锚点①失败：GetTargetingVerb 参数类型变成 " + rp[0].ParameterType.FullName;
            if (rp[0].Name != "pawn")
                return "G2454锚点①失败：GetTargetingVerb 参数名变成 '" + rp[0].Name + "'，要求 pawn";
            if (gtv.Module == null || gtv.Module.Name != "Assembly-CSharp.dll")
                return "G2454锚点①失败：GetTargetingVerb 所属模块是 " + (gtv.Module == null ? "(null)" : gtv.Module.Name);

            
            int n1 = InsnCount(mGetTargetingVerb);
            if (n1 != GetTargetingVerbInsns)
                return "G2454锚点②失败：Targeter.GetTargetingVerb 指令数=" + n1 + "，要求 " + GetTargetingVerbInsns;

            // ★ 锚点③（成本结构前提）：必须是「装备表一趟 + 服饰表一趟」两次 FirstOrDefault 全列表检索。
            //   任一漂移 ⇒ 本模块不再命中「那两趟扫描」这个成本本体 ⇒ Block 而不是静默空转。
            int c1 = CountCall(mGetTargetingVerb, "System.Linq.Enumerable", "FirstOrDefault", 2);
            if (c1 != FirstOrDefaultCalls)
                return "G2454锚点③失败：GetTargetingVerb 内 Enumerable.FirstOrDefault 调用数=" + c1 + "，要求 " + FirstOrDefaultCalls;
            int c2 = CountCall(mGetTargetingVerb, "Verse.Pawn_EquipmentTracker", "get_AllEquipmentVerbs", 0);
            if (c2 != AllEquipmentVerbsCalls)
                return "G2454锚点③失败：GetTargetingVerb 内 AllEquipmentVerbs 调用数=" + c2 + "，要求 " + AllEquipmentVerbsCalls;
            int c3 = CountCall(mGetTargetingVerb, "RimWorld.Pawn_ApparelTracker", "get_AllApparelVerbs", 0);
            if (c3 != AllApparelVerbsCalls)
                return "G2454锚点③失败：GetTargetingVerb 内 AllApparelVerbs 调用数=" + c3 + "，要求 " + AllApparelVerbsCalls;

            // 锚点④：谓词 SameVerb 必须仍**读时求值**目标动词的 verbProps（记忆键的第三项据此成立）
            MethodBase same = FindSameVerb();
            if (same == null) return "G2454锚点④失败：Targeter 的 <GetTargetingVerb>g__SameVerb 谓词解析不到";
            int n2 = InsnCount(same);
            if (n2 != SameVerbInsns)
                return "G2454锚点④失败：SameVerb 谓词指令数=" + n2 + "，要求 " + SameVerbInsns;
            int c4 = CountCall(same, "RimWorld.ITargetingSource", "get_GetVerb", 0);
            if (c4 != SameVerbGetVerbCalls)
                return "G2454锚点④失败：SameVerb 内 ITargetingSource.get_GetVerb 调用数=" + c4 + "，要求 " + SameVerbGetVerbCalls;

            // 锚点⑤：成本主体的上游仍在（附加 pawn 循环仍按 pawn 逐个调 GetTargetingVerb）
            MethodBase ctm = AccessTools.Method(targeterType, "CurrentTargetUnderMouse", new Type[] { typeof(bool) }, null);
            if (ctm == null) return "G2454锚点⑤失败：Targeter.CurrentTargetUnderMouse 解析不到";
            int c5 = CountCall(ctm, "RimWorld.Targeter", "GetTargetingVerb", 1);
            if (c5 != 1)
                return "G2454锚点⑤失败：CurrentTargetUnderMouse 内 GetTargetingVerb 调用数=" + c5 + "，要求 1（附加 pawn 循环已变）";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.TargeterZZZ2454") != null)
                return "G2454负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(targeterType, "GetTargetingVerbZZZ2454", new Type[] { typeof(Pawn) }, null) != null)
                return "G2454负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(targeterType, "GetTargetingVerb", new Type[] { typeof(Thing) }, null) != null)
                return "G2454负对照失败：Thing 参数的 GetTargetingVerb 竟然解析到了（签名面变了）";
            if (AccessTools.Field(targeterType, "targetingSourceZZZ2454") != null)
                return "G2454负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        /// <summary>按名字前缀找编译器生成的 SameVerb 谓词（编号随编译变化，不写死编号）。</summary>
        private static MethodBase FindSameVerb()
        {
            if (targeterType == null) return null;
            MethodBase found = null;
            try
            {
                foreach (MethodInfo mi in targeterType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (!mi.Name.StartsWith("<GetTargetingVerb>g__SameVerb|", StringComparison.Ordinal)) continue;
                    found = mi; break;
                }
            }
            catch (Exception) { found = null; }
            return found;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须 Block 而不是判负。
        /// </summary>
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;   // 解码器自证：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参，
        /// 与泛型定义做字符串全等比较永远为假 ⇒ 判据会静默读成 0。
        /// </summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2454_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2454 hits=" + hits + " misses=" + misses + " faults=" + faults + " overflows=" + overflows + " evals=" + evals + " memoEntries=" + Memo.Count + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2454 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 表满作废=" + overflows + " 求值次数=" + evals
                 + " 记忆条数=" + Memo.Count + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " overflows=" + overflows + " evals=" + evals + " memoEntries=" + Memo.Count
                 + " targets=" + Targets().Length;
        }
    }
}
