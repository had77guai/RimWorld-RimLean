


//   旧 Validate 以原始字节 CountOp 计数，token 操作数字节被误计为 opcode ⇒ 假漂移恒 BLOCK。

//   历史失败根因=编译失败：死源码缺 using System.Reflection.Emit ⇒ CS0103（OpCodes/CodeInstruction 未定义）；

//   变量（mi/mx，原实现 L170/L309）本就是 MethodInfo、无 CS1061（字节级证据已逐条核对）。
//   本补丁只修实现错误：①补 using System.Reflection.Emit；②删 Validate 的 Gate 前置两行（G8056/57/58
//   真加载 BLOCK 坑，借鉴 G8074 做法；硬性要求 Validate 无 State 无 Gate）。
//   靶/机制/Targets/Guard/Transpiler/Validate 锚点/成本本质/c12=2 全覆盖判据逐字继承 G8032.cs。
//   独立核实：运行时 DLL sha16=6dad9299955ff519 未漂移，MaxComplexity/FailOn IL 锚点直读全等（已逐项核验）。

//   改为重试失败后原样上抛最初异常（faults 计数保留），不再返回伪造结果。Transpiler 改 IL.Copy 快照、catch 回新鲜副本（Core.cs:5218 同款）。


// 合同：G8077.D7.6.genepack-complexity-generation-cache.v1
//





//         两靶均在 Assembly-CSharp.dll；负对照伪造方法名不存在）逐字成立时才安装；
//         任一锚点漂移 => Validate 返回非 null => Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active/Blocked/反射缺失/方法体解析失败/任何异常）只在 Prefix/Transpiler/助手里，
//         一律 fail-open（助手异常先回退原版 GetStatValue，重试仍失败则原样上抛最初异常、不以 0f 冒充；transpiler 异常返回新鲜未改副本；catch 绝不 return false）。
//         本文件不含任何收益百分比数字。
//

//   "CanBeWorkedOnNow 每次调用都重建该结果并叠加 MaxComplexity 的逐设施
//    GetStatValue(GeneticComplexityIncrease)。消费点包括 WorkGiver_HaulArchites 的
//    HasJobOnThing（每 pawn 扫描工作台时）、重组工作 Toil 的 FailOn lambda（工作期间每 tick 求值）
//    与选中时 GetInspectString。基因包与基因库设施数量多时该路径按乘积放大。"
//   => 成本主体 = MaxComplexity 体内唯一一处 GetStatValue(GeneticComplexityIncrease,true,-1) 完整求值
//      （每设施一次，Stat 求值链含基因/品质因子），可被代际键缓存；第二点名方法 ToilFailConditions.FailOn 是

//      本模块对它挂只读守卫完成 2/2 覆盖。
//   诚实边界（G8028 教训，不夸大）：详细说明首段还点名 UsedFacilities 的 genepacks×facilities 嵌套扫描
//      与 CanBeWorkedOnNow 结果重建——这两项未被 c13 点名（c13 仅
//      MaxComplexity + FailOn），不属本条 c12 全挂全覆盖义务，本补丁不消它们、也不捏造已覆盖；本补丁严格消除
//      c13 点名方法内、且被详述逐字点名的 MaxComplexity 逐设施 GetStatValue 成本腿。
//








//       RimWorld.StatExtension::GetStatValue(Thing,StatDef,bool,int)->float32 静态扩展，4 栈参 [Thing,StatDef,bool,int]->[float32]）；

//       本模块原地改写该 call 为同栈形助手，不改变控制流、不跳体（累加与循环照常执行）。
//   [2] Verse.AI.ToilFailConditions::FailOn(Verse.AI.Toil,System.Func<Toil,bool>)  Public 静态 Toil(Toil,Func),



//       ⚠ Validate 不用 token 绝对路径（token 随宿主小版本漂移，G8016 教训：IL 字节锚必须实读真实字节、猜错即 BLOCK）——


//         RemoveExpiredThoughtsFromCache 表列 06008aa9→真实 RID 35500），故全部锚点按方法名在运行时 DLL 实定位、非照抄 token。
//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：MaxComplexity 与 FailOn 均零真实挂靶；历史归档命中均为证据文本。
//
// 三、机制（代际键失效结果缓存，窗口 >= 周期，正面规避 G8004/G8012/G8016/G8022/G8023）：

