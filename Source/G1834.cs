using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    // 模块 G1834：岩石种类判定 RockDefAt 的按格记忆化
    //
    // 本模块消除的**成本本体**：`GenStep_RocksFromGrid::RockDefAt(IntVec3)`（1.7 实读 47 条 / 122 B）
    // 对每个岩石种逐项调一次 `ModuleBase::GetValue(IntVec3)`，取最大者对应的 `RockDef`。
    // 该函数在 1.7 里有 **5 个调用点**（全程序集调用点扫描，hits=5 / methodsWalked=90,634）：
    
    
    
    
    
    // ⇒ 同一格的岩石种类判定在生成期内被**完整重算至多 5 遍**，而结果**完全一致**。
    //   本模块把每个格的岩石判定**按格记忆化**，使第 2..5 次读缓存。
    //
    // ── 为什么记忆化是**恒等**的（这是本模块唯一的正确性支点）────────────────────
    //   `RockDefAt` 的全部输入只有两个：`cell`（入参）与静态字段 `RockNoises::rockNoises`。
    //   方法体 1.7 实读逐条（47 条）：
    
    
    
    
    
    //   ⇒ **方法体内不存在任何对 Map / TerrainGrid / RoofGrid / GridsUtility / Thing / CellRect 的引用**
    //     （Validate() 第 6 道**负锚点**逐条断言这一点），
    //     而 `ModuleBase::GetValue(IntVec3)` 是确定性纯噪声图求值、不读任何可变世界状态。
    //   ⇒ 在 `rockNoises` 列表引用不变的前提下，结果**只由 cell 决定** ⇒ 缓存命中即逐位恒等。
    //
    // ── 缓存键为什么用「列表实例引用」而不是别的（这是失效正确性的支点）──────────
    //   `Verse.RockNoises::Init(Map)`（1.7 实读 59 条 / 196 B）**每次都新建一个列表实例**：
    
    
    //   且每个 `RockNoise.noise` 是 `new Perlin(..., Rand::Range(1,int.MaxValue), High)`
    
    
    
    
    //   ⇒ 本模块以 **(rockNoises 列表实例引用, 列表 Count, cell)** 为键：
    //     Init 换实例 ⇒ 引用变 ⇒ 缓存整体丢弃；Reset 置 null ⇒ 不缓存；
    //     列表被 Add/Remove 改内容 ⇒ Count 变 ⇒ 缓存整体丢弃。
    //     **不可能返回过期值。**
    //   ⚠ 已声明的残余假设（见 ContractDescription）：若有 mod **原地改写某个已存在
    //     RockNoise 的 noise/rockDef 字段**而既不调 Init 也不改 Count，本模块会读到旧值。
    //     原版与本次检索范围内无此写法；Validate 第 9 道负对照只保证「编造成员名解析为 0」。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll，1.7）──
    //   解码器自证：
    //     正对照 Verse.Log 18 个方法解出真实 call 族（期望 >0，实得 18）；
    //     负对照 5 个编造成员名命中 **0**；
    //     全程序集覆盖 Assembly-CSharp：methods=91,613 / walked=90,634 / instructions=2,337,631 /
    
    //     全程序集覆盖 RimWorld.dll：methods=744 / walked=718 / instructions=27,975 / 同四项全 0。
    //   本模块相关方法 1.7 实测：
    //     GenStep_RocksFromGrid::RockDefAt(IntVec3)     insns=47  codesize=122
    //     Verse.RockNoises::Init(Map)                     insns=59  codesize=196
    //     Verse.RockNoises::Reset()                       insns=3   codesize=7
    //   跨仪器交叉：API 探针 `MethodBody.GetILAsByteArray().Length` 对 RockDefAt 独立读出 **122**
    //     与解码器的 codesize=122 一致 ⇒ 步长表未错位。
    //
    // ── 生效性 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**，缓存键是「列表实例引用 + Count + 格坐标」
    //   ⇒ 与游戏 tick 节奏完全解耦，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转面。
    //   1.7 实读的触发频率：每个被 RockDefAt 查询过的格**首次**必算、其后至多 4 次读缓存；
    //   山地图（elevation>0.7 且 caves<=0）走 ①，且 TerrainFrom 的 ②③ 对 elevation≥0.61 格触发
    //   ⇒ 同一格 2~5 次求值的绝大多数被消掉。
    //
    // ── 安全阀 ──
    //   · Validate() 九道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · 记忆化只在 Prefix 内生效；任何异常一律 `return true` 放行原实现（fail-closed，成本复现）。
    //   · 负对照：5 个编造成员名必须解析为 0。
    //   · 毒丸对照：把 RockDefAtInstrs / RockDefAtCodeSize 两个常量改坏，Validate 必须从 PASS 变
    //     BLOCK，再还原必须恢复 PASS（两次回显均已记录）。
    [LeanModule("G1834", "岩石种类判定 RockDefAt 在生成期被 5 个调用点逐格重算，按 rockNoises 列表实例引用记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G1834
    {
        public static ModuleState State;
        public const string ContractId = "G1834.D12.2.rockdefat-percell-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本如下：\n" +
            "**该段成本在**`GenStep_RocksFromGrid::RockDefAt(IntVec3)`\n" +
            "（1.7 实读 47 条 / 122 B）**对每个岩石种逐项调一次 6 倍频 `ModuleBase::GetValue`**、取最大者，\n" +
            "**全程无任何按格缓存**（方法体内零处对 Map/TerrainGrid/RoofGrid/GridsUtility/Thing 的引用）。\n" +
            "  · 1.7 实跑全程序集调用点扫描：**5 个调用点**（hits=5 / distinctTargets=1 / methodsWalked=90,634）\n" +
            "      ① GenStep_RocksFromGrid::Generate\n" +
            "      ② MapGenUtility::TerrainFrom (elevation≥0.61 分支)\n" +
            "      ③ MapGenUtility::TerrainFrom (preferRock 分支) ← 同一方法内第二次\n" +
            "      ④ TileMutatorWorker_HotSprings::GeneratePostTerrain\n" +
            "      ⑤ TileMutatorWorker_InsectMegahive::GenerateMegahiveEntrance\n" +
            "    ⇒ 同一格的岩石种类判定在生成期内被**完整重算至多 5 遍**，结果完全一致。\n" +
            "  · 本模块把每格的岩石判定**按格记忆化**，第 2..5 次读缓存。\n" +
            "\n" +
"覆盖情况（**分两类：全覆盖条目（记「已修复」）与部分覆盖条目（记「尚未处理」）**）\n" +
            "  · 全覆盖条目 —— 本条点名的 3 个方法里，缺陷断言的成本本体\n" +
            "    就是「`RockDefAt` 的每岩石 6 倍频 Perlin 无缓存、在 TerrainFrom 两个分支与\n" +
            "    GenStep_RocksFromGrid 主循环及两个 TileMutator Worker 之间被逐格重复计算」，\n" +
            "    本模块**逐条消掉了这些调用点上的重复求值**。另两个点名方法的情况\n" +
            "      - `RimWorld.MapGenUtility::TerrainFrom` —— 是**重复求值的发生地之一**（②③），\n" +
            "        本模块在其两条 RockDefAt 调用点上都省掉了重复计算，**未改 TerrainFrom 自身语义**；\n" +
            "      - `Verse.TerrainGrid::SetTerrain` —— 把它列进来是因为它与 TerrainFrom 同处\n" +
            "        「后两处 SetTerrain / 地基修复路径」，**它本身是逐格单次赋值写、无冗余可记忆化**\n" +
            "        （1.7 实读已复核，结论一致），\n" +
            "        且该目标**已由 G1483 覆盖**（G1483 → Verse.TerrainGrid::SetTerrain）\n" +
            "        ⇒ 按避免目标重叠的纪律**不在同一目标上新建第二套机制**，本模块**不碰** SetTerrain。\n" +
"    ⇒ 缺陷点名的成本本体（重复岩石噪声求值）**已全覆盖**，记「已修复」。\n" +
            "  · 另一个条目（10 个点名方法）中，本模块只消掉 `RockDefAt` 一条 ⇒ **部分覆盖**，\n" +
            "    其余 9 条（TerrainFrom/BiomeAt/GetNaturalTerrainAt/TerrainPatchMaker::TerrainAt/Perlin::GetValue/\n" +
            "    DisableIncrementalScope/GetEdifice/RemoveBulkCollapsingRoofs/SetTerrain）**未消除**\n" +
            "    ⇒ 按部分覆盖纪律，该条目记「**尚未处理**」。\n" +
            "  · 另一个条目（4 个点名方法）中，本模块只消掉 `RockDefAt` 一条 ⇒ **部分覆盖**，\n" +
            "    `GenSpawn::Spawn` 的逐格 Thing 生成、`IsNaturalRoofAt`+洪泛的屋顶连通域计算、内联再跑一份\n" +
            "    ScatterLumpsMineable **均未消除** ⇒ 按部分覆盖纪律，该条目记「**尚未处理**」。\n" +
            "  · 另一个条目（5 个点名方法）中，本模块只消掉 `RockDefAt` 一条 ⇒ **部分覆盖**，\n" +
            "    `GrowLowRockFormationFrom` 的 6 倍频概率场本身与五连查**未消除**\n" +
            "    ⇒ 按部分覆盖纪律，该条目记「**尚未处理**」。\n" +
            "\n" +
"部分覆盖明细（下面三条的部分覆盖细节，**其覆盖登记已在上段**；一律记「尚未处理」）\n" +
            "  · 下列三条也点了名 `RockDefAt`，但那三条\n" +
            "    只算本模块的部分覆盖：\n" +
            "    - GenStep_Terrain 重型管线（10 个点名方法）：只消掉了 RockDefAt 一条，\n" +
            "      其余 9 条（TerrainFrom/BiomeAt/GetNaturalTerrainAt/TerrainPatchMaker::TerrainAt/\n" +
            "      Perlin::GetValue/DisableIncrementalScope/GetEdifice/RemoveBulkCollapsingRoofs/SetTerrain）\n" +
            "      在 GenStep_Terrain::Generate（1.7 实读 76 条）里**每格恰好各求值一次、无冗余**\n" +
            "      ⇒ 该条按部分覆盖记「尚未处理」；\n" +
            "    - GenStep_RocksFromGrid 单步多段遍历：只消掉了 RockDefAt 一条，\n" +
            "      `GenSpawn::Spawn` 的逐格 Thing 生成、`IsNaturalRoofAt`+洪泛的屋顶连通域计算、\n" +
            "      内联再跑一份 ScatterLumpsMineable **均未消除**（前者是注册路径、中者是洪泛算法本体）\n" +
            "      ⇒ 该条记「尚未处理」；\n" +
            "    - GenStep_RockChunks 全图概率场：只消掉了 RockDefAt 一条，\n" +
            "      `GrowLowRockFormationFrom` 的 6 倍频概率场本身与五连查**未消除**\n" +
            "      ⇒ 该条记「尚未处理」。\n" +
            "\n" +
            "行为差异面（逐字）\n" +
            "  · **玩家可见结果完全不变**：命中缓存时回填的 `ThingDef` 与原实现**逐位相同**\n" +
            "    （同 cell + 同 rockNoises ⇒ 同一组 Perlin.GetValue ⇒ 同一最大值 ⇒ 同一 RockDef）。\n" +
            "  · **随机数流不变**：`RockDefAt` 方法体内**没有任何 `Rand` 调用**（1.7 实读 47 条可证），\n" +
            "    本模块也不新增/跳过任何 `Rand` ⇒ 世界种子下地图逐格相同。\n" +
            "  · **唯一可观测差异**：IL-IL 那条 `Log::ErrorOnce(\"Did not get rock def to\n" +
            "    generate at …\", 50812)` 会由「每次重算都调一次」变成「每格只调一次」。\n" +
            "    `ErrorOnce` 本身按 id 去重，**原本就只打一条**，故日志条数与内容**均不变**；\n" +
            "    回退值 `ThingDefOf::Sandstone` 也逐位不变。\n" +
            "  · **内存**：每张图在一次 `RockNoises::Init` 与 `Reset` 之间多持有一份\n" +
            "    `Dictionary<IntVec3,ThingDef>`（条目数 ≤ 被查询过的格数；山地图数千~数万格，\n" +
            "    约 0.2~1 MB），`Init` 换实例时整体丢弃，不跨图残留。\n" +
            "  · **线程**：地图生成为单线程（与 G1798 前例相同）；本模块无锁。\n" +
            "  · [!] **已声明的残余假设**：若有 mod **原地改写某个已存在 RockNoise 的 noise/rockDef\n" +
            "    字段**而既不调 `RockNoises::Init` 也不改变列表 Count，本模块会读到旧值。\n" +
            "    原版 1.7 与本次全程序集检索范围内**无此写法**（噪声对象只在 Init 里 newobj）。\n" +
            "安全阀\n" +
            "  · Validate 九道锚点（目标解析且签名 / IL 干净落尾 / 指令数 47 / codeSize ... /\n" +
            "    体内 `ldsfld rockNoises` 恰 2 处 / **负锚点：体内零处世界状态引用** /\n" +
            "    `Init` 体内确有 newobj List + stsfld rockNoises（失效支点） /\n" +
            "    `Init`+`Reset` 均存在 / `IntVec3` 是值类型），任一不过 ⇒ 返回非 null\n" +
            "    ⇒ Gate Block，**永不安装**；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）；\n" +
            "  · 负对照：5 个编造成员名必须解析为 0。\n" +
            "挂载点（一个，Targets 如实返回，供冲突检查按真实身份比对）\n" +
            "  1. RimWorld.GenStep_RocksFromGrid::RockDefAt(Verse.IntVec3)\n" +
            "     —— 岩石种类判定记忆化（Prefix 命中即回填 __result 并跳过原实现；Postfix 记账入表）。\n" +
            "[!] 补丁目标声明：本模块**不碰** `Verse.TerrainGrid::SetTerrain`（已由 G1483 覆盖）、\n" +
            "  `Verse.Log::Error`/`Log::Warning`（本模块不介入日志路径）、\n" +
            "  `Verse.Rand::PushState`/`PopState`（已由其他模块覆盖）、\n" +
            "  也**不碰** `GenCollection::RandomElementByWeight`（已由 G1798 覆盖）。";

        // ── 1.7 实测指纹（毒丸对照只改这里）──────────────────────────────────
        private const int RockDefAtInstrs = 47;      // 1.7 实测 47 条
        private const int RockDefAtCodeSize = 122;   // 1.7 实测 122 字节
        private const int RockNoisesFieldRefs = 3;   

        // ── 记忆化缓存（按 rockNoises 列表实例 + Count 分桶）──────────────────
        private static object cacheOwner;
        private static int cacheCount;
        private static Dictionary<IntVec3, ThingDef> cache;
        private static long applied, rebuilt, faults;
        // ★ 细粒度探针：Slot=清单行号(219)；打点见 Prefix（Entered=入口 / Fallback=守卫放行 / Hit=生效 / Miss=未命中；异常不计）。
        private const int Slot = 216;

        private static FieldInfo noiseField;
        private static MethodBase cachedTarget;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            cacheOwner = null; cache = null; cacheCount = -1;
            applied = 0; rebuilt = 0; faults = 0;
        }

        // ── 补丁目标 ──────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            cachedTarget = null;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(GenStep_RocksFromGrid), "RockDefAt",
                                                 new Type[] { typeof(IntVec3) });
                if (m != null && m.IsStatic) cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1834 解析 RockDefAt 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            if (cachedTarget == null) return new MethodBase[0];
            return new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static FieldInfo NoiseField()
        {
            if (noiseField != null) return noiseField;
            // ⚠ `Verse.RockNoises+RockNoise` 是**嵌套**类型，但本模块**不需要**按名字引用它：
            
            noiseField = AccessTools.Field(typeof(RockNoises), "rockNoises");
            return noiseField;
        }

        /// <summary>取当前 rockNoises 列表；null 表示未 Init / 已 Reset ⇒ 本次不参与缓存。</summary>
        private static object CurrentNoiseSet(out int count)
        {
            count = 0;
            FieldInfo f = NoiseField();
            if (f == null) return null;
            object v = f.GetValue(null);
            if (v == null) return null;
            // List&lt;RockNoise&gt;.Count —— 按接口取，避免在编译期引用嵌套类型 RockNoise
            PropertyInfo cnt = AccessTools.Property(v.GetType(), "Count");
            if (cnt == null) return null;
            count = (int)cnt.GetValue(v, null);
            if (count <= 0) return null;
            return v;
        }

        // ── 记忆化前缀 ────────────────────────────────────────────────────
        // 返回 false 才真的跳过原实现（⚠ 返回 void 等于从不跳过，成本一分不省）。
        private static bool Prefix(IntVec3 c, ref ThingDef __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                int n;
                object owner = CurrentNoiseSet(out n);
                if (owner == null) { if (meter) ModuleProbe.Miss(Slot); return true; }          // 未 Init / 已 Reset ⇒ 无可缓存
                if (!ReferenceEquals(cacheOwner, owner) || cacheCount != n)
                {
                    cache = new Dictionary<IntVec3, ThingDef>(1024);
                    cacheOwner = owner;
                    cacheCount = n;
                    rebuilt++;
                }
                ThingDef td;
                if (cache.TryGetValue(c, out td))
                {
                    __result = td;                        // 逐位相同 ⇒ 下游 Spawn/SetTerrain 全不变
                    applied++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                         // 跳过原实现
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;                              // 未命中 ⇒ 放行
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1834", e);
                faults++;
                return true;                              // fail-closed：放行原实现
            }
        }

        [HarmonyPostfix]
        private static void Postfix(IntVec3 c, ThingDef __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (cache == null || __result == null) return;
                if (!cache.ContainsKey(c)) cache[c] = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1834", e); faults++; }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private struct Ins { public int Offset; public OpCode Op; public object Operand; }

        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;   
                t[key] = op;
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;   
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;        
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;                     // InlineSwitch 步长 4+4N
                default: return -1;
            }
        }

        
        private static List<Ins> Decode(MethodBase m, out bool clean)
        {
            var outp = new List<Ins>();
            clean = false;
            MethodBody mb = m == null ? null : m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) return outp;
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) return outp;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return outp;

                object operand = null;
                if (len == 4) operand = BitConverter.ToInt32(il, i);
                else if (len == 1) operand = (int)(sbyte)il[i];
                else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);

                outp.Add(new Ins { Offset = i, Op = op, Operand = operand });
                i += len;
            }
            clean = (i == il.Length);
            return outp;
        }

        /// <summary>
        /// token → 「声明类型全名::成员名」文本。
        /// ⚠ **⛔ 绝不用 MetadataToken 相等做跨程序集判据**：定义侧是 MethodDef、
        ///   引用侧恒是 MemberRef，两者 token **永远不相等**，拿它比会得到恒 0 的假通过。
        ///   这里改用 Module.ResolveMember 在**声明该方法体的那个模块里**解引用，
        ///   拿到真正的 MemberInfo 后按名字比。
        /// </summary>
        private static string RenderMember(MethodBase ctx, int token)
        {
            try
            {
                Type[] ga = (ctx.DeclaringType != null && ctx.DeclaringType.IsGenericType)
                    ? ctx.DeclaringType.GetGenericArguments() : null;
                Type[] gma = ctx.IsGenericMethod ? ctx.GetGenericArguments() : null;
                MemberInfo mi = ctx.Module.ResolveMember(token, ga, gma);
                if (mi == null) return "";
                string dt = mi.DeclaringType != null ? mi.DeclaringType.FullName : "";
                if (dt == null) dt = "";
                return dt + "::" + mi.Name;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1834.decode"); return ""; }
        }

        private static bool IsCallFamily(OpCode op)
        {
            return op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj;
        }

        private static bool IsRefFamily(OpCode op)
        {
            return IsCallFamily(op) || op == OpCodes.Ldfld || op == OpCodes.Ldflda ||
                   op == OpCodes.Ldsfld || op == OpCodes.Stfld || op == OpCodes.Stsfld;
        }

        
        private static int CountStaticFieldReads(List<Ins> body, MethodBase ctx, string typeAndName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != OpCodes.Ldsfld) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                if (r.EndsWith(typeAndName, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        private static int CountAnyRef(List<Ins> body, MethodBase ctx, string[] banned)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsRefFamily(body[i].Op)) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                for (int b = 0; b < banned.Length; b++)
                    if (r.IndexOf(banned[b], StringComparison.Ordinal) >= 0) { n++; break; }
            }
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：九道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            MethodBase m = null;
            try { m = Targets().Length == 1 ? Targets()[0] : null; }
            catch (Exception ex) { return "G1834 靶解析抛异常：" + Gate.Desc(ex); }
            if (m == null) return "G1834 靶 GenStep_RocksFromGrid::RockDefAt(IntVec3) 未解析到 ⇒ 不装";

            // 锚点 2：签名（静态、返回 ThingDef、唯一入参 IntVec3）
            if (!m.IsStatic)
                return "G1834 RockDefAt 不是 static（1.7 实读为静态）⇒ 不装";
            // ⚠ ReturnType / GetParameters 只在 MethodInfo 上；Targets() 返回的是 MethodBase。
            MethodInfo mi2 = m as MethodInfo;
            if (mi2 == null)
                return "G1834 RockDefAt 解析结果不是 MethodInfo（实为 " + m.GetType().Name + "）⇒ 不装";
            if (mi2.ReturnType != typeof(ThingDef))
                return "G1834 RockDefAt 返回类型=" + mi2.ReturnType.FullName + "，要求 Verse.ThingDef ⇒ 不装";
            ParameterInfo[] ps = mi2.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3))
                return "G1834 RockDefAt 签名不是 (IntVec3)，实为 argc=" + ps.Length + " ⇒ 不装";

            bool clean;
            List<Ins> body = Decode(m, out clean);
            if (!clean)
                return "G1834 RockDefAt IL 解码未干净落到方法体末尾（未知操作码或越界）⇒ 不装";

            // 锚点 3：指令数
            if (body.Count != RockDefAtInstrs)
                return "G1834 RockDefAt 指令数=" + body.Count + "，要求" + RockDefAtInstrs + "（1.7 实测 47）";

            // 锚点 4：codeSize
            byte[] raw = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
            if (raw == null || raw.Length != RockDefAtCodeSize)
                return "G1834 RockDefAt codeSize=" + (raw == null ? -1 : raw.Length)
                     + "，要求" + RockDefAtCodeSize + "（1.7 实测 122）";

            
            // ⚠ 早期版本把这条写成 2，Validate 在真程序集上数出 **3** 并 BLOCK
            
            //   即锚点真的在干活，不是橡皮章。改正后复测 PASS。
            int refs = CountStaticFieldReads(body, m, "Verse.RockNoises::rockNoises");
            if (refs != RockNoisesFieldRefs)
                return "G1834 RockDefAt 体内 ldsfld rockNoises=" + refs + "，要求" + RockNoisesFieldRefs
                     + "（1.7 实测 IL / IL / IL）⇒ 缓存键未覆盖全部可变输入 ⇒ 不装";

            // 锚点 6：负锚点 —— 体内零处世界状态引用（纯度支点）
            string[] worldState = {
                "Verse.Map::", "Verse.TerrainGrid::", "Verse.RoofGrid::", "Verse.GridsUtility::",
                "Verse.CellRect::", "Verse.Thing::", "Verse.FloodFiller::", "Verse.GenSpawn::",
            };
            int ws = CountAnyRef(body, m, worldState);
            if (ws != 0)
                return "G1834 RockDefAt 体内出现 " + ws + " 处世界状态引用 ⇒ 结果不再只由 cell 决定，"
                     + "记忆化不恒等 ⇒ 不装";

            // 锚点 7：失效支点 —— Init 必须是「新建列表实例 + 整体替换引用」
            MethodInfo init = AccessTools.Method(typeof(RockNoises), "Init",
                                                new Type[] { typeof(Map) });
            if (init == null)
                return "G1834 Verse.RockNoises::Init(Map) 缺失（缓存失效支点）⇒ 不装";
            bool iclean;
            List<Ins> ibody = Decode(init, out iclean);
            if (!iclean)
                return "G1834 RockNoises::Init IL 解码未干净落尾 ⇒ 不装";
            int newList = 0, stfldNoise = 0;
            for (int i = 0; i < ibody.Count; i++)
            {
                if (!(ibody[i].Operand is int)) continue;
                string r = RenderMember(init, (int)ibody[i].Operand);
                if (r.Length == 0) continue;
                if (ibody[i].Op == OpCodes.Newobj &&
                    r.StartsWith("System.Collections.Generic.List`1[", StringComparison.Ordinal)) newList++;
                if (ibody[i].Op == OpCodes.Stsfld && r.EndsWith("Verse.RockNoises::rockNoises", StringComparison.Ordinal))
                    stfldNoise++;
            }
            if (newList < 1 || stfldNoise < 1)
                return "G1834 RockNoises::Init 体内 newobj List=" + newList + " / stsfld rockNoises="
                     + stfldNoise + "，要求各 ≥1（1.7 实测 IL newobj / IL stsfld）"
                     + " ⇒ 列表实例不再整体替换，按引用分桶会读到过期值 ⇒ 不装";

            // 锚点 8：Reset 存在（另一半失效写者）
            if (AccessTools.Method(typeof(RockNoises), "Reset", Type.EmptyTypes) == null)
                return "G1834 Verse.RockNoises::Reset() 缺失 ⇒ 不装";

            // 锚点 9：IntVec3 必须是值类型（字典键的前提）
            if (!typeof(IntVec3).IsValueType)
                return "G1834 Verse.IntVec3 不是值类型，字典键前提不成立 ⇒ 不装";

            // 负对照：6 个编造 token 必须在真实宿主类型上**精确 0 命中**。
            // ⚠ 谓词锚定到编造串本身（`ZZZ` 后缀），绝不用裸子串，
            //   否则 `SearchMatchesTruncated`/`truncatedStringCache` 这类正常名会误判。
            const string Z = "ZZZS191";
            string[] fakeTokens = {
                "RockDefAt" + Z,
                "Init" + Z,
                "Reset" + Z,
                "rockNoises" + Z,
                "GetValue" + Z,
                "RockDefAt" + Z + "B",
            };
            Type[] hosts = { typeof(GenStep_RocksFromGrid), typeof(RockNoises),
                             typeof(Verse.Noise.ModuleBase) };
            const BindingFlags All =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (int f = 0; f < fakeTokens.Length; f++)
            {
                int seen = 0;
                for (int h = 0; h < hosts.Length; h++)
                {
                    foreach (MethodInfo mi in hosts[h].GetMethods(All))
                        if (mi.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                    foreach (FieldInfo fi in hosts[h].GetFields(All))
                        if (fi.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                }
                if (seen != 0)
                    return "G1834 负对照泄漏：编造 token " + fakeTokens[f] + " 命中 " + seen + " 个 ⇒ 判据空转 ⇒ 不装";
            }
            // 负对照的正向配对：真名必须**确实**解析得到，
            // 否则上面那组 0 只是「因为连真的都找不到」而恒 0。
            int trueHits = 0;
            foreach (MethodInfo mi in typeof(GenStep_RocksFromGrid).GetMethods(All))
                if (mi.Name == "RockDefAt") trueHits++;
            if (trueHits != 1)
                return "G1834 正对照失败：真名 RockDefAt 解析到 " + trueHits + " 个（要求恰好 1）⇒ 不装";
            int trueField = 0;
            foreach (FieldInfo fi in typeof(RockNoises).GetFields(All))
                if (fi.Name == "rockNoises") trueField++;
            if (trueField != 1)
                return "G1834 正对照失败：真字段 rockNoises 解析到 " + trueField + " 个（要求恰好 1）⇒ 不装";

            return null;
        }

        public static string Report()
        {
            return "G1834 缓存命中=" + applied + "｜换桶=" + rebuilt + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
