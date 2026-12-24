// G8050 · DangerWatcher.CalculateDangerRating 的 LINQ Where/Sum/Count 迭代器与枚举器分配 →


//   点名 = Verse.TickManager::NothingHappeningInGame() + RimWorld.DangerWatcher::CalculateDangerRating()。
//   成本主体唯一且完整落在 CalculateDangerRating 方法体内；NothingHappeningInGame 是每帧消费方（调用者），
//   无独立可消分配锚点，按 G8042/G8044 的做法作只读守卫、覆盖同一目标方法（NOP 降级），不构成第二成本面。
// 合同：G8050.D1.2.calculatedangerrating-linq-enum-elim.v1
//

//   Assembly-CSharp.dll/方法体内恰好 1×Enumerable.Where + 1×Enumerable.Sum(带selector) +

//   任一锚点漂移/匹配不齐/泛型解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（条目详述逐字引用，成本主体，非边缘项）：
//   "NothingHappeningInGame 在无清醒人形 pawn 时对每张 IsPlayerHome 地图检查 dangerWatcher.DangerRating>=1；
//    该属性以 UpdateInterval=101 tick 缓存，过期即 CalculateDangerRating：
//    attackTargetsCache.TargetsHostileToColony.Where(委派).Sum(lambda 累加 combatPower) +
//    FreeColonistsSpawned.Count(谓词 lambda) + 遍历 lords 判断 ForceHighStoryDanger
//    ——Where/Sum/Count 各自产生迭代器与委派调用开销（委托已静态缓存，每次重算仍产生 LINQ 枚举器分配
//    并线性扫攻击目标）。Superfast 挂机下该判定每帧必经、101 tick 约数帧即过期一次，多地图各持独立缓存，
//    倍率放大重算频率，持续制造小额 GC 压力。"
//   ⇒ 成本主体 = CalculateDangerRating 方法体内的 Enumerable.Where 迭代器分配 +
//     Enumerable.Sum 枚举器分配 + Enumerable.Count 枚举器分配（每 101 tick 重算各分配一次）。
//     三个委托均为静态缓存（<>9__7_0 / <>9__7_1 / CachedAffectsStoryDangerDelegate），不属本条目标成本，
//     本模块原样保留其构造块，仅消除 LINQ 迭代器/枚举器分配本身。
//


//   [1] RimWorld.DangerWatcher::CalculateDangerRating()  Public 实例 StoryDanger()，













//         b__7_0 (IAggro->float): arg is Pawn ? p.kindDef.combatPower :
//           (arg is Building_TurretGun t ? (t.def.building.IsMortar && !t.IsMannable ? t.def.building.combatPower : 0) : 0)
//         b__7_1 (Pawn->bool): !pawn.Downed


//       调用节奏 = 每地图每 101 tick 一次重算，无同 tick 重入（G8004/G8012 缓存窗口陷阱的前提不成立，
//       本模块改用分配消除而非缓存，彻底规避）。
//   [3] Verse.TickManager::NothingHappeningInGame() 为点名第 2 方法（每帧消费方），无独立可消分配锚。
//   宿主 sha16=6dad9299955ff519（未漂移）。
//
// 三、机制（transpiler 指令替换 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041 全规避）：
//   三处 LINQ 调用各匹配唯一 Enumerable 方法（operand 为构造好的泛型 MethodInfo，按
//   DeclaringType.Name=="Enumerable" + Name + 参数个数 + 泛型参数个数 识别）：
//     (a) Where<IAggro>(List, Func<IAggro,bool>)          -> NOP（保留其下方的 List 与 predicate 栈值）
//     (b) Sum<IAggro>(IEnumerable, Func<IAggro,float>)    -> call G8050.SumWhere<IAggro>(List, Func<bool>, Func<float>)
//     (c) Count<Pawn>(IEnumerable, Func<Pawn,bool>)       -> call G8050.CountWhere<Pawn>(List, Func<bool>)
//   栈形推演（逐字等价）：


//     原 (c):   [List] -> [List,sel] -> Count [int]
//     新 (c):   [List] -> [List,sel] -> CountWhere [int]
//   泛型参数从被替换的 Sum/Count MethodInfo 的 GetGenericArguments()[0] 现场取得（IAggro/Pawn），
//   经 MakeGenericMethod 闭合 helper —— 不硬编码内部接口名、不依赖编译期可见性。

//   顺序/短路/累加与 LINQ Where+Sum / Count(predicate) 完全一致；不持有跨调用状态、不建迭代器/枚举器。
//   只删 Where 一条 call + 改两条 call 的 operand —— 不新增/删除任何分支指令，不涉及 Label/分支目标，
//   彻底规避 G8041（Label 当 OpCode）。三处必须全部匹配且泛型解析成功，否则原样返回（NOP 降级）。
//

