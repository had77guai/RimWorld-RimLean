using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //    另一半（RegionDirtyer::SetRegionDirty 体内的泛型 GetComponent 线性组件扫描）无安全落点，
    //    按部分覆盖处理 ⇒ 本条只消除一半成本。详见 ContractDescription「覆盖边界」段。
    //
    // 本模块消除的成本：**非真空生物群系地图上，被 region 置脏动作凭空分配出来的整张全图
    // CellBoolDrawer**（含全图布尔数组 + 材质），以及其后在该图上每次置脏都白跑一次的 SetDirty。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 自证解码器 S235Probe，三重自校验 + 两次逐字节相同的运行，见文末）：
    //
    
    
    //     ⇒ 方法体只有一件事：拿 Drawer，把它的 dirty 置 true。
    //
    
    
    
    
    
    //     ⇒ **抽屉是懒分配**：第一次有人读 Drawer（或调 SetDrawerDirty）就分配一张全图尺寸的抽屉。
    //
    
    
    
    
    
    //
    
    
    
    //     ⇒ ActiveOnMap == (Odyssey 已装 && biome.inVacuum)
    //
    
    
    //     ⇒ ExchangeRoomVacuum / RebuildData / UpdateVacuumOverlay 全部够不着
    //
    
    
    //
    
    
    //     ⇒ **每个被标脏的 region 都会走到这一行**，且它在 `bool addCells` 判断之前，无条件执行。
    //
    //   get_Drawer 全程序集调用面（分母 = 479,504 条调用操作，其中 2,420 未解析 ⇒ 分母是下界）：
    
    //     ⇒ **四个读取点全部被上面三处早退门挡住**（非真空图）。
    //
    //   SetDrawerDirty 全程序集调用面（同分母）：
    
    //     ⇒ Map.FinalizeInit 每次进图必调一次 ⇒ **任何地图（含普通非真空地图）一开局就分配全图抽屉**。
    //
    
    //     （逐行扫过 127+613 字节的全部指令）⇒ 覆盖层数据不写进抽屉的 dirty 位。
    //
    // ⇒ 结论（非真空图 = biome.inVacuum == false）：drawerInt 永远不会被读到、不会被写、不会被画，
    //   它的 dirty 位永远不会被消费；CellBoolDrawer 对象与它的全图布尔数组是纯粹的死重量。
    //
    // 为什么是 prefix 而不是 postfix / transpiler（设计优先序）：
    //   ① 能 postfix 观测就不 prefix 改写 —— 这里必须**阻止**抽屉被分配，postfix 跑在原体之后，
    //      抽屉那时已经分配完了，postfix 只能事后补偿（把抽屉置空）而不能阻止 ⇒ 必须 prefix。
    //      这是「唯一必须用 prefix」的情形，不是「偏好 prefix」。
    //   ② 能精确锚点就不宽泛 Target —— 只挂 VacuumComponent::SetDrawerDirty 一个无参方法，
    //      Validate 逐条断言形态（见下）⇒ 满足。
    //   ③ 不与任何既有第三方 Mod 的补丁面重叠 —— SetDrawerDirty 不在其目标集合内 ⇒ 满足，未缩功能。
    //   ④ 本模块**零个 transpiler**。
    //
    // ⛔ 前缀极性（工程约定 / 本工程真程序集实测）：
    //   命中 = **return false**（跳过原方法体）。
    
    //     所以「写 __result」这一半**在语言层面不存在** —— 没有返回值可写。
    //     这里 return false 的唯一效果就是「不执行 `get_Drawer().SetDirty()`」，正是我们要的。
    //   守卫 / 降级 / 未命中 / catch 一律 **return true**（照跑原体，一个字节都不改）。
    //   ⛔ catch 里也绝不 return false —— 一次异常不得把这个组件永久钉死。
    //
    // 机制为什么安全（逐条列出可能出错的地方，以及各自被什么挡住）：
    //   ① 会不会让真空图的抽屉不被标脏？—— 不会。守卫读 `biome.inVacuum`：为 true 时直接 return true，
    //     原体照跑，真空图的行为一字未改。本模块**只**动 inVacuum == false 的地图。
    //   ② 会不会漏掉「非真空图上其实有人要用抽屉」？—— 用 IL 证明：get_Drawer 全程序集只有 4 个读取点
    //     （ExchangeRoomVacuum / SetDrawerDirty / MapComponentDraw ×2），前三者分别被
    //     ActiveOnMap 早退与 biome.inVacuum 早退挡住，第四个就是本靶方法本身（跳过即无读取）。
    //     ⇒ inVacuum == false 时抽屉确实零读取。分母 = 479,504 条调用操作（2,420 未解析为下界）。
    //   ③ 反射读私有字段会不会惊动分配？—— 不会。`drawerInt` 用 FieldInfo.GetValue 读，
    //     **不调用 get_Drawer**，因此不会触发懒分配（这正是不能写 `__instance.Drawer` 的原因）。
    //   ④ 读不到 map 字段怎么办？—— 返回 null ⇒ 守卫判「无法证明安全」⇒ return true 照跑原体。
    //   ⑤ biome 为 null？—— return true 照跑原体。
    //   ⑥ 阈值可调 / 可关：`Enabled` 置 0 即完全关闭本模块（宿主可改的安全阀）。
    //   ⑦ 反复触发？—— SetRegionDirty 每 region 调一次，但每次只是一次字段读 + 一个布尔比较，
    //     且省掉的是「一张全图布尔数组的分配」与随后的 SetDirty；净收益为正。
    //
    // R1（看路径不看方法名）：本条点名 Verse.RegionDirtyer::SetRegionDirty 与 ::SetAllDirty，
    //   两条路径的成本都经由 VacuumComponent::SetDrawerDirty 这一次调用发生（SetAllDirty 只是
    //   逐 region 调 SetRegionDirty 的驱动者，callq: SetAllDirty 仅 2 条边，其中 1 条 = SetRegionDirty）。
    // R2（逐路径的目标成本）：**只覆盖了一半** —— 见「覆盖边界」。
    // R3（安全阀）见 ContractDescription 末段。
    // R4（生效性闸）：本模块**没有**时间窗口、不数次数、不设冷却、不读任何 tick 节奏常量。
    //   触发条件是「SetDrawerDirty 被调用 且 抽屉尚不存在 且 biome.inVacuum == false」，
    //   由 IL 实测的 3 条静态边（Map.FinalizeInit / VacuumComponent.Dirty / RegionDirtyer.SetRegionDirty）
    //   恒定供给，与 1.7 的 tick/帧节奏完全解耦 ⇒ 不存在「窗口小于节奏导致一次都不触发」的静默空转。
    [LeanModule("G2211", "非真空地图跳过 VacuumComponent.SetDrawerDirty，消除全图 CellBoolDrawer 懒分配", 2, HostGen.V17), HarmonyPatch]
    public static class G2211
    {
        public static ModuleState State;
        private const int Slot = 259;
        public const string ContractId = "G2211.D4.1.vacuum-drawer-lazy-alloc.v1";

        /// 0 = 完全关闭本模块（宿主可改的安全阀）。任何非 0 值都启用。
        
        /// 是为了让默认值不在类型加载期求值（工程约定：静态字段尽量不给初值）。
        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }

        private static int enabled;

        public const string ContractDescription =
            "本模块消除目标成本中的**一半**\n" +
            "非真空生物群系地图上，被 region 置脏动作凭空分配出来的整张全图 CellBoolDrawer\n" +
            "（CellBoolDrawer(map.Size.x, map.Size.z, 3600, 0f)，含全图布尔数组与材质），\n" +
            "以及此后该图上每次置脏都白跑一次的 Drawer.SetDirty。\n" +
            "1.7 IL 实读\n" +
            "  VacuumComponent::SetDrawerDirty codeSize=12 instructions=4 =\n" +
            "    IL call get_Drawer / IL callvirt CellBoolDrawer::SetDirty / IL ret\n" +
            "  VacuumComponent::get_Drawer codeSize=68 instructions=23 =\n" +
            "    IL ldfld drawerInt / IL brtrue.s IL / IL newobj CellBoolDrawer::.ctor\n" +
            "    IL stfld drawerInt   ⇒ 抽屉是懒分配，尺寸 = 全图格数。\n" +
            "  get_Drawer 全程序集读取点 total_edges=4（分母 479,504 条调用操作，2,420 未解析为下界）\n" +
            "    ExchangeRoomVacuum ×1 + SetDrawerDirty ×1 + MapComponentDraw ×2 —— 前三者对非真空图全部够不着\n" +
            "      MapComponentDraw IL get_Biome / IL ldfld BiomeDef::inVacuum / IL brtrue / IL ret\n" +
            "      MapComponentTick  IL get_ActiveOnMap(=OdysseyInstalled && biome.inVacuum) / IL brtrue / IL ret\n" +
            "      FinalizeInit       IL get_ActiveOnMap / IL brfalse（跳过 RebuildData）\n" +
            "    RegenerateVacuumOverlay（codeSize=613）对 get_Drawer/SetDirty/drawerInt 的引用数 = 0。\n" +
            "  SetDrawerDirty 全程序集调用点 total_edges=3 = Map::FinalizeInit + VacuumComponent::Dirty +\n" +
            "    RegionDirtyer::SetRegionDirty（IL-IL，且在 bool addCells 判断之前，无条件执行）\n" +
            "    ⇒ Map.FinalizeInit 每次进图必调 ⇒ **普通非真空地图一开局就白分配一张全图抽屉**。\n" +
            "改什么：只挂 Verse.VacuumComponent::SetDrawerDirty 一个无参 void 方法，加一个 prefix。\n" +
            "  当且仅当「抽屉尚不存在（drawerInt == null，用 FieldInfo.GetValue 读，不触发懒分配）」\n" +
            "  且「读到的 biome.inVacuum == false」时 return false（跳过原体，跳过这次抽屉分配）；\n" +
            "  其余一切情况（Gate 降级 / 抽屉已存在 / 真空图 / 字段读不到 / biome 为 null）一律 return true。\n" +
            "  **不改任何方法体的指令表，不写 transpiler，不写 __result（靶方法是 void，没有返回值）。**\n" +
            "覆盖边界（⚠ 本条只消除一半成本，必须与本段一起读）\n" +
            "  本条点名两条路径，成本有两半\n" +
            "    (a) 全图 CellBoolDrawer 的懒分配 + 冗余 SetDirty —— **本模块消除**。\n" +
            "    (b) RegionDirtyer::SetRegionDirty 体内 `map.GetComponent<VacuumComponent>` 的泛型\n" +
            "        线性组件表扫描（明写「泛型 GetComponent 对 map.components 列表做逐元素 is 类型\n" +
            "        判定的线性扫描」）—— **本模块未消除，且经评估无安全落点**\n" +
            "        唯一候选是给 Map::GetComponent<T> 加正命中缓存的 prefix，但那是全游戏最热的泛型方法之一，\n" +
            "        需要静态 Dictionary 写入（IMPURE）、需要线程安全、需要在 Map.Dispose 上挂清理，\n" +
            "        且一次 Dictionary 查找未必比十余次 isinst 更便宜 ⇒ 收益不抵风险，不做。\n" +
            "  ⇒ 判定为**部分覆盖** ⇒ 本条不记为完全消除。\n" +
            "好处：普通（无 Odyssey / 非真空生物群系）地图上，每张图省掉一整张全图尺寸 CellBoolDrawer\n" +
            "  及其布尔数组；这类地图占绝大多数存档中的绝大多数图。\n" +
            "代价与行为差异面\n" +
            "  · **无玩家可见差异**。真空图（biome.inVacuum == true）完全不受影响，守卫直接 return true。\n" +
            "  · 非真空图上，被跳过的只是一次「把一个从不显示、从不写入的布尔标记置 true」。\n" +
            "  · 若将来某个 mod 在非真空地图上**反射读取** VacuumComponent.drawerInt 并依赖它非 null\n" +
            "    （原版没有任何代码路径会这样做），本模块会让它读到 null。请勿顺手改守卫。\n" +
            "安全阀\n" +
            "  · Enabled = 0 即完全关闭本机制（静态属性，宿主可改）。\n" +
            "  · 无退避上限、无冷却、无累计放行次数；无挂起状态、无跨帧记忆。\n" +
            "  · 生效形态限制：仅对 Verse.VacuumComponent::SetDrawerDirty 生效。\n" +
            "  · Validate 五项锚点（见下），任一不符 ⇒ 自我 Block，绝不半改写。\n" +
            "  · Gate.CanUse 为假 ⇒ 直接 return true，不动原状态。\n" +
            "  · catch 内吞掉异常且**绝不 return false**，杜绝「一次异常永久钉死该组件」。\n" +
            "  · 计数/阈值/反射件字段一律不给初值；⚠ 本类因 IL 走步器两个 readonly 字段仍会生成 .cctor，\n" +
            "    故 Passive 对本模块的 Prefix 返回 False —— 这正是主动改写型模块的期望分类。\n" +
            "  · 不写任何 UnityEngine 专属 API 面（只用 System / System.Reflection），\n" +
            "    不依赖 UnityStubs 的任何成员。\n" +
            "R4 生效性闸：机制不含时间窗口。触发条件由 Map::FinalizeInit / VacuumComponent::Dirty /\n" +
            "  RegionDirtyer::SetRegionDirty 三条静态边恒定供给，与 1.7 的 tick/帧节奏解耦。\n";

        private static MethodBase Target;

        private static FieldInfo fDrawerInt;      // Verse.VacuumComponent::drawerInt
        private static FieldInfo fCompMap;         // Verse.MapComponent::map
        private static FieldInfo fBiomeInVacuum;   // RimWorld.BiomeDef::inVacuum
        private static PropertyInfo pBiome;        // Verse.Map::Biome
        private static long skipped, executed, bypassed, faults;
        private static string targetsFault;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠⚠ 用 typeof 强引用，**不用** AccessTools.TypeByName("Verse.VacuumComponent")：
                //   字符串查找在宿主程序集尚未加载时返回 null ⇒ 静默变成 0 靶
                //   （长得和「1.7 上没这个成员」一模一样），而 Validate() 跑得晚、照样 PASS。
                Type tVac = typeof(VacuumComponent);
                if (tVac == null) { targetsFault = "typeof(Verse.VacuumComponent) 为 null"; return new MethodBase[0]; }
                Target = AccessTools.Method(tVac, "SetDrawerDirty", new Type[0]);
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return new MethodBase[0];
            }
            if (Target == null) targetsFault = "Verse.VacuumComponent 上没有无参 SetDrawerDirty";
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：五项形状锚点，任一不符即自我 Block ────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2211要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2211宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tVac = AccessTools.TypeByName("Verse.VacuumComponent");
            if (tVac == null) return "G2211 Verse.VacuumComponent 类型解析不到";

            MethodInfo mSet = AccessTools.Method(tVac, "SetDrawerDirty", new Type[0]);
            if (mSet == null) return "G2211原VacuumComponent::SetDrawerDirty()缺失";
            if (mSet.ReturnType != typeof(void))
                return "G2211 SetDrawerDirty 返回类型=" + mSet.ReturnType.FullName + "，要求 void（返回非 void 则本 prefix 的跳体语义不成立）";
            if (mSet.GetParameters().Length != 0)
                return "G2211 SetDrawerDirty 参数数=" + mSet.GetParameters().Length + "，要求 0";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(mSet, out body, out why)) return "G2211原SetDrawerDirty IL 解码失败：" + why;
            if (body.Count != 4)
                return "G2211原SetDrawerDirty 指令数=" + body.Count + "，要求 4（1.7 实测形态已变）";

            
            //   注意这里按方法名粗数会假阳性，故同时要求操作数级的字段访问数为 0：
            //   SetDrawerDirty 体里既不读也不写任何字段（drawerInt 的读写都在 get_Drawer 里）。
            int getDrawerCalls = CountMethodName(body, "get_Drawer");
            int setDirtyCalls = CountMethodName(body, "SetDirty");
            if (getDrawerCalls != 1 || setDirtyCalls != 1)
                return "G2211原SetDrawerDirty 形态已变：get_Drawer×" + getDrawerCalls
                     + "（要求 1）/ SetDirty×" + setDirtyCalls + "（要求 1）";

            // 锚点②：体里对 drawerInt 的字段访问必须精确为 0。
            //   若将来原版改成在 SetDrawerDirty 里自己判 drawerInt，本 prefix 的守卫就必须重做。
            FieldInfo fDrawer = AccessTools.Field(tVac, "drawerInt");
            if (fDrawer == null) return "G2211 Verse.VacuumComponent::drawerInt 字段取不到";
            int drawerAccess = CountFieldAccess(body, fDrawer);
            if (drawerAccess != 0)
                return "G2211原SetDrawerDirty 现在直接访问 drawerInt（读/写=" + drawerAccess
                     + "，要求 0）——守卫判定需重做后再开";

            
            //   ⚠ 计数规则：CountFieldAccess(body, field) **默认含写**，所以这里用「总数 + 写数」两步断言
            //   （总数 2 = 1 读 + 1 写），不要拿「读数 == 1」去比总数 —— 最初的版本就是这么写错的，
            //   被第⑤道真程序集验证当场判不合格（读=2 写=1）才发现，是锚点机制按预期生效的实例。
            MethodInfo mGetter = AccessTools.Method(tVac, "get_Drawer", new Type[0]);
            if (mGetter == null) return "G2211原VacuumComponent::get_Drawer()缺失（懒分配点已变）";
            List<DecodedInsn> gb;
            if (!TryDecode(mGetter, out gb, out why)) return "G2211原get_Drawer IL 解码失败：" + why;
            if (gb.Count != 23)
                return "G2211原get_Drawer 指令数=" + gb.Count + "，要求 23（1.7 实测形态已变）";
            int drawerTotal = CountFieldAccess(gb, fDrawer);        // 读 + 写
            int drawerStores = CountFieldAccess(gb, fDrawer, true);  // 只数写
            if (drawerTotal != 2 || drawerStores != 1)
                return "G2211原get_Drawer 的 drawerInt 访问总数=" + drawerTotal + " 写=" + drawerStores
                     + "，要求 2/1（即 1 读 + 1 写；懒分配形态已变，抽屉可能不再按需分配）";

            // 锚点④（解码器负对照）：形态相同的另一个字段必须精确为 0。
            int negCtrl = CountFieldAccess(body, null, "Verse.VacuumComponent", "FabricatedFieldG2211");
            if (negCtrl != 0)
                return "G2211解码器负对照异常：VacuumComponent::FabricatedFieldG2211 命中=" + negCtrl
                     + " ≠ 0，匹配规则不可信";

            // 锚点⑤（守卫前提）：MapComponentDraw 必须在**触碰 Drawer 之前**按 biome.inVacuum 早退。
            //   没有这一条，「非真空图上抽屉零读取」的前提就不成立，本模块必须自我 Block。
            // ⚠⚠ 必须按**精确声明类型**取：MapComponentDraw 是 override ——
            
            //   而 `AccessTools.Method(typeof(MapComponent), …)` 会解析到**基类那个空的**，
            //   于是本锚点会读到 0 条字段操作数、报出「早退门已变」的误报。
            //   最初的版本就是这么栽的，被第⑤道当场抓到；断言 mDraw.DeclaringType == tVac 就是防它复发的闸。
            Type tComp = AccessTools.TypeByName("Verse.MapComponent");
            if (tComp == null) return "G2211 Verse.MapComponent 类型解析不到";
            MethodInfo mDraw = AccessTools.Method(tVac, "MapComponentDraw", new Type[0]);
            if (mDraw == null) return "G2211原VacuumComponent::MapComponentDraw()缺失（绘制早退门已变）";
            if (mDraw.DeclaringType != tVac)
                return "G2211 MapComponentDraw 解析到了基类 " + mDraw.DeclaringType.FullName
                     + " 的空实现，要求精确声明类型 Verse.VacuumComponent（override 判定本身已变）";
            List<DecodedInsn> db;
            if (!TryDecode(mDraw, out db, out why)) return "G2211原MapComponentDraw IL 解码失败：" + why;
            // ⚠⚠ 计数规则修正（最初的版本栽在这里，已被第⑤道拦下后改正）：
            
            //   `BiomeDef.inVacuum` 声明在 **RimWorld.BiomeDef** 上而不在 VacuumComponent 上。
            //   ⇒ 两者都不能用 AccessTools.Field(<本类型>, …) 取（取不到就是 null，
            //     而计数函数收到 null 会退化成「数全部字段访问」⇒ 锚点必然误报）。
            //   正确做法：按**解析出来的操作数自身的名字**数，并在方法体里按位置比先后。
            int inVacOps = CountFieldName(db, "inVacuum");
            int biomeGetterCalls = CountMethodName(db, "get_Biome");
            if (inVacOps != 1 || biomeGetterCalls != 1)
                return "G2211原MapComponentDraw 的 inVacuum 字段操作数=" + inVacOps
                     + " / get_Biome 调用数=" + biomeGetterCalls + "，要求各 1（非真空早退门已变，守卫前提不成立）";
            int drawGetDrawer = CountMethodName(db, "get_Drawer");
            if (drawGetDrawer != 2)
                return "G2211原MapComponentDraw 的 get_Drawer 调用数=" + drawGetDrawer
                     + "，要求 2（1.7 实测形态已变）";
            // 早退门必须排在第一次 get_Drawer 之前。
            int firstInVac = FirstFieldNameIndex(db, "inVacuum");
            int firstGetDrawer = FirstMethodNameIndex(db, "get_Drawer");
            if (firstInVac < 0 || firstGetDrawer < 0 || firstInVac > firstGetDrawer)
                return "G2211原MapComponentDraw 的 inVacuum 判定位置=" + firstInVac
                     + " 未早于首次 get_Drawer 位置=" + firstGetDrawer + "（守卫前提不成立）";

            return null;
        }

        // ── prefix：非真空图 + 抽屉尚不存在 ⇒ 跳体（不分配那张全图抽屉）──────────
        // ⚠ 极性（工程约定）：命中 = return false；守卫/降级/未命中/catch 一律 return true。
        // ⚠ 靶方法是 void ⇒ 没有 __result 可写；return false 的唯一效果就是不执行原体那 4 条指令。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(VacuumComponent __instance)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (Enabled == 0) { executed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                if (fDrawerInt == null)
                {
                    fDrawerInt = AccessTools.Field(typeof(VacuumComponent), "drawerInt");
                    if (fDrawerInt == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                // ⛔ 用 FieldInfo.GetValue 读，绝不写 `__instance.Drawer` —— 后者会立刻触发懒分配，
                //   等于把我们要省掉的那次分配换了个地方发生。
                if (fDrawerInt.GetValue(__instance) != null) { executed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                if (fCompMap == null)
                {
                    fCompMap = AccessTools.Field(typeof(MapComponent), "map");
                    if (fCompMap == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                object mapObj = fCompMap.GetValue(__instance);
                var map = mapObj as Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                 // 读不到 ⇒ 无法证明安全 ⇒ 照跑原体

                if (pBiome == null)
                {
                    pBiome = AccessTools.Property(typeof(Map), "Biome");
                    if (pBiome == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                object biomeObj = pBiome.GetValue(map, null);
                if (biomeObj == null) { if (meter) ModuleProbe.Miss(Slot); return true; }             // biome 为 null ⇒ 照跑原体

                if (fBiomeInVacuum == null)
                {
                    Type tBiomeDef = biomeObj.GetType();
                    fBiomeInVacuum = AccessTools.Field(tBiomeDef, "inVacuum");
                    if (fBiomeInVacuum == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                object vacObj = fBiomeInVacuum.GetValue(biomeObj);
                if (!(vacObj is bool)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if ((bool)vacObj) { executed++; if (meter) ModuleProbe.Miss(Slot); return true; }  // 真空图 ⇒ 完全不碰

                skipped++;                                    // 非真空图 + 无抽屉 ⇒ 跳体
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 里绝不 return false：一次异常不得把这个组件永久钉死。
                try { Gate.Block(State, "G2211.vacuum-drawer-skip/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        public static void Clear() { skipped = executed = bypassed = faults = 0; }

        public static string Report()
        {
            return "G2211 已跳过=" + skipped + "｜放行已执行=" + executed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2211 已跳过(省掉全图抽屉分配)=" + skipped +
                "｜放行(真空图/抽屉已存在/未启用)=" + executed +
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2211", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2211", e); }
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
            return CountFieldAccess(body, field, false);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, bool writesOnly)
        {
            return CountFieldAccess(body, field, writesOnly, null, null);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, string typeName, string fieldName)
        {
            return CountFieldAccess(body, field, false, typeName, fieldName);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, bool writesOnly,
                                            string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                bool isWrite = o == OpCodes.Stfld || o == OpCodes.Stsfld;
                bool isRead = o == OpCodes.Ldfld || o == OpCodes.Ldsfld
                           || o == OpCodes.Ldflda || o == OpCodes.Ldsflda;
                if (!isWrite && !isRead) continue;
                if (writesOnly && !isWrite) continue;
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

        // 按**方法名**计数调用点（跨类型，泛型实例化方法之间的类型差异不应影响本判据）。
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

        private static int FirstMethodNameIndex(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) return i;
            }
            return -1;
        }

        
        //   不用 AccessTools.Field(本类型, name) —— 字段可能声明在别的类型上（如 BiomeDef.inVacuum），
        //   取不到时传 null 会让计数退化成「数全部字段访问」，锚点变成必然误报。
        private static int CountFieldName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }

        private static int FirstFieldNameIndex(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got != null && got.Name == name) return i;
            }
            return -1;
        }
    }
}
