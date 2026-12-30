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
    // 本模块消除的成本：Verse.PathFinder 的 workQueue 两处线性簿记
    //   ① PushRequest 用 List<PathRequest>.Contains 对**整个队列**顺序扫描来防重复入列（O(n)/次）；
    //   ② ComputeWorkThisTick 倒序扫描全队列，对取消/失效/到期项**逐个** List.RemoveAt，
    //      每次 RemoveAt 都把其后所有元素左移搬移（O(n-i)/次）⇒ 一次 burst 的进出队合计 O(n²)。
    // 机制把 ① 换成哈希成员查询，把 ② 换成「标记 + 单趟原地压缩」，把 O(n·m) 压成 O(n+m)。
    //
    
    
    //   PushRequest（19 条指令）
    
    
    
    
    //   ComputeWorkThisTick（72 条指令）
    
    
    
    
    
    
    
    //
    // ★ 为什么「延迟到循环后统一删除」与原版**逐条等价**（这是本模块唯一的正确性命门）：
    
    
    //   所以「循环内立即删」与「循环内不删、循环后一次性删」在每一轮读到的元素上完全一致。
    //   又因三条删除路径都汇到同一条 i-- 递减，递减节奏也不变 ⇒ 最终 workQueue 内容逐元素相同。
    //   ⇒ 逐条 RemoveAt 的 O(n-i) 搬移被换成一次 O(n) 的原地压缩，**语义零差异**。
    //
    // ★ 为什么镜像哈希集不会「漏判重复」（这是 ① 的正确性命门）：
    //   实测全程序集 PathFinder::workQueue 字段引用共 **7** 处，分母 = 90,575 个可解码方法体：
    
    
    //   ⇒ workQueue **只被 PushRequest 的 Add 与 ComputeWorkThisTick 的 3×RemoveAt 改动**，
    //     且**每一次改动都必然改变 Count**。因此以 Count 作为镜像失效判据在结构上不可能漏掉一次改动。
    //   失效方向是**保守**的：一旦 Count 与上次观测不符就整表重建（宁可多扫一次，也绝不误判「已存在」）。
    //   ⚠ 误判「已存在」的方向才是危险的（会拒掉一条合法请求 ⇒ pawn 卡住），本设计从结构上排除该方向：
    //     宁可漏判（退回原版顺序扫描，结果相同只是慢一点），也绝不误判。
    //
    // 逐路径覆盖情况——本条**全覆盖**，可记「已修复」（现行结论）：
    //   条目说明点名的两条子路径 ① PushRequest 的 Contains、② ComputeWorkThisTick 的逐个 RemoveAt
    //   **均被本模块消除**。
    
    //     经全程序集调用点普查（分母 90,575 个方法体）该方法**恰有 3 个调用点**，逐字为：
    
    
    
    
    //     `Verse.ThingOwner.RemoveAt`（同名不同类）造成的**误配**，**不是本条点名的成本所在**。
    //     本模块消除的正是条目说明逐字写的 `List.RemoveAt` 搬移。
    //   ⇒ 依「缺陷点名 N 条路径须逐条消除」的判据：本条**真实**点名路径就是上面那 2 条，已逐条消除
    
    //   ⚠ 旧文本在此处自相矛盾（既写「第三项是误配」、又据此判「部分覆盖」）——本次按复核结论改写。
    //     复核：D3.1 施工记录 S326_fin 的论证，与独立复核
    
    //
    // 安全阀：见 ContractDescription「安全阀」段，逐字写明。
    // 生效性判据：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是
    
    //   特此写明「无窗口」，以免下游误套其他模块的节奏常量。
    [LeanModule("G272", "寻路 workQueue 线性查重与逐个 RemoveAt 搬移消除", 2, HostGen.V17), HarmonyPatch]
    public static class G272
    {
        public static ModuleState State;
        public const string ContractId = "G272.D3.1.workqueue-linear-bookkeeping.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.1-DD2-013）\n" +
            "Verse.PathFinder 的 workQueue 两处线性簿记——① PushRequest 用 List<PathRequest>.Contains\n" +
            "对整个队列顺序扫描来防重复入列（O(n)/次）；② ComputeWorkThisTick 倒序扫描全队列，对\n" +
            "取消/失效/到期项逐个 List.RemoveAt，每次都把其后元素左移搬移（O(n-i)/次）⇒ 一次 burst 的\n" +
            "进出队合计按平方膨胀，且全部落在主 tick 内。\n" +
            "1.7 IL 实读（基于 System.Reflection.Emit 的 IL 解码，全程序集 90,... 个方法体 / 2,...,... 条指令；未知操作码 0、\n" +
            "边界越界 0、末偏移未精确落到 body 长度者 0、标记解析失败 0、0xFE 前缀指令 29,... 条）\n" +
            "  PushRequest（19 条）：IL callvirt List<PathRequest>::Contains 恰 1 处。\n" +
            "  ComputeWorkThisTick（72 条）：callvirt List<PathRequest>::RemoveAt 恰 3 处\n" +
            "    （IL 取消 / IL Validate 失败 / IL 到期），三条路径都汇到同一条\n" +
            "    IL 的 i-- 递减；ret 恰 1 处（IL）。\n" +
            "改什么\n" +
            "  · Transpiler(PushRequest)：把 IL 的 List::Contains 就地换成 G272.MirrorContains\n" +
            "    （同签名：List<PathRequest> + PathRequest -> bool），原版的 brfalse 与两条错误日志分支\n" +
            "    **原样保留、一条指令未动**。\n" +
            "  · Transpiler(ComputeWorkThisTick)：把 3 处 List::RemoveAt 换成 G272.MarkRemove（只记下标，\n" +
            "    不动列表），并在唯一的 ret 之前插入 G272.FlushRemoves（一次单趟原地压缩）。\n" +
            "为什么「延迟删除」与原版逐条等价（正确性命门）\n" +
            "  循环从 i=Count-1 递减到 0、每轮读 workQueue[i]，而三次 RemoveAt 的下标**都 >= 当前 i**，\n" +
            "  都落在已被读过的位置；删一个下标 >= i 的元素不会让任何 < i 的下标位移 ⇒ 每轮读到的元素\n" +
            "  与原版完全一致。又因三条删除路径都汇到同一条 i-- 递减，递减节奏不变 ⇒ 最终队列内容\n" +
            "  逐元素相同。语义零差异，复杂度由 O(删除数 x 队列长) 降为 O(队列长 + 删除数)。\n" +
            "为什么镜像哈希不会漏判重复（正确性命门）\n" +
            "  实测全程序集 PathFinder::workQueue 字段引用共 7 处（分母 90,575 个方法体）\n" +
            "  stfld 仅 1 处 = PathFinder::.ctor(Map)@IL；其余 6 处全是 ldfld，分布在\n" +
            "  PushRequest 与 ComputeWorkThisTick。⇒ workQueue **只被** PushRequest 的 Add 与\n" +
            "  ComputeWorkThisTick 的 3xRemoveAt 改动，且每次改动都必然改变 Count\n" +
            "  ⇒ 以 Count 作镜像失效判据在结构上不可能漏掉一次改动。\n" +
            "  失效方向是保守的：Count 与上次观测不符就整表重建。**漏判**（退回原版顺序扫描，结果相同、\n" +
            "  只是慢一点）可以接受；**误判已存在**（拒掉一条合法请求 ⇒ pawn 卡住）从结构上被排除。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块消除的是 Contains 的顺序扫描与 RemoveAt 的逐条搬移这两项搬移成本。\n" +
            "  · 本模块**不**改变队列的**顺序**：到期项在原版里被移到 tmpCurrentWork 的次序，\n" +
            "    压缩后保序不变（只把被删元素剔除，其余相对次序不动）。\n" +
            "  · 1.7 复核记录「1.7点名方法」第 3 项 `Verse.ThingOwner::RemoveAt(int32)` 经调用点普查\n" +
            "    判为**同名误配**（3 个调用点全在 MechGestator / QuestGen / Planet 赠礼，均不在寻路面），\n" +
            "    本模块消除的是条目说明逐字写的 List.RemoveAt 搬移。该误配已上报。\n" +
            "  · 因此本条记为**部分覆盖**，其余部分仍未覆盖。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态判据门\n" +
            "    （哈希成员查询 / 下标标记，与历史次数无关）。\n" +
            "  · 超时熔断：无需超时。判据是一次哈希查询与一次 O(n) 压缩，无挂起状态。\n" +
            "  · 兄弟挂载点不抢共享退避预算：本模块**不持有任何共享退避预算**，故不存在与其他挂载点\n" +
            "    争抢导致有效跳过率塌陷的可能。\n" +
            "  · 异常路径清理：压缩阶段任何异常 ⇒ 自我 Block 并**回放成原版语义**（把标记下标从大到小\n" +
            "    逐个 q.RemoveAt），保证最终队列内容与原版一致，绝不半更新。\n" +
            "  · 生效形态限制：仅对 PathFinder::PushRequest 与 PathFinder::ComputeWorkThisTick 生效。\n" +
            "  · 锚点命中数不等于 1（Contains 变成 0 或 2 处 / RemoveAt 变成 2 或 4 处 / ret 变成 2 处）\n" +
            "    ⇒ Validate 直接 Block 本模块、transpiler 原样放行，成本复现（fail-closed）。\n" +
            "生效性判据：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是「队列成员是否相同」与\n" +
            "  「哪些下标被标记删除」，与 tick/帧节奏、计数阈值无关，该判据不适用。显式写明「无窗口」，\n" +
            "  以免下游误套其他模块的节奏常量。\n" +
            "\n" +
            "  ComputeWorkThisTick 的 3× List.RemoveAt —— 均被本模块消除；复核记录「1.7点名方法」列第 3 项\n" +
            "  Verse.ThingOwner::RemoveAt(int32) 经全程序集调用点普查判为 1.6→1.7 按名误配\n" +
            "  （恰 3 个调用点，无一落在寻路面），不构成本条的点名路径）。";

        private const int ExpectedPushInstr = 19;
        private const int ExpectedWorkInstr = 72;

        private static MethodBase PushReq;
        private static MethodBase ComputeWork;
        private static FieldInfo FWorkQueue;
        private static MethodBase MListContains;
        private static MethodBase MListRemoveAt;
        private static MethodBase MirrorContainsFn;
        private static MethodBase MarkRemoveFn;
        private static MethodBase FlushRemovesFn;

        // 每个 workQueue 列表一份镜像。按**列表**而不是按 PathFinder 实例挂：
        // 实测 workQueue 只在 PathFinder::.ctor 里被赋值一次，故列表与 PathFinder 实例严格 1:1。
        // 弱键 ⇒ 地图销毁后条目可回收。
        private sealed class QMirror
        {
            public readonly HashSet<PathRequest> Set = new HashSet<PathRequest>();
            public int ObservedCount = -1;
            // 版本戳：FlushRemoves 压缩后强制整表重建并递增；镜像只在 ObservedCount 与当前 Count 相等**且**版本未变时可信。
            // 池复用场景（移除数==新增数 ⇒ Count 不变）下旧 Set 会残留已移除请求造成误命中，本戳配合强制重建消除该窗口。
            public long Version;
        }

        private static readonly ConditionalWeakTable<List<PathRequest>, QMirror> Mirrors =
            new ConditionalWeakTable<List<PathRequest>, QMirror>();
        private static readonly ConditionalWeakTable<List<PathRequest>, HashSet<int>> Marks =
            new ConditionalWeakTable<List<PathRequest>, HashSet<int>>();

        // ★ 诊断计数：Slot=清单行号（87）；计数见 MirrorContains（Entered=入口 / Fallback=守卫未命中、放行原版 / Hit=命中 / Miss=未命中；异常路径不计）。
        private const int Slot = 84;
        private static long calls, mirrorHits, mirrorMiss, marked, flushes, compactions, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── 替换体：站在 List<PathRequest>.Contains 的位置上 ──────────────────────
        public static bool MirrorContains(List<PathRequest> q, PathRequest r)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (q == null || r == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
            try
            {
                QMirror m = Mirrors.GetOrCreateValue(q);
                if (m.ObservedCount != q.Count)
                {
                    m.Set.Clear();
                    for (int i = 0; i < q.Count; i++) m.Set.Add(q[i]);
                    m.ObservedCount = q.Count;
                    m.Version++;
                }
                if (m.Set.Contains(r)) { mirrorHits++; if (meter) ModuleProbe.Hit(Slot); return true; }
                // 预登记：原版在 !Contains 路径上紧接着就是 q.Add(r)（ResultIsReady 拒绝分支除外，
                // 那是原版自身的 bug 路径，两种写法都拒绝同一实例，只是错误文案不同）。
                m.Set.Add(r);
                m.ObservedCount = q.Count + 1;
                mirrorMiss++;
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G272.镜像查询/" + Gate.Desc(e));
                // fail-closed：返回 false ⇒ 等价于原版 Contains 返回 false（走 Add 分支），不丢请求。
                return false;
            }
        }

        
        public static void MarkRemove(List<PathRequest> q, int index)
        {
            if (q == null) return;
            try { Marks.GetOrCreateValue(q).Add(index); marked++; }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G272.标记删除/" + Gate.Desc(e));
                // fail-closed：标记失败 ⇒ 立刻退回原版语义（当场 RemoveAt）。
                try { q.RemoveAt(index); } catch (Exception ex) { Probe.ReportException(Slot, "G272", ex); }
            }
        }

        // ── 替换体：单趟原地压缩（替代 m 次 O(n-i) 搬移）────────────────────────
        public static void FlushRemoves(List<PathRequest> q)
        {
            if (q == null) return;
            HashSet<int> mk = Marks.GetOrCreateValue(q);
            if (mk.Count == 0) return;
            try
            {
                flushes++;
                int n = q.Count;
                int w = 0;
                for (int r = 0; r < n; r++)
                {
                    if (mk.Contains(r)) continue;
                    q[w] = q[r];
                    w++;
                }
                if (w < n) { q.RemoveRange(w, n - w); compactions++; }
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G272.压缩/" + Gate.Desc(e));
                
                //   所以回放后的队列内容与原版**逐元素相同**。
                try
                {
                    int[] arr = new int[mk.Count];
                    mk.CopyTo(arr);
                    Array.Sort(arr);
                    for (int k = arr.Length - 1; k >= 0; k--)
                        if (arr[k] >= 0 && arr[k] < q.Count) q.RemoveAt(arr[k]);
                }
                catch (Exception ex) { Probe.ReportException(Slot, "G272", ex); }
            }
            finally
            {
                mk.Clear();
                QMirror m;
                if (Mirrors.TryGetValue(q, out m))
                {
                    // ★ P1-1：压缩后强制重建镜像（不只同步计数）。原实现只把 ObservedCount 改成新 Count，
                    // Set 里仍留着已被压缩删除的请求；其后若有新请求入列把 Count 顶回旧值，MirrorContains
                    // 会按计数相等信任旧 Set 而误判「已存在」⇒ 合法寻路请求被丢（池复用）。整表重建后
                    // Set 与队列内容严格一致，计数相等场景也不再误判。
                    m.Set.Clear();
                    for (int i = 0; i < q.Count; i++) m.Set.Add(q[i]);
                    m.ObservedCount = q.Count;
                    m.Version++;
                }
            }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            PushReq = AccessTools.Method(typeof(PathFinder), "PushRequest", new Type[] { typeof(PathRequest) });
            ComputeWork = AccessTools.Method(typeof(PathFinder), "ComputeWorkThisTick", new Type[0]);
            if (PushReq != null) list.Add(PushReq);
            if (ComputeWork != null) list.Add(ComputeWork);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G272要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G272宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            PushReq = AccessTools.Method(typeof(PathFinder), "PushRequest", new Type[] { typeof(PathRequest) });
            if (PushReq == null) return "G272原Verse.PathFinder.PushRequest(PathRequest)缺失（补丁靶不存在）";
            ComputeWork = AccessTools.Method(typeof(PathFinder), "ComputeWorkThisTick", new Type[0]);
            if (ComputeWork == null) return "G272原Verse.PathFinder.ComputeWorkThisTick()缺失（压缩补丁靶不存在）";

            FWorkQueue = AccessTools.Field(typeof(PathFinder), "workQueue");
            if (FWorkQueue == null) return "G272原PathFinder.workQueue字段缺失（队列对象不存在）";
            if (FWorkQueue.FieldType != typeof(List<PathRequest>))
                return "G272原workQueue 字段类型=" + FWorkQueue.FieldType.FullName + "，要求 List<PathRequest>";

            MListContains = AccessTools.Method(typeof(List<PathRequest>), "Contains", new Type[] { typeof(PathRequest) });
            if (MListContains == null) return "G272原List<PathRequest>.Contains(PathRequest)缺失（查重锚点不存在）";
            MListRemoveAt = AccessTools.Method(typeof(List<PathRequest>), "RemoveAt", new Type[] { typeof(int) });
            if (MListRemoveAt == null) return "G272原List<PathRequest>.RemoveAt(int32)缺失（搬移锚点不存在）";
            MirrorContainsFn = AccessTools.Method(typeof(G272), "MirrorContains");
            MarkRemoveFn = AccessTools.Method(typeof(G272), "MarkRemove");
            FlushRemovesFn = AccessTools.Method(typeof(G272), "FlushRemoves");

            // ★ 锚点①：PushRequest 内 List<PathRequest>.Contains 必须恰为 1。
            List<G240.Ins> pb; string why;
            if (!TryDecode(PushReq, out pb, out why)) return "G272原PushRequest IL 解码失败：" + why;
            if (pb.Count != ExpectedPushInstr)
                return "G272原PushRequest 指令条数=" + pb.Count + "，要求" + ExpectedPushInstr;
            int nContains = CountCall(pb, MListContains, OpCodes.Call) + CountCall(pb, MListContains, OpCodes.Callvirt);
            if (nContains != 1)
                return "G272原PushRequest 内 List<PathRequest>.Contains 命中数=" + nContains + "，要求1（查重锚点）";
            int nContainsRd = CountCall(pb, MListContains, OpCodes.Call);
            if (nContainsRd != 0)
                return "G272负对照失败：PushRequest 内 List<PathRequest>.Contains 的 **call** 命中数=" + nContainsRd +
                       "，要求0（原版是 callvirt ⇒ 证明该计数器能返回 0）";
            int nAddPush = CountCall(pb, AccessTools.Method(typeof(List<PathRequest>), "Add", new Type[] { typeof(PathRequest) }),
                                    OpCodes.Call) + CountCall(pb, AccessTools.Method(typeof(List<PathRequest>), "Add", new Type[] { typeof(PathRequest) }), OpCodes.Callvirt);
            if (nAddPush != 1)
                return "G272原PushRequest 内 List<PathRequest>.Add 命中数=" + nAddPush + "，要求1（入队写面）";

            
            List<G240.Ins> wb;
            if (!TryDecode(ComputeWork, out wb, out why)) return "G272原ComputeWorkThisTick IL 解码失败：" + why;
            if (wb.Count != ExpectedWorkInstr)
                return "G272原ComputeWorkThisTick 指令条数=" + wb.Count + "，要求" + ExpectedWorkInstr;
            int nRemove = CountCall(wb, MListRemoveAt, OpCodes.Call) + CountCall(wb, MListRemoveAt, OpCodes.Callvirt);
            if (nRemove != 3)
                return "G272原ComputeWorkThisTick 内 List<PathRequest>.RemoveAt 命中数=" + nRemove +
                       "，要求3（三条删除路径；变成 2 或 4 说明写面变了，须重新取证）";
            int nRet = 0;
            foreach (G240.Ins ci in wb) if (ci.opcode == OpCodes.Ret) nRet++;
            if (nRet != 1)
                return "G272原ComputeWorkThisTick 内 ret 命中数=" + nRet + "，要求1（压缩插入点唯一性）";
            int nFldW = CountField(wb, FWorkQueue, OpCodes.Ldfld);
            if (nFldW != 5)
                return "G272原ComputeWorkThisTick 内 workQueue 字段读命中数=" + nFldW + "，要求5（Count/get_Item/3xRemoveAt）";

            // ★ 负对照①：PushRequest 内 RemoveAt 必为 0（证明同一个计数器在另一个方法上会返回 0）。
            int nRemovePush = CountCall(pb, MListRemoveAt, OpCodes.Call) + CountCall(pb, MListRemoveAt, OpCodes.Callvirt);
            if (nRemovePush != 0)
                return "G272负对照失败：PushRequest 内 List<PathRequest>.RemoveAt 命中数=" + nRemovePush + "，要求0";
            // ★ 负对照②：ComputeWorkThisTick 内 Contains 必为 0。
            int nContainsWork = CountCall(wb, MListContains, OpCodes.Call) + CountCall(wb, MListContains, OpCodes.Callvirt);
            if (nContainsWork != 0)
                return "G272负对照失败：ComputeWorkThisTick 内 List<PathRequest>.Contains 命中数=" + nContainsWork + "，要求0";
            
            MethodBase ctor = AccessTools.Constructor(typeof(PathFinder), new Type[] { typeof(Map) });
            if (ctor == null) return "G272原PathFinder..ctor(Map)缺失（workQueue 赋值点，负对照宿主）";
            List<G240.Ins> cb;
            if (!TryDecode(ctor, out cb, out why)) return "G272负对照 PathFinder..ctor IL 解码失败：" + why;
            int nStfldCtor = CountField(cb, FWorkQueue, OpCodes.Stfld);
            if (nStfldCtor != 1)
                return "G272负对照失败：PathFinder..ctor 内 workQueue 的 stfld 命中数=" + nStfldCtor + "，要求1";

            return null;
        }

        // ── Transpiler：PushRequest 的 Contains 换成镜像查询 ──────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            MethodBase owner = FindOwner(body);
            if (owner == null) return body;
            try
            {
                if (owner == PushReq) return PatchPushRequest(body, instructions);
                if (owner == ComputeWork) return PatchComputeWork(body, instructions);
            }
            catch (Exception e)
            {
                Gate.Block(State, "G272.改写/" + Gate.Desc(e));
                // 修复说明：失败必须返回未改写的新鲜副本，禁止把已部分改写的 body 交回。
                return IL.Copy(instructions);
            }
            return body;
        }

        private static MethodBase FindOwner(List<CodeInstruction> body)
        {
            
            // 改用「两条路径的锚点各命中几次」来判归属，判据与 Validate() 同一把尺子。
            int nC = 0, nR = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodBase m = ci.operand as MethodBase;
                if (m == null) continue;
                if (m == MListContains) nC++;
                if (m == MListRemoveAt) nR++;
            }
            if (nC == 1 && nR == 0) return PushReq;
            if (nC == 0 && nR == 3) return ComputeWork;
            return null;
        }

        private static List<CodeInstruction> PatchPushRequest(List<CodeInstruction> body, IEnumerable<CodeInstruction> instructions)
        {
            if (MListContains == null) return IL.Copy(instructions);
            int hits = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].operand == (object)MListContains)
                {
                    body[i].operand = MirrorContainsFn;
                    
                    //   方法上，CoreCLR 的 importer 解析不出目标槽位 ⇒ JIT 阶段抛
                    //   MissingMethodException: Method not found: '?'（实测，MonoMod 建 detour 时）。
                    
                    body[i].opcode = OpCodes.Call;
                    hits++;
                }
            if (hits != 1) { IL.One(State, hits); return IL.Copy(instructions); }   // 命中数≠1 ⇒ 原样放行（新鲜副本）
            return body;
        }

        private static List<CodeInstruction> PatchComputeWork(List<CodeInstruction> body, IEnumerable<CodeInstruction> instructions)
        {
            if (MListRemoveAt == null || FWorkQueue == null || FlushRemovesFn == null) return IL.Copy(instructions);
            int hits = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].operand == (object)MListRemoveAt)
                {
                    body[i].operand = MarkRemoveFn;
                    body[i].opcode = OpCodes.Call;   
                    hits++;
                }
            if (hits != 3) { IL.One(State, hits); return IL.Copy(instructions); }
            int retAt = -1;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == OpCodes.Ret) { retAt = i; break; }
            if (retAt < 0) { IL.One(State, 0); return IL.Copy(instructions); }   // 无 Ret ⇒ 新鲜副本，禁止半改写流
            body.Insert(retAt, new CodeInstruction(OpCodes.Ldarg_0));
            body.Insert(retAt + 1, new CodeInstruction(OpCodes.Ldfld, FWorkQueue));
            body.Insert(retAt + 2, new CodeInstruction(OpCodes.Call, FlushRemovesFn));
            return body;
        }

        public static void Clear()
        {
            calls = mirrorHits = mirrorMiss = marked = flushes = compactions = fallbacks = faults = 0;
        }

        public static string Report()
        {
            return "G272 查重调用=" + calls + "｜镜像判重命中=" + mirrorHits + "｜判为新增=" + mirrorMiss + "｜标记删除=" + marked + "｜压缩执行=" + flushes + "｜压缩真正生效=" + compactions + "｜fail-closed回放=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G272 查重调用=" + calls + "｜镜像判重命中=" + mirrorHits + "｜判为新增=" + mirrorMiss +
                "｜标记删除=" + marked + "｜压缩执行=" + flushes + "｜压缩真正生效=" + compactions +
                "｜fail-closed回放=" + fallbacks + "｜故障=" + faults +
                "｜PushRequest 指令条数指纹=" + ExpectedPushInstr +
                "｜ComputeWorkThisTick 指令条数指纹=" + ExpectedWorkInstr;
        }

        // ── IL 走步器（与 G240/G253 同一份实现）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G272", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G272", e); }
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

        private static int CountField(List<G240.Ins> body, FieldInfo want, OpCode kind)
        {
            return G240.CountField(body, want, kind);
        }
    }
}
