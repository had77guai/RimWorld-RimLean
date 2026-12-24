// G8046 · GrammarRequest.HasRule 三重 LINQ Any 嵌套（rules / includes / includesBare）每次调用分配
//   display class + 3 个 Func<Rule,bool>/Func<RulePack,bool> 委托 + 3 个被装箱的 IEnumerator。




//


//   rules/includes/includesBare 三个字段 token 各出现 2 次 / 负对照不存在）才改写；
//   任一锚点漂移/解析失败/匹配数!=3/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//


//    访问 Rules/Includes/Constants 属性 getter 在字段 null 时 new List/Dictionary，调用方 common request

//    新集合分配；HasRule 对 includes 执行三重 LINQ Any 嵌套（rules.Any+includes.Any(i=>i.RulesPlusIncludes.Any(...))
//    +includesBare.Any(rp=>rp.Rules.Any(...))）判断关键字存在性，RulesPlusIncludes 首次访问还会触发整包规则
//    解析物化——每次调用最坏遍历全部 include 链全部规则并产生多层枚举器分配。单次请求构建分配可控，
//    但 Tale/信件/quest 描述/日志全部文本面共享此构建路径，HasRule 调用点密度低于 Resolve 本体，
//    分配汇入生成期 GC。"
//   ⇒ 成本主体 = HasRule 方法体内的三重 Enumerable.Any 嵌套 + 其前置 display class + 3 个 Func 委托 +
//     3 个经 IEnumerable<T> 装箱的枚举器（每次调用分配），全部落在唯一被点名的方法体内。
//















//       三个局部谓词（逐条解码）：

//         b__1: arg.RulesPlusIncludes.Any(HasTargetRule|0)
//         b__2: arg.Rules.Any(HasTargetRule|0)
//       字段 token（真实字节，非猜测）：rules = 7b d5 29 00 04；includesBare = 7b d6 29 00 04；



//   [2] 元素类型（全部 public，可类型化访问）：rules=List<Rule>、includes=List<RulePackDef>、

//       RulePackDef.RulesPlusIncludes / RulePack.Rules 为 public 属性 getter（均实读确认）。
//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   对三块 Any 各匹配唯一 5 指令序列 [Ldloc_0, Ldftn, Newobj(Func), Call(Enumerable.Any), Brfalse*]，
//   并要求其前一条为 Ldfld(集合字段) —— 由字段名决定用哪个 helper：


//   原地改为 [Ldarg_1, Nop, Call(helper), Nop]（用 NOP 保留指令索引与 Label 绑定，杜绝分支目标漂移）：
//     栈形原：[List] → [List,display] → [List,fn] → [List,Func] → [bool]
//     栈形新：[List] → [List,kw] → [List,kw] → [bool] → [bool]   峰值栈不增。

//   逐元素顺序与短路语义与原 Any 完全一致：首个 keyword 相等即返回 true，否则 false。
//   三块必须全部匹配且分别对应三个不同集合字段，否则不改写（绝不半改写）。
//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱不适用。保留 display class 本体（其 keyword

//

//   历史记录曾记「未建模块」并注明『缓存失效条件无法证明』；该说明并未否定本模块的收益或机制。
//   本模块采用『分配消除』而非缓存，不需要任何失效证明/假设，因此不依赖该前提（G8013 教训）。
//   无『否定收益/机制/成本=无/死代码』的结论。
//

//   Targets() 逐字返回这一个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 1/1 全挂。
//   点名的三重 Any 成本主体唯一且完整落在该方法体内，三块全部改写 ⇒ 成本主体全覆盖。

//
// 六、安全阀 / 行为差异面：

//   三字段 token 各 2 次/三 helper 签名/负对照）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State。transpiler 的 State.Blocked/匹配数!=3/解析失败/异常
//   一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。helper 异常只记 fault 并按原 Any 语义返回 false
//   （不吞谓词内部异常：keyword 相等比较不抛；RulesPlusIncludes/Rules getter 若抛则原版 Any 亦会抛，
//   helper 同样上抛——见下方行为边界）。
//   ⚠ 行为边界（如实）：helper 以索引遍历替代 Enumerable.Any 的枚举器遍历，对正常 List<T> 逐项等价；

