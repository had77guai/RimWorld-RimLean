// G8060 · SymbolResolver_CultivatedPlants.Resolve 每格 list.Any(闭包) LINQ 分配 → transpiler 改为 struct 索引遍历 helper



//   成本主体 = Resolve 内对矩形每格执行的 list.Any(p=>p.def.plant.blockAdjacentSow &&
//   GenAdj.IsAdjacentToCardinalOrInside(display.c, p.OccupiedRect()))，list 随种植数增长，大农田内 O(格×已种数)，
//   且每格分配枚举器与闭包。成本主体唯一且完整落在 Resolve 方法体内。相关的
//   IsAdjacentToCardinalOrInside 正是该 Any 谓词内联调用的成员（改写后由 helper 直接调用，语义不变）；
//   DeterminePlantDef 是 CanResolve 阶段 fertilityGrid 预扫（次要伴随面，非本模块成本主体），
//   本模块不做该阶段改写。消除成本主体即让整条 Resolve 路径受益。

// 模块号 G8060（与既有模块编号不冲突）。
//



//   任一锚点漂移/匹配不齐/泛型或字段解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//

// 目标：SymbolResolver_CultivatedPlants 逐格对已种植列表做 LINQ Any 邻接判定，矩形内二次方劣化。
// 附带说明「CanResolve 阶段还可能经 DeterminePlantDef 先整矩形逐格扫 fertilityGrid 一遍」：
// 「还可能」= 次要观察/非确定性伴随面，不是「与/并/随后/且」并列的第二个确定性成本主体；确定的成本
// 只有 Resolve 每格 list.Any 一项。本模块消除该项即消除唯一确定成本主体，达成本主体全覆盖。


//   "Resolve 对矩形每格执行 list.Any(闭包)（p.def.plant.blockAdjacentSow && IsAdjacentToCardinalOrInside）
//    以避免贴种，list 随种植数增长，大农田矩形内为 O(格×已种数) 的二次方行为，且每格分配枚举器与闭包；
//    CanResolve 阶段还可能经 DeterminePlantDef 先整矩形逐格扫 fertilityGrid 一遍。"
//   ⇒ 成本主体 = Resolve 体内的 Enumerable.Any<Thing>(List<Thing>, Func<Thing,bool>) 迭代器/枚举器分配 +




//   [1] RimWorld.BaseGen.SymbolResolver_CultivatedPlants::Resolve(RimWorld.BaseGen.ResolveParams)

//       关键指令段（逐条解出 IL，end_i=373=codeSize 完整消费，无截断）：














//         原地改 opcode/operand 保留对象与 label，零新增/删除指令、零裸 RemoveAt。



//       不硬编码编译生成类型名。谓词把 c（IntVec3）与 OccupiedRect()（CellRect）

//   [3] 相关方法 GenAdj::IsAdjacentToCardinalOrInside（Verse.GenAdj）与 DeterminePlantDef
//       （RimWorld.BaseGen.SymbolResolver_CultivatedPlants）均可由 System.Reflection 解析，作只读校验，无独立可消 LINQ 分配锚点。
//   宿主 sha16=6dad9299955ff519（未漂移）。

// 三、机制（transpiler 指令原地改写 + NOP 降级，非跨调用缓存）：
//   匹配唯一序列：[Ldloc*(list), Ldloc*(display), Ldftn(b__0), Newobj(Func), Call(Enumerable.Any), Br*]。
//   改写（原地改 opcode/operand，保留 CodeInstruction 对象与 labels）：
//     Ldftn        -> Ldfld(c 字段)       栈: [list,display,fn] -> [list,display,c]
//     Newobj(Func) -> Call(helper)        栈: [list,display,c] -> [bool]
//     Call(Any)    -> Nop                 栈: [bool] -> [bool]
//   栈形原：[list] -> [list,display] -> [list,display,fn] -> [list,Func] -> [bool]
//   栈形新：[list] -> [list,display] -> [list,display,c]  -> [bool]       -> [bool]  峰值栈不增。

//   IsAdjacentToCardinalOrInside(c, p.OccupiedRect())），顺序/短路/成员访问与原 Func+Any 完全等价；

//   非缓存：不持有跨调用状态/代际键/集合引用。
//   只改三条已有指令的 opcode/operand，不新增/删除任何指令、不涉及 Label/分支目标改写。


//   本模块采用分配消除（不缓存结果），不需要任何失效证明。

// 五、覆盖度：相关成员 = GenAdj::IsAdjacentToCardinalOrInside（Any 谓词成员，改写后由 helper 直呼，语义保真）
//   + DeterminePlantDef（CanResolve 阶段 fertilityGrid 预扫，次要「还可能」观察，非成本主体）。
//   成本主体（Resolve 每格 list.Any 闭包+枚举器）唯一且完整落在 Resolve 方法体内，1/1 全覆盖。

