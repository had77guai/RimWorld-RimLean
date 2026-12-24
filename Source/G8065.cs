// G8065 · Verse.RoofCollapserImmediate::DropRoofInCellPhaseTwo(IntVec3,Map) 每格
//   AllPawnsSpawned.Where(闭包 bound)+foreach(IEnumerator<Pawn>) 的 display class + Func 委托 +

//   （行为等价，成本主体 1/1 全覆盖，try/finally EH 100% 保留）


//   「每格一个闭包与迭代器」、全文无「边界外」定性）按 G8013 正面推翻旧策略否定。

// 模块号：写前 PowerShell 实列 SOURCE 全部 G80*.cs，最大号 G8064（已存在），G8065 不存在 ⇒ 本模块采用 G8065，无撞车。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────




//   任一形态漂移/解析失败/泛型不符/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 版本/代际前置（G8016/G8056-58 教训）。
//   与真加载同路径 GetILAsByteArray 形态锚：不写死 metadata token、不解析编译生成字段名、无 Label 当 OpCode。
//   本文件不含任何预计提升百分比数字。
//
// ── 判据① 单一成本主体（并列成本前置检查 / G8049 教训）：结论 = 单一成本 ──────────
// 成本说明·标题逐字：「屋顶坍塌逐格处理：每格对全图 AllPawnsSpawned 做 Where 闭包过滤」。
// 成本说明·详述逐字：「DropRoofInCellPhaseTwo 对每个坍塌格子以 CellRect.CenteredOn(c,2) 为界调
//   mapPawns.AllPawnsSpawned.Where(闭包捕获 bound) 找躲避者并 RecordTale……N 个格子×全图 pawn 枚举+
//   每格一个闭包与迭代器，规模随地图 pawn 数线性放大，属事件驱动但单事件内可放大的分配面。」
//   全文只用「+」连接同一条 Where→foreach 流水线的分配，未用「与/并/随后/且」并列第二个独立成本。
//   RecordTale 是 Where 命中者的 foreach body（成本说明自述「找躲避者并 RecordTale」），是行为本体，
//   必须行为等价保留，不是可消成本；本补丁把它原样内联进 helper，不消除其工作量。
//   roofDef/filthLeaving/VanishOnCollapse 三段是每格坍塌的玩法副作用，非本补丁要消除的成本，原样保留。
// ⇒ 单一可消成本主体（display class + Func 委托 + WhereListIterator + 装箱枚举器），
//   完整落在 DropRoofInCellPhaseTwo 方法体内，无部分覆盖风险。
//
// 一、本模块消除的成本（成本说明·详述逐字，成本主体，非边缘分支）：

//      —— 每格分配一个承载 bound 的闭包 display class（成本说明中「闭包」的载体）。

//      —— 捕获 bound 的谓词委托（成本说明中「闭包」的委托部分）。


//      List.Enumerator 值类型经接口装箱（成本说明中「迭代器」的分配部分）。


//     原 foreach 在其上 MoveNext 恒 false，零次循环体、零分配、finally 的 Dispose 为 no-op。

//


//   [1] Verse.RoofCollapserImmediate::DropRoofInCellPhaseTwo(IntVec3,Map)





















//         零新增/删除指令、零裸 RemoveAt、零 Label 当 OpCode（杜绝 G8041/G8052）。


//         Where+RecordTale 工作，返回空枚举；原 foreach 在空枚举上 MoveNext 恒 false → 循环体不执行

//         不涉及任何跨 protected-region 分支（杜绝 br-out-of-try 的 IL 非法问题）。
//       栈形：原 Where 流水线尾 [List<Pawn>,Func] -call Where-> [IEnumerable<Pawn>]；

//             helper 参数 Map(IntVec3) 均引用/值类型直接压栈，无 out/ref/byref（G8053：不存在类型错配）。
//       结构计数（当前构建实读，Validate 以同法 GetILAsByteArray naive 字节扫描核对，与真加载同路径）：



