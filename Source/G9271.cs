// ============================================================================
// G9271 · Pawn 活动摘要文本逐实例缓存

//   簇 VC-RH-COMP_ACTIVITY_INSPECT_STRING · 频率 ON_DEMAND

//

//   public override void GetSummary(ThingWithComps thing, StringBuilder sb)（实例、虚、void）



//       base.GetSummary(thing, sb);   // 非虚 call 到 ActivityWorker::GetSummary



//           sb.Append(NotInSealedRoom 行，值 ToStringPercent)

//           sb.Append(EnergyHarvesting 行，值 ToStringPercent)

//   base 段（ActivityWorker::GetSummary）追加 ActivityIncrease 行：其中变化率经虚调用
//   GetChangeRatePerDay(thing) 取得，实例类型不同（PawnActivityWorker 本身、或经
//   NociosphereActivityWorker::GetSummary 转调本方法时）结果可不同；随后按
//   comp.State==Active 二选一追加 IsActive 行或 BaseLevel 行（后者带 changePerDayBase）。
//   方法体纯读：无循环、无随机、无状态写入，唯一可观测效果是向调用方持有的 sb 追加文本。
//
// ── 本模块做法 ──────────────────────────────────────────────────────────────
//   以 thing（ThingWithComps）为 ConditionalWeakTable 弱键，缓存「本方法一次追加的
//   完整文本增量」；键覆盖上述全部输入面：worker 运行时类型、虚分派变化率的位模式、
//   ActivityState、changePerDayBase/changePerDayOutside/changePerDayElectroharvester
//   位模式、IsPsychicallySuppressed、IsOutside、HoldingPlatformTarget 存在性与
//   CurrentlyHeldOnPlatform、HeldPlatform 的 HasAttachedElectroharvester、
//   activeLanguage 实例引用、Prefs.DevMode。Prefix 键全等即 sb.Append(缓存增量)
//   并 return false；未命中放行原方法，Postfix 按进入时 sb.Length 切出增量回填；
//   调用期间键发生变化（前后不一致）即丢弃不缓存。
//


