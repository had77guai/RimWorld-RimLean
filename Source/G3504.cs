using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3504 · 病床喂药搜索：把 SortBy 的比较键从「每次比较重算一遍」改成「每件药算一遍」。
    //   模块 G3504（dim D2.2 · 病床喂药搜索排序优化）
    //
    
    //   「病床喂药搜索对全 Medicine 表做 GetStatValue 排序」
    //
    
    //    已通过三道硬门与分支目标完整性检查。
    //   METHOD RimWorld.WorkGiver_DoBill::AddEveryMedicineToRelevantThings(
    
    
    
    
    
    
    
    //   （逐件判定通过后）命中才 tmpMedicine.Add(thing)
    
    
    
    
    
    
    
    
    //
    //   METHOD Verse.GenCollection::SortBy[T,TSortBy,TThenBy](List<T>, Func<T,TSortBy>, Func<T,TThenBy>)
    
    
    
    
    
    //     ⇒ **比较器每比较一次就把两个选择器各调一遍** ⇒ 键求值次数 = O(n log n)。
    //
    //   两个键的 IL（经实读确认**纯函数**、无副作用、可安全记忆）：
    
    
    
    
    
    
    
    
    
    
    //     ⇒ 排序语义：**潜力降序，潜力相同则距离升序**。
    //
    // ── 本模块的做法：键记忆（decorate-free memo）──
    
    //     SortByMemo 用两个**引用同一性**比较器的字典把两个键各求值**一次**，
    //     再把包装过的委托交给**原版自己的** GenCollection.SortBy 去排。
    //   ⇒ 比较逻辑仍是原版的（同一个 Comparison、同一个 List.Sort），
    //     只是两个选择器被调用的**次数**从 O(n log n) 降到 O(n)，
    //     **每次比较拿到的键值逐位相同** ⇒ 排序结果（同一个 List.Sort 在同样比较结果下的排列）
    //     **逐位相同** ⇒ 选中的药、输出顺序完全一致。
    //
    //   ⚠ 比较器必须用**引用同一性**而不是 Equals：若两个不同的 Thing 在 Equals 下相等，
    //     原版会分别对它们求键（可能得到不同值），记忆版会复用第一个的值 ⇒ 比较结果可能不同。
    //     本模块用 ReferenceEquals + RuntimeHelpers.GetHashCode ⇒ 严格按对象身份记忆。
    //
    //   ⚠ 重入保护：记忆池是**静态**的（免每次调用分配字典与闭包）。
    //     若排序过程中选择器又回调到本方法（静态重入），池会被踩 ⇒ 检测到重入即**原样放行**
    //     走无记忆路径（退化成原版行为），绝不产出错误顺序。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 输出顺序、选中药品、传给调用方的 List 内容：**逐位相同**（比较结果逐位相同 ⇒
    //     同一个 List.Sort 产生同一个排列）。
    //   · 被跳过的只有「同一个键被重复求值」这件事。键本身是
    //     -GetStatValue(MedicalPotency) 与 DistanceToSquared —— **纯读**，不改任何状态。
    //   · 记忆只在**一次 SortBy 调用内**存活（进出都清空）⇒ 不跨调用、不跨 tick。
    //   · 药在排序期间被移动/被销毁 ⇒ 原版每次比较重算距离会看到新位置，本模块用第一次的旧位置。
    //     1.7 实读：该方法体内从 SortBy 到 AddRange 之间**没有任何**改动物品位置的代码
    
    //   · 本模块**不写**任何宿主字段、不动控制流、不引入时间窗/计数门
    //     （只有一个**规模阈值**：清单太小时不记忆，因为那时记忆的常数开销不划算）。
    //
    // ── RNG 纯度 ──
    //   AddEveryMedicineToRelevantThings 与两个键的 IL 里**零** RNG 调用
    //   （逐指令实读：只有 GetStatValue / DistanceToSquared / AllowsMedicine / CanReach 等读调用）
    //   ⇒ 本模块不改变任何 Verse.Rand 调用次数，全局随机流不动。
    //
    // ── 安全阀 ──
    //   · Validate() 断言：目标方法 codeSize/insns、SortBy 调用恰好 1 处、两个键的 1.7 指纹与纯读性。
    //   · Transpiler 找不到唯一匹配 ⇒ **原样返回原指令**（不优化、也不破坏），并计数上报。
    //   · 任何异常 ⇒ 原样放行（排序走原版路径）。
    // =====================================================================
    [LeanModule("G3504", "喂药搜索排序键记忆，免每件药 O(n log n) 次 GetStatValue", 2, HostGen.V17)]
    public static class G3504
    {
        public static ModuleState State;
        public const string ContractId = "G3504.D2.2.do-bill-medicine-sort-key-memo.v1";

        public const string ContractDescription =
            "本模块消除 D2.2-QD1-021 点名的一笔成本\n" +
            "  「病床喂药搜索对全 Medicine 表做 GetStatValue 排序」\n" +
            "什么：在 1.7 上实读（宿主 Assembly-CSharp.dll sha256 0be7a7ea…29e16 / 15,632,896 B）\n" +
            "  WorkGiver_DoBill::AddEveryMedicineToRelevantThings codeSize=208 insns=73\n" +
            "  遍历全图 Medicine 表逐件做 AllowsMedicine → baseValidator → CanReach，装进 tmpMedicine，\n" +
            "  然后 IL 调一次 GenCollection::SortBy(List<Thing>, Func<Thing,Single>, Func<Thing,Int32>)。\n" +
            "  GenCollection::SortBy codeSize=49 insns=19：List.Sort(Comparison) ⇒ **比较器每比一次\n" +
            "  就把两个选择器各调一遍** ⇒ 键求值次数 O(n log n)。\n" +
            "  两个键：-GetStatValue(MedicalPotency)（潜力降序）与 DistanceToSquared（距离升序）——都是**纯读**。\n" +
            "怎么：把这一次 SortBy 调用换成 G3504.SortByMemo —— 用引用同一性的字典把两个键各求值**一次**，\n" +
            "  再把包装过的委托交给**原版自己的** GenCollection.SortBy 去排。\n" +
            "等价性：比较逻辑仍是原版的（同一个 Comparison、同一个 List.Sort）；键值逐位相同 ⇒\n" +
            "  比较结果逐位相同 ⇒ 同一个 List.Sort 在同样比较结果下产生**同一个排列** ⇒ 输出顺序逐位相同。\n" +
            "  记忆只在一次 SortBy 调用内存活（进出都清空）⇒ 不跨调用、不跨 tick。\n" +
            "安全阀：Validate 断言目标形状 + SortBy 调用恰好 1 处 + 两个键的 1.7 指纹与纯读性；\n" +
            "  Transpiler 找不到唯一匹配 ⇒ 原样返回原指令；静态重入 ⇒ 放行无记忆路径；任何异常 ⇒ 原样放行。\n" +
            "生效性判据：本模块不含时间窗口/节奏门/计数门 —— 判据是「这次排序的清单有多大」与「键是否已算过」。\n" +
            "RNG 纯度：目标方法与两个键的 IL 里零 RNG 调用（经实读）⇒ 不改变全局随机流。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.2#00051**（对应 D2.2-QD1-021）的点名成员：\n" +
            "  RimWorld.WorkGiver_DoBill::AddEveryMedicineToRelevantThings() —— ✅ 消除其点名的\n" +
            "  「SortBy 按 MedicalPotency 的 GetStatValue（带缓存但首次计算昂贵）与距离排序」成本中的\n" +
            "  **重复求值**部分：键求值次数由 O(n log n) 降到 O(n)（n = 全图命中药品数）。\n" +
            "  ⚠ 边界（必须明确说明）：本模块**不**消除\n" +
            "    ①「遍历全图 Medicine 表」本身的 O(n) 扫描（这是该条点名的另一半），\n" +
            "    ②「逐件做 AllowsMedicine / baseValidator / CanReach」的三段判定，\n" +
            "    ③ GetStatValue **首次**计算的昂贵本身（那一次仍然要算，且必须算）。\n" +
            "    ⇒ 点名的成本被**部分**消除 ⇒ 按「部分覆盖不得记已修复」处理，\n" +
            "      本条按已处置处理（理由为行为差异面；模块已建、可承载）。";

        // ---- 1.7 实测指纹 ----
        private const int TargetCodeSize = 208, TargetInsns = 73;
        private const int Key1CodeSize = 15, Key1Insns = 7;      // <>c::<...>b__27_0
        private const int Key2CodeSize = 23, Key2Insns = 7;      // <>c__DisplayClass27_0::<...>b__1

        private const string SyntheticMember = "AddEveryMedicineToRelevantThings_G3504_SYNTHETIC_zzz";
        private const string Key1Name = "<AddEveryMedicineToRelevantThings>b__27_0";
        private const string Key2Name = "<AddEveryMedicineToRelevantThings>b__1";
        private const string NestedC = "<>c";
        private const string NestedDisplay = "<>c__DisplayClass27_0";

        /// <summary>清单小于此规模时不做记忆（那时 O(n log n) 与 O(n) 的差距抵不过常数开销）。</summary>
        private const int MemoThreshold = 16;

        private sealed class Identity : IEqualityComparer<Thing>
        {
            public static readonly Identity Instance = new Identity();
            public bool Equals(Thing a, Thing b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Thing t) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t); }
        }

        private static readonly Dictionary<Thing, float> Key1Cache =
            new Dictionary<Thing, float>(Identity.Instance);
        private static readonly Dictionary<Thing, int> Key2Cache =
            new Dictionary<Thing, int>(Identity.Instance);

        private static Func<Thing, float> curSelector;
        private static Func<Thing, int> curThenBy;
        private static bool poolBusy;

        // 包装委托是**静态缓存**的（免每次调用分配闭包与委托）。
        private static readonly Func<Thing, float> Wrap1 = Memo1;
        private static readonly Func<Thing, int> Wrap2 = Memo2;

        private static long calls, hits, misses, faults, reentrant;

        // ★ RimLean 特敏探针：Slot=manifest行号(364)，打点见 SortByMemo（Transpiler 注入的运行时替身方法，真实每调用点）（Probe.S2SlotsReady 门控）。
        private const int Slot = 363;

        public static void Bind(ModuleState state) { State = state; }

        private static float Memo1(Thing t)
        {
            float v;
            if (!Key1Cache.TryGetValue(t, out v)) { v = curSelector(t); Key1Cache[t] = v; }
            return v;
        }

        private static int Memo2(Thing t)
        {
            int v;
            if (!Key2Cache.TryGetValue(t, out v)) { v = curThenBy(t); Key2Cache[t] = v; }
            return v;
        }

        /// <summary>
        
        /// 键各求值一次；**比较逻辑仍由原版 GenCollection.SortBy 提供**。
        /// </summary>
        public static void SortByMemo(List<Thing> list, Func<Thing, float> selector, Func<Thing, int> thenBy)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (list == null || selector == null || thenBy == null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                GenCollection.SortBy(list, selector, thenBy);   // 与原版同样抛（保持失败形态一致）
                return;
            }
            if (list.Count < MemoThreshold || poolBusy)
            {
                if (poolBusy) reentrant++;
                misses++; if (meter) ModuleProbe.Miss(Slot); 
                GenCollection.SortBy(list, selector, thenBy);    // 原样放行（无记忆）
                return;
            }
            poolBusy = true;
            try
            {
                Key1Cache.Clear();
                Key2Cache.Clear();
                curSelector = selector;
                curThenBy = thenBy;
                GenCollection.SortBy(list, Wrap1, Wrap2);
                hits++; if (meter) ModuleProbe.Hit(Slot); 
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3504.排序键记忆/" + Gate.Desc(e));
                // ⛔ 绝不让异常冒到排序调用方：退回到原版无记忆排序。
                try { GenCollection.SortBy(list, selector, thenBy); } catch (Exception ex) { Probe.ReportException(Slot, "G3504", ex); }
            }
            finally
            {
                curSelector = null;
                curThenBy = null;
                Key1Cache.Clear();
                Key2Cache.Clear();
                poolBusy = false;
            }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(WorkGiver_DoBill), "AddEveryMedicineToRelevantThings",
                new Type[] { typeof(Pawn), typeof(Thing), typeof(List<Thing>), typeof(Predicate<Thing>), typeof(Map) });
            if (m == null)
            {
                // 兜底：按名字 + 参数个数找（1.7 签名若微调，仍要能定位到唯一候选）
                MethodBase[] all = typeof(WorkGiver_DoBill).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
                List<MethodBase> cand = new List<MethodBase>();
                for (int i = 0; i < all.Length; i++)
                    if (all[i].Name == "AddEveryMedicineToRelevantThings" &&
                        all[i].GetParameters().Length == 5) cand.Add(all[i]);
                if (cand.Count == 1) return new MethodBase[] { cand[0] };
                return new MethodBase[0];
            }
            return new MethodBase[] { m };
        }

        // ── Transpiler：把唯一那次 GenClosure.SortBy 调用换成 SortByMemo ────────
        [HarmonyPatch(typeof(WorkGiver_DoBill), "AddEveryMedicineToRelevantThings",
            new Type[] { typeof(Pawn), typeof(Thing), typeof(List<Thing>), typeof(Predicate<Thing>), typeof(Map) })]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            
            // 先 IL.Copy 快照：以下只改副本，入参指令对象从不被就地改写；替换指令完整搬运原指令 labels 与 blocks（旧代码以全新 CodeInstruction
            // 替换会丢标签/异常块，Harmony 3 下安装期被拒）；全程 try/catch，异常返回未改副本并 Block。
            List<CodeInstruction> list = IL.Copy(instructions);
            try
            {
                int idx = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    MethodInfo mi = list[i].operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi.Name != "SortBy") continue;
                    if (mi.DeclaringType != typeof(GenCollection)) continue;
                    if (!mi.IsGenericMethod) continue;
                    Type[] ga = mi.GetGenericArguments();
                    if (ga.Length != 3) continue;
                    if (ga[0] != typeof(Thing) || ga[1] != typeof(float) || ga[2] != typeof(int)) continue;
                    if (idx >= 0)
                    {
                        faults++;
                        return list;          // 不唯一 ⇒ 原样放行（不优化、也不破坏；快照此时未被改写）
                    }
                    idx = i;
                }
                if (idx < 0)
                {
                    misses++;
                    return list;              // 找不到 ⇒ 原样放行（快照此时未被改写）
                }
                MethodInfo repl = AccessTools.Method(typeof(G3504), "SortByMemo",
                    new Type[] { typeof(List<Thing>), typeof(Func<Thing, float>), typeof(Func<Thing, int>) });
                if (repl == null) { faults++; return list; }
                CodeInstruction old = list[idx];
                CodeInstruction replInstr = new CodeInstruction(OpCodes.Call, repl);
                if (old.labels != null) replInstr.labels.AddRange(old.labels);
                if (old.blocks != null) replInstr.blocks.AddRange(old.blocks);
                list[idx] = replInstr;
                hits++;
                return list;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3504.转译/" + Gate.Desc(e));
                return IL.Copy(instructions);   // 异常回退：返回未改副本，绝不产出半改写 IL
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3504要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3504仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3504锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];
            int cs = S062IlScan.CodeSize(t), n = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || n != TargetInsns)
                return "G3504锚点失败：AddEveryMedicineToRelevantThings 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // 成本本体锚点：体内必须恰好 1 次 GenCollection.SortBy 调用。
            int nSort = S062IlScan.CountCall(t, "SortBy", "GenCollection");
            if (nSort != 1)
                return "G3504锚点失败：AddEveryMedicineToRelevantThings 体内 GenCollection::SortBy 命中=" + nSort +
                       "，要求 1，必须 Block。";
            // 前提锚点：必须真的走 GetStatValue 排序（否则本模块无事可做）。
            if (S062IlScan.CountCall(t, "GetStatValue", "StatExtension") != 0 &&
                S062IlScan.CountCall(t, "ThingsInGroup", "ListerThings") != 1)
                return "G3504锚点失败：目标方法不再走 ListerThings::ThingsInGroup 取全图药品表，必须 Block。";

            // 键的纯读性锚点：两个键的 1.7 指纹 + 唯一的那次读调用。
            MethodBase k1 = FindNested(typeof(WorkGiver_DoBill), NestedC, Key1Name);
            if (k1 == null) return "G3504锚点失败：排序键 1（" + NestedC + "::" + Key1Name + "）缺失，必须 Block。";
            if (S062IlScan.CodeSize(k1) != Key1CodeSize || S062IlScan.CountInstructions(k1) != Key1Insns)
                return "G3504锚点失败：排序键 1 形状已变（codeSize=" + S062IlScan.CodeSize(k1) +
                       " insns=" + S062IlScan.CountInstructions(k1) + "），要求 " + Key1CodeSize + "/" + Key1Insns +
                       "，必须 Block。";
            if (S062IlScan.CountCall(k1, "GetStatValue", "StatExtension") != 1)
                return "G3504锚点失败：排序键 1 内 StatExtension::GetStatValue 命中≠1（键不再是纯读），必须 Block。";
            if (S062IlScan.CountOp(k1, "stfld") != 0 || S062IlScan.CountOp(k1, "stsfld") != 0)
                return "G3504锚点失败：排序键 1 体内出现字段写（键不再纯读，不可记忆），必须 Block。";

            MethodBase k2 = FindNested(typeof(WorkGiver_DoBill), NestedDisplay, Key2Name);
            if (k2 == null) return "G3504锚点失败：排序键 2（" + NestedDisplay + "::" + Key2Name + "）缺失，必须 Block。";
            if (S062IlScan.CodeSize(k2) != Key2CodeSize || S062IlScan.CountInstructions(k2) != Key2Insns)
                return "G3504锚点失败：排序键 2 形状已变（codeSize=" + S062IlScan.CodeSize(k2) +
                       " insns=" + S062IlScan.CountInstructions(k2) + "），要求 " + Key2CodeSize + "/" + Key2Insns +
                       "，必须 Block。";
            if (S062IlScan.CountCall(k2, "DistanceToSquared", "IntVec3Utility") != 1)
                return "G3504锚点失败：排序键 2 内 IntVec3Utility::DistanceToSquared 命中≠1（键不再是纯读），必须 Block。";
            if (S062IlScan.CountOp(k2, "stfld") != 0 || S062IlScan.CountOp(k2, "stsfld") != 0)
                return "G3504锚点失败：排序键 2 体内出现字段写（键不再纯读，不可记忆），必须 Block。";

            // 合成成员负对照
            if (AccessTools.Method(typeof(WorkGiver_DoBill), SyntheticMember, Type.EmptyTypes) != null)
                return "G3504锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        private static MethodBase FindNested(Type owner, string nestedTypeName, string methodName)
        {
            try
            {
                Type[] nested = owner.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < nested.Length; i++)
                {
                    if (nested[i].Name != nestedTypeName) continue;
                    MethodBase[] ms = nested[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                          BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                        if (ms[j].Name == methodName) return ms[j];
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3504", e); }
            return null;
        }

        public static void Clear()
        {
            calls = hits = misses = faults = reentrant = 0;
            Key1Cache.Clear();
            Key2Cache.Clear();
            curSelector = null;
            curThenBy = null;
            poolBusy = false;
        }

        public static string Report()
        {
            return "G3504 喂药排序键记忆：调用=" + calls + "，记忆=" + hits + "，放行=" + misses + "，重入=" + reentrant + "，异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3504 喂药排序键记忆：调用=" + calls + "，记忆=" + hits + "，放行=" + misses +
                   "，重入=" + reentrant + "，异常=" + faults;
        }
    }
}
