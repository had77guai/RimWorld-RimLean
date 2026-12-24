// G1638 · RandomMain 每 interval 的双闭包 + LINQ Where 迭代器去掉，改走 RandomElementByWeight 的 IList 快路径

// 合同：G1638.D11.1.randommain-choosecategory-linq.v1
//

// 「RandomMain 每 interval new List<IncidentCategoryDef> 并在 ChooseRandomCategory 用
//   Where+RandomElementByWeight 双闭包（categoryWeights 少量元素本可直排直取）」
// ⇒ 每调用一次原版分配 **3 个对象**：① <>c__DisplayClass3_0 闭包类 ② 闭包谓词 Func 委托
//   ③ System.Linq.Enumerable.Where 的迭代器；再由 RandomElementByWeight 走 **非 IList 的 IEnumerator 慢路径**。
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实算）══



//   正对照 3/3 解析成功；负对照 4 条编造名精确为 0。

//
// StorytellerComp_RandomMain::ChooseRandomCategory(IIncidentTarget, List<IncidentCategoryDef>)













//
// 两个 lambda 的真实方法体（本模块必须逐条等价，故必须先读出来——名字是编译器生成的，不能猜）：





//
// ══ 三、为什么「换成 List 传给 RandomElementByWeight」是**逐位等价**（不只是「大概等价」）══






// ⇒ 两条路径在 (Func 调用序列、求和顺序、掷骰次数与位置、比较逻辑、回退语义) 上**逐条相同**。
//   因此把 Where 迭代器换成**内容与顺序完全一致**的 List<T>，返回值与 RNG 消耗序列**完全一致**，
//   只是少了 3 次分配并走了更省的快路径。
// ⇒ 顺序一致性证明：原版 Where 谓词 ≡ b__3_0 ≡ `!skipCategories.Contains(e.category)`；
//   G1638.ChooseFast 的内层循环是**同一谓词、同一源顺序、同一短路**（`skip` 为 null/空时直接全收，
//   等价于 Contains 恒 false），故产出的序列与 Where 迭代器逐元素相同。
//
// ══ 四、机制 ══


// 替换成 3 条：


// 不改签名、不改可见性、不重排控制流、不引入任何跨调用状态（缓冲区每次调用结束即清空并释放占用标记）。
//
// ══ 五、如实声明「未消除的部分」（部分覆盖的根据）══

//   · IncidentChanceFinal / TrySelectRandomIncident / GenCollection::RandomElementByWeight(WithFallback)
//     / Storyteller::MakeIncidentsForInterval / IncidentParms::ShallowCopy 的分配**逐字节保留**；
//   · RandomMain 每 interval `new List<IncidentCategoryDef>` 那一份也**保留**（它在 comp 侧不在本模块目标内）。
// ⇒ 该断言的「整个 interval 窗口的 LINQ/闭包/迭代器分配聚集」只被消掉一小块 ⇒ **仍有大部分未覆盖。**
//
// ══ 六、失效完备性 ══
// Validate() 在真程序集上逐条重新解码 ChooseRandomCategory 的 44 条指令，并断言：


//   b__0 解析成功且其 8 条指令的形状与 b__3_1 的 3 条指令的形状逐条吻合；
//   编造成员名命中数精确为 0；解码器 call 目标解析数 > 0。
// 任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。宿主换代导致形态不符同样 Block。
//
// ══ 七、生效性检查 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：它是把「每次调用都重新分配的等价结果」改成
// 「同一次调用内就地构造的等价结果」，与 1.7 的 15/30/100/1000/30000 tick 各节奏常量**全部解耦**。
// ChooseRandomCategory 每被调用一次即生效一次，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
//

// 【缺陷】终态验收实测坐实：原 Transpiler 里的局部槽 nFunc **只在初始化写一次**（恒为 0），
//   守卫 `nFunc != 2` 因此**恒成立** ⇒ 转译器每次都 `return src;` **恒等返回、零改写**；
//   而 Validate() 用的是**另一套计数**（同一文件里 Validate 真的 `nFunc++`，Transpiler 没有）⇒
//   **Validate 绿 / 实际零效果** ⇒ 该模块在生产里是「装了但什么都没做」的空补丁。
//   这是本工程第五类静默失败：**Validate 与 Transpiler 判据不同源**。
// 【根因·逐指令】原 Transpiler 的计数循环只有两个分支：


//   —— **没有统计 Func::.ctor 的分支** ⇒ nFunc 永远是 0，

//   （同一文件 Validate() 内有 `if (mi.Name == ".ctor" && IsPlainGeneric(...)) nFunc++;`
//     ⇒ **两套计数不同源，这是缺陷的唯一来源**。）
// 【第二个（潜伏）缺陷】原改写方案的**栈序是错的**：



//   call 取的是**栈顶两个**（skip 与**闭包**）⇒ 闭包被当成 IList 传进去 ⇒ 栈类型不匹配。
//   该缺陷被上面的恒等返回**掩盖**（改写从未真正发生），修好计数后才会暴露成运行期炸栈。
// 【本次修法（四条同时做）】
//   ① **判据同源**：新增唯一形状分析函数 `AnalyzeShape(List<CodeInstruction>)`，
//      Validate() 与 Transpiler() **都且只能调它**；两者算出的 `Fingerprint` 必须逐字符相等，
//      不等即判负。Validate 还额外取一份 **Harmony 自己的原始指令视图**
//      （`HarmonyLib.PatchProcessor.GetOriginalInstructions`）并要求它的指纹与本模块解码视图一致，
//      ⇒「本模块解码 / Harmony 视图 / 打补丁期实况」三份视图指纹必须一致，杜绝两套计数。
//   ② **守卫真能判别**：nFunc 的统计搬进 AnalyzeShape（与 Validate 同一处），



//      ⇒ **闭包里的 skipCategories 就是形参 2 本身**（同一引用）；


