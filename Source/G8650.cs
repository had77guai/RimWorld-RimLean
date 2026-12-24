
// 合同：G8650.D13.1.best-attack-target-closure-delegate-reuse.v1
//

//   "AttackTargetFinder.BestAttackTarget 每次调用分配 3~6 个闭包/委托，战斗目标扫描的 GC 压力随参战单位数线性放大"
//   【详述】逐字：BestAttackTarget 入口即构造捕获十余个局部变量的 innerValidator 匿名委托（捕获
//   searcherThing/searcherPawn/verb/minDistSquared/locus/validator/flags/losValidator 等，编译为 display class 堆对象）；
//   毒气标志下再分配 losValidator 闭包；随后 tmpTargets.RemoveAll 传捕获 lambda，
//   NeedReachable 分支再包一层 oldValidator+CanReach 闭包，RemoveAll 第二处 lambda，
//   ClosestThing_Global 分支还有两支条件 lambda。
//
// ── 1.7 真 IL 实读证据（宿主 Assembly-CSharp.dll sha256=11d7c9faf52be229… / 15,648,256 B）──
//   Verse.AI.AttackTargetFinder::BestAttackTarget


//     (IAttackTargetSearcher, TargetScanFlags, Predicate<Thing>, float, float, IntVec3, float, bool×4)















//   ⇒ **4 个闭包 + 10 个委托 = 每次调用 14 次堆分配**（条目点名的 3~6 个是「常见路径」计数，
//     条件分支全开时达 14；本模块把 14 个**全部**消掉 ⇒ 全覆盖，不是部分覆盖）。
//   ★ 闭包字段清单（runtime 反射实测，非按名字猜）：
//     DC5_0: searcherThing/searcher/minDistSquared/canTakeTargetsCloserThanEffectiveMinRange/verb/
//            maxTravelRadiusFromLocus/locus/maxLocusDistSquared/validator(Predicate<Thing>)/searcherPawn/
//            flags/losValidator(Func<IntVec3,bool>)/onlyTargetMachines/canBashDoors/canBashFences/
//            maxDist/innerValidator(Predicate<IAttackTarget>)
//     DC5_1: oldValidator(Predicate<IAttackTarget>) + CS$<>8__locals1(DC5_0)
//     DC5_2: oldValidator + CS$<>8__locals2(DC5_0)
//     DC5_3: oldValidator + CS$<>8__locals3(DC5_0)

//     含 losValidator 先写 null 再可能覆写、innerValidator 必写）⇒ 单例复用不会读到上一次调用的残留。
//   ★ 写点全集（用 CLR 权威 opcode 表实扫 BestAttackTarget 全体 405 条指令）：

//     DC5_2.oldValidator/CS$<>8__locals2 + DC5_3.oldValidator/CS$<>8__locals3；

//     ⇒ 复用单例时，被复用的状态集合与原版「每次新建」的状态集合**逐字相同**，无遗漏写点。
//     ⚠ 精确化：闭包字段共 23 个，写点**分两档** —— DC5_0 的 17 个是「支配其后每条可达指令」的
//       **无条件写点**；DC5_1/2/3 的 6 个是**分支局部**写点（不支配分支后指令），但**每个写点都支配其对应委托的
//       创建点** ⇒ 单例复用**无残留**（结论不变，仅措辞分档）。
//   ★ 委托读点全集：b__3/b__5/b__6/b__7 在**调用时**读 DC5_0.innerValidator（不是创建时快照），
//     b__4/b__8/b__9 读各自 DC5_x.oldValidator —— 原版这些读取发生在「该字段被本方法覆写之后」，
//     单例复用后读写顺序逐字不变 ⇒ 取到的仍是本调用的值。
//
// ── 机制（transpiler：全部原地改 opcode/operand，零 RemoveAt、零新增/删除指令、label 随原对象保留）──


//      （原方法最长短分支 = 120 字节 / 上限 127）。


//   ③ 缓存：4 个闭包实例 = Activator.CreateInstance(闭包类型)（**每个类型只建一次**，全进程共享）；
//      10 个委托 = Delegate.CreateDelegate(委托类型, 对应闭包实例, lambda 方法)（**每个只建一次**）。
//      实测：Delegate.CreateDelegate 对**私有** lambda 方法可用（真机实测通过）。
//
// ── 行为等价论证（逐实现下钻 + 写点全集 + 非零行为面声明）────────────────────────
//   ① 状态等价：被复用的 4 个闭包实例的**全部**字段在每次调用开头被无条件重写（上面已列 17/2/2/2 字段与写点），
//      且读取全部发生在写入之后 ⇒ 每次调用读到的值与原版「新建闭包」逐字相同。
//   ② 委托等价：10 个委托各自绑定到**同一个**闭包单例上；原版绑定到**本次调用新建**的闭包上。
//      因 ①，闭包字段值逐字相同 ⇒ 委托读到的字段值逐字相同 ⇒ 谓词返回值逐字相同。
//   ③ 非重入性（**本模块唯一的非零行为面，如实声明**）：原版每次调用新建闭包 ⇒ 天然可重入；
//      本模块共享单例 ⇒ 若同线程嵌套调用 BestAttackTarget，外层调用读到的会是内层调用写下的字段值。
//      **但原版同样不可重入**：`AttackTargetFinder.tmpTargets` 是**静态**字段，BestAttackTarget 在方法体里

