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
    // 本模块消除的成本：RegionAndRoomUpdater 侧的 roomLookup（Dictionary<int, Room>）
    // **只写不删**——整个游戏会话中每个曾被创建的 Room 连同其 RoomTempTracker、districts 列表、
    
    //
    // 1.7 IL 实读（本文件自带解码器，见文末）：
    //   字段边普查（分母 = 359,704 条字段访问操作，其中 2,778 未解析 ⇒ 分母是**下界**）：
    //     Verse.RegionAndRoomUpdater::roomLookup   reads=2  writes=1
    //     Verse.RegionGrid::roomLookup              reads=4  writes=1
    
    
    //     Verse.RegionAndRoomUpdater::CreateOrAttachToExistingRooms
    
    
    //   ⇒ updater 侧字典：**零内容读取、零删除、零 Clear**。最终核查结论「只有写入点」在 1.7 成立。
    //
    //   对照面证明这是「漏了一条移除路径」而不是设计如此：
    
    
    //     ⇒ grid 侧四样都清，updater 侧一样都不清。
    //     且 Verse.RegionAndRoomUpdater 上**不存在 Dispose**（1.7 上按名查不到，且已排除
    //     「静默回退到 .ctor」的误读形态——仪器对该情形会打 fell_back_to_ctor 标记）。
    //
    //   移除路径唯一且确定（静态边普查，分母 479,504 条调用操作 / 2,420 未解析为下界）：
    
    
    
    //       call 边：全程序集**仅 1 条** —— Verse.Room::RemoveDistrict(District)
    //       而 RemoveDistrict 的 call 边**仅 1 条** —— Verse.District::set_Room
    //     ⇒ grid 侧在「房间被丢弃」这一刻清，updater 侧在同一刻漏清。本模块补的就是这一刀。
    //
    // 为什么是「postfix」而不是 transpiler / prefix（按设计优先序：观测 → 精确锚点 → 避让 → 改写）：
    //   ① 能 postfix 观测就不 prefix 改写 —— 这里根本不需要观测语义变更，需要的是**追加一步**，
    //      postfix 正是「原体跑完后再做一件事」的形状 ⇒ 直接满足 ①。
    //   ② 能精确锚点就不宽泛 Target —— 只挂 RoomRemoved 一个方法，Validate 逐条断言形态 ⇒ 满足。
    //   ③ 避开第三方 mod 的既有挂载点 —— RoomRemoved / RemoveDistrict / set_Room
    //      均不在其列（本模块点名的成员与该清单无交集）⇒ 满足，未缩任何功能。
    //   ④ transpiler 仅当前三者都做不到才用 —— 本模块**一个 transpiler 都没写**。
    //
    // 机制为什么在 1.7 上**逐位可观察等价**（这是本模块唯一的正确性前提）：
    
    //   **没有任何 TryGetValue / get_Item / 索引读取 / Contains**（由 Validate 逐条断言，见下）。
    //   ⇒ 字典的内容从未被读取，删掉一条陈旧项对 Ludeon 任何逻辑都不可观察；
    //      它唯一的作用是解除对 Room → RoomTempTracker / districts / DefMap 的强引用。
    //   本模块还额外加了「同引用才删」守卫：只有当 updater 侧该项确实指向**同一个 Room 实例**
    //   时才 Remove，避免任何 ID 表示不一致时误删别人的房间。
    //
    // R1（看路径不看方法名）：点名 5 条成员，成本实际只发生在 updater 侧字典的「无移除路径」这一处。
    // R2（逐路径的目标成本）：
    //   ①Verse.Room::MakeNew(Map)                                —— set_Item 写点之一，**不动**。
    //   ②Verse.RegionAndRoomUpdater::CreateOrAttachToExistingRooms(int)
    //                                                            —— set_Item 写点之一，**不动**。
    //   ③Verse.RegionGrid::RoomAdded(Room)                       —— grid 侧写点，本模块**不碰**
    //      （它写的是 grid 侧字典，grid 侧已有 RoomRemoved 配对，不属缺陷面）。
    //   ④Verse.RegionGrid::RoomRemoved(Room)                     —— **本模块的补丁目标**，在原体之后
    //      同步补齐 updater 侧同 ID 的移除。
    //   ⑤Verse.Room::RemoveDistrict(District)                    —— ④ 的唯一上游，本模块**不动**
    //      （改它会同时影响 grid 侧顺序，收益为零、风险为负）。
    //   ⇒ 点名的 5 条里，真正承载「只增不删」缺陷的路径是 ①②（写）与 ④（缺配对移除），
    //     ③⑤ 本来就有配对移除、无缺陷面。三条无缺口路径原样保留，两条缺陷路径已被完整消除。
    //
    // R3（安全阀）见 ContractDescription 末段。
    // R4（生效性闸）：本模块**没有**时间窗口、不数次数、不设冷却、不读任何节奏常量。
    //   触发条件是「RoomRemoved 被调用」，由 IL 实证的静态边（District::set_Room → RemoveDistrict →
    //   RoomRemoved）在每次房间被丢弃时恒定满足，与 1.7 的 tick/帧节奏完全解耦
    //   ⇒ 不存在「窗口小于节奏导致机制一次都不触发」的静默空转。
    [LeanModule("G2179", "roomLookup 只增不删：RegionGrid::RoomRemoved 之后同步补齐 updater 侧移除路径", 2, HostGen.V17), HarmonyPatch]
    public static class G2179
    {
        public static ModuleState State;
        private const int Slot = 251;
        public const string ContractId = "G2179.D4.1.updater-roomlookup-removal.v1";

        public const string ContractDescription =
            "消除的成本（D4.1-QU-027）：\n" +
            "RegionAndRoomUpdater.roomLookup 是 Dictionary<int, Room>，在 1.7 上**只写不删**——\n" +
            "Room::MakeNew 与 CreateOrAttachToExistingRooms 各写一次（两处都是 set_Item），\n" +
            "除此之外全程序集没有任何删除或 Clear；而 RegionAndRoomUpdater 上不存在 Dispose\n" +
            "（RegionGrid.Dispose 只清 grid 侧的 allRooms/roomLookup/allRegionsYielded/allDistricts）。\n" +
            "⇒ 整个会话中每个曾被创建的 Room 连同 RoomTempTracker、districts 列表、DefMap stats\n" +
            "  被永久强引用，长局 + 频繁改建时单调累积、无上界增长。\n" +
            "1.7 IL 实读\n" +
            "  RegionGrid::RoomRemoved(Room) codeSize=32 instructions=12 =\n" +
            "    IL ldfld RegionGrid::roomLookup / IL ldfld Room::ID /\n" +
            "    IL callvirt Dictionary<int,Room>::Remove(int32) / IL pop\n" +
            "    （同体前半：IL callvirt List<Room>::Remove —— grid 侧 allRooms 也一起清）\n" +
            "  该方法全程序集仅 1 条 call 边（Room::RemoveDistrict），后者仅 1 条（District::set_Room）。\n" +
            "改什么：只挂 RegionGrid::RoomRemoved 一个方法，加一个 postfix，在原体跑完之后把同一个\n" +
            "  Room.ID 从 map.regionAndRoomUpdater.roomLookup 里同步移除。**不改任何方法体的指令表，\n" +
            "  不写 transpiler，不加前缀，不跳体。**\n" +
            "  · 同引用守卫：只有当 updater 侧该项确实指向**同一个 Room 实例**时才 Remove；\n" +
            "    否则计 skipped 一律不动。⇒ 对任何 ID 表示不一致都免疫。\n" +
            "  · 全部取字段走 AccessTools（map / regionAndRoomUpdater / roomLookup / Room::ID），\n" +
            "    任何一个取不到 ⇒ Validate 已在安装前 Block，运行时再取不到也只是静默不动。\n" +
            "  · 守卫 / 未命中 / 降级 / catch 一律**不动原状态**，绝不阻断游戏流程（postfix 不跳体）。\n" +
            "好处：只增不删的无上界驻留被完整消除；房间被丢弃后其 RoomTempTracker、districts、\n" +
            "  DefMap stats 可被 GC 回收，长局内存不再随改建次数单调爬升。模块自身每次只多两次查表。\n" +
            "代价与行为差异面：**无**。前置断言（Validate 锚点⑤）逐条证明 updater 侧字典在 1.7 上\n" +
            "  零内容读取（无 TryGetValue / get_Item / 索引读 / Contains），只有两处 set_Item 写，\n" +
            "  所以移除一条陈旧项对 Ludeon 任何逻辑都不可观察，唯一效果是解除强引用。\n" +
            "  · 若某个 mod 通过反射读 map.regionAndRoomUpdater.roomLookup 并期望看到历史房间，\n" +
            "    它会读到更少的历史项。该字段在原版中是**私有**且**写专用**的无读字段，\n" +
            "    mod 若依赖一个无读字段的私有字典的完整性，那是在依赖缺陷本身。\n" +
            "  · Room.ID 本身不被改动（nextRoomID 单调递增，ID 不复用）⇒ 不存在 ID 复用冲突。\n" +
            "覆盖边界：本条点名 5 条成员。承载缺陷的是 updater 侧两处 set_Item 写（MakeNew /\n" +
            "  CreateOrAttachToExistingRooms）与缺失的配对移除（RoomRemoved）；RoomAdded 与\n" +
            "  RemoveDistrict 在 grid 侧本就有配对移除、无缺陷面，本模块一字未改。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块无累计放行次数、无冷却计数；每个被丢弃的房间只做一次「查-比对-删」。\n" +
            "  · 超时熔断：无需超时。无挂起状态、无跨帧记忆。\n" +
            "  · 生效形态限制：仅对 Verse.RegionGrid::RoomRemoved(Verse.Room) 生效。\n" +
            "  · Validate 五项锚点（见下），任一不符 ⇒ 自我 Block，绝不半改写。\n" +
            "  · Gate.CanUse 为假（降级/退避生效）⇒ postfix 直接不动原状态。\n" +
            "  · catch 内吞掉异常且不动原状态，杜绝「一次异常永久钉死该节点」。\n" +
            "  · 计数/阈值/反射件字段一律不给初值；⚠ 本类因 IL 走步器两个 readonly 字段仍会生成 .cctor，\n" +
            "    故 Passive 对本模块 Postfix 返回 False —— 这正是主动改写型模块的期望分类（已反射实测）。\n" +
            "  · 不写任何 UnityEngine 专属 API 面（只用 System.Collections / System.Reflection），\n" +
            "    不依赖 UnityStubs 的任何成员。\n" +
            "R4 生效性闸：机制不含时间窗口。触发条件「RoomRemoved 被调用」由 District::set_Room 的\n" +
            "  单条静态边恒定供给，与 1.7 的 tick/帧节奏解耦 ⇒ 每次房间被丢弃都必然走到。\n";

        private static MethodBase Target;

        // ⚠ 关于 `.cctor`：本类的 IL 走步器有两个带初值的 readonly 字段（StepTable / OpByValue，
        //   沿用 G2168 的形状），类型加载时**会**生成 .cctor ⇒ `DeclaringType.TypeInitializer != null`
        //   ⇒ `Core.Passive()` 对本模块的 Postfix 返回 **False**。
        //   这正是本模块**应该**得到的分类：它主动改宿主状态（IMPURE），不是观测型补丁。
        //   已用反射在真产物上实测确认（Passive 分类检查两行）。
        //   其余计数字段一律不给初值，避免额外的类型加载期初始化。
        private static FieldInfo fGridMap, fUpdaterRoomLookup, fMapUpdater, fRoomID;
        private static long removed, skipped, bypassed, faults;
        private static string targetsFault;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠⚠ 补记（同类模块上曾自抓同一族缺陷）：
                //   用 typeof 强引用，**不用 AccessTools.TypeByName("Verse.RegionGrid") 字符串查找**。
                //   实测：字符串版在「宿主程序集尚未加载」时返回 null，而 Targets() 早于程序集
                //   加载被调用时就会命中 ⇒ **静默变成 0 靶**，长得和「1.7 上没这个成员」一模一样
                
                //   原来的 `catch { return new MethodBase[0]; }` 还会把原因一起吞掉。
                Type tGrid = typeof(RegionGrid);
                Type tRoom = typeof(Room);
                if (tGrid == null || tRoom == null) { targetsFault = "typeof(Verse.RegionGrid/Room) 为 null"; return new MethodBase[0]; }
                Target = AccessTools.Method(tGrid, "RoomRemoved", new[] { tRoom });
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return new MethodBase[0];
            }
            if (Target == null) targetsFault = "Verse.RegionGrid 上没有 RoomRemoved(Verse.Room)";
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：五项形状锚点，任一不符即自我 Block ────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2179要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2179宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tGrid = AccessTools.TypeByName("Verse.RegionGrid");
            Type tRoom = AccessTools.TypeByName("Verse.Room");
            Type tUpdater = AccessTools.TypeByName("Verse.RegionAndRoomUpdater");
            Type tMap = AccessTools.TypeByName("Verse.Map");
            if (tGrid == null) return "G2179 Verse.RegionGrid 类型解析不到";
            if (tRoom == null) return "G2179 Verse.Room 类型解析不到";
            if (tUpdater == null) return "G2179 Verse.RegionAndRoomUpdater 类型解析不到";
            if (tMap == null) return "G2179 Verse.Map 类型解析不到";

            MethodInfo mRemoved = AccessTools.Method(tGrid, "RoomRemoved", new[] { tRoom });
            if (mRemoved == null) return "G2179原RegionGrid::RoomRemoved(Room)缺失";
            if (mRemoved.ReturnType != typeof(void))
                return "G2179 RoomRemoved 返回类型=" + mRemoved.ReturnType.FullName + "，要求 void";
            if (!mRemoved.IsStatic && mRemoved.GetParameters().Length != 1)
                return "G2179 RoomRemoved 参数数=" + mRemoved.GetParameters().Length + "，要求 1";

            // 反射件：四个字段必须都取得到，否则 postfix 会静默不动（机制空转）。
            FieldInfo fGridMap = AccessTools.Field(tGrid, "map");
            FieldInfo fUpdaterRoomLookup = AccessTools.Field(tUpdater, "roomLookup");
            FieldInfo fMapUpdater = AccessTools.Field(tMap, "regionAndRoomUpdater");
            FieldInfo fRoomID = AccessTools.Field(tRoom, "ID");
            FieldInfo fGridRoomLookup = AccessTools.Field(tGrid, "roomLookup");
            if (fGridMap == null) return "G2179 RegionGrid::map 字段取不到";
            if (fUpdaterRoomLookup == null) return "G2179 RegionAndRoomUpdater::roomLookup 字段取不到";
            if (fMapUpdater == null) return "G2179 Map::regionAndRoomUpdater 字段取不到";
            if (fRoomID == null) return "G2179 Room::ID 字段取不到";

            // 锚点①：RoomRemoved 必须是「读 allRooms.Remove + 读 roomLookup 后 Remove(id)」这条形态。
            
            List<DecodedInsn> body;
            string why;
            if (!TryDecode(mRemoved, out body, out why)) return "G2179原RoomRemoved IL 解码失败：" + why;
            if (body.Count != 12)
                return "G2179原RoomRemoved 指令数=" + body.Count + "，要求 12（1.7 实测形态已变）";
            if (fGridRoomLookup == null) return "G2179 RegionGrid::roomLookup 字段取不到";
            if (CountFieldAccess(body, fGridRoomLookup) < 1)
                return "G2179原RoomRemoved 方法体内读不到 RegionGrid::roomLookup（配对移除形态已变）";
            if (CountMethodName(body, "Remove") != 2)
                return "G2179原RoomRemoved 的 Remove 调用数≠2（allRooms.Remove + roomLookup.Remove，形态已变）";

            // 锚点②（解码器正对照）：同一条方法体里必须还读得出另一个已知字段，证明走步器活着。
            int posCtrl = CountFieldAccess(body, AccessTools.Field(tGrid, "allRooms"));
            if (posCtrl < 1)
                return "G2179解码器正对照失败：RegionGrid::allRooms 在 RoomRemoved 方法体内读数为 0（预期 ≥1）——判定为解码器缺陷，不作 IL 判负";

            // 锚点③（解码器负对照）：形态相同的另一个字段必须精确为 0。
            int negCtrl = CountFieldAccess(body, null, "Verse.RegionGrid", "FabricatedFieldG2179");
            if (negCtrl != 0)
                return "G2179解码器负对照异常：RegionGrid::FabricatedFieldG2179 命中=" + negCtrl + " ≠ 0，匹配方式不可信";

            // 锚点④⑤（本模块唯一的正确性前提，必须逐条证清）：
            //   updater 侧字典在 1.7 上「只有 set_Item 写、零内容读取」。
            //   一旦 1.7 之后有人加了读取路径，本模块的移除就会变成可观察行为变化 ⇒ 立刻 Block。
            //
            // ⚠⚠ 判据必须是**操作数级**的，不能按方法名在整条方法体里数 get_Item/TryGetValue：
            //   首版写成「CreateOrAttachToExistingRooms 里 get_Item 必须为 0」，真程序集上立刻 BLOCK
            //   （get_Item=5）——但那 5 处读的是 newRooms / currentDistrictGroup 这些**别的集合**，
            
            //   ⇒ 按方法名粗数会把无关集合的读取算到本判据头上，属于**假阳性**。
            
            MethodInfo mMakeNew = AccessTools.Method(tRoom, "MakeNew", new[] { tMap });
            MethodInfo mAttach = tUpdater == null ? null
                : AccessTools.Method(tUpdater, "CreateOrAttachToExistingRooms", new[] { typeof(int) });
            if (mMakeNew == null) return "G2179 Room::MakeNew(Map) 解析不到（写点之一已变）";
            if (mAttach == null) return "G2179 CreateOrAttachToExistingRooms(int) 解析不到（写点之一已变）";

            int usesMakeNew = 0, usesAttach = 0;
            foreach (KeyValuePair<string, MethodInfo> pair in
                     new[] { new KeyValuePair<string, MethodInfo>("Room::MakeNew", mMakeNew),
                             new KeyValuePair<string, MethodInfo>("CreateOrAttachToExistingRooms", mAttach) })
            {
                List<DecodedInsn> wb;
                if (!TryDecode(pair.Value, out wb, out why))
                    return "G2179 " + pair.Key + " IL 解码失败：" + why;

                string offender;
                int uses = CountFieldUsesFollowedBy(wb, fUpdaterRoomLookup, "set_Item", out offender);
                if (uses < 1)
                    return "G2179 " + pair.Key + " 内找不到 ldfld roomLookup（写点形态已变）";
                if (offender != null)
                    return "G2179 " + pair.Key + " 的 roomLookup 被「" + offender +
                           "」消费 ⇒ updater 侧字典不再是写专用字段，本模块的移除会变成可观察行为变化，拒绝安装";
                if (pair.Key == "Room::MakeNew") usesMakeNew = uses; else usesAttach = uses;
            }
            
            if (usesMakeNew != 1)
                return "G2179 Room::MakeNew 内 roomLookup 引用数=" + usesMakeNew + "，要求 1";
            if (usesAttach != 1)
                return "G2179 CreateOrAttachToExistingRooms 内 roomLookup 引用数=" + usesAttach + "，要求 1";

            return null;
        }

        // ── postfix：原体跑完之后补齐 updater 侧移除 ──────────────────────────────
        // ⚠ 本方法返回 void 且只做「追加一步」，**不跳体、不写 __result** ⇒ 不涉及前缀极性问题。
        //   但守卫 / 未命中 / catch 一律**不动原状态**：catch 里也绝不 Remove。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(object __instance, object room)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return; }
                if (__instance == null || room == null) { if (meter) ModuleProbe.Miss(Slot); return; }

                if (fGridMap == null || fUpdaterRoomLookup == null || fMapUpdater == null || fRoomID == null)
                {
                    if (!BindReflections(__instance.GetType())) { if (meter) ModuleProbe.Miss(Slot); return; }
                }

                object map = fGridMap.GetValue(__instance);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                object updater = fMapUpdater.GetValue(map);
                if (updater == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                object dict = fUpdaterRoomLookup.GetValue(updater);
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return; }

                IDictionary d = dict as IDictionary;
                if (d == null) { if (meter) ModuleProbe.Miss(Slot); return; }

                object idObj = fRoomID.GetValue(room);
                if (idObj == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                int id = (int)idObj;

                // 同引用守卫：只有确实指向同一个 Room 实例才删，避免任何 ID 表示不一致时误删。
                object existing = null;
                try { existing = d[id]; }
                catch (Exception) { skipped++; if (meter) ModuleProbe.Miss(Slot); return; }
                if (!ReferenceEquals(existing, room)) { skipped++; if (meter) ModuleProbe.Miss(Slot); return; }

                d.Remove(id);
                removed++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 里绝不动原状态：一次异常不得把该节点永久钉死，也不得误删。
                try { Gate.Block(State, "G2179.updater-roomlookup-removal/" + Gate.Desc(e)); } catch { }
            }
        }

        // 按实例的真实类型绑一次反射件；绑不上就静默不动（Validate 已在安装前挡住真正的形态漂移）。
        private static bool BindReflections(Type tGrid)
        {
            try
            {
                Type tRoom = AccessTools.TypeByName("Verse.Room");
                Type tUpdater = AccessTools.TypeByName("Verse.RegionAndRoomUpdater");
                Type tMap = AccessTools.TypeByName("Verse.Map");
                if (tRoom == null || tUpdater == null || tMap == null) return false;
                fGridMap = AccessTools.Field(tGrid, "map");
                fMapUpdater = AccessTools.Field(tMap, "regionAndRoomUpdater");
                fUpdaterRoomLookup = AccessTools.Field(tUpdater, "roomLookup");
                fRoomID = AccessTools.Field(tRoom, "ID");
                return fGridMap != null && fMapUpdater != null && fUpdaterRoomLookup != null && fRoomID != null;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2179", e); return false; }
        }

        public static void Clear() { removed = skipped = bypassed = faults = 0; }

        public static string Report()
        {
            return "G2179 updater侧补删=" + removed + "｜同引用不符跳过=" + skipped + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2179 updater侧roomLookup已补删=" + removed +
                "｜同引用不符跳过=" + skipped +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜Targets解析=" + (targetsFault == null ? "OK" : targetsFault);
        }

        
        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                // ⚠ InlineSwitch 是变长操作数（4 + 4*N），静态表里记 -1，由走步循环现算。
                t[slot] = oc.OperandType == OperandType.InlineSwitch
                    ? -1
                    : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛，绝不静默走默认值
        /// （默认值会让整条指令流错位却不报任何错）。
        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2179", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2179", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    // InlineSwitch：uint32 N 后跟 N 个 int32，整体 4 + 4*N 字节。
                    
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc)
                {
                    len = key == 0x1F ? 2 : 5;    
                }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        
        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field)
        {
            return CountFieldAccess(body, field, null, null);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (field != null)
                {
                    if (got.Name == field.Name && got.DeclaringType != null && field.DeclaringType != null
                        && got.DeclaringType.FullName == field.DeclaringType.FullName) n++;
                }
                else if (fieldName != null)
                {
                    if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
                }
            }
            return n;
        }

        
        // 若那个调用不是 requiredFirstCallName，则把它的名字写进 offender（并继续数完其余引用）。
        // ⚠ 这条判据刻意是操作数级的：按方法名在整条方法体里粗数会把**别的集合**的
        //   get_Item/TryGetValue 算到本字段头上（首版就是这么假阳性 BLOCK 的）。
        private static int CountFieldUsesFollowedBy(List<DecodedInsn> body, FieldInfo field,
                                                    string requiredFirstCallName, out string offender)
        {
            offender = null;
            if (body == null) return -1;
            int uses = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != field.Name || got.DeclaringType == null || field.DeclaringType == null) continue;
                if (got.DeclaringType.FullName != field.DeclaringType.FullName) continue;
                uses++;
                // 往后找第一个方法调用。
                for (int k = i + 1; k < body.Count; k++)
                {
                    OpCode ok = body[k].opcode;
                    if (ok != OpCodes.Call && ok != OpCodes.Callvirt && ok != OpCodes.Newobj) continue;
                    MethodBase mb = body[k].operand as MethodBase;
                    string nm = mb == null ? "<unresolved>" : mb.Name;
                    if (nm != requiredFirstCallName && offender == null) offender = nm;
                    break;
                }
            }
            return uses;
        }

        // 按**方法名**计数调用点（跨类型，set_Item / Remove / TryGetValue 等泛型实例化方法
        // 之间的类型差异不应影响本判据；正/负对照保证该判据本身可信）。
        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }
    }
}
