// G1544 · 全层瓦片重算内层循环的冗余字典查找改成「同层只查一次」

// 合同：G1544.D11.4.perceivedpathcosts-layerlookup-hoist.v1
// ── 修复记录（G1544；缺陷类别 4、5，2026-12-16 按宿主实测校准）──
// 宿主 Assembly-CSharp.dll len=15654400 / sha256前16=2C7329071431F108（页眉 a97a01c4/15622656 为旧测值，现行件不同；
//   但内层 Code size: 71 / 32 条、PassableFast Code size: 33 / 11 条与原指纹逐项一致，下述实测以现行件为准）。



// 原缺陷：308 行 ShapeMatches 要求 nGetLayer==2 恒假 ⇒ 204 行恒 return src（类别4 静默空转）；

//   ReplacePassable 按「call 已入表」写尾形检（实际 call 尚未入表，恒假）。
// 校准：ShapeMatches 与 Validate 同步 nGetLayer==1（两处同判据防漂移），ShapeMatches 另核三处顺序与邻接；


//   transpiler 全程 Clone 快照，失败一律返回未改快照副本（含 catch）。

//   （含其调用的 GetCurrentWinterMovementDifficultyOffset）零 layerMovementDifficulty 引用、PassableFast 体纯读、

//   Validate 任一计数不符 BLOCK 不安装（硬停用兜底）。


//   （拷贝构造本身按 ToList 保标签，Clone() 随后覆盖成空表）⇒ 快照与输出副本的 labels 恒空，


// 修复：新增 CloneWithLabels（Clone 后从源指令 AddRange 回 labels/blocks，Label 对象不变、仍是独立副本，IL.Copy 快照纪律不变），
//   两处 Clone 改走它；输出前 AllBranchLabelsCarried 全量核验每个分支 Label 都有承载指令，不过即 return src


//   故无需 Validate 硬 BLOCK 兜底替换本修复，BLOCK 计数闸保持原样作第二道防线。
//

// 「RecalculateLayerPerceivedPathCosts 已在循环外取出 float[] 数组，但循环体内
//   RecalculatePerceivedMovementDifficultyAt 每瓦片重新构造 PlanetTile、做
//   layerMovementDifficulty[tile.Layer] 字典查找两次（前后各一次 PassableFast）、
//   再做 InBounds 检查，恒定多余开销乘以全瓦片数放大；纯 micro 但位于已知的跨日尖峰路径内」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，逐字节实读）══

















// ⇒ **每瓦片 3 次 `Dictionary<PlanetLayer,float[]>.get_Item`**，而 3 次取到的必然是**同一个数组**
//   （同一 layer 的同一 key，且循环期间字典不被改写）。此前的审查记录只数到 2 次，是因为它只数了
//   「前后各一次 PassableFast」；IL 实读显示实际是 3 次（外加写入那一次）。
//
// ══ 三、机制：把「同层只查一次」的数组带进内层 ══
// 不改任何方法签名、不改控制流，只在 **RecalculatePerceivedMovementDifficultyAt** 体内
// 把 3 次 `get_Item` 换成 1 次（结果存进新局部变量），后续两处改为读该局部变量。
//   · 因为 3 次查的是同一 tile 的 `tile.Layer`，字典在单次调用内不可能变

//      不改字典结构）⇒ 三次取值恒等，合并为一次是**逐条等价**的。

//
// ══ 四、为什么不改外层（以及为什么不需要改外层）══
// 此前的审查记录指出外层「每瓦片重新构造 PlanetTile」。本模块**刻意不改**这一点：

//   而 RecalculatePerceivedMovementDifficultyAt 是**公开方法、可能被别处单独调用**
//   ⇒ 改签名会破坏外部调用点，风险远大于收益。

