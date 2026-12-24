

//
// 1.7 真 IL（由宿主程序集 Assembly-CSharp.dll 实读核对）：
// Verse.HediffSet::GetRandomNotMissingPart(DamageDef,BodyPartHeight,BodyPartDepth,BodyPartRecord)

// TryRandomElementByWeight×2。原版先 Any 预检，再重新枚举；失败回退再次 Any+枚举。
// 本模块 Prefix 只把选部件流程物化一次，随后仍调用原版同一个 TryRandomElementByWeight 两次，
// 因此候选顺序、权重、Rand.Value 消耗与回退顺序不变。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9282", "GetRandomNotMissingPart 候选单次物化，保留原版权重随机与回退", 2, HostGen.V17), HarmonyPatch]
    public static class G9282
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=manifest行号（510）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=物化选件并短路 / Miss=参数形态不合放行原版；异常 catch 路不计）。
        private const int Slot = 509;
        public const string ContractId = "G9282.D7.3.random-not-missing-part-single-enum.v1";

        
        public static string ContractDescription =
            "安全阀：本模块消除 GetRandomNotMissingPart 2~5 趟身体枚举；" +
            "Prefix 物化合格候选一次，再按原版顺序调用 TryRandomElementByWeight（hitChance 权重）及其 coverage 回退。" +
            "1.7 真 IL 锚：codeSize=212/85 指令/GetNotMissingParts×4/Any×2/TryRandomElementByWeight×2/无 EH；" +
            "签名或形态漂移 Validate 返回非 null 自 Block。State 非 Active/Blocked/参数异常/任何异常一律 return true 放行原方法。" +
            "候选顺序与 RNG 调用不变；behavior_risk=MEDIUM（Any 短路改为一次完整枚举，纯字段读取时点变化）；" +
            "与 G8017 的 PartIsMissing 代际记忆同一目标但机制不同，可共存。";

        private static Type tSet;
        private static MethodInfo mTarget;
        private static bool resolved;
        private static long calls, selections, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget == null ? new MethodBase[0] : new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tSet = AccessTools.TypeByName("Verse.HediffSet");
                if (tSet != null)
                    mTarget = AccessTools.Method(tSet, "GetRandomNotMissingPart",
                        new Type[] { typeof(DamageDef), typeof(BodyPartHeight), typeof(BodyPartDepth), typeof(BodyPartRecord) }, null);
            }
            catch (Exception)
            {
                tSet = null; mTarget = null;
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(HediffSet __instance, object __0, object __1, object __2, object __3,
            ref BodyPartRecord __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || !(__0 is DamageDef) || !(__1 is BodyPartHeight) ||
                    !(__2 is BodyPartDepth) || (__3 != null && !(__3 is BodyPartRecord))) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = Select(__instance, (DamageDef)__0, (BodyPartHeight)__1,
                    (BodyPartDepth)__2, (BodyPartRecord)__3);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        // 候选集合/顺序与原版第二次枚举逐项一致；随机加权与回退仍交给原版同一方法。
        private static BodyPartRecord Select(HediffSet set, DamageDef damDef, BodyPartHeight height,
            BodyPartDepth depth, BodyPartRecord partParent)
        {
            var candidates = new List<BodyPartRecord>(64);
            foreach (BodyPartRecord part in set.GetNotMissingParts(height, depth, null, partParent))
            {
                if (part.coverageAbs > 0f) candidates.Add(part);
            }
            if (candidates.Count == 0)
            {
                fallbacks++;
                foreach (BodyPartRecord part in set.GetNotMissingParts(BodyPartHeight.Undefined, depth, null, partParent))
                {
                    if (part.coverageAbs > 0f) candidates.Add(part);
                }
                if (candidates.Count == 0) return null;
            }
            BodyPartRecord result;
            if (GenCollection.TryRandomElementByWeight(candidates,
                    x => x.coverageAbs * x.def.GetHitChanceFactorFor(damDef), out result))
            {
                selections++;
                return result;
            }
            if (GenCollection.TryRandomElementByWeight(candidates, x => x.coverageAbs, out result))
            {
                selections++;
                return result;
            }
            return null;
        }

        public static void Clear() { calls = selections = fallbacks = faults = 0; }

        public static string Diagnostics()
        {
            return "G9282 calls=" + calls + " selections=" + selections + " fallbacks=" + fallbacks +
                   " faults=" + faults + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G9282 calls=" + calls + " selections=" + selections + " fallbacks=" + fallbacks +
                   " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // Validate 纯静态；前缀只需签名核验，同时以真 IL 证明重复枚举成本仍在。
        public static string Validate()
        {
            Resolve();
            if (tSet == null) return "G9282锚点失败：Verse.HediffSet 缺失";
            if (mTarget == null) return "G9282锚点失败：GetRandomNotMissingPart 签名缺失";
            if (mTarget.IsStatic || mTarget.ReturnType != typeof(BodyPartRecord)) return "G9282锚点失败：返回/实例形态漂移";
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 4 || ps[0].ParameterType != typeof(DamageDef) ||
                ps[1].ParameterType != typeof(BodyPartHeight) || ps[2].ParameterType != typeof(BodyPartDepth) ||
                ps[3].ParameterType != typeof(BodyPartRecord))
                return "G9282锚点失败：参数签名漂移";
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G9282锚点失败：目标不在 Assembly-CSharp.dll";
            if (S062IlScan.OpcodeTableEntries < 200) return "G9282锚点失败：IL 解码器未就绪";
            if (S062IlScan.CodeSize(mTarget) != 212 || S062IlScan.CountInstructions(mTarget) != 85)
                return "G9282锚点失败：codeSize/指令数漂移";
            if (mTarget.GetMethodBody().ExceptionHandlingClauses.Count != 0)
                return "G9282锚点失败：目标新增 EH，Prefix 语义需重审";
            if (S062IlScan.CountCall(mTarget, "GetNotMissingParts", "HediffSet") != 4)
                return "G9282锚点失败：GetNotMissingParts 调用数不是4";
            if (S062IlScan.CountCall(mTarget, "Any", "Enumerable") != 2)
                return "G9282锚点失败：Any 调用数不是2";
            if (S062IlScan.CountCall(mTarget, "TryRandomElementByWeight", "GenCollection") != 2)
                return "G9282锚点失败：TryRandomElementByWeight 调用数不是2";
            if (AccessTools.Method(tSet, "GetRandomNotMissingPart_G9282_Fabricated",
                    new Type[] { typeof(DamageDef), typeof(BodyPartHeight), typeof(BodyPartDepth), typeof(BodyPartRecord) }, null) != null)
                return "G9282负对照失败：伪造方法竟存在";
            return null;
        }
    }
}
// ── manifest 尾注（统一接线；本文件不改正式清单）────────────────────────
// Id: G9282
// ContractId: G9282.D7.3.random-not-missing-part-single-enum.v1
// Bind: RimLean.G9282.Bind(ModuleState)
// Targets: RimLean.G9282.Targets() / [HarmonyTargetMethods]
//   -> Verse.HediffSet::GetRandomNotMissingPart(DamageDef,BodyPartHeight,BodyPartDepth,BodyPartRecord)

// Prefix: RimLean.G9282.Prefix(HediffSet,object,object,object,object,ref BodyPartRecord)
//   -> 参数封闭时物化候选并写 __result+false；异常/Blocked/漂移 => true 放行
// Helper: Select(...)；原版 TryRandomElementByWeight 权重与回退顺序不变
// Validate: 签名+codeSize+指令数+EH+GetNotMissingParts/Any/TryRandom 调用数+负对照；纯静态
// RuntimeGate: State 非 Active/Blocked/异常 => return true；catch 绝不 return false
// BehaviorRisk: MEDIUM
// Coexist: G8017 目标为 PartIsMissing，本模块目标为 GetRandomNotMissingPart，机制不同、写集不相交

// Evidence: 宿主程序集 1.7 实读（GetRandomNotMissingPart IL 结构）
// Clear: RimLean.G9282.Clear()