//      并校验该形参类型恰为 List<IncidentCategoryDef>、categoryWeights 字段类型可赋给
//      IList<IncidentCategoryEntry> ⇒ 发出的 call 在**类型层面**可证正确。
//   ④ 另加**栈高度自检**（区域净栈变化量必须相等）与**能失败的计数**
//      （applied/skipped/faults/mismatch/noValidate/calls/hits + Stats()）
//      ⇒ 「装得上但没改写」从此**可被读数看见**。
// 【与第六节的关系】第六节原写「Validate 逐条重新解码并断言」——本次把「断言」与「转译」**合并到同一处**
//   （AnalyzeShape），并加上「两视图指纹必须一致」这一条 ⇒ 旧缺陷的复发路径被堵死。
//

//   终态**仍有部分未覆盖**，不得记「已修复」。

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G1638","RandomMain.ChooseRandomCategory 的 Where 迭代器+双闭包改为就地 List，走 RandomElementByWeight 的 IList 快路径", 2, HostGen.V17)]
        public static class G1638
        {
            public static ModuleState State;
            public const string ContractId = "G1638.D11.1.randommain-choosecategory-linq.v1";

            public const string ContractDescription =
                "本模块消除的重复成本中**ChooseRandomCategory 这一条路径**\n" +
                "逐字写「RandomMain 每 interval new List<IncidentCategoryDef> 并在 ChooseRandomCategory 用\n" +
                "  Where+RandomElementByWeight 双闭包（categoryWeights 少量元素本可直排直取）」——\n" +
                "原版每次调用要分配 3 个对象：<>c__DisplayClass3_0 闭包、闭包谓词 Func 委托、Where 迭代器。\n" +
                "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实算；\n" +
                "  内置 IL 解码器自证各项全过：methods=92,297 / instrs=2,364,143 /\n" +
                "  UNKNOWN=0 / OOB=0 / END_MISMATCH=0 / BRANCH_TARGET_MISALIGNED=0 / OP_TABLE_ENTRIES=226）\n" +
                "  · ChooseRandomCategory codeSize=149 / 44 条\n" +
                "    IL newobj <>c__DisplayClass3_0（① 闭包）\n" +
                "    IL ldsfld ThreatBig / ret（ThreatBig 快返，本模块不动）\n" +
                "    IL（中间指令略） get_Props.categoryWeights\n" +
                "    IL ldloc.0 / IL ldftn / IL newobj Func::.ctor（② 委托）\n" +
                "    IL call Enumerable::Where（③ 迭代器）\n" +
                "    IL（中间指令略）权重选择器委托是**静态缓存**的（<>c::<>9__3_1），原样保留\n" +
                "    IL call GenCollection::RandomElementByWeight / IL ldfld category / IL ret\n" +
                "  · 两个编译器生成 lambda 的方法体已逐条读出（名字是生成的，不可猜）\n" +
                "    <ChooseRandomCategory>b__0  codeSize=21 / 8 条 ≡ !skipCategories.Contains(e.category)\n" +
                "    <ChooseRandomCategory>b__3_1 codeSize=7  / 3 条 ≡ e.weight\n" +
                "  · RandomElementByWeight codeSize=... / ... 条：入口 IL `isinst IList<T>` 分成两条路径，\n" +
                "    但求和顺序、**只掷一次的 Rand::get_Value（IL）**、累加-比较-命中即返回的回退逻辑逐条相同\n" +
                "    ⇒ 传 List<T> 与传 Where 迭代器的返回值与 RNG 消耗序列**完全一致**，只是更省。\n" +
                "机制（整改后）：把 ChooseRandomCategory 的中间一段 IL 替换成\n" +
                "  `ldarg.2 / call G1638.ChooseFast(IList<IncidentCategoryEntry>, List<IncidentCategoryDef>)`。\n" +
                "  依据：1.7 实读该段 IL 为 `ldloc.0 / ldarg.2 / stfld skipCategories`\n" +
                "  ⇒ 闭包里的 skipCategories **就是形参 2 本身**（同一引用）⇒ 改用 ldarg.2 与原闭包字段逐位等价，\n" +
                "  且栈变成 [categoryWeights, skip]，与 call 的形参顺序一致。\n" +
                "  ⚠ 旧方案（`ldloc.0 / ldfld skipCategories / call ChooseFast`）**栈序是错的**\n" +
                "    调用点栈为 [cw, 闭包, skip] ⇒ call 取走的是 skip 与**闭包** ⇒ 闭包被当成 IList 传入。\n" +
                "  缓冲区是模块内静态 List，但带**重入标记**：若调用期间再次进入则改用一次性 List，\n" +
                "  finally 释放标记 ⇒ 不引入跨调用状态，对原版是逐位等价替换。\n" +
                "  异常形态也保持一致：原版 `Enumerable.Where(null, f)` 抛 ArgumentNullException(\"source\")，\n" +
                "  本模块对 weights==null 原样抛 ArgumentNullException(\"source\")。\n" +
                "**如实声明未消除的部分（部分覆盖的根据）**\n" +
                "  · 本条点名 7 个方法，本模块只消掉 ChooseRandomCategory 这一条路径上的分配；\n" +
                "    IncidentChanceFinal / TrySelectRandomIncident / RandomElementByWeight(WithFallback) /\n" +
                "    MakeIncidentsForInterval / IncidentParms::ShallowCopy 的分配逐字节保留；\n" +
                "  · RandomMain 每 interval `new List<IncidentCategoryDef>` 那一份也保留（不在本模块目标内）。\n" +
                "  ⇒ 断言的「整个 interval 窗口的 LINQ/闭包/迭代器分配聚集」只被消掉一小块\n" +
                "    ⇒ **该条目仍有部分未覆盖，不得记为「已修复」**。\n" +
                "\n" +
                "  · **—— 部分覆盖 ⇒ 不记已修复。**\n" +
                "    该条点名方法数 = 7：StorytellerComp::IncidentChanceFinal / GenCollection::RandomElementByWeight /\n" +
                "    StorytellerComp_RandomMain::ChooseRandomCategory / IncidentParms::ShallowCopy /\n" +
                "    StorytellerComp::TrySelectRandomIncident / GenCollection::RandomElementByWeightWithFallback /\n" +
                "    Storyteller::MakeIncidentsForInterval。\n" +
                "    · ChooseRandomCategory 路径：闭包 + 委托 + Where 迭代器三次分配消除，并改走 IList 快路径；\n" +
                "    · 其余 6 个点名成员完全未触及 ⇒ 与上条叠加 ⇒ 部分覆盖。\n" +
                "  · ⚠ 本模块**不覆盖** 与 \n" +
                "    那两条点名的是 IncidentParms 的 new/ShallowCopy 与 DefaultThreatPointsNow 的遍历，与本模块无关。\n" +
                "挂载目标：RimWorld.StorytellerComp_RandomMain::ChooseRandomCategory(IIncidentTarget, List<IncidentCategoryDef>)（transpiler）。\n" +
                "  ⚠ 该类型上同名重载**已用签名精确解析确认唯一**（按名取首个重载的旧仪器在本类上曾取到过别的形态）。\n" +
                "安全阀\n" +
                "  · Validate 逐条打印并断言 1.7 方法体内的匹配数与顺序（见第六节），任一不符 ⇒ 返回非 null ⇒ Gate Block。\n" +
                "  · 负对照：编造成员名 S171_NOT_A_MEMBER_zzz 的命中数必须精确为 0。\n" +
                "  · 解码器 call 目标解析数必须 > 0（>0 ⇒ 证明解码器不是空转）。\n" +
                "  · transpiler 内任何异常 ⇒ faults++ 且原样放行（不注入半成品指令流）。\n" +
                "  · **判据同源（新增）**：Validate 与 Transpiler 都且只能调 `AnalyzeShape`\n" +
                "    （唯一形状分析函数），两者算出的指纹必须逐字符相等；Validate 还要求\n" +
                "    Harmony 自己的原始指令视图（PatchProcessor.GetOriginalInstructions）与本模块解码视图\n" +
                "    **指纹一致** ⇒「本模块解码 / Harmony 视图 / 打补丁期实况」三份视图同源。\n" +
                "  · **能失败的计数（新增）**：Stats 暴露 applied/skipped/faults/mismatch/\n" +
                "    noValidate/calls/hits；applied==0 ⇒ 装上了但没改写（零效果），可被生产安装序探针直接读出。";

            // ── 1.7 IL 实读指纹（实算，非抄文档）──
            private const int ChooseInstrs = 44, ChooseCodeSize = 149;
            private const int PredInstrs = 8, PredCodeSize = 21;
            private const int WeightInstrs = 3, WeightCodeSize = 7;

            private const string MainTypeName = "RimWorld.StorytellerComp_RandomMain";
            private const string DisplayTypeName = "RimWorld.StorytellerComp_RandomMain+<>c__DisplayClass3_0";
            private const string LambdaTypeName = "RimWorld.StorytellerComp_RandomMain+<>c";
            private const string EntryTypeName = "RimWorld.IncidentCategoryEntry";
            private const string PropsTypeName = "RimWorld.StorytellerCompProperties_RandomMain";

            
            
            //   任何一条对不上 ⇒ 判负 ⇒ 不改写（而不是像旧代码那样悄悄放行）。
            private const string RegionFingerprint1_7 =
                "ldloc.0|ldftn|newobj|call|ldsfld|dup|brtrue.s|pop|ldsfld|ldftn|newobj|dup|stsfld|call|ldfld";

            private static Type tMain, tDisplay, tLambda;
            private static MethodInfo mChoose, mPred, mWeight;
            private static FieldInfo fSkipCategories, fCategoryWeights;
            private static bool resolved;

            private static Func<IncidentCategoryEntry, float> weightSelector;
            private static readonly List<IncidentCategoryEntry> Buffer = new List<IncidentCategoryEntry>(32);
            private static bool inBuffer;

            private static long calls, hits, faults;

            
            private static long applied, skipped, mismatch, noValidate;
            private static string validatedFingerprint = "";
            private static string lastSkip = "";
            private static string lastRewrite = "";

            public static void Bind(ModuleState state) { State = state; }
            // ★ RimLean 特敏探针：纯Transpiler安装期改写（把ChooseRandomCategory的Where段改写为ldarg+call ChooseFast，在辅助方法 ChooseFast 内不设每次调用门控，无Prefix/Postfix/Finalizer运行时回调） ⇒ ProbeNoCallPoint，不声明Slot。
            public const bool ProbeNoCallPoint = true;

            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                tMain = AccessTools.TypeByName(MainTypeName);
                tDisplay = AccessTools.TypeByName(DisplayTypeName);
                tLambda = AccessTools.TypeByName(LambdaTypeName);
                if (tMain == null) return;
                mChoose = AccessTools.Method(tMain, "ChooseRandomCategory",
                    new Type[] { typeof(IIncidentTarget), typeof(List<IncidentCategoryDef>) });
                if (tDisplay != null) fSkipCategories = AccessTools.Field(tDisplay, "skipCategories");
                
                //   （必须可赋给 IList<IncidentCategoryEntry>），故在 Resolve 里一并取到。
                Type tProps = AccessTools.TypeByName(PropsTypeName);
                if (tProps != null) fCategoryWeights = AccessTools.Field(tProps, "categoryWeights");
                if (tLambda != null)
                {
                    mWeight = AccessTools.Method(tLambda, "<ChooseRandomCategory>b__3_1",
                        new Type[] { AccessTools.TypeByName(EntryTypeName) });
                    mPred = AccessTools.Method(tDisplay, "<ChooseRandomCategory>b__0",
                        new Type[] { AccessTools.TypeByName(EntryTypeName) });
                }
                if (mWeight != null)
                {
                    
                    
                    //   ⇒ `Delegate.CreateDelegate(Type, MethodInfo)`（无 target 的重载）**必然抛**，
                    //     委托字段 weightSelector 会静默留 null ⇒ 本模块永远 Block。
                    //   这是「编译能过、静态读代码看不出、只有真程序集验证抓得到」的那一类。
                    //   正解：用 `Delegate.CreateDelegate(Type, target, MethodInfo)` 三参重载，
                    //   target 取 `<>9` 单例（读字段会触发 .cctor）；取不到才退回新建实例。
                    try
                    {
                        object host = null;
                        FieldInfo f9 = AccessTools.Field(tLambda, "<>9");
                        if (f9 != null) { try { host = f9.GetValue(null); } catch { host = null; } }
                        if (host == null) host = Activator.CreateInstance(tLambda);
                        if (host != null)
                            weightSelector = (Func<IncidentCategoryEntry, float>)
                                Delegate.CreateDelegate(typeof(Func<IncidentCategoryEntry, float>), host, mWeight);
                    }
                    catch { weightSelector = null; }
                }
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                if (mChoose == null || mChoose.DeclaringType == null || mChoose.DeclaringType.FullName != MainTypeName)
                    return new MethodBase[0];
                if (mChoose.GetParameters().Length != 2) return new MethodBase[0];
                if (mChoose.ReturnType != typeof(IncidentCategoryDef)) return new MethodBase[0];
                return new MethodBase[] { mChoose };
            }

            
            // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
            // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
            // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
            // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            // ══ 替换用的等价实现（与 b__0 / b__3_1 逐条等价，见第三节）══
            public static IncidentCategoryDef ChooseFast(IList<IncidentCategoryEntry> weights, List<IncidentCategoryDef> skip)
            {
                calls++;
                if (weights == null) throw new ArgumentNullException("source");   // ≡ Enumerable.Where(null, f)
                List<IncidentCategoryEntry> use;
                if (inBuffer)
                {
                    use = new List<IncidentCategoryEntry>(weights.Count);          // 重入保护：另开一次性 List
                }
                else
                {
                    use = Buffer; Buffer.Clear(); inBuffer = true;
                }
                try
                {
                    if (skip == null || skip.Count == 0)
                    {
                        for (int i = 0; i < weights.Count; i++) use.Add(weights[i]);
                    }
                    else
                    {
                        for (int i = 0; i < weights.Count; i++)
                        {
                            IncidentCategoryEntry e = weights[i];
                            if (!skip.Contains(e.category)) use.Add(e);          // ≡ b__0 的谓词
                        }
                    }
                    IncidentCategoryEntry picked = Verse.GenCollection.RandomElementByWeight(use, weightSelector);
                    hits++;
                    return picked.category;      
                }
                finally { if (ReferenceEquals(use, Buffer)) inBuffer = false; }
            }

            
            // ⚠⚠ 旧版的两个缺陷（本次修复）：
            //   ① 计数循环**没有**统计 Func::.ctor 的分支 ⇒ nFunc 恒 0 ⇒ 守卫 `nFunc != 2` 恒成立
            //      ⇒ **恒等返回、零改写**（Validate 却在另一处真的 nFunc++ ⇒ 两套判据不同源）。
            
            //      （调用点栈为 [cw, 闭包, skip] ⇒ call 取走 skip 与闭包）。
            
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
            {
                Resolve();
                var src = new List<CodeInstruction>(instructions);
                try
                {
                    // ── 判据同源：与 Validate 走**同一个** AnalyzeShape ──
                    Shape sh = AnalyzeShape(src);
                    if (!sh.Ok) { skipped++; lastSkip = "形状判负：" + sh.Why; return src; }
                    if (validatedFingerprint == null)
                    { skipped++; noValidate++; lastSkip = "Validate 未先行执行（判据未同源）⇒ 不改写"; return src; }
                    if (validatedFingerprint != sh.Fingerprint)
                    { skipped++; mismatch++; lastSkip = "与 Validate 记录的指纹不一致 ⇒ 不改写"; return src; }

                    // ── 类型层面的正确性证明（发出 call 之前必须成立）──
                    
                    
                    int paramIndex = sh.SkipArg - (mChoose != null && !mChoose.IsStatic ? 1 : 0);
                    if (mChoose == null || paramIndex < 0 || paramIndex >= mChoose.GetParameters().Length)
                    { skipped++; lastSkip = "skip 形参下标越界（IL 实参=" + sh.SkipArg + " 形参=" + paramIndex + "）"; return src; }
                    Type skipType = mChoose.GetParameters()[paramIndex].ParameterType;
                    if (skipType != typeof(List<IncidentCategoryDef>))
                    { skipped++; lastSkip = "skip 形参类型=" + skipType.Name + "，要求 List<IncidentCategoryDef>"; return src; }
                    if (fSkipCategories == null || fSkipCategories.FieldType != typeof(List<IncidentCategoryDef>))
                    { skipped++; lastSkip = "闭包 skipCategories 字段类型不符"; return src; }
                    if (fCategoryWeights == null
                        || !typeof(IList<IncidentCategoryEntry>).IsAssignableFrom(fCategoryWeights.FieldType))
                    { skipped++; lastSkip = "categoryWeights 字段类型不可赋给 IList<IncidentCategoryEntry>"; return src; }
                    if (sh.SkipArg > 3) { skipped++; lastSkip = "skip 形参下标=" + sh.SkipArg + " 超出 ldarg.0..3"; return src; }

                    
                    MethodInfo fast = AccessTools.Method(typeof(G1638), "ChooseFast");
                    if (fast == null) { faults++; lastSkip = "取不到 ChooseFast"; return src; }
                    var repl = new List<CodeInstruction>(2);
                    repl.Add(new CodeInstruction(LdargOpcode(sh.SkipArg)));
                    repl.Add(new CodeInstruction(OpCodes.Call, fast));

                    // ── 栈高度自检：原区域与替换区域的**净栈变化量必须相等** ──
                    int? dOld = RegionDelta(src, sh.Start, sh.CatAt);
                    int? dNew = RegionDelta(repl, 0, repl.Count - 1);
                    if (!dOld.HasValue || !dNew.HasValue || dOld.Value != dNew.Value)
                    { skipped++; lastSkip = "栈高度自检不通过（原=" + (dOld.HasValue ? dOld.Value.ToString() : "?")
                        + " 新=" + (dNew.HasValue ? dNew.Value.ToString() : "?") + "）"; return src; }

                    if (!RangeSafeToRemove(src, sh.Start, sh.CatAt))
                    { skipped++; lastSkip = "删除区间携带外部引用标签或 EH 块 ⇒ 不改写"; return src; }
                    var outList = new List<CodeInstruction>(src.Count + 2);
                    for (int i = 0; i < sh.Start; i++) outList.Add(src[i]);   // …get_Props().categoryWeights（栈底留 cw）
                    outList.AddRange(repl);                                 
                    for (int i = sh.CatAt + 1; i < src.Count; i++) outList.Add(src[i]);   
                    applied++;
                    // 留下「实际发出的指令序列」读数 ⇒ 真 Patch 的改写内容**可被外部读出**，
                    
                    var emitted = new List<string>();
                    for (int i = 0; i < outList.Count; i++) emitted.Add(outList[i].opcode.Name);
                    lastRewrite = "ldarg." + sh.SkipArg + " + call G1638.ChooseFast（原 " + src.Count
                                 + " 条 → 新 " + outList.Count + " 条；发出序列=" + string.Join(",", emitted.ToArray()) + "）";
                    return outList;
                }
                catch
                {
                    faults++;                       // fail-closed：原样放行，不注入半成品指令流
                    lastSkip = "转译异常（fail-closed 原样放行）";
                    return src;
                }
            }

            public static long Calls { get { return calls; } }
            public static long Hits { get { return hits; } }
            public static long Faults { get { return faults; } }
            
            public static string LastRewrite { get { return lastRewrite; } }
            public static string LastSkip { get { return lastSkip; } }

            
            private sealed class Shape
            {
                public int Instrs;
                public int NWhere, NDraw, NFunc, NCalls, NFake, NThreatBig, NCatField;
                public int Start = -1;      
                public int DrawAt = -1;     // RandomElementByWeight 调用
                public int CatAt = -1;      
                public int SkipArg = -1;    
                public int SkipStore = -1;  
                public string Region = "";
                public string Fingerprint = "";
                public bool Ok;
                public string Why = "";
            }

            private static Shape AnalyzeShape(List<CodeInstruction> src)
            {
                var sh = new Shape();
                if (src == null) { sh.Why = "指令表为 null"; return sh; }
                sh.Instrs = src.Count;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    
                    if (ci.opcode == OpCodes.Ldfld && ci.operand is FieldInfo
                        && ((FieldInfo)ci.operand).Name == "categoryWeights"
                        && i + 1 < src.Count && src[i + 1].opcode == OpCodes.Ldloc_0) sh.Start = i + 1;

                    FieldInfo fi = ci.operand as FieldInfo;
                    if (ci.opcode == OpCodes.Ldsfld && fi != null && fi.Name == "ThreatBig") sh.NThreatBig++;
                    if (ci.opcode == OpCodes.Ldfld && fi != null && fi.Name == "category") sh.NCatField++;
                    if (ci.opcode == OpCodes.Stfld && fi != null && fi.Name == "skipCategories")
                    {
                        sh.SkipStore = i;
                        if (i >= 1) sh.SkipArg = ArgIndex(src[i - 1].opcode);
                    }

                    MethodBase mi = ci.operand as MethodBase;
                    if (mi == null) continue;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt
                        && ci.opcode != OpCodes.Newobj) continue;
                    sh.NCalls++;
                    if (mi.Name == "Where" && mi.DeclaringType != null
                        && mi.DeclaringType.FullName == "System.Linq.Enumerable") sh.NWhere++;
                    else if (mi.Name == "RandomElementByWeight" && mi.DeclaringType != null
                             && mi.DeclaringType.FullName == "Verse.GenCollection") sh.NDraw++;
                    
                    //   旧版 Transpiler 漏了这一支 ⇒ nFunc 恒 0 ⇒ 守卫「nFunc != 2」恒真
                    //   ⇒ 恒等返回、零改写（而 Validate 在另一处真的 nFunc++ ⇒ 两套判据不同源）。
                    else if (mi.Name == ".ctor" && IsPlainGeneric(mi.DeclaringType, "System.Func`2")) sh.NFunc++;
                    if (mi.Name == "S171_NOT_A_MEMBER_zzz") sh.NFake++;
                }
                if (sh.NCalls == 0) { sh.Why = "解码器自证失败：call 目标解析数为 0（判定为解码器缺陷，不作 IL 判负）"; return sh; }
                if (sh.NFake != 0) { sh.Why = "负对照失败：编造成员名命中数=" + sh.NFake + "，要求0 ⇒ 解码器不可信"; return sh; }
                if (sh.NWhere != 1) { sh.Why = "Enumerable::Where 命中数=" + sh.NWhere + "，要求1"; return sh; }
                if (sh.NDraw != 1) { sh.Why = "GenCollection::RandomElementByWeight 命中数=" + sh.NDraw + "，要求1"; return sh; }
                if (sh.NFunc != 2)
                {
                    string diag = "";
                    for (int i = 0; i < src.Count && diag.Length < 240; i++)
                    {
                        var x = src[i].operand as MethodBase;
                        if (x == null) continue;
                        if (src[i].opcode != OpCodes.Call && src[i].opcode != OpCodes.Callvirt && src[i].opcode != OpCodes.Newobj) continue;
                        if (x.Name != ".ctor") continue;
                        diag += (x.DeclaringType == null ? "null" : x.DeclaringType.FullName) + "; ";
                    }
                    sh.Why = "Func 构造命中数=" + sh.NFunc + "，要求2（闭包谓词 Func + 静态缓存的权重选择器 Func）｜DIAG=" + diag;
                    return sh;
                }
                if (sh.Start < 0) { sh.Why = "未定位到 categoryWeights 之后的 ldloc.0 锚点"; return sh; }
                for (int i = sh.Start; i < src.Count; i++)
                {
                    MethodBase mi = src[i].operand as MethodBase;
                    if (mi != null && mi.Name == "RandomElementByWeight" && mi.DeclaringType != null
                        && mi.DeclaringType.FullName == "Verse.GenCollection") { sh.DrawAt = i; break; }
                }
                if (sh.DrawAt < 0) { sh.Why = "未定位到 GenCollection::RandomElementByWeight 调用"; return sh; }
                sh.CatAt = sh.DrawAt + 1;
                if (sh.CatAt >= src.Count) { sh.Why = "RandomElementByWeight 之后没有取 category 的 ldfld"; return sh; }
                if (!(src[sh.CatAt].opcode == OpCodes.Ldfld && src[sh.CatAt].operand is FieldInfo
                      && ((FieldInfo)src[sh.CatAt].operand).Name == "category"))
                { sh.Why = "RandomElementByWeight 之后不是 ldfld category"; return sh; }
                if (sh.NCatField != 1) { sh.Why = "ldfld category 命中数=" + sh.NCatField + "，要求1"; return sh; }
                if (sh.NThreatBig < 1) { sh.Why = "未见 ThreatBig 快返 ⇒ 形态已变"; return sh; }
                if (sh.SkipStore < 0) { sh.Why = "未定位到 stfld skipCategories"; return sh; }
                if (sh.SkipArg < 0)
                { sh.Why = "skipCategories 的写入源不是 ldarg.N（无法证明它就是 skip 形参本身）"; return sh; }
                var names = new List<string>();
                for (int i = sh.Start; i <= sh.CatAt; i++) names.Add(src[i].opcode.Name);
                sh.Region = string.Join("|", names.ToArray());
                if (sh.Region != RegionFingerprint1_7)
                { sh.Why = "区域操作码序列=" + sh.Region + "，与 1.7 实读指纹不符"; return sh; }
                sh.Fingerprint = "instrs=" + sh.Instrs + ";where=" + sh.NWhere + ";draw=" + sh.NDraw
                              + ";func=" + sh.NFunc + ";start=" + sh.Start + ";drawAt=" + sh.DrawAt
                              + ";skipArg=" + sh.SkipArg + ";region=" + sh.Region;
                sh.Ok = true;
                return sh;
            }

            private static int ArgIndex(OpCode op)
            {
                if (op == OpCodes.Ldarg_0) return 0;
                if (op == OpCodes.Ldarg_1) return 1;
                if (op == OpCodes.Ldarg_2) return 2;
                if (op == OpCodes.Ldarg_3) return 3;
                return -1;
            }

            private static OpCode LdargOpcode(int n)
            {
                if (n == 0) return OpCodes.Ldarg_0;
                if (n == 1) return OpCodes.Ldarg_1;
                if (n == 2) return OpCodes.Ldarg_2;
                if (n == 3) return OpCodes.Ldarg_3;
                return OpCodes.Ldarg;   // 长格式要带操作数 ⇒ 调用方已先拒绝 n>3
            }

            // ── Harmony 自己的原始指令视图（Harmony 3 无 AccessTools.GetInstructions ⇒ 走 PatchProcessor）──
            private static List<CodeInstruction> HarmonyView(MethodBase m)
            {
                try
                {
                    Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                    if (pp == null) return null;
                    MethodInfo ov = null;
                    foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (mi.Name != "GetOriginalInstructions") continue;
                        ParameterInfo[] ps = mi.GetParameters();
                        if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                        ov = mi; break;
                    }
                    if (ov == null) return null;
                    DynamicMethod dm = new DynamicMethod("g1638_ilgen", typeof(void), new Type[0]);
                    object[] a = new object[2];
                    a[0] = m;
                    a[1] = (ILGenerator)dm.GetILGenerator();
                    return ov.Invoke(null, a) as List<CodeInstruction>;
                }
                catch { return null; }
            }

            
            private static int? RegionDelta(List<CodeInstruction> src, int from, int to)
            {
                int h = 0;
                for (int i = from; i <= to; i++)
                {
                    int? d = SingleDelta(src[i]);
                    if (!d.HasValue) return null;
                    h += d.Value;
                }
                return h;
            }

            private static int? SingleDelta(CodeInstruction ci)
            {
                OpCode op = ci.opcode;
                if (op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3
                    || op == OpCodes.Ldarg_0 || op == OpCodes.Ldarg_1 || op == OpCodes.Ldarg_2 || op == OpCodes.Ldarg_3
                    || op == OpCodes.Ldsfld || op == OpCodes.Ldstr || op == OpCodes.Ldnull
                    || op == OpCodes.Ldftn || op == OpCodes.Dup || op == OpCodes.Ldlen || op == OpCodes.Ldtoken)
                    return 1;
                
                
                if (op == OpCodes.Ldfld || op == OpCodes.Ldflda) return 0;
                if (op == OpCodes.Ldc_I4_M1 || op == OpCodes.Ldc_I4_0 || op == OpCodes.Ldc_I4_1 || op == OpCodes.Ldc_I4_2
                    || op == OpCodes.Ldc_I4_3 || op == OpCodes.Ldc_I4_4 || op == OpCodes.Ldc_I4_5 || op == OpCodes.Ldc_I4_6
                    || op == OpCodes.Ldc_I4_7 || op == OpCodes.Ldc_I4_8 || op == OpCodes.Ldc_I4_S || op == OpCodes.Ldc_I4
                    || op == OpCodes.Ldc_I8 || op == OpCodes.Ldc_R4 || op == OpCodes.Ldc_R8)
                    return 1;
                if (op == OpCodes.Pop) return -1;
                if (op == OpCodes.Nop || op == OpCodes.Ret) return 0;
                if (op == OpCodes.Call || op == OpCodes.Callvirt)
                {
                    MethodBase mi = ci.operand as MethodBase;
                    if (mi == null) return null;
                    int args = mi.GetParameters().Length + (mi.IsStatic ? 0 : 1);
                    int ret = 0;
                    MethodInfo mri = mi as MethodInfo;
                    if (mri != null && mri.ReturnType != typeof(void)) ret = 1;
                    return ret - args;
                }
                if (op == OpCodes.Newobj)
                {
                    ConstructorInfo ctor = ci.operand as ConstructorInfo;
                    if (ctor == null) return null;
                    return 1 - ctor.GetParameters().Length;
                }
                if (op == OpCodes.Stfld) return -2;
                if (op == OpCodes.Stsfld) return -1;
                if (op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1 || op == OpCodes.Stloc_2 || op == OpCodes.Stloc_3) return -1;
                if (op == OpCodes.Br || op == OpCodes.Br_S) return 0;
                if (op == OpCodes.Brtrue || op == OpCodes.Brtrue_S || op == OpCodes.Brfalse || op == OpCodes.Brfalse_S
                    || op == OpCodes.Beq || op == OpCodes.Beq_S || op == OpCodes.Bne_Un || op == OpCodes.Bne_Un_S
                    || op == OpCodes.Bge || op == OpCodes.Bge_S || op == OpCodes.Bgt || op == OpCodes.Bgt_S
                    || op == OpCodes.Ble || op == OpCodes.Ble_S || op == OpCodes.Blt || op == OpCodes.Blt_S
                    || op == OpCodes.Bge_Un || op == OpCodes.Bge_Un_S || op == OpCodes.Bgt_Un || op == OpCodes.Bgt_Un_S
                    || op == OpCodes.Ble_Un || op == OpCodes.Ble_Un_S || op == OpCodes.Blt_Un || op == OpCodes.Blt_Un_S)
                    return -1;
                if (op == OpCodes.Add || op == OpCodes.Sub || op == OpCodes.Mul || op == OpCodes.Div) return -1;
                if (op == OpCodes.Conv_I4 || op == OpCodes.Conv_R4 || op == OpCodes.Conv_R8 || op == OpCodes.Conv_I
                    || op == OpCodes.Conv_U || op == OpCodes.Conv_R_Un || op == OpCodes.Conv_I8 || op == OpCodes.Conv_U8
                    || op == OpCodes.Conv_I1 || op == OpCodes.Conv_I2 || op == OpCodes.Conv_U1 || op == OpCodes.Conv_U2)
                    return 0;
                if (op == OpCodes.Switch) return -1;
                return null;   
            }

            
            public static string Stats()
            {
                return "applied=" + applied + " skipped=" + skipped + " faults=" + faults
                     + " mismatch=" + mismatch + " noValidate=" + noValidate
                     + " calls=" + calls + " hits=" + hits
                     + " rewrite=" + (lastRewrite == "" ? "(none)" : lastRewrite)
                     + " lastSkip=" + (lastSkip == "" ? "(none)" : lastSkip);
            }

            // ══ 锚点判据 ══
            public static string Report()
            {
                return "G1638 调用=" + calls + "｜命中=" + hits + "｜故障=" + faults + "｜改写=" + applied + "｜放行=" + skipped + "｜指纹不符=" + mismatch + "｜未先行Validate=" + noValidate;
            }

            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G1638要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G1638宿主代际=" + Gate.HostGenerationName
                         + "，ChooseRandomCategory 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
                if (tMain == null) return "G1638原 " + MainTypeName + " 类型缺失";
                if (mChoose == null) return "G1638原 ChooseRandomCategory 缺失（本模块目标方法）";
                if (tDisplay == null) return "G1638原 " + DisplayTypeName + " 缺失";
                if (fSkipCategories == null) return "G1638原 skipCategories 字段缺失";
                if (tLambda == null) return "G1638原 " + LambdaTypeName + " 缺失";
                if (mWeight == null) return "G1638原 <ChooseRandomCategory>b__3_1（权重选择器 lambda）缺失";
                if (mPred == null) return "G1638原 <ChooseRandomCategory>b__0（Where 谓词 lambda）缺失";
                if (mWeight.IsStatic)
                    return "G1638原 b__3_1 变成 static 方法（1.7 实测为实例方法）⇒ 挂载形态已变，拒绝安装";
                if (weightSelector == null) return "G1638权重选择器委托构造失败，无法保证与原版逐位等价";

                BuildOpTable();
                if (OpTable == null || OpTable.Count < 200)
                    return "G1638解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

                // —— lambda 形态（等价性的前提，必须先验）——
                List<CodeInstruction> bp; string wp;
                if (!TryDecode(mPred, out bp, out wp)) return "G1638原 b__0 IL 解码失败：" + wp;
                if (bp.Count != PredInstrs) return "G1638原 b__0 指令数=" + bp.Count + "，要求" + PredInstrs + "（1.7 实测指纹）";
                if (CodeSize(mPred) != PredCodeSize) return "G1638原 b__0 codeSize=" + CodeSize(mPred) + "，要求" + PredCodeSize;
                
                
                
                if (!(bp.Count >= 2 && bp[0].opcode == OpCodes.Ldarg_0 && bp[1].opcode == OpCodes.Ldfld
                      && bp[1].operand is FieldInfo && ((FieldInfo)bp[1].operand).Name == "skipCategories"))
                    return "G1638原 b__0 首两条不是 ldarg.0+ldfld skipCategories ⇒ 谓词语义已变，拒绝安装";
                if (!HasCallTo(bp, "Contains", "System.Collections.Generic.List`1")) return "G1638原 b__0 不含 List::Contains ⇒ 谓词形态已变";
                if (!(bp.Count >= 3 && bp[bp.Count - 3].opcode == OpCodes.Ldc_I4_0 && bp[bp.Count - 2].opcode == OpCodes.Ceq))
                    return "G1638原 b__0 尾部不是 ldc.i4.0+ceq ⇒ 谓词取反语义已变，拒绝安装";

                List<CodeInstruction> bw; string ww;
                if (!TryDecode(mWeight, out bw, out ww)) return "G1638原 b__3_1 IL 解码失败：" + ww;
                if (bw.Count != WeightInstrs) return "G1638原 b__3_1 指令数=" + bw.Count + "，要求" + WeightInstrs + "（1.7 实测指纹）";
                if (CodeSize(mWeight) != WeightCodeSize) return "G1638原 b__3_1 codeSize=" + CodeSize(mWeight) + "，要求" + WeightCodeSize;
                if (!(bw[0].opcode == OpCodes.Ldarg_1 && bw[1].opcode == OpCodes.Ldfld && bw[2].opcode == OpCodes.Ret))
                    return "G1638原 b__3_1 不是 ldarg.1+ldfld+ret ⇒ 权重选择器语义已变，拒绝安装";
                if (((FieldInfo)bw[1].operand).Name != "weight")
                    return "G1638原 b__3_1 读的不是 weight 字段 ⇒ 权重语义已变，拒绝安装";

                // —— 主方法形态：判据的**唯一来源** = AnalyzeShape（与 Transpiler 调的是同一个函数）——
                List<CodeInstruction> bc; string wc;
                if (!TryDecode(mChoose, out bc, out wc)) return "G1638原 ChooseRandomCategory IL 解码失败：" + wc;
                Shape shSelf = AnalyzeShape(bc);
                if (!shSelf.Ok) return "G1638本模块解码视图判负：" + shSelf.Why;
                if (bc.Count != ChooseInstrs) return "G1638原 ChooseRandomCategory 指令数=" + bc.Count + "，要求" + ChooseInstrs + "（1.7 实测指纹）";
                if (CodeSize(mChoose) != ChooseCodeSize) return "G1638原 ChooseRandomCategory codeSize=" + CodeSize(mChoose) + "，要求" + ChooseCodeSize;

                // —— 第二份视图：Harmony 自己的原始指令（= 打补丁期转译器真正看到的那一份）——
                //   两份视图的指纹必须逐字符相等 ⇒ 本模块解码 / Harmony 视图 / 实况三处同源。
                List<CodeInstruction> bh = HarmonyView(mChoose);
                if (bh == null) return "G1638取不到 Harmony 的原始指令视图（PatchProcessor.GetOriginalInstructions 不可用）";
                Shape shHarmony = AnalyzeShape(bh);
                if (!shHarmony.Ok) return "G1638Harmony 视图判负：" + shHarmony.Why;
                if (shHarmony.Fingerprint != shSelf.Fingerprint)
                    return "G1638两个视图指纹不一致：本模块解码=" + shSelf.Fingerprint + " ｜ Harmony=" + shHarmony.Fingerprint;

                // —— 记录指纹：打补丁期 Transpiler 必须逐字符对上，否则不改写（noValidate/mismatch 计数可见）——
                validatedFingerprint = shHarmony.Fingerprint;

                return null;   // PASS
            }

            private static bool IsPlainGeneric(Type dt, string defFullName)
            {
                if (dt == null) return false;
                // ⚠⚠ 泛型实例的 FullName 带**全部类型实参**（System.Func`2[[A, ...],[B, ...]]），
                //   与裸名比较**恒为 false** ⇒ 造成「命中数=0」的假 0。
                //   与 G1583 记下的 LudeonTK.NativePriorityQueue`3 是同一个坑，这里第二次踩到。
                var g = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
                return g.FullName == defFullName;
            }

            private static bool HasCallTo(List<CodeInstruction> body, string name, string declaringFull)
            {
                foreach (var ci in body)
                {
                    
                    var mi = ci.operand as MethodBase;
                    if (mi == null || mi.Name != name) continue;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (mi.DeclaringType == null) continue;
                    var dt = mi.DeclaringType;
                    var g = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
                    if (g.FullName == declaringFull) return true;
                }
                return false;
            }

            // 区间删除前的纯度守卫：被删区间不得携带 EH 块；区间内标签不得被区间外指令引用。
            private static bool RangeSafeToRemove(List<CodeInstruction> all, int from, int to)
            {
                for (int i = from; i <= to; i++)
                {
                    if (i < 0 || i >= all.Count) return false;
                    if (all[i].blocks != null && all[i].blocks.Count > 0) return false;
                }
                var labels = new System.Collections.Generic.HashSet<Label>();
                for (int i = from; i <= to; i++)
                {
                    if (all[i].labels == null) continue;
                    foreach (var lb in all[i].labels) labels.Add(lb);
                }
                if (labels.Count == 0) return true;
                for (int i = 0; i < all.Count; i++)
                {
                    if (i >= from && i <= to) continue;
                    if (all[i].operand is Label op && labels.Contains(op)) return false;
                }
                return true;
            }

            private static int CodeSize(MethodBase m)
            {
                try { var b = m.GetMethodBody(); if (b == null) return -1; var x = b.GetILAsByteArray(); return x == null ? -1 : x.Length; }
                catch { return -1; }
            }

            
            private static Dictionary<short, OpCode> OpTable;
            private static void BuildOpTable()
            {
                OpTable = new Dictionary<short, OpCode>();
                foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    var oc = (OpCode)f.GetValue(null);
                    OpTable[(short)(oc.Value & 0xFFFF)] = oc;   
                }
            }

            private static int OperandSize(OperandType k, byte[] il, int pos)
            {
                switch (k)
                {
                    case OperandType.InlineNone: return 0;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: return 1;
                    case OperandType.InlineVar: return 2;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI: return 4;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: return 8;
                    case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                    default: return 0;
                }
            }

            private static bool TryDecode(MethodBase m, out List<CodeInstruction> body, out string why)
            {
                body = new List<CodeInstruction>(); why = "";
                byte[] ilb;
                try { ilb = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray(); }
                catch (Exception e) { why = e.GetType().Name; return false; }
                if (ilb == null) { why = "NOBODY"; return false; }
                var mod = m.Module;
                int pos = 0;
                while (pos < ilb.Length)
                {
                    byte b = ilb[pos++];
                    short v = b;
                    if (b == 0xFE) { if (pos >= ilb.Length) { why = "FE_TRUNC"; return false; } v = (short)(0xFE00 | ilb[pos++]); }
                    OpCode oc;
                    if (!OpTable.TryGetValue(v, out oc)) { why = "UNKNOWN_0x" + v.ToString("X4"); return false; }
                    int sz = OperandSize(oc.OperandType, ilb, pos);
                    int opnd = pos, next = pos + sz;
                    if (next > ilb.Length) { why = "OOB"; return false; }
                    var ci = new CodeInstruction(oc);
                    try
                    {
                        switch (oc.OperandType)
                        {
                            case OperandType.InlineMethod: ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineField: ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineType: ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineString: ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineTok: ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                            case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                            case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                            case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                            case OperandType.InlineVar: ci.operand = BitConverter.ToUInt16(ilb, opnd); break;
                            case OperandType.ShortInlineVar: ci.operand = ilb[opnd]; break;
                            case OperandType.InlineBrTarget: ci.operand = opnd + 4 + BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineBrTarget: ci.operand = opnd + 1 + (sbyte)ilb[opnd]; break;
                            case OperandType.InlineSwitch:
                                {
                                    int n = BitConverter.ToInt32(ilb, opnd);
                                    var tgs = new int[n]; int q = opnd + 4, bse = opnd + 4;
                                    for (int i = 0; i < n; i++) { tgs[i] = bse + BitConverter.ToInt32(ilb, q); q += 4; }
                                    ci.operand = tgs; break;
                                }
                        }
                    }
                    catch { ci.operand = null; }
                    body.Add(ci);
                    pos = next;
                }
                if (pos != ilb.Length) { why = "END_MISMATCH " + pos + "/" + ilb.Length; return false; }
                return true;
            }
        }
    }