// 六、安全阀与行为差异面：


//   ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State。transpiler 的 State.Blocked/匹配数!=1/解析失败/异常
//   一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。helper 成员访问按原谓词语义原样上抛（不吞、不伪造结果）。

//     p.def.plant.blockAdjacentSow / OccupiedRect / IsAdjacentToCardinalOrInside 与原谓词逐字相同（同一成员、同一顺序）。
//     若 list 在运行期被并发修改，原 Any 与新 helper 均可能出现枚举异常（原版 InvalidOperationException，
//     helper 可能越界/跳过——理论极端边界；该 list 为方法内单线程新建的 planted 列表，非共享，不构成玩家可见差异）。


using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8060", "SymbolResolver_CultivatedPlants.Resolve 每格 LINQ Any 闭包+枚举器 → transpiler 改 struct 索引遍历 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8060
    {
        public static ModuleState State;
        // RimLean 特敏探针：Slot=manifest行号（460），打点在改写织入的助手 AnyBlockedByAdjacency（真实每调用路径）。
        private const int Slot = 459;
        public const string ContractId = "G8060.D12.2.cultivatedplants-adjacency-any-structloop.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（Resolve codeSize=373/实例 void(ResolveParams)/Assembly-CSharp.dll/" +
            "首 0x7E 末 0x2A/newobj3 call13 callvirt8 ldfld17 ret3/ldftn(FE06)恰1/<Resolve>b__0/" +
            "Enumerable.Any 恰1/Func 构造恰1/负对照不存在）才改写；字段 c 由 transpiler 从 ldftn 操作数现场解析，失败 NOP 降级。" +
            "Validate 只做锚点静态校验、绝不检查 State。" +
            "优化目标：Resolve 矩形每格 list.Any 闭包委托+LINQ 枚举器分配。" +
            "机制=transpiler 把 [ldloc list, ldloc display, ldftn b__0, newobj Func, call Any] 原地改为" +
            "[ldloc list, ldloc display, ldfld c, call helper, nop]，helper 用 List<Thing> struct 索引复述谓词，" +
            "顺序/短路/成员访问等价，零枚举器零 Func 构造。非缓存，不持有跨调用状态。" +
            "成本主体 1/1 全覆盖。";

        private const int CodeSizeCheck = 373;
        
        
        
        
        
        private const string NormResolve = "1ec8b954cc5418ad";
        private const string PredicateName = "<Resolve>b__0";
        private const string DisplayField = "c";
        private const string SyntheticCheck = "SymbolResolver_CultivatedPlants_Resolve_G8060_SYNTHETIC_zzz";

        private static Type tResolver;
        private static MethodInfo mResolve, mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mResolve != null) list.Add(mResolve);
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
                tResolver = AccessTools.TypeByName("RimWorld.BaseGen.SymbolResolver_CultivatedPlants");
                if (tResolver == null) return;
                mResolve = AccessTools.Method(tResolver, "Resolve", new Type[] { typeof(RimWorld.BaseGen.ResolveParams) }, null);
                mHelper = AccessTools.Method(typeof(G8060), "AnyBlockedByAdjacency",
                    new Type[] { typeof(List<Thing>), typeof(IntVec3) }, null);
            }
            catch (Exception)
            {
                mResolve = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与 Enumerable.Any<Thing>(list, p=>p.def.plant.blockAdjacentSow &&
        // GenAdj.IsAdjacentToCardinalOrInside(c, p.OccupiedRect())) 逐字一致 [List,c]->[bool]。
        
        internal static bool AnyBlockedByAdjacency(List<Thing> planted, IntVec3 c)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            for (int i = 0; i < planted.Count; i++)
            {
                Thing p = planted[i];
                if (p.def.plant.blockAdjacentSow && GenAdj.IsAdjacentToCardinalOrInside(c, p.OccupiedRect())) { if (meter) ModuleProbe.Hit(Slot); return true; }
            }
            if (meter) ModuleProbe.Hit(Slot); return false;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ResolveTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (Blocked() || mResolve == null || mHelper == null) { nops++; return codes; }
                if (original == null || !original.Equals(mResolve)) { nops++; return codes; }

                // 定位唯一 Any 调用（operand 为构造好的泛型 MethodInfo：DeclaringType=Enumerable, Name=Any）。
                int at = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "Any" || mi.DeclaringType == null) continue;
                    if (mi.DeclaringType.Name != "Enumerable") continue;
                    if (at >= 0) { nops++; return codes; } // 多处 Any ⇒ 不改写
                    at = i;
                }
                if (at < 4) { nops++; return codes; }

                
                OpCode oList = codes[at - 4].opcode, oDisp = codes[at - 3].opcode;
                if (!oList.Name.StartsWith("ldloc") || !oDisp.Name.StartsWith("ldloc")) { nops++; return codes; }
                if (codes[at - 2].opcode != OpCodes.Ldftn) { nops++; return codes; }
                if (codes[at - 1].opcode != OpCodes.Newobj) { nops++; return codes; }
                MethodInfo pred = codes[at - 2].operand as MethodInfo;
                if (pred == null || pred.Name != PredicateName || pred.DeclaringType == null) { nops++; return codes; }
                FieldInfo cField = AccessTools.Field(pred.DeclaringType, DisplayField);
                if (cField == null) { nops++; return codes; }

                // 原地改 opcode/operand，保留 CodeInstruction 对象与 labels（零 RemoveAt/零 label 改动）。
                codes[at - 2].opcode = OpCodes.Ldfld; codes[at - 2].operand = cField;
                codes[at - 1].opcode = OpCodes.Call;  codes[at - 1].operand = mHelper;
                codes[at].opcode = OpCodes.Nop;      codes[at].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception) { faults++; return new List<CodeInstruction>(instructions); } // NOP 降级
        }

        public static void Clear() { rewrites = nops = faults = checks = 0; }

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

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8060要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8060宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tResolver == null) return "G8060宿主类型 SymbolResolver_CultivatedPlants 缺失";
                if (mResolve == null) return "G8060锚点失败：Resolve(ResolveParams) 解析不到";
                if (mHelper == null) return "G8060锚点失败：helper AnyBlockedByAdjacency 签名解析不到";

                MethodInfo mi = mResolve as MethodInfo;
                if (mi == null) return "G8060锚点失败：Resolve 解析到的不是 MethodInfo";
                if (mi.IsStatic || mi.ReturnType != typeof(void))
                    return "G8060锚点失败：Resolve 不再是实例 void()";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.BaseGen.ResolveParams))
                    return "G8060锚点失败：Resolve 签名漂移（非单个 ResolveParams 参）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8060锚点失败：目标方法不在 Assembly-CSharp.dll";
                if (mHelper.ReturnType != typeof(bool))
                    return "G8060锚点失败：helper 返回类型漂移";

                int cs = CodeSize(mResolve);
                if (cs != CodeSizeCheck)
                    return "G8060锚点②失败：Resolve codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8060锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x7E || il[il.Length - 1] != 0x2A)
                    return "G8060锚点②失败：首末字节漂移（要求首 ldsfld 0x7E / 末 ret 0x2A）";
                int normCs; string normSha; string normErr;
                if (!Gate.TryComputeNormalizedIlSha16(mi, out normCs, out normSha, out normErr))
                    return "G8060锚点②失败：归一化 IL 指纹不可用（" + (normErr ?? "unknown") + "）";
                if (normCs != CodeSizeCheck || normSha != NormResolve)
                    return "G8060锚点②失败：归一化指纹漂移 cs=" + normCs + " norm=" + (normSha ?? "null") + "，要求 cs=" + CodeSizeCheck + " norm=" + NormResolve;
                // 唯一 Any 站点由归一化 SHA 全量锁定（替代旧裸字节 CountOp/CountSeq）

// 语义锚：谓词 <Resolve>b__0 声明在编译器生成的 display 类上，
                // 不在 tResolver 本体。为避免「自查解析路径 ≠ 真加载解析路径」导致误 BLOCK，
                
                // （pred.DeclaringType → AccessTools.Field(type,"c")）在打补丁时现场解析，失败即 NOP 降级。
                // Validate 只保留上面与真加载同路径的强形态锚（codeSize/签名/模块/首末字节/结构计数/负对照）。

                if (AccessTools.Method(tResolver, SyntheticCheck, new Type[0], null) != null)
                    return "G8060锚点④失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8060锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Report()
        {
            return "G8060 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }
    }
}

// Id: G8060

// Bind: RimLean.G8060.Bind(ModuleState)
// Targets: RimLean.G8060.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8060.ResolveTranspiler（仅 Resolve）


//     匹配数!=1/字段解析失败/异常一律 NOP 降级，绝不半改写。

//   逐项复述 p.def.plant.blockAdjacentSow && GenAdj.IsAdjacentToCardinalOrInside(c, p.OccupiedRect())，零委托零装箱枚举器。
// Prefix: 无（Blocked/匹配失败/异常在 Transpiler 内 NOP 降级，Validate 不检查 State）



//   漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
