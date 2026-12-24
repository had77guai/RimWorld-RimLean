using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // G9912 · RimWorld.CompProjectileInterceptor::CompTick()
    //
    // 原方法在充能判定、启动充能与充能间隔三个位置分别读取一次 Find.TickManager.TicksGame。
    // 同一个游戏 tick 内 TickManager.TicksGame 不会变化，CompTick 体内部也没有推进 tick 的
    // 调用，故把首次读取提为方法入口处的一次求值、存入局部，三处读取同一局部，
    // 充能判定、计时写入与间隔比较逐位不变。
    //
    // 安全阀：锚点（方法存在、实例、签名、codeSize、关键调用计数）任一不符，
    //   Transpiler 原样回退指令快照，不安装改写；任何异常同样回退原生。
    [LeanModule("G9912", "CompProjectileInterceptor.CompTick 内 TicksGame 单次读取复用", 0, HostGen.V17), HarmonyPatch]
    public static class G9912
    {
        public static ModuleState State;
        private const int Slot = 902;
        public const string ContractId = "G9912.CPI.ticksgame-hoist.v1";
        public const string ContractDescription =
            "改什么：CompProjectileInterceptor.CompTick 在充能判定、启动充能与充能间隔比较三处分别读取 Find.TickManager.TicksGame。\n" +
            "做法：Transpiler 在方法入口把 TicksGame 求值一次存入新局部；三处原读取改为读取同一局部，充能判定、计时写入与间隔比较不变。\n" +
            "等价性：同一个游戏 tick 内 TicksGame 不变化，CompTick 体内没有推进 tick 的调用；属性 getter 只直读 TickManager 计数器，不写游戏状态。\n" +
            "安全阀：锚点（方法存在、实例、签名、codeSize、关键调用计数）任一不符，Transpiler 原样回退指令快照；任何异常同样回退原生。";

        private static MethodInfo targetMethod;
        private static MethodInfo tickManagerGetter;
        private static MethodInfo ticksGameGetter;
        private static long faults, rewrites;

        private const int TargetCodeSize = 462;
        private const int TargetInsns = 147;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.CompProjectileInterceptor");
                if (t != null)
                    targetMethod = AccessTools.Method(t, "CompTick", Type.EmptyTypes);
            }
            if (tickManagerGetter == null || ticksGameGetter == null)
            {
                Type find = AccessTools.TypeByName("Verse.Find");
                if (find != null)
                {
                    tickManagerGetter = AccessTools.Method(find, "get_TickManager", Type.EmptyTypes);
                    Type tm = tickManagerGetter != null ? tickManagerGetter.ReturnType : null;
                    if (tm != null)
                        ticksGameGetter = AccessTools.Method(tm, "get_TicksGame", Type.EmptyTypes);
                }
            }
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
            if (Gate.ContractPolicyVersion < 4) return "G9912要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9912宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9912目标方法缺失：CompProjectileInterceptor::CompTick()";
            if (t.IsStatic) return "G9912锚点失败：目标变成了静态方法";
            if (t.ReturnType != typeof(void)) return "G9912锚点失败：返回类型漂移";
            if (t.GetParameters().Length != 0) return "G9912锚点失败：参数个数漂移";
            if (tickManagerGetter == null || ticksGameGetter == null)
                return "G9912锚点失败：Find.get_TickManager / get_TicksGame 解析不到";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize) return "G9912锚点失败：codeSize=" + cs + "，要求" + TargetCodeSize;
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != TargetInsns) return "G9912锚点失败：指令数=" + nIns + "，要求" + TargetInsns;
            int nTM = S062IlScan.CountCall(t, "get_TickManager", "Find");
            int nTicks = S062IlScan.CountCall(t, "get_TicksGame", null);
            int nCharging = S062IlScan.CountCall(t, "get_Charging", "CompProjectileInterceptor");
            int nReact = S062IlScan.CountCall(t, "get_ReactivatedThisTick", "CompProjectileInterceptor");
            if (nTM < 0 || nTicks < 0 || nCharging < 0 || nReact < 0)
                return "G9912锚点失败：方法体不可读（IL解码失败）";
            if (nTM != 3) return "G9912锚点失败：get_TickManager 命中数=" + nTM + "，要求3";
            if (nTicks != 3) return "G9912锚点失败：get_TicksGame 命中数=" + nTicks + "，要求3";
            if (nCharging != 1) return "G9912锚点失败：get_Charging 命中数=" + nCharging + "，要求1";
            if (nReact != 1) return "G9912锚点失败：get_ReactivatedThisTick 命中数=" + nReact + "，要求1";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9912", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                MethodInfo t = ResolveTarget();
                if (t == null || generator == null || tickManagerGetter == null || ticksGameGetter == null)
                { faults++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                // 定位三对 (get_TickManager, get_TicksGame)
                var heads = new List<int>();
                for (int i = 0; i < src.Count - 1; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "get_TickManager") continue;
                    CodeInstruction next = src[i + 1];
                    if (next.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi2 = next.operand as MethodInfo;
                    if (mi2 == null || mi2.Name != "get_TicksGame") continue;
                    heads.Add(i);
                }
                if (heads.Count != 3) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                LocalBuilder tickLocal = generator.DeclareLocal(typeof(int));

                var skip = new HashSet<int>();
                foreach (int h in heads) { skip.Add(h); skip.Add(h + 1); }

                var result = new List<CodeInstruction>(src.Count + 3);
                // 方法入口：TicksGame 求值一次存入局部
                result.Add(new CodeInstruction(OpCodes.Call, tickManagerGetter));
                result.Add(new CodeInstruction(OpCodes.Callvirt, ticksGameGetter));
                result.Add(new CodeInstruction(OpCodes.Stloc, tickLocal));

                for (int i = 0; i < src.Count; i++)
                {
                    if (skip.Contains(i))
                    {
                        bool isHead = heads.Contains(i);
                        if (isHead)
                        {
                            CodeInstruction ld = new CodeInstruction(OpCodes.Ldloc, tickLocal);
                            if (src[i].labels != null) ld.labels.AddRange(src[i].labels);
                            if (src[i].blocks != null) ld.blocks.AddRange(src[i].blocks);
                            result.Add(ld);
                        }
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
                Probe.ReportException(Slot, "G9912", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static void Clear()
        {
            faults = rewrites = 0;
            targetMethod = null;
            tickManagerGetter = null;
            ticksGameGetter = null;
        }

        public static string Report()
        {
            return "G9912 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "G9912 TicksGame 复用转译次数=" + rewrites + "｜故障=" + faults;
        }

        public static string Stats()
        {
            return "faults=" + faults + " rewrites=" + rewrites;
        }
    }
}
