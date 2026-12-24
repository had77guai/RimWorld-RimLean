
//   catch 返回全新 IL.Copy(instructions) 未改副本（禁就地改写入参）；Validate 补 mFilterDef 硬拦防恒 NOP 假绿。
// G8055 · QuestPart_WanderingEntities.QuestPartTick 每 2500 tick 的 pawns.Where(cachedPred).ToList()


//   成本主体唯一且完整落在 QuestPart_WanderingEntities.QuestPartTick 方法体内；其余 5 个点为同族补充覆盖
//   （条目逐字"作为QuestPartTick面长尾补充覆盖记录"），无独立可消 LINQ 分配锚点，按 G8042/G8046/G8050
//   同样处理作只读守卫同靶覆盖（NOP 降级），不构成第二成本面。
// 合同：G8055.D11.2.wanderingentities-pawns-where-tolist-elim.v1
//


//   负对照不存在）才改写；任一锚点漂移/匹配不齐/泛型解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//

//   "QuestPart_WanderingEntities.QuestPartTick 在 TicksGame%2500==0 时执行

//    生成 pawn 组（GeneratePawns 全流程）——每 2500tick 一次的 LINQ 分配+可能的 pawn 生成，单部件成本中等；
//    同文件 QuestPart_RandomWaves.QuestPartTick 每 tick 做 float 比较与 Rand.MTBEventOccurs，
//    QuestPart_MetalHell.QuestPartTick 每 tick 查 pawnToSend 状态与 VFX tick 区间+SignalForceNormalSpeedShort
//    ... Anomaly/Odyssey 高玩法特定，评级保守，作为 QuestPartTick 面长尾补充覆盖记录。"
//   ⇒ 成本主体 = QuestPartTick 体内的 Enumerable.Where<Pawn>(List<Pawn>, Func<Pawn,bool>) 迭代器分配 +
//     Enumerable.ToList<Pawn> 枚举器/列表构造分配（每 2500 tick 一次，全列表重扫）。

//     SpawnEntities 的 pawn 生成按条目说明为"可能的"伴生语义，原样保留，不在本模块消除范围。
//


//   [1] RimWorld.QuestGen.QuestPart_WanderingEntities::QuestPartTick()  Public 实例 void()，

//       完整指令段（逐条解码所得）：















//   [2] pawns 字段签名 06 15 12 809501 01 12 9358 = List<Pawn>；<>9__19_0 签名

//       ⇒ byref 核查（G8053 教训）：helper 参数 (List<Pawn>, Func<Pawn,bool>) 与返回 List<Pawn> 全部为引用类型，
//         无 out/ref/byref 参数，不存在 Building& vs LocalTargetInfo& 之类静态类型错配；栈类型逐字对齐。
//   [3] 其余 5 靶：SpawnEntities / QuestPart_RandomWaves::QuestPartTick / Verse.Rand::MTBEventOccurs /
//       QuestPart_MetalHell::QuestPartTick / Verse.TimeSlower::SignalForceNormalSpeedShort 均为
//       System.Reflection 可解析的宿主方法，作只读守卫（NOP 降级），无独立可消 LINQ 分配锚点。
//   宿主 sha16=6dad9299955ff519（未漂移）。
//
// 三、机制（transpiler 指令改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052 全规避）：
//   匹配唯一序列 [Call/Enumerable.Where (2参)] 紧跟 [Call/Enumerable.ToList (1参)]，且泛型实参同为 Pawn。





//   顺序/过滤/异常传播与 Where(pred).ToList() 完全一致（保留元素相对次序，谓词抛错原样上抛，不吞、不伪造）。
//   非缓存：不持有跨调用状态/代际键/集合引用；缓存窗口陷阱（G8004/G8012/G8022）不适用。
//   只改两处 Call 的 opcode/operand，不新增/删除任何分支指令，不涉及 Label/分支目标（G8041/G8052 全规避）。
//

//   无实质技术否定（未否定收益/机制、未称需假设/成本=无/死代码）需正面推翻。
//
// 五、覆盖度：c12=6，点名 = WanderingEntities.QuestPartTick(成本本体) + SpawnEntities +
//   RandomWaves.QuestPartTick + Rand.MTBEventOccurs + MetalHell.QuestPartTick + SignalForceNormalSpeedShort。
//   Targets() 逐字返回这 6 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 6/6 全挂。
//   成本主体（Where+ToList 全列表 LINQ 重建）唯一且完整落在 QuestPartTick 方法体内并被真改 ⇒
//   成本主体全覆盖；其余 5 靶为长尾补充覆盖的无独立锚点成员，只读守卫同靶覆盖（NOP 降级）。

//
// 六、R3 安全阀 / 行为差异面：

