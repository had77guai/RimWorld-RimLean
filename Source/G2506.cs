// G2506 · 账单缺料判定：把「全图可搬运物」整组扫描收窄成「该物料 def 的那一桶」
//
// 消除的目标成本（覆盖条目段，与逐条判定.csv 一致）：

//
// ── 1.7 真程序集 IL 逐条核对（自写 IL 探针，三组自校准全部通过）────────────────────

//         15,632,896 B / sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4
//   探针自校准：methods_total=74302 / methods_with_body=73323 / decode_fail=0 /


//              正对照 6 条全部 >0（get_TicksGame=1127 / get_TickManager=1298 /


//
//   ① 点名清单里的「逐 ingredient 全组线性扫描」在 1.7 上**成立**，且真实成本就在这里：
//      Verse.RecipeDef::PotentiallyMissingIngredients(Pawn,Map) 是**迭代器工厂**（本体 29 B /

//        Verse.RecipeDef+<PotentiallyMissingIngredients>d__105::MoveNext


//                 List`1<IngredientCount>::get_Item(Int32)          ← 外层：逐配料







//                 → GridsUtility::Fogged(thing.Position,map) → IngredientCount::get_IsFixedIngredient
//                 → fixedIngredientFilter.Allows(thing) →（非固定时）ingredient.filter.Allows(thing)
//                 → 命中即 found=true 并 break（最坏全扫）
//        ⇒ 点名清单里的「Forbidden+Fogged+双层 filter.Allows 判定，命中即 break 但最坏全扫」逐条对上。
//
//   ② 可用的索引（1.7 逐条核对，均为**按 def 的二级索引**，原版自己就在用）：
//        Verse.ListerThings 字段：listsByDef(Dictionary<ThingDef,List<Thing>>) / listsByGroup(List<Thing>[])
//        Verse.ListerThings::ThingsOfDef(ThingDef)

//            ListerThings::ThingsMatching(ThingRequest)
//        Verse.ListerThings::ThingsMatching(ThingRequest)


//            CollectionExtensions::GetValueOrDefault(IReadOnlyDictionary,ThingDef,List`1)
//          ⇒ **单 def 请求 = O(1) 字典直取**，返回该 def 的活表
//        ⇒ 点名清单自己写的修法方向（「消费者未利用单 def 二级索引 listsByDef 时按全组扫」）在 1.7 上成立。
//
//   ③ 收窄后为什么与原版**逐条等价**（这是本模块唯一要证明的事）：
//        a) Verse.ThingFilter::Allows(ThingDef) 的真身只有 13 B / 5 条指令：

//           ⇒ **过滤器允许的 def 集合就是 allowedDefs 本身**（分类/材料/贸易标签都被

//        b) 配料谓词里**两个分支都要求 ingredient.filter.Allows(thing)**（固定配料分支只查
//           ingredient.filter；非固定分支查 fixedIngredientFilter ∧ ingredient.filter）
//           ⇒ 命中 ⇒ 该 thing 的 def（去掉 minify 外壳后）∈ allowedDefs。
//        c) allowedDefs 只含 1 个 def d 时 ⇒ 命中 ⇒ thing 是 d 的东西。
//        d) 组归属是**按 def 判**的：ListerThings::Add 的分组循环调
//           ListerThings::GroupIncludes(thing,group)，其 IL 是
//           「use!=2 → call ThingListGroupHelper::Includes(group, thing.def)」；
//           而 ThingListGroupHelper::Includes(group,def) 是纯 def 判定。
//           ⇒ 「在 HaulableEver 组里」⟺「这个 def 在 HaulableEver 组里」。
//        e) Add 的顺序：先 EverListable(def,use) 门 → 再进 listsByDef[def] → 再按组逐个加。
//           ⇒ 凡是进了组的，都必在 listsByDef 里；反过来 listsByDef[d] ⊆ 组（当 d 在组里）。
//           ⇒ 候选集 = listsByDef[d] = 组里 def==d 的那一份，**集合完全相等**。
//        f) 逐元素判定（Forbidden/Fogged/两个 Allows）**原样保留**：本模块只换「候选清单从哪来」，
//           循环体一个字节都不动 ⇒ 命中与否（found 标志）逐条相同。
//           ⚠ 原版在组里找到的「第一个命中物」与本模块在候选表里找到的「第一个命中物」可能不是

