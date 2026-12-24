// G2440 · 集体 GoHere 拖拽：逐 pawn 径向搜索里的 dests.Contains 线性查重 → HashSet 镜像（O(pawns²·格) → O(pawns·格)）

// 合同：G2440.D9.5.multipawn-dests-contains-hashset.v1
//

// 「对每个选中pawn调RCellFinder.BestOrderedGotoDestNear(root,pawn,predicate)，后者IsGoodDest失败后沿GenRadial
//   径向逐格搜索上限30格半径（NumCellsInRadius(30f)≈2800格，公式πr²级），每格调IsGoodDestinationFor+
//   pawnDestinationReservationManager.CanReserve+searcher.CanReach（Deadly危险级可达检查）+GetThingList同类pawn检查；
//   **集体决策谓词CanGoTo内dests.Contains(c)为List线性查找使总复杂度接近O(pawns×扫描格×pawns)**」
//
// ══ 二、成本路径与覆盖边界 ══
// ── 成本路径：成本发生在「多选右键拖拽集体 GoHere → ProcessInputEvents / FinalizeInteraction →
//    RecomputeDestinations → RCellFinder.BestOrderedGotoDestNear → 逐格谓词 CanGoTo」这条路径上。
//    ⇒ 本模块挂在**谓词本体**与其**唯一的写点**上，不挂方法名。
// ── 覆盖边界：该优化条目共点名 **9** 条路径，本模块**只消掉其中「dests.Contains 线性查重」这一段复杂度因子**。
//    ⇒ 其余 8 条（RecomputeDestinations 的整体重算 / FinalizeInteraction 的再算一遍 / BestOrderedGotoDestNear 的
//      径向搜索本体 / GenRadial.NumCellsInRadius / RCellFinder.IsGoodDestinationFor / GridsUtility.GetThingList /
//      MechanitorUtility.InMechanitorCommandRange / IssueGotoJobs / PawnRenderer.RenderPawnAt 的每帧重绘）**全部仍在**。
//    ⇒ 本模块只覆盖这一段，不宣称整条优化已完成。
// ── 安全阀：形态/指令数/IL 计数任一不符、代际不符、负对照解析到了 ⇒ Validate() 返回非 null ⇒ Block 自己。
//
// ══ 三、机制与其等价性（1.7 IL 实读钉死）══

//   宿主程序集与 Harmony 依赖均为 1.7 实测的当前版本（0Harmony.dll 3.0.0.0）。
//   ▓ 谓词本体 `RimWorld.MultiPawnGotoController::<RecomputeDestinations>g__CanGoTo|27_0(Pawn,IntVec3)`（**21 条指令**）：







//   ▓ 谓词的**调用频次**：`RimWorld.RCellFinder::BestOrderedGotoDestNear(IntVec3,Pawn,Predicate`1,Boolean)`（76 条指令）实测：


//       ⇒ **谓词每格调一次** ⇒ 单个 pawn 最多 ~2800 次谓词调用。
//   ▓ 写点 `RimWorld.MultiPawnGotoController::RecomputeDestinations()`（**119 条指令**）里 dests 只被写两处：