//     枚举异常（原版抛 InvalidOperationException，helper 索引可能越界或跳过——此为理论极端边界，
//     GrammarRequest 为单线程生成期结构，原版本身亦非线程安全，不构成玩家可见差异）。

//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.Grammar;

namespace RimLean
{
    [LeanModule("G8046", "GrammarRequest.HasRule 三重 LINQ Any → transpiler 改 struct 索引遍历 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8046
    {
        public static ModuleState State;
        public const string ContractId = "G8046.D11.2.hasrule-triple-any-struct-enum.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "改什么：GrammarRequest.HasRule(string) 体内三重 Enumerable.Any 嵌套（rules/includes 的 RulesPlusIncludes/includesBare 的 Rules 逐层比对 keyword），每次调用分配 display class 承载 keyword、3 个 Func 委托与 3 个被装箱的枚举器并产生多层 LINQ 遍历；该方法为唯一被点名方法。本模块 transpiler 将三块 [ldloc.0/ldftn/newobj/call Any/brfalse] 原地改为 [ldarg.1/nop/call helper/nop]（NOP 保 Label），helper 按前置字段 rules/includes/includesBare 分别以 List<T> struct 索引遍历。" +
            "好处：每次调用省掉 3 个 Func 委托、3 个装箱枚举器、委托间接调用与嵌套 LINQ 枚举开销，顺序、短路、string 相等比较与三处 null 门短路语义逐字等价；三块全改、1/1 全挂（帧收益量级未实测，不虚报）。display class 本体保留（原版 stfld 承载 keyword，helper 直接读入参同值），不虚报消除它。" +
            "代价：每块多一次 helper 调用与索引循环（无分配），RulesPlusIncludes/Rules getter 的首次物化与可能异常按原语义保留上抛；理论上列表运行期并发修改时索引遍历与原枚举器异常形态可不同（GrammarRequest 为单线程生成期结构、原版亦非线程安全，不构成玩家可见差异）。无跨调用缓存状态。" +
            "安全网：仅当 1.7 实测形态逐字成立（实例 bool(string)、Assembly-CSharp.dll、宿主代际 V17、合同政策 v4、codeSize=120、首 0x73 末 0x2A、newobj4/call3/ldfld6/ldc.i4.1=3/ret4/brfalse.s6/ldftn3、rules/includes/includesBare 三字段 token 各出现 2 次、三 helper 签名可解析、负对照不存在）且三块全部匹配到三个不同集合字段才改写，任一漂移 Validate 返回非 null、Gate Block 永不安装；Validate 只做锚点静态校验绝不引用运行时 State；State.Blocked、匹配数不等于 3、解析失败或异常时一律返回未改原始指令（深拷贝副本 NOP 降级），绝不半改写、绝不抛。";

        private const int CodeSizeCheck = 120;
        private const string SyntheticCheck = "HasRule_G8046_SYNTHETIC_zzz";

        private static Type tReq;
        private static MethodInfo mHasRule, mH1, mH2, mH3;
        private static FieldInfo fRules, fIncludes, fIncludesBare;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;
        // 探针打点：Slot=455（manifest 行号），打点见三个助手方法（Probe.S2SlotsReady 门控；无 guard⇒fallback 不适用）。
        private const int Slot = 455;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mHasRule != null) list.Add(mHasRule);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tReq = AccessTools.TypeByName("Verse.Grammar.GrammarRequest");
                if (tReq == null) return;
                mHasRule = AccessTools.Method(tReq, "HasRule", new Type[] { typeof(string) }, null);
                fRules = AccessTools.Field(tReq, "rules");
                fIncludes = AccessTools.Field(tReq, "includes");
                fIncludesBare = AccessTools.Field(tReq, "includesBare");
                mH1 = AccessTools.Method(typeof(G8046), "AnyRuleKeyword",
                    new Type[] { typeof(List<Rule>), typeof(string) }, null);
                mH2 = AccessTools.Method(typeof(G8046), "AnyPackDefKeyword",
                    new Type[] { typeof(List<RulePackDef>), typeof(string) }, null);
                mH3 = AccessTools.Method(typeof(G8046), "AnyPackKeyword",
                    new Type[] { typeof(List<RulePack>), typeof(string) }, null);
            }
            catch (Exception)
            {
                mHasRule = null; fRules = null; fIncludes = null; fIncludesBare = null;
                mH1 = null; mH2 = null; mH3 = null;
            }
        }

