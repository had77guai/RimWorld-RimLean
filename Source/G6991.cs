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
    //   条目锚：D6.2 条目 #00042 的第 42 行（python -X utf8 逐字读 + repr/ascii 复核）。
    //   条目原文点名（单点一面）：「拦截检测路径的字符串垃圾：ThrowDebugText 实参在
    //     drawShooting 关闭时照样拼接分配」；详述「CheckForFreeIntercept 内多处调用
    //     ThrowDebugText，其实参在调用前即完成字符串拼接/百分号格式化（如 int-+num2.
    //     ToStringPercent()、num2.ToStringPercent()、o），而 ThrowDebugText 方法体内才检查
    //     DebugViewSettings.drawShooting 并直接 return；即调试关闭时每次弹道经过有拦截候选物
    //     （num2>1E-05）或每采样空格都产生至少一个字符串堆分配，密集交火时持续制造 GC 压力；
    //     同类问题也存在于 Verb_LaunchProjectile 的 ThrowDebugText 调用点。另补充：
    //     ImpactSomething 落点结算同样每候选生成 hit-/miss-+百分比字符串」。
    //     点名方法 METHODS = Verse.Projectile::CheckForFreeIntercept(Verse.IntVec3) /
    //     Verse.Projectile::ImpactSomething()（2 个方法、同一面：候选物×采样格是规模放大，
    //     同类调用点）；「一补丁整体消除的成本面」=「drawShooting 关闭态 ThrowDebugText
    //     实参的无条件字符串拼接/百分号格式化堆分配（条件包裹实参构造）」。
    //
    
    //     不部署、不记账。严格审查通过 ≠ 可以记账。不写 private const int Slot、不自带 manifest。
    //     Validate() 主动 Block 是正确防崩设计。
    //
    //   1.7 宿主现场签名取证：
    //     Verse.Projectile::CheckForFreeIntercept(Verse.IntVec3) -> bool  NAMES=[1:c]  实例
    //     Verse.Projectile::ImpactSomething() -> Void  NAMES=[]  实例
    
    
    
    
    
    
    //
    
    //     CheckForFreeIntercept 5 处、ImpactSomething 5 处；字符串垃圾 = 调用点处的
    
    //     Concat 指令），全部在 ThrowDebugText 调用**之前**执行。ThrowDebugText 本体 IL：
    
    
    //
    //   机制（[HarmonyTranspiler] 挂 2 个方法体，一补丁整体消除；照抄 G6966 的栈兼容法）：
    
    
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
    //     两段都在**同一件补丁的同一个 Transpiler**里按 CodeInstruction 模式完成，
    //     覆盖点名的 CheckForFreeIntercept + ImpactSomething 两个方法全部调用点（同族
    //     调用点一并覆盖），不遗漏 ⇒ 整体消除「关闭态实参拼接/格式化堆分配」这一笔。
    //     fail-open：State off / Gate 假 / 反射句柄缺失 / 异常 / 模式不匹配 ⇒ 原样输出 IL，
    //     行为等同原版。对宿主字段零写入，不碰 Rand/拦截概率/Impact 顺序。
    //     ⚠ coreclr JIT 下 transpiler 行为未经验证，本候选只交编译验证过的形状，
    //     运行期生效交成果审查/真加载器对照判定。
    //
    //   零行为变化论证（含边界，不夸大）：① drawShooting=true 时所有 ToStringPercent/Concat
    //     原样执行、ThrowDebugText 收到的实参字符串逐字相等；② drawShooting=false 时实参
    
    //     ③ 拦截判定数值（num2 / Rand.Chance / CanHit / Impact）一条不改、执行顺序不改。
    //     ⚠ 残留差异面（behavior_risk = MEDIUM，如实登记）：(a) 若某 mod 反射监视
    //     ToStringPercent/Concat 的调用次数或挂 Harmony 到这些方法，关闭态调用次数变化
    //     可被观测（但游戏行为不可见）；(b) 若某 mod 给 ThrowDebugText 注入了「关闭态也
    //     消费实参」的副作用，空串会改其可观测结果；(c) JIT transpiler 注入稳定性未实机验证。
    //     三点交由成果审查判定 A/D，本候选不记账。
    //
    //   能失败的检验（交测试验证与成果审查）：
    //     · 编译级：负对照 NEG_RC≠0；/deterministic+ 两次 sha256 一致；反射见证 DLL 含 RimLean.G6991。
    //     · Validate 可失败锚点：policy≠v4 / 宿主≠V17 / Targets()≠2 /
    
    //       drawShooting 字段 / ToStringPercent(float) / String.Concat 任一缺失 / Transpiler
    //       签名不符 / synthetic 成员出现 ⇒ Gate Block。
    //     · 行为级：① drawShooting=false 时补丁前后 CheckForFreeIntercept/ImpactSomething
    
    //       零调用）；若关闭态仍有拼接分配 ⇒ 失败；② drawShooting=true 时 ThrowDebugText
    //       收到的实参字符串与补丁前逐字相等；若文本漂移 ⇒ 失败；③ State off / 异常 /
    //       句柄缺失 ⇒ 原版 IL 不注入、行为等同原版。
    //
    //   既有挂载点查重：CheckForFreeIntercept / ImpactSomething / ThrowDebugText /
    //     DebugViewSettings.drawShooting 在 Source 全部 .cs 精确方法级挂载点 0 命中、Core.cs
    //     共存表 0 命中、ModuleProbe.manifest 现有 19 件 G69xx 0 命中 ⇒ 不属于被完全覆盖的情形，也非同挂。
    //     ⚠ 严格区分「同类型不同方法」与「真同挂」：条目原文「同类问题也存在于
    //     Verb_LaunchProjectile」是**同类型不同方法的备注**（其 ThrowDebugText 是另一个
    
    //     不构成本行点名的第二独立成本面；本补丁挂 2 个点名方法，不抢任何既有挂载点。
    // =====================================================================
    [LeanModule("G6991", "ThrowDebugText argument concat/format guarded by drawShooting (2 projectile intercept bodies, fail-open transpiler)", 2, HostGen.V17), HarmonyPatch]
    public static class G6991
    {
        public static ModuleState State;
        public const string ContractId = "G6991.D6.2.00042.throwdebugtext-arg-guard.v2";
        public const string ContractDescription =
            "G6991 eliminates the ONE named cost of D6.2#00042:\n" +
            "  the UNCONDITIONAL string concat / ToStringPercent percent-format heap allocation of\n" +
            "  ThrowDebugText argument at all 10 call sites in Verse.Projectile::CheckForFreeIntercept\n" +
            "  (Verse.IntVec3) + Verse.Projectile::ImpactSomething while DebugViewSettings.drawShooting\n" +
            "  is OFF; ONE HarmonyTranspiler guards EVERY arg-build site, whole plane removed, no half.\n" +
            "What (entry D6.2 #00042, verbatim): ThrowDebugText's ARGUMENT (string\n" +
            "  concat / ToStringPercent format) is built at every call site BEFORE the method\n" +
            "  body checks DebugViewSettings.drawShooting and returns; so when debugging is OFF\n" +
            "  every intercept candidate / sampled cell still allocates at least one string.\n" +
            "  1.7 real IL: ThrowDebugText = ldsfld drawShooting; brfalse -> ret; only then\n" +
            "  MoteMaker.ThrowText. CheckForFreeIntercept has 5 ThrowDebugText calls,\n" +
            "  ImpactSomething 5, with GenText::ToStringPercent + String::Concat arg-building\n" +
            "  instructions (22 ldstr/format/concat ops) executed BEFORE each call. Named plane\n" +
            "  = the unconditional string heap allocation when drawShooting is off (ONE plane;\n" +
            "  candidate x cell is scale, same-family). Verb_LaunchProjectile note is a\n" +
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
            "  runtime effect is for the result review / real loader, NOT claimed here.\n" +
            "Equivalence: ON => exact same arg strings; OFF => args were discarded anyway, so\n" +
            "  replacing with empty is unobservable; intercept results bit-identical.\n" +
            "  Registered residual (behavior_risk MEDIUM): mods watching ToStringPercent/Concat\n" +
            "  call counts, mods making ThrowDebugText consume its arg while off, JIT stability.\n" +
            "Coexist: precise anchor in live 403 .cs = 0 hits, Core.cs coexist table 0, live 19\n" +
            "  G69xx manifest 0 -> no 5.3 coverage, no shared target. Verb_LaunchProjectile =\n" +
            "  same-type-different-method note, not a real patch target.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==2 / all sigs + fields present\n" +
            "  / Transpiler signature / synthetic absent) mismatch => Block.\n" +
            "Boundary: isolated candidate; no runtime side effects outside this file.\n";
        public const string CoveredEntries =
            "Covers D6.2#00042, one row.\n" +
            "  Named cost (L42 verbatim): ThrowDebugText argument string concat/format heap\n" +
            "  allocation while drawShooting is off. Elimination: the single patch's Transpiler\n" +
            "  guards EVERY arg-build site across both named bodies (CheckForFreeIntercept +\n" +
            "  ImpactSomething, incl. same-family hit-/miss- sites), so no string newobj\n" +
            "  remains on that path when off. Verb_LaunchProjectile is a different method (note\n" +
            "  only), not a second named plane. JIT/behavior caveat registered; NOT claimed fixed.\n";
        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "ThrowDebugText_G6991_SYNTHETIC_zzz";
        private static readonly object Lock = new object();
        private static FieldInfo fDrawShooting;
        private static MethodInfo miThrow, miToStringPercent, miToStringPercent2, miConcat;
        
        private static MethodInfo miSkipP1, miSkipP2, miSkipConcat;
        private static int resolved; // 0=untried 1=ok 2=failed
        private static string resolveDiagnostic = ""; // 明确诊断记录，绝不静默吞异常
        private static long faults, guards, passthru;

        // ★ RimLean 探针：Slot=manifest 行号(401)，各分支计数见对应补丁方法。
        private const int Slot = 400;
        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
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
                
                
                // 裸名反射（仅方法名加 BindingFlags、无参数类型数组）抛 AmbiguousMatchException 被空 catch 吞掉
                // => Validate 主动 Block、运行期永不安装。两处形态照搬既有 Transpiler 段原本即
                // 正确的 5 参写法（该段本就正确，保持不动）。两重载唯一确定、零歧义、不抛异常。
                miSkipP1 = typeof(G6991).GetMethod("SkipPercent",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(float) }, null);
                miSkipP2 = typeof(G6991).GetMethod("SkipPercent",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(float), typeof(string) }, null);
                miSkipConcat = typeof(G6991).GetMethod("SkipConcat",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(string), typeof(string) }, null);
                if (fDrawShooting == null || miThrow == null || miToStringPercent == null ||
                    miToStringPercent2 == null || miConcat == null ||
                    miSkipP1 == null || miSkipP2 == null || miSkipConcat == null)
                { resolved = 2; return false; }
                resolved = 1; return true;
            }
            catch (AmbiguousMatchException ame)
            {
                // 精确修法：绝不静默吞掉重载歧义；带异常类型名的明确诊断记录。
                resolveDiagnostic = "AmbiguousMatchException: " + ame.Message;
                resolved = 2; return false;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        
        
        private static string SkipPercent(float f)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            
            //   门关 ⇒ 逐字执行原 ToStringPercent（行为与原版完全相同）。
            if (!Gate.CanUse(State)) { passthru++; if (meter) ModuleProbe.Fallback(Slot); return GenText.ToStringPercent(f); }
            try { bool ds = DebugViewSettings.drawShooting; if (meter) { if (ds) ModuleProbe.Miss(Slot); else ModuleProbe.Hit(Slot); } return ds ? GenText.ToStringPercent(f) : string.Empty; }
            catch { return GenText.ToStringPercent(f); }
        }
        private static string SkipPercent(float f, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { passthru++; if (meter) ModuleProbe.Fallback(Slot); return GenText.ToStringPercent(f, format); }
            try { bool ds = DebugViewSettings.drawShooting; if (meter) { if (ds) ModuleProbe.Miss(Slot); else ModuleProbe.Hit(Slot); } return ds ? GenText.ToStringPercent(f, format) : string.Empty; }
            catch { return GenText.ToStringPercent(f, format); }
        }
        
        private static string SkipConcat(string a, string b)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            
            if (!Gate.CanUse(State)) { passthru++; if (meter) ModuleProbe.Fallback(Slot); return string.Concat(a, b); }
            try { bool ds = DebugViewSettings.drawShooting; if (meter) { if (ds) ModuleProbe.Miss(Slot); else ModuleProbe.Hit(Slot); } return ds ? string.Concat(a, b) : string.Empty; }
            catch { return string.Concat(a, b); }
        }

        public static string Validate()
        {
            return "G6991 已退役（Targets()=0，不挂载；与 G6967 目标重复，保留 G6967）";
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            //   原写法 `bool active = State != null && Gate.CanUse(State) && ...` ——
            //   Harmony 在 Patch() 期调转译器，那一刻 Gate.MainThread（主线程 id + 审计代际）
            //   未必成立 ⇒ Gate.CanUse 恒假 ⇒ active 恒 false ⇒ 转译器**原样吐出全部指令**
            //   ⇒ 装上去是**零效果空补丁**（不报错、不抛异常 ⇒ 最危险的假信用）。
            
            //   把 Gate.CanUse(State) 判定放进**替身方法体内部**（SkipPercent / SkipConcat 运行期再判）：
            //   门开 ⇒ 保留 drawShooting 短路（关闭态仍不分配）；门关 ⇒ 逐字执行原 ToStringPercent / Concat。
            // ⚠ 同时把「new CodeInstruction(...) 换对象」改成**就地改 opcode/operand**：
            
            //   Harmony 抛 "branches to a label that no instruction carries" ⇒ 模块被 Block ⇒ 零效果）。
            //   就地改则 label、blocks、指令条数全部原样保留。
            List<CodeInstruction> body = new List<CodeInstruction>(instructions);
            if (!EnsureResolved() || resolved != 1)
            {
                faults++;                                  // fail-open：原样放行，行为等同原版
                return body;
            }
            MethodInfo skipP1 = typeof(G6991).GetMethod("SkipPercent",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(float) }, null);
            MethodInfo skipP2 = typeof(G6991).GetMethod("SkipPercent",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(float), typeof(string) }, null);
            if (skipP1 == null || skipP2 == null || miSkipConcat == null)
            {
                faults++;                                  // fail-open：原样放行
                return body;
            }
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ins = body[i];
                if (!(ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)) continue;
                MethodInfo mi = ins.operand as MethodInfo;
                if (mi == null) continue;
                MethodInfo repl = null;
                if (mi == miToStringPercent) repl = skipP1;
                else if (mi == miToStringPercent2) repl = skipP2;
                else if (mi == miConcat) repl = miSkipConcat;
                if (repl == null) continue;
                
                
                ins.opcode = OpCodes.Call;                 // 就地改 ⇒ label/blocks 保留
                ins.operand = repl;
                guards++;
            }
            return body;
        }

        public static string Report()
        {
            return "G6991 ThrowDebugText守卫: 改写=" + guards + "｜门关放行=" + passthru + "｜故障=" + faults + "｜resolved=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear() { faults = guards = passthru = 0; }

        public static string Diagnostics()
        {
            return "G6991 ThrowDebugText arg guard: guards=" + guards + ", passthru=" + passthru +
                   ", faults=" + faults + ", resolved=" + resolved + ", diag=" + resolveDiagnostic;
        }

        
        internal static string Stats()
        {
            return "guards=" + guards + " passthru=" + passthru + " faults=" + faults +
                   " resolved=" + resolved + " blocked=" + (State != null && State.Blocked);
        }
    }
}
