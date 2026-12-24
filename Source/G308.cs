using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.Region.EnumerateRectangleCover 的矩形覆盖枚举器在 while 循环内
    // 对 List<IntVec3> 反复做**线性** Contains 向右/向下扩展矩形，region 越大越接近 O(cells²)。
    //
    // 1.7 IL 实读（全程序集 90,575 个方法体 / 2,336,058 条指令；
    
    // 正对照 5/5 命中、负对照 5/5 精确返回 0）：
    //
    
    //   是**属性形态的迭代器存根**，方法体只有 6 条指令：
    
    
    //   真实逻辑在编译器生成的嵌套状态机 **Verse.Region+<EnumerateRectangleCover>d__58::MoveNext()**
    //   （130 条指令）里。必须改写 MoveNext，改写那个 6 条指令的存根等于什么都没做。
    //   ⇒ Targets() 按**嵌套类型名前缀** `<EnumerateRectangleCover>d__` 定位，不写死序号 58
    //     （序号是编译器生成的，换 1.7 小版本就会漂）。
    //
    //   MoveNext 的实测结构（130 条）：
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ List<IntVec3>.Contains 在 MoveNext 内**恰为 2 处**，二者都在矩形扩展的双重循环里，
    //     正是该方法的平方级成本来源。
    //
    //   PopFront 的语义已单独实读（Verse.GenCollection::PopFront(List<T>)，7 条指令）：
    
    
    //     与列表的净变化严格一致（这一点若搞反会把「仍在表里的格」误删，故单独取证）。
    //
    //   调用点：EnumerateRectangleCover 全程序集**恰 1 处**
    
    //   与「唯一调用点是真空覆盖层」一致。
    //
    // 改写方式（4 个锚点**全部是栈型严格等价的整体替换，一条指令都不插入**）：
    
    //        [src] -> [list]                        建表的同时把它的内容复制进哈希镜像
    
    //        [list, item] -> [bool]                两处都换，O(n) 变 O(1)
    //   ③ call GenCollection::PopFront(List<IntVec3>) -> G308.MirrorPopFront(List<IntVec3>)
    //        [list] -> [IntVec3]                   先调原版 PopFront，再把返回值从镜像里删
    
    //        -> G308.MirrorRemoveAll(List<IntVec3>, Predicate<IntVec3>)
    //        [list, pred] -> [int]                 先调原版 RemoveAll，再 set.IntersectWith(list)
    //
    // 为什么换哈希不改变行为：
    //   List<T>.Contains 与 HashSet<T>.Contains 用**同一个** EqualityComparer<T>.Default
    //   （两者都用默认构造器，comparer 为 null 时一律回落到 Default）⇒ 对任意 T 判定结果相同，
    //   不需要 IntVec3 覆写 Equals/GetHashCode 才能成立。
    //   列表的三处改动被逐一镜像：建表（①全量复制）、PopFront（③删返回值）、RemoveAll（④
    //   IntersectWith(幸存列表)，IntersectWith 的语义就是「删掉不在给定序列里的元素」，
    //   而 RemoveAll 之后列表内容恰是幸存者 ⇒ 重建结果与集合语义逐个元素相同）。
    //   ⇒ 哈希镜像与 List<IntVec3> 在任意一步都表示同一个集合。
    //
    // 并发面：本模块**不使用任何裸静态可变状态**。哈希镜像按 **List<IntVec3> 实例**挂在
    //   ConditionalWeakTable（弱键 ⇒ 迭代结束后随列表一起回收，不泄漏）。
    //   每次 EnumerateRectangleCover 调用现建一个 List + 一个镜像，二者是同一个调用里的局部量，
    //   跨枚举不共享。ConditionalWeakTable 的 Add/TryGetValue 本身线程安全。
    //   唯一调用点 RegenerateVacuumOverlay 是主线程绘制路径；即便将来多线程枚举，
    //   两个枚举各持各的列表与镜像，也不会互相污染。
    //
    
    //   本模块改写的这一条路径就是该成本的来源路径（其方法体 100% 就是 d__58::MoveNext），
    //   且目标成本就是「while 循环内对 List<IntVec3> 反复线性 Contains」，
    //   MoveNext 内 2 处 Contains **全部**被换成 O(1) 判定 ⇒ **足额覆盖**该成本。
    //   ⚠ 覆盖边界（逐字写明）：本模块**不**减少外层 while 的迭代次数（弹出一个前沿格、
    //     算一个最大矩形、再 RemoveAll 掉该矩形覆盖的格，这是「枚举出若干个互不重叠的最大矩形」
    //     这一语义本身）；消除的是每次 Contains 判定的 O(未覆盖格数) 线性扫描。
    //     故本模块**不是**「成本降为零」，而是把平方级查杀降为常数级判定。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐字写明。
    // R4（生效性闸）：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是「该格是否在未覆盖集合里」，
    //   与 tick/帧节奏、计数阈值都无关 ⇒ R4 不适用，特此写明「无窗口」，
    //   以免下游误套其他模块的节奏常量（本机制不使用任何自测常量）。
    [LeanModule("G308", "Region.EnumerateRectangleCover 矩形覆盖枚举的 O(cells^2) 线性 Contains 消除", 2, HostGen.V17), HarmonyPatch]
    public static class G308
    {
        public static ModuleState State;
        public const string ContractId = "G308.D3.3.rectcover-listcontains-oa2.v1";

        public const string ContractDescription =
            "本模块消除以下方法的成本\n" +
            "Verse.Region.EnumerateRectangleCover 的矩形覆盖枚举器在 while 循环内对 List<IntVec3>\n" +
            "反复做线性 Contains 向右/向下扩展矩形，region 越大越接近 O(cells^2) 以上；本模块把\n" +
            "每次成员判定的代价从 O(未覆盖格数) 降到 O(1)。\n" +
            "⚠ 1.7 命名漂移（必读）：Region.EnumerateRectangleCover 在 1.7 上是迭代器存根，\n" +
            "方法体只有 6 条指令，真实逻辑在编译器生成的嵌套状态机\n" +
            "Verse.Region+<EnumerateRectangleCover>d__NN::MoveNext（实测 130 条）里。\n" +
            "改写那个 6 条指令的存根等于什么都没做 ⇒ 本模块改写 MoveNext，且按**嵌套类型名前缀**\n" +
            "`<EnumerateRectangleCover>d__` 定位，不写死编译器生成的序号。\n" +
            "1.7 IL 实读（全程序集逐方法解码；未知操作码 0、\n" +
            "边界越界 0、末偏移未精确落到 body 长度者 0、0xFE 前缀指令全部正确解码）\n" +
            "  IL newobj List<IntVec3>::.ctor(IEnumerable<IntVec3>)      锚点①恰 1 处\n" +
            "  IL call   Verse.GenCollection::PopFront(List<IntVec3>)   锚点③恰 1 处\n" +
            "  IL callvirt List<IntVec3>::Contains(IntVec3)             锚点②之一\n" +
            "  IL callvirt List<IntVec3>::Contains(IntVec3)             锚点②之二\n" +
            "  IL callvirt List<IntVec3>::RemoveAll(Predicate<IntVec3>) 锚点④恰 1 处\n" +
            "  ⇒ List<IntVec3>.Contains 在该方法体内恰 2 处，两处都在矩形扩展的双重循环内。\n" +
            "  PopFront 语义单独实读（7 条）：get_Item(0) 后 RemoveAt(0) ⇒ 它既取又删并返回该元素。\n" +
            "  调用点：全程序集恰 1 处 = Verse.VacuumComponent::RegenerateVacuumOverlay（分母 90,575）。\n" +
            "改什么（4 个锚点全部栈型严格等价的整体替换，一条指令都不插入）\n" +
            "  ① newobj List<IntVec3>(IEnumerable<IntVec3>) -> G308.NewTracked(IEnumerable<IntVec3>)\n" +
            "       [src] -> [list]；建表同时把内容复制进哈希镜像。\n" +
            "  ② callvirt List<IntVec3>::Contains(IntVec3) -> G308.SetContains(List<IntVec3>,IntVec3)\n" +
            "       [list,item] -> [bool]；两处都换，O(n) 变 O(1)。\n" +
            "  ③ call GenCollection::PopFront(List<IntVec3>) -> G308.MirrorPopFront(List<IntVec3>)\n" +
            "       [list] -> [IntVec3]；先调原版 PopFront，再把**它返回的那个元素**从镜像里删。\n" +
            "  ④ callvirt List<IntVec3>::RemoveAll(Predicate<IntVec3>)\n" +
            "       -> G308.MirrorRemoveAll(List<IntVec3>,Predicate<IntVec3>)；[list,pred] -> [int]；\n" +
            "       先调原版 RemoveAll，再 set.IntersectWith(list)。\n" +
            "为什么换哈希不改变行为\n" +
            "  List<T>.Contains 与 HashSet<T>.Contains 用**同一个** EqualityComparer<T>.Default\n" +
            "  （两者 comparer 均为 null 时都回落到 Default）⇒ 对任意 T 判定结果相同，不需要\n" +
            "  IntVec3 覆写 Equals/GetHashCode 才能成立。\n" +
            "  列表的三处改动被逐一镜像：建表全量复制、PopFront 删返回值、RemoveAll 用\n" +
            "  IntersectWith(幸存列表) 重建（IntersectWith 的语义就是删掉不在给定序列里的元素，\n" +
            "  而 RemoveAll 之后列表内容恰是幸存者）⇒ 镜像与 List<IntVec3> 任意一步都表示同一集合。\n" +
            "并发面：本模块不使用任何裸静态可变状态。哈希镜像按 List<IntVec3> 实例挂在\n" +
            "  ConditionalWeakTable（弱键 ⇒ 迭代结束随列表回收）。每次调用现建一份，跨枚举不共享。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不**减少外层 while 的迭代次数：弹出一个前沿格、算一个最大矩形、再 RemoveAll\n" +
            "    掉该矩形覆盖的格，这是「枚举出若干互不重叠的最大矩形」这一语义本身。\n" +
            "  · 消除的是每次 Contains 判定的 O(未覆盖格数) 线性扫描。\n" +
            "  · 因此本模块不是「成本降为零」，而是把平方级查杀降为常数级判定。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态判据门\n" +
            "    （该格是否在未覆盖集合内）。\n" +
            "  · 超时熔断：无需超时。判据是一次哈希查询，无挂起状态。\n" +
            "  · 兄弟挂载点不抢共享退避预算：本模块**不持有任何共享退避预算**。\n" +
            "  · 异常路径清理：任何一步抛异常 ⇒ 自我 Block，并把该 List<IntVec3> 的镜像**摘除**\n" +
            "    （此后所有 Contains 退回原版 List.Contains，判定结果不变，只是慢一点），\n" +
            "    绝不在半建镜像状态下继续改变判定。\n" +
            "  · 生效形态限制：仅对 Verse.Region+<EnumerateRectangleCover>d__NN::MoveNext 生效。\n" +
            "  · 锚点命中数不等于期望值（newobj 变 0 或 >1 / Contains 不是恰 2 / PopFront 不是恰 1 /\n" +
            "    RemoveAll 不是恰 1 / 指令条数不再是 130）⇒ Validate 直接 Block 本模块、\n" +
            "    transpiler 原样放行，成本复现（fail-closed）。\n" +
            "R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是「该格是否在未覆盖集合里」，\n" +
            "  与 tick/帧节奏、计数阈值无关，R4 不适用。显式写明「无窗口」，以免下游误套其他模块的\n" +
            "  节奏常量。\n";

        private const int ExpectedMoveNextInstr = 130;
        private const int ExpectedContainsHits = 2;
        private const int ExpectedPopFrontHits = 1;
        private const int ExpectedNewObjHits = 1;
        private const int ExpectedRemoveAllHits = 1;

        private static MethodBase MoveNext;
        private static ConstructorInfo ListCtor;
        private static MethodBase MListContainsVec3;
        private static MethodBase MPopFrontVec3;
        private static MethodBase MRemoveAllVec3;

        private static MethodBase FNewTracked;
        private static MethodBase FSetContains;
        private static MethodBase FPopFront;
        private static MethodBase FRemoveAll;

        // 负对照宿主的实测指令条数（Verse.Region+<get_Cells>d__NN::MoveNext）
        private const int ExpectedNegInstr = 87;

        // 弱键：镜像表随 List<IntVec3> 一起回收，不跨枚举、不跨地图持有
        private static readonly ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>> Mirror =
            new ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>>();

        private static long created, lookups, setHits, popFronts, removeAlls, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（90）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 89;

        // ── 替换体①：建表并同时建哈希镜像 ────────────────────────────────────────
        
        public static List<IntVec3> NewTracked(IEnumerable<IntVec3> src)
        {
            created++;
            List<IntVec3> list = new List<IntVec3>(src);
            try
            {
                HashSet<IntVec3> s = new HashSet<IntVec3>();
                bool duplicate = false;
                foreach (IntVec3 c in list) { if (!s.Add(c)) duplicate = true; }
                Mirror.Remove(list);
                // 检出重复元素即摘除镜像：该列表退回原版线性 Contains，不沿用去重语义
                if (!duplicate) Mirror.Add(list, s);
            }
            catch (Exception e)
            {
                faults++;
                Mirror.Remove(list);              // 建不出镜像 ⇒ Contains 侧退回原版
                Gate.Block(State, "G308.建镜像/" + Gate.Desc(e));
            }
            return list;
        }

        // ── 替换体②：O(1) 成员判定 ──────────────────────────────────────────────
        // 栈型 [List<IntVec3>, IntVec3] -> [bool]，与 List<IntVec3>.Contains 严格等价。
        public static bool SetContains(List<IntVec3> list, IntVec3 item)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            lookups++;
            try
            {
                HashSet<IntVec3> s;
                if (list == null || !Mirror.TryGetValue(list, out s) || s == null)
                    { if (meter) ModuleProbe.Miss(Slot); return list != null && list.Contains(item); }      // fail-closed：退回原版
                bool r = s.Contains(item);
                if (r) { if (meter) ModuleProbe.Hit(Slot); setHits++; }
                else if (meter) ModuleProbe.Miss(Slot);
                return r;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G308.查集合/" + Gate.Desc(e));
                // fail-closed：摘除镜像并退回原版线性 Contains，判定结果必须与原版一致。
                try { if (list != null) Mirror.Remove(list); } catch (Exception ex) { Probe.ReportException(Slot, "G308", ex); }
                try { return list != null && list.Contains(item); } catch (Exception ex) { Probe.ReportException(Slot, "G308", ex); return false; }
            }
        }

        // ── 替换体③：原版 PopFront + 把被弹出的那个元素从镜像里删 ────────────────
        // 栈型 [List<IntVec3>] -> [IntVec3]。PopFront 已实读为 get_Item(0) 后 RemoveAt(0)，
        // 即它返回的就是它删掉的那个元素 ⇒ 删返回值即与列表净变化严格一致。
        public static IntVec3 MirrorPopFront(List<IntVec3> list)
        {
            popFronts++;
            IntVec3 popped = GenCollection.PopFront(list);
            try
            {
                HashSet<IntVec3> s;
                if (list != null && Mirror.TryGetValue(list, out s) && s != null) s.Remove(popped);
            }
            catch (Exception e)
            {
                faults++;
                try { if (list != null) Mirror.Remove(list); } catch (Exception ex) { Probe.ReportException(Slot, "G308", ex); }
                Gate.Block(State, "G308.同步弹出/" + Gate.Desc(e));
            }
            return popped;
        }

        // ── 替换体④：原版 RemoveAll + IntersectWith(幸存列表) 重建镜像 ────────────
        // 栈型 [List<IntVec3>, Predicate<IntVec3>] -> [int]。
        public static int MirrorRemoveAll(List<IntVec3> list, Predicate<IntVec3> match)
        {
            removeAlls++;
            int n = list.RemoveAll(match);
            try
            {
                HashSet<IntVec3> s;
                
                // list 的内容恰好是幸存者 ⇒ 交集即新的未覆盖集合。
                if (list != null && Mirror.TryGetValue(list, out s) && s != null) s.IntersectWith(list);
            }
            catch (Exception e)
            {
                faults++;
                try { if (list != null) Mirror.Remove(list); } catch (Exception ex) { Probe.ReportException(Slot, "G308", ex); }
                Gate.Block(State, "G308.同步移除/" + Gate.Desc(e));
            }
            return n;
        }

        // ── Targets：按嵌套类型名前缀定位编译器生成的迭代器状态机 ────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            MoveNext = ResolveMoveNext();
            if (MoveNext != null) list.Add(MoveNext);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodBase ResolveMoveNext()
        {
            Type host = typeof(Region);
            if (host == null) return null;
            Type[] nested;
            try { nested = host.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) { Probe.ReportException(Slot, "G308", e); return null; }
            if (nested == null) return null;
            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic
                                  | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            for (int i = 0; i < nested.Length; i++)
            {
                Type n = nested[i];
                if (n == null) continue;
                // 只认 <EnumerateRectangleCover>d__NN，序号随编译器版本漂移，故不比较序号
                if (n.Name == null || !n.Name.StartsWith("<EnumerateRectangleCover>d__", StringComparison.Ordinal)) continue;
                MethodBase mn;
                try { mn = n.GetMethod("MoveNext", BF); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); continue; }
                if (mn != null) return mn;
            }
            return null;
        }

        // 泛型 PopFront<T>(List<T>) 的显式解析（AccessTools 在本工程实测解析不到，见 Validate 注释）
        private static MethodBase ResolvePopFront()
        {
            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            MethodInfo[] all;
            try { all = typeof(GenCollection).GetMethods(BF); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); return null; }
            if (all == null) return null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m == null || m.Name != "PopFront") continue;
                if (!m.IsGenericMethodDefinition) continue;
                Type[] ga;
                try { ga = m.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); continue; }
                if (ga.Length != 1) continue;
                ParameterInfo[] ps;
                try { ps = m.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); continue; }
                if (ps.Length != 1) continue;
                // ⚠ 不能写 ps[0].ParameterType != typeof(List<>)：PopFront<T>(List<T>) 的实参类型
                //   是「以本方法类型参数实例化的 List<T>」，与 typeof(List<>)（无约束的未定型 List）
                //   **不是同一个 Type 对象**，直接比会永远不等 ⇒ 恒 continue（这是第一版
                //   ResolvePopFront 恒返回 null 的原因）。比泛型类型定义才对。
                Type pt = ps[0].ParameterType;
                if (pt == null || !pt.IsGenericType || pt.GetGenericTypeDefinition() != typeof(List<>)) continue;
                try { return m.MakeGenericMethod(typeof(IntVec3)); }
                catch (Exception e) { Probe.ReportException(Slot, "G308", e); continue; }
            }
            return null;
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G308要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G308宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            if (AccessTools.Method(typeof(Region), "EnumerateRectangleCover", new Type[0]) == null)
                return "G308原Verse.Region.EnumerateRectangleCover缺失（补丁靶不存在）";

            MoveNext = ResolveMoveNext();
            if (MoveNext == null)
                return "G308找不到 Region+<EnumerateRectangleCover>d__NN 嵌套状态机（迭代器形态漂移）";

            ListCtor = AccessTools.Constructor(typeof(List<IntVec3>), new Type[] { typeof(IEnumerable<IntVec3>) });
            if (ListCtor == null) return "G308原List<IntVec3>(IEnumerable<IntVec3>)缺失（建表锚点不存在）";
            MListContainsVec3 = AccessTools.Method(typeof(List<IntVec3>), "Contains", new Type[] { typeof(IntVec3) });
            if (MListContainsVec3 == null) return "G308原List<IntVec3>.Contains(IntVec3)缺失（查杀锚点不存在）";
            // ⚠ PopFront 是**泛型方法** PopFront<T>(List<T>)。
            //   实测（真实 1.7 程序集）：AccessTools.Method 对这个泛型
            //   方法**两种写法都返回 null**（带 generics 实参的 4 参重载也拿不到）⇒ 若照抄普通实例
            //   方法的写法，Validate 会返回非 null、模块**永不安装**，而静态读代码看不出来。
            //   改用显式 MakeGenericMethod，确定性地得到 IL 里那个已构造方法：
            //     实测结果 = Verse.IntVec3 PopFront[IntVec3](List<Verse.IntVec3>)，
            
            MPopFrontVec3 = ResolvePopFront();
            if (MPopFrontVec3 == null) return "G308原GenCollection.PopFront(List<IntVec3>)缺失（弹出锚点不存在）";
            MRemoveAllVec3 = AccessTools.Method(typeof(List<IntVec3>), "RemoveAll", new Type[] { typeof(Predicate<IntVec3>) });
            if (MRemoveAllVec3 == null) return "G308原List<IntVec3>.RemoveAll(Predicate<IntVec3>)缺失（移除锚点不存在）";

            FNewTracked = AccessTools.Method(typeof(G308), "NewTracked");
            FSetContains = AccessTools.Method(typeof(G308), "SetContains");
            FPopFront = AccessTools.Method(typeof(G308), "MirrorPopFront");
            FRemoveAll = AccessTools.Method(typeof(G308), "MirrorRemoveAll");
            if (FNewTracked == null || FSetContains == null || FPopFront == null || FRemoveAll == null)
                return "G308替换体方法解析失败（本模块自身形状不对）";

            // ★ 指纹：MoveNext 指令条数
            List<G240.Ins> pb; string why;
            if (!TryDecode(MoveNext, out pb, out why)) return "G308原MoveNext IL 解码失败：" + why;
            if (pb.Count != ExpectedMoveNextInstr)
                return "G308原MoveNext 指令条数=" + pb.Count + "，要求" + ExpectedMoveNextInstr;

            int nNewObj = CountNewObj(pb, ListCtor);
            if (nNewObj != ExpectedNewObjHits)
                return "G308原MoveNext 内 List<IntVec3>(IEnumerable<IntVec3>) newobj 命中数=" + nNewObj +
                       "，要求" + ExpectedNewObjHits + "（建表锚点）";
            int nContains = CountCall(pb, MListContainsVec3, OpCodes.Callvirt) + CountCall(pb, MListContainsVec3, OpCodes.Call);
            if (nContains != ExpectedContainsHits)
                return "G308原MoveNext 内 List<IntVec3>.Contains 命中数=" + nContains +
                       "，要求" + ExpectedContainsHits + "（平方级查杀锚点）";
            int nPop = CountCall(pb, MPopFrontVec3, OpCodes.Call) + CountCall(pb, MPopFrontVec3, OpCodes.Callvirt);
            if (nPop != ExpectedPopFrontHits)
                return "G308原MoveNext 内 GenCollection.PopFront 命中数=" + nPop +
                       "，要求" + ExpectedPopFrontHits + "（弹出同步锚点）";
            int nRem = CountCall(pb, MRemoveAllVec3, OpCodes.Callvirt) + CountCall(pb, MRemoveAllVec3, OpCodes.Call);
            if (nRem != ExpectedRemoveAllHits)
                return "G308原MoveNext 内 List<IntVec3>.RemoveAll 命中数=" + nRem +
                       "，要求" + ExpectedRemoveAllHits + "（移除同步锚点）";

            // ★ 负对照①：MoveNext 内 List<IntVec3>.Contains 的 **call**（非虚）必须为 0
            
            int nContainsRd = CountCall(pb, MListContainsVec3, OpCodes.Call);
            if (nContainsRd != 0)
                return "G308负对照失败：MoveNext 内 List<IntVec3>.Contains 的 **call** 命中数=" + nContainsRd +
                       "，要求0（原版是 callvirt ⇒ 证明该计数器能返回 0）";

            // ★ 负对照②：另一个嵌套 MoveNext（Region+<get_Cells>d__NN）内上述 4 个锚点必须全为 0
            //   —— 证明同一套计数器在别的方法上返回 0（分母：全程序集 90,575 个方法体）。
            MethodBase neg = ResolveNegMoveNext();
            if (neg == null) return "G308负对照宿主 Region+<get_Cells>d__NN 未找到";
            List<G240.Ins> nb;
            if (!TryDecode(neg, out nb, out why)) return "G308负对照 get_Cells MoveNext IL 解码失败：" + why;
            if (nb.Count != ExpectedNegInstr)
                return "G308负对照 get_Cells MoveNext 指令条数=" + nb.Count + "，要求" + ExpectedNegInstr;
            int nNeg = CountCall(nb, MListContainsVec3, OpCodes.Callvirt) + CountCall(nb, MListContainsVec3, OpCodes.Call)
                     + CountCall(nb, MPopFrontVec3, OpCodes.Call) + CountCall(nb, MPopFrontVec3, OpCodes.Callvirt)
                     + CountCall(nb, MRemoveAllVec3, OpCodes.Callvirt) + CountCall(nb, MRemoveAllVec3, OpCodes.Call)
                     + CountNewObj(nb, ListCtor);
            if (nNeg != 0)
                return "G308负对照失败：get_Cells MoveNext 内 4 个锚点合计命中数=" + nNeg + "，要求0";

            return null;
        }

        private static MethodBase ResolveNegMoveNext()
        {
            Type host = typeof(Region);
            if (host == null) return null;
            Type[] nested;
            try { nested = host.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) { Probe.ReportException(Slot, "G308", e); return null; }
            if (nested == null) return null;
            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic
                                  | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            for (int i = 0; i < nested.Length; i++)
            {
                Type n = nested[i];
                if (n == null) continue;
                if (n.Name == null || !n.Name.StartsWith("<get_Cells>d__", StringComparison.Ordinal)) continue;
                MethodBase mn;
                try { mn = n.GetMethod("MoveNext", BF); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); continue; }
                if (mn != null) return mn;
            }
            return null;
        }

        // ── Transpiler：4 个锚点整体替换，全部栈型等价，不插入任何指令 ───────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (ListCtor == null || MListContainsVec3 == null || MPopFrontVec3 == null || MRemoveAllVec3 == null) return body;
            if (FNewTracked == null || FSetContains == null || FPopFront == null || FRemoveAll == null) return body;
            try
            {
                int nNewObj = 0, nContains = 0, nPop = 0, nRem = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction c = body[i];
                    if (c.opcode == OpCodes.Newobj && (object)c.operand == (object)ListCtor)
                    {
                        c.opcode = OpCodes.Call; c.operand = FNewTracked; nNewObj++; continue;
                    }
                    if ((c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Call) && (object)c.operand == (object)MListContainsVec3)
                    { IL.Redirect(c, (MethodInfo)FSetContains); nContains++; continue; }
                    if ((c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Call) && (object)c.operand == (object)MPopFrontVec3)
                    { IL.Redirect(c, (MethodInfo)FPopFront); nPop++; continue; }
                    if ((c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Call) && (object)c.operand == (object)MRemoveAllVec3)
                    { IL.Redirect(c, (MethodInfo)FRemoveAll); nRem++; continue; }
                }
                // 任一锚点数不符 ⇒ 原样放行（fail-closed，成本复现）
                if (nNewObj != ExpectedNewObjHits || nContains != ExpectedContainsHits
                    || nPop != ExpectedPopFrontHits || nRem != ExpectedRemoveAllHits)
                {
                    if (State != null)
                        Gate.Block(State, "G308锚点数 newobj=" + nNewObj + " contains=" + nContains
                                          + " popFront=" + nPop + " removeAll=" + nRem);
                    return IL.Copy(instructions);
                }
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G308.改写/" + Gate.Desc(e));
            }
            return IL.Copy(instructions);
        }

        public static void Clear()
        {
            created = lookups = setHits = popFronts = removeAlls = fallbacks = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G308 建表=" + created + "｜O(1)判定次数=" + lookups + "｜判为未覆盖=" + setHits +
                "｜同步弹出=" + popFronts + "｜同步移除=" + removeAlls +
                "｜fail-closed退回线性=" + fallbacks + "｜故障=" + faults +
                "｜MoveNext 指令条数指纹=" + ExpectedMoveNextInstr;
        }

        
        private static int CountNewObj(List<G240.Ins> body, ConstructorInfo want)
        {
            if (body == null || want == null) return -1;
            ParameterInfo[] wp = want.GetParameters();
            string[] pnames = new string[wp.Length];
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                G240.Ins c = body[i];
                if (c.opcode != OpCodes.Newobj) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null) continue;
                if (got.Name != ".ctor") continue;
                if (got.DeclaringType == null || want.DeclaringType == null) continue;
                if (got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != pnames.Length) continue;
                bool same = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != pnames[k]) { same = false; break; }
                if (same) n++;
            }
            return n;
        }

        // ── IL 走步器（与 G240/G274 同一份实现，含事故 #1/#2/#3 的三处设防）──────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;
            t[0x1F] = 2;
            t[0x22] = 5;
            t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G308", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }

        public static string Report()
        {
            return "G308 created=" + created + "lookups=" + lookups + "setHits=" + setHits + "popFronts=" + popFronts + "removeAlls=" + removeAlls + "fallbacks=" + fallbacks + "faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
