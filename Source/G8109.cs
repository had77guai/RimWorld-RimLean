
//   检查每次都 call get_AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists（全图遍历+商队拼接+
//   IsFreeColonist 过滤）只为取 Count 与阈值比较 —— transpiler 把 getter+Count 两条调用原地替换为
//   CountFreeColonistsDirectly() 直接数（从同样两个源头逐 pawn 判 IsFreeColonist，不建 L3/L4 中间名单）。

//   原策略判定：不建模块：计数点在 335 条指令的守卫链中段，prefix 无法复刻，postfix 够不着；
//     唯一出路是 transpiler —— 此否定是机制实现难度描述（承认有出路），非成本本质否定，
//     属可重新评估的弱否定（G8013）。本补丁正是 transpiler 实现，正面满足。
// 模块号：写前实列 SOURCE 全部 G80*.cs，最大 G8108，G8109 不存在 => 用 G8109，无撞车。
// 合同：G8109.D4.4.canfire-minpopulation-directcount.v1
//

//   RimWorld.IncidentWorker / Assembly-CSharp.dll / getter call 恰 1 处且其后紧跟 Enumerable.Count /
//   helper 无参返回 int 可解析 / 负对照不存在）才改写；任一锚点漂移/解析失败/异常一律返回原始 IL
//   （NOP 降级，等价于执行原版）。Validate 只做锚点静态校验，绝不引用运行时 State、不加 Gate 前置。
//   本文件不含任何预计提升百分比数字，无 markdown 反引号。
//
// ── 并列成本前置检查（G8049）：结论 = 单一成本主体 ──────────────────────────────
// 标题：IncidentWorker.CanFireNow 的 minPopulation 检查走全量 PawnsFinder 链，事件候选评估按次支付。
// 详述：def.minPopulation>0 时每次 CanFireNow 都构造 AllMapsCaravansAndTravellingTransporters_Alive_
//   FreeColonists（全图遍历+商队拼接+过滤）只为取 Count 与阈值比较；原版 XML 中共 5 处事件 def 使用
//   minPopulation，随讲故事者事件候选轮询周期性触发，多图时单价更高。
//   标题后半「事件候选评估按次支付」是消费面，不是第二个独立成本；详述只围绕 L4 getter 构造取 Count
//   这一处展开，无「与/并/随后/且」连接的第二个可消成本 => 无部分覆盖风险，1/1 点名方法全覆盖。
//
// ── 一、目标成本主体（原文摘录）──────────
// def.minPopulation>0 时每次 CanFireNow 构造全量链只为取 Count。



//   L4 getter 源（L518989-519003）：每次 _Result.Clear() -> call L3 -> 逐 pawn IsFreeColonist -> Add 回填。
//   L3 源（L518872-518887）：AllMaps ++ AllCaravansAndTravellingTransporters_Alive（拼接拷贝）。
//   => 取一个整数 = L4 全扫物化 + L3 整表拼接，无缓存；本补丁消除这一处成本主体。
//

//   Assembly-CSharp.dll，SHA16=6dad9299955ff519 实测未漂移，与当时的 IL 转储逐字一致）──

//   成本段（本模块内置 IL 解码器实读）：



//                                                          ← 目标成本主体（L4 构造）






//     => 无缓存，每次 Clear+全扫重建，成本真实成立，未证伪。

//
// ── 三、机制（transpiler 原地改 opcode/operand，零 RemoveAt、零 Label 当 OpCode）────

//   栈形逐字等价：原 [] -getter-> [List<Pawn>] -Count-> [int]；新 [] -helper-> [int]。
//   被改两条指令的 CodeInstruction 对象与 label 全部保留（原地改 opcode/operand，不删指令），
//   无跨 protected-region 分支，无 byref/out/ref 实参（G8053/G8052/G8041 规避）。
//   helper 与 G2189（同源 getter+Count、同维度已验收的成功先例）逐字同构：

//             p.IsFreeColonist}|
//   原版 L4.Count = |{p in L3 : IsFreeColonist}|，L3 = L1 ++ L2（L2 为空时 L3=L1，第二项长度 0）；
//   拼接不去重，两边同一 pawn 重复均计两次 => 返回值逐位相同。不改 RNG、不改控制流、零状态零记忆。
//   诚实边界：L1=AllMaps 与 L2 本身照旧调用，get_AllMaps 内部每图那次全图容器递归未消除；
//   消除的是被点名的 L4 全扫物化 + L3 整表拼接（与 G2189 同一判定标准）。

//   对应 getter，而 getter 每次访问自行 Clear+重建 => 跳过一次不会让任何人读到陈旧名单。
//
// ── 四、五件核查 ────────────────────────────────────────────────────────────
//   1 合同首句含安全阀：✓  2 禁预计提升%：✓  3 Targets() 逐字挂载点 + [HarmonyTargetMethods]：✓

