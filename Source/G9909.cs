using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    
    // 原版 L105 map.pathFinder.MapData.Notify_CellDelta(thing.OccupiedRect()) 求一次矩形，
    // L116（size != IntVec2.One 分支）又调用 thing.OccupiedRect() 一次；GenAdj.OccupiedRect 只读
    // thing.Position/Rotation/def.size 纯算出 CellRect，Notify_CellDelta 只写 pathFinder 数据不改 thing 位置/尺寸。
    
    
    //   则调用原生 GenAdj.OccupiedRect(thing)（与原生第二次求值逐位一致）。
    [LeanModule("G9909", "Pathing.RecalculatePerceivedPathCostUnderThing 两次 OccupiedRect 纯矩形外提复用", 0, HostGen.V17), HarmonyPatch]
    public static class G9909
    {
        public static ModuleState State;
        private const int Slot = 899;
        public const string ContractId = "G9909.D3.3.pathing-occupiedrect-hoist.v1";
        public const string ContractDescription =
            "改什么：Pathing.RecalculatePerceivedPathCostUnderThing 先以 thing.OccupiedRect() 喂 Notify_CellDelta，随后多格分支再次 thing.OccupiedRect() 取 cellRect 供逐格循环。\n" +
            "做法：Transpiler 在第一处 call GenAdj.OccupiedRect 后插入 dup + stloc 新局部(CellRect)；第二处 call 改为 ldloc 局部 + call ResolveRect(thing, cached)。\n" +
            "等价性：OccupiedRect 由 Position/Rotation/def.size 纯算（Thing.Position/Rotation getter 直读字段，GenAdj 只构造 CellRect）；两次调用之间 Notify_CellDelta 只向 pathFinder 数据追加矩形，不改 thing 字段；输入与枚举格集合完全一致。\n" +
            "安全阀：未启用/非主线程/异常 -> ResolveRect 调用原生 GenAdj.OccupiedRect(thing)，与第二次原生求值同值；只匹配恰两处 OccupiedRect；Validate 锚定 codeSize=158、65 指令、OccupiedRect 2、Notify_CellDelta 1、RecalculatePerceivedPathCostAt 2。";

        private static MethodInfo targetMethod;
        private static MethodInfo resolveMethod;
        private static long hits, fallbacks, faults, rewrites;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
                targetMethod = AccessTools.Method(typeof(Pathing), "RecalculatePerceivedPathCostUnderThing", new Type[] { typeof(Thing) });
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
            if (Gate.ContractPolicyVersion < 4) return "G9909要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9909宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9909目标方法缺失：Pathing::RecalculatePerceivedPathCostUnderThing(Thing)";
            if (t.IsStatic) return "G9909目标变成了静态方法";
            if (t.ReturnType != typeof(void)) return "G9909目标返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Thing))
                return "G9909目标形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != 158) return "G9909锚点失败：codeSize=" + cs + "，要求158";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != 65) return "G9909锚点失败：指令数=" + nIns + "，要求65";
            int nRect = S062IlScan.CountCall(t, "OccupiedRect", "GenAdj");
            int nDelta = S062IlScan.CountCall(t, "Notify_CellDelta", "PathFinderMapData");
            int nRecalc = S062IlScan.CountCall(t, "RecalculatePerceivedPathCostAt", "Pathing");
            if (nRect < 0 || nDelta < 0 || nRecalc < 0)
                return "G9909锚点失败：方法体不可读（IL解码失败）";
            if (nRect != 2 || nDelta != 1 || nRecalc != 2)
                return "G9909锚点失败：OccupiedRect/Notify_CellDelta/RecalculatePerceivedPathCostAt=" +
                       nRect + "/" + nDelta + "/" + nRecalc + "，要求2/1/2";
            int nDef = S062IlScan.CountField(t, "def", "Thing");
            if (nDef != 2) return "G9909锚点失败：Thing::def 引用=" + nDef + "，要求2";
            int nSize = S062IlScan.CountField(t, "size", "ThingDef");
            if (nSize != 1) return "G9909锚点失败：ThingDef::size 引用=" + nSize + "，要求1";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9909", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                resolveMethod = typeof(G9909).GetMethod("ResolveRect", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(Thing), typeof(CellRect) }, null);
                if (resolveMethod == null || generator == null || src.Count != 65) { faults++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                int k1 = -1, k2 = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "OccupiedRect" || mi.DeclaringType != typeof(GenAdj)) continue;
                    if (i < 1 || src[i - 1].opcode != OpCodes.Ldarg_1) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    if (k1 < 0) k1 = i;
                    else if (k2 < 0) k2 = i;
                    else { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                }
                if (k1 < 0 || k2 < 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (k2 + 1 >= src.Count || src[k2 + 1].opcode != OpCodes.Stloc_1) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[k2 - 1].opcode != OpCodes.Ldarg_1) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                LocalBuilder rectLocal = generator.DeclareLocal(typeof(CellRect));
                List<CodeInstruction> result = new List<CodeInstruction>(src.Count + 3);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == k1)
                    {
                        result.Add(src[i]);
                        result.Add(new CodeInstruction(OpCodes.Dup));
                        result.Add(new CodeInstruction(OpCodes.Stloc, rectLocal));
                        continue;
                    }
                    if (i == k2)
                    {
                        CodeInstruction loadCached = new CodeInstruction(OpCodes.Ldloc, rectLocal);
                        loadCached.labels.AddRange(src[i].labels);
                        src[i].labels.Clear();
                        result.Add(loadCached);
                        result.Add(new CodeInstruction(OpCodes.Call, resolveMethod));
                        continue;
                    }
                    result.Add(src[i]);
                }
                rewrites++;
                if (meter) ModuleProbe.Hit(Slot);
                return result;
            }
            catch (Exception e)
            {
                faults++;
                Probe.ReportException(Slot, "G9909", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static CellRect ResolveRect(Thing thing, CellRect cached)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                return GenAdj.OccupiedRect(thing);
            }
            hits++;
            return cached;
        }

        public static void Clear()
        {
            hits = fallbacks = faults = rewrites = 0;
            resolveMethod = null;
        }

        public static string Report()
        {
            return "G9909 命中=" + hits + " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "G9909 OccupiedRect 复用命中=" + hits + "｜回退原生矩形=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites;
        }
    }
}