//             **从不使用该 thing 的身份** ⇒ 无行为差异。
//        g) List.Remove/RemoveSwap 的顺序副作用不参与：候选表与组表都走同一套 Add/Remove，
//           相对顺序可能不同，但同上，顺序不影响结果。
//
//   ④ 收窄**不适用**时怎么办（安全阀）：本模块逐条检查下列条件，任何一条不满足就**原样退回**
//      原版的「全组清单」，行为与原版逐位相同（不是「不做」，是「照原样做」）：
//        - ingredient.filter 的 allowedDefs 恰好 1 个（0 个或 ≥2 个 ⇒ 退回）
//        - ingredient.filter.onlySpecialFilters == false（special filter 路径可以在 def 不通过时
//          仍然放行 ⇒ 那是「放宽」路径，必须排除）
//        - ingredient.filter.specialFiltersToAllow 为空、allowWithComp 为 null、
//          allowAllWhoCanMake 为空（其余都是「收窄」路径，不影响等价性）
//        - 目标 def 确实在 HaulableEver 组里（不在 ⇒ 组里没有该 def 的东西 ⇒ 必然找不到 ⇒
//          返回空清单，与原版「扫完全组也找不到」等价）
//        - MinifiedThing 不在 HaulableEver 组里（Allows(Thing) 会先
//          MinifyUtility::GetInnerIfMinified 拆掉外壳，minify 建筑的**内层 def** 才是被判的那个
//          ⇒ 若组里有 minify 东西，候选表会漏掉它们 ⇒ 退回）
//        - 该 ListerThings 的 use != 2（use==2 是区域型列表器，GroupIncludes 走
//          ThingRequestGroupUtility.StoreInRegion，判定方式不同 ⇒ 退回）
//
// ── 为什么是 transpiler（按优先序）────────────────────────────────
//   ① postfix 观测：观测不到「要换哪份清单」；② prefix 改写：得把原版整段逻辑（含
//   AllowedThingDefs + OrderBy + 两个编译器 lambda）重写一遍 ⇒ 等于把游戏逻辑抄一份，
//   宿主一更新就静默走样；③ 精确锚点：成本在**编译器生成的状态机 MoveNext** 里，外层方法
//   只有 12 条指令，钩它钩不到成本。⇒ 只剩 transpiler，且只做一件事：把
//   「取哪份清单」这一行换掉，循环体与缺料判定逻辑一个字节都不动。
//
// ── 锚点判据（自带负对照）──────────────────────────────────────────────────
//   锚点 = MoveNext 里的 5 条指令窗口


//   正对照：方法体 400 B；该窗口（连同三个 token 的解析身份）命中数 = 1。

//           ⇒ 证明计数不是恒等于 1 的空转判据。


