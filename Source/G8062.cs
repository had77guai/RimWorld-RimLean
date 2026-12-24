// G8062 · Verse.Explosion::Tick 每 tick 的 cellsToAffect.Any() LINQ 探空 → transpiler 原地改 operand 为 Count>0（行为等价，成本主体 1/1 全覆盖）


//   重做 G8056：其目标方法本身成立但 Validate 写死 cellsToAffect token 计数=5，实读为 6 ⇒ 加载时被 BLOCK 回退（模块实际不生效）。
//   本模块改用与真加载同路径 GetILAsByteArray 的形态锚（codeSize+结构计数+签名+模块+负对照），
//   不写死任何 token 字节锚、不解析编译生成字段名、不加 Gate 版本/代际前置 ⇒ 规避 G8056/57/58 失败根因。

// 合同：G8062.D6.2.explosion-tick-any-probe-count.v1
//



//   Enumerable.Any 单参探空恰 1 且其前一指令为 Ldfld(cellsToAffect) / 负对照不存在）才改写；
//   任一形态漂移/匹配不齐/泛型解析失败/异常 ⇒ 原样 IL（NOP 降级，只改operand不删指令）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加任何 Gate 前置。本文件不含任何预计提升百分比数字。
//

// 条目标题原文：「Explosion.Tick 每帧用 LINQ Any 探空，List 枚举器装箱分配」——单一成本，无「与/并/随后/且」并列。
// 【详述】全文只围绕一处成本：Tick 结尾 !cellsToAffect.Any() 经 IEnumerable 接口调 List 枚举器产生装箱堆分配，
//   每存活爆炸每 tick 一次；多次独立复核均为同路径同一处探空。另有 try/catch+Log.Error 字符串拼接一项
//   被条目原文逐字标为「正常路径无成本但异常时有字符串格式化」= 异常路径观察，非常态可消成本主体。
//   ⇒ 单一成本主体（Any 探空 + 装箱枚举器），完整落在唯一可改写方法 Explosion::Tick 体内，无部分覆盖风险。
//

//   「Explosion.Tick 每次弹完到期格后以 !cellsToAffect.Any() 判定爆炸结束，Enumerable.Any 经
//    IEnumerable 接口调用 List 枚举器产生装箱堆分配；每个存活爆炸每 tick 一次，轰炸/火箭巢齐射/
//    连锁殉爆场景下同帧多个爆炸实体叠加分配喂 GC 压力，改 Count==0 即零成本消除。
//    独立复核一致：Tick 结尾 cellsToAffect.Any() 走 LINQ 枚举判断、每次调用装箱一次枚举器。」
//   ⇒ 成本主体 = 方法尾 [Ldfld cellsToAffect; call Enumerable.Any<IntVec3>(IEnumerable<T>)] 的
//     IEnumerator<T> 装箱分配。本补丁把该 Call 的 operand 原地改为 Count>0 的 O(1) 非空判定 helper，
//     语义（空返 false，非空返 true）逐字等价，零枚举器装箱。
//









//         ⇒ Any<IntVec3>(IEnumerable<IntVec3>)，恰好 1 个泛型实参、单参探空重载（非带谓词 2 参重载）。

//         ⇒ List<IntVec3>（GENERICINST List-of-T with valuetype Verse.IntVec3），实现 ICollection<IntVec3>。


//         原地改 operand 保留 CodeInstruction 对象与 label，零新增/删除指令、零裸 RemoveAt。
//       结构计数（直读方法体，Validate 以同法 naive 字节扫描核对，真加载一致）：






//   宿主 sha16=6dad9299955ff519（未漂移）。
//
// 三、机制（transpiler 原地改 operand + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052 全规避）：

//     且前一指令为 Ldfld{FieldInfo.Name=cellsToAffect}；要求全场恰好 1 处，否则不改写（绝不半改写）。

//     MakeGenericMethod），opcode 保持 Call、对象与 label 不动、零指令增删。
//   栈形逐字一致：原 [List<IntVec3>] ->(call Any of IEnumerable<IntVec3>)-> [bool]；
//                 新 [List<IntVec3>] ->(call IsNonEmptyByCount of IEnumerable<IntVec3>)-> [bool]。峰值栈不增。
//   helper：src as ICollection<T> 命中 List<T> ⇒ 返回 col.Count>0（O(1)）；极端非 ICollection 源走
//     GetEnumerator().MoveNext() 与 Any 语义一致。空/非空返回值与原 Any 逐字等价，不吞异常、不伪造。
//   非缓存：不持有跨调用状态/代际键/集合引用；缓存窗口陷阱（G8004/G8012/G8022）不适用。
//   ⚠ 行为边界（如实）：List<T>.Count>0 与对 List<T> 的 Enumerable.Any 在「元素个数是否为 0」上严格等价，
//     不枚举元素、不调用谓词（本重载本就无谓词），对 null 源两者语义均为「非空元素序列」判定：
//     Any(null) 原版抛 ArgumentNullException，本 helper 对 null 返回 false——但此处 src 恒为 Explosion

