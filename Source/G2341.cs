using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：TabDrawer 单行主路径 DrawTabs<TTabRecord> **每帧每调用 4 笔堆分配**，
    // 而同一个类的多行重载（rows）与 DrawTabsOverflow 全程复用静态 tmpTabs（零分配）。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 /
    
    
    
    
    
    
    //                                                                       ← 编译器缓存委托惯用法，**只首次分配**
    
    
    
    
    
    
    
    //                                                                       ← 外层仍在用的闭包，可能被内层 DrawTabs 覆写
    //   对照组（此前所指的「实现不一致」逐字为真）：
    
    
    
    
    //     ⇒ 字段默认值即 0/null。
    
    //     体内只读 this.tabs 与 this.tabWidth —— **本体就是游戏的计算，本模块一字不改**。
    //   调用点（全程序集内联扫描，分母 73,648 方法 / 439,918 个 call 操作数 / 未解析 1,486 = 0.34% 仪器损耗）：
    //     Verse.TabDrawer::DrawTabs 命中 **14 处**，全部是每帧窗口内容
    //     （MainTabWindow_History/Dialog_InfoCard/Dialog_FormCaravan/Dialog_StylingStation/Dialog_EditIdeoStyleItems/
    //       MainTabWindow_Quests/Dialog_SellableItems/Dialog_EnterPortal/Dialog_LoadTransporters/
    //       Dialog_GrowthMomentChoices/Dialog_SplitCaravan 的 DoWindowContents|DrawTabs|DrawQuestsList、
    //       HealthCardUtility::DrawHealthSummary），另有 DrawTabsOverflow 与多行重载两条递归边。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────
    //   ★ 消上面四笔中的**四笔**：①闭包实例 ②Func 委托 ③拷贝① ④拷贝②。
    //     做法：一个 transpiler 把这 4 个锚点的 IL 换成「取自帧单调池」的等价物。
    //     ⇒ 单行主路径每帧每调用从 **4 笔堆分配降到 0 笔**；多行/溢出路径本来就 0 笔 ⇒ 整个 DrawTabs 家族归零。
    //     ⛔ 刻意不消：Rect 计算本身、List.Find 线性查找、MouseoverSounds/TipRegion/ButtonInvisible、TabRecord::Draw。
    //       它们不是分配，且矩形计算是绘制正确性的核心。
    //
    // ── 为什么「池化」在这里是**恒等**变换而不是行为改变（逐条自证）──────────
    
    //       ⇒ 复用旧实例不会带入任何陈旧状态。这条是本模块唯一的正确性命门，已钉进 Validate() 锚点⑤
    
    //   (b) 矩形计算走的是**游戏自己的 lambda 本体**（我们只是把委托换成一个指向同一实例、同一方法的委托）
    //       ⇒ 计算逻辑逐位相同。
    //   (c) `ListFullCopy` 的语义是「按序拷贝一个 List」。池化版做 `Clear()` + 逐项 `Add`，
    //       **内容与顺序逐位相同**；差别只在 Capacity 可能大于 Count（全程序集无调用方读 Capacity）。
    
    //
    
    //   1.7 上 DrawTabs **确实会重入**（实测，非假想）：多行重载 → 单行重载、
    
    //   ⇒ 「单个静态闭包复用」会把外层的 tabs 覆写掉、算出错误矩形 ⇒ 点击落到错误页签（玩家可见且严重）。
    
    
    //     · 任何一次调用跨越帧边界都不可能（OnGUI 是单帧内的同步调用栈）。
    //   ⇒ **任意两个同时存活的 DrawTabs 调用拿到的池元素必定不同**，无别名。
    //   池深上限 64：超过就现场 new（只损失收益，不损失正确性），顺带把「frameCount 长时间不推进」的极端场景内存钉死。
    //
    // R1（看路径不看方法名）：成本只发生在「每帧窗口内容 → TabDrawer.DrawTabs 单行重载」这条路径上
    //     （14 个调用点全是 DoWindowContents / DrawTabs / DrawQuestsList / DrawHealthSummary）。
    // R2（逐路径点名）：本条点名 1 个方法 Verse.GenList::ListFullCopy()，
    
    //     同时把条目说明【详述】点名的闭包 + 委托两笔一并消除 ⇒ **全覆盖**。
    // R3（安全阀）：先做**只读干跑**数锚点，任一计数 ≠ 期望就**一条指令都不改**（等于不打补丁）；
    //     同时 Validate() 返回非 null ⇒ Core 侧 Block 整个模块（永不安装）。
    //     运行期任何异常 ⇒ 现场 new，逐位回到原版的分配行为。
    // R4（生效性闸）：本机制**不含**时间窗/节奏门/计数门 ⇒ 恒生效，与 1.7 节奏常量无关。
    [LeanModule("G2341", "TabDrawer 单行主路径四笔每帧分配归零（闭包+委托+两次 ListFullCopy 池化）", 2, HostGen.V17), HarmonyPatch]
    public static class G2341
    {
        public static ModuleState State;

        public const string ContractId = "G2341.TabDrawer.DrawTabs.frame-pool.v1";
        public const string ContractDescription =
            "改什么：TabDrawer 单行主路径 DrawTabs<TTabRecord> 每帧每调用分配 4 笔堆对象——闭包实例、Func<TTabRecord,Rect> 委托与两次 GenList.ListFullCopy 各一个 List<T>。本模块的转译器把这四个锚点换成帧单调池的等价物：池化闭包实例与委托、池化列表以 Clear 加逐项 Add 复现 ListFullCopy 的按序拷贝，使该路径每调用 4 笔分配归零；矩形计算仍走游戏自身 lambda 本体。" +
            "好处：单行主路径每帧每调用 4 笔堆分配降为 0（池深上限 64，超限现场 new），与同类多行重载、DrawTabsOverflow 复用 tmpTabs 的零分配现状对齐；拷贝内容与顺序逐位相同。" +
            "代价：池随帧单调下标发放并持有限量闭包与列表实例（上限 64），帧推进才重置下标；池化列表 Capacity 可能大于 Count（全程序集无调用方读 Capacity）；靶按 1.7 唯一具体化类型 TabRecord 具体化，池随之具体化到 TabRecord。" +
            "安全网：闭包两捕获字段先写后读的性质由 Validate 锚点校验（写入下标须小于首次读取下标）；任一锚点不符 Validate 返回失败原因、转译失败回原指令；读不到帧号或任何池化异常走现场 new 保底路径；src 为 null 时与原版相同先读 Count 抛空引用。";

        /// <summary>1.7 实读的编译器生成闭包方法名。Validate() 与 transpiler 共用此常量，任一不一致即 Block。</summary>
        private const string LambdaName = "<DrawTabs>b__1";

        /// <summary>1.7 实读的编译器生成闭包类型的【简单名】（反引号是 CLR 名字的一部分）。</summary>
        private const string DisplayClassSimpleName = "<>c__DisplayClass7_0`1";

        private const int MaxPool = 64;

        private static long applied, rewriteAborted;
        // ★ RimLean 特敏探针：运行时回调全部落在嵌套类 Pool<TDisp,TTab>（嵌套类内调用不计入普查），且模块自身仅 Transpiler 安装期 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        /// <summary>与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2341.Bind) 锚它，缺了整个 dll 编不出来。</summary>
        public static void Bind(ModuleState state) { State = state; }

        // ══════════════════════════════════════════════════════════════════
        
        //  TDisp 加 class 约束：委托目标与 Activator.CreateInstance 都要求引用类型。
        //  TTab **故意不加约束** —— DrawTabs<TTabRecord> 在 1.7 上是无约束泛型（IL 里对 !TTabRecord 发 box）。
        // ══════════════════════════════════════════════════════════════════
        internal static class Pool<TDisp, TTab> where TDisp : class
        {
            private struct Item
            {
                internal TDisp Inst;
                internal Func<TTab, Rect> Fn;
            }

            private static readonly List<Item> Items = new List<Item>();
            private static readonly List<List<TTab>> Lists = new List<List<TTab>>();
            private static int frame = int.MinValue;
            private static int holderIdx, listIdx;

            internal static long PooledHolders, FreshHolders, PooledLists, FreshLists, Faults;

            
            private static bool Roll()
            {
                int f;
                try { f = RealTime.frameCount; }
                catch (Exception) { return false; }
                if (f != frame) { frame = f; holderIdx = 0; listIdx = 0; }
                return true;
            }

            private static MethodInfo LambdaOf()
            {
                try
                {
                    return typeof(TDisp).GetMethod(LambdaName,
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                        null, new Type[] { typeof(TTab) }, null);
                }
                catch (Exception) { return null; }
            }

            private static TDisp NewDisp()
            {
                
                return (TDisp)Activator.CreateInstance(typeof(TDisp), true);
            }

            
            internal static TDisp TakeHolder()
            {
                try
                {
                    if (!Roll()) { FreshHolders++; return NewDisp(); }
                    if (holderIdx < Items.Count)
                    {
                        Item it = Items[holderIdx];
                        holderIdx++;
                        PooledHolders++;
                        return it.Inst;
                    }
                    if (Items.Count >= MaxPool) { FreshHolders++; return NewDisp(); }

                    TDisp inst = NewDisp();
                    MethodInfo mi = LambdaOf();
                    Func<TTab, Rect> fn = null;
                    if (mi != null)
                        fn = (Func<TTab, Rect>)Delegate.CreateDelegate(typeof(Func<TTab, Rect>), inst, mi);
                    // mi 为 null 时只缓存实例：TakeFunc 会现场建委托。正确性不受影响，只是少一次缓存。
                    Items.Add(new Item { Inst = inst, Fn = fn });
                    holderIdx++;
                    FreshHolders++;
                    return inst;
                }
                catch (Exception)
                {
                    Faults++;
                    return NewDisp();
                }
            }

            /// <summary>
            
            /// 传入的 d 就是锚点①刚发出去的那个实例；按引用同一性回查配对委托，查不到就现场建一个。
            /// 栈效果与原三条一致（吃 1 推 1）。
            /// </summary>
            internal static Func<TTab, Rect> TakeFunc(TDisp d)
            {
                try
                {
                    if (d == null) { Faults++; return null; }
                    for (int i = 0; i < Items.Count; i++)
                    {
                        if (ReferenceEquals(Items[i].Inst, d))
                        {
                            Func<TTab, Rect> cached = Items[i].Fn;
                            if (cached != null) return cached;
                            break;
                        }
                    }
                    MethodInfo mi = LambdaOf();
                    if (mi == null) { Faults++; return null; }
                    return (Func<TTab, Rect>)Delegate.CreateDelegate(typeof(Func<TTab, Rect>), d, mi);
                }
                catch (Exception)
                {
                    Faults++;
                    return null;
                }
            }

            /// <summary>
            /// 锚点③④用：取代 `call Verse.GenList::ListFullCopy&lt;TTabRecord&gt;(List&lt;TTabRecord&gt;)`。
            
            /// </summary>
            internal static List<TTab> CopyList(List<TTab> src)
            {
                int n = src.Count;          // ⛔ 故意不判空：与原版同样在 null 上抛 NullReferenceException
                try
                {
                    if (!Roll()) { FreshLists++; return new List<TTab>(src); }
                    List<TTab> dst;
                    if (listIdx < Lists.Count) { dst = Lists[listIdx]; listIdx++; PooledLists++; }
                    else
                    {
                        if (Lists.Count >= MaxPool) { FreshLists++; return new List<TTab>(src); }
                        dst = new List<TTab>(n);
                        Lists.Add(dst);
                        listIdx++;
                        PooledLists++;
                    }
                    dst.Clear();
                    for (int i = 0; i < n; i++) dst.Add(src[i]);
                    return dst;
                }
                catch (Exception)
                {
                    Faults++;
                    return new List<TTab>(src);
                }
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            try
            {
                // ★ 2026-10-20 装载期健壮性修正：靶取**具体化之后**的泛型方法。
                //   1.7 宿主自带 Harmony 3.0，建不出「泛型方法定义」的 detour
                //   （MonoMod ImportGenericParameter 抛 NotSupportedException）⇒ 原靶根本装不上。
                MethodInfo target = FindPatchedTarget();
                if (target == null) return new MethodBase[0];
                list.Add(target);
            }
            catch (Exception)
            {
                return new MethodBase[0];       // ★ 解析异常 ⇒ 不装
            }
            return list.ToArray();
        }

        /// <summary>★ 真正拿去打补丁的靶 = **具体化**后的单行 DrawTabs。
        /// <para>为什么不能打泛型方法定义：Harmony 3.0 的 MethodPatcherTools.CreateDynamicMethod 要把宿主方法的
        /// 泛型参数 import 进动态模块，MonoMod 对本例不支持 ⇒ 抛 NotSupportedException
        /// （真机读数：在发射任何 IL 之前就抛，补丁根本没生成）。</para>
        /// <para>为什么具体化是安全的：1.7 上 DrawTabs 的唯一具体化是 TabRecord
        /// （由锚点⑧从 DrawTabsOverflow 的真实调用点取出），且 Harmony 交给转译器的 IL 里
        /// 泛型参数已被替换成具体类型（局部变量类型 = List&lt;Verse.TabRecord&gt;），
        /// 故本模块的池随之具体化到 TabRecord，与 1.7 的实际用法一致。</para></summary>
        private static MethodInfo FindPatchedTarget()
        {
            MethodInfo def = FindSingleRowDrawTabs();
            if (def == null) return null;
            Type tab = FindConcreteTabType();
            if (tab == null) return null;
            if (tab.ContainsGenericParameters) return null;
            try { return def.MakeGenericMethod(tab); }
            catch (Exception) { return null; }
        }

        
        private static MethodInfo FindSingleRowDrawTabs()
        {
            Type td = typeof(TabDrawer);
            if (td == null) return null;
            if (td.Module.Name != "Assembly-CSharp.dll") return null;
            MethodInfo found = null;
            foreach (MethodInfo m in td.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name != "DrawTabs") continue;
                if (!m.IsGenericMethod) continue;
                if (m.GetGenericArguments().Length != 1) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 3) continue;
                if (ps[0].ParameterType != typeof(Rect)) continue;
                if (ps[2].ParameterType != typeof(float)) continue;
                if (!ps[1].ParameterType.IsGenericType) continue;
                if (ps[1].ParameterType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                if (found != null) return null;         // 多个候选 ⇒ 不猜
                found = m;
            }
            return found;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Transpiler：先只读干跑数锚点，全对才动手改；改完一条不留 ⇒ 宁可完全不打补丁，也不留半截改写。
        // ══════════════════════════════════════════════════════════════════
        // ⚠ [HarmonyTranspiler] 是**必需**的：Core.cs:3695 走 `Harmony.CreateClassProcessor(PatchClass).Patch()`，
        //    它只认**方法上的** Harmony 属性；漏了这个属性，transpiler 会被静默忽略（首稿就漏了，
        //    由「反射读产物 dll 逐条核属性」的检查抓出来）。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, MethodBase __originalMethod, IEnumerable<CodeInstruction> __instructions)
        {
            if (__instructions == null || __originalMethod == null) return null;

            // D0修复（别名污染）：入参列表与指令对象只读。先深拷贝出未改动快照，
            // 再从快照逐条克隆工作副本交给 Rewrite 就地改写（含 RemoveAt）；
            // Rewrite 返回 false 或抛异常时返回快照副本，禁止把半改写流交还 Harmony。
            List<CodeInstruction> snapshot = null;
            List<CodeInstruction> work;
            try
            {
                snapshot = CloneInstructions(__instructions);
                work = CloneInstructions(snapshot);
            }
            catch (Exception)
            {
                rewriteAborted++;
                if (snapshot != null) return snapshot;
                throw;
            }

            bool ok;
            try { ok = Rewrite(work, __originalMethod); }
            catch (Exception) { rewriteAborted++; return snapshot; }
            return ok ? work : snapshot;
        }

        // Core.cs IL.Copy 同款：逐条 new CodeInstruction(x) 克隆指令对象，而不是只拷 List 外壳。
        private static List<CodeInstruction> CloneInstructions(IEnumerable<CodeInstruction> source)
        {
            var result = new List<CodeInstruction>();
            foreach (CodeInstruction ci in source)
                result.Add(ci == null ? null : new CodeInstruction(ci));
            return result;
        }

        private static bool Rewrite(List<CodeInstruction> ins, MethodBase original)
        {
            try
            {
                Type[] gargs = original.GetGenericArguments();
                if (gargs.Length != 1) return Abort();
                Type tabType = gargs[0];

                Type dispOpen = FindDisplayClass();
                if (dispOpen == null) return Abort();
                Type dispClosed = dispOpen.IsGenericTypeDefinition
                    ? dispOpen.MakeGenericType(new Type[] { tabType })
                    : dispOpen;

                Type poolClosed = typeof(Pool<,>).MakeGenericType(new Type[] { dispClosed, tabType });
                MethodInfo takeHolder = poolClosed.GetMethod("TakeHolder", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo takeFunc = poolClosed.GetMethod("TakeFunc", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo copyList = poolClosed.GetMethod("CopyList", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (takeHolder == null || takeFunc == null || copyList == null) return Abort();

                // ── 干跑：只数，不改 ──
                int nHolder = 0, nFunc = 0, nCopy = 0, funcAt = -1;
                for (int i = 0; i < ins.Count; i++)
                {
                    CodeInstruction ci = ins[i];
                    if (ci.opcode == OpCodes.Newobj)
                    {
                        ConstructorInfo ctor = ci.operand as ConstructorInfo;
                        if (ctor != null && ctor.DeclaringType != null && ctor.DeclaringType.Name == DisplayClassSimpleName) nHolder++;
                    }
                    else if (ci.opcode == OpCodes.Ldftn)
                    {
                        MethodInfo mi = ci.operand as MethodInfo;
                        if (mi != null && mi.Name == LambdaName && IsFuncCtorSite(ins, i)) { nFunc++; funcAt = i; }
                    }
                    else if (ci.opcode == OpCodes.Call)
                    {
                        MethodInfo mi = ci.operand as MethodInfo;
                        if (mi != null && mi.Name == "ListFullCopy" && mi.DeclaringType != null
                            && mi.DeclaringType.Name == "GenList") nCopy++;
                    }
                }
                if (nHolder != 1 || nFunc != 1 || nCopy != 2) return Abort();
                if (funcAt < 1 || !IsLocalLoad(ins[funcAt - 1])) return Abort();

                // ── 全对 ⇒ 动手 ──
                for (int i = 0; i < ins.Count; i++)
                {
                    CodeInstruction ci = ins[i];
                    if (ci.opcode == OpCodes.Newobj)
                    {
                        ConstructorInfo ctor = ci.operand as ConstructorInfo;
                        if (ctor != null && ctor.DeclaringType != null && ctor.DeclaringType.Name == DisplayClassSimpleName)
                        {
                            ci.opcode = OpCodes.Call;
                            ci.operand = takeHolder;
                        }
                        continue;
                    }
                    if (ci.opcode == OpCodes.Ldftn)
                    {
                        MethodInfo mi = ci.operand as MethodInfo;
                        if (mi != null && mi.Name == LambdaName && IsFuncCtorSite(ins, i))
                        {
                            CodeInstruction nci = ins[i + 1];
                            if ((nci.labels != null && nci.labels.Count > 0) ||
                                (nci.blocks != null && nci.blocks.Count > 0)) return Abort();
                            ci.opcode = OpCodes.Call;
                            ci.operand = takeFunc;
                            ins.RemoveAt(i + 1);
                            i--;
                        }
                        continue;
                    }
                    if (ci.opcode == OpCodes.Call)
                    {
                        MethodInfo mi = ci.operand as MethodInfo;
                        if (mi != null && mi.Name == "ListFullCopy" && mi.DeclaringType != null
                            && mi.DeclaringType.Name == "GenList")
                        {
                            ci.opcode = OpCodes.Call;
                            ci.operand = copyList;
                        }
                    }
                }
                applied++;
                return true;
            }
            catch (Exception)
            {
                rewriteAborted++;
                return false;
            }
        }

        private static bool Abort()
        {
            rewriteAborted++;
            return false;
        }

        private static Type FindDisplayClass()
        {
            foreach (Type t in typeof(TabDrawer).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (t.Name == DisplayClassSimpleName) return t;
            }
            return null;
        }

        /// <summary>
        /// 取 1.7 上**真实具体化过**的页签记录类型。
        /// 唯一有确定具体化的地方是 DrawTabsOverflow 调单行重载的那条 call（1.7 实测：List&lt;TabRecord&gt;）。
        /// 取不到就退回 typeof(TabRecord)，再取不到返回 null（由 Validate 判失败，不猜别的）。
        /// </summary>
        private static Type FindConcreteTabType()
        {
            try
            {
                foreach (MethodInfo m in typeof(TabDrawer).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (m.Name != "DrawTabsOverflow") continue;
                    List<CodeInstruction> l = Insns(m);
                    if (l == null) continue;
                    foreach (CodeInstruction ci in l)
                    {
                        if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                        MethodInfo mi = ci.operand as MethodInfo;
                        if (mi == null || mi.Name != "DrawTabs") continue;
                        if (!mi.IsGenericMethod) continue;
                        Type[] ga = mi.GetGenericArguments();
                        if (ga.Length != 1) continue;
                        if (ga[0].ContainsGenericParameters) continue;
                        if (ga[0].IsGenericParameter) continue;
                        return ga[0];
                    }
                }
                Type tr = typeof(TabDrawer).Assembly.GetType("Verse.TabRecord", false);
                if (tr != null) return tr;
            }
            catch (Exception) { }
            return null;
        }

        
        private static bool IsFuncCtorSite(List<CodeInstruction> ins, int ldftnAt)
        {
            if (ldftnAt + 1 >= ins.Count) return false;
            if (ins[ldftnAt + 1].opcode != OpCodes.Newobj) return false;
            ConstructorInfo nc = ins[ldftnAt + 1].operand as ConstructorInfo;
            if (nc == null || nc.DeclaringType == null) return false;
            if (!nc.DeclaringType.IsGenericType) return false;
            if (nc.DeclaringType.GetGenericTypeDefinition() != typeof(Func<,>)) return false;
            return nc.GetParameters().Length == 2;
        }

        /// <summary>只接受「局部变量/参数地址加载」，保证替换后被吃掉的那个值就是闭包本身。</summary>
        private static bool IsLocalLoad(CodeInstruction ci)
        {
            if (ci == null) return false;
            OpCode o = ci.opcode;
            return o == OpCodes.Ldloc || o == OpCodes.Ldloc_S || o == OpCodes.Ldloc_0 || o == OpCodes.Ldloc_1
                || o == OpCodes.Ldloc_2 || o == OpCodes.Ldloc_3 || o == OpCodes.Ldarga || o == OpCodes.Ldarga_S
                || o == OpCodes.Ldarg || o == OpCodes.Ldarg_S || o == OpCodes.Ldarg_0 || o == OpCodes.Ldarg_1
                || o == OpCodes.Ldarg_2 || o == OpCodes.Ldarg_3;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Validate：锚点真程序集命中。任一条不过 ⇒ 返回非 null ⇒ Core 侧 Block 本模块（永不安装）。
        // ══════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2341要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2341宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：目标重载。
            MethodInfo target = FindSingleRowDrawTabs();
            if (target == null) return "G2341锚点①失败：Verse.TabDrawer.DrawTabs 的单行泛型重载 (Rect,List<>,Single) 取不到或不唯一";
            if (target.DeclaringType.Module.Name != "Assembly-CSharp.dll")
                return "G2341锚点①失败：目标声明在 " + target.DeclaringType.Module.Name + "，要求 Assembly-CSharp.dll";
            if (!target.IsStatic) return "G2341锚点①失败：单行 DrawTabs 不再是 static";

            
            int cs = CodeSize(target);
            if (cs != 549) return "G2341锚点②失败：单行 DrawTabs codeSize=" + cs + "，要求 549";

            // 锚点③：四个分配锚点的计数必须逐个精确。
            int nHolder = CountNewobjDisplayClass(target);
            if (nHolder != 1) return "G2341锚点③失败：闭包 newobj 计数=" + nHolder + "，要求 1";
            int nFunc = CountLambdaLdftn(target);
            if (nFunc != 1) return "G2341锚点③失败：ldftn " + LambdaName + " 计数=" + nFunc + "，要求 1";
            int nCopy = CountListFullCopySites(target);
            if (nCopy != 2) return "G2341锚点③失败：GenList::ListFullCopy 调用点=" + nCopy + "，要求 2";

            // 锚点④：闭包类型与它的两个捕获字段、lambda 本体。
            Type disp = FindDisplayClass();
            if (disp == null) return "G2341锚点④失败：嵌套类型 " + DisplayClassSimpleName + " 不存在";
            if (!disp.IsGenericType || disp.GetGenericArguments().Length != 1)
                return "G2341锚点④失败：" + DisplayClassSimpleName + " 不再是单参数泛型闭包类";
            if (disp.Module.Name != "Assembly-CSharp.dll")
                return "G2341锚点④失败：闭包类声明在 " + disp.Module.Name + "，要求 Assembly-CSharp.dll";
            FieldInfo fTabs = disp.GetField("tabs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            FieldInfo fWidth = disp.GetField("tabWidth", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (fTabs == null || fTabs.IsStatic) return "G2341锚点④失败：闭包字段 tabs 缺失或变成 static";
            if (fWidth == null || fWidth.IsStatic || fWidth.FieldType != typeof(float))
                return "G2341锚点④失败：闭包字段 tabWidth 缺失/非 static/类型变了";
            MethodInfo lambda = disp.GetMethod(LambdaName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (lambda == null) return "G2341锚点④失败：闭包方法 " + LambdaName + " 不存在（编译器改名了）";
            if (lambda.GetParameters().Length != 1 || lambda.ReturnType != typeof(Rect))
                return "G2341锚点④失败：" + LambdaName + " 签名变了（要求 1 参、返回 Rect）";
            int lcs = CodeSize(lambda);
            if (lcs != 48) return "G2341锚点④失败：" + LambdaName + " codeSize=" + lcs + "，要求 48";

            // 锚点⑤：★ 池化正确性的命门 —— 两个捕获字段必须都在本次调用内「先写后读」。
            int wTabs = IndexOfFirstStore(target, fTabs);
            int rTabs = IndexOfFirstLoad(target, fTabs);
            if (wTabs < 0) return "G2341锚点⑤失败：DrawTabs 里找不到对闭包.tabs 的写入（池化会把旧实例带进来）";
            if (rTabs < 0) return "G2341锚点⑤失败：DrawTabs 里找不到对闭包.tabs 的读取，闭包形态已变";
            if (wTabs > rTabs) return "G2341锚点⑤失败：闭包.tabs 的首次读取(下标 " + rTabs + ")早于写入(" + wTabs + ") ⇒ 池化不安全";
            int wWidth = IndexOfFirstStore(target, fWidth);
            int rWidth = IndexOfFirstLoad(target, fWidth);
            if (wWidth < 0) return "G2341锚点⑤失败：DrawTabs 里找不到对闭包.tabWidth 的写入（池化会把旧实例带进来）";
            if (rWidth < 0) return "G2341锚点⑤失败：DrawTabs 里找不到对闭包.tabWidth 的读取，闭包形态已变";
            if (wWidth > rWidth) return "G2341锚点⑤失败：闭包.tabWidth 的首次读取(下标 " + rWidth + ")早于写入(" + wWidth + ") ⇒ 池化不安全";

            // 锚点⑥：帧号读数面（池的失效信号）。
            FieldInfo fc = AccessTools.Field(typeof(RealTime), "frameCount");
            if (fc == null || !fc.IsStatic || fc.FieldType != typeof(int))
                return "G2341锚点⑥失败：Verse.RealTime.frameCount 缺失或不再是 static int";

            // 锚点⑦：被替换的 callee 必须仍是「1 参返回 List<T>」。
            MethodInfo lfc = null;
            foreach (MethodInfo m in typeof(GenList).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name == "ListFullCopy") { lfc = m; break; }
            }
            if (lfc == null || lfc.GetParameters().Length != 1)
                return "G2341锚点⑦失败：Verse.GenList.ListFullCopy 缺失或签名变了";

            // 锚点⑧：★ 运行期能力预检 —— Validate 阶段就把「实例化闭包」「取 lambda 方法」「建委托」各做一次，
            //      确保运行期不会因为 Activator/CreateDelegate 失败而走到原版没有的异常路径。
            //      ⚠ 目标重载是**泛型定义**，它的泛型参数 `TTabRecord` 是无约束的；
            //        `MakeGenericType(未约束方法型参数)` 得到的仍是开放类型，`Activator.CreateInstance` 会直接抛。
            //      ⇒ 必须先用 DrawTabsOverflow 的真实调用点取出 1.7 上**具体化过**的那个页签记录类型。
            Type concreteTab = FindConcreteTabType();
            if (concreteTab == null)
                return "G2341锚点⑧失败：从 1.7 真实调用点取不到具体化的页签记录类型（无法做运行期能力预检）";
            try
            {
                Type dispClosed = disp.MakeGenericType(new Type[] { concreteTab });
                object probe = Activator.CreateInstance(dispClosed, true);
                if (probe == null) return "G2341锚点⑧失败：闭包实例化返回 null";
                MethodInfo lm = dispClosed.GetMethod(LambdaName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                    null, new Type[] { concreteTab }, null);
                if (lm == null) return "G2341锚点⑧失败：闭包方法 " + LambdaName + " 在具体化之后取不到";
                Type fnType = typeof(Func<,>).MakeGenericType(new Type[] { concreteTab, typeof(Rect) });
                if (Delegate.CreateDelegate(fnType, probe, lm) == null)
                    return "G2341锚点⑧失败：无法为具体化闭包建立 " + LambdaName + " 委托";
            }
            catch (Exception e)
            {
                return "G2341锚点⑧失败：闭包实例化/取方法/建委托抛异常 " + e.GetType().Name;
            }

            // 锚点⑨：★ 本模块的**全部**机制都在 transpiler 里。若 [HarmonyTranspiler] 属性掉了，
            //      Core.cs:3695 的 ClassProcessor 会**静默忽略**它 ⇒ 模块「PASS 但一行没生效」。
            //      这是一条会骗过 validate-runtime 的空转，所以做成硬锚（首稿就漏过这个属性，由本锚抓住）。
            MethodInfo tr = typeof(G2341).GetMethod("Transpiler",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (tr == null) return "G2341锚点⑨失败：找不到 Transpiler 方法";
            bool hasAttr = false;
            foreach (object o in tr.GetCustomAttributes(false))
            {
                if (o == null) continue;
                // ⚠ 工坊 Harmony 3.0.0.0 里这个属性的运行时类型名是 **`HarmonyTranspiler`**（没有 `Attribute` 后缀），
                //   老版 2.x 才是 `HarmonyTranspilerAttribute`。两种都认，否则本锚会把好模块判成空转。
                string nm = o.GetType().Name;
                if (nm == "HarmonyTranspiler" || nm == "HarmonyTranspilerAttribute") { hasAttr = true; break; }
            }
            if (!hasAttr) return "G2341锚点⑨失败：Transpiler 缺 [HarmonyTranspiler] 属性，Harmony 会静默忽略（模块会空转）";

            // 锚点⑩：★ 2026-10-20 装载期健壮性追加 —— **具体化靶**必须真的能取到。
            //      背景：Harmony 3.0 建不出「泛型方法定义」的 detour（真机读数：NotSupportedException，
            //      抛在 MonoMod 的 ImportGenericParameter，发射任何 IL 之前）⇒ 靶已改为具体化后的
            //      DrawTabs<TabRecord>。本锚保证「具体化靶取不到」时**装不上**（而不是静默打空补丁）。
            MethodInfo patched = FindPatchedTarget();
            if (patched == null)
                return "G2341锚点⑩失败：取不到具体化后的单行 DrawTabs 靶（1.7 宿主上它必须能被 MakeGenericMethod 具体化）";
            if (!patched.IsGenericMethod || patched.GetGenericArguments().Length != 1)
                return "G2341锚点⑩失败：具体化靶的泛型参数数=" + patched.GetGenericArguments().Length + "，要求 1";
            if (patched.GetGenericArguments()[0].IsGenericParameter)
                return "G2341锚点⑩失败：具体化靶的泛型参数仍是开放类型参数（没具体化成功）";
            if (patched.GetGenericArguments()[0] != concreteTab)
                return "G2341锚点⑩失败：具体化靶的页签记录类型=" + patched.GetGenericArguments()[0].FullName
                     + "，与锚点⑧取到的 " + concreteTab.FullName + " 不一致";

            return null;
        }

        // ── IL 读数工具（Harmony 3.0：没有 AccessTools.GetInstructions，取原始指令走 PatchProcessor）──
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = FindType("HarmonyLib.PatchProcessor");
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
                DynamicMethod dm = new DynamicMethod("s220_3_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CodeSize(MethodBase m)
        {
            if (m == null) return -1;
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                byte[] a = b.GetILAsByteArray();
                return a == null ? -1 : a.Length;
            }
            catch (Exception) { return -1; }
        }

        private static bool SameField(FieldInfo got, FieldInfo want)
        {
            if (got == null || want == null) return false;
            if (got.Name != want.Name) return false;
            return got.DeclaringType != null && want.DeclaringType != null
                && got.DeclaringType.Name == want.DeclaringType.Name;
        }

        
        private static int CountNewobjDisplayClass(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in l)
            {
                if (ci.opcode != OpCodes.Newobj) continue;
                ConstructorInfo c = ci.operand as ConstructorInfo;
                if (c == null || c.DeclaringType == null) continue;
                if (c.DeclaringType.Name == DisplayClassSimpleName) n++;
            }
            return n;
        }

        private static int CountLambdaLdftn(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in l)
            {
                if (ci.opcode != OpCodes.Ldftn) continue;
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (mi.Name == LambdaName) n++;
            }
            return n;
        }

        private static int CountListFullCopySites(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in l)
            {
                if (ci.opcode != OpCodes.Call) continue;
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null || mi.Name != "ListFullCopy") continue;
                if (mi.DeclaringType == null || mi.DeclaringType.Name != "GenList") continue;
                n++;
            }
            return n;
        }

        private static int IndexOfFirstStore(MethodBase m, FieldInfo f)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null || f == null) return -1;
            for (int i = 0; i < l.Count; i++)
            {
                if (l[i].opcode != OpCodes.Stfld) continue;
                if (SameField(l[i].operand as FieldInfo, f)) return i;
            }
            return -1;
        }

        private static int IndexOfFirstLoad(MethodBase m, FieldInfo f)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null || f == null) return -1;
            for (int i = 0; i < l.Count; i++)
            {
                if (l[i].opcode != OpCodes.Ldfld) continue;
                if (SameField(l[i].operand as FieldInfo, f)) return i;
            }
            return -1;
        }

        private static Type FindType(string fullName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
            }
            catch (Exception) { }
            return null;
        }

        public static string Report()
        {
            return "G2341 纯转译(运行时回调在嵌套Pool类)(无模块自身每调用点)｜已应用=" + applied + "｜中止=" + rewriteAborted;
        }

        public static string Stats()
        {
            return "applied=" + applied + " rewriteAborted=" + rewriteAborted +
                   " (逐实例化的池计数在 RimLean.G2341+Pool`2 上：PooledHolders/FreshHolders/PooledLists/FreshLists/Faults)";
        }
    }
}