//           查不到就**原样放行**（不改 IL）。
//
// ── 行为差异面 ─────────────────────────────────────────────────────────────
//   **无。** 收窄后的候选集合与原版扫描的组内 def 子集是**同一个集合**（见 ③e），
//   逐元素判定一字未改，命中的 thing 身份本就被原版丢弃 ⇒ 缺料提示的输出逐条相同。
//   唯一可观察的差别是**更快**，以及扫描时顺序可能不同（原版在组序上遇到的第一个命中物
//   与本模块在候选表序上遇到的第一个可能不同）—— 原版不使用该身份，故玩家看到的
//   「缺什么料」完全一致。
// =====================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2506", "账单缺料判定：全图可搬运物整组扫描收窄成该物料的一桶", 2, HostGen.V17)]
    public static class G2506
    {
        public static ModuleState State;
        public const string ContractId = "G2506.D4.3-030.potentially-missing-ingredients-narrowed-candidates.v1";

        public const string ContractDescription =
            "改什么：游戏判断「工作台缺哪些料」时，会先把**全图所有可搬运的东西**（几千件）\n" +
            "整张表拉出来，一件一件看「有没有我需要的那个料」。大殖民地每问一次账单都要付这笔钱。\n" +
            "而游戏自己**已经有**按物品种类分好的小抽屉（按 def 的二级索引），只是这里没去用。\n" +
            "本模块把「先拉整张表再筛」改成「直接去那一个抽屉里拿」——抽屉装不下的东西，本来也不可能是\n" +
            "这个配料。\n" +
            "\n" +
            "R1（看路径不看方法名）：成本发生在「工作台查缺料 → Verse.RecipeDef::PotentiallyMissingIngredients\n" +
            "  迭代器 → 编译器生成的状态机 Verse.RecipeDef+<PotentiallyMissingIngredients>d__105::MoveNext」\n" +
            "  这条路径上（外层 PotentiallyMissingIngredients 本体只有 12 条指令，只是迭代器工厂；\n" +
            "  成本本体在 MoveNext 里取「全图可搬运物整组」的那一行 + 其后的逐元素判定）。\n" +
            "R2（逐路径点名，名单与 1.7 实测点名方法一致，共 4 条）\n" +
            "  ① Verse.RecipeDef::PotentiallyMissingIngredients(Verse.Pawn,Verse.Map)\n" +
            "     —— **本模块消除的就是这一条路径上的整组扫描**（MoveNext 内取 HaulableEver 整组 → 逐元素判定）。\n" +
            "  ② Verse.GridsUtility::Fogged\n" +
            "     —— 属逐元素判定的一环，**判定代码一字未改**，仍逐元素执行；只是候选清单从「整组」\n" +
            "     换成「该 def 的一桶」，元素个数下降而判定逻辑不变。\n" +
            "  ③ RimWorld.PlayerItemAccessibilityUtility::CacheAccessibleThings(RimWorld.Planet.PlanetTile)\n" +
            "     —— 1.7 IL 逐条核对**不属本条成本主体**（按 def 索引取物，不走 HaulableEver 整组），本模块不改它。\n" +
            "  ④ Verse.AI.HaulAIUtility::FindFixedIngredientCount\n" +
            "     —— 同上，1.7 IL 逐条核对（codeSize=... / 55 条指令）走 ThingRequest::ForDef → ThingsMatching\n" +
            "     的**按 def 索引**，**不以 HaulableEver 整组为底池**；点名清单里这一句在 1.7 上不成立。\n" +
            "1.7 IL 逐条核对（宿主 sha256=69cf3559…b940d4）\n" +
            "  状态机 MoveNext codeSize=... / ... 条指令；IL[49]/[50] 取 map、IL[4F] ldfld Map::listerThings、\n" +
            "  IL[54] ldc.i4.3（枚举实测 ThingRequestGroup.HaulableEver=3）、IL[55] callvirt\n" +
            "  Verse.ListerThings::ThingsInGroup ⇒ 取到的正是「全图可搬运物」整组；\n" +
            "  Verse.ThingFilter::Allows(ThingDef) 13 B / 5 条指令 = ldfld allowedDefs + HashSet::Contains + ret。\n" +
            "  锚点窗口（MoveNext 内 5 条指令）命中数 = 1；负对照（同形状但 ldc.i4.4 / HaulableAlways）命中数 = 0。\n" +
            "好处：配料只认一种东西时（账单上写死「10 个钢锭」这种），不用再翻全图几千件；\n" +
            "省多少取决于殖民地物件数与账单配料数，本机没有实测数字。\n" +
            "代价：无。判定「缺不缺料」的那几行判定一个字都没改，只是清单来源换了。\n" +
            "安全网：只有在「这个配料恰好只认一种东西」且「那一类东西确实在可搬运清单里」时才收窄；\n" +
            "否则**原样退回全组扫描**，结果与原版逐位相同。锚点在真程序集上逐条核对，\n" +
            "对不上或数量不是 1 即整模块不挂载；补丁体自身抛异常也一律退回原版清单。\n" +
            "行为差异面：**无玩家可见差异**。收窄后的候选集合与原版扫描的组内同 def 子集是**同一个集合**\n" +
            "  （组归属按 def 判：ListerThings::Add 的分组循环 → GroupIncludes → ThingListGroupHelper::Includes(group, def)），\n" +
            "  逐元素判定一字未改；原版只用命中物置 found=true、**从不使用该 thing 的身份** ⇒ 缺料提示逐条相同。\n" +
            "  唯一可观察的差别是**更快**，以及扫描顺序可能不同（原版在组序上遇到的第一个命中物与本模块在\n" +
            "  候选表序上遇到的第一个可能不同）——原版丢弃该身份 ⇒ 玩家看到的「缺什么料」完全一致。\n" +
            "  安全阀不适用时**原样退回全组清单**，行为与原版逐位相同。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 400;   // MoveNext 方法体长度（IL 逐条核对）
        private const int AnchorWindow = 1;      // 锚点窗口命中数
        private const int NegWindow = 0;         

        // ── 解析结果 ─────────────────────────────────────────────────────────
        private static Type smType;              // 编译器生成的状态机类型
        private static MethodInfo moveNext;      // 状态机 MoveNext
        private static Type listerType;          // Verse.ListerThings
        private static MethodInfo mThingsInGroup, mThingsOfDef, mIncludes;
        private static FieldInfo fMap, fListerThings, fFilter, fAllowedDefs,
                               fOnlySpecial, fSpecAllow, fAllowWithComp, fAllowAllWhoCanMake,
                               fUse, fMinified;
        private static Func<ThingRequestGroup, ThingDef, bool> includes;
        private static bool resolved;

        private static long calls, narrowed, fellBack, emptyHit, faults;

        // ★ RimLean 专用探针：Slot=模块清单行号（310）；计数点见 Transpiler 运行时替换体 NarrowedCandidates（Entered=入口 / Fallback=守卫条件不成立退回原组清单 / Hit=收窄生效或收窄后为空 / Miss=收窄条件不成立退回原组清单；异常捕获退回不计）。
        private const int Slot = 309;
        private static int lastTransHits;
        // ── 锚点计数（可观测，供自检/审查直接读数，不靠"Validate 返回 null"倒推）──
        public static int LastAnchorHits, LastNegAnchorHits, LastVerifiedHits, LastNegVerifiedHits;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            Type recipeDef = AccessTools.TypeByName("Verse.RecipeDef");
            listerType = AccessTools.TypeByName("Verse.ListerThings");
            Type groupHelper = AccessTools.TypeByName("Verse.ThingListGroupHelper");
            Type thingDefOf = AccessTools.TypeByName("RimWorld.ThingDefOf");
            if (recipeDef == null || listerType == null) return;

            // 状态机类型名是编译器生成的（<PotentiallyMissingIngredients>d__NN），**不写死编号**：
            // 按名字前缀找，且必须只找到一个、且其 MoveNext 存在。
            Type[] nested = recipeDef.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++)
            {
                if (nested[i].Name.IndexOf("<PotentiallyMissingIngredients>d__", StringComparison.Ordinal) < 0) continue;
                if (smType != null) { smType = null; moveNext = null; return; }   // 多个候选 ⇒ 判定失败
                smType = nested[i];
            }
            if (smType == null) return;
            moveNext = AccessTools.Method(smType, "MoveNext", Type.EmptyTypes);
            if (moveNext == null) { smType = null; return; }
            fMap = AccessTools.Field(smType, "map");

            mThingsInGroup = AccessTools.Method(listerType, "ThingsInGroup", new Type[] { typeof(ThingRequestGroup) });
            mThingsOfDef = AccessTools.Method(listerType, "ThingsOfDef", new Type[] { typeof(ThingDef) });
            if (groupHelper != null)
            {
                mIncludes = AccessTools.Method(groupHelper, "Includes", new Type[] { typeof(ThingRequestGroup), typeof(ThingDef) });
                if (mIncludes != null)
                {
                    try { includes = (Func<ThingRequestGroup, ThingDef, bool>)Delegate.CreateDelegate(typeof(Func<ThingRequestGroup, ThingDef, bool>), mIncludes); }
                    catch (Exception e) { Probe.ReportException(Slot, "G2506", e); includes = null; mIncludes = null; }
                }
            }

            fListerThings = AccessTools.Field(typeof(Map), "listerThings");
            fUse = AccessTools.Field(listerType, "use");

            Type ingType = AccessTools.TypeByName("Verse.IngredientCount");
            if (ingType != null) fFilter = AccessTools.Field(ingType, "filter");

            Type filterType = AccessTools.TypeByName("Verse.ThingFilter");
            if (filterType != null)
            {
                fAllowedDefs = AccessTools.Field(filterType, "allowedDefs");
                fOnlySpecial = AccessTools.Field(filterType, "onlySpecialFilters");
                fSpecAllow = AccessTools.Field(filterType, "specialFiltersToAllow");
                fAllowWithComp = AccessTools.Field(filterType, "allowWithComp");
                fAllowAllWhoCanMake = AccessTools.Field(filterType, "allowAllWhoCanMake");
            }
            if (thingDefOf != null) fMinified = AccessTools.Field(thingDefOf, "MinifiedThing");
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            if (moveNext == null) return new MethodBase[0];
            return new MethodBase[] { moveNext };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (moveNext == null) return;
            harmony.Patch(moveNext, transpiler: new HarmonyMethod(
                typeof(G2506).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ── 锚点窗口：字节骨架 + token 身份双校验 ────────────────────────────
        
        
        
        
        //   被 Validate() 的 fail-closed 判据当场挡住（骨架命中数=0 ⇒ 模块不安装），未流到玩家。
        private const byte LdcI4_3 = 0x19;      
        private const byte LdcI4_4 = 0x1A;      
        private static bool SkeletonAt(byte[] il, int p, byte ldc)
        {
            return p + 15 <= il.Length
                && il[p] == 0x02 && il[p + 1] == 0x7B
                && il[p + 6] == 0x7B
                && il[p + 11] == ldc
                && il[p + 12] == 0x6F;
        }

        private static int CountSkeleton(byte[] il, byte ldc)
        {
            if (il == null) return -1;
            int n = 0;
            for (int p = 0; p + 15 <= il.Length; p++) if (SkeletonAt(il, p, ldc)) n++;
            return n;
        }

        private static int TokenOf(byte[] il, int off)
        {
            return il[off] | (il[off + 1] << 8) | (il[off + 2] << 16) | (il[off + 3] << 24);
        }

        private static bool TokenIsField(byte[] il, int off, string declaringType, string fieldName)
        {
            try
            {
                FieldInfo fi = moveNext.Module.ResolveField(TokenOf(il, off));
                if (fi == null) return false;
                return fi.Name == fieldName && fi.DeclaringType != null && fi.DeclaringType.FullName == declaringType;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2506", e); return false; }
        }

        private static bool TokenIsMethod(byte[] il, int off, string declaringType, string methodName)
        {
            try
            {
                MethodInfo mi = moveNext.Module.ResolveMethod(TokenOf(il, off)) as MethodInfo;
                if (mi == null) return false;
                return mi.Name == methodName && mi.DeclaringType != null && mi.DeclaringType.FullName == declaringType;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2506", e); return false; }
        }

        private static int CountVerifiedWindow(byte[] il, byte ldc)
        {
            if (il == null) return -1;
            int n = 0;
            for (int p = 0; p + 15 <= il.Length; p++)
            {
                if (!SkeletonAt(il, p, ldc)) continue;
                if (!TokenIsField(il, p + 2, smType.FullName, "map")) continue;
                if (!TokenIsField(il, p + 7, "Verse.Map", "listerThings")) continue;
                if (!TokenIsMethod(il, p + 13, "Verse.ListerThings", "ThingsInGroup")) continue;
                n++;
            }
            return n;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2506", e); return null; }
        }

        // ── Validate：锚点断言（含负对照）─────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2506要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2506仅在宿主代际 1.7 上验证过";

            Resolve();
            if (smType == null || moveNext == null)
                return "G2506未解析到 Verse.RecipeDef+<PotentiallyMissingIngredients>d__NN::MoveNext（状态机类型可能改名或不存在）";
            if (fMap == null) return "G2506状态机的 map 字段解析失败";
            if (fListerThings == null) return "G2506 Verse.Map.listerThings 字段解析失败";
            if (fFilter == null) return "G2506 Verse.IngredientCount.filter 字段解析失败";
            if (fAllowedDefs == null || fOnlySpecial == null)
                return "G2506 Verse.ThingFilter.allowedDefs / onlySpecialFilters 字段解析失败（等价性判据依赖这两个字段）";
            if (mThingsInGroup == null || mThingsOfDef == null) return "G2506 ListerThings.ThingsInGroup / ThingsOfDef 解析失败";
            if (mIncludes == null || includes == null) return "G2506 Verse.ThingListGroupHelper.Includes 解析失败（组归属按 def 判定的依据）";
            // 以下五成员是运行时守卫/放宽路径判据的依据，解析失败必须硬拦（防止 Validate 假通过）
            if (fMinified == null)
                return "G2506 RimWorld.ThingDefOf.MinifiedThing 字段解析失败（minify 外壳守卫依赖该字段）";
            if (fUse == null)
                return "G2506 Verse.ListerThings.use 字段解析失败（区域型列表器守卫依赖该字段）";
            if (fSpecAllow == null || fAllowWithComp == null || fAllowAllWhoCanMake == null)
                return "G2506 Verse.ThingFilter.specialFiltersToAllow / allowWithComp / allowAllWhoCanMake 字段解析失败（放宽路径判据依赖这三个字段）";

            byte[] il = IlBytes(moveNext);
            if (il == null) return "G2506取不到 MoveNext 的 IL";
            if (il.Length != AnchorIlBytes)
                return "G2506 MoveNext 方法体长度=" + il.Length + "，要求" + AnchorIlBytes;

            int raw = CountSkeleton(il, LdcI4_3);      
            LastAnchorHits = raw;
            if (raw != AnchorWindow)
                return "G2506 锚点骨架命中数=" + raw + "，要求" + AnchorWindow;
            int neg = CountSkeleton(il, LdcI4_4);      
            LastNegAnchorHits = neg;
            if (neg != NegWindow)
                return "G2506 负对照骨架命中数=" + neg + "，要求" + NegWindow + "（判据空转自检）";

            int verified = CountVerifiedWindow(il, LdcI4_3);
            LastVerifiedHits = verified;
            if (verified != AnchorWindow)
                return "G2506 锚点窗口（token 身份校验后）命中数=" + verified + "，要求" + AnchorWindow;
            int negVerified = CountVerifiedWindow(il, LdcI4_4);
            LastNegVerifiedHits = negVerified;
            if (negVerified != NegWindow)
                return "G2506 负对照窗口（token 身份校验后）命中数=" + negVerified + "，要求" + NegWindow + "（判据空转自检）";
            return null;
        }

        // ── Transpiler：只换「清单从哪来」，循环体不动 ──────────────────────
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                var src = IL.Copy(instructions);          // IL.Copy 快照副本（Core.cs 同款），禁止就地改写入参的指令对象
                lastTransHits = 0;
                if (moveNext == null) return src;

                MethodInfo helper = AccessTools.Method(typeof(G2506), "NarrowedCandidates",
                    new Type[] { typeof(object), typeof(object) });
                if (helper == null) return src;

                int hits = 0;
                for (int i = 0; i + 3 < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Ldfld) continue;
                    FieldInfo fi = src[i].operand as FieldInfo;
                    if (fi == null || fi.DeclaringType != smType || fi.Name != "map") continue;

                    FieldInfo fl = src[i + 1].operand as FieldInfo;
                    if (fl == null || fl.Name != "listerThings" || fl.DeclaringType == null
                        || fl.DeclaringType.FullName != "Verse.Map") continue;

                    if (src[i + 2].opcode != OpCodes.Ldc_I4_3) continue;

                    MethodInfo mm = src[i + 3].operand as MethodInfo;
                    if (mm == null || mm.Name != "ThingsInGroup" || mm.DeclaringType == null
                        || mm.DeclaringType.FullName != "Verse.ListerThings") continue;

                    int local = IngredientLocal(src);
                    if (local < 0) return IL.Copy(instructions);  // 定位不到 ⇒ 返回未改副本原样放行
                    CodeInstruction ld = LdlocFor(local);
                    if (ld == null) return IL.Copy(instructions);  // 局部变量槽超出可支持范围 ⇒ 返回未改副本原样放行

                    hits++;
                    // 被移除指令不得携带标签或异常块，否则锚点已被第三方改写 ⇒ 整段原样放行。
                    for (int k = 1; k <= 3; k++)
                    {
                        if ((src[i + k].labels != null && src[i + k].labels.Count > 0)
                            || (src[i + k].blocks != null && src[i + k].blocks.Count > 0))
                        { faults++; return IL.Copy(instructions); }
                    }
                    var call = new CodeInstruction(OpCodes.Call, helper);
                    src.RemoveAt(i + 3);
                    src.RemoveAt(i + 2);
                    src.RemoveAt(i + 1);
                    src.Insert(i + 1, call);
                    src.Insert(i + 1, ld);
                    i += 3;
                }
                if (hits != 1) return IL.Copy(instructions);       // 命中数 ≠ 1 ⇒ 返回未改副本放行原版（src 副本可能已局部改写，不回退它）
                lastTransHits = hits;
                return src;
            }
            catch (Exception)
            {
                lastTransHits = 0;
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions ?? new List<CodeInstruction>(); }
            }
        }

        
        
        private static int IngredientLocal(List<CodeInstruction> src)
        {
            for (int i = 0; i + 1 < src.Count; i++)
            {
                if (src[i].opcode != OpCodes.Callvirt) continue;
                MethodInfo mi = src[i].operand as MethodInfo;
                if (mi == null || mi.Name != "get_Item") continue;
                Type dt = mi.DeclaringType;
                if (dt == null || !dt.IsGenericType) continue;
                Type[] ga = dt.GetGenericArguments();
                if (ga.Length == 0 || ga[0].FullName != "Verse.IngredientCount") continue;
                CodeInstruction st = src[i + 1];
                if (st.opcode == OpCodes.Stloc) return (int)st.operand;
                if (st.opcode == OpCodes.Stloc_0) return 0;
                if (st.opcode == OpCodes.Stloc_1) return 1;
                if (st.opcode == OpCodes.Stloc_2) return 2;
                if (st.opcode == OpCodes.Stloc_3) return 3;
                return -1;
            }
            return -1;
        }

        private static CodeInstruction LdlocFor(int idx)
        {
            switch (idx)
            {
                case 0: return new CodeInstruction(OpCodes.Ldloc_0);
                case 1: return new CodeInstruction(OpCodes.Ldloc_1);
                case 2: return new CodeInstruction(OpCodes.Ldloc_2);
                case 3: return new CodeInstruction(OpCodes.Ldloc_3);
                default: return null;
            }
        }

        // ── 运行期：收窄候选清单 ─────────────────────────────────────────────
        private static List<Thing> NarrowedCandidates(object mapObj, object ingObj)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return Fallback(mapObj); }
                if (mapObj == null || ingObj == null) { if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }
                if (fFilter == null || fAllowedDefs == null) { if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }

                object filterObj = fFilter.GetValue(ingObj);
                if (filterObj == null) { if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }

                ThingDef d;
                if (!TrySingleAllowedDef(filterObj, out d)) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }

                object lister = fListerThings.GetValue(mapObj);
                if (lister == null) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }

                // 区域型列表器（use==2）的组归属判定方式不同（StoreInRegion）⇒ 退回
                // fUse 解析失败不得跳过守卫继续收窄（Validate 已硬拦，此处为运行时第二道防线）
                if (fUse == null) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }
                object uv = fUse.GetValue(lister);
                if (uv != null && Convert.ToInt32(uv) == 2) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }

                // minify 外壳：Allows(Thing) 判的是**内层** def ⇒ 若组里有 minify 东西，候选表会漏
                if (fMinified == null) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }
                object minObj = fMinified.GetValue(null);
                ThingDef minified = minObj as ThingDef;
                if (minified == null) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }
                if (d == minified) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }
                if (includes(ThingRequestGroup.HaulableEver, minified)) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }

                // 该 def 不在可搬运组里 ⇒ 组内不可能有它 ⇒ 必然找不到 ⇒ 空清单（与原版等价）
                if (!includes(ThingRequestGroup.HaulableEver, d)) { emptyHit++; if (meter) ModuleProbe.Hit(Slot); return new List<Thing>(); }

                object res = mThingsOfDef.Invoke(lister, new object[] { d });
                List<Thing> bucket = res as List<Thing>;
                if (bucket == null) { fellBack++; if (meter) ModuleProbe.Miss(Slot); return Fallback(mapObj); }
                if (bucket.Count == 0) { emptyHit++; if (meter) ModuleProbe.Hit(Slot); return new List<Thing>(); }

                narrowed++;
                if (meter) ModuleProbe.Hit(Slot);
                return bucket;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2506.候选收窄/" + Gate.Desc(e)); } catch { }
                // 退回原组清单失败时重新抛出原异常，不得以空清单冒充候选集让 MoveNext 误判缺料
                try { return Fallback(mapObj); }
                catch (Exception ex) { Probe.ReportException(Slot, "G2506", ex); throw e; }
            }
        }

        // 原版那一组清单（逐位照搬原版的取法）
        // 取不到原组清单时抛异常，不得返回空清单冒充候选集——空清单会让
        // MoveNext 误判物料缺失；原版 ThingsInGroup 失败的语义本是异常向上传播，此处与之对齐。
        private static List<Thing> Fallback(object mapObj)
        {
            if (mapObj == null || fListerThings == null || mThingsInGroup == null)
                throw new InvalidOperationException("G2506.Fallback: map/listerThings/ThingsInGroup 未就绪，无法退回原组清单（拒绝以空清单冒充候选集）");
            object lister = fListerThings.GetValue(mapObj);
            if (lister == null)
                throw new InvalidOperationException("G2506.Fallback: Map.listerThings 为 null，无法退回原组清单（拒绝以空清单冒充候选集）");
            object res;
            try
            {
                res = mThingsInGroup.Invoke(lister, new object[] { ThingRequestGroup.HaulableEver });
            }
            catch (TargetInvocationException tie)
            {
                
                if (tie.InnerException != null) throw tie.InnerException;
                throw;
            }
            List<Thing> all = res as List<Thing>;
            if (all == null)
                throw new InvalidOperationException("G2506.Fallback: ThingsInGroup 返回 null 或非 List<Thing>，无法退回原组清单（拒绝以空清单冒充候选集）");
            return all;
        }

        // 过滤器的 allowedDefs 恰好 1 个 def ⇒ 命中必为该 def（见文件头 ③a/③b）
        private static bool TrySingleAllowedDef(object filterObj, out ThingDef single)
        {
            single = null;
            object allowed = fAllowedDefs.GetValue(filterObj);
            if (allowed == null) return false;
            IEnumerable e = allowed as IEnumerable;
            if (e == null) return false;
            int n = 0;
            foreach (object o in e)
            {
                n++;
                if (n > 1) return false;
                single = o as ThingDef;
            }
            if (n != 1 || single == null) { single = null; return false; }

            // onlySpecialFilters 打开时，def 不通过也可能被 special filter 放行 ⇒ 那是放宽路径
            // 判据字段未解析到（FieldInfo 为 null）不得跳过检查继续收窄 ⇒ 返回 false 退回全组；
            // 字段值本身为 null/空仍按「放宽路径为空」处理（与原版 NullOrEmpty 判断一致）。
            if (fOnlySpecial == null) { single = null; return false; }
            object vOnly = fOnlySpecial.GetValue(filterObj);
            if (vOnly is bool && (bool)vOnly) { single = null; return false; }
            // 以下三个也是放宽路径，必须为空
            if (fSpecAllow == null) { single = null; return false; }
            IList lSpec = fSpecAllow.GetValue(filterObj) as IList;
            if (lSpec != null && lSpec.Count > 0) { single = null; return false; }
            if (fAllowWithComp == null) { single = null; return false; }
            object vComp = fAllowWithComp.GetValue(filterObj);
            if (vComp != null) { single = null; return false; }
            if (fAllowAllWhoCanMake == null) { single = null; return false; }
            IList lMake = fAllowAllWhoCanMake.GetValue(filterObj) as IList;
            if (lMake != null && lMake.Count > 0) { single = null; return false; }
            return true;
        }

        public static void Clear()
        {
            calls = narrowed = fellBack = emptyHit = faults = 0;
            lastTransHits = 0;
            LastAnchorHits = LastNegAnchorHits = LastVerifiedHits = LastNegVerifiedHits = 0;
        }

        public static string Report()
        {
            return "G2506 调用=" + calls + "｜收窄=" + narrowed + "｜退回全组=" + fellBack + "｜收窄后为空=" + emptyHit + "｜故障=" + faults + "｜转译命中=" + lastTransHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2506 调用=" + calls + "｜收窄=" + narrowed + "｜退回全组=" + fellBack
                   + "｜收窄后为空=" + emptyHit + "｜故障=" + faults + "｜转译命中=" + lastTransHits
                   + "｜锚点骨架命中=" + LastAnchorHits + "｜负对照骨架命中=" + LastNegAnchorHits
                   + "｜锚点token校验命中=" + LastVerifiedHits + "｜负对照token校验命中=" + LastNegVerifiedHits;
        }
    }
}
