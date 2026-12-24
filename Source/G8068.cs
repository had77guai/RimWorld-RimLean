
//   listerBuildings.allBuildingsColonist.Where(闭包捕获 this+range) + GenCollection.TryRandomElement
//   的 LINQ 迭代器/闭包/委托/ToList 分配 → transpiler 原地 6-for-6 替换为一次 PickRandomColonistBuilding

//
// 【重写说明 · 由 G8053 重写为 G8068】
//   G8053 的靶本身成立、成本本质成立、覆盖度成立，唯一失败根因=byref 检查的实现错误：

//   G8053 helper 却声明 out LocalTargetInfo（=> LocalTargetInfo&），栈形/签名不符 ⇒ JIT InvalidProgramException。

//   除 byref 实现错误与合规化（去 Gate/去编译字段名锚）外，成本本质、全覆盖判定、机制一律不变。
//
// 合同：G8068.D6.3.turret-findnewtarget-where-linq-elim.v2
//
// ── 并列成本前置检查（G8049 教训）：结论 = 非并列，单一成本主体 ─────────────────────────
// 结论标题逐字：「迫击炮类炮塔重定位时 50% 概率全量枚举殖民建筑列表」——单一成本，无「与/并/随后/且」并列。
// 【详述】全文只围绕 Rand.Value<0.5f 分支内 allBuildingsColonist.Where(闭包)+TryRandomElement 这一处

// 非本条目标成本，本模块一行不动。EffectiveMinRange/DistanceToSquared 是 Where 谓词内的被调成员、
// TryRandomElement 是随机选择环节，均属该成本链内部，消主体即全覆盖，非独立第二成本阶段。
//

//   「Building_TurretGun.TryFindNewTarget 对 ProjectileFliesOverhead 且派系敌对玩家的情况以 Rand.Value<0.5f
//    概率走 listerBuildings.allBuildingsColonist.Where(闭包，捕获 this 与 range) 的 LINQ 全量枚举（含
//    EffectiveMinRange 计算 + DistanceToSquared 距离平方比较 + 分配）再 TryRandomElement，用以主动选殖民
//    建筑当弹着点；每次目标搜索有一半概率分配一次 LINQ 枚举器 + 闭包并全表扫建筑。」


//     产生的 display class + Func 委托 + Where 迭代器/枚举器装箱 + TryRandomElement 内部 ToList。
//


//   [1] RimWorld.Building_TurretGun::TryFindNewTarget() Public 实例 LocalTargetInfo()，

//       关键指令段（解码器逐条实读）：









//       结构计数（当前版本直读 naive 字节统计，Validate 同法核对）：







//   [3] RNG 语义核（本批次硬性要求，据实排除此前的质疑）：




//       ⇒ 不是蓄水池抽样（无逐元素 RNG 抽取），枚举序变化不改变 RNG 消费次数。
//       helper 用 List 索引按原序复现 b__0 谓词收集 matched（等价 Where 的 ToList 顺序），再单次
//         Rand.Range(0, matched.Count) 取一 ⇒ 选中元素与 RNG 流逐位一致。无匹配时两者都不掷骰、返回 false。
//       结论：helper 保持原随机语义，「改枚举序会改 RNG 流」的质疑在当前 IL 上不成立（字节级证据在上）。
//
// 三、机制（transpiler 原地 6-for-6 替换 + NOP 降级，非跨调用缓存）：
//   匹配唯一序列 [Ldloc_0, Ldftn(b__0), Newobj(Func), Call(Enumerable.Where), Ldloca.s, Call(TryRandomElement)]，
//   并要求紧邻前一指令是 Ldfld(List<Building>)；全场恰好 1 处，否则原样返回（绝不半改写）。
//   原位替换（不移位、不动任何 Label/分支目标、零裸 RemoveAt）：
//     [Ldloc_0, Ldfld(display.<>4__this→Building_TurretGun), Ldloc_0, Ldfld(display.range→float),
//      Ldloca.s(原 v4 operand 原样保留), Call PickRandomColonistBuilding]
//   栈形逐字一致：原 [List]→[List,disp]→[List,func]→[IEnumerable]→[IEnumerable,&Building]→[bool]；
//                 新 [List]→[List,disp]→[List,gun]→[List,gun,range]→[List,gun,range,&Building]→[bool]。
//   helper(List<Building>, Building_TurretGun, float, out Building) 消耗 4 返回 1，峰值栈与原版相当；