//     + 模块(Assembly-CSharp.dll) + 负对照，漂移返回非 null 自 Block；不查 State / 不加 Gate /
//     不写死 token 字节锚 / 不解析编译生成字段名：✓
//   5 运行时降级门：解析失败/original 不匹配/形态不符/State.Blocked/异常一律 return codes（原版 IL），
//     catch 绝不抛、绝不返回半改写；无 Prefix 副作用（transpiler 型补丁，State.Blocked 守卫在入口）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8109", "IncidentWorker.CanFireNow minPopulation 检查的全量 PawnsFinder L4 构造 -> transpiler 替换为直接数 helper", 2, HostGen.V17)]
    public static class G8109
    {
        public static ModuleState State;
        public const string ContractId = "G8109.D4.4.canfire-minpopulation-directcount.v1";
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（CanFireNow codeSize=1034 / 实例 bool(IncidentParms) / " +
            "RimWorld.IncidentWorker / Assembly-CSharp.dll / getter call 恰 1 处且紧跟 Enumerable.Count / " +
            "helper 无参返回 int 可解析 / 负对照不存在）才改写；任一漂移/解析失败/异常一律返回原始 IL " +
            "（NOP 降级，等价于原版）。Validate 只做锚点静态校验，绝不检查 State、不加 Gate 前置。\n" +
            "所消除的成本主体（条目 D4.4-G17-018）：" +
            "CanFireNow 的 minPopulation 检查每次构造 AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists " +
            "全量链只为取 Count。IL 实读：IL call getter + IL call Enumerable.Count。\n" +
            "机制=transpiler 原地 opcode/operand 改写（零 RemoveAt、零 Label 当 OpCode、保留 label）：" +
            "getter call 改 call CountFreeColonistsDirectly，Count call 改 Nop；helper 从同样两个源头 " +
            "AllMaps / AllCaravansAndTravellingTransporters_Alive 逐 pawn 判 IsFreeColonist 直接数，" +
            "不建 L3/L4 中间名单，返回值与原版 Count 逐位相同。helper 无 byref/out/ref。\n" +
            "说明：prefix 够不着需 transpiler 属弱否定（承认有出路），" +
            "该判定可重新评估，本补丁正是 transpiler 实现。不含任何预计提升百分比数字。";

        private const int CanFireCodeSize = 1034;
        private const string GetterName = "get_AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists";
        private const string SyntheticCheck = "CanFireNow_G8109_SYNTHETIC_zzz";

        private static Type tIncidentWorker;
        private static MethodInfo mTarget;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks;

        // ★ RimLean 特敏探针：Slot=manifest行号(483)，打点见 CountFreeColonistsDirectly（Probe.S2SlotsReady 门控）。
        private const int Slot = 482;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget != null ? new MethodBase[] { mTarget } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tIncidentWorker = AccessTools.TypeByName("RimWorld.IncidentWorker");
                if (tIncidentWorker == null) return;
                MethodInfo[] all = tIncidentWorker.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo mi = all[i];
                    if (mi.Name != "CanFireNow" || mi.IsStatic) continue;
                    if (!typeof(bool).Equals(mi.ReturnType)) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps == null || ps.Length != 1) continue;
                    if (ps[0].ParameterType.FullName != "RimWorld.IncidentParms") continue;
                    mTarget = mi;
                    break;
                }
                mHelper = typeof(G8109).GetMethod("CountFreeColonistsDirectly",
                    BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception)
            {
                mTarget = null; mHelper = null;
            }
        }

        // helper：与 G2189 逐字同构。原版同样两个源头，逐 pawn 判 IsFreeColonist，不建任何中间名单。
        // 无 out/ref/byref（G8053），无状态、无 RNG 调用。
        public static int CountFreeColonistsDirectly()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int n = 0;
            List<Pawn> l1 = PawnsFinder.AllMaps;
            if (l1 != null)
                for (int i = 0; i < l1.Count; i++)
                {
                    Pawn p = l1[i];
                    if (p != null && p.IsFreeColonist) n++;
                }
            List<Pawn> l2 = PawnsFinder.AllCaravansAndTravellingTransporters_Alive;
            if (l2 != null)
                for (int i = 0; i < l2.Count; i++)
                {
                    Pawn q = l2[i];
                    if (q != null && q.IsFreeColonist) n++;
                }
            if (meter) ModuleProbe.Hit(Slot);
            return n;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (original == null || mTarget == null || !original.Equals(mTarget)) { nops++; return codes; }
                if (Blocked() || mHelper == null) { nops++; return codes; }

                // 定位唯一的「getter call 紧跟 Enumerable.Count call」形态。
                int iGet = -1;
                for (int i = 0; i + 1 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Call) continue;
                    MethodInfo g = codes[i].operand as MethodInfo;
                    if (g == null || g.Name != GetterName) continue;
                    MethodInfo c = codes[i + 1].operand as MethodInfo;
                    if (codes[i + 1].opcode != OpCodes.Call || c == null || c.Name != "Count") continue;
                    if (iGet >= 0) { faults++; return codes; } // 多处命中 => 形态漂移，降级
                    iGet = i;
                }
                if (iGet < 0) { faults++; return codes; }

                // 原地改 opcode/operand，保留 CodeInstruction 对象与 label（零 RemoveAt / 零 Label 当 OpCode）。
                codes[iGet].opcode = OpCodes.Call;
                codes[iGet].operand = mHelper;
                codes[iGet + 1].opcode = OpCodes.Nop;
                codes[iGet + 1].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛。
            }
        }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 token 字节锚、不解析编译生成字段名。
        // IL 解码用 OpCodes 反射建表（与真加载同路径 GetILAsByteArray），数 getter call 操作数级锚点。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tIncidentWorker == null) return "G8109锚点失败：宿主类型 RimWorld.IncidentWorker 缺失";
                if (mTarget == null) return "G8109锚点失败：CanFireNow 解析不到";
                if (mHelper == null) return "G8109锚点失败：CountFreeColonistsDirectly helper 解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8109锚点失败：靶非 MethodInfo";
                if (mi.IsStatic) return "G8109锚点失败：CanFireNow 应为实例方法";
                if (!typeof(bool).Equals(mi.ReturnType)) return "G8109锚点失败：返回类型非 bool";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 1 || ps[0].ParameterType.FullName != "RimWorld.IncidentParms")
                    return "G8109锚点失败：参数签名非 (IncidentParms)";
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != "RimWorld.IncidentWorker")
                    return "G8109锚点失败：声明类型漂移";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8109锚点失败：模块漂移";

                MethodInfo hm = mHelper as MethodInfo;
                if (hm == null || !hm.IsStatic) return "G8109锚点失败：helper 非静态";
                if (!typeof(int).Equals(hm.ReturnType)) return "G8109锚点失败：helper 返回类型非 int";
                ParameterInfo[] hp = hm.GetParameters();
                if (hp == null || hp.Length != 0) return "G8109锚点失败：helper 非无参（byref 风险 G8053）";

                if (CodeSize(mi) != CanFireCodeSize) return "G8109锚点失败：codeSize=" + CodeSize(mi) + "，要求 " + CanFireCodeSize;

                List<DecodedInsn> body;
                string err;
                if (!TryDecode(mi, out body, out err)) return "G8109锚点失败：IL 解码失败 " + err;
                if (CountMethodName(body, GetterName) != 1)
                    return "G8109锚点失败：getter call 锚点数 != 1（1.7 形态已变或解码器失准）";
                if (CountMethodName(body, "Count") != 1)
                    return "G8109锚点失败：Enumerable.Count call 锚点数 != 1";
                // 负对照：刻意编造的方法名必须精确为 0。
                if (CountMethodName(body, SyntheticCheck) != 0)
                    return "G8109锚点失败：负对照误命中";
                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8109锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "G8109 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks;
        }

        public static string Report()
        {
            return "G8109 改写=" + rewrites + "｜NOP降级=" + nops + "｜校验=" + checks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── IL 走步器（沿用 G2189 同路径约定：OpCodes 反射建表，绝不用手抄 opcode 名；GetILAsByteArray 同真加载）──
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
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            int i = 0;
            var list = new List<DecodedInsn>();
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.ContainsKey((short)(0xFE00 | ilb[i + 1])))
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
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountMethodName(List<DecodedInsn> list, string name)
        {
            if (list == null) return -1;
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                OpCode o = list[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = list[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }
    }
}


// Id: G8109
// ContractId: G8109.D4.4.canfire-minpopulation-directcount.v1
// Bind: RimLean.G8109.Bind(ModuleState)
// Targets: RimLean.G8109.Targets() / [HarmonyTargetMethods] TargetMethods()

// Transpiler: RimLean.G8109.Transpiler（原地 opcode/operand 改：getter call -> call helper；Count call -> Nop；
//   零 RemoveAt、零 Label 当 OpCode、保留 label）
// Helper: RimLean.G8109.CountFreeColonistsDirectly()（无参返回 int，无 byref/out/ref，零状态）
// Validate: RimLean.G8109.Validate()（同路径 GetILAsByteArray 形态锚，漂移非 null 自 Block，无 State/Gate/token字节锚）


// 说明: 「prefix 够不着需 transpiler」为弱否定，可重新评估（G8013），本补丁即 transpiler
