// G2453 · Targeter 附加pawn列表对象池：BeginTargeting 每次 new List<Pawn>() ⇒ 复用同一实例（零分配）

// 合同：G2453.D9.5.targeter-additional-pawns-pool.v1
//
// ══ 一、覆盖条目段 ══

//   「Targeter 五个 BeginTargeting 重载每次进入瞄准态都 targetingSourceAdditionalPawns = new List<Pawn>()
//     （5 个重载中 2 个分配）或置 null（3 个）… 战斗中连续下达指令频繁进出瞄准态，
//     **每次分配新 List（旧者待 GC）** … 属每 targeting 周期的固定分配与状态管理成本」
//   ⚠ 同一段成本**没有**被别的维度条目点名 ⇒ 覆盖条目段只写这一条成本。
//   ⚠ 覆盖边界（仅部分覆盖 ⇒ 其余部分尚未处理，模块归属仍为 G2453，不得记「已修复」）：
//     同段还主张「StopTargeting 仅清字段、不清 targetingSourceAdditionalPawns 引用」
//     —— 这一半**本模块没有消除**，且**不能**消除（见第六节）：置 null 会抛 NRE、清空内容会改变可见语义。


//
// ══ 二、路径覆盖（看路径，不看方法名）══
//   该成本**只**发生在「进入瞄准态时重建附加 pawn 列表」这一条路径上，唯一承载分配点的方法体是下列 5 个 BeginTargeting 重载：


//     重载① BeginTargeting(ITargetingSource,ITargetingSource,bool,Func`2<LocalTargetInfo,ITargetingSource>,Action,bool)

//     重载② BeginTargeting(TargetingParameters,Action`1<LocalTargetInfo>,Pawn,Action,Texture2D,bool)

//     重载③ BeginTargeting(TargetingParameters,Action`1<LocalTargetInfo>,Action`1<LocalTargetInfo>)

//     重载④ BeginTargeting(TargetingParameters,Action`1,Action`1,Func`2,Pawn,Action,Texture2D,bool,Action`1,Action`1)

//     重载⑤ BeginTargeting(TargetingParameters,ITargetingSource,Action`1,Action,Texture2D)

//     ⇒ **「五个重载…new List<Pawn>() 或置 null」逐字为真**（2 分配 / 3 置 null）。
//   ⚠ 事实订正（如实记录，**不据此关闭本条**）：原文说「对 targetingSource/action/targetParams/highlightAction 等
//     **7 个字段**全量 null 赋值链重置」；1.7 IL 实读 `StopTargeting`（insns=37）实际置 null 的是 **8 个字段**
//     （targetingSource / action / targetParams / highlightAction / targetValidator / targetingSourceGetter /
//     onUpdateAction / onGuiAction）并额外把 requiresCastedSelected 置 true。
//     ⇒ 这只是**字段计数**的订正（null 赋值本身不是成本主体），缺陷成立性不受影响。
//

//   ① BeginTargeting(ITargetingSource,ITargetingSource,bool,Func,Action,bool) —— **已消**（分配点 ⇒ 池复用）
//   ② BeginTargeting(TargetingParameters,Action,Pawn,Action,Texture2D,bool)   —— **已消**（置 null ⇒ 池回收，列表不丢）
//   ③ BeginTargeting(TargetingParameters,Action,Action)                       —— **已消**（同上）
//   ④ BeginTargeting(TargetingParameters,Action,Action,Func,Pawn,Action,Texture2D,bool,Action,Action)
//                                                                            —— **已消**（分配点 ⇒ 池复用）
//   ⑤ BeginTargeting(TargetingParameters,ITargetingSource,Action,Action,Texture2D)
//                                                                            —— **已消**（同上）
//   ⑥ StopTargeting()  —— **未消**（本模块**故意不改**它：见第六节，置 null 会让
//                          `Command_VerbTarget::ProcessInput` 的无判空 `Add` 抛 NRE；清空内容会改掉
//                          `RimWorld.Targeter::IsPawnTargeting` 的返回值）⇒ 按部分覆盖纪律：
//                          **本条目仅部分覆盖，其余部分尚未处理，模块归属仍为 G2453。**
//
// ══ 四、1.7 IL 实读读数（决定机制安全性的那几条）══
//   ▓ 全程序集字段普查（IL 解码器：decode-failures=0 /
//     boundary-violations=0 / unknown-opcode=0；正对照命中、负对照精确 0）——
//     `RimWorld.Targeter::targetingSourceAdditionalPawns` 的**写者只有 1 个方法**（BeginTargeting），
//     **读者只有 5 个方法**：
//        Verse.Command_VerbTarget::ProcessInput  （外部读者！）
//        RimWorld.Targeter::IsPawnTargeting
//        RimWorld.Targeter::ConfirmStillValid
//        RimWorld.Targeter::OrderVerbForceTarget
//        RimWorld.Targeter::CurrentTargetUnderMouse
//     ⇒ 该字段**没有任何外部持有者**：全程序集里除 `Verse.Command_VerbTarget::ProcessInput` 外，
//       其余 4 个读者都是 `RimWorld.Targeter` 自己的方法，且都是**现读字段**（不缓存引用）。


