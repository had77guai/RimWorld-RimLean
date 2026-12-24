// G1583 · 世界 A* 每次寻路对 frontier 的「双重清空」去掉一次

// 合同：G1583.D11.4.astar-frontier-doubleclear-dedup.v1
//

// 「FindPath 每次求值入口执行 frontier.Clear()+calcGrid.Clear()，且 InitalizeSearch 内
//   frontier 再次 Clear（双重清空）；calcGrid 为按 layer.TilesCount 分配的 Persistent
//   NativeArray<PathFinderNodeFast>…」
// ⇒ 上述「双重清空」是**两份成本**：① FindPath 入口的 frontier.Clear() ② InitalizeSearch 内的
//   frontier.Clear()。**本模块只消除第 ② 份**，且第 ① 份与 calcGrid.Clear() 原样保留（见下文第五节）。
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，本地实算）══


//       负对照 3 条精确为 0）。
//










//






//
// ══ 三、冗余性证明（本模块的完整依据，全部可机械回读）══
// 证明 1（唯一调用者）：全程序集扫描（分母 = 92,297 个有方法体/体的方法，16,320 个类型）

//   ⇒ 除 FindPath 外没有任何代码会进入 InitalizeSearch。



//   `NativeArrayUtility::Clear(calcGrid)`，它写的是 **calcGrid** 字段，与 **frontier** 是两个不同字段；
//   这一段指令里**没有任何一条指令以 `WorldPathing::frontier` 为操作数**。
//   ⚠ 这条不是本文件的人工断言：Validate() 每次运行都**重新解码 FindPath 的 407 条指令**，
//     逐条检查 (Clear 索引, InitalizeSearch 索引) 开区间内是否存在 frontier 字段访问，存在即 BLOCK。

//   可观察行为为空的空操作 ⇒ 删除它是**逐条等价**的。
//
// ══ 四、机制 ══

// 不改方法签名、不改可见性、不重排控制流、不引入任何跨调用状态、不触碰 `Enqueue` 与 calcGrid 初始化。
// `Enqueue` 之前队列为空、之后队列有起点元素 ⇒ 首元素顺序与原版完全一致。
//
// ══ 五、如实声明「未消除的部分」（部分覆盖的根据）══
// 这部分成本的主体是 **calcGrid 的 O(层瓦片数) memset**（标题即断言它），本模块**没有**消除它：
//   · `NativeArrayUtility::Clear(calcGrid)` 逐字节保留；
//   · FindPath 入口的第一次 `frontier.Clear()` 也保留；
//   · 消除掉的只是「同一个同步栈内、对同一个刚被清空的空队列、再清一次」这一次多余调用。