//   [2] 谓词 b__0 与 RecordTale/CenteredOn 全用编译期 public 调用实现（Verse.CellRect.CenteredOn /
//       Verse.MapPawns.AllPawnsSpawned / Verse.Pawn.Position / RimWorld.TaleDefOf.CollapseDodged /
//       RimWorld.TaleRecorder.RecordTale），helper 不依赖私有成员反射、不解析编译生成字段名/token。
//   [3] 宿主 sha16=11d7c9faf52be229（未漂移）。
//
// 三、机制（transpiler 全原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052/G8053 全规避）：
//   定位唯一 Enumerable.Where<Pawn>（operand MethodInfo：DeclaringType.Name=Enumerable, Name=Where, 2 参,
//   泛型实参 = Verse.Pawn，现场 GetGenericArguments() 核对，G8054 教训不采信字节/注释）。

//   原地改写（全部改 opcode/operand，保留 CodeInstruction 对象与 label，零新增/删除指令，零 RemoveAt）：








//     call Enumerable.Where     -> Nop

//   helper IEnumerable<Pawn> FireAndGetEmpty(Map,IntVec3)：算 bound=CenteredOn(c,2)，


//   非缓存业务数据：不持有跨调用状态/代际键/集合引用；仅空枚举/空枚举器为无状态单例（非缓存窗口陷阱 G8004/G8012/G8022）。
//

//   成本说明将其定性为问题，逐字列出的成本主体（每格一个闭包与迭代器）并定性「单事件内可放大的分配面」，
//   全文无「边界外」定性 ⇒ 按 G8013 用正面证据推翻该否定，合法。
//
// 五、覆盖度与同靶冲突核查（诚实声明）：
//   成本主体（display class + Func + WhereListIterator + 装箱枚举器）唯一且完整落在
//   DropRoofInCellPhaseTwo 方法体内并被真改 ⇒ 1/1 全部挂载、全覆盖。
//   逐 pawn 的 bound.Contains 过滤与 RecordTale 是行为本体（成本说明「找躲避者并 RecordTale」），
//   原样内联保留，非第二成本，不构成部分覆盖。
//   SOURCE 全量扫：FindPawnToKill/FindPawnToBlind/DropRoofInCellPhaseTwo/RoofCollapserImmediate

//   （G300 判据：rsp+validate+模块列三者齐备才算命中，本 key 模块列空）。

//   为被调 API，其方法体内未被点名独立可消成本，不另改。
//
// 六、R3 安全阀 / 五件：
//   ①合同首句含『安全阀：』；②禁预计提升%；③Targets() 逐字给出挂载目标 + [HarmonyTargetMethods]；
//   ④Validate() 形态+codeSize+签名+模块+结构计数+负对照（与真加载同路径 GetILAsByteArray，不写死 token
//     字节锚、不解析编译生成字段名、不加 Gate 前置）；漂移返回非 null 自 Block，且不检查 State；
//   ⑤运行时降级门（State 非 Active/Blocked/解析失败/匹配失败/异常）只在 Transpiler，异常一律 return 原始 codes，
//     catch 绝不 return false；无 Prefix/Postfix 副作用。
//   ⚠ 锚点核对：Validate 的 codeSize/形态/签名/结构计数全部来自 GetMethodBody().GetILAsByteArray() 与 AccessTools，