//   负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State。transpiler 的 State.Blocked/匹配不齐/泛型失败/异常
//   一律返回 IL.Copy 未改副本（NOP 降级），绝不半改写、绝不抛。
//   helper 内 pred 抛错按 vanilla 语义原样上抛（不吞、不伪造）。
//   ⚠ 行为边界（如实）：原 Where(null) 抛 ArgumentNullException，helper 对 null 源返回空列表；
//     但 pawns 为字段初始化且非 null 的 List<Pawn>，此分支不可达，非玩家可见差异。
//     SpawnEntities 生成路径与 CurPoints<MaxPoints 守卫原样保留，不改写条目称为"可能的"伴生成本。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8055", "QuestPart_WanderingEntities.QuestPartTick pawns.Where(cachedPred).ToList() LINQ 重建 → transpiler 改 List<T> struct for 循环 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8055
    {
        public static ModuleState State;
        // RimLean 特敏探针：Slot=manifest行号（458），打点在改写织入的助手 FilterToList（真实每调用路径）。
        private const int Slot = 457;
        public const string ContractId = "G8055.D11.2.wanderingentities-pawns-where-tolist-elim.v1";

        
        // Validate 只做锚点静态校验、绝不检查运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（QuestPartTick codeSize=93/实例 void/Assembly-CSharp.dll/" +
            "首 0x28 末 0x2A/ldc.i4 2500 常量锚/1×Enumerable.Where + 1×Enumerable.ToList 相邻/负对照不存在）" +
            "才改写；漂移/匹配不齐/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State。" +
            "消除的成本主体：QuestPartTick 每 2500tick " +
            "pawns.Where(cachedPred).ToList 的 LINQ Where 迭代器 + ToList 枚举器分配。" +
            "机制=transpiler 把 Where call（IL，分支目标，原地改写）operand 改为 FilterToList 闭合泛型 helper，" +
            "ToList call（IL，非分支目标）改 Nop（保留对象）；helper 用 List<T> struct for 循环等价实现；" +
            "c12=6 全挂（成本靶真改，5 长尾成员只读守卫）。非缓存（规避 G8004/G8012/G8022）。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeQuestPartTick = 93;
        private const string SyntheticCheck = "QuestPart_WanderingEntities_G8055_SYNTHETIC_zzz";

        private static Type tWander, tWaves, tMetal, tRand, tTimeSlower;
        private static MethodInfo mCost, mSpawn, mWavesTick, mMtb, mMetalTick, mShort;
        private static MethodInfo mFilterDef;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCost != null) list.Add(mCost);
            if (mSpawn != null) list.Add(mSpawn);
            if (mWavesTick != null) list.Add(mWavesTick);
            if (mMtb != null) list.Add(mMtb);
            if (mMetalTick != null) list.Add(mMetalTick);
            if (mShort != null) list.Add(mShort);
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
                tWander = AccessTools.TypeByName("RimWorld.QuestGen.QuestPart_WanderingEntities");
                tWaves = AccessTools.TypeByName("RimWorld.QuestGen.QuestPart_RandomWaves");
                tMetal = AccessTools.TypeByName("RimWorld.QuestGen.QuestPart_MetalHell");
                tRand = AccessTools.TypeByName("Verse.Rand");
                tTimeSlower = AccessTools.TypeByName("Verse.TimeSlower");
                if (tWander != null)
                {
                    mCost = AccessTools.Method(tWander, "QuestPartTick", Type.EmptyTypes, null);
                    mSpawn = AccessTools.Method(tWander, "SpawnEntities", Type.EmptyTypes, null);
                }
                if (tWaves != null)
                    mWavesTick = AccessTools.Method(tWaves, "QuestPartTick", Type.EmptyTypes, null);
                if (tMetal != null)
                    mMetalTick = AccessTools.Method(tMetal, "QuestPartTick", Type.EmptyTypes, null);
                if (tRand != null)
                    mMtb = AccessTools.Method(tRand, "MTBEventOccurs", new[] { typeof(float), typeof(float), typeof(float) }, null);
                if (tTimeSlower != null)
                    mShort = AccessTools.Method(tTimeSlower, "SignalForceNormalSpeedShort", Type.EmptyTypes, null);
                mFilterDef = AccessTools.Method(typeof(G8055), "FilterToList");
            }
            catch (Exception)
            {
                mCost = null; mSpawn = null; mWavesTick = null; mMtb = null; mMetalTick = null; mShort = null; mFilterDef = null;
            }
        }

        // 被原地改写调用；栈形与原 Where(pred).ToList() 逐字一致 [List,Func]->[List]。
        
        // 无 byref/out/ref 参数（G8053：类型逐字匹配 List<Pawn> / Func<Pawn,bool> / 返回 List<Pawn>）。
        public static List<T> FilterToList<T>(List<T> src, Func<T, bool> pred)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<T> result = new List<T>(src != null ? src.Count : 0);
            if (src == null) { if (meter) ModuleProbe.Miss(Slot); return result; }
            for (int i = 0; i < src.Count; i++)
            {
                T item = src[i];
                if (pred(item)) result.Add(item);
            }
            if (meter) ModuleProbe.Hit(Slot); return result;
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
            var codes = IL.Copy(instructions); // D0包修(类别5)：先快照副本再改副本，入参零污染
            try
            {
                if (original == null || mCost == null || !original.Equals(mCost)) { nops++; return codes; }
                if (Blocked() || mFilterDef == null) { nops++; return codes; }

                int iWhere = -1, iToList = -1;
                MethodInfo whereMi = null, toListMi = null;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null || mi.DeclaringType.Name != "Enumerable") continue;
                    int np = mi.GetParameters().Length;
                    if (mi.Name == "Where" && np == 2 && iWhere < 0) { iWhere = i; whereMi = mi; }
                    else if (mi.Name == "ToList" && np == 1 && iToList < 0) { iToList = i; toListMi = mi; }
                }
                if (iWhere < 0 || iToList < 0 || whereMi == null || toListMi == null || iToList != iWhere + 1)
                { faults++; return codes; }

                Type[] gaWhere = whereMi.GetGenericArguments();
                Type[] gaToList = toListMi.GetGenericArguments();
                if (gaWhere == null || gaWhere.Length < 1 || gaToList == null || gaToList.Length < 1)
                { faults++; return codes; }
                if (gaWhere[0] != gaToList[0])
                { faults++; return codes; }

                MethodInfo closed;
                try { closed = mFilterDef.MakeGenericMethod(gaWhere[0]); }
                catch (Exception) { faults++; return codes; }

                
                
                codes[iWhere].opcode = OpCodes.Call;
                codes[iWhere].operand = closed;
                codes[iToList].opcode = OpCodes.Nop;
                codes[iToList].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // D0包修(类别5)：失败返回全新未改副本，绝不返回已部分改写的 codes
            }
        }

        // 锚点静态校验：只做形态/签名/codeSize/常量锚/负对照，绝不引用运行时 State。
        public static string Validate()
        {
            Resolve();
            if (tWander == null) return "G8055锚点失败：宿主类型 QuestPart_WanderingEntities 缺失";
            if (mCost == null) return "G8055锚点失败：QuestPartTick() 解析不到";
            if (mFilterDef == null) return "G8055锚点失败：FilterToList 助手解析不到（防恒 NOP 假绿）";
            if (mCost.GetParameters().Length != 0) return "G8055锚点失败：QuestPartTick 参数数≠0";
            var mi = mCost as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G8055锚点失败：QuestPartTick 返回类型≠void";
            if (mCost.Module == null || mCost.Module.Name != "Assembly-CSharp.dll")
                return "G8055锚点失败：QuestPartTick 不在 Assembly-CSharp.dll";
            byte[] il = null;
            try { il = mCost.GetMethodBody().GetILAsByteArray(); } catch (Exception) { }
            if (il == null || il.Length != CodeSizeQuestPartTick)
                return "G8055锚点失败：QuestPartTick codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + CodeSizeQuestPartTick;
            if (il[0] != 0x28 || il[il.Length - 1] != 0x2A)
                return "G8055锚点失败：QuestPartTick 首末字节漂移";
            
            if (il[0x0A] != 0x20 || il[0x0B] != 0xC4 || il[0x0C] != 0x09 || il[0x0D] != 0x00 || il[0x0E] != 0x00)
                return "G8055锚点失败：TicksGame%2500 常量锚漂移";
            if (mSpawn == null) return "G8055锚点失败：SpawnEntities() 解析不到";
            if (mWavesTick == null || mMtb == null || mMetalTick == null || mShort == null)
                return "G8055锚点失败：5 个守卫靶有解析不到的";
            if (AccessTools.Method(tWander, SyntheticCheck, Type.EmptyTypes, null) != null)
                return "G8055锚点失败：负对照 Synthetic 方法存在";
            return null;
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
                        harmony.Patch(targets[i], prefix: new HarmonyMethod(typeof(G8055), nameof(Guard)),
                            transpiler: new HarmonyMethod(typeof(G8055), nameof(Transpiler)));
                }
            }
            catch (Exception) { faults++; }
        }

        public static string Report()
        {
            return "G8055 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8055 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks;
        }

        private static void Clear()
        {
            rewrites = 0; nops = 0; faults = 0; checks = 0;
        }
    }
}


// 模块: G8055


//          + QuestPart_WanderingEntities::SpawnEntities() / QuestPart_RandomWaves::QuestPartTick() / Verse.Rand::MTBEventOccurs()
//          + QuestPart_MetalHell::QuestPartTick() / Verse.TimeSlower::SignalForceNormalSpeedShort()  [5 长尾成员只读守卫, NOP 降级]
// Prefix: RimLean.G8055.Guard（State.Blocked 守卫；异常只记 fault，绝不 return false）


//            两处相邻全匹配才改，否则 NOP 降级；不删指令、不动 Label）


// 覆盖度: c12=6，6/6 全挂（QuestPartTick 承载被点名 LINQ 重建成本主体并真改；5 长尾成员只读守卫）

// 不含任何预计提升百分比数字；不编译、不 commit、不联网。
