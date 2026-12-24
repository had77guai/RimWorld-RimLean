// ============================================================================


// ----------------------------------------------------------------------------

//   RimWorld.BaseGen.BaseGenUtility::ScatterSentryDronesInMap(SimpleCurve, Map, Faction, GenStepParams)


//     sentryCountFromPointsCurve / map / faction / parms。
//   方法骨架（按方法体逐指令还原）：



















//   b__0 当前程序集实读：r.ExtentsClose.FullyContainedWithin(rect) && !r.ExposedToSpace
//                  && !r.OutdoorsForWork && r.CellCount > 10
//   b__1 当前程序集实读：c.Standable(map)
// ----------------------------------------------------------------------------
// 被消除的成本（为什么值得改）：
//   每轮 room.Cells.Where(...) 造一个 Where 迭代器，随后

//   ToList() 一次（新 List + 内部数组），即每轮两次托管分配，且 Standable 只算一遍。
// ----------------------------------------------------------------------------
// 等价性边界（为什么改完结果逐位相同）：
//   1) 房间列表仍按 map.regionGrid.AllRooms 的原枚举顺序、用同一谓词逐个筛出（手写 foreach 代替
//      Where+ToList，顺序与结果相同）⇒ HashSet<Room> 的插入顺序不变 ⇒ 其枚举顺序与
//      RandomElement(HashSet) 抽到的元素不变。
//   2) 取格段保留原随机点与顺序：先筛出可站格，空则 Log.Warning("Getting random element from
//      empty collection.") 并返回 default(IntVec3)（不是 Invalid——原 RandomElement 返回 default，

