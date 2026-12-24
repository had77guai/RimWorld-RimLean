using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本（**本条这部分成本的全部**）：
    //   RimWorld.PortraitsCache.cachedPortraits 是
    //   Dictionary<PortraitParams, Dictionary<Pawn, CachedPortrait>> 的**嵌套**结构。
    //   外层参数组**只增不减**：GetOrCreateCachedPortraitsWithParams 每遇一组新参数就新建内层字典挂上，
    //   RemoveExpiredCachedPortraits 只把组内过期 pawn 条目删掉，**组本身即使变空也永不回收**，
    //   全工程唯一的回收点是 Clear()（设置切换 / rebakeAtlas / 场景切换，极罕见）。
    //   ⇒ 主菜单挂过大量 UI、玩家拖过造型窗、改过分辨率之后，外层留下成堆**空桶**，
    //     而每渲染帧的 PortraitsCacheUpdate 双遍遍历、以及每次 gameplay 事件的
    //     SetDirty 全桶扫描，都必须逐个走过这些空桶 —— **扫描面单调膨胀，永不回落**。
    //
    // ── 1.7 IL 实读（1.7 版宿主）：
    //    解码统计：两程序集 92297 方法 / 91292 解码 / 2364143 指令。
    
    // GetOrCreateCachedPortraitsWithParams()：body / **14 条指令**
    
    
    
    
    //   ⚠ 全程**没有任何** Remove：这就是空桶的诞生点。
    // RemoveExpiredCachedPortraits()：body / **75 条指令** ← 本模块的补丁目标
    //   外层 foreach cachedPortraits → 每组 toRemove.Clear()；随后处理组内条目：
    
    
    //   组内 foreach toRemove：inner.Remove(pawn)
    //   末尾 toRemove.Clear()
    //   ⚠ 全程**只删内层 pawn 条目，从不删外层参数组**。
    // CachedPortrait::get_Expired()：body / **7 条指令**
    
    //   ⇒ 过期判据是 `Time.time - LastUseTime > 1f`（**1 秒真实时间**，不是 tick）。
    
    // PortraitsCacheUpdate()：body / **3 条指令**
    
    
    // SetDirty(Pawn)：body / **43 条指令** —— 外层 foreach → TryGetValue → 未脏则 Remove+Add。
    //   这就是「空桶让 SetDirty 扫描面单调上涨」的落点。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // RemoveExpiredCachedPortraits 的 **Prefix + Postfix**（不是 Transpiler、不是 IL 改写）：
    //   Prefix  记下 renderTexturesPool.Count（池是本方法**唯一**会变长的集合：
    //           只在条目真过期时 Add 一个 RT；方法体内没有任何 Remove/RemoveAt/Clear）。
    //   Postfix 若 池长度增长了 ⇒ 本帧确实发生过过期回收 ⇒ **组才可能变空**，
    //           此时才遍历 cachedPortraits，把 Count == 0 的参数组收集起来 Remove 掉。
    //   ⇒ 绝大多数帧（本帧无任何条目过期）**连一次遍历都不做**，是 O(1)。
    //   挂在 Postfix 而不是 Prefix：原版的两层 foreach 已全部结束、枚举器已释放，
    //   此时改 cachedPortraits 才安全；挂在 Prefix 会与外层 foreach 抢集合。
    //
    // ── R1（看路径不看方法名）────────────────────────────────────────────────
    //   本条点名的 5 条路径，逐条交代：
    //   ① GetOrCreateCachedPortraitsWithParams —— 是空桶的**诞生点**，不改动它；
    //      回收后同一组参数再次到来时它照常 new 一个**新的空字典**（连同新的
    //      PawnEqualityComparer），而原版是复用那个**同样是空的**残留字典。
    //      ⇒ 两者在语义上不可区分（本模块只回收 Count==0 的组，组里没有任何条目、
    //        没有任何 RenderTexture 可丢）。
    //   ② RemoveExpiredCachedPortraits —— **本模块的补丁目标**，回收点就挂在它的 Postfix 上。
    //   ③ Verse.Widgets::ThingIcon —— 高基数参数组的来源之一（婴儿 zoom 3 / 否则 1.8）。
    //      不改它；它造成的组在条目过期后变空，随后被本模块回收 ⇒ 它不再抬扫描面。
    //   ④ PortraitsCacheUpdate —— 每帧双遍遍历的驱动者。不改它；
    //      空桶不再存在 ⇒ 双遍遍历的趟数回到「活跃组数」，不再单调膨胀。
    //   ⑤ Pawn_HealthTracker::MakeDowned —— SetDirty 的触发点之一。不改它；
    //      SetDirty 的 O(组数) 全扫描宽度同样回到活跃组数。
    //
    // ── R2（逐路径核对）：本条的成本**有且只有一项** ——
    //   「残留空桶使每帧 PortraitsCacheUpdate 双遍历与 SetDirty 的全量扫描成本单调上涨」。
    //   该成本的**唯一成因**就是空桶存在；本模块让空桶不再存在 ⇒ 该项成本被完全消除。
    //   ⚠ **不覆盖**的部分必须写清楚，以明确本模块的边界：
    
    //       桶内逐条目的 get_Expired / IsAnimated 一条未少 ⇒ 该项仍有未覆盖部分。
    
    //       缺少 pawn→组 反向索引，仍需全桶遍历 ⇒ 该项仍有未覆盖部分。
    
    //       本模块一个字节都没碰。
    //
    // ── R3（安全阀）────────────────────────────────────────────────────────
    //   见 ContractDescription 的「安全阀」段，逐条列出。
    //
    // ── R4（生效性检查）───────────────────────────────────────────────────────
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：触发条件是「本帧 RT 池是否变长」，
    //   一个纯状态判据，与任何 tick / 帧常量完全解耦，**不存在「窗口 < 节奏 ⇒ 静默空转」**。
    //   为留档仍读出 1.7 的真实节奏常量：过期判据 `Time.time - LastUseTime > 1f`（1 秒真实时间）。
    
    
    //   ⇒ 空桶诞生后**至多 1 秒真实时间 + 1 帧**即被回收，不存在长尾滞留。
    [LeanModule("G1456", "肖像缓存空参数组回收", 2, HostGen.V17), HarmonyPatch]
    public static class G1456
    {
        public static ModuleState State;
        private const int Slot = 177;
        public const string ContractId = "G1456.D8.5.portrait-cache-empty-group-reap.v1";

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "RimWorld.PortraitsCache.cachedPortraits（Dictionary<PortraitParams,\n" +
            "  Dictionary<Pawn,CachedPortrait>>）的**外层参数组只增不减**——组内 pawn 条目被过期回收后，\n" +
            "  组本身即使变空也永不回收，全工程唯一回收点是 Clear（设置切换/rebakeAtlas/场景切换，极罕见）。\n" +
            "  残留空桶使每渲染帧的 PortraitsCacheUpdate 双遍遍历与每次 gameplay 事件的 SetDirty 全桶扫描\n" +
            "  成本单调上涨且永不回落。\n" +
            "覆盖范围（逐项核对，逐项交代）\n" +
            "   —— 本条这部分成本**有且只有一项**（空桶抬高的扫描面），成因唯一，机制完全消除。\n" +
            "1.7 IL 实读（1.7 版宿主）\n" +
            "  GetOrCreateCachedPortraitsWithParams  14 条指令：TryGetValue 未命中即 new 内层字典 +\n" +
            "    callvirt Add(params,inner)，**全程无任何 Remove** —— 空桶的诞生点\n" +
            "  RemoveExpiredCachedPortraits           75 条指令（补丁目标）：外层 foreach + 内层 foreach\n" +
            "    IL call CachedPortrait::get_Expired（命中数=1）→ 真则 toRemove.Add(pawn) 且\n" +
            "    IL renderTexturesPool.Add(rt)；**只删内层条目、从不删外层组**\n" +
            "  CachedPortrait::get_Expired             7 条指令：Time::get_time - LastUseTime >\n" +
            "    **IL ldc.r4 1** ⇒ 过期 = 1 秒**真实时间**（非 tick）\n" +
            "  PortraitsCacheUpdate                     3 条指令：call RemoveExpired + call SetAnimatedDirty\n" +
            "    驱动面 Verse.Root::Update **IL** call PortraitsCacheUpdate（每渲染帧）\n" +
            "  SetDirty(Pawn)                           43 条指令：外层 foreach → TryGetValue → Remove+Add\n" +
            "改什么：RemoveExpiredCachedPortraits 的 **Prefix + Postfix**（不改任何 IL、不用 Transpiler）\n" +
            "  Prefix  记下 renderTexturesPool.Count（该池是本方法体内**唯一**会变长的集合——\n" +
            "          只在条目真过期时 Add 一个 RT，方法体内没有任何 Remove/RemoveAt/Clear）；\n" +
            "  Postfix 若池长度增长了 ⇒ 本帧确实发生过过期回收 ⇒ 组才可能变空，此时才遍历\n" +
            "          cachedPortraits，把 Count==0 的参数组收集后 Remove 掉。\n" +
            "  ⇒ 本帧无任何条目过期时**连一次遍历都不做**（O(1)）。\n" +
            "  挂 Postfix 而非 Prefix：原版两层 foreach 已结束、枚举器已释放，此时改集合才安全。\n" +
            "**明确不覆盖**（不得据此认为下列各项已被覆盖）\n" +
            "  ·  每帧双遍扫描的**每条目**那半（桶内逐条目的 get_Expired / IsAnimated\n" +
            "    一条未少）⇒ 该项仍有未覆盖部分；\n" +
            "  ·  SetDirty 的 O(桶数)（缺 pawn→组 反向索引，仍需全桶遍历）⇒ 该项仍有未覆盖部分；\n" +
            "  ·  多界面各持独立 RT（参数不同就该有不同 RT，本模块一字未碰）。\n" +
            "行为差异面（点名会变的东西）\n" +
            "  ① **玩家可见面：无。** 判据是内层字典 Count==0，即该组**一个条目都没有**、\n" +
            "     一个 RenderTexture 都不持有（过期条目的 RT 在本方法内已被送回 RT 池）。\n" +
            "  ② 同一组参数再次被请求时：原版复用那个**空**的残留字典，本模块让\n" +
            "     GetOrCreateCachedPortraitsWithParams 照常 new 一个新的空字典（连同新的\n" +
            "     PawnEqualityComparer）。两者语义不可区分 —— 空字典里没有任何可丢的状态。\n" +
            "  ③ 显存：**不减也不增**。空组不持有 RT，被回收的组也不持有 RT。\n" +
            "  ④ 时机：空桶诞生后至多「1 秒真实时间 + 1 帧」内被回收，不存在长尾滞留。\n" +
            "安全阀\n" +
            "  1. 补丁目标缺失 / 指令条数 != 75 / 方法内 CachedPortrait::get_Expired 的 call 命中数 != 1\n" +
            "     ⇒ Validate 返回非 null ⇒ Block 自己，模块不装；\n" +
            "  2. 判据自带负对照：同一成员 get_Expired 在邻近真实方法 SetAnimatedPortraitsDirty 内\n" +
            "     必须为 0，且 get_Dirty 在本方法内必须为 0；任一不成立即 Block（证明判据能失败）；\n" +
            "  3. 两个静态字段 cachedPortraits / renderTexturesPool 任一解析不到或类型不符\n" +
            "     ⇒ Validate 返回非 null ⇒ Block；\n" +
            "  4. 门未开（Gate.CanUse 假）⇒ Prefix/Postfix 直接 return，一个字段都不碰；\n" +
            "  5. Postfix 体内**任何**异常都被吞掉并 Gate.Block，绝不向游戏主循环抛出；\n" +
            "  6. 只 Remove **Count==0** 的组；判定用非泛型 IDictionary/ICollection，\n" +
            "     不触碰任何具体键/值类型，也不写任何玩家存档字段、不改任何 Def；\n" +
            "     ⇒ 全覆盖，本模块已完全覆盖该项成本。";

        // 1.7 实测指纹（RemoveExpiredCachedPortraits 指令条数）
        private const int ExpectedInstr = 75;

        private static MethodBase Target;
        private static FieldInfo FCached, FPool;
        private static AccessTools.FieldRef<IDictionary> fCachedRef;
        private static AccessTools.FieldRef<ICollection> fPoolRef;
        private static MethodBase MGetExpired, MGetDirty, MSetAnimated;
        private static int poolBefore;
        private static long evictions, sweeps, groupsReaped, noEvictFrames, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(RimWorld.PortraitsCache),
                "RemoveExpiredCachedPortraits", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言 + 负对照，**不依赖 Targets() 已跑过** ────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1456要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1456宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(RimWorld.PortraitsCache),
                "RemoveExpiredCachedPortraits", new Type[0]);
            if (self == null) return "G1456原RimWorld.PortraitsCache.RemoveExpiredCachedPortraits()缺失（补丁目标不存在）";
            Target = self;

            // ⚠ get_Expired / get_Dirty 挂在**嵌套**类型 PortraitsCache+CachedPortrait 上，
            //   不在 PortraitsCache 本身。按名字解析嵌套类型，避免在源码里写死嵌套类型名
            //   （它的可见性未验证，写死会 CS0122），也让断言在任何可见性下都成立。
            Type cachedPortrait = NestedType("CachedPortrait");
            if (cachedPortrait == null) return "G1456原嵌套类型 PortraitsCache+CachedPortrait 解析失败（回收判据失效）";

            MGetExpired = AccessTools.Method(cachedPortrait, "get_Expired", new Type[0]);
            if (MGetExpired == null) return "G1456原RimWorld.PortraitsCache.CachedPortrait.get_Expired缺失（回收判据失效）";
            MGetDirty = AccessTools.Method(cachedPortrait, "get_Dirty", new Type[0]);
            if (MGetDirty == null) return "G1456原RimWorld.PortraitsCache.CachedPortrait.get_Dirty缺失（负对照无法构造）";
            MSetAnimated = AccessTools.Method(typeof(RimWorld.PortraitsCache),
                "SetAnimatedPortraitsDirty", new Type[0]);
            if (MSetAnimated == null) return "G1456原RimWorld.PortraitsCache.SetAnimatedPortraitsDirty()缺失（负对照方法缺失）";

            FCached = AccessTools.Field(typeof(RimWorld.PortraitsCache), "cachedPortraits");
            if (FCached == null || !FCached.IsStatic || !typeof(IDictionary).IsAssignableFrom(FCached.FieldType))
                return "G1456原PortraitsCache.cachedPortraits静态字典字段缺失或类型不符（回收判据失效）";
            FPool = AccessTools.Field(typeof(RimWorld.PortraitsCache), "renderTexturesPool");
            if (FPool == null || !FPool.IsStatic || !typeof(ICollection).IsAssignableFrom(FPool.FieldType))
                return "G1456原PortraitsCache.renderTexturesPool静态列表字段缺失或类型不符（触发判据失效）";
            try
            {
                fCachedRef = AccessTools.StaticFieldRefAccess<IDictionary>(FCached);
                fPoolRef = AccessTools.StaticFieldRefAccess<ICollection>(FPool);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1456", e); fCachedRef = null; fPoolRef = null; }

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1456原RemoveExpiredCachedPortraits IL 解码失败：" + why;
            if (body.Count != ExpectedInstr)
                return "G1456原RemoveExpiredCachedPortraits 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 75；不符说明方法体已变，须重新取证）";

            // 锚点：过期判据在本方法内必须恰为 1 次调用
            int nExpired = CountCall(body, MGetExpired);
            if (nExpired != 1)
                return "G1456原方法内 CachedPortrait::get_Expired 命中数=" + nExpired + "，要求1（过期回收锚点）";

            // ★负对照①：get_Dirty 是**另一个**成员，在本方法内必须为 0 —— 证明判据能失败
            int nDirtyHere = CountCall(body, MGetDirty);
            if (nDirtyHere != 0)
                return "G1456负对照失败：本方法内 CachedPortrait::get_Dirty 命中数=" + nDirtyHere + "，要求0";

            // ★负对照②：同一成员 get_Expired 在邻近真实方法 SetAnimatedPortraitsDirty 内必须为 0
            List<G240.Ins> anim; string why2;
            if (!TryDecode(MSetAnimated, out anim, out why2))
                return "G1456对照方法 SetAnimatedPortraitsDirty IL 解码失败：" + why2;
            int nAnim = CountCall(anim, MGetExpired);
            if (nAnim != 0)
                return "G1456负对照失败：SetAnimatedPortraitsDirty 内的 get_Expired 命中数=" + nAnim + "，要求0";
            // 同时证明对照方法本身解出了非空体（避免「对照方法解不出来所以恒 0」的假阴性）
            if (anim.Count == 0)
                return "G1456负对照失败：SetAnimatedPortraitsDirty 解出 0 条指令，对照无效";

            // ★负对照：确认解析到的是本补丁目标本体，不是同名别处成员
            if (self.Name != "RemoveExpiredCachedPortraits" || self.DeclaringType != typeof(RimWorld.PortraitsCache))
                return "G1456目标解析异常：补丁目标=" + (self.DeclaringType == null ? "null" : self.DeclaringType.FullName)
                       + "::" + self.Name;

            return null;
        }

        // ── Prefix：记下 RT 池长度（本方法体内池只增不减 ⇒ 增量 == 本帧过期数）──
        [HarmonyPrefix]
        public static void Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            poolBefore = -1;
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }   // 运行时降级门
            try
            {
                ICollection pool = fPoolRef != null ? fPoolRef() : null;
                poolBefore = pool != null ? pool.Count : -1;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1456", e); poolBefore = -1; }
        }

        // ── Postfix：原版两层 foreach 全部结束后，回收已变空的参数组 ────────────
        [HarmonyPostfix]
        public static void Postfix()
        {
            bool meter = Probe.S2SlotsReady;
            if (State == null || !Gate.CanUse(State)) return;
            if (poolBefore < 0) { if (meter) ModuleProbe.Fallback(Slot); return; }                          // Prefix 没取到池 ⇒ 本帧不动
            try
            {
                ICollection pool = fPoolRef != null ? fPoolRef() : null;
                if (pool == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                noEvictFrames++;
                if (pool.Count <= poolBefore) { if (meter) ModuleProbe.Miss(Slot); return; }            // 本帧无过期 ⇒ 桶不会变空 ⇒ O(1) 返回
                evictions += pool.Count - poolBefore;

                IDictionary cached = fCachedRef != null ? fCachedRef() : null;
                if (cached == null || cached.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return; }

                sweeps++;
                List<object> dead = null;
                foreach (DictionaryEntry kv in cached)
                {
                    IDictionary inner = kv.Value as IDictionary;
                    if (inner == null || inner.Count != 0) continue;
                    if (dead == null) dead = new List<object>();
                    dead.Add(kv.Key);
                }
                if (dead == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                // 非泛型 IDictionary.Remove 返回 void，因此用**计数差**而不是返回值来记账，
                // 避免把「其实没删掉」也记成回收成功。
                int before = cached.Count;
                for (int i = 0; i < dead.Count; i++) cached.Remove(dead[i]);
                int removed = before - cached.Count;
                if (removed > 0) { groupsReaped += removed; State.Hits += removed; if (meter) ModuleProbe.Hit(Slot); } else if (meter) ModuleProbe.Miss(Slot);
                dead.Clear();
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1456.空参数组回收/" + Gate.Desc(ex));
            }
        }

        public static void Clear()
        {
            evictions = sweeps = groupsReaped = noEvictFrames = faults = 0;
            poolBefore = -1;
        }

        public static string Report()
        {
            return "G1456 过期条目=" + evictions + "｜扫组帧=" + sweeps + "｜回收空组=" + groupsReaped + "｜无过期帧=" + noEvictFrames + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1456 过期条目=" + evictions + "｜扫组帧=" + sweeps +
                "｜回收空组=" + groupsReaped + "｜无过期帧=" + noEvictFrames +
                "｜判据故障=" + faults + "｜指令条数指纹=" + ExpectedInstr;
        }

        // 按名字解析嵌套类型（不写死嵌套类型名，兼容其可见性）
        private static Type NestedType(string name)
        {
            foreach (Type t in typeof(RimWorld.PortraitsCache)
                         .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                if (t.Name == name) return t;
            return null;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want)        {
            int n = 0;
            foreach (G240.Ins c in body)
                if ((c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && c.operand is MethodBase mb && mb == want) n++;
            return n;
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                d[(short)v] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1456", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1456", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G1456", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G1456", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G1456", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