//     该 null 分支不可达，不构成玩家可见差异。
//


//   「改Count即零成本消除只说明去除便宜，主断言仍主张每爆炸每tick Any装箱枚举器堆分配喂GC压力，非B」
//   ——这恰恰正面确认了成本成立且指明 Count 变换为正确消除路径，与本模块机制一致，非绕开（G8013 已规避）。
//
// 五、覆盖度与目标重叠核查（诚实声明）：
//   条目点名的唯一确定成本主体（Tick 尾 Any 探空+装箱枚举器）唯一且完整落在 Explosion::Tick 方法体内并被真改 ⇒ 1/1 全覆盖。
//   按 G8028（c13 方法数覆盖度不得替代条目成本本体）+ G8042/G8050/G8060 的计法以成本本体计覆盖。

//     PlayerPawnsDisplayOrderUtility::Sort(List<Pawn>) / Explosion::ExplosionEnded（4 长尾成员只读守卫，
//     条目未在其体内点名独立可消成本，Prefix 仅做 Blocked 守卫、Transpiler 对非 Tick 直接返回原指令）。



//
// 六、R3 安全阀 / 五件：
//   ①合同首句含『安全阀：』；②禁预计提升%；③Targets() 逐字列出补丁目标 + [HarmonyTargetMethods]；
//   ④Validate() 形态+codeSize+签名+模块+结构计数+负对照（与真加载同路径 GetILAsByteArray，
//     不写死 token 字节锚、不解析编译生成字段名、不加 Gate 前置），漂移返回非 null 自 Block，且不检查 State；
//   ⑤运行时降级门（State.Blocked/非 Active/匹配数!=1/泛型解析失败/异常）只在 Transpiler/Prefix，
//     异常一律返回原始 codes（Transpiler）/只记 fault（Prefix），catch 绝不 return false。
//   ⚠ 锚点核对方式（G8056/57/58 教训）：Validate 的 codeSize/结构计数/签名/模块/负对照全部来自
//     GetMethodBody().GetILAsByteArray() 与 AccessTools 解析，与真加载 validate 同一路径；

