using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // 四元组回退列（每个挂载点一行；宿主 DLL = Assembly-CSharp.dll，哈希常量见 Core.cs 的宿主指纹常量）：
    // Verse.TickManager｜TickManagerUpdate｜R01.Transpiler｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.TickManager｜TickManagerUpdate｜R01.Postfix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.TickManager｜TickManagerUpdate｜R01.BudgetMs（被 Transpiler 内联替换进去的取值方法，不是独立补丁）｜同上
    [LeanModule("R01", "整tick边界帧预算闸", 2), HarmonyPatch]
    public static class R01
    {
        public static ModuleState State;
        public const string ContractId = "R01.A2.tick-boundary-frame-budget.v1";
        public const string ContractDescription = "改什么：把原版「一帧内最多连续推进 45.454544 毫秒」这条固定线，换成按目标帧率算出的预算，只在两次完整推进之间决定是否继续；目标可选 30、45、60、... 帧。\n好处：一帧里的连续推进更早收手，把这一帧剩下的墙钟让给画面刷新、镜头与点击响应；单次推进内部一行不改，推进结果不变。\n代价：现实同一秒内完成的游戏推进次数会减少，快进达不到所选倍率；本机没有实测数字，开启属于实验。\n安全网：预算只紧不松，每帧至少跑满一次完整推进，不会停住不动；取值异常或环境变化就按原版线走并自动停用。";

        // 原版常量（DCS133810）。R01 只改这一个被比较的数值，不改判断位置、不改账本。
        public const float VanillaBudgetMs = 45.454544f;
        // 预算下限 = 1000/166 毫秒。R01 只允许比原版更紧，不允许更松。
        public const float MinBudgetMs = 1000f / 166f;
        // 防模拟饿死地板：本帧完整推进次数不足该值时，预算闸不生效。
        public const int MinTicksPerFrame = 1;

        private const int DefaultTargetFps = 60;
        private static readonly MethodInfo BudgetMethod = AccessTools.Method(typeof(R01), nameof(BudgetMs));

        private static int targetFps = DefaultTargetFps;
        private static float budgetMs = Clamp(1000f / (float)DefaultTargetFps);
        private static long frames, ticks, consults, shortFrames, vanillaFallbacks, faults;
        private static int lastTicks, maxTicks;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        { return new MethodBase[] { AccessTools.Method(typeof(TickManager), "TickManagerUpdate") }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.PropertyGetter(typeof(TickManager), "TicksThisFrame"),
                AccessTools.PropertyGetter(typeof(TickManager), "TickRateMultiplier") };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R01要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R01游戏二进制版本未认证";
            MethodBase target = Targets()[0];
            if (target == null) return "R01原TickManagerUpdate签名缺失";
            if (AccessTools.PropertyGetter(typeof(TickManager), "TicksThisFrame") == null) return "R01原TicksThisFrame读取器缺失";
            if (AccessTools.PropertyGetter(typeof(TickManager), "TickRateMultiplier") == null) return "R01原倍率读取器缺失";
            MethodBody body = target.GetMethodBody();
            if (body == null) return "R01原TickManagerUpdate方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || CountAnchor(il) != 1) return "R01原帧预算常量锚点未唯一命中";
            return null;
        }

        
        // BitConverter 在本机为小端，与 IL 的 float 立即数字节序一致。
        private static int CountAnchor(byte[] il)
        {
            byte[] want = BitConverter.GetBytes(VanillaBudgetMs);
            int count = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x22) continue;
                if (il[i + 1] == want[0] && il[i + 2] == want[1] && il[i + 3] == want[2] && il[i + 4] == want[3]) count++;
            }
            return count;
        }

        private static float Clamp(float value)
        {
            if (value > VanillaBudgetMs) value = VanillaBudgetMs;
            if (value < MinBudgetMs) value = MinBudgetMs;
            return value;
        }

        private static int AllowedFps(int value)
        {
            if (value >= 166) return 166;
            if (value >= 60) return 60;
            if (value >= 45) return 45;
            return 30;
        }

        // HUD / 设置页接线点（本模块不改 SettingsUI.cs；是否接入由设置页的后续改动决定）。
        public static int TargetFps
        {
            get { return targetFps; }
            set { targetFps = AllowedFps(value); budgetMs = Clamp(1000f / (float)targetFps); }
        }
        public static float EffectiveBudgetMs { get { return budgetMs; } }

        // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 29（R01），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   两个执行路径：替换体 BudgetMs（转译挂上）+ 注解体 Postfix（帧统计）。
        private const int Slot = 29;

        
        // 调用点位于一次完整 DoSingleTick 之后、扣时与计数与两条均线全部结算之后，下一个 tick 之前。
        public static float BudgetMs(TickManager manager)
        {
            // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 29（R01），从 ModuleProbe.Manifest[] 顺序实数得出。
            
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); vanillaFallbacks++; return VanillaBudgetMs; }
            try
            {
                int done = manager == null ? MinTicksPerFrame : manager.TicksThisFrame;
                if (done < MinTicksPerFrame) { if (meter) ModuleProbe.Fallback(Slot); return float.MaxValue; }
                consults++;
                float budget = Clamp(budgetMs);
                if (budget < VanillaBudgetMs)
                {
                    if (meter) ModuleProbe.Hit(Slot);   // 确实压低了预算
                    State.Hits++;
                }
                else
                {
                    if (meter) ModuleProbe.Miss(Slot);  // 算完了但没压低 ⇒ 放行原线
                    State.Misses++;
                }
                return budget;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "R01.预算取值/" + Gate.Desc(e));
                return VanillaBudgetMs;
            }
        }

        [HarmonyPostfix]
        public static void Postfix(TickManager __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null || __instance.Paused)
            { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                frames++;
                int done = __instance.TicksThisFrame;
                ticks += done;
                lastTicks = done;
                if (done > maxTicks) maxTicks = done;
                float mult = __instance.TickRateMultiplier;
                if (mult > 0f)
                {
                    float demand = Time.deltaTime * 60f * mult;
                    if ((float)done + 0.5f < demand) shortFrames++;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "R01.帧统计/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            frames = 0; ticks = 0; consults = 0; shortFrames = 0; vanillaFallbacks = 0; faults = 0;
            lastTicks = 0; maxTicks = 0;
        }

        public static string Report()
        {
            return "R01 目标帧率=" + targetFps + "｜预算毫秒=" + budgetMs.ToString("0.00") + "｜帧=" + frames + "｜tick=" + ticks + "｜判定=" + consults + "｜截断帧=" + shortFrames + "｜回原线=" + vanillaFallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "R01 目标=" + targetFps + "帧 预算=" + budgetMs.ToString("0.00") + "ms｜帧=" + frames +
                "｜tick=" + ticks + "｜末帧=" + lastTicks + "｜峰值=" + maxTicks +
                "｜判定=" + consults + "｜截断帧=" + shortFrames + "｜回原线=" + vanillaFallbacks + "｜故障=" + faults;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            int hits = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Ldc_R4 || !(c.operand is float)) continue;
                if (Math.Abs((float)c.operand - VanillaBudgetMs) > 0.0005f) continue;
                body[i] = new CodeInstruction(OpCodes.Call, BudgetMethod);
                body.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                hits++;
                i++;
            }
            if (!IL.One(State, hits)) throw new InvalidOperationException("R01原帧预算常量匹配数=" + hits + "，要求1");
            return body;
        }
    }
}