//   ⇒ **原复杂度**：pawns × ~2800 格 × O(pawns) 次 IntVec3 相等比较。
//      200 人规模 ⇒ 上界约 200×2800×200 ≈ 1.1 亿次比较。
//
//   ▓ 机制：维护一份 `dests` 的 **HashSet<IntVec3> 镜像**。
//     ① 写点转译器：在**两处** set_Item 之后各插入一次 `RebuildMirror(controller)`（把 dests 当前内容整份灌进 HashSet）。
//        重建代价 O(pawns)，每 pawn 一次 ⇒ 合计 O(pawns²) ≈ 4 万次（200 人），
//        与原来的 ~1.1 亿次相比是**两个数量级**的下降。
//     ② 谓词转译器：把 `List<IntVec3>::Contains` 换成 `G2440.DestsContains(controller, cell)`（读镜像的 HashSet）。
//
//   ★ 等价性三证（缺一不可）：
//   ① 等价关系一致：`Verse.IntVec3::Equals(IntVec3)` 实读逐字段比较 **x / z / y**；
//      `Verse.IntVec3::GetHashCode()` 实读把 **x / y / z** 三者都混进哈希；
//      `List<IntVec3>.Contains` 走 `EqualityComparer<IntVec3>.Default`（无论 IntVec3 是否实现 IEquatable<IntVec3>，
//      都会落到同一个 `Equals(IntVec3)`）；
//      ⇒ **HashSet<IntVec3> 的成员关系 ≡ List<IntVec3>.Contains 的成员关系**（等值 ⇒ 同哈希，无矛盾）。
//   ② 镜像始终新鲜：dests 在谓词被调用的整个窗口内**只有那两处写**，而两处写之后都立刻重建镜像
//      ⇒ 每次谓词调用看到的镜像成员集合 ≡ 当刻 dests 的成员集合。
//   ③ 判定结果不变：谓词的唯一分支条件就是这个 Contains 的布尔值 ⇒ **每个候选格的接受/拒绝结果逐位相同**。
//   ⇒ **玩家看到的选点结果、pawn 的目的地、拖拽预览全部不变**；变的只是内部查找结构。
//
// ══ 四、行为差异面 ══
//   **无玩家可见差异**：谓词返回值逐位相同 ⇒ BestOrderedGotoDestNear 选出的格子相同 ⇒ 每个 pawn 的目的地相同 ⇒
//   拖拽集结点、幽灵预览、松手下发的 Goto Job 全部相同。
//   ⚠ 唯一差别是**内部数据结构与查找代价**：dests 的成员判断从 O(pawns) 线性扫描改为 O(1) 哈希查找。
//   ⚠ 内存代价：每个控制器多留一份 HashSet<IntVec3>（200 人规模约 200×28 B ≈ 5.6 KB），随控制器一起回收。
//   ⚠ 静态槽 `mirrorOwner` 保留最后一个控制器的引用 ⇒ 一个极小的强引用保留；`Clear()` 会释放它。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2440", "集体 GoHere 拖拽的 dests.Contains 线性查重改为 HashSet 镜像", 2, HostGen.V17)]
    public static class G2440
    {
        public static ModuleState State;
        private const int Slot = 340;
        public const string ContractId = "G2440.D9.5.multipawn-dests-contains-hashset.v1";

        public static string ContractDescription =
        "\n" +
            "本模块针对多选右键拖拽集体 GoHere 的逐格谓词，消除其中「dests.Contains 线性查重」这一段复杂度成本\n" +
            "（该优化条目共点名 9 条路径，本模块只覆盖这一段，其余见下方覆盖边界）。\n" +
            "多选右键拖拽集体 GoHere 时，游戏要为每个选中的 pawn 沿半径 30 格的螺旋逐格找一个可落脚点，\n" +
            "每个候选格都要问一次「这个格是不是已经被别的 pawn 占了」——问法是对一个 IntVec3 列表做**线性**查找。\n" +
            "1.7 IL 实读（宿主程序集 RimWorld 1.7）\n" +
            "  谓词本体 MultiPawnGotoController::<RecomputeDestinations>g__CanGoTo|27_0（21 条指令）第 3 条指令就是\n" +
            "  callvirt List<IntVec3>::Contains；BestOrderedGotoDestNear 实读按 GenRadial::NumCellsInRadius(30f)\n" +
            "  的格数**逐格**调谓词（≈2800 格/pawn）⇒ 总复杂度 O(pawns×扫描格×pawns)，200 人规模上界约 1.1 亿次比较。\n" +
            "机制：给 dests 维护一份 HashSet<IntVec3> 镜像。写点（dests 只被写两处：预填 Invalid 与逐 pawn 回填）\n" +
            "  转译器在每次写之后重建镜像（O(pawns)/次，合计 O(pawns²)）；谓词转译器把 Contains 换成读镜像的 O(1) 查找。\n" +
            "等价性三证：① IntVec3::Equals(IntVec3) 逐字段比较 x/z/y，GetHashCode 把 x/y/z 都混进哈希 ⇒\n" +
            "  HashSet<IntVec3> 的成员关系 ≡ List<IntVec3>.Contains 的成员关系；② 谓词调用窗口内 dests 只有那两处写、\n" +
            "  两处写后都立刻重建 ⇒ 镜像成员集合恒等于当刻 dests 的成员集合；③ 谓词的唯一分支条件就是这个布尔值\n" +
            "  ⇒ 每个候选格的接受/拒绝结果逐位相同。\n" +
            "⇒ **玩家可见结果完全不变**：选点、pawn 目的地、拖拽预览、松手下发的 Job 都一样；变的只是内部查找结构。\n" +
            "安全阀：形态/指令数/IL 计数任一不符、代际不符、负对照解析到了 ⇒ Validate 返回非 null ⇒ Block 自己；\n" +
            "  转译器匹配数 ≠ 1（谓词）/ ≠ 2（写点）时**原样放行**（不改写任何 IL）并 Block 模块。\n" +
            "⚠ 覆盖边界：该优化条目共点名 9 条路径，本模块**只消掉其中「dests.Contains 线性查重」这一段**；\n" +
            "  其余 8 条（RecomputeDestinations 整体重算 / FinalizeInteraction 再算一遍 / BestOrderedGotoDestNear 径向搜索本体 /\n" +
            "  GenRadial.NumCellsInRadius / RCellFinder.IsGoodDestinationFor / GridsUtility.GetThingList /\n" +
            "  MechanitorUtility.InMechanitorCommandRange / MultiPawnGotoController.IssueGotoJobs / PawnRenderer.RenderPawnAt 每帧重绘）\n" +
            "  **全部仍在**，本模块没有消除它们的单次成本。\n" +
            "  ⇒ 本模块只覆盖上述一段，不宣称整条优化已完成。\n" +
            "挂载点：MultiPawnGotoController::<RecomputeDestinations>g__CanGoTo|27_0（谓词，Contains→镜像查找）\n" +
            "      + MultiPawnGotoController::RecomputeDestinations（两处 dests 写点后重建镜像）。\n" +
            "⚠ 行为差异：无玩家可见差异；内部由 O(pawns) 线性扫描改为 O(1) 哈希查找，另留一份 HashSet 内存。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2440.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long rewrites, lookups, rebuilds, faults;

        
        private const int CanGoToInsns = 21;
        private const int RecomputeInsns = 119;
        private const int ContainsCalls = 1;
        private const int SetItemCalls = 2;

        // ── 镜像 ────────────────────────────────────────────────
        private static readonly HashSet<IntVec3> mirror = new HashSet<IntVec3>();
        private static RimWorld.MultiPawnGotoController mirrorOwner;

        private static Type ctrlType;
        private static MethodInfo mCanGoTo, mRecompute, mDestsContains, mRebuildMirror;
        private static FieldInfo fDests;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mCanGoTo != null) list.Add(mCanGoTo);
            if (mRecompute != null) list.Add(mRecompute);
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
                ctrlType = AccessTools.TypeByName("RimWorld.MultiPawnGotoController");
                if (ctrlType != null)
                {
                    foreach (MethodInfo mi in ctrlType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (mi.Name == "RecomputeDestinations" && mi.GetParameters().Length == 0) { mRecompute = mi; break; }
                    }
                    foreach (MethodInfo mi in ctrlType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (mi.Name.Contains("g__CanGoTo") && mi.GetParameters().Length == 2) { mCanGoTo = mi; break; }
                    }
                    fDests = ctrlType.GetField("dests", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }
                mDestsContains = typeof(G2440).GetMethod("DestsContains",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(RimWorld.MultiPawnGotoController), typeof(IntVec3) }, null);
                mRebuildMirror = typeof(G2440).GetMethod("RebuildMirror",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(RimWorld.MultiPawnGotoController) }, null);
            }
            catch (Exception)
            {
                ctrlType = null; mCanGoTo = null; mRecompute = null; fDests = null;
                mDestsContains = null; mRebuildMirror = null;
            }
        }

        /// <summary>把 dests 的当前成员整份灌进镜像（写点之后调用）。</summary>
        public static void RebuildMirror(RimWorld.MultiPawnGotoController controller)
        {
            try
            {
                if (controller == null) return;
                List<IntVec3> dests = null;
                if (fDests != null) dests = fDests.GetValue(controller) as List<IntVec3>;
                if (dests == null) { mirrorOwner = null; mirror.Clear(); return; }
                // 先在临时表内灌满，成功后才提交 mirrorOwner：填表失败不把残缺镜像当新鲜
                List<IntVec3> rebuilt = new List<IntVec3>(dests.Count);
                for (int i = 0; i < dests.Count; i++) rebuilt.Add(dests[i]);
                mirror.Clear();
                mirror.UnionWith(rebuilt);
                mirrorOwner = controller;
                rebuilds++;
            }
            catch (Exception) { faults++; mirrorOwner = null; mirror.Clear(); }
        }

        /// <summary>镜像上的成员判断（替身：List&lt;IntVec3&gt;.Contains）。</summary>
        public static bool DestsContains(RimWorld.MultiPawnGotoController controller, IntVec3 cell)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (controller == null) { if (meter) ModuleProbe.Fallback(Slot); return false; }
                if (!ReferenceEquals(mirrorOwner, controller)) RebuildMirror(controller);
                lookups++;
                if (meter) ModuleProbe.Hit(Slot);
                return mirror.Contains(cell);
            }
            catch (Exception) { faults++; return false; }
        }

        // ── Transpiler：一个方法按靶分派（谓词 / 写点各一条规则）──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase __originalMethod, IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            Resolve();
            if (State != null && State.Blocked) return body;              // 运行时降级门
            if (mCanGoTo == null || mRecompute == null || mDestsContains == null || mRebuildMirror == null)
                return body;

            if (ReferenceEquals(__originalMethod, mCanGoTo)) return TranspilePredicate(body);
            if (ReferenceEquals(__originalMethod, mRecompute)) return TranspileWrites(body);
            return body;
        }

        
        private static List<CodeInstruction> TranspilePredicate(List<CodeInstruction> body)
        {
            int containsHits = 0, replaceStart = -1, replaceEnd = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsListContains(body[i], typeof(IntVec3))) continue;
                
                if (i < 3) continue;
                if (body[i - 3].opcode != OpCodes.Ldarg_0) continue;
                CodeInstruction ldf = body[i - 2];
                if (ldf.opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = ldf.operand as FieldInfo;
                if (fi == null || fi.Name != "dests") continue;
                if (body[i - 1].opcode != OpCodes.Ldarg_2) continue;
                containsHits++;
                replaceStart = i - 3;
                replaceEnd = i;
            }
            if (!IL.One(State, containsHits)) return body;

            List<CodeInstruction> outBody = new List<CodeInstruction>(body.Count);
            for (int i = 0; i < body.Count; i++)
            {
                if (i == replaceStart)
                {
                    outBody.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    outBody.Add(new CodeInstruction(OpCodes.Ldarg_2));
                    outBody.Add(new CodeInstruction(OpCodes.Call, mDestsContains));
                    i = replaceEnd;
                    continue;
                }
                outBody.Add(body[i]);
            }
            rewrites++;
            return outBody;
        }

        
        private static List<CodeInstruction> TranspileWrites(List<CodeInstruction> body)
        {
            int setHits = 0;
            List<int> at = new List<int>();
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsListSetItem(body[i], typeof(IntVec3))) continue;
                setHits++;
                at.Add(i);
            }
            if (setHits != SetItemCalls) { Gate.Block(State, "G2440 写点匹配数=" + setHits + "，要求 " + SetItemCalls); return body; }

            List<CodeInstruction> outBody = new List<CodeInstruction>(body.Count + 2 * at.Count);
            int next = 0;
            for (int i = 0; i < body.Count; i++)
            {
                outBody.Add(body[i]);
                if (next < at.Count && at[next] == i)
                {
                    outBody.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    outBody.Add(new CodeInstruction(OpCodes.Call, mRebuildMirror));
                    next++;
                }
            }
            rewrites++;
            return outBody;
        }

        /// <summary>是不是 List&lt;T&gt;::Contains(T)？</summary>
        private static bool IsListContains(CodeInstruction c, Type elem)
        {
            if (c.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = c.operand as MethodBase;
            if (mb == null || mb.Name != "Contains") return false;
            if (mb.GetParameters().Length != 1) return false;
            Type dt = mb.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            Type[] ga = dt.GetGenericArguments();
            return ga.Length == 1 && ga[0] == elem;
        }

        /// <summary>是不是 List&lt;T&gt;::set_Item(Int32,T)？</summary>
        private static bool IsListSetItem(CodeInstruction c, Type elem)
        {
            if (c.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = c.operand as MethodBase;
            if (mb == null || mb.Name != "set_Item") return false;
            if (mb.GetParameters().Length != 2) return false;
            Type dt = mb.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            Type[] ga = dt.GetGenericArguments();
            return ga.Length == 1 && ga[0] == elem;
        }

        public static void Clear()
        {
            mirror.Clear();
            mirrorOwner = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2440要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2440宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (ctrlType == null) return "G2440原 RimWorld.MultiPawnGotoController 类型解析不到";
            if (mCanGoTo == null) return "G2440原谓词 g__CanGoTo|27_0 解析不到（成本点不见了）";
            if (mRecompute == null) return "G2440原 MultiPawnGotoController::RecomputeDestinations 解析不到";
            if (fDests == null) return "G2440原 MultiPawnGotoController::dests 字段解析不到";
            if (mDestsContains == null || mRebuildMirror == null) return "G2440内部替身方法解析不到";

            
            int n1 = InsnCount(mCanGoTo);
            if (n1 != CanGoToInsns)
                return "G2440锚点①失败：g__CanGoTo|27_0 指令数=" + n1 + "，要求 " + CanGoToInsns;
            int n2 = InsnCount(mRecompute);
            if (n2 != RecomputeInsns)
                return "G2440锚点①失败：RecomputeDestinations 指令数=" + n2 + "，要求 " + RecomputeInsns;

            
            List<CodeInstruction> il1 = Insns(mCanGoTo);
            if (il1 == null) return "G2440锚点②失败：谓词 IL 读不出来";
            int hits = 0, shape = 0;
            for (int i = 0; i < il1.Count; i++)
            {
                if (!IsListContains(il1[i], typeof(IntVec3))) continue;
                hits++;
                if (i < 3) continue;
                if (il1[i - 3].opcode != OpCodes.Ldarg_0) continue;
                CodeInstruction ldf = il1[i - 2];
                if (ldf.opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = ldf.operand as FieldInfo;
                if (fi == null || fi.Name != "dests") continue;
                if (il1[i - 1].opcode != OpCodes.Ldarg_2) continue;
                shape++;
            }
            if (hits != ContainsCalls)
                return "G2440锚点②失败：谓词内 List<IntVec3>.Contains 调用数=" + hits + "，要求 " + ContainsCalls;
            if (shape != ContainsCalls)
                return "G2440锚点②失败：谓词内 Contains 形态匹配数=" + shape +
                       "，要求 " + ContainsCalls + "（ldarg.0/ldfld dests/ldarg.2 漂移，本模块会退化成静默空转）";

            // 锚点③：写点必须恰好 2 处
            List<CodeInstruction> il2 = Insns(mRecompute);
            if (il2 == null) return "G2440锚点③失败：RecomputeDestinations 的 IL 读不出来";
            int sets = 0;
            for (int i = 0; i < il2.Count; i++) if (IsListSetItem(il2[i], typeof(IntVec3))) sets++;
            if (sets != SetItemCalls)
                return "G2440锚点③失败：RecomputeDestinations 内 List<IntVec3>.set_Item 调用数=" + sets +
                       "，要求 " + SetItemCalls + "（写点变了，镜像会不新鲜 ⇒ 判据空转）";

            // 锚点④：★ 等价性前提 —— IntVec3 的 Equals 与 GetHashCode 必须读同样的三个字段
            MethodInfo mEq = AccessTools.Method(typeof(IntVec3), "Equals", new Type[] { typeof(IntVec3) }, null);
            if (mEq == null) return "G2440锚点④失败：IntVec3.Equals(IntVec3) 解析不到（等价性前提无法证）";
            List<CodeInstruction> eq = Insns(mEq);
            MethodInfo mHash = AccessTools.Method(typeof(IntVec3), "GetHashCode", Type.EmptyTypes);
            if (mHash == null) return "G2440锚点④失败：IntVec3.GetHashCode 解析不到";
            List<CodeInstruction> hs = Insns(mHash);
            if (eq == null || hs == null) return "G2440锚点④失败：IntVec3 的 IL 读不出来";
            string[] fields = new string[] { "x", "y", "z" };
            for (int k = 0; k < fields.Length; k++)
            {
                if (!ReadsField(eq, fields[k]))
                    return "G2440锚点④失败：IntVec3.Equals(IntVec3) 不读字段 " + fields[k] +
                           "（与 GetHashCode 的字段集不一致 ⇒ HashSet 成员关系会与 List.Contains 不同）";
                if (!ReadsField(hs, fields[k]))
                    return "G2440锚点④失败：IntVec3.GetHashCode 不读字段 " + fields[k] +
                           "（与 Equals 的字段集不一致 ⇒ HashSet 成员关系会与 List.Contains 不同）";
            }

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.MultiPawnGotoControllerZZZ2440") != null)
                return "G2440负对照失败：编造类型解析到了（判据空转）";
            if (ctrlType.GetMethod("g__CanGoToZZZ2440", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static) != null)
                return "G2440负对照失败：编造方法名竟然解析到了（判据空转）";
            if (ctrlType.GetField("destsZZZ2440", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G2440负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        
        private static bool ReadsField(List<CodeInstruction> il, string fieldName)
        {
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name == fieldName && fi.DeclaringType == typeof(IntVec3)) return true;
            }
            return false;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2440_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        public static string Report()
        {
            return "G2440 改写=" + rewrites + " 查找=" + lookups + " 重建=" + rebuilds + " 故障=" + faults + " 镜像=" + mirror.Count + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2440 改写=" + rewrites + " 查找=" + lookups + " 重建=" + rebuilds +
                   " 故障=" + faults + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " lookups=" + lookups + " rebuilds=" + rebuilds +
                   " faults=" + faults + " mirrorSize=" + mirror.Count + " targets=" + Targets().Length;
        }
    }
}