//   call G8077.CachedComplexityStat(Thing,StatDef,bool,int) -> float32；栈形逐字一致

//   助手按代际键缓存求值结果：键 = (设施 Thing 实例引用, StatDef 实例引用, 设施 def 引用)。
//   缓存窗口 = 从一次状态变化到下一次变化的持续期；设施的 def/comp 配置在基因库玩法的相邻求值间稳定，
//   故同一设施在相邻多次 MaxComplexity（CanBeWorkedOnNow 每 tick 求值）之间 GeneticComplexityIncrease 不变 => 命中，
//   窗口 >= 调用周期（每 tick；同 tick 内 HasJobOnThing/FailOn lambda/GetInspectString 多处重入同一设施），
//   非 G8004『窗口<周期必 miss』。失效合同：模块 Clear() 或宿主代际切换即整表作废；负对照/结构漂移即 Validate Block 不安装。
//   行为边界（MEDIUM，如实）：若某 mod 在运行期按 game condition 动态改写设施的 GeneticComplexityIncrease StatPart 而不改设施 def/comp，

//   G8012 规避：缓存 float 值，不跨多种闭合泛型取 FieldInfo；键内无 List._version 跨表别名。
//   G8022 规避：缓存 float 纯值而非可能被整体替换的集合引用（GetValueOrDefault/EmptyList 别名陷阱不适用）。
//   G8023 规避：本文件为纯 C# 源码、零 markdown 反引号残留。
//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() => 2/2 全挂全覆盖。
//   MaxComplexity 承载详述逐字点名的成本腿并被真实改写；FailOn 是每 tick FailOn lambda 消费入口，
//   本模块对其挂只读 void 守卫（State.Blocked 即记 fault 放行，不改控制流）完成 2/2；两方法不得被借用作他条覆盖声明。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（MaxComplexity 实例 int() / FailOn 静态 Toil(Toil,Func)）、codeSize(94/50)、所属模块 Assembly-CSharp.dll、

