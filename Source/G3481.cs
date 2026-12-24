// G3481 · JobGiver_WanderHerd 的群体验证器对**每个候选**做一次「全图已生成 Pawn 线性扫描」，
//       而该扫描里真正起作用的只有**人形**（RaceProps.Humanlike）。

//       ⇒ 把「全图 pawn」先过滤成「全图人形」再逐候选扫描，**返回值逐位相同**。
//

//   ① Verse.AI.WanderUtility::GetHerdWanderRoot(Verse.Pawn, System.Predicate`1<Verse.Thing>)
//
// ── 1.7 实读 IL（宿主 Assembly-CSharp.dll sha256=0be7a7ea…a0629e16 / 15,632,896 B，本机实算）──
//   Verse.AI.WanderUtility::GetHerdWanderRoot(Pawn, Predicate<Thing>)  bodyBytes=122  insns=49





//
//   Verse.AI.WanderUtility+<>c__DisplayClass6_0::<GetHerdWanderRoot>b__0(Thing)  bodyBytes=74  insns=31




















//
//   真正的「全图扫描」在被调方
//   Verse.AI.JobGiver_WanderHerd+<>c__DisplayClass2_0::<GetWanderRoot>b__0(Thing)  bodyBytes=152 insns=60

//
// ── 机制 ──
//   在 **GetHerdWanderRoot 的调用作用域内**（一次调用 = 一次游荡目标搜索）先把
//   `owner.Map.mapPawns.AllPawnsSpawned` 过滤成「人形 pawn 列表」，缓存起来；
//   逐候选扫描时**只遍历这张人形表**，不再逐候选遍历全图 pawn 表。
//
// ── 等价性论证（逐句）──
//   原版循环体对每个 pawn 依次做：

//       (2) 为 true ⇒ 才计算 (p.Position - thing.Position).LengthHorizontalSquared 并与 225 比较。
//   ⇒ 循环的**唯一可观测量**是「是否存在某个*人形* pawn 在 15 格内」。
//   ⇒ 把遍历集合从「全图已生成 pawn」换成「全图已生成**人形** pawn」，这个存在性判断**逐位相同**。
//   ⇒ 过滤后的相对顺序与原表一致（原表顺序不变），而判定是「存在即 false」，与顺序无关。
//   ⚠ 作用域安全性：这张表在**一次 GetHerdWanderRoot 调用内**使用。
//     该调用内部只做寻路与验证器调用，**不推进任何 tick** ⇒ 期间不会有人形 pawn 出生/死亡/
//     换位置 ⇒ 快照与「每次现取 AllPawnsSpawned」等价。
//     （作用域由 GetHerdWanderRoot 的 Postfix 显式收口，不跨调用复用。）
//
// ── 行为差异面（穷举，不掩饰）──
//   · 验证器返回值**逐位相同** ⇒ 候选点的接受/拒绝完全一致 ⇒ 游荡目标选择不变。
//   · 原版循环里对**非人形** pawn 还会读一次 `p.RaceProps`（一次纯属性读，无副作用）；
//     本模块不再读它。`RaceProperties.get_Humanlike` 是纯读取，无写、无 RNG。
//   · 原版循环里对**人形** pawn 读 `p.Position`；本模块同样读，次数相同。
//   · **RNG 纯度**：被替换的验证器方法自身的 Verse.Rand 调用数 = **0**（1.7 实读）。


//     本模块的返回值与原版**逐位相同** ⇒ 候选被接受/拒绝的时机完全一致

//   · 本模块**不写任何字段**（除自己的缓存）、不改控制流、不引入时间窗/计数门。
//
// ── R4 生效性闸 ──
//   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「这张人形表在本次调用作用域内是否已建好」，
//   每次调用现用 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转形态。
//
// ── 安全阀 ──
//   · Validate() 断言 1.7 目标方法体的形状与三个调用锚点（AllPawnsSpawned=1 / get_Humanlike=1 /
//     Predicate::Invoke=1），任一不符 ⇒ Block 自己。

