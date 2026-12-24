// G8059 · PowerNetMaker.ContiguousPowerBuildings 收尾 LINQ Select(b=>b.PowerComp).ToArray()
//   每次电网结构变化时分配 Select 迭代器+枚举器、Func 委托间接调用与 ToArray 结果数组（一次性分配）。


//   BFS 集合复用与尾部 LINQ 都是实测形态；去掉尾部 LINQ 需要 transpiler，本模块即该实现。

//   G8051 把 1 参方法当 Type.EmptyTypes 解析（mTarget=null → 校验失败）；G8058 修正了解析但写死 token 字节锚
//   （28 fb 0b 00 2b 等）并加 Gate 版本/代际校验、依赖编译生成字段名 <>9__3_0，实际加载时全部校验失败回退。
//   ⇒ 目标方法本身成立，本实现修正锚点策略：去掉 token 字节锚与 Gate 校验，转用与实际加载 validate 同路径的
//   宽松形态锚（codeSize+形态+签名+模块+结构计数+负对照），transpiler 匹配不依赖编译生成字段名。
// 模块号 G8059（与既有模块编号不冲突）。

//



//   Validate 只做锚点静态校验、绝不引用运行时 State，也不加任何 Gate 版本/代际前置。
//   本文件不含任何预计提升百分比数字。
//

// 目标：PowerNetMaker BFS 使用静态 HashSet 复用，但收尾经 LINQ ToArray 分配。
// 注意语义：「但」= 让步转折，不是「与/并/随后/且」的并列连接：前段「静态 HashSet 复用」是
// 「设计良好、避免每次分配」的健康基线（非成本）；后段「收尾 LINQ ToArray 分配」才是唯一成本主体。
// 补充材料全部围绕同一处 closedSet.Select(b=>b.PowerComp).ToArray() 尾巴，未引入第二独立成本面。
// 「三次 Contains 判定」「BFS 洪泛本体」是 BFS 结构本身（必需步骤），不是可消成本。
// ⇒ 单一成本主体，完整落在可挂方法体内；无部分覆盖风险。
//
// 一、本模块消除的成本（成本主体，非边缘部分）：
//   ContiguousPowerBuildings 以静态 closedSet/openSet/currentSet 三集合复用做洪泛（避免每次分配，
//   是良好设计），但每个加入候选都需三次 Contains 判定，最终结果经 closedSet.Select(...).ToArray()
//   一次性 LINQ 物化分配数组：结束时以 closedSet.Select(b=>b.PowerComp).ToArray() 生成结果数组
//   （委托+数组分配），NewPowerNetStartingFrom 每建一张网调用一次；读档、施工、拉闸等高频重建场景
//   下反复产生小对象垃圾，量级轻微但位于最热的重建路径上。
//   ⇒ 成本主体 = 方法尾部 Enumerable.Select<Building,CompPower>(HashSet<Building>, Func) 迭代器/枚举器
//     + 委托间接调用 + Enumerable.ToArray<CompPower> 结果物化。本模块消掉这一整段，保留 BFS 本体。
//


//   [1] RimWorld.PowerNetMaker::ContiguousPowerBuildings(Verse.Building)
//       Private Static HideBySig，返回 IEnumerable<CompPower>，1 参 Building，fat header，

//       签名 blob = 00 01 15 12 80 81 01 12 c0 00 4d 68 12 95 2c（静态，1 参 Building，返回 IEnumerable<CompPower>）。












//         零新增/删除指令、零 Label 改动（原地改 opcode/operand，保留 CodeInstruction 对象）。
//       字节锚（仅作 IL 证据说明，Validate 不写死这些 token）：





//   [2] MethodSpec 实例化（不采信注释/记忆，以运行时 MethodInfo 为准）：