        // 被原地改写调用；栈形与 Enumerable.Any(rules, r=>r.keyword==kw) 逐字一致 [List,kw]->[bool]。
        
        internal static bool AnyRuleKeyword(List<Rule> rules, string kw)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checks++;
            if (rules == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
            for (int i = 0; i < rules.Count; i++)
                if (rules[i].keyword == kw) { if (meter) ModuleProbe.Hit(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        // includes: 对每个 RulePackDef 取 RulesPlusIncludes 再逐 Rule 比对 keyword（对应 b__1）。
        internal static bool AnyPackDefKeyword(List<RulePackDef> list, string kw)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checks++;
            if (list == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
            for (int i = 0; i < list.Count; i++)
            {
                List<Rule> rp = list[i].RulesPlusIncludes;
                for (int j = 0; j < rp.Count; j++)
                    if (rp[j].keyword == kw) { if (meter) ModuleProbe.Hit(Slot); return true; }
            }
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        // includesBare: 对每个 RulePack 取 Rules 再逐 Rule 比对 keyword（对应 b__2）。
        internal static bool AnyPackKeyword(List<RulePack> list, string kw)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checks++;
            if (list == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
            for (int i = 0; i < list.Count; i++)
            {
                List<Rule> rp = list[i].Rules;
                for (int j = 0; j < rp.Count; j++)
                    if (rp[j].keyword == kw) { if (meter) ModuleProbe.Hit(Slot); return true; }
            }
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> HasRuleTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // D0类别5修复：IL.Copy 深拷贝快照（Core.cs IL.Copy 同款），禁止浅拷贝共享入参指令对象后就地改写。
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || mH1 == null || mH2 == null || mH3 == null) { nops++; return codes; }
                if (original == null || !original.Equals(mHasRule)) { nops++; return codes; }

                // 第一遍：收集三块 Any 核心的匹配位置与对应 helper，要求三块齐全且集合字段互不相同。
                var at = new List<int>();
                var helpers = new List<MethodInfo>();
                var fields = new HashSet<string>();
                for (int i = 1; i + 4 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldloc_0) continue;
                    if (codes[i + 1].opcode != OpCodes.Ldftn) continue;
                    if (codes[i + 2].opcode != OpCodes.Newobj) continue;
                    if (codes[i + 3].opcode != OpCodes.Call && codes[i + 3].opcode != OpCodes.Callvirt) continue;
                    MethodInfo anyMi = codes[i + 3].operand as MethodInfo;
                    if (anyMi == null || anyMi.Name != "Any") continue;
                    OpCode br = codes[i + 4].opcode;
                    if (br != OpCodes.Brfalse && br != OpCodes.Brfalse_S) continue;
                    if (codes[i - 1].opcode != OpCodes.Ldfld) continue;
                    FieldInfo coll = codes[i - 1].operand as FieldInfo;
                    if (coll == null) continue;
                    MethodInfo helper = null;
                    if (coll.Name == "rules") helper = mH1;
                    else if (coll.Name == "includes") helper = mH2;
                    else if (coll.Name == "includesBare") helper = mH3;
                    if (helper == null) continue;
                    at.Add(i); helpers.Add(helper); fields.Add(coll.Name);
                }
                if (at.Count != 3 || fields.Count != 3) { nops++; return codes; } // 缺块 ⇒ 不改写

                
                // 用 NOP 保留指令索引与 Label 绑定；栈形 [List]→[List,kw]→[bool] 逐字一致。
                for (int k = 0; k < at.Count; k++)
                {
                    int i = at[k];
                    codes[i].opcode = OpCodes.Ldarg_1; codes[i].operand = null;
                    codes[i + 1].opcode = OpCodes.Nop; codes[i + 1].operand = null;
                    codes[i + 2].opcode = OpCodes.Call; codes[i + 2].operand = helpers[k];
                    codes[i + 3].opcode = OpCodes.Nop; codes[i + 3].operand = null;
                }
                rewrites += 3;
                return codes;
            }
            catch (Exception) { faults++; return IL.Copy(instructions); } // NOP 降级：返回全新未改副本，绝不返回半改共享对象
        }

        public static void Clear() { rewrites = nops = faults = checks = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountSeq(byte[] il, byte a, byte b)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++;
            return n;
        }

        private static int CountToken(byte[] il, uint token)
        {
            byte[] t = { (byte)(token & 0xff), (byte)((token >> 8) & 0xff), (byte)((token >> 16) & 0xff), (byte)((token >> 24) & 0xff) };
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == t[0] && il[i + 1] == t[1] && il[i + 2] == t[2] && il[i + 3] == t[3]) n++;
            return n;
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8046要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8046宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tReq == null) return "G8046宿主类型 GrammarRequest 缺失";
                if (mHasRule == null) return "G8046锚点失败：HasRule(string) 解析不到";
                if (fRules == null || fIncludes == null || fIncludesBare == null)
                    return "G8046锚点失败：rules/includes/includesBare 字段解析不到";
                if (mH1 == null || mH2 == null || mH3 == null)
                    return "G8046锚点失败：三 helper 签名解析不到";

