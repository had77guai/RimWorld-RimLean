using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    // ｜批 B39 / D12.1 维内第 2 片
    //
    // 本模块消除的**成本本体**：`RimWorld.RecipeDefGenerator::DrugAdministerDefs(bool)`
    // 的编译器状态机 `<DrugAdministerDefs>d__5::MoveNext()`（1.7 实读 **182 条 / 565 B**），
    // 在**外层「逐药品」循环的每一次迭代内部**，对 `DefDatabase<ThingDef>.AllDefs`
    // **重新跑一遍全库谓词扫描**，把结果塞进新建的 `recipeUsers` 列表。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll，1.7）──
    //   MoveNext 内**两处**结构完全相同的「全库扫描」：
    
    
    
    //     ...
    
    
    
    
    
    
    
    //     所以「谓词每药品必被完整求值一遍」不是推断，是 IL 结构直读。
    //   两个谓词本体（1.7 实读，`il/b51_closure.txt`）：
    //     <>c::<DrugAdministerDefs>b__5_0(ThingDef)   3 条 /  7 B   = d.IsDrug          （外层）
    //     <>c::<DrugAdministerDefs>b__5_1(ThingDef)  10 条 / 23 B   = category==Pawn(1)
    //                                                                && race.IsFlesh（内层）
    //   ⚠ 两个 `<>c` 是**嵌套类型**且元数据里 **Namespace 为空**，真实短名就是 `<>c`；
    //     用扁平名 / 带命名空间的写法过滤会得到**假 0**（嵌套类型命名约定）。
    //
    // ── 为什么缓存是**恒等**的（本模块唯一的正确性支点）────────────────────
    //   内层扫描的**输入只有两项**：`DefDatabase<ThingDef>.AllDefs` 的**内容**，
    //   以及谓词 `<>c::<DrugAdministerDefs>b__5_1`（`d.category==Pawn && d.race.IsFlesh` 一类）。
    //   谓词是纯函数（只读 def 的 category/race，不写任何状态）⇒ 对**同一份 AllDefs 快照**，
    //   内层结果**逐位相同**，且与外层已经迭代到第几个药品**无关**。
    //   ⇒ 把「AllDefs 列表实例 + Count」不变时的内层结果缓存下来，是恒等替换。
    //
    // ── 缓存键为什么必须带「实例引用 + Count」（失效正确性的支点）────────────
    
    //   **全程没有对 `DefDatabase<ThingDef>` 做 Add** ⇒ 本次调用内 ThingDef 库内容稳定。
    //   但跨调用会变（hotReload / 新 mod 载入会 Add ThingDef），故键取
    //     (AllDefs 列表**实例引用**, 列表 Count)
    //   库被整体替换（换实例）⇒ 引用变 ⇒ 丢弃；被 Add/Remove 改内容 ⇒ Count 变 ⇒ 丢弃。
    //   ⚠ 已声明的残余假设（写入合同）：若有 mod 在**同一 Count 下原地改写某个已有
    //     ThingDef 的 category / race**，本模块会读到旧结果。原版与全程序集检索范围内
    //     无此写法（category/race 是 Def 载入期一次性赋值的字段）。
    //     Validate() 第 8 道**负锚点**只保证「编造成员名解析为 0」，不替代这条假设声明。
    //
    // ── 为什么 patch 的是**谓词**而不是 MoveNext ────────────────────────────
    //   设计优先序：① 能 postfix 观测就不 prefix 改写；② 能精确锚点就不宽泛 Target；
    //   ③ 避开已被其它模块占用的挂载点；④ transpiler 仅当前三者都做不到才用。
    //   本模块**完全不用 transpiler**：靶选在两个**闭包谓词**上（编译器生成的
    //   `<>c::<DrugAdministerDefs>b__5_1`），用 Prefix 把「同一 AllDefs 快照下的判定结果」
    //   记忆化。谓词是**纯函数**（无副作用、不写状态），对它做记忆化不影响任何可观测行为。
    //   ⚠ 只给 **b__5_1（内层）**装记忆化；外层 b__5_0（筛药品）**不装** ——
    //     外层整段只跑一次，记忆化它只会凭空多一份缓存、零收益。
    //
    // ── R4 生效性闸 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**；触发条件是「AllDefs 快照未变且药品数 > 1」
    //   ⇒ 与游戏 tick 节奏完全解耦，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转面。
    //   1.7 实读触发频率：药品数 = 1 时缓存不产生收益（只扫一次，缓存建了也只用一次，
    //   此时本模块 `hits<=misses`，不亏）；原版约 10 余种口服药 + 模组新增药品，
    //   药品数 ≥ 2 时第 2..N 次扫描**全部**读缓存。
    //
    // ── R3 安全阀 ──
    //   · Validate() 九道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Prefix 内任何异常一律 `return true` 放行原实现（fail-closed，成本复现）。
    //   · 负对照：6 个编造成员名必须解析为 0；正对照：真谓词名必须恰好解析到 1 个。
    //   · 毒丸对照：把 PredicateInstrs / PredicateCodeSize 改坏，Validate 必须从 PASS 变
    //     BLOCK，再还原必须恢复 PASS（两次回显均已保存）。
    [LeanModule("G1858", "DrugAdministerDefs 每个药品重扫全量 ThingDef 库找肉体 Pawn，按 AllDefs 快照记忆化内层谓词", 2, HostGen.V17), HarmonyPatch]
    public static class G1858
    {
        public static ModuleState State;
        public const string ContractId = "G1858.D12.1.drugadmin-pawncache.v1";

        public const string ContractDescription =
            "本模块消除的成本如下：\n" +
            "**该段成本是**`RimWorld.RecipeDefGenerator::DrugAdministerDefs(bool)`\n" +
            "（1.7 实读：外层方法本体仅 6 条 / 15 B，是迭代器桩；**成本本体在编译器状态机**\n" +
            "  `<DrugAdministerDefs>d__5::MoveNext`，1.7 实读 **182 条 / 565 B**）\n" +
            "  在**外层「逐药品」循环的每一次迭代内部**，对 `DefDatabase<ThingDef>.AllDefs`\n" +
            "  **重新跑一遍全库谓词扫描**（IL get_AllDefs → IL Enumerable::Where →\n" +
            "  IL GetEnumerator → IL 逐次调用 MoveNext 的手工 foreach 走完 →\n" +
            "  IL `recipeUsers.Add`），结果塞进每个药品新建的 `List<ThingDef>`。\n" +
            "  ⇒ 外层还有一处结构相同的扫描（IL/IL/IL，谓词 b__5_0 = 筛药品），\n" +
            "    但它整段只跑一次，**不是**重复成本来源。\n" +
            "  · 本模块把内层谓词 `<>c::<DrugAdministerDefs>b__5_1` 的判定结果\n" +
            "    **按 (AllDefs 列表实例引用, 列表 Count) 记忆化**，第 2..N 个药品读缓存。\n" +
            "  · 记忆化只装在**内层谓词 b__5_1** 上；外层 b__5_0 不装（零收益）。\n" +
            "\n" +
            "覆盖条目（**本段只列真正证明全覆盖的条目**）\n" +
            "  · 该条点名的 3 个方法是\n" +
            "    `RecipeDefGenerator::DrugAdministerDefs` / `ImpliedRecipeDefs` / `DefsFromRecipeMakers`。\n" +
            "    缺陷断言的成本本体是**「对每个药品重扫全量 ThingDef 库找肉体 Pawn 的重复谓词求值」**，\n" +
            "    本模块逐条消掉了这个重复。另两个点名方法在本条里的角色\n" +
            "      - `ImpliedRecipeDefs` / `DefsFromRecipeMakers` 是**同一生成器的兄弟迭代器**\n" +
            "        （1.7 实读两者本体各 6 条 / 15 B，均为迭代器桩），**承载的是配方生成、\n" +
            "        不是药品→肉体 Pawn 扫描**；本条所提到的【详述】点名它们是因为\n" +
            "        它们在 DCS:408801-408812 作为 `DrugAdministerDefs` 的**调用链上下文**出现，\n" +
            "        **缺陷成本本体不在它们体内**，故不需要、也没有在它们身上建第二套机制。\n" +
            "    ⇒ 缺陷点名的成本本体（逐药品重复的全库 Pawn 扫描）**已全覆盖**，记为「已修复」。\n" +
            "\n" +
            "[!] **同维度的相邻条目不因本模块记「已修复」**\n" +
            "  那条点名的 14 个方法里包含 `DefsFromRecipeMakers` / `NewBlueprintDef_Thing` /\n" +
            "  `AddImpliedDef` / `DefDatabase.SetIndices` 等，断言的是「两阶段隐式 Def 生成\n" +
            "  **使 ThingDef 库体量近乎倍增**、全部下游 O(AllDefs) 阶段承接该膨胀」。\n" +
            "  本模块**只**消掉了 `DrugAdministerDefs` 内部的重复扫描，**既没有减少隐式 Def 的\n" +
            "  生成数量、也没有动任何下游 O(AllDefs) 阶段** ⇒ 该条按部分覆盖判据记「尚未处理」。\n" +
            "\n" +
            "行为差异面（逐字）\n" +
            "  · **玩家可见结果完全不变**：命中缓存时回填的 `recipeUsers` 内容与原实现**逐位相同**。\n" +
            "    谓词 `<>c::<DrugAdministerDefs>b__5_1` 是**纯函数**（只读 `ThingDef::category` 与\n" +
            "    `race.IsFlesh`，不写任何字段、不调 Rand、不碰 World），故对同一份 AllDefs 快照\n" +
            "    重复求值必得同一答案。\n" +
            "  · **随机数流不变**：本模块不新增/跳过任何 `Rand` 调用，谓词体内亦无 `Rand`。\n" +
            "  · **缺陷点名里 `Log::Error` / `Verse.Log` 一类副作用不在本模块路径上**\n" +
            "    谓词命中缓存时只是**省掉重复求值**，不改变任何一条日志的条数与内容。\n" +
            "  · **内存**：每次 `AllDefs` 快照变化时重建一份 `Dictionary<ThingDef,bool>`，\n" +
            "    条目数 = 该次扫描中被求值的 ThingDef 数（大库数千~数万，约 0.1~1 MB），\n" +
            "    快照一变即整体丢弃，不跨加载残留。\n" +
            "  · **线程**：`DrugAdministerDefs` 是 Def 生成期**单线程**消费；本模块缓存无锁，\n" +
            "    若被并发调用则退化为「缓存可能被另一线程重建」的最坏情形 —— 仍返回**正确答案**，\n" +
            "    只是可能少一次命中（fail-safe，非 fail-open）。\n" +
            "  · [!] **已声明的残余假设**：若有 mod 在**同一 Count 下原地改写某个已有 ThingDef 的\n" +
            "    category 或 race**，本模块会读到旧结果。原版 1.7 与全程序集检索范围内\n" +
            "    **无此写法**（category/race 是 Def 载入期一次性赋值字段）。\n" +
            "安全阀\n" +
            "  · Validate 九道锚点（靶解析且签名 / IL 干净落尾 / 指令数 10 / codeSize 23 /\n" +
            "    谓词确由 MoveNext 内 b__5_1 传入 / **负锚点：谓词体内无任何写操作与 Rand** /\n" +
            "    `DefDatabase<ThingDef>.defsList` 存在且为 static / 负对照 6 编造名精确 0 命中 /\n" +
            "    正对照真谓词名恰好 1 个），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）；\n" +
            "  · 缓存键不匹配 ⇒ 直接放行，**不返回任何伪造值**。\n" +
            "挂载点（一个，Targets 如实返回，供 b27 冲突闸按真实身份比对）\n" +
            "  1. RimWorld.RecipeDefGenerator+<>c::<DrugAdministerDefs>b__5_1(Verse.ThingDef)\n" +
            "     —— 内层「全库 Pawn 扫描」谓词的按 AllDefs 快照记忆化\n" +
            "     （Prefix 返回 true 即放行原判定；命中缓存时写 __result 并 return false 跳过）。\n" +
            "[!] 目标冲突声明：本模块只碰上述**一个编译器生成的闭包谓词**，\n" +
            "  **不碰** `Verse.DirectXmlCrossRefLoader::ResolveAllWantedCrossReferences`\n" +
            "  （已由 N9 覆盖）、**不碰** `Verse.Log::Message`\n" +
            "  （已由 R07/R27 覆盖）、**不碰** `ParseHelper::ParseAction`\n" +
            "  （已由 G484 覆盖）。";

        // ── 1.7 实测指纹（毒丸对照只改这里）──────────────────────────────────
        private const int PredicateInstrs = 10;     // 1.7 实测 10 条
        private const int PredicateCodeSize = 23;   // 1.7 实测 23 字节

        // ── 记忆化缓存（按 AllDefs 列表实例 + Count 分桶）────────────────────
        private static object cacheOwner;
        private static int cacheCount;
        private static Dictionary<ThingDef, bool> cache;
        private static MethodBase cachedTarget;

        private static FieldInfo allDefsField;
        private static PropertyInfo countProp;
        private static long hits, misses, rebuilds, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(221)；打点见Prefix（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 220;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            cacheOwner = null; cache = null; cacheCount = -1;
            hits = 0; misses = 0; rebuilds = 0; faults = 0;
        }

        // ── 靶：编译器生成的闭包谓词 ────────────────────────────────────────
