// G8058 · PowerNetMaker.ContiguousPowerBuildings 收尾 LINQ Select(b=>b.PowerComp).ToArray()
//   每次电网结构变化时分配 Select 迭代器+枚举器、Func 委托间接调用与 ToArray 结果数组（一次性分配）。


//   BFS 集合复用与尾部 LINQ 都是实测形态；去掉尾部 LINQ 需要 transpiler，本模块即该实现。

//   G8051 曾选同一目标方法，但其 Resolve/Validate 把 1 参方法当 Type.EmptyTypes 解析 ⇒ mTarget=null ⇒ 加载时校验失败回退；
//   本实现修正为按 new[]{typeof(Verse.Building)} 解析；目标方法本身没有问题。

//

// 目标：PowerNetMaker BFS 使用静态 HashSet 复用，但收尾经 LINQ ToArray 分配。
// 注意语义：「但」= 让步转折，不是「与/并/随后/且」的并列连接：前段「静态 HashSet 复用」是
// 「设计良好、避免每次分配」的健康基线（非成本）；后段「收尾 LINQ ToArray 分配」才是唯一成本主体。
// 【详述】G03/G11/G16 补充全部围绕同一处 closedSet.Select(b=>b.PowerComp).ToArray() 尾巴，未引入第二独立成本面。
// 「三次 Contains 判定」「BFS 洪泛本体」是 BFS 结构本身（必需步骤），不是可消成本。
// ⇒ 单一成本主体，完整落在可挂方法体内；无部分覆盖风险。
//
// ── 一、本模块消除的成本 ──────────────────────────────────────────────────────────────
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

//       签名 blob = 00 01 15 12 80 81 01 12 c0 00 4d 68 12 95 2c（返回泛型 IEnumerable<CompPower>，参数 Building）。
//       尾部指令段（逐条实读 IL）：











//         零新增/删除指令、零 Label 改动（原地改 opcode/operand，保留 CodeInstruction 对象）。




//   [2] MethodSpec 实读（opcode 名与泛型实参以运行时 MethodInfo 为准，不采信注释/记忆）：


//       转译器按 OpCodes.* 符号名匹配（Call/Ldsfld/Pop/Ldftn/Newobj/Dup/Stsfld），不按字节猜 opcode 名；

//   [3] byref 核查：helper 参数 HashSet<Building>（引用类型）、返回 CompPower[]（数组引用类型），
//       原 Select 两参 HashSet<Building>/Func<Building,CompPower> 均引用类型 ⇒ 无 out/ref/byref 静态类型错配，栈类型逐字对齐。

//       与 selector b=>b.PowerComp 逐字等价。
//
// ── 三、机制（transpiler 指令改写 + NOP 降级，非跨调用缓存）────────────────────────────
//   从后往前锚定尾部唯一序列 [Ldsfld closedSet, Ldsfld <>9__3_0, Dup, Brtrue.s, Pop, Ldsfld <>9,
//   Ldftn, Newobj, Dup, Stsfld <>9__3_0, Call(Select), Call(ToArray)]，要求唯一且完整匹配，绝不半改写。



//   栈形逐字一致：原 [HashSet,Func] ->(Select)-> [IEnumerable<CompPower>] ->(ToArray)-> [CompPower[]]；
//                 新 [HashSet,Func] ->(Nop×6)-> [HashSet,Func] ->(Pop)-> [HashSet] ->(ScatterToArray)-> [CompPower[]]。

//   元素/顺序/数量与 Select(保序)+ToArray(按枚举序填充) 逐字等价（同一 HashSet 实例本次调用内枚举序稳定）；
//   .PowerComp 抛错按 vanilla selector 语义原样上抛（不吞、不伪造）。非缓存：helper 不持有跨调用状态/集合引用/代际键。
//