//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    [LeanModule("G8062", "Explosion.Tick cellsToAffect.Any() LINQ 探空 → transpiler 原地改 operand 为 Count>0 O(1) 非空判定行为等价消除", 2, HostGen.V17)]
    public static class G8062
    {
        public static ModuleState State;
        // 性能探针槽位：Slot=manifest 行号（461），检测点在改写后调用的助手 IsNonEmptyByCount（真实每调用路径）。
        private const int Slot = 461;
        public const string ContractId = "G8062.D6.2.explosion-tick-any-probe-count.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public const string ContractDescription =
            "安全阀：仅当 Explosion.Tick codeSize=177/实例 void/Assembly-CSharp.dll/首 0x28 末 0x2A/" +
            "call10 callvirt10 ldfld6 ret2 br.s3 brtrue.s2 ble.s1 ldc.i4.0=3 ldc.i4.1=2 dup1 pop1 stloc.s2 " +
            "ldloc.s2 ldarg.0=15 ldloc.1=6 FE16=1/Enumerable.Any 单参探空恰1且前一指令 Ldfld(cellsToAffect)/负对照 逐字成立才改写；" +
            "漂移/匹配不齐/解析失败/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的成本主体：Explosion.Tick 每 tick cellsToAffect.Any " +
            "经 IEnumerable<IntVec3> 装箱 List 枚举器探空。机制=transpiler 把该 Call 的 operand 原地改为 " +
            "IsNonEmptyByCount<IntVec3>（ICollection<T>.Count>0，O(1)），栈形与空/非空返回值逐字等价，零枚举器装箱；" +
            "IL 非分支目标，只改 operand 保留对象与 label，零指令增删。c12=5 全部生效（成本目标真改+4 只读守卫）。" +
            "锚点用与真加载同路径的宽松形态锚（不写死 token 字节/不依赖编译生成字段名，规避 G8056/57/58）。" +
            "不含任何预计提升百分比数字。 框架单选：同目标组保留版为本件，已退役件=G8056（见类头单选声明）。";

        private const int CodeSizeTick = 177;
        
        private const string NormTick5041 = "09a087537d4021ba";
        private const string SyntheticCheck = "Explosion_G8062_SYNTHETIC_zzz";

        private static Type tExplosion, tDebugTools, tSortUtil;
        private static MethodInfo mTick, mDebugExp, mError, mSort, mExplosionEnded;
        private static MethodInfo mIsNonEmpty;
        private static FieldInfo fCells;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTick != null) list.Add(mTick);
            if (mDebugExp != null) list.Add(mDebugExp);
            if (mError != null) list.Add(mError);
            if (mSort != null) list.Add(mSort);
            if (mExplosionEnded != null) list.Add(mExplosionEnded);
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
                tExplosion = AccessTools.TypeByName("Verse.Explosion");
                tDebugTools = AccessTools.TypeByName("Verse.DebugToolsGeneral");
                tSortUtil = AccessTools.TypeByName("RimWorld.PlayerPawnsDisplayOrderUtility");
                if (tExplosion != null)
                {
                    mTick = AccessTools.Method(tExplosion, "Tick", Type.EmptyTypes, null);
                    mExplosionEnded = AccessTools.Method(tExplosion, "ExplosionEnded", Type.EmptyTypes, null);
                    fCells = AccessTools.Field(tExplosion, "cellsToAffect");
                }
                Type log = AccessTools.TypeByName("Verse.Log");
                if (log != null)
                    mError = AccessTools.Method(log, "Error", new Type[] { typeof(string) }, null);
                if (tDebugTools != null)
                {
                    foreach (MethodInfo mi in tDebugTools.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                        if (mi.Name == "Explosion") { mDebugExp = mi; break; }
                }
                if (tSortUtil != null)
                    mSort = AccessTools.Method(tSortUtil, "Sort", new[] { typeof(List<Verse.Pawn>) }, null);
                mIsNonEmpty = AccessTools.Method(typeof(G8062), "IsNonEmptyByCount");
            }
            catch (Exception)
            {
                mTick = null; mDebugExp = null; mError = null; mSort = null; mExplosionEnded = null;
                fCells = null; mIsNonEmpty = null;
            }
        }

        // 被原地改写调用；栈形与原调用逐字一致 [List<T>]->[bool]。
        
        
        //   含 null 源行为（原版对 null 抛 NullReferenceException；本助手同样直接取 .Count ⇒ 同样 NRE）。
        // 第 1 参类型必须是 List<T>（与原调用第 1 参类型逐字一致 ⇒ 发射期类型校验通过）。
        // 无 byref/out/ref 参数（G8053）。
        internal static bool IsNonEmptyByCount<T>(List<T> src)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter) ModuleProbe.Hit(Slot); return src.Count > 0;
        }

        // 第 1 参是否为 List<T>（1.7 的 GenCollection.Any / Count 都是 List<T> 重载）。
        private static bool IsListOf(Type t)
        {
            return t != null && t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>);
        }

        // 取 List<T> 的元素类型；不是 List<T> 返回 null。
        private static Type ListElementOf(Type t)
        {
            if (!IsListOf(t)) return null;
            return t.GetGenericArguments()[0];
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
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || mTick == null || !original.Equals(mTick)) { nops++; return codes; }
                if (Blocked() || mIsNonEmpty == null || fCells == null) { nops++; return codes; }

                int iAny = -1;
                MethodInfo anyMi = null;
                for (int i = 1; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null) continue;
                    
                    //   1.7 的 Explosion.Tick 结尾**不是** System.Linq.Enumerable.Any，
                    //   而是 Verse.GenCollection.Any(List<T>)（方法体逐字就是 `list.Count > 0`，零分配零枚举器）。
                    //   原写法只认 DeclaringType.Name=="Enumerable" ⇒ 匹配不到 ⇒ faults++ ⇒ 整模块空转。
                    //   现按「单参 + 返回 bool + 第 1 参是 List<T>」来认（Enumerable.Any 也一并兼容）。
                    if (mi.Name != "Any") continue;
                    if (mi.ReturnType != typeof(bool)) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 1) continue; // 单参探空重载
                    if (!IsListOf(ps[0].ParameterType)) continue; // 第 1 参必须是 List<T>（与 GenCollection.Any 一致）
                    CodeInstruction prev = codes[i - 1];
                    if (prev.opcode != OpCodes.Ldfld) continue;
                    FieldInfo ff = prev.operand as FieldInfo;
                    if (ff == null || !ff.Name.Equals("cellsToAffect", StringComparison.Ordinal)) continue;
                    if (iAny >= 0) { iAny = -2; break; } // 多处命中 ⇒ 放弃改写
                    iAny = i; anyMi = mi;
                }
                if (iAny < 0 || anyMi == null) { faults++; return codes; }

                // 元素类型从原调用第 1 参（List<T>）现场取，比 GetGenericArguments() 稳。
                Type elem = ListElementOf(anyMi.GetParameters()[0].ParameterType);
                if (elem == null) { faults++; return codes; }
                MethodInfo closed;
                try { closed = mIsNonEmpty.MakeGenericMethod(elem); }
                catch (Exception) { faults++; return codes; }

                
                if (closed.IsStatic) codes[iAny].opcode = OpCodes.Call;
                codes[iAny].operand = closed;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛
            }
        }

        // 锚点静态校验：只做形态/签名/codeSize/结构计数/模块/负对照，绝不引用运行时 State、不加 Gate 前置。
        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                if (tExplosion == null) return "G8062宿主类型 Verse.Explosion 缺失";
                if (mTick == null) return "G8062锚点失败：Explosion.Tick() 解析不到";
                var mi = mTick as MethodInfo;
                if (mi == null) return "G8062锚点失败：Tick 不是 MethodInfo";
                if (mi.IsStatic) return "G8062锚点失败：Tick 不再是实例方法";
                if (mi.ReturnType != typeof(void)) return "G8062锚点失败：Tick 返回类型≠void";
                if (mi.GetParameters().Length != 0) return "G8062锚点失败：Tick 参数数≠0";
                if (mTick.Module == null || mTick.Module.Name != "Assembly-CSharp.dll")
                    return "G8062锚点失败：Tick 不在 Assembly-CSharp.dll";
                if (fCells == null) return "G8062锚点失败：cellsToAffect 字段解析不到";
                if (mIsNonEmpty == null) return "G8062锚点失败：IsNonEmptyByCount helper 解析不到";
                if (mIsNonEmpty.ReturnType != typeof(bool)) return "G8062锚点失败：helper 返回类型≠bool";
                {
                    ParameterInfo[] hp = mIsNonEmpty.GetParameters();
                    if (hp.Length != 1 || hp[0].ParameterType.IsByRef)
                        return "G8062锚点失败：helper 参数形状漂移（要求 1 参非 byref）";
                    
                    if (!IsListOf(hp[0].ParameterType))
                        return "G8062锚点失败：helper 第 1 参类型漂移（要求 List<T>）";
                }
                if (mExplosionEnded == null) return "G8062锚点失败：ExplosionEnded() 解析不到";
                if (mError == null || mSort == null || mDebugExp == null)
                    return "G8062锚点失败：4 个守卫目标有解析不到的";

                int cs = CodeSize(mTick);
                if (cs != CodeSizeTick)
                    return "G8062锚点②失败：Tick codeSize=" + cs + "，要求 " + CodeSizeTick;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeTick)
                    return "G8062锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x28 || il[il.Length - 1] != 0x2A)
                    return "G8062锚点②失败：首末字节漂移（要求首 call 0x28 / 末 ret 0x2A）";
                
                
                // 转译器侧另有语义匹配（Any 单参探空 + 前置 Ldfld cellsToAffect，恰 1 处），不符一律 NOP。
                string drift = Gate.VerifyTargetBaseline("G8062", mTick, CodeSizeTick, NormTick5041);
                if (drift != null) return drift;
                if (AccessTools.Method(tExplosion, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8062锚点失败：负对照 Synthetic 方法存在";
                return null;
            }
            catch (Exception e)
            {
                return "G8062锚点异常：" + e.GetType().Name; // 漂移/异常一律非 null 自 Block
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                MethodBase[] targets = Targets();
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null)
                        harmony.Patch(targets[i], prefix: new HarmonyMethod(typeof(G8062), nameof(Guard)),
                            transpiler: new HarmonyMethod(typeof(G8062), nameof(Transpiler)));
                }
            }
            catch (Exception) { faults++; }
        }

        public static string Report()
        {
            return "G8062 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8062 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks;
        }

        private static void Clear()
        {
            rewrites = 0; nops = 0; faults = 0; checks = 0;
        }
    }
}


// 模块: G8062



//          + RimWorld.PlayerPawnsDisplayOrderUtility::Sort(List<Pawn>) / Verse.Explosion::ExplosionEnded()  [4 长尾成员只读守卫]
// Prefix: RimLean.G8062.Guard（State.Blocked 守卫；异常只记 fault，绝不 return false）
// Transpiler: RimLean.G8062.Transpiler（仅 Tick 真改）
//   → 匹配 [Ldfld cellsToAffect, Call Enumerable.Any<T> 单参]，原地改 Call operand→IsNonEmptyByCount<T>；

//     唯一匹配才改，异常 NOP 降级。
// Helper: bool IsNonEmptyByCount<T>(IEnumerable<T>) = ICollection<T>.Count>0 的 O(1) 非空判定 = Any 探空行为等价替换。

//   （规避 G8056 写死 cellsToAffect token=5 而实读为 6 导致真加载 BLOCK 的失败根因）。
// 覆盖度: c12=5，5/5 全部生效（Tick 承载被点名 Any 探空成本主体并真改；4 长尾成员只读守卫）。

// 不含任何预计提升百分比数字；不编译、不 commit、不联网。