//     ⇒ `Verse.Command_VerbTarget::ProcessInput` 对字段**无判空**直接 `Add` ⇒ 该字段为 null 时必抛 NRE。⇒ 本模块**绝不**把它置 null（与原版完全一致）。






//
// ══ 五、唯一偏差点 / 行为差异面（逐字，供复核对照）══
//   ① **字段的 null/非 null 状态与原版逐位一致**：2 个分配型重载 ⇒ 字段非 null（原版 new ⇒ 非 null）；3 个置 null 型 ⇒ 字段为 null（与原版置 null 一致）；

//   ② **列表内容逐位一致**：交给调用方的永远是**空列表**（原版 new 出来的也是空列表）。
//   ③ **唯一可观察差异**：该 `List<Pawn>` **实例**被复用，而不是每次新建 ⇒ ①`List.Capacity` 可能比原版大
//      （原版每次从 0 增长，本模块复用已增长过的数组 ⇒ 追加时少一次扩容分配）；②第三方 mod 若在
//      `BeginTargeting` 之后**缓存**了 `targetingSourceAdditionalPawns` 这个引用并期望它与上一轮**不是同一对象**，
//      它会看到同一对象。⚠ 全程序集只有 `Command_VerbTarget::ProcessInput` 碰这个字段，且它**不缓存引用**（其余读者均为 Targeter 自身方法）。

//   ④ **本模块不改变任何玩家可见行为**：瞄准态的附加 pawn 集合、UI、指令语义、存档全部不变。
//
// ══ 六、为什么本条目只算部分覆盖而不是已修复══
//   点名的 ⑥ `RimWorld.Targeter::StopTargeting()` 承载的那一半成本
//   ——「StopTargeting 不清 targetingSourceAdditionalPawns 引用 ⇒ 上一轮的附加 pawn 列表与其中的 Pawn
//   被 Targeter 一直引用着，直到下一次 BeginTargeting 才被替换」——**本模块没有消除**。
//   而它**不能**被安全地消除：
//     ① 置 null ⇒ `Verse.Command_VerbTarget::ProcessInput`（无判空 `Add`）与
//        `ConfirmStillValid`（无判空 `get_Item`）会在下一条指令路径上抛 NullReferenceException
//        ⇒ **玩家可见的崩溃**，不是可接受的代价；

//     ② 清空列表内容 ⇒ `RimWorld.Targeter::IsPawnTargeting` 的返回值会变，且 `Command_VerbTarget::ProcessInput` 的 `Add` 会从一个非空列表变成空列表
//        ⇒ 改变玩家可见的「哪些 pawn 正在共同瞄准」语义。
//   ⇒ 名义成本只被消掉一部分（分配那部分），StopTargeting 引用那部分仍在
//   ⇒ 只属部分覆盖：**不得记「已修复」**，其余部分**尚未处理**，**模块归属仍为 G2453**。
//
// ══ 七、安全阀 ══
//   ① 池是**模块私有**的（[ThreadStatic] 静态字段），不改动任何游戏数据；