//      tmpTargets 的内容 ⇒ **原版的外层结果同样是错的**。真 IL 实读全程序集 BestAttackTarget 的 10 个调用点，
//      其 arg2(validator) 实测为：5 处传 null、其余 5 处分别是
//      `<>c::<Escape>b__37_0/1/2`、`<>c::<FindPawnTarget>b__8_0`、`<>c::<FindTurretTarget>b__9_0`、
//      `<>c__DisplayClass32_0::<FindAttackTarget>b__0`、`<>c__DisplayClass6_0::<FindPawnTarget>b__0`，

//      **无一例会回调 BestAttackTarget** ⇒ 原版游戏里不存在重入路径，本模块不制造新的重入面。
//      ⚠ 残余风险：第三方 mod 若覆写 ExtraTargetValidator（或自建 validator）并回调 BestAttackTarget，
//      则重入发生——此时**原版也已经错**（tmpTargets 被换掉），本模块只是把「哪种错」换了一种。
//      按默认策略：交给运行时降级门兜底，不因第三方 mod 缩减功能。

//      本模块照样把它建出来并复用 ⇒ 分配数归零，行为不变。
//   ⑤ 无缓存业务数据：本模块只缓存**编译生成闭包对象**与**委托对象**本身，不缓存任何 Thing/Pawn/地图数据；
//      闭包字段每次调用都被原版 IL 覆写 ⇒ 不存在陈旧窗口（G8310 教训：不缓存读可变状态的东西）。
//
// ── 覆盖判定：全覆盖 ────────────────────────────────────────────────────────
//   本条点名方法集 = {BestAttackTarget（成本本体）, GenClosest.ClosestThing_Global, CastPositionFinder.TryFindCastPosition}。



//     **调用方**（"调用方含 CastPositionFinder.TryFindCastPosition"），**不是**本条目标成本本体；
//     本条目标成本本体逐字是 "BestAttackTarget 每次调用分配 3~6 个闭包/委托"。

//     点名方法集内无剩余分配点 ⇒ **全覆盖**，可记「已修复」（终态认定由项目验收门负责）。
//
// ── 安全阀 / 降级门 ──────────────────────────────────────────────────────────



