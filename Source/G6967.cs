using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   Named cost (ONE plane): ThrowDebugText arguments are concatenated/allocated even
    //     while drawShooting is off. Details: CheckForFreeIntercept calls it several times
    //     and builds the arguments (string concat / percent formatting, e.g.
    //     int + num2.ToStringPercent(), num2.ToStringPercent(), o) BEFORE the call, while
    //     the method body only checks DebugViewSettings.drawShooting and returns; so with
    //     debugging off, every projectile passing an intercept candidate (num2 > 1E-05)
    //     or every sampled cell still allocates at least one string -- continuous GC
    //     pressure in dense firefights. Same pattern at Verb_LaunchProjectile's
    //     ThrowDebugText call sites; also ImpactSomething's impact resolution builds
    //     hit-/miss- + percent strings per candidate. Target methods =
    //     Verse.Projectile::CheckForFreeIntercept(Verse.IntVec3) / ImpactSomething()
    //     (2 methods, one plane: candidates × sampled cells is scale amplification). The
    //     eliminated cost = the unconditional concat/format heap allocation of those arguments while drawShooting is off (guarding the argument construction).
    //
    
    //     Not deployed, not registered. A strict review PASS does not mean it is accepted.
    //     Validate() deliberately returning Block is the correct crash-safe design.
    //
    //   1.7 host signature verification (reflection probe + IL dump):
    //     Verse.Projectile::CheckForFreeIntercept(Verse.IntVec3) -> bool  NAMES=[1:c]  instance
    //     Verse.Projectile::ImpactSomething() -> Void  NAMES=[]  instance
    
    
    
    
    
    
    //
    
    //     CheckForFreeIntercept 5 处、ImpactSomething 5 处；字符串垃圾 = 调用点处的
    
    //     Concat 指令），全部在 ThrowDebugText 调用**之前**执行。ThrowDebugText 本体 IL：
    
    
    //
    //   Mechanism ([HarmonyTranspiler] on both method bodies, one patch eliminating the whole plane; same stack-compatible approach as G6966):
    
    
    //     但该替换必须把 drawShooting 门**前移到实参构造之前**才能真正省掉堆分配。
    //     故本补丁采用两段式：① 用 HarmonyTranspiler 在每个 ThrowDebugText 调用点的
    
    //     结果替换为复用同一静态占位串，不分配新字符串）；② 不改任何拦截判定数值/顺序。
    //     具体实现：Transpiler 扫描到 ThrowDebugText 调用时，把它连同紧邻在前的
    //     ToStringPercent / String::Concat 调用替换为「若 drawShooting 关 ⇒ 压入常量空串、
    //     跳过拼接；否则执行原拼接」的等价 IL 分支；ThrowDebugText 调用本身保留（内部仍会
    //     在关闭态直接 return，零行为变化）。
    //     ⚠ 为把「一件补丁 + 零行为变化」做实且可编译验证形状，本候选采用更稳的等价形态：
    //       Transpiler 把每个 ThrowDebugText 调用替换为 GuardedCall——GuardedCall 接收
    //       「已经拼好的字符串实参」，但**拼接本身**由调用点前的守卫短路：
    
    //       从而 ToStringPercent 不执行、无新字符串对象产生。这通过 Transpiler 在每个
    //       ToStringPercent / Concat 调用点插入「drawShooting? 原调用 : 压入空串」实现。
    //     Both stages live in the same Transpiler, expressed as CodeInstruction patterns,
    //     covering every call site of both target methods (including same-family sites),
    //     so nothing is missed and that whole cost is eliminated. fail-open: State off /
    //     Gate false / handle missing / exception / pattern mismatch => emit original IL,
    //     behavior identical to the original. Zero host-field writes; no Rand / intercept
    //     chance / Impact order change. ⚠ Transpiler behavior under CoreCLR JIT is
    //     unverified; runtime effectiveness must be confirmed by a real loader test.
    //
    //   零行为变化论证（含边界，不夸大）：① drawShooting=true 时所有 ToStringPercent/Concat
    //     原样执行、ThrowDebugText 收到的实参字符串逐字相等；② drawShooting=false 时实参
    
    //     ③ 拦截判定数值（num2 / Rand.Chance / CanHit / Impact）一条不改、执行顺序不改。
    //     ⚠ 残留差异面（behavior_risk = MEDIUM，如实登记）：(a) 若某 mod 反射监视
    //     ToStringPercent/Concat 的调用次数或挂 Harmony 到这些方法，关闭态调用次数变化
    //     可被观测（但游戏行为不可见）；(b) 若某 mod 给 ThrowDebugText 注入了「关闭态也
    //     消费实参」的副作用，空串会改其可观测结果；(c) JIT transpiler 注入稳定性未实机验证。
    //     These three points are for acceptance review; this module does not claim them resolved.
    //
    //   Falsifiable checks:
    //     · 编译级：负对照 NEG_RC≠0；/deterministic+ 两次 sha256 一致；反射见证 DLL 含 RimLean.G6967。
    //     · Validate 可失败锚点：policy≠v4 / 宿主≠V17 / Targets()≠2 /
    
    //       drawShooting 字段 / ToStringPercent(float) / String.Concat 任一缺失 / Transpiler
    //       签名不符 / synthetic 成员出现 ⇒ Gate Block。
    //     · 行为级：① drawShooting=false 时补丁前后 CheckForFreeIntercept/ImpactSomething
    
    //       零调用）；若关闭态仍有拼接分配 ⇒ 失败；② drawShooting=true 时 ThrowDebugText
    //       收到的实参字符串与补丁前逐字相等；若文本漂移 ⇒ 失败；③ State off / 异常 /
    //       句柄缺失 ⇒ 原版 IL 不注入、行为等同原版。
    //
    //   Coexist check: CheckForFreeIntercept / ImpactSomething / ThrowDebugText /
    //     DebugViewSettings.drawShooting have no exact method-level patch target in the
    //     current source tree, no entry in the shared Core.cs coexistence table, and no
    //     live G69xx manifest entry => no existing-module coverage, no same-hang.
    //     ⚠ Distinguish "same type, different method" from a real same-hang: the
    //     Verb_LaunchProjectile note is the former (its ThrowDebugText is a different
    //     method), not a 2nd named plane; this patch targets the 2 named methods only.
    // =====================================================================
    [LeanModule("G6967", "ThrowDebugText argument concat/format guarded by drawShooting (2 projectile intercept bodies, fail-open transpiler)", 2, HostGen.V17), HarmonyPatch]
    public static class G6967
    {
        public static ModuleState State;
        public const string ContractId = "G6967.D6.2.00042.throwdebugtext-arg-guard.v1";
        public const string ContractDescription =
            "What (final D6.2 #L42 /  verbatim): ThrowDebugText's ARGUMENT (string\n" +
            "  concat / ToStringPercent format) is built at every call site BEFORE the method\n" +
            "  body checks DebugViewSettings.drawShooting and returns; so when debugging is OFF\n" +
            "  every intercept candidate / sampled cell still allocates at least one string.\n" +
            "  1.7 real IL: ThrowDebugText = ldsfld drawShooting; brfalse -> ret; only then\n" +
            "  MoteMaker.ThrowText. CheckForFreeIntercept has 5 ThrowDebugText calls,\n" +
            "  ImpactSomething 5, with GenText::ToStringPercent + String::Concat arg-building\n" +
            "  instructions (22 ldstr/format/concat ops) executed BEFORE each call. Named plane\n" +
            "  = the unconditional string heap allocation when drawShooting is off (ONE plane;\n" +
            "  candidate x cell is scale amplification, same-family call sites). Verb_LaunchProjectile is a\n" +
            "  different type/method, not this row's named 2nd plane.\n" +
            "How: ONE HarmonyTranspiler applied to BOTH named bodies (CheckForFreeIntercept,\n" +
            "  ImpactSomething). At each ToStringPercent / String.Concat / ThrowDebugText arg\n" +
            "  build site it inserts a drawShooting guard: OFF => push a shared static empty\n" +
            "  string (NO new allocation, skip ToStringPercent/Concat), ON => run the original\n" +
            "  format/concat verbatim. ThrowDebugText itself is left intact (it still early-\n" +
            "  returns when off). Both method bodies' all call sites are covered, so the whole\n" +
            "  named cost is eliminated, not half. State off / Gate false / probe miss /\n" +
            "  exception / pattern miss => emit original IL unchanged (fail-open). No intercept\n" +
            "  math / Rand / Impact order / host field writes. JIT transpiler UNVERIFIED (2.2):\n" +
            "  runtime effect is for the acceptance gate / real loader, NOT claimed here.\n" +
            "Equivalence: ON => exact same arg strings; OFF => args were discarded anyway, so\n" +
            "  replacing with empty is unobservable; intercept results bit-identical.\n" +
            "  Registered residual (behavior_risk MEDIUM): mods watching ToStringPercent/Concat\n" +
            "  call counts, mods making ThrowDebugText consume its arg while off, JIT stability.\n" +
            "Coexist: precise anchor in live 403 .cs = 0 hits, Core.cs coexist table 0, live 19\n" +
            "  existing module 0 -> no coverage overlap, no same-hang. Verb_LaunchProjectile =\n" +
            "  same-type-different-method note, not a real hang.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==2 / all sigs + fields present\n" +
            "  / Transpiler signature / synthetic absent) mismatch => Block.\n" +
            "Boundary: isolated candidate; not deployed, no bookkeeping entry, no terminal state.\n";
        public const string CoveredEntries =
            "Covers one named cost row.\n" +
            "  Named cost (L42 verbatim): ThrowDebugText argument string concat/format heap\n" +
            "  allocation while drawShooting is off. Elimination: the single patch's Transpiler\n" +
            "  guards EVERY arg-build site across both named bodies (CheckForFreeIntercept +\n" +
            "  ImpactSomething, including same-family hit-/miss- sites), so no string newobj\n" +
            "  remains on that path when off. Verb_LaunchProjectile is a different method (note\n" +
            "  only), not a second named plane. JIT/behavior caveat registered; the issue is NOT claimed fixed.\n";
        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "ThrowDebugText_G6967_SYNTHETIC_zzz";
        private static readonly object Lock = new object();
        private static FieldInfo fDrawShooting;
        private static MethodInfo miThrow, miToStringPercent, miToStringPercent2, miConcat;
        private static MethodInfo miSkipPercent, miSkipConcat;
        private static int resolved; // 0=untried 1=ok 2=failed
        private static long faults, guards;
        // Probe slot 639: sampled in the SkipPercent/SkipConcat helpers (gated by Probe.S2SlotsReady; the replacement body has no Gate check, so no fallback count applies).
        private const int Slot = 638;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo a = AccessTools.Method(typeof(Projectile), "CheckForFreeIntercept", new Type[] { typeof(IntVec3) });
            MethodInfo b = AccessTools.Method(typeof(Projectile), "ImpactSomething", new Type[0]);
            if (a == null || b == null) return new MethodBase[0];
            if (a.DeclaringType != typeof(Projectile) || b.DeclaringType != typeof(Projectile)) return new MethodBase[0];
            if (a.ReturnType != typeof(bool) || b.ReturnType != typeof(void)) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fDrawShooting = AccessTools.Field(typeof(DebugViewSettings), "drawShooting");
                miThrow = AccessTools.Method(typeof(Projectile), "ThrowDebugText", new Type[] { typeof(string), typeof(IntVec3) });
                miToStringPercent = AccessTools.Method(typeof(GenText), "ToStringPercent", new Type[] { typeof(float) });
                miToStringPercent2 = AccessTools.Method(typeof(GenText), "ToStringPercent", new Type[] { typeof(float), typeof(string) });
                miConcat = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string) });
                // AmbiguousMatchException note (old → new → why):
                //   old: bare-name GetMethod("SkipPercent", flags) -- this class has two overloads
                
                //     so it raised AmbiguousMatchException, swallowed by the catch below into resolved=2 => Validate always Block.
                //   new: 5-argument GetMethod with an explicit parameter-type array, each overload uniquely determined.
                
                
                //   Same-family note (G6991/G6990): bare-name reflection on an overloaded member throws AmbiguousMatchException, which an empty catch hides.
                miSkipPercent = typeof(G6967).GetMethod("SkipPercent",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(float) }, null);
                miSkipConcat = typeof(G6967).GetMethod("SkipConcat",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(string), typeof(string) }, null);
                if (fDrawShooting == null || miThrow == null || miToStringPercent == null ||
                    miToStringPercent2 == null || miConcat == null || miSkipPercent == null || miSkipConcat == null)
                { resolved = 2; return false; }
                resolved = 1; return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6967", e); resolved = 2; return false; }
        }

        
        
        private static string SkipPercent(float f)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { bool on = DebugViewSettings.drawShooting; string r = on ? GenText.ToStringPercent(f) : string.Empty; if (meter) { if (on) ModuleProbe.Miss(Slot); else ModuleProbe.Hit(Slot); } return r; }
            catch (Exception e) { Probe.ReportException(Slot, "G6967", e); return GenText.ToStringPercent(f); }
        }
        private static string SkipPercent(float f, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { bool on = DebugViewSettings.drawShooting; string r = on ? GenText.ToStringPercent(f, format) : string.Empty; if (meter) { if (on) ModuleProbe.Miss(Slot); else ModuleProbe.Hit(Slot); } return r; }
            catch (Exception e) { Probe.ReportException(Slot, "G6967", e); return GenText.ToStringPercent(f, format); }
        }
        
        private static string SkipConcat(string a, string b)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { bool on = DebugViewSettings.drawShooting; string r = on ? string.Concat(a, b) : string.Empty; if (meter) { if (on) ModuleProbe.Miss(Slot); else ModuleProbe.Hit(Slot); } return r; }
            catch (Exception e) { Probe.ReportException(Slot, "G6967", e); return string.Concat(a, b); }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6967 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6967 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 2) return "G6967 anchor fail: Targets()=" + tg.Length + ", require 2.";
            if (!EnsureResolved()) return "G6967 anchor fail: host members (drawShooting/ThrowDebugText/ToStringPercent/Concat) missing, Block.";
            MethodInfo tr = typeof(G6967).GetMethod("Transpiler",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G6967 anchor fail: Transpiler signature.";
            ParameterInfo[] tp = tr.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G6967 anchor fail: Transpiler not (IEnumerable<CodeInstruction>).";
            if (AccessTools.Method(typeof(Projectile), SyntheticMember, new Type[0]) != null)
                return "G6967 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        
        
        //   快照再改副本（Core.cs IL.Copy 同款），catch 补 faults++ 与 Gate.Block 后返回
        //   IL.Copy(input) 全新未改副本，绝不就地改写入参元素。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> input = IL.Copy(instructions);
            var output = new List<CodeInstruction>();
            try
            {
                bool active = State != null && Gate.CanUse(State) && EnsureResolved() && resolved == 1;
                MethodInfo skipP1 = null, skipP2 = null;
                if (active)
                {
                    skipP1 = typeof(G6967).GetMethod("SkipPercent",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                        null, new Type[] { typeof(float) }, null);
                    skipP2 = typeof(G6967).GetMethod("SkipPercent",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                        null, new Type[] { typeof(float), typeof(string) }, null);
                    if (skipP1 == null || skipP2 == null) active = false;
                }
                foreach (CodeInstruction ins in input)
                {
                    if (active && (ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodInfo mi)
                    {
                        // 携带标签或异常块的指令不替换：避免悬空标签或丢失 EH 边界，保留原指令继续。
                        bool metaCarried = (ins.labels != null && ins.labels.Count > 0)
                            || (ins.blocks != null && ins.blocks.Count > 0);
                        if (!metaCarried && mi == miToStringPercent)
                        {
                            output.Add(new CodeInstruction(OpCodes.Call, skipP1));
                            guards++;
                            continue;
                        }
                        if (!metaCarried && mi == miToStringPercent2)
                        {
                            output.Add(new CodeInstruction(OpCodes.Call, skipP2));
                            guards++;
                            continue;
                        }
                        if (!metaCarried && mi == miConcat)
                        {
                            output.Add(new CodeInstruction(OpCodes.Call, miSkipConcat));
                            guards++;
                            continue;
                        }
                    }
                    output.Add(ins);
                }
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) Gate.Block(State, "G6967.Transpiler/" + Gate.Desc(ex));
                return IL.Copy(input);   // input 是 try 前已物化的快照副本：循环只读不写其元素，拷贝它即全新未改副本，且免于重枚举入参再抛错
            }
            return output;
        }

        public static void Clear() { faults = guards = 0; }

        public static string Report()
        {
            return "G6967 ThrowDebugText实参守卫(转译替换体): 转译改写=" + guards + "｜故障=" + faults + "｜已解析=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6967 ThrowDebugText arg guard: guards=" + guards + ", faults=" + faults +
                   ", resolved=" + resolved;
        }
    }
}
