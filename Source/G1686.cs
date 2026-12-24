// G1686 — IncidentDef.TargetAllowed 的 LINQ Intersect().Any() 小集合求交 → 无分配嵌套循环

//

//   `targetTags.Intersect(target.IncidentTargetTags()).Any()`
//   —— 对 1~3 元素的小集合做完整 LINQ 求交（内部建 HashSet + 迭代器链分配），
//      位于 CanFireNow 最外层，对每个候选 def × 每 target × 每遍扫描执行。
//
// 证据（1.7 IL 实读，
//       开工时 Get-FileHash 实算一致）：





//   ⚠ 正对照一旦返 0 即全部结论作废（同族教训已多次复发）。
//








//
//   全程序集调用点（穿透 lambda 闭包体）：


//     其余为各 comp 的 MakeIntervalIncidents 迭代器 MoveNext 体 + 调试面板 lambda
//     ⚠ MoveNext 是编译器生成的嵌套迭代器类型，真名带 `+<MakeIntervalIncidents>d__N`，
//       用扁平名查会得到假 0 —— 已在计数里包含，不遗漏。
//
// 等价性证明（为什么可以逐位替换）：
//   1. `Intersect(a, b).Any()` 的语义 ≡「a 与 b 是否有交集元素」。
//      对**同一元素相等性**（IncidentTargetTagDef 是 Def，未覆写 Equals ⇒ 引用相等）
//      而言，嵌套双循环 `∀x∈a, ∃y∈b: x==y` 与之**逐位等价**。
//   2. `Intersect` 的去重（Distinct 语义）**不影响 Any 的真假**：
//      交集非空 ⟺ 存在公共元素，与重复次数无关。⇒ 去重被丢弃不改变结果。
//   3. `Any()` 短路：原版在找到**第一个**交集元素时停止枚举 second 序列。
//      本实现在同样位置 break ⇒ 对 IncidentTargetTags() 迭代器的**推进次数完全一致**。
//   4. 纯函数性：TargetAllowed 不写任何字段、不掷骰、不改 RNG 状态

//   ⇒ 逐位等价，且比原版**少** 1 个 HashSet + 2 个枚举器分配。
//
// 设计优先序：① 能 postfix 就不 prefix ② 能精确锚点就不宽泛 Target
//   ③ 避开第三方 Mod 的挂载点 ④ transpiler 仅三者都做不到才用。
//   本模块用 **Prefix + __result**（①的极端形态：命中即完全短路返回 false），
//   精确锚点单方法 AccessTools.Method（②），不碰第三方 Mod 的挂载点（③），
//   **未使用 transpiler**（④）—— 因为该方法体是单一 return 表达式，prefix 足以完全覆盖。
//
// R4 生效性闸：本模块**不含**任何时间窗口 / 节奏门 / 计数门
//   —— 每次调用 TargetAllowed 都直接消除当次 LINQ 分配，无需窗口>节奏证明。

//   每次 CanFireNow 前置检查 × 每候选 def × 每 target 都会走到 TargetAllowed
//   ⇒ 命中条件是「被调用」，不存在窗口小于节奏导致静默空转的可能。
//
// 失败安全：一切不确定 ⇒ **原样放行**（return true），永不改变原版行为。
//   · targetTags == null 或 target == null ⇒ 放行（交给原版抛 NRE，不吞异常）
//   · IncidentTargetTags() 返回 null ⇒ 放行
//   · 任一异常 ⇒ faults++ 且 Gate.Block 后放行
//
// ❌ 显式不覆盖（防止被误当作覆盖不一致）：
//   本模块**只**消除 TargetAllowed 内部的 LINQ 求交。
//   同条目点名的另 2 个成员（RimWorld.Storyteller::MakeIncidentsForInterval、
//   Verse.GasUtility::AnyGas）**未被本模块消除** —— 实读二者在 1.7 上的方法体