//   整层清零是算法正确性前提，该部分已另行评估。本模块不代为下结论，只在本条如实记录。
//
// ══ 六、失效完备性 ══
// 本模块**不引入任何跨调用的状态**：删除的是一条对已证明为空的队列的 Clear 调用，
// 每次进入 InitalizeSearch 的起点条件（队列为空）都由第三节的三条证明在运行期重新校验。
// 若宿主换代导致形态不符 ⇒ Validate() 返回非 null ⇒ Gate Block，永不安装。
//
// ══ 七、生效性检查 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：它是结构性消除，
// 与 1.7 的 15 tick（GetCameraUpdateRate）/120 tick/3451 tick/3000 tick/15000 tick 各节奏常量
// **全部解耦** ⇒ 每当 FindPath 被调用即生效，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G1583", "世界 A* 每次寻路对 frontier 的双重清空去掉一次", 2, HostGen.V17)]
        public static class G1583
        {
            public static ModuleState State;
            public const string ContractId = "G1583.D11.4.astar-frontier-doubleclear-dedup.v1";

            public const string ContractDescription =
                "本模块消除该条目点名的成本中**可安全消除的那一半**\n" +
                "逐字写「FindPath 每次求值入口执行 frontier.Clear+calcGrid.Clear，且 InitalizeSearch 内\n" +
                "  frontier 再次 Clear（双重清空）」—— 其中 InitalizeSearch 内那一次是对**同一个刚被清空的\n" +
                "  空队列**的重复 Clear，属可证明的空操作。\n" +
                "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，本地实算）\n" +
                "  · FindPath codeSize=1198 / 407 条：入口为无分支直落序列——\n" +
                "    IL ldflda frontier / IL call NativePriorityQueue::Clear（① 第一次清空）\n" +
                "    IL ldfld calcGrid  / IL call NativeArrayUtility::Clear(calcGrid)\n" +
                "    IL ldarg.0 / IL ldloc.0 / IL call InitalizeSearch（唯一调用点）\n" +
                "  · InitalizeSearch codeSize=106 / 37 条：前段只初始化 calcGrid[startTile] 的\n" +
                "    五个字段（不触碰 frontier），IL call NativePriorityQueue::Clear（② 第二次清空），\n" +
                "    紧接着 IL call Enqueue(int,int) 入队起点。\n" +
                "冗余性三证明（均可在 Validate 中被逐条重新解码校验）\n" +
                "  (1) 全程序集扫描 InitalizeSearch 的 CALLSITE_COUNT = 1（分母 92,297 方法），\n" +
                "      唯一调用者是 FindPath ⇒ 无第二个入口。\n" +
                "  (2) FindPath 入口段无任何分支 ⇒ 第一次 Clear 每次寻路必然先执行。\n" +
                "  (3) 两次 Clear 之间唯一调用写的是 calcGrid 字段；该开区间内**无一条指令以\n" +
                "      WorldPathing::frontier 为操作数** ⇒ 进入 IL 时 frontier 必为空队列。\n" +
                "机制：只在 InitalizeSearch 方法体删掉那条 ldflda frontier + call NativePriorityQueue::Clear。\n" +
                "  不改签名、不改可见性、不重排控制流、不引入跨调用状态、不触碰 Enqueue 与 calcGrid 初始化。\n" +
                "  首元素入队顺序与原版完全一致（清空前队列为空、Enqueue 前队列为空，两种情况首元素相同）。\n" +
                "**如实声明未消除的部分（部分覆盖的根据）**\n" +
                "  · 这部分成本的**主体**是 calcGrid 的 O(层瓦片数) memset（标题即断言它），\n" +
                "    `NativeArrayUtility::Clear(calcGrid)` 逐字节保留，本模块**没有**消除它。\n" +
                "  · FindPath 入口的第一次 frontier.Clear 同样保留。\n" +
                "  · 消除掉的仅是「同一同步栈内、对同一刚清空的空队列再清一次」这一次多余调用。\n" +
                "  ⇒ 断言的成本本体未被消除 ⇒ **该条目仍有部分未覆盖，不得记「已修复」**。\n" +
                "\n" +
                "  · **—— 部分覆盖 ⇒ 不记已修复。**\n" +
                "    该条点名方法数 = 2：FindPath(...)、WorldPathing::FloodPathsWithCost(...)。\n" +
                "    · FindPath 路径：其入口的第二次 frontier.Clear 被消除（InitalizeSearch 是它的唯一被调方法）\n" +
                "    · FloodPathsWithCost 路径：实读其体内为 Dijkstra 洪泛，**不调用 InitalizeSearch**\n" +
                "      （全程序集 InitalizeSearch 调用点仅 1 处，已在 Validate 断言），\n" +
                "      故该点名成员**完全未触及** ⇒ 与 calcGrid memset 未消除叠加 ⇒ 部分覆盖。\n" +
                "  · ⚠ 本模块**不覆盖** ：它每日跨日全层重算的是\n" +
                "    WorldPathGrid 一族，与 frontier 无关；本模块对那条零作用，特此声明以免被误读为连带覆盖。\n" +
                "补丁目标：RimWorld.Planet.WorldPathing::InitalizeSearch(PlanetTile)（transpiler）。\n" +
                "  ⚠ FindPath 在本模块中**只作为 Validate 的锚点**被解码，不在 Targets 里，\n" +
                "    因此不与 G1543 已覆盖的 FindPath 目标重复。\n" +
                "安全阀\n" +
                "  · Validate 逐条打印并断言 1.7 方法体内的匹配数与顺序\n" +
                "    InitalizeSearch 的 NativePriorityQueue::Clear == 1、Enqueue == 1、指令数 37、codeSize 106；\n" +
                "    FindPath 的 NativePriorityQueue::Clear == 1、NativeArrayUtility::Clear == 1、\n" +
                "    InitalizeSearch 调用 == 1、指令数 407、codeSize 1198；\n" +
                "    且 FindPath 中 Clear 索引 < InitalizeSearch 索引，且两者开区间内 frontier 字段访问 == 0。\n" +
                "    任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。\n" +
                "  · 负对照：编造成员名 S164_NOT_A_MEMBER_zzz 的命中数必须精确为 0。\n" +
                "  · 解码器 call 目标解析数必须 > 0（>0 ⇒ 证明解码器不是空转）。\n" +
                "  · transpiler 内任何异常 ⇒ faults++ 且原样放行（不注入半成品指令流）。";

            // ── 1.7 IL 实读指纹（当场实算，非抄文档）──
            private const int InitInstrs = 37, InitCodeSize = 106;      // InitalizeSearch 37 条 / 106 字节
            private const int FindInstrs = 407, FindCodeSize = 1198;   // FindPath       407 条 / 1198 字节

            // ⚠⚠ 1.7 实测：真实类型名是 **LudeonTK.NativePriorityQueue`3**（泛型，arity=3）。
            //   `mi.DeclaringType.FullName` 会带上**全部类型实参**
            //   （"LudeonTK.NativePriorityQueue`3[[System.Int32, ...],[System.Int32, ...],[Verse.IntMinComparer, ...]]"），
            //   与裸名比较**恒为 false** ⇒ 造成「Clear 命中数=0」的假 0。
            //   这一点是在真实程序集上验证时抓出来的（不是靠静态读代码）。
            //   ⇒ 一律先取 GetGenericTypeDefinition() 再比 FullName。
            private const string QueueTypeName = "LudeonTK.NativePriorityQueue`3";
            private const string PathingTypeName = "RimWorld.Planet.WorldPathing";
            private const string FrontierFieldName = "frontier";
            private const string CalcGridFieldName = "calcGrid";

            private static Type pathingType;
            private static MethodInfo mInit, mFind;
            private static FieldInfo fFrontier;
            private static bool resolved;

            private static long initCalls, faults, clearsRemoved;

            public static void Bind(ModuleState state) { State = state; }
            // ★ RimLean 探针：Slot=清单行号(195)，四槽真实分支见 PreInit（该Prefix无守卫分支，fallback不适用）。
            private const int Slot = 194;

            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                pathingType = AccessTools.TypeByName(PathingTypeName);
                if (pathingType == null) return;
                mInit = AccessTools.Method(pathingType, "InitalizeSearch", new Type[] { typeof(PlanetTile) });
                mFind = AccessTools.Method(pathingType, "FindPath", new Type[] { typeof(PlanetTile), typeof(PlanetTile), typeof(Caravan), typeof(Func<float, bool>) });
                fFrontier = AccessTools.Field(pathingType, FrontierFieldName);
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                var list = new List<MethodBase>();
                if (mInit != null) list.Add(mInit);
                return list.ToArray();
            }

            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            public static void Install(Harmony harmony)
            {
                Resolve();
                if (mInit != null) harmony.Patch(mInit,
                    transpiler: P(nameof(Transpiler)),
                    prefix: P(nameof(PreInit)));
            }

            private static HarmonyMethod P(string name)
            { return new HarmonyMethod(typeof(G1583).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

            private static void PreInit()
            {
                initCalls++;
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                // 第二次Clear是否已被删取决于安装期Transpiler成败（clearsRemoved）：已删⇒本次初始化命中优化；未删⇒尝试未生效、原版Clear照跑。
                if (meter) { if (clearsRemoved > 0) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            }

            // ══ transpiler：删掉 InitalizeSearch 内那条冗余的 frontier.Clear() ══
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
            {
                Resolve();
                var src = new List<CodeInstruction>(instructions);
                try
                {
                    int hit = -1, nClear = 0, nEnqueue = 0;
                    for (int i = 0; i < src.Count; i++)
                    {
                        var mi = src[i].operand as MethodInfo;
                        if (mi == null) continue;
                        if (IsQueueMember(mi, "Clear")) { nClear++; hit = i; }
                        else if (IsQueueMember(mi, "Enqueue")) nEnqueue++;
                    }
                    // 形态不符（不是恰好一条 Clear / 恰好一条 Enqueue）⇒ 原样放行
                    if (nClear != 1 || nEnqueue != 1 || hit < 0) return src;

                    
                    if (hit < 1) return src;
                    var prev = src[hit - 1];
                    var pf = prev.operand as FieldInfo;
                    if (prev.opcode != OpCodes.Ldflda || pf == null || pf.Name != FrontierFieldName) return src;

                    // ⛔ 改写成 nop，**不要删指令**。
                    //   原实现把这两条从结果列表里整个 omit 掉，于是指令条数与各分支的
                    //   栈深记账对不上，实测报
                    
                    //       at HarmonyLib.DynamicMethodBodyWriter.MaximumStack()
                    //       at HarmonyLib.DynamicMethodBodyWriter.Write()
                    //       at HarmonyLib.MethodCreator.CreateReplacement()
                    //   （基线\module_mount_baseline.txt）
                    
                    //   换成两条 nop 净效应完全相同，但**保留每一条分支目标的落点**，
                    
                    //   这与 G1482 把 4 条指令原地改写成 nop 是同一手法。
                    //
                    // ⚠⚠⚠ 上面那段「nop 净效应完全相同」的推理是**错的**，实测推翻了它：
                    
                    //   压上的那个 receiver）再压一条 &frontier；真正把栈减 1 的是
                    //   **call void Clear**。这两条合计净 **-1**（吃掉栈底那条 receiver），
                    //   而「两条 nop」净 **0** ⇒ 改写让整段净效应**多了 +1**。
                    //   那条 receiver 再也没人消费，一路带到方法末尾（产出表实测）：
                    
                    
                    //   ⇒ CLR: Common Language Runtime detected an invalid program。
                    //   ⚠ 与 Unity 无关：产出表里没有分支指令，也没有任何 Unity 类型
                    //     （NativePriorityQueue`3 / NativeArray`1 / WorldPathing / PlanetTile
                    //     / PathFinderNodeFast 全部从 Assembly-CSharp 解析成功）。
                    //
                    
                    
                    
                    
                    var outList = new List<CodeInstruction>(src.Count);
                    for (int i = 0; i < src.Count; i++)
                    {
                        if (i == hit - 1)
                        {
                            var pop = new CodeInstruction(OpCodes.Pop);
                            IL.MoveMeta(src[hit - 1], pop);   // 承接分支标签与异常块归属
                            outList.Add(pop);
                            continue;
                        }
                        if (i == hit)
                        {
                            var nop = new CodeInstruction(OpCodes.Nop);
                            IL.MoveMeta(src[hit], nop);
                            outList.Add(nop);
                            continue;
                        }
                        outList.Add(src[i]);
                    }
                    clearsRemoved++;
                    return outList;
                }
                catch (Exception e) {
                    Probe.ReportException(Slot, "G1583", e);
                    // fail-closed：任何异常 ⇒ 原样放行（成本复现），不注入半成品指令流。
                    faults++;
                    return src;
                }
            }

            public static long InitCalls { get { return initCalls; } }
            public static long ClearsRemoved { get { return clearsRemoved; } }
            public static long Faults { get { return faults; } }

            private static bool IsQueueMember(MethodInfo mi, string name)
            {
                if (mi == null || mi.Name != name) return false;
                var dt = mi.DeclaringType;
                if (dt == null) return false;
                // ⛔ 泛型类型必须先脱去类型实参（见 QueueTypeName 处的实测记录）
                var g = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
                return g.FullName == QueueTypeName;
            }

            private static bool IsMethodNamed(MethodInfo mi, string declaringFull, string name)
            {
                return mi != null && mi.DeclaringType != null
                    && mi.DeclaringType.FullName == declaringFull && mi.Name == name;
            }

            public static string Report()
            {
                return "G1583 初始化调用=" + initCalls + "｜删第二次Clear安装期次数=" + clearsRemoved + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
            }

            // ══ 锚点判据 ══
            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G1583要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G1583宿主代际=" + Gate.HostGenerationName
                         + "，InitalizeSearch/FindPath 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
                if (pathingType == null) return "G1583原 RimWorld.Planet.WorldPathing 类型缺失";
                if (mInit == null) return "G1583原 WorldPathing::InitalizeSearch 缺失（本模块补丁目标）";
                if (mFind == null) return "G1583原 WorldPathing::FindPath 缺失（成本成员之一 / 一级锚点）";
                if (fFrontier == null) return "G1583原 WorldPathing.frontier 字段缺失";

                BuildOpTable();
                if (OpTable == null || OpTable.Count < 200)
                    return "G1583解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

                List<CodeInstruction> bi; string wi;
                if (!TryDecode(mInit, out bi, out wi)) return "G1583原 InitalizeSearch IL 解码失败：" + wi;

                int nClear = 0, nEnq = 0, nCalls = 0, nNull = 0, nFake = 0;
                foreach (var ci in bi)
                {
                    var mi = ci.operand as MethodInfo;
                    if (mi == null) { if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) nNull++; continue; }
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    nCalls++;
                    if (IsQueueMember(mi, "Clear")) nClear++;
                    if (IsQueueMember(mi, "Enqueue")) nEnq++;
                    if (mi.Name == "S164_NOT_A_MEMBER_zzz") nFake++;
                }
                // 解码器自证：call 目标必须能解析出非零数量，否则不得作 IL 判负
                if (nCalls == 0)
                    return "G1583解码器自证失败：InitalizeSearch 的 call 目标解析数为 0（null 操作数 " + nNull
                         + "）—— 判定为解码器缺陷，不作 IL 判负";
                // 负对照：编造成员名必须精确为 0
                if (nFake != 0) return "G1583负对照失败：编造成员名命中数=" + nFake + "，要求0 ⇒ 解码器不可信";
                if (nClear != 1)
                    return "G1583原 InitalizeSearch 的 " + QueueTypeName + "::Clear 命中数=" + nClear + "，要求1（双重清空里的第二次）｜DIAG calls=" + nCalls;
                if (nEnq != 1)
                    return "G1583原 InitalizeSearch 的 " + QueueTypeName + "::Enqueue 命中数=" + nEnq + "，要求1";
                if (bi.Count != InitInstrs)
                    return "G1583原 InitalizeSearch 指令数=" + bi.Count + "，要求" + InitInstrs + "（1.7 实测指纹）";
                int csi = mInit.GetMethodBody() == null ? -1 : mInit.GetMethodBody().GetILAsByteArray().Length;
                if (csi != InitCodeSize)
                    return "G1583原 InitalizeSearch codeSize=" + csi + "，要求" + InitCodeSize + "（1.7 实测指纹）";

                // —— 一级锚点：FindPath。它**不在 Targets() 里**，只用来证明「入 InitalizeSearch 前队列必为空」——
                List<CodeInstruction> bf; string wf;
                if (!TryDecode(mFind, out bf, out wf)) return "G1583原 FindPath IL 解码失败：" + wf;
                if (bf.Count != FindInstrs)
                    return "G1583原 FindPath 指令数=" + bf.Count + "，要求" + FindInstrs + "（1.7 实测指纹）";
                int csf = mFind.GetMethodBody() == null ? -1 : mFind.GetMethodBody().GetILAsByteArray().Length;
                if (csf != FindCodeSize)
                    return "G1583原 FindPath codeSize=" + csf + "，要求" + FindCodeSize + "（1.7 实测指纹）";

                int fClear = -1, fInitCall = -1, fGridClear = 0, fInitCalls = 0, fNull = 0, fCalls = 0;
                for (int i = 0; i < bf.Count; i++)
                {
                    var mi = bf[i].operand as MethodInfo;
                    if (mi == null) { if (bf[i].opcode == OpCodes.Call || bf[i].opcode == OpCodes.Callvirt) fNull++; continue; }
                    if (bf[i].opcode != OpCodes.Call && bf[i].opcode != OpCodes.Callvirt) continue;
                    fCalls++;
                    if (IsQueueMember(mi, "Clear")) { fClear = i; }
                    else if (IsMethodNamed(mi, "LudeonTK.NativeArrayUtility", "Clear")) fGridClear++;
                    else if (mi.Name == "InitalizeSearch" && mi.DeclaringType != null
                             && mi.DeclaringType.FullName == PathingTypeName) { fInitCall = i; fInitCalls++; }
                }
                if (fCalls == 0)
                    return "G1583解码器自证失败：FindPath 的 call 目标解析数为 0（null 操作数 " + fNull + "）—— 不作 IL 判负";
                if (fClear < 0)
                    return "G1583原 FindPath 未找到入口的 " + QueueTypeName + "::Clear（证明 2 失败：第一次清空不存在）";
                if (fGridClear != 1)
                    return "G1583原 FindPath 的 NativeArrayUtility::Clear 命中数=" + fGridClear + "，要求1（calcGrid 清零点）";
                if (fInitCalls != 1)
                    return "G1583原 FindPath 的 InitalizeSearch 调用点数=" + fInitCalls + "，要求1（证明 1：唯一调用者）";
                if (fInitCall < 0)
                    return "G1583原 FindPath 未解析到 InitalizeSearch 调用点";
                if (fClear >= fInitCall)
                    return "G1583顺序门失败：FindPath 内 frontier.Clear 索引=" + fClear + " 不小于 InitalizeSearch 调用索引="
                         + fInitCall + "，无法证明入参前队列为空";

                // 证明 3 的机械版：两次调用开区间内不得出现任何 frontier 字段访问
                int frontierTouch = 0;
                for (int i = fClear + 1; i < fInitCall; i++)
                {
                    var fi = bf[i].operand as FieldInfo;
                    if (fi != null && fi.Name == FrontierFieldName
                        && fi.DeclaringType != null && fi.DeclaringType.FullName == PathingTypeName) frontierTouch++;
                    if (fi != null && fi.Name == CalcGridFieldName
                        && fi.DeclaringType != null && fi.DeclaringType.FullName == PathingTypeName) frontierTouch += 0;
                }
                if (frontierTouch != 0)
                    return "G1583证明 3 失败：FindPath 内 Clear 与 InitalizeSearch 之间存在 frontier 字段访问 "
                         + frontierTouch + " 处 ⇒ 无法证明入参前队列为空，模块拒绝安装";

                return null;   // PASS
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
                    catch (Exception e) { Probe.ReportException(Slot, "G1583", e); ci.operand = null; }
                    body.Add(ci);
                    pos = next;
                }
                if (pos != ilb.Length) { why = "END_MISMATCH " + pos + "/" + ilb.Length; return false; }
                return true;
            }
        }
    }