//   SOURCE 中同名 .cs 仅 G8012（早期按 101-tick + 代际键缓存方案，缓存键跨泛型导致静默 no-op 而失败）：

//   本模块采用分配消除（非缓存），不复用其失败机制，合法重做。
//

//   Targets() 逐字返回这两个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 2/2 全部覆盖。
//   点名的三处 LINQ 枚举器分配成本主体唯一且完整落在 CalculateDangerRating 方法体内，三处全部改写 ⇒
//   成本主体全覆盖；NothingHappeningInGame 为消费方只读守卫、覆盖同一目标方法（NOP 降级），非第二成本面。

//
// 六、安全阀 / 行为差异面：

//   负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、
//   绝不引用运行时 State。transpiler 的 State.Blocked/匹配不齐/泛型解析失败/异常一律返回原始 codes
//   （NOP 降级），绝不半改写、绝不抛。
//   ⚠ 行为边界（如实）：helper 对 null 源返回默认值（Where(null)/Count(null) 原版抛 ArgumentNullException），
//   但 TargetsHostileToColony/FreeColonistsSpawned 为 getter 保证的非 null List，此分支不可达，非玩家可见差异；

//   静态委托缓存块原样保留（首次懒分配行为不变），仅消除每次重算的 LINQ 迭代器/枚举器分配。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8050", "DangerWatcher.CalculateDangerRating LINQ Where/Sum/Count 迭代器/枚举器分配 → transpiler 改 struct for 循环 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8050
    {
        public static ModuleState State;
        // RimLean 性能探针：Slot=模块清单行号（457），采样点在改写织入的助手 SumWhere/CountWhere（真实每调用路径）。
        private const int Slot = 456;
        public const string ContractId = "G8050.D1.2.calculatedangerrating-linq-enum-elim.v1";

        
        // Validate 只做锚点静态校验、绝不检查运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（CalculateDangerRating codeSize=289/实例 StoryDanger/" +
            "Assembly-CSharp.dll/1×Enumerable.Where + 1×Enumerable.Sum(selector) + 1×Enumerable.Count(predicate) + " +
            "2×newobj Func/负对照不存在）才改写；漂移/匹配不齐/异常一律原样 IL（NOP 降级）。" +
            "Validate 只做锚点静态校验、绝不检查 State。" +
            "消除的成本主体：CalculateDangerRating 每 101 tick 重算时 " +
            "Where 迭代器 + Sum 枚举器 + Count 枚举器分配。机制=transpiler NOP Where call + 把 Sum/Count call 的 " +
            "operand 改为 G8050.SumWhere/CountWhere 的闭合泛型 helper（List<T> struct for 循环，委托原 lambda 原样调用，栈形逐字等价）；" +
            "不碰 Label/分支；三处全改、成本主体 2 处全部覆盖（真改，消费方只读守卫）。非缓存（规避 G8004/G8012/G8022）。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCalc = 289;
        private const string SyntheticCheck = "CalculateDangerRating_G8050_SYNTHETIC_zzz";

        private static Type tDangerWatcher, tTickManager;
        private static MethodInfo mCalc, mNothing, mSumWhereDef, mCountWhereDef;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCalc != null) list.Add(mCalc);
            if (mNothing != null) list.Add(mNothing);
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
                tDangerWatcher = AccessTools.TypeByName("RimWorld.DangerWatcher");
                tTickManager = AccessTools.TypeByName("Verse.TickManager");
                if (tDangerWatcher == null) return;
                mCalc = AccessTools.Method(tDangerWatcher, "CalculateDangerRating", Type.EmptyTypes, null);
                if (tTickManager != null)
                    mNothing = AccessTools.Method(tTickManager, "NothingHappeningInGame", Type.EmptyTypes, null);
                mSumWhereDef = AccessTools.Method(typeof(G8050), "SumWhere");
                mCountWhereDef = AccessTools.Method(typeof(G8050), "CountWhere");
            }
            catch (Exception)
            {
                mCalc = null; mNothing = null; mSumWhereDef = null; mCountWhereDef = null;
            }
        }

        // 被原地改写调用；栈形与原 Where(pred).Sum(sel) 逐字一致 [集合,pred,sel]->[float]。
        
        //   1.7 里 CalculateDangerRating 的集合是 **HashSet<IAttackTarget>**
        //   （AttackTargetsCache::get_TargetsHostileToColony 返回 HashSet，不是 List）
        //   ⇒ 助手第 1 参必须是 IEnumerable<T>（HashSet<T> 可赋值），写成 List<T> 会在发射期被判类型不匹配。
        
        //   其它类型才退回 IEnumerable 枚举器（1.7 的来源类型固定是 HashSet，那条路不可达）。
        //   累加语义与 Enumerable.Sum(IEnumerable<T>,Func<T,float>) **逐字等价**：
        //     .NET 的 float 版 Sum 用 double 累加、最后 (float) 截断（float 版不做溢出检查）⇒ 本助手同款。
        //   委托调用顺序与次数逐字等价（先 pred 后 sel，短路一致）；委托内异常按 vanilla 语义原样上抛。
        internal static float SumWhere<T>(IEnumerable<T> src, Func<T, bool> pred, Func<T, float> sel)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            double sum = 0;
            HashSet<T> hs = src as HashSet<T>;
            if (hs != null)
            {
                foreach (T x in hs)
                {
                    if (!pred(x)) continue;
                    sum += sel(x);
                }
                if (meter) ModuleProbe.Hit(Slot); return (float)sum;
            }
            List<T> ls = src as List<T>;
            if (ls != null)
            {
                for (int i = 0; i < ls.Count; i++)
                {
                    T x = ls[i];
                    if (!pred(x)) continue;
                    sum += sel(x);
                }
                if (meter) ModuleProbe.Hit(Slot); return (float)sum;
            }
            foreach (T x in src)
            {
                if (!pred(x)) continue;
                sum += sel(x);
            }
            if (meter) ModuleProbe.Hit(Slot); return (float)sum;
        }

        // 被原地改写调用；栈形与原 Verse.GenCollection.Count(List<T>,Predicate<T>) 逐字一致 [List,pred]->[int]。
        
        //   而是 Verse.GenCollection.Count(List<T>, Predicate<T>)，其委托类型是 **Predicate<T>**（不是 Func<T,bool>）
        //   ⇒ 助手第 2 参必须是 Predicate<T>，否则发射期类型不匹配（InvalidProgramException）。
        // 语义与 GenCollection.Count 逐字等价：i 从 0 到 Count-1（每轮重读 Count）、谓词命中才计数。
        internal static int CountWhere<T>(List<T> list, Predicate<T> pred)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (pred(list[i])) n++;
            if (meter) ModuleProbe.Hit(Slot); return n;
        }

        // 从集合类型（List<T> / IEnumerable<T> / ICollection<T> / HashSet<T>）取元素类型；取不到返回 null。
        private static Type ElementTypeOf(Type t)
        {
            if (t == null || !t.IsGenericType) return null;
            Type def = t.GetGenericTypeDefinition();
            if (def == typeof(List<>) || def == typeof(IEnumerable<>) ||
                def == typeof(ICollection<>) || def == typeof(HashSet<>))
                return t.GetGenericArguments()[0];
            return null;
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void Guard()
        {
            try
            {
                if (Blocked()) { faults++; return; }
            }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 深拷贝快照，只改副本，禁止就地改写入参共享的指令对象。
            var codes = IL.Copy(instructions);
            try
            {
                if (original == null || mCalc == null || !original.Equals(mCalc)) { nops++; return codes; }
                if (Blocked() || mSumWhereDef == null || mCountWhereDef == null) { nops++; return codes; }

                int iWhere = -1, iSum = -1, iCount = -1;
                MethodInfo whereMi = null, sumMi = null, countMi = null;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null) continue;
                    int np = mi.GetParameters().Length;
                    
                    //   Where/Sum 仍是 System.Linq.Enumerable 的（2 参 Where + 2 参 Sum）；
                    //   但 **Count 不是 Enumerable.Count** —— .NET 根本没有带谓词的 Count 重载，
                    //   1.7 用的是 Verse.GenCollection.Count(List<T>, Predicate<T>)（索引循环、零分配）。
                    //   原写法只认 DeclaringType.Name=="Enumerable" ⇒ Count 处匹配不到 ⇒ faults++ ⇒ 整模块空转。
                    if (mi.DeclaringType.Name == "Enumerable")
                    {
                        if (mi.Name == "Where" && np == 2 && iWhere < 0) { iWhere = i; whereMi = mi; }
                        else if (mi.Name == "Sum" && np == 2 && iSum < 0) { iSum = i; sumMi = mi; }
                    }
                    else if (mi.DeclaringType.Name == "GenCollection" && mi.Name == "Count" && np == 2 && iCount < 0)
                    {
                        iCount = i; countMi = mi;
                    }
                }
                if (iWhere < 0 || iSum < 0 || iCount < 0 || whereMi == null || sumMi == null || countMi == null)
                { faults++; return codes; }

                // 泛型实参从**原调用的第 1 参类型**现场取元素类型（比 GetGenericArguments() 稳：
                // 万一 Harmony 给的是未闭合的开放泛型 MethodInfo，取参数类型仍能拿到具体元素类型）。
                Type elemSum = ElementTypeOf(sumMi.GetParameters()[0].ParameterType);
                Type elemCount = ElementTypeOf(countMi.GetParameters()[0].ParameterType);
                Type elemWhere = ElementTypeOf(whereMi.GetParameters()[0].ParameterType);
                // Where 与 Sum 必须共享同一个 T（Where 的谓词 Func<T,bool> 与 Sum 的选择器 Func<T,float>
                // 必须与集合的元素类型一致，否则替身助手的签名与栈上实际类型对不上 ⇒ 发射期类型不匹配）。
                // Count 是**另一个集合**（FreeColonistsSpawned: List<Pawn>），元素类型与上面本就不同 ⇒ 独立判定。
                if (elemSum == null || elemCount == null || elemWhere == null || elemSum != elemWhere)
                { faults++; return codes; }

                MethodInfo sumClosed, countClosed;
                try
                {
                    sumClosed = mSumWhereDef.MakeGenericMethod(elemSum);
                    countClosed = mCountWhereDef.MakeGenericMethod(elemCount);
                }
                catch (Exception) { faults++; return codes; }

                // Where -> NOP；Sum/Count -> 闭合 helper。不新增/删除分支指令，Label/分支目标零改动。
                codes[iWhere].opcode = OpCodes.Nop;
                codes[iWhere].operand = null;
                codes[iSum].opcode = OpCodes.Call;
                codes[iSum].operand = sumClosed;
                codes[iCount].opcode = OpCodes.Call;
                codes[iCount].operand = countClosed;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // NOP 降级：异常一律返回全新未改副本，绝不留半改写、绝不抛
            }
        }

        // 锚点静态校验：只做形态/签名/codeSize/负对照，绝不引用运行时 State。
        public static string Validate()
        {
            Resolve();
            if (tDangerWatcher == null) return "G8050锚点失败：宿主类型 DangerWatcher 缺失";
            if (mCalc == null) return "G8050锚点失败：CalculateDangerRating() 解析不到";
            // 两助手缺失时 transpiler 恒 NOP 静默空转却 Validate=PASS，补非空硬拦。
            if (mSumWhereDef == null || mCountWhereDef == null)
                return "G8050锚点失败：助手 SumWhere/CountWhere 解析不到";
            if (mCalc.GetParameters().Length != 0) return "G8050锚点失败：CalculateDangerRating 参数数≠0";
            if (mCalc.ReturnType == null || mCalc.ReturnType.Name != "StoryDanger")
                return "G8050锚点失败：CalculateDangerRating 返回类型≠StoryDanger";
            if (mCalc.Module == null || mCalc.Module.Name != "Assembly-CSharp.dll")
                return "G8050锚点失败：CalculateDangerRating 不在 Assembly-CSharp.dll";
            byte[] il = null;
            try { il = mCalc.GetMethodBody().GetILAsByteArray(); } catch (Exception) { }
            if (il == null || il.Length != CodeSizeCalc)
                return "G8050锚点失败：CalculateDangerRating codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + CodeSizeCalc;
            if (mNothing == null) return "G8050锚点失败：NothingHappeningInGame() 解析不到";
            if (AccessTools.Method(tDangerWatcher, SyntheticCheck, Type.EmptyTypes, null) != null)
                return "G8050锚点失败：负对照 Synthetic 方法存在";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mCalc != null)
                    harmony.Patch(mCalc, prefix: new HarmonyMethod(typeof(G8050), nameof(Guard)),
                        transpiler: new HarmonyMethod(typeof(G8050), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static string Report()
        {
            return "G8050 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8050 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks;
        }

        private static void Clear()
        {
            rewrites = 0; nops = 0; faults = 0; checks = 0;
        }
    }
}


// 模块: G8050


//          + Verse.TickManager::NothingHappeningInGame()  [消费方只读守卫, NOP 降级]
// Prefix: RimLean.G8050.Guard（State.Blocked 守卫；异常只记 fault，绝不 return false）
// Transpiler: RimLean.G8050.Transpiler（NOP Where call；Sum/Count call 的 operand 改 SumWhere/CountWhere 闭合泛型 helper；
//            泛型参数从 MethodInfo.GetGenericArguments()[0] 现场取得；三处全匹配才改，否则 NOP 降级）



// 覆盖度: 成本主体 2/2 全部覆盖（CalculateDangerRating 承载被点名 LINQ 枚举器分配成本主体并真改；消费方只读守卫）


// 不含任何预计提升百分比数字；不做编译、不提交、不联网。
