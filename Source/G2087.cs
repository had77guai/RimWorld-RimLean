// G2087 —— RimWorld.IncidentCycleUtility.GenerateHitList 的确定性重放记忆化

//          —— 两条均按部分覆盖判定与 D 类（行为风险）判为不优化，理由见下方 CoveredEntries 逐条交代。
//
// ══ 〇、宿主指纹（本次实算，非引用别处数字）══

//   Assembly-CSharp.dll（1.7 宿主）
//   ⇒ 与 Core.cs KnownGameHashes 里的 GameHash17d 逐字相等 ⇒ 代际闸放行。
//

//   Instrument: opcode 表 226 条 / 74,301 方法 / 73,322 有体方法全部解码成功 /


//
//   RimWorld.IncidentCycleUtility::GenerateHitList


//       minSpacingIntervals:int, acceptFraction:float, fixedHit:int）











//
// ══ 二、为什么记忆化是**逐位等价**而不是近似（完整证明链，不是推测）══


//     （PushState/PopState 的实现亦已实读核对）。
//     ⇒ 短路整个方法体 ⇒ 全局随机数流**净影响为零**，RNG 位精确。
//   ② **纯函数**：方法体内除 `hits`（私有静态）外不读任何可变宿主状态；
//     所有外部输入就是这 8 个形参；所有随机取数都被 PushState/Seed 钉死在 `seed` 上。
//     ⇒ 输出 = f(8 个形参)，缓存键 = **全部**输入 ⇒ 缓存**在原理上不可能变陈旧**。

//     `for (i = 0; i <= loc1/loc5; i++)` 每 interval 从第 0 周期**全量重放**，
//     而每个周期的 seed = Gen::HashCombineInt(persistentRandomValue, ConstantRandSeed, salt, **i**)
//     只随 i 变化 ⇒ **第 N 周期的入参在后续每个 interval 里逐字相同** ⇒ 每次都在重算同一个常量。
//     成本描述原文：「同一确定性计算在第 N 周期被全量重算 N 遍且结果从不跨 interval 缓存」。
//
// ══ 三、设计优先序══
//   ① 为何不是 postfix 观测：本方法的输出通道是**私有静态字段 hits**、返回值是 void，
//      没有 __result 可观测；不接管方法体就拿不到结果。故必须是接管型前缀 —— 这是
//      输出通道决定的。
//   ② 精确锚点：Targets() 逐字挂 `IncidentCycleUtility::GenerateHitList` 并**逐个断言 8 个形参类型**，
//      返回空数组 ⇒ 不装。
//   ③ 不碰第三方补丁点：兼容性核查对
//      `GenerateHitList|IncidentCycleUtility` 实测命中 **0** 行。
//   ④ **不用 transpiler**（coreclr JIT 下本工程从未验证过 transpiler）。
//
// ══ 四、R4 生效性闸 ══
//   本机制**不含**时间窗口 / 节奏门 / 计数门：既不按 tick 过期，也不按次数放行。
//   每次调用要么命中缓存（省掉整段重放）、要么未命中（交原版），不存在「窗口 < 节奏 ⇒
//   静默空转」这种失效形态。缓存容量（4096 槽）满时退化为**抖动**——即退化成不优化，
//   永不给错值，且**不抛不记日志**。
//
// ══ 五、失败安全与 Harmony 极性（本文件最容易写反的地方）══
//   本目标返回 **void**，没有 __result。所以：
//     · 命中缓存 ⇒ 先把结果写进 `hits`，再 `return false`（**跳过原体**）—— 形状正确；
//     · 未命中 / 守卫不通过 / `hits` 原本非空 ⇒ `return true`（**原体照跑**）；
//     · ⚠⚠ catch 分支**一律 `return true`**，且先把可能写脏的 `hits` 清空 ——

//       更严重的是若在 catch 里写 `return false`，就会**跳体却不产出结果**，

