// G2424 · 拖拽 buffer 去重：原版 O(n²) 双重循环 ⇒ O(n) 一次 HashSet 扫描（语义逐位等价）

// 合同：G2424.D9.5.drag-buffer-dedup-hashset.v1
//
// ══ 一、覆盖条目段 ══

//   「UpdateCellBuffer 末尾若 DrawStyleWorker.CanHaveDuplicates 为真 … 对 buffer 做外层倒序内层正序的
//     双重循环 Contains 式去重（逐对 buffer[num]==buffer[i] 比较并 RemoveAt，List.RemoveAt 为 O(n) 搬移）
//     —— 大矩形拖拽（2000 格）最坏数百万次 IntVec3 相等比较加搬移/次」
//   ⚠ 同一段成本**没有**被别的维度条目点名 ⇒ 本片只有这一条 key 写进覆盖条目段。
//
// ══ 二、R1（看路径，不看方法名）══
//   该成本**只**发生在「拖拽缓冲格列表去重」这一条路径上，唯一承载方法体是

//   1.7 IL 实读（分支目标已解析）：





















//   ⇒ **全程序集 `Verse.DrawStyle::get_CanHaveDuplicates` 只有这 1 个调用点**（解码器普查，
//     分母 = 91,616 个方法+构造 ⇒ 命中 1）。⇒ 改写这个开关**不会**波及其它任何调用方。
//

//   ① Verse.DesignationDragger::UpdateCellBuffer()            —— **已消**（本模块唯一承载方法体）
//   ② Verse.ThingOwner::RemoveAt(Int32)                      —— **点名清单瑕疵**（见第五节第③项）
//   ③ Verse.DrawStyle_AngledLine::DrawPaddedBresenham(...)    —— **已消**（它放大的是比较量，见第五节第②项）
//   ④ Verse.DrawStyle_FilledOval::DistanceSqr(S,S,S)          —— **未消**（形状生成的每格浮点算术，见第六节）
//   ⑤ Verse.DrawStyle_FilledOval::Inside(S,S,S,S)             —— **未消**（同上）
//   ⑥ Verse.DesignationDragger::DraggerUpdate()              —— **已消**（它调 UpdateCellBuffer，见第五节第④项）
//   ⇒ 真实可消除的目标成本（O(n²) 去重）已被本模块消除；④⑤ 的残余是**形状生成本身**（见第六节）。
//     ⇒ 按部分覆盖禁令：本条目记为**尚未完全覆盖**，**模块列照填 G2424**，不得记「已修复」。
//





//     ⇒ 全程序集只有这 3 个实现（其余 DrawStyle 派生类不覆写 ⇒ 走基类 ⇒ true）。

//        走基类实现（AngledLine / Line / EmptyOval / EmptyRectangle）⇒ 命中本模块的前缀；
//        走 FilledOval / FilledRectangle 的覆写 ⇒ **本模块的前缀根本不执行**（原版行为原样保留）。
//   ▓ 去重的等价性（决定「O(n) 替换 O(n²)」是否**逐位等价**的三条读数）：

//       `Verse.IntVec3::Equals(IntVec3)`：同样逐字段读 **x、z、y**（各 2 次）⇒ **与 op_Equality 同一等价关系**。
//       `Verse.IntVec3::GetHashCode()`：依次 HashCombineInt(x)、(y)、(z) ⇒ **三维都进哈希**。
//       `Verse.IntVec3` 实现 `System.IEquatable<IntVec3>` ⇒ HashSet<IntVec3> 走 Equals(IntVec3)，
//         **不装箱**（无每元素一次装箱的垃圾）。
//       ⇒ **HashSet<IntVec3> 的等价关系 ≡ 游戏的 op_Equality 等价关系**，且哈希与之一致。

//         「HashSet 一次扫描、保留每个不同格的**首次**出现、顺序不变」**逐位等价**