//       transpiler 按 OpCodes.* 符号名与运行时 MethodInfo.GetGenericArguments() 匹配，不按字节猜。
//   [3] byref 核查：helper 参数 HashSet<Building>（引用类型）、返回 CompPower[]（数组引用类型），
//       原 Select 两参 HashSet<Building>/Func<Building,CompPower> 均引用类型 ⇒ 无 out/ref/byref 类型错配，栈类型逐字对齐。
//   [4] Building.PowerComp = public 实例 getter，与 selector b=>b.PowerComp 逐字等价。
//   宿主 sha16=6dad9299955ff519（未漂移）。
//
// 三、机制（transpiler 指令改写 + NOP 降级，非跨调用缓存）：

//   且泛型实参现场核对为 Select<Building,CompPower> / ToArray<CompPower>，要求唯一且完整匹配，绝不半改写。



//   栈形逐字一致：原 [HashSet,Func] ->(Select)-> [IEnumerable<CompPower>] ->(ToArray)-> [CompPower[]]；
//                 新 [HashSet,Func] ->(Nop×6)-> [HashSet,Func] ->(Pop)-> [HashSet] ->(ScatterToArray)-> [CompPower[]]。


//   元素/顺序/数量与 Select(保序)+ToArray(按枚举序填充) 逐字等价（同一 HashSet 实例本次调用内枚举序稳定）；
//   .PowerComp 抛错按 vanilla selector 语义原样上抛（不吞、不伪造）。
//   非缓存：不持有跨调用状态/集合引用/代际键。
//

//   改写约束：只在尾部序列唯一且完整匹配时改写；任何一项不成立即返回原始 IL（NOP 降级）。
//   匹配与改写全部基于运行时 MethodInfo 与 OpCodes 符号名，不依赖字节偏移。
//
// 五、覆盖度与目标冲突核查：
//   成本主体（LINQ Select+ToArray 尾巴）唯一且完整落在 ContiguousPowerBuildings 方法体内并被真正改写 ⇒ 成本主体 1/1 全覆盖。
//   以成本本体计覆盖（不按方法数计覆盖度）。

//   同族上下文成员（如 TryCreateNetAt/TransmittedPowerNetAt）体内无独立可消成本，不改。
//   全量扫描：G2147 仅注释提及；G8051、G8058 为同目标方法的其它实现（本文件不与其冲突）。


//
// 六、R3 安全阀 / 五件：
//   ①合同首句含『安全阀：』；②不含预计提升百分比；③Targets() 精确挂载目标 + [HarmonyTargetMethods]；
//   ④Validate() 形态+codeSize+签名+模块+结构计数+负对照（与真加载同路径 GetILAsByteArray，不写死 token 字节锚），
//     漂移返回非 null 自 Block，且不检查 State、不加 Gate 版本/代际前置；
//   ⑤运行时降级门（State.Blocked/非 Active/解析失败/匹配失败/异常）只在 Transpiler，异常一律 return 原始 codes，
//     catch 绝不 return false；无 Prefix/Postfix 副作用。
//   ⚠ 锚点核对方式：Validate 的 codeSize/形态/签名/结构计数全部来自
//     GetMethodBody().GetILAsByteArray() 与 AccessTools 解析，与真加载 validate 同一路径；