//   接口签名，且当前 G9252.cs 尚未落地，编译期或反射期引用都只能臆测。故改为
//   自包含组合缓存：完整键（含虚分派变化率位模式与 worker 类型）使 base 段与
//   本类尾段由同一键确定，命中时一次 Append 写完且顺序逐字不变；未命中时原方法
//   照常执行，其内部 base 调用仍会经过 G9252 的补丁，分层收益不丢失。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   thing 不是 Pawn、comp/Props/health 缺失、CurrentlyHeldOnPlatform 为真但
//   HeldPlatform 为空等原版会抛错或不可键控的情形，一律 return true 交还原生；
//   任何异常记 fallback 并回落原版；校验失败不挂载。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9271", "活动摘要文本逐实例缓存", 2, HostGen.V17)]
    public static class G9271
    {
        public static ModuleState State;
        // ★ 模块探针：Slot=615，四槽打点见 Prefix（受 Probe.S2SlotsReady 门控）。
        private const int Slot = 613;
        public const string ContractId = "G9271.VC-RH-COMP_ACTIVITY_INSPECT_STRING.pawn-summary-cache.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.PawnActivityWorker::GetSummary(Verse.ThingWithComps,System.Text.StringBuilder)@0x060098B7："
            + "原方法先经非虚 call 写 base 段（ActivityIncrease 行，变化率走虚分派，再按 ActivityState 二选一），"
            + "随后按 IsPsychicallySuppressed 早退、NotInSealedRoom、EnergyHarvesting 顺序追加尾段；每次调用重复 GetComp/TryGetComp、虚分派求值、多次 Translate 与 ToStringPercent 拼接。"
            + "本模块以 thing 为弱键缓存一次完整追加增量，键含 worker 类型、虚分派变化率位模式、ActivityState、"
            + "changePerDayBase/changePerDayOutside/changePerDayElectroharvester 位模式、IsPsychicallySuppressed、IsOutside、"
            + "平台持有三态、activeLanguage 引用与 DevMode；命中即 Append 后短路，未命中放行原方法并在后缀回填增量，键在调用期间变化即丢弃。"
            + "严格等价：追加顺序与文本逐字不变，纯读无 RNG 无存档，任何异常回落原生执行。";

        private sealed class Cached
        {
            public Key K;
            public string Result;
            public bool Valid;
        }

        private struct Pending
        {
            public Key K;
            public int StartLen;
            public bool Armed;
        }

        private struct Key
        {
            public Type WorkerType;
            public object Lang;
            public CompActivity Comp;
            public CompHoldingPlatformTarget Holding;
            public Building_HoldingPlatform Platform;
            public Thing TargetHolder;
            public int RateBits;
            public int StateBits;
            public int BaseBits;
            public int OutsideBits;
            public int ElectroBits;
            public bool Suppressed;
            public bool Outside;
            public bool OutsideHas;
            public bool HeldPresent;
            public bool Currently;
            public bool Harvester;
            public bool Dev;

            public bool SameAs(ref Key o)
            {
                return WorkerType == o.WorkerType
                    && ReferenceEquals(Lang, o.Lang)
                    && ReferenceEquals(Comp, o.Comp)
                    && ReferenceEquals(Holding, o.Holding)
                    && ReferenceEquals(Platform, o.Platform)
                    && ReferenceEquals(TargetHolder, o.TargetHolder)
                    && RateBits == o.RateBits
                    && StateBits == o.StateBits
                    && BaseBits == o.BaseBits
                    && OutsideBits == o.OutsideBits
                    && ElectroBits == o.ElectroBits
                    && Suppressed == o.Suppressed
                    && Outside == o.Outside
                    && OutsideHas == o.OutsideHas
                    && HeldPresent == o.HeldPresent
                    && Currently == o.Currently
                    && Harvester == o.Harvester
                    && Dev == o.Dev;
            }
        }

        private static readonly ConditionalWeakTable<ThingWithComps, Cached> Cache =
            new ConditionalWeakTable<ThingWithComps, Cached>();

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static MethodInfo suppressedGetter;
        private static MethodInfo isOutsideMethod;
        private static MethodInfo toStringPercentMethod;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long stores;
        private static long discards;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type[] sig = new Type[] { typeof(ThingWithComps), typeof(StringBuilder) };
                targetMethod = AccessTools.Method(typeof(PawnActivityWorker), "GetSummary", sig);
                baseMethod = AccessTools.Method(typeof(ActivityWorker), "GetSummary", sig);
                PropertyInfo sup = AccessTools.Property(typeof(HediffSet), "IsPsychicallySuppressed");
                suppressedGetter = sup != null ? sup.GetGetMethod() : null;
                isOutsideMethod = AccessTools.Method(typeof(RegionAndRoomQuery), "IsOutside",
                    new Type[] { typeof(Thing) });
                toStringPercentMethod = AccessTools.Method(typeof(GenText), "ToStringPercent",
                    new Type[] { typeof(float), typeof(string) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9271", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            if (targetMethod == null) return;
            MethodInfo pre = typeof(G9271).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9271).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9271 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9271 目标方法缺失：PawnActivityWorker::GetSummary";
            if (targetMethod.DeclaringType != typeof(PawnActivityWorker))
                return "G9271 锚点声明类型异常";
            if (targetMethod.IsStatic)
                return "G9271 目标应为实例方法（须绑 __instance），极性不符";
            if (!targetMethod.IsVirtual)
                return "G9271 目标应为虚方法，极性不符";
            if (targetMethod.ReturnType != typeof(void))
                return "G9271 目标返回类型应为 void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(ThingWithComps) || ps[1].ParameterType != typeof(StringBuilder))
                return "G9271 目标参数形态异常：要求 (ThingWithComps, StringBuilder)";
            if (ps[0].Name != "thing" || ps[1].Name != "sb")
                return "G9271 目标形参名异常：要求 (thing, sb)，Harmony 按名绑定";
            if (baseMethod == null || baseMethod.IsStatic || !SameMethod(targetMethod.GetBaseDefinition(), baseMethod))
                return "G9271 基类 ActivityWorker::GetSummary 锚点不成立";
            if (suppressedGetter == null || suppressedGetter.IsStatic)
                return "G9271 反射成员缺失：HediffSet::IsPsychicallySuppressed getter";
            if (isOutsideMethod == null || !isOutsideMethod.IsStatic)
                return "G9271 反射成员缺失：RegionAndRoomQuery::IsOutside";
            if (toStringPercentMethod == null || !toStringPercentMethod.IsStatic)
                return "G9271 反射成员缺失：GenText::ToStringPercent";
            if (AccessTools.Property(typeof(CompActivity), "Props") == null
                || AccessTools.Property(typeof(CompActivity), "State") == null
                || AccessTools.Property(typeof(CompHoldingPlatformTarget), "CurrentlyHeldOnPlatform") == null
                || AccessTools.Property(typeof(CompHoldingPlatformTarget), "HeldPlatform") == null
                || AccessTools.Property(typeof(Building_HoldingPlatform), "HasAttachedElectroharvester") == null
                || AccessTools.Property(typeof(Prefs), "DevMode") == null)
                return "G9271 键控成员缺失（CompActivity/平台/DevMode）";
            FieldInfo fiLang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (fiLang == null || !fiLang.IsStatic)
                return "G9271 反射成员缺失：LanguageDatabase.activeLanguage 静态字段";
            MethodInfo pre = typeof(G9271).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9271).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool) || post == null)
                return "G9271 Prefix/Postfix 签名异常";
            // 自校准一：IL 长度两路互证（框架归一化读取 vs 方法体字节数），不硬编码历史计数。
            int codeSize;
            string norm;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9271 目标 IL 读取失败：" + (err == null ? "(unknown)" : err);
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9271 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9271 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;
            // 自校准二：从方法体指令流现场推导锚点存在性与次序（base 非虚 call 在前，
            // 其后依次为 IsPsychicallySuppressed 读取、IsOutside、ToStringPercent），
            // 期望全部来自当前方法体本身，不写历史指令数/调用数常量。
            List<CodeInstruction> list;
            try
            {
                DynamicMethod dm = new DynamicMethod("G9271_IL", typeof(void), Type.EmptyTypes);
                list = PatchProcessor.GetOriginalInstructions(targetMethod, dm.GetILGenerator());
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9271", e);
                list = null;
            }
            if (list == null || list.Count == 0)
                return "G9271 取不到宿主原始指令视图";
            int baseIdx = -1, suppIdx = -1, outIdx = -1, pctIdx = -1, baseCall = 0;
            for (int i = 0; i < list.Count; i++)
            {
                MethodBase mb = list[i].operand as MethodBase;
                if (mb == null) continue;
                if (SameMethod(mb, baseMethod))
                {
                    if (baseIdx < 0) baseIdx = i;
                    if (list[i].opcode == OpCodes.Call) baseCall++;
                }
                else if (SameMethod(mb, suppressedGetter))
                {
                    if (suppIdx < 0) suppIdx = i;
                }
                else if (SameMethod(mb, isOutsideMethod))
                {
                    if (outIdx < 0) outIdx = i;
                }
                else if (SameMethod(mb, toStringPercentMethod))
                {
                    if (pctIdx < 0) pctIdx = i;
                }
            }
            if (baseIdx < 0 || suppIdx < 0 || outIdx < 0 || pctIdx < 0)
                return "G9271 锚点不成立：base=" + baseIdx + " suppressed=" + suppIdx + " outside=" + outIdx + " percent=" + pctIdx;
            if (baseCall < 1)
                return "G9271 base 段不再是非虚 call，结构已变";
            if (!(baseIdx < suppIdx && suppIdx < outIdx && outIdx < pctIdx))
                return "G9271 指令次序漂移：base=" + baseIdx + " suppressed=" + suppIdx + " outside=" + outIdx + " percent=" + pctIdx;
            return null;
        }

        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Equals(b)) return true;
            try
            {
                return a.MetadataToken == b.MetadataToken && a.Module == b.Module;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9271", e);
                return false;
            }
        }

        private static bool TryReadKey(PawnActivityWorker worker, ThingWithComps thing, Pawn pawn, out Key key)
        {
            key = default(Key);
            CompActivity comp = thing.GetComp<CompActivity>();
            if (comp == null) return false;
            CompProperties_Activity props = comp.Props;
            if (props == null) return false;
            if (pawn.health == null || pawn.health.hediffSet == null) return false;
            CompHoldingPlatformTarget holding = thing.TryGetComp<CompHoldingPlatformTarget>();
            Building_HoldingPlatform platform = holding != null ? holding.HeldPlatform : null;
            bool currently = holding != null && holding.CurrentlyHeldOnPlatform;
            if (currently && platform == null) return false;
            bool harvester = currently && platform.HasAttachedElectroharvester;
            float rate = worker.GetChangeRatePerDay(thing);
            key.WorkerType = worker.GetType();
            key.Lang = LanguageDatabase.activeLanguage;
            key.Comp = comp;
            key.Holding = holding;
            key.Platform = platform;
            key.TargetHolder = holding != null ? holding.targetHolder : null;
            key.RateBits = BitConverter.SingleToInt32Bits(rate);
            key.StateBits = (int)comp.State;
            key.BaseBits = BitConverter.SingleToInt32Bits(props.changePerDayBase);
            key.OutsideHas = props.changePerDayOutside.HasValue;
            key.OutsideBits = key.OutsideHas
                ? BitConverter.SingleToInt32Bits(props.changePerDayOutside.Value) : 0;
            key.ElectroBits = BitConverter.SingleToInt32Bits(props.changePerDayElectroharvester);
            key.Suppressed = pawn.health.hediffSet.IsPsychicallySuppressed;
            key.Outside = RegionAndRoomQuery.IsOutside(thing);
            key.HeldPresent = holding != null;
            key.Currently = currently;
            key.Harvester = harvester;
            key.Dev = Prefs.DevMode;
            return true;
        }

        private static bool Prefix(PawnActivityWorker __instance, ThingWithComps thing, StringBuilder sb, out Pending __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Pending);