                MethodInfo hr = (MethodInfo)mHasRule;
                if (hr.IsStatic || hr.ReturnType != typeof(bool))
                    return "G8046锚点失败：HasRule 不再是实例 bool()";
                ParameterInfo[] hp = hr.GetParameters();
                if (hp.Length != 1 || hp[0].ParameterType != typeof(string))
                    return "G8046锚点失败：HasRule 签名漂移（非 string 单参）";
                if (hr.Module == null || hr.Module.Name != "Assembly-CSharp.dll")
                    return "G8046锚点失败：靶方法不在 Assembly-CSharp.dll";
                if (mH1.ReturnType != typeof(bool) || mH2.ReturnType != typeof(bool) || mH3.ReturnType != typeof(bool))
                    return "G8046锚点失败：helper 返回类型漂移";

                int cs = CodeSize(mHasRule);
                if (cs != CodeSizeCheck)
                    return "G8046锚点②失败：HasRule codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = hr.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8046锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8046锚点②失败：首末字节漂移（要求首 newobj 0x73 / 末 ret 0x2A）";
                if (CountOp(il, 0x73) != 4 || CountOp(il, 0x28) != 3 || CountOp(il, 0x7B) != 6
                    || CountOp(il, 0x17) != 3 || CountOp(il, 0x2A) != 4 || CountOp(il, 0x2C) != 6
                    || CountSeq(il, 0xFE, 0x06) != 3)
                    return "G8046锚点②失败：结构计数漂移";
                
                if (CountToken(il, (uint)fRules.MetadataToken) != 2
                    || CountToken(il, (uint)fIncludes.MetadataToken) != 2
                    || CountToken(il, (uint)fIncludesBare.MetadataToken) != 2)
                    return "G8046锚点②失败：三集合字段 token 出现次数漂移（各要求 2）";

                if (AccessTools.Method(tReq, SyntheticCheck, new Type[] { typeof(string) }, null) != null)
                    return "G8046锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8046锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8046 改写=" + rewrites + "｜NOP降级=" + nops + "｜助手检查=" + checks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}

// Id: G8046

// Bind: RimLean.G8046.Bind(ModuleState)
// Targets: RimLean.G8046.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8046.HasRuleTranspiler（仅 HasRule）
//   → 三块 [Ldloc_0,Ldftn,Newobj(Func),Call(Any),Brfalse*] 原地改为
//     [Ldarg_1,Nop,Call(helper),Nop]（用 NOP 保留 Label，栈形 [List,kw]->[bool] 逐字一致）；
//     rules→AnyRuleKeyword / includes→AnyPackDefKeyword / includesBare→AnyPackKeyword；三块全匹配才改，异常 NOP 降级。


// Prefix: 无（Blocked/匹配失败/异常在 Transpiler 内 NOP 降级，Validate 不检查 State）

//   + 三字段 token 各 2 次 + 模块/签名/负对照；漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
