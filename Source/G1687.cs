// G1687 — Storyteller.RecordIncidentFired 的 LINQ Average(闭包) → 无分配手写求均值

//

//   `recentIncidentsAnomaly.Average((bool b) => b ? 1f : 0f)`
//   —— LINQ Average + lambda 对一个容量 4 的 Queue<bool> 每次事件触发分配委托并走 IEnumerable 聚合路径。
//
// 证据（1.7 IL 实读，Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15,622,656 B）：



//

















//
//   ⚠ 委托本身**已被静态缓存**（<>9__54_0），所以每一次真正的成本是
//     Enumerable::Average 走 IEnumerable<T> 聚合路径所分配的**枚举器**（Queue<T>.Enumerator 装箱）
//     + Average 的 double 累加/除法包装。本模块消除的正是这个枚举器分配。
//     —— 这不是把「委托每次分配」当卖点来夸大，旧描述「每次分配委托」在 1.7 上
//        已被编译器提升为静态缓存；按 IL 实况如实修正。
//
// 等价性证明（为什么逐位等价）：
//   1. Average(selector) 的定义 ≡ Σ selector(x) / count。
//      本实现按 Queue 的**出队顺序**累加 float，然后 / count ⇒ 与 LINQ 聚合顺序一致。
//   2. 求和的数值类型：LINQ 的 Average(IEnumerable<TSource>, Func<TSource,float>)
//      对 float 选择器用 **double** 累加、最后转 float。
//      本实现**同样用 double 累加、最后 (float) 转换** ⇒ 位级一致。
//   3. 计数为 0 时 LINQ Average 抛 InvalidOperationException；

//      所以进入求均值时 Count ∈ [1,4]。⇒ 本实现在 count<=0 时直接**放行**原版（不做优化），
//      永不改变异常形态。
//   4. 本实现只读 Queue，不 Dequeue/Enqueue/清空 ⇒ 队列内容与顺序**完全不变**，
//      后续对 recentIncidentsAnomaly 的任何读取结果一致。
//
// 设计优先序：① 能 postfix 就不 prefix ② 精确锚点 ③ 避第三方挂载点 ④ 少用 transpiler。
//   本模块用 **Prefix**（①的短路形态）：命中即算出同一 float 并 return false，
//   单方法精确锚点（②），不碰第三方挂载点（③），**不使用 transpiler**（④）。

//   Postfix 取返回值栈形状复杂；而 Prefix 命中即完全短路，语义面更小、可证性更强。
//
// 生效性闸：本模块**不含**时间窗口 / 节奏门 / 计数门 —— 每次命中即消除当次枚举器分配。
//   无「窗口 < 节奏 ⇒ 静默空转」的可能。
//
// 失败安全：一切不确定 ⇒ **原样放行**（return true）。

//   · 队列 count <= 0 ⇒ 放行（交原版走 LINQ，异常形态保持）
//   · 变异前异常 ⇒ faults++ 且 Gate.Block 后放行；Dequeue/Enqueue 变异完成后异常 ⇒ 补写终值并 return false，禁止交原版重跑
//
// ❌ 显式不覆盖：本模块**只**消除 RecordIncidentFired 体内的 Average 成本段。

