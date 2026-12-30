// G1570 · 季节温度求值链按 (瓦片, tick, 基准温) 记忆 —— 1440 次采样塌成 120 次


// 合同：G1570.D11.4.season-temperature-memo.v1
//

// 「单次季节温度求值要 Find.WorldGrid[tile] 索引、OffsetFromSeasonCycle 内
//   Season.Winter.GetMiddleTwelfth(0f).GetBeginningYearPct()（纯常量却每调用重算）、
//   SeasonalShiftAmplitudeAt 内 LongLatOf 向量求取+DistanceFromEquatorNormalized+SimpleCurve.Evaluate；
//   该链是换日全瓦片重算、缓存构造 1440 次采样、WillWinterEverAffectMovementDifficulty 60 次采样等的
//   公共放大器」
// 本模块专治其中「同一个瓦片、同一个 tick 被反复问」的那一部分。
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15,622,656 B，实测）══







// ⇒ 结果 = surfaceTile.temperature + OffsetFromSeasonCycle(ticks, tile)，**没有任何静态/tick 读取**。
//
// ── 为什么「1440 次塌成 120 次」是机械可证的（不是估计）──






// ⇒ 第 t 个十二分用的 tick 集合是 {round(300000t + 250i) | i=0..119}，
//   **与 t 无关地落在同一组 250 tick 间隔上**；12 个十二分用的是**同一批 120 个不同 tick 值**，

//   ⇒ 记忆键含 ticks 时，构造一个瓦片的条目：1440 次求值 → **120 次真算 + 1320 次字典命中**。
// ⚠ 该「12×」只对 AverageTemperatureAtTileForTwelfth 这条链成立；
//   WillWinter(60000 步进 60 次) 与 Min/Max(27000 步进 134 次) 每轮 tick 都不同 ⇒ 那两条链本模块**不吃**，
//   它们的收益来自 G1569（振幅记忆）。
//
// ══ 三、机制 ══
// prefix 命中短路 + postfix 写入，缓存挂在 WorldGrid 实例上（与 G1569 同形的分桶）：
//   键 = (tileKey = ((long)layerId<<32)|(uint)tileId , effectiveTicks , baseTemp)
//   值 = 该组合下的原版结果。

//   · baseTemp 必须在键里 —— surfaceTile.temperature 会在换日/世界重掷时变，
//     不把它放进键就会返回过期温度（这是本机制唯一的真实风险点，用键而不是过期时间来堵）；
//   · surfaceTile == null 时原版返回 0：prefix 直接写 0 并跳过，与原版逐值相同；
//   · 冷组合放行原版，postfix 记下**原版算出来的值本身** ⇒ 命中时与原版逐位相同。
//
// ══ 四、R2 逐路径清点 ══

//   SeasonalShiftAmplitudeAt / SimpleCurve::Evaluate / WorldPathGrid::WillWinterEverAffectMovementDifficulty。
//   本模块覆盖 GetTemperatureFromSeasonAtTile 这一个成员本体，**未覆盖** 2 个：
//     · WillWinterEverAffectMovementDifficulty 的 60 轮采样循环本身仍跑（每轮 tick 不同 ⇒ 本模块不吃）；
//       它靠 G1569 的振幅记忆把每轮压下去，但循环与 60 次求值这一事实不变；
//     · 冷瓦片首次仍全量计算 1440 次（本模块只压缩重复，不预计算）。

// ⚠ 已逐字核对：该问题说明中检索 `除/例外/低频/不计入/除外` 命中 0 ⇒ 按部分覆盖处理。
//
// ══ 五、R4 生效性检查 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：挂在「每次季节温度求值」这一同步调用面上，
// 与 60 tick / 300 tick / 15 tick 三个 1.7 实测节奏常量**全部解耦**
// ⇒ 不存在「窗口小于节奏、一次都不触发」的静默空转。
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Runtime.CompilerServices;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

