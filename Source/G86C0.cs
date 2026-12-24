using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // ==========================================================================
    
    //       模块 G86C0：DoButtons 内 Visible 求值缓存（3N → N），列表遍历趟数不变。
    
    //
    // ---- 成本主体（逐字引述） ------------------------------------------------
    //   「MainButtonsOnGUI 在 Layout 事件早退，其余每事件执行 DoButtons（可见数求和一趟每按钮
    //     Worker.Visible 虚属性、FindLastIndex 找最后可见按钮一趟再评估一轮 Visible、主绘制循环
    //     一趟共三趟全表遍历）再对全按钮逐个 hotKey.KeyDownEvent 轮询（每按钮先求值 Worker.Disabled
    //     再查 hotKey），合计每非 Layout 事件约 4N 次虚属性链式求值、每帧合计 Worker 属性求值达
    //     按钮数×(3×事件数+1) 次。」
    //
    // ---- 1.7 真 IL 实读（宿主 Assembly-CSharp.dll sha256 前16 = 11d7c9faf52be229 / 15,648,256 B；
    
    
    
    //       private instance void / 0 参 / Assembly-CSharp.dll）
    
    
    //        （N 次 Visible 求值 之一）
    
    
    
    //        （N 次 Visible 求值 之二）
    
    
    
    //     => get_Visible 在一次 DoButtons 内被求值 3N 次；全表遍历 3 趟（与成本描述逐字一致）。
    //
    
    
    //       （EventType.Layout=8，唯一早退，逐字为真）
    
    //
    // ---- 热键那趟由既有 G2369 消除（本模块不动它） -------------------------------
    //   G2369 是挂在 MainButtonsOnGUI 上的纯插入型转译器：在 call DoButtons 之后插入
    
    
    //   G2369 校验通过，宿主代际 = V17 => G2369 已安装并会生效。
    //   => 本模块的剩余待消面 = DoButtons 内部三趟遍历 + Visible 三次重复求值。
    //
    // ---- 机制：把「一趟求值、三处复用」的 Visible 缓存前置到 DoButtons 入口 ----------
    
    //       => 每按钮每事件只求值 1 次 Visible（3N -> N），结果放进可复用的 bool[] 缓冲。
    
    
    //       （栈形与原版逐字等价：原版是 [worker]->[bool]，新版是 [worker]->[]->[cache]->[cache,i]->[bool]）
    
    //       call FindLastVisibleIndex(List<MainButtonDef>, Predicate<MainButtonDef>)
    
    //       => 谓词不再被调用，FindLastIndex 的那一趟全表遍历变成对 bool[] 的逆向扫描。
    //   => 一次 DoButtons 仍遍历 allButtonsInOrder 3 趟（填充缓存 + 计数 + 绘制），
    //      Visible 虚链求值由 3N 降为 N。
    //
    // ---- 行为等价的 IL 依据（逐实现下钻：必须下钻每个被缓存表达式的实现） ----------
    //   get_Visible 在全程序集只有两个实现（实测全量符号检索 get_Visible）：
    
    //        读 ModsConfig::get_IdeologyActive、MainButtonDef::validWithClassicIdeo、
    //           Find::get_IdeoManager -> IdeoManager::classicMode、MainButtonDef::buttonVisible。
    
    
    //        => 唯一依赖可变世界状态的那个实现。
    
    //   MechTab::get_Disabled 自带引擎侧 180 tick 缓存：
    //     lastDisabledCheckTick(long) / lastDisabledCheckMapId(int) / lastDisabled(bool)
    //     => 命中条件：TicksGame - lastDisabledCheckTick < 180 且 mapId 相同 => 180 tick 内返回值恒定。
    //
    
    
    //     MainButtonDef::buttonVisible        <- 仅 MainButtonDef::.ctor
    //     MainButtonDef::validWithClassicIdeo <- 仅 MainButtonDef::.ctor
    //     MainButtonDef::minimized            <- 零 IL 写点（Def 载入期反射赋值）
    //     IdeoManager::classicMode             <- 仅 Page_ChooseIdeoPreset::PostOpen / DoNext
    //     ModsConfig::ideologyActive           <- 仅 ModsConfig::RecacheActiveMods
    //     WorldRoutePlanner::active            <- 仅 WorldRoutePlanner::Start / Stop
    //     WorldRoutePlanner::currentFormCaravanDialog <- 仅 WorldRoutePlanner::Start / Stop
    //     TilePicker::active                   <- 仅 TilePicker::StartTargeting_NewTemp / StopTargetingInt
    //     TilePicker::allowEscape              <- 仅 TilePicker::StartTargeting_NewTemp
    //     WorldInterface::tilePicker           <- 仅 WorldInterface::.ctor
    //   => 没有任何一个写点落在「底栏一次 DoButtons 调用内」会执行的代码里。
    //   一次 DoButtons 内真正会执行到的写代码只有 MainButtonWorker::DoButton 链：
    //     DoButton -> Widgets.ButtonTextSubtle（IMGUI 控件）-> InterfaceTryActivate ->
    //     MainButtonWorker::Activate（抽象，rid=26090 无体）=> 只有两个覆写：
    //       MainButtonWorker_ToggleTab::Activate   -> MainTabsRoot::ToggleTab（开/关标签页）
    //       MainButtonWorker_ToggleWorld::Activate -> WorldRenderer::wantedMode /
    //                                 WorldInterface::Reset（实读 254 字节，只写 everReset /
    //                                 inspectPane / SelectedTile / GameInitData.startingTile，
    //                                 不碰 TilePicker::active / allowEscape）/
    //                                 MainTabsRoot::EscapeCurrentTab / 音效 / 教学
    //   => 「Visible 在一次 DoButtons 内不变」由 IL 写点全集闭合证明。
    //
    // ---- 一处必须如实声明的行为面（behavior_risk = 中，非零） ---------------------
    //   原版趟3的 get_Visible 是「逐按钮、夹在 DoButton 之间」求值的；本模块把它提前到入口统一求值。
    //   两者只有在「某次 DoButton 改变了后续按钮的可见性」时才会不同 —— 由上面的写点全集，
    //   原版程序集内不存在这种写者。第三方 mod 若覆写 MainButtonWorker.get_Visible 并在 getter
    //   里做副作用（与 G2369 对 get_Disabled 的同款声明），本模块的求值次数会变（3 -> 1）。
    //   本模块只保证原版语义不变，不保证「mod 在 getter 里做副作用」这种写法。
    //
    // ---- 五项核查 ---------------------------------------------------------
    //   1 契约首句含「安全阀：」✓  2 不含预计提升百分比 ✓  3 Targets() 逐字目标方法 + [HarmonyTargetMethods] ✓
    
    
    //     漂移返回非 null 自 Block；不引用运行时状态、不加运行时门前置、不写死 token 字节锚、
    //     不解析编译生成字段名 ✓
    //   5 运行时降级门：Transpiler 的 Blocked 守卫 / 解析失败 / 形态不符 / 异常 一律 return codes
    //     （原版 IL，一字节不改）；catch 绝不 return false、绝不半改写、绝不抛；
    //     State.Blocked 守卫放在 Transpiler 入口（G8118 同形态模板的既定位置；本模块是纯转译器，
    //     没有 void Prefix，若把该守卫放进 Prefix 则转译后的方法体照样执行、守卫形同虚设，
    //     故按同形态模板放在 Transpiler 入口）；锚点找不到 = 原样放行；manifest 尾注 ✓
    // ==========================================================================
    [LeanModule("G86C0", "MainButtonsRoot.DoButtons 可见性缓存：Visible 虚链求值由 3N 降为 N（列表仍遍历 3 趟：填充缓存+计数+绘制）", 2, HostGen.V17), HarmonyPatch]
    public static class G86C0
    {
        public static ModuleState State;
        public const string ContractId = "G86C0.D9.2-005.dobuttons-visible-single-eval.v1";
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立时安装 —— RimWorld.MainButtonsRoot::DoButtons " +
            "codeSize=320 / private instance void / 0 参 / Assembly-CSharp.dll / 零异常处理子句 / " +
            "首字节 0x22(ldc.r4) 末字节 0x2A(ret) / 指令级 opcode 计数（callvirt=14 ldfld=10 call=3 " +
            "ldftn=1 ret=1 等其余计数）/ token 解析目标计数（MainButtonWorker::get_Visible=2、" +
            "List<MainButtonDef>::FindLastIndex=1、MainButtonWorker::DoButton=1、List<MainButtonDef>::get_Item=5、" +
            "MainButtonDef::get_Worker=3、MainButtonsRoot::allButtonsInOrder=8）；任一项不等实测值即 Block，" +
            "永不安装。" +
            "本模块消除的目标成本中" +
            "【DoButtons 内部三趟全表遍历（可见计数 + FindLastIndex + 绘制）与 Visible 每按钮每事件三次重复求值】" +
            "这一部分：机制是纯转译器 —— 入口插 3 条填一次可见性缓存（bool[] 复用缓冲），" +
            "趟1与趟3的 callvirt get_Visible 两处原地换成 pop/ldsfld/ldloc/ldelem.u1，" +
            "趟2的 callvirt List<MainButtonDef>::FindLastIndex 原地换成 call FindLastVisibleIndex" +
            "（栈形与原版逐字等价）。" +
            "一次 DoButtons 仍遍历 allButtonsInOrder 三趟（填充缓存 + 计数 + 绘制）——**全表遍历趟数未减**；" +
            "消掉的是 Visible 虚链求值：**3N 次 → N 次**（一趟1 计数 + 一趟3 绘制各自那次求值都改为读缓存），" +
            "以及趟2 FindLastIndex 谓词里的 N 次求值（改为扫缓存，不再回调谓词）。" +
            "【不在本模块范围】热键轮询趟（MainButtonsOnGUI 的 N 次 get_Disabled + N 次 KeyDownEvent）" +
            "由既有 G2369 消除（非 keyDown 事件整趟跳过）；keyDown 事件上的那一趟是功能必需路径" +
            "（Event::Use + InterfaceTryActivate），不可消。";

        // ⚠ 必须 public：被改写的 IL 在 Assembly-CSharp 里执行，
        
        //   写入面只有本模块自己（入口缓存 + 两处读），无外部可写入口。
        public static bool[] VisibleCache;

        private static long applied, skipped, faults;
        // ★ RimLean 诊断打点：Slot=manifest 行号(492)，在 FillVisibleCache/FindLastVisibleIndex 的真实分支处计数。
        private const int Slot = 491;
        private static string lastSkip = "";
        private static string slotDiag = "";
        private static bool resolved;
        private static MethodInfo mTarget, mFill, mFindLast;
        private static FieldInfo fList, fCache;

        /// <summary>manifest 锚：ModuleProbe 用 nameof(G86C0.Bind) 定位本方法，缺了整个 dll 编不出来。</summary>
        public static void Bind(ModuleState state) { State = state; }

        /// <summary>打补丁期守卫：State 未绑定 或 已被框架 Block ⇒ 原样放行。
        /// ⚠ **不得**在这里查「!State.Active」：Harmony 在 Patch() 期调用转译器，
        ///   而 ModuleState.Active 默认 false（Core.cs 在 Patch 之后才置 true）
        
        ///   本模块无运行期门需求（缓存逐帧自填、语义与原版逐字等价），故此处不设 Active 门。</summary>
        private static bool Blocked() { return State == null || State.Blocked; }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                MethodInfo m = AccessTools.Method(typeof(RimWorld.MainButtonsRoot), "DoButtons", new Type[0], null);
                if (m == null) return new MethodBase[0];
                return new MethodBase[] { m };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mTarget = AccessTools.Method(typeof(RimWorld.MainButtonsRoot), "DoButtons", new Type[0], null);
                mFill = typeof(G86C0).GetMethod("FillVisibleCache", BindingFlags.Public | BindingFlags.Static,
                                                null, new Type[] { typeof(List<RimWorld.MainButtonDef>) }, null);
                mFindLast = typeof(G86C0).GetMethod("FindLastVisibleIndex", BindingFlags.Public | BindingFlags.Static,
                                                null, new Type[] { typeof(List<RimWorld.MainButtonDef>), typeof(Predicate<RimWorld.MainButtonDef>) }, null);
                fList = AccessTools.Field(typeof(RimWorld.MainButtonsRoot), "allButtonsInOrder");
                fCache = typeof(G86C0).GetField("VisibleCache", BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception)
            {
                mTarget = null; mFill = null; mFindLast = null; fList = null; fCache = null;
            }
        }

        // ---- 被改写 IL 调用的 helper（参数全为引用类型，无 out/ref/byref）----------
        //   FillVisibleCache：每按钮求值一次 Visible 并写入复用缓冲。
        //   语义与原版「趟1的求值」逐字一致：同序（前向）、同次数（N 次）、同副作用面
        //   （MainButtonDef::get_Worker 的惰性建实例与 MainButtonWorker::get_Visible 的读取）。
        public static void FillVisibleCache(List<RimWorld.MainButtonDef> list)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int n = list.Count;                      // 与原版 get_Count 同一失败形态（null ⇒ NRE）
            bool[] cache = VisibleCache;
            if (cache == null || cache.Length < n)
            {
                cache = new bool[n < 8 ? 8 : n];
                VisibleCache = cache;
            }
            for (int i = 0; i < n; i++) cache[i] = list[i].Worker.Visible;
            if (meter) ModuleProbe.Hit(Slot);
        }

        // ---- 替身：原版 List<MainButtonDef>.FindLastIndex(Predicate<MainButtonDef>) -----
        
        //   第二个参数（谓词）原版会逐元素调用，本替身不调用 —— 由 Visible 缓存已在前置段求值完毕，
        //   谓词体内只有 MainButtonDef::get_Worker + MainButtonWorker::get_Visible 两次读取，
        //   其返回值与缓存值逐字相同（get_Visible 对同一帧内同一按钮幂等）。
        public static int FindLastVisibleIndex(List<RimWorld.MainButtonDef> list, Predicate<RimWorld.MainButtonDef> ignored)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (list == null) throw new ArgumentNullException("list");
            bool[] cache = VisibleCache;
            if (cache == null) { if (meter) ModuleProbe.Miss(Slot); return -1; }
            int n = list.Count;
            for (int i = n - 1; i >= 0; i--)
                if (i < cache.Length && cache[i]) { if (meter) ModuleProbe.Hit(Slot); return i; }
            if (meter) ModuleProbe.Hit(Slot);
            return -1;
        }

        // ---- 形态锚：与 Validate 同路径的 GetILAsByteArray 字节流扫描 ---------------
        private sealed class Shape
        {
            public bool WellFormed;
            public bool HeadIsLdcR4;
            public int GetVisible, FindLastIndex, DoButton, GetItem, GetWorker, AllButtons;
            public readonly Dictionary<int, int> Hist = new Dictionary<int, int>();
        }

        // ⚠ opcode 宽度表由 CLR 的 System.Reflection.Emit.OpCodes 现场生成（权威），
        
        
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

        private static bool IsListOfMainButtonDef(Type t)
        {
            if (t == null || !t.IsGenericType) return false;
            if (t.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] ga = t.GetGenericArguments();
            return ga.Length == 1 && ga[0] == typeof(RimWorld.MainButtonDef);
        }

        private static MethodInfo SafeResolveMethod(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveMethod(token) as MethodInfo; }  // 修CS0266: ResolveMethod返回MethodBase,需显式转MethodInfo
            catch (Exception) { return null; }
        }

        private static FieldInfo SafeResolveField(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveField(token); }
            catch (Exception) { return null; }
        }

        private static Shape ScanShape(byte[] il, Module mod)
        {
            Shape s = new Shape();
            if (il == null || il.Length == 0) return s;
            int i = 0;
            bool first = true;
            bool ok = true;
            while (i < il.Length)
            {
                int code = il[i]; i++;
                int width;
                if (code == 0xFE)
                {
                    if (i >= il.Length) { ok = false; break; }
                    int b2 = il[i]; i++;
                    code = 0xFE00 | b2;
                    int w2;
                    if (!OpWidths.TryGetValue(code, out w2)) { ok = false; break; }
                    if (w2 < 0)
                    {
                        if (i + 4 > il.Length) { ok = false; break; }
                        int sw = BitConverter.ToInt32(il, i);
                        if (sw < 0 || i + 4 + 4 * sw > il.Length) { ok = false; break; }
                        i += 4 + 4 * sw;
                        if (first) { s.HeadIsLdcR4 = false; first = false; }
                        s.Hist[code] = s.Hist.ContainsKey(code) ? s.Hist[code] + 1 : 1;
                        continue;
                    }
                    width = w2;
                }
                else
                {
                    int w1;
                    if (!OpWidths.TryGetValue(code, out w1)) { ok = false; break; }
                    if (w1 < 0) { ok = false; break; }
                    width = w1;
                }
                if (first) { s.HeadIsLdcR4 = (code == 0x22); first = false; }   
                if (i + width > il.Length) { ok = false; break; }
                s.Hist[code] = s.Hist.ContainsKey(code) ? s.Hist[code] + 1 : 1;
                if (code == 0x6F && width == 4)
                {
                    MethodInfo mi = SafeResolveMethod(mod, BitConverter.ToInt32(il, i));
                    if (mi != null)
                    {
                        Type dt = mi.DeclaringType;
                        if (dt == typeof(RimWorld.MainButtonWorker))
                        {
                            if (mi.Name == "get_Visible") s.GetVisible++;
                            else if (mi.Name == "DoButton") s.DoButton++;
                        }
                        else if (dt == typeof(RimWorld.MainButtonDef) && mi.Name == "get_Worker") s.GetWorker++;
                        else if (IsListOfMainButtonDef(dt))
                        {
                            if (mi.Name == "FindLastIndex") s.FindLastIndex++;
                            else if (mi.Name == "get_Item") s.GetItem++;
                        }
                    }
                }
                else if (code == 0x7B && width == 4)
                {
                    FieldInfo fi = SafeResolveField(mod, BitConverter.ToInt32(il, i));
                    if (fi != null && fi.DeclaringType == typeof(RimWorld.MainButtonsRoot)
                        && fi.Name == "allButtonsInOrder") s.AllButtons++;
                }
                i += width;
            }
            s.WellFormed = ok && i == il.Length;
            return s;
        }

        
        private static bool IsCallvirtOn(CodeInstruction ci, string typeFullName, string methodName)
        {
            if (ci == null || ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != methodName) return false;
            if (mb.DeclaringType == null) return false;
            return mb.DeclaringType.FullName == typeFullName;
        }

        private static bool IsListCallvirt(CodeInstruction ci, string methodName)
        {
            if (ci == null || ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != methodName) return false;
            return IsListOfMainButtonDef(mb.DeclaringType);
        }

        
        
        //   **System.Reflection.Emit.RuntimeLocalBuilder**（Harmony 3 用 ILGenerator 复刻原方法局部变量），
        
        //   ⇒ 本模块**不重建**局部变量加载指令，而是**原样复制**原指令（opcode + operand 逐字相同）：
        //       复制体与原版加载的是同一个局部变量 ⇒ 语义逐字等价，
        
        private static bool IsLocalLoad(CodeInstruction ci)
        {
            if (ci == null) { slotDiag = "null_ci"; return false; }
            string n = ci.opcode.Name;
            if (n == null) { slotDiag = "null_opname"; return false; }
            if (n.StartsWith("ldloca", StringComparison.Ordinal)) { slotDiag = "ldloca:" + n; return false; }  // 取址 ≠ 取值
            if (!n.StartsWith("ldloc", StringComparison.Ordinal)) { slotDiag = "not_ldloc:" + n; return false; }
            object o = ci.operand;
            if (o is LocalBuilder) return true;
            if (o is int || o is short || o is byte) return true;    // 兼容旧版 Harmony 的 int 槽号形态
            slotDiag = "operandType=" + (o == null ? "null" : o.GetType().FullName);
            return false;
        }

        private static CodeInstruction CloneLoad(CodeInstruction src)
        {
            
            
            // 原指令与克隆体两条上，Harmony 发射可能报重复 label。故克隆体保持空 labels，
            // 不再调用 KeepLabels（KeepLabels 只用于整条替换、原指令不入流的替身）。
            return new CodeInstruction(src.opcode, src.operand);
        }

        /// <summary>把原指令身上的 label 逐个搬到替身上（分支落点绝不能丢）。
        /// ⚠ 实测（Harmony 3.0 报 "branches to a label that no instruction carries"）：
        
        
        ///   ⇒ 把它换成 call helper 时若不搬 label，Harmony 3 会拒绝发射整个补丁。</summary>
        private static CodeInstruction KeepLabels(CodeInstruction orig, CodeInstruction rep)
        {
            if (orig == null || rep == null) return rep;
            if (orig.labels == null || rep.labels == null) return rep;
            for (int i = 0; i < orig.labels.Count; i++)
            {
                Label l = orig.labels[i];
                if (l == null) continue;
                if (!rep.labels.Contains(l)) rep.labels.Add(l);
            }
            return rep;
        }

        private static int LocalIndexOf(CodeInstruction ci)
        {
            try
            {
                LocalBuilder lb = ci.operand as LocalBuilder;
                if (lb != null) return lb.LocalIndex;
                if (ci.operand is int) return (int)ci.operand;
            }
            catch (Exception ex) { slotDiag = "LocalIndex_ERR:" + ex.GetType().Name; }
            return -1;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            // ⛔ 绝不 return null：转译器返回 null 会让 Harmony 发射出空方法体（等于删掉原方法）。
            
            if (__instructions == null) throw new InvalidOperationException("G86C0 Transpiler 入参 __instructions 为 null，拒绝安装（禁止 return null 以免清空方法体）");
            // 先 IL.Copy 快照再在副本上工作，入参指令对象不再作为输出流透传；守卫/catch 返回未改副本。
            List<CodeInstruction> src = IL.Copy(__instructions);
            try
            {
                Resolve();

                // 守卫1：降级门 —— Blocked 时原样放行。
                if (Blocked()) { skipped++; lastSkip = "G01"; return src; }

                // 守卫2：靶体形态 —— 有异常处理子句时改写会破坏 EH 结构 => 原样放行。
                MethodBody mb = __original == null ? null : __original.GetMethodBody();
                if (mb == null || mb.ExceptionHandlingClauses.Count != 0) { skipped++; lastSkip = "G02"; return src; }

                // 守卫3：注入指令的操作数必须解析得到，否则发射即崩 => 原样放行。
                if (mTarget == null || mFill == null || mFindLast == null || fList == null || fCache == null)
                { skipped++; lastSkip = "G03"; return src; }

                // 守卫4：同路径形态锚（与 Validate 同一份 GetILAsByteArray 扫描）。
                Shape sh = ScanShape(mb.GetILAsByteArray(), mTarget.Module);  // 修CS1061: MethodBody无Module属性,取自MethodInfo
                if (!sh.WellFormed) { skipped++; lastSkip = "G04"; return src; }
                if (!sh.HeadIsLdcR4) { skipped++; lastSkip = "G05"; return src; }
                if (sh.GetVisible != 2 || sh.FindLastIndex != 1 || sh.DoButton != 1
                    || sh.GetItem != 5 || sh.GetWorker != 3 || sh.AllButtons != 8) { skipped++; lastSkip = "G06"; return src; }

                
                List<int> visSites = new List<int>();
                for (int i = 0; i < src.Count; i++)
                    if (IsCallvirtOn(src[i], "RimWorld.MainButtonWorker", "get_Visible")) visSites.Add(i);
                if (visSites.Count != 2) { skipped++; lastSkip = "G07"; return src; }

                
                //   （复制原指令本体，不重算槽号 —— 理由见 IsLocalLoad 上方注释）
                CodeInstruction[] idxLoads = new CodeInstruction[2];
                string slotInfo = "";
                for (int k = 0; k < 2; k++)
                {
                    int site = visSites[k];
                    int j = site - 1;
                    while (j >= 0 && !IsListCallvirt(src[j], "get_Item")) j--;
                    if (j < 1) { skipped++; lastSkip = "G08"; return src; }
                    if (!IsLocalLoad(src[j - 1])) { skipped++; lastSkip = "G09:" + slotDiag; return src; }
                    idxLoads[k] = CloneLoad(src[j - 1]);
                    slotInfo += (k == 0 ? "" : ",") + LocalIndexOf(src[j - 1]);
                }
                slotDiag = slotInfo;

                
                int flSite = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!IsListCallvirt(src[i], "FindLastIndex")) continue;
                    if (flSite >= 0) { skipped++; lastSkip = "G10"; return src; }
                    flSite = i;
                }
                if (flSite < 0) { skipped++; lastSkip = "G11"; return src; }

                List<CodeInstruction> outIl = new List<CodeInstruction>(src.Count + 8);

                
                //   （方法入口处栈为空，插入不破坏任何栈平衡；原版指令一条不删不改不换序）
                outIl.Add(new CodeInstruction(OpCodes.Ldarg_0));
                outIl.Add(new CodeInstruction(OpCodes.Ldfld, fList));
                outIl.Add(new CodeInstruction(OpCodes.Call, mFill));

                for (int i = 0; i < src.Count; i++)
                {
                    if (i == visSites[0])
                    {
                        
                        
                        // ⚠ 替身的第一条要继承原指令身上的 label（它可能正是某条分支的落点）。
                        outIl.Add(KeepLabels(src[i], new CodeInstruction(OpCodes.Pop)));
                        outIl.Add(new CodeInstruction(OpCodes.Ldsfld, fCache));
                        outIl.Add(idxLoads[0]);
                        outIl.Add(new CodeInstruction(OpCodes.Ldelem_U1));
                        continue;
                    }
                    if (i == visSites[1])
                    {
                        outIl.Add(KeepLabels(src[i], new CodeInstruction(OpCodes.Pop)));
                        outIl.Add(new CodeInstruction(OpCodes.Ldsfld, fCache));
                        outIl.Add(idxLoads[1]);
                        outIl.Add(new CodeInstruction(OpCodes.Ldelem_U1));
                        continue;
                    }
                    if (i == flSite)
                    {
                        
                        // 新版：call FindLastVisibleIndex（[list, delegate] -> [int]，栈形逐字等价）
                        
                        outIl.Add(KeepLabels(src[i], new CodeInstruction(OpCodes.Call, mFindLast)));
                        continue;
                    }
                    outIl.Add(src[i]);
                }
                applied++;
                return outIl;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G86C0转译异常/" + (ex == null ? "null" : ex.GetType().Name); } catch (Exception) { }
                return src;      // fail-closed：原样放行，绝不半改
            }
        }

        public static string Validate()
        {
            try
            {
                Resolve();                       // ★ 开头必须 Resolve()
                if (mTarget == null) return "G86C0锚点1失败：RimWorld.MainButtonsRoot::DoButtons 解析不到";
                MethodInfo mi = mTarget;
                if (mi.Name != "DoButtons") return "G86C0锚点1失败：靶方法名称漂移";
                if (mi.DeclaringType != typeof(RimWorld.MainButtonsRoot))
                    return "G86C0锚点1失败：靶方法声明类型是 " + mi.DeclaringType.FullName;
                if (mi.IsStatic) return "G86C0锚点1失败：DoButtons 应为实例方法";
                if (mi.IsVirtual) return "G86C0锚点1失败：DoButtons 变成 virtual";
                if (mi.ReturnType != typeof(void)) return "G86C0锚点1失败：DoButtons 返回类型非 void";
                if (mi.GetParameters().Length != 0) return "G86C0锚点1失败：DoButtons 参数数不为 0";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G86C0锚点1失败：靶方法所属模块漂移";
                if (mFill == null) return "G86C0锚点2失败：helper FillVisibleCache 解析不到";
                if (mFindLast == null) return "G86C0锚点2失败：helper FindLastVisibleIndex 解析不到";
                if (fList == null) return "G86C0锚点2失败：MainButtonsRoot::allButtonsInOrder 字段解析不到";
                if (fCache == null) return "G86C0锚点2失败：VisibleCache 字段解析不到";
                ParameterInfo[] hp = mFindLast.GetParameters();
                if (hp == null || hp.Length != 2 || hp[0].ParameterType != typeof(List<RimWorld.MainButtonDef>)
                    || hp[1].ParameterType != typeof(Predicate<RimWorld.MainButtonDef>))
                    return "G86C0锚点2失败：FindLastVisibleIndex 参数签名漂移（byref 风险）";

                MethodBody body = mi.GetMethodBody();
                if (body == null) return "G86C0锚点3失败：DoButtons 没有方法体";
                if (body.ExceptionHandlingClauses.Count != 0)
                    return "G86C0锚点3失败：DoButtons 出现异常处理子句，改写会破坏 EH 结构";
                byte[] il = null;
                try { il = body.GetILAsByteArray(); }
                catch (Exception) { return "G86C0锚点3失败：IL 读取失败"; }
                if (il == null || il.Length != 320)
                    return "G86C0锚点3失败：IL 长度=" + (il == null ? -1 : il.Length) + "，要求 320（1.7 实测 codeSize=320）";
                if (il[0] != 0x22 || il[il.Length - 1] != 0x2A)
                    return "G86C0锚点3失败：首末字节漂移（要求 0x22 / 0x2A）";

                Shape sh = ScanShape(il, mi.Module);
                if (!sh.WellFormed) return "G86C0锚点4失败：IL 字节流解码不完整（形态已漂移）";
                if (!sh.HeadIsLdcR4) return "G86C0锚点4失败：方法首条指令不再是 ldc.r4";
                if (sh.GetVisible != 2)
                    return "G86C0锚点4失败：get_Visible 调用数=" + sh.GetVisible + "，要求恰好 2（1.7 实测 2）";
                if (sh.FindLastIndex != 1)
                    return "G86C0锚点4失败：List<MainButtonDef>::FindLastIndex 调用数=" + sh.FindLastIndex + "，要求恰好 1（1.7 实测 1）";
                if (sh.DoButton != 1)
                    return "G86C0锚点4失败：MainButtonWorker::DoButton 调用数=" + sh.DoButton + "，要求恰好 1（1.7 实测 1）";
                if (sh.GetItem != 5)
                    return "G86C0锚点4失败：List<MainButtonDef>::get_Item 调用数=" + sh.GetItem + "，要求恰好 5（1.7 实测 5）";
                if (sh.GetWorker != 3)
                    return "G86C0锚点4失败：MainButtonDef::get_Worker 调用数=" + sh.GetWorker + "，要求恰好 3（1.7 实测 3）";
                if (sh.AllButtons != 8)
                    return "G86C0锚点4失败：allButtonsInOrder 读取数=" + sh.AllButtons + "，要求恰好 8（1.7 实测 8）";

                
                if (HistGet(sh, 0x6F) != 14) return "G86C0锚点5失败：callvirt 指令数漂移";
                if (HistGet(sh, 0x7B) != 10) return "G86C0锚点5失败：ldfld 指令数漂移";
                if (HistGet(sh, 0x28) != 3) return "G86C0锚点5失败：call 指令数漂移";
                if (HistGet(sh, 0x11) != 16) return "G86C0锚点5失败：ldloc.s 指令数漂移";
                if (HistGet(sh, 0x13) != 8) return "G86C0锚点5失败：stloc.s 指令数漂移";
                if (HistGet(sh, 0xFE06) != 1) return "G86C0锚点5失败：ldftn 指令数漂移";
                if (HistGet(sh, 0x2A) != 1) return "G86C0锚点5失败：ret 指令数漂移";

                // 负对照：编造的成员名必须解析不到，否则判据空转
                string[] fakes = new string[] {
                    "RimWorld.MainButtonsRoot::DoButtonsZZZ8600",
                    "RimWorld.MainButtonsRootZZZ8600::DoButtons",
                    "RimWorld.MainButtonWorkerZZZ8600::get_Visible",
                    "RimWorld.MainButtonDefZZZ8600::get_Worker"
                };
                for (int i = 0; i < fakes.Length; i++)
                {
                    int sep = fakes[i].LastIndexOf("::");
                    Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                    if (ft == null) continue;
                    if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0], null) != null)
                        return "G86C0负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
                }
                return null;
            }
            catch (Exception e)
            {
                return "G86C0锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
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
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G86C0 安装applied=" + applied + "｜跳过=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}

// Id: G86C0

// Bind: RimLean.G86C0.Bind(ModuleState)
// Targets: RimLean.G86C0.Targets() / [HarmonyTargetMethods] TargetMethods()

// Transpiler: RimLean.G86C0.Transpiler（原地 opcode/operand 改写；零 RemoveAt CodeInstruction；零 Label 当 OpCode）



// Helper: RimLean.G86C0.FillVisibleCache(List<MainButtonDef>)
//        RimLean.G86C0.FindLastVisibleIndex(List<MainButtonDef>, Predicate<MainButtonDef>)

//       热键轮询趟由已安装的 G2369 消除（keyDown 事件那一趟是功能必需路径，不可消）。
// 待接线：build-17-precise.rsp 加一行 Source\G86C0.cs；ModuleProbe.Manifest 加一行
//   new ManifestRow("G86C0", typeof(G86C0), nameof(G86C0.Bind), ProbeSideFx.UNKNOWN, "RimLean.G86C0.Bind")，
//   并同步 ManifestRows 常量。