//      绝不查 State、绝不查 Gate、不写死 token 字节锚、不解析编译生成字段名。
//   ② Transpiler 任何异常 / 形态不符 / 锚点数≠预期 ⇒ **原样 return src**（fail-closed，绝不 return null）。
//   ③ 降级门：打补丁期只判 State==null || State.Blocked（**不判 Active**，理由见 Blocked() 上方注释）；运行期降级由框架 Unpatch 兜底。
//   ④ 绝不 return null（那等于把原方法删成空体）。
//
// ── 与第三方及其他模块的关系 ───────────────────────────────────────────────
//   本模块只挂 Verse.AI.AttackTargetFinder::BestAttackTarget。
//   第三方挂载点清单实测**零命中**
//   （无 AttackTargetFinder / GenClosest / CastPositionFinder 挂载点）⇒ 无冲突。
//   RimLean 自身模块：G09/G2427/G3481/G3551 挂的是 GenClosest.ClosestThingReachable（**不是**本模块目标）；
//   G3469/G3494 的注释提到 BestAttackTarget 但**明确不碰**它 ⇒ 零交集。
//   VehicleMapFramework 挂 ClosestThingReachable（Prefix/Postfix）—— 不是本模块目标方法 ⇒ 零交集。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8650", "AttackTargetFinder.BestAttackTarget 的 4 个闭包 + 10 个委托改为跨调用复用单例（每次调用零堆分配）", 2, HostGen.V17)]
    public static class G8650
    {
        public static ModuleState State;
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G8650.D13.1.best-attack-target-closure-delegate-reuse.v1";

        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立才改写——靶 Verse.AI.AttackTargetFinder::BestAttackTarget " +
            "(static, 返回 Verse.AI.IAttackTarget, 11 参 IAttackTargetSearcher/TargetScanFlags/Predicate<Thing>/" +
            "float/float/IntVec3/float/bool×4) codeSize=1247 / rid=18031 / RVA=0x1B9904 / 405 条指令 / 零异常处理子句；" +
            "指令级 opcode 计数 newobj=14、ldftn=10、ret=3、ldsfld=9、stfld=27、stsfld=0；" +
            "token 解析出的目标调用计数 ClosestThing_Global=1、ClosestThingReachable=1、HasRangedAttack=1、" +
            "FindBestReachableMeleeTarget=1；负对照（编造成员名）必须解析不到。" +
            "任一漂移/解析失败/锚点数不符 ⇒ Validate 返回非 null ⇒ Block，永不安装；转译器自身异常 ⇒ 原样放行（绝不 return null）。" +
            "本模块消除的成本：" +
            "「AttackTargetFinder.BestAttackTarget 每次调用分配 3~6 个闭包/委托」——" +
            "1.7 真 IL 实读该方法体内共有 14 个 newobj（4 个编译生成闭包 DC5_0/DC5_1/DC5_2/DC5_3 + " +
            "10 个委托 b__0..b__9），条件分支全开时每次调用 14 次堆分配（3~6 为常见路径计数）。" +
            "机制 = transpiler 全原地改 opcode/operand（零 RemoveAt、零新增/删除指令、label 随原对象保留）：" +
            "闭包站点 newobj DC5_x::.ctor → call GetCx<T>（泛型实参 = 该编译生成闭包类型，栈效果与字节数逐字相同）；" +
            "委托站点 ldloc(.s)+ldftn+newobj 三连 → nop+nop+call GetDN<T>（泛型实参 = 该委托类型；栈效果逐字相同，字节数 11/12→7）。" +
            "缓存物 = 4 个闭包实例（Activator.CreateInstance，每类型仅建一次）+ 10 个委托" +
            "（Delegate.CreateDelegate 绑到对应闭包单例，每委托仅建一次；全部走 public 静态取回器，无跨程序集可见性风险）。" +
            "等价性依据：DC5_0 的 17 个字段在每次调用开头被无条件重写（全部 stfld，含 losValidator 先写 null），" +
            "DC5_1/2/3 的 oldValidator 与 CS$<>8__localsN 同样每次重写 ⇒ 单例复用读到的永远是本调用的值；" +
            "stsfld 写点 = 0，静态字段只读 tmpTargets。" +
            "覆盖：BestAttackTarget 14/14 个 newobj 全消 ⇒ 全覆盖；点名方法集内的 GenClosest.ClosestThing_Global " +
            "真 IL 实读 newobj=0（编译器把它生成成 struct 闭包、栈上分配、本就零分配）⇒ 该点名方法无成本可消；" +
            "CastPositionFinder.TryFindCastPosition 在里只被记为调用方，非本条成本本体。" +
            "非零行为面（如实声明）：共享单例使同线程嵌套调用会串状态；但原版用静态 tmpTargets 缓冲区，" +
            "嵌套调用在原版同样会毁掉外层遍历结果 ⇒ 原版本就不可重入；全程序集 10 个调用点的 validator 实测无一回调本方法。" +
            "不含任何预计提升百分比数字。";        // ── 缓存槽：4 个闭包实例（编译生成类型不可在源码命名 ⇒ 存 object + 泛型取回器）──
        private static object _c0, _c1, _c2, _c3;

        // ── 缓存槽：10 个委托（按站点出现顺序，类型在 1.7 实测中逐位确定；改写时逐槽核对类型，不符即放弃）──
        private static Func<Verse.IntVec3, bool> _d0 = null;
        private static Predicate<Verse.AI.IAttackTarget> _d1 = null;
        private static Predicate<Verse.AI.IAttackTarget> _d2 = null;
        private static Predicate<Verse.AI.IAttackTarget> _d3 = null;
        private static Predicate<Verse.AI.IAttackTarget> _d4 = null;
        private static Predicate<Verse.Thing> _d5 = null;
        private static Predicate<Verse.Thing> _d6 = null;
        private static Predicate<Verse.AI.IAttackTarget> _d7 = null;
        private static Predicate<Verse.AI.IAttackTarget> _d8 = null;
        private static Predicate<Verse.Thing> _d9 = null;

        
        public static T GetC0<T>() where T : class { return (T)_c0; }
        /// <summary>闭包 #1 单例取回器。</summary>
        public static T GetC1<T>() where T : class { return (T)_c1; }
        /// <summary>闭包 #2 单例取回器。</summary>
        public static T GetC2<T>() where T : class { return (T)_c2; }
        /// <summary>闭包 #3 单例取回器。</summary>
        public static T GetC3<T>() where T : class { return (T)_c3; }


        /// <summary>委托 #0 单例取回器（losValidator，Func&lt;Verse.IntVec3,bool&gt;）。</summary>
        public static T GetD0<T>() where T : Delegate { return (T)(object)_d0; }
        /// <summary>委托 #1 单例取回器（innerValidator，Predicate&lt;Verse.AI.IAttackTarget&gt;）。</summary>
        public static T GetD1<T>() where T : Delegate { return (T)(object)_d1; }
        /// <summary>委托 #2 单例取回器（RemoveAll 第 1 处）。</summary>
        public static T GetD2<T>() where T : Delegate { return (T)(object)_d2; }
        /// <summary>委托 #3 单例取回器（NeedReachable 的 CanReach 包一层）。</summary>
        public static T GetD3<T>() where T : Delegate { return (T)(object)_d3; }
        /// <summary>委托 #4 单例取回器（RemoveAll 第 2 处）。</summary>
        public static T GetD4<T>() where T : Delegate { return (T)(object)_d4; }
        /// <summary>委托 #5 单例取回器（ClosestThing_Global 条件 lambda A）。</summary>
        public static T GetD5<T>() where T : Delegate { return (T)(object)_d5; }
        /// <summary>委托 #6 单例取回器（ClosestThing_Global 条件 lambda B）。</summary>
        public static T GetD6<T>() where T : Delegate { return (T)(object)_d6; }
        /// <summary>委托 #7 单例取回器（duty 半径包一层）。</summary>
        public static T GetD7<T>() where T : Delegate { return (T)(object)_d7; }
        /// <summary>委托 #8 单例取回器（noncombatant 包一层）。</summary>
        public static T GetD8<T>() where T : Delegate { return (T)(object)_d8; }
        /// <summary>委托 #9 单例取回器（ClosestThingReachable）。</summary>
        public static T GetD9<T>() where T : Delegate { return (T)(object)_d9; }

        private const int CodeSizeExpect = 1247;
        private const int InstrExpect = 405;
        private const int NewObjExpect = 14;
        private const int LdFtnExpect = 10;
        private const int RetExpect = 3;
        private const int LdSflExpect = 9;
        private const int StFldExpect = 27;
        private const int StSflExpect = 0;
        private const string SyntheticMember = "BestAttackTarget_ZZ_G8650";
        private const string SyntheticNested = "<>c__DisplayClass5_0_ZZ_G8650";

        private static Type tFinder;
        private static MethodInfo mTarget;
        private static FieldInfo[] dSlots;     // 10 个委托槽字段（按站点顺序；兼作槽位类型核对基准）
        private static MethodInfo[] cGetters;  // 4 个闭包取回器
        private static MethodInfo[] dGetters;  // 10 个委托取回器
        private static bool resolved;

        private static long rewrites, nops, faults, calls;

        public static void Bind(ModuleState state) { State = state; }

        /// <summary>打补丁期守卫：State 未绑定 或 已被框架 Block ⇒ 原样放行。
        /// ⚠ **不得**在这里查「!State.Active」：Harmony 在 Patch() 期调用转译器，
        ///   而 ModuleState.Active 默认 false（Core.cs 在 Patch 之后才置 true）
        
        ///   运行期降级由框架在 Block 时 Unpatch 兜住（Core.cs 的 Release() 会摘掉本模块补丁），
        ///   不必在本转译器层判 Active。</summary>
        private static bool Blocked() { return State == null || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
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
                tFinder = AccessTools.TypeByName("Verse.AI.AttackTargetFinder");
                if (tFinder == null) return;
                mTarget = AccessTools.Method(tFinder, "BestAttackTarget",
                    new Type[]
                    {
                        AccessTools.TypeByName("Verse.AI.IAttackTargetSearcher"),
                        AccessTools.TypeByName("Verse.AI.TargetScanFlags"),
                        typeof(Predicate<Verse.Thing>),
                        typeof(float), typeof(float),
                        typeof(Verse.IntVec3),
                        typeof(float),
                        typeof(bool), typeof(bool), typeof(bool), typeof(bool)
                    }, null);
                if (mTarget == null) return;
                dSlots = new FieldInfo[]
                {
                    typeof(G8650).GetField("_d0", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d1", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d2", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d3", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d4", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d5", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d6", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d7", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d8", BindingFlags.NonPublic | BindingFlags.Static),
                    typeof(G8650).GetField("_d9", BindingFlags.NonPublic | BindingFlags.Static)
                };
                cGetters = new MethodInfo[]
                {
                    typeof(G8650).GetMethod("GetC0", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetC1", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetC2", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetC3", BindingFlags.Public | BindingFlags.Static)
                };
                dGetters = new MethodInfo[]
                {
                    typeof(G8650).GetMethod("GetD0", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD1", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD2", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD3", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD4", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD5", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD6", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD7", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD8", BindingFlags.Public | BindingFlags.Static),
                    typeof(G8650).GetMethod("GetD9", BindingFlags.Public | BindingFlags.Static)
                };
            }
            catch (Exception)
            {
                mTarget = null; dSlots = null; cGetters = null; dGetters = null;
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  转译器：全原地改 opcode/operand，零 RemoveAt、零新增/删除指令
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            
            if (instructions == null) throw new ArgumentNullException(nameof(instructions));
            var codes = new List<CodeInstruction>(instructions);
            // ⚠ 快照：Harmony 传进来的是**共享**的 CodeInstruction 对象，转译器改的就是它们。
            //   若中途失败而不还原，「原样放行」返回的其实是**半改写**的方法体 ⇒ 不是 fail-closed。
            //   ⇒ 任何失败路径都必须先 Restore 再 return。
            int snapN = codes.Count;
            OpCode[] snapOp = new OpCode[snapN];
            object[] snapArg = new object[snapN];
            for (int i = 0; i < snapN; i++) { snapOp[i] = codes[i].opcode; snapArg[i] = codes[i].operand; }
            try
            {
                if (original == null || mTarget == null || !original.Equals(mTarget)) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                if (Blocked()) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                if (dSlots == null || cGetters == null || dGetters == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }

                
                if (codes.Count != InstrExpect) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                int newObjCount = 0, ldFtnCount = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode == OpCodes.Newobj) newObjCount++;
                    else if (codes[i].opcode == OpCodes.Ldftn) ldFtnCount++;
                }
                if (newObjCount != NewObjExpect || ldFtnCount != LdFtnExpect) { nops++; Restore(codes, snapOp, snapArg); return codes; }

                
                
                
                List<int> closureAt = new List<int>();
                List<Type> closureType = new List<Type>();
                List<int> delAt = new List<int>();
                List<MethodInfo> delLambda = new List<MethodInfo>();
                List<Type> delType = new List<Type>();
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Newobj) continue;
                    ConstructorInfo ctor = codes[i].operand as ConstructorInfo;
                    if (ctor == null || ctor.DeclaringType == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    ParameterInfo[] cps = ctor.GetParameters();
                    if (cps.Length == 0)
                    {
                        if (ctor.DeclaringType.DeclaringType != tFinder) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                        closureAt.Add(i);
                        closureType.Add(ctor.DeclaringType);
                        continue;
                    }
                    if (cps.Length != 2) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (i < 2) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (!IsLocalLoad(codes[i - 2].opcode)) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (codes[i - 1].opcode != OpCodes.Ldftn) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    MethodInfo lam = codes[i - 1].operand as MethodInfo;
                    if (lam == null || lam.DeclaringType == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    delAt.Add(i);
                    delLambda.Add(lam);
                    delType.Add(ctor.DeclaringType);
                }
                if (closureAt.Count != 4 || delAt.Count != 10) { nops++; Restore(codes, snapOp, snapArg); return codes; }

                // ── 形状门 ③：委托的宿主闭包类型必须在 4 个闭包类型里；委托槽字段类型必须逐位吻合 ──
                for (int k = 0; k < delAt.Count; k++)
                {
                    if (closureType.IndexOf(delLambda[k].DeclaringType) < 0) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (dSlots[k] == null || dSlots[k].FieldType != delType[k]) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (!typeof(Delegate).IsAssignableFrom(delType[k])) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                }

                // ── 建缓存（每个只建一次；任一步失败 ⇒ 原样放行）──
                object[] closureInst = new object[4];
                for (int k = 0; k < 4; k++)
                {
                    if (closureType[k] == null || closureType[k].GetConstructor(Type.EmptyTypes) == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    closureInst[k] = Activator.CreateInstance(closureType[k]);
                    if (closureInst[k] == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                }
                for (int k = 0; k < delAt.Count; k++)
                {
                    int slot = closureType.IndexOf(delLambda[k].DeclaringType);
                    if (slot < 0) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    Delegate d;
                    try { d = Delegate.CreateDelegate(delType[k], closureInst[slot], delLambda[k]); }
                    catch (Exception) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (d == null || d.GetType() != dSlots[k].FieldType) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    dSlots[k].SetValue(null, d);
                }
                SetClosure(0, closureInst[0]); SetClosure(1, closureInst[1]);
                SetClosure(2, closureInst[2]); SetClosure(3, closureInst[3]);

                // ── 解析阶段（**只解析、不改写**）：先把 14 个取回器实参化好，任何一步失败都还没动过 IL ──
                MethodInfo[] boundC = new MethodInfo[closureAt.Count];
                for (int k = 0; k < closureAt.Count; k++)
                {
                    if (cGetters[k] == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    try { boundC[k] = cGetters[k].MakeGenericMethod(closureType[k]); }
                    catch (Exception) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (boundC[k] == null || boundC[k].ReturnType != closureType[k]) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                }
                MethodInfo[] boundD = new MethodInfo[delAt.Count];
                for (int k = 0; k < delAt.Count; k++)
                {
                    if (dGetters[k] == null) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    try { boundD[k] = dGetters[k].MakeGenericMethod(delType[k]); }
                    catch (Exception) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                    if (boundD[k] == null || boundD[k].ReturnType != delType[k]) { nops++; Restore(codes, snapOp, snapArg); return codes; }
                }

                // ── 改写阶段（全部原地改 opcode/operand：label 随原 CodeInstruction 对象保留）──
                //   ★ 走到这里时 14 个实参化取回器已全部解析成功 ⇒ 本阶段**不再有任何可失败分支**，
                //     杜绝「改了一半才失败 ⇒ 返回半改写方法体」。
                for (int k = 0; k < closureAt.Count; k++)
                {
                    codes[closureAt[k]].opcode = OpCodes.Call;
                    codes[closureAt[k]].operand = boundC[k];
                }
                for (int k = 0; k < delAt.Count; k++)
                {
                    int i = delAt[k];
                    codes[i - 2].opcode = OpCodes.Nop; codes[i - 2].operand = null;   
                    codes[i - 1].opcode = OpCodes.Nop; codes[i - 1].operand = null;   
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = boundD[k];
                }

                rewrites++;
                calls++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                Restore(codes, snapOp, snapArg);   // fail-closed：逐字还原后原样放行，绝不半改
                return codes;
            }
        }

        
        private static void Restore(List<CodeInstruction> codes, OpCode[] snapOp, object[] snapArg)
        {
            if (codes == null || snapOp == null || snapArg == null) return;
            int n = codes.Count < snapOp.Length ? codes.Count : snapOp.Length;
            for (int i = 0; i < n; i++) { codes[i].opcode = snapOp[i]; codes[i].operand = snapArg[i]; }
        }

        private static void SetClosure(int slot, object inst)
        {
            switch (slot)
            {
                case 0: _c0 = inst; break;
                case 1: _c1 = inst; break;
                case 2: _c2 = inst; break;
                case 3: _c3 = inst; break;
            }
        }

        private static bool IsLocalLoad(OpCode op)
        {
            return op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2
                || op == OpCodes.Ldloc_3 || op == OpCodes.Ldloc_S || op == OpCodes.Ldloc;
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8650), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = 0; }

        // ══════════════════════════════════════════════════════════════════════
        //  Validate：纯静态形态锚（与真加载同一条路径：GetILAsByteArray 字节形态 +
        //  指令级 opcode 计数 + token 解析出的目标调用计数 + 负对照）
        //  绝不引用运行时可变状态（State/Gate），绝不写死 token 字节锚，绝不解析编译生成字段名
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tFinder == null) return "G8650锚点失败：宿主类型 Verse.AI.AttackTargetFinder 解析不到";
                if (mTarget == null) return "G8650锚点失败：BestAttackTarget 解析不到（签名漂移？）";
                if (dSlots == null || cGetters == null || dGetters == null) return "G8650锚点失败：缓存槽字段/取回器解析不到";

                if (!mTarget.IsStatic) return "G8650锚点失败：靶非静态方法（1.7 实测为 static）";
                if (mTarget.ReturnType != AccessTools.TypeByName("Verse.AI.IAttackTarget"))
                    return "G8650锚点失败：靶返回类型漂移（非 Verse.AI.IAttackTarget）";
                ParameterInfo[] ps = mTarget.GetParameters();
                if (ps == null || ps.Length != 11)
                    return "G8650锚点失败：靶参数个数漂移（1.7 实测 11）";
                if (ps[2].ParameterType != typeof(Predicate<Verse.Thing>))
                    return "G8650锚点失败：靶第 3 参不是 Predicate<Thing>";
                if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                    return "G8650锚点失败：靶方法不在 Assembly-CSharp.dll";

                MethodBody body = mTarget.GetMethodBody();
                if (body == null) return "G8650锚点失败：靶没有方法体";
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length != CodeSizeExpect)
                    return "G8650锚点失败：靶 codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + CodeSizeExpect;

                // 指令级解码（opcode 名与操作数宽度一律取自 CLR System.Reflection.Emit.OpCodes 权威表）
                List<OpCode> ops;
                List<int> toks;
                if (!DecodeIL(il, out ops, out toks))
                    return "G8650锚点失败：IL 解码失败（权威 opcode 表里存在未知操作码）";
                if (ops.Count != InstrExpect)
                    return "G8650锚点失败：指令数=" + ops.Count + "，要求 " + InstrExpect;

                int newObj = 0, ldFtn = 0, ret = 0, ldSfl = 0, stFld = 0, stSfl = 0;
                for (int i = 0; i < ops.Count; i++)
                {
                    if (ops[i] == OpCodes.Newobj) newObj++;
                    else if (ops[i] == OpCodes.Ldftn) ldFtn++;
                    else if (ops[i] == OpCodes.Ret) ret++;
                    else if (ops[i] == OpCodes.Ldsfld) ldSfl++;
                    else if (ops[i] == OpCodes.Stfld) stFld++;
                    else if (ops[i] == OpCodes.Stsfld) stSfl++;
                }
                if (newObj != NewObjExpect) return "G8650锚点失败：newobj 计数=" + newObj + "，要求 " + NewObjExpect;
                if (ldFtn != LdFtnExpect) return "G8650锚点失败：ldftn 计数=" + ldFtn + "，要求 " + LdFtnExpect;
                if (ret != RetExpect) return "G8650锚点失败：ret 计数=" + ret + "，要求 " + RetExpect;
                if (ldSfl != LdSflExpect) return "G8650锚点失败：ldsfld 计数=" + ldSfl + "，要求 " + LdSflExpect;
                if (stFld != StFldExpect) return "G8650锚点失败：stfld 计数=" + stFld + "，要求 " + StFldExpect;
                if (stSfl != StSflExpect) return "G8650锚点失败：stsfld 计数=" + stSfl + "，要求 " + StSflExpect;

                // token 解析出的目标调用计数（解析失败不计数，但计数不符即判失败）
                int cgGlobal = 0, cgReach = 0, hasRanged = 0, bestMelee = 0;
                for (int i = 0; i < ops.Count; i++)
                {
                    if (ops[i] != OpCodes.Call && ops[i] != OpCodes.Callvirt) continue;
                    if (toks[i] < 0) continue;
                    MethodBase mb = ResolveTok(mTarget.Module, toks[i]);
                    if (mb == null || mb.DeclaringType == null) continue;
                    string key = mb.DeclaringType.FullName + "::" + mb.Name;
                    if (key == "Verse.GenClosest::ClosestThing_Global") cgGlobal++;
                    else if (key == "Verse.GenClosest::ClosestThingReachable") cgReach++;
                    else if (key == "Verse.AI.AttackTargetFinder::HasRangedAttack") hasRanged++;
                    else if (key == "Verse.AI.AttackTargetFinder::FindBestReachableMeleeTarget") bestMelee++;
                }
                if (cgGlobal != 1) return "G8650锚点失败：call ClosestThing_Global 命中=" + cgGlobal + "，要求恰好 1";
                if (cgReach != 1) return "G8650锚点失败：call ClosestThingReachable 命中=" + cgReach + "，要求恰好 1";
                if (hasRanged != 1) return "G8650锚点失败：call HasRangedAttack 命中=" + hasRanged + "，要求恰好 1";
                if (bestMelee != 1) return "G8650锚点失败：call FindBestReachableMeleeTarget 命中=" + bestMelee + "，要求恰好 1";

                // ★ 负对照：编造的成员名必须解析不到（否则判据空转）
                if (AccessTools.Method(tFinder, SyntheticMember, Type.EmptyTypes, null) != null)
                    return "G8650负对照失败：编造方法 " + SyntheticMember + " 竟然解析到了";
                if (tFinder.GetNestedType(SyntheticNested, BindingFlags.NonPublic | BindingFlags.Public) != null)
                    return "G8650负对照失败：编造嵌套类型 " + SyntheticNested + " 竟然解析到了";
                if (AccessTools.TypeByName("Verse.AI.AttackTargetFinder+" + SyntheticNested) != null)
                    return "G8650负对照失败：编造嵌套类型（TypeByName 形态）竟然解析到了";

                return null;
            }
            catch (Exception e)
            {
                return "G8650锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        // ── CLR 权威 opcode 表（现场由 System.Reflection.Emit.OpCodes 反射生成，禁手写映射）──
        private static Dictionary<short, OpCode> opTable;

        private static Dictionary<short, OpCode> OpTable()
        {
            if (opTable != null) return opTable;
            var d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                if (!d.ContainsKey(op.Value)) d[op.Value] = op;
            }
            opTable = d;
            return opTable;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI:
                case OperandType.ShortInlineR:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
            }
            return -2;   // 未知操作数类型 ⇒ 解码失败（fail-closed），绝不静默按 0 处理
        }

        private static bool DecodeIL(byte[] il, out List<OpCode> ops, out List<int> toks)
        {
            ops = new List<OpCode>(il.Length);
            toks = new List<int>(il.Length);
            Dictionary<short, OpCode> tbl = OpTable();
            int i = 0;
            while (i < il.Length)
            {
                short code;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return false;
                    code = (short)(0xFE00 | il[i + 1]);
                    i += 2;
                }
                else { code = il[i]; i += 1; }
                OpCode op;
                if (!tbl.TryGetValue(code, out op)) return false;
                int sz = OperandSize(op);
                int tok = -1;
                if (sz == -2) return false;
                if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return false;
                    int n = BitConverter.ToInt32(il, i);
                    i += 4 + 4 * n;
                }
                else if (sz == 4 && (op.OperandType == OperandType.InlineMethod || op.OperandType == OperandType.InlineField
                        || op.OperandType == OperandType.InlineType || op.OperandType == OperandType.InlineTok
                        || op.OperandType == OperandType.InlineSig || op.OperandType == OperandType.InlineString))
                {
                    tok = BitConverter.ToInt32(il, i);
                    i += 4;
                }
                else if (sz > 0) i += sz;
                ops.Add(op);
                toks.Add(tok);
            }
            return i == il.Length;
        }

        private static MethodBase ResolveTok(Module mod, int tok)
        {
            if (mod == null || tok <= 0) return null;
            try { return mod.ResolveMethod(tok); }
            catch (Exception)
            {
                try { return mod.ResolveMember(tok) as MethodBase; }
                catch (Exception) { return null; }
            }
        }

        public static string Stats()
        {
            return "G8650 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls;
        }

        public static string Report()
        {
            return "G8650 改写=" + rewrites + " NOP=" + nops + " 故障=" + faults + " 转译调用=" + calls;
        }
    }
}

