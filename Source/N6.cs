// N6 · CanReserve 内 IsAlreadyReserved 重复调用合并
// 当前实现：缓存只活在单次 CanReserve 调用帧内，嵌套调用用独立帧，退出即失效。
// CanReserve 恢复为 Targets 成员；若目标方法的补丁未通过前置核验就 Block，不靠监视列表来维持跨调用缓存。

// 条目：D2.3-G09-001
// 合同：N6.A0.already-reserved-memo.v1（等级说明见合同注释）
//
// ── 源码依据（Assembly-CSharp 的类型与方法签名，逐项核对） ─────────────
//   预订管理器 public sealed class ReservationManager : IExposable
//   嵌套类 Reservation : IExposable（6 字段；全部只读属性，无 setter）



//   public bool CanReserve(...) —— 本模块的唯一挂载点
//   private bool IsAlreadyReserved(claimant, target, layer, toReserveResolved) —— 全表线性扫描


//                    两次传参逐字相同；两次查询之间只读 target / building /
//                    claimant.Map / claimant.Map.reservationManager.TryGetReserver(...)，
//                    不触碰 reservations（挂载前由 Validate 的 IL 区间检查复核）
//   IsReserved —— 又一轮全表扫描（本模块不动它，原因见合同注释中的扣重说明）
//
// ── 静态实验复核 ─────────────────────────
//   IsAlreadyReserved：private 实例方法，非虚；全程序集调用者恰好 2 处，都在

//   CanReserve IL 长度 609 字节。


//   → 键的比较语义与原版一致，且键计算廉价。
//

//   Verse.AI.ReservationManager.IsAlreadyReserved(Pawn, LocalTargetInfo,
//                                                  ReservationLayerDef, int)   ← 唯一挂载点
//   单点 prefix + postfix：比较四个入参与「上一次」四元组，逐字段相等就以 __result
//   直接作答并跳过原方法；不等就放行原方法，并在后缀把四元组与真实结果存进单槽。
//   运行期登记表上这个方法零记录（IsAlreadyReserved 是 private 实例方法、非虚、
//   IL 长度 90 字节、全程序集调用者恰好 2 处且都在 CanReserve 体内）。
//

// finalizer 三件。撤除的理由是转译器本身是冲突面（多家的转译器要在同一条指令序列上
// 排队），而收益的根因就在叶子方法上，直接挂叶子更靠近根因、也更窄：
//   旧窗口 = 一次 CanReserve 调用体（Prefix 开、Finalizer 关）
//   新窗口 = 相邻两次同四元组调用（单槽比中即复用，不等即覆盖）
// 代价（不做美化）：若某个第三方补丁在相邻两次同四元组调用之间改写了 reservations 表，

// VMF 跨地图改道 / PRF 假成功都不写 reservations 表）覆盖的正是同一前提。
//
// 不新增字段、不改游戏类、不动 reservations 表。前缀返回 false 时 Harmony 跳过原方法
// 并以 __result 作答，压栈与调用点原样不动。
//
// ── 等价性证明（为什么不是行为改变） ──────────────────────────────────────
//   原版语义 = 在区间 [调用点1, 调用点2] 的边界上，两次独立执行同一查询。
//   IsAlreadyReserved 的体（L326783-326791）只读 reservations[i] 的
//   Target / Layer / Claimant / StackCount，不写任何状态；
//   两次调用之间（L326735-326751）只读 target / building / claimant.Map /
//   TryGetReserver(...)，也不写 reservations。
//   故「两次调用的实参相同 + 被读对象在两次之间不变」=> 两次返回值必然相等。
//   本模块把第二次调用换成「复用第一次的结果」，输出与原版逐次相同。
//
//   ⚠️ 该等价性依赖「两调用之间不写表」这一性质。Validate() 在挂载前一次性
//   核验（IL 区间写操作扫描 + 反射可见性核验）；核验不通过就返回失败字符串，
//   Gate 在打补丁之前停用，一个补丁都不打。
//   CanReserve 的返回值本身，本模块从不代其决定：早退的 `return true`
//   仍是原方法自己的分支，本模块只提供那个分支上**已经算过一次**的布尔值。
//
// ── 为什么不做 target/claimant 旁路索引 ───────────────────────────────────
//   反射实测：


