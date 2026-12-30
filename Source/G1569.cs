// G1569 · 季节温度振幅「每瓦片重算经纬度与曲线」改成按瓦片记忆


// 合同：G1569.D11.4.seasonal-shift-amplitude-memo.v1
//

// 「单次季节温度求值要 Find.WorldGrid[tile] 索引、OffsetFromSeasonCycle 内
//   Season.Winter.GetMiddleTwelfth(0f).GetBeginningYearPct()（纯常量却每调用重算）、
//   SeasonalShiftAmplitudeAt 内 LongLatOf 向量求取+DistanceFromEquatorNormalized+SimpleCurve.Evaluate；
//   该链是换日全瓦片重算、缓存构造 1440 次采样、WillWinterEverAffectMovementDifficulty 60 次采样等的
//   公共放大器，常量提升/按瓦片缓存幅度即可整体削减多路径成本。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15,622,656 B，实测）══










//       ⇒ Validate 里按 1 / 2 / 2 计数）



//
// ── 纯度论证（本模块能成立的全部依据）──
//  · WorldGrid::LongLatOf(PlanetTile) 的 IL 是：


//    ⇒ 它把计算**下推给 tile.Layer**，**不经过 WorldGrid 的视图旋转**，只由 tile 决定。
//  · WorldGrid::DistanceFromEquatorNormalized(PlanetTile) 同样只有

//  · SimpleCurve::Evaluate 只吃一个 float 输入。
//  · PlanetLayer 的几何在一颗星球的存续期内不变（层只在世界生成时创建，Odyssey 多层亦不形变）。
// ⇒ SeasonalShiftAmplitudeAt 是 **tile 的纯函数**，与 tick / 视图旋转 / 昼夜全都无关。
//
// ══ 三、机制：按 (layerId, tileId) 记忆，缓存挂在 WorldGrid 实例上 ══
// 缓存容器 = ConditionalWeakTable<WorldGrid, Dictionary<long,float>>：
//   · **按 WorldGrid 实例分桶** ⇒ 换世界 / 读档换存档时旧桶随旧 grid 一起被 GC，不会有跨世界的脏命中；
//   · 桶内键 = ((long)layerId << 32) | (uint)tileId —— PlanetTile 的 layerId+tileId 在同一 grid 内唯一；
//   · 桶内不设过期、不设上限：条目数 = 曾被查询过的瓦片数，与原版温度缓存
//     `CachedTileTemperatureData[TilesCount]` 同阶，不引入新的量级。
// 无效瓦片（!tile.Valid）不记忆，直接 return true 走原版（保持原版返回常量的语义）。
// 任何异常 ⇒ return true 走原版（fail-closed，成本复现）。
//
// ══ 四、逐路径点名 ══

//   SeasonalShiftAmplitudeAt / SimpleCurve::Evaluate / WorldPathGrid::WillWinterEverAffectMovementDifficulty。
//   本模块覆盖其中 3 个（SeasonalShiftAmplitudeAt 本体、它下面的 SimpleCurve::Evaluate、
//   以及它上面的 OffsetFromSeasonCycle 的振幅项），**未覆盖 2 个**：
//     · GetTemperatureFromSeasonAtTile 的 WorldGrid[tile] 索引与最终求和（由 G1570 覆盖，不在本模块）；
//     · WorldPathGrid::WillWinterEverAffectMovementDifficulty 的 60000 tick 步进全年 60 次采样循环本身
//       ——循环仍然跑 60 轮，只是每轮从「一次球面三角+曲线求值」降到一次字典命中；且冷瓦片首次仍然全算。

