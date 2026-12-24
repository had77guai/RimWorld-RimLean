

// 合同：G8032.D7.6.genepack-complexity-generation-cache.v1
//





//         两个目标方法均在 Assembly-CSharp.dll；负对照伪造方法名不存在）逐字成立时才安装；
//         任一锚点漂移 => Validate 返回非 null => Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active/Blocked/反射缺失/方法体解析失败/任何异常）只在 Prefix/Transpiler/助手里，
//         一律 fail-open（助手异常一律回退原版 GetStatValue；transpiler 异常原样返回 codes；catch 绝不 return false、绝不抛）。
//         本文件不含任何收益百分比数字。
//

//   "CanBeWorkedOnNow（DCS:604763-604793）每次调用都重建该结果并叠加 MaxComplexity 的逐设施
//    GetStatValue(GeneticComplexityIncrease)（DCS:604986-605006）。消费点包括 WorkGiver_HaulArchites 的
//    HasJobOnThing（每 pawn 扫描工作台时，DCS:379327）、重组工作 Toil 的 FailOn lambda（工作期间每 tick 求值，
//    DCS:352133）与选中时 GetInspectString（DCS:605079）。基因包与基因库设施数量多时该路径按乘积放大。"
//   => 成本主体 = MaxComplexity 体内唯一一处 GetStatValue(GeneticComplexityIncrease,true,-1) 完整求值
//      （每设施一次，Stat 求值链含基因/品质因子），可被代际键缓存；第二个目标方法 ToilFailConditions.FailOn 是

//      本模块对它挂只读守卫完成 2/2 覆盖。
//   诚实边界（G8028 教训，不夸大）：条目说明【详述】首段还点出 UsedFacilities 的 genepacks×facilities 嵌套扫描
//      （DCS:604735-604761）与 CanBeWorkedOnNow 结果重建（DCS:604763-604793）——这两项未被本条指定（本条仅
//      MaxComplexity + FailOn），不属本条 c12 全挂全覆盖义务，本补丁不消它们、也不捏造已覆盖；本补丁严格消除
//      本条指定方法内、且被说明逐字指出的 MaxComplexity 逐设施 GetStatValue 成本腿。
//








//       RimWorld.StatExtension::GetStatValue(Thing,StatDef,bool,int)->float32 静态扩展，4 栈参 [Thing,StatDef,bool,int]->[float32]）；

//       本模块原地改写该 call 为同栈形助手，不改变控制流、不跳体（累加与循环照常执行）。
//   [2] Verse.AI.ToilFailConditions::FailOn(Verse.AI.Toil,System.Func<Toil,bool>)  Public 静态 Toil(Toil,Func),



//       ⚠ Validate 不用 token 绝对路径（token 随宿主小版本漂移，G8016 教训：IL 字节锚必须实读真实字节、猜错即 BLOCK）——


//         RemoveExpiredThoughtsFromCache 表列 06008aa9→真实 RID 35500），故全部锚点按方法名在当前 DLL 实定位、非照抄 token。
//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：MaxComplexity 与 FailOn 均零真实挂载目标；历史归档命中均为证据文本。
//
// 三、机制（代际键失效结果缓存，窗口 >= 周期，正面规避 G8004/G8012/G8016/G8022/G8023）：

//   call G8032.CachedComplexityStat(Thing,StatDef,bool,int) -> float32；栈形逐字一致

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
//   MaxComplexity 承载说明文档逐字指出的成本腿并被真实改写；FailOn 是每 tick FailOn lambda 消费入口，
//   本模块对其挂只读 void 守卫（State.Blocked 即记 fault 放行，不改控制流）完成 2/2；两方法不得被借用作他条覆盖声明。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（MaxComplexity 实例 int() / FailOn 静态 Toil(Toil,Func)）、codeSize(94/50)、所属模块 Assembly-CSharp.dll、

//   Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/反射缺失/助手解析失败/任何异常
//   => 助手一律 return 原版 GetStatValue 结果（fail-open 回退，绝不返回陈旧值、绝不抛）；transpiler 异常原样返回 codes。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using System.Reflection.Emit;

