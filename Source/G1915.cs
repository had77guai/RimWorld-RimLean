using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI.Group;

namespace RimLean
{
    // =====================================================================
    // G1915 · lord 建筑生成/消失广播链上「落到空基类实现的虚调用」消除
    
    //
    // 消除的条目所列成本（原文节选）：
    //   "LordManager 构造时订阅 map.events.BuildingSpawned/BuildingDespawned，两个通知都简单
    //    for 循环发给 lords 全列表，每个 lord 再转发给 CurLordToil.Notify_BuildingSpawnedOnMap/
    //    Notify_BuildingDespawnedOnMap（绝大多数 toil 为空实现但虚调用照付）"
    //
    // 1.7 IL 实读（只读 IL 转储 / 只读探针脚本；
    //   Assembly-CSharp.dll，与当前基线值一致）：
    //
    //   ① Verse.AI.Group.Lord::Notify_BuildingSpawnedOnMap(Building)   body=18 / 9 条
    
    
    
    
    
    
    
    
    
    //      ⇒ 全方法**没有任何别的副作用**，它就是「读 curLordToil → 空判 → 转发」这一个动作。
    //      Lord::Notify_BuildingDespawnedOnMap(Building) 逐字节相同（body=18 / 9 条）。
    //
    //   ② Verse.AI.Group.LordToil::Notify_BuildingSpawnedOnMap(Building)  body=**1** / 1 条
    
    
    
    //      1.7 全程序集普查（分母 = 两个程序集 16,329 个类型 / 348,840 个方法）：
    //        Notify_BuildingSpawnedOnMap(Building) 命中 114 个声明，
    
    //          真正覆写 1 参 LordToil 签名的只有 **3 个**：
    
    
    //          （另有 26 条是 PsychicRitualToil 的**三参**同名方法，属另一个类族，与这条路径无关）
    //        Notify_BuildingDespawnedOnMap(Building) 同样：83 个未覆写，真覆写 3 个
    //          （PsychicRitual 30 / AssaultColonyBreaching 18 / LordToil_PartyDanceDrums 126）。
    //      ⇒ 「绝大多数 toil 为空实现但虚调用照付」这句断言在 1.7 **被 IL 逐条证实**。
    //
    // ★ 行为等价论证（本条上是零行为差异）：
    //   对「curLordToil 的运行期类型**没有**覆写该 Notify 方法」的 lord：
    
    
    //   ⇒ 此时跳过整个转发器，与原版逐字同结果。
    //   对**覆写**了的 toil（那 3 个类型）：判定为 false，**一字不差**跑原版。
    //   对 curLordToil == null 的 lord：判定为 false，走原版的 null 早退，不代劳。
    //
    // ⚠ 覆盖边界（如实声明，不夸大）：
    //   · 本模块消掉的是「转发器 + 落到 1 字节空基类的虚调用」。
    //   · LordManager 里那个 for 循环本身**仍在**（要消它需要 lord→toil 通知订阅表，
    
    //   · 本条的两个点名方法**都不是**本模块的补丁目标，逐条交代见 ContractDescription「覆盖条目」段：
    
    //
    // ⚠ 不用 transpiler：前缀短路即可整体消除（设计优先序：① 可观测就不改写、
    //   ② 精确锚点、④ transpiler 是末位手段）。也不用单独的排除句 —— 该条目无排除句。
    // =====================================================================
    [LeanModule("G1915", "lord广播链上空实现虚调用消除", 2, HostGen.V17)]
    public static class G1915
    {
        public static ModuleState State;
        public const string ContractId = "G1915.D2.6.lord-toil-empty-notify-elision.v1";

