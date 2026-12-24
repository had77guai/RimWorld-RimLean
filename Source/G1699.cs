// G1699 — Verse.Rand.RangeSeeded(int,int,int) 的「固定种子掷骰」记忆化

//

//   `Find.TickManager.TicksGame % 833 == Rand.RangeSeeded(0, 833, qi.FireTick)`
//   —— 原报告原话：「种子固定结果恒定却每tick重复求值RangeSeeded……绝大多数tick为纯掷骰」。
//
// 证据（1.7 IL 实读，
//   与 Core.cs KnownGameHashes 的 GameHash17c 一致 ⇒ 代际闸放行）：



//     正对照 Storyteller::RecordIncidentFired = codeSize 132 / 42 指令（与独立测量一致）
//     负对照 3/3 精确为 0
//











//
// ★ 为什么记忆化是**逐位等价**而不是近似 —— 完整实读证明链：
//
//   Verse.Rand 的可变静态字段**恰好 4 个**（IL 实读，判据⑦逐个断言）：
//       UInt32 seed ; UInt32 iterations ; Stack<UInt64> stateStack ; List<> tmpRange
//
//   get_StateCompressed()  : (ulong)seed | ((ulong)iterations << 32)        —— 打包






//   PushState()             : stateStack.Push(get_StateCompressed())
//   PopState()             : set_StateCompressed(stateStack.Pop())
//   RangeSeeded(m,M,s)      : PushState(s) → Range(m,M) → PopState()
//
//   ⇒ PushState/PopState 把 (seed, iterations) **按位原样**写回，栈深度也回到原值。
//     RangeSeeded 对全局随机数流的**净影响为零**。
//   ⇒ 它是 (min, max, seed) 的**纯函数**；三个入参就是**完整**输入，缓存键 = 全部输入
//     ⇒ 缓存**在原理上不可能变陈旧**（这是少数能写出这种完整证明的模块之一）。

//     ⇒ 每条重试项的掷骰结果是**常量**，原版却每 tick 重算一次。
//   ⇒ 另外 set_Seed 的 ErrorOnce 在 RangeSeeded 内部**不可能触发**（刚 PushState，栈深 ≥1），
//     所以短路掉这次调用也不会少掉任何日志。
//
// 设计优先序：Prefix 精确锚点，不用 transpiler，不碰第三方挂载点。
//   ⚠ 为何不直接改 IncidentQueueTick：本模块只消除「重算一个常量」这一次调用，
//     而复刻 IncidentQueueTick 的 82 条指令（含 TryFire / Notify_TriedToFire / List::Remove
//     的时序）风险面大得多。在**被调用方**做纯函数记忆化，改动面最小且可证性最强。
//
// 生效性闸：本模块**不含**时间窗口 / 节奏门 / 计数门。
//   每次命中即消除一次 PushState/Range/PopState 往返；无「窗口 < 节奏 ⇒ 静默空转」的可能。
//
// 失败安全：一切不确定 ⇒ **原样放行**（return true）。任一异常 ⇒ Gate.Block 后放行。
//   缓存是**纯加速**结构：写失败只是退化成不优化，绝不影响返回值正确性。
//
// ❌ 显式不覆盖（写明以免复审误判为不一致）：