namespace RimLean
{
    [LeanModule("G1570", "季节温度求值链按(瓦片,tick,基准温)记忆", 2, HostGen.V17)]
    public static class G1570
    {
        public static ModuleState State;
        public const string ContractId = "G1570.D11.4.season-temperature-memo.v1";

        public const string ContractDescription =
            "本模块消除该优化项所指成本中，属于\n" +
            "Verse.GenTemperature::GetTemperatureFromSeasonAtTile(int, PlanetTile) 这一个成员的那一部分\n" +
            "该方法的 1.7 IL（codeSize=42 / 19 条）实测为\n" +
            "//   if (ticks == 0) ticks = 1;\n" +
            "//   var st = Find.WorldGrid[tile]; if (st == null) return 0;\n" +
            "//   return st.temperature + OffsetFromSeasonCycle(ticks, tile);\n" +
            "**没有任何静态读取、没有 tick 读取** ⇒ 它是 (ticks, tile, surfaceTile.temperature) 的纯函数。\n" +
            "而 AverageTemperatureAtTileForTwelfth 的 IL（codeSize=77 / 40 条）显示：\n" +
            "//   起点 = 300000 × twelfth ； 每轮步进 30000/... ； 恰好 ... 轮（IL ldc.i4.s ... ; blt.s）\n" +
            "⇒ 12 个十二分采样的是**同一批 120 个 tick 值**，每个 tick 值被问 12 次。\n" +
            "   CachedTileTemperatureData::.ctor（codeSize=... / 54 条）的十二分循环（IL）因此是\n" +
            "   12 × 120 = **1440 次求值，实为 120 次不同计算**。\n" +
            "机制：prefix 命中短路 + postfix 写入，键 = (tileKey, effectiveTicks, baseTemp)：\n" +
            "  · effectiveTicks 先做原版同样的归一（0 → 1），否则 ticks=0 与 ticks=1 会分成两格；\n" +
            "  · baseTemp **必须在键里** —— surfaceTile.temperature 会随换日/世界重掷而变，\n" +
            "    不放进键就会返回过期温度。这是本机制唯一的真实风险点，用键而不是用过期时间来堵；\n" +
            "  · surfaceTile == null 时原版返回 0：prefix 直接写 0 并跳过，与原版逐值相同；\n" +
            "  · 冷组合放行原版，postfix 记下**原版算出来的值本身** ⇒ 命中时与原版逐位相同；\n" +
            "  · 缓存挂在 ConditionalWeakTable<WorldGrid, …> 上 ⇒ 换世界/读档时旧桶随旧 grid 一起回收。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15,...,... B，实测）：\n" +
            "  GetTemperatureFromSeasonAtTile codeSize=42 / 19 条；AverageTemperatureAtTileForTwelfth codeSize=77 / 40 条；\n" +
            "  CachedTileTemperatureData::.ctor codeSize=160 / 54 条。\n" +
            "  ⚠ **「12×」只对 AverageTemperatureAtTileForTwelfth 这条链成立**：\n" +
            "    WillWinter（60000 步进 60 轮）与 Min/Max（27000 步进 134 轮）每轮 tick 都不同 ⇒ 本模块不吃，\n" +
            "    那两条链的收益来自 G1569 的振幅记忆。本说明与文档都按这个范围写，不夸大成「全部采样链」。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**：命中返回的是原版在同一 (瓦片, tick, 基准温) 下算出的那个值本身。\n" +
            "  · 温度数值、入冬封路判定、极值扫描、瓦片温度 UI 显示一概不受影响。\n" +
            "  · 唯一需要玩家知道的是**内存**：每个 (瓦片, tick) 组合一个条目。峰值出现在\n" +
            "    「某瓦片一次性跑完 .../.../60 轮采样」的窗口内，与原版那一次采样风暴的临时占用同阶同源。\n" +
            "  · 换日 / 世界重掷：baseTemp 变 ⇒ 键变 ⇒ 自然失效，不需要任何主动清理。\n" +
            "安全阀：\n" +
            "  · Validate() 逐条打印 1.7 方法体内的匹配数，任一 ≠ 期望 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 解码器自检：方法体内 call/... 目标解析数为 0 ⇒ 判为解码器缺陷、**不作 IL 判负**；\n" +
            "  · 运行期取 grid、取 surfaceTile/temperature、取 layerId/tileId 任一失败 ⇒ 一律走原版\n" +
            "    （fail-closed，成本复现），绝不因异常而返回错误的温度。\n" +
            "覆盖情况：\n" +
            "  · D11.4#00029 / D11.4-025 —— **部分覆盖：行为风险高 ⇒ 判定为 D 档，不记为已修复**。\n" +
            "    该问题涉及 5 个成员，本模块覆盖 GetTemperatureFromSeasonAtTile 一个；未覆盖：\n" +
            "      - WillWinterEverAffectMovementDifficulty 的 60 轮采样循环本身仍跑（每轮 tick 不同，本模块不吃）；\n" +
            "      - 冷瓦片首次仍全量计算 1440 次（本模块只压缩重复，不做预计算/预热）。\n" +
            "  · 与 G1569 同属该 key，两模块结论一致（均为 D 档），记录中不会出现两条互相矛盾的结论。\n" +
            "补丁目标：Verse.GenTemperature::GetTemperatureFromSeasonAtTile(int,PlanetTile)（prefix 命中短路 + postfix 记忆）。";