        public const string ContractDescription =
            "本模块覆盖条目（D2.6-G02-010，L53）—— ⚠ **部分覆盖 ⇒ 本条目按理由 D 记「已关闭」**；\n"
            + "点名的「建筑生成/消失事件向地图上全部 lord 无差别广播，其中绝大多数 lord 当前\n"
            + "阶段（curLordToil）对该通知是**空实现，虚调用照样照付**」这一段成本。\n"
            + "\n"
            + "改什么：地图上每发生一次「建筑生成」或「建筑消失」，游戏都会给每一个 lord 发一次通知，\n"
            + "lord 收到后再转发给自己的当前阶段对象。1.7 实读：lord 这一层的转发器只有 9 条指令，\n"
            + "而**所有阶段对象的基类默认实现只有 1 条指令（一个 ret，什么都不做）**。\n"
            + "全程序集普查（分母 16,329 个类型 / 348,840 个方法）显示：真正重写了这条通知的阶段类型\n"
            + "只有 3 个（灵能仪式、破墙袭击、派对鼓点），其余 84 个阶段类型全部沿用那个空实现。\n"
            + "也就是说绝大多数lord 的这次通知是「转手交给了空气」。\n"
            + "本模块在转发器入口先问一句「你当前阶段到底有没有重写这条通知」，\n"
            + "没有 ⇒ 这次调用必然落进那个空实现 ⇒ 直接跳过；重写了 ⇒ 一字不差走原版。\n"
            + "判断结果按阶段类型记住（类型数有界），同一类型只查一次。\n"
            + "好处：省掉的是「事件数 × lord 数」次注定落空的转发与虚调用。轰炸、拆建、火灾时期最明显。\n"
            + "本模块不承诺毫秒数，帧率收益待测。\n"
            + "\n"
            + "覆盖条目（逐条交代两个点名方法，**本条在记录中记「已关闭 / D」**）\n"
            + "  · **① `Verse.AI.BreachingGrid::Notify_BuildingStateChanged(Building)`** ——\n"
            + "    **1.7 上该条对它没有可消的成本**：实读 8 字节 / 4 条指令，全文是\n"
            + "    `ldarg.0 / ldc.i4.1 / stfld Verse.AI.BreachingGrid::cachedGridsDirty / ret`，\n"
            + "    即**只把一个失效标志位置 true**，没有任何循环或更新工作。\n"
            + "    称此处「做实质更新工作」，与 1.7 IL 不符。\n"
            + "    ⚠ 本模块**不改它**，而且**不能**改：跳过它会让 cachedGridsDirty 永远为 false，\n"
            + "      破墙网格缓存永不失效 ⇒ 袭击按陈旧网格算破墙点，是实打实的玩法事故。\n"
            + "  · **② `Verse.AI.Group.Lord::Notify_FactionRelationsChanged(Faction, FactionRelationKind)`** ——\n"
            + "    **未消除**。实读 113 字节 / 44 条指令，成本分两段\n"
            + "      (a) 先就地构造 TriggerSignal{type=8, faction, previousRelationKind} 并调\n"
            + "          `Lord::CheckTransitionOnSignal`（IL）—— 这是**全 transitions 扫描**，\n"
            + "          与条目（D2.6-G02-007）点名的是同一个热点，本模块未触及；\n"
            + "      (b) 再对**全部已生成成员**逐个 `Pawn_JobTracker::EndCurrentJob(16,1,1)`（IL-IL）——\n"
            + "          这是外交关系变化时**强制打断全体成员当前工作**的既定玩法行为，\n"
            + "          既有模块 G120 在其合同里明确写了「不碰」并指向已关闭条目 （理由 D）。\n"
            + "    ⇒ 按覆盖判定规则（点名路径缺一条即部分覆盖），** 不记已修复**；判定终态 = **已关闭 / D**。\n    【理由 D · 行为差异面】（下列三条同时成立）\n    ① 未被消除的那条所列成本，指名到方法/字段：Verse.AI.Group.Lord::Notify_FactionRelationsChanged 体内对\n       **全部**已生成成员逐个调 Verse.AI.Group.Pawn_JobTracker::EndCurrentJob(16,1,1)；以及\n       Verse.AI.BreachingGrid::Notify_BuildingStateChanged(Building) —— 1.7 实读 8 字节 / 4 条指令，\n       全文是 ldarg.0 / ldc.i4.1 / stfld Verse.AI.BreachingGrid::cachedGridsDirty / ret。\n       这两处都落在【详述】点名的「事件数 × lord 数相乘」全量广播路径上（本模块只消掉了转发器\n       落到 1 字节空基类的那一段）。\n    ② 消除它只能跳过/收窄这次广播。可观察量 = **Verse.AI.BreachingGrid::cachedGridsDirty 这个字段的取值**\n       （true / false 二值）与**每个被强制打断成员的 Pawn_JobTracker 当前 Job**（curJob 被 EndCurrentJob 打断\n       后随之重新寻路）。触发条件 = 一次「建筑生成/消失」事件（LordManager 订阅 map.events.BuildingSpawned/\n       BuildingDespawned 后 for 循环发给全部 lord）或一次外交关系变化事件（FactionRelationKind 改变）。\n    ③ 不可接受的依据（游戏规则后果，不是「性能会退化」）：①cachedGridsDirty 保持 false ⇒ 破墙网格缓存永不失效\n       ⇒ LordToil_AssaultColonyBreaching 按**陈旧网格**计算破墙点（模块合同原文：「是实打实的玩法事故」）⇒\n       玩家看到的是敌人从错误方位破墙或破不了门；②缩小强制打断范围 ⇒ 开战/结盟瞬间正在干活的殖民者继续\n       原来的工作 ⇒ 与游戏既定规则不符。两者都不是性能问题。\n"
            + "\n"
            + "另：本模块**没有**覆盖 LordManager 里那个遍历全部 lord 的 for 循环本身（消它需要\n"
            + "lord→toil 通知订阅表）；也没有覆盖 `Lord::Notify_PawnDamaged` 里那一段同样的空实现转发\n"
            + "——该方法体内**还有**必须保留的 TriggerSignal 构造，跳过整体会连带丢掉信号，\n"
            + "要只摘那一段得上 transpiler，本模块按设计优先序不做（该条在记录中记「已关闭 / D」，理由 D）。\n【理由 D · 行为差异面】（下列三条同时成立）\n  ① 未被消除的那条所列成本，指名到方法/字段：Verse.AI.Group.Lord::CheckTransitionOnSignal 内对 graph.transitions\n     的逐条遍历（每条 sources.Contains(curLordToil) + Transition::CheckSignal(signal)），以及\n     Lord::Notify_PawnDamaged / Notify_PawnAcquiredTarget / Notify_PawnLost / Notify_Clamor /\n     Notify_PawnAttemptArrested / Notify_BuildingDamaged 这 6 条同构直通路径。\n     记录【策略】列：不为 CheckTransitionOnSignal 建 curLordToil 反向索引；不做循环取指上提\n     （Transition::CheckSignal 会跑用户代码）。\n  ② 消除它只能跳过该遍历或改成预筛。可观察量 = **Lord::CheckTransitionOnSignal 的返回值（bool）**\n     与 **Lord.lastPawnHarmTick 的字段写入**。触发条件 = 一次伤害事件（近战每攻击间隔一次、远程齐射\n     数十发/tick）⇒ 跳过逐条求值后，该 signal 本可触发的 transition 不再被求值（返回值 true ⇒ false），\n     且 lastPawnHarmTick 不再更新（取值范围：true / false 二值 + 字段停在旧值）。\n  ③ 不可接受的依据（游戏规则后果，不是「性能会退化」）：CheckTransitionOnSignal 的返回值就是\n     「这条 signal 要不要让该 lord 切换行为」的判决（transition 的 CheckSignal 是它的判定入口）；\n     跳过逐条求值 ⇒ 受伤/目标获取/损失/喧嚣/逮捕/建筑受损等 signal 不再让该 lord 转移（玩家可见\n     部队不按预期转移/不撤退），且 lastPawnHarmTick 陈旧 ⇒ 以它为条件的 transition 判定读到旧值。\n"
            + "\n"
            + "安全网（R3）：① 判「未覆写」只在**运行期类型解析结果**成立时才跳，解析不到就放行原版；\n"
            + "② 任何异常一律 Block 自己并 `return true` 放行原版（⛔ catch 里绝不 return false\n"
            + "   跳体而不写结果会让这次广播静默消失）；③ 缓存容量封顶，超出即整表清空重查；\n"
            + "④ 锚点判据见 Validate：转发器必须是 18 字节且逐字节形状对得上，基类实现必须是\n"
            + "   1 字节的单条 ret —— 任一条不成立即 Block 自己，宁可不装。\n"
            + "   ⚠ 判据**不带玩家开关**：它不是节流/降频，而是「证明这次调用必然无副作用」的跳体，\n"
            + "   与 1.7 的节奏常量完全解耦，因此不适用 R4 的窗口闸。";