//    ① 按「别拿点名清单的瑕疵去否认真实成本」的原则，本模块修 int 重载；
//      float 重载**故意不打**（其 1.7 调用方只有 FloatRange::RandomInRangeSeeded /
//      StyleCategoryDef::GetStyleForThingDef / WorldObject.Draw|Print，均为冷路径，
//      记忆化无可测收益却把爆炸半径扩到样式/动画/世界绘制播种）。⇒ 该点名成员**未**被覆盖。
//   ② 同条点名的 `Storyteller::TryFire` / `StoryState::Notify_IncidentFired` **未被本模块消除**
//      —— 二者只在 833 分之一命中时执行，那是事件的**生产性路径**，删掉即改游戏行为。
//   ⇒ 4 条点名路径只作用 2 条 = 部分覆盖 ⇒ 按部分覆盖原则 + 行为风险 HIGH，本条目**终态 = 已结案 / D**。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G1699", "Rand.RangeSeeded(int,int,int) 固定种子掷骰记忆化（RNG 流净影响为零）", 1, HostGen.V17)]
    public static class G1699
    {
        public static ModuleState State;
        public const string ContractId = "G1699.D11.1.rangeseeded-memo.v1";

        public const string ContractDescription =
            "本模块消除重复计算成本中的一段：\n" +
            "  `TicksGame % 833 == Rand.RangeSeeded(0, 833, qi.FireTick)`\n" +
            "  —— 原报告原话「种子固定结果恒定却每tick重复求值RangeSeeded……绝大多数tick为纯掷骰」。\n" +
            "什么：1.7 IL 实读 IncidentQueueTick（codeSize=237 / 82 指令）显示该判定每 tick\n" +
            "  对每条重试项重算一次 `Rand.RangeSeeded(0,833,qi.FireTick)`，命中概率约 1/833，\n" +
            "  其余约 832/833 的 tick 纯粹是在重算一个**常量**。\n" +
            "为什么这个常量永远不变（完整实读证明，不是推测）：\n" +
            "  Verse.Rand 的可变静态字段恰好 4 个：seed / iterations / stateStack / tmpRange。\n" +
            "  get_StateCompressed = (ulong)seed | ((ulong)iterations << 32)；\n" +
            "  set_StateCompressed 把该 64 位**无损拆回** seed 与 iterations（双射）。\n" +
            "  PushState() = stateStack.Push(get_StateCompressed())；\n" +
            "  PopState()  = set_StateCompressed(stateStack.Pop())。\n" +
            "  ⇒ RangeSeeded(m,M,s) = {保存状态, 重设种子, 读一次, 原样写回}，\n" +
            "    对全局随机数流的**净影响为零**，它是 (min,max,seed) 的**纯函数**。\n" +
            "  ⇒ 三个入参就是完整输入 ⇒ 缓存键等于全部输入 ⇒ **缓存不可能变陈旧**。\n" +
            "  ⇒ 且 set_Seed 的 ErrorOnce 在本链内不可能触发（刚 PushState，栈深 ≥ 1），\n" +
            "    短路掉这次调用不会少掉任何日志。\n" +
            "怎么：Prefix 命中缓存即 ref __result 并 return false；未命中则 return true 交原版，\n" +
            "  再由 Postfix 把原版算出的值连同**完整入参三元组**写入 64 槽直接映射缓存。\n" +
            "  缓存槽存**不可变引用对象**（一次原子引用赋值）⇒ 无撕裂读；命中零分配，未命中一次分配。\n" +
            "安全阀：一切不确定 ⇒ 原样放行（return true）。任一异常 ⇒ Gate.Block 后放行。\n" +
            "  缓存是纯加速结构：写失败只退化成不优化，永不影响返回值正确性。\n" +
            "生效性：本模块不含时间窗口/节奏门/计数门 —— 每次命中即消除一次 RNG 往返，无静默空转可能。\n" +
            "程序集边界：Verse.Rand 在 **Assembly-CSharp.dll**（⛔ 不在 RimWorld.dll）—— 两个程序集都扫过。\n" +
            "全程序集调用点：RangeSeeded 共 14 个宿主方法 / 15 条 call 边（穿透 lambda 与迭代器 MoveNext，\n" +
            "  分母 73,321 方法 / UNREADABLE=0）；其中 IncidentQueueTick 每 tick 至多 1 次。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "本模块承载条目：**部分覆盖 ⇒ 行为风险 HIGH ⇒ 终态 = 已结案 / D，不记已修复**。\n" +
            "  该条目点名方法数 = 4，逐条交代：\n" +
            "  ① RimWorld.IncidentQueue::IncidentQueueTick() —— ✅ 已消除（IL 那次常量重算不再发生）。\n" +
            "  ② Verse.Rand::RangeSeeded(int32,int32,int32) —— ✅ 已消除（打的就是它本身）。\n" +
            "     ⚠ 条目点名的是 **float32,float32,int32** 重载，本模块**故意不打**它：\n" +
            "       条目描述的真实成本在 int 重载（IL 实读），float 重载 1.7 调用方全为冷路径，\n" +
            "       记忆化无可测收益却把爆炸半径扩到样式/动画/世界绘制播种。不因点名瑕疵销掉真实成本。\n" +
            "  ③ RimWorld.Storyteller::TryFire(FiringIncident,Boolean) —— ❌ 未消除（命中路径的生产性工作）。\n" +
            "  ④ RimWorld.StoryState::Notify_IncidentFired(FiringIncident) —— ❌ 未消除（同上）。\n" +
            "  ⇒ 4 条点名路径只作用 2 条 ⇒ 按部分覆盖原则 + 行为风险 HIGH 记「已结案 / D」。\n" +
            "  ⚠ 不判 A/B/C/D：点名清单瑕疵（float/int 重载写错）≠ 缺陷不存在。";

        // ---- 1.7 实测指纹（全部来自实读 IL，非引用其他分片数字）----
        private const int RangeSeededCodeSize = 19;
        private const int RangeSeededInsns = 7;

        
        private const int IncidentQueueTickCodeSize = 237;
        private const int IncidentQueueTickInsns = 82;
        private const int ModulusImmediate = 833;

        // 1.7 实读期望 opcode 序列（7 条全量比对）
        
        //   → 实际签名输出），且首版手写串漏了 DeclaringType（写成 `call:PushState`）
        //   被判据④拦下（opcode 序列不符）—— 锚点是活的，此处按实测值更正。
        private const string ExpectedSequence =
            "ldarg.2;call:Rand.PushState;ldarg.0;ldarg.1;call:Rand.Range;call:Rand.PopState;ret";

        private const string SyntheticCall = "G1699_SYNTHETIC_CALL_zzz";
        private const string SyntheticField = "g1699_synthetic_field_zzz";
        private const string SyntheticOp = "g1699_synthetic_opcode_zzz";
        private const string SyntheticMember = "RangeSeeded_G1699_SYNTHETIC_zzz";
        private const string PositiveProbe = "PopState";

        private const int CacheSlots = 64;          // 2 的幂；1.7 全库只有 15 条调用边，远不会打满

        private static int served, hits, misses, faults, blockedPath;

        // ── 缓存条目：不可变，引用赋值原子 ⇒ 并发下无撕裂读 ──
        private sealed class SeededIntEntry
        {
            public readonly int Min, Max, Seed, Value;
            public SeededIntEntry(int min, int max, int seed, int value)
            { Min = min; Max = max; Seed = seed; Value = value; }
        }

        private static readonly SeededIntEntry[] Cache = new SeededIntEntry[CacheSlots];

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(208)，四槽真实分支见 Prefix（Postfix仅回填不计槽）。
        private const int Slot = 207;

        // 三个入参全部参与哈希 —— 键即完整输入，这正是「不可能变陈旧」的机械形式。
        private static int SlotOf(int a, int b, int c)
        {
            uint h = (uint)a * 0x9E3779B1u;
            h ^= (uint)b * 0x85EBCA77u;
            h ^= (uint)c * 0xC2B2AE3Du;
            h ^= h >> 15;
            return (int)(h & (uint)(CacheSlots - 1));
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Rand), "RangeSeeded",
                                             new Type[] { typeof(int), typeof(int), typeof(int) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Rand)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(int)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(int)
                || ps[1].ParameterType != typeof(int) || ps[2].ParameterType != typeof(int))
                return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：命中即返回缓存值并完全短路 ──────────────────────────────────
        [HarmonyPatch(typeof(Rand), "RangeSeeded", new Type[] { typeof(int), typeof(int), typeof(int) })]
        private static bool Prefix(int minInclusive, int maxExclusive, int specialSeed, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                SeededIntEntry e = Cache[SlotOf(minInclusive, maxExclusive, specialSeed)];
                // 三元组全等才算命中：键即完整输入 ⇒ 命中即证明同参 ⇒ 值必然相同。
                if (e != null && e.Min == minInclusive && e.Max == maxExclusive && e.Seed == specialSeed)
                {
                    __result = e.Value;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;          // 未命中 ⇒ 交原版算（保持它对 RNG 流的完整往返，零风险）
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G1699.RangeSeeded/" + Gate.Desc(e));
                return true;          // 原样放行，绝不改变原版行为
            }
        }

        // ── Postfix：把原版算出的值连同完整入参写入缓存（只在未命中时才会走到这里）──
        //  ⚠ 沿用本工程既有形状（G1650 同款）：**每个补丁方法各自带一份 [HarmonyPatch]**，
        //    Postfix 靠方法名被识别，**不另加 [HarmonyPostfix]** 标记。
        [HarmonyPatch(typeof(Rand), "RangeSeeded", new Type[] { typeof(int), typeof(int), typeof(int) })]
        private static void Postfix(int minInclusive, int maxExclusive, int specialSeed, int __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                Cache[SlotOf(minInclusive, maxExclusive, specialSeed)] =
                    new SeededIntEntry(minInclusive, maxExclusive, specialSeed, __result);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1699.RangeSeeded.Postfix/" + Gate.Desc(e));
                // 缓存写失败只是退化成不优化，返回值已由原版给出 ⇒ 无需放行动作
            }
        }

        // ── Validate ───────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1699要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1699宿主代=" + Gate.HostGenerationName + "，锚点只在 1.7 取证过";

            MethodInfo rs = AccessTools.Method(typeof(Rand), "RangeSeeded",
                                              new Type[] { typeof(int), typeof(int), typeof(int) });

            // 判据①：目标形态 —— Verse.Rand 上名为 RangeSeeded 的成员恰好 2 个（int + float 重载）
            MethodInfo[] ms = typeof(Rand).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "RangeSeeded") overloads++;
            if (overloads != 2)
                return "G1699锚点失败：Rand 上名为 RangeSeeded 的成员=" + overloads +
                       "，要求恰好 2 个（int 与 float 重载各 1）。宿主换代，必须 Block。";
            if (rs == null)
                return "G1699锚点失败：RangeSeeded(int,int,int) 缺失或签名不匹配。";
            if (!rs.IsStatic || rs.ReturnType != typeof(int))
                return "G1699锚点失败：RangeSeeded(int,int,int) 形态不符 ⇒ 前缀签名将失效，必须 Block。";

            // 判据②【判据自证 A】：正对照 + 负对照
            int nPos = S062IlScan.CountCall(rs, PositiveProbe, "Rand");
            if (nPos <= 0)
                return "G1699锚点失败：【正对照】已知非零锚点 Rand::PopState 命中数=" + nPos +
                       "，解码器/计数器可能已失效 ⇒ 本模块全部 IL 结论作废，必须 Block。";
            int nNegCall = S062IlScan.CountCall(rs, SyntheticCall, "Rand");
            int nNegOp = S062IlScan.CountOp(rs, SyntheticOp);
            if (nNegCall != 0 || nNegOp != 0)
                return "G1699锚点失败：【负对照】编造成员计数不为 0（call=" + nNegCall +
                       " op=" + nNegOp + "）⇒ 正对照 nPos=" + nPos + " 不足以采信，必须 Block。";

            // 判据③：形状指纹
            int sz = S062IlScan.CodeSize(rs);
            if (sz != RangeSeededCodeSize)
                return "G1699锚点失败：RangeSeeded(int,int,int) 的 codeSize=" + sz + "，要求 " +
                       RangeSeededCodeSize + "。正对照 nPos=" + nPos + " 但形状已变，必须 Block。";
            int nIns = S062IlScan.CountInstructions(rs);
            if (nIns != RangeSeededInsns)
                return "G1699锚点失败：RangeSeeded(int,int,int) 的指令数=" + nIns + "，要求 " +
                       RangeSeededInsns + "，必须 Block。";

            // 判据④：等价性命门 —— 7 条指令逐条重新解码比对
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(rs, out ins, out derr))
                return "G1699锚点失败：RangeSeeded 解码失败：" + derr;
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
                return "G1699锚点失败：RangeSeeded 的 opcode 序列不符。\n  要求=" + ExpectedSequence +
                       "\n  实际=" + sig;

            // 判据⑤【RNG 中性门 · 本模块的立命之本】———————————————
            //  前提：Verse.Rand 声明的静态字段**恰好**是下面这 4 个。
            
            //    曾用 IsInitOnly 过滤掉它 ⇒ 可变字段数少算成 3，被判据拦下。
            //    正确判据是「**全部**声明静态字段的集合」，与 readonly 无关 —— 因为
            
            //    而非字段能不能被重新赋值。
            FieldInfo[] allFields = typeof(Rand).GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            bool sawSeed = false, sawIter = false, sawStack = false, sawTmp = false;
            string unexpected = "";
            for (int i = 0; i < allFields.Length; i++)
            {
                string fn = allFields[i].Name;
                if (fn == "seed") sawSeed = true;
                else if (fn == "iterations") sawIter = true;
                else if (fn == "stateStack") sawStack = true;
                else if (fn == "tmpRange") sawTmp = true;
                else unexpected += (unexpected.Length > 0 ? "," : "") + fn;
            }
            if (allFields.Length != 4 || !sawSeed || !sawIter || !sawStack || !sawTmp)
                return "G1699锚点失败：Rand 的静态字段集合变了（声明静态字段数=" + allFields.Length +
                       "，seed=" + sawSeed + " iterations=" + sawIter +
                       " stateStack=" + sawStack + " tmpRange=" + sawTmp +
                       " 多余=[" + unexpected + "]），要求恰好 {seed, iterations, stateStack, tmpRange}。" +
                       "新增字段会让 push/pop 不再等价于「完整还原 RNG 状态」，必须 Block。";

            MethodInfo push0 = AccessTools.Method(typeof(Rand), "PushState", new Type[0]);
            MethodInfo pop = AccessTools.Method(typeof(Rand), "PopState", new Type[0]);
            MethodInfo setSeed = AccessTools.Method(typeof(Rand), "set_Seed", new Type[] { typeof(int) });
            MethodInfo setSC = AccessTools.Method(typeof(Rand), "set_StateCompressed", new Type[] { typeof(ulong) });
            MethodInfo getSC = AccessTools.Method(typeof(Rand), "get_StateCompressed", new Type[0]);
            MethodInfo getInt = AccessTools.Method(typeof(Rand), "get_Int", new Type[0]);
            if (push0 == null || pop == null || setSeed == null || setSC == null || getSC == null || getInt == null)
                return "G1699锚点失败：Rand 的 RNG 状态成员有缺失，push/pop 还原链无法证明，必须 Block。";

            // ⑤a PushState() 保存、PopState() 写回 —— 两者必须成对且各恰好一次
            if (S062IlScan.CountCall(push0, "get_StateCompressed", "Rand") != 1 ||
                S062IlScan.CountCall(push0, "Push", "Stack`1") != 1)
                return "G1699锚点失败：PushState() 不再是「读 StateCompressed 后压栈」，必须 Block。";
            if (S062IlScan.CountCall(pop, "Pop", "Stack`1") != 1 ||
                S062IlScan.CountCall(pop, "set_StateCompressed", "Rand") != 1)
                return "G1699锚点失败：PopState() 不再是「弹栈后写回 StateCompressed」，" +
                       "RNG 状态无法按位还原，本模块的等价性前提失效，必须 Block。";

            // ⑤b 打包/解包是对 (seed, iterations) 的双射
            if (S062IlScan.CountField(getSC, "seed", "Rand") != 1 ||
                S062IlScan.CountField(getSC, "iterations", "Rand") != 1)
                return "G1699锚点失败：get_StateCompressed 不再恰好读 seed 与 iterations 各一次，必须 Block。";
            if (S062IlScan.CountField(setSC, "seed", "Rand") != 1 ||
                S062IlScan.CountField(setSC, "iterations", "Rand") != 1)
                return "G1699锚点失败：set_StateCompressed 不再恰好写 seed 与 iterations 各一次，" +
                       "按位还原不再成立，必须 Block。";

            // ⑤c 播种只动这两个字段；取随机数只推进 iterations 一次 —— 即「RNG 状态 = (seed, iterations)」
            if (S062IlScan.CountField(setSeed, "seed", "Rand") != 1 ||
                S062IlScan.CountField(setSeed, "iterations", "Rand") != 1 ||
                CountStoreToField(setSeed, "seed", "Rand") != 1 ||
                CountStoreToField(setSeed, "iterations", "Rand") != 1)
                return "G1699锚点失败：set_Seed 不再恰好各写一次 seed 与 iterations，必须 Block。";
            
            //   ⇒ iterations 被**引用两次**（1 读 1 写），seed 只 1 次。
            //   首版误按「iterations 引用恰好 1 次」断言，被判据拦下 —— 按实测值更正，
            //   并同时断言「对 Rand 字段的写恰好 1 次且目标是 iterations」，这才是
            //   「RNG 状态只被推进一格」这个真正要证明的性质。
            if (S062IlScan.CountField(getInt, "seed", "Rand") != 1 ||
                S062IlScan.CountField(getInt, "iterations", "Rand") != 2 ||
                CountStoreToField(getInt, "iterations", "Rand") != 1 ||
                CountStoreToField(getInt, "seed", "Rand") != 0)
                return "G1699锚点失败：get_Int 不再是「读 seed 一次、把 iterations 推进恰好一次」，" +
                       "RNG 状态的推进次数变了，必须 Block。";

            // ⑤d tmpRange 是共享暂存列表：本链**从不碰它**，故短路掉这次调用不改变它
            if (S062IlScan.CountField(rs, "tmpRange", "Rand") != 0 ||
                S062IlScan.CountField(push0, "tmpRange", "Rand") != 0 ||
                S062IlScan.CountField(pop, "tmpRange", "Rand") != 0 ||
                S062IlScan.CountField(getInt, "tmpRange", "Rand") != 0)
                return "G1699锚点失败：RangeSeeded 链开始触碰 tmpRange，短路将改变共享暂存状态，必须 Block。";

            // 判据⑥：成本结构门 —— IncidentQueueTick 侧确有待消除的常量重算
            MethodInfo iqt = AccessTools.Method(typeof(RimWorld.IncidentQueue), "IncidentQueueTick", new Type[0]);
            if (iqt == null) return "G1699锚点失败：IncidentQueueTick 缺失（所指重复计算路径的宿主消失），必须 Block。";
            if (S062IlScan.CodeSize(iqt) != IncidentQueueTickCodeSize ||
                S062IlScan.CountInstructions(iqt) != IncidentQueueTickInsns)
                return "G1699锚点失败：IncidentQueueTick 形状已变（codeSize=" + S062IlScan.CodeSize(iqt) +
                       " insns=" + S062IlScan.CountInstructions(iqt) + "），要求 " +
                       IncidentQueueTickCodeSize + "/" + IncidentQueueTickInsns + "，必须 Block。";
            int nRs = S062IlScan.CountCall(iqt, "RangeSeeded", "Rand");
            if (nRs != 1)
                return "G1699锚点失败：IncidentQueueTick 内 RangeSeeded 命中=" + nRs + "，要求 1，必须 Block。";
            // 种子必须来自队列条目的 FireTick —— 这才是「结果恒定」的根据
            if (S062IlScan.CountCall(iqt, "get_FireTick", "QueuedIncident") < 1)
                return "G1699锚点失败：IncidentQueueTick 不再从 QueuedIncident::get_FireTick 取种子，" +
                       "「结果恒定」的前提失效，必须 Block。";
            // ⚠ 不得凭留空的立即数下「常量是多少」的结论 —— 这里直接读 IL 字节。
            
            
            
            int mod0, mod1;
            string immErr;
            if (!ReadLongLdcI4(iqt, 0, out mod0, out immErr) ||
                !ReadLongLdcI4(iqt, 1, out mod1, out immErr))
                return "G1699锚点失败：读取 IncidentQueueTick 的长格式 ldc.i4 立即数失败：" + immErr;
            if (mod0 != ModulusImmediate || mod1 != ModulusImmediate)
                return "G1699锚点失败：IncidentQueueTick 的两个长格式 ldc.i4 实读为 " + mod0 + "/" + mod1 +
                       "，要求 " + ModulusImmediate + "/" + ModulusImmediate +
                       "（IL 取模数 / IL RangeSeeded 上界）。节拍变了必须 Block。";

            // 判据⑦：归属 + 合成成员负对照
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1699锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            if (tg[0].DeclaringType != typeof(Rand))
                return "G1699锚点失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName + "，要求 Verse.Rand。";
            if (AccessTools.Method(typeof(Rand), SyntheticMember, new Type[0]) != null)
                return "G1699锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        
        // ⚠ 不能用 CountField 代替：CountField 数的是**全部引用**（读+写）。
        
        //   若按「引用恰好 1 次」断言会误判 —— 已踩到并更正。
        private static int CountStoreToField(MethodBase mb, string fieldName, string declTypeName)
        {
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(mb, out ins, out derr)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "stfld" && ins[i].Op.Name != "stsfld") continue;
                FieldInfo f = ins[i].Operand as FieldInfo;
                if (f == null || f.Name != fieldName || f.DeclaringType.Name != declTypeName) continue;
                n++;
            }
            return n;
        }

        
        // ⚠⚠ 短格式坑（G1687 已实测踩到，同族）：C# 对 0~8 的小常量发 1 字节的
        
        
        
        
        private static bool ReadLongLdcI4(MethodBase mb, int ordinal, out int value, out string err)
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
                if (ins[i].Op.Name != "ldc.i4") continue;      
                if (seen != ordinal) { seen++; continue; }
                int off = ins[i].Offset;
                if (off < 0 || off + 5 > il.Length) { err = "ldc.i4 越界"; return false; }
                value = BitConverter.ToInt32(il, off + 1);       
                return true;
            }
            err = "未找到第 " + ordinal + " 个长格式 ldc.i4";
            return false;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            for (int i = 0; i < CacheSlots; i++) Cache[i] = null;
        }

        public static string Report()
        {
            return "G1699 受理=" + served + "｜命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜阻断=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1699 Rand.RangeSeeded 固定种子记忆化：受理=" + served + "，命中=" + hits +
                   "，未命中=" + misses + "，命中率=" + (served > 0 ? (100.0 * hits / served).ToString("F1") : "0.0") +
                   "%，异常=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
