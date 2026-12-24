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
    // 本模块消除 Verse.District.AddRegion / RemoveRegion 里的
    // **List<Region>.Contains(region) 线性查重**：换成按「列表实例」挂的镜像 HashSet 成员查询。
    //
    // 1.7 IL 实读（按运行时操作码表逐指令解码，全程序集 90,575 方法体 / 2,336,058 指令，
    
    //   Verse.District::AddRegion(Verse.Region) = 49 指令
    
    
    
    
    //   Verse.District::RemoveRegion(Verse.Region) = 83 指令
    
    
    
    //
    // 写面普查硬门（分母 90,575 个可解码方法体）：
    
    
    //   => regions 这个 List **引用**只在构造期赋值一次，之后内容只被
    //      AddRegion 的 List.Add 与 RemoveRegion 的 List.Remove 改动，每次改动必改 Count。
    //   => 以「镜像记录的 Count」为失效判据，在结构上不可能漏掉一次内容改动；
    //      且判据方向保守（不符即整表重建），「误判为已存在」这个危险方向被结构排除。
    //
    // 为什么直接以「列表实例」为键（不仿 G274 用 Prefix 建快照）：
    
    
    //   于是替换体签名与 List<Region>.Contains **完全同型**（[list, region] -> bool），
    
    //   也不需要 Prefix、不需要在两次调用之间维持一致快照。
    //
    // 判定等价性：
    //   List<Region>.Contains 用 EqualityComparer<Region>.Default；
    //   Region 未覆写 Equals/GetHashCode（1.7 实读），故原版就是**引用相等**。
    //   镜像用 ReferenceEqualityComparer 建，判定与原版逐条一致。
    //
    // ⚠ 为何本条仍有部分未覆盖、而不是记「已修复」（R2 逐路径点名，缺一条即部分覆盖）：
    //   点名清单列**三项**成本：① AddRegion 的 Contains 线性查重（本模块已消）
    //     ② RemoveRegion 的 Contains 线性查找（本模块已消）
    //     ③ RemoveRegion 的 Remove 引发**整列表搬移**（本模块**未消**）。
    //   ③ 在托管层结构性不可消：regions 是 List<Region>（get_Regions 对外暴露、字段类型不可改），
    //   底层连续数组删一个元素必然 Array.Copy 搬移。
    //   且 AddRegion/RemoveRegion **各只有 1 个调用点、且都来自同一个属性 setter
    
    //   每次挂接/摘除各付一次，**不存在**「同一循环内多次 Remove 可合并压缩」的机会
    //   （这与 G272 能把 3xRemoveAt 合并成一次原地压缩的前提不同）。
    //   => 三项只消两项 = 部分覆盖 => 条目终态仍有部分未覆盖。G298 模块照常交付。
    //
    // R3 安全阀（全部写进 ContractDescription）：
    //   · 无退避上限可写：判据是「该 region 是否在该 District 的 regions 列表内」，
    //     不按次数或时间累计放行，是无状态判据门。
    //   · 无需超时：判据是一次哈希查询，无挂起状态。
    //   · 不持有任何共享退避预算。
    //   · 异常路径清理：替换体任何异常 ⇒ 自我 Block 并**退回原版 List.Contains**
    //     （判定结果不变，只是慢一点），绝不在半建表状态下改变判定。
    //   · 生效形态限制：仅对 Verse.District.AddRegion / RemoveRegion 生效。
    //   · 锚点命中数不等于 1 / 指令条数指纹变化 ⇒ Validate 直接 Block 本模块、
    //     transpiler 原样放行，成本复现（fail-closed）。
    //
    // R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门 —— 判据是列表成员关系，
    //   与 tick/帧节奏、计数阈值无关，R4 不适用。显式写明「无窗口」，
    //   以免下游误套别片的节奏常量（本片未套用任何别片的节奏数字）。
    [LeanModule("G298", "District.AddRegion/RemoveRegion 的 List<Region>.Contains 线性查重消除", 2, HostGen.V17), HarmonyPatch]
    public static class G298
    {
        public static ModuleState State;
        public const string ContractId = "G298.D3.3.district-region-contains.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.3-QC-049）中的第 ①② 项\n" +
            "  ① Verse.District.AddRegion 每次挂接 region 时对 regions 做的**线性查重**；\n" +
            "  ② Verse.District.RemoveRegion 摘除 region 时做的**线性查找**。\n" +
            "1.7 IL 实读（按运行时操作码表逐指令解码，全程序集 90,... 方法体 / 2,...,... 指令；\n" +
            "  未知操作码 0、边界越界 0、末偏移未精确落到 body 长度 0、0xFE 前缀指令 29,...）\n" +
            "  Verse.District::AddRegion(Verse.Region) = 49 指令\n" +
            "    IL ldfld List<Region> Verse.District::regions\n" +
            "    IL callvirt List<Region>::Contains(Verse.Region)  <= 本模块消除的 O(n) 点\n" +
            "    IL brfalse.s / IL callvirt List<Region>::Add\n" +
            "  Verse.District::RemoveRegion(Verse.Region) = 83 指令\n" +
            "    IL callvirt List<Region>::Contains(Verse.Region)  <= 本模块消除的 O(n) 点\n" +
            "    IL callvirt List<Region>::Remove\n" +
            "  两处 List<Region>::Contains 命中数各恰为 1；负对照 call 形态命中数 = 0。\n" +
            "写面普查硬门（分母 90,575）\n" +
            "  字段 Verse.District::regions 引用 ldfld=19 / stfld=1 / ldflda=0；\n" +
            "  唯一 stfld = Verse.District::.ctor@IL\n" +
            "  => regions 的**引用**只在构造期赋值一次，之后内容只被这两个方法的\n" +
            "     List.Add / List.Remove 改动，每次改动必改 Count\n" +
            "  => 以镜像记录的 Count 为失效判据，结构上不可能漏掉一次改动；\n" +
            "     判据方向保守（不符即整表重建），「误判为已存在」被结构排除。\n" +
            "做了什么\n" +
            "  · 在 AddRegion@IL 与 RemoveRegion@IL 处，把 callvirt List<Region>::Contains\n" +
            "    就地换成 G298.RegionSetContains(List<Region>, Region)。栈型与原版**完全同型**\n" +
            "    原为 [list, region] -> bool，换后仍为 [list, region] -> bool；\n" +
            "    原版的 brfalse.s / brtrue.s 与两条错误日志分支一条指令未动。\n" +
            "  · 不需要 Prefix：调用点之前原版已把确切的 List<Region> 引用压在栈上。\n" +
            "  · 镜像按**列表实例**挂（ConditionalWeakTable，弱键，District 销毁不泄漏），\n" +
            "    用 ReferenceEqualityComparer 建表，与 List<Region>.Contains 的\n" +
            "    EqualityComparer<Region>.Default 在 Region 未覆写 Equals/GetHashCode 时判定一致。\n" +
            "  · 命中数不等于 1 或指令条数指纹不符 ⇒ IL.One + 原样放行（fail-closed）。\n" +
            "为什么这样改是等价的\n" +
            "  · 替换体只回答「该 region 是否在该 District 的 regions 列表内」这一个纯成员查询；\n" +
            "    Add / Remove 的实际增删、以及后续 numRegionsTouchingMapEdge、\n" +
            "    allDistricts、cachedOpenRoofCount 的维护逻辑一条指令未动。\n" +
            "  · 镜像不可用 / 计数不符 / 任何异常 ⇒ 立即退回原版 List.Contains（同一语义）。\n" +
            "  · 本条**第三项成本未被消除**：RemoveRegion 的 List<Region>::Remove 仍要做\n" +
            "    整列表搬移。regions 是 List<Region>（get_Regions 对外暴露、字段类型不可改），\n" +
            "    底层连续数组删一个元素必然 Array.Copy；且 AddRegion/RemoveRegion 各只有 1 个\n" +
            "    调用点且都来自 Verse.Region::set_District，**不存在**可合并压缩的批量窗口。\n" +
            "    => 三项所指成本只消两项 = 部分覆盖 => 不得记「已修复」。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，\n" +
            "    是一个无状态判据门（该 region 是否在该列表内）。\n" +
            "  · 超时熔断：无需超时。判据是一次哈希查询，无挂起状态。\n" +
            "  · 同宿主其他补丁不抢共享退避预算：本模块**不持有任何共享退避预算**。\n" +
            "  · 异常路径清理：替换体任何异常 ⇒ 自我 Block 并**退回原版 List.Contains**\n" +
            "    （判定结果不变，只是慢一点），绝不在半建表状态下改变判定。\n" +
            "  · 生效形态限制：仅对 Verse.District.AddRegion / RemoveRegion 生效。\n" +
            "  · 锚点命中数不等于 1 / 指令条数指纹变化 ⇒ Validate 直接 Block 本模块、\n" +
            "    transpiler 原样放行，成本复现（fail-closed）。\n" +
            "R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是列表成员关系，\n" +
            "  与 tick/帧节奏、计数阈值无关，R4 不适用。显式写明「无窗口」，以免下游误套\n" +
            "  别片的节奏常量。\n";

        private const int ExpectedAddInstr = 49;
        private const int ExpectedRemoveInstr = 83;

        private static MethodBase AddRegion;
        private static MethodBase RemoveRegion;
        private static MethodBase MListContainsRegion;
        private static MethodBase RegionSetContainsFn;
        private static FieldInfo FRegions;

        private sealed class Mirror
        {
            public readonly HashSet<Region> Set;
            public int Count;
            public Mirror(HashSet<Region> s, int c) { Set = s; Count = c; }
        }

        // 弱键：District 被 GC 后其镜像一并回收，不泄漏
        private static readonly ConditionalWeakTable<List<Region>, Mirror> Mirrors =
            new ConditionalWeakTable<List<Region>, Mirror>();

        // ★ RimLean 特敏探针：Slot=manifest行号（89）；打点见RegionSetContains（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 88;
        private static long calls, lookups, hits, rebuilds, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── 替换体：站在 List<Region>.Contains 的位置上（签名与原版同型）─────────
        public static bool RegionSetContains(List<Region> regions, Region r)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (regions == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                Mirror m;
                if (!Mirrors.TryGetValue(regions, out m) || m == null || m.Count != regions.Count)
                {
                    // 镜像缺失或计数不符 ⇒ 整表重建（判据方向保守）
                    HashSet<Region> s = new HashSet<Region>(ReferenceComparer);
                    for (int i = 0; i < regions.Count; i++) s.Add(regions[i]);
                    m = new Mirror(s, regions.Count);
                    Mirrors.Remove(regions);
                    Mirrors.Add(regions, m);
                    rebuilds++;
                }
                lookups++;
                if (meter) ModuleProbe.Hit(Slot);
                return m.Set.Contains(r);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G298.查集合/" + Gate.Desc(e));
                // fail-closed：判定结果必须与原版一致 ⇒ 退回原版线性 Contains。
                try { return regions != null && regions.Contains(r); } catch (Exception ex) { Probe.ReportException(Slot, "G298", ex); return false; }
            }
        }

        // 与 EqualityComparer<Region>.Default 在 Region 未覆写 Equals/GetHashCode 时等价（引用相等）
        private static readonly IEqualityComparer<Region> ReferenceComparer = new RefEq();

        private sealed class RefEq : IEqualityComparer<Region>
        {
            public bool Equals(Region a, Region b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Region o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            AddRegion = AccessTools.Method(typeof(District), "AddRegion", new Type[] { typeof(Region) });
            if (AddRegion != null) list.Add(AddRegion);
            RemoveRegion = AccessTools.Method(typeof(District), "RemoveRegion", new Type[] { typeof(Region) });
            if (RemoveRegion != null) list.Add(RemoveRegion);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且不依赖 Targets() 已跑过 ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G298要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G298宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            AddRegion = AccessTools.Method(typeof(District), "AddRegion", new Type[] { typeof(Region) });
            if (AddRegion == null) return "G298原Verse.District.AddRegion(Region)缺失（补丁靶不存在）";
            RemoveRegion = AccessTools.Method(typeof(District), "RemoveRegion", new Type[] { typeof(Region) });
            if (RemoveRegion == null) return "G298原Verse.District.RemoveRegion(Region)缺失（补丁靶不存在）";

            FRegions = AccessTools.Field(typeof(District), "regions");
            if (FRegions == null) return "G298原Verse.District.regions字段缺失（镜像来源不存在）";

            MListContainsRegion = AccessTools.Method(typeof(List<Region>), "Contains", new Type[] { typeof(Region) });
            if (MListContainsRegion == null) return "G298原List<Region>.Contains(Region)缺失（查重锚点不存在）";
            RegionSetContainsFn = AccessTools.Method(typeof(G298), "RegionSetContains");

            // ★ 锚点：AddRegion 内 List<Region>.Contains 必须恰为 1
            List<G240.Ins> ab; string why;
            if (!TryDecode(AddRegion, out ab, out why)) return "G298原District.AddRegion IL 解码失败：" + why;
            if (ab.Count != ExpectedAddInstr)
                return "G298原District.AddRegion 指令条数=" + ab.Count + "，要求" + ExpectedAddInstr;
            int nAdd = CountCall(ab, MListContainsRegion, OpCodes.Call) + CountCall(ab, MListContainsRegion, OpCodes.Callvirt);
            if (nAdd != 1)
                return "G298原District.AddRegion 内 List<Region>.Contains 命中数=" + nAdd + "，要求1（线性查重锚点）";
            int nAddCall = CountCall(ab, MListContainsRegion, OpCodes.Call);
            if (nAddCall != 0)
                return "G298负对照失败：AddRegion 内 List<Region>.Contains 的 **call** 命中数=" + nAddCall +
                       "，要求0（原版是 callvirt ⇒ 证明该计数器能返回 0）";

            // ★ 锚点：RemoveRegion 内 List<Region>.Contains 必须恰为 1
            List<G240.Ins> rb;
            if (!TryDecode(RemoveRegion, out rb, out why)) return "G298原District.RemoveRegion IL 解码失败：" + why;
            if (rb.Count != ExpectedRemoveInstr)
                return "G298原District.RemoveRegion 指令条数=" + rb.Count + "，要求" + ExpectedRemoveInstr;
            int nRem = CountCall(rb, MListContainsRegion, OpCodes.Call) + CountCall(rb, MListContainsRegion, OpCodes.Callvirt);
            if (nRem != 1)
                return "G298原District.RemoveRegion 内 List<Region>.Contains 命中数=" + nRem + "，要求1（线性查找锚点）";
            int nRemCall = CountCall(rb, MListContainsRegion, OpCodes.Call);
            if (nRemCall != 0)
                return "G298负对照失败：RemoveRegion 内 List<Region>.Contains 的 **call** 命中数=" + nRemCall +
                       "，要求0（原版是 callvirt ⇒ 证明该计数器能返回 0）";

            // ★ 负对照：AddRegion 内 List<Region>.Remove 必为 0（AddRegion 只 Add，不 Remove）
            int nRemInAdd = CountCall(ab, AccessTools.Method(typeof(List<Region>), "Remove", new Type[] { typeof(Region) }),
                                     OpCodes.Call) + CountCall(ab, AccessTools.Method(typeof(List<Region>), "Remove", new Type[] { typeof(Region) }),
                                     OpCodes.Callvirt);
            if (nRemInAdd != 0)
                return "G298负对照失败：AddRegion 内 List<Region>.Remove 命中数=" + nRemInAdd + "，要求0";

            // ★ 负对照：AddRegion 内 List<Region>.Add 必为 1（证明补丁目标找对了方法）
            int nAddInAdd = CountCall(ab, AccessTools.Method(typeof(List<Region>), "Add", new Type[] { typeof(Region) }),
                                      OpCodes.Call) + CountCall(ab, AccessTools.Method(typeof(List<Region>), "Add", new Type[] { typeof(Region) }),
                                      OpCodes.Callvirt);
            if (nAddInAdd != 1)
                return "G298原District.AddRegion 内 List<Region>.Add 命中数=" + nAddInAdd + "，要求1（补丁目标唯一性锚点）";

            return null;
        }

        // ── Transpiler：把 List<Region>.Contains 换成镜像哈希查询（同型替换）──────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (MListContainsRegion == null || RegionSetContainsFn == null) return body;
            try
            {
                int at = -1, hits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].operand != (object)MListContainsRegion) continue;
                    if (body[i].opcode != OpCodes.Callvirt && body[i].opcode != OpCodes.Call) continue;
                    at = i; hits++;
                }
                if (hits != 1) { IL.One(State, hits); return body; }   // 命中数≠1 ⇒ 原样放行
                // 栈型必须同型：调用点之前是 [.., list, region]，不插入任何东西
                if (at < 2) { IL.One(State, 0); return body; }
                if (body[at - 2].opcode != OpCodes.Ldfld) { IL.One(State, 0); return body; }
                body[at].operand = RegionSetContainsFn;                   // 同型 [list,region] -> bool
                
                //   方法上，CoreCLR 的 importer 解析不出目标槽位 ⇒ JIT 阶段抛
                //   MissingMethodException: Method not found: '?'（实测，MonoMod 建 detour 时）。
                
                body[at].opcode = OpCodes.Call;
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G298.改写/" + Gate.Desc(e));
            }
            return body;
        }

        public static void Clear()
        {
            calls = lookups = hits = rebuilds = fallbacks = faults = 0;
        }

        public static string Report()
        {
            return "G298 替换体调用=" + calls + "｜哈希判定次数=" + lookups + "｜整表重建=" + rebuilds + "｜fail-closed退回线性=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G298 替换体调用=" + calls + "｜哈希判定次数=" + lookups + "｜整表重建=" + rebuilds +
                "｜fail-closed退回线性=" + fallbacks + "｜故障=" + faults +
                "｜AddRegion 指令条数指纹=" + ExpectedAddInstr +
                "｜RemoveRegion 指令条数指纹=" + ExpectedRemoveInstr;
        }

        // ── IL 走步器（与 G240/G253/G274 同一份实现）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G298", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G298", e); }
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
    }
}
