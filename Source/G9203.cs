// G9203 · RoomContents_ToxicWaterRoom.SpawnPool(Map, LayoutRoom) 严苛等价前缀（只替换 MaxBy）

//

//   形态：实例私有方法（mdStatic=False / mdPrivate=True / mdVirtual=False / mdHideBySig=True），fat header(hdr=12)，code_size=327，max_stack=5。
//   逐段：
//     ① room.rects（LayoutRoom 的 public 实例字段 List<CellRect>）上 Enumerable.MaxBy<CellRect,int>，

//     ② Mathf.Min(rect.Width, rect.Height) * 2 → conv.r4 → Mathf.RoundToInt；
//     ③ GridShapeMaker.IrregularLump(rect.CenterCell, map, radius, c => room.Contains(c, 2))；
//     ④ for (i < lump.Count) map.terrainGrid.SetTerrain(lump[i], TerrainDefOf.ToxicWaterShallow)；
//     ⑤ foreach (c in room.Cells)：若 GetEdifice(c,map)==null 且 room.Contains(c,1) 且 !GetTerrain(c,map).IsWater
//        且 RoomGenUtility.IsAdjacentTo(c, n => GetTerrain(n,map).IsWater && room.Contains(n,1), false)
//        → map.terrainGrid.SetTerrain(c, TerrainDefOf.Gravel)。
//
// 二、本模块消除的成本：①的 MaxBy 迭代器 + List<CellRect> 枚举器装箱（每次调用一个 boxed Enumerator）+ 每元素一次委托调用。
//   ②③④⑤ 是必要语义工作，一律原样保留 ⇒ 部分覆盖，不冒充整条消除。
//
// 三、严格等价性论证：
//   MaxBy 对并列最大值取「首个」，故本实现用严格 > （不是 >=）逐元素比较；键与遍历顺序与原版一致；
//   rects 为 null / 空时原版会在 MaxBy 内抛异常，本实现直接 return true 交还原版抛出，异常类型与时序一致；
//   其余调用按原顺序逐个直调宿主公开 API，不改参数、不改顺序、不改副作用（每轮重新读 map.terrainGrid 与原版一致）；
//   副作用开始后若异常，按原版语义向上抛（绝不 return true 重跑，避免二次写地形改变后续判定）。
//
// 四、安全阀：Validate 做形态/极性/字段类型/前缀签名 + 自校准 IL 锚点（唯一泛型 MethodSpec 调用点、
//   2 个 Predicate<IntVec3> 构造点、键选择器方法体实调 CellRect.Area 唯一、TerrainGrid.SetTerrain >=2、
//   宿主 API 面逐项齐全）+ 负对照；任一漂移返回非 null ⇒ Gate Block，永不安装。Prefix 内副作用前任何异常一律 return true 回落原生执行。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9203", "毒性水池房间铺池时以定长循环取最大矩形，省去 LINQ 迭代器与枚举装箱", 1, HostGen.V17), HarmonyPatch]
    public static class G9203
    {
        public static ModuleState State;

        public const string ContractId = "G9203.ColdCore.room-toxic-water-spawnpool.v1";

        public const string ContractDescription =
            "安全阀：Prefix 严苛等价复刻 SpawnPool 主体，唯一替换是把 room.rects.MaxBy(r => r.Area) 改为定长 for 循环" +
            "（严格 > 比较，保留 MaxBy 并列取首个的语义），其余 IrregularLump / SetTerrain / room.Cells 遍历 / Contains / " +
            "GetTerrain / GetEdifice / IsAdjacentTo 一律按原顺序直调宿主公开 API；rects 为空时交还原版抛出以保持异常一致；" +
            "副作用开始后若异常按原版语义上抛、绝不重跑；副作用前任何异常一律 return true 回落原生执行。" +
            "部分覆盖：只消除 MaxBy 的迭代器与枚举装箱，格点填充属必要工作保留。" +
            "Validate 自校准 IL 锚点（唯一泛型调用点 / 2 个 Predicate 构造点 / 键选择器实调 Area / 宿主 API 面齐全）任一漂移即 Gate Block。";

        private static MethodInfo targetMethod;
        private static FieldInfo rectsField;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        // ★ RimLean 特敏探针：Slot=manifest行号(601)，四槽真实分支见 Prefix。
        private const int Slot = 600;

        private static readonly string[] RequiredCallees = new string[]
        {
            "Verse.GridsUtility::GetEdifice",
            "Verse.GridsUtility::GetTerrain",
            "RimWorld.GridShapeMaker::IrregularLump",
            "RimWorld.RoomGenUtility::IsAdjacentTo",
            "Verse.TerrainGrid::SetTerrain",
            "RimWorld.LayoutRoom::Contains",
            "RimWorld.LayoutRoom::get_Cells",
            "Verse.CellRect::get_CenterCell",
            "Verse.CellRect::get_Width",
            "Verse.CellRect::get_Height",
            "UnityEngine.Mathf::Min",
            "UnityEngine.Mathf::RoundToInt"
        };

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(RoomContents_ToxicWaterRoom), "SpawnPool",
                    new Type[] { typeof(Map), typeof(LayoutRoom) }, null);
                rectsField = AccessTools.Field(typeof(LayoutRoom), "rects");
            }
            catch (Exception)
            {
                targetMethod = null;
                rectsField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 实例方法补丁：__instance 为原实例，__0/__1 依次为原方法第 1/2 个实参（Map, LayoutRoom）。
        [HarmonyPrefix]
        private static bool Prefix(RoomContents_ToxicWaterRoom __instance, Map __0, LayoutRoom __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || __0 == null || __1 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool committed = false;
            try
            {
                Map map = __0;
                LayoutRoom room = __1;
                List<CellRect> rects = room.rects;
                if (rects == null || rects.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return true; } // 原版 MaxBy 在此抛 NoElements，交还原版保持异常一致
                CellRect best = rects[0];
                int bestKey = best.Area;
                for (int i = 1; i < rects.Count; i++)
                {
                    CellRect cur = rects[i];
                    int key = cur.Area;
                    if (key > bestKey) { bestKey = key; best = cur; } // 严格 >：与 MaxBy「并列取首个」一致
                }
                int radius = Mathf.RoundToInt((float)(Mathf.Min(best.Width, best.Height) * 2));
                List<IntVec3> lump = GridShapeMaker.IrregularLump(best.CenterCell, map, radius, c => room.Contains(c, 2));
                committed = true; // 自此开始产生副作用：异常按原版语义上抛
                for (int j = 0; j < lump.Count; j++)
                {
                    map.terrainGrid.SetTerrain(lump[j], TerrainDefOf.ToxicWaterShallow);
                }
                foreach (IntVec3 cell in room.Cells)
                {
                    if (GridsUtility.GetEdifice(cell, map) != null) continue;
                    if (!room.Contains(cell, 1)) continue;
                    if (GridsUtility.GetTerrain(cell, map).IsWater) continue;
                    if (!RoomGenUtility.IsAdjacentTo(cell, n => GridsUtility.GetTerrain(n, map).IsWater && room.Contains(n, 1), false)) continue;
                    map.terrainGrid.SetTerrain(cell, TerrainDefOf.Gravel);
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                if (committed) throw;
                return true;
            }
        }

        private sealed class IlInsn
        {
            public OpCode Op;
            public int Token;
            public bool HasToken;
        }

        private static Dictionary<byte, OpCode> oneByteOps;
        private static Dictionary<byte, OpCode> twoByteOps;

        private static void EnsureOpTables()
        {
            if (oneByteOps != null) return;
            Dictionary<byte, OpCode> one = new Dictionary<byte, OpCode>();
            Dictionary<byte, OpCode> two = new Dictionary<byte, OpCode>();
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort v = (ushort)op.Value;
                if (v < 0x100) one[(byte)v] = op;
                else two[(byte)(v & 0xFF)] = op;
            }
            twoByteOps = two;
            oneByteOps = one;
        }

        private static int OperandSize(OperandType t)
        {
            switch (t)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }

        private static List<IlInsn> DecodeIl(byte[] il)
        {
            EnsureOpTables();
            List<IlInsn> list = new List<IlInsn>();
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) throw new InvalidOperationException("IL 在 0xFE 前缀处截断");
                    OpCode v;
                    if (!twoByteOps.TryGetValue(il[i + 1], out v)) throw new InvalidOperationException("未知双字节 opcode");
                    op = v;
                    i += 2;
                }
                else
                {
                    OpCode v;
                    if (!oneByteOps.TryGetValue(il[i], out v)) throw new InvalidOperationException("未知单字节 opcode");
                    op = v;
                    i += 1;
                }
                IlInsn ins = new IlInsn();
                ins.Op = op;
                int size = OperandSize(op.OperandType);
                if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) throw new InvalidOperationException("switch 操作数截断");
                    size = 4 + 4 * BitConverter.ToInt32(il, i);
                }
                if (op.OperandType == OperandType.InlineMethod || op.OperandType == OperandType.InlineField
                    || op.OperandType == OperandType.InlineType || op.OperandType == OperandType.InlineTok)
                {
                    if (i + 4 > il.Length) throw new InvalidOperationException("token 操作数截断");
                    ins.Token = BitConverter.ToInt32(il, i);
                    ins.HasToken = true;
                }
                i += size;
                if (i > il.Length) throw new InvalidOperationException("操作数越过 IL 末尾");
                list.Add(ins);
            }
            return list;
        }

        private static MethodBase ResolveMethodSafe(Module module, int token)
        {
            try { return module.ResolveMethod(token); }
            catch (Exception) { return null; }
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.HostGeneration != HostGen.V17)
                    return "G9203 仅支持 RimWorld 1.7（HostGen.V17）";
                if (targetMethod == null)
                    return "G9203 目标方法缺失：RimWorld.RoomContents_ToxicWaterRoom::SpawnPool(Verse.Map,RimWorld.LayoutRoom)";
                if (targetMethod.IsStatic)
                    return "G9203 目标方法极性漂移：SpawnPool 应为实例方法";
                if (targetMethod.DeclaringType != typeof(RoomContents_ToxicWaterRoom))
                    return "G9203 目标方法声明类型漂移：" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName);
                if (targetMethod.DeclaringType.Assembly.GetName().Name != "Assembly-CSharp")
                    return "G9203 目标方法不在 Assembly-CSharp.dll";
                ParameterInfo[] ps = targetMethod.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != typeof(Map) || ps[1].ParameterType != typeof(LayoutRoom))
                    return "G9203 目标方法参数签名漂移（应为 Map, LayoutRoom）";
                MethodInfo mi = targetMethod as MethodInfo;
                if (mi == null || mi.ReturnType != typeof(void))
                    return "G9203 目标方法返回类型漂移（应为 void）";
                if (rectsField == null || rectsField.IsStatic || rectsField.FieldType != typeof(List<CellRect>))
                    return "G9203 LayoutRoom.rects 反射成员缺失或极性错误（应为实例 List<CellRect>）";

                MethodInfo prefix = typeof(G9203).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                if (prefix == null)
                    return "G9203 Prefix 方法缺失";
                ParameterInfo[] pp = prefix.GetParameters();
                if (prefix.ReturnType != typeof(bool) || pp.Length != 3
                    || pp[0].ParameterType != typeof(RoomContents_ToxicWaterRoom)
                    || pp[1].ParameterType != typeof(Map)
                    || pp[2].ParameterType != typeof(LayoutRoom))
                    return "G9203 Prefix 方法签名异常（应为 bool(RoomContents_ToxicWaterRoom, Map, LayoutRoom)）";

                MethodBody body = mi.GetMethodBody();
                byte[] il = body == null ? null : body.GetILAsByteArray();
                if (il == null || il.Length == 0)
                    return "G9203 目标方法 IL 读取失败";
                List<IlInsn> insns = DecodeIl(il);
                HashSet<string> callees = new HashSet<string>();
                int methodSpecCalls = 0;
                int predicateCtors = 0;
                int setTerrainSites = 0;
                int areaSelectors = 0;
                for (int i = 0; i < insns.Count; i++)
                {
                    IlInsn ins = insns[i];
                    if (!ins.HasToken) continue;
                    if (ins.Op.Value == OpCodes.Call.Value || ins.Op.Value == OpCodes.Callvirt.Value)
                    {
                        if ((ins.Token >> 24) == 0x2B) methodSpecCalls++;
                        MethodBase callee = ResolveMethodSafe(mi.Module, ins.Token);
                        if (callee == null) continue;
                        string owner = callee.DeclaringType == null ? "?" : callee.DeclaringType.FullName;
                        callees.Add(owner + "::" + callee.Name);
                        if (owner == "Verse.TerrainGrid" && callee.Name == "SetTerrain") setTerrainSites++;
                    }
                    else if (ins.Op.Value == OpCodes.Newobj.Value)
                    {
                        MethodBase ctor = ResolveMethodSafe(mi.Module, ins.Token);
                        if (ctor != null && ctor.DeclaringType == typeof(Predicate<IntVec3>)) predicateCtors++;
                    }
                    else if (ins.Op.Value == OpCodes.Ldftn.Value)
                    {
                        MethodInfo local = ResolveMethodSafe(mi.Module, ins.Token) as MethodInfo;
                        if (local == null) continue;
                        MethodBody lb = local.GetMethodBody();
                        if (lb == null) continue;
                        List<IlInsn> sub = DecodeIl(lb.GetILAsByteArray());
                        for (int k = 0; k < sub.Count; k++)
                        {
                            if (!sub[k].HasToken) continue;
                            if (sub[k].Op.Value != OpCodes.Call.Value && sub[k].Op.Value != OpCodes.Callvirt.Value) continue;
                            MethodBase inner = ResolveMethodSafe(local.Module, sub[k].Token);
                            if (inner != null && inner.DeclaringType == typeof(CellRect) && inner.Name == "get_Area") { areaSelectors++; break; }
                        }
                    }
                }
                if (methodSpecCalls != 1) return "G9203 IL 锚点漂移：MaxBy 泛型调用点应唯一，实为 " + methodSpecCalls;
                if (predicateCtors != 2) return "G9203 IL 锚点漂移：Predicate<IntVec3> 构造点应 2 处，实为 " + predicateCtors;
                if (areaSelectors != 1) return "G9203 IL 锚点漂移：最大矩形键选择器（实调 CellRect.Area）应唯一，实为 " + areaSelectors;
                if (setTerrainSites < 2) return "G9203 IL 锚点漂移：TerrainGrid.SetTerrain 调用点应 >=2，实为 " + setTerrainSites;
                for (int i = 0; i < RequiredCallees.Length; i++)
                {
                    if (!callees.Contains(RequiredCallees[i]))
                        return "G9203 IL 锚点漂移：宿主不再调用 " + RequiredCallees[i] + "，等价复刻已过期";
                }
                if (AccessTools.Method(typeof(RoomContents_ToxicWaterRoom), "SpawnPool_G9203_SYNTHETIC_zzz") != null)
                    return "G9203 负对照命中：伪造方法竟存在";
                return null;
            }
            catch (Exception e)
            {
                return "G9203 Validate 异常：" + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G9203 hits=" + hits + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length;
        }
    }
}
// Id: G9203
// ContractId: G9203.ColdCore.room-toxic-water-spawnpool.v1
// Targets: RimLean.G9203.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G9203.Prefix(RoomContents_ToxicWaterRoom __instance, Map __0, LayoutRoom __1)
//   → 等价复刻主体，只把 rects.MaxBy(r => r.Area) 换成定长 for 循环；命中返回 false 跳过原生，异常/未解析一律 return true
// Validate: 形态+极性+字段类型+前缀签名+自校准 IL 锚点（唯一 MethodSpec 调用 / 2 个 Predicate ctor / 键选择器实调 Area /

// HostGen: V17
// 覆盖度: 部分覆盖 —— MaxBy 迭代器与枚举装箱已消除，IrregularLump 与格点地形填充属必要语义工作保留。
