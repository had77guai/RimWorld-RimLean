

//   把外层与 StatPart_EnvironmentalEffects.TransformValue 对同一 map+cell 的重复 Roofed/GetRoom/
//   UsesOutdoorTemperature/GetTerrain 查询收敛为一次；ProtectedByEdifice 保持原调用次数。
// 1.7 宿主 Assembly-CSharp.dll IL 实读（指令码与计数见下方 Validate 锚点）：








// 安全阀：Validate 只查静态锚点；两个转译器锚点数/身份不逐字成立时原样返回克隆前备份流（NOP 放行）；
//   运行时 State 非 Active/Blocked、作用域不存在或任何助手异常均直接调用原版查询；finalizer 原样回传异常。
// 行为差异面：原版这两段 IL 只读地图/房间/地形，不写地图、不移动 Thing；mod 若在同一次调用内
//   于自定义 StatPart 里改写地图/建筑/地形，则请求级复用可能返回旧值，属明确披露的 mod 行为风险。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8980", "FinalDeteriorationRate 单次调用内重复环境查询收敛", 2, HostGen.V17), HarmonyPatch]
    public static class G8980
    {
        public static ModuleState State;
        public const string ContractId = "G8980.D13.3.deterioration-request-environment-memo.v1";

        public const string ContractDescription =
            "合同首句：本模块只在一次 FinalDeteriorationRate(Thing,List<string>) 调用内，把外层与 " +
            "StatPart_EnvironmentalEffects.TransformValue 对同一 map+cell 的重复 Roofed/GetRoom/" +
            "UsesOutdoorTemperature/GetTerrain 查询收敛为一次；ProtectedByEdifice 保持原调用次数。\n" +
            "条目：D13.3；候选，未通过验证前不称已修复。\n" +
            "1.7 IL 实读：FinalDeteriorationRate 两参 codeSize=...，IL GetRoom / IL Roofed / " +
            "IL Room::get_UsesOutdoorTemperature / IL GetTerrain / IL 调五参重载；" +
            "EnvironmentalEffects codeSize=...，IL+IL Roofed / IL GetRoom / " +
            "IL Outdoor / IL Terrain / IL ProtectedByEdifice。合计查询次数 " +
            "Roofed 3→1、GetRoom 2→1、Outdoor 2→1、Terrain 2→1。\n" +
            "机制：两参 FinalDeteriorationRate 前缀开请求作用域、finalizer 关作用域；两个方法体的五类调用点" +
            "按解析后 MethodInfo 身份原地替换为同栈形助手。作用域按 map+cell 键，最多记忆 8 个 cell；" +
            "Outdoor 按 Room 引用记忆；无 tick/帧窗口、无跨调用结果复用。\n" +
            "覆盖：成本主体全覆盖。既有清单点名的 GridsUtility::UsesOutdoorTemperature 在 1.7 实际路径" +
            "不是直接调用点，真实调用是 Room::get_UsesOutdoorTemperature；本模块改真实调用点，不为凑数挂空目标。" +
            "ProtectedByEdifice 纳入身份校验与运行时放行。另有部分路径仅部分相同，不在本模块覆盖声明内。\n" +
            "安全阀：Validate 非 null ⇒ Gate Block；转译器目标/锚点数不符或异常 ⇒ 原样返回 codes；" +
            "State 非 Active/Blocked、作用域不存在、缓存槽不足或助手异常 ⇒ 直接调原版查询；" +
            "finalizer 返回 __exception，不吞异常。\n" +
            "行为差异面：原版两段只读地图/房间/地形，不写地图、不移动 Thing；mod 若在同一次调用内的" +
            "自定义 StatPart 改写地图/建筑/地形，请求级复用可能陈旧，须在启用前确认该 mod 风险可接受。";

        private static Type tFinal, tEnv, tThing, tList, tStatRequest, tFloatRef;
        private static Type tCell, tMap, tRoom, tRegionType, tTerrain;
        private static MethodInfo mFinal, mEnv;
        private static MethodInfo mRoofed, mGetRoom, mOutdoor, mTerrain, mProtected;
        private static MethodInfo hRoofed, hGetRoom, hOutdoor, hTerrain, hProtected;
        private static int resolved;

        private const int FinalCodeSize = 109;
        private const int EnvCodeSize = 218;
        private const string SyntheticFinal = "FinalDeteriorationRate_G8980_SYNTHETIC_zzz";
        private const string SyntheticEnv = "TransformValue_G8980_SYNTHETIC_zzz";

        private static long calls, hits, misses, faults, nops, rewrites, scopes, decisions, observations;
        // 性能计数槽位：Slot=模块清单行号(503)，对应五类缓存助手的真实分支。
        private const int Slot = 500;

        [ThreadStatic]
        private static Scope currentScope;

        private sealed class CellMemo
        {
            public Map Map;
            public IntVec3 Cell;
            public bool HaveRoofed;
            public bool Roofed;
            public bool HaveRoom;
            public RegionType RoomRegion;
            public Room Room;
            public bool HaveTerrain;
            public TerrainDef Terrain;
            public bool HaveProtected;
            public bool Protected;
        }

        private sealed class Scope
        {
            public readonly CellMemo[] Cells = new CellMemo[8];
            public int Count;
            public int Depth;
            public bool HaveOutdoor;
            public Room OutdoorRoom;
            public bool Outdoor;
        }

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked()
        {
            return State == null || !State.Active || State.Blocked;
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mFinal != null) list.Add(mFinal);
            if (mEnv != null) list.Add(mEnv);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        private static void Resolve()
        {
            if (resolved != 0) return;
            resolved = 2;
            try
            {
                tFinal = typeof(SteadyEnvironmentEffects);
                tEnv = typeof(StatPart_EnvironmentalEffects);
                tThing = typeof(Thing);
                tList = typeof(List<string>);
                tStatRequest = typeof(StatRequest);
                tFloatRef = typeof(float).MakeByRefType();
                tCell = typeof(IntVec3);
                tMap = typeof(Map);
                tRoom = typeof(Room);
                tRegionType = typeof(RegionType);
                tTerrain = typeof(TerrainDef);

                mFinal = AccessTools.Method(tFinal, "FinalDeteriorationRate",
                    new Type[] { tThing, tList }, null);
                mEnv = AccessTools.Method(tEnv, "TransformValue",
                    new Type[] { tStatRequest, tFloatRef }, null);
                mRoofed = AccessTools.Method(typeof(GridsUtility), "Roofed",
                    new Type[] { tCell, tMap }, null);
                mGetRoom = AccessTools.Method(typeof(RegionAndRoomQuery), "GetRoom",
                    new Type[] { tThing, tRegionType }, null);
                mOutdoor = AccessTools.PropertyGetter(tRoom, "UsesOutdoorTemperature");
                mTerrain = AccessTools.Method(typeof(GridsUtility), "GetTerrain",
                    new Type[] { tCell, tMap }, null);
                mProtected = AccessTools.Method(tFinal, "ProtectedByEdifice",
                    new Type[] { tCell, tMap }, null);

                hRoofed = AccessTools.Method(typeof(G8980), "CachedRoofed",
                    new Type[] { tCell, tMap }, null);
                hGetRoom = AccessTools.Method(typeof(G8980), "CachedGetRoom",
                    new Type[] { tThing, tRegionType }, null);
                hOutdoor = AccessTools.Method(typeof(G8980), "CachedOutdoor",
                    new Type[] { tRoom }, null);
                hTerrain = AccessTools.Method(typeof(G8980), "CachedGetTerrain",
                    new Type[] { tCell, tMap }, null);
                hProtected = AccessTools.Method(typeof(G8980), "CachedProtected",
                    new Type[] { tCell, tMap }, null);

                bool ok = mFinal != null && mEnv != null && mRoofed != null && mGetRoom != null
                    && mOutdoor != null && mTerrain != null && mProtected != null
                    && hRoofed != null && hGetRoom != null && hOutdoor != null
                    && hTerrain != null && hProtected != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mFinal = mEnv = mRoofed = mGetRoom = mOutdoor = mTerrain = mProtected = null;
                hRoofed = hGetRoom = hOutdoor = hTerrain = hProtected = null;
                resolved = 2;
            }
        }

        internal static void EnterScope(ref object state)
        {
            try
            {
                state = null;
                if (Blocked()) return;
                if (currentScope == null) currentScope = new Scope();
                currentScope.Depth++;
                state = currentScope;
                scopes++;
            }
            catch (Exception) { faults++; state = null; }
        }

        internal static Exception LeaveScope(object state, Exception exception)
        {
            try
            {
                if (state is Scope)
                {
                    Scope s = (Scope)state;
                    if (s.Depth > 0) s.Depth--;
                    if (s.Depth == 0)
                    {
                        s.Count = 0;
                        s.HaveOutdoor = false;
                        s.OutdoorRoom = null;
                    }
                }
            }
            catch (Exception) { faults++; }
            return exception;
        }

        private static CellMemo FindCell(IntVec3 cell, Map map, bool create)
        {
            Scope s = currentScope;
            if (s == null) return null;
            for (int i = 0; i < s.Count; i++)
            {
                CellMemo c = s.Cells[i];
                if (c.Map == map && c.Cell == cell) return c;
            }
            if (!create || s.Count >= s.Cells.Length) return null;
            CellMemo made = new CellMemo();
            made.Map = map;
            made.Cell = cell;
            s.Cells[s.Count++] = made;
            return made;
        }

        internal static bool CachedRoofed(IntVec3 cell, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (Blocked()) { observations++; if (meter) ModuleProbe.Fallback(Slot); return GridsUtility.Roofed(cell, map); }
                if (map == null) { observations++; return GridsUtility.Roofed(cell, map); }
                CellMemo c = FindCell(cell, map, true);
                if (c == null) { observations++; if (meter) ModuleProbe.Miss(Slot); return GridsUtility.Roofed(cell, map); }
                if (c.HaveRoofed) { hits++; decisions++; if (meter) ModuleProbe.Hit(Slot); return c.Roofed; }
                bool value = GridsUtility.Roofed(cell, map);
                c.Roofed = value;
                c.HaveRoofed = true;
                misses++; decisions++; if (meter) ModuleProbe.Miss(Slot);
                return value;
            }
            catch (Exception)
            {
                faults++;
                return GridsUtility.Roofed(cell, map);
            }
        }

        internal static Room CachedGetRoom(Thing thing, RegionType regionType)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (Blocked()) { observations++; if (meter) ModuleProbe.Fallback(Slot); return RegionAndRoomQuery.GetRoom(thing, regionType); }
                if (thing == null) { observations++; return RegionAndRoomQuery.GetRoom(thing, regionType); }
                Map map = thing.Map;
                IntVec3 cell = thing.Position;
                CellMemo c = FindCell(cell, map, true);
                if (c == null) { observations++; if (meter) ModuleProbe.Miss(Slot); return RegionAndRoomQuery.GetRoom(thing, regionType); }
                if (c.HaveRoom && c.RoomRegion == regionType) { hits++; decisions++; if (meter) ModuleProbe.Hit(Slot); return c.Room; }
                Room value = RegionAndRoomQuery.GetRoom(thing, regionType);
                c.RoomRegion = regionType;
                c.Room = value;
                c.HaveRoom = true;
                misses++; decisions++; if (meter) ModuleProbe.Miss(Slot);
                return value;
            }
            catch (Exception)
            {
                faults++;
                return RegionAndRoomQuery.GetRoom(thing, regionType);
            }
        }

        internal static bool CachedOutdoor(Room room)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (Blocked()) { observations++; if (meter) ModuleProbe.Fallback(Slot); return room == null ? false : room.UsesOutdoorTemperature; }
                if (room == null || currentScope == null) { observations++; if (meter) ModuleProbe.Miss(Slot); return room == null ? false : room.UsesOutdoorTemperature; }
                Scope s = currentScope;
                if (s.HaveOutdoor && s.OutdoorRoom == room) { hits++; decisions++; if (meter) ModuleProbe.Hit(Slot); return s.Outdoor; }
                bool value = room.UsesOutdoorTemperature;
                s.OutdoorRoom = room;
                s.Outdoor = value;
                s.HaveOutdoor = true;
                misses++; decisions++; if (meter) ModuleProbe.Miss(Slot);
                return value;
            }
            catch (Exception)
            {
                faults++;
                return room == null ? false : room.UsesOutdoorTemperature;
            }
        }

        internal static TerrainDef CachedGetTerrain(IntVec3 cell, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (Blocked()) { observations++; if (meter) ModuleProbe.Fallback(Slot); return GridsUtility.GetTerrain(cell, map); }
                if (map == null) { observations++; return GridsUtility.GetTerrain(cell, map); }
                CellMemo c = FindCell(cell, map, true);
                if (c == null) { observations++; if (meter) ModuleProbe.Miss(Slot); return GridsUtility.GetTerrain(cell, map); }
                if (c.HaveTerrain) { hits++; decisions++; if (meter) ModuleProbe.Hit(Slot); return c.Terrain; }
                TerrainDef value = GridsUtility.GetTerrain(cell, map);
                c.Terrain = value;
                c.HaveTerrain = true;
                misses++; decisions++; if (meter) ModuleProbe.Miss(Slot);
                return value;
            }
            catch (Exception)
            {
                faults++;
                return GridsUtility.GetTerrain(cell, map);
            }
        }

        internal static bool CachedProtected(IntVec3 cell, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (Blocked()) { observations++; if (meter) ModuleProbe.Fallback(Slot); return SteadyEnvironmentEffects.ProtectedByEdifice(cell, map); }
                if (map == null) { observations++; return SteadyEnvironmentEffects.ProtectedByEdifice(cell, map); }
                CellMemo c = FindCell(cell, map, true);
                if (c == null) { observations++; if (meter) ModuleProbe.Miss(Slot); return SteadyEnvironmentEffects.ProtectedByEdifice(cell, map); }
                if (c.HaveProtected) { hits++; decisions++; if (meter) ModuleProbe.Hit(Slot); return c.Protected; }
                bool value = SteadyEnvironmentEffects.ProtectedByEdifice(cell, map);
                c.Protected = value;
                c.HaveProtected = true;
                misses++; decisions++; if (meter) ModuleProbe.Miss(Slot);
                return value;
            }
            catch (Exception)
            {
                faults++;
                return SteadyEnvironmentEffects.ProtectedByEdifice(cell, map);
            }
        }

        public static IEnumerable<CodeInstruction> Transpiler(MethodBase original,
            IEnumerable<CodeInstruction> instructions)
        {
            // 修复要点（双克隆，与 G9009 采用同一策略）：先 IL.Copy 快照未改写备份流，改写只作用于备份副本的克隆；
            // 锚点计数不符与 catch 一律返回备份流，禁止就地改写入参 CodeInstruction 对象（原浅拷贝与入参共享，回退流仍是已改写对象）。
            List<CodeInstruction> backup = IL.Copy(instructions);
            try
            {
                List<CodeInstruction> codes = IL.Copy(backup);
                // 补丁期不检查 State：此时 Bind 尚未调用，检查会把转译器永久 NOP。
                // 运行期开关只由助手内的 Blocked() 执行，确保后续启用仍能生效。
                if (original == null || mFinal == null || mEnv == null
                    || hRoofed == null || hGetRoom == null || hOutdoor == null
                    || hTerrain == null || hProtected == null)
                {
                    nops++;
                    return backup;
                }
                bool isFinal = original.Equals(mFinal);
                bool isEnv = original.Equals(mEnv);
                if (!isFinal && !isEnv) { nops++; return backup; }

                int nRoofed = 0, nRoom = 0, nOutdoor = 0, nTerrain = 0, nProtected = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction ci = codes[i];
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi == mRoofed) { ci.opcode = OpCodes.Call; ci.operand = hRoofed; nRoofed++; }
                    else if (mi == mGetRoom) { ci.opcode = OpCodes.Call; ci.operand = hGetRoom; nRoom++; }
                    else if (mi == mOutdoor) { ci.opcode = OpCodes.Call; ci.operand = hOutdoor; nOutdoor++; }
                    else if (mi == mTerrain) { ci.opcode = OpCodes.Call; ci.operand = hTerrain; nTerrain++; }
                    else if (mi == mProtected) { ci.opcode = OpCodes.Call; ci.operand = hProtected; nProtected++; }
                }

                bool exact = isFinal
                    ? nRoofed == 1 && nRoom == 1 && nOutdoor == 1 && nTerrain == 1 && nProtected == 0
                    : nRoofed == 2 && nRoom == 1 && nOutdoor == 1 && nTerrain == 1 && nProtected == 1;
                if (!exact) { nops++; return backup; }
                rewrites += nRoofed + nRoom + nOutdoor + nTerrain + nProtected;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return backup;
            }
        }

        public static void Clear()
        {
            calls = hits = misses = faults = nops = rewrites = scopes = decisions = observations = 0;
            currentScope = null;
        }

        private static int CodeSize(MethodBase method)
        {
            try
            {
                byte[] il = method.GetMethodBody().GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (mFinal == null || mEnv == null) return "G8980锚点失败：FinalDeteriorationRate/EnvironmentalEffects 解析不到";
                if (mRoofed == null || mGetRoom == null || mOutdoor == null || mTerrain == null || mProtected == null)
                    return "G8980锚点失败：环境查询成员解析不到";
                if (hRoofed == null || hGetRoom == null || hOutdoor == null || hTerrain == null || hProtected == null)
                    return "G8980锚点失败：缓存助手签名解析不到";
                if (mFinal.Module == null || mFinal.Module.Name != "Assembly-CSharp.dll"
                    || mEnv.Module == null || mEnv.Module.Name != "Assembly-CSharp.dll")
                    return "G8980锚点失败：目标不在 Assembly-CSharp.dll";
                
                // 检查方向应为「不再是静态/float/两参形态即报错」，原码把 IsStatic 判反。
                if (!mFinal.IsStatic || mFinal.ReturnType != typeof(float) || mFinal.GetParameters().Length != 2)
                    return "G8980锚点失败：FinalDeteriorationRate 不再是静态 float(Thing,List<string>)";
                if (mEnv.IsStatic || mEnv.ReturnType != typeof(void) || mEnv.GetParameters().Length != 2
                    || mEnv.GetParameters()[1].ParameterType != tFloatRef)
                    return "G8980锚点失败：EnvironmentalEffects.TransformValue 形态漂移";

                byte[] fil = mFinal.GetMethodBody().GetILAsByteArray();
                if (fil.Length != FinalCodeSize)
                    return "G8980锚点②失败：FinalDeteriorationRate codeSize=" + fil.Length + "，要求 " + FinalCodeSize;
                if (fil[0x00] != 0x02 || fil[0x0B] != 0x28 || fil[0x1E] != 0x28
                    || fil[0x2A] != 0x6F || fil[0x3B] != 0x28 || fil[0x41] != 0x28
                    || fil[fil.Length - 1] != 0x2A)
                    return "G8980锚点②失败：FinalDeteriorationRate 指定 IL 操作码漂移";

                byte[] eil = mEnv.GetMethodBody().GetILAsByteArray();
                if (eil.Length != EnvCodeSize)
                    return "G8980锚点②失败：EnvironmentalEffects codeSize=" + eil.Length + "，要求 " + EnvCodeSize;
                if (eil[0x2A] != 0x28 || eil[0x3D] != 0x28 || eil[0x47] != 0x6F
                    || eil[0x63] != 0x28 || eil[0x8E] != 0x28 || eil[0xC3] != 0x28
                    || eil[eil.Length - 1] != 0x2A)
                    return "G8980锚点②失败：EnvironmentalEffects 指定 IL 操作码漂移";

                if (AccessTools.Method(tFinal, SyntheticFinal, Type.EmptyTypes, null) != null
                    || AccessTools.Method(tEnv, SyntheticEnv, Type.EmptyTypes, null) != null)
                    return "G8980锚点③失败：负对照解析到了";
                return null;
            }
            catch (Exception e) { return "G8980锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8980 调用=" + calls + " 命中=" + hits + " 实算=" + misses
                + " 决策=" + decisions + " 观察放行=" + observations + " 改写=" + rewrites + " NOP降级=" + nops + " 作用域=" + scopes + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " misses=" + misses + " decisions=" + decisions + " observations=" + observations + " faults=" + faults
                + " nops=" + nops + " rewrites=" + rewrites + " scopes=" + scopes;
        }

        public static string Report()
        {
            return "G8980 调用=" + calls + "｜命中=" + hits + "｜实算=" + misses + "｜决策=" + decisions + "｜观察放行=" + observations + "｜改写=" + rewrites + "｜NOP降级=" + nops + "｜作用域=" + scopes + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // Core.cs 只对带 [LeanModule] 的外层类执行 CreateClassProcessor，故补丁注解必须位于 G8980 外层。
        // 两个靶共用作用域前缀/finalizer；EnvironmentalEffects 单独调用时也能去掉自身两次 Roofed 的重复。
        [HarmonyPrefix]
        private static void Prefix(ref object __state)
        {
            EnterScope(ref __state);
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(object __state, Exception __exception)
        {
            return LeaveScope(__state, __exception);
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> PatchTranspiler(MethodBase original,
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            try
            {
                return Transpiler(original, snapshot);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G8980", e);
                return snapshot;
            }
        }
    }
}

// Id: G8980
// ContractId: G8980.D13.3.deterioration-request-environment-memo.v1
// Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用

// Prefix: 两个 Targets 共用请求作用域前缀，恒放行
// Postfix: 无
// Transpiler: 外层 PatchTranspiler 按 original 身份原地替换 Roofed/GetRoom/Outdoor/Terrain/Protected 调用；锚点不足即 NOP
// Finalizer: 两个 Targets 共用 finalizer 关作用域并原样返回 __exception

// HostGen: V17
// Clear: 清计数器与当前线程作用域

