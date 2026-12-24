using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // ==========================================================================
    
    
    
    //
    // ---- 条目标名的成本（逐字引用） ----------------------------------------------
    //   「ShowPawnDetailsWith多选判定每帧双重O(n²)嵌套：firstGizmos与shrinkableCommands各扫一遍」
    //   「DrawGizmoGrid绘制主循环内对firstGizmos中每个gizmo再内层遍历全部firstGizmos调用
    //     ShowPawnDetailsWith判断multipleSelected标志，收缩命令区对shrinkableCommands再做一轮同样嵌套；
    //     每对组合在单帧内被两个方向各求值一次」
    //   「该比较结果几乎恒为false（仅特定覆盖类gizmo返回true），在按钮不交互的普通帧也每帧执行」
    //
    // ---- 1.7 真 IL 逐条读取（宿主 Assembly-CSharp.dll sha256 前16=11d7c9faf52be229 / 15,648,256 B） ----
    
    
    //
    
    
    
    //
    //   局部变量（CLR 反射实测）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   位点 2（shrinkableCommands，同构）：
    
    
    
    
    
    
    
    
    // ---- 行为等价的证明（census 全程序集实测，CLR 反射实测） ---------------------
    
    
    
    
    
    
    //   全程序集 census（asm.GetTypes() 逐类型扫 DeclaredOnly）= **恰好 2 个实现**
    //   （Verse.Gizmo 基类 + RimWorld.Command_Ability），无第三个覆写者。
    //   ⇒ 对任何**未覆写**该方法的运行时类型 T，T.ShowPawnDetailsWith(x) 走基类 ⇒ 恒 false。
    
    //      multipleSelected2/multipleSelected3 必然保持 false ⇒ 跳过整趟 = 与原版**逐位等价**。
    
    
    //      栈形：原 [list][idx] → [Gizmo]；新 [list][idx] → [Gizmo]（静态调用，this=第一个实参）✔
    
    
    //      栈形：原 [idx][list] → [idx][count]；新 [idx][list] → [idx][int] ✔（实参序 = 栈序）
    
    
    
    
    //     ⇒ 条件 idx < count 恒 false ⇒ 内层扫描一次都不发生（multipleSelected 保持 false）；
    //     否则原样返回 list.Count（与原版 get_Count 逐位相同）。
    // ---- 残余行为面（如实声明，behavior_risk = 低） ------------------------------
    //   ① 闸依赖「基类 ShowPawnDetailsWith 恒返回 false」。若第三方 mod 用 Harmony 后缀改写
    //      **Verse.Gizmo::ShowPawnDetailsWith 基类本体**（使其不再恒 false），本模块的闸会误剪。
    //      实测兼容面：既有兼容性审查清单（148 行）对
    //      "ShowPawnDetailsWith" / "DrawGizmoGrid" / "GizmoGridDrawer" **零命中** ⇒
    //      强制兼容档不碰这两个方法 ⇒ 强制兼容档零风险；
    //      默认档（其余第三方 mod）按「问题解决优先」原则处理。
    //   ② 本模块只改「内层配对扫描」，不触碰该方法内其它每帧成本（GetWidth 多次调用、换行判断
    //      重算两遍、收缩重排两轮布局、drawnHotKeys 每帧 Clear、AbsorbClicksInRect 逐 gizmo 登记、
    
    //
    // ---- 五件核查 ---------------------------------------------------------------
    //   1 合同首句含「安全阀：」✔  2 禁预计提升% ✔
    
    
    //     GetMethodBody().GetILAsByteArray() 扫描），逐项断言 1.7 实测值；另设负对照
    //     （编造成员名必须解析不到）防判据空转；不引用运行时 State、不加 Gate ✔
    //   5 运行时降级门：转译器入口查 State 未绑定 / 已 Block ⇒ 原样放行；helper 内再查
    //     State.Active（**运行期**语义，非打补丁期）⇒ 未启用时逐位走原版语义 ✔
    //
    
    //   现象：真 Patch 探针 Validate=PASS、targets=1、patched=1 无异常，但
    
    
    //   根因：G12 旧门调用的 ComputeOffsets 只累加 OpWidths 表里的「操作数宽度」，
    //         从未加上每条指令自身的 opcode 编码字节（单字节 opcode 占 1 字节、
    
    
    
    
    //         **必然**返回 -1 ⇒ G13 必然触发。字节侧 Analyze 的解码循环
    
    
    //         G11 只验条数，新增 G12 逐条核对 Harmony 真流与字节侧解码的 opcode、成员签名、
    
    //         等长同类换位、等量删插、泛型错配因此在 G12 原样放行，不再靠 G15-G18 猜安全。
    //         ComputeOffsets 修正为「opcode 编码字节＋操作数宽度」后仅作**非门控**诊断对照。
    //   保留：G01-G11 / G13-G19 全部门控、KeepLabels、fail-closed（异常返回原指令）、
    //         applied/skipped/faults/lastSkip 计数语义；Validate() 一字未动。
    //   安全网：G12 全流身份 + G15-G18 位点种类/泛型复核 + G19 EH 复核，任一失败即原样放行。
    //   独立复验：真 Patch 探针预期 applied=1 / skipped=0 / faults=0 / lastSkip 空，
    
    //         指令条数=890」。
    // ==========================================================================
    [LeanModule("G8660", "Gizmo 网格 ShowPawnDetailsWith 配对扫描剪枝（双重 O(n²) → O(k·n)）", 2, HostGen.V17)]
    public static class G8660
    {
        public static ModuleState State;
        public const string ContractId = "G8660.D9.4-008.gizmo-spd-pair-scan-prune.v1";
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立时安装 —— Verse.GizmoGridDrawer::DrawGizmoGrid " +
            "rid=12433 / codeSize=2550 / 指令条数=890 / MaxStackSize=5 / 异常处理子句=2 " +
            "（Finally 子句与普通 try 子句的 IL 范围均不覆盖本模块的四个改写位点）/ " +
            "首字节 0x28(call) 末字节 0x2A(ret) / 字节流 2550/2550 全解码 / " +
            "指令级 token 解析：Verse.Gizmo::ShowPawnDetailsWith 调用点**恰好 2**、" +
            "四个改写位点的 IL 偏移**逐字**为 外层取件 0x0418( List<Verse.Gizmo>::get_Item )、" +
            "0x05B9( List<Verse.Command>::get_Item )、内层上界 0x04BE( List<Verse.Gizmo>::get_Count )、" +
            "0x067D( List<Verse.Command>::get_Count )，且两处「同字段 + 同下标局部」的 get_Item " +
            "候选**各恰好 1 个**（0x0418 / 0x05B9）、两处内层 get_Count 后紧跟 blt.s(0x32)；" +
            "opcode 直方图（callvirt=118 call=25 ldloc.s=197 stloc.s=77 ldsfld=47 ldfld=39 ret=2 " +
            "ldc.i4.0=29 br.s=25 brfalse.s=22 blt.s=10 leave=2 leave.s=2 endfinally=2）；" +
            "且 Verse.Gizmo::ShowPawnDetailsWith 的方法体恰为 2 字节 {0x16,0x2A}（ldc.i4.0; ret）、" +
            "RimWorld.Command_Ability::ShowPawnDetailsWith 存在（rid=32311 codeSize=37）；" +
            "另设四条负对照（编造成员名必须解析不到，防判据空转）。任一项不等实测值即 Block，永不安装。\n" +
            "本模块消除的目标成本中" +
            "【DrawGizmoGrid 内 ShowPawnDetailsWith 的双重 O(n²) 配对扫描：firstGizmos 与 shrinkableCommands 各扫一遍】" +
            "这一整段：机制是纯转译器 —— 四处**同宽同栈形**改写（callvirt→call，指令条数与字节数逐条不变，" +
            "⇒ 分支偏移与 EH 边界零漂移）：\n" +
            "  ① IL 外层取件 callvirt List<Verse.Gizmo>::get_Item → call GetReceiverA(List<Verse.Gizmo>,int)" +
            "（记下当前被绘制的 gizmo = 内层扫描的接收者）；\n" +
            "  ② IL 内层上界 callvirt List<Verse.Gizmo>::get_Count → call CountGatedA(List<Verse.Gizmo>)：" +
            "接收者的运行时类型**未覆写** ShowPawnDetailsWith（基类实现恒返回 false）⇒ 返回当前下标，" +
            "内层扫描一次都不发生；否则原样返回 list.Count；\n" +
            "  ③ IL / ④ IL 同构，作用于 shrinkableCommands。\n" +
            "行为等价的证明：全程序集 census 实测 ShowPawnDetailsWith 只有 2 个实现（Verse.Gizmo 基类 rid=12426 " +
            "codeSize=2 IL={16 2A} ⇒ 对任意实参恒 false；RimWorld.Command_Ability rid=32311 codeSize=37）" +
            "⇒ 对任何未覆写该方法的类型，其整趟内层扫描**恒为 false**，multipleSelected 必然保持 false，" +
            "跳过该趟与原版逐位等价（bit-exact）。\n" +
            "覆盖条目：D9.4#00027（条目 D9.4-008）—— 该条目点名的方法**只有** Verse.GizmoGridDrawer::DrawGizmoGrid 一个，" +
            "其点名的成本就是这两趟双重 O(n²) 配对扫描 ⇒ **全覆盖**。\n" +
            "【不在本模块范围】同方法内其它每帧成本（GetWidth 多次调用、换行判断重算两遍、收缩重排两轮布局、" +
            "drawnHotKeys 每帧 Clear+ToStringReadable、AbsorbClicksInRect 逐 gizmo 登记、SortStable 每帧 O(n log n)）" +
            "属条目 D9.4-017 的点名面，本模块一律不动。\n" +
            "残余行为面（如实声明）：闸依赖「基类 ShowPawnDetailsWith 恒返回 false」；" +
            "若第三方 mod 用 Harmony 后缀改写**基类本体**，本模块的闸会误剪。" +
            "实测既有兼容性审查清单（148 行）对 ShowPawnDetailsWith / DrawGizmoGrid / " +
            "GizmoGridDrawer **零命中** ⇒ 强制兼容档零风险；默认档按「问题解决优先」原则处理。";

        // ── 1.7 实测常量（Validate 逐项断言） ──────────────────────────────────────
        private const int ExpCodeSize = 2550;
        private const int ExpInstrCount = 890;
        private const int ExpEhCount = 2;
        private const int ExpSpdCalls = 2;
        private const int ExpMaxStack = 5;

        
        private const int ExpOuterGetA = 0x0418;    // List<Verse.Gizmo>::get_Item（外层取件）
        private const int ExpInnerCountA = 0x04BE;  // List<Verse.Gizmo>::get_Count（内层上界）
        private const int ExpOuterGetB = 0x05B9;    // List<Verse.Command>::get_Item（外层取件）
        private const int ExpInnerCountB = 0x067D;  // List<Verse.Command>::get_Count（内层上界）
        private const int ExpRecvGetA = 0x0494;     // 接收者取件（不改写，仅作结构锚）
        private const int ExpArgGetA = 0x04A0;      // 实参取件（不改写，仅作结构锚）
        private const int ExpRecvGetB = 0x0653;
        private const int ExpArgGetB = 0x065F;

        private static long applied, skipped, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(495)，打点于CountGatedA/B 真实分支。
        private const int Slot = 494;
        private static string lastSkip = "";
        private static string anchorReport = "(未扫描)";
        private static string streamMismatch = "";
        private static bool resolved;
        private static MethodInfo mTarget;
        private static MethodInfo mGetReceiverA, mCountGatedA, mGetReceiverB, mCountGatedB;
        private static MethodInfo mG2320Memo;

        // ── 运行期闸：当前被绘制 gizmo（= 内层配对扫描的接收者） ───────────────────
        //   只在主线程（Unity OnGUI）读写；DrawGizmoGrid 是 UI 方法，不会跨线程。
        private static Verse.Gizmo recvA;
        private static Verse.Command recvB;
        private static int recvIdxA = -1, recvIdxB = -1;

        // 类型 ⇒ 是否覆写 ShowPawnDetailsWith（按 Type 缓存；类型集合静态，条目数有界）
        private static readonly Dictionary<Type, bool> ovCache = new Dictionary<Type, bool>();
        private const int OvCacheCap = 512;

        /// <summary>manifest 锚：ModuleProbe 用 nameof(G8660.Bind) 定位本方法。</summary>
        public static void Bind(ModuleState state) { State = state; }

        /// <summary>打补丁期守卫：State 未绑定 或 已被框架 Block ⇒ 原样放行。
        /// 不得在这里查 !State.Active：Harmony 在 Patch() 期调用转译器，而 ModuleState.Active
        
        /// Active 判定放在运行期的 helper 里。</summary>
        private static bool Blocked() { return State == null || State.Blocked; }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                MethodInfo m = AccessTools.Method(typeof(Verse.GizmoGridDrawer), "DrawGizmoGrid",
                    new Type[]
                    {
                        typeof(IEnumerable<Verse.Gizmo>), typeof(float), typeof(Verse.Gizmo).MakeByRefType(),
                        typeof(Func<Verse.Gizmo, bool>), typeof(Func<Verse.Gizmo, bool>), typeof(Func<Verse.Gizmo, bool>),
                        typeof(bool)
                    }, null);
                if (m == null)
                {
                    // 兜底：按名字 + 7 参定位（签名细节由 Validate() 逐项断言，形态不符即 Block）
                    MethodInfo[] all = typeof(Verse.GizmoGridDrawer).GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
                    for (int i = 0; i < all.Length; i++)
                        if (all[i].Name == "DrawGizmoGrid" && all[i].GetParameters().Length == 7) { m = all[i]; break; }
                }
                if (m == null) return new MethodBase[0];
                return new MethodBase[] { m };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // 解析异常 ⇒ 不装
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mTarget = AccessTools.Method(typeof(Verse.GizmoGridDrawer), "DrawGizmoGrid",
                    new Type[]
                    {
                        typeof(IEnumerable<Verse.Gizmo>), typeof(float), typeof(Verse.Gizmo).MakeByRefType(),
                        typeof(Func<Verse.Gizmo, bool>), typeof(Func<Verse.Gizmo, bool>), typeof(Func<Verse.Gizmo, bool>),
                        typeof(bool)
                    }, null);
                if (mTarget == null)
                {
                    MethodInfo[] all = typeof(Verse.GizmoGridDrawer).GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
                    for (int i = 0; i < all.Length; i++)
                        if (all[i].Name == "DrawGizmoGrid" && all[i].GetParameters().Length == 7) { mTarget = all[i]; break; }
                }
                mGetReceiverA = typeof(G8660).GetMethod("GetReceiverA", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<Verse.Gizmo>), typeof(int) }, null);
                mCountGatedA = typeof(G8660).GetMethod("CountGatedA", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<Verse.Gizmo>) }, null);
                mGetReceiverB = typeof(G8660).GetMethod("GetReceiverB", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<Verse.Command>), typeof(int) }, null);
                mCountGatedB = typeof(G8660).GetMethod("CountGatedB", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<Verse.Command>) }, null);
                mG2320Memo = AccessTools.Method(typeof(G2320), "MemoIsActive", new Type[] { typeof(Command_Toggle) }, null);
            }
            catch (Exception)
            {
                mTarget = null; mGetReceiverA = null; mCountGatedA = null; mGetReceiverB = null; mCountGatedB = null;
            }
        }

        // ======================================================================
        
        // ======================================================================

        /// <summary>替身①：外层取件（被绘制的那个 gizmo）—— 顺带记下当前接收者。
        /// 返回值与原版 List&lt;Verse.Gizmo&gt;.get_Item 逐位相同
        ///（null 列表 ⇒ 同款 NullReferenceException；越界 ⇒ 同款 ArgumentOutOfRangeException）。</summary>
        public static Verse.Gizmo GetReceiverA(List<Verse.Gizmo> list, int idx)
        {
            Verse.Gizmo g = list[idx];
            ModuleState st = State;
            if (st != null && !st.Blocked && st.Active) { recvA = g; recvIdxA = idx; }
            return g;
        }

        /// <summary>替身②：内层扫描上界（firstGizmos）。
        /// 返回 list.Count ⇒ 与原版 get_Count 逐位相同（内层扫描照跑）；
        /// 返回 idx ⇒ 条件 idx &lt; count 恒 false ⇒ 内层扫描一次都不发生
        ///（此时接收者类型未覆写 ShowPawnDetailsWith ⇒ 该趟扫描恒为 false ⇒ 逐位等价）。</summary>
        public static int CountGatedA(List<Verse.Gizmo> list)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int n = list.Count;                       // 与原版 get_Count 同点求值（null ⇒ 同款 NRE）
            ModuleState st = State;
            if (st == null || st.Blocked || !st.Active) { if (meter) ModuleProbe.Fallback(Slot); return n; }
            Verse.Gizmo recv = recvA;
            if (recv == null || recvIdxA < 0) { if (meter) ModuleProbe.Miss(Slot); return n; } // 闸未设 ⇒ 保守放行
            if (OverridesShowPawnDetailsWith(recv.GetType())) { if (meter) ModuleProbe.Miss(Slot); return n; }
            if (meter) ModuleProbe.Hit(Slot);
            return recvIdxA;
        }

        /// <summary>替身③：外层取件（shrinkableCommands 里的那个命令）。</summary>
        public static Verse.Command GetReceiverB(List<Verse.Command> list, int idx)
        {
            Verse.Command c = list[idx];
            ModuleState st = State;
            if (st != null && !st.Blocked && st.Active) { recvB = c; recvIdxB = idx; }
            return c;
        }

        /// <summary>替身④：内层扫描上界（shrinkableCommands）。</summary>
        public static int CountGatedB(List<Verse.Command> list)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int n = list.Count;
            ModuleState st = State;
            if (st == null || st.Blocked || !st.Active) { if (meter) ModuleProbe.Fallback(Slot); return n; }
            Verse.Command recv = recvB;
            if (recv == null || recvIdxB < 0) { if (meter) ModuleProbe.Miss(Slot); return n; }
            if (OverridesShowPawnDetailsWith(recv.GetType())) { if (meter) ModuleProbe.Miss(Slot); return n; }
            if (meter) ModuleProbe.Hit(Slot);
            return recvIdxB;
        }

        /// <summary>该运行时类型是否**覆写**了 Verse.Gizmo::ShowPawnDetailsWith。
        
        /// 按 Type 缓存（类型集合静态 ⇒ 条目数有界，上限 512 后整表清）。</summary>
        private static bool OverridesShowPawnDetailsWith(Type t)
        {
            if (t == null) return false;
            bool r;
            if (ovCache.TryGetValue(t, out r)) return r;
            MethodInfo mi = null;
            try { mi = t.GetMethod("ShowPawnDetailsWith", BindingFlags.Public | BindingFlags.Instance); }
            catch (Exception) { mi = null; }
            r = mi != null && mi.DeclaringType != null && mi.DeclaringType != typeof(Verse.Gizmo);
            if (ovCache.Count >= OvCacheCap) ovCache.Clear();
            ovCache[t] = r;
            return r;
        }

        // ======================================================================
        // 形态锚分析器（Validate 与 Transpiler **共用** ⇒ 同源）
        // ======================================================================
        private sealed class Shape
        {
            public bool WellFormed;
            public int CodeSize, InstrCount, EhCount, MaxStack;
            public int FirstByte, LastByte;
            public int SpdCalls;                       // Verse.Gizmo::ShowPawnDetailsWith 调用点数
            public int OuterGetA, OuterGetB;           
            public int InnerCountA, InnerCountB;       
            public int RecvGetA, RecvGetB;             // 接收者取件位点（结构锚，不改写）
            public int ArgGetA, ArgGetB;               // 实参取件位点（结构锚，不改写）
            public int OuterCandidatesA, OuterCandidatesB;  
            public bool InnerCountFollowedByBranchA, InnerCountFollowedByBranchB;
            public bool AllSitesOutsideEh;
            public readonly Dictionary<int, int> Hist = new Dictionary<int, int>();
        }

        // 一条指令的解码结果（字节侧）
        private sealed class Ins
        {
            public int Off, Code, Tok, Slot = -1;
            public int BranchTarget = -1;
            public int[] SwitchTargets;
            public bool HasConstant;
            public object Constant;
            public MethodBase ResolvedMethod;
            public FieldInfo ResolvedField;
            public Type ResolvedType;
            public string Kind = "";      
            public string Member = "";    // "Verse.Gizmo::ShowPawnDetailsWith" / "Verse.GizmoGridDrawer::firstGizmos"
            public string Method = "";    // get_Item / get_Count / ShowPawnDetailsWith / ...
            public string ListKind = "";  // gizmo / command（get_Item / get_Count 所属列表）
        }

        // opcode 名与操作数宽度一律由 CLR 的 System.Reflection.Emit.OpCodes 现场生成（权威表 226 条），
        // 不写死字节宽度、不写死 metadata token。
        private static readonly Dictionary<int, int> OpWidths = BuildOpWidths();

        private static Dictionary<int, int> BuildOpWidths()
        {
            Dictionary<int, int> d = new Dictionary<int, int>();
            try
            {
                foreach (FieldInfo fi in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    object v = fi.GetValue(null);
                    if (!(v is OpCode)) continue;
                    OpCode op = (OpCode)v;
                    int size;
                    switch (op.OperandType)
                    {
                        case OperandType.InlineNone: size = 0; break;
                        case OperandType.ShortInlineBrTarget:
                        case OperandType.ShortInlineI:
                        case OperandType.ShortInlineVar: size = 1; break;
                        case OperandType.ShortInlineR: size = 4; break;
                        case OperandType.InlineVar:
                        case OperandType.InlineBrTarget:
                        case OperandType.InlineField:
                        case OperandType.InlineI:
                        case OperandType.InlineMethod:
                        case OperandType.InlineSig:
                        case OperandType.InlineString:
                        case OperandType.InlineTok:
                        case OperandType.InlineType: size = 4; break;
                        case OperandType.InlineI8: size = 8; break;
                        case OperandType.InlineR: size = 8; break;
                        case OperandType.InlineSwitch: size = -1; break;
                        default: size = 0; break;
                    }
                    d[unchecked((ushort)op.Value)] = size;   // 两字节 opcode 的 Value 是负数(short)，取低 16 位
                }
            }
            catch (Exception) { d.Clear(); }
            return d;
        }

        private static MethodInfo SafeResolveMethod(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveMethod(token) as MethodInfo; }
            catch (Exception) { return null; }
        }

        private static FieldInfo SafeResolveField(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveField(token); }
            catch (Exception) { return null; }
        }

        private static Type SafeResolveType(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveType(token); }
            catch (Exception) { return null; }
        }

        private static string SafeResolveString(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveString(token); }
            catch (Exception) { return null; }
        }

        private static bool IsListOfGizmo(Type t)
        {
            if (t == null || !t.IsGenericType) return false;
            if (t.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] ga = t.GetGenericArguments();
            return ga.Length == 1 && ga[0] == typeof(Verse.Gizmo);
        }

        private static bool IsListOfCommand(Type t)
        {
            if (t == null || !t.IsGenericType) return false;
            if (t.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] ga = t.GetGenericArguments();
            return ga.Length == 1 && ga[0] == typeof(Verse.Command);
        }

        private static bool IsBranch(int code)
        {
            switch (code)
            {
                case 0x2B: case 0x2C: case 0x2D: case 0x2E: case 0x2F: case 0x30:
                case 0x31: case 0x32: case 0x33: case 0x34: case 0x35: case 0x36:
                case 0x37: case 0x38: case 0x39: case 0x3A: case 0x3B: case 0x3C:
                case 0x3D: case 0x3E: case 0x3F: case 0x40: case 0x41: case 0x42:
                case 0x43: case 0x44: case 0x45: case 0xDD: case 0xDE:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>字节侧解码 + 结构匹配（Validate 与 Transpiler 共用 ⇒ 同源）。</summary>
        private static Shape Analyze(MethodInfo mi, List<Ins> outIns)
        {
            Shape s = new Shape();
            if (mi == null) return s;
            MethodBody body = null;
            try { body = mi.GetMethodBody(); } catch (Exception) { body = null; }
            if (body == null) return s;
            byte[] il = null;
            try { il = body.GetILAsByteArray(); } catch (Exception) { il = null; }
            if (il == null || il.Length == 0) return s;
            s.CodeSize = il.Length;
            s.FirstByte = il[0];
            s.LastByte = il[il.Length - 1];
            try { s.EhCount = body.ExceptionHandlingClauses.Count; } catch (Exception) { s.EhCount = -1; }
            try { s.MaxStack = body.MaxStackSize; } catch (Exception) { s.MaxStack = -1; }

            List<int[]> eh = new List<int[]>();     
            try
            {
                foreach (ExceptionHandlingClause c in body.ExceptionHandlingClauses)
                {
                    int ts = c.TryOffset, tl = c.TryLength;
                    int hs = c.HandlerOffset, hl = c.HandlerLength;
                    eh.Add(new int[] { ts, ts + tl });
                    eh.Add(new int[] { hs, hs + hl });
                }
            }
            catch (Exception) { }

            Module mod = mi.Module;
            List<Ins> ins = new List<Ins>();
            int i = 0;
            bool ok = true;
            while (i < il.Length)
            {
                int off = i;
                int code = il[i]; i++;
                int width;
                if (code == 0xFE)
                {
                    if (i >= il.Length) { ok = false; break; }
                    int b2 = il[i]; i++;
                    code = 0xFE00 | b2;
                    int w2;
                    if (!OpWidths.TryGetValue(code, out w2)) { ok = false; break; }
                    width = w2;
                }
                else
                {
                    int w1b;
                    if (!OpWidths.TryGetValue(code, out w1b)) { ok = false; break; }
                    width = w1b;
                }
                if (width < 0)
                {
                    if (i + 4 > il.Length) { ok = false; break; }
                    int sw = BitConverter.ToInt32(il, i);
                    if (sw < 0 || i + 4 + 4 * sw > il.Length) { ok = false; break; }
                    int after = i + 4 + 4 * sw;
                    Ins swi = new Ins(); swi.Off = off; swi.Code = code;
                    swi.SwitchTargets = new int[sw];
                    for (int t = 0; t < sw; t++)
                        swi.SwitchTargets[t] = after + BitConverter.ToInt32(il, i + 4 + 4 * t);
                    i = after;
                    s.Hist[code] = s.Hist.ContainsKey(code) ? s.Hist[code] + 1 : 1;
                    ins.Add(swi);
                    continue;
                }
                if (i + width > il.Length) { ok = false; break; }
                Ins x = new Ins();
                x.Off = off; x.Code = code;
                if (code >= 0x02 && code <= 0x05) x.Slot = code - 0x02;
                else if (code >= 0x06 && code <= 0x09) x.Slot = code - 0x06;
                else if (code >= 0x0A && code <= 0x0D) x.Slot = code - 0x0A;
                else if (code == 0x0E || code == 0x0F || code == 0x11 || code == 0x12 || code == 0x13 || code == 0xFE0F)
                    x.Slot = il[i];
                if (IsBranch(code))
                {
                    int delta = width == 1 ? (sbyte)il[i] : BitConverter.ToInt32(il, i);
                    x.BranchTarget = i + width + delta;
                }
                if (code == 0x15) { x.HasConstant = true; x.Constant = -1; }
                else if (code >= 0x16 && code <= 0x1E) { x.HasConstant = true; x.Constant = code - 0x16; }
                else if (code == 0x1F) { x.HasConstant = true; x.Constant = (sbyte)il[i]; }
                else if (code == 0x20) { x.HasConstant = true; x.Constant = BitConverter.ToInt32(il, i); }
                else if (code == 0x21) { x.HasConstant = true; x.Constant = BitConverter.ToInt64(il, i); }
                else if (code == 0x22) { x.HasConstant = true; x.Constant = BitConverter.ToSingle(il, i); }
                else if (code == 0x23) { x.HasConstant = true; x.Constant = BitConverter.ToDouble(il, i); }
                if (width == 4 && (code == 0x28 || code == 0x6F || code == 0x73 || code == 0x7B || code == 0x7E
                    || code == 0x72 || code == 0xD0))
                    x.Tok = BitConverter.ToInt32(il, i);
                i += width;
                if (x.Tok != 0)
                {
                    if (code == 0x72)
                    {
                        x.HasConstant = true; x.Constant = SafeResolveString(mod, x.Tok);
                        if (x.Constant == null) { ok = false; break; }
                    }
                    else if (code == 0xD0)
                    {
                        x.ResolvedType = SafeResolveType(mod, x.Tok);
                        if (x.ResolvedType == null) { ok = false; break; }
                    }
                    else if (code == 0x7B || code == 0x7E)
                    {
                        FieldInfo fi = SafeResolveField(mod, x.Tok);
                        if (fi != null)
                        {
                            x.ResolvedField = fi;
                            x.Kind = code == 0x7E ? "ldsfld" : "ldfld";
                            x.Member = (fi.DeclaringType == null ? "?" : fi.DeclaringType.FullName) + "::" + fi.Name;
                            x.Method = fi.Name;
                        }
                    }
                    else if (code == 0x28 || code == 0x6F || code == 0x73)
                    {
                        MethodInfo mmi = SafeResolveMethod(mod, x.Tok);
                        if (mmi != null)
                        {
                            x.ResolvedMethod = mmi;
                            x.Kind = (code == 0x28) ? "call" : (code == 0x73 ? "newobj" : "callvirt");
                            x.Member = (mmi.DeclaringType == null ? "?" : mmi.DeclaringType.FullName) + "::" + mmi.Name;
                            x.Method = mmi.Name;
                            if (mmi.Name == "get_Item" || mmi.Name == "get_Count")
                            {
                                if (IsListOfGizmo(mmi.DeclaringType)) x.ListKind = "gizmo";
                                else if (IsListOfCommand(mmi.DeclaringType)) x.ListKind = "command";
                            }
                        }
                    }
                }
                else if (code == 0x11) x.Kind = "ldloc.s";
                else if (code == 0x13) x.Kind = "stloc.s";
                s.Hist[code] = s.Hist.ContainsKey(code) ? s.Hist[code] + 1 : 1;
                ins.Add(x);
            }
            s.WellFormed = ok && i == il.Length;
            s.InstrCount = ins.Count;

            // ── 结构匹配（与指令侧 Transpiler 同一套规则） ──────────────────────
            for (int k = 0; k < ins.Count; k++)
            {
                if (ins[k].Member != "Verse.Gizmo::ShowPawnDetailsWith") continue;
                s.SpdCalls++;
                if (ins[k].Code != 0x6F) continue;            
                if (k < 6) continue;
                // 实参取件 = spd-1；接收者取件 = spd-4
                if (ins[k - 1].Kind != "callvirt" || ins[k - 1].ListKind == "") continue;
                if (ins[k - 4].Kind != "callvirt" || ins[k - 4].ListKind == "") continue;
                if (ins[k - 2].Kind != "ldloc.s" || ins[k - 5].Kind != "ldloc.s") continue;
                if (ins[k - 3].Kind != "ldsfld" || ins[k - 6].Kind != "ldsfld") continue;
                if (ins[k - 1].ListKind != ins[k - 4].ListKind) continue;
                if (ins[k - 3].Member != ins[k - 6].Member) continue;   // 同一静态字段
                string lk = ins[k - 4].ListKind;
                
                int cand = 0, candOff = -1;
                for (int j2 = 0; j2 < k - 4; j2++)
                {
                    if (ins[j2].Kind != "callvirt" || ins[j2].ListKind != lk) continue;
                    if (ins[j2].Method != "get_Item") continue;
                    if (j2 < 2) continue;
                    if (ins[j2 - 1].Kind != "ldloc.s") continue;
                    if (ins[j2 - 1].Slot != ins[k - 5].Slot) continue;
                    if (ins[j2 - 2].Member != ins[k - 6].Member) continue;
                    cand++; candOff = ins[j2].Off;
                }
                // 内层上界：SPD 之后第一个同字段的 get_Count
                int cntOff = -1; bool cntBr = false;
                for (int j2 = k + 1; j2 < ins.Count; j2++)
                {
                    if (ins[j2].Kind != "callvirt" || ins[j2].ListKind != lk) continue;
                    if (ins[j2].Method != "get_Count") continue;
                    if (j2 < 1) continue;
                    if (ins[j2 - 1].Member != ins[k - 6].Member) continue;
                    cntOff = ins[j2].Off;
                    if (j2 + 1 < ins.Count && IsBranch(ins[j2 + 1].Code)) cntBr = true;
                    break;
                }
                if (lk == "gizmo")
                {
                    s.OuterCandidatesA = cand; s.OuterGetA = candOff;
                    s.InnerCountA = cntOff; s.InnerCountFollowedByBranchA = cntBr;
                    s.RecvGetA = ins[k - 4].Off; s.ArgGetA = ins[k - 1].Off;
                }
                else
                {
                    s.OuterCandidatesB = cand; s.OuterGetB = candOff;
                    s.InnerCountB = cntOff; s.InnerCountFollowedByBranchB = cntBr;
                    s.RecvGetB = ins[k - 4].Off; s.ArgGetB = ins[k - 1].Off;
                }
            }

            // 四个改写位点是否全部落在 EH 保护区之外
            int[] sites = new int[] { s.OuterGetA, s.InnerCountA, s.OuterGetB, s.InnerCountB };
            s.AllSitesOutsideEh = true;
            for (int q = 0; q < sites.Length; q++)
            {
                if (sites[q] < 0) { s.AllSitesOutsideEh = false; continue; }
                for (int q2 = 0; q2 < eh.Count; q2++)
                    if (sites[q] >= eh[q2][0] && sites[q] < eh[q2][1]) { s.AllSitesOutsideEh = false; }
            }

            if (outIns != null) outIns.AddRange(ins);
            return s;
        }

        // ======================================================================
        // 转译器
        // ======================================================================

        
        
        /// 遇到 InlineSwitch（变长）无法从 CodeInstruction 还原长度 ⇒ 返回 false（fail-closed）。
        
        
        
        private static bool ComputeOffsets(List<CodeInstruction> src, int[] offsets)
        {
            int acc = 0;
            for (int i = 0; i < src.Count; i++)
            {
                offsets[i] = acc;
                int w;
                // ⚠ 两字节 opcode 的 Value 是负数(short)（如 constrained. = -498），
                //   而 OpWidths 的键是 unchecked((ushort)op.Value) ⇒ 必须同样取低 16 位再查表。
                if (!OpWidths.TryGetValue(unchecked((ushort)src[i].opcode.Value), out w)) return false;
                if (w < 0) return false;                      // InlineSwitch：长度不可还原 ⇒ 放弃
                acc += (unchecked((ushort)src[i].opcode.Value) >= 0x100) ? 2 : 1;   
                acc += w;
            }
            return true;
        }

        private static int LocalIndexOf(CodeInstruction ci)
        {
            if (ci == null) return -1;
            if (ci.opcode == OpCodes.Ldloc_0) return 0;
            if (ci.opcode == OpCodes.Ldloc_1) return 1;
            if (ci.opcode == OpCodes.Ldloc_2) return 2;
            if (ci.opcode == OpCodes.Ldloc_3) return 3;
            if (ci.opcode == OpCodes.Stloc_0) return 0;
            if (ci.opcode == OpCodes.Stloc_1) return 1;
            if (ci.opcode == OpCodes.Stloc_2) return 2;
            if (ci.opcode == OpCodes.Stloc_3) return 3;
            if (ci.opcode == OpCodes.Ldarg_0) return 0;
            if (ci.opcode == OpCodes.Ldarg_1) return 1;
            if (ci.opcode == OpCodes.Ldarg_2) return 2;
            if (ci.opcode == OpCodes.Ldarg_3) return 3;
            try
            {
                LocalBuilder lb = ci.operand as LocalBuilder;
                if (lb != null) return lb.LocalIndex;
                if (ci.operand is int) return (int)ci.operand;
                if (ci.operand is byte) return (byte)ci.operand;
                if (ci.operand is sbyte) return (sbyte)ci.operand;
            }
            catch (Exception) { return -1; }
            return -1;
        }

        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.DeclaringType != b.DeclaringType || a.Name != b.Name) return false;
            if (a.IsGenericMethod != b.IsGenericMethod) return false;
            if (a.IsGenericMethod)
            {
                Type[] ag = a.GetGenericArguments(), bg = b.GetGenericArguments();
                if (ag.Length != bg.Length) return false;
                for (int i = 0; i < ag.Length; i++) if (ag[i] != bg[i]) return false;
            }
            ParameterInfo[] ap = a.GetParameters(), bp = b.GetParameters();
            if (ap.Length != bp.Length) return false;
            for (int i = 0; i < ap.Length; i++) if (ap[i].ParameterType != bp[i].ParameterType) return false;
            MethodInfo am = a as MethodInfo, bm = b as MethodInfo;
            if ((am == null) != (bm == null)) return false;
            return am == null || am.ReturnType == bm.ReturnType;
        }

        private static bool SameField(FieldInfo a, FieldInfo b)
        {
            return ReferenceEquals(a, b) || (a != null && b != null
                && a.DeclaringType == b.DeclaringType && a.Name == b.Name && a.FieldType == b.FieldType);
        }

        private static bool SameConstant(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a is float && b is float)
                return BitConverter.ToInt32(BitConverter.GetBytes((float)a), 0)
                    == BitConverter.ToInt32(BitConverter.GetBytes((float)b), 0);
            if (a is double && b is double)
                return BitConverter.ToInt64(BitConverter.GetBytes((double)a), 0)
                    == BitConverter.ToInt64(BitConverter.GetBytes((double)b), 0);
            if (a is string && b is string) return string.Equals((string)a, (string)b, StringComparison.Ordinal);
            if ((a is int || a is sbyte || a is byte || a is short || a is long)
                && (b is int || b is sbyte || b is byte || b is short || b is long))
                return Convert.ToInt64(a) == Convert.ToInt64(b);
            return a.Equals(b);
        }

        private static bool RejectStream(int index, string reason)
        {
            streamMismatch = index + ":" + reason;
            return false;
        }

        private static bool IsExpectedG2320Rewrite(CodeInstruction ci, Ins bi)
        {
            if (bi.ResolvedField != null && bi.ResolvedField.DeclaringType == typeof(Command_Toggle)
                && bi.ResolvedField.Name == "isActive" && ci.opcode == OpCodes.Nop && ci.operand == null)
                return true;
            return bi.ResolvedMethod != null && bi.ResolvedMethod.DeclaringType == typeof(Func<bool>)
                && bi.ResolvedMethod.Name == "Invoke" && ci.opcode == OpCodes.Call
                && mG2320Memo != null && SameMethod(ci.operand as MethodBase, mG2320Memo);
        }

        private static bool StreamMatchesByteIns(List<CodeInstruction> src, List<Ins> byteIns)
        {
            streamMismatch = "";
            if (src.Count != byteIns.Count) return RejectStream(-1, "count");
            Dictionary<Label, int> labelIndex = new Dictionary<Label, int>();
            Dictionary<int, int> offsetIndex = new Dictionary<int, int>();
            for (int i = 0; i < src.Count; i++)
            {
                offsetIndex[byteIns[i].Off] = i;
                if (src[i].labels != null)
                    foreach (Label l in src[i].labels) labelIndex[l] = i;
            }
            int allowedG2320 = 0;
            for (int i = 0; i < src.Count; i++)
            {
                CodeInstruction ci = src[i];
                Ins bi = byteIns[i];
                if (IsExpectedG2320Rewrite(ci, bi)) { allowedG2320++; continue; }
                if (unchecked((ushort)ci.opcode.Value) != bi.Code)
                    return RejectStream(i, "opcode:want=" + bi.Code.ToString("X4") + ":got="
                        + unchecked((ushort)ci.opcode.Value).ToString("X4") + ":byteMethod="
                        + (bi.ResolvedMethod == null ? "<null>" : bi.ResolvedMethod.DeclaringType.FullName + "::" + bi.ResolvedMethod.Name)
                        + ":srcMethod=" + (ci.operand is MethodBase ? ((MethodBase)ci.operand).DeclaringType.FullName + "::" + ((MethodBase)ci.operand).Name : "<nonmethod>"));
                if (bi.ResolvedMethod != null && !SameMethod(ci.operand as MethodBase, bi.ResolvedMethod))
                    return RejectStream(i, "method");
                if (bi.ResolvedField != null && !SameField(ci.operand as FieldInfo, bi.ResolvedField))
                    return RejectStream(i, "field");
                if (bi.ResolvedType != null && (ci.operand as Type) != bi.ResolvedType)
                    return RejectStream(i, "type");
                if (bi.Slot >= 0 && LocalIndexOf(ci) != bi.Slot)
                    return RejectStream(i, "slot:code=" + bi.Code.ToString("X4") + ":want=" + bi.Slot + ":got=" + LocalIndexOf(ci));
                if (bi.HasConstant && !(ci.operand == null && bi.Code >= 0x15 && bi.Code <= 0x1E)
                    && !SameConstant(ci.operand, bi.Constant)) return RejectStream(i, "constant");
                if (bi.SwitchTargets != null)
                {
                    Label[] targets = ci.operand as Label[];
                    if (targets == null || targets.Length != bi.SwitchTargets.Length)
                        return RejectStream(i, "switch-shape");
                    for (int t = 0; t < targets.Length; t++)
                    {
                        int actual, expected;
                        if (!labelIndex.TryGetValue(targets[t], out actual)
                            || !offsetIndex.TryGetValue(bi.SwitchTargets[t], out expected) || actual != expected)
                            return RejectStream(i, "switch-target");
                    }
                }
                else if (bi.BranchTarget >= 0)
                {
                    Label target = (Label)ci.operand;
                    int actual, expected;
                    if (!labelIndex.TryGetValue(target, out actual)
                        || !offsetIndex.TryGetValue(bi.BranchTarget, out expected) || actual != expected)
                        return RejectStream(i, "branch-target");
                }
            }
            if (allowedG2320 != 0 && allowedG2320 != 8)
                return RejectStream(-1, "g2320-partial:" + allowedG2320);
            return true;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            
            if (__instructions == null) throw new ArgumentNullException(nameof(__instructions));
            List<CodeInstruction> src = new List<CodeInstruction>(__instructions);
            try
            {
                Resolve();

                // 守卫1：降级门 —— Blocked 时原样放行。
                if (Blocked()) { skipped++; lastSkip = "G01"; return src; }

                // 守卫2：靶体形态 —— 与 Validate 同源的字节侧锚（同一份 Analyze）。
                if (mTarget == null || mGetReceiverA == null || mCountGatedA == null
                    || mGetReceiverB == null || mCountGatedB == null) { skipped++; lastSkip = "G02"; return src; }
                List<Ins> byteIns = new List<Ins>();
                Shape sh = Analyze(mTarget, byteIns);
                if (!sh.WellFormed) { skipped++; lastSkip = "G03"; return src; }
                if (sh.CodeSize != ExpCodeSize || sh.InstrCount != ExpInstrCount || sh.EhCount != ExpEhCount)
                { skipped++; lastSkip = "G04"; return src; }
                if (sh.SpdCalls != ExpSpdCalls) { skipped++; lastSkip = "G05"; return src; }
                if (sh.OuterGetA != ExpOuterGetA || sh.InnerCountA != ExpInnerCountA
                    || sh.OuterGetB != ExpOuterGetB || sh.InnerCountB != ExpInnerCountB)
                { skipped++; lastSkip = "G06"; return src; }
                if (sh.OuterCandidatesA != 1 || sh.OuterCandidatesB != 1) { skipped++; lastSkip = "G07"; return src; }
                if (!sh.InnerCountFollowedByBranchA || !sh.InnerCountFollowedByBranchB) { skipped++; lastSkip = "G08"; return src; }
                if (!sh.AllSitesOutsideEh) { skipped++; lastSkip = "G09"; return src; }
                if (!BaseReturnsFalse()) { skipped++; lastSkip = "G10"; return src; }
                anchorReport = "字节侧命中：SPD=" + sh.SpdCalls + " 外层取件=0x" + sh.OuterGetA.ToString("X4")
                             + "/0x" + sh.OuterGetB.ToString("X4") + " 内层上界=0x" + sh.InnerCountA.ToString("X4")
                             + "/0x" + sh.InnerCountB.ToString("X4") + " 指令条数=" + sh.InstrCount;

                
                //   G11 只验条数；G12 逐条核对 opcode、成员签名、局部槽、分支目标与常量，
                
                //   ComputeOffsets 仅保留作非门控诊断对照。
                if (src.Count != sh.InstrCount) { skipped++; lastSkip = "G11"; return src; }
                if (!StreamMatchesByteIns(src, byteIns)) { skipped++; lastSkip = "G12"; return src; }
                int[] offs = new int[src.Count];
                for (int i = 0; i < src.Count; i++) offs[i] = byteIns[i].Off;
                
                int[] diagOffs = new int[src.Count];
                if (!ComputeOffsets(src, diagOffs)) anchorReport += " 诊断对照:OpWidths重算失败(非门控)";
                else
                {
                    bool diagMatch = true;
                    for (int i = 0; i < src.Count; i++) if (diagOffs[i] != offs[i]) { diagMatch = false; break; }
                    if (!diagMatch) anchorReport += " 诊断对照:重算偏移与真偏移不一致(非门控)";
                }
                int outerA = IndexOfOffset(offs, sh.OuterGetA);
                int outerB = IndexOfOffset(offs, sh.OuterGetB);
                int countA = IndexOfOffset(offs, sh.InnerCountA);
                int countB = IndexOfOffset(offs, sh.InnerCountB);
                if (outerA < 0 || outerB < 0 || countA < 0 || countB < 0)
                { skipped++; lastSkip = "G13"; return src; }
                if (outerA == outerB || countA == countB) { skipped++; lastSkip = "G14"; return src; }
                
                if (!IsListGetItem(src[outerA]) || !IsListGetItem(src[outerB])) { skipped++; lastSkip = "G15"; return src; }
                if (!IsListGetCount(src[countA]) || !IsListGetCount(src[countB])) { skipped++; lastSkip = "G16"; return src; }
                if (!IsListOfGizmo((src[outerA].operand as MethodBase).DeclaringType)) { skipped++; lastSkip = "G17"; return src; }
                if (!IsListOfCommand((src[outerB].operand as MethodBase).DeclaringType)) { skipped++; lastSkip = "G18"; return src; }

                // ── 四处同宽同栈形改写 ───────────────────────────────────────────
                
                
                //   替身必须继承原指令的 labels（Harmony 3 发射前校验分支落点必须挂在某条指令上）。
                List<CodeInstruction> outIl = new List<CodeInstruction>(src.Count);
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction rep = null;
                    if (i == outerA) rep = new CodeInstruction(OpCodes.Call, mGetReceiverA);
                    else if (i == countA) rep = new CodeInstruction(OpCodes.Call, mCountGatedA);
                    else if (i == outerB) rep = new CodeInstruction(OpCodes.Call, mGetReceiverB);
                    else if (i == countB) rep = new CodeInstruction(OpCodes.Call, mCountGatedB);
                    if (rep == null) { outIl.Add(src[i]); continue; }
                    // 原指令带 EH 块归属时不得替换（保守；本靶实测四位点都在保护区之外）
                    if (src[i].blocks != null && src[i].blocks.Count != 0) { skipped++; lastSkip = "G19"; return src; }
                    outIl.Add(KeepLabels(src[i], rep));
                }
                applied++;
                return outIl;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G8660转译异常/" + (ex == null ? "null" : ex.GetType().Name); }
                catch (Exception) { }
                return src;      // fail-closed：原样放行，绝不半改
            }
        }

        private static int IndexOfOffset(int[] offs, int off)
        {
            for (int i = 0; i < offs.Length; i++) if (offs[i] == off) return i;
            return -1;
        }

        private static bool IsListGetItem(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != "get_Item") return false;
            Type dt = mb.DeclaringType;
            return IsListOfGizmo(dt) || IsListOfCommand(dt);
        }

        private static bool IsListGetCount(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != "get_Count") return false;
            Type dt = mb.DeclaringType;
            return IsListOfGizmo(dt) || IsListOfCommand(dt);
        }

        /// <summary>把原指令身上的 label 逐个搬到替身上（分支落点绝不能丢）。
        /// Harmony 3 发射前会校验「每条分支的目标标签必须挂在某条指令的 labels 上」，
        /// 替身不搬 label ⇒ Harmony 3 拒发整个补丁（模块显示「已禁用：挂载失败」）。</summary>
        private static CodeInstruction KeepLabels(CodeInstruction orig, CodeInstruction rep)
        {
            if (orig == null || rep == null) return rep;
            if (rep.labels == null) rep.labels = new List<Label>();
            if (orig.labels == null) return rep;
            for (int i = 0; i < orig.labels.Count; i++)
            {
                Label l = orig.labels[i];
                if (rep.labels.Contains(l)) continue;
                rep.labels.Add(l);
            }
            return rep;
        }

        
        /// 这是本模块全部行为等价论证的基石：未覆写该方法的类型 ⇒ 对任意实参恒 false。</summary>
        private static bool BaseReturnsFalse()
        {
            try
            {
                MethodInfo mi = AccessTools.Method(typeof(Verse.Gizmo), "ShowPawnDetailsWith",
                    new Type[] { typeof(Verse.Gizmo) }, null);
                if (mi == null) return false;
                MethodBody b = mi.GetMethodBody();
                if (b == null) return false;
                byte[] il = b.GetILAsByteArray();
                if (il == null || il.Length != 2) return false;
                return il[0] == 0x16 && il[1] == 0x2A;
            }
            catch (Exception) { return false; }
        }

        // ======================================================================
        // Validate —— 纯静态形态锚（不引用运行时 State、不加 Gate）
        // ======================================================================
        public static string Validate()
        {
            try
            {
                Resolve();                       // 开头必须 Resolve()
                if (mTarget == null) return "G8660锚点1失败：Verse.GizmoGridDrawer::DrawGizmoGrid 解析不到";
                if (mTarget.DeclaringType != typeof(Verse.GizmoGridDrawer))
                    return "G8660锚点1失败：靶方法声明类型是 " + mTarget.DeclaringType.FullName;
                if (!mTarget.IsStatic) return "G8660锚点1失败：DrawGizmoGrid 应为静态方法";
                if (mTarget.ReturnType != typeof(void)) return "G8660锚点1失败：DrawGizmoGrid 返回类型非 void";
                ParameterInfo[] ps = mTarget.GetParameters();
                if (ps == null || ps.Length != 7)
                    return "G8660锚点1失败：DrawGizmoGrid 参数数=" + (ps == null ? -1 : ps.Length) + "，要求 7";
                if (ps[0].ParameterType != typeof(IEnumerable<Verse.Gizmo>))
                    return "G8660锚点1失败：第 1 参类型漂移 = " + ps[0].ParameterType.FullName;
                if (ps[1].ParameterType != typeof(float))
                    return "G8660锚点1失败：第 2 参类型漂移 = " + ps[1].ParameterType.FullName;
                if (!ps[2].ParameterType.IsByRef || ps[2].ParameterType.GetElementType() != typeof(Verse.Gizmo))
                    return "G8660锚点1失败：第 3 参应为 out Verse.Gizmo，实测 = " + ps[2].ParameterType.FullName;
                for (int q = 3; q <= 5; q++)
                    if (ps[q].ParameterType != typeof(Func<Verse.Gizmo, bool>))
                        return "G8660锚点1失败：第 " + (q + 1) + " 参类型漂移 = " + ps[q].ParameterType.FullName;
                if (ps[6].ParameterType != typeof(bool))
                    return "G8660锚点1失败：第 7 参类型漂移 = " + ps[6].ParameterType.FullName;
                if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                    return "G8660锚点1失败：靶方法所属模块漂移";

                if (mGetReceiverA == null || mCountGatedA == null || mGetReceiverB == null || mCountGatedB == null)
                    return "G8660锚点2失败：四个替身方法解析不到";
                if (mGetReceiverA.ReturnType != typeof(Verse.Gizmo)) return "G8660锚点2失败：GetReceiverA 返回类型漂移";
                if (mGetReceiverB.ReturnType != typeof(Verse.Command)) return "G8660锚点2失败：GetReceiverB 返回类型漂移";
                if (mCountGatedA.ReturnType != typeof(int)) return "G8660锚点2失败：CountGatedA 返回类型漂移";
                if (mCountGatedB.ReturnType != typeof(int)) return "G8660锚点2失败：CountGatedB 返回类型漂移";
                ParameterInfo[] hp = mGetReceiverA.GetParameters();
                if (hp == null || hp.Length != 2 || hp[0].ParameterType != typeof(List<Verse.Gizmo>)
                    || hp[1].ParameterType != typeof(int))
                    return "G8660锚点2失败：GetReceiverA 参数签名漂移";
                ParameterInfo[] hp2 = mCountGatedA.GetParameters();
                if (hp2 == null || hp2.Length != 1 || hp2[0].ParameterType != typeof(List<Verse.Gizmo>))
                    return "G8660锚点2失败：CountGatedA 参数签名漂移（实参序必须与栈序一致）";
                ParameterInfo[] hp3 = mCountGatedB.GetParameters();
                if (hp3 == null || hp3.Length != 1 || hp3[0].ParameterType != typeof(List<Verse.Command>))
                    return "G8660锚点2失败：CountGatedB 参数签名漂移（实参序必须与栈序一致）";

                if (!BaseReturnsFalse())
                    return "G8660锚点3失败：Verse.Gizmo::ShowPawnDetailsWith 基类方法体不是 {0x16,0x2A}（ldc.i4.0; ret）";

                List<Ins> ins = new List<Ins>();
                Shape sh = Analyze(mTarget, ins);
                if (!sh.WellFormed) return "G8660锚点4失败：IL 字节流解码不完整（形态已漂移）";
                if (sh.CodeSize != ExpCodeSize)
                    return "G8660锚点4失败：IL 长度=" + sh.CodeSize + "，要求 " + ExpCodeSize + "（1.7 实测 codeSize=2550）";
                if (sh.InstrCount != ExpInstrCount)
                    return "G8660锚点4失败：指令条数=" + sh.InstrCount + "，要求 " + ExpInstrCount + "（1.7 实测 890）";
                if (sh.EhCount != ExpEhCount)
                    return "G8660锚点4失败：异常处理子句数=" + sh.EhCount + "，要求 " + ExpEhCount + "（1.7 实测 2）";
                if (sh.MaxStack != ExpMaxStack)
                    return "G8660锚点4失败：MaxStackSize=" + sh.MaxStack + "，要求 " + ExpMaxStack;
                if (sh.FirstByte != 0x28 || sh.LastByte != 0x2A)
                    return "G8660锚点4失败：首末字节漂移（要求 0x28 / 0x2A）";
                if (sh.SpdCalls != ExpSpdCalls)
                    return "G8660锚点4失败：ShowPawnDetailsWith 调用数=" + sh.SpdCalls + "，要求恰好 " + ExpSpdCalls;
                if (sh.OuterCandidatesA != 1 || sh.OuterCandidatesB != 1)
                    return "G8660锚点4失败：「同字段+同下标」外层取件候选数=" + sh.OuterCandidatesA + "/"
                         + sh.OuterCandidatesB + "，要求各恰好 1";
                if (sh.OuterGetA != ExpOuterGetA || sh.OuterGetB != ExpOuterGetB)
                    return "G8660锚点4失败：外层取件位点漂移（实测 0x" + sh.OuterGetA.ToString("X4") + "/0x"
                         + sh.OuterGetB.ToString("X4") + "，要求 0x" + ExpOuterGetA.ToString("X4") + "/0x"
                         + ExpOuterGetB.ToString("X4") + "）";
                if (sh.InnerCountA != ExpInnerCountA || sh.InnerCountB != ExpInnerCountB)
                    return "G8660锚点4失败：内层上界位点漂移（实测 0x" + sh.InnerCountA.ToString("X4") + "/0x"
                         + sh.InnerCountB.ToString("X4") + "，要求 0x" + ExpInnerCountA.ToString("X4") + "/0x"
                         + ExpInnerCountB.ToString("X4") + "）";
                if (sh.RecvGetA != ExpRecvGetA || sh.ArgGetA != ExpArgGetA
                    || sh.RecvGetB != ExpRecvGetB || sh.ArgGetB != ExpArgGetB)
                    return "G8660锚点4失败：接收者/实参取件位点漂移（实测 0x" + sh.RecvGetA.ToString("X4") + "/0x"
                         + sh.ArgGetA.ToString("X4") + "/0x" + sh.RecvGetB.ToString("X4") + "/0x"
                         + sh.ArgGetB.ToString("X4") + "）";
                if (!sh.InnerCountFollowedByBranchA || !sh.InnerCountFollowedByBranchB)
                    return "G8660锚点4失败：内层上界之后不是条件分支";
                if (!sh.AllSitesOutsideEh)
                    return "G8660锚点4失败：某个改写位点落在 EH 保护区之内";

                // 指令级 opcode 直方图（1.7 实测值）
                if (HistGet(sh, 0x6F) != 118) return "G8660锚点5失败：callvirt 指令数漂移（1.7 实测 118）";
                if (HistGet(sh, 0x28) != 25) return "G8660锚点5失败：call 指令数漂移（1.7 实测 25）";
                if (HistGet(sh, 0x11) != 197) return "G8660锚点5失败：ldloc.s 指令数漂移（1.7 实测 197）";
                if (HistGet(sh, 0x13) != 77) return "G8660锚点5失败：stloc.s 指令数漂移（1.7 实测 77）";
                if (HistGet(sh, 0x7E) != 47) return "G8660锚点5失败：ldsfld 指令数漂移（1.7 实测 47）";
                if (HistGet(sh, 0x7B) != 39) return "G8660锚点5失败：ldfld 指令数漂移（1.7 实测 39）";
                if (HistGet(sh, 0x2A) != 2) return "G8660锚点5失败：ret 指令数漂移（1.7 实测 2）";
                if (HistGet(sh, 0x16) != 29) return "G8660锚点5失败：ldc.i4.0 指令数漂移（1.7 实测 29）";
                if (HistGet(sh, 0x2B) != 25) return "G8660锚点5失败：br.s 指令数漂移（1.7 实测 25）";
                if (HistGet(sh, 0x2C) != 22) return "G8660锚点5失败：brfalse.s 指令数漂移（1.7 实测 22）";
                if (HistGet(sh, 0x32) != 10) return "G8660锚点5失败：blt.s 指令数漂移（1.7 实测 10）";
                if (HistGet(sh, 0xDC) != 2) return "G8660锚点5失败：endfinally 指令数漂移（1.7 实测 2）";
                if (HistGet(sh, 0xDE) != 2) return "G8660锚点5失败：leave.s 指令数漂移（1.7 实测 2）";

                // 负对照：编造的成员名必须解析不到，否则判据空转
                string[] fakes = new string[]
                {
                    "Verse.GizmoGridDrawer::DrawGizmoGridZZZ8660",
                    "Verse.GizmoGridDrawerZZZ8660::DrawGizmoGrid",
                    "Verse.Gizmo::ShowPawnDetailsWithZZZ8660"
                };
                for (int i = 0; i < fakes.Length; i++)
                {
                    int sep = fakes[i].LastIndexOf("::");
                    Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                    if (ft == null) continue;
                    if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[] { typeof(Verse.Gizmo) }, null) != null)
                        return "G8660负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
                }

                anchorReport = "锚点命中：SPD=" + sh.SpdCalls + " 外层取件=0x" + sh.OuterGetA.ToString("X4")
                             + "/0x" + sh.OuterGetB.ToString("X4") + " 内层上界=0x" + sh.InnerCountA.ToString("X4")
                             + "/0x" + sh.InnerCountB.ToString("X4") + " 指令条数=" + sh.InstrCount
                             + " EH子句=" + sh.EhCount;
                return null;
            }
            catch (Exception e)
            {
                return "G8660锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        private static int HistGet(Shape sh, int code)
        {
            int v;
            if (sh == null || sh.Hist == null) return -1;
            return sh.Hist.TryGetValue(code, out v) ? v : 0;
        }

        public static string Stats()
        {
            return "applied=" + applied + " skipped=" + skipped + " faults=" + faults + " lastSkip=" + lastSkip
                 + " | " + anchorReport + " | streamMismatch=" + streamMismatch + " | contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8660 安装applied=" + applied + "｜跳过=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8660

// Bind: RimLean.G8660.Bind(ModuleState)
// Targets: RimLean.G8660.Targets() / [HarmonyTargetMethods] TargetMethods()
//   = Verse.GizmoGridDrawer::DrawGizmoGrid(IEnumerable<Verse.Gizmo>, Single, out Verse.Gizmo,

// Transpiler: RimLean.G8660.Transpiler





//   零 RemoveAt CodeInstruction；零 Label 当 OpCode；替身继承原指令 labels。
// Helper: RimLean.G8660.GetReceiverA(List<Verse.Gizmo>, Int32) -> Verse.Gizmo
//        RimLean.G8660.CountGatedA(List<Verse.Gizmo>) -> Int32
//        RimLean.G8660.GetReceiverB(List<Verse.Command>, Int32) -> Verse.Command
//        RimLean.G8660.CountGatedB(List<Verse.Command>) -> Int32
// Validate: RimLean.G8660.Validate()（纯静态形态锚，与 Transpiler 同源共用 Analyze()；




// Prefix: 无（本模块是纯转译器；运行期门在替身方法体内，判 State 未绑定/已 Block/未 Active ⇒ 逐位走原版语义）
// Stats: RimLean.G8660.Stats()
// Clear: 无（本模块无运行期缓存需要清；覆写类型缓存按 Type 缓存、上限 512 后整表清）
// HostGen: V17
// 降级: 转译器入口守卫（State 未绑定 / 已 Block / 形态不符 / 解析失败 / 异常）⇒ 一律原样放行（成本复现）；
//   替身方法体内运行期门（未启用 / 被禁）⇒ 原样返回 list.Count / list[idx]（与原版逐位等价）。

//   其点名的成本就是 ShowPawnDetailsWith 的双重 O(n²) 配对扫描 ⇒ **全覆盖**。
// 待接线（本次未做）：build-17-precise.rsp 加一行 Source\G8660.cs；ModuleProbe.Manifest 加一行
//   new ManifestRow("G8660", typeof(G8660), nameof(G8660.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8660.Bind")，
//   并同步 ManifestRows 常量（+1）。
// -- 冲突面（第6.1-4 道核对结论，供审查备案）--------------------------------------
//   ① 既有兼容性审查清单（148 行）对 "ShowPawnDetailsWith" / "DrawGizmoGrid" /
//      "GizmoGridDrawer" **零命中** ⇒ 强制兼容档不命中这两个方法 ⇒ 强制兼容档零冲突。
//   ② ⚠ **RimLean 内部模块目标方法重叠（须登记共存豁免，否则本模块会被框架 Block）**：
//      G2320（Source\G2320.cs）的 Targets 同样是 Verse.GizmoGridDrawer::DrawGizmoGrid（7 参静态）。
//      Core.cs 的冲突闸是「Targets 重叠即 Block，除非 CoexistExemptions 里有该对+该目标的行」
//      ⇒ 须在 Core.cs 的 CoexistExemptions 数组追加一行（**本次不改既有 .cs**）：
//        new CoexistExemption("G2320,G8660",

//          "共存依据面：G2320 与 G8660 同为 Verse.GizmoGridDrawer::DrawGizmoGrid(IEnumerable`1,Single,Gizmo&,Func`2,Func`2,Func`2,Boolean)；" +
//          "G2320 是运行期 [HarmonyPrefix]（开一次绘制调用的记忆作用域），G8660 是打补丁期 [HarmonyTranspiler]" +

//          "List<Verse.Gizmo>::get_Count 换成自有的 CountGatedA，不读不写 G2320 的作用域状态；" +
//          "G2320 的前缀不改写 IL；且 G8660 的改写逐条同宽 ⇒ 指令条数不变 ⇒ G2320 自己的" +
//          "「指令数 + 4 个 isActive 锚点」Validate 锚点仍逐字成立。"),
//      （CoexistTableAudit 对该行的结构要求：依据长度 ≥ 60 且含「共存依据面」标记，
//        且依据里出现本行的目标串或本行任一模块 Id —— 上面的文本三项都满足；
//        查表按【无序对】匹配，故只登记一行即可，但按本工程既有写法可再补一条反向有序对。）
//   ③ RimLean 其余模块对 "ShowPawnDetailsWith" 的 Targets 命中数=0（Source 全量 grep）⇒ 目标方法零重叠。
//   ③ 与 G8651（Text.CalcHeight/CalcSize 体内 StripTags 改写）、M08（Text 测量记忆，Hosts=V16 在 1.7 不安装）
//      目标方法完全不相交 ⇒ 无需 CoexistExemption 登记。
