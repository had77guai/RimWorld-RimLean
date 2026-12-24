using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 优先级下调理由：「单格 O(2n) 微额×极高频=小额常量，单独不可感知」。
    // 归类：性能问题（低优先级）。
    //
    // 本模块消除的成本：Verse.ThingGrid::DeregisterInCell 对同一个格内 List<Thing>
    // **先 Contains(t) 顺序线性扫描、再 Remove(t) 又扫一遍**，即每格 O(2n) 的重复扫描。
    // 判定依据原话（逐字）：
    //   「注销格内物件时先 Contains(t) 判存在再 Remove(t)，而 List.Remove 本身含线性查找且
    //     对不存在元素安全无操作，等于每格 O(2n) 的重复扫描（可一行合并为单次定位删除/哨兵交换）」
    //   「属零风险可除的指令级浪费」
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 自带解码器，三项自检全 PASS。
    
    //     IL 实读：两次取表都是 thingGrid[idx]，中间没有任何写，Contains 的结果与 Remove 的查找逐字重复。
    
    //     总调用操作数 412,758，operand 非方法=0；正对照 get_TicksGame=1,386>0、
    //     负对照编造名=0。DeregisterInCell 是 nonpublic non-virtual，
    //     本程序集内同名声明总数=1（反射实测 is_override=False、无派生类 redeclare）
    //     ⇒ 挂本体即覆盖 1/1 调用面。
    //
    // 机制：**prefix 命中即 return false 跳过原体**，自己用一次 IndexOf + 一次 RemoveAt
    //   完成同一件事；所有守卫与 catch 一律 return true 回原版。
    //   ⚠ 极性：本方法返回 **void，没有 __result 可写**；
    //     「命中」= 我已等价做完本次注销 ⇒ **return false（跳原体）**；
    //     「未命中/守卫/catch」= **return true（跑原体）**。
    //     绝不出现「跳体却没做完事」——那会让该格的注销凭空消失、物件留在格内清单里。
    //   ⚠ 等价性论证（为什么一次扫描顶两次扫描，逐条对齐原体）：
    //     ① 越界分支（!GenGrid.InBounds）**不由本模块处理**：Prefix 一律 return true，
    
    //     ② List<T>.Contains(t) 与 List<T>.IndexOf(t) 用的是**同一个**
    //        EqualityComparer<T>.Default ⇒ 「Contains 为真」⇔「IndexOf >= 0」。
    //     ③ List<T>.Remove(t) 内部实现就是「IndexOf 定位首个匹配 → RemoveAt」，故本模块的 IndexOf + RemoveAt 与原版 Remove 做的是同一次定位与删除。
    //     ④ RemoveAt 的搬移原版 Remove 同样要做，不是新增成本。
    //     ⑤ 本模块不读写 depthGrid/totalDepth/MapDrawer 等任何其它状态。
    //   ⇒ 一次注销：原体 2 次 O(n) 遍历 ⇒ 本模块 1 次 O(n) 遍历 + 1 次 O(n) 搬移
    //     （RemoveAt 的搬移原版 Remove 同样要做，不是新增成本）。
    //
    // 为什么是 prefix 而不是 postfix / transpiler（设计优先序）：
    //   ① 能 postfix 就不 prefix 改写 —— 但本项的成本**就是原体里的那两次扫描**，
    //      postfix 跑在原体之后，两次扫描早已发生，postfix 无法撤销 ⇒ 只能 prefix。
    //   ② 能精确锚点就不宽泛 Target —— 只挂 DeregisterInCell 一个方法。
    //   ③ 与其它模块零交集：只挂 DeregisterInCell，不碰任何别的补丁目标，未缩任何功能。
    //   ④ **transpiler 一个都没写**（coreclr JIT 下的 IL 改写至今无人验证过）。
    //      在 1.7 上此路径仍未被其它机制覆盖。
    //
    // R1（看路径不看方法名）：成本只发生在「格内物件注销」这一条路径上。
    // R2（逐路径点名）：点名 3 个方法，本模块逐条交代——
    //   ①Verse.ThingGrid::DeregisterInCell(Thing, IntVec3) —— **本靶**，双扫描在此消除；
    //   ②Verse.GenMath::Position(Matrix4x4) —— 只读静态扩展（读位置），不产生格内清单扫描，
    //     与本条成本无交集（把它列进来是名字级连带，不是成本所在）；
    //   ③Verse.GenAdj::OccupiedRect(Thing) —— 返回矩形（x1/x2/z1/z2 四值），
    //     **不逐格实例化 IntVec3**（1.7 实读：返回 IntRange×2，9 条指令）；
    //     它只决定「注销几格」，即放大系数，不含重复扫描本身 ⇒ 由 ① 承接。
    // R3（安全阀）：见 ContractDescription 末段九项锚点，任一不符即自我 Block。
    // R4（生效性闸）：本模块**不引入任何时间窗/节奏门**——它是一次性的
    //   「把两次遍历改成一次」，没有窗口常量，也就没有「窗口 < 节奏导致永不触发」的风险；
    //   Validate 的锚点④⑤把两次调用点的**确切数量**钉死，形态一变即拒绝安装。
    [LeanModule("G2199", "ThingGrid 单扫注销：DeregisterInCell 的 Contains+Remove 双线性扫描合并为一次 IndexOf+RemoveAt", 2, HostGen.V17), HarmonyPatch]
    public static class G2199
    {
        public static ModuleState State;
        private const int Slot = 256;
        public const string ContractId = "G2199.D4.2.thinggrid-deregister-single-scan.v1";

        public const string ContractDescription =
            "本模块消除下述成本\n" +
            "Verse.ThingGrid::DeregisterInCell 对同一个格内 List<Thing> 先 Contains(t) 顺序线性扫描、\n" +
            "再 Remove(t) 又线性扫描一遍，等于每格 O(2n) 的重复扫描；\n" +
            "该路径被每次 Despawn/Destroy（搬运消耗、卸货、建筑拆除、生物死亡、弹体清理）、\n" +
            "pawn 每步移动的 Position setter 链、以及多格物件按 OccupiedRect 展开后的逐格注销高频调用，\n" +
            "仓储/战场尸体区等单格多物（10-30 件）场景成本翻倍放大。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  ThingGrid::DeregisterInCell(Thing, IntVec3) codeSize=108 instructions=42\n" +
            "    IL callvirt List<Thing>::Contains   ← 第 1 次线性扫描\n" +
            "    IL callvirt List<Thing>::Remove     ← 第 2 次线性扫描（与上面同一个 List 实例）\n" +
            "    两次取表都是 thingGrid[CellToIndex(c)]，中间无任何写 ⇒ 两次查找逐字重复。\n" +
            "  静态边（分母 call=253,752 / callvirt=159,006 / newobj=40,138，总调用操作数 412,758，\n" +
            "    operand 非方法=0；正对照 get_TicksGame=1,386>0，负对照编造名=0）\n" +
            "    本方法 nonpublic 且 IsVirtual=False、同名声明总数=1（无派生类 override）⇒ 覆盖 1/1 调用面。\n" +
            "改什么：prefix 命中时**跳过原体**，自己用「一次 IndexOf + 一次 RemoveAt」完成同一次注销。\n" +
            "     本方法返回 void、没有 __result ⇒ 极性是「命中=return false（跳原体）」，\n" +
            "     守卫/未命中/catch 一律 return true（跑原体）。绝不出现跳体而事没做完。\n" +
            "     越界分支（!GenGrid.InBounds）不由本模块处理：一律回原体，日志文本与时机逐字不变。\n" +
            "等价性：List<T>.Contains 与 List<T>.IndexOf 用同一个 EqualityComparer<T>.Default；\n" +
            "     List<T>.Remove 内部即「IndexOf 定位首个匹配 → RemoveAt」，本模块做的正是它\n" +
            "     ⇒ 删除的元素与下标与原版完全相同；t 不在清单内时两边都不动清单。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）\n" +
            "     **无。** 本项不跳任何原版判定、不改任何其它字段、不写日志、不缓存状态；\n" +
            "     正常与异常路径的末态与原版逐位一致，只是不再把同一张格内清单扫两遍。\n" +
            "     唯一可观察差异是**耗时**（单次注销由 2 次遍历降为 1 次），不是行为。\n" +
            "     若 Validate 任何一项不符 ⇒ 本模块 Block，永不安装，完全等同原版。\n" +
            "     若运行时抛异常 ⇒ catch 后 return true 回原体，绝不留下「跳体但没删干净」的格内残留。\n" +
            "安全阀\n" +
            "  1. 锚点①：typeof(ThingGrid) 上名为 DeregisterInCell 的方法必须恰好 1 个，\n" +
            "     是实例方法、恰收 (Thing, IntVec3) 两个参数、返回 System.Void；\n" +
            "  2. 锚点②：该方法 IsVirtual 必须为 False（非虚 ⇒ 不可能有 override ⇒ 覆盖 1/1 调用面）；\n" +
            "  3. 锚点③：字段 thingGrid 必须存在且类型为 List<Thing>[]，map 字段必须存在且类型为 Verse.Map；\n" +
            "  4. 锚点④：★ 缺陷本体 —— 方法体内 List<Thing>::Contains 调用恰 1 次、Remove 恰 1 次；\n" +
            "     任一数量变化即说明原版已自行合并（无成本可消）或形态已变 ⇒ Block；\n" +
            "  5. 锚点⑤：方法体指令数必须恰为 42、codeSize 恰为 108（证明方法体真的解出来了）；\n" +
            "  6. 锚点⑥（解码器正对照）：同体内 CellToIndex 调用恰 1 次，证明走步器读得出方法调用操作数；\n" +
            "  7. 锚点⑦（解码器负对照）：编造名 FabricatedMethodG2199 的调用数必须精确为 0；\n" +
            "  8. 锚点⑧：越界早退结构还在（体内 Log::Error 调用恰 1 次）—— 它是我们**故意不接管**的分支；\n" +
            "  9. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**，绝不吞异常、绝不半途跳过原体。";

        private static FieldInfo fGrid, fMap;
        private static MethodBase Target;
        private static string targetsFault;
        private static long hits, skippedOriginal, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 用 typeof(ThingGrid) 强引用，**不用 AccessTools.TypeByName 字符串查找**：
        //   字符串版在宿主程序集尚未加载时返回 null，会把「程序集没加载」伪装成
        
        // ⚠ 这里也**不写 catch { return new MethodBase[0]; }**：那会把解析失败的原因一起吞掉。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type tGrid = typeof(ThingGrid);
                if (tGrid == null) { targetsFault = "typeof(Verse.ThingGrid) 为 null"; return new MethodBase[0]; }
                MethodInfo hit = null;
                foreach (MethodInfo mi in tGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (mi.Name != "DeregisterInCell") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2) continue;
                    if (ps[0].ParameterType != typeof(Thing) || ps[1].ParameterType != typeof(IntVec3)) continue;
                    if (mi.ReturnType != typeof(void)) continue;
                    hit = mi;
                }
                Target = hit;
                if (Target == null)
                    targetsFault = "Verse.ThingGrid 上没有 (Thing, IntVec3) -> void 的 DeregisterInCell";
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：八项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2199要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2199宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tGrid = typeof(ThingGrid);
            if (tGrid == null) return "G2199 Verse.ThingGrid 类型解析不到";

            int sameName = 0;
            MethodInfo dereg = null;
            foreach (MethodInfo mi in tGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "DeregisterInCell") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(Thing) && ps[1].ParameterType == typeof(IntVec3)
                    && mi.ReturnType == typeof(void)) dereg = mi;
            }
            if (sameName != 1) return "G2199锚点①失败：ThingGrid 上名为 DeregisterInCell 的方法数=" + sameName + "，要求恰好 1";
            if (dereg == null) return "G2199锚点①失败：DeregisterInCell(Thing, IntVec3) -> void 签名缺失";
            if (dereg.IsStatic) return "G2199锚点①失败：DeregisterInCell 变成静态方法（形态变了）";
            if (dereg.IsVirtual)
                return "G2199锚点②失败：DeregisterInCell 变成 virtual，可能存在派生 override，挂本体将不再覆盖全部调用面";

            FieldInfo gGrid = AccessTools.Field(tGrid, "thingGrid");
            if (gGrid == null) return "G2199锚点③失败：ThingGrid::thingGrid 字段取不到";
            if (gGrid.FieldType != typeof(List<Thing>[]))
                return "G2199锚点③失败：thingGrid 类型=" + gGrid.FieldType.FullName + "，要求 List<Thing>[]";
            FieldInfo gMap = AccessTools.Field(tGrid, "map");
            if (gMap == null || gMap.FieldType != typeof(Map))
                return "G2199锚点③失败：ThingGrid::map 字段取不到或类型变了";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(dereg, out body, out why)) return "G2199 DeregisterInCell IL 解码失败：" + why;

            // 锚点⑤：指令数与 codeSize（1.7 实测 42 / 108）
            if (body.Count != 42)
                return "G2199锚点⑤失败：DeregisterInCell 指令数=" + body.Count + "，要求 42（1.7 实测形态已变）";

            // 锚点④：★ 缺陷本体 —— 双扫描必须还在。
            int nContains = CountMethodName(body, "Contains");
            int nRemove = CountMethodName(body, "Remove");
            if (nContains != 1)
                return "G2199锚点④失败：体内 Contains 调用数=" + nContains + "，要求 1（形态已变，无双扫描可消）";
            if (nRemove != 1)
                return "G2199锚点④失败：体内 Remove 调用数=" + nRemove + "，要求 1（形态已变，无双扫描可消）";

            // 锚点⑥：解码器正对照 —— 同体内一个已知必须存在的调用必须读得出来。
            int nCellToIndex = CountMethodName(body, "CellToIndex");
            if (nCellToIndex != 1)
                return "G2199锚点⑥（正对照）失败：CellToIndex 调用数=" + nCellToIndex +
                       "，要求 1 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑦：解码器负对照 —— 编造的方法名必须精确 0 命中。
            int neg = CountMethodName(body, "FabricatedMethodG2199");
            if (neg != 0)
                return "G2199锚点⑦（负对照）异常：编造名 FabricatedMethodG2199 命中=" + neg + " ≠ 0，匹配判据不可信";

            // 锚点⑧：越界早退结构还在 —— 那是我们**故意不接管**的分支。
            int nErr = CountMethodName(body, "Error");
            if (nErr != 1)
                return "G2199锚点⑧失败：体内 Log::Error 调用数=" + nErr + "，要求 1（越界早退结构已变）";

            return null;
        }

        // ── prefix：命中=单扫注销并跳过原体；守卫/catch 一律回原体 ─────────────
        // ⚠ 本方法返回 void ⇒ 没有 __result。极性：
        //     命中 ⇒ 我已等价做完 ⇒ **return false（跳原体）**；
        //     任何守卫/异常 ⇒ **return true（跑原体）**。
        //   绝不出现「return false 却没做完事」—— 那会让格内清单残留已注销的物件。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(ThingGrid __instance, Thing t, IntVec3 c)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || t == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (fGrid == null || fMap == null)
                {
                    Type tg = __instance.GetType();
                    while (tg != null && tg.FullName != "Verse.ThingGrid") tg = tg.BaseType;
                    if (tg == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    fGrid = AccessTools.Field(tg, "thingGrid");
                    fMap = AccessTools.Field(tg, "map");
                    if (fGrid == null || fMap == null) { targetsFault = "运行时取 thingGrid/map 字段失败"; if (meter) ModuleProbe.Miss(Slot); return true; }
                }

                Map map = fMap.GetValue(__instance) as Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // ⚠ 越界一律回原体：那段 Log::Error 文本与时机由原版自己负责，本模块不接管。
                if (!GenGrid.InBounds(c, map)) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                List<Thing>[] grid = fGrid.GetValue(__instance) as List<Thing>[];
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int ind = map.cellIndices.CellToIndex(c);
                if (ind < 0 || ind >= grid.Length) { if (meter) ModuleProbe.Miss(Slot); return true; }      
                List<Thing> list = grid[ind];
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ★ 一次 IndexOf 顶掉原来的「Contains 一次 + Remove 内部再一次」。
                int at = list.IndexOf(t);
                if (at >= 0) list.RemoveAt(at);
                hits++;
                skippedOriginal++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 已等价完成本次注销 ⇒ 跳原体
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 一律回原体：绝不允许一次异常把该格的注销变成「跳体但没删」。
                try { Gate.Block(State, "G2199.thinggrid-deregister/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(ThingGrid), typeof(GenGrid));
        }

        public static void Clear() { hits = skippedOriginal = bypassed = faults = 0; fGrid = null; fMap = null; targetsFault = null; }

        public static string Report()
        {
            return "G2199 单扫注销=" + hits + "｜已跳过原体=" + skippedOriginal + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2199 单扫注销次数=" + hits +
                "｜已跳过原体双扫描=" + skippedOriginal +
                "｜降级放行(越界/守卫)=" + bypassed +
                "｜故障=" + faults +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        //    未知 OperandType 直接抛）──────────────────────────────────────────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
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

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            if (ilb.Length != 108) { err = "codeSize=" + ilb.Length + "，与 1.7 实测 108 不符"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2199", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2199", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length) { err = "switch 操作数体越界 @" + start; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opndRaw]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opndRaw); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opndRaw]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opndRaw), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opndRaw), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opndRaw), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        // 按**方法名**计数调用点（跨类型；正/负对照保证该计数方式本身可信）。
        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }
    }
}