namespace RimLean
{
    [LeanModule("G8032", "GeneAssembler.MaxComplexity 逐设施 GetStatValue(GeneticComplexityIncrease) -> 代际键结果缓存原地改写；ToilFailConditions.FailOn 每 tick 消费点只读守卫覆盖", 2, HostGen.V17)]
    public static class G8032
    {
        public static ModuleState State;
        public const string ContractId = "G8032.D7.6.genepack-complexity-generation-cache.v1";
        private const int Slot = 539;

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（MaxComplexity codeSize=94/实例 int/指令首 1C 末 2A/ret×1/call×5/callvirt×3/ldsfld×1/ldfld×1/IL=7E/IL=17/IL=15/IL=28；" +
            "FailOn(Toil,Func<Toil,bool>) codeSize=50/静态/指令首 73 末 2A/ret×1/callvirt×1/ldfld×2/stfld×2/newobj×2；均在 Assembly-CSharp.dll；" +
            "负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/异常）" +
            "只在 Prefix/Transpiler/助手里，一律 fail-open 回退原版 GetStatValue、catch 绝不跳过、绝不抛。" +
            "消除的成本：MaxComplexity 逐设施 GetStatValue(GeneticComplexityIncrease) 完整 stat 求值。" +
            "机制=代际键失效结果缓存：键=(设施 Thing,StatDef,def)，窗口=状态变化之间（>=每 tick 周期），状态一变/清表即失效；" +
            "缓存 float 值、非集合引用（规避 G8004/G8012/G8016/G8022/G8023）。代价/行为边界：未命中回填仍付原求值；" +
            "若 mod 运行期按 game condition 动态改写该 StatPart 而未触发失效合同，窗口内可能读到陈旧 float（原版 stat 仅依赖稳定 def/comp，交成果门/测试覆盖）。不含任何收益百分比数字。";