// 模块: G8650

// 目标方法: Verse.AI.AttackTargetFinder::BestAttackTarget(IAttackTargetSearcher,TargetScanFlags,Predicate<Thing>,float,float,IntVec3,float,bool,bool,bool,bool)

// Transpiler: RimLean.G8650.Transpiler —— 全原地改 opcode/operand，零 RemoveAt、零新增/删除指令、label 随原 CodeInstruction 对象保留：


//   => 方法体只缩不涨 => 短分支位移只减不增（1.7 实测最长短分支 120 B / 上限 127 B）
//   fail-closed：任何异常/形态不符/锚点数≠预期 => 原样 return src（绝不 return null）
// Helper: 无业务 helper；4 个 public 泛型闭包取回器 GetC0..GetC3<T>()（where T : class）
//   + 10 个 public 泛型委托取回器 GetD0..GetD9<T>()（where T : Delegate）；全部零 out/ref/byref
//   （全部走 public 静态方法 ⇒ 跨程序集调用无字段/方法可见性风险）
//   + 4 个闭包单例（Activator.CreateInstance，每类型仅建一次）+ 10 个委托单例
//   （Delegate.CreateDelegate(委托类型, 对应闭包单例, lambda 方法)，每委托仅建一次；实测对私有 lambda 方法可用）