//           不影响 [0..num] 的元素 ⇒ 每格只与**原序中更早**的格比较 ⇒ 结果 = 首次出现者留、后者删）。
//
// ══ 五、唯一偏差点 / 行为差异面（逐字，供对照）══
//   ① **buffer 内容逐格相同、顺序相同**：模块只把「怎么去重」换成等价的 O(n) 写法，
//      不改任何一格的坐标、不改顺序、不改数量（去重后的集合与原版逐位相同）。
//      ⇒ 拖拽高亮范围、待指定格集合、面积/边长数字、`DesignateMultiCell` 结算的格集合**全部不变**。
//   ② **条目原文的两处事实订正（如实记录，不据此否定该缺陷）**：
//      (a) 条目原文写「直线/矩形等默认 true」—— IL 实读
//          `Verse.DrawStyle_FilledRectangle::get_CanHaveDuplicates` 返回 **false** ⇒ **矩形样式根本不触发去重**，
//          条目原文举例的「大矩形拖拽 2000 格最坏数百万次比较」在 1.7 上**不成立**；
//          真正触发去重的是**走基类实现（返回 true）的直线类样式**（AngledLine / Line / EmptyOval / EmptyRectangle）。
//          ⚠ 这只是**代价规模**的订正 —— 去重的 O(n²) 结构本身**真实存在**，缺陷成立，不据此否定该缺陷。
//      (b) 条目原文写「鼠标每跨一格即全量重建并重新去重一次」—— IL 实读重建判据是
//          `lastTick != GenTicks.TicksGame` ⇒ **每个游戏 tick 都会全量重建 + 去重一次**（不是每跨一格），
//          即去重成本比条目原文描述的**更频繁**（60 tick/s）。同样是规模订正，缺陷更成立，不据此否定该缺陷。
//   ③ **点名清单瑕疵**：条目原文点名的 `Verse.ThingOwner::RemoveAt(Int32)` **不在**这条路径上 ——
//      IL 实读去重用的是 `System.Collections.Generic.List`1<IntVec3>::RemoveAt(Int32)`

//      「东西持有者」的虚方法，与拖拽 buffer 无关。⚠ 不据此否定该缺陷 —— 真实的 O(n²) 去重照消。

//      它自己那段「视区 cellRect 过滤再整体遍历一次 buffer」的 O(buffer) 扫描**不在**本模块范围（未消）。
//   ⑤ **唯一真正的行为差异面**：本模块把 `Verse.DrawStyle::get_CanHaveDuplicates` 在
//      「UpdateCellBuffer 调用窗口内」的返回值从 true 改成 false，再由模块自己用 HashSet 去重。
//      ⇒ 对**游戏逻辑**零影响（最终 buffer 逐位相同）；
//      但若某个第三方 mod **在 UpdateCellBuffer 内部** hook 了 `DrawStyle::get_CanHaveDuplicates`
//      并依赖它返回 true 做副作用（1.7 上该 getter 全程序集只有 UpdateCellBuffer 一个调用点，
//      故这种 hook 只可能出现在 mod 自己插入的调用点上），它会看到 false。
//      另外，本模块在窗口内**短暂**让该 getter 返回 false —— 若 mod 在同一线程同一时刻读它
//      （窗口只覆盖 UpdateCellBuffer 方法体，内部没有别的重入点）则会读到 false。
//      这是本模块唯一一处对第三方可见的差异，已逐字登记。
//
// ══ 六、为什么本条目记为尚未完全覆盖而不是「已修复」（部分覆盖禁令）══
//   条目原文点名的 ④⑤（`Verse.DrawStyle_FilledOval::DistanceSqr` / `Inside`）承载的是
//   **椭圆/空心椭圆样式生成每一格时的浮点算术**（DistanceSqr 的 Mathf.Pow、每格最多 9 次 Inside 判定），
//   那是**形状生成本身**，不是去重成本 —— 本模块没有、也不该改它（改它 = 改形状 = 改玩家看到的选区）。
//   ⇒ 6 条里 ④⑤ 未被消除 ⇒ 按部分覆盖判据记为尚未完全覆盖，模块列照填 G2424。
//   ⇒ 本模块**不是**占位：它消除的 O(n²) 去重是条目原文该条的**标题级**成本，真实且可量化
//     （2000 格直线拖拽：原版每 tick 约 2,000,000 次 IntVec3 相等比较 + RemoveAt 搬移 ⇒ 降为 2000 次哈希查找）。
//
// ══ 七、R3 安全阀（必须写进合同首句 —— 部分覆盖规则 R3）══
//   安全阀：① 窗口只在 `UpdateCellBuffer` 方法体**内**开启（进入前缀开、后缀关）；
//            窗口外 `get_CanHaveDuplicates` **原样放行**（不碰它）。
//            ② 只有**基类实现**（返回 true）会被改写；FilledOval / FilledRectangle 的覆写**不受影响**。
//            ③ 原体抛异常 ⇒ 后缀**不去重**（绝不用半成品 buffer 覆盖原版结果）。
//            ④ 任何异常 ⇒ catch 内吞掉且**不动 buffer**（一次异常不得把 buffer 永久钉死）。
//            ⑤ buffer 元素数 < 2 ⇒ 不做任何事。
//            ⑥ 本模块**不含**任何时间窗/节奏门/计数门 ⇒ 与 1.7 的 tick/帧节奏常量完全解耦。
//   R4 生效性闸：机制不含时间窗口；触发条件「重建了 buffer」由 `UpdateCellBuffer` 自身的
//   `lastTick != GenTicks.TicksGame` 判据供给（每游戏 tick 至多一次）⇒ 与节奏常量**同源**而非套用别片数字。
//
// ══ 八、补丁形态分类 ══
//   本模块的前缀在命中时**写 __result 并 return false**（跳基类 getter）⇒ 主动改写型
//   ⇒ `Core.Passive()` 对本模块应判 **False**（期望分类）。
//   ⚠ 实测（coreclr 反射读**产物 dll**）：三个补丁方法的
//     `Gate.Passive(prefixes/postfixes) = False`，与按 Core.cs:954 判据**本地逐字复算**一致 ⇒ 分类符合设计。
//   ⚠ 但**归因要写准**（第一版判词曾写错，已按实测订正）：上方实测为改常量前产物 dll 的读数，当时


