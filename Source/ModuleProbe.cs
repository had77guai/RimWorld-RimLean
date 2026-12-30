using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace RimLean
{
    // =====================================================================
    
    //
    // 本文件**只建机制，不插桩**：51 个模块一个都没碰（首版边界），
    // 因此所有计数值在首版恒 0 —— 这是「没插桩」的**预期**读数，不是缺陷。
    //
    // 四条轴各自独立、互不复用：
    //   · 副作用轴 ProbeSideFx（PURE / IMPURE / UNKNOWN）
    //   · 效果见证轴 slotEntered[] + Witness()
    //   · manifest 登记轴 Manifest[]（编译期锚点 + fail-closed）
    //   · 回滚轴 ProbeAbMask（运行期位掩码，不重编）
    //
    // ★ 弃用 ModuleState.Hits/Misses：实测 15/51 模块根本不写它，却照打
    
    //   slotHit/slotMiss 是**新槽**，与 ModuleState 的两个 long 无任何关系。
    // =====================================================================

    /// <summary>副作用轴。UNKNOWN = 「还没判」，**不等于 PURE**，也不等于安全。</summary>
    public enum ProbeSideFx { PURE = 0, IMPURE = 1, UNKNOWN = 2 }

    /// <summary>计时模式枚举。首行 ab_schema 块登记其定义（paired|ab|none）。
    /// 本版只登记模式取值，窗口机制留待后续版本。</summary>
    public enum ProbeTimerMode { none = 0, paired = 1, ab = 2 }

    /// <summary>降级原因码。**grep 的是这一段**；自由文本另存 why。
    
    /// 且 Gate.Desc 强制禁换行 —— 三条都会让「按文本 grep」失效。码是闭集、不漂、可 grep。</summary>
    public enum ProbeReason
    {
        NONE = 0,
        R_BLOCK_GATE = 1,
        R_BLOCK_MANIFEST_MISSING = 2,
        R_BLOCK_SIDEFX_NOT_PURE = 3,
        R_BLOCK_WITNESS_INERT = 4,
        R_BLOCK_WITNESS_NONE = 5,
        R_BLOCK_ANCHOR_MISSING = 6,
        R_BLOCK_ANCHOR_NOT_UNIQUE = 7,
        R_AB_MASK_OFF = 8,
        R_SLOT_OUT_OF_RANGE = 9,
        
        /// ⚠ 必须**独立成码**而不是并进 R_BLOCK_WITNESS_INERT：并进去的话，
        /// 「三槽全 0」与「部分槽恒 0」在 JSONL 首行的 <c>unpaired</c> 字段里就不可区分了，
        /// 而这两者的**排查方向完全不同**（前者=补丁完全没做事；后者=某个分支整段没走到）。
        /// 也绝不能让它落到 NONE：那会让「部分惰性」变成**准入放行**（fail-open）。</summary>
        R_BLOCK_WITNESS_PARTIAL = 10
    }

    /// <summary>效果见证轴的读数。INERT = 「形状对了、补丁进来了、但没做事」——
    /// 这是 `Passive()` 把空补丁判为合格（F1）而形状门又跳过自家补丁（F2）
    /// 时**唯一能机械检出**的状态。</summary>
    /// <summary>PARTIAL_INERT = 「进来了，且**部分**槽有配对，但至少一槽恒为 0」。
    
    ///   删掉 Hit+Miss、只留 Fallback 仍读 PAIRED ⇒ 整体让路、什么都没做也读「已配对」。
        ///   当前版本 Fallback 插桩点 29 处（先前版本为 10），且多处是「guard 为假即整体让路」的**产品正常路径**
        ///   ⇒ 那个洞会随 Fallback 占比一起变宽。判据改为**逐槽活性**：
    ///   三槽各自独立判定，任一槽在 entered&gt;0 下恒为 0 ⇒ PARTIAL_INERT。</summary>
    public enum ProbeWitness { UNENTERED = 0, PAIRED = 1, INERT = 2, PARTIAL_INERT = 3 }

    public static class ModuleProbe
    {
        // =====================================================================
        // ★ 四槽语义（**唯一权威定义**，各模块的调用点只写槽名，定义只在这里）
        //
        //   命中 hit        补丁体**改变了宿主本次调用**：短路、替换、或走了优化路径。
        //   未命中 miss     补丁体进来了、模块 guard 也为真，但**补丁自己的匹配条件没成立** ⇒ 走原方法。
        //   回退 fallback   **模块级 guard 求值为假**（State==null / !Active / !MainThread 或等价）
        //                    ⇒ 补丁体存在但整体让路。该字符串见 FallbackDef（= "guard-false"）。
        
        //                    四槽才不会塌成三类。
        //   Block block     模块被 Gate.Block() 停用。**只由那个唯一咽喉汇聚**，各模块不自报
        
        //
        // ⚠ 四槽**不复用** ModuleState.Hits/Misses：实测 15/51 模块根本不写后两个字段，
        
        //   语义至少三种互不兼容（M03 的 Misses=缓存新增、M08 的 Misses=未命中、M01 压根不写）。
        //   ⇒ 本版**不改名、不回填**那两个字段，只保证新四槽的读数**不来自**它们。
        //
        
        //   换来「无静态初始化顺序问题 + 不触达 ModuleProbe 静态构造」两个好处；
        //   代价是行号会随 manifest 增删/重排漂移 —— 由下方 SelfCheck 在**加载期**指名报错兜底。
        //   ★ 订正：这句话此前写的是「由下方 **SlotConsts** 兜底」，而**当时不成立**——
        //   SlotConsts 只遍历表内那 16 项，M08 不在表内 ⇒ 它漂移了也不会炸。
        //   现已两处都补上：① M08 补进 SlotConstIds/Rows；② SelfCheck 增加**完备性反向对账**
        //   （凡模块声明了 const int Slot 而不在表内 ⇒ 加载期抛并指名）。
        //   ⇒ 兜底现在覆盖**每一个**声明了 const int Slot 的模块，不再只是表里那几个。
        // =====================================================================

        /// <summary>已插桩的模块与其 manifest 行号。**加载期逐条核对 Manifest[slot].Id == id**：
        /// 有人重排/删插 manifest 行而忘了改模块里的 const，这里直接抛并指名「哪个 Id 期望在第几行、
        /// 实际第几行是谁」——否则计数会**静默归属到别的模块**，而没有任何机制会发现。
        
        ///   最早那 10 个**全是注解挂载**（`[HarmonyPrefix]` 等），插桩点一律取「补丁体第一行」。
        ///   后来这批不是注解挂载 ⇒ **插桩点逐个重新判定**，没有沿用先前的位置：
        ///   R07/R27/R28 的补丁目标是 `Install` 里逐条 `harmony.Patch(...)` 手工挂上的多个方法体
        ///   （不是注解发现出来的那一个），N13 更是**零 Harmony 挂载**、只有一条 `Gate.UiUpdate` 回调。
        ///   每处的「为什么是这个点」写在各模块文件里，不在这里代述。</summary>
        
        /// 一处 Entered），却从未进过本表 ⇒ 上面那段「中央表 vs manifest」的循环**根本走不到它**，
        
        /// 它属早先那批的**登记遗漏**，不是后来引入的回归。
        /// ⚠ 表内行号 7 是**从 Manifest[] 顺序实数出来的**，不是抄来的；且 M08.cs 里那个 const 本来就对。</para>
        /// <para>★ 后续追加 **17 个**（`N1 N2 N3 N5 N16` · `R01 R08 R09 R10 R12 R13 R15 R16 R18 R19 R20 R22`）。
        
        ///   且 `Validate()` 均有 `return null` 路径（可被门放行）⇒ 有真实执行路径 ⇒ 可插桩。
        ///   ⚠ 行号**从 Manifest[] 顺序逐行实数得出**，不是抄既有表（既有表只列 17 项，
        ///   里面没有这 17 个中的任何一个）。复核手段：把下表 Row 与 `Manifest[i].Id` 逐项比对，
        ///   `SelfCheck` 的中央表对账循环在**加载期**会再核一遍，任何错位当场抛并指名。</para>
        /// <para>★ 再追加 **13 个**（`N4 N6 N7 N8 N9 N12 N14 N15` · `R02 R03 R04 R05 R06`）。
        
        ///   （`if (installer == null) CreateClassProcessor(...).Patch(); else installer.Invoke(...)`），
        ///   这 13 个走 `else` 分支 ⇒ **`CreateClassProcessor(...).Patch()` 永不执行，
        ///   它们身上的 `[HarmonyPatch]` / `[HarmonyTargetMethods]` 是死特性**。
        ///   ⇒ 插桩点只能落在它们自己 `Install` 里 `harmony.Patch(...)` 实际挂上的那些
        ///   **自有钩子体**（Prefix/Postfix/Finalizer，以及被钩子独占调用的转发 helper），
        ///   后续那 9 个就是照这个做的。
        ///   ⚠ 行号同样是**实数**得出，并经 4 个既有表（`SlotConstRows` 旧 34 项、
        ///   `NoCallPointRows`、`SlotNotApplicableRows`、`ManifestRows`）交叉回归后才写入。
        ///   ⚠ **N8 与 R04 类内各有一个同名 `Slot`，但都是嵌套类型的实例字段**
        ///   （`N8.Key.Slot` / `R04.CellState.Slot`），**不与外层 `const int Slot` 冲突**，
        ///   反射也只查外层自身 ⇒ 无 `AmbiguousMatchException`。该结论经沙箱
        ///   已用同版本 Roslyn `/warnaserror+` **实测**。
        ///   ⚠⚠ **边界订正（据同构最小件 + Roslyn 4.14 `/warnaserror+` 实测）**：
        ///   对本处这个调用形状 `GetField("Slot", Public|NonPublic|Static)`，
        ///   **`AmbiguousMatchException` 根本不可达**，且是**结构性地**不可达 —— 不是「这一次碰巧安全」：
        ///   ① `GetField` **永不走进嵌套类型**（嵌套类型上的同名 `Slot` 要么编译期 CS0102，
        ///   要么让本调用返回 **NULL**，而**不是**歧义）；② `Public|NonPublic|Static`
        ///   **既不带 `Instance` 也不带 `FlattenHierarchy`**（⇒ **实例字段永不参与匹配**，
        ///   基类静态成员亦不参与）。
        
        
        ///   另两条：嵌套**类型**叫 `Slot` 而外层无 `Slot` 字段 ⇒ 返回 **NULL**（不是歧义）；
        
        ///   ⇒ 真正的编译期冲突只有一种：外层 const + **同类型**内同名 ⇒ **CS0102**。
        
        ///   已由 `NonPublic|Static` 放宽为 `Public|NonPublic|Static`。**旧判据的盲区**：
        ///   一个模块若声明 **public** `const int Slot`，对这 4 处**完全不可见** ——
        ///   普查(:1354) 不会把它算作「已插桩」、零挂载表(:1596) 不会发现它同时声明了
        ///   `ProbeNoCallPoint` 与 `Slot`、中央表(:1605) 会误报「登记为已插桩却没有 Slot」、
        ///   完备性反向对账(:1651) 会漏掉「声明了 const 却没登记进 `SlotConstIds`」。
        ///   ⚠ 放宽对**今天**可证**零行为变化**（元数据实测，`RimLean17.dll`）：
        ///   ① 全程序集 `Slot` 字段共 **49** 个 = **47** 个 `literal+nonpublic`（即 47 个 baked const）
        
        
        ///   **永远不参与匹配**；③ 新判据**不含 `FlattenHierarchy`** ⇒ 基类静态成员不参与；
        ///   ④ `GetField` **不走进嵌套类型** ⇒ `N8` / `R04` 命中的仍是**外层 const**。
        ///   ⇒ 命中数不变（仍 **47**）、`AmbiguousMatchException` 仍**结构性地不可达**
        ///   （同类型内同名 = **CS0102**；同名但一为实例一为静态同样 **CS0102**）。
        ///   ⇒ 未来若有人把 `const int Slot` 写成 `public`，本判据能立刻看见它；
        
        ///   ⚠ 旧措辞把「同名静态字段」列作「反射歧义」形态是**错的** —— 已在此订正。
        ///   ⚠ R20 当年的真实故障**也不是**歧义：**旧版**判据 `GetField("Slot") != null`
        ///   把它误认成「已插桩」，后被 `IsLiteral && FieldType==int` 过滤补上。
        ///   ⚠ 因此本常量**必须**就叫 `Slot`：`SelfCheck` 的中央表对账按字段名 `Slot` 查找，
        ///   改名会让已登记模块在**加载期**抛「已登记为已插桩但没有 private const int Slot」。</para></summary>
        private static readonly string[] SlotConstIds =
        {
            "M01", "M02", "M03", "M04", "M05", "M06", "M07", "M08", "N1", "N2",
            "N3", "N4", "N5", "N6", "N7", "N8", "N9", "N12", "N13", "N14",
            "N15", "N16", "R01", "R02", "R03", "R04", "R05", "R06", "R08",
            "R09", "R10", "R12", "R13", "R15", "R16", "R17", "R18", "R19", "R20",
            "R22", "R28", "R30", "R31", "G1", "F01", "R35", "M09", "M10",
            "R21", "G01", "G02", "G03", "G04", "G05", "G06", "G07", "G08", "G09",
            "G10", "G11", "G40", "G60", "G90", "G120", "G140", "G141", "G142", "G180",
            "G240", "G241", "G252", "G253", "G262", "G272", "G274", "G298", "G308", "G318",
            "G352", "G334", "G344", "G362", "G372", "G392", "G402", "G403", "G422", "G432",
            "G442", "G443", "G462", "G472", "G482", "G483", "G484", "G502", "G503", "G504",
            "G505", "G492", "G493", "G494", "G512", "G513", "G514", "G522", "G524", "G525",
            "G526", "G527", "G528", "G532", "G534", "G542", "G552", "G572", "G602", "G672",
            "G682", "G742", "G752", "G812", "G892", "G893", "G912", "G922", "G923", "G962",
            "G1012", "G1082", "G1092", "G1093", "G1102", "G1132", "G1142", "G1152", "G1153", "G1182",
            "G1192", "G1202", "G1203", "G1212", "G1213", "G1214", "G1215", "G1251", "G1335", "G1348",
            "G1360", "G1408", "G1432", "G1468", "G1444", "G1456", "G1481", "G1483", "G1495", "G1507",
            "G1508", "G1531", "G1543", "G1555", "G1567", "G1569", "G1570", "G1572", "G1583", "G1587",
            "G1612", "G1636", "G1637", "G1650", "G1686", "G1687", "G1698", "G1699", "G1711", "G1723",
            "G1724", "G1725", "G1726", "G1748", "G1760", "G1774", "G1798", "G1822", "G1834", "G1846",
            "G1858", "G1859", "G1860", "G1894", "G1906", "G1919", "G1907", "G1931", "G1911", "G2007",
            "G2040", "G2087", "G1915", "G2139", "G8124", "G8144", "G8162", "G8188", "G8192", "G8207",
            "G2155", "G2147", "G2179", "G2180", "G2184", "G2185", "G2189", "G2199", "G2209", "G2210",
            "G2211", "G2236", "G2237", "G2251", "G2252", "G2253", "G2260", "G2272", "G2273", "G2274",
            "G2292", "G2296", "G2297", "G2298", "G2299", "G2288", "G2289", "G2290", "G2300", "G2301",
            "G2302", "G2308", "G2309", "G2310", "G2320", "G2329", "G2336", "G2349", "G2350", "G2373",
            "G2374", "G2377", "G2381", "G2385", "G2390", "G2394", "G2398", "G2402", "G2406", "G2414",
            "G2415", "G2419", "G2506", "G2510", "G2511", "G2514", "G2515", "G2516", "G2522", "G2523",
            "G2527", "G2462", "G2469", "G2468", "G2471", "G2480", "G2481", "G2482", "G2490", "G2491",
            "G2493", "G2531", "G2535", "G2541", "G2423", "G2424", "G2427", "G2430", "G2431", "G2434",
            "G2435", "G2438", "G2440", "G2441", "G2442", "G2444", "G2446", "G2447", "G2448", "G2450",
            "G2453", "G2454", "G2455", "G3414", "G3415", "G3416", "G3468", "G3469", "G3480", "G3481",
            "G3491", "G3492", "G3493", "G3494", "G3503", "G3504", "G3527", "G3528", "G3550", "G3551",
            "G3552", "G3553", "G3586", "G3587", "G6899", "G6901", "G6902", "G6903", "G6904", "G6905",
            "G6909", "G6922", "G6923", "G6925", "G6927", "G6928", "G6929", "G6931", "G6935", "G6937",
            "G6938", "G6939", "G6943", "G6950", "G6959", "G6963", "G6964", "G6970", "G6986", "G6989",
            "G6990", "G6991", "G6993", "G6994", "G6995", "G6996", "G6997", "G7000", "G7002", "G7003",
            "G7004", "G7005", "G7006", "G7007", "G7015", "G7008", "G7009", "G7010", "G7011", "G7012",
            "G7013", "G7014", "G7016", "G7025", "G7027", "G7020", "R233S1", "G7029", "G7030", "G7031",
            "G7301", "G7302", "G7303", "G7400", "G7500", "G8000", "G8001", "G8002", "G8005", "G8006",
            "G8007", "G8008", "G8009", "G8010", "G8011", "G8017", "G8020", "G8025", "G8031", "G8033",
            "G8040", "G8043", "G8044", "G8046", "G8050", "G8055", "G8059", "G8060", "G8061", "G8062",
            "G8064", "G8065", "G8066", "G8067", "G8068", "G8069", "G8071", "G8072", "G8079", "G8080",
            "G8081", "G8083", "G8085", "G8092", "G8096", "G8103", "G8104", "G8109", "G8115", "G8123",
            "G8122", "G8120", "G8118", "G8208", "G8211", "G86C0", "G8300", "G8651", "G8660", "G8740",
            "G8741", "G8742", "G8800", "G8920", "G8921", "G8980", "G9040", "G9100", "G9160", "G9220",
            "G9282", "G9580", "G9640", "G9642", "G9644", "G9820", "G9641", "G9643", "G9880", "G8024",
            "G8004", "G8039", "G9902", "G9903", "NS00868", "G_NS012", "G_NS018_12", "G_NS030", "G_NP039A", "G-NS014",
            "G_NP039B", "G8410", "G9901", "G6979", "G8013", "G8032", "G8037", "G8038", "G8054", "G8077",
            "G8090", "G8520", "G9029", "G9033", "G9034", "G9042", "G9064", "G9091", "G9131", "G9132",
            "G9240", "G9283", "G9285", "G9291", "G6992", "G8027", "G8117", "G8510", "G8570", "G9028",
            "G9030", "G9031", "G9032", "G9036", "G9043", "G9055", "G9096", "G9105", "G9106", "G9112",
            "G9118", "G9121", "G9126", "G9127", "G9135", "G9136", "G9137", "G9151", "G9152", "G9156",
            "G9158", "G9159", "G9168", "G9188", "G9189", "G9194", "G9195", "G9200", "G9203", "G9206",
            "G9218", "G9221", "G9230", "G9231", "G9233", "G9242", "G9250", "G9252", "G9253", "G9256",
            "G9259", "G9263", "G9269", "G9271", "G9286", "G9288", "G9289", "G9293", "G9294", "G9295",
            "G9296", "G9299", "G9300", "G9301", "G9309", "G9310", "G9317", "G9319", "G9320", "G9321",
            "G9322", "G9323", "G9324", "G9327", "G9328", "G9331", "G6967", "G6987", "G7601", "G8026",
            "G8035", "G8047", "G8076", "G8078", "G8087", "G8088", "G8121", "G9009", "G9035", "G9044",
            "G9054", "G9056", "G9057", "G9058", "G9059", "G9065", "G9104", "G9109", "G9120", "G9123",
            "G9124", "G9134", "G9146", "G9154", "G9155", "G9157", "G9161", "G9162", "G9163", "G9170",
            "G9171", "G9186", "G9246", "G9247", "G9251", "G9258", "G9270", "G9279", "G9307", "G9308",
            "G9313", "G9314", "G9318", "G9325", "G9326", "G7602", "G8012", "G8021", "G8022", "G8029",
            "G8036", "G8075", "G8084", "G8430", "G9014", "G9019", "G9037", "G9038", "G9062", "G9066",
            "G9071", "G9111", "G9117", "G9128", "G9133", "G9141", "G9199", "G9207", "G9212", "G9214",
            "G9215", "G9216", "G9219", "G9232", "G9234", "G9236", "G9254", "G9255", "G9264", "G9273",
            "G9274", "G9275", "G9276", "G9277", "G9284", "G9302", "G8018", "G9061", "G9067", "G9097",
            "G9102", "G9110", "G9113", "G9129", "G9147", "G9148", "G9149", "G9150", "G9153", "G9164",
            "G9165", "G9166", "G9167", "G9169", "G9172", "G9173", "G9175", "G9176", "G9177", "G9178",
            "G9181", "G9182", "G9183", "G9184", "G9191", "G9192", "G9193", "G9198", "G9201", "G9223",
            "G9227", "G9228", "G9237", "G9238", "G9239", "G9245", "G9248", "G9249", "G9260", "G9265",
            "G9266", "G9267", "G9272", "G9278", "G8016", "G8028", "G8058", "G8381", "G9010", "G9045",
            "G9047", "G9053", "G9138", "G9142", "G9144", "G9145", "G9174", "G9204", "G9205", "G9243",
            "G9244", "G9257", "G9261", "G9262", "G9268", "G2167", "G8057", "G9039", "G9041", "G9099",
            "G9140", "G9224", "G9225", "G9011", "G9012", "G9015", "G9016", "G9017", "G9018", "G9020",
            "G9021", "G9022", "G9023", "G9024", "G9025", "G9026", "G9046", "G9048", "G9049", "G9050",
            "G9051", "G9052", "G9068", "G9070", "G9072", "G9073", "G9074", "G9075", "G9076", "G9078",
            "G9079", "G9080", "G9081", "G9082", "G9083", "G9084", "G9085", "G9086", "G9087", "G9089",
            "G9090", "G9092", "G9093", "G9094", "G9107", "G9108", "G9187", "G9190", "G9210", "G9213",
            "G9217", "G9222", "G8034", "G9002", "G9003", "G9004", "G9005", "G9006", "G9007", "G9008",
            "G9013", "G9027", "G9095", "G9101", "G9114", "G9115", "G9116", "G9179", "G9180", "G9185",
            "G9196", "G9197", "G9202", "G9226", "G9229", "G9235", "G9241", "G9303", "G9304", "G9305",
            "G9306", "G9311", "G9312", "G9315", "G9329", "G9330", "G9910", "G9911", "G9912", "VBF01", "VBF02",
            "G9904", "G9905", "G9906", "G9907", "G9908", "G9909"
        };
        private static readonly int[] SlotConstRows =
        
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 19, 20, 21, 22, 23, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 70, 71, 73, 74, 75, 76, 77, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126, 128, 129, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 141, 142, 143, 144, 145, 146, 148, 149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159, 162, 163, 166, 167, 170, 171, 172, 174, 175, 176, 178, 179, 180, 181, 182, 183, 185, 186, 188, 189, 191, 192, 193, 195, 196, 197, 200, 202, 203, 204, 205, 206, 207, 208, 209, 210, 211, 212, 213, 214, 215, 216, 217, 218, 219, 220, 224, 225, 226, 227, 228, 229, 231, 232, 234, 237, 238, 239, 240, 242, 243, 244, 245, 246, 247, 249, 250, 251, 252, 253, 254, 255, 256, 257, 258, 259, 260, 261, 262, 263, 264, 265, 266, 270, 271, 272, 273, 274, 275, 276, 277, 278, 279, 280, 283, 284, 285, 287, 288, 289, 291, 292, 294, 295, 296, 297, 298, 299, 300, 301, 302, 303, 304, 305, 306, 307, 308, 309, 310, 311, 312, 313, 314, 315, 316, 317, 318, 319, 320, 321, 322, 323, 324, 325, 326, 327, 329, 330, 331, 332, 333, 334, 335, 336, 337, 338, 339, 340, 341, 342, 343, 344, 345, 346, 347, 348, 349, 350, 351, 352, 353, 354, 355, 356, 357, 358, 359, 360, 361, 362, 363, 364, 365, 366, 367, 368, 369, 371, 372, 373, 374, 375, 376, 377, 378, 379, 380, 381, 382, 383, 384, 385, 386, 387, 388, 389, 390, 391, 392, 393, 394, 395, 396, 397, 398, 399, 400, 401, 402, 403, 404, 405, 406, 407, 408, 409, 410, 411, 412, 413, 414, 415, 416, 417, 418, 419, 420, 421, 422, 423, 425, 426, 427, 428, 429, 430, 431, 432, 433, 434, 435, 436, 437, 438, 439, 440, 441, 442, 443, 445, 446, 447, 448, 449, 451, 452, 453, 454, 455, 456, 457, 458, 459, 460, 461, 462, 463, 464, 465, 467, 468, 470, 471, 472, 473, 474, 476, 477, 478, 479, 480, 481, 482, 483, 484, 485, 486, 487, 489, 490, 491, 492, 494, 495, 496, 497, 498, 499, 500, 501, 502, 503, 504, 507, 508, 509, 510, 511, 512, 513, 514, 515, 516, 517, 518, 519, 520, 521, 522, 523, 524, 526, 527, 528, 533, 534, 535, 536, 537, 538, 539, 540, 541, 542, 543, 544, 545, 546, 547, 549, 550, 551, 552, 553, 554, 555, 556, 557, 558, 561, 566, 567, 568, 569, 570, 571, 572, 573, 574, 576, 577, 578, 579, 580, 581, 582, 583, 584, 585, 586, 587, 588, 589, 590, 591, 592, 593, 594, 595, 596, 597, 598, 599, 600, 601, 602, 603, 604, 605, 606, 607, 608, 609, 610, 611, 612, 613, 614, 615, 616, 617, 618, 619, 620, 621, 622, 623, 624, 625, 626, 627, 628, 629, 630, 631, 632, 633, 634, 635, 636, 637, 638, 639, 640, 641, 642, 643, 644, 645, 646, 647, 648, 649, 650, 651, 652, 653, 654, 655, 656, 657, 658, 659, 660, 661, 662, 663, 664, 665, 666, 667, 668, 669, 670, 671, 672, 673, 674, 675, 676, 677, 678, 679, 680, 681, 682, 683, 684, 685, 686, 687, 688, 689, 690, 691, 692, 693, 694, 695, 696, 697, 698, 699, 700, 701, 702, 703, 704, 705, 706, 707, 708, 709, 710, 711, 712, 713, 714, 715, 716, 717, 718, 719, 720, 721, 722, 723, 724, 725, 726, 727, 728, 729, 730, 731, 732, 733, 734, 735, 736, 737, 738, 739, 740, 741, 742, 743, 744, 745, 746, 747, 748, 749, 750, 751, 752, 753, 754, 755, 756, 757, 758, 759, 760, 761, 762, 763, 764, 765, 766, 767, 768, 769, 770, 771, 772, 773, 774, 775, 777, 779, 780, 781, 782, 783, 784, 785, 786, 787, 788, 789, 790, 791, 792, 793, 794, 795, 796, 797, 798, 799, 800, 801, 802, 803, 804, 805, 806, 807, 808, 809, 810, 811, 812, 813, 814, 815, 816, 817, 818, 819, 820, 821, 822, 823, 825, 826, 827, 828, 829, 830, 831, 832, 833, 834, 835, 836, 837, 838, 839, 840, 841, 842, 843, 844, 845, 846, 847, 848, 849, 850, 852, 853, 854, 855, 856, 858, 859, 860, 861, 862, 863, 864, 865, 866, 867, 868, 869, 870, 871, 872, 873, 874, 875, 876, 877, 878, 879, 880, 881, 882, 883, 884, 885, 886, 887, 888, 890, 891, 898, 899, 900, 901, 902, 892, 893, 894, 895, 896, 897 };

        /// <summary>★ B2：**没有「每调用点」**的模块，故四槽的 ①②（entered / 命中 / 未命中 / 回退）
        /// 对它们**结构性不适用**；③（Block，经 Gate.Block 咽喉）与 ④（按键去重）照常成立。
        /// <para>这不是「漏插桩」，是挂载形态决定的：N10 的 `Install(Harmony)` 是**空函数体**、
        /// `Targets()` 返回空数组。</para>
        /// <para>⚠ 曾经考虑过「把 Entered 挂在 Install 上」并**否决**：Install 只在挂载时调用一次，
        
        /// **假 INERT**（真 INERT = 「进来了但没做事」，假 INERT = 「压根没进来」）。</para>
        /// <para>留档方式：本表 + 模块内 `public const bool ProbeNoCallPoint = true;`，
        /// 由 <see cref="SelfCheck"/> **双向对账**（见下）：本表里的必须带该常量且**不得**有 Slot 字段；
        /// SlotConstIds 里的**必须不带**该常量。两边写反都会在加载期抛并指名。</para></summary>
        
        /// <list type="bullet">
        /// <item><c>N11</c> —— **自禁用**形态。`Validate()`（N11.cs:62-75）的**最后一个出口无条件返回非空**
        ///   （:65「目标调用位于编译器闭包内，转译器永不命中……本版诚实禁用」），
        ///   `return null` 路径数 = <b>0</b>（3 个 return 全非空，按 <c>return</c> 语句逐个数过）。
        ///   ⇒ 门永不放行，模块**设计上永不执行**。它仍带 Harmony 特性、仍会被扫到，
        ///   但那不是「有执行路径」——是「有挂载代码、永远进不去」。</item>
        /// <item><c>N17</c> —— **零挂载**形态。契约自述「不挂载任何 patch」（:63-64），
        ///   `Targets()` :126-129 `return new MethodBase[0]`，`TargetMethods()` :131-135 `yield break`，
        ///   `Validate()` :137-140 恒返回 null。⇒ 结构上零挂载，四槽全部结构性不适用。</item>
        /// </list>
        
        ///   不说明模块有没有执行路径。两个 A 桶成员可以在同一个桶里分别是「可插桩」与「永不执行」。</para></summary>
        private static readonly string[] NoCallPointIds =
        {
            "N10", "N11", "N17", "N40", "N61", "N62", "N72", "P10", "G20",
            "G110", "G210", "G393", "G562", "G942", "G1122", "G1239", "G1240", "G1336", "G1337",
            "G1372", "G1396", "G1480", "G1482", "G1544", "G1568", "G1571", "G1588", "G1638", "G1639",
            "G1662", "G1870", "G1882", "G1883", "G1912", "G2075", "G2079", "G2080", "G8161", "G2168",
            "G2256", "G2257", "G2264", "G2304", "G2305", "G2311", "G2341", "G2369", "G2540", "G3588",
            "G7028", "G8019", "G8042", "G8070", "G8073", "G8086", "G8650", "G8700", "G9280", "G9281",
            "GNS023", "G-NS025", "GNS027", "GNS022D17", "G4104", "G9060", "G8041", "G8049", "G8164", "G8165",
            "G8167", "G8168", "G9069", "G8052", "G8074", "G9063", "G9209", "G9001", "G9316"
        };
        private static readonly int[] NoCallPointRows =
        
        { 17, 18, 24, 25, 26, 27, 28, 52, 69, 72, 78, 95, 127, 140, 147, 160, 161, 164, 165, 168, 169, 173, 177, 184, 187, 190, 194, 198, 199, 201, 221, 222, 223, 230, 233, 235, 236, 241, 248, 267, 268, 269, 281, 282, 286, 290, 293, 328, 370, 424, 444, 450, 466, 469, 475, 488, 493, 505, 506, 525, 529, 530, 531, 532, 548, 559, 560, 562, 563, 564, 565, 575, 776, 778, 824, 851, 857, 889 };

        
        /// <para><b>为什么需要它</b>：B2 R2 把 PAIRED 收紧成「三槽全部 &gt; 0」，
        /// 而**三个模块在设计上就没有其中一条分支** ⇒ 它们运行期**恒读 PARTIAL_INERT**，
        /// 那是**假红**（R2 引入的新缺陷面，与 H-1 的原始洞方向相反：原始洞是假绿，新洞是假红）。
        /// ⇒ 把「该模块**应打点**的槽」从分母里排除，PAIRED 仍要求应打点槽全部 &gt; 0。
        /// ⚠ <b>判据没有放松</b>：删掉 Hit+Miss（两者都应打点）只留 Fallback ⇒ 仍必须读 PARTIAL_INERT。
        /// Fallback 槽**照旧打点**，改的只是判定条件。</para>
        
        /// <list type="bullet">
        /// <item><c>M01 · miss</c> —— <c>M01.ContainsOrRemove</c>（M01.cs:90-99）**只有两个分支**：
        ///   guard 假 ⇒ <c>Fallback</c>（M01.cs:95）；否则 <c>Remove</c> ⇒ <c>Hit</c>（M01.cs:97）。
        ///   **不存在「尝试但没删掉」的分支** ⇒ <c>miss</c> 的语义在本模块不成立。</item>
        /// <item><c>M04 · miss</c> —— 同构：<c>FirstCount</c>（M04.cs:42-49）
        ///   <c>State!=null &amp;&amp; Active &amp;&amp; MainThread</c> ⇒ <c>Hit</c>（M04.cs:48）；
        ///   否则 ⇒ <c>Fallback</c>（M04.cs:49）。**无第三条分支**。</item>
        
        
        ///   Fallback 槽在该路径上**结构性恒 0，这是正确读数**」。</item>
        /// </list></para>
        /// <para><b>完备性由 SelfCheck 反向对账保证</b>（与 H-2 的 SlotConstIds 反向完备性**同源**，
        /// 一个机制两种用法）：遍历 manifest 全部行，凡「该行模块**已插桩**（Entered&gt;0）而某槽
        /// 在源码里插桩点为 0」却**不在**本表内 ⇒ **加载期抛并指名**。
        /// ⚠ 判据必须限定「已插桩」：未插桩模块（N1 等）三槽全 0 是未插桩边界下的
        /// **预期**读数，不是缺陷（见文件头「本文件只建机制，不插桩」）。</para>
        /// <para>⚠ 本表是**设计事实**的登记，不是「当前恰好没走到」的观测。
        /// 若某个模块只是**暂时**没走到某分支，它**不得**被登记进来 ——
        /// 那会把真惰性洗成假 PAIRED（fail-open）。</para></summary>
        /// <para>★ B3-A 追加三条（加载期自检**逐条指名**发现的真实结构性缺槽，非估计、非猜测）。
        /// 三条的共同形状：本模块**没有「尝试了但没命中」的分支** —— 它要么 guard 通过后做了事（Hit），
        /// 要么 guard/前置不成立直接放行原版（Fallback），中间没有第三种「做了尝试、结果为否」的状态。</para>
        /// <list type="bullet">
        /// <item><c>N16 · miss</c> —— N16 是**纯测量器**（源码自称「静默测量器：只把结论写进 State.Reason，
        ///   不置 Blocked、不发降级信」，N16.cs:115-121）。两个观测点都是「取到表就算一次」的测量动作，
        ///   **没有短路命中/未命中的二义**。</item>
        /// <item><c>R13 · miss</c> —— 批提交作用域的**进与出**（`FlushPrefix` 深度首次开窗 / `FlushFinalizer` 末层收尾）。
        ///   `FlushPending` 内只有「批量路 / 单发回退路」二选一（R13.cs:194-209），那是**提交形态**不是命中形态，
        ///   不构成 miss 语义。</item>
        /// <item><c>R19 · miss</c> —— 保存动作的**包裹与收尾**（`Prefix` 置 depth=1 / `Finalizer` 回落）。
        ///   本模块不改保存行为，只测时间（`total` / `capture` / `outside` 三个数），
        ///   **不存在「尝试去命中某个缓存而未命中」这一层**（R19.cs:139-153, 171-179）。</item>
        /// <item><c>N8 · fallback</c> —— ★ B3-B 追加。N8 的 8 个挂载点（4 个 prefix + 4 个 postfix）
        ///   **体内没有「模块级 guard 求值为假」这条分支**：模块让路判定写在**私有 helper** 里
        ///   （<c>TryGetFlag</c> / <c>TryGetValue</c> / <c>SetFlag</c> / <c>SetValue</c> 的
        ///   <c>if (!Gate.CanUse(State) || target == null) return false;</c>），
        ///   而 helper 返回 false 在调用方**被折叠进 miss 分支**（查不到 ⇒ 交还原版）。
        ///   ⇒ hook 层能观察到的只有「命中 / 未命中」与后缀的单路记账，**没有第三条出路可插 Fallback**。
        ///   ⚠ 与「忘了插」是两回事：IL 普查实测 N8 的 `Fallback` 插桩点 = **0**，
        ///   而 `Entered` = 8 / `Hit` = 8 / `Miss` = 4 全部 &gt; 0 ⇒ 本模块确实在做事，
        ///   只是设计上没有「整体让路」这一形态。
        ///   ⚠ **绝不能硬塞一个恒 0 的假点**：那是 S1-⑥「空补丁骗过 11 轮」的同型假绿。</item>
        /// </list></summary>
        private static readonly string[] SlotNotApplicableIds =
        {
            "M01", "M04", "N8", "N16", "R13", "R19", "R31", "R21", "R21", "G60",
            "G120", "G272", "G298", "G308", "G318", "G362", "G403", "G432",
            "G462", "G462", "G514", "G526", "G572", "G752", "G1213", "G1360", "G1468", "G1483",
            "G1531", "G1543", "G1555", "G1569", "G1570", "G1583", "G1724", "G1726", "G1748", "G1798",
            "G1822", "G1834", "G1846", "G1859", "G1860", "G2007", "G8124", "G8124", "G8207",
            "G2288", "G2289", "G2290", "G2300", "G2301", "G2320", "G2336", "G2350", "G2510", "G2511",
            "G2482", "G2531", "G2535", "G2541", "G2541", "G2435", "G2435", "G2438", "G2440", "G2441",
            "G3480", "G3481", "G3504", "G3528", "G6905", "G6909", "G6929", "G7003",
            "G7009", "G7010", "G7301", "G7302", "G7303", "G8007", "G8020", "G8044", "G8044", "G8046",
            "G8050", "G8050", "G8055", "G8059", "G8060", "G8060", "G8061", "G8062", "G8062", "G8064",
            "G8065", "G8068", "G8069", "G8069", "G8071", "G8080", "G8081", "G8092", "G8096", "G8103",
            "G8104", "G8109", "G8109", "G8115", "G8123", "G8122", "G8120", "G8118", "G8208", "G86C0",
            "G8300", "G8741", "G8742", "G8920", "G8920", "G9580", "G9640", "G9643", "G_NS030", "G-NS014",
            "G8410", "G8037", "G8054", "G8090", "G9285", "G9291", "G8117", "G9055", "G9126", "G9152",
            "G9168", "G9188", "G9230", "G9231", "G9231", "G9286", "G9286", "G9288", "G9289", "G9293",
            "G9294", "G9319", "G9327", "G9328", "G9331", "G6967", "G8035", "G8047", "G8076", "G8076",
            "G8088", "G8088", "G8121", "G9009", "G9009", "G9054", "G9065", "G9065", "G9104", "G9120",
            "G9124", "G9170", "G8021", "G8036", "G8036", "G8075", "G8430", "G9062", "G9062", "G9066",
            "G9141", "G9207", "G9212", "G9214", "G9214", "G9215", "G9216", "G9219", "G9232", "G9234",
            "G9273", "G9284", "G8018", "G9113", "G9147", "G9167", "G9169", "G9172", "G9173", "G9175",
            "G9176", "G9177", "G9178", "G9181", "G9182", "G9191", "G9223", "G9223", "G9228", "G8058",
            "G9053", "G9142", "G9144", "G9145", "G2167", "G2167", "G8057", "G9224", "G9225", "G9225",
            "G9011", "G9012", "G9022", "G9022", "G9070", "G9073", "G9078", "G9190", "G9222", "G9115",
            "G9116", "G9179", "G9180", "G9185", "G9196", "G9197", "G9235", "G9303", "G9304", "G9305",
            "G9306", "G9330"
        };
        private static readonly int[] SlotNotApplicableRows =
        
        { 0, 3, 15, 23, 39, 44, 49, 56, 56, 70, 73, 84, 86, 87, 88, 92, 97, 99, 102, 102, 116, 120, 128, 133, 157, 167, 172, 178, 182, 183, 185, 188, 189, 192, 208, 210, 211, 214, 215, 216, 217, 219, 220, 231, 239, 239, 245, 275, 276, 277, 278, 279, 287, 289, 292, 308, 309, 322, 326, 327, 329, 329, 336, 336, 337, 338, 339, 354, 355, 361, 363, 376, 377, 383, 406, 413, 414, 428, 429, 430, 438, 445, 452, 452, 453, 454, 454, 455, 456, 457, 457, 458, 459, 459, 460, 461, 464, 465, 465, 467, 471, 472, 476, 477, 478, 479, 480, 480, 481, 482, 483, 484, 485, 486, 489, 490, 495, 496, 498, 498, 508, 509, 514, 524, 527, 533, 538, 540, 542, 555, 556, 561, 574, 582, 588, 592, 593, 602, 603, 603, 614, 614, 615, 616, 617, 618, 627, 633, 634, 635, 636, 640, 641, 642, 642, 645, 645, 646, 647, 647, 650, 655, 655, 656, 658, 660, 669, 687, 690, 690, 691, 693, 698, 698, 699, 705, 707, 708, 709, 709, 710, 711, 712, 713, 714, 719, 724, 726, 732, 734, 742, 743, 744, 745, 746, 747, 748, 749, 750, 751, 754, 759, 759, 761, 777, 783, 785, 786, 787, 797, 797, 798, 803, 804, 804, 805, 806, 813, 813, 826, 828, 832, 850, 855, 870, 871, 872, 873, 874, 875, 876, 880, 882, 883, 884, 885, 891 };
        /// <summary>与上表逐项配对的槽名（小写：hit / miss / fallback）。</summary>
        private static readonly string[] SlotNotApplicableNames =
        {
            "miss", "miss", "fallback", "miss", "miss", "miss", "fallback", "fallback", "miss", "miss",
            "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback",
            "fallback", "miss", "miss", "hit", "miss", "fallback", "miss", "fallback", "fallback", "fallback",
            "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "miss", "miss", "fallback", "fallback",
            "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "miss", "fallback",
            "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback",
            "fallback", "fallback", "miss", "fallback", "miss", "fallback", "miss", "fallback", "miss", "fallback",
            "fallback", "fallback", "fallback", "fallback", "fallback", "miss", "fallback", "fallback",
            "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "miss", "fallback", "miss", "fallback",
            "fallback", "miss", "fallback", "fallback", "fallback", "miss", "fallback", "fallback", "miss", "fallback",
            "fallback", "fallback", "fallback", "miss", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback",
            "fallback", "fallback", "miss", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback",
            "fallback", "miss", "miss", "fallback", "miss", "miss", "miss", "miss", "miss", "fallback",
            "fallback", "fallback", "fallback", "fallback", "miss", "miss", "fallback", "miss", "fallback", "fallback",
            "fallback", "miss", "miss", "fallback", "miss", "fallback", "miss", "miss", "miss", "miss",
            "miss", "miss", "miss", "miss", "miss", "fallback", "fallback", "fallback", "fallback", "miss",
            "fallback", "miss", "fallback", "fallback", "miss", "miss", "fallback", "miss", "miss", "miss",
            "fallback", "fallback", "fallback", "fallback", "miss", "fallback", "fallback", "fallback", "miss", "miss",
            "fallback", "miss", "miss", "fallback", "miss", "fallback", "fallback", "miss", "fallback", "miss",
            "fallback", "miss", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback", "fallback",
            "fallback", "fallback", "miss", "fallback", "fallback", "fallback", "fallback", "miss", "miss", "fallback",
            "miss", "fallback", "fallback", "fallback", "fallback", "miss", "fallback", "fallback", "fallback", "miss",
            "miss", "fallback", "fallback", "miss", "miss", "fallback", "fallback", "fallback", "fallback", "fallback",
            "fallback", "miss", "miss", "miss", "miss", "miss", "miss", "miss", "miss", "miss",
            "miss", "fallback"
        };

        /// <summary>槽位数。**960**（15 个 64 位掩码字 0-959）> 905 个 manifest 行，留 55 行余量（与 Slots、ManifestRows 常量及 DefaultMask 掩码族对账一致；新增模块不必再改机制）。
        /// ★ 现值：<c>Slots = 960</c> = 15 个 64 位掩码字（0-959）、manifest 905 行、余 55 行（960-905）；
        
        /// ★ 2026-10-12 由 64 抬到 128。旧值 64 不是随手取的，它是 <c>ulong</c> 位宽 ——
        ///   掩码单字装不下第 65 个模块，而越界时写槽位只做 <c>SlotOutOfRange++; return;</c>
        ///   ⇒ **静默丢读数**（不抛、不记 Id、只多一个总数）。现网 56 个 [LeanModule] 已吃掉
        
        ///   就会把这条轴顶到静默失效。抬到 128 = 两个完整掩码字（0-63 / 64-127），
        ///   容量翻倍且 <see cref="MaskBits"/> 无需对高位做任何掩码（若取 96 则高位字只用一半，
        ///   每次读数都得额外屏蔽，反而多一处出错面）。</summary>
        public const int Slots = 960;
        /// <summary>manifest 行数 = 905 个 [LeanModule]（与 ManifestRows 常量及 Manifest 实际行数对账一致，
        
        
        ///   跨编译单元的读者（夹具 / 另一个 dll）读到的是**它自己编译时烙进去的旧值**，
        ///   而不是产品里的现值（T4：对 52 行产物编的探针，在 51 行产物上仍打印 const_baked=52）。
        
        ///   drop-in 已验证：IsLiteral=False / IsInitOnly=True、消息同款、/warnaserror+ 零警告。</summary>
        public static readonly int ManifestRows = 903;
        /// <summary>默认定义：**回退 = guard 求值为假**。
        /// 首行必须带这个定义，否则离线读数无法区分「回退」与「未命中」。</summary>
        public const string FallbackDef = "guard-false";
        public const string AbSchemaVer = "rimlean.probe.ab.v2";
        public const string SiteGateBlock = "Gate.Block";
        private const int EvCap = 256;
        private const int EvLineChars = 384;
        private const int WhyMax = 240;

        // ---------- manifest 行 ----------
        // Anchor 是 nameof(...)：**编译期**存在性判据 —— 锚点方法被改名/删除 ⇒ csc 直接
        
        // ProofRef **只写方法名、不写行号**（Core.cs 的 Gate.Desc 注释已把行号锚点定为缺陷源）。
        public struct ManifestRow
        {
            public readonly string Id;
            public readonly Type Type;
            public readonly string Anchor;
            public ProbeSideFx SideFx;
            public readonly string ProofRef;
            public ManifestRow(string id, Type type, string anchor, ProbeSideFx sideFx, string proofRef)
            { Id = id; Type = type; Anchor = anchor; SideFx = sideFx; ProofRef = proofRef; }
        }

        /// <summary>manifest 唯一真值源。
        /// ★ 当前各行均为 UNKNOWN：**尚无副作用判据的实测证据**，把任何一行
        ///   写成 PURE 都没有依据。
        ///   ⇒ 准入判定恒为「否」（fail-closed），这是当前状态的**正确**读数，不是摆设。
        ///   取得实测结论后调 SetSideFx() 写入即可，无需再改机制。</summary>
        /// <remarks>★ 真纯度静态复核订正（2026-12-21）：对 905 行逐行核验补丁体与当前 IL（Assembly-CSharp.dll FileVersion 1.7.9846.31964 / 15,657,984 B / SHA16 031463bb992f011d；1.7.5041 实为同目录 RimWorld.dll 版本）
        ///   ⇒ 结论 PURE=0 / IMPURE=903 / UNKNOWN=2。
        ///   本次修改只订正 2 行标签：N10、N17 → ProbeSideFx.UNKNOWN（两模块无挂载补丁：Targets() 空数组 / TargetMethods() yield break，
        ///   仅写自身私有观测计数器且含 Stopwatch 计时读，纯度链未闭合，按保守判据 UNKNOWN）。
        ///   UNKNOWN 与 IMPURE 在 UnpairedReason 同样落到 R_BLOCK_SIDEFX_NOT_PURE（fail-closed），WitnessSideFxReachable() 仍为 false，不开任何闸。
        ///   其余 903 行维持 IMPURE（补丁体写静态字段/集合/探针计数/写 __result/return false 跳过原体，或目标方法的现行 IL 含写入）。
        ///   72 条 result-gate blocked（60 退役/停用 + 12 其他）维持 IMPURE；ManifestRow 不新增状态位。
        ///   ⚠ 本例保留原行不动，仅加注释；回退=revert 本 2 行 + 本 remarks 块即可。</remarks>
        public static readonly ManifestRow[] Manifest =
        {
            new ManifestRow("M01", typeof(M01), nameof(M01.Bind), ProbeSideFx.IMPURE, "RimLean.M01.Bind"),
            new ManifestRow("M02", typeof(M02), nameof(M02.Bind), ProbeSideFx.IMPURE, "RimLean.M02.Bind"),
            new ManifestRow("M03", typeof(M03), nameof(M03.Bind), ProbeSideFx.IMPURE, "RimLean.M03.Bind"),
            new ManifestRow("M04", typeof(M04), nameof(M04.Bind), ProbeSideFx.IMPURE, "RimLean.M04.Bind"),
            new ManifestRow("M05", typeof(M05), nameof(M05.Bind), ProbeSideFx.IMPURE, "RimLean.M05.Bind"),
            new ManifestRow("M06", typeof(M06), nameof(M06.Bind), ProbeSideFx.IMPURE, "RimLean.M06.Bind"),
            new ManifestRow("M07", typeof(M07), nameof(M07.Bind), ProbeSideFx.IMPURE, "RimLean.M07.Bind"),
            new ManifestRow("M08", typeof(M08), nameof(M08.Bind), ProbeSideFx.IMPURE, "RimLean.M08.Bind"),
            new ManifestRow("N1", typeof(N1), nameof(N1.Bind), ProbeSideFx.IMPURE, "RimLean.N1.Bind"),
            new ManifestRow("N2", typeof(N2), nameof(N2.Bind), ProbeSideFx.IMPURE, "RimLean.N2.Bind"),
            new ManifestRow("N3", typeof(N3), nameof(N3.Bind), ProbeSideFx.IMPURE, "RimLean.N3.Bind"),
            new ManifestRow("N4", typeof(N4), nameof(N4.Bind), ProbeSideFx.IMPURE, "RimLean.N4.Bind"),
            new ManifestRow("N5", typeof(N5), nameof(N5.Bind), ProbeSideFx.IMPURE, "RimLean.N5.Bind"),
            new ManifestRow("N6", typeof(N6), nameof(N6.Bind), ProbeSideFx.IMPURE, "RimLean.N6.Bind"),
            new ManifestRow("N7", typeof(N7), nameof(N7.Bind), ProbeSideFx.IMPURE, "RimLean.N7.Bind"),
            new ManifestRow("N8", typeof(N8), nameof(N8.Bind), ProbeSideFx.IMPURE, "RimLean.N8.Bind"),
            new ManifestRow("N9", typeof(N9), nameof(N9.Bind), ProbeSideFx.IMPURE, "RimLean.N9.Bind"),
            new ManifestRow("N10", typeof(N10), nameof(N10.Bind), ProbeSideFx.UNKNOWN, "RimLean.N10.Bind"),   // IMPURE→UNKNOWN（零挂载纯观测，见 sidefx_verdicts.json）
            new ManifestRow("N11", typeof(N11), nameof(N11.Bind), ProbeSideFx.IMPURE, "RimLean.N11.Bind"),
            new ManifestRow("N12", typeof(N12), nameof(N12.Bind), ProbeSideFx.IMPURE, "RimLean.N12.Bind"),
            new ManifestRow("N13", typeof(N13), nameof(N13.Bind), ProbeSideFx.IMPURE, "RimLean.N13.Bind"),
            new ManifestRow("N14", typeof(N14), nameof(N14.Bind), ProbeSideFx.IMPURE, "RimLean.N14.Bind"),
            new ManifestRow("N15", typeof(N15), nameof(N15.Bind), ProbeSideFx.IMPURE, "RimLean.N15.Bind"),
            new ManifestRow("N16", typeof(N16), nameof(N16.Bind), ProbeSideFx.IMPURE, "RimLean.N16.Bind"),
            new ManifestRow("N17", typeof(N17), nameof(N17.Bind), ProbeSideFx.UNKNOWN, "RimLean.N17.Bind"),   // IMPURE→UNKNOWN（零挂载纯观测，见 sidefx_verdicts.json）
            // ★ 2026-10-18 补充登记 N40 / N61 / N62 / N72：这四个类在源码里实有 [LeanModule] 与
            
            //   判据：反射读 dll —— dll 里带 [LeanModule] 的 271 个模块 vs 本表 267 行，差集恰为这 4 个。
            //   ★ 2026-10-21 现值：本表现 353 行、dll 里带 [LeanModule] 的模块 353 个（一一对应，差集 0）。
            //   正对照已跑：同一条检索式查 G01 在 dll 与本表均 HIT（否定结论必须先过正对照）。
            //   ⚠ 这四个都没写 HostGen 参数 ⇒ 默认 V16 ⇒ **在 1.7 上按设计休眠**（ELIGIBLE=False）。
            //     补登记只恢复「探针能覆盖 / 维护者看得到它们」，**不改变 1.7 的生效面**。
            new ManifestRow("N40", typeof(N40), nameof(N40.Bind), ProbeSideFx.IMPURE, "RimLean.N40.Bind"),
            new ManifestRow("N61", typeof(N61), nameof(N61.Bind), ProbeSideFx.IMPURE, "RimLean.N61.Bind"),
            new ManifestRow("N62", typeof(N62), nameof(N62.Bind), ProbeSideFx.IMPURE, "RimLean.N62.Bind"),
            new ManifestRow("N72", typeof(N72), nameof(N72.Bind), ProbeSideFx.IMPURE, "RimLean.N72.Bind"),
            new ManifestRow("R01", typeof(R01), nameof(R01.Bind), ProbeSideFx.IMPURE, "RimLean.R01.Bind"),
            new ManifestRow("R02", typeof(R02), nameof(R02.Bind), ProbeSideFx.IMPURE, "RimLean.R02.Bind"),
            new ManifestRow("R03", typeof(R03), nameof(R03.Bind), ProbeSideFx.IMPURE, "RimLean.R03.Bind"),
            new ManifestRow("R04", typeof(R04), nameof(R04.Bind), ProbeSideFx.IMPURE, "RimLean.R04.Bind"),
            new ManifestRow("R05", typeof(R05), nameof(R05.Bind), ProbeSideFx.IMPURE, "RimLean.R05.Bind"),
            new ManifestRow("R06", typeof(R06), nameof(R06.Bind), ProbeSideFx.IMPURE, "RimLean.R06.Bind"),
            new ManifestRow("R08", typeof(R08), nameof(R08.Bind), ProbeSideFx.IMPURE, "RimLean.R08.Bind"),
            new ManifestRow("R09", typeof(R09), nameof(R09.Bind), ProbeSideFx.IMPURE, "RimLean.R09.Bind"),
            new ManifestRow("R10", typeof(R10), nameof(R10.Bind), ProbeSideFx.IMPURE, "RimLean.R10.Bind"),
            new ManifestRow("R12", typeof(R12), nameof(R12.Bind), ProbeSideFx.IMPURE, "RimLean.R12.Bind"),
            new ManifestRow("R13", typeof(R13), nameof(R13.Bind), ProbeSideFx.IMPURE, "RimLean.R13.Bind"),
            new ManifestRow("R15", typeof(R15), nameof(R15.Bind), ProbeSideFx.IMPURE, "RimLean.R15.Bind"),
            new ManifestRow("R16", typeof(R16), nameof(R16.Bind), ProbeSideFx.IMPURE, "RimLean.R16.Bind"),
            new ManifestRow("R17", typeof(R17), nameof(R17.Bind), ProbeSideFx.IMPURE, "RimLean.R17.Bind"),
            new ManifestRow("R18", typeof(R18), nameof(R18.Bind), ProbeSideFx.IMPURE, "RimLean.R18.Bind"),
            new ManifestRow("R19", typeof(R19), nameof(R19.Bind), ProbeSideFx.IMPURE, "RimLean.R19.Bind"),
            new ManifestRow("R20", typeof(R20), nameof(R20.Bind), ProbeSideFx.IMPURE, "RimLean.R20.Bind"),
            new ManifestRow("R22", typeof(R22), nameof(R22.Bind), ProbeSideFx.IMPURE, "RimLean.R22.Bind"),
            new ManifestRow("R28", typeof(R28), nameof(R28.Bind), ProbeSideFx.IMPURE, "RimLean.R28.Bind"),
            new ManifestRow("R30", typeof(R30), nameof(R30.Bind), ProbeSideFx.IMPURE, "RimLean.R30.Bind"),
            new ManifestRow("R31", typeof(R31), nameof(R31.Bind), ProbeSideFx.IMPURE, "RimLean.R31.Bind"),
            new ManifestRow("G1", typeof(G1), nameof(G1.Bind), ProbeSideFx.IMPURE, "RimLean.G1.Bind"),
            new ManifestRow("F01", typeof(S1D13700010), nameof(S1D13700010.Bind), ProbeSideFx.IMPURE, "RimLean.S1D13700010.Bind"),
            new ManifestRow("P10", typeof(Probe), nameof(Probe.Bind), ProbeSideFx.IMPURE, "RimLean.Probe.Bind"),
            new ManifestRow("R35", typeof(R35), nameof(R35.Bind), ProbeSideFx.IMPURE, "RimLean.R35.Bind"),
            // ★ 2026-10-12 补登 M09 / M10 / R21：源码树里实有 56 个 [LeanModule]，本表只有 53 行。
            //   ★ 2026-10-21 现值：实编 361 个源文件（Source 下 364 个 .cs 减去 3 个 `-(pre|old|bak)` 备份文件）；
            //     参与编译的 [LeanModule] 模块 353 个，与本表 353 行一一对应（双向差集 0）。
            
            //   （SlotConstIds/Rows 47 项、NoCallPointIds/Rows 4 项、SlotNotApplicableIds/Rows/Names 7 项）
            //   与各模块自己的 `const int Slot`、以及 Core.cs 里 F01 的 `const int Slot = 54`，
            //   全部按**行号**硬编码。插中间会让 45 行整体后移 ⇒ 要么改表（47+4+7 处）要么静默错位。
            //   追加在末尾 ⇒ 原 0-52 行一字不动，新模块拿 53 / 54 / 55。
            //   ★ 2026-10-21 现值：M09 / M10 / R21 现为 57 / 58 / 59；「原 0-52 一字不动」已被 10-18 在第 25 行插入 4 行（N40/N61/N62/N72）打破。
            //   ⚠ 三个都是**未插桩**形态（无 `private const int Slot`、无 ModuleProbe 打点），
            //   与同在表内却不在任何中央表里的 R35 同形 ⇒ SelfCheck 的完备性反向对账不会抛。
            new ManifestRow("M09", typeof(M09), nameof(M09.Bind), ProbeSideFx.IMPURE, "RimLean.M09.Bind"),
            new ManifestRow("M10", typeof(M10), nameof(M10.Bind), ProbeSideFx.IMPURE, "RimLean.M10.Bind"),
            new ManifestRow("R21", typeof(R21), nameof(R21.Bind), ProbeSideFx.IMPURE, "RimLean.R21.Bind"),
        
            new ManifestRow("G01", typeof(G01), nameof(G01.Bind), ProbeSideFx.IMPURE, "RimLean.G01.Bind"),
            new ManifestRow("G02", typeof(G02), nameof(G02.Bind), ProbeSideFx.IMPURE, "RimLean.G02.Bind"),
            new ManifestRow("G03", typeof(G03), nameof(G03.Bind), ProbeSideFx.IMPURE, "RimLean.G03.Bind"),
            new ManifestRow("G04", typeof(G04), nameof(G04.Bind), ProbeSideFx.IMPURE, "RimLean.G04.Bind"),
            new ManifestRow("G05", typeof(G05), nameof(G05.Bind), ProbeSideFx.IMPURE, "RimLean.G05.Bind"),
            new ManifestRow("G06", typeof(G06), nameof(G06.Bind), ProbeSideFx.IMPURE, "RimLean.G06.Bind"),
            new ManifestRow("G07", typeof(G07), nameof(G07.Bind), ProbeSideFx.IMPURE, "RimLean.G07.Bind"),
            new ManifestRow("G08", typeof(G08), nameof(G08.Bind), ProbeSideFx.IMPURE, "RimLean.G08.Bind"),
            new ManifestRow("G09", typeof(G09), nameof(G09.Bind), ProbeSideFx.IMPURE, "RimLean.G09.Bind"),
            new ManifestRow("G10", typeof(G10), nameof(G10.Bind), ProbeSideFx.IMPURE, "RimLean.G10.Bind"),
            new ManifestRow("G11", typeof(G11), nameof(G11.Bind), ProbeSideFx.IMPURE, "RimLean.G11.Bind"),
            new ManifestRow("G40", typeof(G40), nameof(G40.Bind), ProbeSideFx.IMPURE, "RimLean.G40.Bind"),
            new ManifestRow("G20", typeof(G20), nameof(G20.Bind), ProbeSideFx.IMPURE, "RimLean.G20.Bind"),
            new ManifestRow("G60", typeof(G60), nameof(G60.Bind), ProbeSideFx.IMPURE, "RimLean.G60.Bind"),
            new ManifestRow("G90", typeof(G90), nameof(G90.Bind), ProbeSideFx.IMPURE, "RimLean.G90.Bind"),
            new ManifestRow("G110", typeof(G110), nameof(G110.Bind), ProbeSideFx.IMPURE, "RimLean.G110.Bind"),
            new ManifestRow("G120", typeof(G120), nameof(G120.Bind), ProbeSideFx.IMPURE, "RimLean.G120.Bind"),
            new ManifestRow("G140", typeof(G140), nameof(G140.Bind), ProbeSideFx.IMPURE, "RimLean.G140.Bind"),
            new ManifestRow("G141", typeof(G141), nameof(G141.Bind), ProbeSideFx.IMPURE, "RimLean.G141.Bind"),
            new ManifestRow("G142", typeof(G142), nameof(G142.Bind), ProbeSideFx.IMPURE, "RimLean.G142.Bind"),
            new ManifestRow("G180", typeof(G180), nameof(G180.Bind), ProbeSideFx.IMPURE, "RimLean.G180.Bind"),
            new ManifestRow("G210", typeof(G210), nameof(G210.Bind), ProbeSideFx.IMPURE, "RimLean.G210.Bind"),
            new ManifestRow("G240", typeof(G240), nameof(G240.Bind), ProbeSideFx.IMPURE, "RimLean.G240.Bind"),
            new ManifestRow("G241", typeof(G241), nameof(G241.Bind), ProbeSideFx.IMPURE, "RimLean.G241.Bind"),
        
            new ManifestRow("G252", typeof(G252), nameof(G252.Bind), ProbeSideFx.IMPURE, "RimLean.G252.Bind"),
            new ManifestRow("G253", typeof(G253), nameof(G253.Bind), ProbeSideFx.IMPURE, "RimLean.G253.Bind"),
        
            new ManifestRow("G262", typeof(G262), nameof(G262.Bind), ProbeSideFx.IMPURE, "RimLean.G262.Bind"),
            new ManifestRow("G272", typeof(G272), nameof(G272.Bind), ProbeSideFx.IMPURE, "RimLean.G272.Bind"),
            new ManifestRow("G274", typeof(G274), nameof(G274.Bind), ProbeSideFx.IMPURE, "RimLean.G274.Bind"),
        
            new ManifestRow("G298", typeof(G298), nameof(G298.Bind), ProbeSideFx.IMPURE, "RimLean.G298.Bind"),
            new ManifestRow("G308", typeof(G308), nameof(G308.Bind), ProbeSideFx.IMPURE, "RimLean.G308.Bind"),
            new ManifestRow("G318", typeof(G318), nameof(G318.Bind), ProbeSideFx.IMPURE, "RimLean.G318.Bind"),
        
            new ManifestRow("G352", typeof(G352), nameof(G352.Bind), ProbeSideFx.IMPURE, "RimLean.G352.Bind"),
            new ManifestRow("G334", typeof(G334), nameof(G334.Bind), ProbeSideFx.IMPURE, "RimLean.G334.Bind"),
            new ManifestRow("G344", typeof(G344), nameof(G344.Bind), ProbeSideFx.IMPURE, "RimLean.G344.Bind"),
        
            new ManifestRow("G362", typeof(G362), nameof(G362.Bind), ProbeSideFx.IMPURE, "RimLean.G362.Bind"),
            new ManifestRow("G372", typeof(G372), nameof(G372.Bind), ProbeSideFx.IMPURE, "RimLean.G372.Bind"),
        
            new ManifestRow("G392", typeof(G392), nameof(G392.Bind), ProbeSideFx.IMPURE, "RimLean.G392.Bind"),
            new ManifestRow("G393", typeof(G393), nameof(G393.Bind), ProbeSideFx.IMPURE, "RimLean.G393.Bind"),
            new ManifestRow("G402", typeof(G402), nameof(G402.Bind), ProbeSideFx.IMPURE, "RimLean.G402.Bind"),
            new ManifestRow("G403", typeof(G403), nameof(G403.Bind), ProbeSideFx.IMPURE, "RimLean.G403.Bind"),
        
            new ManifestRow("G422", typeof(G422), nameof(G422.Bind), ProbeSideFx.IMPURE, "RimLean.G422.Bind"),
            new ManifestRow("G432", typeof(G432), nameof(G432.Bind), ProbeSideFx.IMPURE, "RimLean.G432.Bind"),
            new ManifestRow("G442", typeof(G442), nameof(G442.Bind), ProbeSideFx.IMPURE, "RimLean.G442.Bind"),
            new ManifestRow("G443", typeof(G443), nameof(G443.Bind), ProbeSideFx.IMPURE, "RimLean.G443.Bind"),
        
            new ManifestRow("G462", typeof(G462), nameof(G462.Bind), ProbeSideFx.IMPURE, "RimLean.G462.Bind"),
            new ManifestRow("G472", typeof(G472), nameof(G472.Bind), ProbeSideFx.IMPURE, "RimLean.G472.Bind"),
        
            new ManifestRow("G482", typeof(G482), nameof(G482.Bind), ProbeSideFx.IMPURE, "RimLean.G482.Bind"),
            new ManifestRow("G483", typeof(G483), nameof(G483.Bind), ProbeSideFx.IMPURE, "RimLean.G483.Bind"),
            new ManifestRow("G484", typeof(G484), nameof(G484.Bind), ProbeSideFx.IMPURE, "RimLean.G484.Bind"),
        
            new ManifestRow("G502", typeof(G502), nameof(G502.Bind), ProbeSideFx.IMPURE, "RimLean.G502.Bind"),
            new ManifestRow("G503", typeof(G503), nameof(G503.Bind), ProbeSideFx.IMPURE, "RimLean.G503.Bind"),
            new ManifestRow("G504", typeof(G504), nameof(G504.Bind), ProbeSideFx.IMPURE, "RimLean.G504.Bind"),
            new ManifestRow("G505", typeof(G505), nameof(G505.Bind), ProbeSideFx.IMPURE, "RimLean.G505.Bind"),
        
            new ManifestRow("G492", typeof(G492), nameof(G492.Bind), ProbeSideFx.IMPURE, "RimLean.G492.Bind"),
            new ManifestRow("G493", typeof(G493), nameof(G493.Bind), ProbeSideFx.IMPURE, "RimLean.G493.Bind"),
            new ManifestRow("G494", typeof(G494), nameof(G494.Bind), ProbeSideFx.IMPURE, "RimLean.G494.Bind"),
        
            new ManifestRow("G512", typeof(G512), nameof(G512.Bind), ProbeSideFx.IMPURE, "RimLean.G512.Bind"),
            new ManifestRow("G513", typeof(G513), nameof(G513.Bind), ProbeSideFx.IMPURE, "RimLean.G513.Bind"),
            new ManifestRow("G514", typeof(G514), nameof(G514.Bind), ProbeSideFx.IMPURE, "RimLean.G514.Bind"),
        
            new ManifestRow("G522", typeof(G522), nameof(G522.Bind), ProbeSideFx.IMPURE, "RimLean.G522.Bind"),
            new ManifestRow("G524", typeof(G524), nameof(G524.Bind), ProbeSideFx.IMPURE, "RimLean.G524.Bind"),
            new ManifestRow("G525", typeof(G525), nameof(G525.Bind), ProbeSideFx.IMPURE, "RimLean.G525.Bind"),
            new ManifestRow("G526", typeof(G526), nameof(G526.Bind), ProbeSideFx.IMPURE, "RimLean.G526.Bind"),
            new ManifestRow("G527", typeof(G527), nameof(G527.Bind), ProbeSideFx.IMPURE, "RimLean.G527.Bind"),
            new ManifestRow("G528", typeof(G528), nameof(G528.Bind), ProbeSideFx.IMPURE, "RimLean.G528.Bind"),
            new ManifestRow("G532", typeof(G532), nameof(G532.Bind), ProbeSideFx.IMPURE, "RimLean.G532.Bind"),
            new ManifestRow("G534", typeof(G534), nameof(G534.Bind), ProbeSideFx.IMPURE, "RimLean.G534.Bind"),
        
            new ManifestRow("G542", typeof(G542), nameof(G542.Bind), ProbeSideFx.IMPURE, "RimLean.G542.Bind"),
        
            new ManifestRow("G552", typeof(G552), nameof(G552.Bind), ProbeSideFx.IMPURE, "RimLean.G552.Bind"),
            new ManifestRow("G562", typeof(G562), nameof(G562.Bind), ProbeSideFx.IMPURE, "RimLean.G562.Bind"),
        
            new ManifestRow("G572", typeof(G572), nameof(G572.Bind), ProbeSideFx.IMPURE, "RimLean.G572.Bind"),
            new ManifestRow("G602", typeof(G602), nameof(G602.Bind), ProbeSideFx.IMPURE, "RimLean.G602.Bind"),
        
            new ManifestRow("G672", typeof(G672), nameof(G672.Bind), ProbeSideFx.IMPURE, "RimLean.G672.Bind"),
            new ManifestRow("G682", typeof(G682), nameof(G682.Bind), ProbeSideFx.IMPURE, "RimLean.G682.Bind"),
        
            new ManifestRow("G742", typeof(G742), nameof(G742.Bind), ProbeSideFx.IMPURE, "RimLean.G742.Bind"),
            new ManifestRow("G752", typeof(G752), nameof(G752.Bind), ProbeSideFx.IMPURE, "RimLean.G752.Bind"),
        
            new ManifestRow("G812", typeof(G812), nameof(G812.Bind), ProbeSideFx.IMPURE, "RimLean.G812.Bind"),
            new ManifestRow("G892", typeof(G892), nameof(G892.Bind), ProbeSideFx.IMPURE, "RimLean.G892.Bind"),
            new ManifestRow("G893", typeof(G893), nameof(G893.Bind), ProbeSideFx.IMPURE, "RimLean.G893.Bind"),
            new ManifestRow("G912", typeof(G912), nameof(G912.Bind), ProbeSideFx.IMPURE, "RimLean.G912.Bind"),
            new ManifestRow("G922", typeof(G922), nameof(G922.Bind), ProbeSideFx.IMPURE, "RimLean.G922.Bind"),
            new ManifestRow("G923", typeof(G923), nameof(G923.Bind), ProbeSideFx.IMPURE, "RimLean.G923.Bind"),
            new ManifestRow("G942", typeof(G942), nameof(G942.Bind), ProbeSideFx.IMPURE, "RimLean.G942.Bind"),
            new ManifestRow("G962", typeof(G962), nameof(G962.Bind), ProbeSideFx.IMPURE, "RimLean.G962.Bind"),
            new ManifestRow("G1012", typeof(G1012), nameof(G1012.Bind), ProbeSideFx.IMPURE, "RimLean.G1012.Bind"),
            new ManifestRow("G1082", typeof(G1082), nameof(G1082.Bind), ProbeSideFx.IMPURE, "RimLean.G1082.Bind"),
            new ManifestRow("G1092", typeof(G1092), nameof(G1092.Bind), ProbeSideFx.IMPURE, "RimLean.G1092.Bind"),
            new ManifestRow("G1093", typeof(G1093), nameof(G1093.Bind), ProbeSideFx.IMPURE, "RimLean.G1093.Bind"),
            new ManifestRow("G1102", typeof(G1102), nameof(G1102.Bind), ProbeSideFx.IMPURE, "RimLean.G1102.Bind"),
            new ManifestRow("G1122", typeof(G1122), nameof(G1122.Bind), ProbeSideFx.IMPURE, "RimLean.G1122.Bind"),
            new ManifestRow("G1132", typeof(G1132), nameof(G1132.Bind), ProbeSideFx.IMPURE, "RimLean.G1132.Bind"),
            new ManifestRow("G1142", typeof(G1142), nameof(G1142.Bind), ProbeSideFx.IMPURE, "RimLean.G1142.Bind"),
            new ManifestRow("G1152", typeof(G1152), nameof(G1152.Bind), ProbeSideFx.IMPURE, "RimLean.G1152.Bind"),
            new ManifestRow("G1153", typeof(G1153), nameof(G1153.Bind), ProbeSideFx.IMPURE, "RimLean.G1153.Bind"),
            new ManifestRow("G1182", typeof(G1182), nameof(G1182.Bind), ProbeSideFx.IMPURE, "RimLean.G1182.Bind"),
            new ManifestRow("G1192", typeof(G1192), nameof(G1192.Bind), ProbeSideFx.IMPURE, "RimLean.G1192.Bind"),
            new ManifestRow("G1202", typeof(G1202), nameof(G1202.Bind), ProbeSideFx.IMPURE, "RimLean.G1202.Bind"),
            new ManifestRow("G1203", typeof(G1203), nameof(G1203.Bind), ProbeSideFx.IMPURE, "RimLean.G1203.Bind"),
            new ManifestRow("G1212", typeof(G1212), nameof(G1212.Bind), ProbeSideFx.IMPURE, "RimLean.G1212.Bind"),
            new ManifestRow("G1213", typeof(G1213), nameof(G1213.Bind), ProbeSideFx.IMPURE, "RimLean.G1213.Bind"),
            new ManifestRow("G1214", typeof(G1214), nameof(G1214.Bind), ProbeSideFx.IMPURE, "RimLean.G1214.Bind"),
            new ManifestRow("G1215", typeof(G1215), nameof(G1215.Bind), ProbeSideFx.IMPURE, "RimLean.G1215.Bind"),
            new ManifestRow("G1239", typeof(G1239), nameof(G1239.Bind), ProbeSideFx.IMPURE, "RimLean.G1239.Bind"),
            new ManifestRow("G1240", typeof(G1240), nameof(G1240.Bind), ProbeSideFx.IMPURE, "RimLean.G1240.Bind"),
            new ManifestRow("G1251", typeof(G1251), nameof(G1251.Bind), ProbeSideFx.IMPURE, "RimLean.G1251.Bind"),
            new ManifestRow("G1335", typeof(G1335), nameof(G1335.Bind), ProbeSideFx.IMPURE, "RimLean.G1335.Bind"),
            new ManifestRow("G1336", typeof(G1336), nameof(G1336.Bind), ProbeSideFx.IMPURE, "RimLean.G1336.Bind"),
            new ManifestRow("G1337", typeof(G1337), nameof(G1337.Bind), ProbeSideFx.IMPURE, "RimLean.G1337.Bind"),
            new ManifestRow("G1348", typeof(G1348), nameof(G1348.Bind), ProbeSideFx.IMPURE, "RimLean.G1348.Bind"),
            new ManifestRow("G1360", typeof(G1360), nameof(G1360.Bind), ProbeSideFx.IMPURE, "RimLean.G1360.Bind"),
            new ManifestRow("G1372", typeof(G1372), nameof(G1372.Bind), ProbeSideFx.IMPURE, "RimLean.G1372.Bind"),
            new ManifestRow("G1396", typeof(G1396), nameof(G1396.Bind), ProbeSideFx.IMPURE, "RimLean.G1396.Bind"),
            new ManifestRow("G1408", typeof(G1408), nameof(G1408.Bind), ProbeSideFx.IMPURE, "RimLean.G1408.Bind"),
            new ManifestRow("G1432", typeof(G1432), nameof(G1432.Bind), ProbeSideFx.IMPURE, "RimLean.G1432.Bind"),
            new ManifestRow("G1468", typeof(G1468), nameof(G1468.Bind), ProbeSideFx.IMPURE, "RimLean.G1468.Bind"),
            new ManifestRow("G1480", typeof(G1480), nameof(G1480.Bind), ProbeSideFx.IMPURE, "RimLean.G1480.Bind"),
            new ManifestRow("G1444", typeof(G1444), nameof(G1444.Bind), ProbeSideFx.IMPURE, "RimLean.G1444.Bind"),
            new ManifestRow("G1456", typeof(G1456), nameof(G1456.Bind), ProbeSideFx.IMPURE, "RimLean.G1456.Bind"),
            new ManifestRow("G1481", typeof(G1481), nameof(G1481.Bind), ProbeSideFx.IMPURE, "RimLean.G1481.Bind"),
            new ManifestRow("G1482", typeof(G1482), nameof(G1482.Bind), ProbeSideFx.IMPURE, "RimLean.G1482.Bind"),
            new ManifestRow("G1483", typeof(G1483), nameof(G1483.Bind), ProbeSideFx.IMPURE, "RimLean.G1483.Bind"),
            new ManifestRow("G1495", typeof(G1495), nameof(G1495.Bind), ProbeSideFx.IMPURE, "RimLean.G1495.Bind"),
            new ManifestRow("G1507", typeof(G1507), nameof(G1507.Bind), ProbeSideFx.IMPURE, "RimLean.G1507.Bind"),
            new ManifestRow("G1508", typeof(G1508), nameof(G1508.Bind), ProbeSideFx.IMPURE, "RimLean.G1508.Bind"),
            new ManifestRow("G1531", typeof(G1531), nameof(G1531.Bind), ProbeSideFx.IMPURE, "RimLean.G1531.Bind"),
            new ManifestRow("G1543", typeof(G1543), nameof(G1543.Bind), ProbeSideFx.IMPURE, "RimLean.G1543.Bind"),
            new ManifestRow("G1544", typeof(G1544), nameof(G1544.Bind), ProbeSideFx.IMPURE, "RimLean.G1544.Bind"),
            new ManifestRow("G1555", typeof(G1555), nameof(G1555.Bind), ProbeSideFx.IMPURE, "RimLean.G1555.Bind"),
            new ManifestRow("G1567", typeof(G1567), nameof(G1567.Bind), ProbeSideFx.IMPURE, "RimLean.G1567.Bind"),
            new ManifestRow("G1568", typeof(G1568), nameof(G1568.Bind), ProbeSideFx.IMPURE, "RimLean.G1568.Bind"),
            new ManifestRow("G1569", typeof(G1569), nameof(G1569.Bind), ProbeSideFx.IMPURE, "RimLean.G1569.Bind"),
            new ManifestRow("G1570", typeof(G1570), nameof(G1570.Bind), ProbeSideFx.IMPURE, "RimLean.G1570.Bind"),
            new ManifestRow("G1571", typeof(G1571), nameof(G1571.Bind), ProbeSideFx.IMPURE, "RimLean.G1571.Bind"),
            new ManifestRow("G1572", typeof(G1572), nameof(G1572.Bind), ProbeSideFx.IMPURE, "RimLean.G1572.Bind"),
            new ManifestRow("G1583", typeof(G1583), nameof(G1583.Bind), ProbeSideFx.IMPURE, "RimLean.G1583.Bind"),
            new ManifestRow("G1587", typeof(G1587), nameof(G1587.Bind), ProbeSideFx.IMPURE, "RimLean.G1587.Bind"),
            new ManifestRow("G1588", typeof(G1588), nameof(G1588.Bind), ProbeSideFx.IMPURE, "RimLean.G1588.Bind"),
            new ManifestRow("G1612", typeof(G1612), nameof(G1612.Bind), ProbeSideFx.IMPURE, "RimLean.G1612.Bind"),
            new ManifestRow("G1636", typeof(G1636), nameof(G1636.Bind), ProbeSideFx.IMPURE, "RimLean.G1636.Bind"),
            new ManifestRow("G1637", typeof(G1637), nameof(G1637.Bind), ProbeSideFx.IMPURE, "RimLean.G1637.Bind"),
            new ManifestRow("G1638", typeof(G1638), nameof(G1638.Bind), ProbeSideFx.IMPURE, "RimLean.G1638.Bind"),
            new ManifestRow("G1639", typeof(G1639), nameof(G1639.Bind), ProbeSideFx.IMPURE, "RimLean.G1639.Bind"),
            new ManifestRow("G1650", typeof(G1650), nameof(G1650.Bind), ProbeSideFx.IMPURE, "RimLean.G1650.Bind"),
            new ManifestRow("G1662", typeof(G1662), nameof(G1662.Bind), ProbeSideFx.IMPURE, "RimLean.G1662.Bind"),
            new ManifestRow("G1686", typeof(G1686), nameof(G1686.Bind), ProbeSideFx.IMPURE, "RimLean.G1686.Bind"),
            new ManifestRow("G1687", typeof(G1687), nameof(G1687.Bind), ProbeSideFx.IMPURE, "RimLean.G1687.Bind"),
            new ManifestRow("G1698", typeof(G1698), nameof(G1698.Bind), ProbeSideFx.IMPURE, "RimLean.G1698.Bind"),
            new ManifestRow("G1699", typeof(G1699), nameof(G1699.Bind), ProbeSideFx.IMPURE, "RimLean.G1699.Bind"),
            new ManifestRow("G1711", typeof(G1711), nameof(G1711.Bind), ProbeSideFx.IMPURE, "RimLean.G1711.Bind"),
            new ManifestRow("G1723", typeof(G1723), nameof(G1723.Bind), ProbeSideFx.IMPURE, "RimLean.G1723.Bind"),
            new ManifestRow("G1724", typeof(G1724), nameof(G1724.Bind), ProbeSideFx.IMPURE, "RimLean.G1724.Bind"),
            new ManifestRow("G1725", typeof(G1725), nameof(G1725.Bind), ProbeSideFx.IMPURE, "RimLean.G1725.Bind"),
            new ManifestRow("G1726", typeof(G1726), nameof(G1726.Bind), ProbeSideFx.IMPURE, "RimLean.G1726.Bind"),
            new ManifestRow("G1748", typeof(G1748), nameof(G1748.Bind), ProbeSideFx.IMPURE, "RimLean.G1748.Bind"),
            new ManifestRow("G1760", typeof(G1760), nameof(G1760.Bind), ProbeSideFx.IMPURE, "RimLean.G1760.Bind"),
            new ManifestRow("G1774", typeof(G1774), nameof(G1774.Bind), ProbeSideFx.IMPURE, "RimLean.G1774.Bind"),
            new ManifestRow("G1798", typeof(G1798), nameof(G1798.Bind), ProbeSideFx.IMPURE, "RimLean.G1798.Bind"),
            new ManifestRow("G1822", typeof(G1822), nameof(G1822.Bind), ProbeSideFx.IMPURE, "RimLean.G1822.Bind"),
            new ManifestRow("G1834", typeof(G1834), nameof(G1834.Bind), ProbeSideFx.IMPURE, "RimLean.G1834.Bind"),
            new ManifestRow("G1846", typeof(G1846), nameof(G1846.Bind), ProbeSideFx.IMPURE, "RimLean.G1846.Bind"),
            new ManifestRow("G1858", typeof(G1858), nameof(G1858.Bind), ProbeSideFx.IMPURE, "RimLean.G1858.Bind"),
            new ManifestRow("G1859", typeof(G1859), nameof(G1859.Bind), ProbeSideFx.IMPURE, "RimLean.G1859.Bind"),
            new ManifestRow("G1860", typeof(G1860), nameof(G1860.Bind), ProbeSideFx.IMPURE, "RimLean.G1860.Bind"),
            new ManifestRow("G1870", typeof(G1870), nameof(G1870.Bind), ProbeSideFx.IMPURE, "RimLean.G1870.Bind"),
            new ManifestRow("G1882", typeof(G1882), nameof(G1882.Bind), ProbeSideFx.IMPURE, "RimLean.G1882.Bind"),
            new ManifestRow("G1883", typeof(G1883), nameof(G1883.Bind), ProbeSideFx.IMPURE, "RimLean.G1883.Bind"),
            new ManifestRow("G1894", typeof(G1894), nameof(G1894.Bind), ProbeSideFx.IMPURE, "RimLean.G1894.Bind"),
            new ManifestRow("G1906", typeof(G1906), nameof(G1906.Bind), ProbeSideFx.IMPURE, "RimLean.G1906.Bind"),
        
            new ManifestRow("G1919", typeof(G1919), nameof(G1919.Bind), ProbeSideFx.IMPURE, "RimLean.G1919.Bind"),
            new ManifestRow("G1907", typeof(G1907), nameof(G1907.Bind), ProbeSideFx.IMPURE, "RimLean.G1907.Bind"),
            new ManifestRow("G1931", typeof(G1931), nameof(G1931.Bind), ProbeSideFx.IMPURE, "RimLean.G1931.Bind"),
        
            new ManifestRow("G1911", typeof(G1911), nameof(G1911.Bind), ProbeSideFx.IMPURE, "RimLean.G1911.Bind"),
            new ManifestRow("G1912", typeof(G1912), nameof(G1912.Bind), ProbeSideFx.IMPURE, "RimLean.G1912.Bind"),
        
            new ManifestRow("G2007", typeof(G2007), nameof(G2007.Bind), ProbeSideFx.IMPURE, "RimLean.G2007.Bind"),
        
            new ManifestRow("G2040", typeof(G2040), nameof(G2040.Bind), ProbeSideFx.IMPURE, "RimLean.G2040.Bind"),
        
            new ManifestRow("G2075", typeof(G2075), nameof(G2075.Bind), ProbeSideFx.IMPURE, "RimLean.G2075.Bind"),
        
            new ManifestRow("G2087", typeof(G2087), nameof(G2087.Bind), ProbeSideFx.IMPURE, "RimLean.G2087.Bind"),
        
            new ManifestRow("G2079", typeof(G2079), nameof(G2079.Bind), ProbeSideFx.IMPURE, "RimLean.G2079.Bind"),
            new ManifestRow("G2080", typeof(G2080), nameof(G2080.Bind), ProbeSideFx.IMPURE, "RimLean.G2080.Bind"),
        
            new ManifestRow("G1915", typeof(G1915), nameof(G1915.Bind), ProbeSideFx.IMPURE, "RimLean.G1915.Bind"),
        
            new ManifestRow("G2139", typeof(G2139), nameof(G2139.Bind), ProbeSideFx.IMPURE, "RimLean.G2139.Bind"),
        
            new ManifestRow("G8124", typeof(G8124), nameof(G8124.Bind), ProbeSideFx.IMPURE, "RimLean.G8124.Bind"),
            new ManifestRow("G8144", typeof(G8144), nameof(G8144.Bind), ProbeSideFx.IMPURE, "RimLean.G8144.Bind"),
            new ManifestRow("G8161", typeof(G8161), nameof(G8161.Bind), ProbeSideFx.IMPURE, "RimLean.G8161.Bind"),
            new ManifestRow("G8162", typeof(G8162), nameof(G8162.Bind), ProbeSideFx.IMPURE, "RimLean.G8162.Bind"),
            new ManifestRow("G8188", typeof(G8188), nameof(G8188.Bind), ProbeSideFx.IMPURE, "RimLean.G8188.Bind"),
            new ManifestRow("G8192", typeof(G8192), nameof(G8192.Bind), ProbeSideFx.IMPURE, "RimLean.G8192.Bind"),
            new ManifestRow("G8207", typeof(G8207), nameof(G8207.Bind), ProbeSideFx.IMPURE, "RimLean.G8207.Bind"),
            new ManifestRow("G2155", typeof(G2155), nameof(G2155.Bind), ProbeSideFx.IMPURE, "RimLean.G2155.Bind"),
        
            new ManifestRow("G2147", typeof(G2147), nameof(G2147.Bind), ProbeSideFx.IMPURE, "RimLean.G2147.Bind"),
        
            new ManifestRow("G2168", typeof(G2168), nameof(G2168.Bind), ProbeSideFx.IMPURE, "RimLean.G2168.Bind"),
        
            new ManifestRow("G2179", typeof(G2179), nameof(G2179.Bind), ProbeSideFx.IMPURE, "RimLean.G2179.Bind"),
            new ManifestRow("G2180", typeof(G2180), nameof(G2180.Bind), ProbeSideFx.IMPURE, "RimLean.G2180.Bind"),
        
            new ManifestRow("G2184", typeof(G2184), nameof(G2184.Bind), ProbeSideFx.IMPURE, "RimLean.G2184.Bind"),
            new ManifestRow("G2185", typeof(G2185), nameof(G2185.Bind), ProbeSideFx.IMPURE, "RimLean.G2185.Bind"),
            new ManifestRow("G2189", typeof(G2189), nameof(G2189.Bind), ProbeSideFx.IMPURE, "RimLean.G2189.Bind"),
        
            new ManifestRow("G2199", typeof(G2199), nameof(G2199.Bind), ProbeSideFx.IMPURE, "RimLean.G2199.Bind"),
            new ManifestRow("G2209", typeof(G2209), nameof(G2209.Bind), ProbeSideFx.IMPURE, "RimLean.G2209.Bind"),
            new ManifestRow("G2210", typeof(G2210), nameof(G2210.Bind), ProbeSideFx.IMPURE, "RimLean.G2210.Bind"),
        
            new ManifestRow("G2211", typeof(G2211), nameof(G2211.Bind), ProbeSideFx.IMPURE, "RimLean.G2211.Bind"),
        
            new ManifestRow("G2236", typeof(G2236), nameof(G2236.Bind), ProbeSideFx.IMPURE, "RimLean.G2236.Bind"),
            new ManifestRow("G2237", typeof(G2237), nameof(G2237.Bind), ProbeSideFx.IMPURE, "RimLean.G2237.Bind"),
        
            new ManifestRow("G2251", typeof(G2251), nameof(G2251.Bind), ProbeSideFx.IMPURE, "RimLean.G2251.Bind"),
        
            new ManifestRow("G2252", typeof(G2252), nameof(G2252.Bind), ProbeSideFx.IMPURE, "RimLean.G2252.Bind"),
            new ManifestRow("G2253", typeof(G2253), nameof(G2253.Bind), ProbeSideFx.IMPURE, "RimLean.G2253.Bind"),
            new ManifestRow("G2260", typeof(G2260), nameof(G2260.Bind), ProbeSideFx.IMPURE, "RimLean.G2260.Bind"),
            new ManifestRow("G2272", typeof(G2272), nameof(G2272.Bind), ProbeSideFx.IMPURE, "RimLean.G2272.Bind"),
            new ManifestRow("G2273", typeof(G2273), nameof(G2273.Bind), ProbeSideFx.IMPURE, "RimLean.G2273.Bind"),
            new ManifestRow("G2274", typeof(G2274), nameof(G2274.Bind), ProbeSideFx.IMPURE, "RimLean.G2274.Bind"),
            new ManifestRow("G2256", typeof(G2256), nameof(G2256.Bind), ProbeSideFx.IMPURE, "RimLean.G2256.Bind"),
            new ManifestRow("G2257", typeof(G2257), nameof(G2257.Bind), ProbeSideFx.IMPURE, "RimLean.G2257.Bind"),
            new ManifestRow("G2264", typeof(G2264), nameof(G2264.Bind), ProbeSideFx.IMPURE, "RimLean.G2264.Bind"),
        
            new ManifestRow("G2292", typeof(G2292), nameof(G2292.Bind), ProbeSideFx.IMPURE, "RimLean.G2292.Bind"),
            new ManifestRow("G2296", typeof(G2296), nameof(G2296.Bind), ProbeSideFx.IMPURE, "RimLean.G2296.Bind"),
            new ManifestRow("G2297", typeof(G2297), nameof(G2297.Bind), ProbeSideFx.IMPURE, "RimLean.G2297.Bind"),
            new ManifestRow("G2298", typeof(G2298), nameof(G2298.Bind), ProbeSideFx.IMPURE, "RimLean.G2298.Bind"),
            new ManifestRow("G2299", typeof(G2299), nameof(G2299.Bind), ProbeSideFx.IMPURE, "RimLean.G2299.Bind"),
            new ManifestRow("G2288", typeof(G2288), nameof(G2288.Bind), ProbeSideFx.IMPURE, "RimLean.G2288.Bind"),
            new ManifestRow("G2289", typeof(G2289), nameof(G2289.Bind), ProbeSideFx.IMPURE, "RimLean.G2289.Bind"),
            new ManifestRow("G2290", typeof(G2290), nameof(G2290.Bind), ProbeSideFx.IMPURE, "RimLean.G2290.Bind"),
            // ★ 后续追加 9 行（G2300-G2311），置于本清单末尾。
            
            //   （SlotConstIds/Rows、NoCallPointIds/Rows、SlotNotApplicableIds/Rows/Names）
            //   与各模块的 `const int Slot`、Core.cs 里 F01 的 `const int Slot = 54` 全部按行号硬编码。
            //   ⛔ 这 9 个模块都没有 `private const int Slot`、源码里也没有 ModuleProbe 插桩
            //   ⇒ 属「未插桩」形态，**不进** SlotConstIds / NoCallPointIds 两张中央表
            //   （加了反而会触发 SelfCheck 的「已登记为已插桩但无 private const int Slot」抛）。
            //   全部 [LeanModule(..., HostGen.V17)] ⇒ 1.7 上代际闸 ALLOW（反射实算 Eligible=True）。
            //   注：G2300/G2302/G2305/G2308-G2311 是「⚠ 部分承载」形态，ContractDescription
            
            new ManifestRow("G2300", typeof(G2300), nameof(G2300.Bind), ProbeSideFx.IMPURE, "RimLean.G2300.Bind"),
            new ManifestRow("G2301", typeof(G2301), nameof(G2301.Bind), ProbeSideFx.IMPURE, "RimLean.G2301.Bind"),
            new ManifestRow("G2302", typeof(G2302), nameof(G2302.Bind), ProbeSideFx.IMPURE, "RimLean.G2302.Bind"),
            new ManifestRow("G2304", typeof(G2304), nameof(G2304.Bind), ProbeSideFx.IMPURE, "RimLean.G2304.Bind"),
            new ManifestRow("G2305", typeof(G2305), nameof(G2305.Bind), ProbeSideFx.IMPURE, "RimLean.G2305.Bind"),
            new ManifestRow("G2308", typeof(G2308), nameof(G2308.Bind), ProbeSideFx.IMPURE, "RimLean.G2308.Bind"),
            new ManifestRow("G2309", typeof(G2309), nameof(G2309.Bind), ProbeSideFx.IMPURE, "RimLean.G2309.Bind"),
            new ManifestRow("G2310", typeof(G2310), nameof(G2310.Bind), ProbeSideFx.IMPURE, "RimLean.G2310.Bind"),
            new ManifestRow("G2311", typeof(G2311), nameof(G2311.Bind), ProbeSideFx.IMPURE, "RimLean.G2311.Bind"),
        
            new ManifestRow("G2320", typeof(G2320), nameof(G2320.Bind), ProbeSideFx.IMPURE, "RimLean.G2320.Bind"),
        
            new ManifestRow("G2329", typeof(G2329), nameof(G2329.Bind), ProbeSideFx.IMPURE, "RimLean.G2329.Bind"),
        
            new ManifestRow("G2336", typeof(G2336), nameof(G2336.Bind), ProbeSideFx.IMPURE, "RimLean.G2336.Bind"),
            new ManifestRow("G2341", typeof(G2341), nameof(G2341.Bind), ProbeSideFx.IMPURE, "RimLean.G2341.Bind"),
        
            new ManifestRow("G2349", typeof(G2349), nameof(G2349.Bind), ProbeSideFx.IMPURE, "RimLean.G2349.Bind"),
            new ManifestRow("G2350", typeof(G2350), nameof(G2350.Bind), ProbeSideFx.IMPURE, "RimLean.G2350.Bind"),
        
            new ManifestRow("G2369", typeof(G2369), nameof(G2369.Bind), ProbeSideFx.IMPURE, "RimLean.G2369.Bind"),
            new ManifestRow("G2373", typeof(G2373), nameof(G2373.Bind), ProbeSideFx.IMPURE, "RimLean.G2373.Bind"),
            new ManifestRow("G2374", typeof(G2374), nameof(G2374.Bind), ProbeSideFx.IMPURE, "RimLean.G2374.Bind"),
            new ManifestRow("G2377", typeof(G2377), nameof(G2377.Bind), ProbeSideFx.IMPURE, "RimLean.G2377.Bind"),
            new ManifestRow("G2381", typeof(G2381), nameof(G2381.Bind), ProbeSideFx.IMPURE, "RimLean.G2381.Bind"),
            new ManifestRow("G2385", typeof(G2385), nameof(G2385.Bind), ProbeSideFx.IMPURE, "RimLean.G2385.Bind"),
        
            new ManifestRow("G2390", typeof(G2390), nameof(G2390.Bind), ProbeSideFx.IMPURE, "RimLean.G2390.Bind"),
            new ManifestRow("G2394", typeof(G2394), nameof(G2394.Bind), ProbeSideFx.IMPURE, "RimLean.G2394.Bind"),
        
            new ManifestRow("G2398", typeof(G2398), nameof(G2398.Bind), ProbeSideFx.IMPURE, "RimLean.G2398.Bind"),
            new ManifestRow("G2402", typeof(G2402), nameof(G2402.Bind), ProbeSideFx.IMPURE, "RimLean.G2402.Bind"),
            new ManifestRow("G2406", typeof(G2406), nameof(G2406.Bind), ProbeSideFx.IMPURE, "RimLean.G2406.Bind"),
        
            new ManifestRow("G2414", typeof(G2414), nameof(G2414.Bind), ProbeSideFx.IMPURE, "RimLean.G2414.Bind"),
            new ManifestRow("G2415", typeof(G2415), nameof(G2415.Bind), ProbeSideFx.IMPURE, "RimLean.G2415.Bind"),
            new ManifestRow("G2419", typeof(G2419), nameof(G2419.Bind), ProbeSideFx.IMPURE, "RimLean.G2419.Bind"),
        
            new ManifestRow("G2506", typeof(G2506), nameof(G2506.Bind), ProbeSideFx.IMPURE, "RimLean.G2506.Bind"),
            new ManifestRow("G2510", typeof(G2510), nameof(G2510.Bind), ProbeSideFx.IMPURE, "RimLean.G2510.Bind"),
            new ManifestRow("G2511", typeof(G2511), nameof(G2511.Bind), ProbeSideFx.IMPURE, "RimLean.G2511.Bind"),
            new ManifestRow("G2514", typeof(G2514), nameof(G2514.Bind), ProbeSideFx.IMPURE, "RimLean.G2514.Bind"),
            new ManifestRow("G2515", typeof(G2515), nameof(G2515.Bind), ProbeSideFx.IMPURE, "RimLean.G2515.Bind"),
            new ManifestRow("G2516", typeof(G2516), nameof(G2516.Bind), ProbeSideFx.IMPURE, "RimLean.G2516.Bind"),
            new ManifestRow("G2522", typeof(G2522), nameof(G2522.Bind), ProbeSideFx.IMPURE, "RimLean.G2522.Bind"),
            new ManifestRow("G2523", typeof(G2523), nameof(G2523.Bind), ProbeSideFx.IMPURE, "RimLean.G2523.Bind"),
            new ManifestRow("G2527", typeof(G2527), nameof(G2527.Bind), ProbeSideFx.IMPURE, "RimLean.G2527.Bind"),
            new ManifestRow("G2462", typeof(G2462), nameof(G2462.Bind), ProbeSideFx.IMPURE, "RimLean.G2462.Bind"),
            new ManifestRow("G2469", typeof(G2469), nameof(G2469.Bind), ProbeSideFx.IMPURE, "RimLean.G2469.Bind"),
            new ManifestRow("G2468", typeof(G2468), nameof(G2468.Bind), ProbeSideFx.IMPURE, "RimLean.G2468.Bind"),
            new ManifestRow("G2471", typeof(G2471), nameof(G2471.Bind), ProbeSideFx.IMPURE, "RimLean.G2471.Bind"),
            new ManifestRow("G2480", typeof(G2480), nameof(G2480.Bind), ProbeSideFx.IMPURE, "RimLean.G2480.Bind"),
            new ManifestRow("G2481", typeof(G2481), nameof(G2481.Bind), ProbeSideFx.IMPURE, "RimLean.G2481.Bind"),
            new ManifestRow("G2482", typeof(G2482), nameof(G2482.Bind), ProbeSideFx.IMPURE, "RimLean.G2482.Bind"),
            new ManifestRow("G2490", typeof(G2490), nameof(G2490.Bind), ProbeSideFx.IMPURE, "RimLean.G2490.Bind"),
            new ManifestRow("G2491", typeof(G2491), nameof(G2491.Bind), ProbeSideFx.IMPURE, "RimLean.G2491.Bind"),
            new ManifestRow("G2493", typeof(G2493), nameof(G2493.Bind), ProbeSideFx.IMPURE, "RimLean.G2493.Bind"),
            new ManifestRow("G2531", typeof(G2531), nameof(G2531.Bind), ProbeSideFx.IMPURE, "RimLean.G2531.Bind"),
            new ManifestRow("G2535", typeof(G2535), nameof(G2535.Bind), ProbeSideFx.IMPURE, "RimLean.G2535.Bind"),
            new ManifestRow("G2540", typeof(G2540), nameof(G2540.Bind), ProbeSideFx.IMPURE, "RimLean.G2540.Bind"),
            new ManifestRow("G2541", typeof(G2541), nameof(G2541.Bind), ProbeSideFx.IMPURE, "RimLean.G2541.Bind"),
            new ManifestRow("G2423", typeof(G2423), nameof(G2423.Bind), ProbeSideFx.IMPURE, "RimLean.G2423.Bind"),
            new ManifestRow("G2424", typeof(G2424), nameof(G2424.Bind), ProbeSideFx.IMPURE, "RimLean.G2424.Bind"),
            new ManifestRow("G2427", typeof(G2427), nameof(G2427.Bind), ProbeSideFx.IMPURE, "RimLean.G2427.Bind"),
            new ManifestRow("G2430", typeof(G2430), nameof(G2430.Bind), ProbeSideFx.IMPURE, "RimLean.G2430.Bind"),
            new ManifestRow("G2431", typeof(G2431), nameof(G2431.Bind), ProbeSideFx.IMPURE, "RimLean.G2431.Bind"),
            new ManifestRow("G2434", typeof(G2434), nameof(G2434.Bind), ProbeSideFx.IMPURE, "RimLean.G2434.Bind"),
            new ManifestRow("G2435", typeof(G2435), nameof(G2435.Bind), ProbeSideFx.IMPURE, "RimLean.G2435.Bind"),
            new ManifestRow("G2438", typeof(G2438), nameof(G2438.Bind), ProbeSideFx.IMPURE, "RimLean.G2438.Bind"),
            new ManifestRow("G2440", typeof(G2440), nameof(G2440.Bind), ProbeSideFx.IMPURE, "RimLean.G2440.Bind"),
            new ManifestRow("G2441", typeof(G2441), nameof(G2441.Bind), ProbeSideFx.IMPURE, "RimLean.G2441.Bind"),
            new ManifestRow("G2442", typeof(G2442), nameof(G2442.Bind), ProbeSideFx.IMPURE, "RimLean.G2442.Bind"),
            new ManifestRow("G2444", typeof(G2444), nameof(G2444.Bind), ProbeSideFx.IMPURE, "RimLean.G2444.Bind"),
            new ManifestRow("G2446", typeof(G2446), nameof(G2446.Bind), ProbeSideFx.IMPURE, "RimLean.G2446.Bind"),
            new ManifestRow("G2447", typeof(G2447), nameof(G2447.Bind), ProbeSideFx.IMPURE, "RimLean.G2447.Bind"),
            new ManifestRow("G2448", typeof(G2448), nameof(G2448.Bind), ProbeSideFx.IMPURE, "RimLean.G2448.Bind"),
            new ManifestRow("G2450", typeof(G2450), nameof(G2450.Bind), ProbeSideFx.IMPURE, "RimLean.G2450.Bind"),
            new ManifestRow("G2453", typeof(G2453), nameof(G2453.Bind), ProbeSideFx.IMPURE, "RimLean.G2453.Bind"),
            new ManifestRow("G2454", typeof(G2454), nameof(G2454.Bind), ProbeSideFx.IMPURE, "RimLean.G2454.Bind"),
            new ManifestRow("G2455", typeof(G2455), nameof(G2455.Bind), ProbeSideFx.IMPURE, "RimLean.G2455.Bind"),
            new ManifestRow("G3414", typeof(G3414), nameof(G3414.Bind), ProbeSideFx.IMPURE, "RimLean.G3414.Bind"),
            new ManifestRow("G3415", typeof(G3415), nameof(G3415.Bind), ProbeSideFx.IMPURE, "RimLean.G3415.Bind"),
            new ManifestRow("G3416", typeof(G3416), nameof(G3416.Bind), ProbeSideFx.IMPURE, "RimLean.G3416.Bind"),
        
            new ManifestRow("G3468", typeof(G3468), nameof(G3468.Bind), ProbeSideFx.IMPURE, "RimLean.G3468.Bind"),
            new ManifestRow("G3469", typeof(G3469), nameof(G3469.Bind), ProbeSideFx.IMPURE, "RimLean.G3469.Bind"),
            new ManifestRow("G3480", typeof(G3480), nameof(G3480.Bind), ProbeSideFx.IMPURE, "RimLean.G3480.Bind"),
            new ManifestRow("G3481", typeof(G3481), nameof(G3481.Bind), ProbeSideFx.IMPURE, "RimLean.G3481.Bind"),
            new ManifestRow("G3491", typeof(G3491), nameof(G3491.Bind), ProbeSideFx.IMPURE, "RimLean.G3491.Bind"),
            new ManifestRow("G3492", typeof(G3492), nameof(G3492.Bind), ProbeSideFx.IMPURE, "RimLean.G3492.Bind"),
            new ManifestRow("G3493", typeof(G3493), nameof(G3493.Bind), ProbeSideFx.IMPURE, "RimLean.G3493.Bind"),
            new ManifestRow("G3494", typeof(G3494), nameof(G3494.Bind), ProbeSideFx.IMPURE, "RimLean.G3494.Bind"),
            new ManifestRow("G3503", typeof(G3503), nameof(G3503.Bind), ProbeSideFx.IMPURE, "RimLean.G3503.Bind"),
            new ManifestRow("G3504", typeof(G3504), nameof(G3504.Bind), ProbeSideFx.IMPURE, "RimLean.G3504.Bind"),
            new ManifestRow("G3527", typeof(G3527), nameof(G3527.Bind), ProbeSideFx.IMPURE, "RimLean.G3527.Bind"),
            new ManifestRow("G3528", typeof(G3528), nameof(G3528.Bind), ProbeSideFx.IMPURE, "RimLean.G3528.Bind"),
            new ManifestRow("G3550", typeof(G3550), nameof(G3550.Bind), ProbeSideFx.IMPURE, "RimLean.G3550.Bind"),
            new ManifestRow("G3551", typeof(G3551), nameof(G3551.Bind), ProbeSideFx.IMPURE, "RimLean.G3551.Bind"),
            new ManifestRow("G3552", typeof(G3552), nameof(G3552.Bind), ProbeSideFx.IMPURE, "RimLean.G3552.Bind"),
            new ManifestRow("G3553", typeof(G3553), nameof(G3553.Bind), ProbeSideFx.IMPURE, "RimLean.G3553.Bind"),
        
            new ManifestRow("G3586", typeof(G3586), nameof(G3586.Bind), ProbeSideFx.IMPURE, "RimLean.G3586.Bind"),
            new ManifestRow("G3587", typeof(G3587), nameof(G3587.Bind), ProbeSideFx.IMPURE, "RimLean.G3587.Bind"),
            new ManifestRow("G3588", typeof(G3588), nameof(G3588.Bind), ProbeSideFx.IMPURE, "RimLean.G3588.Bind"),
            
            new ManifestRow("G6899", typeof(G6899), nameof(G6899.Bind), ProbeSideFx.IMPURE, "RimLean.G6899.Bind"),
            new ManifestRow("G6901", typeof(G6901), nameof(G6901.Bind), ProbeSideFx.IMPURE, "RimLean.G6901.Bind"),
            new ManifestRow("G6902", typeof(G6902), nameof(G6902.Bind), ProbeSideFx.IMPURE, "RimLean.G6902.Bind"),
            new ManifestRow("G6903", typeof(G6903), nameof(G6903.Bind), ProbeSideFx.IMPURE, "RimLean.G6903.Bind"),
            new ManifestRow("G6904", typeof(G6904), nameof(G6904.Bind), ProbeSideFx.IMPURE, "RimLean.G6904.Bind"),
            new ManifestRow("G6905", typeof(G6905), nameof(G6905.Bind), ProbeSideFx.IMPURE, "RimLean.G6905.Bind"),
            new ManifestRow("G6909", typeof(G6909), nameof(G6909.Bind), ProbeSideFx.IMPURE, "RimLean.G6909.Bind"),
            new ManifestRow("G6922", typeof(G6922), nameof(G6922.Bind), ProbeSideFx.IMPURE, "RimLean.G6922.Bind"),
            new ManifestRow("G6923", typeof(G6923), nameof(G6923.Bind), ProbeSideFx.IMPURE, "RimLean.G6923.Bind"),
            new ManifestRow("G6925", typeof(G6925), nameof(G6925.Bind), ProbeSideFx.IMPURE, "RimLean.G6925.Bind"),
            new ManifestRow("G6927", typeof(G6927), nameof(G6927.Bind), ProbeSideFx.IMPURE, "RimLean.G6927.Bind"),
            new ManifestRow("G6928", typeof(G6928), nameof(G6928.Bind), ProbeSideFx.IMPURE, "RimLean.G6928.Bind"),
            new ManifestRow("G6929", typeof(G6929), nameof(G6929.Bind), ProbeSideFx.IMPURE, "RimLean.G6929.Bind"),
            new ManifestRow("G6931", typeof(G6931), nameof(G6931.Bind), ProbeSideFx.IMPURE, "RimLean.G6931.Bind"),
            new ManifestRow("G6935", typeof(G6935), nameof(G6935.Bind), ProbeSideFx.IMPURE, "RimLean.G6935.Bind"),
            new ManifestRow("G6937", typeof(G6937), nameof(G6937.Bind), ProbeSideFx.IMPURE, "RimLean.G6937.Bind"),
            new ManifestRow("G6938", typeof(G6938), nameof(G6938.Bind), ProbeSideFx.IMPURE, "RimLean.G6938.Bind"),
            new ManifestRow("G6939", typeof(G6939), nameof(G6939.Bind), ProbeSideFx.IMPURE, "RimLean.G6939.Bind"),
            new ManifestRow("G6943", typeof(G6943), nameof(G6943.Bind), ProbeSideFx.IMPURE, "RimLean.G6943.Bind"),
            new ManifestRow("G6950", typeof(G6950), nameof(G6950.Bind), ProbeSideFx.IMPURE, "RimLean.G6950.Bind"),
            new ManifestRow("G6959", typeof(G6959), nameof(G6959.Bind), ProbeSideFx.IMPURE, "RimLean.G6959.Bind"),
            new ManifestRow("G6963", typeof(G6963), nameof(G6963.Bind), ProbeSideFx.IMPURE, "RimLean.G6963.Bind"),
            new ManifestRow("G6964", typeof(G6964), nameof(G6964.Bind), ProbeSideFx.IMPURE, "RimLean.G6964.Bind"),
            new ManifestRow("G6970", typeof(G6970), nameof(G6970.Bind), ProbeSideFx.IMPURE, "RimLean.G6970.Bind"),
            new ManifestRow("G6986", typeof(G6986), nameof(G6986.Bind), ProbeSideFx.IMPURE, "RimLean.G6986.Bind"),
            new ManifestRow("G6989", typeof(G6989), nameof(G6989.Bind), ProbeSideFx.IMPURE, "RimLean.G6989.Bind"),
            new ManifestRow("G6990", typeof(G6990), nameof(G6990.Bind), ProbeSideFx.IMPURE, "RimLean.G6990.Bind"),
            new ManifestRow("G6991", typeof(G6991), nameof(G6991.Bind), ProbeSideFx.IMPURE, "RimLean.G6991.Bind"),
            new ManifestRow("G6993", typeof(G6993), nameof(G6993.Bind), ProbeSideFx.IMPURE, "RimLean.G6993.Bind"),
            new ManifestRow("G6994", typeof(G6994), nameof(G6994.Bind), ProbeSideFx.IMPURE, "RimLean.G6994.Bind"),
            new ManifestRow("G6995", typeof(G6995), nameof(G6995.Bind), ProbeSideFx.IMPURE, "RimLean.G6995.Bind"),
            new ManifestRow("G6996", typeof(G6996), nameof(G6996.Bind), ProbeSideFx.IMPURE, "RimLean.G6996.Bind"),
            new ManifestRow("G6997", typeof(G6997), nameof(G6997.Bind), ProbeSideFx.IMPURE, "RimLean.G6997.Bind"),
            new ManifestRow("G7000", typeof(G7000), nameof(G7000.Bind), ProbeSideFx.IMPURE, "RimLean.G7000.Bind"),
            new ManifestRow("G7002", typeof(G7002), nameof(G7002.Bind), ProbeSideFx.IMPURE, "RimLean.G7002.Bind"),
            new ManifestRow("G7003", typeof(G7003), nameof(G7003.Bind), ProbeSideFx.IMPURE, "RimLean.G7003.Bind"),
            new ManifestRow("G7004", typeof(G7004), nameof(G7004.Bind), ProbeSideFx.IMPURE, "RimLean.G7004.Bind"),
            new ManifestRow("G7005", typeof(G7005), nameof(G7005.Bind), ProbeSideFx.IMPURE, "RimLean.G7005.Bind"),
            new ManifestRow("G7006", typeof(G7006), nameof(G7006.Bind), ProbeSideFx.IMPURE, "RimLean.G7006.Bind"),
            new ManifestRow("G7007", typeof(G7007), nameof(G7007.Bind), ProbeSideFx.IMPURE, "RimLean.G7007.Bind"),
            new ManifestRow("G7015", typeof(G7015), nameof(G7015.Bind), ProbeSideFx.IMPURE, "RimLean.G7015.Bind"),
            new ManifestRow("G7008", typeof(G7008), nameof(G7008.Bind), ProbeSideFx.IMPURE, "RimLean.G7008.Bind"),
            new ManifestRow("G7009", typeof(G7009), nameof(G7009.Bind), ProbeSideFx.IMPURE, "RimLean.G7009.Bind"),
            new ManifestRow("G7010", typeof(G7010), nameof(G7010.Bind), ProbeSideFx.IMPURE, "RimLean.G7010.Bind"),
            new ManifestRow("G7011", typeof(G7011), nameof(G7011.Bind), ProbeSideFx.IMPURE, "RimLean.G7011.Bind"),
            new ManifestRow("G7012", typeof(G7012), nameof(G7012.Bind), ProbeSideFx.IMPURE, "RimLean.G7012.Bind"),
            new ManifestRow("G7013", typeof(G7013), nameof(G7013.Bind), ProbeSideFx.IMPURE, "RimLean.G7013.Bind"),
            new ManifestRow("G7014", typeof(G7014), nameof(G7014.Bind), ProbeSideFx.IMPURE, "RimLean.G7014.Bind"),
            new ManifestRow("G7016", typeof(G7016), nameof(G7016.Bind), ProbeSideFx.IMPURE, "RimLean.G7016.Bind"),
            new ManifestRow("G7025", typeof(G7025), nameof(G7025.Bind), ProbeSideFx.IMPURE, "RimLean.G7025.Bind"),
            new ManifestRow("G7027", typeof(G7027), nameof(G7027.Bind), ProbeSideFx.IMPURE, "RimLean.G7027.Bind"),
            new ManifestRow("G7020", typeof(G7020), nameof(G7020.Bind), ProbeSideFx.IMPURE, "RimLean.G7020.Bind"),
            new ManifestRow("R233S1", typeof(R233S1), nameof(R233S1.Bind), ProbeSideFx.IMPURE, "RimLean.R233S1.Bind"),
            new ManifestRow("G7028", typeof(G7028), nameof(G7028.Bind), ProbeSideFx.IMPURE, "RimLean.G7028.Bind"),
            new ManifestRow("G7029", typeof(G7029), nameof(G7029.Bind), ProbeSideFx.IMPURE, "RimLean.G7029.Bind"),
            new ManifestRow("G7030", typeof(G7030), nameof(G7030.Bind), ProbeSideFx.IMPURE, "RimLean.G7030.Bind"),
            new ManifestRow("G7031", typeof(G7031), nameof(G7031.Bind), ProbeSideFx.IMPURE, "RimLean.G7031.Bind"),
            new ManifestRow("G7301", typeof(G7301), nameof(G7301.Bind), ProbeSideFx.IMPURE, "RimLean.G7301.Bind"),
            new ManifestRow("G7302", typeof(G7302), nameof(G7302.Bind), ProbeSideFx.IMPURE, "RimLean.G7302.Bind"),
            new ManifestRow("G7303", typeof(G7303), nameof(G7303.Bind), ProbeSideFx.IMPURE, "RimLean.G7303.Bind"),
            new ManifestRow("G7400", typeof(G7400), nameof(G7400.Bind), ProbeSideFx.IMPURE, "RimLean.G7400.Bind"),
            new ManifestRow("G7500", typeof(G7500), nameof(G7500.Bind), ProbeSideFx.IMPURE, "RimLean.G7500.Bind"),
            new ManifestRow("G8000", typeof(G8000), nameof(G8000.Bind), ProbeSideFx.IMPURE, "RimLean.G8000.Bind"),
            new ManifestRow("G8001", typeof(G8001), nameof(G8001.Bind), ProbeSideFx.IMPURE, "RimLean.G8001.Bind"),
            new ManifestRow("G8002", typeof(G8002), nameof(G8002.Bind), ProbeSideFx.IMPURE, "RimLean.G8002.Bind"),
            new ManifestRow("G8005", typeof(G8005), nameof(G8005.Bind), ProbeSideFx.IMPURE, "RimLean.G8005.Bind"),
            new ManifestRow("G8006", typeof(G8006), nameof(G8006.Bind), ProbeSideFx.IMPURE, "RimLean.G8006.Bind"),
            new ManifestRow("G8007", typeof(G8007), nameof(G8007.Bind), ProbeSideFx.IMPURE, "RimLean.G8007.Bind"),
            new ManifestRow("G8008", typeof(G8008), nameof(G8008.Bind), ProbeSideFx.IMPURE, "RimLean.G8008.Bind"),
            new ManifestRow("G8009", typeof(G8009), nameof(G8009.Bind), ProbeSideFx.IMPURE, "RimLean.G8009.Bind"),
            new ManifestRow("G8010", typeof(G8010), nameof(G8010.Bind), ProbeSideFx.IMPURE, "RimLean.G8010.Bind"),
            new ManifestRow("G8011", typeof(G8011), nameof(G8011.Bind), ProbeSideFx.IMPURE, "RimLean.G8011.Bind"),
            new ManifestRow("G8017", typeof(G8017), nameof(G8017.Bind), ProbeSideFx.IMPURE, "RimLean.G8017.Bind"),
            new ManifestRow("G8019", typeof(G8019), nameof(G8019.Bind), ProbeSideFx.IMPURE, "RimLean.G8019.Bind"),
            new ManifestRow("G8020", typeof(G8020), nameof(G8020.Bind), ProbeSideFx.IMPURE, "RimLean.G8020.Bind"),
            new ManifestRow("G8025", typeof(G8025), nameof(G8025.Bind), ProbeSideFx.IMPURE, "RimLean.G8025.Bind"),
            new ManifestRow("G8031", typeof(G8031), nameof(G8031.Bind), ProbeSideFx.IMPURE, "RimLean.G8031.Bind"),
            new ManifestRow("G8033", typeof(G8033), nameof(G8033.Bind), ProbeSideFx.IMPURE, "RimLean.G8033.Bind"),
            new ManifestRow("G8040", typeof(G8040), nameof(G8040.Bind), ProbeSideFx.IMPURE, "RimLean.G8040.Bind"),
            new ManifestRow("G8042", typeof(G8042), nameof(G8042.Bind), ProbeSideFx.IMPURE, "RimLean.G8042.Bind"),
            new ManifestRow("G8043", typeof(G8043), nameof(G8043.Bind), ProbeSideFx.IMPURE, "RimLean.G8043.Bind"),
            new ManifestRow("G8044", typeof(G8044), nameof(G8044.Bind), ProbeSideFx.IMPURE, "RimLean.G8044.Bind"),
            new ManifestRow("G8046", typeof(G8046), nameof(G8046.Bind), ProbeSideFx.IMPURE, "RimLean.G8046.Bind"),
            new ManifestRow("G8050", typeof(G8050), nameof(G8050.Bind), ProbeSideFx.IMPURE, "RimLean.G8050.Bind"),
            new ManifestRow("G8055", typeof(G8055), nameof(G8055.Bind), ProbeSideFx.IMPURE, "RimLean.G8055.Bind"),
            new ManifestRow("G8059", typeof(G8059), nameof(G8059.Bind), ProbeSideFx.IMPURE, "RimLean.G8059.Bind"),
            new ManifestRow("G8060", typeof(G8060), nameof(G8060.Bind), ProbeSideFx.IMPURE, "RimLean.G8060.Bind"),
            new ManifestRow("G8061", typeof(G8061), nameof(G8061.Bind), ProbeSideFx.IMPURE, "RimLean.G8061.Bind"),
            new ManifestRow("G8062", typeof(G8062), nameof(G8062.Bind), ProbeSideFx.IMPURE, "RimLean.G8062.Bind"),
            new ManifestRow("G8064", typeof(G8064), nameof(G8064.Bind), ProbeSideFx.IMPURE, "RimLean.G8064.Bind"),
            new ManifestRow("G8065", typeof(G8065), nameof(G8065.Bind), ProbeSideFx.IMPURE, "RimLean.G8065.Bind"),
            new ManifestRow("G8066", typeof(G8066), nameof(G8066.Bind), ProbeSideFx.IMPURE, "RimLean.G8066.Bind"),
            new ManifestRow("G8067", typeof(G8067), nameof(G8067.Bind), ProbeSideFx.IMPURE, "RimLean.G8067.Bind"),
            new ManifestRow("G8068", typeof(G8068), nameof(G8068.Bind), ProbeSideFx.IMPURE, "RimLean.G8068.Bind"),
                        new ManifestRow("G8069", typeof(G8069), nameof(G8069.Bind), ProbeSideFx.IMPURE, "RimLean.G8069.Bind"),
            new ManifestRow("G8070", typeof(G8070), nameof(G8070.Bind), ProbeSideFx.IMPURE, "RimLean.G8070.Bind"),
            new ManifestRow("G8071", typeof(G8071), nameof(G8071.Bind), ProbeSideFx.IMPURE, "RimLean.G8071.Bind"),
                        new ManifestRow("G8072", typeof(G8072), nameof(G8072.Bind), ProbeSideFx.IMPURE, "RimLean.G8072.Bind"),
                                    new ManifestRow("G8073", typeof(G8073), nameof(G8073.Bind), ProbeSideFx.IMPURE, "RimLean.G8073.Bind"),
            new ManifestRow("G8079", typeof(G8079), nameof(G8079.Bind), ProbeSideFx.IMPURE, "RimLean.G8079.Bind"),
                        new ManifestRow("G8080", typeof(G8080), nameof(G8080.Bind), ProbeSideFx.IMPURE, "RimLean.G8080.Bind"),
            new ManifestRow("G8081", typeof(G8081), nameof(G8081.Bind), ProbeSideFx.IMPURE, "RimLean.G8081.Bind"),
                        new ManifestRow("G8083", typeof(G8083), nameof(G8083.Bind), ProbeSideFx.IMPURE, "RimLean.G8083.Bind"),
            new ManifestRow("G8085", typeof(G8085), nameof(G8085.Bind), ProbeSideFx.IMPURE, "RimLean.G8085.Bind"),
                                                new ManifestRow("G8086", typeof(G8086), nameof(G8086.Bind), ProbeSideFx.IMPURE, "RimLean.G8086.Bind"),
                        new ManifestRow("G8092", typeof(G8092), nameof(G8092.Bind), ProbeSideFx.IMPURE, "RimLean.G8092.Bind"),
                        new ManifestRow("G8096", typeof(G8096), nameof(G8096.Bind), ProbeSideFx.IMPURE, "RimLean.G8096.Bind"),
            new ManifestRow("G8103", typeof(G8103), nameof(G8103.Bind), ProbeSideFx.IMPURE, "RimLean.G8103.Bind"),
                                                new ManifestRow("G8104", typeof(G8104), nameof(G8104.Bind), ProbeSideFx.IMPURE, "RimLean.G8104.Bind"),
                        new ManifestRow("G8109", typeof(G8109), nameof(G8109.Bind), ProbeSideFx.IMPURE, "RimLean.G8109.Bind"),
                                                            new ManifestRow("G8115", typeof(G8115), nameof(G8115.Bind), ProbeSideFx.IMPURE, "RimLean.G8115.Bind"),
            new ManifestRow("G8123", typeof(G8123), nameof(G8123.Bind), ProbeSideFx.IMPURE, "RimLean.G8123.Bind"),
            new ManifestRow("G8122", typeof(G8122), nameof(G8122.Bind), ProbeSideFx.IMPURE, "RimLean.G8122.Bind"),
            new ManifestRow("G8120", typeof(G8120), nameof(G8120.Bind), ProbeSideFx.IMPURE, "RimLean.G8120.Bind"),
            new ManifestRow("G8118", typeof(G8118), nameof(G8118.Bind), ProbeSideFx.IMPURE, "RimLean.G8118.Bind"),
            new ManifestRow("G8208", typeof(G8208), nameof(G8208.Bind), ProbeSideFx.IMPURE, "RimLean.G8208.Bind"),
            new ManifestRow("G8211", typeof(G8211), nameof(G8211.Bind), ProbeSideFx.IMPURE, "RimLean.G8211.Bind"),
            new ManifestRow("G8650", typeof(G8650), nameof(G8650.Bind), ProbeSideFx.IMPURE, "RimLean.G8650.Bind"),
            new ManifestRow("G86C0", typeof(G86C0), nameof(G86C0.Bind), ProbeSideFx.IMPURE, "RimLean.G86C0.Bind"),
            new ManifestRow("G8300", typeof(G8300), nameof(G8300.Bind), ProbeSideFx.IMPURE, "RimLean.G8300.Bind"),
            new ManifestRow("G8651", typeof(G8651), nameof(G8651.Bind), ProbeSideFx.IMPURE, "RimLean.G8651.Bind"),
            new ManifestRow("G8660", typeof(G8660), nameof(G8660.Bind), ProbeSideFx.IMPURE, "RimLean.G8660.Bind"),
            new ManifestRow("G8700", typeof(G8700), nameof(G8700.Bind), ProbeSideFx.IMPURE, "RimLean.G8700.Bind"),
            new ManifestRow("G8740", typeof(G8740), nameof(G8740.Bind), ProbeSideFx.IMPURE, "RimLean.G8740.Bind"),
            new ManifestRow("G8741", typeof(G8741), nameof(G8741.Bind), ProbeSideFx.IMPURE, "RimLean.G8741.Bind"),
            new ManifestRow("G8742", typeof(G8742), nameof(G8742.Bind), ProbeSideFx.IMPURE, "RimLean.G8742.Bind"),
            new ManifestRow("G8800", typeof(G8800), nameof(G8800.Bind), ProbeSideFx.IMPURE, "RimLean.G8800.Bind"),
            new ManifestRow("G8920", typeof(G8920), nameof(G8920.Bind), ProbeSideFx.IMPURE, "RimLean.G8920.Bind"),
            new ManifestRow("G8921", typeof(G8921), nameof(G8921.Bind), ProbeSideFx.IMPURE, "RimLean.G8921.Bind"),
            new ManifestRow("G8980", typeof(G8980), nameof(G8980.Bind), ProbeSideFx.IMPURE, "RimLean.G8980.Bind"),
            new ManifestRow("G9040", typeof(G9040), nameof(G9040.Bind), ProbeSideFx.IMPURE, "RimLean.G9040.Bind"),
            new ManifestRow("G9100", typeof(G9100), nameof(G9100.Bind), ProbeSideFx.IMPURE, "RimLean.G9100.Bind"),
            new ManifestRow("G9160", typeof(G9160), nameof(G9160.Bind), ProbeSideFx.IMPURE, "RimLean.G9160.Bind"),
            new ManifestRow("G9220", typeof(G9220), nameof(G9220.Bind), ProbeSideFx.IMPURE, "RimLean.G9220.Bind"),
            new ManifestRow("G9280", typeof(G9280), nameof(G9280.Bind), ProbeSideFx.IMPURE, "RimLean.G9280.Bind"),
            new ManifestRow("G9281", typeof(G9281), nameof(G9281.Bind), ProbeSideFx.IMPURE, "RimLean.G9281.Bind"),
            new ManifestRow("G9282", typeof(G9282), nameof(G9282.Bind), ProbeSideFx.IMPURE, "RimLean.G9282.Bind"),
            new ManifestRow("G9580", typeof(G9580), nameof(G9580.Bind), ProbeSideFx.IMPURE, "RimLean.G9580.Bind"),
            new ManifestRow("G9640", typeof(G9640), nameof(G9640.Bind), ProbeSideFx.IMPURE, "RimLean.G9640.Bind"),
            new ManifestRow("G9642", typeof(G9642), nameof(G9642.Bind), ProbeSideFx.IMPURE, "RimLean.G9642.Bind"),
            new ManifestRow("G9644", typeof(G9644), nameof(G9644.Bind), ProbeSideFx.IMPURE, "RimLean.G9644.Bind"),
            new ManifestRow("G9820", typeof(G9820), nameof(G9820.Bind), ProbeSideFx.IMPURE, "RimLean.G9820.Bind"),
            new ManifestRow("G9641", typeof(G9641), nameof(G9641.Bind), ProbeSideFx.IMPURE, "RimLean.G9641.Bind"),
            new ManifestRow("G9643", typeof(G9643), nameof(G9643.Bind), ProbeSideFx.IMPURE, "RimLean.G9643.Bind"),
            new ManifestRow("G9880", typeof(G9880), nameof(G9880.Bind), ProbeSideFx.IMPURE, "RimLean.G9880.Bind"),
            new ManifestRow("G8024", typeof(G8024), nameof(G8024.Bind), ProbeSideFx.IMPURE, "RimLean.G8024.Bind"),
            new ManifestRow("G8004", typeof(G8004), nameof(G8004.Bind), ProbeSideFx.IMPURE, "RimLean.G8004.Bind"),
            new ManifestRow("G8039", typeof(G8039), nameof(G8039.Bind), ProbeSideFx.IMPURE, "RimLean.G8039.Bind"),
            new ManifestRow("G9902", typeof(G9902), nameof(G9902.Bind), ProbeSideFx.IMPURE, "RimLean.G9902.Bind"),
            new ManifestRow("G9903", typeof(G9903), nameof(G9903.Bind), ProbeSideFx.IMPURE, "RimLean.G9903.Bind"),
            new ManifestRow("NS00868", typeof(NS00868), nameof(NS00868.Bind), ProbeSideFx.IMPURE, "RimLean.NS00868.Bind"),
            new ManifestRow("G_NS012", typeof(G_NS012), nameof(G_NS012.Bind), ProbeSideFx.IMPURE, "RimLean.G_NS012.Bind"),
            new ManifestRow("G_NS018_12", typeof(G_NS018_12), nameof(G_NS018_12.Bind), ProbeSideFx.IMPURE, "RimLean.G_NS018_12.Bind"),
            new ManifestRow("G_NS030", typeof(G_NS030), nameof(G_NS030.Bind), ProbeSideFx.IMPURE, "RimLean.G_NS030.Bind"),
            new ManifestRow("GNS023", typeof(GNS023), nameof(GNS023.Bind), ProbeSideFx.IMPURE, "RimLean.GNS023.Bind"),
            new ManifestRow("G_NP039A", typeof(G_NP039A), nameof(G_NP039A.Bind), ProbeSideFx.IMPURE, "RimLean.G_NP039A.Bind"),
            new ManifestRow("G-NS014", typeof(GNS014), nameof(GNS014.Bind), ProbeSideFx.IMPURE, "RimLean.GNS014.Bind"),
            new ManifestRow("G_NP039B", typeof(G_NP039B), nameof(G_NP039B.Bind), ProbeSideFx.IMPURE, "RimLean.G_NP039B.Bind"),
            new ManifestRow("G-NS025", typeof(GNS025), nameof(GNS025.Bind), ProbeSideFx.IMPURE, "RimLean.GNS025.Bind"),
            new ManifestRow("GNS027", typeof(GNS027), nameof(GNS027.Bind), ProbeSideFx.IMPURE, "RimLean.GNS027.Bind"),
            new ManifestRow("GNS022D17", typeof(GNS022D17), nameof(GNS022D17.Bind), ProbeSideFx.IMPURE, "RimLean.GNS022D17.Bind"),
            new ManifestRow("G4104", typeof(G4104), nameof(G4104.Bind), ProbeSideFx.IMPURE, "RimLean.G4104.Bind"),
            new ManifestRow("G8410", typeof(G8410), nameof(G8410.Bind), ProbeSideFx.IMPURE, "RimLean.G8410.Bind"),
            new ManifestRow("G9901", typeof(G9901), nameof(G9901.Bind), ProbeSideFx.IMPURE, "RimLean.G9901.Bind"),
            new ManifestRow("G6979", typeof(G6979), nameof(G6979.Bind), ProbeSideFx.IMPURE, "RimLean.G6979.Bind"),
            new ManifestRow("G8013", typeof(G8013), nameof(G8013.Bind), ProbeSideFx.IMPURE, "RimLean.G8013.Bind"),
            new ManifestRow("G8032", typeof(G8032), nameof(G8032.Bind), ProbeSideFx.IMPURE, "RimLean.G8032.Bind"),
            new ManifestRow("G8037", typeof(G8037), nameof(G8037.Bind), ProbeSideFx.IMPURE, "RimLean.G8037.Bind"),
            new ManifestRow("G8038", typeof(G8038), nameof(G8038.Bind), ProbeSideFx.IMPURE, "RimLean.G8038.Bind"),
            new ManifestRow("G8054", typeof(G8054), nameof(G8054.Bind), ProbeSideFx.IMPURE, "RimLean.G8054.Bind"),
            new ManifestRow("G8077", typeof(G8077), nameof(G8077.Bind), ProbeSideFx.IMPURE, "RimLean.G8077.Bind"),
            new ManifestRow("G8090", typeof(G8090), nameof(G8090.Bind), ProbeSideFx.IMPURE, "RimLean.G8090.Bind"),
            new ManifestRow("G8520", typeof(G8520), nameof(G8520.Bind), ProbeSideFx.IMPURE, "RimLean.G8520.Bind"),
            new ManifestRow("G9029", typeof(G9029), nameof(G9029.Bind), ProbeSideFx.IMPURE, "RimLean.G9029.Bind"),
            new ManifestRow("G9033", typeof(G9033), nameof(G9033.Bind), ProbeSideFx.IMPURE, "RimLean.G9033.Bind"),
            new ManifestRow("G9034", typeof(G9034), nameof(G9034.Bind), ProbeSideFx.IMPURE, "RimLean.G9034.Bind"),
            new ManifestRow("G9042", typeof(G9042), nameof(G9042.Bind), ProbeSideFx.IMPURE, "RimLean.G9042.Bind"),
            new ManifestRow("G9060", typeof(G9060), nameof(G9060.Bind), ProbeSideFx.IMPURE, "RimLean.G9060.Bind"),
            new ManifestRow("G9064", typeof(G9064), nameof(G9064.Bind), ProbeSideFx.IMPURE, "RimLean.G9064.Bind"),
            new ManifestRow("G9091", typeof(G9091), nameof(G9091.Bind), ProbeSideFx.IMPURE, "RimLean.G9091.Bind"),
            new ManifestRow("G9131", typeof(G9131), nameof(G9131.Bind), ProbeSideFx.IMPURE, "RimLean.G9131.Bind"),
            new ManifestRow("G9132", typeof(G9132), nameof(G9132.Bind), ProbeSideFx.IMPURE, "RimLean.G9132.Bind"),
            new ManifestRow("G9240", typeof(G9240), nameof(G9240.Bind), ProbeSideFx.IMPURE, "RimLean.G9240.Bind"),
            new ManifestRow("G9283", typeof(G9283), nameof(G9283.Bind), ProbeSideFx.IMPURE, "RimLean.G9283.Bind"),
            new ManifestRow("G9285", typeof(G9285), nameof(G9285.Bind), ProbeSideFx.IMPURE, "RimLean.G9285.Bind"),
            new ManifestRow("G9291", typeof(G9291), nameof(G9291.Bind), ProbeSideFx.IMPURE, "RimLean.G9291.Bind"),
            new ManifestRow("G6992", typeof(G6992), nameof(G6992.Bind), ProbeSideFx.IMPURE, "RimLean.G6992.Bind"),
            new ManifestRow("G8027", typeof(G8027), nameof(G8027.Bind), ProbeSideFx.IMPURE, "RimLean.G8027.Bind"),
            new ManifestRow("G8041", typeof(G8041), nameof(G8041.Bind), ProbeSideFx.IMPURE, "RimLean.G8041.Bind"),
            new ManifestRow("G8049", typeof(G8049), nameof(G8049.Bind), ProbeSideFx.IMPURE, "RimLean.G8049.Bind"),
            new ManifestRow("G8117", typeof(G8117), nameof(G8117.Bind), ProbeSideFx.IMPURE, "RimLean.G8117.Bind"),
            new ManifestRow("G8164", typeof(G8164), nameof(G8164.Bind), ProbeSideFx.IMPURE, "RimLean.G8164.Bind"),
            new ManifestRow("G8165", typeof(G8165), nameof(G8165.Bind), ProbeSideFx.IMPURE, "RimLean.G8165.Bind"),
            new ManifestRow("G8167", typeof(G8167), nameof(G8167.Bind), ProbeSideFx.IMPURE, "RimLean.G8167.Bind"),
            new ManifestRow("G8168", typeof(G8168), nameof(G8168.Bind), ProbeSideFx.IMPURE, "RimLean.G8168.Bind"),
            new ManifestRow("G8510", typeof(G8510), nameof(G8510.Bind), ProbeSideFx.IMPURE, "RimLean.G8510.Bind"),
            new ManifestRow("G8570", typeof(G8570), nameof(G8570.Bind), ProbeSideFx.IMPURE, "RimLean.G8570.Bind"),
            new ManifestRow("G9028", typeof(G9028), nameof(G9028.Bind), ProbeSideFx.IMPURE, "RimLean.G9028.Bind"),
            new ManifestRow("G9030", typeof(G9030), nameof(G9030.Bind), ProbeSideFx.IMPURE, "RimLean.G9030.Bind"),
            new ManifestRow("G9031", typeof(G9031), nameof(G9031.Bind), ProbeSideFx.IMPURE, "RimLean.G9031.Bind"),
            new ManifestRow("G9032", typeof(G9032), nameof(G9032.Bind), ProbeSideFx.IMPURE, "RimLean.G9032.Bind"),
            new ManifestRow("G9036", typeof(G9036), nameof(G9036.Bind), ProbeSideFx.IMPURE, "RimLean.G9036.Bind"),
            new ManifestRow("G9043", typeof(G9043), nameof(G9043.Bind), ProbeSideFx.IMPURE, "RimLean.G9043.Bind"),
            new ManifestRow("G9055", typeof(G9055), nameof(G9055.Bind), ProbeSideFx.IMPURE, "RimLean.G9055.Bind"),
            new ManifestRow("G9069", typeof(G9069), nameof(G9069.Bind), ProbeSideFx.IMPURE, "RimLean.G9069.Bind"),
            new ManifestRow("G9096", typeof(G9096), nameof(G9096.Bind), ProbeSideFx.IMPURE, "RimLean.G9096.Bind"),
            new ManifestRow("G9105", typeof(G9105), nameof(G9105.Bind), ProbeSideFx.IMPURE, "RimLean.G9105.Bind"),
            new ManifestRow("G9106", typeof(G9106), nameof(G9106.Bind), ProbeSideFx.IMPURE, "RimLean.G9106.Bind"),
            new ManifestRow("G9112", typeof(G9112), nameof(G9112.Bind), ProbeSideFx.IMPURE, "RimLean.G9112.Bind"),
            new ManifestRow("G9118", typeof(G9118), nameof(G9118.Bind), ProbeSideFx.IMPURE, "RimLean.G9118.Bind"),
            new ManifestRow("G9121", typeof(G9121), nameof(G9121.Bind), ProbeSideFx.IMPURE, "RimLean.G9121.Bind"),
            new ManifestRow("G9126", typeof(G9126), nameof(G9126.Bind), ProbeSideFx.IMPURE, "RimLean.G9126.Bind"),
            new ManifestRow("G9127", typeof(G9127), nameof(G9127.Bind), ProbeSideFx.IMPURE, "RimLean.G9127.Bind"),
            new ManifestRow("G9135", typeof(G9135), nameof(G9135.Bind), ProbeSideFx.IMPURE, "RimLean.G9135.Bind"),
            new ManifestRow("G9136", typeof(G9136), nameof(G9136.Bind), ProbeSideFx.IMPURE, "RimLean.G9136.Bind"),
            new ManifestRow("G9137", typeof(G9137), nameof(G9137.Bind), ProbeSideFx.IMPURE, "RimLean.G9137.Bind"),
            new ManifestRow("G9151", typeof(G9151), nameof(G9151.Bind), ProbeSideFx.IMPURE, "RimLean.G9151.Bind"),
            new ManifestRow("G9152", typeof(G9152), nameof(G9152.Bind), ProbeSideFx.IMPURE, "RimLean.G9152.Bind"),
            new ManifestRow("G9156", typeof(G9156), nameof(G9156.Bind), ProbeSideFx.IMPURE, "RimLean.G9156.Bind"),
            new ManifestRow("G9158", typeof(G9158), nameof(G9158.Bind), ProbeSideFx.IMPURE, "RimLean.G9158.Bind"),
            new ManifestRow("G9159", typeof(G9159), nameof(G9159.Bind), ProbeSideFx.IMPURE, "RimLean.G9159.Bind"),
            new ManifestRow("G9168", typeof(G9168), nameof(G9168.Bind), ProbeSideFx.IMPURE, "RimLean.G9168.Bind"),
            new ManifestRow("G9188", typeof(G9188), nameof(G9188.Bind), ProbeSideFx.IMPURE, "RimLean.G9188.Bind"),
            new ManifestRow("G9189", typeof(G9189), nameof(G9189.Bind), ProbeSideFx.IMPURE, "RimLean.G9189.Bind"),
            new ManifestRow("G9194", typeof(G9194), nameof(G9194.Bind), ProbeSideFx.IMPURE, "RimLean.G9194.Bind"),
            new ManifestRow("G9195", typeof(G9195), nameof(G9195.Bind), ProbeSideFx.IMPURE, "RimLean.G9195.Bind"),
            new ManifestRow("G9200", typeof(G9200), nameof(G9200.Bind), ProbeSideFx.IMPURE, "RimLean.G9200.Bind"),
            new ManifestRow("G9203", typeof(G9203), nameof(G9203.Bind), ProbeSideFx.IMPURE, "RimLean.G9203.Bind"),
            new ManifestRow("G9206", typeof(G9206), nameof(G9206.Bind), ProbeSideFx.IMPURE, "RimLean.G9206.Bind"),
            new ManifestRow("G9218", typeof(G9218), nameof(G9218.Bind), ProbeSideFx.IMPURE, "RimLean.G9218.Bind"),
            new ManifestRow("G9221", typeof(G9221), nameof(G9221.Bind), ProbeSideFx.IMPURE, "RimLean.G9221.Bind"),
            new ManifestRow("G9230", typeof(G9230), nameof(G9230.Bind), ProbeSideFx.IMPURE, "RimLean.G9230.Bind"),
            new ManifestRow("G9231", typeof(G9231), nameof(G9231.Bind), ProbeSideFx.IMPURE, "RimLean.G9231.Bind"),
            new ManifestRow("G9233", typeof(G9233), nameof(G9233.Bind), ProbeSideFx.IMPURE, "RimLean.G9233.Bind"),
            new ManifestRow("G9242", typeof(G9242), nameof(G9242.Bind), ProbeSideFx.IMPURE, "RimLean.G9242.Bind"),
            new ManifestRow("G9250", typeof(G9250), nameof(G9250.Bind), ProbeSideFx.IMPURE, "RimLean.G9250.Bind"),
            new ManifestRow("G9252", typeof(G9252), nameof(G9252.Bind), ProbeSideFx.IMPURE, "RimLean.G9252.Bind"),
            new ManifestRow("G9253", typeof(G9253), nameof(G9253.Bind), ProbeSideFx.IMPURE, "RimLean.G9253.Bind"),
            new ManifestRow("G9256", typeof(G9256), nameof(G9256.Bind), ProbeSideFx.IMPURE, "RimLean.G9256.Bind"),
            new ManifestRow("G9259", typeof(G9259), nameof(G9259.Bind), ProbeSideFx.IMPURE, "RimLean.G9259.Bind"),
            new ManifestRow("G9263", typeof(G9263), nameof(G9263.Bind), ProbeSideFx.IMPURE, "RimLean.G9263.Bind"),
            new ManifestRow("G9269", typeof(G9269), nameof(G9269.Bind), ProbeSideFx.IMPURE, "RimLean.G9269.Bind"),
            new ManifestRow("G9271", typeof(G9271), nameof(G9271.Bind), ProbeSideFx.IMPURE, "RimLean.G9271.Bind"),
            new ManifestRow("G9286", typeof(G9286), nameof(G9286.Bind), ProbeSideFx.IMPURE, "RimLean.G9286.Bind"),
            new ManifestRow("G9288", typeof(G9288), nameof(G9288.Bind), ProbeSideFx.IMPURE, "RimLean.G9288.Bind"),
            new ManifestRow("G9289", typeof(G9289), nameof(G9289.Bind), ProbeSideFx.IMPURE, "RimLean.G9289.Bind"),
            new ManifestRow("G9293", typeof(G9293), nameof(G9293.Bind), ProbeSideFx.IMPURE, "RimLean.G9293.Bind"),
            new ManifestRow("G9294", typeof(G9294), nameof(G9294.Bind), ProbeSideFx.IMPURE, "RimLean.G9294.Bind"),
            new ManifestRow("G9295", typeof(G9295), nameof(G9295.Bind), ProbeSideFx.IMPURE, "RimLean.G9295.Bind"),
            new ManifestRow("G9296", typeof(G9296), nameof(G9296.Bind), ProbeSideFx.IMPURE, "RimLean.G9296.Bind"),
            new ManifestRow("G9299", typeof(G9299), nameof(G9299.Bind), ProbeSideFx.IMPURE, "RimLean.G9299.Bind"),
            new ManifestRow("G9300", typeof(G9300), nameof(G9300.Bind), ProbeSideFx.IMPURE, "RimLean.G9300.Bind"),
            new ManifestRow("G9301", typeof(G9301), nameof(G9301.Bind), ProbeSideFx.IMPURE, "RimLean.G9301.Bind"),
            new ManifestRow("G9309", typeof(G9309), nameof(G9309.Bind), ProbeSideFx.IMPURE, "RimLean.G9309.Bind"),
            new ManifestRow("G9310", typeof(G9310), nameof(G9310.Bind), ProbeSideFx.IMPURE, "RimLean.G9310.Bind"),
            new ManifestRow("G9317", typeof(G9317), nameof(G9317.Bind), ProbeSideFx.IMPURE, "RimLean.G9317.Bind"),
            new ManifestRow("G9319", typeof(G9319), nameof(G9319.Bind), ProbeSideFx.IMPURE, "RimLean.G9319.Bind"),
            new ManifestRow("G9320", typeof(G9320), nameof(G9320.Bind), ProbeSideFx.IMPURE, "RimLean.G9320.Bind"),
            new ManifestRow("G9321", typeof(G9321), nameof(G9321.Bind), ProbeSideFx.IMPURE, "RimLean.G9321.Bind"),
            new ManifestRow("G9322", typeof(G9322), nameof(G9322.Bind), ProbeSideFx.IMPURE, "RimLean.G9322.Bind"),
            new ManifestRow("G9323", typeof(G9323), nameof(G9323.Bind), ProbeSideFx.IMPURE, "RimLean.G9323.Bind"),
            new ManifestRow("G9324", typeof(G9324), nameof(G9324.Bind), ProbeSideFx.IMPURE, "RimLean.G9324.Bind"),
            new ManifestRow("G9327", typeof(G9327), nameof(G9327.Bind), ProbeSideFx.IMPURE, "RimLean.G9327.Bind"),
            new ManifestRow("G9328", typeof(G9328), nameof(G9328.Bind), ProbeSideFx.IMPURE, "RimLean.G9328.Bind"),
            new ManifestRow("G9331", typeof(G9331), nameof(G9331.Bind), ProbeSideFx.IMPURE, "RimLean.G9331.Bind"),
            new ManifestRow("G6967", typeof(G6967), nameof(G6967.Bind), ProbeSideFx.IMPURE, "RimLean.G6967.Bind"),
            new ManifestRow("G6987", typeof(G6987), nameof(G6987.Bind), ProbeSideFx.IMPURE, "RimLean.G6987.Bind"),
            new ManifestRow("G7601", typeof(G7601), nameof(G7601.Bind), ProbeSideFx.IMPURE, "RimLean.G7601.Bind"),
            new ManifestRow("G8026", typeof(G8026), nameof(G8026.Bind), ProbeSideFx.IMPURE, "RimLean.G8026.Bind"),
            new ManifestRow("G8035", typeof(G8035), nameof(G8035.Bind), ProbeSideFx.IMPURE, "RimLean.G8035.Bind"),
            new ManifestRow("G8047", typeof(G8047), nameof(G8047.Bind), ProbeSideFx.IMPURE, "RimLean.G8047.Bind"),
            new ManifestRow("G8076", typeof(G8076), nameof(G8076.Bind), ProbeSideFx.IMPURE, "RimLean.G8076.Bind"),
            new ManifestRow("G8078", typeof(G8078), nameof(G8078.Bind), ProbeSideFx.IMPURE, "RimLean.G8078.Bind"),
            new ManifestRow("G8087", typeof(G8087), nameof(G8087.Bind), ProbeSideFx.IMPURE, "RimLean.G8087.Bind"),
            new ManifestRow("G8088", typeof(G8088), nameof(G8088.Bind), ProbeSideFx.IMPURE, "RimLean.G8088.Bind"),
            new ManifestRow("G8121", typeof(G8121), nameof(G8121.Bind), ProbeSideFx.IMPURE, "RimLean.G8121.Bind"),
            new ManifestRow("G9009", typeof(G9009), nameof(G9009.Bind), ProbeSideFx.IMPURE, "RimLean.G9009.Bind"),
            new ManifestRow("G9035", typeof(G9035), nameof(G9035.Bind), ProbeSideFx.IMPURE, "RimLean.G9035.Bind"),
            new ManifestRow("G9044", typeof(G9044), nameof(G9044.Bind), ProbeSideFx.IMPURE, "RimLean.G9044.Bind"),
            new ManifestRow("G9054", typeof(G9054), nameof(G9054.Bind), ProbeSideFx.IMPURE, "RimLean.G9054.Bind"),
            new ManifestRow("G9056", typeof(G9056), nameof(G9056.Bind), ProbeSideFx.IMPURE, "RimLean.G9056.Bind"),
            new ManifestRow("G9057", typeof(G9057), nameof(G9057.Bind), ProbeSideFx.IMPURE, "RimLean.G9057.Bind"),
            new ManifestRow("G9058", typeof(G9058), nameof(G9058.Bind), ProbeSideFx.IMPURE, "RimLean.G9058.Bind"),
            new ManifestRow("G9059", typeof(G9059), nameof(G9059.Bind), ProbeSideFx.IMPURE, "RimLean.G9059.Bind"),
            new ManifestRow("G9065", typeof(G9065), nameof(G9065.Bind), ProbeSideFx.IMPURE, "RimLean.G9065.Bind"),
            new ManifestRow("G9104", typeof(G9104), nameof(G9104.Bind), ProbeSideFx.IMPURE, "RimLean.G9104.Bind"),
            new ManifestRow("G9109", typeof(G9109), nameof(G9109.Bind), ProbeSideFx.IMPURE, "RimLean.G9109.Bind"),
            new ManifestRow("G9120", typeof(G9120), nameof(G9120.Bind), ProbeSideFx.IMPURE, "RimLean.G9120.Bind"),
            new ManifestRow("G9123", typeof(G9123), nameof(G9123.Bind), ProbeSideFx.IMPURE, "RimLean.G9123.Bind"),
            new ManifestRow("G9124", typeof(G9124), nameof(G9124.Bind), ProbeSideFx.IMPURE, "RimLean.G9124.Bind"),
            new ManifestRow("G9134", typeof(G9134), nameof(G9134.Bind), ProbeSideFx.IMPURE, "RimLean.G9134.Bind"),
            new ManifestRow("G9146", typeof(G9146), nameof(G9146.Bind), ProbeSideFx.IMPURE, "RimLean.G9146.Bind"),
            new ManifestRow("G9154", typeof(G9154), nameof(G9154.Bind), ProbeSideFx.IMPURE, "RimLean.G9154.Bind"),
            new ManifestRow("G9155", typeof(G9155), nameof(G9155.Bind), ProbeSideFx.IMPURE, "RimLean.G9155.Bind"),
            new ManifestRow("G9157", typeof(G9157), nameof(G9157.Bind), ProbeSideFx.IMPURE, "RimLean.G9157.Bind"),
            new ManifestRow("G9161", typeof(G9161), nameof(G9161.Bind), ProbeSideFx.IMPURE, "RimLean.G9161.Bind"),
            new ManifestRow("G9162", typeof(G9162), nameof(G9162.Bind), ProbeSideFx.IMPURE, "RimLean.G9162.Bind"),
            new ManifestRow("G9163", typeof(G9163), nameof(G9163.Bind), ProbeSideFx.IMPURE, "RimLean.G9163.Bind"),
            new ManifestRow("G9170", typeof(G9170), nameof(G9170.Bind), ProbeSideFx.IMPURE, "RimLean.G9170.Bind"),
            new ManifestRow("G9171", typeof(G9171), nameof(G9171.Bind), ProbeSideFx.IMPURE, "RimLean.G9171.Bind"),
            new ManifestRow("G9186", typeof(G9186), nameof(G9186.Bind), ProbeSideFx.IMPURE, "RimLean.G9186.Bind"),
            new ManifestRow("G9246", typeof(G9246), nameof(G9246.Bind), ProbeSideFx.IMPURE, "RimLean.G9246.Bind"),
            new ManifestRow("G9247", typeof(G9247), nameof(G9247.Bind), ProbeSideFx.IMPURE, "RimLean.G9247.Bind"),
            new ManifestRow("G9251", typeof(G9251), nameof(G9251.Bind), ProbeSideFx.IMPURE, "RimLean.G9251.Bind"),
            new ManifestRow("G9258", typeof(G9258), nameof(G9258.Bind), ProbeSideFx.IMPURE, "RimLean.G9258.Bind"),
            new ManifestRow("G9270", typeof(G9270), nameof(G9270.Bind), ProbeSideFx.IMPURE, "RimLean.G9270.Bind"),
            new ManifestRow("G9279", typeof(G9279), nameof(G9279.Bind), ProbeSideFx.IMPURE, "RimLean.G9279.Bind"),
            new ManifestRow("G9307", typeof(G9307), nameof(G9307.Bind), ProbeSideFx.IMPURE, "RimLean.G9307.Bind"),
            new ManifestRow("G9308", typeof(G9308), nameof(G9308.Bind), ProbeSideFx.IMPURE, "RimLean.G9308.Bind"),
            new ManifestRow("G9313", typeof(G9313), nameof(G9313.Bind), ProbeSideFx.IMPURE, "RimLean.G9313.Bind"),
            new ManifestRow("G9314", typeof(G9314), nameof(G9314.Bind), ProbeSideFx.IMPURE, "RimLean.G9314.Bind"),
            new ManifestRow("G9318", typeof(G9318), nameof(G9318.Bind), ProbeSideFx.IMPURE, "RimLean.G9318.Bind"),
            new ManifestRow("G9325", typeof(G9325), nameof(G9325.Bind), ProbeSideFx.IMPURE, "RimLean.G9325.Bind"),
            new ManifestRow("G9326", typeof(G9326), nameof(G9326.Bind), ProbeSideFx.IMPURE, "RimLean.G9326.Bind"),
            new ManifestRow("G7602", typeof(G7602), nameof(G7602.Bind), ProbeSideFx.IMPURE, "RimLean.G7602.Bind"),
            new ManifestRow("G8012", typeof(G8012), nameof(G8012.Bind), ProbeSideFx.IMPURE, "RimLean.G8012.Bind"),
            new ManifestRow("G8021", typeof(G8021), nameof(G8021.Bind), ProbeSideFx.IMPURE, "RimLean.G8021.Bind"),
            new ManifestRow("G8022", typeof(G8022), nameof(G8022.Bind), ProbeSideFx.IMPURE, "RimLean.G8022.Bind"),
            new ManifestRow("G8029", typeof(G8029), nameof(G8029.Bind), ProbeSideFx.IMPURE, "RimLean.G8029.Bind"),
            new ManifestRow("G8036", typeof(G8036), nameof(G8036.Bind), ProbeSideFx.IMPURE, "RimLean.G8036.Bind"),
            new ManifestRow("G8075", typeof(G8075), nameof(G8075.Bind), ProbeSideFx.IMPURE, "RimLean.G8075.Bind"),
            new ManifestRow("G8084", typeof(G8084), nameof(G8084.Bind), ProbeSideFx.IMPURE, "RimLean.G8084.Bind"),
            new ManifestRow("G8430", typeof(G8430), nameof(G8430.Bind), ProbeSideFx.IMPURE, "RimLean.G8430.Bind"),
            new ManifestRow("G9014", typeof(G9014), nameof(G9014.Bind), ProbeSideFx.IMPURE, "RimLean.G9014.Bind"),
            new ManifestRow("G9019", typeof(G9019), nameof(G9019.Bind), ProbeSideFx.IMPURE, "RimLean.G9019.Bind"),
            new ManifestRow("G9037", typeof(G9037), nameof(G9037.Bind), ProbeSideFx.IMPURE, "RimLean.G9037.Bind"),
            new ManifestRow("G9038", typeof(G9038), nameof(G9038.Bind), ProbeSideFx.IMPURE, "RimLean.G9038.Bind"),
            new ManifestRow("G9062", typeof(G9062), nameof(G9062.Bind), ProbeSideFx.IMPURE, "RimLean.G9062.Bind"),
            new ManifestRow("G9066", typeof(G9066), nameof(G9066.Bind), ProbeSideFx.IMPURE, "RimLean.G9066.Bind"),
            new ManifestRow("G9071", typeof(G9071), nameof(G9071.Bind), ProbeSideFx.IMPURE, "RimLean.G9071.Bind"),
            new ManifestRow("G9111", typeof(G9111), nameof(G9111.Bind), ProbeSideFx.IMPURE, "RimLean.G9111.Bind"),
            new ManifestRow("G9117", typeof(G9117), nameof(G9117.Bind), ProbeSideFx.IMPURE, "RimLean.G9117.Bind"),
            new ManifestRow("G9128", typeof(G9128), nameof(G9128.Bind), ProbeSideFx.IMPURE, "RimLean.G9128.Bind"),
            new ManifestRow("G9133", typeof(G9133), nameof(G9133.Bind), ProbeSideFx.IMPURE, "RimLean.G9133.Bind"),
            new ManifestRow("G9141", typeof(G9141), nameof(G9141.Bind), ProbeSideFx.IMPURE, "RimLean.G9141.Bind"),
            new ManifestRow("G9199", typeof(G9199), nameof(G9199.Bind), ProbeSideFx.IMPURE, "RimLean.G9199.Bind"),
            new ManifestRow("G9207", typeof(G9207), nameof(G9207.Bind), ProbeSideFx.IMPURE, "RimLean.G9207.Bind"),
            new ManifestRow("G9212", typeof(G9212), nameof(G9212.Bind), ProbeSideFx.IMPURE, "RimLean.G9212.Bind"),
            new ManifestRow("G9214", typeof(G9214), nameof(G9214.Bind), ProbeSideFx.IMPURE, "RimLean.G9214.Bind"),
            new ManifestRow("G9215", typeof(G9215), nameof(G9215.Bind), ProbeSideFx.IMPURE, "RimLean.G9215.Bind"),
            new ManifestRow("G9216", typeof(G9216), nameof(G9216.Bind), ProbeSideFx.IMPURE, "RimLean.G9216.Bind"),
            new ManifestRow("G9219", typeof(G9219), nameof(G9219.Bind), ProbeSideFx.IMPURE, "RimLean.G9219.Bind"),
            new ManifestRow("G9232", typeof(G9232), nameof(G9232.Bind), ProbeSideFx.IMPURE, "RimLean.G9232.Bind"),
            new ManifestRow("G9234", typeof(G9234), nameof(G9234.Bind), ProbeSideFx.IMPURE, "RimLean.G9234.Bind"),
            new ManifestRow("G9236", typeof(G9236), nameof(G9236.Bind), ProbeSideFx.IMPURE, "RimLean.G9236.Bind"),
            new ManifestRow("G9254", typeof(G9254), nameof(G9254.Bind), ProbeSideFx.IMPURE, "RimLean.G9254.Bind"),
            new ManifestRow("G9255", typeof(G9255), nameof(G9255.Bind), ProbeSideFx.IMPURE, "RimLean.G9255.Bind"),
            new ManifestRow("G9264", typeof(G9264), nameof(G9264.Bind), ProbeSideFx.IMPURE, "RimLean.G9264.Bind"),
            new ManifestRow("G9273", typeof(G9273), nameof(G9273.Bind), ProbeSideFx.IMPURE, "RimLean.G9273.Bind"),
            new ManifestRow("G9274", typeof(G9274), nameof(G9274.Bind), ProbeSideFx.IMPURE, "RimLean.G9274.Bind"),
            new ManifestRow("G9275", typeof(G9275), nameof(G9275.Bind), ProbeSideFx.IMPURE, "RimLean.G9275.Bind"),
            new ManifestRow("G9276", typeof(G9276), nameof(G9276.Bind), ProbeSideFx.IMPURE, "RimLean.G9276.Bind"),
            new ManifestRow("G9277", typeof(G9277), nameof(G9277.Bind), ProbeSideFx.IMPURE, "RimLean.G9277.Bind"),
            new ManifestRow("G9284", typeof(G9284), nameof(G9284.Bind), ProbeSideFx.IMPURE, "RimLean.G9284.Bind"),
            new ManifestRow("G9302", typeof(G9302), nameof(G9302.Bind), ProbeSideFx.IMPURE, "RimLean.G9302.Bind"),
            new ManifestRow("G8018", typeof(G8018), nameof(G8018.Bind), ProbeSideFx.IMPURE, "RimLean.G8018.Bind"),
            new ManifestRow("G9061", typeof(G9061), nameof(G9061.Bind), ProbeSideFx.IMPURE, "RimLean.G9061.Bind"),
            new ManifestRow("G9067", typeof(G9067), nameof(G9067.Bind), ProbeSideFx.IMPURE, "RimLean.G9067.Bind"),
            new ManifestRow("G9097", typeof(G9097), nameof(G9097.Bind), ProbeSideFx.IMPURE, "RimLean.G9097.Bind"),
            new ManifestRow("G9102", typeof(G9102), nameof(G9102.Bind), ProbeSideFx.IMPURE, "RimLean.G9102.Bind"),
            new ManifestRow("G9110", typeof(G9110), nameof(G9110.Bind), ProbeSideFx.IMPURE, "RimLean.G9110.Bind"),
            new ManifestRow("G9113", typeof(G9113), nameof(G9113.Bind), ProbeSideFx.IMPURE, "RimLean.G9113.Bind"),
            new ManifestRow("G9129", typeof(G9129), nameof(G9129.Bind), ProbeSideFx.IMPURE, "RimLean.G9129.Bind"),
            new ManifestRow("G9147", typeof(G9147), nameof(G9147.Bind), ProbeSideFx.IMPURE, "RimLean.G9147.Bind"),
            new ManifestRow("G9148", typeof(G9148), nameof(G9148.Bind), ProbeSideFx.IMPURE, "RimLean.G9148.Bind"),
            new ManifestRow("G9149", typeof(G9149), nameof(G9149.Bind), ProbeSideFx.IMPURE, "RimLean.G9149.Bind"),
            new ManifestRow("G9150", typeof(G9150), nameof(G9150.Bind), ProbeSideFx.IMPURE, "RimLean.G9150.Bind"),
            new ManifestRow("G9153", typeof(G9153), nameof(G9153.Bind), ProbeSideFx.IMPURE, "RimLean.G9153.Bind"),
            new ManifestRow("G9164", typeof(G9164), nameof(G9164.Bind), ProbeSideFx.IMPURE, "RimLean.G9164.Bind"),
            new ManifestRow("G9165", typeof(G9165), nameof(G9165.Bind), ProbeSideFx.IMPURE, "RimLean.G9165.Bind"),
            new ManifestRow("G9166", typeof(G9166), nameof(G9166.Bind), ProbeSideFx.IMPURE, "RimLean.G9166.Bind"),
            new ManifestRow("G9167", typeof(G9167), nameof(G9167.Bind), ProbeSideFx.IMPURE, "RimLean.G9167.Bind"),
            new ManifestRow("G9169", typeof(G9169), nameof(G9169.Bind), ProbeSideFx.IMPURE, "RimLean.G9169.Bind"),
            new ManifestRow("G9172", typeof(G9172), nameof(G9172.Bind), ProbeSideFx.IMPURE, "RimLean.G9172.Bind"),
            new ManifestRow("G9173", typeof(G9173), nameof(G9173.Bind), ProbeSideFx.IMPURE, "RimLean.G9173.Bind"),
            new ManifestRow("G9175", typeof(G9175), nameof(G9175.Bind), ProbeSideFx.IMPURE, "RimLean.G9175.Bind"),
            new ManifestRow("G9176", typeof(G9176), nameof(G9176.Bind), ProbeSideFx.IMPURE, "RimLean.G9176.Bind"),
            new ManifestRow("G9177", typeof(G9177), nameof(G9177.Bind), ProbeSideFx.IMPURE, "RimLean.G9177.Bind"),
            new ManifestRow("G9178", typeof(G9178), nameof(G9178.Bind), ProbeSideFx.IMPURE, "RimLean.G9178.Bind"),
            new ManifestRow("G9181", typeof(G9181), nameof(G9181.Bind), ProbeSideFx.IMPURE, "RimLean.G9181.Bind"),
            new ManifestRow("G9182", typeof(G9182), nameof(G9182.Bind), ProbeSideFx.IMPURE, "RimLean.G9182.Bind"),
            new ManifestRow("G9183", typeof(G9183), nameof(G9183.Bind), ProbeSideFx.IMPURE, "RimLean.G9183.Bind"),
            new ManifestRow("G9184", typeof(G9184), nameof(G9184.Bind), ProbeSideFx.IMPURE, "RimLean.G9184.Bind"),
            new ManifestRow("G9191", typeof(G9191), nameof(G9191.Bind), ProbeSideFx.IMPURE, "RimLean.G9191.Bind"),
            new ManifestRow("G9192", typeof(G9192), nameof(G9192.Bind), ProbeSideFx.IMPURE, "RimLean.G9192.Bind"),
            new ManifestRow("G9193", typeof(G9193), nameof(G9193.Bind), ProbeSideFx.IMPURE, "RimLean.G9193.Bind"),
            new ManifestRow("G9198", typeof(G9198), nameof(G9198.Bind), ProbeSideFx.IMPURE, "RimLean.G9198.Bind"),
            new ManifestRow("G9201", typeof(G9201), nameof(G9201.Bind), ProbeSideFx.IMPURE, "RimLean.G9201.Bind"),
            new ManifestRow("G9223", typeof(G9223), nameof(G9223.Bind), ProbeSideFx.IMPURE, "RimLean.G9223.Bind"),
            new ManifestRow("G9227", typeof(G9227), nameof(G9227.Bind), ProbeSideFx.IMPURE, "RimLean.G9227.Bind"),
            new ManifestRow("G9228", typeof(G9228), nameof(G9228.Bind), ProbeSideFx.IMPURE, "RimLean.G9228.Bind"),
            new ManifestRow("G9237", typeof(G9237), nameof(G9237.Bind), ProbeSideFx.IMPURE, "RimLean.G9237.Bind"),
            new ManifestRow("G9238", typeof(G9238), nameof(G9238.Bind), ProbeSideFx.IMPURE, "RimLean.G9238.Bind"),
            new ManifestRow("G9239", typeof(G9239), nameof(G9239.Bind), ProbeSideFx.IMPURE, "RimLean.G9239.Bind"),
            new ManifestRow("G9245", typeof(G9245), nameof(G9245.Bind), ProbeSideFx.IMPURE, "RimLean.G9245.Bind"),
            new ManifestRow("G9248", typeof(G9248), nameof(G9248.Bind), ProbeSideFx.IMPURE, "RimLean.G9248.Bind"),
            new ManifestRow("G9249", typeof(G9249), nameof(G9249.Bind), ProbeSideFx.IMPURE, "RimLean.G9249.Bind"),
            new ManifestRow("G9260", typeof(G9260), nameof(G9260.Bind), ProbeSideFx.IMPURE, "RimLean.G9260.Bind"),
            new ManifestRow("G9265", typeof(G9265), nameof(G9265.Bind), ProbeSideFx.IMPURE, "RimLean.G9265.Bind"),
            new ManifestRow("G9266", typeof(G9266), nameof(G9266.Bind), ProbeSideFx.IMPURE, "RimLean.G9266.Bind"),
            new ManifestRow("G9267", typeof(G9267), nameof(G9267.Bind), ProbeSideFx.IMPURE, "RimLean.G9267.Bind"),
            new ManifestRow("G9272", typeof(G9272), nameof(G9272.Bind), ProbeSideFx.IMPURE, "RimLean.G9272.Bind"),
            new ManifestRow("G9278", typeof(G9278), nameof(G9278.Bind), ProbeSideFx.IMPURE, "RimLean.G9278.Bind"),
            new ManifestRow("G8016", typeof(G8016), nameof(G8016.Bind), ProbeSideFx.IMPURE, "RimLean.G8016.Bind"),
            new ManifestRow("G8028", typeof(G8028), nameof(G8028.Bind), ProbeSideFx.IMPURE, "RimLean.G8028.Bind"),
            new ManifestRow("G8052", typeof(G8052), nameof(G8052.Bind), ProbeSideFx.IMPURE, "RimLean.G8052.Bind"),
            new ManifestRow("G8058", typeof(G8058), nameof(G8058.Bind), ProbeSideFx.IMPURE, "RimLean.G8058.Bind"),
            new ManifestRow("G8074", typeof(G8074), nameof(G8074.Bind), ProbeSideFx.IMPURE, "RimLean.G8074.Bind"),
            new ManifestRow("G8381", typeof(G8381), nameof(G8381.Bind), ProbeSideFx.IMPURE, "RimLean.G8381.Bind"),
            new ManifestRow("G9010", typeof(G9010), nameof(G9010.Bind), ProbeSideFx.IMPURE, "RimLean.G9010.Bind"),
            new ManifestRow("G9045", typeof(G9045), nameof(G9045.Bind), ProbeSideFx.IMPURE, "RimLean.G9045.Bind"),
            new ManifestRow("G9047", typeof(G9047), nameof(G9047.Bind), ProbeSideFx.IMPURE, "RimLean.G9047.Bind"),
            new ManifestRow("G9053", typeof(G9053), nameof(G9053.Bind), ProbeSideFx.IMPURE, "RimLean.G9053.Bind"),
            new ManifestRow("G9138", typeof(G9138), nameof(G9138.Bind), ProbeSideFx.IMPURE, "RimLean.G9138.Bind"),
            new ManifestRow("G9142", typeof(G9142), nameof(G9142.Bind), ProbeSideFx.IMPURE, "RimLean.G9142.Bind"),
            new ManifestRow("G9144", typeof(G9144), nameof(G9144.Bind), ProbeSideFx.IMPURE, "RimLean.G9144.Bind"),
            new ManifestRow("G9145", typeof(G9145), nameof(G9145.Bind), ProbeSideFx.IMPURE, "RimLean.G9145.Bind"),
            new ManifestRow("G9174", typeof(G9174), nameof(G9174.Bind), ProbeSideFx.IMPURE, "RimLean.G9174.Bind"),
            new ManifestRow("G9204", typeof(G9204), nameof(G9204.Bind), ProbeSideFx.IMPURE, "RimLean.G9204.Bind"),
            new ManifestRow("G9205", typeof(G9205), nameof(G9205.Bind), ProbeSideFx.IMPURE, "RimLean.G9205.Bind"),
            new ManifestRow("G9243", typeof(G9243), nameof(G9243.Bind), ProbeSideFx.IMPURE, "RimLean.G9243.Bind"),
            new ManifestRow("G9244", typeof(G9244), nameof(G9244.Bind), ProbeSideFx.IMPURE, "RimLean.G9244.Bind"),
            new ManifestRow("G9257", typeof(G9257), nameof(G9257.Bind), ProbeSideFx.IMPURE, "RimLean.G9257.Bind"),
            new ManifestRow("G9261", typeof(G9261), nameof(G9261.Bind), ProbeSideFx.IMPURE, "RimLean.G9261.Bind"),
            new ManifestRow("G9262", typeof(G9262), nameof(G9262.Bind), ProbeSideFx.IMPURE, "RimLean.G9262.Bind"),
            new ManifestRow("G9268", typeof(G9268), nameof(G9268.Bind), ProbeSideFx.IMPURE, "RimLean.G9268.Bind"),
            new ManifestRow("G2167", typeof(G2167), nameof(G2167.Bind), ProbeSideFx.IMPURE, "RimLean.G2167.Bind"),
            new ManifestRow("G8057", typeof(G8057), nameof(G8057.Bind), ProbeSideFx.IMPURE, "RimLean.G8057.Bind"),
            new ManifestRow("G9039", typeof(G9039), nameof(G9039.Bind), ProbeSideFx.IMPURE, "RimLean.G9039.Bind"),
            new ManifestRow("G9041", typeof(G9041), nameof(G9041.Bind), ProbeSideFx.IMPURE, "RimLean.G9041.Bind"),
            new ManifestRow("G9099", typeof(G9099), nameof(G9099.Bind), ProbeSideFx.IMPURE, "RimLean.G9099.Bind"),
            new ManifestRow("G9140", typeof(G9140), nameof(G9140.Bind), ProbeSideFx.IMPURE, "RimLean.G9140.Bind"),
            new ManifestRow("G9224", typeof(G9224), nameof(G9224.Bind), ProbeSideFx.IMPURE, "RimLean.G9224.Bind"),
            new ManifestRow("G9225", typeof(G9225), nameof(G9225.Bind), ProbeSideFx.IMPURE, "RimLean.G9225.Bind"),
            new ManifestRow("G9011", typeof(G9011), nameof(G9011.Bind), ProbeSideFx.IMPURE, "RimLean.G9011.Bind"),
            new ManifestRow("G9012", typeof(G9012), nameof(G9012.Bind), ProbeSideFx.IMPURE, "RimLean.G9012.Bind"),
            new ManifestRow("G9015", typeof(G9015), nameof(G9015.Bind), ProbeSideFx.IMPURE, "RimLean.G9015.Bind"),
            new ManifestRow("G9016", typeof(G9016), nameof(G9016.Bind), ProbeSideFx.IMPURE, "RimLean.G9016.Bind"),
            new ManifestRow("G9017", typeof(G9017), nameof(G9017.Bind), ProbeSideFx.IMPURE, "RimLean.G9017.Bind"),
            new ManifestRow("G9018", typeof(G9018), nameof(G9018.Bind), ProbeSideFx.IMPURE, "RimLean.G9018.Bind"),
            new ManifestRow("G9020", typeof(G9020), nameof(G9020.Bind), ProbeSideFx.IMPURE, "RimLean.G9020.Bind"),
            new ManifestRow("G9021", typeof(G9021), nameof(G9021.Bind), ProbeSideFx.IMPURE, "RimLean.G9021.Bind"),
            new ManifestRow("G9022", typeof(G9022), nameof(G9022.Bind), ProbeSideFx.IMPURE, "RimLean.G9022.Bind"),
            new ManifestRow("G9023", typeof(G9023), nameof(G9023.Bind), ProbeSideFx.IMPURE, "RimLean.G9023.Bind"),
            new ManifestRow("G9024", typeof(G9024), nameof(G9024.Bind), ProbeSideFx.IMPURE, "RimLean.G9024.Bind"),
            new ManifestRow("G9025", typeof(G9025), nameof(G9025.Bind), ProbeSideFx.IMPURE, "RimLean.G9025.Bind"),
            new ManifestRow("G9026", typeof(G9026), nameof(G9026.Bind), ProbeSideFx.IMPURE, "RimLean.G9026.Bind"),
            new ManifestRow("G9046", typeof(G9046), nameof(G9046.Bind), ProbeSideFx.IMPURE, "RimLean.G9046.Bind"),
            new ManifestRow("G9048", typeof(G9048), nameof(G9048.Bind), ProbeSideFx.IMPURE, "RimLean.G9048.Bind"),
            new ManifestRow("G9049", typeof(G9049), nameof(G9049.Bind), ProbeSideFx.IMPURE, "RimLean.G9049.Bind"),
            new ManifestRow("G9050", typeof(G9050), nameof(G9050.Bind), ProbeSideFx.IMPURE, "RimLean.G9050.Bind"),
            new ManifestRow("G9051", typeof(G9051), nameof(G9051.Bind), ProbeSideFx.IMPURE, "RimLean.G9051.Bind"),
            new ManifestRow("G9052", typeof(G9052), nameof(G9052.Bind), ProbeSideFx.IMPURE, "RimLean.G9052.Bind"),
            new ManifestRow("G9063", typeof(G9063), nameof(G9063.Bind), ProbeSideFx.IMPURE, "RimLean.G9063.Bind"),
            new ManifestRow("G9068", typeof(G9068), nameof(G9068.Bind), ProbeSideFx.IMPURE, "RimLean.G9068.Bind"),
            new ManifestRow("G9070", typeof(G9070), nameof(G9070.Bind), ProbeSideFx.IMPURE, "RimLean.G9070.Bind"),
            new ManifestRow("G9072", typeof(G9072), nameof(G9072.Bind), ProbeSideFx.IMPURE, "RimLean.G9072.Bind"),
            new ManifestRow("G9073", typeof(G9073), nameof(G9073.Bind), ProbeSideFx.IMPURE, "RimLean.G9073.Bind"),
            new ManifestRow("G9074", typeof(G9074), nameof(G9074.Bind), ProbeSideFx.IMPURE, "RimLean.G9074.Bind"),
            new ManifestRow("G9075", typeof(G9075), nameof(G9075.Bind), ProbeSideFx.IMPURE, "RimLean.G9075.Bind"),
            new ManifestRow("G9076", typeof(G9076), nameof(G9076.Bind), ProbeSideFx.IMPURE, "RimLean.G9076.Bind"),
            new ManifestRow("G9078", typeof(G9078), nameof(G9078.Bind), ProbeSideFx.IMPURE, "RimLean.G9078.Bind"),
            new ManifestRow("G9079", typeof(G9079), nameof(G9079.Bind), ProbeSideFx.IMPURE, "RimLean.G9079.Bind"),
            new ManifestRow("G9080", typeof(G9080), nameof(G9080.Bind), ProbeSideFx.IMPURE, "RimLean.G9080.Bind"),
            new ManifestRow("G9081", typeof(G9081), nameof(G9081.Bind), ProbeSideFx.IMPURE, "RimLean.G9081.Bind"),
            new ManifestRow("G9082", typeof(G9082), nameof(G9082.Bind), ProbeSideFx.IMPURE, "RimLean.G9082.Bind"),
            new ManifestRow("G9083", typeof(G9083), nameof(G9083.Bind), ProbeSideFx.IMPURE, "RimLean.G9083.Bind"),
            new ManifestRow("G9084", typeof(G9084), nameof(G9084.Bind), ProbeSideFx.IMPURE, "RimLean.G9084.Bind"),
            new ManifestRow("G9085", typeof(G9085), nameof(G9085.Bind), ProbeSideFx.IMPURE, "RimLean.G9085.Bind"),
            new ManifestRow("G9086", typeof(G9086), nameof(G9086.Bind), ProbeSideFx.IMPURE, "RimLean.G9086.Bind"),
            new ManifestRow("G9087", typeof(G9087), nameof(G9087.Bind), ProbeSideFx.IMPURE, "RimLean.G9087.Bind"),
            new ManifestRow("G9089", typeof(G9089), nameof(G9089.Bind), ProbeSideFx.IMPURE, "RimLean.G9089.Bind"),
            new ManifestRow("G9090", typeof(G9090), nameof(G9090.Bind), ProbeSideFx.IMPURE, "RimLean.G9090.Bind"),
            new ManifestRow("G9092", typeof(G9092), nameof(G9092.Bind), ProbeSideFx.IMPURE, "RimLean.G9092.Bind"),
            new ManifestRow("G9093", typeof(G9093), nameof(G9093.Bind), ProbeSideFx.IMPURE, "RimLean.G9093.Bind"),
            new ManifestRow("G9094", typeof(G9094), nameof(G9094.Bind), ProbeSideFx.IMPURE, "RimLean.G9094.Bind"),
            new ManifestRow("G9107", typeof(G9107), nameof(G9107.Bind), ProbeSideFx.IMPURE, "RimLean.G9107.Bind"),
            new ManifestRow("G9108", typeof(G9108), nameof(G9108.Bind), ProbeSideFx.IMPURE, "RimLean.G9108.Bind"),
            new ManifestRow("G9187", typeof(G9187), nameof(G9187.Bind), ProbeSideFx.IMPURE, "RimLean.G9187.Bind"),
            new ManifestRow("G9190", typeof(G9190), nameof(G9190.Bind), ProbeSideFx.IMPURE, "RimLean.G9190.Bind"),
            new ManifestRow("G9209", typeof(G9209), nameof(G9209.Bind), ProbeSideFx.IMPURE, "RimLean.G9209.Bind"),
            new ManifestRow("G9210", typeof(G9210), nameof(G9210.Bind), ProbeSideFx.IMPURE, "RimLean.G9210.Bind"),
            new ManifestRow("G9213", typeof(G9213), nameof(G9213.Bind), ProbeSideFx.IMPURE, "RimLean.G9213.Bind"),
            new ManifestRow("G9217", typeof(G9217), nameof(G9217.Bind), ProbeSideFx.IMPURE, "RimLean.G9217.Bind"),
            new ManifestRow("G9222", typeof(G9222), nameof(G9222.Bind), ProbeSideFx.IMPURE, "RimLean.G9222.Bind"),
            new ManifestRow("G8034", typeof(G8034), nameof(G8034.Bind), ProbeSideFx.IMPURE, "RimLean.G8034.Bind"),
            new ManifestRow("G9001", typeof(G9001), nameof(G9001.Bind), ProbeSideFx.IMPURE, "RimLean.G9001.Bind"),
            new ManifestRow("G9002", typeof(G9002), nameof(G9002.Bind), ProbeSideFx.IMPURE, "RimLean.G9002.Bind"),
            new ManifestRow("G9003", typeof(G9003), nameof(G9003.Bind), ProbeSideFx.IMPURE, "RimLean.G9003.Bind"),
            new ManifestRow("G9004", typeof(G9004), nameof(G9004.Bind), ProbeSideFx.IMPURE, "RimLean.G9004.Bind"),
            new ManifestRow("G9005", typeof(G9005), nameof(G9005.Bind), ProbeSideFx.IMPURE, "RimLean.G9005.Bind"),
            new ManifestRow("G9006", typeof(G9006), nameof(G9006.Bind), ProbeSideFx.IMPURE, "RimLean.G9006.Bind"),
            new ManifestRow("G9007", typeof(G9007), nameof(G9007.Bind), ProbeSideFx.IMPURE, "RimLean.G9007.Bind"),
            new ManifestRow("G9008", typeof(G9008), nameof(G9008.Bind), ProbeSideFx.IMPURE, "RimLean.G9008.Bind"),
            new ManifestRow("G9013", typeof(G9013), nameof(G9013.Bind), ProbeSideFx.IMPURE, "RimLean.G9013.Bind"),
            new ManifestRow("G9027", typeof(G9027), nameof(G9027.Bind), ProbeSideFx.IMPURE, "RimLean.G9027.Bind"),
            new ManifestRow("G9095", typeof(G9095), nameof(G9095.Bind), ProbeSideFx.IMPURE, "RimLean.G9095.Bind"),
            new ManifestRow("G9101", typeof(G9101), nameof(G9101.Bind), ProbeSideFx.IMPURE, "RimLean.G9101.Bind"),
            new ManifestRow("G9114", typeof(G9114), nameof(G9114.Bind), ProbeSideFx.IMPURE, "RimLean.G9114.Bind"),
            new ManifestRow("G9115", typeof(G9115), nameof(G9115.Bind), ProbeSideFx.IMPURE, "RimLean.G9115.Bind"),
            new ManifestRow("G9116", typeof(G9116), nameof(G9116.Bind), ProbeSideFx.IMPURE, "RimLean.G9116.Bind"),
            new ManifestRow("G9179", typeof(G9179), nameof(G9179.Bind), ProbeSideFx.IMPURE, "RimLean.G9179.Bind"),
            new ManifestRow("G9180", typeof(G9180), nameof(G9180.Bind), ProbeSideFx.IMPURE, "RimLean.G9180.Bind"),
            new ManifestRow("G9185", typeof(G9185), nameof(G9185.Bind), ProbeSideFx.IMPURE, "RimLean.G9185.Bind"),
            new ManifestRow("G9196", typeof(G9196), nameof(G9196.Bind), ProbeSideFx.IMPURE, "RimLean.G9196.Bind"),
            new ManifestRow("G9197", typeof(G9197), nameof(G9197.Bind), ProbeSideFx.IMPURE, "RimLean.G9197.Bind"),
            new ManifestRow("G9202", typeof(G9202), nameof(G9202.Bind), ProbeSideFx.IMPURE, "RimLean.G9202.Bind"),
            new ManifestRow("G9226", typeof(G9226), nameof(G9226.Bind), ProbeSideFx.IMPURE, "RimLean.G9226.Bind"),
            new ManifestRow("G9229", typeof(G9229), nameof(G9229.Bind), ProbeSideFx.IMPURE, "RimLean.G9229.Bind"),
            new ManifestRow("G9235", typeof(G9235), nameof(G9235.Bind), ProbeSideFx.IMPURE, "RimLean.G9235.Bind"),
            new ManifestRow("G9241", typeof(G9241), nameof(G9241.Bind), ProbeSideFx.IMPURE, "RimLean.G9241.Bind"),
            new ManifestRow("G9303", typeof(G9303), nameof(G9303.Bind), ProbeSideFx.IMPURE, "RimLean.G9303.Bind"),
            new ManifestRow("G9304", typeof(G9304), nameof(G9304.Bind), ProbeSideFx.IMPURE, "RimLean.G9304.Bind"),
            new ManifestRow("G9305", typeof(G9305), nameof(G9305.Bind), ProbeSideFx.IMPURE, "RimLean.G9305.Bind"),
            new ManifestRow("G9306", typeof(G9306), nameof(G9306.Bind), ProbeSideFx.IMPURE, "RimLean.G9306.Bind"),
            new ManifestRow("G9311", typeof(G9311), nameof(G9311.Bind), ProbeSideFx.IMPURE, "RimLean.G9311.Bind"),
            new ManifestRow("G9312", typeof(G9312), nameof(G9312.Bind), ProbeSideFx.IMPURE, "RimLean.G9312.Bind"),
            new ManifestRow("G9315", typeof(G9315), nameof(G9315.Bind), ProbeSideFx.IMPURE, "RimLean.G9315.Bind"),
            new ManifestRow("G9316", typeof(G9316), nameof(G9316.Bind), ProbeSideFx.IMPURE, "RimLean.G9316.Bind"),
            new ManifestRow("G9329", typeof(G9329), nameof(G9329.Bind), ProbeSideFx.IMPURE, "RimLean.G9329.Bind"),
            new ManifestRow("G9330", typeof(G9330), nameof(G9330.Bind), ProbeSideFx.IMPURE, "RimLean.G9330.Bind"),
            new ManifestRow("G9904", typeof(G9904), nameof(G9904.Bind), ProbeSideFx.IMPURE, "RimLean.G9904.Bind"),
            new ManifestRow("G9905", typeof(G9905), nameof(G9905.Bind), ProbeSideFx.IMPURE, "RimLean.G9905.Bind"),
            new ManifestRow("G9906", typeof(G9906), nameof(G9906.Bind), ProbeSideFx.IMPURE, "RimLean.G9906.Bind"),
            new ManifestRow("G9907", typeof(G9907), nameof(G9907.Bind), ProbeSideFx.IMPURE, "RimLean.G9907.Bind"),
            new ManifestRow("G9908", typeof(G9908), nameof(G9908.Bind), ProbeSideFx.IMPURE, "RimLean.G9908.Bind"),
            new ManifestRow("G9909", typeof(G9909), nameof(G9909.Bind), ProbeSideFx.IMPURE, "RimLean.G9909.Bind"),
            new ManifestRow("G9910", typeof(G9910), nameof(G9910.Bind), ProbeSideFx.IMPURE, "RimLean.G9910.Bind"),
            new ManifestRow("G9911", typeof(G9911), nameof(G9911.Bind), ProbeSideFx.IMPURE, "RimLean.G9911.Bind"),
            new ManifestRow("G9912", typeof(G9912), nameof(G9912.Bind), ProbeSideFx.IMPURE, "RimLean.G9912.Bind"),
            new ManifestRow("VBF01", typeof(VBF01), nameof(VBF01.Bind), ProbeSideFx.IMPURE, "RimLean.VBF01.Bind"),
            new ManifestRow("VBF02", typeof(VBF02), nameof(VBF02.Bind), ProbeSideFx.IMPURE, "RimLean.VBF02.Bind"),
        };

        // ---------- 四槽 + 见证槽（未插桩 ⇒ 恒 0） ----------
        
        
        private static readonly long[] slotHit = new long[Slots];
        private static readonly long[] slotMiss = new long[Slots];
        private static readonly long[] slotFallback = new long[Slots];
        private static readonly long[] slotBlock = new long[Slots];
        private static readonly long[] slotEntered = new long[Slots];

        // ---------- 回滚旋钮 ----------
        /// <summary>默认全开（每个 manifest 行对应一个默认开启位；无对应 manifest 行的尾部 slot 默认 OFF）。**回滚单批 = 运行期清该批位，秒级，不重编。**
        
        ///   Gate.Modules 的位置序。但这**不等于**「按 Id 映射」——行号仍会随删行漂移，
        ///   真正的兜底是 SelfCheck 的 `Manifest.Length == ManifestRows` 断言：
        ///   **行数一旦与常量不符就加载期抛错，不存在「带着错位掩码继续跑」这条路径**。
        ///   Id 维度由唯一性断言钉死（重复 Id 同样抛，并指明 Id 与两个行号）。
        ///   即：位 → 行号的稳定性由「行数 + Id 唯一」两条断言共同保证。
        
        public const ulong DefaultMask = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask = DefaultMask;
        /// <summary>★ 掩码**第二个字**：装第 64-127 位。<see cref="ProbeAbMask"/> 仍只装第 0-63 位。
        /// ⚠ **为什么不把 <see cref="ProbeAbMask"/> 直接换成数组/位数组**：Probe.cs 的两处诊断输出把它当
        ///   <c>ulong</c> 传给 <c>Hex16(ulong)</c>（Probe.cs:96 首行、:934 JSON），改类型会连带改 Probe.cs，
        ///   而 Probe.cs 不在本次改动范围内。拆两字 = 对外零破坏。
        /// ⚠ **C# 的 <c>ulong</c> 移位数按 6 位取模**（<c>1UL &lt;&lt; 64</c> ≡ <c>1UL &lt;&lt; 0</c>）——
        ///   这是本次扩容最容易踩的静默坑：<c>Slots</c> 一旦 &gt; 64，任何还写 <c>1UL &lt;&lt; slot</c> 的地方都会在
        ///   第 64 行起**绕回读成第 0 行**的掩码，不抛不报错。所有位测试因此统一走 <see cref="MaskBit"/>。
        /// ⚠ 加到第 65 个模块时，**必须同时**改本常量，否则新模块默认掩码位是 0 ⇒ <c>MaskOn</c> 恒假 ⇒ 读数恒 0。</summary>
        public const ulong DefaultMaskHi = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMaskHi = DefaultMaskHi;
        public const ulong DefaultMask2 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask2 = DefaultMask2;
        public const ulong DefaultMask3 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask3 = DefaultMask3;
        public const ulong DefaultMask4 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask4 = DefaultMask4;
        public const ulong DefaultMask5 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask5 = DefaultMask5;
        
        //   原 16 位（覆盖 slot 384..399）会让这 5 行的默认掩码位为 0 ⇒ MaskOn 恒假 ⇒ 探针对它们零观测（静默假绿）。
        //   独立对账脚本曾复核同结论：掩码末字位宽必须恰好覆盖到最后一行，且合计 on-bits == manifest 行数。
        //   改为 21 位（覆盖 slot 384..404，合计 on-bits=405=manifest 行数）。
        
        //   21 位只覆盖到 slot 404 ⇒ 这 8 行的默认掩码位为 0 ⇒ MaskOn 恒假 ⇒ 探针对本波 8 个新模块零观测（静默假绿）。
        //   同前一批的说明：掩码第 6 字覆盖 slot 384 起的尾部，位宽须满足 on-bits(384+位宽) == manifest 行数。
        //   改为 29 位（覆盖 slot 384..412，合计 on-bits=413=manifest 行数）；slot 仍 < 448，不需要第 7 个字。
        
        //   29 位只覆盖到 slot 412 ⇒ 这 8 行的默认掩码位为 0 ⇒ MaskOn 恒假 ⇒ 探针对本波 8 个新模块零观测（静默假绿）。
        //   同前一批的说明：掩码第 6 字覆盖 slot 384 起的尾部，位宽须满足 on-bits(384+位宽) == manifest 行数。
        //   改为 37 位（覆盖 slot 384..420，合计 on-bits=421=manifest 行数）；slot 仍 < 448，不需要第 7 个字。
        
        //   37 位只覆盖到 slot 420 ⇒ 这 3 行的默认掩码位为 0 ⇒ 探针对本波 3 个新模块零观测（静默假绿）。
        //   同前一批的说明：掩码第 6 字覆盖 slot 384 起的尾部，位宽须满足 on-bits(384+位宽) == manifest 行数。
        //   改为 40 位（覆盖 slot 384..423，合计 on-bits=424=manifest 行数）；slot 仍 < 448，不需要第 7 个字。
        public const ulong DefaultMask6 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask6 = DefaultMask6;
        public const ulong DefaultMask7 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask7 = DefaultMask7;
        public const ulong DefaultMask8 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask8 = DefaultMask8;
        public const ulong DefaultMask9 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask9 = DefaultMask9;
        public const ulong DefaultMask10 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask10 = DefaultMask10;
        public const ulong DefaultMask11 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask11 = DefaultMask11;
        public const ulong DefaultMask12 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask12 = DefaultMask12;
        // ★ 2026-12-23 掩码位宽核对：ManifestRows=903（slot 0..902），
        //   掩码 15 字：字 0..12 全 64 位（slot 0..831）+ Mask13 全 64 位（slot 832..895）+ Mask14 低 7 位（slot 896..902）
        //   ⇒ on-bits = 896 + 7 = 903 = ManifestRows。
        //   本掩码只管探针采集槽位，不等同模块安装开关；模块默认关闭由启用表与模块授权语义单独管辖。
        public const ulong DefaultMask13 = 0xFFFFFFFFFFFFFFFFUL;
        public static ulong ProbeAbMask13 = DefaultMask13;
        public const ulong DefaultMask14 = 0x000000000000007FUL;
        public static ulong ProbeAbMask14 = DefaultMask14;

        /// <summary>★ 掩码位测试的**唯一入口**（初版两字掩码，2026-10-12；现为 15 字，见下）。
        /// ★ 现值：掩码已扩到 15 个 64 位字（0-959），本方法按字分支，slot ≥ 64 不再绕回读第 0 字。
        /// 语义与扩容前**逐字等价**：调用方必须先把 slot 收进 <c>[0, Slots)</c>，本方法只回答「这一位置位吗」。
        /// ⚠ 形参必须落在 <c>[0, Slots)</c>：本方法内不做越界判定（越界判定属于各写槽位方法的 <c>SlotOutOfRange</c> 约定）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool MaskBit(int slot)
        {
            // Generated by the slot-sync script (2026-10-21).
            // C# ulong shift counts are taken mod 64 (1UL << 64 == 1UL << 0):
            // NEVER write 'one word + (slot - 64)' -- for slot >= 128 that
            // silently reads bit 0 of the low word instead of throwing.
            // One branch per word; re-run the slot-sync script with --fix to grow.
            if (slot < 64) return (ProbeAbMask & (1UL << (slot))) != 0UL;
            if (slot < 128) return (ProbeAbMaskHi & (1UL << (slot - 64))) != 0UL;
            if (slot < 192) return (ProbeAbMask2 & (1UL << (slot - 128))) != 0UL;
            if (slot < 256) return (ProbeAbMask3 & (1UL << (slot - 192))) != 0UL;
            if (slot < 320) return (ProbeAbMask4 & (1UL << (slot - 256))) != 0UL;
            if (slot < 384) return (ProbeAbMask5 & (1UL << (slot - 320))) != 0UL;
            if (slot < 448) return (ProbeAbMask6 & (1UL << (slot - 384))) != 0UL;
            if (slot < 512) return (ProbeAbMask7 & (1UL << (slot - 448))) != 0UL;
            if (slot < 576) return (ProbeAbMask8 & (1UL << (slot - 512))) != 0UL;
            if (slot < 640) return (ProbeAbMask9 & (1UL << (slot - 576))) != 0UL;
            if (slot < 704) return (ProbeAbMask10 & (1UL << (slot - 640))) != 0UL;
            if (slot < 768) return (ProbeAbMask11 & (1UL << (slot - 704))) != 0UL;
            if (slot < 832) return (ProbeAbMask12 & (1UL << (slot - 768))) != 0UL;
            if (slot < 896) return (ProbeAbMask13 & (1UL << (slot - 832))) != 0UL;
            if (slot < 960) return (ProbeAbMask14 & (1UL << (slot - 896))) != 0UL;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool MaskOn(int slot) { return (uint)slot < (uint)Slots && MaskBit(slot); }
        public static void SetBit(int slot, bool on)
        {
            // Generated by the slot-sync script (2026-10-21).
            // One branch per word; no ulong shift wraparound.
            // Guard FIRST: a negative slot would fall into the word-0 branch and
            // `1UL << (-1)` is taken mod 64 -> it would silently flip bit 63 of
            
            //
            // NOTE (2026-10-21): as of this build SetBit has
            // ZERO call sites in the whole assembly (IL-level measurement:
            // `call ModuleProbe::SetBit` = 0; source level: the only occurrence of
            // the identifier is this declaration). The guard below is therefore
            // PURE DEFENCE-IN-DEPTH: it has no observable effect today and only
            // becomes live if a future caller is wired up. Keep it: without it
            // that first caller would silently flip bit 63 of word 0.
            if ((uint)slot >= (uint)Slots) { SlotOutOfRange++; return; }
            if (slot < 64) { if (on) ProbeAbMask |= 1UL << slot; else ProbeAbMask &= ~(1UL << slot); return; }
            if (slot < 128) { int b = slot - 64; if (on) ProbeAbMaskHi |= 1UL << b; else ProbeAbMaskHi &= ~(1UL << b); return; }
            if (slot < 192) { int b = slot - 128; if (on) ProbeAbMask2 |= 1UL << b; else ProbeAbMask2 &= ~(1UL << b); return; }
            if (slot < 256) { int b = slot - 192; if (on) ProbeAbMask3 |= 1UL << b; else ProbeAbMask3 &= ~(1UL << b); return; }
            if (slot < 320) { int b = slot - 256; if (on) ProbeAbMask4 |= 1UL << b; else ProbeAbMask4 &= ~(1UL << b); return; }
            if (slot < 384) { int b = slot - 320; if (on) ProbeAbMask5 |= 1UL << b; else ProbeAbMask5 &= ~(1UL << b); return; }
            if (slot < 448) { int b = slot - 384; if (on) ProbeAbMask6 |= 1UL << b; else ProbeAbMask6 &= ~(1UL << b); return; }
            if (slot < 512) { int b = slot - 448; if (on) ProbeAbMask7 |= 1UL << b; else ProbeAbMask7 &= ~(1UL << b); return; }
            if (slot < 576) { int b = slot - 512; if (on) ProbeAbMask8 |= 1UL << b; else ProbeAbMask8 &= ~(1UL << b); return; }
            if (slot < 640) { int b = slot - 576; if (on) ProbeAbMask9 |= 1UL << b; else ProbeAbMask9 &= ~(1UL << b); return; }
            if (slot < 704) { int b = slot - 640; if (on) ProbeAbMask10 |= 1UL << b; else ProbeAbMask10 &= ~(1UL << b); return; }
            if (slot < 768) { int b = slot - 704; if (on) ProbeAbMask11 |= 1UL << b; else ProbeAbMask11 &= ~(1UL << b); return; }
            if (slot < 832) { int b = slot - 768; if (on) ProbeAbMask12 |= 1UL << b; else ProbeAbMask12 &= ~(1UL << b); return; }
            if (slot < 896) { int b = slot - 832; if (on) ProbeAbMask13 |= 1UL << b; else ProbeAbMask13 &= ~(1UL << b); return; }
            if (slot < 960) { int b = slot - 896; if (on) ProbeAbMask14 |= 1UL << b; else ProbeAbMask14 &= ~(1UL << b); return; }
        }
        public static int MaskBits() { int n = 0; for (int i = 0; i < Slots; i++) if (MaskBit(i)) n++; return n; }

        // ---------- 槽写入（位测试在函数内部） ----------
        public static long SlotOutOfRange;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Hit(int slot)
        {
            if ((uint)slot >= (uint)Slots) { SlotOutOfRange++; return; }
            if (MaskBit(slot)) slotHit[slot]++;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Miss(int slot)
        {
            if ((uint)slot >= (uint)Slots) { SlotOutOfRange++; return; }
            if (MaskBit(slot)) slotMiss[slot]++;
        }
        /// <summary>回退 = **guard 求值为假**（默认约定，见 FallbackDef）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Fallback(int slot)
        {
            if ((uint)slot >= (uint)Slots) { SlotOutOfRange++; return; }
            if (MaskBit(slot)) slotFallback[slot]++;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void BlockSlot(int slot)
        {
            if ((uint)slot >= (uint)Slots) { SlotOutOfRange++; return; }
            if (MaskBit(slot)) slotBlock[slot]++;
        }
        
        /// 插桩前无调用点 ⇒ 恒 0；插桩后本行开始推进。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Entered(int slot)
        {
            if ((uint)slot >= (uint)Slots) { SlotOutOfRange++; return; }
            if (MaskBit(slot)) slotEntered[slot]++;
        }

        public static long HitCount(int slot) { return (uint)slot < (uint)Slots ? slotHit[slot] : 0L; }
        public static long MissCount(int slot) { return (uint)slot < (uint)Slots ? slotMiss[slot] : 0L; }
        public static long FallbackCount(int slot) { return (uint)slot < (uint)Slots ? slotFallback[slot] : 0L; }
        public static long BlockCount(int slot) { return (uint)slot < (uint)Slots ? slotBlock[slot] : 0L; }
        public static long EnteredCount(int slot) { return (uint)slot < (uint)Slots ? slotEntered[slot] : 0L; }

        /// <summary>T21 2B 唯一例外新增：单槽五数组清零（换 Game / Release 经 Gate.ResetCounters 调用）。不改打点/读取逻辑；越界静默忽略（清零路径不抛）。语义变更：槽值自此为会话量（此前进程累计），Report() 槽段同口径。</summary>
        public static void ResetSlot(int slot)
        {
            if ((uint)slot >= (uint)Slots) return;
            slotHit[slot] = 0L;
            slotMiss[slot] = 0L;
            slotFallback[slot] = 0L;
            slotBlock[slot] = 0L;
            slotEntered[slot] = 0L;
        }

        // ---------- 效果见证判据 ----------
        /// <summary>entered &gt; 0 且 成功配对 == 0 ⇒ INERT（形状对了、补丁进来了、但没做事）。
        /// **可测缝**：本判据只读三个公开数组，无插桩也能被真跑 —— 调 Entered(s) 后读 Witness(s) 即得 INERT，
        /// 再调一次 Hit(s) 即得 PAIRED。插桩后不必再改判据。
        
        /// <c>(hit + miss + fallback) &gt; 0 ? PAIRED : INERT</c>。独立复核实测：删掉 Hit+Miss、
        /// 只留 Fallback 仍读 PAIRED —— 而 Fallback 打点是「模块级 guard 为假、补丁体整体让路」的
        /// **产品正常路径**，⇒ 整体让路、什么都没做，
        /// 也读「已配对」。见证能证「全惰性」，证不了「部分惰性」。</para>
        /// <para>现行判据：<b>entered 与 hit/miss/fallback 各自独立计数</b>，
        /// entered&gt;0 下逐槽看三槽是否**恒为 0**，恒 0 的槽全部指名报出。
        /// ⚠ <b>Fallback 槽本身照旧打点</b>（那是真实观测面，删掉它会把「让路」这一事实从读数里抹掉）——
        /// 改的是**判定规则**，不是取消 Fallback 记录。</para>
        
        /// <list type="bullet">
        /// <item><c>UNENTERED</c> = entered == 0 ⇒ <b>压根没进来</b>（假 INERT 那一条）。</item>
        /// <item><c>INERT</c> = entered &gt; 0 且<b>应打点</b>槽<b>全 0</b> ⇒ 进来了但没做事。</item>
        /// <item><c>PARTIAL_INERT</c> = entered &gt; 0，<b>应打点</b>槽<b>不全 0 也不全非 0</b>
        ///   ⇒ 至少一应打点槽恒 0（由 <c>InertSlots</c> 指名）。</item>
        /// <item><c>PAIRED</c> = entered &gt; 0 且<b>应打点</b>槽<b>全部 &gt; 0</b>。</item>
        /// </list></para>
        /// <para>★ 现行判据：PAIRED 相比旧式三计数器 OR **收紧**（变严，不是放宽）——
        /// 原先「任一槽动过就算配对」才是那个洞。</para>
        
        
        /// （源码依据见 <c>SlotNotApplicableIds</c>），若不排除，它们运行期<b>恒读 PARTIAL_INERT</b>
        /// —— 那是逐槽活性判据引入的<b>误报</b>。⚠ 判据<b>没有因此放松</b>：删掉 Hit+Miss 只留 Fallback
        /// （两者都应打点）⇒ 仍读 PARTIAL_INERT 且 <c>InertSlots</c> 返回 <c>hit,miss</c>。</para></summary>
        public static ProbeWitness Witness(int slot)
        {
            if ((uint)slot >= (uint)Slots) return ProbeWitness.UNENTERED;
            if (slotEntered[slot] <= 0L) return ProbeWitness.UNENTERED;
            
            //   判据是「该模块**应打点**的槽全部 > 0」，而不是「三槽全部 > 0」。
            
            //   ⇒ 不排除就是**误报**。见 SlotNotApplicableIds 的注释与源码依据。
            // ⚠ 判据**没有放松**：删掉 Hit+Miss（两者都应打点）只留 Fallback
            //   ⇒ 仍有两个应打点槽恒 0 ⇒ 仍读 PARTIAL_INERT。
            // ★ 逐槽活性：计数器**各自独立**判定，不做 OR 求和。
            bool naHit = IsSlotNotApplicable(slot, 0);
            bool naMiss = IsSlotNotApplicable(slot, 1);
            bool naFb = IsSlotNotApplicable(slot, 2);
            long h = slotHit[slot], m = slotMiss[slot], f = slotFallback[slot];
            int applicable = 0, zero = 0;
            if (!naHit) { applicable++; if (h <= 0L) zero++; }
            if (!naMiss) { applicable++; if (m <= 0L) zero++; }
            if (!naFb) { applicable++; if (f <= 0L) zero++; }
            
            //   早先此处写 `if (applicable == 0) return PAIRED;`，注释称「理论上不可达：
            //   三槽全不适用的模块见 SelfCheck」——而对应的 SelfCheck 规则当时并不存在
            
            //   变异测试实测把它变成可达：① 把 M02 的 Hit/Miss/Fallback 三处插桩
            //   换成空块（只留 Entered）② 把三个槽全登记进不适用表
            //   ⇒ SelfCheck 两个方向都不抛、运行期读 **PAIRED**。**失败方向是危险的那一侧**
            //   （把「进来了但什么都没做」读成「做了事」），这正是空补丁长期未被发现的原因。
            //   ★ 选 INERT 而不是新增第五态的理由（三条）：
            //     ① 语义正确：本表引入前对该状态读的就是 INERT —— 读数**没有变化**，
            //        本表把 INERT 错改成 PAIRED，现在改回来是**恢复**而不是新增约定；
            //     ② 失败方向安全：INERT ⇒ UnpairedReason 返回 R_BLOCK_WITNESS_INERT（fail-closed），
            //        而任何新造的状态都要额外改闸序才能接进 unpaired，容易再留一个死分支；
            
            //        新增第五态会让「四态 distinct」这条判据本身失去意义。
            //   ⚠ 可达性由 SelfCheckSlotCensus 的新不变量「任一模块登记槽数 < 3」从**加载期**堵死；
            //     本行是**第二道**防线（表与普查若将来因故脱钩，这里仍不返回 PAIRED）。
            if (applicable == 0) return ProbeWitness.INERT;            // 无可打点槽：进来了一件事都没做
            if (zero == applicable) return ProbeWitness.INERT;            // 应打点槽全 0：进来了但没做事
            if (zero > 0) return ProbeWitness.PARTIAL_INERT;              // 部分惰性：恒 0 的槽由 InertSlots 指名
            return ProbeWitness.PAIRED;                                    // 应打点槽全部 > 0
        }
        /// <summary>PARTIAL_INERT 时**指名**那些恒为 0 的**应打点**槽（英文小写槽名，逗号分隔；
        /// 非 PARTIAL_INERT 返回空串）。本模块不适用的槽**不出现**在名单里 ——
        
        public static string InertSlots(int slot)
        {
            if (Witness(slot) != ProbeWitness.PARTIAL_INERT) return "";
            long h = slotHit[slot], m = slotMiss[slot], f = slotFallback[slot];
            System.Text.StringBuilder sb = null;
            if (h <= 0L && !IsSlotNotApplicable(slot, 0)) sb = new System.Text.StringBuilder("hit");
            if (m <= 0L && !IsSlotNotApplicable(slot, 1)) { if (sb == null) sb = new System.Text.StringBuilder(); else sb.Append(','); sb.Append("miss"); }
            if (f <= 0L && !IsSlotNotApplicable(slot, 2)) { if (sb == null) sb = new System.Text.StringBuilder(); else sb.Append(','); sb.Append("fallback"); }
            return sb == null ? "" : sb.ToString();
        }
        /// <summary>slot 的第 k 个槽（0=hit 1=miss 2=fallback）是否被登记为「本模块不适用」。</summary>
        public static bool IsSlotNotApplicable(int slot, int k)
        {
            for (int i = 0; i < SlotNotApplicableRows.Length; i++)
                if (SlotNotApplicableRows[i] == slot && StringEquals(SlotNotApplicableNames[i], k)) return true;
            return false;
        }
        private static bool StringEquals(string name, int k)
        { return k == 0 ? string.Equals(name, "hit", StringComparison.Ordinal)
                 : k == 1 ? string.Equals(name, "miss", StringComparison.Ordinal)
                          : string.Equals(name, "fallback", StringComparison.Ordinal); }
        /// <summary>该槽「应打点」吗（= 不在「本模块不适用」表内）。诊断/夹具用。</summary>
        public static bool SlotApplicable(int slot, int k) { return !IsSlotNotApplicable(slot, k); }
        /// <summary>该槽「应打点」的个数（3 减不适用项）。诊断用。</summary>
        public static int ApplicableSlotCount(int slot)
        {
            int n = 0;
            for (int k = 0; k < 3; k++) if (!IsSlotNotApplicable(slot, k)) n++;
            return n;
        }
        public static bool WitnessInert(int slot) { return Witness(slot) == ProbeWitness.INERT; }

        
        
        /// 逐槽只发 h/m/f/b/e/mask/unpaired 七个键，**没有见证态、没有惰性槽名**，
        /// 而消费方（首行展示 / 逐条诊断 / 后续维护）只能从 e/h/m/f **自行重推**四态。
        /// 重推需要先知道每模块的「应打点槽集合」—— 那正是不适用表。
        /// ⇒ 表补齐了却没人把它读出来：**等于把答案算出来扔掉**。
        /// <para>⚠ 零分配纪律：返回**字符串字面量**（元数据里的 interned 串），
        
        ///   与 <see cref="CodeText"/>（ProbeReason）同款闭集映射，两条轴**各自独立不复用**。
        /// <para>⚠ 约定：四态名**逐字**对应 <see cref="ProbeWitness"/> 枚举，且与首行
        
        public static string WitnessText(ProbeWitness w)
        {
            switch (w)
            {
                case ProbeWitness.UNENTERED: return "UNENTERED";
                case ProbeWitness.PAIRED: return "PAIRED";
                case ProbeWitness.INERT: return "INERT";
                case ProbeWitness.PARTIAL_INERT: return "PARTIAL_INERT";
                default: return "?";
            }
        }

        // ---------- manifest 轴 ----------
        public static int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < Manifest.Length; i++)
                if (string.Equals(Manifest[i].Id, id, StringComparison.Ordinal)) return i;
            return -1;
        }
        public static int SlotOf(string id) { return IndexOf(id); }
        public static string SlotId(int slot) { return (uint)slot < (uint)Manifest.Length ? Manifest[slot].Id : "?"; }
        public static string ProofRef(int slot) { return (uint)slot < (uint)Manifest.Length ? Manifest[slot].ProofRef : "?"; }

        /// <summary>SIDEFX_MISMATCH 计数：manifest 未登记的模块数（首行必写）。
        /// SideFxOf() 每次未登记也 ++，二者是**两套独立计数**：前者是「这一局的清单缺几个」，
        /// 后者是「运行期撞到过几次未登记」。分开的理由是把静态缺口与动态偶发分开计数，
        /// 混成一个数时无法区分「表写漏了」与「有人调了非法 id」。</summary>
        public static long SideFxMismatch;
        public static long SideFxMismatchHits;

        
        /// 已登记但未判定 ⇒ 原样返回 UNKNOWN，**不改写成 PURE**。</summary>
        public static ProbeSideFx SideFxOf(string id)
        {
            int k = IndexOf(id);
            if (k < 0) { SideFxMismatchHits++; return ProbeSideFx.IMPURE; }
            return Manifest[k].SideFx;
        }
        /// <summary>首行用：对给定模块清单数未登记数。</summary>
        public static int CountSideFxMismatch(string[] ids)
        {
            if (ids == null) return 0;
            int n = 0;
            for (int i = 0; i < ids.Length; i++) if (IndexOf(ids[i]) < 0) n++;
            return n;
        }
        /// <summary>副作用轴判定入口：把副作用判定结论写回 manifest 行。
        /// 当前全部 manifest 行均为 UNKNOWN ⇒ 准入恒 0（安全）；判定结果写入后无需再改机制即可开闸。
        
        /// （实测：全 Source 文本搜索只命中它自己的定义与一处注释）。
        /// 因此当前 manifest 的 SideFx **无一 PURE** ⇒ <see cref="UnpairedReason"/> 恒在
        /// SideFx 闸返回 ⇒ <c>R_BLOCK_WITNESS_PARTIAL</c>（=10）分支**不可达**。
        /// 这是当前基线的**正确 fail-closed 读数**（没有 PURE 就没有任何准入），不是缺陷；
        /// 但那一码**不会**出现在 unpaired 字段里。本方法写入 PURE 后即变可达。
        /// ⇒ <see cref="WitnessSideFxReachable"/> 把这个事实做成**可测读数**，
        ///   而不只写在注释里（否则后续维护者只能靠再读一遍源码来发现）。</para></summary>
        public static void SetSideFx(int slot, ProbeSideFx fx)
        { if ((uint)slot < (uint)Manifest.Length) Manifest[slot].SideFx = fx; }
        /// <summary>见证类原因码（WITNESS_INERT / WITNESS_PARTIAL / WITNESS_NONE）在当前
        /// manifest 下**是否可达**：等价于「存在至少一行 SideFx == PURE」。
        /// 现状实测 = <b>false</b>（905 行：PURE=0 / IMPURE=903 / UNKNOWN=2；按源码字面量统计）⇒ 那三个码都不可达。</summary>
        public static bool WitnessSideFxReachable()
        {
            for (int i = 0; i < Manifest.Length; i++) if (Manifest[i].SideFx == ProbeSideFx.PURE) return true;
            return false;
        }
        /// <summary>首行用：manifest 里某个副作用判定的行数。</summary>
        public static int CountSideFx(ProbeSideFx fx)
        {
            int n = 0;
            for (int i = 0; i < Manifest.Length; i++) if (Manifest[i].SideFx == fx) n++;
            return n;
        }

        // ---------- 准入三条件 ----------
        /// <summary>准入 = manifest 已登记 ∧ 副作用轴 PURE ∧ 效果见证轴有配对。
        /// 任一不满足 ⇒ 窗口 A/B（默认档），JSONL 必带 unpaired_reason。</summary>
        public static ProbeReason UnpairedReason(int slot)
        {
            if ((uint)slot >= (uint)Manifest.Length) return ProbeReason.R_BLOCK_MANIFEST_MISSING;
            if (!MaskOn(slot)) return ProbeReason.R_AB_MASK_OFF;
            if (Manifest[slot].SideFx != ProbeSideFx.PURE) return ProbeReason.R_BLOCK_SIDEFX_NOT_PURE;
            ProbeWitness w = Witness(slot);
            if (w == ProbeWitness.INERT) return ProbeReason.R_BLOCK_WITNESS_INERT;
            // ★ PARTIAL_INERT 必须**显式**判掉。不能靠「默认落到 NONE」——
            //   那是 fail-open：部分惰性会被当成「无阻塞」，进而 Admitted()==true。
            
            //   下面这三行现在是**死码**，如实登记而不是让它冒充一个会触发的防护：
            //     ① UnpairedReason 先过 SideFx 闸（上一行）：SideFx != PURE 即返回
            //        R_BLOCK_SIDEFX_NOT_PURE，**根本走不到**见证分支；
            //     ② 全部 manifest 行的 SideFx **无一 PURE**（按源码字面量统计）：
            
            //     ③ SetSideFx 在模块外**零调用点**（实测：全 Source 文本搜索只命中
            //        它自己的定义与一处注释，无任何调用）。
            //   ⇒ 现状下 Admitted() 恒 false（这是**正确的 fail-closed 读数**，
            //     不是缺陷：没有 PURE 就没有任何准入）。但 R_BLOCK_WITNESS_PARTIAL
            //     这条码**不会**出现在 unpaired 字段里。
            //   ⇒ 一旦调 SetSideFx 把某行写成 PURE，本分支即刻变为可达。
            //   ⚠ 待定：是否把见证判定**提到** SideFx 闸之前，
            //     让 PARTIAL_INERT 在 SideFx 全 UNKNOWN 期间也能被观测到。
            //     此处**不改**判定顺序：那会改变 unpaired 的含义，
            
            if (w == ProbeWitness.PARTIAL_INERT) return ProbeReason.R_BLOCK_WITNESS_PARTIAL;
            if (w == ProbeWitness.UNENTERED) return ProbeReason.R_BLOCK_WITNESS_NONE;
            return ProbeReason.NONE;
        }
        public static bool Admitted(int slot) { return UnpairedReason(slot) == ProbeReason.NONE; }

        /// <summary>原因码 → grep 串（闭集、不漂）。自由文本另存 why。</summary>
        public static string CodeText(ProbeReason r)
        {
            switch (r)
            {
                case ProbeReason.R_BLOCK_GATE: return "R-BLOCK-GATE";
                case ProbeReason.R_BLOCK_MANIFEST_MISSING: return "R-BLOCK-MANIFEST-MISSING";
                case ProbeReason.R_BLOCK_SIDEFX_NOT_PURE: return "R-BLOCK-SIDEFX-NOT-PURE";
                case ProbeReason.R_BLOCK_WITNESS_INERT: return "R-BLOCK-WITNESS-INERT";
            case ProbeReason.R_BLOCK_WITNESS_PARTIAL: return "R-BLOCK-WITNESS-PARTIAL";
                case ProbeReason.R_BLOCK_WITNESS_NONE: return "R-BLOCK-WITNESS-NONE";
                case ProbeReason.R_BLOCK_ANCHOR_MISSING: return "R-BLOCK-ANCHOR-MISSING";
                case ProbeReason.R_BLOCK_ANCHOR_NOT_UNIQUE: return "R-BLOCK-ANCHOR-NOT-UNIQUE";
                case ProbeReason.R_AB_MASK_OFF: return "R-AB-MASK-OFF";
                case ProbeReason.R_SLOT_OUT_OF_RANGE: return "R-SLOT-OUT-OF-RANGE";
                default: return "NONE";
            }
        }

        // ---------- 编译期 / 加载期锚点自检 ----------
        // 两层，各管一件事：
        //   ① 编译期：Manifest[i].Anchor 由 nameof(...) 编译成常量串 ⇒ 锚点方法被改名或
        //      删除 ⇒ **csc 直接失败并指名那个名字**（CS0103/CS0117）。不可能静默过期。
        //   ② 加载期：名字在源里存在**不等于**在产物里唯一（同名重载）。这里数 DeclaredOnly
        //      的同名成员：0 个 ⇒ 不存在；>1 个 ⇒ 不唯一。两处都**抛**，绝不退化成记一条日志。
        public static bool AnchorChecked;
        public static int AnchorRows;

        private static bool selfCheckDone;

        /// <summary>静态构造里炸 —— 加载期自检允许的两种形态之一（另一种是模块初始化器）。
        /// 本仓 rsp 锁的是 net40 面，`[ModuleInitializer]` 编译期就报 CS0122（属性不可访问），
        /// 故取静态构造形态：任何一次触达 ModuleProbe 的静态成员（Gate.Block / 首行 / 任一计数入口）
        /// 都会先跑完本检查。**绝不**退化成「运行时记一条日志」。</summary>
        static ModuleProbe()
        {
            SelfCheck();
            // ★ 自检**全过**才置就位闩。抛之前闩恒 false ⇒ 各模块补丁体的计量调用
            
            //   加载期硬炸不受影响：本构造抛出的路径上一行都不执行。
            Probe.S2SlotsReady = true;
        }

        /// <summary>显式触发（幂等）：给夹具与后续阶段用，让自检不必等到第一次计数。</summary>
        public static void EnsureChecked() { if (!selfCheckDone) SelfCheck(); }

        // =====================================================================
        
        //
        // 机制：按 manifest 行**反射**取该行模块类型，逐方法读 IL，
        
        // 得出该模块「每槽插桩点数」。凡 **Entered>0（已插桩）** 而某槽插桩点数 = 0，
        // 该 (id, slot) **必须**在 SlotNotApplicable 表内；不在 ⇒ 加载期抛并指名。
        //
        // 为什么必须用「反射读 IL」而不是源码扫描：SelfCheck 跑在**加载期**，
        // 那时源码已不可得；且按文件名会漏（F01 的类型是 Core.cs 里的 S1D13700010），
        
        //
        
        //   （与全程序集扫描相比差约一个数量级）：
        //   扫「声明了 const int Slot」的 **47** 个类型、**831** 个方法（2026-10-21 实测）；
        
        //   ★ 实测耗时（PS 5.1 / .NET Framework 4.8，VS2022 Roslyn 4.14 产物，**warm** N=20）：
        //     本次自测 min **5.394** / median **5.828** / max **6.632** ms；
        //     另一次测量（较早状态，同条件自测）min 5.325 / median 6.321 / max 16.164 ms。
        //     ⇒ 这是「**几毫秒**」，不是「亚毫秒」。
        //   ⚠ 这是**时间**，**不是分配**：本项目未做 1 MB 校准（未采样 MonitoringTotalAllocatedMemorySize）。
        
        //   ⚠ 这是**乐观值**：OpCodeTable 与反射缓存已热。真游戏首次调用发生在 cctor 内（冷路径），
        //     只会更贵。⇒ 一次性加载期开销仍可接受，但**不是**「可以忽略」；
        //     若走全程序集 913 个方法会明显变慢，故**限定在有 const 的类型**。
        //
        // ⚠ 判据限定为「Entered 插桩点 > 0」：声明了 const int Slot 但**没有 Entered 调用点**的
        //   模块（实测 17 个）三槽全 0 是「还没插桩」的**预期**读数（见文件头），
        //   不是缺陷。把它们拉进来会让自检对每个未插桩模块都抛。
        
        //   原先读到的是两轮之和（=34）；现已改为**每次普查前清零** ⇒ 读数恒为**单轮值**。
        //   ★ 复核补记：原先只清 4 个，三个诊断计数器
        //   （UnknownOpcodes / UnreadableMethods / UnknownOperands）也一并纳入，
        //   其中 UnreadableMethods 是**唯一真会跨轮累积**的一个（Census* 单轮统计的唯一破口）。
        // =====================================================================
        private static Dictionary<short, OpCode> BuildOpCodeTable()
        {
            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            foreach (FieldInfo fi in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)fi.GetValue(null);
                map[oc.Value] = oc;      
            }
            return map;
        }

        
        /// 走 MethodBody.GetILAsByteArray()（本项目编译目标为 net40，GetILContent() 不存在）。
        /// token 用 Module.ResolveMethod 解析（比对解析后的**操作数**，不是比 IL 字节 ——
        /// token 重编号会让字节变而语义不变）。
        /// <para>★ **未知 opcode / 未知 operand 形态：记数并抛，不再静默放弃整方法**。
        /// 原实现是 <c>return;</c>（放弃本方法、不误判），代价是**普查可能数不全却看不出来**：
        /// 一个走步器漏解的方法 = 该模块的插桩点被少算 ⇒ 若少算到 0，那个「已插桩」的模块
        /// 会被 <c>if (c[0] &lt;= 0) continue;</c> 跳过 ⇒ census-skip 洞复活。
        /// 后续自审发现自写的走步器**同样漏解 2 个方法**（R03::TickPrefix / R08::ReturnHeld），
        /// 只是另一道文本检索检查恰好封住了。⇒ 走不完整就必须**指名**，让加载期抛，
        /// 而不是留一个「看起来扫过了」的计数。</para>
        
        ///   判据以实现真正保证的范围为准，不夸大。
        ///   <b>已覆盖</b>：未知 opcode（<c>TryGetValue</c> 失败）与未覆盖的 OperandType（<c>default</c> 分支当场抛）。
        
        ///   <b>仍未覆盖（已知边界，非漏修）</b>：<c>OperandType.InlineSwitch</c> 分支
        ///   <c>int cnt = BitConverter.ToInt32(il, i); i += 4 + 4 * cnt;</c> ——
        ///   若该处 <c>cnt</c> 取到垃圾值，算出的下一条指令位置会**跳过 <c>il.Length</c>**，
        ///   循环直接退出：<b>不抛、不计数、该方法后半段被少算</b>。
        ///   这与 census-skip 洞同一条通路（少算到 0 ⇒ 该模块看起来「未插桩」
        ///   ⇒ 被 <c>if (c[0] &lt;= 0) continue;</c> 跳过）。
        ///   <para>★ 此处<b>如实登记为已知边界</b>，而不是加一道新的抛，依据是：
        ///   普查走的是**本程序集自己编译出来的 IL**，<c>InlineSwitch</c> 的 <c>cnt</c>
        ///   是<b>编译器写死的字面常量</b>，没有任何外部输入能改它；唯一残留风险面
        ///   「走步器自身把 <c>i</c> 数错」属编译器与走步器同源缺陷，不构成运行期可触发路径。
        ///   为一条理论上的编译器缺陷新增加载期硬抛，代价（任何一版编译器抖动就让 mod 加载失败）
        ///   大于收益（堵一条不可触发路径）。</para>
        ///   ⚠ 若将来改编译目标 / 换 Roslyn 版本 / 引入第三方 IL 改写器，
        ///   **必须重新评估这一条** —— 那会把「编译器写死的常量」变成「来源不明的字节」，
        
        /// <para>⚠ <b>仍然静默跳过</b>的两种形态是**有理由**的，不属「走不动」：
        /// 取不到方法体（<c>catch</c>）与 <c>body == null</c>（abstract / PInvoke，
        /// 按定义不可能含插桩）。它们计入 <see cref="CensusUnreadableMethods"/> 供诊断，
        /// 但**不抛** —— 否则任何一个带 abstract 方法的类型都会让整个 mod 加载失败。
        /// ⇒ 「读不到」与「走不动」是**两件事**，这里只对后者抛。</para></summary>
        private static void WalkMethodForProbeCalls(Module mod, MethodBase mb, int[] c)
        {
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch { CensusUnreadableMethods++; return; }
            if (body == null) { CensusUnreadableMethods++; return; }   // abstract / PInvoke：不可能含插桩
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch { CensusUnreadableMethods++; return; }
            if (il == null) { CensusUnreadableMethods++; return; }
            Dictionary<short, OpCode> ops = OpCodeTable;
            int i = 0;
            while (i < il.Length)
            {
                int opStart = i;
                short code = il[i];
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length)
                    {
                        CensusUnknownOperands++;
                        throw new InvalidOperationException("RimLean 加载期普查失败：方法体在 IL 偏移 " + opStart
                            + " 处的双字节 opcode 操作数被截断（方法 "
                            + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::" + mb.Name + "）。");
                    }
                    code = unchecked((short)(0xFE00 | il[i + 1])); i += 2;
                }
                else i += 1;
                OpCode oc;
                
                if (!ops.TryGetValue(code, out oc))
                {
                    CensusUnknownOpcodes++;
                    throw new InvalidOperationException("RimLean 加载期普查失败：走不动方法体 —— "
                        + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::"
                        + mb.Name + " 在 IL 偏移 " + opStart + " 处出现**未知 opcode** 0x"
                        + code.ToString("X4") + "。本普查的插桩点数会因此**数不全**，"
                        + "而「数不全」会让某模块看起来「未插桩」而被跳过（census-skip 洞）。"
                        + "⇒ 宁可加载期抛错指名，也不留一个看起来扫过了的计数。"
                        + "修法：把该 opcode 补进 BuildOpCodeTable 的覆盖，或给 WalkMethodForProbeCalls "
                        + "补一条对应的 OperandType 分支。");
                }
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                    case OperandType.ShortInlineBrTarget:
                        i += 1; break;
                    case OperandType.InlineVar:
                        i += 2; break;
                    case OperandType.InlineI:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineType:
                        i += 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        i += 8; break;
                    case OperandType.ShortInlineR:
                        i += 4; break;
                    case OperandType.InlineSwitch:
                        {
                            if (i + 4 > il.Length)
                                throw new InvalidOperationException("RimLean 加载期普查失败：方法体 switch 操作数被截断（方法 "
                                    + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::" + mb.Name + "，偏移 " + opStart + "）。");
                            int cnt = BitConverter.ToInt32(il, i);
                            if (i + 4 + 4 * cnt > il.Length)
                                throw new InvalidOperationException("RimLean 加载期普查失败：方法体 switch 跳转表被截断（方法 "
                                    + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::" + mb.Name + "，偏移 " + opStart + "）。");
                            i += 4 + 4 * cnt; break;
                        }
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                        {
                            if (i + 4 > il.Length)
                                throw new InvalidOperationException("RimLean 加载期普查失败：方法体令牌操作数被截断（方法 "
                                    + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::" + mb.Name + "，偏移 " + opStart + "）。");
                            int tok = BitConverter.ToInt32(il, i);
                            MethodBase target = null;
                            try { target = mod.ResolveMethod(tok); } catch { target = null; }
                            if (target != null && target.DeclaringType != null
                                && target.DeclaringType.FullName == "RimLean.ModuleProbe")
                            {
                                if (target.Name == "Entered") c[0]++;
                                else if (target.Name == "Hit") c[1]++;
                                else if (target.Name == "Miss") c[2]++;
                                else if (target.Name == "Fallback") c[3]++;
                            }
                            i += 4; break;
                        }
                    default:
                        // ★ R4-6：与未知 opcode 同处理 —— **记数并抛**（指名方法）。
                        
                        // （新增枚举值、或本编译器生成了本走步器不认识的形态）。
                        // 静默 return 会让整个方法白扫，与上面的洞同型。
                        CensusUnknownOperands++;
                        throw new InvalidOperationException("RimLean 加载期普查失败：走不动方法体 —— "
                            + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::"
                            + mb.Name + " 在 IL 偏移 " + opStart + " 处出现**未覆盖的操作数形态** "
                            + oc.OperandType + "（opcode " + oc.Name + "）。本普查的插桩点数会因此数不全。"
                            + "⇒ 请给 WalkMethodForProbeCalls 的 switch 补一条该 OperandType 的分支。");
                }
                if (i > il.Length)
                    throw new InvalidOperationException("RimLean 加载期普查失败：方法体操作数越界（方法 "
                        + (mb.DeclaringType == null ? "<未知类型>" : mb.DeclaringType.FullName) + "::" + mb.Name
                        + "，偏移 " + opStart + "）。");
            }
        }

        private static Dictionary<short, OpCode> _opCodeTable;
        private static Dictionary<short, OpCode> OpCodeTable
        {
            get { if (_opCodeTable == null) _opCodeTable = BuildOpCodeTable(); return _opCodeTable; }
        }

        /// <summary>加载期普查扫过的「声明了 const int Slot」的 manifest 行数（单轮实测 = **47**，2026-10-21）。
        
        ///   三个 Census* 计数器原先**不做幂等复位** ⇒ <c>SelfCheck</c> 会被调**两次**
        ///   （静态构造一次 + 显式 <c>EnsureChecked()</c> 一次）⇒ 夹具里读到的是
        ///   <b>两轮之和</b>（=34）。现在 <c>SelfCheckSlotCensus</c> 进普查前**先清零**，
        ///   ⇒ 每次 <c>EnsureChecked()</c> 之后读到的都是**单轮值**（47/47/831/7，2026-10-21 现值），
        ///   连续调 N 次读数**不增长**（幂等）。判据 A3：连续 20 次仍 = 47/47/831/7（2026-10-21 现值）。</summary>
        public static int CensusTypesScanned;
        /// <summary>普查里 <b>Entered 插桩点 &gt; 0</b>（= 真已插桩）的模块数（单轮实测 = **47**，2026-10-21 现值）。
        /// 它恒等于 <see cref="CensusTypesScanned"/>。同 R4-3：已改为幂等复位。</summary>
        public static int CensusEnteredModules;
        /// <summary>加载期普查扫过的方法数（单轮实测 = **831**，2026-10-21 现值）。同 R4-3：已改为幂等复位。</summary>
        public static int CensusMethodsWalked;
        /// <summary>加载期普查识别出的「已插桩且某槽插桩点=0」的 (id, slot) 对数（单轮实测 = **7**，2026-10-21 现值）。
        /// 它应当**恒等于** SlotNotApplicable 表长（否则反向对账已抛，不会走到这里）。
        /// 同 R4-3：已改为幂等复位。</summary>
        public static int CensusZeroSlotPairs;
        /// <summary>★ 加载期普查**遇未知 opcode** 的次数。
        /// 正常状态 = **0**。非 0 ⇒ 走步器覆盖不全，插桩点数会数不全；
        /// 自此该情况**在普查当场抛错并指名方法**（不再静默放弃整方法），所以它恒为 0
        /// 或加载失败 —— 这个计数只用于「抛之前先 ++」与夹具诊断。</summary>
        public static int CensusUnknownOpcodes;
        /// <summary>★ 加载期普查**读不到方法体** 的方法数
        /// （取 body 抛异常 / body==null / IL 数组为 null）。
        /// ⚠ 这一类**不抛**：`body == null` 是 abstract / PInvoke 的**正常形态**，
        /// 按定义不可能含插桩。分类与 R4-6 分开登记：读不到 ≠ 走不动。</summary>
        public static int CensusUnreadableMethods;
        /// <summary>★ 加载期普查**遇未覆盖 OperandType** 的次数。
        /// 正常状态 = **0**；非 0 同 <see cref="CensusUnknownOpcodes"/>，自此当场抛错。</summary>
        public static int CensusUnknownOperands;

        /// <summary>加载期普查 + 反向对账（由 SelfCheck 调）。见上方机制说明。</summary>
        private static void SelfCheckSlotCensus()
        {
            if (SlotNotApplicableIds.Length != SlotNotApplicableRows.Length
                || SlotNotApplicableIds.Length != SlotNotApplicableNames.Length)
                throw new InvalidOperationException("RimLean 不适用表自检失败：Id 表 " + SlotNotApplicableIds.Length
                    + " 行 / 行号表 " + SlotNotApplicableRows.Length + " 行 / 槽名表 "
                    + SlotNotApplicableNames.Length + " 行（三表必须等长）");
            
            
            //   Entered 插桩点 > 0，也就是 `c[0] > 0` 那一支真正走到的行）。
            //   为什么需要它：普查循环开头有两处 `continue`（无 const / c[0]<=0），
            //   被跳过的行**根本不会进** CheckNotApplicableRegistered ⇒ 不适用表若有一条
            //   指向被跳过的行，表项指过去是**静默通过**（这是普查跳行造成的覆盖缺口）。
            //   普查结束后用它做一次「表 ⇒ 普查覆盖」的反向核对。
            bool[] censusCovered = new bool[Manifest.Length];
            
            //   之后读到的是**单轮值**，连续调 N 次不增长（判据：20 次仍 = 47/47/831/7，2026-10-21 实测值）。
            //   计数方式变更登记：旧注释写的是「读到两轮之和 = 34」，那是**已知缺陷**
            //   （已经多方确认），现改为单轮计数。生产路径只调一次，行为不变。
            CensusTypesScanned = 0;
            CensusEnteredModules = 0;
            CensusMethodsWalked = 0;
            CensusZeroSlotPairs = 0;
            
            //   为什么必须清：三个字段里 **CensusUnreadableMethods
            //   是唯一会跨轮累积的** —— 前两个 `++` 后当场抛（恒 0），而它在
            //   `catch` / `body == null` / `il == null` 三条「读不到」路径上 `++` 后**直接 return**。
            //   ⇒ 只要有一个例外，「Census* 是单轮值」这组读法就不自洽，下一个读它的人必然踩坑。
            //   ⚠ 约定写死：这三个是**诊断量**，不是普查结果量。
            //   **若将来要让它们跨轮累计，必须另起字段名，不得改这三个的语义。**
            CensusUnknownOpcodes = 0;
            CensusUnreadableMethods = 0;
            CensusUnknownOperands = 0;
            Module mod = typeof(ModuleProbe).Module;
            for (int i = 0; i < Manifest.Length; i++)
            {
                ManifestRow row = Manifest[i];
                if (row.Type == null) continue;            // 缺类型由锚点自检指名，不在这里抢
                // 「已插桩」的判据与 SlotConstIds 一致：模块自己声明了 const int Slot
                FieldInfo sf = row.Type.GetField("Slot", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (sf == null || !sf.IsLiteral || sf.FieldType != typeof(int)) continue;
                int[] c = new int[4];                      // Entered, Hit, Miss, Fallback
                MethodBase[] mbs;
                try
                {
                    mbs = row.Type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                }
                catch { continue; }
                for (int k = 0; k < mbs.Length; k++) { WalkMethodForProbeCalls(mod, mbs[k], c); CensusMethodsWalked++; }
                CensusTypesScanned++;
                // ⚠ 「有 const int Slot」与「已插桩」当前**恰好相等**（都 = 47，2026-10-21 实测），
                //   但判别式仍取 c[0]（Entered 插桩点数）而不是「有没有 const」——
                //   因为 const 是**声明**，插桩点是**事实**：将来若有模块先把 const 铺好、
                //   插桩后补（分两次提交），只有 c[0] 能正确区分「已插桩」与「待插桩」。
                if (c[0] <= 0) continue;                   // 未插桩 ⇒ 不判（三槽全 0 是预期读数）
                CensusEnteredModules++;
                censusCovered[i] = true;
                
                //   任一模块被登记为不适用的槽数必须 < 3。
                //   为什么必须这条：表是**排除分母**的机制，把三槽全登记 ⇒ 该模块
                //   Witness() 的 applicable==0 ⇒ 判据对它**无话可说**。旧注释写着
                //   「理论上不可达：三槽全不适用的模块见 SelfCheck」，而**那条规则当时不存在**；
                //   变异测试（删三计数器 + 三槽全登记）实测该分支可达且读 PAIRED。
                //   ⇒ 这里把「注释承诺的规则」**写成真的规则**：登记数 = 3 即抛并指名。
                //   ⚠ 判据取 < 3（而不是「至少 1 个应打点槽」以外更强的要求）：
                
                //     < 3 与现状一致 ⇒ 正常状态逐条通过，只有「三槽全登记」才抛（fail-closed）。
                CheckNotApplicableCountBelow3(i, row);
                // ★ 反向对账：已插桩（Entered>0）而某槽插桩点=0 ⇒ 必须在不适用表在册
                if (c[1] == 0) CensusZeroSlotPairs++;
                if (c[2] == 0) CensusZeroSlotPairs++;
                if (c[3] == 0) CensusZeroSlotPairs++;
                CheckNotApplicableRegistered(i, row, c, 1, "hit");
                CheckNotApplicableRegistered(i, row, c, 2, "miss");
                CheckNotApplicableRegistered(i, row, c, 3, "fallback");
            }
            // ★ **新不变量②**：不适用表的**每一项**都必须指向
            //   一个**普查覆盖的行**（该行有 const int Slot 且 Entered 插桩点 > 0）。
            //   漏洞原文：`if (c[0] <= 0) continue;` 让普查跳过的行完全不做对账，
            //   而 CheckNotApplicableRegistered 只在普查循环**内部**被调用
            //   ⇒ 表项指到普查外的行（无 const 的行、或已插桩但 Entered 点为 0 的行）时
            //   **静默通过**。这里在普查之后**独立**扫一遍全表，闭掉那个洞。
            for (int t = 0; t < SlotNotApplicableIds.Length; t++)
            {
                int row = SlotNotApplicableRows[t];
                string id = SlotNotApplicableIds[t];
                string name = SlotNotApplicableNames[t];
                if (row < 0 || row >= Manifest.Length)
                    throw new InvalidOperationException("RimLean 不适用表自检失败：" + id + "." + name
                        + " 登记的行号是 " + row + "，越界（manifest 共 " + Manifest.Length + " 行）");
                // 表项自称的 Id 必须真的等于该行的 Id（防表与 manifest 脱节，指名）
                if (!string.Equals(Manifest[row].Id, id, StringComparison.Ordinal))
                    throw new InvalidOperationException("RimLean 不适用表自检失败：" + id + "." + name
                        + " 登记的行号是 " + row + "，但该行实际是 \"" + Manifest[row].Id
                        + "\" ⇒ 表与 manifest 已脱节（删行/插行/重排），请同步改行号");
                if (!censusCovered[row])
                    throw new InvalidOperationException("RimLean 不适用表普查覆盖自检失败：" + id + "." + name
                        + " 指向 manifest 第 " + row + " 行（类型 " + Manifest[row].Type.FullName
                        + "），但该行**没有被加载期普查覆盖**（普查只判「声明了 const int Slot"
                        + " 且 Entered 插桩点 > 0」的行）⇒ 该表项**从未参与过反向对账**："
                        + "CheckNotApplicableRegistered 只在普查循环内被调用，普查跳过该行时"
                        + "两个方向都不检查，表项指过去是**静默通过**。"
                        + "这是普查跳行造成的覆盖缺口。请二选一：① 若该模块真的已插桩 ⇒ "
                        + "先给它补上 Entered 插桩点（普查会覆盖它）；② 若它未插桩 ⇒ "
                        + "把这条表项删掉（未插桩模块三槽全 0 是**预期**读数，不需要登记）。");
            }
        }

        
        /// 任一模块被登记为「本模块不适用」的槽数必须 &lt; 3，否则加载期抛并指名。
        /// <para>为什么这条不变量是必需的（不是锦上添花）：「不适用」表的作用是**把槽移出
        /// PAIRED 的分母**。三槽全被移出 ⇒ 分母为 0 ⇒ <c>Witness()</c> 没有任何可判的槽，
        /// 只能靠一个兜底分支给读数，而 旧版那个兜底分支写的是 <c>return PAIRED</c>。
        /// 变异测试证明它可达：M02 三计数器插桩换成空块（只留 Entered）+ 三槽全登记
        /// ⇒ SelfCheck 两个方向都不抛、运行期读 PAIRED —— <b>fail-open，且失败方向危险</b>。
        /// ⇒ 本条把 旧注释里承诺过、却没有实现的规则**写成真的规则**；
        ///   <c>Witness()</c> 里的兜底分支同时改成 INERT作为第二道防线。
        /// <para>判据：登记数 == 3 即抛（&gt;3 不可能，只登记 3 个槽名）。</summary>
        private static void CheckNotApplicableCountBelow3(int row, ManifestRow r)
        {
            int n = 0;
            for (int t = 0; t < SlotNotApplicableIds.Length; t++)
            {
                if (SlotNotApplicableRows[t] != row) continue;
                if (!string.Equals(SlotNotApplicableIds[t], r.Id, StringComparison.Ordinal)) continue;
                n++;
            }
            if (n >= 3)
                throw new InvalidOperationException("RimLean 不适用表完备性自检失败：manifest 第 " + row
                    + " 行的 " + r.Id + "（类型 " + r.Type.FullName + "）把 **hit / miss / fallback "
                    + "三个槽全部**登记为「本模块不适用」⇒ PAIRED 的分母变成 0，"
                    + "Witness() 对它没有任何可判的槽。这会让一个「Entered 插桩点 > 0、"
                    + "但三个计数器插桩点全为 0」的模块（即**只插了 Entered、什么都没做**）"
                    + "读出 **PAIRED** —— 把「没做事」读成「做了事」，方向是危险的那一侧"
                    + "（与历史上空补丁骗过多轮审查的先例同型）。"
                    + "请二选一：① 若该模块确实做了事 ⇒ 把三处计数器插桩补回来，"
                    + "并把这三条登记删掉（表已过期，自检会指出来）；"
                    + "② 若该槽是设计上不存在的分支 ⇒ 它**至多只能有一条**这样的登记，"
                    + "另两个槽必须留在分母里。");
        }

        
        /// 方向二（同一机制的另一半）：**已登记**不适用却**有**插桩点 ⇒ 表已过期/写错，也抛。</summary>
        private static void CheckNotApplicableRegistered(int row, ManifestRow r, int[] c, int k, string slotName)
        {
            bool registered = false;
            for (int i = 0; i < SlotNotApplicableIds.Length; i++)
            {
                if (!string.Equals(SlotNotApplicableIds[i], r.Id, StringComparison.Ordinal)) continue;
                if (!string.Equals(SlotNotApplicableNames[i], slotName, StringComparison.Ordinal)) continue;
                // 该行必须真的指向这一行 manifest（行号对账，防表与 manifest 脱节）
                if (SlotNotApplicableRows[i] != row)
                    throw new InvalidOperationException("RimLean 不适用表自检失败：" + r.Id + "." + slotName
                        + " 登记的行号是 " + SlotNotApplicableRows[i] + "，但它对应 manifest 第 " + row
                        + " 行（" + r.Id + "）⇒ 表与 manifest 已脱节（删行/插行/重排），请同步改行号");
                registered = true;
                break;
            }
            if (c[k] > 0)
            {
                if (registered)
                    throw new InvalidOperationException("RimLean 不适用表自检失败：" + r.Id + "." + slotName
                        + " 被登记为「本模块不适用」，但该模块类型 " + r.Type.FullName
                        + " 里**有 " + c[k] + " 个** ModuleProbe." + Capitalize(slotName)
                        + " 插桩点 ⇒ 表已过期/写错。若该槽现在确实插了桩，请把它从"
                        + "SlotNotApplicable 表移除（PAIRED 分母要把它算回去）。");
                return;
            }
            if (!registered)
                throw new InvalidOperationException("RimLean 不适用表完备性自检失败：manifest 第 " + row
                    + " 行的 " + r.Id + "（类型 " + r.Type.FullName + "）**已插桩**（Entered 插桩点 "
                    + c[0] + " 个）而 **" + slotName + " 槽插桩点为 0**，但它**不在**「本模块不适用」表里"
                    + "（SlotNotApplicableIds）⇒ 该槽被 PAIRED 的分母排除，恒 0 读不出 PARTIAL_INERT："
                    + "这是**假 PAIRED**（fail-open），真惰性会被静默放过。"
                    + "请二选一：① 若该槽是设计上不存在的分支 ⇒ 把它登记进"
                    + "SlotNotApplicableIds/Rows/Names；② 若该槽本应有插桩点 ⇒ 把插桩补回模块。");
        }
        private static string Capitalize(string s)
        { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>锚点自检。生产路径由模块初始化器调用；测试可显式再调一次（幂等）。
        /// 抛 InvalidOperationException，消息里**指名那个方法名**（不写行号）。</summary>
        public static void SelfCheck()
        {
            //   槽位按下标映射，删掉中间一行会让其后所有槽整体前移一位。
            //   原版 SelfCheck 只查 Type/锚点，对行数漂移**完全静默**，计数全部错位。
            //   现在行数不符直接抛，并把两个数与差值一起指名。
            if (Manifest.Length != ManifestRows)
                throw new InvalidOperationException("RimLean manifest 行数自检失败：实测 "
                    + Manifest.Length + " 行，表内声明值 ManifestRows=" + ManifestRows
                    + "（差 " + (Manifest.Length - ManifestRows)
                    + "）。槽下标与掩码位按行号映射，行数漂移即错位，必须先修表再跑。");
            // ★ 2026-10-12 新增：行数**不得超过槽位数**。这一条堵的是缺陷二的根：
            //   写槽位方法（Hit/Miss/Fallback/BlockSlot/Entered）在 slot >= Slots 时只做
            //   `SlotOutOfRange++; return;` —— 不抛、不指名 Id、读数直接消失，而 SlotOutOfRange
            //   只是个总数，谁也看不出是哪个模块被吞掉 ⇒ 模块越多、轴越静默。
            //   旧 Slots=64 时这条恒真（53 行），所以没人发现；补登 M09/M10/R21 后是 56 行，
            //   仍远低于 128。真正的作用是**给未来加模块的人**：超了就在加载期抛并指名两个数。
            if (Manifest.Length > Slots)
                throw new InvalidOperationException("RimLean 槽位数自检失败：manifest 实测 "
                    + Manifest.Length + " 行，但 Slots=" + Slots
                    + "，超出 " + (Manifest.Length - Slots) + " 行 ⇒ 越界行的 Hit/Miss/Fallback/"
                    + "BlockSlot/Entered 会被静默丢弃（只多一个 SlotOutOfRange 总数，指不出是哪个模块）。"
                    + "请把 Slots 抬到覆盖 manifest 行数，并同步加宽 DefaultMask 的对应位。");
            // ★ F4 / B0-21②：**Id 唯一**。误抄同 Id ⇒ 同一模块占两行，
            //   而 IndexOf/SlotOf 采用 first-wins ⇒ 后一行**永不可达**。
            for (int u = 0; u < Manifest.Length; u++)
            {
                string uid = Manifest[u].Id;
                if (string.IsNullOrEmpty(uid))
                    throw new InvalidOperationException("RimLean manifest 自检失败：第 " + u + " 行 Id 为空");
                for (int w = 0; w < u; w++)
                    if (string.Equals(Manifest[w].Id, uid, StringComparison.Ordinal))
                        throw new InvalidOperationException("RimLean manifest 自检失败：Id 重复 —— \""
                            + uid + "\" 同时出现在第 " + w + " 行与第 " + u
                            + " 行（IndexOf 为 first-wins ⇒ 后一行永不可达）");
            }
            // ★ B1：槽常量交叉核对。各模块用 `const int Slot` 直调计量轴，好处是没有静态
            //   初始化顺序问题；**代价**是 manifest 一旦删行/插行/重排，模块里的 const 就与
            //   manifest 行号脱节。这里逐条核对并指名报错，是 const 方案成立的前提，不是可选加固。
            if (SlotConstIds.Length != SlotConstRows.Length)
                throw new InvalidOperationException("RimLean 槽常量表自检失败：Id 表 " + SlotConstIds.Length
                    + " 行 vs 行号表 " + SlotConstRows.Length + " 行");
            for (int c = 0; c < SlotConstIds.Length; c++)
            {
                int row = SlotConstRows[c];
                string want = SlotConstIds[c];
                if (row < 0 || row >= Manifest.Length)
                    throw new InvalidOperationException("RimLean 槽常量自检失败：\"" + want
                        + "\" 声明的行号 " + row + " 越界（manifest 共 " + Manifest.Length + " 行）");
                if (!string.Equals(Manifest[row].Id, want, StringComparison.Ordinal))
                    throw new InvalidOperationException("RimLean 槽常量自检失败：\"" + want
                        + "\" 声明在 manifest 第 " + row + " 行，但该行实际是 \""
                        + Manifest[row].Id + "\" ⇒ manifest 已被删行/插行/重排，模块里的 "
                        + "const int Slot 必须同步改，否则计数会静默归属到别的模块");
            }
            // ★ B1 自曝修正：上面那段只校验**中央表 vs manifest**，碰不到各模块里那份
            //   const int Slot —— 而真正被调用点读的是**模块那份**。两份是两个副本，只查一份
            //   等于没查（实测：把 M04 的 const 从 3 改成 4，自检照样放过，entered 照样推进，
            //   只是全部记到 M05 名下 ⇒ 计数静默归属错模块）。
            //   ⇒ 这里反射读回每个已插桩模块**自己的 Slot 字段**（const 是 literal 字段，
            //   反射读到的是编译进该程序集的烙值），三方对账：模块 const == 中央表 == manifest 行。
            // ★ B2：零挂载表与已插桩表**双向对账**。上一轮只查「中央表 vs manifest」，
            //   就漏掉了「模块文件自己声明了什么」这一层；B1 已用它自己的 Slot 常量踩过一次坑
            //   （注释里那段「照抄转述」的记录）。这里两处都查：
            //   ① NoCallPointIds 里的模块必须声明 `public const bool ProbeNoCallPoint = true;`
            //      且**不得**再有 `Slot` 字段（有 ⇒ 有人后来给它加了调用点却没把它移出本表，
            //      那时 entered 会静默归属到别的槽）。
            //   ② NoCallPointIds 与 SlotConstIds **不得**有交集（一个模块不能同时两说）。
            for (int c = 0; c < NoCallPointIds.Length; c++)
            {
                int row = NoCallPointRows[c];
                string want = NoCallPointIds[c];
                if (NoCallPointIds.Length != NoCallPointRows.Length)
                    throw new InvalidOperationException("RimLean 零挂载表自检失败：Id 表 " + NoCallPointIds.Length
                        + " 行 vs 行号表 " + NoCallPointRows.Length + " 行");
                if (row < 0 || row >= Manifest.Length)
                    throw new InvalidOperationException("RimLean 零挂载表自检失败：\"" + want
                        + "\" 声明的行号 " + row + " 越界（manifest 共 " + Manifest.Length + " 行）");
                if (!string.Equals(Manifest[row].Id, want, StringComparison.Ordinal))
                    throw new InvalidOperationException("RimLean 零挂载表自检失败：\"" + want
                        + "\" 声明在 manifest 第 " + row + " 行，但该行实际是 \""
                        + Manifest[row].Id + "\" ⇒ manifest 已被删行/插行/重排");
                for (int q = 0; q < SlotConstIds.Length; q++)
                    if (string.Equals(SlotConstIds[q], want, StringComparison.Ordinal))
                        throw new InvalidOperationException("RimLean 插桩表自检失败：\"" + want
                            + "\" 同时出现在 SlotConstIds（已插桩）与 NoCallPointIds（零挂载）里 —— "
                            + "两种声明互斥，必须二选一");
                Type t0 = Manifest[row].Type;
                FieldInfo f0 = t0.GetField("ProbeNoCallPoint", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                if (f0 == null || !f0.IsLiteral || f0.FieldType != typeof(bool))
                    throw new InvalidOperationException("RimLean 零挂载表自检失败：" + want
                        + " 被登记为「没有每调用点」，但 " + t0.FullName
                        + " 里没有 public const bool ProbeNoCallPoint（漏写，或写成了非 const）");
                if (!(bool)f0.GetRawConstantValue())
                    throw new InvalidOperationException("RimLean 零挂载表自检失败：" + want
                        + ".ProbeNoCallPoint 的烙值 = false，与中央表的「零挂载」声明矛盾");
                //   若只看「有个叫 Slot 的字段」（不限 constness / 不限类型），而闸只认 `const int Slot` ⇒ 两个集合不等 ⇒
                //   出现「闸看不见 + 装载期抛」的**不对称盲区**（闸绿 + 编译绿 + 装载期抛）。
                //   收窄到 `const int` 之后：运行时的敏感面与闸**完全对齐**（闸覆盖面 ≥ 运行时覆盖面）；
                //   且**不削弱**本检查要防的失效 —— 有人给零挂载模块加了调用点，那必然是
                //   `const int Slot`（插桩必须是编译期常量）⇒ 仍被逮住。
                //   错误文案「…与 private const int Slot…」也正好与收窄后的判据一致。
                FieldInfo fz = t0.GetField("Slot", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (fz != null && fz.IsLiteral && fz.FieldType == typeof(int))
                    throw new InvalidOperationException("RimLean 零挂载表自检失败：" + want
                        + " 同时声明了 ProbeNoCallPoint=true 与 private const int Slot —— "
                        + "若它现在确实有了调用点，请把它从 NoCallPointIds 移到 SlotConstIds 并改行号");
            }
            for (int c = 0; c < SlotConstIds.Length; c++)
            {
                string id2 = SlotConstIds[c];
                Type t2 = Manifest[SlotConstRows[c]].Type;
                FieldInfo f = t2.GetField("Slot", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (f == null)
                    throw new InvalidOperationException("RimLean 槽常量自检失败：" + id2
                        + " 在中央表登记为已插桩，但 " + t2.FullName
                        + " 里没有 private const int Slot 字段（要么漏写，要么写成了非 const ——"
                        + "非 const 会在该模块的静态构造里触达 ModuleProbe，自检失败时会把补丁体一起拖垮）");
                if (!f.IsLiteral || f.FieldType != typeof(int))
                    throw new InvalidOperationException("RimLean 槽常量自检失败：" + id2 + ".Slot 必须是 const int，实测 "
                        + (f.IsLiteral ? "literal" : "非 literal") + " / " + f.FieldType.FullName);
                // ★ 反向检查 —— 已插桩表里的模块**不得**同时自称零挂载。
                FieldInfo g = t2.GetField("ProbeNoCallPoint", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                if (g != null)
                    throw new InvalidOperationException("RimLean 插桩表自检失败：" + id2
                        + " 已登记为「已插桩」（manifest 第 " + SlotConstRows[c] + " 行）却仍声明 "
                        + "ProbeNoCallPoint=true —— 两处声明互斥，调用面到底有没有请先定下来");
                int baked = (int)f.GetRawConstantValue();
                if (baked != SlotConstRows[c] ||
                    !string.Equals(Manifest[baked].Id, id2, StringComparison.Ordinal))
                    throw new InvalidOperationException("RimLean 槽常量自检失败：" + t2.FullName
                        + ".Slot 的烙值 = " + baked + "，中央表写的是 " + SlotConstRows[c]
                        + "（该行 Id=" + (baked >= 0 && baked < Manifest.Length ? Manifest[baked].Id : "<越界>")
                        + "）⇒ 模块里的 const 与中央表/manifest 脱节，计数会静默归属到别的模块");
            }
            
            //   已查方向：表里有的必须真有 Slot、且烙值对得上；缺的是**反方向**：「模块 ⇒ 表」。
            
            //   `const int Slot = 7` + Entered 插桩，却不在表内 ⇒ 上面的循环遍历不到它
            //   ⇒ 把 7 改成任何别的值，SelfCheck **一声不吭**，计数静默归属到别的模块。
            //   上面的双向对账只用在 NoCallPointIds，却没把同一逻辑用在 SlotConstIds 方向
            //   （自身原则被单侧应用）。这里把那一半补上。
            //   判据：**遍历 manifest 全部行**，凡该行对应模块类型声明了 `const int Slot`
            //   而不在 SlotConstIds 内 ⇒ 加载期抛并**指名**（Id + 行号 + 类型全名）。
            //   ⚠ 判据是「模块文件声明了什么」，不是「有没有 Entered 插桩」——
            //   有 const 就意味着调用点会调 ModuleProbe.Entered(Slot)，两者必须成对出现。
            // ⚠⚠ 判据**必须限定为 literal 且类型为 int**，不能只看「有个叫 Slot 的字段」。
            //   第一版写成 `GetField("Slot") != null` 立刻误报：R20 有
            //   「主核私有可重用单槽」业务字段，与计量轴**毫无关系**；N8 也有
            //   SlotUsesOutdoorTemperature / SlotSnowRate 一族同理。
            //   ⇒ 只认「const int」这一种形状：**它是编译期常量、就是 manifest 行号**，
            //   既不能当编译期槽常量（会拖垮静态初始化），也不构成漂移风险。
            for (int i = 0; i < Manifest.Length; i++)
            {
                ManifestRow rc = Manifest[i];
                if (rc.Type == null) continue;              // 缺类型由下面的锚点自检指名，不在此处重复报告
                FieldInfo sf = rc.Type.GetField("Slot", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (sf == null) continue;                   // 没有名为 Slot 的字段 ⇒ 本就不该在表内
                if (!sf.IsLiteral || sf.FieldType != typeof(int)) continue;  // ★ 不是 const int ⇒ 不归本检查管
                // 走到这里 = 该模块**自己声明了** const int Slot ⇒ 必须在中央表在册。
                bool registered = false;
                for (int q = 0; q < SlotConstIds.Length; q++)
                    if (string.Equals(SlotConstIds[q], rc.Id, StringComparison.Ordinal)) { registered = true; break; }
                if (!registered)
                    throw new InvalidOperationException("RimLean 槽常量完备性自检失败：manifest 第 " + i
                        + " 行的 " + rc.Id + "（类型 " + rc.Type.FullName + "）自己声明了 "
                        + "private const int Slot（烙值=" + Convert.ToString(sf.GetRawConstantValue())
                        + "），但 **不在 SlotConstIds 里** ⇒ const 漂移对它**不设防**："
                        + "把该值改成任何别的数字，SelfCheck 都不会报错，计数会静默归属到别的模块。"
                        + "请把它补进 SlotConstIds/SlotConstRows（行号必须等于 " + i + "）。");
            }
            
            //   与上面的 SlotConstIds 反向对账**同源、同机制、另一种用法**：
            //   那里是「模块声明了 const int Slot 却不在中央表」；这里是
            //   「模块**已插桩**（Entered>0）而某槽**插桩点为 0** 却不在这张表里」。
            //   缺了它，一个真惰性的槽（某分支被误删）会被静默放过，
            //   而 PAIRED 的分母只算应打点槽 ⇒ 假 PAIRED（fail-open）。
            SelfCheckSlotCensus();
            for (int i = 0; i < Manifest.Length; i++)
            {
                ManifestRow r = Manifest[i];
                if (r.Type == null)
                    throw new InvalidOperationException("RimLean 锚点自检失败：manifest 行 " + i + " 没有类型");
                MemberInfo[] ms = r.Type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                int n = 0;
                for (int k = 0; k < ms.Length; k++) if (ms[k].Name == r.Anchor) n++;
                if (n == 0)
                    throw new InvalidOperationException("RimLean 锚点自检失败：" + r.ProofRef
                        + " 在产物里不存在（manifest 行 " + i + "，code=" + CodeText(ProbeReason.R_BLOCK_ANCHOR_MISSING) + "）");
                if (n > 1)
                    throw new InvalidOperationException("RimLean 锚点自检失败：" + r.ProofRef
                        + " 在产物里不唯一（" + n + " 个同名成员，manifest 行 " + i
                        + "，code=" + CodeText(ProbeReason.R_BLOCK_ANCHOR_NOT_UNIQUE) + "）");
            }
            AnchorChecked = true;
            AnchorRows = Manifest.Length;
            selfCheckDone = true;
        }

        // ---------- 降级事件：按键去重（不是限流） ----------
        // 键 = (site, module, detail)。第二次起**只 n++**，不新增行 ⇒ 同键重复 3600 次 = 1 行。
        
        // （不拼复合键串；`site + module + detail` 的每次拼接都会分配，那是逐次成本）。
        private static readonly string[] evSite = new string[EvCap];
        private static readonly string[] evModule = new string[EvCap];
        private static readonly string[] evDetail = new string[EvCap];
        private static readonly ProbeReason[] evCode = new ProbeReason[EvCap];
        private static readonly long[] evCount = new long[EvCap];
        private static int evRows;
        public static long EvDedupHits, EvDedupMisses, EvTableFull;

        
        public static void NoteBlock(string module, string detail)
        { NoteEvent(SiteGateBlock, module, ProbeReason.R_BLOCK_GATE, detail); }

        public static void NoteEvent(string site, string module, ProbeReason code, string detail)
        {
            string d = detail ?? "";
            for (int i = 0; i < evRows; i++)
                if (string.Equals(evSite[i], site, StringComparison.Ordinal)
                    && string.Equals(evModule[i], module, StringComparison.Ordinal)
                    && string.Equals(evDetail[i], d, StringComparison.Ordinal))
                { evCount[i]++; EvDedupHits++; return; }
            EvDedupMisses++;
            if (evRows >= EvCap) { EvTableFull++; return; }
            evSite[evRows] = site; evModule[evRows] = module; evDetail[evRows] = d;
            evCode[evRows] = code; evCount[evRows] = 1L; evRows++;
        }

        public static int EvRows { get { return evRows; } }
        public static long EvCount(int i) { return (uint)i < (uint)evRows ? evCount[i] : 0L; }
        public static string EvCode(int i) { return (uint)i < (uint)evRows ? CodeText(evCode[i]) : "?"; }
        public static string EvDetail(int i) { return (uint)i < (uint)evRows ? evDetail[i] : "?"; }

        /// <summary>把去重表序列化成 JSONL 事件行，追加进 d[pos..cap]。
        /// ★ 事件行进**独立块**，与帧行不同的预算：帧行仍是 LineChars=512 的 10 键行，
        ///   事件块只在会话收尾（CloseCollect/Rotate/Shutdown）写一次，因此
        ///   「同键 3600 次 = 1 行、n=3600」与 flush 纪元**无关**。
        /// ⚠ 代价：进程崩溃会丢未收尾的事件块（已知限制，不是疏漏）。
        /// ⚠ 数字全部走既有 PutLit/PutInt/PutLong 手写 itoa —— .NET Framework 的
        ///   StringBuilder.Append(int) 会逐次分配。
        /// ★ **返回增量**（本次实际写入的字符数），**不是**结束位置。
        ///   契约：`返回 (写完后的 pos - 传入的 pos)`；调用点直接 `s2len += 返回值`。
        
        ///   而上面这句注释写的是「返回写入的字符数」——<b>注释承诺的契约与实现不符</b>。
        ///   调用点（Probe.CloseCollect）按增量用 ⇒ <c>s2len += evn</c> 变成 <c>s2len += s2len</c> 翻倍。
        ///   一级后果：收尾把 ring 的陈旧残留当正文写出 ⇒ 重复 tick + 断头行 + NUL 填充；
        ///   二级后果：<c>2 * s2len &gt; RingChars</c> ⇒ TextWriter.Write 抛异常 ⇒ 整批帧行消失。
        ///   现在**实现与注释同一含义**（都叫「增量」），调用点不会再误读。</para></summary>
        public static int BuildEventBlock(char[] d, int pos, int cap)
        {
            int start = pos;                 
            for (int i = 0; i < evRows; i++)
            {
                if (pos + EvLineChars > cap) { EvTruncated++; break; }
                pos = Probe.PutLit(d, pos, "{\"k\":\"ev\",\"site\":\"");
                pos = Probe.PutEsc(d, pos, evSite[i], 64);
                pos = Probe.PutLit(d, pos, "\",\"module\":\"");
                pos = Probe.PutEsc(d, pos, evModule[i], 32);
                pos = Probe.PutLit(d, pos, "\",\"code\":\"");
                pos = Probe.PutLit(d, pos, CodeText(evCode[i]));
                pos = Probe.PutLit(d, pos, "\",\"why\":\"");
                pos = Probe.PutEsc(d, pos, evDetail[i], WhyMax);
                pos = Probe.PutLit(d, pos, "\",\"n\":");
                pos = Probe.PutLong(d, pos, evCount[i]);
                pos = Probe.PutLit(d, pos, "}\n");
            }
            return pos - start;               
        }
        public static long EvTruncated;

        /// <summary>事件块写出后清空去重表（下一个收集纪元从零开始）。</summary>
        public static void ResetEvents() { evRows = 0; EvTruncated = 0; EvDedupHits = 0; EvDedupMisses = 0; EvTableFull = 0; }

        /// <summary>诊断面：槽读数（h/m/f/b/e 每槽一串），可放进首行。
        
        /// <list type="bullet">
        /// <item><c>"w"</c> = <see cref="Witness"/>(i) 的**四态码**（UNENTERED / INERT /
        ///   PARTIAL_INERT / PAIRED），经 <see cref="WitnessText"/> 映射。
        ///   原来只有 h/m/f/b/e/mask/unpaired 七个键，**见证态在产物里没有直接答案** ——
        ///   而「哪个模块的哪个槽没做事」正是本项目存在的全部理由。</item>
        /// <item><c>"iv"</c> = <see cref="InertSlots"/>(i)（惰性槽名，逗号分隔）。
        ///   **仅 PARTIAL_INERT 非空**（该方法的契约），其余态一律 <c>""</c>。
        
        ///   此前**从不进产物**。</item>
        /// </list></para>
        /// <para>⚠ <b>零分配纪律</b>：本方法走首行**已有的** StringBuilder 路径，
        ///   只 Append 字符串**字面量**与 <see cref="InertSlots"/> 返回的串。
        
        ///   ⚠ 但 <see cref="InertSlots"/> 内部在 PARTIAL_INERT 时会 new StringBuilder
        ///   —— 那是本就存在的分配，且只在**首行一次性**写出（非逐帧）发生；
        ///   没有新增逐帧分配。</para>
        
        ///   SideFx 轴**无一 PURE** ⇒ 恒为 R-BLOCK-SIDEFX-NOT-PURE，**零信息量**；
        ///   且它把 SideFx 轴与见证轴挤进一个标量，违反文件头「四条轴各自独立、互不复用」。
        ///   ⇒ 见证态走**自己的键**。</para></summary>
        public static void AppendSlotReadings(System.Text.StringBuilder sb)
        {
            sb.Append('{');
            for (int i = 0; i < Manifest.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(Manifest[i].Id).Append("\":{\"h\":").Append(slotHit[i])
                  .Append(",\"m\":").Append(slotMiss[i])
                  .Append(",\"f\":").Append(slotFallback[i])
                  .Append(",\"b\":").Append(slotBlock[i])
                  .Append(",\"e\":").Append(slotEntered[i])
                  .Append(",\"mask\":").Append(MaskBit(i) ? 1 : 0)
                  .Append(",\"unpaired\":\"").Append(CodeText(UnpairedReason(i))).Append('"')
                  // ★ 见证态四态码（字面量，零分配）
                  .Append(",\"w\":\"").Append(WitnessText(Witness(i))).Append('"')
                  // ★ 惰性槽名（仅 PARTIAL_INERT 非空）
                  .Append(",\"iv\":\"").Append(InertSlots(i)).Append('"')
                  .Append('}');
            }
            sb.Append('}');
        }

        
        /// <summary>16 个 hex 位、前导 0 保留（只为对齐、便于 grep）。
        /// ★ **返回结束位置**（与 PutLit/PutLong/PutEsc 一致，便于直接串联），**不是**增量。</summary>
        public static int PutMaskHex(char[] d, int pos, ulong v)
        {
            const string Hex = "0123456789abcdef";
            for (int s = 60; s >= 0; s -= 4) d[pos++] = Hex[(int)((v >> s) & 0xFUL)];
            return pos;
        }
    }
}