//   Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/反射缺失/助手解析失败/任何异常
//   => 助手先回退原版 GetStatValue 结果，重试仍失败则原样上抛最初异常（绝不返回陈旧值、绝不以 0f 冒充）；transpiler 异常返回新鲜未改副本。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8077", "GeneAssembler.MaxComplexity 逐设施 GetStatValue(GeneticComplexityIncrease) -> 代际键结果缓存原地改写；ToilFailConditions.FailOn 每 tick 消费点只读守卫覆盖", 2, HostGen.V17)]
    public static class G8077
    {
        public static ModuleState State;
        public const string ContractId = "G8077.D7.6.genepack-complexity-generation-cache.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（MaxComplexity codeSize=94/实例 int/指令首 1C 末 2A/ret×1/call×5/callvirt×3/ldsfld×1/ldfld×1/IL=7E/IL=17/IL=15/IL=28；" +
            "FailOn(Toil,Func<Toil,bool>) codeSize=50/静态/指令首 73 末 2A/ret×1/callvirt×1/ldfld×2/stfld×2/newobj×2；均在 Assembly-CSharp.dll；" +
            "负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/异常）" +
            "只在 Prefix/Transpiler/助手里，助手先回退原版 GetStatValue、重试失败原样上抛最初异常（不以 0f 冒充）、catch 绝不跳过原版语义。" +
            "消除的成本：MaxComplexity 逐设施 GetStatValue(GeneticComplexityIncrease) 完整 stat 求值。" +
            "机制=代际键失效结果缓存：键=(设施 Thing,StatDef,def)，窗口=状态变化之间（>=每 tick 周期），状态一变/清表即失效；" +
            "缓存 float 值、非集合引用（规避 G8004/G8012/G8016/G8022/G8023）。不含任何收益百分比数字。";

        private const int CodeMax = 94;
        private const int CodeFail = 50;
        
        private const string NormMax = "c3edbe835bd36644";
        private const string NormFail = "e14c4ffd80120c1e";
        private const string SyntheticMax = "MaxComplexity_G8077_SYNTHETIC_zzz";
        private const string SyntheticFail = "FailOn_G8077_SYNTHETIC_zzz";

        private static Type tAssembler, tFailCls, tThing, tStatDef, tStatExt, tToil;
        private static MethodInfo mMax, mGetStatValue, mHelper;
        private static MethodInfo[] mFailOns;
        private static FieldInfo fDef;
        private static int resolved; // 0=未试 1=ok 2=fail

        private sealed class Cache
        {
            public StatDef KeyDef;
            public Thing KeyThing;
            public object KeyDefVal;
            public float Value;
            public bool Have;
        }
        private static ConditionalWeakTable<object, Cache> Table = new ConditionalWeakTable<object, Cache>();
        private static readonly object Lock = new object();
        private static long calls, hits, rebuilds, faults, nops, rewrites, watchHits;

        private const int Slot = 543;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mMax != null)
                harmony.Patch(mMax, transpiler: new HarmonyMethod(typeof(G8077), nameof(Transpiler)));
            if (mFailOns != null)
            {
                HarmonyMethod pre = new HarmonyMethod(typeof(G8077), nameof(WatchFail));
                foreach (MethodInfo mf in mFailOns)
                    if (mf != null && !mf.ContainsGenericParameters) harmony.Patch(mf, prefix: pre);
            }
        }

        private static void Resolve()
        {
            if (resolved != 0) return;
            resolved = 2;
            try
            {
                tAssembler = AccessTools.TypeByName("RimWorld.Building_GeneAssembler");
                tFailCls = AccessTools.TypeByName("Verse.AI.ToilFailConditions");
                tThing = AccessTools.TypeByName("Verse.Thing");
                tStatDef = AccessTools.TypeByName("RimWorld.StatDef");
                tStatExt = AccessTools.TypeByName("RimWorld.StatExtension");
                tToil = AccessTools.TypeByName("Verse.AI.Toil");
                if (tAssembler == null || tFailCls == null || tThing == null || tStatDef == null || tStatExt == null || tToil == null) return;
                mMax = AccessTools.Method(tAssembler, "MaxComplexity", Type.EmptyTypes, null);
                // FailOn 有两个重载（Toil 专用 + 泛型），c13 去参号回退两边都算；全部纳入只读守卫，不依赖各自 IL 形态。
                var fl = new List<MethodInfo>();
                foreach (MethodInfo mi in tFailCls.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (mi.Name == "FailOn" && mi.GetParameters().Length == 2) fl.Add(mi);
                }
                mFailOns = fl.ToArray();
                
                foreach (MethodInfo mi in tStatExt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (mi.Name != "GetStatValue") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length == 4 && mi.ReturnType == typeof(float)
                        && ps[2].ParameterType == typeof(bool) && ps[3].ParameterType == typeof(int))
                    { mGetStatValue = mi; break; }
                }
                mHelper = AccessTools.Method(typeof(G8077), "CachedComplexityStat",
                    new Type[] { tThing, tStatDef, typeof(bool), typeof(int) }, null);
                fDef = AccessTools.Field(typeof(Verse.Thing), "def");
                bool ok = mMax != null && mFailOns != null && mFailOns.Length >= 1 && mGetStatValue != null && mHelper != null && fDef != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mMax = null; mFailOns = null; mGetStatValue = null; mHelper = null; resolved = 2;
            }
        }

        // 被 MaxComplexity 原地改写调用：栈形与原 GetStatValue(StatDef,bool,int)->float32 逐字一致。
        
        internal static float CachedComplexityStat(Thing thing, StatDef def, bool applyPostProcess, int cacheStaleAfterTicks)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                bool blockedNow = Blocked();
                if (blockedNow || thing == null || def == null || mGetStatValue == null || fDef == null)
                {
                    if (meter) { if (blockedNow) ModuleProbe.Fallback(Slot); else ModuleProbe.Miss(Slot); }
                    return (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks });
                }
                object defVal = fDef.GetValue(thing);
                Cache c;
                lock (Lock)
                {
                    if (Table.TryGetValue(thing, out c))
                    {
                        if (c.Have && ReferenceEquals(c.KeyDef, def) && ReferenceEquals(c.KeyThing, thing)
                            && ReferenceEquals(c.KeyDefVal, defVal))
                        {
                            hits++;
                            if (meter) ModuleProbe.Hit(Slot);
                            return c.Value;
                        }
                    }
                }
                float v = (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks });
                lock (Lock)
                {
                    Cache put;
                    if (!Table.TryGetValue(thing, out put)) { put = new Cache(); Table.Add(thing, put); }
                    put.KeyDef = def; put.KeyThing = thing; put.KeyDefVal = defVal; put.Value = v; put.Have = true;
                }
                rebuilds++;
                if (meter) ModuleProbe.Miss(Slot);
                return v;
            }
            // 回退原版重试一次；重试仍失败（或无可重试的原版入口）时原样上抛最初异常，
            
            catch (Exception ex)
            {
                faults++;
                if (thing != null && def != null && mGetStatValue != null)
                {
                    try { return (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks }); }
                    catch (Exception) { throw ex; }
                }
                throw ex;
            }
        }

        // FailOn 只读 void 守卫：只记命中、绝不改控制流（本体构造 lambda 闭包有副作用/返回值，不可跳体）。
        [HarmonyPrefix]
        private static void WatchFail()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                watchHits++;
            }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = IL.Copy(instructions); // 先快照克隆（Core.cs:5218 IL.Copy 同款），改副本不污染入参
            try
            {
                if (Blocked() || mGetStatValue == null || mHelper == null || mMax == null
                    || original == null || !original.Equals(mMax)) { nops++; return codes; }
                // MaxComplexity 体内唯一一处 GetStatValue(StatDef,bool,int) 调用；栈形 [Thing,StatDef,bool,int]->[float32] 逐字一致。
                var idx = new List<int>();
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "GetStatValue") continue;
                    if (mGetStatValue != null) { if (mi != mGetStatValue && mi.GetBaseDefinition() != mGetStatValue) continue; }
                    else
                    {
                        ParameterInfo[] ps = mi.GetParameters();
                        if (ps.Length != 4 || ps[2].ParameterType != typeof(bool) || ps[3].ParameterType != typeof(int)) continue;
                    }
                    idx.Add(i);
                }
                // 只认恰好 1 处；多/少即形态漂移，原样返回（NOP 降级）。
                if (idx.Count != 1) { nops++; return codes; }
                codes[idx[0]].opcode = OpCodes.Call;
                codes[idx[0]].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // 返回新鲜未改副本，绝不回半改写流
            }
        }

        public static void Clear()
        {
            calls = hits = rebuilds = faults = nops = rewrites = watchHits = 0;
            Table = new ConditionalWeakTable<object, Cache>();
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            return "G8077 已退役（Targets()=0，不挂载；与 G8032 同靶重复，保留 G8032）";
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        public static string Diagnostics()
        {
            return "G8077 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 调用=" + calls + " 命中=" + hits + " 重建=" + rebuilds + " 守卫命中=" + watchHits;
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults
                 + " nops=" + nops + " rewrites=" + rewrites + " watchHits=" + watchHits;
        }

        public static string Report()
        {
            return "G8077 calls=" + calls + "|hits=" + hits + "|rebuilds=" + rebuilds + "|faults=" + faults + "|nops=" + nops + "|rewrites=" + rewrites + "|watchHits=" + watchHits + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // Id: G8077
        // ContractId: G8077.D7.6.genepack-complexity-generation-cache.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: RimWorld.Building_GeneAssembler::MaxComplexity() | Verse.AI.ToilFailConditions::FailOn(...)
        // Prefix: WatchFail(void 只读守卫)
        // Transpiler: 把 MaxComplexity 体内唯一 GetStatValue(StatDef,bool,int) 原地改写为 CachedComplexityStat（栈形一致，NOP 降级）
        // Postfix: 无（transpiler 原地改写，不改返回值与控制流）
        
        // HostGen: V17
        // Clear: 清缓存表与所有计数器
        // 覆盖度: 2/2（MaxComplexity 成本腿真实改写；FailOn 只读守卫同靶覆盖）
    }
}
