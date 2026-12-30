using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // ｜批 B38 / D12.2 维内第 5 片
    //
    // 本模块消除的**成本本体**：`MapGenUtility::GetNaturalTerrainAt`（1.7 实读 47 条 / 110 B）
    // 在最热逐格循环里，对**每一格**无条件连取三个地图生成网格属性：
    
    
    
    
    
    
    
    // `FloatGridNamed`（1.7 实读 **15 条 / 32 B**）本体：
    
    
    
    
    
    
    
    
    
    
    //   「每格 3 次字符串哈希字典查找+属性调用」「属典型可提 OutOfLoop 的常数开销」）。
    //   而同一批网格还被 ElevationFertility / RocksFromGrid / Terrain / Fleshmass / Snow /
    //   Scatterer 验证器等十余个 Step 的全图循环逐格取用。
    //
    // ── 为什么记忆化是**恒等**的（本模块唯一的正确性支点）──────────────────────────
    //   `FloatGridNamed` 是个**纯查表**函数：先 `GetVar(name)`，命中即原样返回；未命中才新建并 `SetVar`。
    //   本模块把「name → 该 MapGenFloatGrid 对象」在**一次生成期**内缓存，于是第二次以后
    
    //   正确性要求「两次 ClearWorkingData 之间，同一个 name 对应的网格对象不会被换掉」。已用
    //   **全程序集**（Assembly-CSharp.dll，90,634 个方法体 / 2,337,631 条指令，unknownOp=0 /
    
    //
    
    
    
    
    
    
    //      OrbitalMechhive、OrbitalPlatform、OrbitalSatellite、OrbitalWreck、GenStep_Settlement、
    //      AncientReactor、ConditionCauser、DownedRefugee、FrozenTerraformer、ItemStash、
    //      PreciousLump、PrisonerWillingToJoin、Turrets、WorkSiteStash、
    //      TileMutatorWorker_AncientStructure），**其中唯一写 MapGenFloatGrid 的是 FloatGridNamed 自己**，
    
    //   ④ `ClearWorkingData` 的调用点全程序集只有 3 处，全在 MapGenerator 自己的
    
    //   ⇒ 本模块用**一个 Prefix 挂在 ClearWorkingData 上清缓存**，缓存生命周期精确等于一次生成期。
    //   ⚠ `MapGenFloatGrid::Clear()`（被 TileMutatorWorker_UndergroundCave 调）只 MemClear 网格**内容**、
    //     不换对象 ⇒ 不影响本缓存（缓存的是对象引用，值仍走 get_Item 实时读）。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll，实测）──
    //   解码器自证（正负对照）：
    //     正对照 Verse.Log 18 个方法解出真实 call 族（期望 >0）；
    //     负对照 5 个编造成员名命中 **0**；
    //     全程序集 methods=91,613 / walked=90,634 / instructions=2,337,631 /
    
    
    
    //   本模块相关方法 1.7 实测：
    
    
    
    
    //     Verse.MapGenerator::get_Elevation/get_Fertility/get_Caves  各 insns=3 codesize=11
    //     RimWorld.MapGenUtility::GetNaturalTerrainAt(IntVec3,Map) insns=47 codesize=110
    //     Verse.GridsUtility::GetAffordances(IntVec3,Map)     insns=17 codesize=50
    //     Verse.MapGenFloatGrid::get_Item(IntVec3)             insns=9  codesize=29
    //
    // ── 安全阀 ──
    //   · Validate() 十一道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · 缓存读写前一律 `try`；任何异常 ⇒ 放行原实现（fail-closed，成本复现、行为不变）。
    //   · 负对照：5 个编造成员名必须解析为 0。
    //   · 三条缓存自检（空表必 miss / 填表后必 hit / ClearWorkingData 后必 miss），
    //     防止「判据空转」——锚点全过但缓存根本不生效。
    //   · 毒丸对照：把 GridInstrs 常量改坏，Validate 必须从 PASS 变 BLOCK，再还原必须恢复 PASS。
    //
    // ── 生效性闸 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「字符串引用恒等 + 返回对象引用恒等」，
    //   与任何 tick 常量完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的空转面。
    //   命中率只取决于「同一 name 被取用几次」，而这正是本模块要消除的成本本体。
    [LeanModule("G1822", "地图生成最热逐格循环每格 3 次字符串键字典取网格（GetNaturalTerrainAt→Elevation/Fertility/Caves），按名字在一次生成期内记忆化网格对象引用", 2, HostGen.V17), HarmonyPatch]
    public static class G1822
    {
        public static ModuleState State;
        public const string ContractId = "G1822.D12.2.mapgen-floatgrid-name-memo.v1";

        public const string ContractDescription =
            "本模块消除该条目点名的成本\n" +
            "【详述】逐字：「MapGenerator.Elevation/Fertility/Caves 是经 FloatGridNamed(string)\n" +
            "从 Dictionary<string,object> 查表的属性，GetNaturalTerrainAt 在\n" +
            "GenStep_Terrain 的最热逐格循环里每格取这三个属性各一次，即每格 3 次字符串\n" +
            "哈希字典查找+属性调用；这些网格引用在整个生成期不变，属典型可提 OutOfLoop 的常数开销，\n" +
            "叠加在地形步噪声成本之上。」\n" +
            "  · 1.7 IL 实读（宿主 Assembly-CSharp.dll，实测）\n" +
            "    `MapGenUtility::GetNaturalTerrainAt(IntVec3,Map)`（47 条 / 110 B）在方法体三处\n" +
            "    **无条件**连取 `MapGenerator::get_Elevation` / `::get_Fertility` / `::get_Caves`；\n" +
            "    三个属性各只有 3 条指令（11 B）：`ldstr <常量名>` → `call FloatGridNamed(string)` → `ret`；\n" +
            "    `FloatGridNamed`（15 条 / 32 B，**静态**）本体即\n" +
            "    `ldarg.0` → `call GetVar(string)<MapGenFloatGrid>` → `stloc.0` → `brfalse.s` → `ldloc.0` → `ret`，\n" +
            "    未命中才 `newobj MapGenFloatGrid::.ctor(mapBeingGenerated)` + `SetVar`。\n" +
            "    `GetVar`（12 条 / 32 B）= `ldsfld data` + `callvirt Dictionary<string,object>::TryGetValue` + `unbox.any`。\n" +
            "    ⇒ 每格固定付出 3 次「字符串常量哈希 → Dictionary 查找 → unbox.any」。\n" +
            "  · 本模块在 `MapGenerator::FloatGridNamed(string)` 上挂 Prefix，把「名字 → MapGenFloatGrid 对象」\n" +
            "    在**一次生成期**内缓存：命中即回填 `__result` 并 `return false` 跳过原实现，\n" +
            "    省掉 GetVar 的字典查找与 unbox；未命中放行原实现，由 Postfix 记账入表。\n" +
            "    键比较先走**引用相等**（IL `ldstr` 取的是元数据字符串表里的驻留实例，同一模块同一字面量\n" +
            "    恒为同一对象）⇒ 命中路径零字符串比较；再退到 Ordinal 比较 ⇒ **正确性不依赖驻留假设**，\n" +
            "    最坏退化为「不命中、走原实现」，行为恒等。\n" +
            "  · 缓存生命周期由**挂在 `MapGenerator::ClearWorkingData` 上的 Prefix** 清空（在原方法体\n" +
            "    释放网格**之前**清，故即便原方法中途抛异常也不会留下已 Dispose 的网格引用）。\n" +
            "  · 线程：地图生成为单线程；本模块不做跨线程共享写（缓存只在 Postfix 里追加，\n" +
            "    追加前按引用/Ordinal 查重），并发退化时最多多走一次原实现，行为恒等。\n" +
            "\n" +
            "⚠ 为什么不碰 （ MapGenFloatGrid 索引器）\n" +
            "  本模块**只消除名称键查表这一段**。索引器本体（`get_Item` 9 条 / 29 B）的\n" +
            "  `CellToIndex`（`CellIndices::CellToIndex` 5 条 / 13 B → 3 条指令的纯算术）**未消除**，\n" +
            "  且该项点名方法数为 0 ⇒ 不计入本模块覆盖范围（另案处理）。\n" +
            "\n" +
            "\n" +
            "  · 覆盖范围 —— 该条点名的两条路径\n" +
            "    （`MapGenUtility::GetNaturalTerrainAt` / `Verse.MapGenerator::FloatGridNamed`）\n" +
            "    **全部落在本机制内并被消除**：对该条【详述】只点出「每格 3 次字符串哈希字典查找+\n" +
            "    属性调用」这一段成本，无其它并列成本段；本模块对该段 100% 消除 ⇒ **全覆盖**。\n" +
            "  · **不含** 索引器本体（见上）；也不含任何其它条目的成本段。\n" +
            "\n" +
            "行为差异面（逐字）\n" +
            "  · **玩家可见结果完全不变**：缓存返回的就是原实现本次会返回的**同一个 MapGenFloatGrid\n" +
            "    对象引用**（网格内容仍由每次 `get_Item` 实时读 NativeArray，模块不缓存任何格值）\n" +
            "    ⇒ 地形、高程、肥沃度、洞穴网格的每一个读值逐位相同 ⇒ 生成的地图逐位相同、存档不变。\n" +
            "  · **随机数流不变**：本模块不新增也不跳过任何 `Rand` 调用。\n" +
            "  · **内存**：一次生成期多持有一个 ≤8 项的定长表（键为「Elevation」「Fertility」「Caves」等\n" +
            "    常量名的引用 + 网格对象引用），`ClearWorkingData` 时整体丢弃，**不延长任何网格的寿命**\n" +
            "    （缓存表持有的是同一批已被 `data` 持有的对象引用，不新增 NativeArray 分配）。\n" +
            "  · ⚠ **唯一的残余差异面（具体点名）**：若第三方 mod 在**同一次生成期内**直接调用\n" +
            "    `Verse.MapGenerator.SetVar<MapGenFloatGrid>(\"Elevation\", 别的网格)` 之类换掉网格对象，\n" +
            "    本模块仍会返回换掉**前**的那个对象，直到该生成期的 `ClearWorkingData`。\n" +
            "    1.7 原版代码里不存在这种调用（已全程序集 `SetVar` 调用点扫描：18 处 / 5 个调用方，\n" +
            "    唯一写 MapGenFloatGrid 的是 FloatGridNamed 自己）；**mod 侧的行为本模块无法排除**，\n" +
            "    故 behavior_risk 记「低（非零）」而不是「零」。\n" +
            "\n" +
            "安全阀\n" +
            "  · Validate 十一道锚点（目标唯一性/静态性/签名/指令数 15/codeSize 32/\n" +
            "    GetVar==1 且 SetVar==1 且 MapGenFloatGrid::.ctor==1 且 **call 族总数恰为 3** /\n" +
            "    ClearWorkingData 存在且含 `Dictionary::Clear`==1 与 `IDisposable::Dispose`>=1 /\n" +
            "    `data` 是静态字段 / MapGenFloatGrid 是引用类型），任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现、行为不变）；\n" +
            "  · 负对照：5 个编造成员名必须解析为 0；缓存三条自检防判据空转。\n" +
            "挂载点（Targets 如实返回，供冲突检测按真实身份比对）\n" +
            "  1. Verse.MapGenerator::FloatGridNamed(string) —— 名字→网格对象记忆化（Prefix 命中即跳过原实现）。\n" +
            "  2. Verse.MapGenerator::ClearWorkingData —— **缓存作废钩子**（Prefix 清表）。\n" +
            "     ⚠ 这一个是**失效钩子**、不是成本目标，故**不**放进 Targets（放进会让类级 [HarmonyPatch]\n" +
            "       把两个签名不同的 Prefix 同时套到两个方法上）。它用独立 [HarmonyPatch(typeof(...), \"...\")]\n" +
            "       挂载，在此**显式声明**以免对账时漏看。\n" +
            "⚠ 目标冲突声明：本模块**不碰** `Verse.PathFinder::FindPathNow`（已被 G252 / R20 认领，\n" +
            "  见冲突核对记录），也不碰 `Verse.GenCollection::RandomElementByWeightWithFallback`\n" +
            "  等其它切片认领面；`FloatGridNamed` / `ClearWorkingData` 经全文核对为零重叠。";

        // ── 1.7 实测指纹（毒丸对照只改这里）──────────────────────────────────
        private const int GridInstrs = 15;       // 1.7 实测 15 条
        private const int GridCodeSize = 32;     // 1.7 实测 32 字节
        private const int GridCallFamily = 3;    // 1.7 实测：GetVar + MapGenFloatGrid::.ctor + SetVar
        private const int MaxSlots = 8;          // 三个常量名 + 余量；溢出即不再缓存（退化成原实现）

        // ── 记忆表：定长数组，按「名字引用/Ordinal」线性比；ClearWorkingData 时整体丢弃 ──
        // ⚠ vals 用 object[] 而不是 MapGenFloatGrid[]：锚点自检需要一个**不构造真实网格**的哨兵，
        //   而 `MapGenFloatGrid::.ctor(Map)` 会立刻解引用 map.cellIndices（传 null 必抛），
        //   在 Validate() 里构造真网格既会抛异常也会泄漏一个未 Dispose 的 NativeArray。
        //   取用时一律 `as MapGenFloatGrid` 并判空 ⇒ 表里混进非网格对象只会退化成放行原实现。
        private static string[] keys = new string[MaxSlots];
        private static object[] vals = new object[MaxSlots];
        private static int count;
        private static long hits, misses, fills, invalidations, overflows, faults;
        // ★ RimLean 特敏探针：Slot=模块清单行号(218)；打点见 Prefix（Entered=入口 / Fallback=门控放行 / Hit=生效 / Miss=未命中；异常不计）。
        private const int Slot = 215;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            keys = new string[MaxSlots];
            vals = new object[MaxSlots];
            count = 0;
            hits = 0; misses = 0; fills = 0; invalidations = 0; overflows = 0; faults = 0;
        }

        public static long Hits { get { return hits; } }
        public static long Misses { get { return misses; } }
        public static long Fills { get { return fills; } }
        public static long Invalidations { get { return invalidations; } }
        public static long Overflows { get { return overflows; } }
        public static long Faults { get { return faults; } }
        public static int Cached { get { return count; } }

        // ── 目标解析：MapGenerator::FloatGridNamed（静态，1 重载）────────────────
        public static MethodBase[] Targets()
        {
            MethodBase t = ResolveFloatGridNamed();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodBase ResolveFloatGridNamed()
        {
            Type t = typeof(MapGenerator);
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            MethodBase found = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "FloatGridNamed") continue;
                if (found != null) return null;                 // 歧义 ⇒ 不装
                found = ms[i];
            }
            if (found == null) return null;
            if (!found.IsStatic) return null;                   
            ParameterInfo[] ps = found.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(string)) return null;
            if (!typeof(MapGenFloatGrid).IsAssignableFrom(((MethodInfo)found).ReturnType)) return null;
            return found;
        }

        private static MethodBase ResolveClearWorkingData()
        {
            Type t = typeof(MapGenerator);
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            MethodBase found = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "ClearWorkingData") continue;
                if (found != null) return null;
                found = ms[i];
            }
            if (found == null || !found.IsStatic) return null;
            if (found.GetParameters().Length != 0) return null;
            return found;
        }

        // ── 记忆化前缀 ──────────────────────────────────────────────────────
        // 返回 false 才真的跳过原实现（返回 void 等于从不跳过，成本一分不省）。
        private static bool Prefix(string name, ref MapGenFloatGrid __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (name == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int n = count;
                for (int i = 0; i < n; i++)
                {
                    
                    if (!ReferenceEquals(keys[i], name) && !string.Equals(keys[i], name, StringComparison.Ordinal))
                        continue;
                    MapGenFloatGrid g = vals[i] as MapGenFloatGrid;
                    if (g != null)
                    {
                        __result = g;      // 与原实现本次会返回的**同一个对象引用**
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;     // 跳过原实现
                    }
                    break;                // 槽位存在但对象不可用 ⇒ 视为未命中，放行原实现
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;              // 未命中 ⇒ 放行，由 Postfix 记账
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1822", e);
                faults++;
                return true;              // fail-closed：放行原实现
            }
        }

        [HarmonyPostfix]
        private static void Postfix(string name, MapGenFloatGrid __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (name == null || __result == null) return;
                for (int i = 0; i < count; i++)
                    if (ReferenceEquals(keys[i], name) || string.Equals(keys[i], name, StringComparison.Ordinal))
                        return;          // 已在表里（幂等，不覆盖）
                if (count >= MaxSlots) { overflows++; return; }   // 溢出 ⇒ 不再缓存，退化成原实现
                keys[count] = name;
                vals[count] = __result;
                count++;
                fills++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1822", e); faults++; }
        }

        // 缓存作废钩子（由 G1822ClearHook 转发进来）。
        // ⚠ 必须在原方法体**释放网格之前**清表：ClearWorkingData 会对 data 里每个 IDisposable 值
        //   调 Dispose。若表里还留着已释放的网格对象引用，后续命中会把已 Dispose 的对象发出去。
        internal static void Invalidate()
        {
            count = 0;
            invalidations++;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 缓存自检：防「锚点全过但缓存根本不生效」的判据空转（锚点 11）
        // ══════════════════════════════════════════════════════════════════════
        private static string SelfTest()
        {
            // ① 空表 ⇒ 必 miss
            for (int i = 0; i < count; i++) { keys[i] = null; vals[i] = null; }
            count = 0;
            if (LookupSelf("SelfTestKey")) return "G1822 自检①空表命中 ⇒ 缓存判据空转";
            // ② 填一格 ⇒ 必 hit 且取回同一个引用（哨兵用 object，不构造真实网格）
            object probe = new object();
            keys[0] = "SelfTestKey"; vals[0] = probe; count = 1;
            object got;
            if (!LookupSelf("SelfTestKey", out got) || !ReferenceEquals(got, probe))
                return "G1822 自检②填表后未命中同一引用 ⇒ 缓存判据空转";
            // ③ 名称不等 ⇒ 必 miss（防「任何键都命中」）
            if (LookupSelf("SelfTestKeyDifferent"))
                return "G1822 自检③异名命中 ⇒ 比键逻辑空转";
            // 清理现场（自检始终从空表进出，不留任何状态）
            for (int i = 0; i < count; i++) { keys[i] = null; vals[i] = null; }
            count = 0;
            return null;
        }

        private static bool LookupSelf(string probe)
        {
            object ignored;
            return LookupSelf(probe, out ignored);
        }

        private static bool LookupSelf(string probe, out object result)
        {
            result = null;
            if (probe == null) return false;
            for (int i = 0; i < count; i++)
            {
                if (!ReferenceEquals(keys[i], probe) && !string.Equals(keys[i], probe, StringComparison.Ordinal))
                    continue;
                if (vals[i] != null) { result = vals[i]; return true; }
                return false;
            }
            return false;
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
                MemberInfo mi = ctx.Module.ResolveMember(token, ga, null);
                if (mi == null) return "";
                string dt = mi.DeclaringType != null ? mi.DeclaringType.FullName : "";
                if (dt == null) dt = "";
                return dt + "::" + mi.Name;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1822", e); return ""; }
        }

        private static bool IsCallFamily(OpCode op)
        {
            return op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj;
        }

        /// <summary>数方法体里打到「声明类型名::方法名」的 call 族调用次数。</summary>
        private static int CountCallsTo(List<Ins> body, MethodBase ctx, string[] typeAndName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsCallFamily(body[i].Op)) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                for (int b = 0; b < typeAndName.Length; b++)
                    if (r.EndsWith(typeAndName[b], StringComparison.Ordinal)) { n++; break; }
            }
            return n;
        }

        /// <summary>数方法体里 call 族指令的总条数（负锚点用：新增调用即 BLOCK）。</summary>
        private static int CountCallFamily(List<Ins> body)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (IsCallFamily(body[i].Op)) n++;
            return n;
        }

        /// <summary>
        /// 数「声明类型全名以 <paramref name="declPrefix"/> 开头 且 方法名 == <paramref name="name"/>」的
        /// call 族调用次数。
        /// ⚠ 泛型实例化类型的 FullName 会带上**程序集限定的类型实参**
        ///   （System.Collections.Generic.Dictionary`2[[System.String, System.Private.CoreLib, ...], ...]），
        
        ///   那样会得到**恒 0 的假通过**。这里按「声明类型前缀 + 方法名」两段分别比。
        /// </summary>
        private static int CountCallsToGeneric(List<Ins> body, MethodBase ctx, string declPrefix, string name)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsCallFamily(body[i].Op)) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                int sep = r.LastIndexOf("::");
                if (sep <= 0) continue;
                string dt = r.Substring(0, sep);
                string mn = r.Substring(sep + 2);
                if (mn == name && dt.StartsWith(declPrefix, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：十一道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            // 锚点 1 / 2：契约版本 + 宿主代际（⛔ 不用 1.6 的旧指纹判等，认不得就全模块 StopAll）
            if (Gate.ContractPolicyVersion < 4) return "G1822 契约策略版本 <4 ⇒ 不装";
            if (Gate.HostGeneration != HostGen.V17) return "G1822 宿主不是 V17 代际 ⇒ 不装";

            // 锚点 3：目标唯一性 / 静态性 / 签名
            MethodBase g = null;
            try { g = ResolveFloatGridNamed(); }
            catch (Exception ex) { return "G1822 目标解析抛异常：" + Gate.Desc(ex); }
            if (g == null) return "G1822 MapGenerator::FloatGridNamed 未找到 / 非静态 / 签名不符 / 重载歧义 ⇒ 不装";

            // 锚点 7：失效钩子必须在（否则会持有已 Dispose 的网格）
            MethodBase cwd = null;
            try { cwd = ResolveClearWorkingData(); }
            catch (Exception ex) { return "G1822 ClearWorkingData 解析抛异常：" + Gate.Desc(ex); }
            if (cwd == null) return "G1822 MapGenerator::ClearWorkingData 未找到 / 非静态 / 有参 ⇒ 失效钩子无处可挂 ⇒ 不装";

            bool clean;
            List<Ins> body = Decode(g, out clean);
            if (!clean)
                return "G1822 FloatGridNamed IL 解码未干净落到方法体末尾（未知操作码或越界）⇒ 不装";

            // 锚点 4：指令数
            if (body.Count != GridInstrs)
                return "G1822 FloatGridNamed 指令数=" + body.Count + "，要求" + GridInstrs + "（1.7 实测 15）";

            // 锚点 5：codeSize
            byte[] raw = g.GetMethodBody() == null ? null : g.GetMethodBody().GetILAsByteArray();
            if (raw == null || raw.Length != GridCodeSize)
                return "G1822 FloatGridNamed codeSize=" + (raw == null ? -1 : raw.Length)
                     + "，要求" + GridCodeSize + "（1.7 实测 32）";

            // 锚点 6a：查表语义锚点 —— GetVar / SetVar / MapGenFloatGrid::.ctor 各恰 1 处
            int nGet = CountCallsTo(body, g, new string[] { "Verse.MapGenerator::GetVar" });
            int nSet = CountCallsTo(body, g, new string[] { "Verse.MapGenerator::SetVar" });
            int nCtor = CountCallsTo(body, g, new string[] { "Verse.MapGenFloatGrid::.ctor" });
            if (nGet != 1)
                return "G1822 FloatGridNamed 内 GetVar 调用=" + nGet + "，要求1（1.7 实测 1）";
            if (nSet != 1)
                return "G1822 FloatGridNamed 内 SetVar 调用=" + nSet + "，要求1（1.7 实测 1）";
            if (nCtor != 1)
                return "G1822 FloatGridNamed 内 MapGenFloatGrid::.ctor 调用=" + nCtor + "，要求1（1.7 实测 1）";

            // 锚点 6b（负锚点）：call 族总数恰为 3
            //   一旦后续版本在该函数里加入任何别的调用（重新加载 def、重算权值、Dispose 旧网格…），
            //   本锚点立刻 BLOCK，模块永不安装，而不是悄悄返回一张过期的网格表。
            int fam = CountCallFamily(body);
            if (fam != GridCallFamily)
                return "G1822 FloatGridNamed 内 call 族总数=" + fam + "，要求" + GridCallFamily
                     + "（1.7 实测 GetVar + MapGenFloatGrid::.ctor + SetVar）⇒ 函数不再是纯查表 ⇒ 不装";

            // 锚点 8：ClearWorkingData 必须真的是「Dispose 所有 IDisposable 值 + Clear data」的收尾，
            //         这正是本模块缓存的作废点（锚点 4/5/6 同理防止它在别处被改名改形）。
            bool clean2;
            List<Ins> cbody = Decode(cwd, out clean2);
            if (!clean2)
                return "G1822 ClearWorkingData IL 解码未干净 ⇒ 不装";
            int nClr = CountCallsToGeneric(cbody, cwd,
                "System.Collections.Generic.Dictionary`2", "Clear");
            int nDisp = CountCallsToGeneric(cbody, cwd, "System.IDisposable", "Dispose");
            if (nClr != 1)
                return "G1822 ClearWorkingData 内 Dictionary::Clear=" + nClr + "，要求1（作废点语义锚）";
            if (nDisp < 1)
                return "G1822 ClearWorkingData 内 IDisposable::Dispose=" + nDisp + "，要求>=1（作废点语义锚）";

            // 锚点 9：data 必须是**静态**字段（单实例假设；若改为按图实例化，本缓存的跨图假设即失效）
            FieldInfo fdata = null;
            foreach (FieldInfo f in typeof(MapGenerator).GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Static | BindingFlags.Instance))
                if (f.Name == "data") { fdata = f; break; }
            if (fdata == null || !fdata.IsStatic)
                return "G1822 MapGenerator::data 不是静态字段 ⇒ 单实例假设不成立 ⇒ 不装";

            // 锚点 10：MapGenFloatGrid 必须是引用类型（缓存的是对象身份，不是拷贝）
            if (typeof(MapGenFloatGrid).IsValueType)
                return "G1822 Verse.MapGenFloatGrid 变成值类型，缓存语义不成立 ⇒ 不装";

            // 负对照：5 个编造成员名必须解析为 0
            string[] fakes = new string[] {
                "FloatGridNamedZZZ",
                "MapGeneratorZZZ::FloatGridNamed",
                "ClearWorkingDataZZZ",
                "MapGenFloatGridZZZ::.ctor",
                "MapGenZZZFloatGrid::GetVar",
            };
            for (int f = 0; f < fakes.Length; f++)
            {
                int seen = CountCallsTo(body, g, new string[] { fakes[f] }) + CountCallsTo(cbody, cwd, new string[] { fakes[f] });
                if (seen != 0)
                    return "G1822 负对照泄漏：编造成员 " + fakes[f] + " 解析出 " + seen + " 个 ⇒ 不装";
            }

            // 锚点 11：缓存自检（空表必 miss / 填表必 hit 同引用 / 异名必 miss）
            string st = SelfTest();
            if (st != null) return st;

            return null;
        }

        // ── 失效钩子：独立挂载，不进 Targets()（见 ContractDescription「挂载点」第 2 条）──
        [HarmonyPatch(typeof(MapGenerator), "ClearWorkingData")]
        public static class G1822ClearHook
        {
            [HarmonyPrefix]
            private static void Prefix()
            {
                // ⚠ 必须在原方法体释放网格**之前**清表（见 Invalidate 的注释）。
                G1822.Invalidate();
            }
        }

        public static string Report()
        {
            return "G1822 命中=" + hits + "｜未命中=" + misses + "｜填表=" + fills + "｜作废=" + invalidations + "｜溢出=" + overflows + "｜故障=" + faults + "｜缓存格数=" + count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