        // ---- 锚点常量（来自 1.7 实读，逐字节）----
        
        
        //   真相由运行时权威表 `System.Reflection.Emit.OpCodes` 反射读出并逐条比对：
        
        
        //   实测证据：运行时操作码表实读（表 226 项，与 S065IlScan.OpcodeTableEntries 一致）。
        private const int ForwarderBodyBytes = 18;
        private const int BaseEmptyBodyBytes = 1;
        private const byte OpLdarg0 = 0x02;
        private const byte OpLdfld = 0x7B;
        private const byte OpDup = 0x25;
        private const byte OpBrtrueS = 0x2D;
        private const byte OpPop = 0x26;
        private const byte OpRet = 0x2A;
        private const byte OpLdarg1 = 0x03;
        private const byte OpCallvirt = 0x6F;

        private const string LordToilFullName = "Verse.AI.Group.LordToil";
        private const string CurLordToilFieldName = "curLordToil";
        private const string NotifySpawned = "Notify_BuildingSpawnedOnMap";
        private const string NotifyDespawned = "Notify_BuildingDespawnedOnMap";

        // 阶段类型数在 1.7 是三位数（LordToil 子类 114 个声明里绝大多数不覆写），
        
        private const int MaxEntries = 4096;

        // ⚠ 静态字段一律**不给初值**（无 .cctor）⇒ Core.Gate.Passive() 的
        //   `DeclaringType.TypeInitializer != null` 判据读到的是补丁体真实形状。
        private static Dictionary<Type, bool> _spawnedCache;
        private static Dictionary<Type, bool> _despawnedCache;
        private static FieldInfo _curLordToil;

