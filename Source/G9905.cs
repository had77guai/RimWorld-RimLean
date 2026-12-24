using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    
    
    //   模块 Active+主线程时 Clear/Contains/Add 改打在自有 HashSet<IntVec3>；
    //   未启用/非主线程/异常 => 回退原始 List 的 Clear/Contains/Add 行为。
    
    [LeanModule("G9905", "Projectile.CheckForFreeInterceptBetween 已检格去重容器 List.Contains 改 HashSet O(1)", 2, HostGen.V17), HarmonyPatch]
    public static class G9905
    {
        public static ModuleState State;
        private const int Slot = 895;
        public const string ContractId = "G9905.D6.2.projectile-checked-cells-hashset.v1";
        public const string ContractDescription =
            "改什么：Verse.Projectile.CheckForFreeInterceptBetween 的静态去重表 checkedCells（List<IntVec3>）在跨格步进循环中每格做 O(n) Contains/Add；本模块把 Clear/Contains/Add 三处调用改接自有 HashSet<IntVec3>。\n" +
            "证据：全程序集 IL 扫描 checkedCells 仅 4 处引用（本方法 3 处 ldsfld + .cctor 1 处 stsfld），无外部读写；IntVec3 的 Equals/GetHashCode 与 List.Contains 使用同一默认比较器。\n" +
            "严格等价：访问集只做成员去重、从无枚举输出；不改变 0.2 格步进、CheckForFreeIntercept 调用顺序、CanHit 判定与随机掷点。\n" +
            "安全阀：未启用/非主线程/异常 -> 回退原 List 方法；Validate 锚定 codeSize=318、134 指令、checkedCells 字段 3 次及 Clear/Contains/Add 各 1 次。";

        private static readonly HashSet<IntVec3> visited = new HashSet<IntVec3>();
        // ⚠ V7 排雷（MED）：回退/异常路径改打宿主 checkedCells（List）后，visited 与之失步。
        
        private static bool visitedStale;
        private static MethodInfo targetMethod;
        private static long hits, misses, fallbacks, faults, rewrites;
        public static string LastFail;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
                targetMethod = AccessTools.Method(typeof(Projectile), "CheckForFreeInterceptBetween",
                    new Type[] { typeof(Vector3), typeof(Vector3) });
            return targetMethod;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = ResolveTarget();
            return t != null ? new MethodBase[] { t } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9905要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9905宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9905目标方法缺失：Projectile::CheckForFreeInterceptBetween(Vector3,Vector3)";
            if (t.IsStatic) return "G9905目标变成了静态方法";
            if (t.ReturnType != typeof(bool)) return "G9905目标返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Vector3) || ps[1].ParameterType != typeof(Vector3))
                return "G9905目标形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != 318) return "G9905锚点失败：codeSize=" + cs + "，要求318";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != 134) return "G9905锚点失败：指令数=" + nIns + "，要求134";
            int nField = S062IlScan.CountField(t, "checkedCells", "Projectile");
            if (nField != 3) return "G9905锚点失败：checkedCells 字段引用=" + nField + "，要求3";
            int nClear = S062IlScan.CountCall(t, "Clear", "List");
            int nContains = S062IlScan.CountCall(t, "Contains", "List");
            int nAdd = S062IlScan.CountCall(t, "Add", "List");
            if (nClear < 0 || nContains < 0 || nAdd < 0)
                return "G9905锚点失败：方法体不可读（IL解码失败）";
            if (nClear != 1 || nContains != 1 || nAdd != 1)
                return "G9905锚点失败：List.Clear/Contains/Add=" + nClear + "/" + nContains + "/" + nAdd + "，要求1/1/1";
            int nCheck = S062IlScan.CountCall(t, "CheckForFreeIntercept", "Projectile");
            if (nCheck != 2) return "G9905锚点失败：CheckForFreeIntercept 调用=" + nCheck + "，要求2";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9905", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                MethodInfo reset = typeof(G9905).GetMethod("ResetCheckedCells", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<IntVec3>) }, null);
                MethodInfo contains = typeof(G9905).GetMethod("ContainsCheckedCell", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<IntVec3>), typeof(IntVec3) }, null);
                MethodInfo add = typeof(G9905).GetMethod("AddCheckedCell", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(List<IntVec3>), typeof(IntVec3) }, null);
                FieldInfo fChecked = AccessTools.Field(typeof(Projectile), "checkedCells");
                if (reset == null || contains == null || add == null || fChecked == null)
                { faults++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                int nClear = 0, nContains = 0, nAdd = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction c = src[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo m = c.operand as MethodInfo;
                    if (m == null || m.DeclaringType == null || !m.DeclaringType.IsGenericType) continue;
                    if (m.DeclaringType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                    if (m.DeclaringType.GetGenericArguments()[0] != typeof(IntVec3)) continue;
                    if (m.Name == "Clear") { c.opcode = OpCodes.Call; c.operand = reset; nClear++; }
                    else if (m.Name == "Contains") { c.opcode = OpCodes.Call; c.operand = contains; nContains++; }
                    else if (m.Name == "Add") { c.opcode = OpCodes.Call; c.operand = add; nAdd++; }
                }
                if (nClear != 1 || nContains != 1 || nAdd != 1)
                {
                    LastFail = " count=" + src.Count + " nClear=" + nClear + " nContains=" + nContains + " nAdd=" + nAdd + " fChecked=" + (fChecked == null ? "null" : fChecked.Name);
                    faults++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return backup;
                }
                LastFail = null;
                rewrites++;
                if (meter) ModuleProbe.Hit(Slot);
                return src;
            }
            catch (Exception e)
            {
                faults++;
                Probe.ReportException(Slot, "G9905", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        // 由宿主 checkedCells（List）重建 visited（仅在曾走回退/异常路径后调用，正常路径零成本）。
        private static void EnsureVisitedFresh(List<IntVec3> list)
        {
            if (!visitedStale) return;
            visited.Clear();
            if (list != null)
                for (int i = 0; i < list.Count; i++) visited.Add(list[i]);
            visitedStale = false;
        }

        public static void ResetCheckedCells(List<IntVec3> list)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                visitedStale = true;
                list.Clear();
                return;
            }
            try
            {
                visited.Clear();
                visitedStale = false;
                list.Clear();
                hits++;
            }
            catch (Exception e)
            {
                faults++;
                visitedStale = true;
                try { Gate.Block(State, "G9905.reset/" + Gate.Desc(e)); } catch { }
                list.Clear();
            }
        }

        public static bool ContainsCheckedCell(List<IntVec3> list, IntVec3 cell)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                visitedStale = true;
                return list.Contains(cell);
            }
            try
            {
                EnsureVisitedFresh(list);
                bool r = visited.Contains(cell);
                if (r) hits++; else misses++;
                return r;
            }
            catch (Exception e)
            {
                faults++;
                visitedStale = true;
                try { Gate.Block(State, "G9905.contains/" + Gate.Desc(e)); } catch { }
                return list.Contains(cell);
            }
        }

        public static void AddCheckedCell(List<IntVec3> list, IntVec3 cell)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                visitedStale = true;
                list.Add(cell);
                return;
            }
            try
            {
                EnsureVisitedFresh(list);
                visited.Add(cell);
                hits++;
            }
            catch (Exception e)
            {
                faults++;
                visitedStale = true;
                try { Gate.Block(State, "G9905.add/" + Gate.Desc(e)); } catch { }
                list.Add(cell);
            }
        }

        public static void Clear()
        {
            hits = misses = fallbacks = faults = rewrites = 0;
            visited.Clear();
            visitedStale = false;
        }

        public static string Report()
        {
            return "G9905 命中=" + hits + " 未命中=" + misses + " 回退=" + fallbacks +
                   " 故障=" + faults + " 转译=" + rewrites + " 访问集=" + visited.Count;
        }

        public static string Diagnostics()
        {
            return "G9905 去重命中=" + hits + "｜未命中=" + misses + "｜回退原生List=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites + "｜访问集大小=" + visited.Count;
        }
    }
}