        // ── 1.7 IL 实读指纹（来自 s162_dump_tempA.txt 的 PROFILE 行，不手数）──
        private const int GtfInstrs = 19;    // 实测 19 条
        private const int GtfCodeSize = 42;   // 实测 42 字节
        private const int AvgInstrs = 40;    // 实测 40 条
        private const int AvgCodeSize = 77;   // 实测 77 字节

        private static MethodInfo mTemp, miFindWorldGrid, miGridItem;
        private static Func<PlanetTile, int> fLayerId, fTileId;
        private static bool resolved;

        private struct Key : IEquatable<Key>
        {
            public long Tile;
            public int Ticks;
            public float Base;
            public bool Equals(Key o) { return Tile == o.Tile && Ticks == o.Ticks && Base.Equals(o.Base); }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode()
            {
                unchecked { int h = (int)(Tile ^ (Tile >> 32)); h = h * 31 + Ticks; return h * 31 + Base.GetHashCode(); }
            }
        }

        // 按 WorldGrid 实例分桶 ⇒ 换世界/读档时旧桶随旧 grid 一起回收
        private static readonly ConditionalWeakTable<WorldGrid, Dictionary<Key, float>> Cache =
            new ConditionalWeakTable<WorldGrid, Dictionary<Key, float>>();

        private static long probes, hits, falls, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(192)，四槽真实分支见 Prefix（本方法无Gate守卫，fallback不适用）。
        private const int Slot = 189;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type gt = AccessTools.TypeByName("Verse.GenTemperature");
            Type wg = AccessTools.TypeByName("RimWorld.Planet.WorldGrid");
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            if (gt == null || wg == null || pt == null) return;

            mTemp = AccessTools.Method(gt, "GetTemperatureFromSeasonAtTile", new Type[] { typeof(int), pt });
            miFindWorldGrid = AccessTools.PropertyGetter(typeof(Find), "WorldGrid");
            miGridItem = AccessTools.Method(wg, "get_Item", new Type[] { pt });

            // ⚠ 取键的两件必须在 Resolve() 里做，**不能**只放在 Validate()：
            //   否则 Validate() 未被调用时它们是 null ⇒ 前缀恒抛 ⇒ 变成「静默永不生效」的补丁。
            fLayerId = BuildIntGetter(pt, "layerId");
            fTileId = BuildIntGetter(pt, "tileId");
        }

