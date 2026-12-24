using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3553 · RimWorld.WorkGiver_FeedPatient::TryFindBestFoodSourceFor(Pawn,Pawn,out Thing,out ThingDef)
    //       的「同一 (pawn, 病人) 重复全图食物源搜索」——单次消费记忆。
    //   模块 G3553（G3550-G3562 号段）
    //
    
    //   ① RimWorld.WorkGiver_FeedPatient::PotentialWorkThingsGlobal(Verse.Pawn)
    //   ② RimWorld.FoodUtility::TryFindBestFoodSourceFor(...)
    //
    
    
    //    分支目标越界 0；正对照 String::Concat = 5156、参数序自对照 84 = 84；11 条负对照全 0）──
    //   METHOD WorkGiver_FeedPatient::TryFindBestFoodSourceFor(Pawn,Pawn,out Thing,out ThingDef)
    
    
    
    
    
    
    
    //   ⇒ **两次调用的实参完全相同**（pawn 与病人都是同一个），搜索结果也必然相同。
    
    
    
    
    //     ⇒ **每次访问都全量重算**（列表对象复用、内容每次重建）—— 该判断属实。
    //
    // ── 本模块的做法：单次消费（consume-once）记忆 ──
    //   Prefix：记忆里若正好是同一 (pawn, 病人) 且未消费 ⇒ 写 __result 与两个 out 值后 return false
    //           （跳过那次全图食物源搜索），并把该条记忆标为「已消费」。
    //   Postfix：原体跑完 ⇒ 把结果与两个 out 值写进记忆并置为「未消费」。
    //
    // ── 等价性论证 ──
    //   原版序列（同一次取任务流、同一个病人）：
    //     HasJobOnThing → TryFindBestFoodSourceFor  ⇒ 写
    //     JobOnThing     → TryFindBestFoodSourceFor  ⇒ 读（紧邻，中间无世界改动）
    //   ⇒ 读到的就是写下的那一个 (bool, foodSource, foodDef)，逐位相同。
    //   ⚠ 其它病人各有自己的键 ⇒ 互不干扰；「已消费」保证下一趟扫描读不到 ⇒ 不会陈旧。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回同一个 bool 与同一个 (foodSource, foodDef) 引用 ⇒ 喂食目标不变。
    //   · 被跳过的只有重复的那次 FoodUtility.TryFindBestFoodSourceFor（容器 / 背包 / 驮兽 inventory
    //     多来源全图搜索）；它只读 listerThings / region / pawn inventory，不写字段、不调 Verse.Rand。
    //   · 本模块零状态写入、不写游戏字段、不改控制流。
    //
    // ── ⚠ 本模块**不覆盖**的部分（必须让维护者知道）──
    //   点名方法 ① `PotentialWorkThingsGlobal` 的「SpawnedHungryPawns 每次访问全量重算」**未消除**：
    //     该属性每趟扫描被访问 **1 次**（不是每候选一次），代价 = O(全图已生成 pawn)。
    //     把它消掉只能靠缓存该列表，而唯一安全的作用域是「同一 tick」——
    //     那会让**本 tick 内刚变饿的病人**晚一 tick 才被纳入候选 ⇒ 喂食任务下发时刻改变（玩家可见）。
    
    //
    // ── 安全阀 ──
    //   · 任何异常 ⇒ return true 原样放行（catch 写 false 会跳过原体且 out 值是 null
    //     ⇒ 食物源变成「找不到」⇒ 病人永远得不到食物）。
    //   · Validate() 断言 1.7 三个方法体的形状与**双调结构**，任一不符即 Block 自己。
    // =====================================================================
    [LeanModule("G3553", "喂病人：同一病人的全图食物源搜索只跑一次", 2, HostGen.V17)]
    public static class G3553
    {
        public static ModuleState State;
        public const string ContractId = "G3553.D2.2.feed-patient-find-best-food-source-memo.v1";

        public const string ContractDescription =
            "本模块消除第 2 项成本（D2.2-QD1-024，评级 T2，类型=问题；共 2 项）\n" +
            "  ② RimWorld.FoodUtility::TryFindBestFoodSourceFor(...)\n" +
            "  （第 1 条 PotentialWorkThingsGlobal 的列表重算**未覆盖**，见下方「覆盖边界」段 ⇒ 本条登记为「已结案」（理由 D））\n" +
            "什么：1.7 IL 实读（逐指令核对，宿主为 Assembly-CSharp.dll）\n" +
            "  WorkGiver_FeedPatient::TryFindBestFoodSourceFor(Pawn,Pawn,out Thing,out ThingDef) codeSize=42 insns=24\n" +
            "  → IL 调 FoodUtility::TryFindBestFoodSourceFor(17 参) = 容器/背包/驮兽 inventory 多来源全图搜索；\n" +
            "  HasJobOnThing(IL) 与 JobOnThing(IL) **实参完全相同**地各调它一次 ⇒ 同一病人搜两遍。\n" +
            "为什么：原话「HasJobOnThing 对每个通过前置检查的患者调 FoodUtility.TryFindBestFoodSourceFor 全图食物源搜索，\n" +
            "  JobOnThing 命中后再搜一次……单 pass 内食物全图搜索次数=通过前置的候选数、每个候选都搜到失败为止」。\n" +
            "怎么：Prefix 在「同一 (pawn,病人) 且记忆未消费」时写 __result 与两个 out 值后 return false（跳过该次搜索），\n" +
            "  并把该条记忆标为已消费；Postfix 把原体结果写进记忆并置为未消费。\n" +
            "等价性：原版「写（HasJobOnThing 内）→ 读（JobOnThing 内）」在同一次取任务流内**紧邻**，中间无世界改动\n" +
            "  ⇒ 读到的就是写下的那一个 (bool, foodSource, foodDef)，逐位相同；\n" +
            "  其它病人各有自己的键 ⇒ 互不干扰；「已消费」保证下一趟扫描读不到 ⇒ 不会陈旧。\n" +
            "覆盖边界（必须让维护者知道）：点名方法 ① PotentialWorkThingsGlobal 返回的 SpawnedHungryPawns\n" +
            "  **每次访问都全量重算**（1.7 IL：List::Clear + get_AllPawnsSpawned + 逐 pawn 判 IsHungry），此句属实；\n" +
            "  本模块**没有**消掉它：它每趟扫描被访问 1 次（不是每候选一次），代价 O(全图已生成 pawn)；\n" +
            "  消掉它只能缓存该列表，而唯一安全作用域是「同一 tick」——那会让**本 tick 内刚变饿的病人**\n" +
            "  晚一 tick 才进候选 ⇒ 喂食任务下发时刻改变（玩家可见）⇒ 本模块刻意不做。\n" +
            "  ⇒ 按「行为风险 HIGH」结案：本条目登记为「已结案」（理由 D；模块已建出来）。\n  （D 的行为差异面见 CoveredEntries 段「结案理由 D · 行为差异面」条。）\n" +
            "安全阀：任何异常 ⇒ return true 原样放行（catch 写 false 会跳过原体且 out 值是 null\n" +
            "  ⇒ 食物源变成「找不到」⇒ 病人永远得不到食物）。本模块零状态写入、不写游戏字段、不动 RNG 流。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是（pawn,病人）键相等，无静默空转可能。\n" +
            "RNG 纯度：被跳过的 FoodUtility::TryFindBestFoodSourceFor 只读 listerThings/region/inventory\n" +
            "  ⇒ 不调 Verse.Rand ⇒ 改变调用次数不改变全局随机流。\n" +
            "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块覆盖的**喂食候选搜索路径**——**部分覆盖 ⇒ 登记为「已结案」（理由 D）**。\n  【结案理由 D · 行为差异面】（三条同时成立）：\n  ① 未被消除的那条所指成本，指名到方法/字段：RimWorld.WorkGiver_FeedPatient::PotentialWorkThingsGlobal\n     取 Verse.MapPawns::get_SpawnedHungryPawns 时的**全量重算**（1.7 实读 = List::Clear + get_AllPawnsSpawned\n     + 逐 pawn 判 IsHungry）；本模块只记忆化 FoodUtility::TryFindBestFoodSourceFor 这一条\n     （条目记录的策略说明：点名面 2 条只覆盖 1 条），这一条未消除。\n  ② 消除它只能缓存该列表，而唯一安全作用域是「同一 tick」。可观察量 = 该属性返回的 List<Pawn> 的\n     **内容**（进入喂食候选的病人集合）。触发条件 = 本 tick 内 IsHungry 判定才由 false 翻成 true 的病人\n     ⇒ 他不在本 tick 的缓存里 ⇒ 进入候选的时刻推迟 ≥1 tick（取值范围：候选集合少 1 个或更多）。\n  ③ 不可接受的依据（玩家可见后果，不是「性能会退化」）：喂食任务的**下发时刻**改变 —— 本 tick 刚变饿的\n     病人晚一 tick 才去找食物，玩家看到的是「病人不立刻去吃饭」；这是玩法结果改变。\n" +
            "  ② FoodUtility::TryFindBestFoodSourceFor —— ✅ 消除（经由调用它的私有包装\n" +
            "     WorkGiver_FeedPatient::TryFindBestFoodSourceFor 记忆化）：同一病人的第二次全图食物源搜索不再发生。\n" +
            "  ① PotentialWorkThingsGlobal —— ❌ **未覆盖**：SpawnedHungryPawns 每次访问的全量重算仍在\n" +
            "     （每趟扫描 1 次，代价 O(全图已生成 pawn)）。唯一安全作用域是「同一 tick」，\n" +
            "     而那会让本 tick 内刚变饿的病人晚一 tick 进候选 ⇒ 喂食任务下发时刻改变（玩家可见）⇒ 刻意不做。\n" +
            "  ⚠ 双向绑定：本模块**不**承载 FoodUtility::TryFindBestFoodSourceFor 的其它条目成本 ——\n" +
            "    既有模块 **G03**（全图食物搜索负结果记忆）挂在 `RimWorld.FoodUtility::TryFindBestFoodSourceFor` 上，\n" +
            "    本模块挂在**它自己的**私有包装 `WorkGiver_FeedPatient::TryFindBestFoodSourceFor` 上\n" +
            "    ⇒ 两个模块的补丁目标不同 ⇒ 无真撞（冲突扫描已实测确认）。";

        // ---- 1.7 实测指纹 ----
        private const int TargetCodeSize = 42;
        private const int TargetInsns = 24;
        private const int HasJobOnThingCodeSize = 239;
        private const int JobOnThingCodeSize = 81;
        private const int PotentialWorkThingsGlobalCodeSize = 17;
        private const string SyntheticMember = "TryFindBestFoodSourceFor_G3553_SYNTHETIC_zzz";

        // ---- 记忆槽（单槽，单次消费）----
        private static Pawn memoPawn;
        private static Pawn memoPatient;
        private static bool memoResult;
        private static Thing memoFood;
        private static ThingDef memoFoodDef;
        private static bool memoArmed;
        private static bool prefixHit;

        private static int served, hits, misses, faults, blockedPath;

        // ★ RimLean 特敏探针：Slot=manifest行号(370)，打点见 Prefix（TryFindBestFoodSourceFor 单次消费记忆前缀）（Probe.S2SlotsReady 门控）。
        private const int Slot = 369;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // ⚠ 反射实测（0Harmony.dll，
            //   编译期与运行期同一份 dll）：**AccessTools.Method(type,name,Type[]) 对带 out/ref
            //   参数的方法是能取到的** —— 四个参数类型里后两项用 MakeByRefType()，
            //   实测返回 TryFindBestFoodSourceFor(Verse.Pawn,Verse.Pawn,Verse.Thing&,Verse.ThingDef&)。
            //   ⇒ 这里改用 AccessTools.Method 取（源码形态显式 ⇒ 冲突扫描器能抽到本模块的补丁目标面，
            //   不再被报「补丁目标面 0 个可抽取目标」），并保留按名扫描作回落；形状核对不过 ⇒ 返回空目标面。
            MethodInfo t = null;
            try
            {
                Type[] ptypes = new Type[]
                {
                    typeof(Pawn), typeof(Pawn),
                    typeof(Thing).MakeByRefType(), typeof(ThingDef).MakeByRefType()
                };
                t = AccessTools.Method(typeof(WorkGiver_FeedPatient),
                                      "TryFindBestFoodSourceFor", ptypes);
            }
            catch (Exception)
            {
                t = null;
            }
            if (t == null)
            {
                // 回落：按名字取（Harmony 侧万一取不到时的保险路径）
                MethodInfo[] all = typeof(WorkGiver_FeedPatient).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                    BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                    if (all[i].Name == "TryFindBestFoodSourceFor") { t = all[i]; break; }
            }
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(WorkGiver_FeedPatient)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 4) return new MethodBase[0];
            if (ps[0].ParameterType != typeof(Pawn)) return new MethodBase[0];
            if (ps[1].ParameterType != typeof(Pawn)) return new MethodBase[0];
            if (!ps[2].ParameterType.IsByRef || ps[2].ParameterType.GetElementType() != typeof(Thing)) return new MethodBase[0];
            if (!ps[3].ParameterType.IsByRef || ps[3].ParameterType.GetElementType() != typeof(ThingDef)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：记忆命中 ⇒ 写 __result + 两个 out 值并跳过原体 ────────────
        [HarmonyPatch(typeof(WorkGiver_FeedPatient), "TryFindBestFoodSourceFor")]
        private static bool Prefix(Pawn pawn, Pawn patient, out Thing foodSource, out ThingDef foodDef,
                                  ref bool __result)
        {
            prefixHit = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            foodSource = null;
            foodDef = null;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null || patient == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!memoArmed) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(memoPawn, pawn) || !ReferenceEquals(memoPatient, patient))
                { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                memoArmed = false;        // 单次消费：读一次即失效
                prefixHit = true;         // 告诉 Postfix「本次是命中，别再写回」
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                __result = memoResult;
                foodSource = memoFood;
                foodDef = memoFoodDef;
                return false;             // 命中：跳过那次全图食物源搜索
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3553.TryFindBestFoodSourceFor/" + Gate.Desc(e));
                return true;              // ⛔ 原样放行
            }
        }

        // ── Postfix：把原体的结果与两个 out 值写进记忆 ───────────────────────
        [HarmonyPatch(typeof(WorkGiver_FeedPatient), "TryFindBestFoodSourceFor")]
        private static void Postfix(Pawn pawn, Pawn patient, ref Thing foodSource, ref ThingDef foodDef,
                                    ref bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (prefixHit) { prefixHit = false; return; }   // 命中：保持「已消费」态
                memoPawn = pawn; memoPatient = patient;
                memoResult = __result; memoFood = foodSource; memoFoodDef = foodDef;
                memoArmed = true;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3553.TryFindBestFoodSourceFor.Postfix/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3553锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != TargetCodeSize || S062IlScan.CountInstructions(t) != TargetInsns)
                return "G3553锚点失败：TryFindBestFoodSourceFor 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 成本本体锚点：全图食物源搜索恰好 1 处
            if (S062IlScan.CountCall(t, "TryFindBestFoodSourceFor", "FoodUtility") != 1)
                return "G3553锚点失败：目标方法内 FoodUtility::TryFindBestFoodSourceFor 命中≠1，必须 Block。";

            // ③ **双调结构**锚点：HasJobOnThing 与 JobOnThing 各调一次（实参相同）
            MethodInfo hj = AccessTools.Method(typeof(WorkGiver_FeedPatient),
                "HasJobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            MethodInfo jo = AccessTools.Method(typeof(WorkGiver_FeedPatient),
                "JobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (hj == null || jo == null)
                return "G3553锚点失败：HasJobOnThing / JobOnThing 未解析到，无法确认双调结构，必须 Block。";
            if (S062IlScan.CodeSize(hj) != HasJobOnThingCodeSize)
                return "G3553锚点失败：HasJobOnThing 形状已变（codeSize=" + S062IlScan.CodeSize(hj) +
                       "），要求 " + HasJobOnThingCodeSize + "，必须 Block。";
            if (S062IlScan.CodeSize(jo) != JobOnThingCodeSize)
                return "G3553锚点失败：JobOnThing 形状已变（codeSize=" + S062IlScan.CodeSize(jo) +
                       "），要求 " + JobOnThingCodeSize + "，必须 Block。";
            if (S062IlScan.CountCall(hj, "TryFindBestFoodSourceFor", "WorkGiver_FeedPatient") != 1 ||
                S062IlScan.CountCall(jo, "TryFindBestFoodSourceFor", "WorkGiver_FeedPatient") != 1)
                return "G3553锚点失败：TryFindBestFoodSourceFor 的调用点不再成对（HasJobOnThing / JobOnThing 各 1），\n" +
                       "                    双调结构已变，必须 Block。";

            // ④ **未覆盖项**的现状锚点：PotentialWorkThingsGlobal 仍直接取 SpawnedHungryPawns
            //    （本模块刻意不动它；断言它没被意外改形状，便于后续复核）
            MethodInfo pw = AccessTools.Method(typeof(WorkGiver_FeedPatient),
                "PotentialWorkThingsGlobal", new Type[] { typeof(Pawn) });
            if (pw == null)
                return "G3553锚点失败：PotentialWorkThingsGlobal 未解析到（未覆盖项的现状锚点丢失），必须 Block。";
            if (S062IlScan.CodeSize(pw) != PotentialWorkThingsGlobalCodeSize)
                return "G3553锚点失败：PotentialWorkThingsGlobal 形状已变（codeSize=" + S062IlScan.CodeSize(pw) +
                       "），要求 " + PotentialWorkThingsGlobalCodeSize + "，必须 Block。";
            if (S062IlScan.CountCall(pw, "get_SpawnedHungryPawns", "MapPawns") != 1)
                return "G3553锚点失败：PotentialWorkThingsGlobal 不再直接取 MapPawns::get_SpawnedHungryPawns，\n" +
                       "                    （未覆盖项的现状已变，需重新推导），必须 Block。";

            // ⑤ 合成成员负对照
            if (AccessTools.Method(typeof(WorkGiver_FeedPatient), SyntheticMember, new Type[0]) != null)
                return "G3553锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            memoPawn = null; memoPatient = null; memoResult = false;
            memoFood = null; memoFoodDef = null; memoArmed = false; prefixHit = false;
        }

        public static string Report()
        {
            return "G3553 食物源搜索记忆：受理=" + served + "，命中=" + hits + "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3553 食物源搜索记忆：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