// ⚠ 已机械核过：该条详述里搜 `除/例外/低频/不计入/除外` 命中 0 ⇒ 按部分覆盖判定。
//
// ══ 五、生效性检查 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：它挂在「每次季节振幅求值」这一同步调用面上，
// 与 60 tick（温度重算）/ 300 tick（淘汰相位 84）/ 15 tick（世界对象节奏）三个 1.7 实测节奏常量
// **全部解耦** ⇒ 不存在「窗口小于节奏、一次都不触发」的静默空转。
// 记忆命中率由 1.7 实测的调用面决定：SeasonalShiftAmplitudeAt 全程序集 2 个调用点
//   （OffsetFromSeasonCycle 与 Verse.MapTemperature::DebugLogTemps），分母 92,297 方法；
//   而 OffsetFromSeasonCycle 本身有 3 个调用点、其上游 GetTemperatureFromSeasonAtTile 有 8 个调用点
//   （含 120 次/瓦片的 AverageTemperatureAtTileForTwelfth、134 次的 Min/MaxTemperatureAtTile、
//     60 次的 WillWinterEverAffectMovementDifficulty）⇒ 同一瓦片在一次采样风暴里被问 1440 次，
//   记忆把其中 1439 次变成一次字典命中。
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
    [LeanModule("G1569", "季节温度振幅按瓦片记忆（消掉每瓦片重算经纬度与曲线）", 2, HostGen.V17)]
    public static class G1569
    {
        public static ModuleState State;
        public const string ContractId = "G1569.D11.4.seasonal-shift-amplitude-memo.v1";

        public const string ContractDescription =
            "本模块消除的重复成本中，属于\n" +
            "Verse.GenTemperature::SeasonalShiftAmplitudeAt(PlanetTile) 这一个成员的那一部分\n" +
            "该方法的 1.7 IL（codeSize=83 / 24 条）是「取瓦片经纬度 → 取距赤道归一值 → 查季节温度变化曲线」，\n" +
            "//   IL callvirt WorldGrid::LongLatOf(tile)                  ← 球面向量（GetTileCenter+Atan2+Asin）\n" +
            "//   IL callvirt WorldGrid::DistanceFromEquatorNormalized  ← 又一次球面向量\n" +
            "//   IL callvirt SimpleCurve::Evaluate                      ← 曲线插值\n" +
            "而它是 120 次采样的 AverageTemperatureAtTileForTwelfth、134 次采样的 Min/MaxTemperatureAtTile、\n" +
            "60 次采样的 WillWinterEverAffectMovementDifficulty、1440 次的缓存构造、每 60 tick 的每瓦片重算\n" +
            "**共同的放大器**——同一瓦片在一次采样风暴里会被问上千次，每次重算同一组球面三角。\n" +
            "纯度论证（本机制成立的依据，已逐条实读）\n" +
            "  · WorldGrid::LongLatOf 的 IL 尾部是\n" +
            "    `ldarga.s ; call PlanetTile::get_Layer ; ldarg.1 ; callvirt PlanetLayer::LongLatOf`，\n" +
            "    即它把计算下推给 tile.Layer，**不经过 WorldGrid 的视图旋转**，只由 tile 决定；\n" +
            "  · DistanceFromEquatorNormalized 同构（get_Layer ; ldarg.1 ; callvirt PlanetLayer::...）；\n" +
            "  · SimpleCurve::Evaluate 只吃一个 float；PlanetLayer 几何在星球存续期内不变。\n" +
            "  ⇒ SeasonalShiftAmplitudeAt 是 **tile 的纯函数**，与 tick / 视图旋转 / 昼夜无关。\n" +
            "机制：按 (layerId, tileId) 记忆返回值，缓存挂在 WorldGrid 实例上：\n" +
            "  · ConditionalWeakTable<WorldGrid, Dictionary<long,float>> ⇒ 换世界/读档时旧桶随旧 grid 一起回收，\n" +
            "    不存在跨世界的脏命中；桶内键 = ((long)layerId << 32) | (uint)tileId。\n" +
            "  · 无效瓦片（!tile.Valid）不记忆，直接走原版，保持原版返回常量的语义。\n" +
            "  · 桶内条目数 = 曾被查询过的瓦片数，与原版 CachedTileTemperatureData[TilesCount] 同阶。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**：同层同瓦片的返回值与原版**逐位相同**（记忆的是原版算出来的值本身）。\n" +
            "  · 唯一需要玩家知道的是**内存**：每个曾被查询过的瓦片多占一个 Dictionary 条目\n" +
            "    （约 24 B 量级）。这与原版本来就会为该瓦片分配 CachedTileTemperatureData（约 40+ B）同阶同源，\n" +
            "    不会让「只查询不缓存」的瓦片凭空常驻——记忆桶与原版缓存的生命周期都挂在 WorldGrid 上。\n" +
            "  · 温度数值、季节偏移、入冬封路判定、极值扫描结果一概不受影响。\n" +
            "安全阀：\n" +
            "  · Validate() 逐条打印 1.7 方法体内的匹配数，任一 ≠ 期望 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 解码器自检：方法体内 call/... 目标解析数为 0 ⇒ 判为解码器缺陷、**不作 IL 判负**；\n" +
            "  · 运行期取 grid、取 layerId/tileId、字典读写任一失败 ⇒ 一律 return true 走原版\n" +
            "    （fail-closed，成本复现），绝不因异常而返回错误的温度。\n" +
            "覆盖条目：\n" +
            "  · D11.4#00029（对应 D11.4-025）—— **部分覆盖，按 D 档理由（行为风险 HIGH）⇒ 终态 = 已关闭 / D，不记已修复**。\n" +
            "    该条点名 5 个成员，本模块覆盖 SeasonalShiftAmplitudeAt 及其下的 SimpleCurve::Evaluate\n" +
            "    与其上的 OffsetFromSeasonCycle 振幅项共 3 条；未覆盖 2 条：\n" +
            "      - GetTemperatureFromSeasonAtTile 的 WorldGrid[tile] 索引与最终求和（由 G1570 覆盖）；\n" +
            "      - WillWinterEverAffectMovementDifficulty 的 60 轮采样循环本身仍跑（每轮降为一次字典命中），\n" +
            "        且冷瓦片首次查询仍全量计算 ⇒ 部分覆盖。\n" +
            "补丁目标：Verse.GenTemperature::SeasonalShiftAmplitudeAt(PlanetTile)（prefix 命中短路）。";

        // ── 1.7 IL 实读指纹（来自 s162_dump_tempA.txt 的 PROFILE 行，不手数）──
        private const int SsaInstrs = 24;    // 实测 24 条
        private const int SsaCodeSize = 83;   // 实测 83 字节

        private static MethodInfo mAmp, miFindWorldGrid;
        private static Func<PlanetTile, int> fLayerId, fTileId;
        private static Func<WorldGrid> findWorldGrid;
        private static bool resolved;

        // 按 WorldGrid 实例分桶 ⇒ 换世界/读档时旧桶随旧 grid 一起回收，不会有跨世界的脏命中
        private static readonly ConditionalWeakTable<WorldGrid, Dictionary<long, float>> Cache =
            new ConditionalWeakTable<WorldGrid, Dictionary<long, float>>();

        private static long probes, hits, falls, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(191)，四槽真实分支见 Prefix（本方法无Gate守卫，fallback不适用）。
        private const int Slot = 188;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type gt = AccessTools.TypeByName("Verse.GenTemperature");
            if (gt == null) return;
            mAmp = AccessTools.Method(gt, "SeasonalShiftAmplitudeAt",
                new Type[] { AccessTools.TypeByName("RimWorld.Planet.PlanetTile") });
            miFindWorldGrid = AccessTools.PropertyGetter(typeof(Find), "WorldGrid");
            if (miFindWorldGrid != null)
            {
                try
                {
                    var dm = new DynamicMethod("RimLeanS162_WorldGrid", typeof(WorldGrid), Type.EmptyTypes,
                        typeof(G1569).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Call, miFindWorldGrid);
                    il.Emit(OpCodes.Ret);
                    findWorldGrid = (Func<WorldGrid>)dm.CreateDelegate(typeof(Func<WorldGrid>));
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1569", e); findWorldGrid = null; }
            }

            // ⚠ 取键的两件必须在 Resolve() 里做，**不能**只放在 Validate()：
            //   否则 Validate() 未被调用时它们是 null ⇒ 前缀恒抛 ⇒ 变成「静默永不生效」的补丁。
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            if (pt != null)
            {
                fLayerId = BuildIntGetter(pt, "layerId");
                fTileId = BuildIntGetter(pt, "tileId");
            }
        }

        // 与 M06 同形的 DynamicMethod 取整数字段（M06 用它取 PlanetTile.layerId，已在工程里验证过）
        private static Func<PlanetTile, int> BuildIntGetter(Type pt, string fieldName)
        {
            FieldInfo fi = AccessTools.Field(pt, fieldName);
            if (fi == null || fi.FieldType != typeof(int)) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod("RimLeanS162_" + fieldName, typeof(int),
                    new Type[] { pt }, typeof(G1569).Module, true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarga_S, (byte)0);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<PlanetTile, int>)dm.CreateDelegate(typeof(Func<PlanetTile, int>));
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1569", e); return null; }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mAmp != null) list.Add(mAmp);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            // ⚠ prefix 与 postfix **必须成对安装**：只装 prefix 的话记忆桶永远是空的
            //   （每次都 miss、每次都放行原版），模块退化成纯开销的空转补丁。
            if (mAmp != null)
            {
                harmony.Patch(mAmp, prefix: P(nameof(Prefix)), postfix: P(nameof(Postfix)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1569).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        private static bool Prefix(PlanetTile tile, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            probes++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                // 无效瓦片不记忆：原版对 !Valid 直接返回常量，走原版保持语义
                if (!tile.Valid) { falls++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (miFindWorldGrid == null || fLayerId == null || fTileId == null) { falls++; if (meter) ModuleProbe.Miss(Slot); return true; }

                WorldGrid grid = findWorldGrid != null
                    ? findWorldGrid()
                    : (WorldGrid)miFindWorldGrid.Invoke(null, null);
                if (grid == null) { falls++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Dictionary<long, float> d = Cache.GetValue(grid, MakeBucket);
                long key = (((long)fLayerId(tile)) << 32) | (uint)fTileId(tile);
                float v;
                if (d.TryGetValue(key, out v)) { __result = v; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                falls++; if (meter) ModuleProbe.Miss(Slot);             // 冷瓦片：放行原版去算（本次不写，写入由 Postfix 负责）
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1569", e); faults++; falls++; return true; }   // fail-closed
        }

        // 冷瓦片算完后记住：写的是**原版算出来的值本身**，所以命中时逐位相同
        private static void Postfix(PlanetTile tile, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!tile.Valid) return;
                if (miFindWorldGrid == null || fLayerId == null || fTileId == null) return;
                WorldGrid grid = findWorldGrid != null
                    ? findWorldGrid()
                    : (WorldGrid)miFindWorldGrid.Invoke(null, null);
                if (grid == null) return;
                Dictionary<long, float> d = Cache.GetValue(grid, MakeBucket);
                long key = (((long)fLayerId(tile)) << 32) | (uint)fTileId(tile);
                d[key] = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1569", e); faults++; }
        }

        private static Dictionary<long, float> MakeBucket(WorldGrid _) { return new Dictionary<long, float>(); }

        // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1569要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1569宿主代际=" + Gate.HostGenerationName
                     + "，SeasonalShiftAmplitudeAt 的 IL 形态仅按 1.7（a97a01c4…b4e751）取证";
            if (mAmp == null) return "G1569原 Verse.GenTemperature.SeasonalShiftAmplitudeAt(PlanetTile) 缺失";
            if (mAmp.ReturnType != typeof(float)) return "G1569原 SeasonalShiftAmplitudeAt 返回类型不符（1.7 实测 float）";
            if (miFindWorldGrid == null) return "G1569原 Verse.Find.WorldGrid getter 缺失（缓存分桶依据）";
            if (fLayerId == null) return "G1569原 PlanetTile.layerId 整数字段缺失（记忆键的一半）";
            if (fTileId == null) return "G1569原 PlanetTile.tileId 整数字段缺失（记忆键的另一半）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G1569解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mAmp, out body, out why)) return "G1569原 SeasonalShiftAmplitudeAt IL 解码失败：" + why;

            int nLongLat = 0, nDistEq = 0, nEval = 0, nValid = 0, nCurve = 0;
            int nCallTotal = 0, nNullOperand = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                FieldInfo fi = ci.operand as FieldInfo;
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                {
                    if (mi == null) { nNullOperand++; continue; }
                    nCallTotal++;
                    if (mi.Name == "LongLatOf") nLongLat++;
                    else if (mi.Name == "DistanceFromEquatorNormalized") nDistEq++;
                    else if (mi.Name == "Evaluate" && mi.DeclaringType != null
                             && mi.DeclaringType.FullName == "Verse.SimpleCurve") nEval++;
                    else if (mi.Name == "get_Valid") nValid++;
                }
                if (fi != null && fi.Name == "SeasonalTempVariationCurve") nCurve++;
            }

            if (nCallTotal == 0)
                return "G1569解码器自证失败：SeasonalShiftAmplitudeAt 内 call/... 目标解析数为 0（null 操作数 "
                     + nNullOperand + " 个）—— 判定为解码器缺陷，不作 IL 判负";

            // ★ 判据：LongLatOf 在南北半球分支**之前**求值一次（只取它的 .y 定符号），
            //   而 DistanceFromEquatorNormalized 与 SimpleCurve::Evaluate 在两个分支里各一次
            if (nLongLat != 1)
                return "G1569原 SeasonalShiftAmplitudeAt 的 LongLatOf 命中数=" + nLongLat + "，要求1（在半球分支之前求值一次）";
            if (nDistEq != 2)
                return "G1569原 SeasonalShiftAmplitudeAt 的 DistanceFromEquatorNormalized 命中数=" + nDistEq + "，要求2（南北半球两分支各一次）";
            if (nEval != 2)
                return "G1569原 SeasonalShiftAmplitudeAt 的 SimpleCurve::Evaluate 命中数=" + nEval + "，要求2（南北半球两分支各一次）";
            if (nValid != 1)
                return "G1569原 SeasonalShiftAmplitudeAt 的 PlanetTile::get_Valid 命中数=" + nValid + "，要求1（无效瓦片早退）";
            if (nCurve != 2)
                return "G1569原 SeasonalShiftAmplitudeAt 的 SeasonalTempVariationCurve 读次数=" + nCurve + "，要求2（南北半球两分支各一次）";
            if (body.Count != SsaInstrs)
                return "G1569原 SeasonalShiftAmplitudeAt 指令数=" + body.Count + "，要求" + SsaInstrs + "（1.7 指纹漂移）";

            // ── 纯度的机械旁证：WorldGrid::LongLatOf 必须把计算下推给 tile.Layer（不碰视图旋转）──
            Type wgT = AccessTools.TypeByName("RimWorld.Planet.WorldGrid");
            MethodBase mLL = AccessTools.Method(wgT, "LongLatOf", new Type[] { AccessTools.TypeByName("RimWorld.Planet.PlanetTile") });
            if (mLL == null) return "G1569原 WorldGrid.LongLatOf(PlanetTile) 缺失（纯度旁证取不到）";
            List<CodeInstruction> llBody;
            if (!TryDecode(mLL, out llBody, out why)) return "G1569原 WorldGrid.LongLatOf IL 解码失败：" + why;
            int nLayerLongLat = 0;
            foreach (CodeInstruction ci in llBody)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (mi.Name == "LongLatOf" && mi.DeclaringType != null
                    && mi.DeclaringType.FullName == "RimWorld.Planet.PlanetLayer") nLayerLongLat++;
            }
            if (nLayerLongLat != 1)
                return "G1569纯度旁证失败：WorldGrid.LongLatOf 里的 PlanetLayer.LongLatOf 命中数=" + nLayerLongLat + "，要求1（须确认它下推给 Layer）";

            // —— 负对照：三条编造成员名必须解析为 0 ——
            int fake = 0;
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            fake += AccessTools.Method(AccessTools.TypeByName("Verse.GenTemperature"), "SeasonalShiftAmplitudeAtZZZ_S162",
                    new Type[] { pt }) == null ? 0 : 1;
            fake += AccessTools.Field(pt, "layerIdZZZ_S162") == null ? 0 : 1;
            fake += AccessTools.PropertyGetter(wgT, "LongLatOfZZZ_S162") == null ? 0 : 1;
            if (fake != 0) return "G1569负对照失败：编造成员名解析数=" + fake + "，要求0";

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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1569", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1569", e); }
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
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1569", e); ci.operand = null; }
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
            return "G1569 振幅查询=" + probes + "｜记忆命中=" + hits + "｜放行原版=" + falls + "｜故障=" + faults;
        }
    }
}