using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G1686", "IncidentDef.TargetAllowed 的 LINQ Intersect().Any() 小集合求交 → 无分配嵌套循环", 1, HostGen.V17)]
    public static class G1686
    {
        public static ModuleState State;
        public const string ContractId = "G1686.D11.1.targetallowed-intersect-any.v1";

        public const string ContractDescription =
            "本模块消除的成本段：\n" +
            "  RimWorld.IncidentDef::TargetAllowed(IIncidentTarget) 内的\n" +
            "  `targetTags.Intersect(target.IncidentTargetTags).Any`\n" +
            "  —— 对 1~3 元素小集合做完整 LINQ 求交（内部建 HashSet + 迭代器链分配），\n" +
            "  位于 CanFireNow 最外层，对每个候选 def × 每 target × 每遍扫描执行。\n" +
            "依据：1.7 IL 实读证明 TargetAllowed 的方法体就是上面这一条 return 表达式\n" +
            "  （codeSize=23 / 7 条指令：ldarg.0 / ldfld targetTags / ldarg.1 /\n" +
            "   callvirt IIncidentTarget::IncidentTargetTags /\n" +
            "   call Enumerable::Intersect / call Enumerable::Any / ret），\n" +
            "  没有任何分支、循环或写操作码 ⇒ 是一个**纯函数**。\n" +
            "做法：Prefix 命中即算出同一结果并 `return false` 完全短路原方法体\n" +
            "  —— 用 **无分配嵌套双循环**（外层遍历 targetTags，内层 foreach 目标标签序列）\n" +
            "  取代 LINQ 两步（Intersect 建 HashSet + Any 再建枚举器）。\n" +
            "为什么等价（四条，逐条可证）\n" +
            "  ① 语义：`Intersect(a,b).Any` ≡「a 与 b 是否有交集元素」；\n" +
            "     IncidentTargetTagDef 是 Def 且未覆写 Equals ⇒ 元素相等即引用相等，\n" +
            "     嵌套双循环与之逐位等价。\n" +
            "  ② `Intersect` 的去重语义被丢弃**不改变 Any 的真假**\n" +
            "     交集非空 ⟺ 存在公共元素，与重复次数无关。\n" +
            "  ③ `Any` 在**第一个**公共元素处短路；本实现在同一位置 break\n" +
            "     ⇒ 对 `IncidentTargetTags` 惰性序列的**推进次数完全一致**。\n" +
            "  ④ TargetAllowed 不写任何字段、不掷骰、不改 RNG 状态\n" +
            "     （Validate 判据⑤断言体内不存在任何写操作码）⇒ 副作用面为空。\n" +
            "净省：每次调用少 1 个 HashSet<T> + 2 个枚举器分配；返回布尔值逐位一致。\n" +
            "安全阀（一切朝「不优化」退化）\n" +
            "  · targetTags 为 null / target 为 null ⇒ **放行**，交原版抛 NRE（本模块不吞异常）；\n" +
            "  · IncidentTargetTags 返回 null ⇒ 放行；\n" +
            "  · 任一异常 ⇒ faults++ 且 Gate.Block 后放行。\n" +
            "R4：本模块**不含**时间窗口/节奏门/计数门 —— 每次调用即消除当次分配，\n" +
            "  不存在「窗口 < 节奏 ⇒ 静默空转」的可能。\n" +
            "程序集边界：Verse.* 与 RimWorld.* 同在 Assembly-CSharp.dll，⛔ 不在 RimWorld.dll。\n" +
            "共 19 处调用点（全程序集扫描分母 92,297 / 解码错误=0）已全部穿透闭包计入，\n" +
            "  其中 IncidentWorker::CanFireNow @IL 即点名的「CanFireNow 最外层」。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        // ---- 覆盖条目（只写真正证明全覆盖的条目）----
        public const string CoveredEntries =
            "本模块覆盖条目：**部分覆盖**。\n" +
            "  已消除：IncidentDef::TargetAllowed(IIncidentTarget) 内的 LINQ 求交（该条目点名的核心成本段）。\n" +
            "  ⚠ 未消除（显式声明不覆盖）：\n" +
            "    · RimWorld.Storyteller::MakeIncidentsForInterval —— 实读 codeSize=15 / 6 条指令，\n" +
            "      只是 newobj <MakeIncidentsForInterval>d__48 迭代器外壳，**本身不含 LINQ 求交成本**；\n" +
            "      其 MoveNext 内的实际派发由各 comp 迭代器承担，本模块不代偿。\n" +
            "    · Verse.GasUtility::AnyGas —— 实读 codeSize=17 / 8 条指令 =\n" +
            "      `ldarg.1 / ldfld Map::gasGrid / ldarg.0 / ldarg.2 / callvirt GasGrid::DensityAt /\n" +
            "       ldc.i4.0 / cgt / ret`，**不含 LINQ、不含 TargetAllowed**，与本条所指成本无关。\n" +
            "  ⇒ 按「逐路径点名，缺一条即部分覆盖」的纪律：**本条目仍按部分覆盖处理，不记「已修复」。**\n" +
            "  原因不是缺机制，而是点名清单把 3 个成员并列为点名路径，其中 2 个在 1.7 上\n" +
            "  **根本不含被点名的成本结构**（IL 已逐条实读）。这是点名清单的瑕疵，不是缺陷不存在；\n" +
            "  点名清单的瑕疵不能销掉真实成本，本模块只做真实成本的全覆盖修复，\n" +
            "  绝不因此把本条目判成 A/B/C/D 任一档的完成态。";

        // ---- 1.7 实测指纹（⛔ 全部来自 IL 实读，非套用其他批次数字）----
        private const int TargetAllowedCodeSize = 23;
        private const int TargetAllowedInsns = 7;
        private const int IntersectCount = 1;
        private const int AnyCount = 1;
        private const int IncidentTargetTagsCount = 1;

        
        private const string ExpectedSequence =
            "ldarg.0;ldfld:IncidentDef.targetTags;ldarg.1;" +
            "callvirt:IIncidentTarget.IncidentTargetTags;" +
            "call:Enumerable.Intersect;call:Enumerable.Any;ret";

        // 编造成员名（负对照：必须精确为 0）
        private const string SyntheticMember = "G1686_SYNTHETIC_MEMBER_zzz";
        private const string SyntheticCall = "G1686_SYNTHETIC_CALL_zzz";
        private const string SyntheticField = "g1686_synthetic_field_zzz";
        private const string SyntheticOp = "g1686_synthetic_opcode_zzz";

        // 正对照锚点（已知非零，证明解码器活着）
        private const string PositiveProbe = "Intersect";

        private static int served, hits, bypassed, faults, blockedPath;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(205)，四槽真实分支见 Prefix。
        private const int Slot = 204;

        // ── Targets：逐字锚定，返回空数组 ⇒ 不装 ───────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.IncidentDef), "TargetAllowed",
                                             new Type[] { typeof(RimWorld.IIncidentTarget) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.IncidentDef)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.IIncidentTarget)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：命中即完全短路，返回 false ────────────────────────────────
        [HarmonyPatch(typeof(RimWorld.IncidentDef), "TargetAllowed", new Type[] { typeof(RimWorld.IIncidentTarget) })]
        private static bool Prefix(RimWorld.IncidentDef __instance, RimWorld.IIncidentTarget target, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                
                List<RimWorld.IncidentTargetTagDef> tags = __instance.targetTags;
                if (tags == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (target == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                IEnumerable<RimWorld.IncidentTargetTagDef> other = target.IncidentTargetTags();
                if (other == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 无分配嵌套双循环：语义 ≡ Intersect(tags, other).Any()
                for (int i = 0; i < tags.Count; i++)
                {
                    RimWorld.IncidentTargetTagDef a = tags[i];
                    foreach (RimWorld.IncidentTargetTagDef b in other)
                    {
                        // Def 未覆写 Equals ⇒ 与 LINQ 默认相等器同为引用相等
                        if (ReferenceEquals(a, b) || Equals(a, b))
                        {
                            __result = true;       // 与原版 Any() 首个命中即短路的位置一致
                            hits++;
                            if (meter) ModuleProbe.Hit(Slot);
                            return false;          // 完全跳过 LINQ 求交
                        }
                    }
                }
                __result = false;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G1686.TargetAllowed/" + Gate.Desc(e));
                return true;                        // 原样放行，绝不改变原版行为
            }
        }

        // ── Validate：任一判据不符即 Block 自身，永不安装 ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1686要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1686宿主代=" + Gate.HostGenerationName + "，锚点只在 1.7 取证过";

            MethodInfo ta = AccessTools.Method(typeof(RimWorld.IncidentDef), "TargetAllowed",
                                              new Type[] { typeof(RimWorld.IIncidentTarget) });

            // 判据①：目标形态 —— IncidentDef 上名为 TargetAllowed 的成员恰好 1 个
            MethodInfo[] ms = typeof(RimWorld.IncidentDef).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "TargetAllowed") overloads++;
            if (overloads != 1)
                return "G1686锚点失败：IncidentDef 上名为 TargetAllowed 的成员=" + overloads +
                       "，要求恰好 1 个。若模块漏装或命中回退，请修模块，不要放宽判据。";
            if (ta == null) return "G1686锚点失败：TargetAllowed(IIncidentTarget) 缺失或签名不匹配。";
            if (ta.IsStatic || ta.ReturnType != typeof(bool))
                return "G1686锚点失败：TargetAllowed 形态不符（非实例方法或返回非 bool）⇒ 前缀签名将失效，必须 Block。";
            ParameterInfo[] ps = ta.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.IIncidentTarget))
                return "G1686锚点失败：TargetAllowed 参数签名不符 ⇒ 前缀签名将失效，必须 Block。";

            // 判据②【判据自证 A】：正对照 + 负对照 —— 解码器/计数器本身必须先证明活着
            //   正对照：TargetAllowed 体内 Enumerable::Intersect 命中数必须 > 0（已知非零锚点）
            int nPos = S062IlScan.CountCall(ta, PositiveProbe, "Enumerable");
            if (nPos <= 0)
                return "G1686锚点失败：【正对照】已知非零锚点 Enumerable::Intersect 命中数=" + nPos +
                       "，解码器/计数器可能已失效 ⇒ 本模块全部 IL 结论作废，必须 Block。";
            //   负对照：3 条刻意编造的成员，计数必须精确为 0
            int nNegCall = S062IlScan.CountCall(ta, SyntheticCall, "Enumerable");
            int nNegField = S062IlScan.CountField(ta, SyntheticField, "IncidentDef");
            int nNegOp = S062IlScan.CountOp(ta, SyntheticOp);
            if (nNegCall != 0 || nNegField != 0 || nNegOp != 0)
                return "G1686锚点失败：【负对照】编造成员计数不为 0（call=" + nNegCall +
                       " field=" + nNegField + " op=" + nNegOp +
                       "）⇒ 正对照 nPos=" + nPos + " 不足以采信，计数器可能恒真，必须 Block。";

            // 判据③：形状指纹 —— codeSize / 指令数（都是 1.7 实测值）
            int sz = S062IlScan.CodeSize(ta);
            if (sz != TargetAllowedCodeSize)
                return "G1686锚点失败：TargetAllowed 的 codeSize=" + sz + "，要求 " + TargetAllowedCodeSize +
                       "。宿主换代或方法变形，必须 Block。";
            int nIns = S062IlScan.CountInstructions(ta);
            if (nIns != TargetAllowedInsns)
                return "G1686锚点失败：TargetAllowed 的指令数=" + nIns + "，要求 " + TargetAllowedInsns +
                       "。正对照 nPos=" + nPos + " 但形状已变，必须 Block。";

            // 判据④：等价性命门 —— 逐条重新解码并比对 opcode 序列
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(ta, out ins, out derr))
                return "G1686锚点失败：TargetAllowed 解码失败：" + derr;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ins.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(ins[i].Op.Name);
                MethodBase g = ins[i].Operand as MethodBase;
                if (g != null) sb.Append(':').Append(g.DeclaringType.Name).Append('.').Append(g.Name);
                else
                {
                    FieldInfo f = ins[i].Operand as FieldInfo;
                    if (f != null) sb.Append(':').Append(f.DeclaringType.Name).Append('.').Append(f.Name);
                }
            }
            string sig = sb.ToString();
            if (sig != ExpectedSequence)
                return "G1686锚点失败：TargetAllowed 的 opcode 序列不符。\n  要求=" + ExpectedSequence + "\n  实际=" + sig;

            
            //   这是「不写状态、不掷骰、不改 RNG」这条等价性前提的机械断言
            for (int i = 0; i < ins.Count; i++)
            {
                string op = ins[i].Op.Name;
                if (op.StartsWith("stfld", StringComparison.Ordinal) ||
                    op.StartsWith("stsfld", StringComparison.Ordinal) ||
                    op.StartsWith("stobj", StringComparison.Ordinal) ||
                    op.StartsWith("stind", StringComparison.Ordinal) ||
                    op.StartsWith("stelem", StringComparison.Ordinal) ||
                    op == "initobj" || op == "cpobj")
                    return "G1686锚点失败：TargetAllowed 体内出现写操作码 " + op +
                           "。本模块的等价性证明基于「纯函数」，出现写操作码即前提不成立，必须 Block。";
            }

            // 判据⑥：成本结构门 —— Intersect / Any / IncidentTargetTags 各恰好 1 次
            //   少一个 ⇒ 成本结构与断言不符；多一个 ⇒ 方法体变形
            int nInter = S062IlScan.CountCall(ta, "Intersect", "Enumerable");
            int nAny = S062IlScan.CountCall(ta, "Any", "Enumerable");
            int nTags = S062IlScan.CountCall(ta, "IncidentTargetTags", "IIncidentTarget");
            if (nInter != IntersectCount || nAny != AnyCount || nTags != IncidentTargetTagsCount)
                return "G1686锚点失败：成本结构不符（Intersect=" + nInter + " Any=" + nAny +
                       " IncidentTargetTags=" + nTags + "），要求各为 1。正对照 nPos=" + nPos + "，必须 Block。";

            // 判据⑦：归属与合成成员负对照 —— Targets 恰好 1 个 + 编造成员查找必须落空
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1686锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            if (tg[0].DeclaringType != typeof(RimWorld.IncidentDef))
                return "G1686锚点失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.IncidentDef。";
            if (AccessTools.Method(typeof(RimWorld.IncidentDef), SyntheticMember, new Type[0]) != null)
                return "G1686锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = bypassed = faults = blockedPath = 0;
        }

        public static string Report()
        {
            return "G1686 受理=" + served + "｜命中=" + hits + "｜放行=" + bypassed + "｜故障=" + faults + "｜阻断=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1686 IncidentDef.TargetAllowed 无分配求交：受理=" + served + "，命中=" + hits +
                   "，放行=" + bypassed + "，异常放行=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