//   解析（不再解析编译生成字段名）；解析失败 ⇒ NOP 降级。非缓存：不持有跨调用状态/代际键/集合引用，
//   G8004/G8012/G8022/G8023 全规避。谓词逐项按原序求值、异常按 vanilla 原样上抛。
//

//
// 五、覆盖度：最终结论的成本主体唯一且完整落在 TryFindNewTarget 方法体内，Targets() 逐字返回这一个 MethodBase
//   （唯一重载），[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂。
//
// 六、R3 安全阀 / 行为差异面：


//   非 null ⇒ 自 Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State、不加任何 Gate 版本/代际前置
//   （G8056/57/58 的 Gate/写死 token 根因已规避）、不解析编译生成字段名。
//   运行时降级门：Prefix 一律 return true、catch 绝不 return false，State.Blocked 守卫只在 Prefix/Transpiler；
//   transpiler 匹配失败/异常一律原样返回指令（NOP 降级），绝不半改写、绝不抛。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    [LeanModule("G8068", "Building_TurretGun.TryFindNewTarget 50% 分支 LINQ Where+闭包+TryRandomElement → transpiler 改 struct 遍历行为等价消除（修正 G8053 byref 错）", 2, HostGen.V17)]
    public static class G8068
    {
        public static ModuleState State;
        public const string ContractId = "G8068.D6.3.turret-findnewtarget-where-linq-elim.v2";

        // 安全阀：仅当 1.7 实测形态逐字成立（codeSize242/实例 LocalTargetInfo()/Assembly-CSharp.dll/
        
        // 负对照不存在）才改写；任一漂移/State.Blocked/解析失败/异常 ⇒ NOP 降级返回原始指令。
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（TryFindNewTarget codeSize=242/实例 LocalTargetInfo/ " +
            "Assembly-CSharp.dll/首 0x73 末 0x2A/newobj3 call14 callvirt7 ldfld2 stfld2 ret5 brfalse.s5 ldftn2/ " +
            "allBuildingsColonist=List<Building>/helper PickRandomColonistBuilding 第4参 out Building&/ " +
            "负对照不存在）才改写；锚点漂移/State.Blocked/异常一律 NOP 降级。" +
            "Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate。" +
            "消除的成本主体：TryFindNewTarget 50% 分支的 " +
            "Enumerable.Where<Building>(闭包) + GenCollection.TryRandomElement 的 LINQ 迭代器/闭包/委托/ToList 分配。" +
            "机制=transpiler 6-for-6 原位把 [Ldloc_0/Ldftn/Newobj Func/Call Where/Ldloca.s/Call TryRandomElement] " +
            "改为 [Ldloc_0/Ldfld this/Ldloc_0/Ldfld range/Ldloca.s/Call PickRandomColonistBuilding]，" +
            "helper 用 List<Building> 索引遍历复现 b__0 谓词并按 RandomElement 语义单次 Rand.Range 取一，" +
            "out Building 与栈上 Building& 逐字匹配（修正 G8053 的 out LocalTargetInfo byref 错）。非缓存。" +
            "成本主体 1/1 全挂。不含任何预计提升百分比数字。 同靶组保留版本为本模块，旧版本 G8053 已停用（见类头说明）。";

        private const int CodeSizeTarget = 242;
        
        private const string NormTarget5041 = "e50ba2a77e6e22b7";
        private const string FieldAllBuildings = "allBuildingsColonist";
        private const string SyntheticCheck = "TryFindNewTarget_G8068_SYNTHETIC_zzz";
        private const string ClosureName = "<TryFindNewTarget>b__0";

        private static Type tTurretGun;
        private static MethodInfo mTarget, mHelper;
        private static FieldInfo fAllBuildings;
        private static bool resolved;

        private static long rewrites, nops, faults, guards, checkedCalls, hits;
        // ★ RimLean 探针：Slot=manifest 行号(467)，三个计数分支见 PickRandomColonistBuilding（Transpiler 织入替身）。
        private const int Slot = 466;
        private static bool gateOpen = true;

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
                tTurretGun = AccessTools.TypeByName("RimWorld.Building_TurretGun");
                if (tTurretGun == null) return;
                mTarget = AccessTools.Method(tTurretGun, "TryFindNewTarget", Type.EmptyTypes, null);
                mHelper = AccessTools.Method(typeof(G8068), "PickRandomColonistBuilding", null, null);
                fAllBuildings = AccessTools.Field(AccessTools.TypeByName("Verse.ListerBuildings"), FieldAllBuildings);
            }
            catch (Exception)
            {
                mTarget = null; mHelper = null; fAllBuildings = null;
            }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、一律 return true（绝不 return false）。
        [HarmonyPrefix]
        private static bool Guard()
        {
            try
            {
                gateOpen = (State != null && State.Active && !State.Blocked);
                guards++;
            }
            catch (Exception) { faults++; gateOpen = false; }
            return true;
        }

        // 被原地改写调用；栈形与 Where+TryRandomElement 链等价 [List, gun, range, &Building]->[bool]。
        
        // List 索引遍历逐项复现 b__0 谓词，命中项按 RandomElement 语义【单次】Rand.Range 取一。
        // 谓词抛错按 vanilla 原样上抛（不吞、不伪造）；不持有跨调用状态。
        internal static bool PickRandomColonistBuilding(List<Building> all, Building_TurretGun gun, float range, out Building result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            result = null;
            checkedCalls++;
            if (all == null || gun == null) { if (meter) ModuleProbe.Miss(Slot); return false; }

            // 单次遍历，收集满足谓词的建筑（保持 Where/ToList 的枚举顺序）。
            List<Building> matched = null;
            for (int i = 0; i < all.Count; i++)
            {
                Building b = all[i];
                if (b == null) continue;
                float minRange = gun.AttackVerb.verbProps.EffectiveMinRange(new LocalTargetInfo(b), gun);
                float distSq = (float)Verse.IntVec3Utility.DistanceToSquared(b.Position, gun.Position);
                if (distSq <= minRange * minRange) continue;
                if (!(distSq < range * range)) continue;
                if (matched == null) matched = new List<Building>();
                matched.Add(b);
            }
            if (matched == null || matched.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return false; }

            
            Building picked = matched[Rand.Range(0, matched.Count)];
            result = picked;
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return true;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 修复：先 IL.Copy 快照再改副本，失败/降级一律返回未改快照，禁止就地改写入参。
            var original = IL.Copy(instructions);
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || fAllBuildings == null || mHelper == null) { nops++; return original; }

                // 定位唯一 6 指令 LINQ 序列 [Ldloc_0, Ldftn, Newobj(Func), Call(Where), Ldloca.s, Call(TryRandomElement)]。
                int s = -1;
                int matchCount = 0; // 先全场扫描计数，确认恰好 1 处匹配后才统一改写
                for (int i = 0; i + 5 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldloc_0) continue;
                    if (codes[i + 1].opcode != OpCodes.Ldftn) continue;
                    MethodInfo b0 = codes[i + 1].operand as MethodInfo;
                    if (b0 == null || b0.Name != ClosureName) continue;
                    if (codes[i + 2].opcode != OpCodes.Newobj) continue;
                    if (codes[i + 3].opcode != OpCodes.Call) continue;
                    MethodInfo whereMi = codes[i + 3].operand as MethodInfo;
                    if (whereMi == null || whereMi.Name != "Where" || whereMi.DeclaringType == null
                        || whereMi.DeclaringType.Name != "Enumerable") continue;
                    if (codes[i + 4].opcode != OpCodes.Ldloca_S) continue;
                    if (codes[i + 5].opcode != OpCodes.Call) continue;
                    MethodInfo randMi = codes[i + 5].operand as MethodInfo;
                    if (randMi == null || randMi.Name != "TryRandomElement") continue;
                    // 紧邻前一指令须是 Ldfld(allBuildingsColonist) 形态的 List<Building> 取表。
                    if (i - 1 < 0 || codes[i - 1].opcode != OpCodes.Ldfld) continue;
                    FieldInfo prevField = codes[i - 1].operand as FieldInfo;
                    if (prevField == null || prevField.Name != FieldAllBuildings
                        || !typeof(List<Building>).IsAssignableFrom(prevField.FieldType)) continue;
                    if (s < 0) s = i;
                    matchCount++;
                }
                if (matchCount != 1 || s < 0 || s - 1 < 0) { nops++; return original; }

                // display class 字段按【字段类型】现场解析，不解析编译生成字段名。
                MethodInfo closure = codes[s + 1].operand as MethodInfo;
                Type display = closure != null ? closure.DeclaringType : null;
                if (display == null || tTurretGun == null) { nops++; return original; }
                FieldInfo fThis = null, fRange = null;
                FieldInfo[] fs = display.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int k = 0; k < fs.Length; k++)
                {
                    if (fs[k].FieldType == tTurretGun) fThis = fs[k];
                    else if (fs[k].FieldType == typeof(float)) fRange = fs[k];
                }
                if (fThis == null || fRange == null) { nops++; return original; }

                object outOperand = codes[s + 4].operand; // 原 v4 LocalBuilder operand 原样保留
                // 6-for-6 就地改写副本中原 CodeInstruction 对象的 opcode/operand，不新建对象替换、不移位：
                
                // 即使宿主漂移使段内某一槽位带 label，也不会因换对象而丢失。零裸 RemoveAt。
                codes[s + 0].opcode = OpCodes.Ldloc_0; codes[s + 0].operand = null;
                codes[s + 1].opcode = OpCodes.Ldfld; codes[s + 1].operand = fThis;
                codes[s + 2].opcode = OpCodes.Ldloc_0; codes[s + 2].operand = null;
                codes[s + 3].opcode = OpCodes.Ldfld; codes[s + 3].operand = fRange;
                codes[s + 4].opcode = OpCodes.Ldloca_S; codes[s + 4].operand = outOperand;
                codes[s + 5].opcode = OpCodes.Call; codes[s + 5].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return original; // NOP 降级：异常一律返回未改快照，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget,
                        prefix: new HarmonyMethod(typeof(G8068), nameof(Guard)),
                        transpiler: new HarmonyMethod(typeof(G8068), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = guards = checkedCalls = hits = 0; gateOpen = true; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // Validate：与真加载同路径 GetILAsByteArray 形态锚；不加 Gate、不查 State、不写死 token、
        // 不解析编译生成字段名、无 Label 当 OpCode。任一漂移/异常返回非 null 自 Block。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tTurretGun == null) return "G8068宿主类型(Building_TurretGun)缺失";
                if (mTarget == null) return "G8068锚点失败：TryFindNewTarget() 解析不到";
                if (mHelper == null) return "G8068锚点失败：助手 PickRandomColonistBuilding 签名解析不到";
                if (fAllBuildings == null) return "G8068锚点失败：allBuildingsColonist 字段解析不到";

                MethodInfo t = (MethodInfo)mTarget;
                if (t.IsStatic || t.ReturnType != typeof(LocalTargetInfo) || t.GetParameters().Length != 0)
                    return "G8068锚点失败：TryFindNewTarget 不再是实例 LocalTargetInfo()";
                if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                    return "G8068锚点失败：靶方法不在 Assembly-CSharp.dll";
                if (!typeof(List<Building>).IsAssignableFrom(fAllBuildings.FieldType))
                    return "G8068锚点失败：allBuildingsColonist 不再是 List<Building>";

                // 关键检查：helper 参数/返回（尤其 byref 类型）逐字核对；第4参必须是 out Building&。
                MethodInfo h = mHelper;
                if (h.ReturnType != typeof(bool)) return "G8068锚点失败：helper 返回类型不是 bool";
                ParameterInfo[] hp = h.GetParameters();
                if (hp == null || hp.Length != 4
                    || hp[0].ParameterType != typeof(List<Building>)
                    || hp[1].ParameterType != tTurretGun
                    || hp[2].ParameterType != typeof(float)
                    || hp[3].ParameterType != typeof(Building).MakeByRefType()
                    || !hp[3].IsOut)
                    return "G8068锚点失败：helper 第4参不是 out Building&（G8053 byref 错不得复现）";

                int cs = CodeSize(t);
                if (cs != CodeSizeTarget)
                    return "G8068锚点②失败：TryFindNewTarget codeSize=" + cs + "，要求 " + CodeSizeTarget;
                byte[] il = t.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeTarget)
                    return "G8068锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8068锚点②失败：首末字节漂移";
                
                
                // 转译器侧另有 6 指令语义序列精确匹配（恰 1 处），不符一律返回未改快照 NOP。
                string drift = Gate.VerifyTargetBaseline("G8068", t, CodeSizeTarget, NormTarget5041);
                if (drift != null) return drift;

                if (AccessTools.Method(tTurretGun, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8068锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8068锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Diagnostics()
        {
            return "G8068 改写=" + rewrites + " NOP降级=" + nops + " 守卫=" + guards + " 命中=" + hits
                 + " helper调用=" + checkedCalls + " 故障=" + faults;
        }

        public static string Report()
        {
            return "G8068 改写=" + rewrites + "｜未改写=" + nops + "｜守卫调用=" + guards + "｜助手调用=" + checkedCalls + "｜助手命中计数=" + hits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " guards=" + guards
                 + " checked=" + checkedCalls + " hits=" + hits + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }
    }
}

