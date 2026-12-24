using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1760
    
    //   「QueueLongEvent 三重载每次提交均对 eventQueue 做 LINQ Any 全队列扫描并装箱枚举器；
    //     tooltip 路径每帧消费」
    //
    // ── 排除句先行判定（命中排除句，优先于覆盖判定）─────────
    
    //     「消费点除三处入队（提交频率为存/读/生成级低频，常态队列深度 0-5、绝对成本可忽略，
    //       属每提交点固定微开销的框架事实记录）外，还有 ActiveTip.DrawTooltip——
    //       tooltip 可见期间每 OnGUI 帧调用一次；稳态持续小额枚举器装箱分配真实存在，
    //       属易消除浪费」
    //   ⇒ 「除……外」是真排除句：**三处入队侧**（存/读/生成级低频、队列深度 0-5）
    //     不计入本条所指成本；**残留成本 = tooltip 每帧消费路径的枚举器装箱分配**。
    //   ⇒ 本模块只需（且只应）消除「每帧 LINQ Any 的装箱枚举器」这一段，即为全覆盖。
    //   ⚠ 「除」字假阳性已排除：本处另一处「除」出现在
    //     「另调试截图工具一次入队上百个串行事件……总入队成本退化为平方级」，
    //     同属入队侧（dev 调试工具、低频），亦在排除句覆盖范围内。
    //
    // ── 1.7 真程序集 IL 实录 ────────────────────────────────────────
    //   宿主程序集
    //   —— **现场实算**
    
    //     / _selftest_negative_control.txt：
    //       全程序集扫描 methods=92357 bodies=91352 instrs=2365606
    
    //       正对照 ExecuteToExecuteWhenFinished=67 条指令、
    //         DeepProfiler::Start 命中 2、exactEnd=True；
    //       负对照 3 条编造成员（含真类型上的假方法）返回**恰 0**。
    //
    //   ⚠ 真实方法名是**属性 getter**，不是同名方法：
    //     Verse.LongEventHandler::get_AnyEventWhichDoesntUseStandardWindowNowOrWaiting()
    //     用 `AnyEventWhichDoesntUseStandardWindowNowOrWaiting` 当方法名查会得
    //     METHOD_NOT_FOUND（先搜真实现名再下结论）。
    //
    //   谓词 lambda 体（<get_AnyEventWhichDoesntUseStandardWindowNowOrWaiting>b__14_0）
    
    //     ⇒ 谓词恒等于 `x => !x.UseStandardWindow`，**无副作用**（只读属性 + 取反）。
    //
    //   ⇒ 结论「装箱枚举器」在 1.7 成立：`eventQueue` 是 `Queue<QueuedLongEvent>`，
    //     传给 `Enumerable.Any<TSource>(IEnumerable<TSource>, Func<TSource,bool>)` 时
    //     走**接口调用** `IEnumerable<T>.GetEnumerator()`，
    
    //     外加 LINQ 的 Any 迭代器包装对象一次分配。
    //   ⇒ 结论「lambda 为无捕获静态缓存不重复分配」在 1.7 **也成立**
    
    //     故**本模块不动委托缓存**，只消掉枚举器与迭代器两个分配，语义零变化。
    //
    // ── 机制（前缀整体短路 + 编译期循环，**不用 transpiler**）────────────────
    //   ⚠ `QueuedLongEvent` 在 1.7 是 **internal 嵌套类型**
    //     （实测 IsPublic=False / IsNestedPublic=False），
    //     ⛔ 无法在 C# 源码里写出 `Queue<LongEventHandler.QueuedLongEvent>` ⇒ 不能写普通泛型辅助方法。
    //   ⇒ 改用 **DynamicMethod 现场编译一个零反射循环**（owner=LongEventHandler,
    
    //     循环内**无装箱、无接口分派、无委托调用、无 LINQ 迭代器**。
    //   Prefix 形态：`__result = Loop(); return false;`（跳过原方法体）。
    //   ⇒ 设计优先序：① 用前缀而非 transpiler；
    //     ② 锚点精确到「getter 本体 + lambda 本体」两处 IL 指纹；
    //     ⑤ 不涉及任何私有兼容 Mod 的挂载点。
    //
    // ── 语义等价论证 ────────────────────────────────────────────────────
    //   原版：`currentEvent!=null && !currentEvent.UseStandardWindow` ⇒ true；
    //         否则 `eventQueue.Any(x => !x.UseStandardWindow)`。
    //   本模块：先逐句复刻 `currentEvent` 判定（同一属性、同一次读取），
    //           再用编译期循环求「是否存在 UseStandardWindow==false 的元素」。
    //   ⇒ `Any` 对**无副作用谓词**与「存在性」判定逐字等价（遍历顺序不影响结果，
    //     谓词已由 Validate 断言锁死为纯读）。返回 bool 值完全一致。
    //
    // ── 残留行为差异面（逐字记录，不宣称为零）───────────────────────────
    //   ① **eventQueue 为 null 时的异常类型**：原版 `Enumerable.Any(null, pred)`
    //      抛 `ArgumentNullException("source")`；编译期循环按「无排队事件」返回 false。
    //      可达性：`eventQueue` 是 `LongEventHandler` 的静态初始化列表字段，
    //      getter 只有在类初始化完成后才可能被调用 ⇒ 该分支**实际不可达**。
    //   ② 原版每次调用都会走一次 `IEnumerable<T>.GetEnumerator()` 接口分派；
    
    //      换成别的集合类型，Validate 的类型断言会先 Block 本模块
    //      （见安全阀 6），故该差异面被关闭。
    //   ③ 编译期循环**每次宿主代际重建一次**（一次性、可忽略）。
    //   ④ 不宣称消除：入队侧「n 次提交 × n 次扫描」的平方级总量
    //      —— 属排除句覆盖的入队侧，见上。
    //
    // R1（看路径不看方法名）：成本只长在**这一个 getter** 里，
    //   tooltip / ForcePause / ShouldWaitForEvent 等 11 个消费点全部经它，
    //   改这一处即对全部消费点同时生效（实测该属性在 LongEventHandler 上恰 1 个同名）。
    // R2（逐路径点名）：排除句生效后残留点名路径 = tooltip 每帧消费的那一段枚举器分配，
    //   本机制**逐条**消除 ⇒ 无缺口。
    // R3（安全阀）：见 ContractDescription，全部 fail-closed。
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**；判据是 IL 结构指纹，
    //   与 tick / 帧常量无关 ⇒ 不套用任何别片的节奏常量。
    // =====================================================================
    [LeanModule("G1760", "长事件排队门去掉 LINQ Any 的装箱枚举器：编译期索引循环取代每帧装箱扫描", 2, HostGen.V17)]
    public static class G1760
    {
        public static ModuleState State;

        public const string ContractId = "G1760.D12.4.anyeventwhichdoesnt-linq-any-boxed-enumerator.v1";

        public const string ContractDescription =
            "本模块消除下述成本\n" +
            "Verse.LongEventHandler 的属性 getter\n" +
            "  get_AnyEventWhichDoesntUseStandardWindowNowOrWaiting\n" +
            "对 eventQueue 执行 LINQ Enumerable::Any，全队列扫描并**每次调用装箱一次枚举器**，\n" +
            "tooltip 可见期间由 ActiveTip::DrawTooltip 每 OnGUI 帧消费一次。\n" +
            "1.7 IL 实录（宿主程序集，实测）：\n" +
            "  ⚠ 真实成员是**属性 getter**，用属性名当方法名查会得 METHOD_NOT_FOUND。\n" +
            "  getter：static / argc=0 / ret=Boolean / codeSize=61 instrs=21 maxStack=3\n" +
            "         locals=1 EH=0 **ret=2**；\n" +
            "    call     System.Linq.Enumerable::Any                    恰 1（IL，成本位点）\n" +
            "    ldsfld   LongEventHandler::eventQueue                   恰 1（IL）\n" +
            "    ldsfld   LongEventHandler+<>c::<>9__14_0                恰 1（IL，缓存委托字段）\n" +
            "    ldftn    <>c::<get_AnyEventWhichDoesntUseStandardWindowNowOrWaiting>b__14_0              恰 1（IL）\n" +
            "    newobj   Func`2<QueuedLongEvent,Boolean>::.ctor        恰 1（IL）\n" +
            "    stsfld   LongEventHandler+<>c::<>9__14_0                恰 1（IL）\n" +
            "    callvirt QueuedLongEvent::get_UseStandardWindow        恰 1（IL，currentEvent 侧）\n" +
            "  谓词 lambda（<>c::<get_AnyEventWhichDoesntUseStandardWindowNowOrWaiting>b__14_0）：instrs=5 / 10 B =\n" +
            "    ldarg.1 / callvirt get_UseStandardWindow / ldc.i4.0 / ceq / ret\n" +
            "    ⇒ 谓词恒等于 `x => !x.UseStandardWindow`，**无副作用**（纯读）。\n" +
            "  ⇒ 「装箱枚举器」在 1.7 成立：eventQueue 是 Queue<QueuedLongEvent>，传给\n" +
            "    IEnumerable<T> 形参走接口 GetEnumerator，Queue<T>.Enumerator 是 struct\n" +
            "    ⇒ 每调用一次堆分配，外加 LINQ Any 迭代器包装一次分配。\n" +
            "  ⇒ 「lambda 为无捕获静态缓存不重复分配」**在 1.7 也成立**\n" +
            "    （<>9__14_0 静态缓存 + dup/brtrue 复用）——故本模块**不动委托缓存**，\n" +
            "    只消掉枚举器 + 迭代器两个分配，语义零变化。\n" +
            "排除句（**优先于覆盖判定**）\n" +
            "  逐字「消费点除三处入队（提交频率为存/读/生成级低频，常态队列深度 0-5、\n" +
            "  绝对成本可忽略，属每提交点固定微开销的框架事实记录）外，还有\n" +
            "  ActiveTip.DrawTooltip——属易消除的浪费」\n" +
            "  ⇒ **三处入队侧不计入本条所指成本**；残留成本 = tooltip 每帧消费路径\n" +
            "    的枚举器装箱分配。本机制消除的正是这一段 ⇒ 全覆盖、无缺口。\n" +
            "  ⚠ 「除」字假阳性已逐处排除：另一处「除」在「另调试截图工具一次入队上百个\n" +
            "    串行事件……退化为平方级」，同属入队侧（dev 调试工具、低频），同被排除。\n" +
            "机制（前缀整体短路 + 编译期循环，**不用 transpiler**）\n" +
            "  ⚠ QueuedLongEvent 在 1.7 是 **internal 嵌套类型**（实测 IsPublic=False /\n" +
            "    IsNestedPublic=False）⇒ ⛔ 无法在源码写出 Queue<QueuedLongEvent> 泛型辅助方法。\n" +
            "  ⇒ DynamicMethod 现场编译 `static bool Loop`（owner=LongEventHandler、\n" +
            "    skipVisibility=true）：ldsfld eventQueue → struct 枚举器 while 循环（ldloca + MoveNext/get_Current）\n" +
            "    → callvirt get_UseStandardWindow → brtrue 下一个 → 命中 ldc.i4.1/ret，\n" +
            "    走完 ldc.i4.0/ret。循环内无装箱、无接口分派、无委托调用、无 LINQ 迭代器。\n" +
            "  Prefix：`__result = Loop; return false;`（跳过原方法体）。\n" +
            "  ⇒ 设计优先序：①前缀而非 transpiler；②锚点精确到 getter 本体 + lambda 本体；\n" +
            "    ⑤不碰任何私有兼容 Mod 的挂载点。\n" +
            "语义等价：原版「currentEvent 非标准窗 ⇒ true；否则 eventQueue.Any(!UseStandardWindow)」。\n" +
            "  本模块逐句复刻 currentEvent 判定（同属性同一次读取），再用编译期循环求存在性。\n" +
            "  Any 对**无副作用谓词**与存在性判定逐字等价（遍历顺序不影响结果，\n" +
            "  谓词由 Validate 断言锁死为纯读）⇒ 返回值完全一致。\n" +
            "行为差异面（逐字，不宣称为零）：\n" +
            "  ① eventQueue 为 null 时：原版抛 ArgumentNullException(\"source\")，\n" +
            "    本模块按「无排队事件」返回 false。eventQueue 是 LongEventHandler 的\n" +
            "    静态初始化列表字段，getter 只可能在类初始化完成后被调用 ⇒ **实际不可达**。\n" +
            "  ② 原版每次走 IEnumerable<T>::GetEnumerator() 接口分派，本模块直连\n" +
            "    直连 Queue<T> 的 struct 枚举器，不走 IEnumerable<T> 接口。\n" +
            "  ③ 编译期循环每次宿主代际重建一次（一次性成本）。\n" +
            "  ④ **不宣称消除**：入队侧「n 次提交 × n 次扫描」的平方级总量——\n" +
            "    属排除句覆盖的入队侧。\n" +
            "安全阀（全部 fail-closed，任一不过即 Block 自己）：\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用 1.6 的旧指纹判等）；\n" +
            "  3. MTarget 解析到 1 个 Verse.LongEventHandler 上的**静态**属性 getter、argc=0；\n" +
            "     ⚠ 用 AccessTools.PropertyGetter 取，⛔ 不把属性名当方法名查；\n" +
            "  4. codeSize==61 / instrs==21 / maxStack==3 / locals==1 / EH==0 / ret==2；\n" +
            "  5. 锚点计数：Enumerable::Any==1、ldsfld eventQueue==1、ldsfld <>9__14_0==1、\n" +
            "     ldftn b__14_0==1、newobj Func`2==1、stsfld <>9__14_0==1、\n" +
            "     callvirt get_UseStandardWindow==1；\n" +
            "  6. **谓词纯读锚点**：lambda 方法体 instrs==5 且形如\n" +
            "     ldarg.1 / callvirt get_UseStandardWindow / ldc.i4.0 / ceq / ret\n" +
            "     —— 这是「本机制与原版等价」的**唯一**前提，必须逐条相符；\n" +
            "  7. 结构锚点：LongEventHandler 上同名属性恰 1 个；eventQueue 字段类型恰为\n" +
            "     Queue<QueuedLongEvent>（Dictionary/替换集合类型 ⇒ Block）；\n" +
            "  8. 负对照：LongEventHandler 上另一个 getter（get_AnyEventNowOrWaiting）\n" +
            "     方法体里 Enumerable::Any 命中必须为 **0**（证明判据认的是本 getter 自身）；\n" +
            "  9. 运行期降级：Loop 编译失败 / Gate.CanUse 为假 / __instance 形状不符\n" +
            "     ⇒ 返回 true 交还原方法体逐字执行（性能退化为原版、行为不变）。\n" +
            "覆盖范围：\n" +
            "  · 排除句把三处入队侧划出所指成本；残留路径 = tooltip 每帧消费的枚举器装箱分配，本机制消除的正是这一段（Enumerable::Any 锚点恰 1，已替换）。\n" +
            "    分配发生在 getter 体内，改 getter 一处即对全部消费点生效。\n" +
            "  · 其余成本不由本模块承载，本模块只声明上述路径的消除。";

        // ── 1.7 实测指纹（毒丸对照只改这里）────────────────────────────
        private const int VanillaCode = 61;
        private const int VanillaInstrs = 21;
        private const int VanillaMaxStack = 3;
        private const int VanillaLocals = 1;
        private const int VanillaEh = 0;
        
        //   VanillaRet 为 2：与原版 ret 计数逐条相符。
        private const int VanillaRet = 2;
        private const int WantAny = 1;
        private const int WantEventQueueSfield = 1;
        private const int WantLambdaCacheSfield = 1;
        private const int WantLdftn = 1;
        private const int WantFuncNewobj = 1;
        private const int WantLambdaCacheStfield = 1;
        private const int WantUseStandardWindowCall = 1;
        private const int LambdaInstrs = 5;
        private const int LambdaCodeBytes = 10;

        private static long calls, hits, degraded;
        // ★ RimLean 特敏探针：Slot=manifest行号(215)；打点见Prefix（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 214;

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁靶：属性 getter ────────────────────────────────────────────────
        // ⚠ 用 PropertyGetter；⛔ 不把属性名当方法名（1.7 实测 METHOD_NOT_FOUND）。
        //   ⚠ 本工程所用 Harmony 版本的 AccessTools.PropertyGetter 返回 MethodBase，故按 MethodBase 持有。
        private static readonly MethodBase MTarget =
            AccessTools.PropertyGetter(typeof(LongEventHandler),
                                       "AnyEventWhichDoesntUseStandardWindowNowOrWaiting");

        private static readonly MethodInfo MAny =
            FindBySig(typeof(Enumerable), "Any", 2);
        private static readonly FieldInfo FEventQueue =
            AccessTools.Field(typeof(LongEventHandler), "eventQueue");
        // ⚠ V7 排雷：原 getter 先读静态字段 currentEvent（已出队、不在 eventQueue 内）的 UseStandardWindow。
        private static readonly FieldInfo FCurrentEvent =
            AccessTools.Field(typeof(LongEventHandler), "currentEvent");
        // ⚠ 缓存委托字段 <>9__14_0 声明在**嵌套**类型 Verse.LongEventHandler+<>c 上，
        //   ⛔ 不能用 AccessTools.Field(typeof(LongEventHandler), ...) 查（嵌套类型假 0）。
        //   故按嵌套类型名定位，且**延后到 Validate 里解析**（此时才有 cType）。
        private static FieldInfo FLambdaCache;

        private static Type TNested;
        private static MethodInfo MLambda;
        private static Func<bool> Loop;

        /// <summary>负对照基准：同一类型上的另一个 getter。</summary>
        private static readonly MethodBase MNegControl =
            AccessTools.PropertyGetter(typeof(LongEventHandler), "AnyEventNowOrWaiting");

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
        // 编译期索引循环（消除装箱枚举器 + LINQ 迭代器）
        // ══════════════════════════════════════════════════════════════════════
        /// <summary>
        
        /// 任何一步拿不准 ⇒ 返回 null（调用方退回原方法体）。
        /// </summary>
        private static Func<bool> BuildLoop()
        {
            try
            {
                if (FEventQueue == null || FCurrentEvent == null || TNested == null) return null;
                Type qT = TNested;                                  // QueuedLongEvent
                PropertyInfo pUse = qT.GetProperty("UseStandardWindow",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (pUse == null) return null;
                MethodInfo getUse = pUse.GetGetMethod();
                if (getUse == null || getUse.IsAbstract) return null;

                // ⚠⚠ eventQueue 在 1.7 是 **Queue<QueuedLongEvent>**，不是 List<>（首轮实测抓出）。
                //   Queue<T> 没有公开索引器 ⇒ 不能写「索引 for 循环」。
                
                //   直接对它（而非 IEnumerable<T> 接口）调 MoveNext/get_Current 即**零装箱**。
                //   这正是本模块要消除的那个装箱。
                Type queueT = typeof(Queue<>).MakeGenericType(qT);
                MethodInfo qGetEnum = queueT.GetMethod("GetEnumerator",
                    BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (qGetEnum == null) return null;
                Type enumT = qGetEnum.ReturnType;                    
                if (enumT == null || enumT.IsClass) return null;      
                MethodInfo eMoveNext = enumT.GetMethod("MoveNext",
                    BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                PropertyInfo eCurrent = enumT.GetProperty("Current",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (eMoveNext == null || eCurrent == null) return null;
                MethodInfo eGetCurrent = eCurrent.GetGetMethod();
                if (eGetCurrent == null) return null;

                var dm = new DynamicMethod("G1760_anyNoStdWindow",
                                           typeof(bool), Type.EmptyTypes,
                                           typeof(LongEventHandler), true);
                ILGenerator ilg = dm.GetILGenerator();
                // ⚠ 局部变量必须显式声明：DynamicMethod 的 IL 里隐式 local 并非所有运行时都保证。
                ilg.DeclareLocal(queueT);         
                ilg.DeclareLocal(enumT);          
                ilg.DeclareLocal(qT);             
                Label L_end = ilg.DefineLabel();
                Label L_loop = ilg.DefineLabel();
                Label L_queue = ilg.DefineLabel();
                Label L_notNull = ilg.DefineLabel();

                // ⚠ V7 排雷（P1-17-02）：原 getter 先判 currentEvent 非空且非标准窗 ⇒ 直接返回 true，
                //   之后才扫 eventQueue。currentEvent 已出队不在 eventQueue 内，漏判 ⇒ 长事件执行期间错答 false。
                
                ilg.Emit(OpCodes.Ldsfld, FCurrentEvent);
                ilg.Emit(OpCodes.Stloc_2);
                
                ilg.Emit(OpCodes.Ldloc_2);
                ilg.Emit(OpCodes.Brfalse_S, L_queue);
                ilg.Emit(OpCodes.Ldloc_2);
                ilg.Emit(OpCodes.Callvirt, getUse);
                ilg.Emit(OpCodes.Brtrue_S, L_queue);
                ilg.Emit(OpCodes.Ldc_I4_1);
                ilg.Emit(OpCodes.Ret);

                ilg.MarkLabel(L_queue);
                ilg.Emit(OpCodes.Ldsfld, FEventQueue);
                ilg.Emit(OpCodes.Stloc_0);
                
                //   —— 与原版 Enumerable.Any(null, pred) 的异常保持一致（可达性见合同行为差异面 ①）
                ilg.Emit(OpCodes.Ldloc_0);
                ilg.Emit(OpCodes.Brtrue_S, L_notNull);
                ilg.Emit(OpCodes.Ldstr, "source");
                ilg.Emit(OpCodes.Newobj,
                    typeof(ArgumentNullException).GetConstructor(
                        BindingFlags.Public | BindingFlags.Instance, null,
                        new Type[] { typeof(string) }, null));
                ilg.Emit(OpCodes.Throw);

                ilg.MarkLabel(L_notNull);
                ilg.Emit(OpCodes.Ldloc_0);
                ilg.Emit(OpCodes.Call, qGetEnum);
                ilg.Emit(OpCodes.Stloc_1);

                ilg.MarkLabel(L_loop);
                ilg.Emit(OpCodes.Ldloca_S, 1);
                ilg.Emit(OpCodes.Call, eMoveNext);
                ilg.Emit(OpCodes.Brfalse_S, L_end);
                ilg.Emit(OpCodes.Ldloca_S, 1);
                ilg.Emit(OpCodes.Call, eGetCurrent);
                ilg.Emit(OpCodes.Callvirt, getUse);
                ilg.Emit(OpCodes.Brtrue_S, L_loop);                 // 仍有标准窗 ⇒ 继续
                ilg.Emit(OpCodes.Ldc_I4_1);
                ilg.Emit(OpCodes.Ret);

                ilg.MarkLabel(L_end);
                ilg.Emit(OpCodes.Ldc_I4_0);
                ilg.Emit(OpCodes.Ret);

                return (Func<bool>)dm.CreateDelegate(typeof(Func<bool>));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1760", e);
                return null;                                   // 编译失败 ⇒ 永久走原版
            }
        }

        /// <summary>
        /// 队列存在性判定的编译期入口。Loop 为 null ⇒ 返回 null 让调用方退回原版。
        /// </summary>
        private static bool? Fast()
        {
            if (Loop == null)
            {
                Func<bool> b = BuildLoop();
                if (b == null) { degraded++; return null; }
                Loop = b;
            }
            try { return Loop(); }
            catch (Exception e) { Probe.ReportException(Slot, "G1760", e); degraded++; return null; }                // 异常 ⇒ 交还原方法体逐字执行
        }

        // ══════════════════════════════════════════════════════════════════════
        // Prefix —— 短路原方法体；任何前提不成立即 return true（原样执行）
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyPrefix]
        public static bool Prefix(ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            bool? r = Fast();
            if (r == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                        // 降级：原版逐字执行
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            __result = r.Value;
            return false;
        }

        public static void Clear()
        {
            calls = 0; hits = 0; degraded = 0;
            Loop = null;
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ⚠ 直接复用 HarmonyLib.CodeInstruction，不另立同名私有类型
        //   （自定义同名类型会遮蔽 Harmony 的那个 ⇒ CS0050/CS0051）。
        // ═ Ldc_I4_S 走 ShortInlineVar 分支，operand 必须按**实际步长**取 1 字节，
        
        // ═ InlineMethod 必须用 3 参重载 ResolveMethod：嵌套泛型宿主类型下
        //   1 参重载对含类型实参的 MemberRef 会解析失败。
        // ═ ⛔ 跨程序集禁用 MetadataToken 相等（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
        // ═ 本模块**不统计任何指向本程序集（G1760 自身）方法的指令**——
        //   因此不存在「引用的方法其实是本模块自己」的自指计数问题
        //   （避免把「补丁体里被调用的方法」误当补丁靶）。
        // ═ lambda 方法体在 **<>c** 嵌套类型上，Validate 里用 GetNestedTypes 定位，
        //   ⛔ 不用扁平名（嵌套类型假 0）。
        // ═ 反向：本模块**没有**把 Verse.Log::Error 等第三方方法的调用点纳入锚点，
        //   ⇒ 不制造无谓的冲突面。
        // ═ ANCHOR_ONLY 不是冲突（那是 Validate 内部的校验锚点）。
        // ═ 本模块与清图模块无靶重叠（getter vs ClearAllMapsAndWorld）。
        // ═ 与收尾模块的分工：该模块打在 ExecuteToExecuteWhenFinished（收尾标签），
        //   本模块打在 getter（排队门扫描），靶不同、互不覆盖。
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

        private static List<CodeInstruction> Decode(MethodBase m)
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
                        case OperandType.InlineMethod:
                            operand = SafeMethod(m, BitConverter.ToInt32(il, i));
                            if (operand == null && op == OpCodes.Newobj)
                                
                                //   ResolveMethod 对它常解析失败 ⇒ 必须走 ResolveMember。
                                operand = SafeCtor(m, BitConverter.ToInt32(il, i));
                            break;
                        case OperandType.InlineField: operand = SafeField(m, BitConverter.ToInt32(il, i)); break;
                    }
                    if (operand == null && len == 1)
                        operand = (op.OperandType == OperandType.ShortInlineI
                                        ? (int)(sbyte)il[i]
                                        : (object)(int)il[i]);
                    if (operand == null && len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                    if (operand == null && len == 4) operand = BitConverter.ToInt32(il, i);
                    if (operand == null && len == 8) operand = BitConverter.ToInt64(il, i);
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static MethodInfo SafeMethod(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1760", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1760", e); }
                // ⚠ 本运行时的 Module.ResolveMethod 各重载一律返回 MethodBase，故用 as 收窄。
                return ctx.Module.ResolveMethod(tok, tgen, mgen) as MethodInfo;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1760", e); return null; }
        }

        /// <summary>
        
        /// ⚠ 泛型实例化构造器（如 Func`2&lt;QueuedLongEvent,Boolean&gt;::.ctor）走 ResolveMethod 会失败，
        ///   必须用 ResolveMember（MemberRef 的签名自带实例化类型）。
        /// </summary>
        private static ConstructorInfo SafeCtor(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1760", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1760", e); }
                return ctx.Module.ResolveMember(tok, tgen, mgen) as ConstructorInfo;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1760", e); return null; }
        }

        private static FieldInfo SafeField(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1760", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1760", e); }
                return ctx.Module.ResolveField(tok, tgen, mgen);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1760", e); return null; }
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
                // ⛔ 跨程序集禁用 MetadataToken 相等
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

        private static int CountFieldAccess(List<CodeInstruction> body, string fieldName, bool store)
        {
            if (body == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                bool isStore = ci.opcode == OpCodes.Stsfld;
                bool isLoad = ci.opcode == OpCodes.Ldsfld;
                if (store ? !isStore : !isLoad) continue;
                var fi = ci.operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name != fieldName) continue;
                if (fi.DeclaringType == null) continue;
                if (fi.DeclaringType.FullName != "Verse.LongEventHandler" &&
                    !fi.DeclaringType.FullName.StartsWith("Verse.LongEventHandler+"))
                    continue;
                n++;
            }
            return n;
        }

        /// <summary>
        /// 按名 + 形参个数取方法。
        /// ⚠ **不**跳过泛型方法定义：`System.Linq.Enumerable::Any` 本身就是泛型方法
        ///   （Any&lt;TSource&gt;(IEnumerable&lt;TSource&gt;, Func&lt;TSource,bool&gt;)），
        ///   跳过它会让锚点 MAny 恒为 null ⇒ Validate 直接 BLOCK（首轮实测踩到）。
        ///   锚点比对只用 Name + DeclaringType.FullName，不需要构造泛型实例。
        /// </summary>
        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            if (t == null) return null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                if (all[i].GetParameters().Length != argc) continue;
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
                if (Gate.ContractPolicyVersion < 4) return "G1760要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17) return "G1760仅在宿主代际 1.7 上验证过";

                // ── 安全阀 3：补丁靶身份 ──
                if (MTarget == null)
                    return "G1760 属性getter AnyEventWhichDoesntUseStandardWindowNowOrWaiting 未解析" +
                           "（⛔ 勿把属性名当方法名查）";
                if (!MTarget.IsStatic) return "G1760补丁靶 get_AnyEventWhich… 变成了实例方法";
                MethodInfo mti = MTarget as MethodInfo;
                if (mti == null) return "G1760补丁靶不是 MethodInfo（属性 getter 解析异常）";
                if (mti.ReturnType != typeof(bool))
                    return "G1760补丁靶返回类型≠Boolean，实测" + mti.ReturnType.Name;
                if (MTarget.DeclaringType == null ||
                    MTarget.DeclaringType.FullName != "Verse.LongEventHandler")
                    return "G1760补丁靶声明类型不是 Verse.LongEventHandler";
                if (MTarget.GetParameters().Length != 0)
                    return "G1760补丁靶参数数≠0，实测" + MTarget.GetParameters().Length;

                int props = 0;
                foreach (PropertyInfo p in MTarget.DeclaringType.GetProperties(
                            BindingFlags.Public | BindingFlags.NonPublic |
                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    if (p.Name == "AnyEventWhichDoesntUseStandardWindowNowOrWaiting") props++;
                if (props != 1) return "G1760同名属性数≠1，实测" + props;

                // ── 安全阀 4：IL 体指纹 ──
                MethodBody mb = MTarget.GetMethodBody();
                if (mb == null) return "G1760原方法体不可读";
                byte[] ilb = mb.GetILAsByteArray();
                if (ilb == null || ilb.Length != VanillaCode)
                    return "G1760codeSize≠" + VanillaCode + "，实测" + (ilb == null ? -1 : ilb.Length);
                if (mb.MaxStackSize != VanillaMaxStack)
                    return "G1760maxStack≠" + VanillaMaxStack + "，实测" + mb.MaxStackSize;
                if (mb.LocalVariables.Count != VanillaLocals)
                    return "G1760locals≠" + VanillaLocals + "，实测" + mb.LocalVariables.Count;
                if (mb.ExceptionHandlingClauses.Count != VanillaEh)
                    return "G1760EH≠" + VanillaEh + "，实测" + mb.ExceptionHandlingClauses.Count;

                List<CodeInstruction> body = Decode(MTarget);
                if (body.Count != VanillaInstrs)
                    return "G1760指令数≠" + VanillaInstrs + "，实测" + body.Count;
                int nRet = CountOpcode(body, OpCodes.Ret);
                if (nRet != VanillaRet) return "G1760ret 命中" + nRet + "，要求" + VanillaRet;

                // ── 安全阀 5：锚点计数 ──
                if (MAny == null) return "G1760锚点 Enumerable::Any 未解析";
                if (FEventQueue == null) return "G1760锚点字段 eventQueue 未解析";

                int a1 = CountCall(body, MAny);
                if (a1 != WantAny) return "G1760锚点1 Enumerable::Any 命中" + a1 + "，要求" + WantAny;
                int a2 = CountFieldAccess(body, "eventQueue", false);
                if (a2 != WantEventQueueSfield) return "G1760锚点2 ldsfld eventQueue 命中" + a2;
                int a3 = CountFieldAccess(body, "<>9__14_0", false);
                if (a3 != WantLambdaCacheSfield) return "G1760锚点3 ldsfld <>9__14_0 命中" + a3;
                int a3b = CountFieldAccess(body, "<>9__14_0", true);
                if (a3b != WantLambdaCacheStfield) return "G1760锚点3b stsfld <>9__14_0 命中" + a3b;
                int a4 = CountOpcode(body, OpCodes.Ldftn);
                if (a4 != WantLdftn) return "G1760锚点4 ldftn 命中" + a4 + "，要求" + WantLdftn;

                int funcNew = 0, useStd = 0;
                foreach (CodeInstruction ci in body)
                {
                    if (ci.opcode == OpCodes.Newobj)
                    {
                        var ctor = ci.operand as ConstructorInfo;
                        if (ctor != null && ctor.DeclaringType != null &&
                            ctor.DeclaringType.FullName.StartsWith("System.Func`2")) funcNew++;
                    }
                    var mi = ci.operand as MethodInfo;
                    if (mi != null && mi.Name == "get_UseStandardWindow" && mi.DeclaringType != null &&
                        mi.DeclaringType.FullName.StartsWith("Verse.LongEventHandler+")) useStd++;
                }
                if (funcNew != WantFuncNewobj)
                    return "G1760锚点5 newobj Func`2 命中" + funcNew + "，要求" + WantFuncNewobj;
                if (useStd != WantUseStandardWindowCall)
                    return "G1760锚点6 callvirt get_UseStandardWindow 命中" + useStd;

                // ── 安全阀 6：谓词纯读锚点（本机制等价性的唯一前提）──
                Type cType = MTarget.DeclaringType.GetNestedType("<>c",
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (cType == null) return "G1760谓词锚点：找不到嵌套类型 Verse.LongEventHandler+<>c";
                FLambdaCache = cType.GetField("<>9__14_0",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (FLambdaCache == null)
                    return "G1760锚点：缓存委托字段 Verse.LongEventHandler+<>c::<>9__14_0 未解析";
                MLambda = FindBySig(cType, "<get_AnyEventWhichDoesntUseStandardWindowNowOrWaiting>b__14_0", 1);
                if (MLambda == null) return "G1760谓词锚点：找不到 lambda 方法 b__14_0";
                MethodBody lb = MLambda.GetMethodBody();
                if (lb == null) return "G1760谓词锚点：lambda 无方法体";
                byte[] lbytes = lb.GetILAsByteArray();
                if (lbytes == null || lbytes.Length != LambdaCodeBytes)
                    return "G1760谓词锚点：lambda codeSize≠" + LambdaCodeBytes +
                           "，实测" + (lbytes == null ? -1 : lbytes.Length);
                List<CodeInstruction> lbody = Decode(MLambda);
                if (lbody.Count != LambdaInstrs)
                    return "G1760谓词锚点：lambda 指令数≠" + LambdaInstrs + "，实测" + lbody.Count;
                if (lbody[0].opcode != OpCodes.Ldarg_1)
                    return "G1760谓词锚点：lambda 首指令不是 ldarg.1，实测" + lbody[0].opcode.Name;
                if (lbody[1].opcode != OpCodes.Callvirt)
                    return "G1760谓词锚点：lambda 次指令不是 callvirt，实测" + lbody[1].opcode.Name;
                var pmi = lbody[1].operand as MethodInfo;
                if (pmi == null || pmi.Name != "get_UseStandardWindow")
                    return "G1760谓词锚点：lambda 次指令不是 get_UseStandardWindow";
                
                //   **InlineNone（长度 0）** ⇒ Decode 出的 operand 恒为 null。
                
                bool zeroConst = lbody[2].opcode == OpCodes.Ldc_I4_0 ||
                                 ((lbody[2].operand is int) && (int)lbody[2].operand == 0);
                if (!zeroConst)
                    return "G1760谓词锚点：lambda 第3指令不是 ldc.i4.0（谓词不再是 !UseStandardWindow），实测" +
                           lbody[2].opcode.Name;
                if (lbody[3].opcode != OpCodes.Ceq)
                    return "G1760谓词锚点：lambda 第4指令不是 ceq，实测" + lbody[3].opcode.Name;
                if (lbody[4].opcode != OpCodes.Ret)
                    return "G1760谓词锚点：lambda 末指令不是 ret，实测" + lbody[4].opcode.Name;

                // ── 安全阀 7：结构锚点 ──
                TNested = MTarget.DeclaringType.GetNestedType("QueuedLongEvent",
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (TNested == null) return "G1760结构锚点：找不到嵌套类型 QueuedLongEvent";
                if (FEventQueue.FieldType != typeof(Queue<>).MakeGenericType(TNested))
                    return "G1760结构锚点：eventQueue 字段类型不是 Queue<QueuedLongEvent>，实测" +
                           FEventQueue.FieldType.FullName;
                if (TNested.GetProperty("UseStandardWindow",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) == null)
                    return "G1760结构锚点：QueuedLongEvent 上没有 UseStandardWindow 属性";

                // ── 安全阀 8：负对照（同类型另一个 getter 里 Enumerable::Any 必须 0）──
                if (MNegControl == null) return "G1760负对照基准 get_AnyEventNowOrWaiting 未解析";
                int negHits = CountCall(Decode(MNegControl), MAny);
                if (negHits != 0) return "G1760负对照失败 get_AnyEventNowOrWaiting 里 Enumerable::Any 命中" + negHits;

                // ── 安全阀 9：编译期循环必须真的能编出来 ──
                if (BuildLoop() == null) return "G1760编译期循环 BuildLoop() 失败";
                return null;
            }
            catch (Exception e)
            {
                return "G1760 Validate 异常/" + Gate.Desc(e);
            }
        }

        public static string Report()
        {
            return "G1760 调用=" + calls + "｜命中跳过=" + hits + "｜降级=" + degraded + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
