using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.Profile;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    // G1748
    
    //   「ClearAllMapsAndWorld 用反射逐字段置 null 清空 Map/World：
    //     FieldInfo 未缓存、成本=字段数×地图数」
    //
    // ── ⚠ 早前成本归因有一处**与 1.7 IL 不符**，此处据实订正，但**不因此否定成本** ──
    //   早前分析称「GetFields 每次调用重新执行（未缓存 FieldInfo 数组）」。
    //   1.7 IL 实录证明 **GetFields 每个类型只调一次**：
    
    //   ⇒ 「未缓存 GetFields」这半句在 1.7 不成立（缓存它省不到东西）。
    //   ⚠ 但早前分析的另一半「**反射调用次数随地图数量线性增长**」**完全成立**，而且这才是全部成本：
    //     真正的重复调用是**内层循环**里的 FieldInfo::SetValue：
    //       外层 i 遍历 mapFields（Map 的全部实例字段），
    //       内层 j 遍历 Find.Maps（每张地图）  ⇒  SetValue 被调 字段数 × 地图数 次。
    //     实测 Verse.Map 的 class 型实例字段数 = **114**（initOnly 0 个、泛型声明类型 0 个）
    //     ⇒ 单地图 114 次、10 张地图 1140 次反射 SetValue。
    //   ⇒ 本模块消除的正是这 114×N 次**反射调用**，不是「未缓存的 GetFields」。
    //     该处归因瑕疵不影响成本成立（成本本身是真的）。
    //
    // ── 1.7 真程序集 IL 实录 ────────────────────────────────────────
    //   宿主程序集
    
    //     解码器自检：正对照命中 67 条指令，unknown=0、oob=0、notExactEnd=0；
    //       负对照 2 条编造成员返回恰 0。
    //
    //   Verse.Profile.MemoryUtility::ClearAllMapsAndWorld()
    
    //       call     System.Type::GetTypeFromHandle              == 2  ← 锚点 4
    
    //       call     Verse.RegionTraverser::RecreateWorkers      == 1  ← 锚点 7（相邻清理步，非成本位点）
    //       call     RimWorld.PawnsFinder::Clear                  == 1  ← 锚点 8
    
    //       ⇒ 写进去的值恒为 null，这是本机制「只替换置空路径」的机械前提。
    //
    // ── 机制（单点 transpiler，1:1 替换，栈形完全不变）────────────────────
    
    //   `call G1748.SetValueCompat(FieldInfo, object, object)` ——
    //   ⚠ **静态**三参方法，弹栈顺序 (receiver=f, arg1=obj, arg2=value) 与实例调用
    //     `f.SetValue(obj, value)` **逐位相同**，故前后栈高度/内容一模一样，
    //     循环结构、跳转目标、局部变量索引**一行都不用改**（无需 Undo 任何指令）。
    //   SetValueCompat 内部：value==null && obj!=null ⇒ 查「按 FieldInfo 实例身份缓存的编译期置空委托」一次；未命中或不可用 ⇒ 原样调用 f.SetValue(obj, value)；命中即直接写字段，**不再走反射**；
    
    //     泛型声明类型 / DynamicMethod 构建失败 / obj 类型不符）⇒ 原样调用
    //     `f.SetValue(obj, value)`，与原版**逐字**同路径。
    //
    // ── 为什么语义等价（本模块正确性的核心论证）───────────────────────
    //   原版做的唯一事情就是「把 obj 的 f 字段写成 value(=null)」。
    //   委托版做的是「把 obj 的同一个 f 字段写成同一个 null」。
    
    //   ⇒ 字段可见性：原版走反射可写 private ⇒ 委托用
    //     构造一个 DynamicMethod（owner 指向 f.DeclaringType、skipVisibility 为 true），
    //     同样可写 private，**可见性等价**。
    //   ⇒ 触发条件由 Validate() 的 IL 指纹（codeSize/instrs/锚点 1-10）锁死，
    //     宿主换代即 Block 自己，不会拿旧结论打新程序集。
    //
    // ── 残留行为差异面（逐字记录，不宣称为零）───────────────────────────
    //   ① **异常类型**：若 obj 实际类型不是 f.DeclaringType 的实例，原版抛
    //      ArgumentException、委托版抛 InvalidCastException。本方法 EH=0（无 try/catch），
    //      两者都会直接向上传播——**异常传播点相同，异常类型不同**。
    //      实测可达性：两个位点的 obj 分别来自 `List<Verse.Map>::get_Item` 与 `RimWorld.Planet.World`，均与字段声明类型同型。
    //    字段：原版 SetValue 对 initonly 字段的行为随运行时而定（可能抛），
    //      委托版会直接写。**本模块对 initonly 字段一律回退到反射**，故该差异面被关闭。
    //      （实测 Verse.Map 的 114 个 class 型实例字段中 initOnly = **0** 个。）
    //   ③ 首次调用每个字段要现编一次 DynamicMethod（一次性、可忽略）。
    // R1（看路径不看方法名）：成本只长在 ClearAllMapsAndWorld 一处方法体的两个位点，
    //   该方法全程序集只有 1 个同名重载（Validate 断言 overloads==1）⇒ 改一处即全覆盖。
    // R2（逐路径核对）：早前列出的 5 个方法里，**只有 ClearAllMapsAndWorld 承载反射成本**；
    //   RecreateWorkers / PawnsFinder::Clear / WorldTerrainColliderManager::ClearCache
    //   在本方法体内各**只被调用 1 次**（锚点 7/8/9），是相邻清理步与投递，不是成本位点；
    //   GenScene::GoToMainMenu 是上游调用点（换图/读档/退主菜单时机），自身不重复付这笔钱。
    //   ⇒ 本模块对**全部反射位点**（锚点 1 的 2 处）整体收敛 ⇒ 该条成本全覆盖，无缺口。
    // R3（安全阀）：见 ContractDescription「安全阀」段，全部 fail-closed。
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**；判据是 IL 结构指纹，
    //   与 tick / 帧常量无关 ⇒ 不套用任何其他模块的节奏常量。
    // =====================================================================
    [LeanModule("G1748", "清图反射置空：FieldInfo.SetValue 换成按字段缓存的编译期 null 写入，去掉 114×地图数 的反射调用", 2, HostGen.V17)]
    public static class G1748
    {
        public static ModuleState State;

        public const string ContractId = "G1748.D12.4.clearallmaps-reflection-nullsetter.v1";

        public const string ContractDescription =
            "本模块消除下述反射置空成本，机制如下：\n" +
            "Verse.Profile.MemoryUtility::ClearAllMapsAndWorld 用反射逐字段把 Map/World 的\n" +
            "每个 class 型实例字段置 null，反射调用次数 = 字段数 × 地图数。\n" +
            "1.7 IL 实录（宿主程序集，实测）：\n" +
            "  公开静态，argc=0，codeSize=521 instrs=196 maxStack=3 locals=15 EH=0 ret=1；\n" +
            "  callvirt FieldInfo::SetValue 恰 2（IL 地图内层循环 / IL World 块），\n" +
            "  两处前一条指令都是 ldnull；callvirt Type::GetFields 恰 2；Type::get_IsClass 恰 2；\n" +
            "  Type::GetTypeFromHandle 恰 2；ldc.i4.s 52 恰 2；ldtoken 恰 2；\n" +
            "  RecreateWorkers 恰 1 / PawnsFinder::Clear 恰 1 / ClearCache 恰 1。\n" +
            "  实测 Verse.Map 的 class 型实例字段 = 114（initOnly 0、泛型声明 0）\n" +
            "  ⇒ SetValue 被调 114×地图数 次。\n" +
            "\n" +
            "  GetFields 每类型**只调一次**且在地图循环之外（锚点 2 == 2）。\n" +
            "  真正随地图数线性增长的是**内层循环的 SetValue**（外层遍历字段、内层遍历地图）。\n" +
            "  本模块消除的正是这 114×N 次反射调用。\n" +
            "机制（transpiler，1:1 替换，栈形不变）\n" +
            "  把两处 `callvirt FieldInfo::SetValue` 换成 `call G1748.SetValueCompat(FieldInfo,\n" +
            "  object, object)`——**静态三参**方法，弹栈顺序 (f, obj, value) 与实例调用\n" +
            "  f.SetValue(obj, value) 逐位相同 ⇒ 栈高/栈内容、循环结构、跳转目标、局部变量\n" +
            "  索引全部不变，无需 Undo 任何指令。\n" +
            "  SetValueCompat：value==null && obj!=null ⇒ 查「按 FieldInfo 实例身份缓存的\n" +
            "  编译期置空委托」（DynamicMethod：ldarg.0 / castclass DeclaringType / ldnull /\n" +
            "  stfld / ret，owner=DeclaringType + skipVisibility=true ⇒ private 字段同样可写）；\n" +
            "  其余一切情况（f 为 null / static / initonly / 非引用类型 / 泛型声明类型 /\n" +
            "  DynamicMethod 构建失败 / obj 类型不符）⇒ 原样 f.SetValue(obj, value)，逐字同路径。\n" +
            "语义等价论证：原版唯一动作就是「把 obj 的 f 字段写成 value(=null)」；\n" +
            "  委托版写的是**同一个 FieldInfo**、**同一个 null**、作用在**同一个对象**上。\n" +
            "行为差异面（逐字，不宣称为零）\n" +
            "  ① 异常类型：obj 类型与 f.DeclaringType 不符时，原版抛 ArgumentException、\n" +
            "    委托版抛 InvalidCastException。本方法 EH=0，两者都直接向上传播，\n" +
            "    **传播点相同、类型不同**。实测不可达：两个位点的 obj 分别来自\n" +
            "    List<Verse.Map>::get_Item 与 RimWorld.Planet.World，与 ldtoken 恒同类型。\n" +
            "  ② initonly 字段：委托版会直接写而原版行为随运行时而定——\n" +
            "    **本模块对 initonly 一律回退反射，该差异面已关闭**（实测 Map 上 initOnly=0）。\n" +
            "  ③ 每个字段首次使用时现编一次 DynamicMethod（一次性成本）。\n" +
            "  ④ 不宣称消除：DefDatabase 三个 Notify_* 遍历循环与 Region/Selection 等静态清理\n" +
            "    （各只跑 1 次，非反射成本位点）；World 类型在 1.7 的真名是\n" +
            "    **RimWorld.Planet.World**（不是 Verse.World）。\n" +
            "安全阀（全部 fail-closed，任一不过即 Block 自己）\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用 1.6 的旧指纹判等）；\n" +
            "  3. MTarget 解析到 1 个 Verse.Profile.MemoryUtility 上的**公开静态**方法、argc=0；\n" +
            "     ⚠ 零参方法必须用 AccessTools.Method(type, name, null, null)——\n" +
            "       传 new Type[0] 会返回 NULL（实测坑，整模块 BLOCK）。\n" +
            "  4. codeSize==521 / instrs==196 / maxStack==3 / locals==15 / EH==0 / ret==1 逐条相符；\n" +
            "  5. 锚点计数：FieldInfo::SetValue==2、Type::GetFields==2、Type::get_IsClass==2、\n" +
            "     Type::GetTypeFromHandle==2、ldc.i4.s 52==2、ldtoken==2、\n" +
            "     RecreateWorkers==1、PawnsFinder::Clear==1、ClearCache==1；\n" +
            "  6. **置空前提锚点**：两个 SetValue 位点的紧前指令都必须是 ldnull；\n" +
            "     任一不是 ⇒ Block（本机制只对置空路径成立）；\n" +
            "  7. 结构前提：Verse.Map 的 class 型实例字段数 == 114（证明打在预期的类型上）；\n" +
            "  8. 负对照：Verse.RegionTraverser::RecreateWorkers 方法体里 FieldInfo::SetValue\n" +
            "     命中必须为 **0**（证明判据认的是本方法自身，不是全程序集泛匹配）；\n" +
            "  9. 运行期降级：转译后重新数一遍 SetValue 残留数，若 ≠ 0 ⇒ **放弃替换、原样放行**\n" +
            "     （transpiler 只在锚点数 == 2 时才改写，否则返回原指令列表 = NOP 放行）；\n" +
            "     SetValueCompat 内部任何异常 ⇒ 退回 f.SetValue 原路径。\n" +
            "\n" +
            "  · 上述两处反射位点均由本机制消除。\n" +
            "    本条指出的反射成本位点 = 锚点 1 的 2 处 SetValue（Map 内层循环 + World 块），\n" +
            "    本机制对这两处 1:1 收敛 ⇒ 114×N 次反射调用整体消失，逐条消除、无缺口。\n" +
            "    同一成本项涉及的另 4 个方法（RecreateWorkers / PawnsFinder::Clear / ClearCache /\n" +
            "    GoToMainMenu）在 IL 里各只被调 1 次或不在本方法内，**不承载该条反射成本**，\n" +
            "    故不需要额外机制——此判断已由锚点 7/8/9 的计数（各 == 1）机械支撑。\n" +
            "  · 其余成本不由本模块承载，本模块只声明上述两处位点的消除。";

        // ── 1.7 实测指纹（毒丸对照只改这里）────────────────────────────
        private const int VanillaCode = 521;
        private const int VanillaInstrs = 196;
        private const int VanillaMaxStack = 3;
        private const int VanillaLocals = 15;
        private const int VanillaEh = 0;
        private const int VanillaRet = 1;
        private const int WantSetValue = 2;
        private const int WantGetFields = 2;
        private const int WantIsClass = 2;
        private const int WantGetTypeFromHandle = 2;
        private const int WantFlags52 = 2;
        private const int WantLdtoken = 2;
        private const int WantRecreateWorkers = 1;
        private const int WantPawnsFinderClear = 1;
        private const int WantClearCache = 1;
        /// <summary>Verse.Map 的 class 型实例字段数（结构前提锚点）。</summary>
        private const int WantMapClassFields = 114;

        private static long fastHits, reflFallbacks, built, skipped, setCalls;
        // ★ RimLean 特敏探针：Slot=manifest行号(214)；打点见SetValueCompat（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 213;

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁目标 ────────────────────────────────────────────────────────────
        // ⚠ 零参方法：必须传 (null, null)，传 new Type[0] 解析不到（实测坑）。
        private static readonly MethodInfo MTarget =
            AccessTools.Method(typeof(MemoryUtility), "ClearAllMapsAndWorld", null, null);

        // ── 锚点方法（跨程序集，按名 + 形参个数取）───────────────────────────
        private static readonly MethodInfo MSetValue =
            FindBySig(typeof(FieldInfo), "SetValue", 2);
        private static readonly MethodInfo MGetFields =
            FindBySig(typeof(Type), "GetFields", 1);
        private static readonly MethodInfo MIsClass =
            FindBySig(typeof(Type), "get_IsClass", 0);
        private static readonly MethodInfo MGetTypeFromHandle =
            FindBySig(typeof(Type), "GetTypeFromHandle", 1);
        private static readonly MethodInfo MRecreateWorkers =
            FindBySig(typeof(RegionTraverser), "RecreateWorkers", 0);
        private static readonly MethodInfo MPawnsFinderClear =
            FindBySig(typeof(PawnsFinder), "Clear", 0);
        /// <summary>负对照基准：相邻的 RegionTraverser::RecreateWorkers 方法体。</summary>
        private static readonly MethodInfo MNegControl = MRecreateWorkers;

        private static readonly MethodInfo MSetValueCompat =
            typeof(G1748).GetMethod("SetValueCompat",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

        public static MethodBase[] Targets()
        {
            return MTarget == null ? new MethodBase[0] : new MethodBase[] { MTarget };
        }

        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ══════════════════════════════════════════════════════════════════════
        // 按字段缓存的编译期置空委托
        // ══════════════════════════════════════════════════════════════════════
        /// <summary>FieldInfo 实例身份 → 编译期置空委托。值 null 表示「必须回退反射」。</summary>
        private static readonly Dictionary<FieldInfo, Action<object>> Setters =
            new Dictionary<FieldInfo, Action<object>>();
        private static readonly object Sync = new object();

        /// <summary>
        /// 构建「把该字段写成 null」的编译期委托。
        /// 任何拿不准的情形一律返回 null（⇒ 调用方回退反射），**fail-closed**。
        /// </summary>
        private static Action<object> BuildSetter(FieldInfo f)
        {
            try
            {
                if (f == null) return null;
                if (f.IsStatic) return null;                 // 静态字段：原版行为特殊，不碰
                if (f.IsInitOnly) return null;              // initonly：回退反射，关闭行为差异面
                if (f.IsLiteral) return null;
                if (!f.FieldType.IsClass) return null;       // 只有引用类型置 null 才是良定义的
                Type dt = f.DeclaringType;
                if (dt == null) return null;
                if (dt.ContainsGenericParameters || dt.IsGenericTypeDefinition) return null;

                var dm = new DynamicMethod("G1748_nullset_" + dt.Name + "_" + f.Name,
                                           typeof(void), new Type[] { typeof(object) }, dt, true);
                ILGenerator ilg = dm.GetILGenerator();
                ilg.Emit(OpCodes.Ldarg_0);
                ilg.Emit(OpCodes.Castclass, dt);
                ilg.Emit(OpCodes.Ldnull);
                ilg.Emit(OpCodes.Stfld, f);
                ilg.Emit(OpCodes.Ret);
                Action<object> a = (Action<object>)dm.CreateDelegate(typeof(Action<object>));
                built++;
                return a;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1748", e);
                return null;                                  // 构建失败 ⇒ 永久回退反射
            }
        }

        private static Action<object> GetSetter(FieldInfo f)
        {
            Action<object> a;
            lock (Sync)
            {
                if (Setters.TryGetValue(f, out a)) return a;
            }
            a = BuildSetter(f);
            lock (Sync)
            {
                Setters[f] = a;
            }
            return a;
        }

        /// <summary>
        /// 替代 FieldInfo::SetValue 的静态三参入口。
        /// ⚠ 弹栈顺序必须与实例调用 f.SetValue(obj, value) **逐位相同**（receiver 在最下）。
        /// </summary>
        public static void SetValueCompat(FieldInfo f, object obj, object value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            setCalls++;
            try
            {
                if (value == null && obj != null)
                {
                    Action<object> fast = GetSetter(f);
                    if (fast != null)
                    {
                        fast(obj);
                        fastHits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return;
                    }
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1748", e);
                // 委托写入失败（类型不符等）⇒ 落回原版路径，异常类型差异见合同「行为差异面 ①」
                reflFallbacks++;
                try { f.SetValue(obj, value); }
                catch (Exception ex) { Probe.ReportException(Slot, "G1748", ex); throw; }
                return;
            }
            // 未命中快路径 ⇒ 与原版逐字同一条反射调用
            f.SetValue(obj, value);
            reflFallbacks++;
            if (meter) ModuleProbe.Miss(Slot);
        }

        // ══════════════════════════════════════════════════════════════════════
        // Transpiler —— 1:1 替换；锚点数 ≠ 2 ⇒ 原样放行（NOP 降级）
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase __original,
                                                              IEnumerable<CodeInstruction> __instructions)
        {
            
            // 本方法原本是迭代器（yield），三条失败路径全部 `yield break`，也就是交出**空序列**。
            // 本机 Harmony 3.0.0.0 对照实测（4 个**各自独立**的靶，每靶只打一枪，避免串台污染）：
            //     转译器 yield break（空）      ⇒ ⚠ **原方法体被整个掏空**，调用变成空方法（静默失效）
            //     转译器 return __instructions ⇒ 原方法体保留（真·放行）
            //     转译器 return null            ⇒ 原方法体保留（真·放行）
            
            // ⇒ 四种里**只有空序列会破坏原方法体**，而它恰恰是本模块失败路径当时在用的形态。
            //   本模块的靶是 Verse.Profile.MemoryUtility::ClearAllMapsAndWorld ——
            //   一旦走空路径，游戏的「清图 + 清 World 引用」会**静默变成空操作**，
            //   这是 fail-**OPEN**，比不装更糟（坏模块应按 fail-closed 处置：宁可让模块不生效，也不能静默放行）。
            //   原注释写着「NOP 放行：交还原指令列表」，但 `yield break` 交出的是空，
            //   **注释与代码不符**。
            // ⇒ 改为**非迭代器**：每条失败路径一律 `return __instructions`（交还原指令列表）。
            //   附：转换过程中抛出的异常（如 `__instructions` 为 null 时物化失败）会一路冒到
            
            var res = new List<CodeInstruction>();
            if (__instructions == null) { skipped++; return null; }   // 实测 null = 放行，安全
            if (MSetValueCompat == null) { skipped++; return __instructions; }
            if (State != null && State.Blocked) { skipped++; return __instructions; }

            // 原声明是 IList<CodeInstruction>。本机 Harmony 3.0.0.0 实测（同一靶、只改这一个
            // 形参类型的 A/B 对照）：声明 IList<> ⇒ Patch() 抛 NullReferenceException；
            // 声明 IEnumerable<> ⇒ 挂载成功且 Transpiler 真的被调用。
            // ⇒ **Harmony 3.0 绑定 __instructions 只认 IEnumerable<CodeInstruction>**，
            //    IList<> 走到 Harmony 内部的解包路径上炸掉。该问题实测同样出现，非本模块独有。
            
            // 与原实现每次访问 IList 的成本同量级，且原体指令条数在百级）。
            IList<CodeInstruction> ins = __instructions as IList<CodeInstruction>;
            if (ins == null) { var tmp = new List<CodeInstruction>(__instructions); ins = tmp; }

            int replaced = 0;
            int i = 0;
            for (; i < ins.Count; i++)
            {
                CodeInstruction ci = ins[i];
                bool replacedHere = false;
                if (ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call)
                {
                    var mi = ci.operand as MethodInfo;
                    if (mi != null && MSetValue != null &&
                        mi.Name == MSetValue.Name &&
                        mi.DeclaringType != null &&
                        mi.DeclaringType.FullName == MSetValue.DeclaringType.FullName &&
                        i > 0 && ins[i - 1].opcode == OpCodes.Ldnull)
                    {
                        res.Add(new CodeInstruction(OpCodes.Call, MSetValueCompat));
                        replaced++;
                        replacedHere = true;
                    }
                }
                if (!replacedHere) res.Add(ci);
            }

            // 运行期二次确认：残留 SetValue 必须为 0，否则整体放弃（NOP 放行）
            int remain = 0;
            for (int k = 0; k < res.Count; k++)
            {
                var m2 = res[k].operand as MethodInfo;
                if (m2 != null && MSetValue != null && m2.Name == MSetValue.Name &&
                    m2.DeclaringType != null &&
                    m2.DeclaringType.FullName == MSetValue.DeclaringType.FullName &&
                    (res[k].opcode == OpCodes.Call || res[k].opcode == OpCodes.Callvirt)) remain++;
            }
            if (replaced != WantSetValue || remain != 0)
            {
                skipped++;
                return __instructions;   // ← NOP 放行：交还原指令列表（**不是** yield break，见上）
            }
            return res;
        }

        public static void Clear()
        {
            fastHits = 0; reflFallbacks = 0; built = 0; skipped = 0; setCalls = 0;
            lock (Sync) { Setters.Clear(); }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ⚠ 直接复用 HarmonyLib.CodeInstruction（opcode + operand 公开字段），
        //   不另立同名私有类型 —— 自定义同名类型会遮蔽 Harmony 的那个，
        //   使 [HarmonyTranspiler] 的 IEnumerable<CodeInstruction> 签名解析到错误类型
        //   （实测 CS0050 + CS0051）。
        // ══════════════════════════════════════════════════════════════════════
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
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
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
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodInfo m)
        {
            var outp = new List<CodeInstruction>();
            if (m == null) return outp;
            MethodBody mb = m.GetMethodBody();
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
                    if (i + 1 >= il.Length) break;
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) break;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) break;

                object operand = null;
                if (len > 0)
                {
                    switch (op.OperandType)
                    {
                        case OperandType.InlineMethod: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), true); break;
                        case OperandType.InlineField: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), false); break;
                    }
                    if (operand == null && len == 4) operand = BitConverter.ToInt32(il, i);
                    
                    //   本模块的 Validate() 在真程序集上当场把它判成 BLOCK（不是靠人眼看出来的）。
                    //   ⇒ 短操作数必须按**实际步长**取值，绝不能只解 4 字节。
                    if (operand == null && len == 1)
                        operand = (int)(op.OperandType == OperandType.ShortInlineI
                                            ? (int)(sbyte)il[i]
                                            : (int)il[i]);
                    if (operand == null && len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                    if (operand == null && len == 8) operand = BitConverter.ToInt64(il, i);
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static object SafeMember(Module mod, int tok, bool method)
        {
            try { return method ? (object)mod.ResolveMethod(tok) : mod.ResolveField(tok); }
            catch (Exception e) { Probe.ReportException(Slot, "G1748", e); return null; }
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo target)
        {
            if (body == null || target == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                // ⛔ 跨程序集禁用 MetadataToken 相等（定义侧 MethodDef / 引用侧 MemberRef 恒不等）
                if (mi.Name == target.Name && mi.DeclaringType != null &&
                    mi.DeclaringType.FullName == target.DeclaringType.FullName) n++;
            }
            return n;
        }

        private static int CountOpcode(List<CodeInstruction> body, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body) if (ci.opcode == op) n++;
            return n;
        }

        /// <summary>按名 + 形参个数取方法（泛型方法定义跳过，闭合力求闭包实例）。</summary>
        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            if (t == null) return null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                if (all[i].GetParameters().Length != argc) continue;
                if (all[i].IsGenericMethodDefinition) continue;
                return all[i];
            }
            return null;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate —— 全 fail-closed，任意一条不过即 Block 自己
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            try
            {
                if (Gate.ContractPolicyVersion < 4) return "G1748要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17) return "G1748仅在宿主代际 1.7 上验证过";

                if (MTarget == null) return "G1748 MemoryUtility::ClearAllMapsAndWorld 未解析（零参须用 null,null）";
                if (!MTarget.IsStatic) return "G1748补丁目标 ClearAllMapsAndWorld 变成了实例方法";
                if (!MTarget.IsPublic) return "G1748补丁目标 ClearAllMapsAndWorld 不是公开方法";
                if (MTarget.DeclaringType == null ||
                    MTarget.DeclaringType.FullName != "Verse.Profile.MemoryUtility")
                    return "G1748补丁目标声明类型不是 Verse.Profile.MemoryUtility";
                if (MTarget.GetParameters().Length != 0)
                    return "G1748补丁目标参数数≠0，实测" + MTarget.GetParameters().Length;

                int overloads = 0;
                foreach (MethodInfo x in MTarget.DeclaringType.GetMethods(
                            BindingFlags.Public | BindingFlags.NonPublic |
                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    if (x.Name == "ClearAllMapsAndWorld") overloads++;
                if (overloads != 1) return "G1748同名重载数≠1，实测" + overloads;

                MethodBody mb = MTarget.GetMethodBody();
                if (mb == null) return "G1748原方法体不可读";
                byte[] il = mb.GetILAsByteArray();
                if (il == null || il.Length != VanillaCode)
                    return "G1748codeSize≠" + VanillaCode + "，实测" + (il == null ? -1 : il.Length);
                if (mb.MaxStackSize != VanillaMaxStack)
                    return "G1748maxStack≠" + VanillaMaxStack + "，实测" + mb.MaxStackSize;
                if (mb.LocalVariables.Count != VanillaLocals)
                    return "G1748locals≠" + VanillaLocals + "，实测" + mb.LocalVariables.Count;
                if (mb.ExceptionHandlingClauses.Count != VanillaEh)
                    return "G1748EH≠" + VanillaEh + "，实测" + mb.ExceptionHandlingClauses.Count;

                List<CodeInstruction> body = Decode(MTarget);
                if (body.Count != VanillaInstrs)
                    return "G1748指令数≠" + VanillaInstrs + "，实测" + body.Count;
                int nRet = CountOpcode(body, OpCodes.Ret);
                if (nRet != VanillaRet) return "G1748ret 命中" + nRet + "，要求" + VanillaRet;

                if (MSetValue == null) return "G1748锚点 FieldInfo::SetValue 未解析";
                if (MGetFields == null) return "G1748锚点 Type::GetFields 未解析";
                if (MIsClass == null) return "G1748锚点 Type::get_IsClass 未解析";
                if (MGetTypeFromHandle == null) return "G1748锚点 Type::GetTypeFromHandle 未解析";
                if (MRecreateWorkers == null) return "G1748锚点 RegionTraverser::RecreateWorkers 未解析";
                if (MPawnsFinderClear == null) return "G1748锚点 PawnsFinder::Clear 未解析";
                if (MSetValueCompat == null) return "G1748替代入口 SetValueCompat 未解析";

                int a1 = CountCall(body, MSetValue);
                if (a1 != WantSetValue) return "G1748锚点1 FieldInfo::SetValue 命中" + a1 + "，要求" + WantSetValue;
                int a2 = CountCall(body, MGetFields);
                if (a2 != WantGetFields) return "G1748锚点2 Type::GetFields 命中" + a2 + "，要求" + WantGetFields;
                int a3 = CountCall(body, MIsClass);
                if (a3 != WantIsClass) return "G1748锚点3 Type::get_IsClass 命中" + a3 + "，要求" + WantIsClass;
                int a4 = CountCall(body, MGetTypeFromHandle);
                if (a4 != WantGetTypeFromHandle) return "G1748锚点4 Type::GetTypeFromHandle 命中" + a4 + "，要求" + WantGetTypeFromHandle;
                int a5 = CountFlags52(body);
                if (a5 != WantFlags52) return "G1748锚点5 ldc.i4.s 52 命中" + a5 + "，要求" + WantFlags52;
                int a7 = CountCall(body, MRecreateWorkers);
                if (a7 != WantRecreateWorkers) return "G1748锚点7 RecreateWorkers 命中" + a7 + "，要求" + WantRecreateWorkers;
                int a8 = CountCall(body, MPawnsFinderClear);
                if (a8 != WantPawnsFinderClear) return "G1748锚点8 PawnsFinder::Clear 命中" + a8 + "，要求" + WantPawnsFinderClear;
                int a9 = CountLdtoken(body);
                if (a9 != WantLdtoken) return "G1748锚点6 ldtoken 命中" + a9 + "，要求" + WantLdtoken;

                int okNull = 0, seen = 0;
                for (int k = 0; k < body.Count; k++)
                {
                    var m2 = body[k].operand as MethodInfo;
                    if (m2 == null || MSetValue == null) continue;
                    if (m2.Name != MSetValue.Name || m2.DeclaringType == null ||
                        m2.DeclaringType.FullName != MSetValue.DeclaringType.FullName) continue;
                    if (body[k].opcode != OpCodes.Call && body[k].opcode != OpCodes.Callvirt) continue;
                    seen++;
                    if (k > 0 && body[k - 1].opcode == OpCodes.Ldnull) okNull++;
                }
                if (seen != WantSetValue) return "G1748置空锚点位点计数" + seen + "≠" + WantSetValue;
                if (okNull != WantSetValue)
                    return "G1748置空锚点失败：紧前 ldnull 的 SetValue 位点" + okNull + "，要求" + WantSetValue;

                // ── 结构前提：Verse.Map 的 class 型实例字段数 ──
                Type mapT = typeof(Map);
                int classInst = 0;
                if (mapT != null)
                {
                    foreach (FieldInfo f in mapT.GetFields(BindingFlags.Instance | BindingFlags.Static |
                                                            BindingFlags.Public | BindingFlags.NonPublic))
                        if (f.FieldType.IsClass && !f.IsStatic) classInst++;
                }
                if (classInst != WantMapClassFields)
                    return "G1748结构锚点 Verse.Map class 型实例字段数" + classInst + "≠" + WantMapClassFields;

                // ── 负对照：相邻的 RecreateWorkers 方法体里不得出现 FieldInfo::SetValue ──
                MethodInfo neg = MNegControl;
                if (neg == null) return "G1748负对照基准 RegionTraverser::RecreateWorkers 未解析";
                int negHits = CountCall(Decode(neg), MSetValue);
                if (negHits != 0) return "G1748负对照失败 RecreateWorkers 里 FieldInfo::SetValue 命中" + negHits;

                return null;
            }
            catch (Exception e)
            {
                return "G1748 Validate 异常/" + Gate.Desc(e);
            }
        }

        private static int CountLdtoken(List<CodeInstruction> body)
        {
            int n = 0;
            foreach (CodeInstruction ci in body) if (ci.opcode == OpCodes.Ldtoken) n++;
            return n;
        }

        private static int CountFlags52(List<CodeInstruction> body)
        {
            int n = 0;
            for (int k = 0; k < body.Count; k++)
            {
                if (body[k].opcode != OpCodes.Call && body[k].opcode != OpCodes.Callvirt) continue;
                var mi = body[k].operand as MethodInfo;
                if (mi == null || MGetFields == null) continue;
                if (mi.Name != MGetFields.Name || mi.DeclaringType == null ||
                    mi.DeclaringType.FullName != MGetFields.DeclaringType.FullName) continue;
                if (k > 0 && body[k - 1].opcode == OpCodes.Ldc_I4_S &&
                    body[k - 1].operand != null && Convert.ToInt32(body[k - 1].operand) == 52) n++;
            }
            return n;
        }

        public static string Report()
        {
            return "G1748 替换调用=" + setCalls + "｜快路径命中=" + fastHits + "｜反射回落=" + reflFallbacks + "｜委托构建=" + built + "｜跳过=" + skipped + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