if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || thing == null || sb == null) return true;
            try
            {
                Pawn pawn = thing as Pawn;
                if (pawn == null) { guardedFallbacks++; return true; }
                Key now;
                if (!TryReadKey(__instance, thing, pawn, out now)) { guardedFallbacks++; return true; }
                Cached c;
                if (Cache.TryGetValue(thing, out c) && c.Valid && now.SameAs(ref c.K))
                {
                    sb.Append(c.Result);
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                __state.K = now;
                __state.StartLen = sb.Length;
                __state.Armed = true;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9271", e);
                guardedFallbacks++;
                __state = default(Pending);
                return true;
            }
        }

        private static void Postfix(PawnActivityWorker __instance, ThingWithComps thing, StringBuilder sb, Pending __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__instance == null || thing == null || sb == null) return;
            if (!__state.Armed) return;
            try
            {
                Pawn pawn = thing as Pawn;
                if (pawn == null) { discards++; return; }
                Key now;
                if (!TryReadKey(__instance, thing, pawn, out now)) { discards++; return; }
                if (!now.SameAs(ref __state.K)) { discards++; return; }
                if (sb.Length < __state.StartLen) return;
                string text = sb.ToString(__state.StartLen, sb.Length - __state.StartLen);
                Cached c = Cache.GetOrCreateValue(thing);
                c.K = now;
                c.Result = text;
                c.Valid = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9271", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9271 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " discards=" + discards + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
