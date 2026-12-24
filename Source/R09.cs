using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimLean
{
    public static class R09Kernel
    {
        public struct Input
        { public int Level; public float Experience, Today, Delta, Threshold; }
        public struct Output
        { public bool Accepted; public float Experience, Today; }
        public static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static bool TryDecay(int level, float experience, float today, float delta, float threshold,
            out float nextExperience, out float nextToday)
        {
            nextExperience = experience; nextToday = today;
            if (level < 10 || level > 20 || !Finite(experience) || !Finite(today) || !Finite(delta) ||
                !Finite(threshold) || threshold <= 0f || delta >= 0f) return false;
            float e = experience + delta, t = today + delta;
            if (!Finite(e) || !Finite(t) || e <= -1000f || e >= threshold || (level == 20 && e > threshold - 1f)) return false;
            nextExperience = e; nextToday = t; return true;
        }
        public static void EvaluateBatch(Input[] input, Output[] output, int count, int workerBudget)
        {
            if (input == null || output == null || count < 0 || count > 65536 || count > input.Length || count > output.Length)
                throw new ArgumentException("R09纯数值批范围不符");
            int workers = Math.Max(1, Math.Min(64, Math.Min(Environment.ProcessorCount, workerBudget)));
            int parts = Math.Max(1, Math.Min(workers, (count + 1023) / 1024));
            Action<int> run = part =>
            {
                int begin = (int)((long)count * part / parts), end = (int)((long)count * (part + 1) / parts);
                for (int i = begin; i < end; i++)
                {
                    Input value = input[i]; Output next;
                    next.Accepted = TryDecay(value.Level, value.Experience, value.Today, value.Delta, value.Threshold,
                        out next.Experience, out next.Today);
                    output[i] = next;
                }
            };
            if (parts == 1) run(0); else Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = parts }, run);
        }
    }
    [LeanModule("R09", "世界技能衰减原时点纯核", 2, HostGen.V17), HarmonyPatch]
    public static class R09
    {
        public static ModuleState State;
        public const string ContractId = "R09.A0.world-skill-decay.v1";
        public const string ContractDescription = "改什么：不在地图上的世界角色，技能会随时间缓慢退化；本模块在原版技能循环里替它做一次纯数值更新，只写「距上一级」和「距今天」这两个数字。\n好处：世界角色多时更省。\n代价：本身几乎没有代价；但若游戏里装了会改技能衰减幅度的基因 mod（例如免衰减、加剧衰减、衰减倍率），本模块会整条让路交还原版，基因行为逐位不变——这种情况下它等于没有开启。\n安全：等级不在 10 到 20 之间、有完美记忆或超强记忆天赋、升级曲线读数异常、算出越界值时，一律交还原版计算；转译点数量对不上时整模块不挂载。默认关闭。";
        private static MethodInfo trackerTick, interval, learn;
        private static Func<Pawn_SkillTracker, Pawn> trackerPawn;
        private static Func<SkillRecord, BoolUnknown> disabled, permanent;
        private static Func<SimpleCurve> curve;
        [ThreadStatic] private static Pawn currentPawn;

        
        // 问题：纯核路径自己算完衰减就直接 return，record.Interval() 根本不被调用，
        
        //   （_SkillRecord_Interval_Patch 的 Prefix/Postfix、_Interval_Transpiler_Patch、
        //     _SkillRecord_Learn_Patch），三者功能都只调节衰减幅度，于是 R09 开启会让
        //   「免衰减 / 加剧衰减 / 衰减倍率」三类基因静默失效。
        // 兼容做法（模组无关，不针对任何特定第三方）：启动后探一次 SkillRecord.Interval 的运行期补丁表，
        //   只要存在**本模块之外**的补丁，即判定「有 mod 在改衰减幅度」→ R09 不接管，交还原链。
        // 于是：装了衰减基因的存档，基因行为逐位不变；没装的，R09 仍拿满纯核性能。
        // 方向是 fail-closed：探不准、探到异常、或签名对不上，一律交还原版，绝不猜。
        // 代价：VEF 在场时 R09 退化为纯让路（这才是兼容的代价，不是缺陷）。
        private static int probed;                 // 0=未探 1=已探
        private static string foreignDecayOwner;   // ""=无外部补丁；否则为补丁类全名
        private static int deferredByForeign;
        private static bool ForeignDecayPatch()
        {
            if (probed == 0)
            {
                probed = 1; foreignDecayOwner = "";
                try
                {
                    MethodInfo m = interval != null ? interval
                        : AccessTools.Method(typeof(SkillRecord), "Interval", Type.EmptyTypes);
                    if (m == null) { foreignDecayOwner = "<探针失败>"; Gate.Block(State, "R09外部衰减探针目标缺失"); }   // 目标缺失即无法自证无外部补丁
                    if (m != null)
                    {
                        object info = Harmony.GetPatchInfo(m);
                        if (info != null)
                        {
                            foreach (FieldInfo f in info.GetType().GetFields(AccessTools.all))
                            {
                                System.Collections.IEnumerable items = f.GetValue(info) as System.Collections.IEnumerable;
                                if (items == null) continue;
                                foreach (object item in items)
                                {
                                    Patch p = item as Patch;
                                    MethodInfo pm = p == null ? null : p.PatchMethod;
                                    if (pm == null || pm.DeclaringType == null || pm.DeclaringType.Assembly == null) continue;
                                    if (pm.DeclaringType.Assembly == typeof(R09).Assembly) continue;   // 本模块自身一律不算
                                    foreignDecayOwner = pm.DeclaringType.FullName; probed = 1; return true;
                                }
                            }
                        }
                    }
                }
                catch (Exception e) { probed = 1; foreignDecayOwner = "<探针失败>"; Gate.Block(State, "R09外部衰减探针失败/" + Gate.Desc(e)); }   // 探失败 fail-closed 恒让路原版（裸吞会静默接管、有双衰减风险）
            }
            return foreignDecayOwner != null && foreignDecayOwner.Length > 0;
        }
        private static long fast, fallback;
        private struct Scope { public bool Own; public Pawn Previous; }

        public static void Bind(ModuleState state) { State = state; }
        private static Func<T, V> Reader<T, V>(string name)
        {
            FieldInfo field = AccessTools.Field(typeof(T), name) ?? throw new MissingFieldException(typeof(T).FullName, name);
            var m = new DynamicMethod("R09Read" + name, typeof(V), new[] { typeof(T) }, typeof(R09).Module, true);
            var il = m.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field); il.Emit(OpCodes.Ret);
            return (Func<T, V>)m.CreateDelegate(typeof(Func<T, V>));
        }
        private static void Resolve()
        {
            if (interval != null) return;
            trackerPawn = Reader<Pawn_SkillTracker, Pawn>("pawn");
            disabled = Reader<SkillRecord, BoolUnknown>("cachedTotallyDisabled");
            permanent = Reader<SkillRecord, BoolUnknown>("cachedPermanentlyDisabled");
            FieldInfo f = AccessTools.Field(typeof(SkillRecord), "XpForLevelUpCurve");
            var c = new DynamicMethod("R09Curve", typeof(SimpleCurve), Type.EmptyTypes, typeof(R09).Module, true);
            var il = c.GetILGenerator(); il.Emit(OpCodes.Ldsfld, f); il.Emit(OpCodes.Ret);
            curve = (Func<SimpleCurve>)c.CreateDelegate(typeof(Func<SimpleCurve>));
            trackerTick = AccessTools.Method(typeof(Pawn_SkillTracker), "SkillsTickInterval", new[] { typeof(int) });
            learn = AccessTools.Method(typeof(SkillRecord), "Learn", new[] { typeof(float), typeof(bool), typeof(bool) });
            interval = AccessTools.Method(typeof(SkillRecord), "Interval", Type.EmptyTypes);
            if (trackerTick == null || learn == null || interval == null) throw new MissingMethodException("R09实际技能入口缺失");
        }

        // 计量槽位：Slot = Manifest 行号 37（R09），由 ModuleProbe.Manifest[] 的顺序实数得出。
        private const int Slot = 37;
        
        // 离线扫描全部宿主程序集 0 引用、两路独立取证均无命中。SkillRecord.Interval 降级为「本模块调用的原版方法」，
        // 不再是依赖审计目标，第三方打在它身上的三重补丁（pre/post/transpiler）与本模块不再同体。
        public static MethodBase[] Targets() { Resolve(); return new MethodBase[] { trackerTick }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            Resolve();
            return new MethodBase[] { learn,
                AccessTools.Method(typeof(TraitSet), "HasTrait", new[] { typeof(TraitDef) }),
                AccessTools.PropertyGetter(typeof(SkillRecord), "TotallyDisabled"),
                AccessTools.PropertyGetter(typeof(SkillRecord), "PermanentlyDisabled"),
                AccessTools.PropertyGetter(typeof(SkillRecord), "Pawn"),
                AccessTools.PropertyGetter(typeof(SkillRecord), "XpRequiredForLevelUp"),
                AccessTools.Method(typeof(SkillRecord), "XpRequiredToLevelUpFrom", new[] { typeof(int) }),
                AccessTools.Method(typeof(SimpleCurve), "Evaluate", new[] { typeof(float) }),
                AccessTools.PropertyGetter(typeof(SimpleCurve), "PointsCount"),
                AccessTools.Method(typeof(Mathf), "Lerp", new[] { typeof(float), typeof(float), typeof(float) }),
                AccessTools.Method(typeof(WorldPawnsUtility), "IsWorldPawn", new[] { typeof(Pawn) }),
                AccessTools.Method(typeof(WorldPawns), "Contains", new[] { typeof(Pawn) }) };
        }
        public static string Validate()
        {
            try { Resolve(); }
            catch (Exception ex) { return "R09 解析失败: " + Gate.Desc(ex); }
            if (Gate.ContractPolicyVersion < 2) return "R09要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R09宿主二进制版本未认证";
            if (Math.Abs(Mathf.Lerp(1f, 3f, 0.25f) - 1.5f) > 1e-4f)
                return "R09数值插值函数行为验证失败";
            return null;
        }
        [HarmonyPrefix]
        private static void Prefix(object __instance, MethodBase __originalMethod, out Scope __state)
        {
            __state = default(Scope);
            if (__originalMethod != trackerTick) return;
            __state = new Scope { Own = true, Previous = currentPawn }; currentPawn = null;
            if (!Gate.CanUse(State) || __instance.GetType() != typeof(Pawn_SkillTracker)) return;
            try
            {
                Pawn pawn = trackerPawn((Pawn_SkillTracker)__instance);
                if (pawn != null && !pawn.Spawned && pawn.IsWorldPawn()) currentPawn = pawn;
            }
            catch (Exception e) { Gate.Block(State, "R09世界作用域退出/" + Gate.Desc(e)); }
        }
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, Scope __state)
        {
            if (__state.Own) currentPawn = __state.Previous;
            if (__exception != null) Gate.Block(State, "R09原技能调用异常/" + Gate.Desc(__exception));
            return __exception;
        }
        
        
        // List<SkillRecord>::get_Item 只是取记录本身，不参与本改道）。
        // 命中纯核即只写 xpSinceLastLevel / xpSinceMidnight 两个字段；凡拿不准的情形一律调用
        // 真正的 SkillRecord.Interval()，由原版自行处理，行为与原版逐位一致。
        public static void IntervalGate(SkillRecord record)
        {
            // 计量槽位：Slot = Manifest 行号 37（R09），由 ModuleProbe.Manifest[] 的顺序实数得出。
            //   执行路径 = 替换体 IntervalGate（转译把原 SkillRecord::Interval 调用点改道到这里）。
            //   ⚠ Prefix/Finalizer 那一对是**世界作用域栈**的配对包装（Own/Previous 的进出），
            //   它们每次都进，但只有在 trackerTick 那一路上才设 Own；本模块的「做事」面是
            //   IntervalGate，故 Entered 打在 IntervalGate 上（逐帧真调用点），
            //   Prefix/Finalizer 不另计量（避免把「进入作用域」读成「做了事」）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (record == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            
            if (ForeignDecayPatch()) { if (meter) ModuleProbe.Fallback(Slot); deferredByForeign++; Original(record); return; }
            if (currentPawn == null || !Gate.CanUse(State) || record.GetType() != typeof(SkillRecord) ||
                !ReferenceEquals(record.Pawn, currentPawn) ||
                disabled(record) != BoolUnknown.False || permanent(record) != BoolUnknown.False)
            { if (meter) ModuleProbe.Fallback(Slot); Original(record); return; }
            int revision = Gate.ContractRevision;
            try
            {
                int level = record.levelInt;
                if (level < 10 || level > 20) { if (meter) ModuleProbe.Fallback(Slot); Original(record); return; }   
                Pawn_StoryTracker story = record.Pawn.story;
                TraitSet traits = story == null ? null : story.traits;
                if (traits == null || traits.HasTrait(TraitDefOf.PerfectMemory) || traits.HasTrait(TraitDefOf.GreatMemory))
                { if (meter) ModuleProbe.Fallback(Slot); Original(record); return; }   // 完美记忆早退、超强记忆 0.5 折算，两条都交还原版
                SimpleCurve currentCurve = curve();
                if (currentCurve == null || currentCurve.GetType() != typeof(SimpleCurve) ||
                    currentCurve.PointsCount <= 0 || currentCurve.PointsCount > 64)
                { if (meter) ModuleProbe.Fallback(Slot); Original(record); return; }
                float threshold = SkillRecord.XpRequiredToLevelUpFrom(level);
                float next, today;
                if (R09Kernel.TryDecay(level, record.xpSinceLastLevel, record.xpSinceMidnight, Step(level),
                    threshold, out next, out today) && Gate.CanUse(State) && Gate.ContractRevision == revision)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    record.xpSinceLastLevel = next; record.xpSinceMidnight = today; fast++; State.Hits++; return;
                }
            }
            catch (Exception e) { if (meter) ModuleProbe.Fallback(Slot); Gate.Block(State, "R09未提交纯核退出/" + Gate.Desc(e)); }
            if (meter) ModuleProbe.Miss(Slot);   // 前置全过但纯核未提交 ⇒ 交原版
            Original(record);
        }
        // 原版照抄：11 档衰减量逐档取自 SkillRecord.Interval 的 IL 常量
        
        
        //   对应 level 10..20〕。原版各档再乘记忆力系数；本门只在无 GreatMemory 时放行，
        
        private static float Step(int level)
        {
            switch (level)
            {
                case 10: return -0.1f;
                case 11: return -0.2f;
                case 12: return -0.4f;
                case 13: return -0.6f;
                case 14: return -1f;
                case 15: return -1.8f;
                case 16: return -2.8f;
                case 17: return -4f;
                case 18: return -6f;
                case 19: return -8f;
                default: return -12f;
            }
        }
        private static void Original(SkillRecord record) { fallback++; record.Interval(); }
        public static void Clear() { currentPawn = null; }
        public static string Diagnostics()
        {
            return "R09 pure-decay=" + fast + " original-Interval=" + fallback +
                " gene-deferred=" + deferredByForeign +
                " foreign-decay-owner=" + (foreignDecayOwner == null ? "<未探>" : (foreignDecayOwner.Length == 0 ? "<无>" : foreignDecayOwner));
        }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            // 先 IL.Copy 快照 pristine（逐指令拷贝，未改副本），只在 body 副本上改写；
            // 任何异常都返回 pristine 并 Block 留痕，绝不就地改写入参、绝不返回半改写流或 null。
            List<CodeInstruction> body = IL.Copy(instructions);
            List<CodeInstruction> pristine = IL.Copy(body);
            try
            {
                Resolve();
                if (__originalMethod != trackerTick) return body;
                // 定位判据（两重）：①IL.Calls 要求操作数与 SkillRecord.Interval 这个 MethodBase 全等
                
                // 其它调用一并排除在外；②恰一处计数守卫锁死改道范围，零处或多处即抛错
                // → 挂载失败 → Block（fail-safe 可见），不会误伤同体的另两处 get_Item。
                var matches = body.Where(c => IL.Calls(c, interval)).ToArray();
                if (matches.Length != 1) throw new InvalidOperationException("R09原技能间隔调用数=" + matches.Length + "，要求1");
                IL.Redirect(matches[0], AccessTools.Method(typeof(R09), nameof(IntervalGate)));
                return body;
            }
            catch (Exception e)
            {
                try { Gate.Block(State, "R09.Transpiler/" + Gate.Desc(e)); } catch { }
                return pristine;
            }
        }

        public static string Report()
        {
            return "R09 pure-decay=" + fast + " original-Interval=" + fallback + " gene-deferred=" + deferredByForeign + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