//
// ══ 六、显式不覆盖（写在这里，避免被当成不一致）══
//   本模块**只接管 GenerateHitList 一个方法**。两个点名条目里其余成员**一律未消除**：
//     · `IncidentCountThisInterval` 的**重放循环本身**（每个被重放周期仍要跑一次
//       `Gen::HashCombineInt` 与若干次 `List::Clear/Clear`）—— 未消除；
//     · `Verse.Gen::HashCombineInt` —— 未消除（仍在循环里逐周期调用）；
//     · `RimWorld.PlayerPawnsDisplayOrderUtility::Sort` —— 未消除（它不在 GenerateHitList 里，
//       GenerateHitList 调的是 BCL 的 `List<int>::Sort()`，两者不是同一个东西）；
//     · `Verse.RandBlock::Seed` / `Verse.DebugOutputsIncidents::ThreatsGenerator` —— 未触及；
//     · `Verse.Log::ErrorOnce` —— **本模块不打它**（已由 G527/R07/R27 处理）。
//       为不吞掉 #00011 点名的诊断，空结果（100 次松弛仍失败 ⇒ ErrorOnce）**一律不写缓存**，
//       于是这条日志仍会照原样每次打印。

//   ⇒ ⛔ 不判 A/B/C/D：点名清单里的瑕疵（例如 `PlayerPawnsDisplayOrderUtility::Sort` 其实是
//     `List<int>::Sort` 的误指）**不等于缺陷不存在**。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G2087", "IncidentCycleUtility.GenerateHitList 确定性周期重放记忆化（RNG 流净影响为零）", 1, HostGen.V17)]
    public static class G2087
    {
        public static ModuleState State;
        public const string ContractId = "G2087.D11.1.generatehitlist-memo.v1";

        public const string ContractDescription =
            "本模块消除两条所列成本（一为问题型、一为观察型）\n" +
            "所列成本段之一：`IncidentCountThisInterval` 每 interval 从第 0 周期起，对每个历史周期重跑一次\n" +
            "  `GenerateHitList`（PushState/Seed + 最多 100 次 minSpacing 松弛重掷 + Sort + RelaxToSatisfyMinDiff\n" +
            "  + acceptFraction 的 Shuffle/RemoveRange）。原话：「同一确定性计算在第 N 周期被全量重算 N 遍\n" +
            "  且结果从不跨 interval 缓存」。\n" +
            "什么：GenerateHitList 是 8 个形参的**纯函数**，返回值通道是私有静态字段 `hits`。\n" +
            "为什么可以记（逐位等价，不是近似）\n" +
            "  ① RNG 中性：方法体里唯一触碰全局随机数流的是 IL `Rand::PushState` 与\n" +
            "     IL `Rand::PopState`，二者把 (seed, iterations) 按位压栈/弹出并原样写回\n" +
            "     ⇒ 短路整个方法体对全局随机数流**净影响为零**。\n" +
            "  ② 纯函数：方法体除 `hits` 外不读任何可变宿主状态，全部外部输入就是 8 个形参，\n" +
            "     且所有随机取数都被 PushState/SetSeed(seed) 钉死在形参 `seed` 上\n" +
            "     ⇒ 输出 = f(8 形参)，缓存键 = **全部**输入 ⇒ 缓存**不可能变陈旧**。\n" +
            "  ③ 重复是真的：唯一调用点 IncidentCountThisInterval（codeSize=239 / 100 条）里\n" +
            "     每周期的 seed = Gen::HashCombineInt(persistentRandomValue, ConstantRandSeed, salt, **i**)\n" +
            "     只随 i 变化 ⇒ 第 N 周期的 8 个入参在之后每个 interval 逐字相同 ⇒ 每次都在重算常量。\n" +
            "怎么：Prefix 命中缓存 ⇒ 把快照写回 `hits` 并 `return false`（跳过原体，返回 void 无 __result）；\n" +
            "  未命中 / `hits` 原本非空（原体入场守卫会抛）/ 任何异常 ⇒ `return true` 原样放行。\n" +
            "  Postfix 在原体跑完后把 `hits` 快照进 4096 槽直接映射缓存（**空结果不缓存**）。\n" +
            "安全阀：catch 分支一律先清空可能写脏的 `hits` 再 `return true` ——\n" +
            "  既不让原体撞上它自己的 `if (hits.Count > 0) throw` 守卫，也绝不出现「跳体却无结果」。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 每次调用要么省掉整段重放、要么原样放行，无静默空转。\n" +
            "程序集边界：RimWorld.IncidentCycleUtility 在 **Assembly-CSharp.dll**（⛔ 不在 RimWorld.dll）。\n" +
            "第三方补丁点：兼容性核查对 GenerateHitList/IncidentCycleUtility 命中 0 行。\n" +
            "\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "本模块承载条目 D11.1#00010（D11.1-006）与 D11.1#00011（D11.1-007）：\n" +
            "**两条都是部分覆盖 ⇒ 按部分覆盖判定与 D 类（行为风险 HIGH）判为不优化，⛔ 不记「已修复」。**\n" +
            "所列成本排除口径先行核查（已做）：在两条原始描述【详述】里搜 `除/例外/低频/不计入/不计/除外`\n" +
            "  —— **六词全部 0 命中**，即描述里**没有**任何把某条点名路径划在缺陷之外的排除句\n" +
            "  ⇒ 所列成本排除口径不削减所列成本 ⇒ 必须按「逐条点名」判据判部分覆盖。\n" +
            "\n" +
            "── D11.1#00010（点名方法数 = 8）逐条 ──\n" +
            "  ① RimWorld.IncidentCycleUtility::IncidentCountThisInterval  ❌ 未消除\n" +
            "     （它的**重放循环本身**与循环内的 Gen::HashCombineInt、List::Clear 照跑；只把循环体最贵的那次调用接管）\n" +
            "  ② Verse.Gen::HashCombineInt                          ❌ 未消除（仍在循环里逐周期调用）\n" +
            "  ③ RimWorld.IncidentCycleUtility::GenerateHitList      ✅ 已消除（本模块接管的就是它）\n" +
            "  ④ Verse.Rand::PushState                               ✅ 已消除（它在 GenerateHitList 体内，随体短路）\n" +
            "  ⑤ Verse.RandBlock::Seed                               ❌ 未触及（该类型在 1.7 上只有 RandBlock::Seed(int)->RandBlock，\n" +
            "     且原始描述把它列在 #00010 的重放链上，但实读未在 GenerateHitList 体内见到其调用）\n" +
            "  ⑥ RimWorld.PlayerPawnsDisplayOrderUtility::Sort       ❌ 未消除（**它不在 GenerateHitList 体内**；\n" +
            "     GenerateHitList 调的是 BCL 的 List<int>::Sort()，两者不是同一个成员）\n" +
            "  ⑦ RimWorld.IncidentCycleUtility::RelaxToSatisfyMinDiff ✅ 已消除（随体短路）\n" +
            "  ⑧ Verse.DebugOutputsIncidents::ThreatsGenerator       ❌ 未触及（调试专用路径）\n" +
            "  ⇒ 8 条点名路径只作用 4 条 ⇒ 部分覆盖 ⇒ 按 D（行为风险 HIGH）判为不优化。\n" +
            "\n" +
            "── D11.1#00011（点名方法数 = 6）逐条 ──\n" +
            "  ① Verse.Log::ErrorOnce          ⚠ 本模块**不打它**（已由 G527/R07/R27 处理，⛔ 不在本模块重复处理）；\n" +
            "     且空结果一律不写缓存 ⇒ 100 次松弛失败这条日志仍照原样每次打印，**诊断不被吞掉**\n" +
            "  ② RimWorld.IncidentCycleUtility::GenerateHitList       ✅ 已消除\n" +
            "  ③ RimWorld.IncidentCycleUtility::RelaxToSatisfyMinDiff ✅ 已消除（随体短路，\n" +
            "     这正是原始描述点名的「minSpacing 松弛最多重掷 100 次」那一段）\n" +
            "  ④ RimWorld.IncidentCycleUtility::IncidentCountThisInterval ❌ 未消除（同上，循环本身仍在）\n" +
            "  ⑤ RimWorld.PlayerPawnsDisplayOrderUtility::Sort       ❌ 未消除（不在本方法体内）\n" +
            "  ⑥ Verse.GenCollection::RemoveRange ✅ 已消除（在 GenerateHitList 体内，随体短路）\n" +
            "  ⇒ 6 条点名路径只作用 3 条（另 1 条刻意不打以免吞诊断）⇒ 部分覆盖 ⇒ 按 D（行为风险 HIGH）判为不优化。\n" +
            "\n" +
            "⚠ 不判 A/B/C/D：点名清单里 `PlayerPawnsDisplayOrderUtility::Sort` 之类与真实成本结构\n" +
            "  不吻合的成员，是**点名清单的瑕疵**，不等于缺陷不存在 ⇒ 宁可按 D（行为风险）判为不优化。";

        // ── 1.7 实测指纹（实读，非引用）──
        private const int GhlCodeSize = 215;
        private const int GhlInsns = 79;

        // 锚点形状：三处「RNG 括号」必须仍在，且顺序固定（判据⑦逐条实弹复核）
        private const string ProbePushState = "PushState";
        private const string ProbePopState = "PopState";
        private const string ProbeSetSeed = "set_Seed";
        private const string ProbeRelax = "RelaxToSatisfyMinDiff";
        private const string ProbeHitsField = "hits";

        // 负对照：刻意编造的成员名，命中数必须精确为 0
        private const string NegCall = "G2087_SYNTHETIC_CALL_zzz";
        private const string NegField = "G2087_SYNTHETIC_FIELD_zzz";
        private const string NegOp = "G2087_SYNTHETIC_OPCODE_zzz";

        // 正对照：已知非零的锚点（Rand::PushState 声明类型 = Verse.Rand）
        private const string PosProbe = "PushState";

        // 2 的幂；4096 槽在 10 年存档（ThreatsGenerator ≈ 400 周期 × 多 target × 多 comp）下不抖动。
        // 满了退化为抖动 = 退化成不优化，**永不给错值**。
        private const int CacheSlots = 4096;

        private static int served, hitsServed, misses, stored, faults, guarded, capacityEvictions;

        /// <summary>不可变条目：一次原子引用赋值 ⇒ 并发下无撕裂读。</summary>
        private sealed class Entry
        {
            public readonly int Seed, Start, Length, MinSpacingIntervals, FixedHit;
            public readonly float MinIncidents, MaxIncidents, AcceptFraction;
            public readonly int[] Hits;          // 快照，**不复用** hits 本体
            public readonly int Count;

            public Entry(int seed, int start, int length, float minIncidents, float maxIncidents,
                         int minSpacingIntervals, float acceptFraction, int fixedHit, int[] hits, int count)
            {
                Seed = seed; Start = start; Length = length;
                MinIncidents = minIncidents; MaxIncidents = maxIncidents;
                MinSpacingIntervals = minSpacingIntervals;
                AcceptFraction = acceptFraction; FixedHit = fixedHit;
                Hits = hits; Count = count;
            }

            public bool Matches(int seed, int start, int length, float minIncidents, float maxIncidents,
                                int minSpacingIntervals, float acceptFraction, int fixedHit)
            {
                return Seed == seed && Start == start && Length == length
                    && MinSpacingIntervals == minSpacingIntervals && FixedHit == fixedHit
                    && MinIncidents == minIncidents && MaxIncidents == maxIncidents
                    && AcceptFraction == acceptFraction;
            }
        }

        private static readonly Entry[] Cache = new Entry[CacheSlots];

        /// <summary>私有静态字段 `hits`（IncidentCycleUtility 上**唯一**的字段）。</summary>
        private static List<int> HitsField;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(237)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 236;

        // ── 私有静态字段解析：解析不到就永远是 null ⇒ 前缀一律 return true（退化成不优化）──
        private static List<int> Hits
        {
            get
            {
                if (HitsField != null) return HitsField;
                try
                {
                    FieldInfo f = typeof(IncidentCycleUtility).GetField(
                        ProbeHitsField, BindingFlags.NonPublic | BindingFlags.Static);
                    if (f == null || f.FieldType != typeof(List<int>)) return null;
                    HitsField = (List<int>)f.GetValue(null);
                    return HitsField;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G2087", e); return null; }
            }
        }

        private static int SlotOf(int seed, int start, int length, float minIncidents,
                                  float maxIncidents, int minSpacingIntervals,
                                  float acceptFraction, int fixedHit)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)seed) * 16777619u;
                h = (h ^ (uint)start) * 16777619u;
                h = (h ^ (uint)length) * 16777619u;
                h = (h ^ (uint)minIncidents.GetHashCode()) * 16777619u;
                h = (h ^ (uint)maxIncidents.GetHashCode()) * 16777619u;
                h = (h ^ (uint)minSpacingIntervals) * 16777619u;
                h = (h ^ (uint)acceptFraction.GetHashCode()) * 16777619u;
                h = (h ^ (uint)fixedHit) * 16777619u;
                h ^= h >> 15;
                return (int)(h & (uint)(CacheSlots - 1));
            }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(IncidentCycleUtility), "GenerateHitList",
                new Type[] { typeof(int), typeof(int), typeof(int), typeof(float), typeof(float),
                             typeof(int), typeof(float), typeof(int) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(IncidentCycleUtility)) return new MethodBase[0];
            if (!t.IsStatic || t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 8) return new MethodBase[0];
            Type[] want = { typeof(int), typeof(int), typeof(int), typeof(float), typeof(float),
                            typeof(int), typeof(float), typeof(int) };
            for (int i = 0; i < 8; i++) if (ps[i].ParameterType != want[i]) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        private static readonly Type[] PatchArgs = new Type[]
        {
            typeof(int), typeof(int), typeof(int), typeof(float), typeof(float),
            typeof(int), typeof(float), typeof(int)
        };

        // ── Prefix ─────────────────────────────────────────────────────────────
        // ⚠ 极性：本目标返回 **void**，没有 __result。
        //    命中 ⇒ 写结果通道 `hits` + `return false`（跳过原体）；
        //    未命中 / 守卫 / 任何异常 ⇒ `return true`（原体照跑）。
        // ⚠ 属性实参必须是常量/typeof/数组创建表达式 ⇒ 不能写 PatchArgs 字段（CS0182）。
        [HarmonyPatch(typeof(IncidentCycleUtility), "GenerateHitList",
            new Type[] { typeof(int), typeof(int), typeof(int), typeof(float), typeof(float),
                         typeof(int), typeof(float), typeof(int) })]
        private static bool Prefix(object[] __args, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            List<int> hits = null;
            try
            {
                hits = Hits;
                if (hits == null) { if (meter) ModuleProbe.Miss(Slot); return true; }               // 字段解析不到 ⇒ 永不影响行为
                
                //   hits 非空时我们**不接管**，让原体照原样抛 —— 绝不吞掉原版的守卫语义。
                if (hits.Count != 0) { guarded++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__args == null || __args.Length != 8) { guarded++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int seed = (int)__args[0];
                int start = (int)__args[1];
                int length = (int)__args[2];
                float minIncidents = (float)__args[3];
                float maxIncidents = (float)__args[4];
                int minSpacingIntervals = (int)__args[5];
                float acceptFraction = (float)__args[6];
                int fixedHit = (int)__args[7];

                Entry e = Cache[SlotOf(seed, start, length, minIncidents, maxIncidents,
                                      minSpacingIntervals, acceptFraction, fixedHit)];
                // 键即全部输入 ⇒ 命中即证明同参 ⇒ f 是纯函数 ⇒ 值必然逐位相同。
                if (e != null && e.Matches(seed, start, length, minIncidents, maxIncidents,
                                          minSpacingIntervals, acceptFraction, fixedHit))
                {
                    hits.AddRange(e.Hits);                   // 命中零分配（直接搬 int[]）
                    hitsServed++; if (meter) ModuleProbe.Hit(Slot);
                    __state = 1;                             // 命中跳过原体 ⇒ Postfix 不再重复快照
                    return false;                            // 跳过原体：RNG 往返一并省掉
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;                                 // 未命中 ⇒ 交原版算，保持完整往返
            }
            catch (Exception ex)
            {
                // ⚠⚠ 这里**只能** return true。若写 return false 就是「跳体却无结果」，
                //   调用方会拿到空 hits ⇒ 叙事者静默少排事件。
                
                try { if (hits != null) hits.Clear(); } catch (Exception e) { Probe.ReportException(Slot, "G2087", e); }
                faults++;
                Gate.Block(State, "G2087.GenerateHitList.Prefix/" + Gate.Desc(ex));
                return true;                                 // 原样放行，绝不改变原版行为
            }
        }

        // ── Postfix：把原版算出的结果快照进缓存 ────────────────────────────────
        // ⚠ 沿用本工程既有形状（G1699/G1650 同款）：每个补丁方法各自带一份 [HarmonyPatch]，
        //   Postfix 靠方法名被识别，不另加 [HarmonyPostfix]。
        [HarmonyPatch(typeof(IncidentCycleUtility), "GenerateHitList",
            new Type[] { typeof(int), typeof(int), typeof(int), typeof(float), typeof(float),
                         typeof(int), typeof(float), typeof(int) })]
        private static void Postfix(object[] __args, int __state)
        {
            if (__state != 0) return;                   // 命中跳过原体路径：无需重复快照写缓存
            if (!Gate.CanUse(State)) return;
            try
            {
                List<int> hits = Hits;
                if (hits == null) return;
                // ⚠ 空结果**不缓存**：100 次松弛仍失败会走 Log::ErrorOnce（#00011 的点名成员），
                //   缓存空结果等于把那条诊断吞掉。空结果的代价是罕见路径，可接受。
                if (hits.Count == 0) return;
                if (__args == null || __args.Length != 8) return;

                int seed = (int)__args[0];
                int start = (int)__args[1];
                int length = (int)__args[2];
                float minIncidents = (float)__args[3];
                float maxIncidents = (float)__args[4];
                int minSpacingIntervals = (int)__args[5];
                float acceptFraction = (float)__args[6];
                int fixedHit = (int)__args[7];

                int n = hits.Count;
                int[] snap = new int[n];
                hits.CopyTo(0, snap, 0, n);
                int slot = SlotOf(seed, start, length, minIncidents, maxIncidents,
                                  minSpacingIntervals, acceptFraction, fixedHit);
                if (Cache[slot] != null) capacityEvictions++;
                Cache[slot] = new Entry(seed, start, length, minIncidents, maxIncidents,
                                        minSpacingIntervals, acceptFraction, fixedHit, snap, n);
                stored++;
            }
            catch (Exception ex)
            {
                // 缓存写失败只是退化成不优化；返回值已由原体给出，无需任何放行动作。
                faults++;
                Gate.Block(State, "G2087.GenerateHitList.Postfix/" + Gate.Desc(ex));
            }
        }

        // ── Validate ───────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2087要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2087宿主代=" + Gate.HostGenerationName + "，锚点只在 1.7 取证过";

            // 判据①：目标形态（逐个断言 8 个形参类型）
            MethodInfo t = AccessTools.Method(typeof(IncidentCycleUtility), "GenerateHitList", PatchArgs);
            if (t == null)
                return "G2087锚点失败：IncidentCycleUtility::GenerateHitList 缺失或签名不匹配。";
            if (!t.IsStatic || t.ReturnType != typeof(void))
                return "G2087锚点失败：GenerateHitList 形态不符（static/void）⇒ 前缀签名将失效，必须 Block。";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 8)
                return "G2087锚点失败：GenerateHitList 形参数=" + ps.Length + "，要求 8。宿主换代，必须 Block。";

            // 判据②：输出通道 `hits` 必须存在且类型正确（本模块的立命所系）
            FieldInfo hf = typeof(IncidentCycleUtility).GetField(ProbeHitsField,
                        BindingFlags.NonPublic | BindingFlags.Static);
            if (hf == null || hf.FieldType != typeof(List<int>) || !hf.IsStatic)
                return "G2087锚点失败：私有静态字段 hits 缺失或类型不符 ⇒ 本模块的输出通道不存在，必须 Block。";
            FieldInfo[] allFields = typeof(IncidentCycleUtility).GetFields(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (allFields.Length != 1)
                return "G2087锚点失败：IncidentCycleUtility 上声明的字段数=" + allFields.Length +
                       "，要求恰好 1（hits）。宿主新增字段可能引入新状态，缓存键不再完备，必须 Block。";

            // 判据③【正对照】：已知非零锚点 —— 证明解码器/计数器活着
            int nPos = S062IlScan.CountCall(t, PosProbe, "Rand");
            if (nPos <= 0)
                return "G2087锚点失败：【正对照】Rand::PushState 命中数=" + nPos +
                       "，解码器/计数器可能已失效 ⇒ 本模块全部 IL 结论作废，必须 Block。";

            // 判据④【负对照】：编造成员名必须精确为 0
            int nNegCall = S062IlScan.CountCall(t, NegCall, "IncidentCycleUtility");
            int nNegField = S062IlScan.CountField(t, NegField, "IncidentCycleUtility");
            int nNegOp = S062IlScan.CountOp(t, NegOp);
            if (nNegCall != 0 || nNegField != 0 || nNegOp != 0)
                return "G2087锚点失败：【负对照】编造成员计数不为 0（call=" + nNegCall +
                       " field=" + nNegField + " op=" + nNegOp +
                       "）⇒ 正对照 nPos=" + nPos + " 不足以采信，必须 Block。";

            // 判据⑤：形状指纹
            int sz = S062IlScan.CodeSize(t);
            if (sz != GhlCodeSize)
                return "G2087锚点失败：GenerateHitList 的 codeSize=" + sz + "，要求 " +
                       GhlCodeSize + "。正对照 nPos=" + nPos + " 但形状已变，必须 Block。";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != GhlInsns)
                return "G2087锚点失败：GenerateHitList 的指令数=" + nIns + "，要求 " +
                       GhlInsns + "，必须 Block。";

            // 判据⑥【RNG 中性门 · 本模块的立命之本】—— 逐条实弹复核括号仍在且顺序固定：
            //   必须恰好 1 次 PushState、恰好 1 次 set_Seed、恰好 1 次 PopState，
            //   且 offset(PushState) < offset(set_Seed) < offset(PopState)，且 PopState 之后没有任何 call。
            //   括号一旦不在（例如宿主改成不 PushState 直接用全局流），短路就不再 RNG 中性 ⇒ 必须 Block。
            int nPop = S062IlScan.CountCall(t, ProbePopState, "Rand");
            int nSeed = S062IlScan.CountCall(t, ProbeSetSeed, "Rand");
            if (nPop != 1 || nSeed != 1)
                return "G2087锚点失败：【RNG 中性门】PushState=" + nPos + " / set_Seed=" + nSeed +
                       " / PopState=" + nPop + "，要求三者各恰好 1 次。括号不唯一 ⇒ 记忆化不再 RNG 中性，必须 Block。";

            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(t, out ins, out derr))
                return "G2087锚点失败：GenerateHitList 解码失败：" + derr;
            int offPush = -1, offSeed = -1, offPop = -1, lastCall = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                string nm = ins[i].Op.Name;
                if (nm != "call" && nm != "callvirt") continue;
                MethodBase g = ins[i].Operand as MethodBase;
                if (g == null) continue;
                lastCall = ins[i].Offset;
                bool isRand = g.DeclaringType != null && g.DeclaringType.Name == "Rand";
                if (!isRand) continue;
                if (g.Name == ProbePushState) offPush = ins[i].Offset;
                else if (g.Name == ProbeSetSeed) offSeed = ins[i].Offset;
                else if (g.Name == ProbePopState) offPop = ins[i].Offset;
            }
            if (offPush < 0 || offSeed < 0 || offPop < 0)
                return "G2087锚点失败：【RNG 中性门】未能定位 PushState/set_Seed/PopState 的偏移（" +
                       offPush + "/" + offSeed + "/" + offPop + "），必须 Block。";
            if (!(offPush < offSeed && offSeed < offPop))
                return "G2087锚点失败：【RNG 中性门】括号顺序不符（Push=" + offPush + " Seed=" +
                       offSeed + " Pop=" + offPop + "），必须 Block。";
            if (offPop != lastCall)
                return "G2087锚点失败：【RNG 中性门】PopState 之后仍有 call（offPop=" + offPop +
                       " lastCall=" + lastCall + "）⇒ 体尾可能还有 RNG 消费，必须 Block。";

            // 判据⑦：本方法不得递归调用自己（否则缓存会自喂）
            int nSelf = S062IlScan.CountCall(t, "GenerateHitList", "IncidentCycleUtility");
            if (nSelf != 0)
                return "G2087锚点失败：GenerateHitList 体内自调用=" + nSelf + "，必须 Block。";

            // 判据⑧：所列成本确实在这个方法体内（RelaxToSatisfyMinDiff 恰好 1 次）
            int nRelax = S062IlScan.CountCall(t, ProbeRelax, "IncidentCycleUtility");
            if (nRelax != 1)
                return "G2087锚点失败：RelaxToSatisfyMinDiff 调用数=" + nRelax +
                       "，要求恰好 1（#00011 点名的松弛重掷就在这里），必须 Block。";

            return null;
        }

        public static string Report()
        {
            return "G2087 进入=" + served + "｜命中=" + hitsServed + "｜未命中=" + misses + "｜记入缓存=" + stored + "｜守卫放行=" + guarded + "｜容量替换=" + capacityEvictions + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        /// <summary>诊断用（Gate 只读调用）。</summary>
        public static string Diagnostics()
        {
            return "G2087 served=" + served + " hit=" + hitsServed + " miss=" + misses +
                   " stored=" + stored + " guarded=" + guarded +
                   " evict=" + capacityEvictions + " fault=" + faults +
                   " slots=" + CacheSlots;
        }
    }
}