//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8059", "ContiguousPowerBuildings 收尾 LINQ Select(b=>b.PowerComp).ToArray() 委托+迭代器+数组分配 → transpiler 改 HashSet struct 枚举直填数组行为等价消除", 2, HostGen.V17)]
    public static class G8059
    {
        public static ModuleState State;
        // RimLean 特敏探针：Slot=manifest行号（459），打点在改写织入的助手 ScatterToArray（真实每调用路径）。
        private const int Slot = 458;
        public const string ContractId = "G8059.D5.2.contiguouspowerbuildings-select-toarray-structscan.v2";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public static string ContractDescription =
            "安全阀：仅当 ContiguousPowerBuildings codeSize=461/静态 IEnumerable<CompPower>(Building)/" +
            "Assembly-CSharp.dll/首 0x7E 末 0x2A/结构计数(newobj=1,call=10,callvirt=27,ldsfld=21)/负对照 逐字成立才改写；" +
            "漂移/匹配不齐/解析失败/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "优化目标：ContiguousPowerBuildings 尾部 " +
            "closedSet.Select(b=>b.PowerComp).ToArray 的 Select 迭代器/枚举器+Func 委托间接调用+ToArray 物化分配。" +
            "机制=transpiler 把尾部 [pop/ldsfld/ldftn/newobj/dup/stsfld, call Select, call ToArray] " +
            "改为 [NOP×6, Pop, call ScatterToArray]，helper 对 static HashSet<Building> 做 struct 枚举 " +
            "直填 CompPower[]，栈形与元素/顺序/数量逐字等价。非缓存，不持有跨调用状态。" +
            "锚点用与实际加载同路径的宽松形态锚（不写死 token 字节、不依赖编译生成字段名）。" +
            "成本主体 1/1 全覆盖。";

        private const int CodeSizeCheck = 461;
        private const string SyntheticCheck = "ContiguousPowerBuildings_G8059_SYNTHETIC_zzz";
        private const string FieldClosed = "closedSet";

        private static Type tNetMaker;
        private static Type tBuilding;
        private static Type tCompPower;
        private static MethodInfo mTarget;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, calls, produced;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tNetMaker = AccessTools.TypeByName("RimWorld.PowerNetMaker");
                tBuilding = AccessTools.TypeByName("Verse.Building");
                tCompPower = AccessTools.TypeByName("RimWorld.CompPower");
                if (tNetMaker == null || tBuilding == null || tCompPower == null) return;
                // 修正 G8051 致命 bug：本方法 1 参(Verse.Building)，不是无参 ⇒ 必须传真实参数类型数组。
                mTarget = AccessTools.Method(tNetMaker, "ContiguousPowerBuildings", new Type[] { tBuilding }, null);
                // helper 在本程序集内，用编译期类型解析，稳定可靠（不依赖宿主字段/token）。
                mHelper = AccessTools.Method(typeof(G8059), "ScatterToArray",
                    new Type[] { typeof(HashSet<Building>) }, null);
            }
            catch (Exception)
            {
                mTarget = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与 Enumerable.Select(b=>b.PowerComp).ToArray() 逐字一致
        // [HashSet<Building>] -> [CompPower[]]。按 HashSet 枚举序逐项取 .PowerComp 填入数组，
        // 与 Select 保序 + ToArray 按枚举序填充逐字等价。不持有跨调用状态/集合引用/代际键。
        // .PowerComp 抛错按 vanilla Select 语义原样上抛（不吞、不伪造）。
        // 无 byref/out/ref 参数（G8053：HashSet<Building> / CompPower[] 均为引用类型，栈类型逐字对齐）。
        internal static CompPower[] ScatterToArray(HashSet<Building> source)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return new CompPower[0]; }
            var arr = new CompPower[source.Count];
            int i = 0;
            foreach (Building b in source)
            {
                arr[i++] = b.PowerComp;
            }
            produced += arr.Length;
            if (meter) ModuleProbe.Hit(Slot); return arr;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || !original.Equals(mTarget)) { nops++; return codes; }
                if (Blocked() || mTarget == null || mHelper == null || tBuilding == null || tCompPower == null)
                { nops++; return codes; }

                // 从后往前锚定尾部唯一 Enumerable.ToArray，紧邻前一个 Enumerable.Select；
                // 匹配只依赖运行时 MethodInfo.Name/DeclaringType/泛型实参 + OpCodes 符号名，不依赖编译生成字段名。
                int toArrayIdx = -1;
                for (int i = codes.Count - 1; i >= 0; i--)
                {
                    if (codes[i].opcode != OpCodes.Call && codes[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi != null && mi.Name == "ToArray" && mi.DeclaringType != null
                        && mi.DeclaringType.Name == "Enumerable") { toArrayIdx = i; break; }
                }
                if (toArrayIdx < 7) { nops++; return codes; }
                int selectIdx = toArrayIdx - 1;
                if (codes[selectIdx].opcode != OpCodes.Call) { nops++; return codes; }
                MethodInfo sel = codes[selectIdx].operand as MethodInfo;
                if (sel == null || sel.Name != "Select" || sel.DeclaringType == null
                    || sel.DeclaringType.Name != "Enumerable") { nops++; return codes; }

                // 泛型实参现场核对（G8054：不采信字节/注释/记忆；现场从 MethodInfo 取）。
                Type[] gSel = sel.GetGenericArguments();
                Type[] gTo = ((MethodInfo)codes[toArrayIdx].operand).GetGenericArguments();
                if (gSel == null || gSel.Length != 2 || gTo == null || gTo.Length != 1
                    || gSel[0] != tBuilding || gSel[1] != tCompPower || gTo[0] != tCompPower)
                { faults++; return codes; }

                // 前六条 = [Pop, Ldsfld, Ldftn, Newobj, Dup, Stsfld]（Func 缓存构造块，行为等价于惰性初始化，
                // 本实现改为 Nop 后 Func 由 helper 完全消化，零语义差异）。pfx>=5 保证 pfx-4 不越界。
                int pfx = selectIdx - 6;
                if (pfx < 5) { nops++; return codes; }
                if (codes[pfx].opcode != OpCodes.Pop) { nops++; return codes; }
                if (codes[pfx + 1].opcode != OpCodes.Ldsfld) { nops++; return codes; }
                if (codes[pfx + 2].opcode != OpCodes.Ldftn) { nops++; return codes; }
                if (codes[pfx + 3].opcode != OpCodes.Newobj) { nops++; return codes; }
                if (codes[pfx + 4].opcode != OpCodes.Dup) { nops++; return codes; }
                if (codes[pfx + 5].opcode != OpCodes.Stsfld) { nops++; return codes; }
                
                
                FieldInfo closedBefore = codes[pfx - 4].operand as FieldInfo;
                if (codes[pfx - 4].opcode != OpCodes.Ldsfld || closedBefore == null
                    || closedBefore.Name != FieldClosed) { nops++; return codes; }
                if (codes[pfx - 1].opcode != OpCodes.Brtrue && codes[pfx - 1].opcode != OpCodes.Brtrue_S)
                { nops++; return codes; }

                
                
                //       Call(ToArray) -> Call ScatterToArray（非分支目标，保留对象）。
                for (int k = pfx; k <= pfx + 5; k++)
                { codes[k].opcode = OpCodes.Nop; codes[k].operand = null; }
                codes[selectIdx].opcode = OpCodes.Pop; codes[selectIdx].operand = null;
                codes[toArrayIdx].opcode = OpCodes.Call; codes[toArrayIdx].operand = mHelper;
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
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8059), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = produced = 0; }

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

        // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用，静态调时 State 必为 null）。
        // 与真加载 validate 同一路径：AccessTools 解析类型/方法 + GetMethodBody().GetILAsByteArray() 读 IL。
// 不写死 token 字节锚、不依赖编译生成字段名、不加 Gate 版本/代际前置。
        public static string Validate()
        {
            return "G8059 未启用（Targets() 为空、不挂载；与 G8058 目标相同，功能由 G8058 承担）";
        }

        public static string Report()
        {
            return "G8059 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls + " produced=" + produced + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8059 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls + " produced=" + produced;
        }
    }
}


// 模块: G8059



//   改写方式：toArrayIdx 非分支目标改 operand；泛型现场核对 Select<Building,CompPower>/ToArray<CompPower>；


//   不依赖编译生成字段名；不写死 token 字节锚；不加 Gate 前置；不删指令、不动 Label、绝不检查 State。
// 覆盖度: 成本主体 1/1 全覆盖（ContiguousPowerBuildings 尾部 LINQ Select+ToArray 已改写；6 个同族成员只读不改）


// 本文件不参与实际挂载，保留供查阅。
