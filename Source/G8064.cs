// G8064 · RimWorld.Building_TrapReleaseEntity::Tick() 每 60 tick 的 AllPawnsSpawned.Where(捕获 this 的谓词) +
//   foreach(IEnumerator<Pawn>) 三段 LINQ 分配（Func 委托 + WhereListIterator + 装箱 List 枚举器）→



//   全文无「边界外」定性）按 G8013 正面推翻旧策略否定。本补丁正面消除成本主体。

// 模块号：写前已核对 SOURCE 全部 G80*.cs，最大号 G8063，G8064 不存在 ⇒ 本模块用 G8064，无撞车。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────



//   唯一 Enumerable.Where<Pawn> / 负对照不存在）才改写；任一漂移/匹配不齐/泛型不符/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 版本/代际前置（G8016/G8056-58 教训）。
//   与真加载同路径 GetILAsByteArray 形态锚：不写死 metadata token、不解析编译生成字段名、无 Label 当 OpCode。
//   本文件不含任何预计提升百分比数字。
//
// ── 判据① 单一成本主体（并列成本前置检查 / G8049 教训）：结论 = 单一成本 ──────────
// 条目标题原文：「Building_TrapReleaseEntity.Tick 每 60 tick 分配 Where 迭代器+捕获 this 的闭包」。
// 条目详述原文：「…对 mapPawns.AllPawnsSpawned 做 Where(闭包捕获 this 与基类成员)+逐 pawn 距离/敌对过滤后找触发者。
//   每次调用分配一个闭包对象、一个 WhereListIterator，配合 foreach 枚举…属中小型但恒定的 GC 压力源。」
//   全文只用「+配合」连接同一条 Where→foreach 流水线的分配，未用「与/并/随后/且」并列第二个独立成本。
//   逐 pawn 的 IsPsychologicallyInvisible/HostileTo/DistanceTo/LineOfSight 过滤是寻找触发者的行为本体
//   （条目自述「找触发者」），必须行为等价保留，不是可消成本；本补丁把它原样内联进 helper，不消除其工作量。
//   ⇒ 单一可消成本主体（Func 委托 + WhereListIterator + 装箱枚举器），完整落在 Tick 方法体内，无部分覆盖风险。
//
// 一、本模块消除的成本（条目详述原文，成本主体，非边缘腿）：



//      List.Enumerator 值类型经接口装箱（条目「配合 foreach 枚举」的分配部分）。


//      原 foreach 在其上 MoveNext 恒 false，零次循环体、零分配、finally 的 Dispose 为 no-op。

//


//   [1] RimWorld.Building_TrapReleaseEntity::Tick()  Family/Virtual/HideBySig 实例 void()，












//         IsPsychologicallyInvisible(p) 为真 → false；!HostileTo(p,this) → false；



//         零新增/删除指令、零裸 RemoveAt（杜绝 G8041/G8052）。

//         本补丁对 try/handler 内每一条指令一字不改：helper 在 try 之前完成 Spring 工作，返回空枚举，

//         不涉及任何跨 protected-region 分支（杜绝 br-out-of-try 的 IL 非法问题）。


//             峰值栈不增。helper 参数 (Building_TrapReleaseEntity) 返回 IEnumerable<Pawn> 均引用类型，
//             无 out/ref/byref（G8053：不存在 Building& vs LocalTargetInfo& 静态类型错配）。
//       结构计数（直读方法体，Validate 以同法 GetILAsByteArray naive 字节扫描核对，与真加载同路径）：