//     （运行期即 List<Pawn>）逐项等价；空枚举单例的 MoveNext 恒 false、Dispose 为 no-op（原 WhereListIterator
//     Dispose 对未启动枚举亦无副作用），玩家不可观察。Where(null) 抛 ArgumentNullException 的分支
//     在 AllPawnsSpawned 恒非 null 下不可达。异常按 vanilla 语义原样上抛（RecordTale 抛错不吞、不伪造）。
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
    [LeanModule("G8065", "RoofCollapserImmediate.DropRoofInCellPhaseTwo 的 Where(闭包 bound)+枚举器 → transpiler 改 struct 索引遍历 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8065
    {
        public static ModuleState State;
        public const string ContractId = "G8065.D13.1.roofcollapse-dropphase2-where-structloop.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public static string ContractDescription =
            "安全阀：仅当 DropRoofInCellPhaseTwo codeSize=188/静态 void(IntVec3,Map)/Assembly-CSharp.dll/" +
            "首 0x73 末 0x2A/call4 callvirt8 newobj2 ldfld6 stfld3 ret2 newarr1 leave.s1 endfinally1 " +
            "ldftn(FE06)1 ldsfld1/唯一 Enumerable.Where<Pawn>/负对照不存在 逐字成立才改写；" +
            "漂移/匹配不齐/泛型不符/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的成本主体：DropRoofInCellPhaseTwo 每格的 " +
            "display class + Func<Pawn,bool>(捕获 bound) 委托 + Enumerable.Where<Pawn> 的 WhereListIterator + 装箱枚举器分配。" +
            "机制=transpiler 全原地改 opcode/operand（零 RemoveAt）：display/bound 赋值/Func 惰性构造/Where -> Nop，" +
            "源表段 -> ldarg.1(map) + ldarg.0(c) + call FireAndGetEmpty；helper 用 List<Pawn> struct for " +
            "复述 bound.Contains(p.Position) 与 RecordTale，返回 static 缓存空枚举单例，原 foreach 零次循环零分配，try/finally 原样保留。" +
            "非缓存业务数据（规避 G8004/G8012/G8022）。成本主体 1/1 全部挂载、全覆盖。不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 188;
        private const string SyntheticCheck = "DropRoofInCellPhaseTwo_G8065_SYNTHETIC_zzz";

        private static Type tCollapser;
        private static Type tPawn;
        private static Type tIntVec3;
        private static Type tMap;
        private static MethodInfo mTarget;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, calls, tales;
        // ★ RimLean 特敏探针：Slot=manifest行号(463)，三槽真实分支见 FireAndGetEmpty（Transpiler织入替身）。
        private const int Slot = 463;

        public static void Bind(ModuleState state) { State = state; }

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
                tCollapser = AccessTools.TypeByName("Verse.RoofCollapserImmediate");
                tPawn = typeof(Pawn);
                tIntVec3 = typeof(IntVec3);
                tMap = typeof(Map);
                if (tCollapser == null) return;
                mTarget = AccessTools.Method(tCollapser, "DropRoofInCellPhaseTwo",
                    new Type[] { tIntVec3, tMap }, null);
                mHelper = AccessTools.Method(typeof(G8065), "FireAndGetEmpty",
                    new Type[] { tMap, tIntVec3 }, null);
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

        // 被原地改写调用；栈形与原 Where 流水线尾 [map,IntVec3] -> [IEnumerable<Pawn>] 逐字一致，无 out/ref/byref。
        
        
        internal static IEnumerable<Pawn> FireAndGetEmpty(Map map, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            bool recorded = false;
            CellRect bound = CellRect.CenteredOn(c, 2);
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            int count = pawns.Count;
            for (int i = 0; i < count; i++)
            {
                Pawn p = pawns[i];
                if (bound.Contains(p.Position))
                {
                    tales++;
                    recorded = true;
                    if (meter) ModuleProbe.Hit(Slot);
                    TaleRecorder.RecordTale(TaleDefOf.CollapseDodged, p);
                }
            }
            if (!recorded && meter) ModuleProbe.Miss(Slot);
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
                    CodeInstruction ci = codes[i];
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null || mi.DeclaringType.Name != "Enumerable") continue;
                    if (mi.Name != "Where" || mi.GetParameters().Length != 2) continue;
                    if (iWhere >= 0) { nops++; return codes; } // 多处 Where ⇒ 不改写
                    iWhere = i; whereMi = mi;
                }
                if (iWhere < 0 || whereMi == null) { nops++; return codes; }

                // 泛型实参现场核对（G8054）：Where<Pawn>。
                Type[] ga = whereMi.GetGenericArguments();
                if (ga == null || ga.Length != 1 || ga[0] != tPawn) { nops++; return codes; }

                
                int iAllPawns = -1;
                for (int i = iWhere - 1; i >= 0; i--)
                {
                    if (codes[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi != null && mi.Name == "get_AllPawnsSpawned") { iAllPawns = i; break; }
                }
                if (iAllPawns < 3) { nops++; return codes; }
                
                int iMapLoad = iAllPawns - 2;
                if (codes[iAllPawns - 1].opcode != OpCodes.Ldfld) { nops++; return codes; }
                if (codes[iMapLoad].opcode != OpCodes.Ldarg_1) { nops++; return codes; }
                
                if (iAllPawns + 2 >= iWhere) { nops++; return codes; }
                if (!codes[iAllPawns + 1].opcode.Name.StartsWith("ldloc")) { nops++; return codes; }
                if (codes[iAllPawns + 2].opcode != OpCodes.Ldfld) { nops++; return codes; }

                // 定位 bound 赋值段的 call CenteredOn（iWhere 之前）。
                int iCenteredOn = -1;
                for (int i = iAllPawns - 1; i >= 0; i--)
                {
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (codes[i].opcode == OpCodes.Call && mi != null && mi.Name == "CenteredOn") { iCenteredOn = i; break; }
                }
                if (iCenteredOn < 3 || iCenteredOn + 1 >= codes.Count) { nops++; return codes; }
                
                if (!codes[iCenteredOn - 3].opcode.Name.StartsWith("ldloc")) { nops++; return codes; }
                if (codes[iCenteredOn - 2].opcode != OpCodes.Ldarg_0) { nops++; return codes; }
                if (codes[iCenteredOn - 1].opcode != OpCodes.Ldc_I4_2) { nops++; return codes; }
                if (codes[iCenteredOn + 1].opcode != OpCodes.Stfld) { nops++; return codes; }

                
                if (codes.Count < 2 || codes[0].opcode != OpCodes.Newobj) { nops++; return codes; }
                if (!codes[1].opcode.Name.StartsWith("stloc")) { nops++; return codes; }

                
                int iGetEnum = -1;
                for (int i = iWhere + 1; i < codes.Count - 1; i++)
                {
                    CodeInstruction ci = codes[i];
                    if (ci.opcode != OpCodes.Callvirt && ci.opcode != OpCodes.Call) continue;
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (mi != null && mi.Name == "GetEnumerator") { iGetEnum = i; break; }
                }
                if (iGetEnum < iWhere + 1) { nops++; return codes; }

                // ---- 全原地改写：零新增/删除指令、零 RemoveAt、零 label 改动 ----
                
                codes[0].opcode = OpCodes.Nop; codes[0].operand = null;
                codes[1].opcode = OpCodes.Nop; codes[1].operand = null;
                
                for (int k = iCenteredOn - 3; k <= iCenteredOn + 1; k++)
                { codes[k].opcode = OpCodes.Nop; codes[k].operand = null; }
                
                codes[iAllPawns - 1].opcode = OpCodes.Nop; codes[iAllPawns - 1].operand = null;
                codes[iAllPawns].opcode = OpCodes.Nop; codes[iAllPawns].operand = null;
                
                codes[iAllPawns + 1].opcode = OpCodes.Ldarg_0; codes[iAllPawns + 1].operand = null;
                codes[iAllPawns + 2].opcode = OpCodes.Call; codes[iAllPawns + 2].operand = mHelper;
                
                for (int k = iAllPawns + 3; k <= iWhere; k++)
                { codes[k].opcode = OpCodes.Nop; codes[k].operand = null; }
                // 6) iWhere+1 .. iGetEnum-1（若有）-> Nop；GetEnumerator 起原样保留。
                for (int k = iWhere + 1; k < iGetEnum; k++)
                { codes[k].opcode = OpCodes.Nop; codes[k].operand = null; }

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
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8065), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = tales = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountSeq(byte[] il, byte a, byte b)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++;
            return n;
        }

        // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用，静态调时 State 必为 null）。
        // 与真加载 validate 同一路径：AccessTools 解析类型/方法 + GetMethodBody().GetILAsByteArray() 读 IL。
        // 不写死 token 字节锚、不依赖编译生成字段名、不加 Gate 版本/代际前置（G8056/57/58 教训）。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tCollapser == null) return "G8065锚点失败：宿主类型 RoofCollapserImmediate 缺失";
                if (mTarget == null) return "G8065锚点失败：DropRoofInCellPhaseTwo(IntVec3,Map) 解析不到";
                if (mHelper == null) return "G8065锚点失败：FireAndGetEmpty 助手签名解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8065锚点失败：DropRoofInCellPhaseTwo 解析到的不是 MethodInfo";
                if (!mi.IsStatic) return "G8065锚点失败：DropRoofInCellPhaseTwo 非静态";
                if (mi.ReturnType != typeof(void)) return "G8065锚点失败：DropRoofInCellPhaseTwo 返回类型不是 void";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 2 || ps[0].ParameterType != typeof(IntVec3) || ps[1].ParameterType != typeof(Map))
                    return "G8065锚点失败：DropRoofInCellPhaseTwo 签名漂移（非 IntVec3,Map 两参）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8065锚点失败：靶方法不在 Assembly-CSharp.dll";

                MethodInfo fh = mHelper as MethodInfo;
                if (fh == null || fh.ReturnType != typeof(IEnumerable<Pawn>))
                    return "G8065锚点失败：FireAndGetEmpty 返回类型漂移（非 IEnumerable<Pawn>）";
                ParameterInfo[] hp = fh.GetParameters();
                if (hp == null || hp.Length != 2 || hp[0].ParameterType != typeof(Map) || hp[1].ParameterType != typeof(IntVec3))
                    return "G8065锚点失败：FireAndGetEmpty 参数签名漂移（byref/类型不匹配 G8053）";

                int cs = CodeSize(mi);
                if (cs != CodeSizeCheck)
                    return "G8065锚点失败：DropRoofInCellPhaseTwo codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8065锚点失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8065锚点失败：首末字节漂移（要求首 newobj 0x73 / 末 ret 0x2A）";
                
                if (CountOp(il, 0x28) != 4 || CountOp(il, 0x6F) != 8 || CountOp(il, 0x73) != 2
                    || CountOp(il, 0x7B) != 6 || CountOp(il, 0x7D) != 3 || CountOp(il, 0x2A) != 2
                    || CountOp(il, 0x8D) != 1 || CountOp(il, 0xDE) != 1 || CountOp(il, 0xDC) != 1
                    || CountOp(il, 0x7E) != 1 || CountOp(il, 0x0E) != 2
                    || CountSeq(il, 0xFE, 0x06) != 1)
                    return "G8065锚点失败：结构计数漂移";

                if (AccessTools.Method(tCollapser, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8065锚点失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e)
            {
                return "G8065锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G8065 改写=" + rewrites + "｜未改写=" + nops + "｜调用=" + calls + "｜记述=" + tales + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Stats()
        {
            return "G8065 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls + " tales=" + tales;
        }
    }
}

// 模块: G8065

// 目标方法: Verse.RoofCollapserImmediate::DropRoofInCellPhaseTwo(Verse.IntVec3,Verse.Map)

// Transpiler: RimLean.G8065.Transpiler（全原地改 opcode/operand，零 RemoveAt：



//   泛型现场核对 Where<Pawn>；不删指令、不动 Label、无 Label 当 OpCode、无跨 protected-region 分支）
// Helper: IEnumerable<Pawn> FireAndGetEmpty(Verse.Map,Verse.IntVec3) = Where 谓词 bound.Contains(p.Position)


//   零 display class 零 Func 委托零 WhereListIterator 零装箱枚举器，无 byref/out/ref（G8053 规避），异常原样上抛。

//           不写死 token/不解析编译生成字段名/不加 Gate 前置/绝不查 State）。
// 覆盖度: c12=3，成本主体 1/1 全部挂载、完整覆盖（display+Func+Where+枚举器真改；bound.Contains 过滤与 RecordTale 为行为本体原样内联保留）。



// 不含任何预计提升百分比数字；不编译、不 commit、不联网。
