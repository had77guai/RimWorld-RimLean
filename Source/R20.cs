using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // 四元组回退列（每个挂载点一行；宿主 DLL = Assembly-CSharp.dll，哈希常量见 Core.cs 的宿主指纹常量）：
    // Verse.PathFinder｜FindPathNow｜R20.Prefix（原地把 new PathRequest[1] 换成主核私有单槽）｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.PathFinder｜FindPathNow｜R20.Transpiler｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.PathFinder｜FindPathNow｜R20.Finalizer（D0 类别6 修复：由 R20.Postfix 改名而来，回退按 owner Unpatch 不按名）｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.PathFinderMapData｜GatherData｜（只读观察面，不 patch；列入 Watches 做依赖审计）｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // ⚠ 本文件只有 R20 一个模块：原同文件的 R21（GatherData 的 Enumerable.Any → Count!=0）
    //   已迁到同目录的 R21.cs（一模块一独占文件）。
    // ── 与 G252 同宿主、不同 IL 段（冲突合并时实读裁定，2026-12-15）────────────
    // G252 在同一方法 FindPathNow(6 参) 上用转译器把唯一一条 call JobHandle::Complete 同宽替换。
    
    
    // ⇒ 任一方先改写都不破坏另一方的锚点（索引会变，但模式匹配不看索引）。
    // 各自 fail-open 守卫独立：本模块锚点不符即原样返回并 Block，G252 命中数≠1 时 IL.One 同样 Block 放行。
    // 故本项无需改动逻辑。
    [LeanModule("R20", "主核私有单请求槽", 2, HostGen.V17), HarmonyPatch]
    public static class R20
    {
        public static ModuleState State;
        public const string ContractId = "R20.A0.main-core-private-request-slot.v1";
        public const string ContractDescription = "改什么：原版即时寻路每调一次 FindPathNow 现场新建装 1 个请求的数组（DCS182871），本模块换成主核私有可重用单槽，只填同一条请求再交给原版 GatherData；单槽容量恒为 1，用完即标为占用直到原调用返回。\n好处：理论上减少这条即时路径上每调用一次的一小块托管分配。\n代价：收益待测，本机没有实测数字；若原分配量本就极小或原路已被运行时消除，收益为 0。保持默认关，开启属于实验。\n安全网：槽只在主线程且本模块运行时启用；重入、槽已在用、槽被原路保留、次数或容量不符、任何异常，全部走原版 new 数组；GatherData 读到的是同一条请求且枚举顺序不变，返回后立刻标记为释放，不给第二次调用看见同一个槽。";

        // 单槽容量。原版 DCS182871 是 new PathRequest[1] { pathRequest }，长度恒为 1。
        public const int SlotLength = 1;

        // 主核私有槽。只有主核写它（借出前填 request、归还后置空）。
        // 它会被 GatherData 内的 Parallel.ForEach 工作核并发读取（DCS183659/183673），
        // 但那段时间主核被 Parallel.ForEach 挡住、不写槽，工作核也只读不写，且全部实现都不保留该实参
        // （DCS184431/184549/184632/184692/184737/184846/184987/185011/185065/185115/185156 逐一核过）。
        // 因此窗口内是「多核只读、单核独占写」，不存在读写同时发生。
        // ★ B3-A：原名 `Slot` 与计量轴的 `const int Slot` 撞名（CS0102），改名。纯机械重命名，无行为变化。
        private static readonly PathRequest[] RequestSlot = new PathRequest[SlotLength];
        private static bool slotInUse;

        // 借出计数。FindPathNow 每调一次只允许借出一次，返回时归还一次。
        // 计数不归零即说明原路保留了引用或归还路径没执行（异常已由 Finalizer 收口），下一调用走原分配，且本模块自停。
        private static int leasesOut;

        private static long calls, leases, reused, originalAllocs, faults, reentries, retained, renewals;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(PathFinder), "FindPathNow",
                    new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(TraverseParms),
                            typeof(PathFinderCostTuning?), typeof(PathEndMode),
                            typeof(PathRequest.IPathGridCustomizer) }) };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // GatherData 是本模块改动的实际消费者（DCS183635）。它不挂补丁，但列入依赖审计：
        // 一旦第三方 Mod 对它挂了有写效果的补丁，G0 会让本模块自动停用，而不是继续把私有槽递进去。
        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(PathFinderMapData), "GatherData", new[] { typeof(IEnumerable<PathRequest>) }) };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R20要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R20游戏二进制版本未认证";
            MethodBase target = Targets()[0];
            if (target == null) return "R20原FindPathNow签名缺失";
            if (AccessTools.Method(typeof(PathFinderMapData), "GatherData", new[] { typeof(IEnumerable<PathRequest>) }) == null)
                return "R20原GatherData签名缺失";
            MethodBody body = target.GetMethodBody();
            if (body == null) return "R20原FindPathNow方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || CountSingleRequestArray(il) != 1) return "R20原单请求数组锚点未唯一命中";
            return null;
        }

        
        // 全方法内必须恰好出现一次，否则不证明「这条路径现场新建了长度 1 的请求数组」，Validate 直接 Block。
        private static int CountSingleRequestArray(byte[] il)
        {
            int count = 0;
            for (int i = 0; i + 1 < il.Length; i++)
                if (il[i] == 0x17 && il[i + 1] == 0x8d) count++;
            return count;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 46（R20），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   ⚠ `Rent` / `Return` **不单独插桩**：它们只在 RentSlot / Finalizer 内部被调用，
        //   在里面打点会把同一次分配计两次（`Return` 更是从 Finalizer 内部调的）。
        private const int Slot = 46;

        // 借出主核私有单槽。返回 null 表示本次仍走原版 new 数组——这是本模块唯一的失败方向，
        // 且失败路径与原版完全同形（现场新建长度 1 的数组），不改语义。
        public static PathRequest[] Rent(PathRequest request)
        {
            calls++;
            if (request == null) { originalAllocs++; return null; }
            if (!Gate.CanUse(State)) { originalAllocs++; return null; }
            int revision = Gate.ContractRevision;
            try
            {
                // 重入保护：FindPathNow 内若再进 FindPathNow，或上一次借出尚未归还，
                // 都不能把同一个槽递进去——两个使用者同时看见同一份内容即串数据。
                if (slotInUse || leasesOut != 0 || !Current(revision))
                {
                    if (slotInUse || leasesOut != 0) reentries++;
                    originalAllocs++;
                    State.Misses++;
                    return null;
                }
                slotInUse = true;
                leasesOut++;
                leases++;
                reused++;
                State.Hits++;
                RequestSlot[0] = request;
                return RequestSlot;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "R20.槽借出/" + Gate.Desc(e));
                return null;
            }
        }

        // 归还。必须在同一次 FindPathNow 返回时调用；借出计数不归零说明原路保留了引用。
        // 释放路径不依赖 Gate 状态：借出后模块被停用/阻塞，槽位与在借计数仍须照常回收，避免静态槽永久占用。
        public static void Return(PathRequest[] slot)
        {
            try
            {
                if (!ReferenceEquals(slot, RequestSlot)) return;
                RequestSlot[0] = null;
                slotInUse = false;
                if (leasesOut > 0) leasesOut--;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "R20.槽归还/" + Gate.Desc(e));
            }
        }

        // 被 Transpiler 替换掉原 newarr PathRequest 的那一点调用。
        // 调用点位于 GatherData 实参处（DCS182871），栈上此时已有请求引用。
        public static PathRequest[] RentSlot(PathRequest request)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            PathRequest[] rented = Rent(request);
            if (rented != null) { if (meter) ModuleProbe.Hit(Slot); return rented; }
            if (meter) ModuleProbe.Miss(Slot);   // 私有槽不可借 ⇒ 只能现场新建（本模块的未命中面）
            // 与原版同形：现场新建长度 1 的数组，装同一条请求。
            renewals++;
            return new PathRequest[SlotLength] { request };
        }

        [HarmonyPrefix]
        public static void Prefix()
        {
            // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 46（R20），从 ModuleProbe.Manifest[] 顺序实数得出。
            //   三个执行路径：替换体 RentSlot（转译挂上）+ Prefix / Finalizer 这一对（账目核对与归还）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                // 入口先核对借用账目。上一次调用若没归还（原路保留了引用），
                // 本次必须走原分配且不复用私有槽；账目不平就记一次并自停。
                if (leasesOut != 0)
                {
                    retained++;
                    Gate.Block(State, "R20.借用账目不平/原路保留了槽引用");
                }
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "R20.入口账目核对/" + Gate.Desc(e));
            }
        }

        // D0 类别6 修复（原 Postfix 挂载点）：宿主 FindPathNow 抛异常时 Harmony 不执行
        //   Postfix，槽借账（slotInUse/leasesOut）悬置不归零，下一调用 Prefix 才检出并 Block 本模块。
        //   改为 Finalizer 后正常/异常两路都执行一次：成功路径与旧 Postfix 逐字同义（guard、Hit、
        //   Return 归还、异常 Block 全不动）；异常路径只做借账回落并原样重抛 __exception（不吞、不改类型）。
        //   异常路径直接清槽位而不走 Return：与 Return 内核同形（置空、slotInUse=false、leasesOut--），
        //   不 Block（宿主异常非本模块故障）；Return 释放路径本身已不受 Gate 状态影响，正常路径无条件归还。
        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__exception != null)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                try
                {
                    if (slotInUse)
                    {
                        RequestSlot[0] = null;
                        slotInUse = false;
                        if (leasesOut > 0) leasesOut--;
                    }
                }
                catch (Exception e) { Probe.ReportException(Slot, "R20", e); faults++; }
                return __exception;
            }
            if (Gate.CanUse(State)) { if (meter) ModuleProbe.Hit(Slot); } else { if (meter) ModuleProbe.Fallback(Slot); }
            try
            {
                if (slotInUse) Return(RequestSlot);
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "R20.出口归还/" + Gate.Desc(e));
            }
            return null;
        }

        public static void Clear()
        {
            // 关闭协议：先排空使用者（本模块只有主核一个使用者，且槽内容已置空），
            // 停止归还新池（slotInUse=false 后 Rent 仍可工作，但 Gate 已置 Active=false 使 CanUse 为假），
            // 让在用借用自然完成再释放（不 Dispose 任何原版对象、不清空还被引用的对象）。
            RequestSlot[0] = null;
            slotInUse = false;
            leasesOut = 0;
            calls = 0; leases = 0; reused = 0; originalAllocs = 0; faults = 0; reentries = 0; retained = 0; renewals = 0;
        }

        public static string Report()
        {
            return "R20 调用=" + calls + "｜借出=" + leases + "｜复用=" + reused + "｜走原分配=" + originalAllocs + "｜重入=" + reentries + "｜原路保留=" + retained + "｜在借=" + leasesOut + "｜新建=" + renewals + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R20 调用=" + calls + "｜借出=" + leases + "｜复用=" + reused +
                "｜走原分配=" + originalAllocs + "｜重入=" + reentries +
                "｜原路保留=" + retained + "｜在借=" + leasesOut + "｜新建=" + renewals + "｜故障=" + faults;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                int hits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction c = body[i];
                    if (i == 0 || c.opcode != OpCodes.Newarr) continue;
                    if (!ReferenceEquals(c.operand, typeof(PathRequest))) continue;
                    
                    // 先整体核过再动手，形状不符一处就不替换，交给后面 IL.One 报数并让 Gate 挂起本模块。
                    if (i + 5 >= body.Count) continue;
                    if (body[i - 1].opcode != OpCodes.Ldc_I4_1) continue;
                    if (body[i + 1].opcode != OpCodes.Dup) continue;
                    if (body[i + 2].opcode != OpCodes.Ldc_I4_0) continue;
                    if (!LoadsLocal(body[i + 3])) continue;
                    if (!StoresElement(body[i + 4])) continue;
                    
                    CodeInstruction loadRequest = body[i + 3];
                    int at = i - 1;
                    int removeCount = 6; 
                    body.RemoveRange(at, removeCount);
                    
                    body.Insert(at, new CodeInstruction(OpCodes.Call,
                        AccessTools.Method(typeof(R20), nameof(RentSlot))));
                    body.Insert(at, loadRequest);
                    hits++;
                    break;
                }
                // fail-closed：IL.One 在命中数≠1 时内部已 Gate.Block；这里原样返回宿主指令体，
                // 不再抛异常（打补丁期抛异常会让整个模块装不上，与本工程的 fail-closed 约定相反）。
                if (!IL.One(State, hits)) return instructions;
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "R20.转译/" + Gate.Desc(e));
                return instructions;
            }
        }

        
        private static bool LoadsLocal(CodeInstruction c)
        {
            if (c.opcode == OpCodes.Ldloc || c.opcode == OpCodes.Ldloc_S) return true;
            string name = c.opcode.Name;
            return name != null && name.StartsWith("ldloc.", StringComparison.OrdinalIgnoreCase);
        }

        private static bool StoresElement(CodeInstruction c)
        {
            string name = c.opcode.Name;
            return name != null && name.StartsWith("stelem", StringComparison.OrdinalIgnoreCase);
        }
    }
}