//     且本类其余静态成员一律不给初值（惰性构建）⇒ 不再生成 .cctor。
//     ⇒ 分类结论（False）不变，依据回到前缀「写 __result 并 return false」的主动改写形态本身。
//   ⚠ 极性机械校验（两道，缺一不可）：死 __result 赋值闸
//     与注释方向 vs 代码方向校验**全树 PASS、0 处命中**，
//     其中包含本模块的 `PrefixCanHaveDuplicates`（命中写 __result + return false；未命中/守卫/catch 一律 return true）。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2424", "拖拽 buffer 去重 O(n²) 双重循环改 O(n) 一次 HashSet 扫描（语义逐位等价）", 2, HostGen.V17)]
    public static class G2424
    {
        public static ModuleState State;
        private const int Slot = 333;
        public const string ContractId = "G2424.D9.5.drag-buffer-dedup-hashset.v1";

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "点名清单中「UpdateCellBuffer 末尾对 buffer 做外层倒序内层正序的双重循环 Contains 式去重、\n" +
            "  逐对 buffer[num]==buffer[i] 比较并 RemoveAt」这一段成本。\n" +
            "1.7 IL 实读钉死：Verse.DesignationDragger::UpdateCellBuffer（codeSize=... / insns=97）中，\n" +
            "  IL `callvirt Verse.DrawStyle::get_CanHaveDuplicates` 是**唯一**的开关（IL brtrue.s → IL 去重），\n" +
            "  去重本体是开关判断之后那段 IL 的双重循环（内层 `call Verse.IntVec3::op_Equality` + `callvirt List`1<IntVec3>::RemoveAt`）。\n" +
            "  全程序集 get_CanHaveDuplicates 只有这 1 个调用点 ⇒ 改写它不波及其它任何调用方。\n" +
            "机制：在 UpdateCellBuffer 的调用窗口内，把基类实现 get_CanHaveDuplicates 的返回值由 true 改成 false\n" +
            "  （写 __result + return false，跳基类原体 ⇒ 原版的 O(n²) 循环根本不执行），\n" +
            "  再在 UpdateCellBuffer 的后缀里用一次 HashSet<IntVec3> 扫描做等价的 O(n) 去重。\n" +
            "  等价性由 1.7 IL 三条读数保证：IntVec3::op_Equality 逐字段读 x/z/y；IntVec3::Equals(IntVec3) 同样读 x/z/y；\n" +
            "  IntVec3::GetHashCode 把 x/y/z 都进哈希；且 IntVec3 实现 IEquatable<IntVec3>（HashSet 路径不装箱）\n" +
            "  ⇒ HashSet<IntVec3> 的等价关系 ≡ 游戏的 op_Equality 等价关系 ⇒ 最终 buffer 逐格相同、顺序相同。\n" +
            "安全阀：① 窗口只在 UpdateCellBuffer 方法体内（进入前缀开、Finalizer 关——原体抛异常时普通 Postfix 不执行，Finalizer 仍恰好关一次），窗口外该 getter 原样放行；\n" +
            "  ② 只有基类实现（恒 true）被改写，FilledOval / FilledRectangle 的覆写（恒 false）**不受影响**；\n" +
            "  ③ 原体抛异常 ⇒ 后缀不去重（绝不用半成品 buffer 覆盖原版结果）；④ 任何异常 ⇒ 不动 buffer；\n" +
            "  ⑤ buffer 元素数 < 2 ⇒ 不做任何事；⑥ 本机制不含任何时间窗/节奏门/计数门 ⇒ 与 1.7 节奏常量解耦。\n" +
            "覆盖条目：这一段成本没有被别的维度条目涉及，本片只此一条。\n" +
            "⚠ 覆盖边界（部分覆盖 ⇒ 本条目记为尚未完全覆盖，模块列照填 G2424）：\n" +
            "  ① 路径 Verse.DrawStyle_FilledOval::DistanceSqr / Inside 未被本机制消除 —— 它们承载的是\n" +
            "     **椭圆/空心椭圆样式生成每一格的浮点算术**（DistanceSqr 的 Mathf.Pow、每格最多 9 次 Inside 判定），\n" +
            "     那是形状生成本身不是去重成本；改它 = 改形状 = 改玩家看到的选区 ⇒ 不做。\n" +
            "  ② 路径 Verse.ThingOwner::RemoveAt 是**点名清单瑕疵**：去重用的是 List`1<IntVec3>::RemoveAt(Int32)\n" +
            "     （IL），ThingOwner::RemoveAt 是「东西持有者」的虚方法，与拖拽 buffer 无关。\n" +
            "     ⚠ 不据此否定该缺陷 —— 真实的 O(n²) 去重照消。\n" +
            "  ③ 路径 Verse.DesignationDragger::DraggerUpdate 中「视区 cellRect 过滤再整体遍历一次 buffer」的\n" +
            "     O(buffer) 扫描**不在**本模块范围（未消）。\n" +
            "  ⇒ 6 条里 ① 未被消除 ⇒ 按部分覆盖判据不得记「已修复」，记为尚未完全覆盖。\n" +
            "⚠ 条目原文事实订正（如实记录，不据此否定该缺陷 —— 缺陷本身成立）：\n" +
            "  (a) 条目原文写「直线/矩形等默认 true」—— IL 实读 DrawStyle_FilledRectangle::get_CanHaveDuplicates 返回 **false**\n" +
            "      ⇒ 矩形样式根本不触发去重，条目原文举例的「大矩形 2000 格数百万次比较」在 1.7 上不成立；\n" +
            "      真正触发的是走基类实现（true）的直线类样式。\n" +
            "  (b) 条目原文写「鼠标每跨一格即全量重建并重新去重」—— IL 实读重建判据是 lastTick != GenTicks.TicksGame\n" +
            "      ⇒ **每个游戏 tick** 都会全量重建+去重一次（60 次/秒），比条目原文描述的更频繁。\n" +
            "⚠ 行为差异面（逐字）：① 最终 buffer 逐格相同、顺序相同 ⇒ 拖拽高亮范围、待指定格集合、面积/边长数字、\n" +
            "   DesignateMultiCell 结算的格集合全部不变，对游戏逻辑零影响；\n" +
            "   ② 唯一可见差异：窗口内 get_CanHaveDuplicates 返回 false（本模块自己完成去重），\n" +
            "      若第三方 mod 在 UpdateCellBuffer 内部 hook 该 getter 并依赖 true 做副作用，它会读到 false。\n" +
            "补丁目标：Verse.DesignationDragger::UpdateCellBuffer（prefix 开窗口 + postfix 做 O(n) 去重 + Finalizer 关窗口）\n" +
            "      与 Verse.DrawStyle::get_CanHaveDuplicates（prefix 改返回值）。\n" +
            "      ⚠ 本模块用 public static Install(Harmony) 逐靶手工挂（两个靶两种补丁形状，\n" +
            "        不能用类级 TargetMethods —— Harmony 会把容器内全部补丁方法套到每一个靶上）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2424.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        // ── 反射解析（静态成员一律不给初值 ⇒ 不生成 .cctor）──
        private static Type tDragger, tDrawStyle, tIntVec3;
        private static MethodBase mUpdateCellBuffer, mCanHaveDup, mOpEquality, mEqualsVec, mGetHash;
        private static FieldInfo fBuffer;
        private static bool resolved;

        // ── 窗口状态（[ThreadStatic]：RimWorld 游戏逻辑单线程，但改写语义不应依赖这一假设）──
        [ThreadStatic] private static bool inWindow;
        [ThreadStatic] private static bool pendingDedup;

        // ── 计数（不给初值）──
        private static long dedupRuns, dedupCells, removedCells, faults, skipped;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (mUpdateCellBuffer != null) list.Add(mUpdateCellBuffer);
            if (mCanHaveDup != null) list.Add(mCanHaveDup);
            return list.ToArray();
        }

        /// <summary>
        /// 两个靶两种补丁形状 ⇒ 逐靶手工挂。
        /// ⚠ 不用类级 [HarmonyTargetMethods]：Harmony 会把容器内**全部**补丁方法套到**每一个**靶上
        ///   （此前已有模块踩过同类问题：补丁方法被套到形参不匹配的靶上 ⇒ 整模块挂不上）。
        
        /// </summary>
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mUpdateCellBuffer != null)
                harmony.Patch(mUpdateCellBuffer,
                    prefix: new HarmonyMethod(typeof(G2424).GetMethod(
                        nameof(PrefixUpdateCellBuffer),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2424).GetMethod(
                        nameof(PostfixUpdateCellBuffer),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G2424).GetMethod(
                        nameof(FinalizerUpdateCellBuffer),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mCanHaveDup != null)
                harmony.Patch(mCanHaveDup,
                    prefix: new HarmonyMethod(typeof(G2424).GetMethod(
                        nameof(PrefixCanHaveDuplicates),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tDragger = AccessTools.TypeByName("Verse.DesignationDragger");
                tDrawStyle = AccessTools.TypeByName("Verse.DrawStyle");
                tIntVec3 = AccessTools.TypeByName("Verse.IntVec3");
                if (tDragger != null)
                {
                    mUpdateCellBuffer = AccessTools.Method(tDragger, "UpdateCellBuffer", new Type[0], null);
                    fBuffer = AccessTools.Field(tDragger, "buffer");
                }
                if (tDrawStyle != null)
                {
                    mCanHaveDup = AccessTools.Method(tDrawStyle, "get_CanHaveDuplicates", new Type[0], null);
                }
                if (tIntVec3 != null)
                {
                    mOpEquality = AccessTools.Method(tIntVec3, "op_Equality",
                                new Type[] { tIntVec3, tIntVec3 }, null);
                    mEqualsVec = AccessTools.Method(tIntVec3, "Equals", new Type[] { tIntVec3 }, null);
                    mGetHash = AccessTools.Method(tIntVec3, "GetHashCode", new Type[0], null);
                }
            }
            catch (Exception)
            {
                mUpdateCellBuffer = null; mCanHaveDup = null; fBuffer = null;
            }
        }

        // ── 靶①：Verse.DesignationDragger::UpdateCellBuffer ────────────────

        /// <summary>开窗口：窗口内 get_CanHaveDuplicates 才会被本模块改写；窗口外原样放行。
        /// __state=1 表示前缀确实开过窗口，Finalizer 据此关窗（与 G2462/G2471 同形）。</summary>
        [HarmonyPrefix]
        private static void PrefixUpdateCellBuffer(out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            inWindow = true;
            pendingDedup = false;
            __state = 1;
        }

        /// <summary>
        /// 后缀：用一次 HashSet 扫描做等价的 O(n) 去重。
        /// ⚠ 关窗**不在这里**：关窗改由 FinalizerUpdateCellBuffer 收口（原体抛异常时普通
        ///   Postfix 不执行，inWindow 会残留 true）。本后缀在 Finalizer 之前执行，
        ///   其去重操作不调用 get_CanHaveDuplicates ⇒ 窗口多开到后缀返回不改变语义。
        /// ⚠ 原体抛异常 ⇒ Postfix **不执行 ⇒ 不去重**（绝不拿半成品 buffer 覆盖原版结果）。
        /// ⚠ catch 内**不动 buffer**（一次异常不得把 buffer 永久钉死成去重后的样子）。
        /// </summary>
        [HarmonyPostfix]
        private static void PostfixUpdateCellBuffer(DesignationDragger __instance, Exception __exception)
        {
            bool wasInWindow = inWindow;
            if (!wasInWindow) return;
            if (!Gate.CanUse(State)) { pendingDedup = false; return; }
            if (__exception != null) { pendingDedup = false; return; }
            if (!pendingDedup) return;
            pendingDedup = false;
            try
            {
                if (fBuffer == null) { skipped++; bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Miss(Slot); return; }
                List<IntVec3> buf = fBuffer.GetValue(__instance) as List<IntVec3>;
                if (buf == null || buf.Count < 2) { skipped++; bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Miss(Slot); return; }

                // 保留每个不同格的**首次**出现，顺序不变 —— 与原版双重循环逐位等价。
                HashSet<IntVec3> seen = new HashSet<IntVec3>();
                int w = 0;
                int n = buf.Count;
                for (int i = 0; i < n; i++)
                {
                    IntVec3 c = buf[i];
                    if (seen.Add(c)) { buf[w] = c; w++; }
                }
                if (w != n)
                {
                    buf.RemoveRange(w, n - w);
                    removedCells += n - w;
                }
                dedupRuns++;
                dedupCells += n;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        /// <summary>
        /// 关窗收口（只在这里关，Postfix 不再关）：Harmony 包装是
        
        ///   ⇒ Finalizer 在成功/失败两条路径上各恰好执行一次，原体抛异常时 inWindow 也必然复位。
        ///   __state 守卫保证「前缀确实开过窗口才关」；pendingDedup 一并清掉，
        ///   避免异常路径上残留的待去重标记污染下一次调用。
        /// </summary>
        [HarmonyFinalizer]
        private static Exception FinalizerUpdateCellBuffer(Exception __exception, int __state)
        {
            if (__state != 0)
            {
                inWindow = false;
                pendingDedup = false;
            }
            return __exception;   // ★ 原样回传，绝不吞异常
        }

        // ── 靶②：Verse.DrawStyle::get_CanHaveDuplicates（基类实现，恒 true）────

        /// <summary>
        /// 命中（窗口内）⇒ 写 __result=false 并 return false ⇒ 跳基类原体 ⇒ 原版的 O(n²) 循环不执行。
        /// 未命中（窗口外 / 模块未启用）⇒ return true 原样放行。
        /// ⚠ 覆写派发：FilledOval / FilledRectangle 的覆写**不经过本方法** ⇒ 原版行为原样保留。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixCanHaveDuplicates(ref bool __result)
        {
            if (!Gate.CanUse(State)) return true;
            if (!inWindow) return true;
            try
            {
                
                pendingDedup = true;
                __result = false;
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        // ── 锚点断言 ────────────────────────────────────────────────
        
        private const int UpdateCellBufferInsns = 97;
        private const int CanHaveDupCallSites = 1;       // UpdateCellBuffer 内 get_CanHaveDuplicates 调用数（★开关命中数）
        private const int RemoveAtCallSites = 1;         // UpdateCellBuffer 内 List<IntVec3>::RemoveAt 调用数（★去重移除点命中数）
        private const int OpEqualityCallSites = 3;       // UpdateCellBuffer 内 IntVec3::op_Equality 总数
                                                       
                                                       
        private const int CanHaveDupInsns = 2;           
        private const int IvFieldLoadsX = 2;             // op_Equality / Equals(IntVec3)：各读 x 两次
        private const int IvFieldLoadsY = 2;             // 读 y 两次 ⇒ **三维都参与相等判定**
        private const int IvFieldLoadsZ = 2;             // 读 z 两次
        private const int IvHashFieldLoads = 1;          // GetHashCode：x/y/z 各一次

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2424要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2424宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tDragger == null) return "G2424原 Verse.DesignationDragger 类型解析不到";
            if (tDrawStyle == null) return "G2424原 Verse.DrawStyle 类型解析不到";
            if (tIntVec3 == null) return "G2424原 Verse.IntVec3 类型解析不到";
            if (mUpdateCellBuffer == null) return "G2424原 Verse.DesignationDragger::UpdateCellBuffer 解析不到";
            if (mCanHaveDup == null) return "G2424原 Verse.DrawStyle::get_CanHaveDuplicates 解析不到";
            if (fBuffer == null) return "G2424原 Verse.DesignationDragger::buffer 字段解析不到";
            if (mOpEquality == null) return "G2424原 Verse.IntVec3::op_Equality 解析不到";
            if (mEqualsVec == null) return "G2424原 Verse.IntVec3::Equals(IntVec3) 解析不到";
            if (mGetHash == null) return "G2424原 Verse.IntVec3::GetHashCode 解析不到";

            // 锚点①：靶形态
            if (mUpdateCellBuffer.IsStatic) return "G2424锚点①失败：UpdateCellBuffer 不再是实例方法";
            if (mUpdateCellBuffer.GetParameters().Length != 0) return "G2424锚点①失败：UpdateCellBuffer 参数数变了";
            if (mUpdateCellBuffer.Module == null || mUpdateCellBuffer.Module.Name != "Assembly-CSharp.dll")
                return "G2424锚点①失败：靶①所属模块是 " + (mUpdateCellBuffer.Module == null ? "(null)" : mUpdateCellBuffer.Module.Name);
            if (!mCanHaveDup.IsVirtual) return "G2424锚点①失败：get_CanHaveDuplicates 不再是 virtual（覆写派发事实变了）";
            if (mCanHaveDup.DeclaringType != tDrawStyle)
                return "G2424锚点①失败：get_CanHaveDuplicates 的声明类型是 " + mCanHaveDup.DeclaringType.FullName + "，要求 Verse.DrawStyle（基类实现）";
            MethodInfo cm = mCanHaveDup as MethodInfo;
            if (cm == null || cm.ReturnType != typeof(bool)) return "G2424锚点①失败：get_CanHaveDuplicates 返回值类型变了";
            if (cm.GetParameters().Length != 0) return "G2424锚点①失败：get_CanHaveDuplicates 参数数变了";
            if (mCanHaveDup.Module == null || mCanHaveDup.Module.Name != "Assembly-CSharp.dll")
                return "G2424锚点①失败：靶②所属模块是 " + (mCanHaveDup.Module == null ? "(null)" : mCanHaveDup.Module.Name);

            // 锚点②：方法体指令数指纹
            int nU = InsnCount(mUpdateCellBuffer);
            if (nU != UpdateCellBufferInsns)
                return "G2424锚点②失败：UpdateCellBuffer 指令数=" + nU + "，要求 " + UpdateCellBufferInsns;
            int nC = InsnCount(mCanHaveDup);
            if (nC != CanHaveDupInsns)
                return "G2424锚点②失败：get_CanHaveDuplicates 指令数=" + nC + "，要求 " + CanHaveDupInsns + "（基类实现应为 ldc.i4.1; ret）";

            // 锚点③：**恰好 1 处** —— 开关调用 / RemoveAt / op_Equality（任一 != 1 ⇒ 成本结构已变）
            int nSwitch = CountCall(mUpdateCellBuffer, "Verse.DrawStyle", "get_CanHaveDuplicates", 0);
            if (nSwitch != CanHaveDupCallSites)
                return "G2424锚点③失败：UpdateCellBuffer 内 get_CanHaveDuplicates 调用数=" + nSwitch + "，要求 " + CanHaveDupCallSites;
            int nRem = CountCall(mUpdateCellBuffer, "System.Collections.Generic.List`1", "RemoveAt", 1);
            if (nRem != RemoveAtCallSites)
                return "G2424锚点③失败：UpdateCellBuffer 内 List`1<IntVec3>::RemoveAt 调用数=" + nRem + "，要求 " + RemoveAtCallSites;
            int nEq = CountCall(mUpdateCellBuffer, "Verse.IntVec3", "op_Equality", 2);
            if (nEq != OpEqualityCallSites)
                return "G2424锚点③失败：UpdateCellBuffer 内 IntVec3::op_Equality 调用数=" + nEq + "，要求 " + OpEqualityCallSites +
                       "（2 处缓存比较 + 1 处去重比较；整体指纹变了）";

            // 锚点④：等价性三读数（op_Equality / Equals / GetHashCode 必须**逐字**保持「三维相等 + 三维哈希」）
            int eqX = CountFieldLoad(mOpEquality, "Verse.IntVec3", "x");
            int eqY = CountFieldLoad(mOpEquality, "Verse.IntVec3", "y");
            int eqZ = CountFieldLoad(mOpEquality, "Verse.IntVec3", "z");
            if (eqX != IvFieldLoadsX || eqY != IvFieldLoadsY || eqZ != IvFieldLoadsZ)
                return "G2424锚点④失败：IntVec3::op_Equality 字段读数 x/y/z=" + eqX + "/" + eqY + "/" + eqZ +
                       "，要求 " + IvFieldLoadsX + "/" + IvFieldLoadsY + "/" + IvFieldLoadsZ + "（三维相等判定被改动 ⇒ O(n) 替换不再等价）";
            int etX = CountFieldLoad(mEqualsVec, "Verse.IntVec3", "x");
            int etY = CountFieldLoad(mEqualsVec, "Verse.IntVec3", "y");
            int etZ = CountFieldLoad(mEqualsVec, "Verse.IntVec3", "z");
            if (etX != IvFieldLoadsX || etY != IvFieldLoadsY || etZ != IvFieldLoadsZ)
                return "G2424锚点④失败：IntVec3::Equals(IntVec3) 字段读数 x/y/z=" + etX + "/" + etY + "/" + etZ +
                       "，要求 " + IvFieldLoadsX + "/" + IvFieldLoadsY + "/" + IvFieldLoadsZ + "（Equals 与 op_Equality 不再同一等价关系）";
            int hX = CountFieldLoad(mGetHash, "Verse.IntVec3", "x");
            int hY = CountFieldLoad(mGetHash, "Verse.IntVec3", "y");
            int hZ = CountFieldLoad(mGetHash, "Verse.IntVec3", "z");
            if (hX != IvHashFieldLoads || hY != IvHashFieldLoads || hZ != IvHashFieldLoads)
                return "G2424锚点④失败：IntVec3::GetHashCode 字段读数 x/y/z=" + hX + "/" + hY + "/" + hZ +
                       "，要求各 " + IvHashFieldLoads + "（哈希未覆盖三维 ⇒ HashSet 去重与 op_Equality 不等价）";
            if (!typeof(IEquatable<IntVec3>).IsAssignableFrom(tIntVec3))
                return "G2424锚点④失败：IntVec3 不再实现 IEquatable<IntVec3>（HashSet 路径会改走 Equals(Object) 装箱路径）";

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("Verse.DesignationDraggerZZZ2424") != null)
                return "G2424负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(tDragger, "UpdateCellBufferZZZ2424", new Type[0], null) != null)
                return "G2424负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(tDrawStyle, "get_CanHaveDuplicatesZZZ2424", new Type[0], null) != null)
                return "G2424负对照失败：编造方法名竟然解析到了（判据空转）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;
            return n;
        }

        
        private static int CountFieldLoad(MethodBase m, string typeName, string fieldName)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nAny = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldsfld) continue;
                nAny++;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) { nNull++; continue; }
                if (fi.Name != fieldName) continue;
                if (!TypeMatches(fi.DeclaringType, typeName)) continue;
                n++;
            }
            if (nAny == 0 || nNull != 0) return -1;
            return n;
        }

        /// <summary>声明类型匹配。⚠ 泛型实例的 FullName 带类型实参 ⇒ 必须走 GetGenericTypeDefinition。</summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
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
                DynamicMethod dm = new DynamicMethod("g2424_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2424 去重次数=" + dedupRuns + " 处理格数=" + dedupCells + " 删掉重复格=" + removedCells + " 放行=" + skipped + " 故障=" + faults + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2424 去重次数=" + dedupRuns + "  处理格数=" + dedupCells + "  删掉重复格=" + removedCells +
                   "  放行=" + skipped + "  故障=" + faults + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "dedupRuns=" + dedupRuns + " cells=" + dedupCells + " removed=" + removedCells +
                   " skipped=" + skipped + " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
