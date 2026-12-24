#pragma warning disable 0169, 0414, 0649

// 合同：G_NP039B.D8.6.flicker-probe-memo.v1
// 这部分成本（宿主方法体逐条实读）：



//   ★不改全局 ThingDef::GetCompProperties（1.7 实测 153 调用点），不触及任何 137 个不相干调用方；
//   CompProperties_FireOverlay 按 def 引用缓存（ThingDef.comps 只在 .ctor/def 生成器写入），
//   CompFireOverlayBase / CompDarklightOverlay 按 thing 引用缓存（ThingWithComps.comps 只在 PostMake/ExposeData
//   的 InitializeComps 写入，运行期不变），ConditionalWeakTable 弱键无泄漏。
//   ★下游 Fire::fireSize / CompFireOverlayBase::get_FireSize 等随燃烧变化的取值原样保留，不缓存值本身。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G_NP039B", "D8.6#00062 Graphic_Flicker.DrawWorker 三次组件探测转译记忆化（不改全局共用入口）", 3, HostGen.V17)]
    public static class G_NP039B
    {
        public static ModuleState State;
        private const int Slot = 530;
        public const string ContractId = "G_NP039B.D8.6.flicker-probe-memo.v1";
        public static string ContractDescription =
            "消除这部分成本：Graphic_Flicker.DrawWorker 每次绘制做 " +
            "thingDef.GetCompProperties<CompProperties_FireOverlay> + thing.TryGetComp<CompFireOverlayBase> + " +
            "thing.TryGetComp<CompDarklightOverlay> 三次探测。transpiler 在 DrawWorker 体内把这三处 call 换成按引用缓存的替身，" +
            "一条不漏全覆盖；不改 ThingDef::GetCompProperties 本体，故 153 个全游戏调用点/137 个调用方零外溢。" +
            "缓存键=（ThingDef 引用）/（Thing 引用），弱表；def.comps 仅在 ctor/def 生成器写入，" +
            "ThingWithComps.comps 仅在 PostMake/ExposeData 的 InitializeComps 写入，运行期不变。" +
            "随燃烧变化的 fireSize 读取/Comp::get_FireSize 原样保留，不缓存值。";

        private sealed class PropVal { public CompProperties_FireOverlay V; }
        private sealed class FireVal { public CompFireOverlayBase V; }
        private sealed class DarkVal { public CompDarklightOverlay V; }
        private static readonly ConditionalWeakTable<ThingDef, PropVal> Props = new ConditionalWeakTable<ThingDef, PropVal>();
        private static readonly ConditionalWeakTable<Thing, FireVal> Fires = new ConditionalWeakTable<Thing, FireVal>();
        private static readonly ConditionalWeakTable<Thing, DarkVal> Darks = new ConditionalWeakTable<Thing, DarkVal>();
        private static readonly object Sync = new object();

        private static MethodInfo mDraw, mPropsHelper, mFireHelper, mDarkHelper;
        private static bool resolved;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type gf = AccessTools.TypeByName("Verse.Graphic_Flicker");
            if (gf != null)
                mDraw = AccessTools.Method(gf, "DrawWorker", new Type[] { typeof(Vector3), typeof(Rot4), typeof(ThingDef), typeof(Thing), typeof(float) }, null);
            Type me = typeof(G_NP039B);
            mPropsHelper = me.GetMethod("CachedProps", BindingFlags.Static | BindingFlags.Public);
            mFireHelper = me.GetMethod("CachedFire", BindingFlags.Static | BindingFlags.Public);
            mDarkHelper = me.GetMethod("CachedDark", BindingFlags.Static | BindingFlags.Public);
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mDraw == null ? new MethodBase[0] : new MethodBase[] { mDraw };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        public static CompProperties_FireOverlay CachedProps(ThingDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (def == null) { if (meter) ModuleProbe.Miss(Slot); return null; }
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return def.GetCompProperties<CompProperties_FireOverlay>(); }
            try {
                PropVal v;
                if (Props.TryGetValue(def, out v)) { if (meter) ModuleProbe.Hit(Slot); return v.V; }
                if (meter) ModuleProbe.Miss(Slot);
                var got = def.GetCompProperties<CompProperties_FireOverlay>();
                lock (Sync) { if (!Props.TryGetValue(def, out v)) Props.Add(def, new PropVal { V = got }); }
                return got;
            } catch (Exception) { return def.GetCompProperties<CompProperties_FireOverlay>(); }
        }
        public static CompFireOverlayBase CachedFire(Thing thing)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (thing == null) { if (meter) ModuleProbe.Miss(Slot); return null; }
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return thing.TryGetComp<CompFireOverlayBase>(); }
            try {
                FireVal v;
                if (Fires.TryGetValue(thing, out v)) { if (meter) ModuleProbe.Hit(Slot); return v.V; }
                if (meter) ModuleProbe.Miss(Slot);
                var got = thing.TryGetComp<CompFireOverlayBase>();
                lock (Sync) { if (!Fires.TryGetValue(thing, out v)) Fires.Add(thing, new FireVal { V = got }); }
                return got;
            } catch (Exception) { return thing.TryGetComp<CompFireOverlayBase>(); }
        }
        public static CompDarklightOverlay CachedDark(Thing thing)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (thing == null) { if (meter) ModuleProbe.Miss(Slot); return null; }
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return thing.TryGetComp<CompDarklightOverlay>(); }
            try {
                DarkVal v;
                if (Darks.TryGetValue(thing, out v)) { if (meter) ModuleProbe.Hit(Slot); return v.V; }
                if (meter) ModuleProbe.Miss(Slot);
                var got = thing.TryGetComp<CompDarklightOverlay>();
                lock (Sync) { if (!Darks.TryGetValue(thing, out v)) Darks.Add(thing, new DarkVal { V = got }); }
                return got;
            } catch (Exception) { return thing.TryGetComp<CompDarklightOverlay>(); }
        }

        // ---- 真 IL 锚点计数 ----
        // 用 Harmony 3 的 PatchProcessor.GetOriginalInstructions 读当前版本真 1.7 IL，
        // 按 Transpiler 实际命中的同一 IsNamed 谓词数三处具名 call 锚点：
        //   GetCompProperties<ThingDef 无泛型实参约束> ×1 / TryGetComp<CompFireOverlayBase> ×1 /
        //   TryGetComp<CompDarklightOverlay> ×1。三者各恰好 1 次才算锚点结构成立 ⇒ 返回 1；
        //   任一偏离（漂移/缺失/重复）返回负数（fail-closed，Validate 据此 Block）。
        // ★不采信 tcount/Targets().Count（那只是目标方法数，非 IL 锚点匹配数）。
        private static int CountAnchors(List<CodeInstruction> list)
        {
            int nProps = 0, nFire = 0, nDark = 0;
            for (int i = 0; i < list.Count; i++)
            {
                object op = list[i].operand;
                if (IsNamed(op, "GetCompProperties", "ThingDef", null)) nProps++;
                else if (IsNamed(op, "TryGetComp", "ThingCompUtility", "CompFireOverlayBase")) nFire++;
                else if (IsNamed(op, "TryGetComp", "ThingCompUtility", "CompDarklightOverlay")) nDark++;
            }
            if (nProps == 1 && nFire == 1 && nDark == 1) return 1;
            // 负值编码便于探针诊断具体哪一处偏离：-(100 + nProps*16 + nFire*4 + nDark)
            return -(100 + nProps * 16 + nFire * 4 + nDark);
        }

        public static int AnchorMatches()
        {
            Resolve();
            if (mDraw == null) return -1;
            try
            {
                var insns = new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(mDraw));
                return CountAnchors(insns);
            }
            catch (Exception) { return -2; }
        }

        // 供真 Patch 探针/回显读取的自报计数（与 Stats 同义，字段值本身不是锚点证据）。
        public static string Stats()
        {
            return "anchor=" + AnchorMatches();
        }

        private static bool IsNamed(object operand, string methodName, string declName, string genericArg)
        {
            var mi = operand as MethodInfo;
            if (mi == null || mi.Name != methodName) return false;
            string dn = "";
            try { dn = mi.DeclaringType == null ? "" : mi.DeclaringType.Name; } catch (Exception) { }
            if (dn != declName) return false;
            if (genericArg == null) return true;
            try {
                if (!mi.IsGenericMethod) return false;
                Type[] ga = mi.GetGenericArguments();
                return ga.Length > 0 && ga[0].Name == genericArg;
            } catch (Exception) { return false; }
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instr)
        {
            var list = new List<CodeInstruction>(instr);
            // 锚点数闸：三处具名 call 各恰好 1 处才改写；任一不符 ⇒ 原样放行（与 Validate 锚点计数一致）。
            int nProps = 0, nFire = 0, nDark = 0;
            for (int i = 0; i < list.Count; i++) {
                object op = list[i].operand;
                if (IsNamed(op, "GetCompProperties", "ThingDef", null)) nProps++;
                else if (IsNamed(op, "TryGetComp", "ThingCompUtility", "CompFireOverlayBase")) nFire++;
                else if (IsNamed(op, "TryGetComp", "ThingCompUtility", "CompDarklightOverlay")) nDark++;
            }
            if (nProps != 1 || nFire != 1 || nDark != 1) return list;
            for (int i = 0; i < list.Count; i++) {
                object op = list[i].operand;
                if (IsNamed(op, "GetCompProperties", "ThingDef", null)) {
                    list[i].opcode = OpCodes.Call; list[i].operand = mPropsHelper;
                } else if (IsNamed(op, "TryGetComp", "ThingCompUtility", "CompFireOverlayBase")) {
                    list[i].opcode = OpCodes.Call; list[i].operand = mFireHelper;
                } else if (IsNamed(op, "TryGetComp", "ThingCompUtility", "CompDarklightOverlay")) {
                    list[i].opcode = OpCodes.Call; list[i].operand = mDarkHelper;
                }
            }
            return list;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G_NP039B 要求合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17) return "G_NP039B 宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测";
            if (mDraw == null) return "G_NP039B 目标方法 DrawWorker 解析不到";
            if (mPropsHelper == null || mFireHelper == null || mDarkHelper == null) return "G_NP039B 缓存替身解析不到";
            try {
                int cs = mDraw.GetMethodBody().GetILAsByteArray().Length;
                if (cs != 547) return "G_NP039B 锚点失败：DrawWorker codeSize=" + cs + "，要求 547";
            } catch (Exception e) { return "G_NP039B 锚点失败：取不到方法体 " + Gate.Desc(e); }
            // fail-closed 闸：真 1.7 IL 锚点匹配数必须 =1（三处具名 call 各恰好一次），否则 Block。
            int anchorCount = AnchorMatches();
            if (anchorCount != 1) return "G_NP039B BLOCK: transpiler 真IL锚点匹配数=" + anchorCount + " != 1";
            string[] fakes = { "Verse.Graphic_Flicker::DrawWorkerZZZ", "RimWorld.ThingDef::GetCompPropertiesZZZ" };
            for (int i = 0; i < fakes.Length; i++) {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft != null && AccessTools.Method(ft, fakes[i].Substring(sep + 2)) != null)
                    return "G_NP039B 负对照失败：" + fakes[i] + " 解析到了";
            }
            return null;
        }

        public static string Report()
        {
            return "G_NP039B ｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static void Bind(ModuleState state) { State = state; }
    }
}