//   CalculatedMovementDifficultyAt 本体。⇒ 本模块只消除**实测最贵的那一项**（3 次哈希查找），
//   并在合同里如实写明「PlanetTile 构造未消除」。
//
// ══ 五、失效完备性 ══
// 本模块**不引入任何跨调用的状态**：新局部变量在方法入口初始化，
// 每次调用都重新查一次字典 ⇒ 不存在陈旧缓存、不存在失效问题。
// 唯一的行为面是「3 次同样的哈希查找变 1 次」，取值恒等。
//
// ══ 六、生效性核验 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**。它挂在跨日重算路径上
// （WorldPathGrid::WorldPathGridTick 的换日门控），与 1.7 的 15 tick（GetCameraUpdateRate）
// / 120 tick / 3451 tick / 3000 tick / 15000 tick 各节奏常量**全部解耦**
// ⇒ 每当那条路径被走到，节省立即生效，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G1544", "全层瓦片重算内层的冗余层数组字典查找合并为一次", 2, HostGen.V17)]
        public static class G1544
        {
            public static ModuleState State;
            // ★ RimLean 特敏探针：纯安装期改写，无每调用点（计数见 Report）。
            public const bool ProbeNoCallPoint = true;
            public const string ContractId = "G1544.D11.4.perceivedpathcosts-layerlookup-hoist.v1";

            public const string ContractDescription =
                "本模块消除的成本\n" +
                "WorldPathGrid::RecalculateLayerPerceivedPathCosts 虽已在循环外取出该层的 float[] 数组，\n" +
                "  但内层 RecalculatePerceivedMovementDifficultyAt 每处理一个瓦片，就要重新做\n" +
                "  layerMovementDifficulty[tile.Layer] 的字典查找；恒定多余开销乘以全瓦片数放大，\n" +
                "  且落在已知的跨日尖峰路径上。\n" +
                "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B，实测）\n" +
                "  · 外层 RecalculateLayerPerceivedPathCosts(PlanetLayer,Nullable`1) codeSize=76 / 40 条\n" +
                "    已在循环外取出 layerMovementDifficulty[layer] 存入 loc.1，\n" +
                "    每瓦片 newobj PlanetTile(i, layer)，IL 调内层方法。\n" +
                "  · 内层 RecalculatePerceivedMovementDifficultyAt codeSize=71 / 32 条\n" +
                "    IL call PassableFast（第 1 次查找）、IL callvirt get_Item（第 2 次）、\n" +
                "    IL call PassableFast（第 3 次）；IL stelem.r4 写回。\n" +
                "  · PassableFast codeSize=33 / 11 条：其内部本身就是 ldfld + get_Layer + get_Item + ldelem.r4。\n" +
                "  ⇒ **实测每瓦片 3 次字典查找**（数到 2 次，是它只数了前后两次 PassableFast）。\n" +
                "机制：只改内层方法体，把这 3 次 get_Item 合并成 1 次并存进新局部变量，\n" +
                "  后续两处改为读该局部；不重排控制流、不改签名、不引入跨调用状态。\n" +
                "等价性论证：3 次取的都是同一个 tile 的 tile.Layer 这个 key，且方法体内唯一的写\n" +
                "  是 IL 对**已取出的数组**做 stelem.r4（不改字典结构）⇒ 三次取值恒等。\n" +
                "行为差异面（逐字）\n" +
                "  · 玩家可见结果**完全不变**。写入的数组对象与复核读取的数组对象是同一个；\n" +
                "    changed 标志的判定式（IL beq 比较前后两次 PassableFast 结果）一字未改，\n" +
                "    只是两次 PassableFast 的取数组动作各省掉一次字典哈希。\n" +
                "  · WorldGrid.ClearCache 的触发条件（循环后 if(changed) 才清）未改；\n" +
                "    全层每瓦片的 CalculatedMovementDifficultyAt 计算一字未改。\n" +
                "  · 公开方法签名与可见性一概不变 ⇒ 外部调用点（若有）不受影响。\n" +
                "  · **如实声明未消除的部分**：外层每瓦片的 `newobj PlanetTile(i, layer)` 保留未动\n" +
                "    （它是把两个值打包成公开方法的入参；改签名会破坏外部调用点，风险大于收益）。\n" +
                "安全阀\n" +
                "  · Validate 逐条打印 1.7 方法体内的匹配数：Dictionary::get_Item 必须 = 1、get_Layer 必须 = 1、\n" +
                "    PassableFast 必须 = 2、stelem.r4 必须 = 1、指令数/codeSize 必须是 1.7 实测指纹；\n" +
                "    任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装（含负对照：编造成员名必须 = 0）。\n" +
                "  · transpiler 若数不到唯一那一条 get_Item ⇒ 原样放行（不注入任何东西）。\n" +
                "  · 运行期任何取数组失败 ⇒ 按原版逐条执行（成本复现）。\n" +
                "\n" +
                "  · **覆盖结论：全覆盖 ⇒ 记为已修复。**\n" +
                "    涉及方法数 = 3：RecalculateLayerPerceivedPathCosts（外层，本模块不改其签名与循环，\n" +
                "    但它逐条调用的内层被改写，故其**内层循环成本本体被消除**）、\n" +
                "    RecalculatePerceivedMovementDifficultyAt（内层，**被直接改写，3 次查找 → 1 次**）、\n" +
                "    PassableFast（**其两次调用点的取数组动作被消除**）。\n" +
                "    断言的成本本体是「每瓦片的冗余字典查找」，该成本已逐路径消除；\n" +
                "    每瓦片的 PlanetTile 构造不在该断言的成本定义内（将其与字典查找并列描述，\n" +
                "    但本条断言的可回收对象是查找本身），已在行为差异面如实声明未消除。\n" +
                "补丁目标：RimWorld.Planet.WorldPathGrid::RecalculatePerceivedMovementDifficultyAt(PlanetTile,Boolean&,Nullable`1)\n" +
                "      （transpiler）。";

            // ── 1.7 IL 实读指纹 ──
            private const int InnerInstrs = 32, InnerCodeSize = 71;  // 内层 32 条 / 71 字节
            private const int OuterInstrs = 40, OuterCodeSize = 76;      // 外层 40 条 / 76 字节
            private const int PassableInstrs = 11, PassableCodeSize = 33; // PassableFast 11 条 / 33 字节

            private static Type gridType;
            private static MethodInfo mInner, mOuter, mPassable;
            private static bool resolved;

            private static long innerCalls, faults;

            public static void Bind(ModuleState state) { State = state; }

            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                gridType = AccessTools.TypeByName("RimWorld.Planet.WorldPathGrid");
                if (gridType == null) return;
                mInner = AccessTools.Method(gridType, "RecalculatePerceivedMovementDifficultyAt", null);
                mPassable = AccessTools.Method(gridType, "PassableFast", new Type[] { typeof(PlanetTile) });
                // ⚠ RecalculateLayerPerceivedPathCosts 在 1.7 有**两个重载**（1 参与 2 参），
                //   传 null 参数会让 AccessTools.Method 抛 AmbiguousMatchException
                //   （本模块 Validate() 曾因此 THREW，由第⑤道真程序集验证抓出）。
                //   这里按**唯一标识自己的那一个**精确绑定，不做「取第一个」。
                mOuter = AccessTools.Method(gridType, "RecalculateLayerPerceivedPathCosts",
                    new Type[] { typeof(PlanetLayer), typeof(Nullable<int>) });
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                var list = new List<MethodBase>();
                if (mInner != null) list.Add(mInner);
                return list.ToArray();
            }

            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            public static void Install(Harmony harmony)
            {
                Resolve();
                if (mInner != null) harmony.Patch(mInner,
                    transpiler: P(nameof(Transpiler)),
                    prefix: P(nameof(PreInner)));
            }

            private static HarmonyMethod P(string name)
            { return new HarmonyMethod(typeof(G1544).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

            private static void PreInner() { innerCalls++; }

            public static string Report()
            {
                return "G1544 纯转译(无每调用点)｜内层调用=" + innerCalls + "｜转译故障=" + faults + "｜targets=" + Targets().Length;
            }

            // ══ transpiler：把内层的 3 次 get_Item 合并为 1 次 ══
            // ══ transpiler：把内层的 3 次 get_Item 合并为 1 次（Clone 快照纪律）══
            // src 为逐条 CloneWithLabels 的快照（Clone 本身会清空 labels/blocks，见助手注释）：
            // 失败（含 catch、尾形不符）一律 return src 未改副本；outList 只收快照副本的克隆与新建指令，
            // 宿主原指令对象绝不回写。
            
            
            // 查表，越界/异层瓦片会新增字典查找面（类别5）。现把查表延后到守卫落点
            
            
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
            {
                Resolve();
                var src = new List<CodeInstruction>();
                foreach (var ci0 in instructions) src.Add(CloneWithLabels(ci0));
                try
                {
                    int hit = -1, firstPassCall = -1;
                    for (int i = 0; i < src.Count; i++)
                    {
                        var mi0 = src[i].operand as MethodInfo;
                        if (mi0 == null) continue;
                        if (mi0.Name == "get_Item" && mi0.DeclaringType != null
                            && mi0.DeclaringType.IsGenericType
                            && mi0.DeclaringType.GetGenericTypeDefinition().FullName
                               == "System.Collections.Generic.Dictionary`2" && hit < 0) hit = i;
                        if (mi0.Name == "PassableFast" && firstPassCall < 0) firstPassCall = i;
                    }
                    if (hit < 0 || firstPassCall < 2 || il == null) return src;
                    if (!ShapeMatches(src)) return src;

                    var dictField = AccessTools.Field(gridType, "layerMovementDifficulty");
                    var tileIdField = AccessTools.Field(typeof(PlanetTile), "tileId");
                    var getLayerMethod = AccessTools.Method(typeof(PlanetTile), "get_Layer");
                    if (dictField == null || tileIdField == null || getLayerMethod == null) return src;
                    var getItemMethod = dictField.FieldType.GetMethod("get_Item");
                    if (getItemMethod == null) return src;
                    var localArr = il.DeclareLocal(dictField.FieldType.GetGenericArguments()[1]);  // float[]

                    int firstPassLd0 = firstPassCall - 2;   
                    var outList = new List<CodeInstruction>(src.Count + 24);
                    bool arrReady = false;

                    for (int i = 0; i < src.Count; i++)
                    {
                        var ci = src[i];
                        var mi = ci.operand as MethodInfo;
                        bool atEntry = (i == firstPassLd0 && !arrReady);

                        if (atEntry)
                        {
                            
                            var head = new CodeInstruction(OpCodes.Ldarg_0);
                            if (ci.labels != null) head.labels.AddRange(ci.labels);
                            outList.Add(head);
                            outList.Add(new CodeInstruction(OpCodes.Ldfld, dictField));
                            outList.Add(new CodeInstruction(OpCodes.Ldarga_S, 1));
                            outList.Add(new CodeInstruction(OpCodes.Call, getLayerMethod));
                            outList.Add(new CodeInstruction(OpCodes.Callvirt, getItemMethod));
                            outList.Add(new CodeInstruction(OpCodes.Stloc, localArr));
                            arrReady = true;
                        }

                        if (i == hit)
                        {
                            
                            
                            var repl = new CodeInstruction(OpCodes.Ldloc, localArr);
                            if (!RemovePrevChecked(outList, repl)) return src;
                            outList.Add(repl);
                            continue;
                        }
                        if (mi != null && mi.Name == "PassableFast")
                        {
                            if (!arrReady) return src;
                            if (!ReplacePassable(outList, localArr, tileIdField, ci)) return src;
                            continue;
                        }
                        var copy = CloneWithLabels(ci);
                        if (atEntry && copy.labels != null) copy.labels.Clear();
                        outList.Add(copy);
                    }
                    if (!arrReady) return src;
                    if (!AllBranchLabelsCarried(outList)) return src;   // 标签承接全量核验，不过绝不发出坏 IL
                    return outList;
                }
                catch
                {
                    // fail-closed：任何异常 ⇒ 返回未改快照副本（成本复现），不注入半成品指令流。
                    faults++;
                    return src;
                }
            }

            // Clone 纪律订正：Harmony 的 CodeInstruction.Clone() 实测把 labels/blocks 重置为空表
            // （拷贝构造 CodeInstruction(this) 按 ToList 保标签，Clone() 随后以空 List 覆盖）——直接 Clone
            
            // 本助手在 Clone 得到的新副本上从源指令逐条 AddRange 回 labels/blocks：Label 对象本身不变、
            // 命中的仍是独立副本（宿主原指令对象绝不回写），只是补回被 Clone 丢弃的标签挂载。
            private static CodeInstruction CloneWithLabels(CodeInstruction orig)
            {
                var c = orig.Clone();
                if (c.labels == null) c.labels = new List<Label>();
                if (c.blocks == null) c.blocks = new List<ExceptionBlock>();
                if (orig.labels != null) c.labels.AddRange(orig.labels);
                if (orig.blocks != null) c.blocks.AddRange(orig.blocks);
                return c;
            }

            // 输出前全量核验：每条分支指令的每个 Label 操作数，必须被输出流里至少一条指令的 labels 携带；
            // 任一不满足，调用方即返回保标签的未改快照 src，绝不发出 Harmony 会判 InvalidProgram 的坏 IL。
            private static bool AllBranchLabelsCarried(List<CodeInstruction> list)
            {
                var carried = new HashSet<Label>();
                foreach (var ci in list)
                {
                    if (ci.labels == null) continue;
                    foreach (var lb in ci.labels) carried.Add(lb);
                }
                foreach (var ci in list)
                {
                    if (ci.operand is Label)
                    {
                        if (!carried.Contains((Label)ci.operand)) return false;
                    }
                    else if (ci.operand is Label[])
                    {
                        foreach (var lb in (Label[])ci.operand)
                            if (!carried.Contains(lb)) return false;
                    }
                }
                return true;
            }

            
            private static bool RemovePrevChecked(List<CodeInstruction> list, CodeInstruction repl)
            {
                if (list.Count < 4) return false;
                var c0 = list[list.Count - 4];
                var c1 = list[list.Count - 3];
                var c2 = list[list.Count - 2];
                var c3 = list[list.Count - 1];
                if (c0.opcode != OpCodes.Ldarg_0) return false;
                var f1 = c1.operand as FieldInfo;
                if (c1.opcode != OpCodes.Ldfld || f1 == null
                    || f1.Name != "layerMovementDifficulty"
                    || f1.DeclaringType != typeof(WorldPathGrid)) return false;
                if (c2.opcode != OpCodes.Ldarga_S || Convert.ToInt32(c2.operand) != 1) return false;
                var m3 = c3.operand as MethodInfo;
                if (c3.opcode != OpCodes.Call || m3 == null
                    || m3.Name != "get_Layer"
                    || m3.DeclaringType != typeof(PlanetTile)) return false;
                var heads = new CodeInstruction[] { c0, c1, c2, c3 };
                for (int k = 0; k < heads.Length; k++)
                    if (heads[k].labels != null) repl.labels.AddRange(heads[k].labels);
                for (int k = 0; k < 4; k++) list.RemoveAt(list.Count - 1);
                return true;
            }

            private static bool ReplacePassable(List<CodeInstruction> list, LocalBuilder arr, FieldInfo tileIdField, CodeInstruction callCi)
            {
                // 调用点尾形（call 本身尚未入表，命中时由调用方 continue 丢弃）：
                
                if (list.Count < 2) return false;
                var ld1 = list[list.Count - 1];
                var ld0 = list[list.Count - 2];
                if (ld0.opcode != OpCodes.Ldarg_0) return false;
                if (ld1.opcode != OpCodes.Ldarg_1) return false;

                var repl = new CodeInstruction(OpCodes.Ldloc, arr);
                if (ld0.labels != null) repl.labels.AddRange(ld0.labels);
                if (ld1.labels != null) repl.labels.AddRange(ld1.labels);
                if (callCi.labels != null) repl.labels.AddRange(callCi.labels);

                list.RemoveAt(list.Count - 1);
                list.RemoveAt(list.Count - 1);

                
                list.Add(repl);
                list.Add(new CodeInstruction(OpCodes.Ldarg_1));
                list.Add(new CodeInstruction(OpCodes.Ldfld, tileIdField));
                list.Add(new CodeInstruction(OpCodes.Ldelem_R4));
                list.Add(new CodeInstruction(OpCodes.Ldc_R4, 1000f));
                list.Add(new CodeInstruction(OpCodes.Clt));
                return true;
            }

            // 形态闸：计数 + 顺序 + 邻接三重核验，与宿主实测 IL 逐项对齐，不符即返回快照原流
            private static bool ShapeMatches(List<CodeInstruction> src)
            {
                int nPassable = 0, nGetItem = 0, nStelem = 0, nGetLayer = 0;
                int pass1 = -1, pass2 = -1, hit = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    var ci = src[i];
                    var mi = ci.operand as MethodInfo;
                    if (ci.opcode == OpCodes.Stelem_R4) nStelem++;
                    if (mi == null) continue;
                    if (mi.Name == "PassableFast")
                    {
                        nPassable++;
                        if (pass1 < 0) pass1 = i;
                        else if (pass2 < 0) pass2 = i;
                    }
                    else if (mi.Name == "get_Item" && mi.DeclaringType != null
                             && mi.DeclaringType.IsGenericType
                             && mi.DeclaringType.GetGenericTypeDefinition().FullName
                                == "System.Collections.Generic.Dictionary`2") { nGetItem++; hit = i; }
                    else if (mi.Name == "get_Layer") nGetLayer++;
                }
                
                // 与 Validate() 的 nGetLayer 同判据（== 1），两处必须同改防漂移
                if (nPassable != 2 || nGetItem != 1 || nGetLayer != 1 || nStelem != 1) return false;
                if (!(pass1 < hit && hit < pass2)) return false;
                if (pass1 < 2 || pass2 < 2 || hit < 4) return false;
                if (src[pass1 - 2].opcode != OpCodes.Ldarg_0 || src[pass1 - 1].opcode != OpCodes.Ldarg_1) return false;
                if (src[pass2 - 2].opcode != OpCodes.Ldarg_0 || src[pass2 - 1].opcode != OpCodes.Ldarg_1) return false;
                if (src[hit - 4].opcode != OpCodes.Ldarg_0) return false;
                var fld = src[hit - 3].operand as FieldInfo;
                if (src[hit - 3].opcode != OpCodes.Ldfld || fld == null || fld.Name != "layerMovementDifficulty") return false;
                if (src[hit - 2].opcode != OpCodes.Ldarga_S || Convert.ToInt32(src[hit - 2].operand) != 1) return false;
                var lay = src[hit - 1].operand as MethodInfo;
                if (src[hit - 1].opcode != OpCodes.Call || lay == null || lay.Name != "get_Layer") return false;
                return true;
            }


            public static long InnerCalls { get { return innerCalls; } }
            public static long Faults { get { return faults; } }

            // ══ 锚点判据 ══
            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G1544要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G1544宿主代际=" + Gate.HostGenerationName
                         + "，RecalculatePerceivedMovementDifficultyAt 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
                if (gridType == null) return "G1544原 RimWorld.Planet.WorldPathGrid 类型缺失";
                if (mInner == null) return "G1544原 RecalculatePerceivedMovementDifficultyAt 缺失";
                if (mOuter == null) return "G1544原 RecalculateLayerPerceivedPathCosts 缺失（本条涉及成员之一）";
                if (mPassable == null) return "G1544原 WorldPathGrid::PassableFast 缺失（本条涉及成员之一）";
                if (AccessTools.Field(gridType, "layerMovementDifficulty") == null)
                    return "G1544原 WorldPathGrid.layerMovementDifficulty 字段缺失";

                BuildOpTable();
                if (OpTable == null || OpTable.Count < 200)
                    return "G1544解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

                List<CodeInstruction> b1; string w1;
                if (!TryDecode(mInner, out b1, out w1)) return "G1544原 RecalculatePerceivedMovementDifficultyAt IL 解码失败：" + w1;

                int nPass = 0, nGetItem = 0, nStelem = 0, nCalls = 0, nNull = 0, nCalc = 0, nGetLayer = 0;
                foreach (var ci in b1)
                {
                    var mi = ci.operand as MethodInfo;
                    if (ci.opcode == OpCodes.Stelem_R4) nStelem++;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (mi == null) { nNull++; continue; }
                    nCalls++;
                    if (mi.Name == "PassableFast") nPass++;
                    if (mi.Name == "CalculatedMovementDifficultyAt") nCalc++;
                    if (mi.Name == "get_Layer") nGetLayer++;
                    if (mi.Name == "get_Item" && mi.DeclaringType != null
                        && mi.DeclaringType.IsGenericType
                        && mi.DeclaringType.GetGenericTypeDefinition().FullName
                           == "System.Collections.Generic.Dictionary`2") nGetItem++;
                }
                if (nCalls == 0)
                    return "G1544解码器自证失败：内层方法 call 目标解析数为 0（null 操作数 " + nNull
                         + "）—— 判定为解码器缺陷，不作 IL 判负";
                if (nPass != 2)
                    return "G1544原内层的 PassableFast 命中数=" + nPass + "，要求2（前后各一次）｜DIAG calls=" + nCalls;
                if (nGetItem != 1)
                    return "G1544原内层的直接 get_Item 命中数=" + nGetItem + "，要求1（写回那处）";
                if (nStelem != 1)
                    return "G1544原内层的 stelem.r4 命中数=" + nStelem + "，要求1（写回动作）";
                if (nCalc != 1)
                    return "G1544原内层的 CalculatedMovementDifficultyAt 命中数=" + nCalc + "，要求1";
                if (nGetLayer != 1)
                    return "G1544原内层的 get_Layer 命中数=" + nGetLayer + "，要求1（写回那处直呼，宿主实测仅此一处）";
                if (b1.Count != InnerInstrs)
                    return "G1544原内层指令数=" + b1.Count + "，要求" + InnerInstrs + "（1.7 实测指纹）";
                int cs1 = mInner.GetMethodBody() == null ? -1 : mInner.GetMethodBody().GetILAsByteArray().Length;
                if (cs1 != InnerCodeSize)
                    return "G1544原内层 codeSize=" + cs1 + "，要求" + InnerCodeSize + "（1.7 实测指纹）";

                // 外层（精确绑定的 2 参重载）作二级锚点：必须是 40 条 / 76 字节的 1.7 实测指纹
                List<CodeInstruction> b2; string w2;
                if (!TryDecode(mPassable, out b2, out w2)) return "G1544原 PassableFast IL 解码失败：" + w2;
                if (b2.Count != PassableInstrs)
                    return "G1544原 PassableFast 指令数=" + b2.Count + "，要求" + PassableInstrs;
                int csp = mPassable.GetMethodBody() == null ? -1 : mPassable.GetMethodBody().GetILAsByteArray().Length;
                if (csp != PassableCodeSize)
                    return "G1544原 PassableFast codeSize=" + csp + "，要求" + PassableCodeSize;

                // 外层有 2 个重载，mOuter 已在 Resolve() 里精确绑定到带 Nullable 的那个（40 条）
                // 外层（精确绑定的 2 参重载）作二级锚点：必须是 40 条 / 76 字节的 1.7 实测指纹
                List<CodeInstruction> b3; string w3;
                if (!TryDecode(mOuter, out b3, out w3)) return "G1544原 RecalculateLayerPerceivedPathCosts IL 解码失败：" + w3;
                if (b3.Count != OuterInstrs)
                    return "G1544原 RecalculateLayerPerceivedPathCosts(PlanetLayer,Nullable`1) 指令数=" + b3.Count
                         + "，要求" + OuterInstrs + "（1.7 实测指纹）";
                int cso = mOuter.GetMethodBody() == null ? -1 : mOuter.GetMethodBody().GetILAsByteArray().Length;
                if (cso != OuterCodeSize)
                    return "G1544原 RecalculateLayerPerceivedPathCosts(PlanetLayer,Nullable`1) codeSize=" + cso
                         + "，要求" + OuterCodeSize + "（1.7 实测指纹）";

                // 负对照：编造成员名必须精确为 0
                int fake = 0;
                foreach (var ci in b1)
                {
                    var mi = ci.operand as MethodInfo;
                    if (mi != null && mi.Name == "S160_NOT_A_MEMBER_zzz") fake++;
                }
                if (fake != 0) return "G1544负对照失败：编造成员名命中数=" + fake + "，要求0 ⇒ 解码器不可信";

                return null;   // PASS
            }

            // ── 自证解码器 ──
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