//   3) set.RandomElement() / PawnGenerator.GeneratePawn / GenSpawn.Spawn 仍是原调用、原参数、原顺序，
//      Rand 的调用点与次数一字不动。
//   4) 仅当 rect 宽高 <= 1 时返回 true 交还原方法（该分支在消耗任何 Rand 之前就返回，
//      故交还不会改变随机序列）。
// ----------------------------------------------------------------------------
// 安全阀：目标/成员解析失败、或尚未生成任何哨兵时任何异常 ⇒ return true 交还原生执行；一旦开始生成/落位哨兵，其后异常 ⇒ Gate.Block 并 return false，禁止重放。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.BaseGen;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9213", "哨兵无人机散布的房间取格改为复用缓冲", 2, HostGen.V17)]
    public static class G9213
    {
        public static ModuleState State;

        public const string ContractId = "G9213.S1P104.sentry-drone-cell-buffer.v1";

        public const string ContractDescription =
            "改什么：BaseGenUtility::ScatterSentryDronesInMap 的散布循环里，每轮都用 room.Cells.Where(c => c.Standable(map))"
            + " 造一个 Where 迭代器，再交给 GenCollection::RandomElement(IEnumerable)，后者对非 ICollection 源还要 ToList"
            + " 一次 ⇒ 每轮两次托管分配（迭代器 + List）。\n"
            + "怎么改：Prefix 按原逻辑重跑该方法，只把取格段换成「复用线程静态 List 缓冲筛出可站格 + Rand.Range(0,count) 取下标」，"
            + "空集合时照原样 Log.Warning 并返回 default(IntVec3)。\n"
            + "严格等价：房间筛选顺序、HashSet 插入顺序、RandomElement 的抽样、Pawn 生成与落位全部保留原调用与顺序；"
            + "随机点（set.RandomElement 内的 Rand.Range、取格段的 Rand.Range）次数与顺序一字不动。\n"
            + "代价：每轮省下 Where 迭代器与 ToList 的 List/数组；缓冲首次使用才创建。\n"
            + "安全阀：目标或成员解析失败、rect 宽高 <= 1（该分支在消耗 Rand 前就返回）、尚未生成任何哨兵时的任何异常 ⇒ return true 交还原生执行；一旦开始生成/落位哨兵，其后任何异常 ⇒ Gate.Block 并 return false，禁止重放以免重复生成。";

        private static MethodBase targetMethod;
        private static bool resolved;

        [ThreadStatic] private static CellRect contextRect;
        [ThreadStatic] private static List<IntVec3> cellBuffer;
        [ThreadStatic] private static bool contextValid;

        private static long calls;
        private static long replaced;
        private static long earlyPass;
        private static long fallbacks;
        private static long cellsScanned;
        // ★ 探针槽位：Slot=模块清单行号(856)，四个槽位的实际分支都在 Prefix。
        private const int Slot = 855;

        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;

        public static void Bind(ModuleState s) { State = s; }

        public static void Clear() { calls = 0; replaced = 0; earlyPass = 0; fallbacks = 0; cellsScanned = 0; }

        public static string Diagnostics() { return Report(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                MethodBase[] all = typeof(BaseGenUtility).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name != "ScatterSentryDronesInMap") continue;
                    if (all[i].GetParameters().Length != 4) continue;
                    if (targetMethod != null) { targetMethod = null; break; }   // 不唯一 ⇒ 不放行
                    targetMethod = all[i];
                }
            }
            catch (Exception)
            {
                targetMethod = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // ── 安装：显式 Install（由 Core 调用）──────────────────────
        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                MethodInfo pre = typeof(G9213).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (harmony == null || targetMethod == null || pre == null) { fallbacks++; return; }
                harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9213安装失败/" + Gate.Desc(e));
            }
        }

        // ── Prefix：按原逻辑重跑，只替换取格段 ────────────────────────────────
        private static bool Prefix(SimpleCurve sentryCountFromPointsCurve, Map map, Faction faction, GenStepParams parms)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (map == null || sentryCountFromPointsCurve == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            calls++;
            // 不可回滚分界：开始 GeneratePawn/Spawn 即产生不可回滚副作用（消耗 Rand/ID 并落位），其后异常禁止 return true 重放原体。
            bool spawnSideEffect = false;
            try
            {
                CellRect rect = MapGenerator.GetVar<CellRect>("SpawnRect");
                if (rect.Width <= 1 || rect.Height <= 1)
                {
                    earlyPass++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;      // 原方法自己走它的校验与日志（此时尚未消耗任何 Rand）
                }

                float? nullablePoints = (parms.sitePart != null && parms.sitePart.parms != null)
                    ? parms.sitePart.parms.points : (float?)null;
                int count = Mathf.RoundToInt(sentryCountFromPointsCurve.Evaluate(
                    nullablePoints.HasValue ? nullablePoints.GetValueOrDefault()
                                            : StorytellerUtility.DefaultThreatPointsNow(map)));

                contextRect = rect;
                contextValid = true;
                List<Room> all = new List<Room>();
                try
                {
                    foreach (Room r in map.regionGrid.AllRooms)
                        if (EligibleRoom(r)) all.Add(r);
                }
                finally { contextValid = false; }

                HashSet<Room> set = new HashSet<Room>(all);
                if (set.Count == 0)
                {
                    // 与原方法同一句警告、同一插值形态（此处可能已消耗 Rand ⇒ 必须自己返回，不能交还）
                    Log.Warning($"BaseGenUtility.ScatterSentryDronesInMap called but no valid rooms found in rect {rect} on map {map}.");
                    replaced++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                int spawned = 0;
                while (spawned < count)
                {
                    if (set.Count == 0) set = new HashSet<Room>(all);
                    Room room = set.RandomElement();
                    set.Remove(room);
                    IntVec3 c = RandomStandableCell(room, map);
                    if (c == IntVec3.Invalid)
                    {
                        spawned--;
                    }
                    else
                    {
                        spawnSideEffect = true;
                        GenSpawn.Spawn(PawnGenerator.GeneratePawn(PawnKindDefOf.Drone_Sentry, faction, default(PlanetTile?)),
                            c, map, (WipeMode)0);
                    }
                    spawned++;
                }
                replaced++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                fallbacks++;
                if (spawnSideEffect)
                {
                    Gate.Block(State, "G9213 生成哨兵后异常/" + Gate.Desc(e));
                    return false;     // 已生成/落位过哨兵 ⇒ 禁止放行原体重放（否则重复生成整批）
                }
                return true;          // 尚未生成任何哨兵 ⇒ 交还原生执行
            }
        }

        // 与 <>c__DisplayClass16_0::<ScatterSentryDronesInMap>b__0 逐条相同的房间筛选
        private static bool EligibleRoom(Room r)
        {
            if (r == null || !contextValid) return false;
            CellRect rect = contextRect;
            return r.ExtentsClose.FullyContainedWithin(rect) && !r.ExposedToSpace && !r.OutdoorsForWork && r.CellCount > 10;
        }

        // 与 room.Cells.Where(c => c.Standable(map)).RandomElement() 等价：
        //   同样的元素顺序、同样的 Log.Warning、空集合返回 default(IntVec3)、同样的 Rand.Range(0,count)。
        private static IntVec3 RandomStandableCell(Room room, Map map)
        {
            List<IntVec3> buffer = cellBuffer;
            if (buffer == null)
            {
                buffer = new List<IntVec3>(64);
                cellBuffer = buffer;
            }
            buffer.Clear();
            foreach (IntVec3 cell in room.Cells)
            {
                cellsScanned++;
                if (GenGrid.Standable(cell, map)) buffer.Add(cell);
            }
            if (buffer.Count == 0)
            {
                Log.Warning("Getting random element from empty collection.");
                return default(IntVec3);
            }
            return buffer[Rand.Range(0, buffer.Count)];
        }

        public static string Report()
        {
            return "G9213 calls=" + calls + " replaced=" + replaced + " early-pass=" + earlyPass
                 + " fallbacks=" + fallbacks + " cells-scanned=" + cellsScanned;
        }

        // ── Validate：当前程序集自校准锚点 ───────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9213要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9213只在1.7取证";
            Resolve();
            if (targetMethod == null) return "G9213 目标方法缺失：BaseGenUtility::ScatterSentryDronesInMap/4 参";
            if (!targetMethod.IsStatic) return "G9213 极性失败：目标方法竟为实例方法";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 4) return "G9213 形参数量漂移：" + ps.Length;
            if (ps[0].ParameterType.Name != "SimpleCurve" || ps[1].ParameterType.Name != "Map"
                || ps[2].ParameterType.Name != "Faction" || ps[3].ParameterType.Name != "GenStepParams")
                return "G9213 形参面漂移：" + ps[0].ParameterType.Name + "," + ps[1].ParameterType.Name
                     + "," + ps[2].ParameterType.Name + "," + ps[3].ParameterType.Name;

            IlCounts c = new IlCounts();
            if (!Scan(targetMethod, ref c)) return "G9213 目标方法体不可读（IL 解码失败）";
            if (c.HashSetCtors != 2) return "G9213 HashSet 构造点=" + c.HashSetCtors + "，要求2（初次 + 用尽重建）";
            if (c.RandomElementRoomSet != 1) return "G9213 RandomElement(HashSet<Room>)=" + c.RandomElementRoomSet + "，要求1";
            if (c.RandomElementCells != 1) return "G9213 RandomElement(IEnumerable<IntVec3>)=" + c.RandomElementCells + "，要求1";
            if (c.WhereCells != 1) return "G9213 Where<IntVec3>=" + c.WhereCells + "，要求1";
            if (c.RoomCellsGetter != 1) return "G9213 Room::get_Cells=" + c.RoomCellsGetter + "，要求1";
            // 自校准：可站格筛选必须恰被一个 Where 承载、并喂给唯一的 RandomElement(IEnumerable)
            if (c.WhereCells != c.RandomElementCells)
                return "G9213 Where<IntVec3>=" + c.WhereCells + " 与 RandomElement(IEnumerable)=" + c.RandomElementCells + " 不等，判据前提被破坏";
            if (c.GeneratePawnCalls != 1) return "G9213 PawnGenerator::GeneratePawn=" + c.GeneratePawnCalls + "，要求1";
            if (c.SpawnCalls != 1) return "G9213 GenSpawn::Spawn=" + c.SpawnCalls + "，要求1";
            if (c.EvaluateCalls != 1) return "G9213 SimpleCurve::Evaluate=" + c.EvaluateCalls + "，要求1";
            if (c.RoundToIntCalls != 1) return "G9213 Mathf::RoundToInt=" + c.RoundToIntCalls + "，要求1";
            if (c.IntVec3Eq != 1) return "G9213 IntVec3::op_Equality=" + c.IntVec3Eq + "，要求1";
            if (c.LogWarnings != 2) return "G9213 Log::Warning=" + c.LogWarnings + "，要求2（两处校验早退）";
            if (c.BackBranches != 1) return "G9213 回边数=" + c.BackBranches + "，要求1";

            MethodInfo pre = typeof(G9213).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9213 Prefix 方法签名异常";
            if (pre.GetParameters().Length != 4) return "G9213 Prefix 形参数量异常：" + pre.GetParameters().Length;
            return null;
        }

        private sealed class IlCounts
        {
            public int HashSetCtors, RandomElementRoomSet, RandomElementCells, WhereCells, RoomCellsGetter;
            public int GeneratePawnCalls, SpawnCalls, EvaluateCalls, RoundToIntCalls, IntVec3Eq, LogWarnings, BackBranches;
        }

        // 自写 IL 解码器：权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes，不手搓）
        
        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value & 0xFFFF;
                if (v < 0x100) one[v] = op;
                else if ((v >> 8) == 0xFE) two[v & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }

        private static bool Scan(MethodBase host, ref IlCounts c)
        {
            MethodBody body;
            try { body = host.GetMethodBody(); } catch (Exception) { return false; }
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return false;
            EnsureOpcodeTable();
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (i >= il.Length) return false;
                    op = twoByteOps[il[i++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) return false;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    if (i + 4 > il.Length) return false;
                    int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    MethodBase callee = null;
                    try { callee = host.Module.ResolveMethod(tok, null, null); } catch (Exception) { callee = null; }
                    if (callee != null)
                    {
                        Type dt = callee.DeclaringType;
                        string tn = dt != null ? dt.Name : "";
                        string nm = callee.Name;
                        if (op == OpCodes.Newobj && tn == "HashSet`1") c.HashSetCtors++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "GenCollection" && nm == "RandomElement")
                        {
                            ParameterInfo[] cp = callee.GetParameters();
                            if (cp.Length == 1 && cp[0].ParameterType.Name == "HashSet`1") c.RandomElementRoomSet++;
                            else if (cp.Length == 1 && cp[0].ParameterType.Name == "IEnumerable`1") c.RandomElementCells++;
                        }
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "Enumerable" && nm == "Where")
                        {
                            MethodInfo miW = callee as MethodInfo;
                            Type ga = (miW != null && miW.IsGenericMethod) ? miW.GetGenericArguments()[0] : null;
                            if (ga != null && ga.Name == "IntVec3") c.WhereCells++;
                        }
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "Room" && nm == "get_Cells") c.RoomCellsGetter++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "PawnGenerator" && nm == "GeneratePawn") c.GeneratePawnCalls++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "GenSpawn" && nm == "Spawn") c.SpawnCalls++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "SimpleCurve" && nm == "Evaluate") c.EvaluateCalls++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "Mathf" && nm == "RoundToInt") c.RoundToIntCalls++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "IntVec3" && nm == "op_Equality") c.IntVec3Eq++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && tn == "Log" && nm == "Warning") c.LogWarnings++;
                    }
                }
                else if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return false;
                    int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    i += 4 + 4 * cnt;
                    continue;
                }
                if (op.OperandType == OperandType.InlineBrTarget || op.OperandType == OperandType.ShortInlineBrTarget)
                {
                    int delta = op.OperandType == OperandType.ShortInlineBrTarget
                        ? (sbyte)il[i] : (il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24));
                    if (delta < 0) c.BackBranches++;
                }
                i += OperandSize(op);
            }
            return true;
        }
    }
}