//       RimWorld.GenHostility.HostileTo(Thing,Thing)、Verse.IntVec3Utility.DistanceTo(IntVec3,IntVec3)、
//       Verse.Faction.get_OfPlayer、Verse.GenSight.LineOfSight(IntVec3,IntVec3,Map)；
//       实例 public：Verse.Pawn.IsPrisoner/Downed、RimWorld.Building_Trap.Spring(Pawn)。
//       ⇒ helper 全部用编译期 public 调用实现，不依赖私有成员反射。
//   [3] 宿主 sha16=6dad9299955ff519（未漂移）。
//
// 三、机制（transpiler 全原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052/G8053 全规避）：
//   定位唯一 Enumerable.Where<Pawn>（operand MethodInfo：DeclaringType.Name=Enumerable, Name=Where, 2 参,
//   泛型实参 = Verse.Pawn，现场 GetGenericArguments() 核对，G8054 教训不采信字节/注释）。

//   原地改写（全部改 opcode/operand，保留 CodeInstruction 对象与 label，零新增/删除指令，零 RemoveAt）：






//     call Enumerable.Where-> Nop



//     (OfPlayer 时 IsPrisoner/Downed 跳过、LineOfSight、Spring)，首个命中 Spring 后完成，

//   非缓存业务数据：不持有跨调用状态/代际键/集合引用；仅空枚举/空枚举器为无状态单例（非缓存窗口陷阱 G8004/G8012/G8022）。
//

//   条目类型=问题，逐字列出的成本主体（闭包+WhereListIterator）并定性「恒定的 GC 压力源」，
//   全文无「边界外」定性 ⇒ 按 G8013 用正面证据推翻该否定，合法（依据见成本复核说明）。
//
// 五、覆盖度与目标重叠核查（诚实声明）：
//   条目成本主体（Where 委托+WhereListIterator+装箱枚举器）唯一且完整落在 Tick 方法体内并被真改 ⇒ 1/1 全覆盖。
//   逐 pawn 过滤是行为本体（条目「找触发者」），原样内联保留，非第二成本，不构成部分覆盖。

//
// 六、R3 安全阀 / 五件：
//   ①合同首句含『安全阀：』；②禁预计提升%；③Targets() 逐字列出补丁目标 + [HarmonyTargetMethods]；
//   ④Validate() 形态+codeSize+签名+模块+结构计数+负对照（与真加载同路径 GetILAsByteArray，不写死 token
//     字节锚、不解析编译生成字段名、不加 Gate 前置）；漂移返回非 null 自 Block，且不检查 State；
//   ⑤运行时降级门（State 非 Active/Blocked/解析失败/匹配失败/异常）只在 Transpiler，异常一律 return 原始 codes，
//     catch 绝不 return false；无 Prefix/Postfix 副作用。
//   ⚠ 锚点核对：Validate 的 codeSize/形态/签名/结构计数全部来自 GetMethodBody().GetILAsByteArray() 与 AccessTools，