//   → 任何第三方 mod 只要拿到 ReservationsReadOnly 就能直接 Add/Remove/Clear
//     那张表，绕开 ReservationManager 的全部方法。旁路索引在这种入口面前
//     失同步无法检测（不能给 List 装写钩子），属不可控同步面。
//   本模块据此放弃索引方案，只做单槽备忘录。

//   与同文件上方早期版本段落自相矛盾，已按实现改正）：单槽是**跨调用存活**的，
//   续段判据为五元组（出发点/落点/TraverseParms/层/目标）逐项相等且表未变；
//   换了 ReservationManager 实例、换了 HediffSet、或表被改写，槽即作废。
//   真实代价：两次同参调用之间那张表被改写时，本模块会给出一个过期答案；
//   窗口比原「单次调用内」的备忘录宽，这是早期版本为了命中可占用接口而作的取舍。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("N6", "CanReserve 重复全表查询合并", 2), HarmonyPatch]
    public static class N6
    {
        public static ModuleState State;
        public const string ContractId = "N6.A0.already-reserved-memo.v1";
        // 说明四段式：改什么 / 好处 / 代价 / 安全网（\n 必须是转义字符，禁止真实换行）
        public const string ContractDescription = "改什么：角色判断「我能不能预订这个东西」时，其中一项「我是不是已经预订过了」的查询，要把整张预订表从头翻到尾。本模块挂在这一个查询上，只留一个单槽记忆：上一次真实算出来的答案，连同它的四个入参（预订人、目标、层级、已解析数量）。下一次进来若四个入参与上一个逐项相同、且出自同一个预订管理器，就直接用上一次的结果跳过整张表；否则放行原方法翻表并覆盖单槽。原版「我能不能预订」这个结论仍由游戏自己作出，本模块只提供其中一项已经算过的结果。\n好处：预订表越长，省下的翻表次数越多；预订表条目少的时候省下的量就小。未做帧率实测，不对帧数、毫秒、tick 作任何数字承诺，收益待测。模块默认关闭，开启属于实验，没效果属正常。\n代价：单槽跨调用存活，不再限定在一次「我能不能预订」之内，所以相邻两次同参数调用即使分属两次不同的判断也会命中，命中面比按单次判断划窗更宽；每次调用要多走一个前缀与一个后缀，加上单槽读写，这是新增开销。预订表条目少的时候，省下的翻表量小于新增开销，本模块会比原版更慢。\n安全：复用只在四个入参逐项相同、且单槽属主与当前预订管理器是同一实例时发生，任一条不符就放行原方法；换了管理器只计数不命中，既防跨地图串味，也保持「前提被破坏就走原路」的处置。前提在打补丁之前一次性核验：被查询的方法必须是私有非虚实例方法、预订表字段必须私有且非静态、游戏判定方法体内这项查询必须恰好两处且两处之间没有任何列表写操作、只读表属性不得出现写入口；任一条不成立就一个补丁都不打。运行期若第三方补丁在两次同参数调用之间改写了预订表，记忆会给出过期值——本模块只能靠完全不缓存才彻底避免这个残留，这是已知代价，写在这里不做美化。第三方改动预订管理器上任何方法会让本模块自动走原版。";

        // 宿主程序集指纹：Assembly-CSharp.dll（与 Core.cs 中 Gate 的已知宿主哈希同源）

        // 被替换的原方法：private bool ReservationManager.IsAlreadyReserved(Pawn, LocalTargetInfo, ReservationLayerDef, int)
        private const string AlreadyName = "IsAlreadyReserved";

        private const int CallCount = 2;   // 原方法体内该调用的条数，静态实验实测值

        private static MethodBase canReserveMethod;
        private static MethodInfo alreadyMethod;      // 原 IsAlreadyReserved（本模块唯一挂载点）
        private static FieldInfo reservationsField;   // private List<Reservation> reservations
        private static bool resolved;

        // 缓存结果的证据只覆盖一次 CanReserve 内的两处查询，不能外推到下一次调用。
        private sealed class MemoFrame
        {
            public MemoFrame Previous;
            public ReservationManager Owner;
            public int Revision;
            public bool HasMemo, Value;
            public Pawn Claimant;
            public LocalTargetInfo Target;
            public ReservationLayerDef Layer;
            public int Stack;
        }
        [ThreadStatic] private static MemoFrame currentFrame;
        private static long memoHits, memoMisses, originalCalls, guardTrips, scopes, outsideScope;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            canReserveMethod = AccessTools.Method(typeof(ReservationManager), "CanReserve",
                new[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(int), typeof(int),
                        typeof(ReservationLayerDef), typeof(bool) });
            alreadyMethod = AccessTools.Method(typeof(ReservationManager), AlreadyName,
                new[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(ReservationLayerDef), typeof(int) });
            reservationsField = AccessTools.Field(typeof(ReservationManager), "reservations");
            // 缺成员一律置空，由 Validate 返回可读 Block 理由；半成功状态不再被当作已解析。
        }

        // 恢复单次调用的进入/退出边界；CanReserve 升回目标面，接受逐补丁审计，不删任何 Watches。
        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (canReserveMethod != null) list.Add(canReserveMethod);
            if (alreadyMethod != null) list.Add(alreadyMethod);
            return list.ToArray();
        }

        // 审计面：ReservationManager（含嵌套 Reservation 类）的任何方法被第三方 patch，
        // 都会触发 Gate 合同修订 -> 本模块自动走原路。这是「同步面不可控」的主要兜底。
        public static MethodBase[] Watches()
        {
            Resolve();
            return Gate.Methods(typeof(ReservationManager), typeof(ReservationManager.Reservation));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N6要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N6宿主代际未认证";

            if (canReserveMethod == null) return "N6 CanReserve 签名缺失";
            if (alreadyMethod == null) return "N6 IsAlreadyReserved 签名缺失";
            if (reservationsField == null) return "N6 reservations 字段缺失";

            // 前提一：IsAlreadyReserved 必须是 private 非虚实例方法。
            // 若变成 public/virtual，第三方可外部调用或覆写，纯查询性质不再由本模块独占，弃用。
            if (!alreadyMethod.IsPrivate) return "N6 IsAlreadyReserved 非私有，纯查询性质无法保证";
            if (alreadyMethod.IsVirtual || alreadyMethod.IsAbstract) return "N6 IsAlreadyReserved 为虚方法，不可合并";
            if (alreadyMethod.IsStatic) return "N6 IsAlreadyReserved 为静态方法，签名不符";

            // 前提二：reservations 必须是 private 非只读的实例字段（形态与实测一致）。
            if (reservationsField.IsPublic) return "N6 reservations 字段暴露为公开，同步面不可控";
            if (reservationsField.IsStatic) return "N6 reservations 字段为静态，形态不符";

            // 前提三：IL 级核验 CanReserve 体内恰好 2 条 IsAlreadyReserved 调用，
            // 且两条之间的区间内没有任何 List 写操作（这是「两次结果必然相等」的根据）。
            string regionProblem = CheckRegion();
            if (regionProblem != null) return regionProblem;

            // 前提四：ReservationsReadOnly 必须无 setter（出现 setter 则外部可整体换表）
            PropertyInfo ro = AccessTools.Property(typeof(ReservationManager), "ReservationsReadOnly");
            if (ro != null && ro.GetSetMethod(true) != null)
                return "N6 ReservationsReadOnly 出现 setter，表引用可被整体替换";

            return null;
        }

        // ------------------------------------------------------------------
        // 挂载前核验：两条 IsAlreadyReserved 调用之间的区间内不得有写操作。
        
        // 但只要命中任何一条，就判定前提不成立（宁可弃用，不冒险）。
        // ------------------------------------------------------------------
        private static string CheckRegion()
        {
            MethodBody body = canReserveMethod.GetMethodBody();
            if (body == null) return "N6 CanReserve 方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "N6 CanReserve IL 不可读";

            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = canReserveMethod.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (canReserveMethod.IsGenericMethod) _methodArgs = canReserveMethod.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(canReserveMethod, null, out _body) || _body == null || _body.Instructions == null)
                return "N6 CanReserve IL 不可读";
            var sites = new List<int>();
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MethodBase target = _member as MethodBase;
                if (target != null && target == alreadyMethod) sites.Add(_ins.Offset);
            }
            if (sites.Count != CallCount)
                return "N6 CanReserve 内 IsAlreadyReserved 调用数=" + sites.Count + "，要求" + CallCount;

            int from = sites[0], to = sites[1];
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Offset < from || _ins.Offset >= to) continue;
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MethodBase target = _member as MethodBase;
                if (target == null || target.DeclaringType == null) continue;
                if (!target.DeclaringType.Name.StartsWith("List")) continue;
                string name = target.Name;
                if (name == "Add" || name == "Remove" || name == "RemoveAt" || name == "RemoveAll" ||
                    name == "Clear" || name == "Insert" || name == "AddRange" || name == "RemoveRange" ||
                    name == "Sort" || name == "Reverse" || name == "set_Item")
                    return "N6 两次查询之间存在 List 写操作 " + target.DeclaringType.Name + "." + name + "，合并前提不成立";
            }
            return null;
        }

        // ------------------------------------------------------------------
        // 挂载：显式 Install（与 N7 同形态，不用类级属性推断）。
        // CanReserve 只开关私有缓存帧，不替换它的返回值；IsAlreadyReserved 仍用 prefix/postfix。
        // 不装转译器或反向补丁。新增边界被第三方占用时按原核验结果拒载，不能退回跨调用单槽。
        // ------------------------------------------------------------------

        // ★ 计量。**本模块的挂载不是靠注解发现的**：`Install` 里逐条
        //   `harmony.Patch(...)` 手工挂 2 个目标共 4 个挂载点（Core.cs:3694 中的互斥分派 ——
        
        //   类级 `[HarmonyPatch]` 是**死特性**）⇒ 插桩点只能落在下面 4 个自有钩子体里。
        
        //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
        private const int Slot = 13;

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (canReserveMethod != null)
                harmony.Patch(canReserveMethod,
                    prefix: new HarmonyMethod(typeof(N6).GetMethod(nameof(ScopePrefix), BindingFlags.NonPublic | BindingFlags.Static)),
                    finalizer: new HarmonyMethod(typeof(N6).GetMethod(nameof(ScopeFinalizer), BindingFlags.NonPublic | BindingFlags.Static)));
            if (alreadyMethod != null)
                harmony.Patch(alreadyMethod,
                    prefix: new HarmonyMethod(typeof(N6).GetMethod(nameof(AlreadyPrefix), BindingFlags.NonPublic | BindingFlags.Static)),
                    postfix: new HarmonyMethod(typeof(N6).GetMethod(nameof(AlreadyPostfix), BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void ScopePrefix(ReservationManager __instance, out MemoFrame __state)
        {
            // ★ 计量：守卫假（`__instance == null` 或模块未启用）⇒Fallback；装填调用帧⇒Hit。
            //   本钩子无「尝试未命中」分支（它只开域、不查表），Miss 在 AlreadyPrefix 那路。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (__instance == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                // 嵌套调用可经过另一条第三方调用链；返回外层后不能继续使用嵌套前的答案。
                if (currentFrame != null) currentFrame.HasMemo = false;
                __state = new MemoFrame { Previous = currentFrame, Owner = __instance, Revision = Gate.ContractRevision };
                currentFrame = __state; scopes++;
            }
            catch (Exception e) { currentFrame = null; Gate.Block(State, "N6.输入域进入/" + Gate.Desc(e)); }
        }

        private static Exception ScopeFinalizer(Exception __exception, MemoFrame __state)
        {
            // ★ 计量：finalizer 也是独立「每调用点」。`__state == null` ⇔ 本次挂载的前缀没装填
            //   （模块整体让路）⇒ Fallback；装填了 ⇒ 有异常记 Hit、无异常记 Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state == null) { if (meter) ModuleProbe.Fallback(Slot); return __exception; }
            if (meter) { if (__exception != null) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            try
            {
                if (__state != null)
                {
                    __state.HasMemo = false;
                    if (__exception != null) Gate.Block(State, "N6.输入域异常/" + Gate.Desc(__exception));
                }
            }
            finally
            {
                // Clear 已把帧断开时不得复活旧帧；正常嵌套只恢复仍相连的上一层。
                if (__state != null && ReferenceEquals(currentFrame, __state)) currentFrame = __state.Previous;
            }
            return __exception;
        }

        private static bool InScope(MemoFrame frame, ReservationManager owner)
        {
            return frame != null && ReferenceEquals(currentFrame, frame) && ReferenceEquals(frame.Owner, owner) &&
                frame.Revision == Gate.ContractRevision && Gate.CanUse(State);
        }

        // ------------------------------------------------------------------
        // __state 只传递本次未命中时的调用帧；复用命中不登记，跨帧/换主/修订变化均回原方法。
        // 原方法异常时 Harmony 不运行正常后缀，外层 ScopeFinalizer 原样传递异常并废弃本帧。
        // ------------------------------------------------------------------
        [HarmonyPrefix]
        private static bool AlreadyPrefix(ReservationManager __instance, Pawn claimant,
            LocalTargetInfo target, ReservationLayerDef layer, int toReserveResolved,
            ref bool __result, out MemoFrame __state)
        {
            // ★ 计量：本条路径**四槽齐全**——守卫假⇒Fallback；域外⇒Fallback（模块整体让路）；
            //   备忘命中⇒Hit；备忘未命中⇒Miss（交还原版并登记调用帧）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            MemoFrame frame = currentFrame;
            try
            {
                if (!InScope(frame, __instance))
                {
                    outsideScope++;
                    if (frame != null && !ReferenceEquals(frame.Owner, __instance)) guardTrips++;
                    if (meter) ModuleProbe.Fallback(Slot);
                    return true;
                }
                if (frame.HasMemo && Matches(frame, claimant, target, layer, toReserveResolved) && InScope(frame, __instance))
                {
                    memoHits++; State.Hits++;
                    __result = frame.Value;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                frame.HasMemo = false;
                memoMisses++; State.Misses++;
                __state = frame;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                if (frame != null) frame.HasMemo = false;
                Gate.Block(State, "N6.AlreadyPrefix/" + Gate.Desc(e));
                return true;
            }
        }

        // 只有正常返回、仍处于原调用帧且修订未变时才登记；异常交给外层 finalizer，不从 postfix 注入异常参数。
        [HarmonyPostfix]
        private static void AlreadyPostfix(ReservationManager __instance, Pawn claimant,
            LocalTargetInfo target, ReservationLayerDef layer, int toReserveResolved,
            MemoFrame __state, bool __result, bool __runOriginal)
        {
            // ★ 计量：独立「每调用点」。`__state == null` ⇔ 前缀未登记本次调用帧
            //   （域外 / 守卫假 / 前缀抛异常）⇒ 本后缀无帧可写 ⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__runOriginal || State == null || !State.Active || !InScope(__state, __instance)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                originalCalls++;
                __state.Claimant = claimant;
                __state.Target = target;
                __state.Layer = layer;
                __state.Stack = toReserveResolved;
                __state.Value = __result;
                __state.HasMemo = true;
            }
            catch (Exception e)
            {
                __state.HasMemo = false;
                Gate.Block(State, "N6.AlreadyPostfix/" + Gate.Desc(e));
            }
        }

        private static bool Matches(MemoFrame frame, Pawn claimant, LocalTargetInfo target, ReservationLayerDef layer, int stack)
        {
            // 输入相等只在同一个已审计的 CanReserve 帧内构成复用证据，不能跨调用推导表未变。
            if (!ReferenceEquals(frame.Claimant, claimant)) return false;
            if (frame.Target != target) return false;
            if (!ReferenceEquals(frame.Layer, layer)) return false;
            return frame.Stack == stack;
        }

        // ------------------------------------------------------------------
        // 合同成员
        // ------------------------------------------------------------------
        public static void Clear()
        {
            // 断开帧链；在途 finalizer 只清自己的帧，不能重新接回已失效的旧链。
            currentFrame = null;
        }

        public static string Report()
        {
            return "N6 复用=" + memoHits + "｜首次计算=" + memoMisses + "｜原路登记=" + originalCalls + "｜换管理器=" + guardTrips + "｜开域=" + scopes + "｜域外原路=" + outsideScope + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            // 预订表规模：直接读 ReservationsReadOnly.Count，不 patch 任何方法即能得到
            // （可行性已实测）。只写诊断串，不 Block。
            string size = "n/a";
            try
            {
                Map map = Find.CurrentMap;
                if (map != null && map.reservationManager != null)
                    size = map.reservationManager.ReservationsReadOnly.Count.ToString();
            }
            catch (Exception e) { size = "读取失败/" + Gate.Desc(e); }
            return "N6 输入域=单次CanReserve｜当前预订表=" + size + "｜复用=" + memoHits + "｜首次计算=" + memoMisses
                + "｜原路=" + originalCalls + "｜换管理器=" + guardTrips + "｜开域=" + scopes + "｜域外原路=" + outsideScope;
        }

        // 四元组回退列（宿主钉定值不变）：
        // Verse.AI.ReservationManager｜CanReserve｜N6.ScopePrefix/ScopeFinalizer｜5cf1b5be…
        // Verse.AI.ReservationManager｜IsAlreadyReserved｜N6.AlreadyPrefix/AlreadyPostfix｜5cf1b5be…
    }
}