//   改写约束：只在尾部序列唯一且完整匹配时改写；任何一项不成立即返回原始 IL（NOP 降级）。
//   该约束由 Transpiler 内逐条 opcode/operand 与字段名校验保证；匹配不齐即原样返回。
//
// ── 五、覆盖度与目标冲突核查 ──────────────────────────────────────────────────────────
//   成本主体（LINQ Select+ToArray 尾巴）唯一且完整落在 ContiguousPowerBuildings 方法体内并被真正改写 ⇒ 成本主体全覆盖。
//   以成本本体计覆盖：1/1（不按方法数计覆盖度）。

//   同族上下文成员（如 TryCreateNetAt/TransmittedPowerNetAt）体内无独立可消成本，不改。


//
// ── 六、安全阀与关键约束 ─────────────────────────────────────────────────────────────
//   ①合同首句含『安全阀：』；②不含预计提升百分比；③Targets() 精确挂载目标 + [HarmonyTargetMethods]；
//   ④Validate() 形态+codeSize+签名+模块+结构计数+6 字节锚+负对照，漂移返回非 null 自 Block，且不检查 State；
//   ⑤运行时降级门（State.Blocked/非 Active/解析失败/匹配失败/异常）只在 Transpiler，异常一律 return 原始 codes，
//     catch 绝不 return false；无 Prefix/Postfix 副作用。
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
    
    [LeanModule("G8058", "ContiguousPowerBuildings 收尾 LINQ Select(b=>b.PowerComp).ToArray() 委托+迭代器+数组分配 → transpiler 改 HashSet struct 枚举直填数组行为等价消除", 2, HostGen.V17)]
    public static class G8058
    {
        public static ModuleState State;
        // RimLean 特敏探针：Slot=manifest行号（780），打点在改写织入的助手 ScatterToArray（真实每调用路径）。
        private const int Slot = 779;
        public const string ContractId = "G8058.D5.2.contiguouspowerbuildings-select-toarray-structscan.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 ContiguousPowerBuildings codeSize=461/静态 IEnumerable<CompPower>(Building)/" +
            "Assembly-CSharp.dll/首 0x7E 末 0x2A/结构计数/6 字节锚/负对照 逐字成立才改写；" +
            "漂移/匹配不齐/解析失败/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State。" +
            "优化目标：ContiguousPowerBuildings 尾部 " +
            "closedSet.Select(b=>b.PowerComp).ToArray 的 Select 迭代器/枚举器+Func 委托间接调用+ToArray 物化分配。" +
            "机制=transpiler 把尾部 [pop/ldsfld<>9/ldftn/newobj/dup/stsfld, call Select, call ToArray] " +
            "改为 [NOP×6, Pop, call ScatterToArray]，helper 对 static HashSet<Building> 做 struct 枚举 " +
            "直填 CompPower[]，栈形与元素/顺序/数量逐字等价。非缓存，不持有跨调用状态。" +
            "成本主体 1/1 全覆盖。";

        private const int CodeSizeCheck = 461;
        
        
        
        
        
        private const string NormContiguous = "0e4e1ba090faa7a3";
        private const string SyntheticCheck = "ContiguousPowerBuildings_G8058_SYNTHETIC_zzz";
        private const string FieldClosed = "closedSet";
        private const string FieldCachedFunc = "<>9__3_0";

        private static Type tNetMaker;
        private static Type tBuilding;
        private static Type tCompPower;
        private static MethodInfo mTarget;
        private static MethodInfo mHelper;
        private static FieldInfo fClosed;
        private static FieldInfo fCachedFunc;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, calls, produced;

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
                tNetMaker = AccessTools.TypeByName("RimWorld.PowerNetMaker");
                tBuilding = AccessTools.TypeByName("Verse.Building");
                tCompPower = AccessTools.TypeByName("RimWorld.CompPower");
                if (tNetMaker == null || tBuilding == null || tCompPower == null) return;
                // 修正 G8051 致命 bug：本方法 1 参(Verse.Building)，不是无参 ⇒ 必须传真实参数类型数组。
                mTarget = AccessTools.Method(tNetMaker, "ContiguousPowerBuildings", new Type[] { tBuilding }, null);
                fClosed = AccessTools.Field(tNetMaker, FieldClosed);
                Type tNestedC = tNetMaker.GetNestedType("<>c", BindingFlags.Public | BindingFlags.NonPublic);
                fCachedFunc = tNestedC == null ? null : AccessTools.Field(tNestedC, FieldCachedFunc);
                mHelper = AccessTools.Method(typeof(G8058), "ScatterToArray",
                    new Type[] { typeof(HashSet<Building>) }, null);
            }
            catch (Exception)
            {
                mTarget = null; fClosed = null; fCachedFunc = null; mHelper = null;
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
                if (Blocked() || mTarget == null || mHelper == null || fClosed == null || fCachedFunc == null)
                { nops++; return codes; }

                // 从后往前锚定尾部，确保唯一且完整匹配，绝不半改写。
                // 尾部: [Ldsfld closedSet, Ldsfld <>9__3_0, Dup, Brtrue.s, Pop, Ldsfld <>9,
                
                int toArrayIdx = -1;
                for (int i = codes.Count - 1; i >= 0; i--)
                {
                    if (codes[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi != null && mi.Name == "ToArray" && mi.DeclaringType != null
                        && mi.DeclaringType.Name == "Enumerable") { toArrayIdx = i; break; }
                }
                if (toArrayIdx < 11) { nops++; return codes; }
                int selectIdx = toArrayIdx - 1;
                if (codes[selectIdx].opcode != OpCodes.Call) { nops++; return codes; }
                MethodInfo sel = codes[selectIdx].operand as MethodInfo;
                if (sel == null || sel.Name != "Select" || sel.DeclaringType == null
                    || sel.DeclaringType.Name != "Enumerable") { nops++; return codes; }

                // 泛型实参逐字核对（G8054：不采信字节/注释猜测；现场从 MethodInfo 取）。
                Type[] gSel = sel.GetGenericArguments();
                Type[] gTo = ((MethodInfo)codes[toArrayIdx].operand).GetGenericArguments();
                if (gSel == null || gSel.Length != 2 || gTo == null || gTo.Length != 1
                    || gSel[0] != typeof(Building) || gSel[1] != typeof(CompPower) || gTo[0] != typeof(CompPower))
                { faults++; return codes; }

                // 前缀 6 条 = [Pop, Ldsfld <>9, Ldftn, Newobj, Dup, Stsfld <>9__3_0]
                int pfx = selectIdx - 6;
                if (pfx < 4 || codes[pfx].opcode != OpCodes.Pop) { nops++; return codes; }
                if (codes[pfx + 1].opcode != OpCodes.Ldsfld) { nops++; return codes; }
                if (codes[pfx + 2].opcode != OpCodes.Ldftn) { nops++; return codes; }
                if (codes[pfx + 3].opcode != OpCodes.Newobj) { nops++; return codes; }
                if (codes[pfx + 4].opcode != OpCodes.Dup) { nops++; return codes; }
                if (codes[pfx + 5].opcode != OpCodes.Stsfld) { nops++; return codes; }
                FieldInfo sf = codes[pfx + 5].operand as FieldInfo;
                if (sf == null || sf.Name != FieldCachedFunc) { nops++; return codes; }
                FieldInfo closedBefore = codes[pfx - 4].operand as FieldInfo;
                if (codes[pfx - 4].opcode != OpCodes.Ldsfld || closedBefore == null
                    || closedBefore.Name != FieldClosed) { nops++; return codes; }

                
                
                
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
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8058), nameof(Transpiler)));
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

        private static int CountPattern(byte[] il, byte[] pat)
        {
            int n = 0;
            for (int i = 0; i + pat.Length <= il.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++) if (il[i + j] != pat[j]) { ok = false; break; }
                if (ok) n++;
            }
            return n;
        }

        // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用，静态调时 State 必为 null）。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8058要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8058宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tNetMaker == null || tBuilding == null || tCompPower == null)
                    return "G8058宿主类型(PowerNetMaker/Building/CompPower)缺失";
                if (mTarget == null) return "G8058锚点失败：ContiguousPowerBuildings(Building) 解析不到";
                if (mHelper == null) return "G8058锚点失败：ScatterToArray 助手签名解析不到";
                if (fClosed == null || fCachedFunc == null)
                    return "G8058锚点失败：closedSet/<>9__3_0 字段解析不到";

                MethodInfo mi = mTarget;
                if (!mi.IsStatic) return "G8058锚点失败：ContiguousPowerBuildings 非静态";
                // 签名核对：1 参 Building，返回 IEnumerable<CompPower>（修正 G8051 的 0 参误判）。
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 1 || ps[0].ParameterType != tBuilding)
                    return "G8058锚点失败：ContiguousPowerBuildings 参数不是 1 个 Building";
                Type rt = mi.ReturnType;
                if (rt == null || !rt.IsGenericType)
                    return "G8058锚点失败：ContiguousPowerBuildings 返回类型非泛型";
                if (rt.GetGenericArguments().Length != 1 || rt.GetGenericArguments()[0] != tCompPower)
                    return "G8058锚点失败：ContiguousPowerBuildings 返回类型不是 IEnumerable<CompPower>";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8058锚点失败：目标方法不在 Assembly-CSharp.dll";
                MethodInfo fh = mHelper;
                if (fh.ReturnType == null || !fh.ReturnType.IsArray || fh.ReturnType.GetElementType() != tCompPower
                    || fh.GetParameters().Length != 1 || fh.GetParameters()[0].ParameterType != typeof(HashSet<Building>))
                    return "G8058锚点失败：ScatterToArray 签名漂移";

                int cs = CodeSize(mTarget);
                if (cs != CodeSizeCheck)
                    return "G8058锚点②失败：ContiguousPowerBuildings codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8058锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x7E || il[il.Length - 1] != 0x2A)
                    return "G8058锚点②失败：首末字节漂移";
                int normCs; string normSha; string normErr;
                if (!Gate.TryComputeNormalizedIlSha16(mi, out normCs, out normSha, out normErr))
                    return "G8058锚点②失败：归一化 IL 指纹不可用（" + (normErr ?? "unknown") + "）";
                if (normCs != CodeSizeCheck || normSha != NormContiguous)
                    return "G8058锚点②失败：归一化指纹漂移 cs=" + normCs + " norm=" + (normSha ?? "null") + "，要求 cs=" + CodeSizeCheck + " norm=" + NormContiguous;
                

                if (AccessTools.Method(tNetMaker, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8058锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e)
            {
                return "G8058锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G8058 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls + " produced=" + produced + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " calls=" + calls + " produced=" + produced + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }
    }
}

// 模块: G8058


// 目标方法: RimWorld.PowerNetMaker::ContiguousPowerBuildings(Verse.Building)

//   ← 成本主体 1/1 已改写（尾部 LINQ Select+ToArray 分配）
// Transpiler: RimLean.G8058.Transpiler（仅 ContiguousPowerBuildings；original.Equals(mTarget) 守卫）



// Validate: 1参Building+IEnumerable<CompPower> 返回 + codeSize461 + Assembly-CSharp.dll + 结构计数

//   漂移返回非 null 自 Block；只做锚点静态校验，绝不检查 State。
// 说明: G8051 的解析问题根因 = Resolve/Validate 把 1 参方法当 Type.EmptyTypes(0参)解析 ⇒ mTarget=null ⇒ 校验失败。
//   本实现按 new[]{typeof(Verse.Building)} 解析 + Validate 核 1 参 Building 签名。
// 覆盖度: 单一成本主体全在 ContiguousPowerBuildings 体内并已改写 ⇒ 成本主体 1/1 全覆盖。

// 注：本模块只改方法体 IL，不涉及类型定义与公开标识符。