//   ② 转译器只在 `ldarg.0→newobj→stfld` 三连精确命中时才改写；锚点形态不符 ⇒ **原样放行**（不 patch，退化成原版行为）；
//   ③ 模块未启用（Gate.CanUse == false）时 `AcquireList` 直接 `new List<Pawn>()` ⇒ 与原版逐位一致；
//   ④ 任何异常 ⇒ catch 里 `new List<Pawn>()` 兜底 ⇒ 绝不把 null 交给原版逻辑；
//   ⑤ 交给原版的列表**永远非 null 且为空** ⇒ 原版的 null/非 null 与内容语义逐位不变；
//   ⑥ 本机制**不含任何时间窗 / 节奏门 / 计数门** ⇒ 与 1.7 的 tick/帧节奏常量**解耦**。
//   ⑦ 极性纪律：本模块**没有**任何「写 __result 后 return false」的前缀；
//      三个补丁全是「原样放行型」（前缀只读字段，后缀只清列表），绝不吞原版行为。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2453", "Targeter 附加pawn列表对象池：BeginTargeting 的 new List<Pawn>() 零分配复用", 3, HostGen.V17)]
    public static class G2453
    {
        public static ModuleState State;
        public const string ContractId = "G2453.D9.5.targeter-additional-pawns-pool.v1";

        public static string ContractDescription =
            "本模块消除瞄准态附加 pawn 列表重建这一段成本：\n" +
            "条目原文中「每次进入瞄准态都 targetingSourceAdditionalPawns = new List<Pawn>（5 个 BeginTargeting 重载中\n" +
            "  2 个分配、3 个置 null）… 每次分配新 List（旧者待 GC）… 属每 targeting 周期的固定分配成本」这一段成本。\n" +
            "1.7 IL 实读钉死：RimWorld.Targeter::BeginTargeting 的 5 个重载 insns=92/46/46/49/46，\n" +
            "  其中 2 个含 `newobj List`1<Verse.Pawn>::.ctor`（紧跟 ldarg.0 + stfld targetingSourceAdditionalPawns），\n" +
            "  3 个是 `ldnull` + stfld 同一字段。\n" +
            "全程序集字段普查（decode-failures=0 / boundary-violations=0 / unknown-opcode=0）\n" +
            "  该字段写者只有 BeginTargeting；读者只有 5 个方法，其中外部读者 Verse.Command_VerbTarget::ProcessInput\n" +
            "  在 IL 实读中**无判空**直接 `callvirt List`1<Pawn>::Add` ⇒ 该字段一旦为 null 必抛 NRE。\n" +
            "机制：转译器把分配型重载里的 `newobj List`1<Pawn>::.ctor` 换成 `ldarg.0; call AcquireList(Targeter)`，\n" +
            "  AcquireList 交还**已清空**的池中列表（池空则用字段当前值，仍空则 new），于是稳态下**全程零分配**；\n" +
            "  置 null 型重载用「前缀取引用 + 后缀清空并回收进池」把列表留住供下一轮复用（字段仍由原版置 null）。\n" +
            "安全阀：① 池是模块私有的 [ThreadStatic] 静态字段，不改游戏数据；\n" +
            "  ② 转译器锚点必须精确命中 ldarg.0→newobj→stfld 三连，形态不符 ⇒ 原样放行（退化成原版）；\n" +
            "  ③ 模块未启用 ⇒ AcquireList 直接 new List<Pawn>()（与原版逐位一致）；\n" +
            "  ④ 任何异常 ⇒ catch 里 new List<Pawn>() 兜底，绝不把 null 交给原版；\n" +
            "  ⑤ 交给原版的列表永远非 null 且为空 ⇒ 原版的 null/非 null 与内容语义逐位不变；\n" +
            "  ⑥ 本机制不含时间窗/节奏门/计数门 ⇒ 与 1.7 节奏常量解耦；\n" +
            "  ⑦ 本模块无「写 __result 后 return false」的前缀 ⇒ 不吞原版行为。\n" +
            "覆盖条目：同一段成本没有被别的维度条目点名，只有这一条。\n" +
            "⚠ 覆盖边界（仅部分覆盖 ⇒ 其余部分尚未处理，模块归属仍为 G2453）：\n" +
            "  同段的「StopTargeting 仅清字段、不清 targetingSourceAdditionalPawns 引用」这一半**未消且不可消**：\n" +
            "  置 null ⇒ Command_VerbTarget::ProcessInput 的无判空 Add 与 ConfirmStillValid 的无判空 get_Item 会抛 NRE；\n" +
            "  清空内容 ⇒ Targeter::IsPawnTargeting 的返回值与 Command_VerbTarget::ProcessInput 的 Add 语义都变。\n" +
            "行为差异面：① 字段的 null/非 null 状态与内容与原版逐位一致（空列表 / null）；\n" +
            "  ② 唯一可观察差异 = 该 List<Pawn> 实例被复用（Capacity 可能更大；第三方 mod 若缓存该引用会看到同一对象；\n" +
            "     而全程序集只有 Command_VerbTarget::ProcessInput 碰它且不缓存引用）；③ 玩家可见行为零变化。\n" +
            "补丁目标：RimWorld.Targeter::BeginTargeting 的 5 个重载（2 个转译器改写分配点 + 3 个前缀/后缀回收），\n" +
            "      ⚠ 本模块用 public static Install(Harmony) 逐靶手工挂（5 个重载两种补丁形状，\n" +
            "        不能用类级 TargetMethods —— Harmony 会把容器内全部补丁方法套到每一个靶上）。";

        /// <summary>ModuleProbe 的 ManifestRow 用 nameof(G2453.Bind) 锚它，缺了整个 dll 编不出来。</summary>
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（349）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 348;

        // ── 反射解析（静态成员一律不给初值 ⇒ 不生成 .cctor）──
        private static Type tTargeter;
        private static FieldInfo fAdditional;
        private static MethodBase mStopTargeting;
        private static MethodBase[] mBeginTargeting;   // 5 个重载
        private static MethodBase[] mAllocating;       
        private static MethodBase[] mNulling;          // 置 null 的 3 个
        private static bool resolved;

        // ── 池（[ThreadStatic]：RimWorld 游戏逻辑单线程，但池不应依赖这一假设）──
        [ThreadStatic] private static List<Pawn> spare;
        [ThreadStatic] private static List<Pawn> pendingRelease;

        // ── 计数（不给初值）──
        private static long acquires, reused, freshAllocs, releases, faults, skipped;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(6);
            if (mBeginTargeting != null) foreach (MethodBase m in mBeginTargeting) list.Add(m);
            if (mStopTargeting != null) list.Add(mStopTargeting);
            return list.ToArray();
        }

        /// <summary>
        /// 5 个重载两种补丁形状 ⇒ 逐靶手工挂。
        /// ⚠ 不用类级 [HarmonyTargetMethods]：Harmony 会把容器内**全部**补丁方法套到**每一个**靶上。
        
        /// </summary>
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mAllocating != null)
            {
                for (int i = 0; i < mAllocating.Length; i++)
                {
                    harmony.Patch(mAllocating[i],
                        transpiler: new HarmonyMethod(typeof(G2453).GetMethod(
                            nameof(TranspilerBeginTargeting),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
            }
            if (mNulling != null)
            {
                for (int i = 0; i < mNulling.Length; i++)
                {
                    harmony.Patch(mNulling[i],
                        prefix: new HarmonyMethod(typeof(G2453).GetMethod(
                            nameof(PrefixCaptureList),
                            BindingFlags.Static | BindingFlags.NonPublic)),
                        postfix: new HarmonyMethod(typeof(G2453).GetMethod(
                            nameof(PostfixReleaseList),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
            }
            // ⚠ StopTargeting **不挂任何补丁**：见契约第六节 —— 改它会引入 NRE 或改掉 IsPawnTargeting 的语义。
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tTargeter = AccessTools.TypeByName("RimWorld.Targeter");
                if (tTargeter == null) return;
                fAdditional = AccessTools.Field(tTargeter, "targetingSourceAdditionalPawns");
                mStopTargeting = AccessTools.Method(tTargeter, "StopTargeting", new Type[0], null);
                // ⚠ Harmony 3.0 的 AccessTools **没有** Methods(Type) 重载 ⇒ 直接用反射取全部重载。
                MethodBase[] all = tTargeter.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                List<MethodBase> begins = new List<MethodBase>();
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name == "BeginTargeting") begins.Add(all[i]);
                }
                mBeginTargeting = begins.ToArray();
                List<MethodBase> alloc = new List<MethodBase>();
                List<MethodBase> nul = new List<MethodBase>();
                for (int i = 0; i < mBeginTargeting.Length; i++)
                {
                    if (CountNewPawnList(mBeginTargeting[i]) == 1) alloc.Add(mBeginTargeting[i]);
                    else nul.Add(mBeginTargeting[i]);
                }
                mAllocating = alloc.ToArray();
                mNulling = nul.ToArray();
            }
            catch (Exception)
            {
                tTargeter = null; fAdditional = null; mStopTargeting = null;
                mBeginTargeting = null; mAllocating = null; mNulling = null;
            }
        }

        
        /// <summary>
        
        /// 命中时改写；形态不符 ⇒ **原样放行**（返回原指令序列，退化成原版行为）。
        
        
        /// </summary>
        private static IEnumerable<CodeInstruction> TranspilerBeginTargeting(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> src = new List<CodeInstruction>(instructions);
            List<CodeInstruction> outp = new List<CodeInstruction>(src.Count + 1);
            bool patched = false;
            MethodInfo acquire = AccessTools.Method(typeof(G2453), nameof(AcquireList),
                                        new Type[] { typeof(object) }, null);
            if (acquire == null) { skipped++; return src; }

            for (int i = 0; i < src.Count; i++)
            {
                CodeInstruction ci = src[i];
                if (!patched && ci.opcode == OpCodes.Newobj && IsPawnListCtor(ci.operand))
                {
                    
                    bool prevOk = (i > 0 && src[i - 1].opcode == OpCodes.Ldarg_0);
                    bool nextOk = false;
                    if (i + 1 < src.Count && src[i + 1].opcode == OpCodes.Stfld)
                    {
                        FieldInfo fi = src[i + 1].operand as FieldInfo;
                        nextOk = fi != null && fi.Name == "targetingSourceAdditionalPawns";
                    }
                    if (prevOk && nextOk)
                    {
                        outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
                        outp.Add(new CodeInstruction(OpCodes.Call, acquire));
                        patched = true;
                        continue;
                    }
                }
                outp.Add(ci);
            }
            if (!patched) skipped++;
            return outp;
        }

        
        private static bool IsPawnListCtor(object operand)
        {
            MethodBase mb = operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != ".ctor") return false;
            Type dt = mb.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            if (dt.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] ga = dt.GetGenericArguments();
            return ga.Length == 1 && ga[0] == typeof(Pawn);
        }

        /// <summary>
        /// 池取用：**必须 public** —— 转译器把 `call` 打进 Assembly-CSharp 的方法体，
        /// 跨程序集调用 private 方法不合法。
        /// </summary>
        public static List<Pawn> AcquireList(object targeterInstance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); freshAllocs++; return new List<Pawn>(); }   // 原版行为
                List<Pawn> l = null;
                if (spare != null) { l = spare; spare = null; }
                else if (targeterInstance != null && fAdditional != null)
                {
                    l = fAdditional.GetValue(targeterInstance) as List<Pawn>;
                }
                if (l == null) { if (meter) ModuleProbe.Miss(Slot); l = new List<Pawn>(); freshAllocs++; }
                else { if (meter) ModuleProbe.Hit(Slot); reused++; l.Clear(); }
                acquires++;
                return l;
            }
            catch (Exception)
            {
                faults++;
                return new List<Pawn>();
            }
        }

        // ── 置 null 型重载：前缀取引用，后缀清空并回收进池 ─────────────────────
        /// <summary>前缀：只**读**字段把当前列表记下来（不写字段 ⇒ 原版的 null 语义逐位不变）。</summary>
        [HarmonyPrefix]
        private static void PrefixCaptureList(RimWorld.Targeter __instance)
        {
            pendingRelease = null;
            try
            {
                if (!Gate.CanUse(State)) return;
                if (fAdditional == null || __instance == null) return;
                pendingRelease = fAdditional.GetValue(__instance) as List<Pawn>;
            }
            catch (Exception) { pendingRelease = null; }
        }

        /// <summary>后缀：原版已把字段置 null ⇒ 此时清空列表并放进池，供下一轮复用。</summary>
        [HarmonyPostfix]
        private static void PostfixReleaseList()
        {
            List<Pawn> l = pendingRelease;
            pendingRelease = null;
            if (l == null) return;
            try
            {
                l.Clear();
                if (spare == null) spare = l;
                releases++;
            }
            catch (Exception) { faults++; }
        }

        // ── 锚点断言 ─────────────────────────────────────────────────────────
        
        private const int BeginTargetingCount = 5;     // BeginTargeting 重载数
        private const int AllocatingCount = 2;         
        private const int NullingCount = 3;            // 置 null 的重载数
        private const int StopTargetingInsns = 37;      // StopTargeting insns
        private const int NewPawnListPerAllocating = 1; 
        private const int FieldRefInStopTargeting = 0;  // StopTargeting 里对该字段的引用数（必须为 0）

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2453要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2453宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tTargeter == null) return "G2453原 RimWorld.Targeter 类型解析不到";
            if (fAdditional == null) return "G2453原 RimWorld.Targeter::targetingSourceAdditionalPawns 字段解析不到";
            if (fAdditional.FieldType != typeof(List<Pawn>))
                return "G2453锚点失败：targetingSourceAdditionalPawns 的类型是 " + fAdditional.FieldType.FullName + "，要求 List<Pawn>";
            if (mStopTargeting == null) return "G2453原 RimWorld.Targeter::StopTargeting 解析不到";
            if (mBeginTargeting == null || mBeginTargeting.Length != BeginTargetingCount)
                return "G2453锚点①失败：BeginTargeting 重载数=" + (mBeginTargeting == null ? 0 : mBeginTargeting.Length) + "，要求 " + BeginTargetingCount;
            if (mAllocating == null || mAllocating.Length != AllocatingCount)
                return "G2453锚点②失败：含 newobj List<Pawn>::.ctor() 的重载数=" + (mAllocating == null ? 0 : mAllocating.Length) + "，要求 " + AllocatingCount;
            if (mNulling == null || mNulling.Length != NullingCount)
                return "G2453锚点③失败：置 null 的重载数=" + (mNulling == null ? 0 : mNulling.Length) + "，要求 " + NullingCount;

            for (int i = 0; i < mAllocating.Length; i++)
            {
                int n = CountNewPawnList(mAllocating[i]);
                if (n != NewPawnListPerAllocating)
                    return "G2453锚点②失败：分配型重载 " + i + " 内 newobj List<Pawn>::.ctor() 数=" + n + "，要求 " + NewPawnListPerAllocating;
                if (!HasAllocPattern(mAllocating[i]))
                    return "G2453锚点②失败：分配型重载 " + i + " 的 ldarg.0→newobj→stfld 三连形态不符（转译器会原样放行，机制失效）";
            }
            for (int i = 0; i < mNulling.Length; i++)
            {
                int n = CountNewPawnList(mNulling[i]);
                if (n != 0)
                    return "G2453锚点③失败：置 null 型重载 " + i + " 内 newobj List<Pawn>::.ctor() 数=" + n + "，要求 0";
            }

            int nStop = InsnCount(mStopTargeting);
            if (nStop != StopTargetingInsns)
                return "G2453锚点④失败：StopTargeting 指令数=" + nStop + "，要求 " + StopTargetingInsns;
            int nFieldRef = CountFieldRef(mStopTargeting);
            if (nFieldRef != FieldRefInStopTargeting)
                return "G2453锚点④失败：StopTargeting 内对 targetingSourceAdditionalPawns 的引用数=" + nFieldRef + "，要求 " + FieldRefInStopTargeting;

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.TargeterZZZ2453") != null)
                return "G2453负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Field(tTargeter, "targetingSourceAdditionalPawnsZZZ2453") != null)
                return "G2453负对照失败：编造字段解析到了（判据空转）";
            if (AccessTools.Method(tTargeter, "BeginTargetingZZZ2453", new Type[0], null) != null)
                return "G2453负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(tTargeter, "StopTargetingZZZ2453", new Type[0], null) != null)
                return "G2453负对照失败：编造方法名竟然解析到了（判据空转）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────────────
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
                DynamicMethod dm = new DynamicMethod("g2453_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        
        private static int CountNewPawnList(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Newobj) continue;
                if (IsPawnListCtor(il[i].operand)) n++;
            }
            return n;
        }

        
        private static int CountFieldRef(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Stfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name == "targetingSourceAdditionalPawns") n++;
            }
            return n;
        }

        
        private static bool HasAllocPattern(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return false;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Newobj) continue;
                if (!IsPawnListCtor(il[i].operand)) continue;
                bool prevOk = (i > 0 && il[i - 1].opcode == OpCodes.Ldarg_0);
                bool nextOk = false;
                if (i + 1 < il.Count && il[i + 1].opcode == OpCodes.Stfld)
                {
                    FieldInfo fi = il[i + 1].operand as FieldInfo;
                    nextOk = fi != null && fi.Name == "targetingSourceAdditionalPawns";
                }
                if (prevOk && nextOk) return true;
            }
            return false;
        }

        public static string Report()
        {
            return "G2453 acquires=" + acquires + " reused=" + reused + " fresh=" + freshAllocs + " releases=" + releases + " skipped=" + skipped + " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2453 池取用=" + acquires + "  复用=" + reused + "  新建=" + freshAllocs +
                   "  回收=" + releases + "  放行(锚点不符)=" + skipped + "  故障=" + faults +
                   "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "acquires=" + acquires + " reused=" + reused + " fresh=" + freshAllocs +
                   " releases=" + releases + " skipped=" + skipped + " faults=" + faults +
                   " targets=" + Targets().Length;
        }
    }
}