//   / token 解析目标调用计数(ClosestThing_Global=1, ClosestThingReachable=1, HasRangedAttack=1, FindBestReachableMeleeTarget=1)
//   / 负对照（编造方法名与编造嵌套类型名必须解析不到）；不查 State/Gate、不写死 token 字节锚、不解析编译生成字段名
// 覆盖度: 方法级 14/14 全覆盖（BestAttackTarget 体内 4 闭包 + 10 委托全部消除 => 每次调用零堆分配）

//   => 无成本可消；CastPositionFinder.TryFindCastPosition 只记为调用方，非本条成本本体。
//   条目级覆盖=全覆盖，可记「已修复」（终态认定由项目验收门负责）。
// 行为面: 非零（如实声明）—— 共享单例使同线程嵌套调用 BestAttackTarget 会串状态；

//   嵌套调用在原版同样毁掉外层遍历结果 => 原版本就不可重入；
//   全程序集 10 个调用点的 validator 实测无一回调本方法（5 处 null + 5 处纯谓词）。
// 第三方: 挂载点清单实测零命中（无 AttackTargetFinder/GenClosest/CastPositionFinder 挂载点）=> 无冲突；
//   RimLean 自身模块 G09/G2427/G3481/G3551 挂 ClosestThingReachable、G3469/G3494 明确不碰 BestAttackTarget => 零交集。
// 零缓存业务数据（只缓存编译生成闭包对象与委托对象，闭包字段每次调用被原版 IL 覆写 => 无陈旧窗口）；