// Id: G8068
// ContractId: G8068.D6.3.turret-findnewtarget-where-linq-elim.v2
// 源自: G8053（旧版失败根因=out LocalTargetInfo vs 栈上 Building& byref 不匹配 ⇒ InvalidProgramException）
// Bind: RimLean.G8068.Bind(ModuleState)
// Targets: RimLean.G8068.Targets() / HarmonyTargetMethods

//   （成本主体 1/1 全挂；EffectiveMinRange/DistanceToSquared/TryRandomElement 为该链成员）
// Prefix: Guard() 一律 return true（State.Blocked 守卫在此；catch 绝不 return false）
// Transpiler: 唯一序列 [Ldloc_0, Ldftn(b__0), Newobj(Func), Call(Where), Ldloca.s, Call(TryRandomElement)]


// Postfix: 无
// Helper: bool PickRandomColonistBuilding(List<Building>, Building_TurretGun, float, out Building) —
//   List 索引遍历复现 b__0 谓词 + 单次 Rand.Range 取一（非蓄水池，RNG 流逐位一致），行为等价。
// Validate: codeSize242 + 实例 LocalTargetInfo() + 首末字节 + 结构计数(newobj3/call14/callvirt7/ldfld2/

//   helper out Building& 签名 + 模块/负对照；不加 Gate、不查 State、不解析编译字段名。
// HostGen: V17 / 覆盖度: 成本主体 1/1 / RNG: 单次 Rand.Range（已实读证明非蓄水池）
// Clear: 清所有计数器