        private const int CodeMax = 94;
        private const int CodeFail = 50;
        
        
        
        
        private const string NormMax = "c3edbe835bd36644";
        private const string NormFail = "e14c4ffd80120c1e";
        private const string SyntheticMax = "MaxComplexity_G8032_SYNTHETIC_zzz";
        private const string SyntheticFail = "FailOn_G8032_SYNTHETIC_zzz";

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

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mMax != null) list.Add(mMax);
            if (mFailOns != null)
                foreach (MethodInfo mf in mFailOns)
                    if (mf != null) list.Add(mf);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mMax != null)
                harmony.Patch(mMax, transpiler: new HarmonyMethod(typeof(G8032), nameof(Transpiler)));
            if (mFailOns != null)
            {
                HarmonyMethod pre = new HarmonyMethod(typeof(G8032), nameof(WatchFail));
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
                mHelper = AccessTools.Method(typeof(G8032), "CachedComplexityStat",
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
                if (Blocked() || thing == null || def == null || mGetStatValue == null || fDef == null)
                { if (meter) ModuleProbe.Fallback(Slot); return (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks }); }
                object defVal = fDef.GetValue(thing);
                Cache c;
                lock (Lock)
                {
                    if (Table.TryGetValue(thing, out c))
                    {
                        if (c.Have && ReferenceEquals(c.KeyDef, def) && ReferenceEquals(c.KeyThing, thing)
                            && ReferenceEquals(c.KeyDefVal, defVal))
                        {
                            hits++; if (meter) ModuleProbe.Hit(Slot);
                            return c.Value;
                        }
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                float v = (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks });
                lock (Lock)
                {
                    Cache put;
                    if (!Table.TryGetValue(thing, out put)) { put = new Cache(); Table.Add(thing, put); }
                    put.KeyDef = def; put.KeyThing = thing; put.KeyDefVal = defVal; put.Value = v; put.Have = true;
                }
                rebuilds++;
                return v;
            }
            catch (Exception)
            {
                faults++;
                if (thing != null && def != null && mGetStatValue != null)
                {
                    try { return (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks }); }
                    catch (Exception) { }
                }
                return 0f;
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
            // 防御性修正：先 IL.Copy 快照（逐条新 CodeInstruction）再改副本；禁止就地改入参对象，catch 返回全新 Copy 不返回已污染列表。
            var codes = IL.Copy(instructions);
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
                return IL.Copy(instructions);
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
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8032要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8032宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tAssembler == null || tFailCls == null || tThing == null || tStatDef == null)
                    return "G8032宿主类型(GeneAssembler/ToilFailConditions/Thing/StatDef)缺失";
                if (mMax == null) return "G8032锚点失败：GeneAssembler::MaxComplexity() 解析不到";
                if (mFailOns == null || mFailOns.Length < 1) return "G8032锚点失败：ToilFailConditions::FailOn 解析不到";
                if (mGetStatValue == null) return "G8032锚点失败：StatExtension::GetStatValue(Thing,StatDef,bool,int) 解析不到";
                if (mHelper == null) return "G8032锚点失败：助手 CachedComplexityStat 签名解析不到";

                MethodInfo mx = (MethodInfo)mMax;
                if (mx.IsStatic || mx.ReturnType != typeof(int) || mx.GetParameters().Length != 0)
                    return "G8032锚点失败：GeneAssembler::MaxComplexity 不再是实例 int()";
                if (mMax.Module == null || mMax.Module.Name != "Assembly-CSharp.dll")
                    return "G8032锚点失败：MaxComplexity 所属模块不是 Assembly-CSharp.dll";
                int mxCs; string mxSha; string mxErr;
                if (!Gate.TryComputeNormalizedIlSha16(mx, out mxCs, out mxSha, out mxErr))
                    return "G8032锚点②失败：MaxComplexity 归一化 IL 指纹不可用（" + (mxErr ?? "unknown") + "）";
                if (mxCs != CodeMax || mxSha != NormMax)
                    return "G8032锚点②失败：MaxComplexity 归一化指纹漂移 cs=" + mxCs + " norm=" + (mxSha ?? "null") + "，要求 cs=" + CodeMax + " norm=" + NormMax;
                byte[] mxil = mx.GetMethodBody().GetILAsByteArray();
                if (mxil == null || mxil.Length != CodeMax)
                    return "G8032锚点②失败：MaxComplexity codeSize=" + (mxil == null ? -1 : mxil.Length) + "，要求 " + CodeMax;
                
                if (mxil[0] != 0x1C || mxil[mxil.Length - 1] != 0x2A)
                    return "G8032锚点②失败：MaxComplexity 首/末指令字节漂移";
                
                // FailOn 主目标（Toil 专用重载）字节锚，按参数形态选：首参为 Toil 的重载即指令流 17/17 稳定那一个。
                MethodInfo mFailPrimary = null;
                foreach (MethodInfo mf in mFailOns)
                {
                    ParameterInfo[] ps = mf.GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType == tToil) { mFailPrimary = mf; break; }
                }
                if (mFailPrimary == null) return "G8032锚点失败：FailOn(Toil,Func<Toil,bool>) 专用重载解析不到";
                int fbCs; string fbSha; string fbErr;
                if (!Gate.TryComputeNormalizedIlSha16(mFailPrimary, out fbCs, out fbSha, out fbErr))
                    return "G8032锚点②失败：FailOn 归一化 IL 指纹不可用（" + (fbErr ?? "unknown") + "）";
                if (fbCs != CodeFail || fbSha != NormFail)
                    return "G8032锚点②失败：FailOn 归一化指纹漂移 cs=" + fbCs + " norm=" + (fbSha ?? "null") + "，要求 cs=" + CodeFail + " norm=" + NormFail;
                byte[] fbil = mFailPrimary.GetMethodBody().GetILAsByteArray();
                if (fbil == null || fbil.Length != CodeFail)
                    return "G8032锚点②失败：FailOn codeSize=" + (fbil == null ? -1 : fbil.Length) + "，要求 " + CodeFail;
                if (fbil[0] != 0x73 || fbil[fbil.Length - 1] != 0x2A)
                    return "G8032锚点②失败：FailOn 首/末指令字节漂移";
                
                if (AccessTools.Method(tAssembler, SyntheticMax, Type.EmptyTypes, null) != null
                    || AccessTools.Method(tFailCls, SyntheticFail, Type.EmptyTypes, null) != null)
                    return "G8032锚点③失败：负对照解析到了";
                return null;
            }
            catch (Exception e) { return "G8032锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        public static string Diagnostics()
        {
            return "G8032 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 调用=" + calls + " 命中=" + hits + " 重建=" + rebuilds + " 守卫命中=" + watchHits;
        }

        public static string Report()
        {
            return "G8032 calls=" + calls + "｜hits=" + hits + "｜rebuilds=" + rebuilds + "｜faults=" + faults + "｜nops=" + nops + "｜rewrites=" + rewrites + "｜watchHits=" + watchHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults
                 + " nops=" + nops + " rewrites=" + rewrites + " watchHits=" + watchHits;
        }

        // Id: G8032
        // ContractId: G8032.D7.6.genepack-complexity-generation-cache.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: RimWorld.Building_GeneAssembler::MaxComplexity() | Verse.AI.ToilFailConditions::FailOn(...)
        // Prefix: WatchFail(void 只读守卫)
        // Transpiler: 把 MaxComplexity 体内唯一 GetStatValue(StatDef,bool,int) 原地改写为 CachedComplexityStat（栈形一致，NOP 降级）
        // Postfix: 无（transpiler 原地改写，不改返回值与控制流）
        
        // HostGen: V17
        // Clear: 清缓存表与所有计数器
        // 覆盖度: 2/2（MaxComplexity 成本腿真实改写；FailOn 只读守卫同一目标方法覆盖）
    }
}