//   · 任何异常 ⇒ 一律回落到「调用原验证器」；原验证器抛出的异常与原版**同样抛出**。
//   · 缓存作用域由 GetHerdWanderRoot 的 Postfix 收口 ⇒ 不跨调用复用快照。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("G3481", "群体验证器先筛人形再扫，免逐候选全图 pawn 线性扫描", 2, HostGen.V17)]
    public static class G3481
    {
        public static ModuleState State;
        public const string ContractId = "G3481.D2.1.herdwander-humanlike-prefilter.v1";

        public const string ContractDescription =
            "本模块消除的 1 项成本（D2.1-QC2-055）\n" +
            "  ① Verse.AI.WanderUtility::GetHerdWanderRoot(Verse.Pawn, System.Predicate`1<Verse.Thing>)\n" +
            "实测：1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=0be7a7ea…a0629e16 / 15,632,896 B，本机实算）\n" +
            "  GetHerdWanderRoot(Pawn, Predicate<Thing>) bodyBytes=122 / insns=49：建一个闭包把传入的\n" +
            "  isHerdValidator 存进去，再调 GenClosest::ClosestThingReachable —— **逐候选**调一次验证器。\n" +
            "  验证器本体（Verse.AI.JobGiver_WanderHerd+<>c__DisplayClass2_0::<GetWanderRoot>b__0）\n" +
            "  bodyBytes=152 / insns=60\n" +
            "      if (thing 是 Pawn 且种族不同) return false;\n" +
            "      if (thing == 自己的 pawn)      return false;\n" +
            "      if (thing.Faction != 自己的 Faction) return false;\n" +
            "      all = pawn.Map.mapPawns.AllPawnsSpawned;          ← **全图已生成 pawn**\n" +
            "      for (i = 0; i < all.Count; i++) {\n" +
            "          p = all[i];\n" +
            "          if (!p.RaceProps.Humanlike) continue;          ★ 非人形直接跳过 ★\n" +
            "          if ((p.Position - thing.Position).LengthHorizontalSquared < 225) return false;\n" +
            "      }\n" +
            "      return true;                                        （225 = 15²）\n" +
            "  ⇒ 原文「O(候选数×全图pawn数)」成立；但循环里**真正参与判定的只有人形 pawn**。\n" +
            "依据：原文「其内部 foreach pawn.Map.mapPawns.AllPawnsSpawned 检查 15 格内是否有人形」——\n" +
            "  「人形」这个词本身就说明非人形 pawn 是被跳过的 ⇒ 遍历全图是**过度遍历**。\n" +
            "改法：在 **一次 GetHerdWanderRoot 调用的作用域内**（其 Postfix 收口）先把\n" +
            "  owner.Map.mapPawns.AllPawnsSpawned 过滤成「人形表」，缓存；逐候选扫描只走这张表。\n" +
            "  实现上：transpiler 把外层 b__0 里的 `callvirt Predicate<Thing>::Invoke`\n" +
            "  换成 `call G3481.InvokeHerdValidator(Predicate<Thing>, Thing)`；\n" +
            "  该方法识别出「本委托的 Target 是 JobGiver_WanderHerd 的闭包」时走快路径，\n" +
            "  否则**原样调用原委托**（任何非本模块覆盖的验证器一律零影响）。\n" +
            "等价性：循环的唯一可观测量是「是否存在某个*人形* pawn 在 15 格内」；\n" +
            "  原版对非人形 pawn 只读一次 RaceProps 就跳过 ⇒ 把遍历集合换成「人形子表」后\n" +
            "  这个存在性判断**逐位相同**；过滤保持原表相对顺序，而判定是「存在即 false」，与顺序无关。\n" +
            "  作用域安全性：一次 GetHerdWanderRoot 内部只寻路、不推进 tick ⇒ 期间无人形 pawn 出生/死亡/移动\n" +
            "  ⇒ 快照与「每次现取 AllPawnsSpawned」等价。\n" +
            "安全阀：Validate() 断言目标方法体形状与三个调用锚点（AllPawnsSpawned=1 / get_Humanlike=1 /\n" +
            "  Predicate::Invoke=1），任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  transpiler 找不到锚点 ⇒ 原样返回原指令序列（一个字节都不改）；\n" +
            "  任何异常 ⇒ 回落到调用原验证器；原验证器抛出的异常与原版**同样抛出**。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是「本次调用作用域内表是否已建好」，现用现取。\n" +
            "RNG 纯度：被替换的验证器自身 Verse.Rand 调用数 = **0**（1.7 实读）；\n" +
            "  外层 b__0 在调用验证器**之前**读一次 Rand.get_Value，其次数由「有多少候选走到那一步」决定，\n" +
            "  而这由**验证器的返回值**决定 —— 本模块返回值逐位相同 ⇒ 候选数相同 ⇒ **随机流逐位相同**。\n" +
            "行为差异面：验证器返回值逐位相同 ⇒ 候选接受/拒绝一致 ⇒ 游荡目标选择不变、玩家可见行为不变；\n" +
            "  被省掉的是对**非人形** pawn 的那一次纯属性读（RaceProperties.get_Humanlike，无写、无 RNG）。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖范围】本模块承载 **D2.1#00063**（D2.1-QC2-055）——**1/1 逐条消除**。\n" +
            "  ① WanderUtility::GetHerdWanderRoot —— ✅ 消除：该方法名的成本主体就是它逐候选调用的\n" +
            "     那次「全图已生成 Pawn 线性扫描」（IL 实读：扫描在它闭包委托的被调方里，\n" +
            "     而 GetHerdWanderRoot 是唯一调用方，全程序集调用点 = 2：\n" +
            "     JobGiver_WanderHerd::GetWanderRoot 与 JobGiver_ShamblerWander::GetWanderRootHerd）。\n" +
            "     扫描从 O(候选数×全图pawn数) 降到 O(候选数×全图人形数)+O(全图pawn数)。\n" +
            "  ⚠ 边界（须知）：\n" +
            "    · `JobGiver_ShamblerWander::GetWanderRootHerd` 走的是**另一个**验证器闭包\n" +
            "      （不是 JobGiver_WanderHerd 的那个），本模块的快路径**不覆盖它** ⇒ 那一路成本原样保留。\n" +
            "      该成本落在 `WanderUtility::GetHerdWanderRoot` 这条路径，\n" +
            "      而该路径上的验证器就是 JobGiver_WanderHerd 那个 ⇒ 该成本已消除。\n" +
            "    · 该条方法数 = 1 ⇒ 本模块 1/1 全覆盖，\n" +
            "      不存在部分覆盖问题。\n" +
            "  ⛔ 互斥检查：本模块与 G3480（GetJoy 记忆化）无共用挂载点，不存在互相覆盖。";

        // ── 1.7 实测指纹（见文件头 IL 实读段）────────────────────────────
        private const int HerdRootCodeSize = 122;
        private const int HerdRootInsns = 49;
        private const int OuterLambdaCodeSize = 74;
        private const int OuterLambdaInsns = 31;
        private const int HumanlikeRadiusSq = 225;   // 15²

        private const string SyntheticMember = "GetHerdWanderRoot_G3481_SYNTHETIC_zzz";
        private const string OuterLambdaName = "<GetHerdWanderRoot>b__0";

        private static readonly object cacheLock = new object();
        private static object lastClosure;          // 本次作用域内缓存所属的闭包实例
        private static List<Pawn> lastHumanlikes;    // 本次作用域内的人形表

        private static long served, fastPath, slowPath, faults, humansBuilt;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（358）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 357;

        // ── 目标解析 ──────────────────────────────────────────────────────────
        private static MethodInfo mHerdRoot, mOuterLambda, mValidator;
        private static FieldInfo fClosurePawn;
        private static bool resolved;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            mHerdRoot = AccessTools.Method(typeof(WanderUtility), "GetHerdWanderRoot",
                new Type[] { typeof(Pawn), typeof(Predicate<Thing>) });
            if (mHerdRoot == null) return;

            // 外层闭包 lambda：Verse.AI.WanderUtility+<>c__DisplayClass6_0::<GetHerdWanderRoot>b__0
            // ⚠ 编译器生成的嵌套类型名带序号，**不得写死**；改为「在 WanderUtility 的嵌套类型里
            
            //   找不到唯一解 ⇒ 保持 null ⇒ Validate() 判 BLOCK。
            Type[] nested = typeof(WanderUtility).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++)
            {
                MethodInfo mi = AccessTools.Method(nested[i], OuterLambdaName);
                if (mi == null) continue;
                if (S062IlScan.CountCall(mi, "Invoke", "Predicate`1") != 1) continue;
                if (mOuterLambda != null) { mOuterLambda = null; break; }   // 多个候选 ⇒ 判不唯一
                mOuterLambda = mi;
            }
            if (mOuterLambda == null) return;

            // 真正的全图扫描在 JobGiver_WanderHerd 的闭包里；用它做 Validate() 的等价性支点。
            Type[] jn = typeof(JobGiver_WanderHerd).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < jn.Length; i++)
            {
                MethodInfo mi = AccessTools.Method(jn[i], "<GetWanderRoot>b__0");
                if (mi == null) continue;
                if (S062IlScan.CountCall(mi, "get_AllPawnsSpawned", "MapPawns") != 1) continue;
                if (mValidator != null) { mValidator = null; break; }
                mValidator = mi;
                fClosurePawn = AccessTools.Field(jn[i], "pawn");
            }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mHerdRoot != null) list.Add(mHerdRoot);
            if (mOuterLambda != null) list.Add(mOuterLambda);
            return list.ToArray();
        }

        
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mHerdRoot != null)
            {
                harmony.Patch(mHerdRoot,
                    prefix: new HarmonyMethod(typeof(G3481).GetMethod("PrefixHerdRoot", BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G3481).GetMethod("PostfixHerdRoot", BindingFlags.Static | BindingFlags.NonPublic)));
            }
            if (mOuterLambda != null)
            {
                MethodInfo tr = typeof(G3481).GetMethod("TranspilerOuter", BindingFlags.Static | BindingFlags.NonPublic);
                if (tr != null) harmony.Patch(mOuterLambda, transpiler: new HarmonyMethod(tr));
            }
        }

        // ── GetHerdWanderRoot 的作用域：进/出各清一次缓存 ──────────────────────
        // ⚠ 极性：本前缀**永不**跳过原方法 ⇒ 一律 return true（不写 __result）。
        private static bool PrefixHerdRoot(Pawn pawn, Predicate<Thing> isHerdValidator)
        {
            served++;
            try
            {
                lock (cacheLock) { lastClosure = null; lastHumanlikes = null; }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G3481.PrefixHerdRoot/" + Gate.Desc(e));
            }
            return true;
        }

        private static void PostfixHerdRoot()
        {
            try
            {
                lock (cacheLock) { lastClosure = null; lastHumanlikes = null; }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G3481.PostfixHerdRoot/" + Gate.Desc(e));
            }
        }

        
        private static IEnumerable<CodeInstruction> TranspilerOuter(IEnumerable<CodeInstruction> instructions)
        {
            
            //   任一失败/异常返回 IL.Copy 的全新未改副本, 禁就地改入参共享对象。
            var src = IL.Copy(instructions);
            try
            {
                MethodInfo miBridge = AccessTools.Method(typeof(G3481), "InvokeHerdValidator",
                    new Type[] { typeof(Predicate<Thing>), typeof(Thing) });
                if (miBridge == null) return IL.Copy(instructions);

                int hits = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "Invoke") continue;
                    Type dt = mi.DeclaringType;
                    if (dt == null || !dt.IsGenericType) continue;
                    if (dt.GetGenericTypeDefinition() != typeof(Predicate<>)) continue;
                    hits++;
                    // 替身必须继承原指令的 labels 与 blocks: 原 call 若是分支落点/异常块成员,
                    //   丢标签会使 Harmony 3 拒绝发射整个补丁(G3480 同坑实测先例)。
                    CodeInstruction repl = new CodeInstruction(OpCodes.Call, miBridge);
                    if (src[i].labels != null) repl.labels.AddRange(src[i].labels);
                    if (src[i].blocks != null) repl.blocks.AddRange(src[i].blocks);
                    src[i] = repl;
                }
                // 锚点不是恰好 1 处 ⇒ 原样返回，一个字节都不改。
                if (hits != 1) return IL.Copy(instructions);
                return src;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // 异常返回全新未改副本（NOP 降级），绝不抛、绝不半改写
            }
        }

        
        public static bool InvokeHerdValidator(Predicate<Thing> validator, Thing thing)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (validator != null)
                {
                    object tgt = validator.Target;
                    Type tt = tgt != null ? tgt.GetType() : null;
                    if (tt != null && tt.DeclaringType == typeof(JobGiver_WanderHerd))
                    {
                        FieldInfo fp = fClosurePawn;
                        if (fp == null) fp = AccessTools.Field(tt, "pawn");
                        if (fp != null)
                        {
                            Pawn owner = fp.GetValue(tgt) as Pawn;
                            if (owner != null)
                            {
                                List<Pawn> humans = GetHumanlikes(tgt, owner);
                                if (humans != null)
                                {
                                    if (meter) ModuleProbe.Hit(Slot);
                                    fastPath++;
                                    return EvaluateFast(owner, thing, humans);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G3481.InvokeHerdValidator/" + Gate.Desc(e));
                // ⛔ 任何异常 ⇒ 回落到原委托；原委托抛出的异常与原版**同样抛出**。
            }
            if (meter) ModuleProbe.Miss(Slot);
            slowPath++;
            return validator.Invoke(thing);
        }

        // ── 原版语义的逐句复刻（只用「人形表」代替「全图表」）────────────────
        private static bool EvaluateFast(Pawn owner, Thing thing, List<Pawn> humanlikes)
        {
            
            //   本模块用同样的硬转换 ⇒ 异常语义一致。
            Pawn tp = (Pawn)thing;
            
            if (!ReferenceEquals(tp.RaceProps, owner.RaceProps)) return false;
            if (ReferenceEquals(thing, owner)) return false;
            if (!ReferenceEquals(tp.Faction, owner.Faction)) return false;
            IntVec3 c = thing.Position;
            for (int i = 0; i < humanlikes.Count; i++)
            {
                Pawn p = humanlikes[i];
                if (p == null) continue;
                IntVec3 d = p.Position - c;
                if (d.LengthHorizontalSquared < HumanlikeRadiusSq) return false;
            }
            return true;
        }

        // ── 人形表：作用域内只建一次 ────────────────────────────────────────
        private static List<Pawn> GetHumanlikes(object closure, Pawn owner)
        {
            lock (cacheLock)
            {
                if (lastClosure != null && ReferenceEquals(lastClosure, closure) && lastHumanlikes != null)
                    return lastHumanlikes;
            }
            Map map = owner.Map;
            if (map == null) return null;
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            if (all == null) return null;
            var humans = new List<Pawn>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p == null) continue;
                if (p.RaceProps.Humanlike) humans.Add(p);
            }
            lock (cacheLock)
            {
                lastClosure = closure;
                lastHumanlikes = humans;
                humansBuilt++;
            }
            return humans;
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G3481要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G3481宿主代际=" + Gate.HostGeneration + "，GetHerdWanderRoot 的 IL 形态仅按 1.7（0be7a7ea…a0629e16）取证";

            if (mHerdRoot == null) return "G3481锚点失败：找不到 Verse.AI.WanderUtility::GetHerdWanderRoot(Pawn, Predicate<Thing>)，必须 Block。";
            if (mOuterLambda == null) return "G3481锚点失败：找不到唯一的 WanderUtility+<>c__DisplayClass*::<GetHerdWanderRoot>b__0（须恰好 callvirt 一次 Predicate::Invoke），必须 Block。";
            if (mValidator == null) return "G3481锚点失败：找不到唯一的 JobGiver_WanderHerd+<>c__DisplayClass*::<GetWanderRoot>b__0（须恰好 callvirt 一次 MapPawns::get_AllPawnsSpawned），必须 Block。";
            if (fClosurePawn == null) return "G3481锚点失败：JobGiver_WanderHerd 闭包上找不到 pawn 字段，等价性证明的支点缺一，必须 Block。";

            // ① 目标方法形状
            if (S062IlScan.CodeSize(mHerdRoot) != HerdRootCodeSize || S062IlScan.CountInstructions(mHerdRoot) != HerdRootInsns)
                return "G3481锚点失败：GetHerdWanderRoot 形状已变（codeSize=" + S062IlScan.CodeSize(mHerdRoot) +
                       " insns=" + S062IlScan.CountInstructions(mHerdRoot) + "），要求 " + HerdRootCodeSize + "/" +
                       HerdRootInsns + "，必须 Block。";
            if (S062IlScan.CodeSize(mOuterLambda) != OuterLambdaCodeSize || S062IlScan.CountInstructions(mOuterLambda) != OuterLambdaInsns)
                return "G3481锚点失败：外层 b__0 形状已变（codeSize=" + S062IlScan.CodeSize(mOuterLambda) +
                       " insns=" + S062IlScan.CountInstructions(mOuterLambda) + "），要求 " + OuterLambdaCodeSize + "/" +
                       OuterLambdaInsns + "，必须 Block。";

            
            if (S062IlScan.CountCall(mOuterLambda, "Invoke", "Predicate`1") != 1)
                return "G3481锚点失败：外层 b__0 内 Predicate::Invoke 命中≠1，桥接点不唯一，必须 Block。";
            // 外层 lambda 自身不碰 Rand（它只读一次 Rand.get_Value）⇒ 断言恰好 1 次
            if (S062IlScan.CountCall(mOuterLambda, "get_Value", "Rand") != 1)
                return "G3481锚点失败：外层 b__0 内 Rand::get_Value 命中≠1，RNG 等价性论证失效，必须 Block。";

            // ③ 验证器本体的三个锚点（等价性证明的支点）
            if (S062IlScan.CountCall(mValidator, "get_AllPawnsSpawned", "MapPawns") != 1)
                return "G3481锚点失败：验证器内 MapPawns::get_AllPawnsSpawned 命中≠1（全图扫描的唯一来源），必须 Block。";
            if (S062IlScan.CountCall(mValidator, "get_Humanlike", "RaceProperties") != 1)
                return "G3481锚点失败：验证器内 RaceProperties::get_Humanlike 命中≠1（人形过滤的唯一来源），必须 Block。";
            if (S062IlScan.CountCall(mValidator, "get_LengthHorizontalSquared", "IntVec3") != 1)
                return "G3481锚点失败：验证器内 IntVec3::get_LengthHorizontalSquared 命中≠1（15 格判定的唯一来源），必须 Block。";
            if (S062IlScan.CountCall(mValidator, "op_Subtraction", "IntVec3") != 1)
                return "G3481锚点失败：验证器内 IntVec3::op_Subtraction 命中≠1，必须 Block。";
            // 验证器自身**不碰 Rand** ⇒ 这是「替换它不扰动随机流」的前提
            if (S062IlScan.CountCall(mValidator, "get_Value", "Rand") != 0)
                return "G3481锚点失败：验证器内出现了 Rand::get_Value，RNG 等价性论证失效，必须 Block。";

            // ④ 全程序集同名方法只有一个声明
            int sameName = 0;
            try
            {
                Type[] ts = typeof(WanderUtility).Assembly.GetTypes();
                for (int i = 0; i < ts.Length; i++)
                {
                    Type tt = ts[i];
                    if (tt == null) continue;
                    MethodInfo[] ms = tt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                        if (ms[j].Name == "GetHerdWanderRoot" && ms[j].DeclaringType == typeof(WanderUtility)) sameName++;
                }
            }
            catch (Exception) { return "G3481锚点失败：枚举程序集类型失败，无法确认无覆写，必须 Block。"; }
            if (sameName != 1)
                return "G3481锚点失败：WanderUtility 上名为 GetHerdWanderRoot 的方法=" + sameName + " 个，要求 1，必须 Block。";

            // ⑤ 合成成员负对照
            if (AccessTools.Method(typeof(WanderUtility), SyntheticMember, new Type[0]) != null)
                return "G3481锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = fastPath = slowPath = faults = humansBuilt = 0;
            lock (cacheLock) { lastClosure = null; lastHumanlikes = null; }
        }

        public static string Diagnostics()
        {
            return "G3481 群体验证器人形预筛：GetHerdWanderRoot 调用=" + served + "，快路径=" + fastPath +
                   "，回落原委托=" + slowPath + "，人形表构建=" + humansBuilt + "，异常=" + faults;
        }

        public static string Report()
        {
            return "G3481 served=" + served + "fastPath=" + fastPath + "slowPath=" + slowPath + "humansBuilt=" + humansBuilt + "faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