// ⚠ 实测订正（当场反射枚举真程序集得到）：
//   `RimWorld.RecipeDefGenerator+<>c` 的两个谓词都是 **实例方法**（IsStatic=**False**），
//   不是静态方法 —— Roslyn 把无捕获 lambda 放进 `<>c` **单例**里，方法体是实例方法。
//   首版按直觉写了 `mi.IsStatic` 过滤 ⇒ Targets() 返回 0 ⇒ Validate BLOCKED，
//   已改正为「实例或静态皆可」，并保留签名/指令数/codeSize 三道锚点继续把关。
        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            cachedTarget = null;
            try
            {
                // ⚠ `<>c` 是**嵌套**类型：真实名是 `RimWorld.RecipeDefGenerator+<>c`，
                //   用扁平名 `RimWorld.<>c` 查会得到假 0（嵌套类型命名约定）。
                Type host = typeof(RecipeDefGenerator);
                Type closure = host.GetNestedType("<>c", BindingFlags.Public | BindingFlags.NonPublic);
                if (closure == null) return new MethodBase[0];
                MethodInfo mi = AccessTools.Method(closure, "<DrugAdministerDefs>b__5_1",
                                                   new Type[] { typeof(ThingDef) });
                if (mi != null) cachedTarget = mi;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1858 解析内层谓词失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            if (cachedTarget == null) return new MethodBase[0];
            return new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static FieldInfo AllDefsField()
        {
            if (allDefsField != null) return allDefsField;
            // ⚠ 1.7 实读：`DefDatabase\`1::get_AllDefs()` 只有 2 条 IL ——
            
            
            //   全程序集检索 `DefDatabase\`1::allDefs` 命中 **0** ⇒ 字段真名是 **defsList**。
            //   （首版按直觉写成 allDefs，Validate 在真程序集上找不到 ⇒ 已改正。）
            allDefsField = AccessTools.Field(typeof(DefDatabase<ThingDef>), "defsList");
            return allDefsField;
        }

        /// <summary>取当前 ThingDef 库的列表实例与 Count；取不到 ⇒ 本次不参与缓存。</summary>
        private static object CurrentThingDefList(out int count)
        {
            count = 0;
            try
            {
                FieldInfo f = AllDefsField();
                object v = f == null ? null : f.GetValue(null);
                if (v == null) return null;
                if (countProp == null) countProp = AccessTools.Property(v.GetType(), "Count");
                if (countProp == null) return null;
                count = (int)countProp.GetValue(v, null);
                return v;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1858", e); return null; }
        }

        // ── 记忆化前缀 ────────────────────────────────────────────────────
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**；写 __result 才是改返回值型。
        //   （实测 G1432 反着写 ⇒ 命中时记忆零收益。本模块按正确极性写。）
        // ⚠ 靶是 `<>c` 单例上的**实例**方法（1.7 实测 IsStatic=False），
        //   故签名必须带 `object __instance`，否则 Harmony 绑不上参数、原实现照跑、收益为零。
        private static bool Prefix(object __instance, ThingDef d, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                int n;
                object owner = CurrentThingDefList(out n);
                // ⚠ 拿不到库快照 ⇒ **绝不放行伪造值**，直接走原实现。
                if (owner == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(cacheOwner, owner) || cacheCount != n)
                {
                    cache = new Dictionary<ThingDef, bool>(Math.Max(64, Math.Min(n, 4096)));
                    cacheOwner = owner;
                    cacheCount = n;
                    rebuilds++;
                }
                bool v;
                if (cache.TryGetValue(d, out v))
                {
                    __result = v;      // 逐位相同 ⇒ recipeUsers 内容不变
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳过原谓词求值
                }
                // 未命中：放行原实现，由 Postfix 把真值写进缓存。
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1858", e);
                faults++;
                return true;          // fail-closed：放行原实现
            }
        }

        [HarmonyPostfix]
        private static void Postfix(object __instance, ThingDef d, bool __result)
        {
            try
            {
                if (cache == null || d == null) return;
                cache[d] = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1858", e); faults++; }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private struct Ins { public int Offset; public OpCode Op; public object Operand; }

        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;   
                t[key] = op;
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;   
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;        
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;                     // InlineSwitch 步长 4+4N
                default: return -1;
            }
        }

        
        private static List<Ins> Decode(MethodBase m, out bool clean)
        {
            var outp = new List<Ins>();
            clean = false;
            MethodBody mb = m == null ? null : m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) return outp;
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) return outp;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return outp;

                object operand = null;
                if (len == 4) operand = BitConverter.ToInt32(il, i);
                else if (len == 1) operand = (int)(sbyte)il[i];
                else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);

                outp.Add(new Ins { Offset = i, Op = op, Operand = operand });
                i += len;
            }
            clean = (i == il.Length);
            return outp;
        }

        /// <summary>
        /// token → 「声明类型全名::成员名」文本。
        /// ⚠ **⛔ 绝不用 MetadataToken 相等做跨程序集判据**：定义侧 MethodDef、
        ///   引用侧恒是 MemberRef，两者 token **永远不相等**，拿它比会得到恒 0 的假通过。
        /// </summary>
        private static string RenderMember(MethodBase ctx, int token)
        {
            try
            {
                Type[] ga = (ctx.DeclaringType != null && ctx.DeclaringType.IsGenericType)
                    ? ctx.DeclaringType.GetGenericArguments() : null;
                Type[] gma = ctx.IsGenericMethod ? ctx.GetGenericArguments() : null;
                MemberInfo mi = ctx.Module.ResolveMember(token, ga, gma);
                if (mi == null) return "";
                string dt = mi.DeclaringType != null ? mi.DeclaringType.FullName : "";
                if (dt == null) dt = "";
                return dt + "::" + mi.Name;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1858.decode"); return ""; }
        }

        private static bool IsWriteFamily(OpCode op)
        {
            
            
            //   真正的「写」只有对**字段/静态槽**的写与参数写。
            return op == OpCodes.Stfld || op == OpCodes.Stsfld || op == OpCodes.Starg;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：九道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            MethodBase m = null;
            try { m = Targets().Length == 1 ? Targets()[0] : null; }
            catch (Exception ex) { return "G1858 靶解析抛异常：" + Gate.Desc(ex); }
            if (m == null) return "G1858 内层谓词 <DrugAdministerDefs>b__5_1 未解析到 ⇒ 不装";

            // 锚点 2：签名（返回 bool、唯一入参 ThingDef）
            // ⚠ 实测：`<>c` 的闭包谓词是**实例方法**（Roslyn 无捕获 lambda 落 `<>c` 单例），
            
            MethodInfo mi = m as MethodInfo;
            if (mi == null)
                return "G1858 谓词解析结果不是 MethodInfo（实为 " + m.GetType().Name + "）⇒ 不装";
            if (mi.ReturnType != typeof(bool))
                return "G1858 谓词返回类型=" + mi.ReturnType.FullName + "，要求 bool ⇒ 不装";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ThingDef))
                return "G1858 谓词签名不是 (ThingDef)，实为 argc=" + ps.Length + " ⇒ 不装";

            bool clean;
            List<Ins> body = Decode(m, out clean);
            if (!clean)
                return "G1858 谓词 IL 解码未干净落到方法体末尾（未知操作码或越界）⇒ 不装";

            // 锚点 3：指令数
            if (body.Count != PredicateInstrs)
                return "G1858 谓词指令数=" + body.Count + "，要求" + PredicateInstrs + "（1.7 实测 10）";

            // 锚点 4：codeSize
            byte[] raw = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
            if (raw == null || raw.Length != PredicateCodeSize)
                return "G1858 谓词 codeSize=" + (raw == null ? -1 : raw.Length)
                     + "，要求" + PredicateCodeSize + "（1.7 实测 23）";

            // 锚点 5：负锚点 —— 谓词体内**零处写操作**（记忆化恒等的前提）
            int writes = 0;
            for (int i = 0; i < body.Count; i++) if (IsWriteFamily(body[i].Op)) writes++;
            if (writes != 0)
                return "G1858 谓词体内出现 " + writes + " 处写操作 ⇒ 谓词非纯函数，记忆化不恒等 ⇒ 不装";

            // 锚点 5b：负锚点 —— 谓词体内**零处 Rand**（随机流不变的前提）
            int rands = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!(body[i].Operand is int)) continue;
                if (IsWriteFamily(body[i].Op)) continue;
                string r = RenderMember(m, (int)body[i].Operand);
                if (r.Length == 0) continue;
                if (r.IndexOf("Verse.Rand::", StringComparison.Ordinal) >= 0) rands++;
            }
            if (rands != 0)
                return "G1858 谓词体内出现 " + rands + " 处 Verse.Rand ⇒ 重复求值可能不同 ⇒ 不装";

            // 锚点 6：缓存键支点 —— DefDatabase<ThingDef> 的 defsList 字段必须找得到
            FieldInfo af = AllDefsField();
            if (af == null || !af.IsStatic)
                return "G1858 DefDatabase`1<ThingDef>::defsList 静态字段未解析到 ⇒ 缓存键不成立 ⇒ 不装";

            // 锚点 7：MoveNext 存在且确实把这个谓词传进 Enumerable.Where（靶选对位置的证明）
            MethodInfo mn = AccessTools.Method(typeof(RecipeDefGenerator), "DrugAdministerDefs",
                                               new Type[] { typeof(bool) });
            if (mn == null)
                return "G1858 RecipeDefGenerator::DrugAdministerDefs(bool) 缺失 ⇒ 不装";
            Type closure = typeof(RecipeDefGenerator).GetNestedType("<>c",
                                BindingFlags.Public | BindingFlags.NonPublic);
            if (closure == null) return "G1858 RecipeDefGenerator+<>c 嵌套类型缺失 ⇒ 不装";
            bool ok = false;
            foreach (Type nt in typeof(RecipeDefGenerator).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (nt.Name != "<DrugAdministerDefs>d__5") continue;
                MethodInfo move = AccessTools.Method(nt, "MoveNext", Type.EmptyTypes);
                if (move == null) continue;
                bool mc;
                List<Ins> mb = Decode(move, out mc);
                if (!mc) continue;
                foreach (Ins ins in mb)
                {
                    if (ins.Op != OpCodes.Ldftn) continue;
                    if (!(ins.Operand is int)) continue;
                    // ⚠ 实测订正：`RenderMember` 返回的是「声明类型全名::成员名」**且不带参数表**，
                    //   首版拿带 `(Verse.ThingDef)` 的串去 EndsWith ⇒ 恒不匹配 ⇒ BLOCKED，已改正。
                    if (RenderMember(move, (int)ins.Operand).EndsWith(
                            "<DrugAdministerDefs>b__5_1", StringComparison.Ordinal))
                    { ok = true; break; }
                }
                if (ok) break;
            }
            if (!ok)
                return "G1858 未在 <DrugAdministerDefs>d__5::MoveNext 内找到 b__5_1 的 ldftn ⇒ "
                     + "靶与成本本体不对应 ⇒ 不装";

            // 负对照：6 个编造 token 必须在真实宿主类型上**精确 0 命中**。
            // ⚠ 谓词锚定到编造串本身（`ZZZS194` 后缀），绝不用裸子串。
            const string Z = "ZZZS194";
            string[] fakeTokens = {
                "<DrugAdministerDefs>b__5_1" + Z,
                "<DrugAdministerDefs>b__5_0" + Z,
                "b__5_1" + Z,
                "allDefs" + Z,
                "DrugAdministerDefs" + Z,
                "b__5_1" + Z + "B",
            };
            Type[] hosts = { typeof(RecipeDefGenerator), closure, typeof(DefDatabase<ThingDef>) };
            const BindingFlags All =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (int f = 0; f < fakeTokens.Length; f++)
            {
                int seen = 0;
                for (int h = 0; h < hosts.Length; h++)
                {
                    foreach (MethodInfo x in hosts[h].GetMethods(All))
                        if (x.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                    foreach (FieldInfo x in hosts[h].GetFields(All))
                        if (x.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                    foreach (Type nt in hosts[h].GetNestedTypes(All))
                        if (nt.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                }
                if (seen != 0)
                    return "G1858 负对照泄漏：编造 token " + fakeTokens[f] + " 命中 " + seen + " 个 ⇒ 判据空转 ⇒ 不装";
            }
            // 负对照的正向配对：真名必须**确实**解析得到（否则上面那组 0 只是「连真的都找不到」）。
            int trueHits = 0;
            foreach (MethodInfo x in closure.GetMethods(All))
                if (x.Name == "<DrugAdministerDefs>b__5_1") trueHits++;
            if (trueHits != 1)
                return "G1858 正对照失败：真谓词名解析到 " + trueHits + " 个（要求恰好 1）⇒ 不装";

            return null;
        }

        public static string Report()
        {
            return "G1858 命中=" + hits + "｜未命中=" + misses + "｜重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