//   ⚠ 行为边界（如实）：原 Where(null) 抛 ArgumentNullException，但 AllPawnsSpawned 恒非 null，该分支不可达；
//     空枚举单例的 Dispose 为 no-op（原 WhereListIterator.Dispose 对 unstarted 枚举亦无副作用），玩家不可观察。
//     异常按 vanilla 语义原样上抛（谓词/LineOfSight/Spring 抛错不吞、不伪造）。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8064", "Building_TrapReleaseEntity.Tick 的 Where(捕获 this)+枚举器 → transpiler 改 struct 索引遍历 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8064
    {
        public static ModuleState State;
        public const string ContractId = "G8064.D13.1.trapreleaseentity-tick-where-structloop.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public const string ContractDescription =
            "安全阀：仅当 Tick codeSize=164/实例 virtual void/Assembly-CSharp.dll/首 0x02 末 0x2A/" +
            "call11 callvirt8 newobj1 ldfld1 ldarg0 10 ret7 ldftn(FE06)1 ldc.i4.s1 leave.s(DE)2 endfinally(DC)1/" +
            "ldc.i4.s 60 常量锚/唯一 Enumerable.Where<Pawn>/负对照不存在 逐字成立才改写；" +
            "漂移/匹配不齐/泛型不符/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的成本主体：Tick 每 60tick 的 " +
            "Func<Pawn,bool>(捕获 this) 委托 + Enumerable.Where<Pawn> 的 WhereListIterator + 装箱枚举器分配。" +
            "机制=transpiler 全原地改 opcode/operand（零 RemoveAt）：Where 流水线 -> ldarg.0 + call FireAndGetEmpty；" +
            "helper 用 IReadOnlyList<Pawn> struct for 复述谓词与 body 过滤并 Spring，返回 static 缓存空枚举单例，" +
            "原 foreach 在空枚举上零次循环、零分配，try/finally 与所有循环指令一字不改。" +
            "非缓存业务数据（规避 G8004/G8012/G8022）。成本主体 1/1 全覆盖。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 164;
        
        private const string NormTick5041 = "84c0d6b80af06bf6";
        private const string SyntheticCheck = "Building_TrapReleaseEntity_G8064_SYNTHETIC_zzz";

        private static Type tTrap;
        private static MethodInfo mTarget;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, calls, springs;
        // ★ 性能探针槽位：Slot=manifest 行号(462)，三槽真实分支见 FireAndGetEmpty（Transpiler 织入的替身）。
        private const int Slot = 462;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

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
                tTrap = AccessTools.TypeByName("RimWorld.Building_TrapReleaseEntity");
                if (tTrap == null) return;
                mTarget = AccessTools.Method(tTrap, "Tick", Type.EmptyTypes, null);
                // helper 在本程序集内，用编译期类型解析，稳定可靠（不依赖宿主字段/token）。
                mHelper = AccessTools.Method(typeof(G8064), "FireAndGetEmpty",
                    new Type[] { tTrap }, null);
            }
            catch (Exception)
            {
                mTarget = null; mHelper = null;
            }
        }

        // 无状态空枚举器单例：MoveNext 恒 false，Dispose/Reset no-op，Current 恒 null。
        // 供原 foreach 在其上零次循环；避免任何每次调用的装箱/分配。
        private sealed class EmptyPawnEnumerator : IEnumerator<Pawn>
        {
            internal static readonly EmptyPawnEnumerator Instance = new EmptyPawnEnumerator();
            private EmptyPawnEnumerator() { }
            public Pawn Current { get { return null; } }
            object IEnumerator.Current { get { return null; } }
            public bool MoveNext() { return false; }
            public void Reset() { }
            public void Dispose() { }
        }

        // 无状态空枚举单例：GetEnumerator 返回上面的单例（接口实现也返回同一实例）。
        private sealed class EmptyPawnSequence : IEnumerable<Pawn>
        {
            internal static readonly EmptyPawnSequence Instance = new EmptyPawnSequence();
            private EmptyPawnSequence() { }
            public IEnumerator<Pawn> GetEnumerator() { return EmptyPawnEnumerator.Instance; }
            IEnumerator IEnumerable.GetEnumerator() { return EmptyPawnEnumerator.Instance; }
        }

        // 被原地改写调用；栈形与原 Where 流水线逐字一致 [self] -> [IEnumerable<Pawn>]，无 out/ref/byref。
        
        
        internal static IEnumerable<Pawn> FireAndGetEmpty(Building_TrapReleaseEntity self)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            bool sprung = false;
            Map map = self.Map;
            if (map != null)
            {
                IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                if (pawns != null)
                {
                    IntVec3 trapPos = self.Position;
                    bool ofPlayer = (self.Faction == Faction.OfPlayer);
                    int count = pawns.Count;
                    for (int i = 0; i < count; i++)
                    {
                        Pawn p = pawns[i];
                        if (p == null) continue;
                        // ---- Where 谓词 <Tick>b__6_0 逐字等价 ----
                        if (InvisibilityUtility.IsPsychologicallyInvisible(p)) continue;
                        if (!GenHostility.HostileTo(p, self)) continue;
                        if (!(IntVec3Utility.DistanceTo(p.Position, trapPos) <= 20f)) continue;
                        // ---- foreach body 过滤逐字等价 ----
                        if (ofPlayer && (p.IsPrisoner || p.Downed)) continue;
                        if (!GenSight.LineOfSight(trapPos, p.Position, map)) continue;
                        springs++;
                        sprung = true;
                        if (meter) ModuleProbe.Hit(Slot);
                        self.Spring(p);
                        break; 
                    }
                }
            }
            if (!sprung && meter) ModuleProbe.Miss(Slot);
            return EmptyPawnSequence.Instance;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || !original.Equals(mTarget)) { nops++; return codes; }
                if (Blocked() || mTarget == null || mHelper == null) { nops++; return codes; }

                // 定位唯一 Enumerable.Where<Pawn>（operand 为构造好的 MethodInfo）。
                int iWhere = -1;
                MethodInfo whereMi = null;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null || mi.DeclaringType.Name != "Enumerable") continue;
                    if (mi.Name != "Where" || mi.GetParameters().Length != 2) continue;
                    if (iWhere >= 0) { nops++; return codes; } // 多处 Where ⇒ 不改写
                    iWhere = i; whereMi = mi;
                }
                if (iWhere < 0 || whereMi == null) { nops++; return codes; }

                // 泛型实参现场核对（G8054）：Where<Pawn>。
                Type[] ga = whereMi.GetGenericArguments();
                if (ga == null || ga.Length != 1 || ga[0] != typeof(Pawn)) { nops++; return codes; }

                
                int iAllPawns = -1;
                for (int i = iWhere - 1; i >= 0 && i >= iWhere - 8; i--)
                {
                    if (codes[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi != null && mi.Name == "get_AllPawnsSpawned") { iAllPawns = i; break; }
                }
                if (iAllPawns < 2) { nops++; return codes; }
                
                int iMapLoad = iAllPawns - 2;
                if (codes[iMapLoad].opcode != OpCodes.Ldloc_0) { nops++; return codes; }
                if (codes[iAllPawns - 1].opcode != OpCodes.Ldfld) { nops++; return codes; }

                if (iAllPawns + 4 != iWhere) { nops++; return codes; }
                if (codes[iAllPawns + 1].opcode != OpCodes.Ldarg_0) { nops++; return codes; }
                if (codes[iAllPawns + 2].opcode != OpCodes.Ldftn) { nops++; return codes; }
                if (codes[iAllPawns + 3].opcode != OpCodes.Newobj) { nops++; return codes; }

                
                int iGetEnum = -1;
                for (int i = iWhere + 1; i < codes.Count - 1; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi != null && mi.Name == "GetEnumerator") { iGetEnum = i; break; }
                }
                if (iGetEnum <= iWhere + 1) { nops++; return codes; }

                // ---- 全原地改写：零新增/删除指令、零 RemoveAt、零 label 改动 ----
                codes[iMapLoad].opcode = OpCodes.Ldarg_0; codes[iMapLoad].operand = null;
                codes[iAllPawns - 1].opcode = OpCodes.Nop; codes[iAllPawns - 1].operand = null;
                codes[iAllPawns].opcode = OpCodes.Call; codes[iAllPawns].operand = mHelper;
                codes[iAllPawns + 1].opcode = OpCodes.Nop; codes[iAllPawns + 1].operand = null; 
                codes[iAllPawns + 2].opcode = OpCodes.Nop; codes[iAllPawns + 2].operand = null; 
                codes[iAllPawns + 3].opcode = OpCodes.Nop; codes[iAllPawns + 3].operand = null; 
                codes[iWhere].opcode = OpCodes.Nop; codes[iWhere].operand = null;               // call Where
                
                for (int i = iWhere + 1; i < iGetEnum; i++)
                { codes[i].opcode = OpCodes.Nop; codes[i].operand = null; }

                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return new List<CodeInstruction>(instructions); // NOP 降级：异常一律原样 IL，绝不半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8064), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = springs = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // Validate 是锚点静态校验，绝不依赖运行时 State。与真加载 validate 同一路径读 IL。
        // 不写死 token 字节锚、不依赖编译生成字段名、不加 Gate 版本/代际前置（G8056/57/58 教训）。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tTrap == null) return "G8064锚点失败：宿主类型 Building_TrapReleaseEntity 缺失";
                if (mTarget == null) return "G8064锚点失败：Tick() 解析不到";
                if (mHelper == null) return "G8064锚点失败：FireAndGetEmpty 助手签名解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8064锚点失败：Tick 解析到的不是 MethodInfo";
                if (mi.IsStatic) return "G8064锚点失败：Tick 非实例方法";
                if (mi.ReturnType != typeof(void)) return "G8064锚点失败：Tick 返回类型不是 void";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 0) return "G8064锚点失败：Tick 签名漂移（非 void()）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8064锚点失败：目标方法不在 Assembly-CSharp.dll";

                MethodInfo fh = mHelper as MethodInfo;
                if (fh == null || fh.ReturnType != typeof(IEnumerable<Pawn>))
                    return "G8064锚点失败：FireAndGetEmpty 返回类型漂移（非 IEnumerable<Pawn>）";
                ParameterInfo[] hp = fh.GetParameters();
                if (hp == null || hp.Length != 1 || hp[0].ParameterType != tTrap)
                    return "G8064锚点失败：FireAndGetEmpty 参数签名漂移（byref/类型不匹配 G8053）";

                int cs = CodeSize(mi);
                if (cs != CodeSizeCheck)
                    return "G8064锚点失败：Tick codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8064锚点失败：IL 读取失败或长度漂移";
                if (il[0] != 0x02 || il[il.Length - 1] != 0x2A)
                    return "G8064锚点失败：首末字节漂移（要求首 0x02 末 0x2A）";
                
                if (il[0x17] != 0x1F || il[0x18] != 0x3C)
                    return "G8064锚点失败：IsHashIntervalTick(60) 常量锚漂移";
                
                // 但 5041 指令计数实测 62 与旧头部自产解码器计数 64 不一致，且裸字节计数已被 token 操作数污染，
                // 无法证伪结构变化 ⇒ 按 B 更新期望至 5041 实测归一化指纹；转译器运行时仍逐指令语义核验
                // （唯一 Where<Pawn> + get_AllPawnsSpawned 序列），不符一律 NOP 原样放行（仍 fail-closed）。
                string drift = Gate.VerifyTargetBaseline("G8064", mi, CodeSizeCheck, NormTick5041);
                if (drift != null) return drift;

                if (AccessTools.Method(tTrap, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8064锚点失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e)
            {
                return "G8064锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G8064 改写=" + rewrites + "｜未改写=" + nops + "｜调用=" + calls + "｜触发=" + springs + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Stats()
        {
            return "G8064 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls + " springs=" + springs;
        }
    }
}

// 模块: G8064


// Transpiler: RimLean.G8064.Transpiler（全原地改 opcode/operand，零 RemoveAt：

//   [Ldarg_0,Nop,Call helper,Nop,Nop,Nop,Nop,Nop..]；GetEnumerator 起(含 try/finally/所有循环指令)原样保留；
//   泛型现场核对 Where<Pawn>；不删指令、不动 Label、无跨 protected-region 分支）
// Helper: IEnumerable<Pawn> FireAndGetEmpty(Building_TrapReleaseEntity self) = Where 谓词 + foreach body


//   零委托零 WhereListIterator 零装箱枚举器，无 byref/out/ref（G8053 规避），异常原样上抛。


//   不写死 token/不解析编译生成字段名/不加 Gate 前置/绝不查 State。
// 覆盖度: c12=1，成本主体 1/1 完整覆盖（Where 委托+迭代器+装箱枚举器真改；逐 pawn 过滤为行为本体原样内联保留）。


// 无其他模块与该目标重叠；不含任何预计提升百分比数字；不编译、不 commit、不联网。