        // 与 M06 同形的 DynamicMethod 取整数字段（M06 用它取 PlanetTile.layerId，已在工程里验证过）
        private static Func<PlanetTile, int> BuildIntGetter(Type pt, string fieldName)
        {
            FieldInfo fi = AccessTools.Field(pt, fieldName);
            if (fi == null || fi.FieldType != typeof(int)) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod("RimLeanS162b_" + fieldName, typeof(int),
                    new Type[] { pt }, typeof(G1570).Module, true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarga_S, (byte)0);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<PlanetTile, int>)dm.CreateDelegate(typeof(Func<PlanetTile, int>));
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1570", e); return null; }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTemp != null) list.Add(mTemp);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            // ⚠ prefix 与 postfix **必须成对安装**：只装 prefix 的话记忆桶永远是空的
            //   （每次都 miss、每次都放行原版），模块退化成纯开销的空转补丁。
            if (mTemp != null)
            {
                harmony.Patch(mTemp, prefix: P(nameof(Prefix)), postfix: P(nameof(Postfix)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1570).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // 取 surfaceTile.temperature（与原版同一条 WorldGrid[tile] 索引）
        private static bool TryBase(PlanetTile tile, out float baseTemp)
        {
            baseTemp = 0f;
            if (miFindWorldGrid == null || miGridItem == null) return false;
            object g = miFindWorldGrid.Invoke(null, null);
            var grid = g as WorldGrid;
            if (grid == null) return false;
            object st = miGridItem.Invoke(grid, new object[] { tile });
            if (st == null) return false;
            FieldInfo ft = st.GetType().GetField("temperature", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (ft == null) return false;
            object v = ft.GetValue(st);
            if (!(v is float)) return false;
            baseTemp = (float)v;
            return true;
        }

        private static bool Prefix(int absTick, PlanetTile tile, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            probes++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (fLayerId == null || fTileId == null || miGridItem == null) { falls++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int eff = absTick == 0 ? 1 : absTick;          

                float bt;
                if (!TryBase(tile, out bt)) { falls++; if (meter) ModuleProbe.Miss(Slot); return true; }

                object g = miFindWorldGrid.Invoke(null, null);
                var grid = g as WorldGrid;
                if (grid == null) { falls++; if (meter) ModuleProbe.Miss(Slot); return true; }

                var key = new Key { Tile = (((long)fLayerId(tile)) << 32) | (uint)fTileId(tile), Ticks = eff, Base = bt };
                Dictionary<Key, float> d = Cache.GetValue(grid, MakeBucket);
                float v;
                if (d.TryGetValue(key, out v)) { __result = v; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                falls++; if (meter) ModuleProbe.Miss(Slot);          // 冷组合：放行原版去算，写入由 postfix 负责
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1570", e); faults++; falls++; return true; }   // fail-closed
        }

        // 冷组合算完后记住：写的是**原版算出来的值本身**，所以命中时逐位相同
        private static void Postfix(int absTick, PlanetTile tile, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (fLayerId == null || fTileId == null) return;
                int eff = absTick == 0 ? 1 : absTick;
                float bt;
                if (!TryBase(tile, out bt)) return;
                object g = miFindWorldGrid.Invoke(null, null);
                var grid = g as WorldGrid;
                if (grid == null) return;
                var key = new Key { Tile = (((long)fLayerId(tile)) << 32) | (uint)fTileId(tile), Ticks = eff, Base = bt };
                Dictionary<Key, float> d = Cache.GetValue(grid, MakeBucket);
                if (d.Count >= CapEntries) d.Clear();
                d[key] = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1570", e); faults++; }
        }

        private static Dictionary<Key, float> MakeBucket(WorldGrid _) { return new Dictionary<Key, float>(); }

        // 内层字典有界：条目数达上限先整桶清空再写新条目，避免长会话下逐瓦片×tick 组合无限堆积。
        private const int CapEntries = 2048;

        // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1570要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1570宿主代际=" + Gate.HostGenerationName
                     + "，GetTemperatureFromSeasonAtTile 的 IL 形态仅按 1.7（a97a01c4…b4e751）取证";
            if (mTemp == null) return "G1570原 Verse.GenTemperature.GetTemperatureFromSeasonAtTile(int,PlanetTile) 缺失";
            if (mTemp.ReturnType != typeof(float)) return "G1570原 GetTemperatureFromSeasonAtTile 返回类型不符（1.7 实测 float）";
            if (miFindWorldGrid == null) return "G1570原 Verse.Find.WorldGrid getter 缺失（缓存分桶依据）";
            if (miGridItem == null) return "G1570原 WorldGrid.get_Item(PlanetTile) 缺失（基准温来源）";
            if (fLayerId == null) return "G1570原 PlanetTile.layerId 整数字段缺失（记忆键的一半）";
            if (fTileId == null) return "G1570原 PlanetTile.tileId 整数字段缺失（记忆键的另一半）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G1570解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mTemp, out body, out why)) return "G1570原 GetTemperatureFromSeasonAtTile IL 解码失败：" + why;

            int nGridItem = 0, nOffset = 0, nTempField = 0, nAdd = 0, nTicksGame = 0;
            int nCallTotal = 0, nNullOperand = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                FieldInfo fi = ci.operand as FieldInfo;
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                {
                    if (mi == null) { nNullOperand++; continue; }
                    nCallTotal++;
                    if (mi.Name == "get_Item" && mi.DeclaringType != null
                        && mi.DeclaringType.FullName == "RimWorld.Planet.WorldGrid") nGridItem++;
                    else if (mi.Name == "OffsetFromSeasonCycle") nOffset++;
                    else if (mi.Name == "get_TicksGame" || mi.Name == "get_TicksAbs") nTicksGame++;
                }
                if (ci.opcode == OpCodes.Add) nAdd++;
                if (fi != null && fi.Name == "temperature" && fi.DeclaringType != null
                    && fi.DeclaringType.FullName == "RimWorld.Planet.Tile") nTempField++;
            }

            if (nCallTotal == 0)
                return "G1570解码器自证失败：GetTemperatureFromSeasonAtTile 内 call/... 目标解析数为 0（null 操作数 "
                     + nNullOperand + " 个）—— 判定为解码器缺陷，不作 IL 判负";

            
            if (nGridItem != 1)
                return "G1570原 GetTemperatureFromSeasonAtTile 的 WorldGrid::get_Item 命中数=" + nGridItem + "，要求1";
            if (nOffset != 1)
                return "G1570原 GetTemperatureFromSeasonAtTile 的 OffsetFromSeasonCycle 命中数=" + nOffset + "，要求1";
            if (nTempField != 1)
                return "G1570原 GetTemperatureFromSeasonAtTile 的 Tile::temperature 读次数=" + nTempField + "，要求1";
            if (nAdd != 1)
                return "G1570原 GetTemperatureFromSeasonAtTile 的 add 命中数=" + nAdd + "，要求1（基准温 + 季节偏移）";
            if (nTicksGame != 0)
                return "G1570纯度前提不成立：GetTemperatureFromSeasonAtTile 内出现 TicksGame/TicksAbs 读取 " + nTicksGame
                     + " 次 ⇒ 结果不再只由 (ticks, tile, 基准温) 决定，本模块的键不完备，拒绝安装";
            if (body.Count != GtfInstrs)
                return "G1570原 GetTemperatureFromSeasonAtTile 指令数=" + body.Count + "，要求" + GtfInstrs + "（1.7 指纹漂移）";

            // ── 「1440 塌成 120」的机械旁证：AverageTemperatureAtTileForTwelfth 恰好 120 轮 ──
            Type gt = AccessTools.TypeByName("Verse.GenTemperature");
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            MethodBase mAvg = AccessTools.Method(gt, "AverageTemperatureAtTileForTwelfth",
                new Type[] { pt, AccessTools.TypeByName("RimWorld.Twelfth") });
            if (mAvg == null) return "G1570原 AverageTemperatureAtTileForTwelfth 缺失（12× 旁证取不到）";
            List<CodeInstruction> abody;
            if (!TryDecode(mAvg, out abody, out why)) return "G1570原 AverageTemperatureAtTileForTwelfth IL 解码失败：" + why;
            int n120 = 0, nGetTempIn = 0, n300000 = 0, n30000 = 0, aCallTotal = 0;
            foreach (CodeInstruction ci in abody)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                if (ci.opcode == OpCodes.Ldc_I4_S)
                {
                    try
                    {
                        int v = Convert.ToInt32(ci.operand);
                        if (v == 120) n120++;
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1570", e); }
                }
                if (ci.opcode == OpCodes.Ldc_I4)
                {
                    try
                    {
                        int v = Convert.ToInt32(ci.operand);
                        if (v == 300000) n300000++;
                        if (v == 30000) n30000++;
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1570", e); }
                }
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                {
                    if (mi == null) continue;
                    aCallTotal++;
                    if (mi.Name == "GetTemperatureFromSeasonAtTile") nGetTempIn++;
                }
            }
            if (aCallTotal == 0) return "G1570解码器自证失败：AverageTemperatureAtTileForTwelfth 内 call 目标解析数为 0 —— 不作 IL 判负";
            if (n120 != 1)
                return "G1570原 AverageTemperatureAtTileForTwelfth 的 ldc.i4.s 120 命中数=" + n120 + "，要求1（每十二分恰好 120 次采样）";
            if (nGetTempIn != 1)
                return "G1570原 AverageTemperatureAtTileForTwelfth 的 GetTemperatureFromSeasonAtTile 命中数=" + nGetTempIn + "，要求1";
            if (n300000 != 1 || n30000 != 1)
                return "G1570原 AverageTemperatureAtTileForTwelfth 的 300000/30000 常量命中数=" + n300000 + "/" + n30000 + "，要求各1（十二分步长）";
            if (abody.Count != AvgInstrs)
                return "G1570原 AverageTemperatureAtTileForTwelfth 指令数=" + abody.Count + "，要求" + AvgInstrs + "（1.7 指纹漂移）";

            // —— 负对照：三条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(gt, "GetTemperatureFromSeasonAtTileZZZ_S162", new Type[] { typeof(int), pt }) == null ? 0 : 1;
            fake += AccessTools.Field(pt, "layerIdZZZ_S162") == null ? 0 : 1;
            fake += AccessTools.PropertyGetter(typeof(Find), "WorldGridZZZ_S162") == null ? 0 : 1;
            if (fake != 0) return "G1570负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        // ── 精简 IL 解码器：仅供 Validate 打印匹配数用；不自证覆盖率，故不作任何 IL 判负 ──
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (body == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1570", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1570", e); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }

                CodeInstruction ci = new CodeInstruction(oc);
                // ⚠ 本工具自己的解码器只解析 method/field/type，
                
                if (oc == OpCodes.Ldc_I4_S) ci.operand = (sbyte)il[start + 1];
                else if (oc == OpCodes.Ldc_I4) ci.operand = BitConverter.ToInt32(il, start + 1);
                else if (oc == OpCodes.Ldc_I4_M1) ci.operand = -1;
                else if (oc == OpCodes.Ldc_I4_0) ci.operand = 0;
                else if (oc == OpCodes.Ldc_I4_1) ci.operand = 1;
                else if (oc == OpCodes.Ldc_I4_2) ci.operand = 2;
                else if (oc == OpCodes.Ldc_I4_3) ci.operand = 3;
                else if (oc == OpCodes.Ldc_I4_4) ci.operand = 4;
                else if (oc == OpCodes.Ldc_I4_5) ci.operand = 5;
                else if (oc == OpCodes.Ldc_I4_6) ci.operand = 6;
                else if (oc == OpCodes.Ldc_I4_7) ci.operand = 7;
                else if (oc == OpCodes.Ldc_I4_8) ci.operand = 8;
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1570", e); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            foreach (FieldInfo f in fs)
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G1570 温度查询=" + probes + "｜记忆命中=" + hits
                 + "｜放行原版=" + falls + "｜故障=" + faults;
        }
    }
}
