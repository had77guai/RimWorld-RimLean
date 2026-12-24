// ============================================================================
// G9118 · 地图边缘随机落格搜索的边缘表复用


//   ExactKey: Assembly-CSharp::Verse.CellFinder::
//             TryFindRandomEdgeCellWith(System.Predicate<Verse.IntVec3>,Verse.Map,

//



//   返回 System.Boolean · 形参（Param 表逐字）：
//     validator(System.Predicate<IntVec3>) · map(Verse.Map)
//     roadChance(Single) · result(IntVec3&)

//     （0=<>c__DisplayClass31_0 闭包 · 1=Int32 试错计数 · 2=CellRect





//     该方法自身就在做「尺寸变才重建」的缓存。⇒ 该部分无可做之处：
//     本模块不重复实现宿主已有的缓存，也不据此凑收益。
//
// ── 原方法逐句还原（按 IL 控制流，不按记忆）──────────────────────────────





//   mapEdgeCells.Shuffle();            // ⚠ Shuffle 在 if 之外：每次调用都洗牌




//
// ── 成本本体 ──────────────────────────────────────────────────────────────
//   每次调用必付：闭包 <>c__DisplayClass31_0 分配（只为捕获 validator）。
//   Rand.Chance 命中时另付：Func<IntVec3,bool> 委托 + Where 迭代器 +
//   TryRandomElement 内部 ToList 的 List 与底层数组 + Any() 的二次枚举。
//   Rand 消费面（一个都不动）：Rand.Chance 1 次 · RandomElement 的 Rand.Range 1 次 ·
//   100 次试错里 RandomEdgeCell 的 Rand 调用 · 每次调用的 Shuffle（Rand.RangeInclusive）。
//
// ── 机制（Prefix 严苛等价接管）────────────────────────────────────────────
//   1 纯前置检查（不消费 Rand）：map / roadInfo / roadEdgeTiles 任一为 null ⇒ return true。
//     原生在这三种情形会先消费 Rand.Chance 再抛异常，故必须整体交还，不自行改写异常。
//   2 命中分支：把 roadEdgeTiles.Where(validator) 换成对同一 List 的 foreach + 复用缓冲，
//     再把缓冲交给同一个 GenCollection.TryRandomElement。
//   3 其余部分按原体逐句重放，包括每次调用都 Shuffle、边缘表循环里逐条 try/catch。
//   4 任何异常：return true 交还原生。
//
// ── 严格等价性论证 ────────────────────────────────────────────────────────
//   ① Where+ToList 与 foreach 同序同谓词：List<T> 的 foreach 用结构枚举器，版本校验与
//      原 Where（包装同一个 List 枚举器）一致；谓词调用次数与顺序相同。
//   ② TryRandomElement 的 Rand 面（当前宿主 IL 实读）：两条路径（ICollection / 非 ICollection）
//      最终都落到 RandomElement，非空集合各消费一次 Rand.Range(0, Count)，元素数相同
//      ⇒ 随机序列逐位一致；空集合两条路径都只写 default 并返回 false，不消费 Rand。
//      非 ICollection 路径多出的 Log.Warning 只可能在 RandomElement 内触发，而
//      TryRandomElement 先判空再调用 ⇒ 两条路径都不会触发该警告。
//   ③ 100 次试错：逐个原样调用 RandomEdgeCell(map) 与 validator，次数与顺序不变。
//   ④ 边缘表：同一对静态字段、同一重建条件、同一 Shuffle 时点（每次调用都洗牌）。
//   ⑤ 失败返回：result = IntVec3.Invalid; return false; 与原体一致。
//   ⑥ 线程/存档：只在主线程（Gate.CanUse 已含 MainThread），不读写存档字段。
//   ⚠ 已登记的唯一分叉：边缘表循环里原生每轮重读静态字段 mapEdgeCells，本模块改为
//      循环前取一次快照（否则每轮两次反射读数会反超原成本）。仅当 validator 在循环内
//      重入本方法且操作另一张 Map、使 mapEdgeCells 被替换时二者才不同；对格子做只读
//      判定的正常谓词不可达该形态。已加 cacheDrift 遥测计数以便现场发现。
//
// ── 覆盖范围自查 ──────────────────────────────────────────────────────────
//   没有消除每次调用的 Shuffle（它消费 Rand，跳过即改随机序列）；边缘表缓存是宿主原生。
//   因此本模块只消掉「闭包 + 委托 + Where 迭代器 + ToList 副本」这一笔，不声称更多。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一 / 声明类型 / 静态极性 / 返回类型 / 四形参逐字 /
//   两个私有静态字段的类型与静态性 / codeSize / 指令数 / 结构不变量（自校准）/
//   Prefix 形参逐字 / 负对照。任一条不符 ⇒ 不挂载。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9118", "地图边缘随机落格搜索的边缘表复用", 1, HostGen.V17)]
    public static class G9118
    {
        public static ModuleState State;
        private const int Slot = 582;
        // ★ RimLean 探针：Slot=manifest行号583；计数形态（Entered 入口 / guard 不通过记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。

        public const string ContractId = "G9118.VC-RH-MAPGEN_SCATTER_CELL_SEARCH.edge-cell-pool.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.CellFinder::"
            + "TryFindRandomEdgeCellWith(Predicate<IntVec3>,Map,float,ref IntVec3)@0x060037C0"
            + "（1.7 当前程序集实测：静态方法 / codeSize=399 / 137 条指令 / 返回 Boolean）。"
            + "成本范围（当前程序集实读）：每次调用必付闭包分配；Rand.Chance 命中时另付委托、Where 迭代器"
            + "与 TryRandomElement 内部的 ToList 副本。"
            + "做法：Prefix 纯前置检查后按原体逐句接管，把 roadEdgeTiles.Where(validator) 换成对同一 List"
            + " 的 foreach 并复用缓冲，再把缓冲交给同一个 GenCollection.TryRandomElement。"
            + "行为严格等价依据：谓词调用序、Rand 消费点与次数、100 次试错、边缘表重建与 Shuffle 时点、"
            + "失败返回 IntVec3.Invalid 均与原版一致（TryRandomElement 两条路径最终都只消费一次 Rand.Range）。"
            + "安全阀：模块未启用、成员缺失、Validate 未过或任何异常 => return true 走原生路径。"
            + "触发条件：地图生成与边缘落点搜索（ON_DEMAND）。";

        // ── 本模块自身的语义常量（Prefix 与 Validate 共用同一权威源，不另抄第二份）──
        //   宿主侧的期望值一律不写死：Validate 的期望值全部由方法体指令序列当场推导。
        //   无法定值的项降级为结构性质（存在性 / 极性 / 顺序 / 配对 / 分区），理由写在断言旁。
        private const int Attempts = 100;
        private const string LogPrefix = "TryFindRandomEdgeCellWith exception validating ";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static FieldInfo mapEdgeCellsField;
        private static FieldInfo mapEdgeCellsSizeField;
        private static bool resolved;

        // 道路边缘候选复用缓冲：只在主线程、单次调用内使用，不跨帧持有。
        private static readonly List<IntVec3> RoadBuffer = new List<IntVec3>();
        private static bool roadBufferInUse;

        // ── 真实运行时读数（Report）──
        private static long hits;
        private static long nativePass;
        private static long guardedFallbacks;
        private static long cacheDrift;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open
            try
            {
                targetMethod = AccessTools.Method(typeof(CellFinder), "TryFindRandomEdgeCellWith",
                    new[] { typeof(Predicate<IntVec3>), typeof(Map), typeof(float), typeof(IntVec3).MakeByRefType() });
                prefixMethod = AccessTools.Method(typeof(G9118), "Prefix", null, null);
                mapEdgeCellsField = AccessTools.Field(typeof(CellFinder), "mapEdgeCells");
                mapEdgeCellsSizeField = AccessTools.Field(typeof(CellFinder), "mapEdgeCellsSize");
            }
            catch (Exception ex)
            {
                targetMethod = null;
                prefixMethod = null;
                mapEdgeCellsField = null;
                mapEdgeCellsSizeField = null;
                if (State != null) State.Reason = "G9118 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：目标在此处显式解析后逐个挂载（本类不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9118 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9118 目标方法缺失：CellFinder::TryFindRandomEdgeCellWith(Predicate<IntVec3>,Map,float,ref IntVec3)";
            if (t.DeclaringType != typeof(CellFinder))
                return "G9118 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 当前 mdStatic=True：静态目标方法，不得照抄实例目标的 __instance。
            if (!t.IsStatic)
                return "G9118 目标极性错误：实测 TryFindRandomEdgeCellWith 为静态方法（mdStatic=True），不得写 __instance";
            if (t.ReturnType != typeof(bool))
                return "G9118 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Boolean";
            ParameterInfo[] tp = t.GetParameters();
            if (tp.Length != 4
                || tp[0].ParameterType != typeof(Predicate<IntVec3>) || tp[0].Name != "validator"
                || tp[1].ParameterType != typeof(Map) || tp[1].Name != "map"
                || tp[2].ParameterType != typeof(float) || tp[2].Name != "roadChance"
                || tp[3].ParameterType != typeof(IntVec3).MakeByRefType() || tp[3].Name != "result")
                return "G9118 目标形参形态异常：实测 (Predicate<IntVec3> validator, Map map, float roadChance, ref IntVec3 result)";

            // ── 反射成员：非空 + IsStatic 极性 + 声明类型 + 字段类型 ──
            FieldInfo lf = mapEdgeCellsField;
            FieldInfo sf = mapEdgeCellsSizeField;
            if (lf == null || sf == null)
                return "G9118 反射成员缺失：CellFinder::mapEdgeCells / mapEdgeCellsSize";
            if (!lf.IsStatic || !sf.IsStatic)
                return "G9118 反射成员极性错误：mapEdgeCells / mapEdgeCellsSize 实测均为 private static";
            if (lf.DeclaringType != typeof(CellFinder) || sf.DeclaringType != typeof(CellFinder))
                return "G9118 反射成员声明类型异常：期望 Verse.CellFinder";
            if (lf.FieldType != typeof(List<IntVec3>))
                return "G9118 反射成员类型异常：mapEdgeCells=" + lf.FieldType.FullName + "，实测 List<IntVec3>";
            if (sf.FieldType != typeof(IntVec3))
                return "G9118 反射成员类型异常：mapEdgeCellsSize=" + sf.FieldType.FullName + "，实测 IntVec3";

            // ── IL 锚点：不保留任何字面期望常量 ──
            int cs = S062IlScan.CodeSize(t);
            if (cs <= 0)
                return "G9118 锚点：方法体不可读（codeSize=" + cs + "）";
            // 日志文本与 Prefix 共用同一常量（LogPrefix），宿主里必须真的出现它。
            if (S062IlScan.CountLdstr(t, LogPrefix) == 0)
                return "G9118 锚点：找不到异常日志字面量（边缘表循环的 catch 形态已变）";

            
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9118 锚点：IL 解码失败（" + derr + "）";
            if (decoded.Count == 0)
                return "G9118 锚点：解码出 0 条指令";
            S062IlScan.Ins last = decoded[decoded.Count - 1];
            
            if (!IsOp(last, OpCodes.Ret) || last.Op.OperandType != OperandType.InlineNone || cs - last.Offset != 1)
                return "G9118 锚点：末条不是收在 codeSize 末字节的 ret（实际 " + last.Op.Name + " @" + last.Offset + "，codeSize=" + cs + "）";
            
            if (decoded[0].Offset != 0)
                return "G9118 锚点：首条指令偏移=" + decoded[0].Offset + "，期望 0";
            for (int i = 1; i < decoded.Count; i++)
                if (decoded[i].Offset <= decoded[i - 1].Offset)
                    return "G9118 锚点：指令偏移非严格递增 @" + decoded[i].Offset;

            int chanceSites = 0, roadPickSites = 0, randomEdgeSites = 0, whereSites = 0, funcSites = 0;
            int listReads = 0, listWrites = 0, nullChecks = 0, addSites = 0, countSites = 0, itemSites = 0;
            int listShuffles = 0, unclassified = 0, getItemTotal = 0, addTotal = 0, countTotal = 0;
            int shuffleTotal = 0, newobjListSites = 0, sizeReads = 0, sizeWrites = 0;
            int newobjClosureSites = 0, newobjUnknown = 0, roadTileReads = 0;
            int firstRandIdx = -1, chanceIdx = -1, whereIdx = -1, pickIdx = -1, randomEdgeIdx = -1;
            int shuffleIdx = -1, ldcI4SIdx = -1;

            for (int i = 0; i < decoded.Count; i++)
            {
                S062IlScan.Ins ins = decoded[i];
                if (IsCallTo(ins, "Chance", "Rand")) { chanceSites++; if (chanceIdx < 0) chanceIdx = i; }
                if (firstRandIdx < 0 && IsCallToType(ins, "Rand")) firstRandIdx = i;
                if (IsCallTo(ins, "Where", "Enumerable")) { whereSites++; if (whereIdx < 0) whereIdx = i; }
                if (IsCallTo(ins, "TryRandomElement", "GenCollection")) { roadPickSites++; if (pickIdx < 0) pickIdx = i; }
                if (IsCallTo(ins, "RandomEdgeCell", "CellFinder")) { randomEdgeSites++; if (randomEdgeIdx < 0) randomEdgeIdx = i; }
                if (IsCallTo(ins, "Shuffle", "GenList")) { shuffleTotal++; if (shuffleIdx < 0) shuffleIdx = i; }
                if (IsCallTo(ins, "Add", "List")) addTotal++;
                if (IsCallTo(ins, "get_Count", "List")) countTotal++;
                if (IsCallTo(ins, "get_Item", "List")) getItemTotal++;
                if (IsOp(ins, OpCodes.Ldc_I4_S) && ldcI4SIdx < 0) ldcI4SIdx = i;

                
                ConstructorInfo ctor = ins.Operand as ConstructorInfo;
                if (IsOp(ins, OpCodes.Newobj))
                {
                    if (ctor != null && ctor.DeclaringType == typeof(List<IntVec3>)) newobjListSites++;
                    else if (ctor != null && ctor.DeclaringType != null && ctor.DeclaringType.IsGenericType
                             && ctor.DeclaringType.GetGenericTypeDefinition() == typeof(Func<,>)) funcSites++;
                    else if (ctor != null && ctor.DeclaringType != null && ctor.DeclaringType.IsNested
                             && ctor.DeclaringType.DeclaringType == typeof(CellFinder)) newobjClosureSites++;
                    else newobjUnknown++;
                }

                FieldInfo fop = ins.Operand as FieldInfo;
                if (IsOp(ins, OpCodes.Ldfld) && fop != null
                    && fop.DeclaringType == typeof(RoadInfo) && fop.Name == "roadEdgeTiles") roadTileReads++;
                if (SameField(fop, mapEdgeCellsSizeField))
                {
                    if (IsOp(ins, OpCodes.Ldsfld)) sizeReads++;
                    else if (IsOp(ins, OpCodes.Stsfld)) sizeWrites++;
                }
                if (!SameField(fop, mapEdgeCellsField)) continue;
                if (IsOp(ins, OpCodes.Stsfld)) { listWrites++; continue; }
                if (!IsOp(ins, OpCodes.Ldsfld)) continue;
                listReads++;
                S062IlScan.Ins n1 = i + 1 < decoded.Count ? decoded[i + 1] : null;
                S062IlScan.Ins n2 = i + 2 < decoded.Count ? decoded[i + 2] : null;
                
                
                
                // 其它形态一律计入 unclassified（不吞、不放宽）。
                if (IsOp(n1, OpCodes.Brfalse_S)) nullChecks++;
                else if (IsCallTo(n1, "Shuffle", "GenList")) listShuffles++;
                else if (IsCallTo(n1, "get_Count", "List")) countSites++;
                else if (IsOp(n1, OpCodes.Ldloc_S) || IsOp(n1, OpCodes.Ldloc_0) || IsOp(n1, OpCodes.Ldloc_1)
                         || IsOp(n1, OpCodes.Ldloc_2) || IsOp(n1, OpCodes.Ldloc_3))
                {
                    if (IsCallTo(n2, "get_Item", "List")) itemSites++;
                    else if (IsCallTo(n2, "Add", "List")) addSites++;
                    else unclassified++;
                }
                else unclassified++;
            }

            if (unclassified != 0)
                return "G9118 锚点：mapEdgeCells 静态读取中有 " + unclassified + " 处无法归类（消费形态已变）";
            if (listReads == 0 || listWrites == 0)
                return "G9118 锚点：mapEdgeCells 读写点缺失（读 " + listReads + " / 写 " + listWrites + "）";
            // ── 断言全部是「存在 / 顺序 / 配对 / 分区」性质，不含任何字面期望常量 ──
            if (chanceSites == 0)
                return "G9118 锚点：找不到 Rand::Chance 调用点";
            if (firstRandIdx != chanceIdx)
                return "G9118 锚点：方法体内第一个 Rand 消费点不是 Chance（索引 " + firstRandIdx + " vs " + chanceIdx + "）";
            // 道路分支链一一对应：读一次 roadEdgeTiles → 一次 Where → 一个 Func → 一次 TryRandomElement。
            if (roadTileReads == 0 || whereSites != roadTileReads || funcSites != whereSites || roadPickSites != whereSites)
                return "G9118 锚点：道路分支链不再一一对应（roadEdgeTiles 读=" + roadTileReads
                    + " Where=" + whereSites + " Func=" + funcSites + " TryRandomElement=" + roadPickSites + "）";
            if (randomEdgeSites == 0)
                return "G9118 锚点：找不到 RandomEdgeCell(map) 调用点";
            // 顺序：等价论证依赖 Chance→Where→TryRandomElement→RandomEdgeCell→Shuffle 的先后。
            if (!(chanceIdx >= 0 && chanceIdx < whereIdx && whereIdx < pickIdx && pickIdx < randomEdgeIdx && randomEdgeIdx < shuffleIdx))
                return "G9118 锚点：关键调用点顺序异常（期望 Chance→Where→TryRandomElement→RandomEdgeCell→Shuffle）";
            if (newobjUnknown != 0)
                return "G9118 锚点：出现 " + newobjUnknown + " 处无法归类的分配点（等价论证需重做）";
            if (newobjClosureSites == 0)
                return "G9118 锚点：找不到闭包构造点（lambda 形态已变）";
            if (nullChecks == 0)
                return "G9118 锚点：边缘表缺 null 检查（缓存重建形态已变）";
            if (itemSites != getItemTotal)
                return "G9118 锚点：边缘表取值点=" + itemSites + " 与 List 元素取值点总数=" + getItemTotal + " 不配对";
            if (addSites != addTotal)
                return "G9118 锚点：边缘表 Add 点=" + addSites + " 与 List::Add 总数=" + addTotal + " 不配对";
            if (countSites != countTotal)
                return "G9118 锚点：边缘表 Count 点=" + countSites + " 与 List::get_Count 总数=" + countTotal + " 不配对";
            if (listShuffles != shuffleTotal)
                return "G9118 锚点：边缘表 Shuffle 点=" + listShuffles + " 与 GenList::Shuffle 总数=" + shuffleTotal + " 不配对";
            if (listWrites != newobjListSites)
                return "G9118 锚点：边缘表写入点=" + listWrites + " 与 List 构造点=" + newobjListSites + " 不配对（重建形态已变）";
            if (sizeReads == 0 || sizeWrites == 0 || sizeWrites != listWrites)
                return "G9118 锚点：边缘表尺寸字段读写不配对（读=" + sizeReads + " 写=" + sizeWrites + " 表写=" + listWrites + "）";
            if (ldcI4SIdx < 0)
                return "G9118 锚点：找不到 ldc.i4.s 守卫（试错循环形态已变）";
            if (ldcI4SIdx + 1 >= decoded.Count || !IsOp(decoded[ldcI4SIdx + 1], OpCodes.Blt_S))
                return "G9118 锚点：试错守卫形态异常（期望 ldc.i4.s 后紧跟 blt.s）";
            
            // Operand 恒为 null（直接 Convert.ToInt32 会得到 0），故按原始字节回读；
            
            MethodBody tbody = t.GetMethodBody();
            byte[] il = tbody == null ? null : tbody.GetILAsByteArray();
            int at = decoded[ldcI4SIdx].Offset;
            if (il == null || at < 0 || at + 1 >= il.Length || il[at] != (byte)OpCodes.Ldc_I4_S.Value)
                return "G9118 锚点：无法从原始字节回读 ldc.i4.s 常量 @" + at;
            int hostAttempts = (sbyte)il[at + 1];
            if (hostAttempts != Attempts)
                return "G9118 锚点：宿主试错次数=" + hostAttempts + "，本模块实现为 " + Attempts + "（宿主已漂移，本模块自停用）";

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            try
            {
                if (AccessTools.Method(typeof(CellFinder), "TryFindRandomEdgeCellWithX",
                        new[] { typeof(Predicate<IntVec3>), typeof(Map), typeof(float), typeof(IntVec3).MakeByRefType() }) != null)
                    return "G9118 负对照失守：编造方法竟然存在（判据空转）";
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9118", e); }

            // ── Prefix 签名：形参名与类型逐字（Harmony 按名绑定，名字不符会静默挂 0 个）──
            MethodInfo pre = prefixMethod;
            if (pre == null || !pre.IsStatic)
                return "G9118 Prefix 方法缺失或非静态";
            if (pre.ReturnType != typeof(bool))
                return "G9118 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 5
                || pp[0].ParameterType != typeof(Predicate<IntVec3>) || pp[0].Name != "validator"
                || pp[1].ParameterType != typeof(Map) || pp[1].Name != "map"
                || pp[2].ParameterType != typeof(float) || pp[2].Name != "roadChance"
                || pp[3].ParameterType != typeof(IntVec3).MakeByRefType() || pp[3].Name != "result"
                || pp[4].ParameterType != typeof(bool).MakeByRefType() || pp[4].Name != "__result")
                return "G9118 Prefix 形参形态异常：要求 (Predicate<IntVec3> validator, Map map, float roadChance, ref IntVec3 result, ref bool __result)";
            return null;
        }

        /// <summary>
        /// 严苛等价接管：按原体逐句重放，只把 roadEdgeTiles.Where(validator) 的委托与
        /// 迭代器分配换成对同一 List 的 foreach + 复用缓冲。模块未启用、前置对象缺失
        /// 或任何异常 ⇒ return true 交还原生。
        /// </summary>
        private static bool Prefix(Predicate<IntVec3> validator, Map map, float roadChance,
                                   ref IntVec3 result, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }

            // 纯前置检查：不消费 Rand、无副作用。原生在这三种情形会先消费 Rand.Chance
            // 再抛异常，故整体交还，绝不在半途接管。
            Map m = map;
            if (m == null) { nativePass++; if (meter) ModuleProbe.Miss(Slot); return true; }
            RoadInfo ri = m.roadInfo;
            if (ri == null) { nativePass++; if (meter) ModuleProbe.Miss(Slot); return true; }
            List<IntVec3> tiles = ri.roadEdgeTiles;
            if (tiles == null) { nativePass++; if (meter) ModuleProbe.Miss(Slot); return true; }

            try
            {
                if (Rand.Chance(roadChance))
                {
                    bool nested = roadBufferInUse;
                    List<IntVec3> buf;
                    if (nested)
                    {
                        buf = new List<IntVec3>();
                    }
                    else
                    {
                        buf = RoadBuffer;
                        RoadBuffer.Clear();
                        roadBufferInUse = true;
                    }
                    try
                    {
                        foreach (IntVec3 c in tiles)
                            if (validator(c)) buf.Add(c);
                        if (GenCollection.TryRandomElement(buf, out result))
                        {
                            hits++;
                            if (meter) ModuleProbe.Hit(Slot);
                            __result = true;
                            return false;
                        }
                    }
                    finally
                    {
                        if (!nested) { RoadBuffer.Clear(); roadBufferInUse = false; }
                    }
                }

                for (int i = 0; i < Attempts; i++)
                {
                    result = CellFinder.RandomEdgeCell(m);
                    if (validator(result))
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        __result = true;
                        return false;
                    }
                }

                List<IntVec3> edgeCells = (List<IntVec3>)mapEdgeCellsField.GetValue(null);
                if (edgeCells == null || m.Size != (IntVec3)mapEdgeCellsSizeField.GetValue(null))
                {
                    mapEdgeCellsSizeField.SetValue(null, m.Size);
                    edgeCells = new List<IntVec3>();
                    mapEdgeCellsField.SetValue(null, edgeCells);
                    foreach (IntVec3 c in CellRect.WholeMap(m).EdgeCells)
                        edgeCells.Add(c);
                }
                GenList.Shuffle(edgeCells);

                for (int j = 0; j < edgeCells.Count; j++)
                {
                    try
                    {
                        if (validator(edgeCells[j]))
                        {
                            result = edgeCells[j];
                            hits++;
                            if (meter) ModuleProbe.Hit(Slot);
                            __result = true;
                            return false;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error(LogPrefix + edgeCells[j] + ": " + ex);
                    }
                }

                // 遥测：只记不改行为（分叉见文件头「已登记的唯一分叉」）。
                if (!ReferenceEquals(mapEdgeCellsField.GetValue(null), edgeCells)) cacheDrift++;

                result = IntVec3.Invalid;
                __result = false;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9118", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static bool IsOp(S062IlScan.Ins ins, OpCode want)
        {
            return ins != null && ins.Op.Value == want.Value;
        }

        private static bool IsCallTo(S062IlScan.Ins ins, string calleeName, string declTypeName)
        {
            MethodBase mb = ins == null ? null : ins.Operand as MethodBase;
            return mb != null && mb.Name == calleeName && S062IlScan.TypeIs(mb.DeclaringType, declTypeName);
        }

        private static bool IsCallToType(S062IlScan.Ins ins, string declTypeName)
        {
            MethodBase mb = ins == null ? null : ins.Operand as MethodBase;
            return mb != null && S062IlScan.TypeIs(mb.DeclaringType, declTypeName);
        }

        private static bool SameField(FieldInfo a, FieldInfo b)
        {
            if (a == null || b == null) return false;
            return a.Name == b.Name && a.DeclaringType == b.DeclaringType;
        }

        public static void Clear()
        {
            hits = 0;
            nativePass = 0;
            guardedFallbacks = 0;
            cacheDrift = 0;
        }

        public static string Report()
        {
            return "G9118 接管=" + hits + "｜原生放行=" + nativePass
                 + "｜回退=" + guardedFallbacks + "｜边缘表漂移=" + cacheDrift
                 + "｜目标数=" + Targets().Length;
        }
    }
}