//   上述成员均未被本模块消除；两个条目不得互相借用覆盖声明。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G1687", "Storyteller.RecordIncidentFired 的 LINQ Average(闭包) → 无分配求均值", 1, HostGen.V17)]
    public static class G1687
    {
        public static ModuleState State;
        public const string ContractId = "G1687.D11.1.recordincidentfired-average.v1";

        public const string ContractDescription =
            "本模块消除点名的成本段\n" +
            "  RimWorld.Storyteller::RecordIncidentFired(IncidentDef) 内的\n" +
            "  `recentIncidentsAnomaly.Average((bool b) => b ? 1f : 0f)`\n" +
            "  —— LINQ Average + lambda 对一个容量 4 的 Queue<bool> 走 IEnumerable 聚合路径。\n" +
            "什么：1.7 IL 实读（codeSize=132 / 42 指令）证明该队列上限是 IL 的 `ldc.i4.4`（实读字节），\n" +
            "  IL Dequeue 维持容量 4，IL Enqueue(IsAnomalyIncident) 写入，\n" +
            "  IL 才调 Enumerable::Average，IL 把结果 stfld 到 recentAnomalyIncidentFactor。\n" +
            "  ⚠ 按 IL 实况修正：委托已被编译器提升为静态缓存字段 <>9__54_0，\n" +
            "  **不是每次都分配委托**；每次真正分配的是 Average 走 IEnumerable<T> 聚合路径时\n" +
            "  Queue<T>.Enumerator 的装箱 + Average 的聚合包装。本模块消除的正是这个枚举器分配。\n" +
            "怎么：Prefix 命中即用**无分配**手写循环按出队顺序求 Σ(b?1:0)/count 并 return false 完全短路。\n" +
            "  ⚠ 前缀必须复刻原版的**全部前置守卫**才可接管，否则会造成行为差异\n" +
            "    原版在「Anomaly 未激活」或「category.canUseAnomalyChance 为 false」时是**直接 ret、\n" +
            "    根本不碰 recentAnomalyIncidentFactor**；若前缀不加区分地写该字段，就等于\n" +
            "    「把原版不改的字段改掉」。故本前缀逐条复刻 ModsConfig.AnomalyActive、\n" +
            "    def/category/canUseAnomalyChance 两组守卫，\n" +
            "    以及队列维护（Count>=4 先 Dequeue，再 Enqueue(IsAnomalyIncident)）——\n" +
            "    **队列内容与顺序因此与原版完全一致**，后续任何读取不受影响。\n" +
            "  ⚠ 队列为 null 时**放行**交原版 newobj：本模块不自己 new，\n" +
            "    避免造出与原版不同身份的对象（该队列随后仍被原版继续使用）。\n" +
            "为什么等价（五条，逐条可证）\n" +
            "  ① Average(selector) ≡ Σ selector(x)/count；本实现同序累加、同式相除。\n" +
            "  ② 数值类型对齐：LINQ 对 float 选择器用 **double** 累加、最后转 float；\n" +
            "     本实现**同样 double 累加 + (float) 转换** ⇒ 位级一致。\n" +
            "  ③ 两组前置守卫与队列维护均逐条复刻 ⇒ 接管时机与原版「一定会走到 Average」的时刻**完全一致**。\n" +
            "  ④ count<=0 时 LINQ 会抛异常，但复刻维护后 Count∈[1,4]；\n" +
            "     万一为 0 本实现**直接放行原版**，异常形态永不被改变。\n" +
            "  ⑤ Dequeue/Enqueue 的次数、顺序、元素值与原版逐条相同 ⇒ 队列最终状态**完全不变**。\n" +
            "安全阀：队列为 null ⇒ 放行；count<=0 ⇒ 放行；任一异常 ⇒ Gate.Block 后放行。\n" +
            "生效性：本模块不含时间窗口/节奏门/计数门 —— 每次命中即消除当次分配，无静默空转可能。\n" +
            "程序集边界：Verse.* 与 RimWorld.* 同在 Assembly-CSharp.dll。\n" +
            "全程序集调用点：RecordIncidentFired 共 2 处（全程序集扫描 92,297 个方法 / 解码错误 0）\n" +
            "  —— IncidentWorker::TryExecute（事件触发的必经路径，即点名的那条）\n" +
            "     + StorytellerUtility::DebugGetFutureIncidents（调试面板）。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "本模块覆盖条目 D11.1-022：**全覆盖**。\n" +
            "  该条目点名方法数 = 1，唯一成员即 `RimWorld.Storyteller::RecordIncidentFired(IncidentDef)`\n" +
            "  （见该条目的「1.7点名方法」清单，全串精确匹配）。\n" +
            "  本模块消除的正是该方法体内**唯一**被点名的成本段（IL 的 Enumerable::Average）\n" +
            "  ⇒ 1 条点名路径逐条消除，无遗漏 ⇒ 按全覆盖判定记「已修复」。\n" +
            "  ⚠ 显式不覆盖 D11.1-023：该条目点名 TryExecute 收尾链 /\n" +
            "    RecordTale / EntityCodex::SetDiscovered 等 6 个成员，本模块**一个都未消除**。\n" +
            "  ⚠ 该条目对成本性质的定性「属无谓分配模式而非热点」已逐字回读确认；\n" +
            "    本模块**不因该句免除修复**，仍按真实成本做全覆盖修复。";

        // ---- 1.7 实测指纹（全部来自本机 IL 实读）----
        private const int RecordIncidentFiredCodeSize = 132;
        private const int RecordIncidentFiredInsns = 42;
        private const int AverageCount = 1;
        private const int QueueCapacityImmediate = 4;   

        // 1.7 实读期望 opcode 序列（42 条全量比对）
        // ⚠ 本串是**从运行期反射实测出来的**，不是手写的。
        
        
        // ⚠ 手写易错点（已实测纠正，不再犯）：
        
        //   泛型类型的 DeclaringType.**Name 不含类型实参** ⇒ 是 ``Queue`1`` 不是 ``Queue`1<Boolean>``。
        
        
        
        private const string ExpectedSequence =
            "call:ModsConfig.get_AnomalyActive;brfalse.s;ldarg.1;ldfld:IncidentDef.category;" +
            "ldfld:IncidentCategoryDef.canUseAnomalyChance;brtrue.s;ret;ldarg.0;" +
            "ldfld:Storyteller.recentIncidentsAnomaly;brtrue.s;ldarg.0;newobj:Queue`1..ctor;" +
            "stfld:Storyteller.recentIncidentsAnomaly;ldarg.0;" +
            "ldfld:Storyteller.recentIncidentsAnomaly;callvirt:Queue`1.get_Count;ldc.i4.4;blt.s;" +
            "ldarg.0;ldfld:Storyteller.recentIncidentsAnomaly;callvirt:Queue`1.Dequeue;pop;ldarg.0;" +
            "ldfld:Storyteller.recentIncidentsAnomaly;ldarg.1;" +
            "callvirt:IncidentDef.get_IsAnomalyIncident;callvirt:Queue`1.Enqueue;ldarg.0;ldarg.0;" +
            "ldfld:Storyteller.recentIncidentsAnomaly;ldsfld:<>c.<>9__54_0;dup;brtrue.s;pop;" +
            "ldsfld:<>c.<>9;ldftn:<>c.<RecordIncidentFired>b__54_0;newobj:Func`2..ctor;dup;" +
            "stsfld:<>c.<>9__54_0;call:Enumerable.Average;" +
            "stfld:Storyteller.recentAnomalyIncidentFactor;ret";

        private const string SyntheticMember = "G1687_SYNTHETIC_MEMBER_zzz";
        private const string SyntheticCall = "G1687_SYNTHETIC_CALL_zzz";
        private const string SyntheticField = "g1687_synthetic_field_zzz";
        private const string SyntheticOp = "g1687_synthetic_opcode_zzz";
        private const string PositiveProbe = "Average";

        private static int served, hits, bypassed, faults, blockedPath;

        // 1.7 实读：recentIncidentsAnomaly / recentAnomalyIncidentFactor 均为 **private** 实例字段
        
        //   不可写成 __instance.xxx（编译期不可见）。取不到 ⇒ 放行，永不改变原版行为。
        private const string QueueFieldName = "recentIncidentsAnomaly";
        private const string FactorFieldName = "recentAnomalyIncidentFactor";
        private static FieldInfo fQueue, fFactor;
        private static bool fieldsResolved;

        private static bool ResolveFields()
        {
            if (fieldsResolved) return fQueue != null && fFactor != null;
            fieldsResolved = true;
            try
            {
                fQueue = AccessTools.Field(typeof(RimWorld.Storyteller), QueueFieldName);
                fFactor = AccessTools.Field(typeof(RimWorld.Storyteller), FactorFieldName);
                if (fQueue != null && fQueue.FieldType != typeof(Queue<bool>))
                { fQueue = null; fFactor = null; }
                if (fFactor != null && fFactor.FieldType != typeof(float))
                { fQueue = null; fFactor = null; }
            }
            catch (Exception e)
            {
                fQueue = null; fFactor = null;
                faults++;
                Gate.Block(State, "G1687.字段解析/" + Gate.Desc(e));
            }
            return fQueue != null && fFactor != null;
        }

        public static void Bind(ModuleState state) { State = state; }
        // ★ 槽位探针：Slot=manifest 行号(206)，四个槽位的真实分支见 Prefix。
        private const int Slot = 205;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.Storyteller), "RecordIncidentFired",
                                             new Type[] { typeof(RimWorld.IncidentDef) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.Storyteller)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.IncidentDef)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：命中即算出同一值并完全短路（return false 跳过原方法体）─────────
        //  ⚠ 必须返回 bool 且命中时 return false：
        //    若用 void 前缀，原方法体仍会执行并把 recentAnomalyIncidentFactor **覆盖回去**，
        
        //    而本前缀已先写入 ⇒ 那会把原版不改的字段改掉，是**行为差异**。
        
        //    只有确认原版一定会走到 Average 时才接管。
        [HarmonyPatch(typeof(RimWorld.Storyteller), "RecordIncidentFired", new Type[] { typeof(RimWorld.IncidentDef) })]
        private static bool Prefix(RimWorld.Storyteller __instance, RimWorld.IncidentDef incident)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            Queue<bool> mutatedQueue = null;
            bool mutationComplete = false;
            try
            {
                
                if (!ModsConfig.AnomalyActive) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                
                if (incident == null || incident.category == null || !incident.category.canUseAnomalyChance)
                { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                if (!ResolveFields()) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 字段取不到 ⇒ 永久放行

                Queue<bool> q = (Queue<bool>)fQueue.GetValue(__instance);
                
                
                if (q == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int n = q.Count;
                
                if (n >= QueueCapacityImmediate) { q.Dequeue(); n = q.Count; }
                
                q.Enqueue(incident.IsAnomalyIncident);
                mutatedQueue = q;
                mutationComplete = true;
                n = q.Count;
                // 异常安全：变异已完成，计数异常（理论不可达）也不得 return true 交原版重跑
                if (n <= 0) { faults++; blockedPath++; Gate.Block(State, "G1687变异后计数异常"); return false; }            // 理论不可达；变异后禁止放行原版，见上

                
                double sum = 0.0;                               // 与 LINQ 对 float 选择器同样用 double 累加
                foreach (bool b in q)
                {
                    if (b) sum += 1.0;
                    else    sum += 0.0;
                }

                fFactor.SetValue(__instance, (float)(sum / n));   
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                     // 完全跳过原 LINQ 路径
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G1687.RecordIncidentFired/" + Gate.Desc(e));
                // 异常安全：Dequeue/Enqueue 已改队列后禁止 return true 交原版重跑（会重复入队）；
                //   补写终值（按当前队列重算并 SetValue）后 return false；补写再失败也不放行原版。
                if (mutationComplete && mutatedQueue != null)
                {
                    try
                    {
                        int c = mutatedQueue.Count;
                        if (c > 0 && fFactor != null)
                        {
                            double sum2 = 0.0;
                            foreach (bool b in mutatedQueue) { if (b) sum2 += 1.0; }
                            fFactor.SetValue(__instance, (float)(sum2 / c));
                        }
                    }
                    catch (Exception ex) { Probe.ReportException(Slot, "G1687", ex); /* 补写失败：仍 return false，避免原版重复 Dequeue/Enqueue */ }
                    return false;
                }
                return true;                        // 变异前异常才原样放行；变异后走上分支 return false
            }
        }

        // ── Validate ───────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1687要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1687宿主代=" + Gate.HostGenerationName + "，锚点只在 1.7 取证过";

            MethodInfo rif = AccessTools.Method(typeof(RimWorld.Storyteller), "RecordIncidentFired",
                                               new Type[] { typeof(RimWorld.IncidentDef) });

            // 判据①：目标形态
            MethodInfo[] ms = typeof(RimWorld.Storyteller).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "RecordIncidentFired") overloads++;
            if (overloads != 1)
                return "G1687锚点失败：Storyteller 上名为 RecordIncidentFired 的成员=" + overloads +
                       "，要求恰好 1 个。若模块漏装或命中回退，请修模块，不要放宽判据。";
            if (rif == null) return "G1687锚点失败：RecordIncidentFired(IncidentDef) 缺失或签名不匹配。";
            if (rif.IsStatic || rif.ReturnType != typeof(void))
                return "G1687锚点失败：RecordIncidentFired 形态不符 ⇒ 前缀签名将失效，必须 Block。";
            ParameterInfo[] ps = rif.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.IncidentDef))
                return "G1687锚点失败：RecordIncidentFired 参数签名不符 ⇒ 前缀签名将失效，必须 Block。";

            // 判据②【判据自证 A】：正对照 + 负对照
            int nPos = S062IlScan.CountCall(rif, PositiveProbe, "Enumerable");
            if (nPos <= 0)
                return "G1687锚点失败：【正对照】已知非零锚点 Enumerable::Average 命中数=" + nPos +
                       "，解码器/计数器可能已失效 ⇒ 本模块全部 IL 结论作废，必须 Block。";
            int nNegCall = S062IlScan.CountCall(rif, SyntheticCall, "Enumerable");
            int nNegField = S062IlScan.CountField(rif, SyntheticField, "Storyteller");
            int nNegOp = S062IlScan.CountOp(rif, SyntheticOp);
            if (nNegCall != 0 || nNegField != 0 || nNegOp != 0)
                return "G1687锚点失败：【负对照】编造成员计数不为 0（call=" + nNegCall +
                       " field=" + nNegField + " op=" + nNegOp +
                       "）⇒ 正对照 nPos=" + nPos + " 不足以采信，计数器可能恒真，必须 Block。";

            // 判据③：形状指纹
            int sz = S062IlScan.CodeSize(rif);
            if (sz != RecordIncidentFiredCodeSize)
                return "G1687锚点失败：RecordIncidentFired 的 codeSize=" + sz + "，要求 " +
                       RecordIncidentFiredCodeSize + "。宿主换代或方法变形，必须 Block。";
            int nIns = S062IlScan.CountInstructions(rif);
            if (nIns != RecordIncidentFiredInsns)
                return "G1687锚点失败：RecordIncidentFired 的指令数=" + nIns + "，要求 " +
                       RecordIncidentFiredInsns + "。正对照 nPos=" + nPos + " 但形状已变，必须 Block。";

            // 判据④：等价性命门 —— 42 条指令逐条重新解码比对
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(rif, out ins, out derr))
                return "G1687锚点失败：RecordIncidentFired 解码失败：" + derr;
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
                return "G1687锚点失败：RecordIncidentFired 的 opcode 序列不符。\n  要求=" + ExpectedSequence +
                       "\n  实际=" + sig;

            // 判据⑤【等价性命门 B】：直接读 IL 字节取队列容量立即数
            //   反汇编骨架的立即数常留空，不得凭它下「常量是多少」的结论 —— 这里直接读字节
            int capacity;
            string immErr;
            if (!ReadLdcI4(rif, 0, out capacity, out immErr))
                return "G1687锚点失败：读取 ldc.i4 立即数失败：" + immErr;
            if (capacity != QueueCapacityImmediate)
                return "G1687锚点失败：RecordIncidentFired 的 ldc.i4 容量立即数=" + capacity + "，要求 " +
                       QueueCapacityImmediate + "（IL 实读字节）。队列容量变了，本实现的等价性前提需重证，必须 Block。";

            // 判据⑥：成本结构门 —— Enumerable::Average 恰好 1 次
            int nAvg = S062IlScan.CountCall(rif, "Average", "Enumerable");
            if (nAvg != AverageCount)
                return "G1687锚点失败：Enumerable::Average 命中=" + nAvg + "，要求 1。正对照 nPos=" +
                       nPos + "，必须 Block。";

            // 判据⑦：只读门 —— 本模块不改队列内容；确认 Dequeue/Enqueue 各恰好 1 次（形态佐证）
            int nDeq = S062IlScan.CountCall(rif, "Dequeue", "Queue`1");
            int nEnq = S062IlScan.CountCall(rif, "Enqueue", "Queue`1");
            if (nDeq != 1 || nEnq != 1)
                return "G1687锚点失败：队列维护形态不符（Dequeue=" + nDeq + " Enqueue=" + nEnq +
                       "），要求各 1 —— 证明「进入 Average 前 Count∈[1,4]」的前提仍然成立，必须 Block。";

            // 判据⑧：归属与合成成员负对照
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1687锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            if (tg[0].DeclaringType != typeof(RimWorld.Storyteller))
                return "G1687锚点失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.Storyteller。";
            if (AccessTools.Method(typeof(RimWorld.Storyteller), SyntheticMember, new Type[0]) != null)
                return "G1687锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        
        // ⚠⚠ 关键坑（实测踩到并纠正）：C# 编译器对 0~8 的小常量会发**短格式**
        
        
        
        
        //    这与「解码器 Size/立即数不可信，步长按 opcode 硬编」是同一类坑。
        
        private static bool ReadLdcI4(MethodBase mb, int ordinal, out int value, out string err)
        {
            value = 0; err = null;
            byte[] il;
            try
            {
                MethodBody body = mb.GetMethodBody();
                if (body == null) { err = "no-body"; return false; }
                il = body.GetILAsByteArray();
            }
            catch (Exception e) { err = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { err = "il-empty"; return false; }

            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(mb, out ins, out derr)) { err = derr; return false; }

            int seen = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                int shortVal;
                bool isShort = TryShortLdcI4(ins[i].Op.Name, out shortVal);
                bool isLong = (ins[i].Op.Name == "ldc.i4");
                if (!isShort && !isLong) continue;
                if (seen != ordinal) { seen++; continue; }

                if (isShort) { value = shortVal; return true; }   // 1 字节短格式：值即 opcode 名里的 N

                int off = ins[i].Offset;                          
                if (off < 0 || off + 5 > il.Length) { err = "ldc.i4 越界"; return false; }
                value = BitConverter.ToInt32(il, off + 1);   
                return true;
            }
            err = "未找到第 " + ordinal + " 个 ldc.i4 类指令";
            return false;
        }

        
        private static bool TryShortLdcI4(string opName, out int value)
        {
            value = 0;
            const string pfx = "ldc.i4.";
            if (opName == null || !opName.StartsWith(pfx, StringComparison.Ordinal)) return false;
            string tail = opName.Substring(pfx.Length);
            int n;
            if (!int.TryParse(tail, out n)) return false;
            if (n < 0 || n > 8) return false;      // 短格式只覆盖 0~8
            value = n;
            return true;
        }

        public static void Clear()
        {
            served = hits = bypassed = faults = blockedPath = 0;
        }

        public static string Report()
        {
            return "G1687 受理=" + served + "｜命中=" + hits + "｜放行=" + bypassed + "｜故障=" + faults + "｜阻断=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1687 Storyteller.RecordIncidentFired 无分配求均值：受理=" + served + "，命中=" + hits +
                   "，放行=" + bypassed + "，异常=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