        private const int BF_Instance =
            (int)(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private static long calls, hits, misses, skipped, overflows, faults;
        // ★ 探针槽：Slot=manifest 行号(240)，四槽真实分支见 PrefixSpawned/PrefixDespawned 与 ShouldSkipEmptyToil。
        private const int Slot = 239;

        public static void Bind(ModuleState state) { State = state; }

        // ---- Targets：两个转发器，挂法相同 ⇒ 注解发现即可 ----
        // ⚠ 为什么不用 AccessTools.Method：实测（内部监视记录）在真实进程里
        //   `AccessTools.Method(typeof(LordToil), "Notify_Building*OnMap", new[]{typeof(Building)})`
        //   **返回 NULL 并抛异常**，而同形的 `typeof(Lord)` 调用正常返回。
        //   两个方法都真实存在（`LordToil members named Notify_BuildingSpawnedOnMap :
        //   Void Notify_BuildingSpawnedOnMap(Verse.Building) params=1`），
        //   ⇒ 差异来自 AccessTools 的匹配实现，不是目标不存在。
        //   Validate() 是 fail-closed 闸，绝不能把「解析器行为不一致」当成事实 ⇒ 一律用
        //   **无歧义的直接反射**（显式 BindingFlags + 精确参数类型），并逐条 assert 非空。
        private static MethodBase ResolveInstance(Type t, string name)
        {
            MethodBase m = t.GetMethod(name, (BindingFlags)BF_Instance, null,
                                       new[] { typeof(Building) }, null);
            // ⚠ 第一版把这条判据写反成 `!m.IsStatic` ⇒ **实例方法的 IsStatic 恰为 false**，
            //   于是 Lord / LordToil 上四个真实存在的实例方法全被判成「解析失败」，
            //   Validate() 立刻 fail-closed 报「签名缺失」，门分类实测 Watches() 只剩 1 条。
            //   正确形状：必须是**实例**方法才收（静态方法一律不收）。
            if (m == null || m.IsStatic) return null;
            return m;
        }

        private static MethodBase SpawnedTarget()
        {
            return ResolveInstance(typeof(Lord), NotifySpawned);
        }
        private static MethodBase DespawnedTarget()
        {
            return ResolveInstance(typeof(Lord), NotifyDespawned);
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = SpawnedTarget(), b = DespawnedTarget();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        /// <summary>
        /// 依赖面（不是补丁靶）：两个基类空实现。冲突扫描里它们只应出现在 ANCHOR_ONLY 段，
        /// ⛔ 不许因为它们出现就缩功能（那是 Validate() 的校验锚点）。
        /// </summary>
        public static MethodBase[] Watches()
        {
            var res = new List<MethodBase>();
            MethodBase s = ResolveInstance(typeof(LordToil), NotifySpawned);
            MethodBase d = ResolveInstance(typeof(LordToil), NotifyDespawned);
            if (s != null) res.Add(s);
            if (d != null) res.Add(d);
            return res.ToArray();
        }

        // ---------- Validate：锚点断言（任一条不成立即 Block 自己，fail-closed）----------
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1915要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1915仅在宿主代际 1.7 上验证过";

            MethodBase spawned = SpawnedTarget(), despawned = DespawnedTarget();
            if (spawned == null) return "G1915原Verse.AI.Group.Lord.Notify_BuildingSpawnedOnMap(Building)签名缺失";
            if (despawned == null) return "G1915原Verse.AI.Group.Lord.Notify_BuildingDespawnedOnMap(Building)签名缺失";

            MethodBase baseSpawned = ResolveInstance(typeof(LordToil), NotifySpawned);
            MethodBase baseDespawned = ResolveInstance(typeof(LordToil), NotifyDespawned);
            if (baseSpawned == null) return "G1915原LordToil.Notify_BuildingSpawnedOnMap(Building)签名缺失";
            if (baseDespawned == null) return "G1915原LordToil.Notify_BuildingDespawnedOnMap(Building)签名缺失";

            string e1 = AssertForwarder(spawned, NotifySpawned);
            if (e1 != null) return e1;
            string e2 = AssertForwarder(despawned, NotifyDespawned);
            if (e2 != null) return e2;

            string e3 = AssertEmptyBase(baseSpawned, NotifySpawned);
            if (e3 != null) return e3;
            string e4 = AssertEmptyBase(baseDespawned, NotifyDespawned);
            if (e4 != null) return e4;

            return null;
        }

        /// <summary>
        
        
        /// ⚠ 记号一律用**宿主自己模块**的 Resolve* 解析：被引用成员在宿主程序集里是 MemberRef，
        ///   拿它跟 RimLean 侧的 MetadataToken 比恒不相等（跨程序集记号相等的经典陷阱）。
        /// </summary>
        private static string AssertForwarder(MethodBase host, string notifyName)
        {
            MethodBody body = host.GetMethodBody();
            if (body == null) return "G1915锚点：Lord." + notifyName + " 取不到方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1915锚点：Lord." + notifyName + " 取不到 IL 字节";
            if (il.Length != ForwarderBodyBytes)
                return "G1915锚点：Lord." + notifyName + " 方法体=" + il.Length
                     + " 字节，要求 " + ForwarderBodyBytes + "（形状已变，跳过将不再等价 ⇒ 不装）";

            if (il[0] != OpLdarg0)  return "G1915锚点：Lord." + notifyName + " IL 不是 ldarg.0";
            if (il[1] != OpLdfld)   return "G1915锚点：Lord." + notifyName + " IL 不是 ldfld";
            if (il[6] != OpDup)     return "G1915锚点：Lord." + notifyName + " IL 不是 dup";
            if (il[7] != OpBrtrueS) return "G1915锚点：Lord." + notifyName + " IL 不是 brtrue.s";
            if (il[9] != OpPop)     return "G1915锚点：Lord." + notifyName + " IL 不是 pop";
            if (il[10] != OpRet)    return "G1915锚点：Lord." + notifyName + " IL 不是 ret";
            if (il[11] != OpLdarg1) return "G1915锚点：Lord." + notifyName + " IL 不是 ldarg.1";
            if (il[12] != OpCallvirt) return "G1915锚点：Lord." + notifyName + " IL 不是 callvirt";
            if (il[17] != OpRet)    return "G1915锚点：Lord." + notifyName + " IL 不是 ret";

            
            FieldInfo f;
            try { f = host.Module.ResolveField(BitConverter.ToInt32(il, 2)); }
            catch (Exception) { return "G1915锚点：Lord." + notifyName + " 的 ldfld 记号解析失败"; }
            if (f == null || f.Name != CurLordToilFieldName || f.DeclaringType != typeof(Lord))
                return "G1915锚点：Lord." + notifyName + " IL 读的不是 Lord.curLordToil";

            
            MethodBase m;
            try { m = host.Module.ResolveMethod(BitConverter.ToInt32(il, 13)); }
            catch (Exception) { return "G1915锚点：Lord." + notifyName + " 的 callvirt 记号解析失败"; }
            if (m == null || m.Name != notifyName || m.DeclaringType == null
                || !string.Equals(m.DeclaringType.FullName, LordToilFullName, StringComparison.Ordinal))
                return "G1915锚点：Lord." + notifyName + " IL 转发的不是 LordToil." + notifyName;

            return null;
        }

        
        private static string AssertEmptyBase(MethodBase host, string notifyName)
        {
            MethodBody body = host.GetMethodBody();
            if (body == null) return "G1915锚点：LordToil." + notifyName + " 取不到方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1915锚点：LordToil." + notifyName + " 取不到 IL 字节";
            if (il.Length != BaseEmptyBodyBytes)
                return "G1915锚点：LordToil." + notifyName + " 方法体=" + il.Length
                     + " 字节，要求 " + BaseEmptyBodyBytes + "（基类不再为空 ⇒ 跳过不再是空转 ⇒ 不装）";
            if (il[0] != OpRet)
                return "G1915锚点：LordToil." + notifyName + " 那 1 字节不是 ret";
            return null;
        }

        // ---------- 机制本体 ----------
        // ⚠ 2026-10-20 修（真程序集挂载实测：patched=0 静默零挂载）：
        //   ① 补丁方法原本**没有** [HarmonyPrefix] 标记 ⇒ Harmony 类处理器找不到任何补丁方法
        //      ⇒ 零挂载且**不报错**（Harmony 挂载对照实测：标记是必需的）。
        //   ② 本模块原本**既无类级 [HarmonyTargetMethods]、也无方法级 [HarmonyPatch]** ——
        //      也就是说容器里**根本没有告诉 Harmony 靶是谁** ⇒ 连靶都无从解析。
        //      ⇒ 改为每个补丁方法各自用方法级 [HarmonyPatch] 声明自己的靶（与 N16 / G01 同形）。
        //   ③ 形参：宿主 1.7 真值是 Lord.Notify_BuildingSpawnedOnMap(Building **b**)（host_shape 实读），
        //      补丁只用 __instance（Lord），不碰入参 ⇒ 形参名无风险。
        // ⚠ 靶的字节形状已由本模块 Validate() 逐字节断言（18 字节转发器 / 1 字节空基类），
        //   且独立 IL 实读（host_shape）与之**逐条吻合**：
        
        
        
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。
        // ⚠ Harmony 前缀极性（基本约定）：return false = 跳过原体；return true = 原体照跑。
        //   本模块只在「可证明落进空实现」时 return false；守卫、未命中、catch 全部 return true。
        // ★ 极性（基本约定）：命中 = 写结果 + **return false**（跳体）；未命中/守卫/catch = **return true**（原体照跑）。
        //   本模块被跳的原体返回 void ⇒ 无 __result 可写，故命中路径只有 return false 一件事。
        //   ⛔ 下面的 `!` 是**唯一**的取反点：ShouldSkipEmptyToil 判 true（可跳）⇒ 前缀 return false（跳体）。
        //   ⛔ catch 里 ShouldSkipEmptyToil return false ⇒ 前缀 return true ⇒ 原体照跑 ⇒
        //     **绝不会有「异常 ⇒ 跳体」**（那会让这次广播静默消失）。
        [HarmonyPatch(typeof(Lord), "Notify_BuildingSpawnedOnMap", new Type[] { typeof(Building) })]
        [HarmonyPrefix]
        private static bool PrefixSpawned(Lord __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            return !ShouldSkipEmptyToil(__instance, NotifySpawned, true);
        }

        [HarmonyPatch(typeof(Lord), "Notify_BuildingDespawnedOnMap", new Type[] { typeof(Building) })]
        [HarmonyPrefix]
        private static bool PrefixDespawned(Lord __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            return !ShouldSkipEmptyToil(__instance, NotifyDespawned, false);
        }

        /// <summary>true = 本次调用必然落进 1 字节空基类，可跳。false = 任何情况下都必须走原版。</summary>
        private static bool ShouldSkipEmptyToil(Lord lord, string notifyName, bool spawned)
        {
            bool meter = Probe.S2SlotsReady;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return false; }
            try
            {
                calls++;
                if (lord == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                FieldInfo f = CurLordToilField();
                if (f == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                object toilObj = f.GetValue(lord);
                // curLordToil == null 时原版也是直接 return；仍交回原版跑它的 null 早退，不代劳。
                if (toilObj == null) { if (meter) ModuleProbe.Miss(Slot); return false; }

                Type t = toilObj.GetType();
                if (t == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                Dictionary<Type, bool> cache = spawned ? SpawnedCache() : DespawnedCache();
                if (cache == null) { if (meter) ModuleProbe.Miss(Slot); return false; }

                bool skip;
                if (cache.TryGetValue(t, out skip)) hits++;
                else
                {
                    misses++;
                    MethodInfo m = t.GetMethod(notifyName, (BindingFlags)BF_Instance, null,
                                               new[] { typeof(Building) }, null);
                    
                    skip = m != null && m.DeclaringType != null
                        && string.Equals(m.DeclaringType.FullName, LordToilFullName, StringComparison.Ordinal);
                    if (cache.Count >= MaxEntries) { cache.Clear(); overflows++; }
                    cache[t] = skip;
                }

                if (skip) { skipped++; if (meter) ModuleProbe.Hit(Slot); return true; }
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1915.空实现判定/" + Gate.Desc(e));
                return false;   // ⛔ 出错 ⇒ return false（这里 false = **不跳**，放行原版）
            }
        }

        private static FieldInfo CurLordToilField()
        {
            if (_curLordToil == null) _curLordToil = AccessTools.Field(typeof(Lord), CurLordToilFieldName);
            return _curLordToil;
        }
        private static Dictionary<Type, bool> SpawnedCache()
        {
            if (_spawnedCache == null) _spawnedCache = new Dictionary<Type, bool>(128);
            return _spawnedCache;
        }
        private static Dictionary<Type, bool> DespawnedCache()
        {
            if (_despawnedCache == null) _despawnedCache = new Dictionary<Type, bool>(128);
            return _despawnedCache;
        }

        public static void Clear()
        {
            Dictionary<Type, bool> a = _spawnedCache, b = _despawnedCache;
            if (a != null) a.Clear();
            if (b != null) b.Clear();
        }

        public static string Diagnostics()
        {
            Dictionary<Type, bool> a = _spawnedCache, b = _despawnedCache;
            return "G1915 调用=" + calls + "｜类型缓存命中=" + hits + "｜首次判定=" + misses
                + "｜跳过空实现=" + skipped + "｜容量溢出清表=" + overflows + "｜故障=" + faults
                + "｜表(spawn/despawn)=" + (a == null ? 0 : a.Count) + "/" + (b == null ? 0 : b.Count);
        }

        public static string Report()
        {
            return "G1915 调用=" + calls + "｜类型缓存命中=" + hits + "｜首次判定=" + misses + "｜跳过空实现=" + skipped + "｜容量溢出清表=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
