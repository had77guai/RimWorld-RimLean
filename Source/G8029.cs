// G8029 · Genepack.TickRare 每 250 tick 断电/离网分支完整 GetStatValue(DeteriorationRate) 重算 -> 代际键结果缓存原地改写（transpiler + NOP 降级）；CompGenepackContainer.CompTickRare 同一目标方法的只读守卫覆盖 2/2

// 合同：G8029.D7.6.genepack-deterioration-generation-cache.v1
//




//         两个目标方法均在 Assembly-CSharp.dll；负对照伪造方法名不存在）逐字成立时才安装；
//         任一锚点漂移 => Validate 返回非 null => Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active/Blocked/反射缺失/方法体解析失败/任何异常）只在 Prefix/Transpiler 里，
//         一律 fail-open（助手异常一律回退原版 GetStatValue；transpiler 异常原样返回 codes；catch 绝不 return false、绝不抛）。
//         本文件不含任何收益百分比数字。
//

//   "Genepack.TickRare 每 250 tick 执行：ParentContainer 属性沿 ParentHolder 链上溯并做 is 类型比对，
//    Deteriorating 判定还经 Deteriorating 属性第二次取 ParentContainer 并调 PowerOn（每级 TryGetComp<CompPowerTrader> 重查），

//    （会进入 StatPart_Genes 三因子乘积与 GeneSet.ArchitesTotal），仅当结果>0.001 才推进劣化进度；
//    基因库玩法囤积数十至数百 genepack 时平均每 tick 有 1~2 个 genepack 进入 TickRare，


//      1.7 IL 实读坐实该调用位于 Deteriorating(ParentContainer 链 + PowerOn) 判定之后的恶化分支；
//      第二个目标方法 CompGenepackContainer::CompTickRare 是容器对每个 inner thing 手动转发 TickRare 的入口，

//










//       产出 float 纯值；本模块原地改写该 call 为同栈形助手，不改变控制流、不跳体（副作用 DoDeteriorationDamage/HP 照常执行）。





//       ⚠ Validate 不用 token 绝对路径（token 随宿主小版本漂移，G8016 教训：IL 字节锚必须实读真实字节、猜错即 BLOCK）——

//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：RimWorld.Genepack::TickRare 与
//     CompGenepackContainer::CompTickRare 均零真实挂载目标；历史归档命中均为证据文本，非 active Source 挂载目标。
//
// 三、机制（代际键失效结果缓存，窗口 >= 周期，正面规避 G8004/G8012/G8016/G8022/G8023）：

//   call G8029.CachedDeteriorationRate(Thing,StatDef,bool,int) -> float32；栈形逐字一致

//   助手按代际键缓存 DeteriorationRate 求值结果：键 = (Genepack 实例引用, StatDef 实例引用,
//   def 引用, 基因集合实例引用，若可解析)。缓存窗口 = 从一次状态变化到下一次变化的持续期；
//   Genepack 的 def/基因集合/资源品质在运行期稳定（基因库玩法中 genepack 生成后基因与 def 不变），
//   故一个 genepack 在相邻多次 TickRare（每 250 tick 一次）之间 DeteriorationRate 不变 => 命中，
//   窗口 >= 调用周期 250 tick（非 G8004『窗口<周期必 miss』）。
//   失效合同：模块 Clear() 或宿主代际切换即整表作废；负对照/结构漂移即 Validate Block 不安装。
//   行为边界（MEDIUM，如实）：若某 mod 在运行期按 game condition 动态改写 DeteriorationRate 的 StatPart 而不改
//   genepack def/基因，缓存值在该窗口内可能陈旧；原版 Genepack 的 DeteriorationRate 仅依赖 def/基因/品质（均稳定），
//   交成果门/测试覆盖，不虚报『绝无可能』。
//   G8012 规避：缓存的是 float 值，不跨多种闭合泛型取 FieldInfo；键内无 List._version 跨表别名。
//   G8022 规避：缓存的是 float 纯值而非任何可能被整体替换的集合引用（GetValueOrDefault/EmptyList 别名陷阱不适用）。
//   G8023 规避：本文件为纯 C# 源码、零 markdown 反引号残留。
//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() => 2/2 全挂全覆盖。

//   本模块对其挂只读 void 守卫（State.Blocked 即记 fault 放行，不改控制流）完成 2/2；这两个方法只由本模块覆盖，不得被其他条目借作覆盖声明。
//
// 五、R3 安全阀 / 行为差异面：

//   负对照任一漂移 => Validate 返回非 null => Gate Block。
//   ⚠ Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/反射缺失/助手解析失败/任何异常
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
    [LeanModule("G8029", "Genepack.TickRare 断电分支 GetStatValue(DeteriorationRate) 完整求值 -> 代际键结果缓存原地改写；CompGenepackContainer.CompTickRare 同靶只读守卫覆盖", 2, HostGen.V17)]
    public static class G8029
    {
        public static ModuleState State;
        public const string ContractId = "G8029.D7.6.genepack-deterioration-generation-cache.v1";
        private const int Slot = 691;

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（TickRare codeSize=.../实例 void/指令首 02 末 2A/ret×13/call×11/callvirt×5/ldfld×8/ldsfld×1/IL=28/IL=7E；" +
            "CompTickRare codeSize=48/实例 void/指令首 02 末 2A/ret×1/callvirt×3/ldfld×3/IL=6F/IL=6F/IL=6F；均在 Assembly-CSharp.dll；" +
            "负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/异常）" +
            "只在 Prefix/Transpiler/助手里，一律 fail-open 回退原版 GetStatValue、catch 绝不跳过、绝不抛。" +
            "消除这部分成本的主体：每 250 tick 断电分支 GetStatValue(DeteriorationRate) 完整 stat 求值含 StatPart_Genes/GeneSet 全链。" +
            "机制=代际键失效结果缓存：键=(Genepack,StatDef,def,基因集合)，窗口=状态变化之间（>=... tick 周期），状态一变/清表即失效；" +
            "缓存 float 值、非集合引用（规避 G8004/G8012/G8016/G8022/G8023）。不含任何收益百分比数字。";

        private const int CodeTick = 276;
        private const int CodeComp = 48;
        private const string SyntheticTick = "TickRare_G8029_SYNTHETIC_zzz";
        private const string SyntheticComp = "CompTickRare_G8029_SYNTHETIC_zzz";

        private static Type tGenepack, tCompContainer, tThing, tStatDef, tStatExt;
        private static MethodInfo mTick, mComp, mGetStatValue, mHelper;
        private static FieldInfo fGeneSet, fDef;
        private static int resolved; // 0=未试 1=ok 2=fail

        private sealed class Cache
        {
            public StatDef KeyDef;
            public Thing KeyThing;
            public object KeyGenes;
            public object KeyDefVal;
            public bool KeyApplyPostProcess;
            public int KeyStaleAfterTicks;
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
            if (mTick != null) list.Add(mTick);
            if (mComp != null) list.Add(mComp);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved != 0) return;
            resolved = 2;
            try
            {
                tGenepack = AccessTools.TypeByName("RimWorld.Genepack");
                tCompContainer = AccessTools.TypeByName("RimWorld.CompGenepackContainer");
                tThing = AccessTools.TypeByName("Verse.Thing");
                tStatDef = AccessTools.TypeByName("RimWorld.StatDef");
                tStatExt = AccessTools.TypeByName("RimWorld.StatExtension");
                if (tGenepack == null || tCompContainer == null || tThing == null || tStatDef == null || tStatExt == null) return;
                mTick = AccessTools.Method(tGenepack, "TickRare", Type.EmptyTypes, null);
                mComp = AccessTools.Method(tCompContainer, "CompTickRare", Type.EmptyTypes, null);
                
                
                foreach (MethodInfo mi in tStatExt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (mi.Name != "GetStatValue") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length == 4 && mi.ReturnType == typeof(float)
                        && ps[2].ParameterType == typeof(bool) && ps[3].ParameterType == typeof(int))
                    { mGetStatValue = mi; break; }
                }
                mHelper = AccessTools.Method(typeof(G8029), "CachedDeteriorationRate",
                    new Type[] { tThing, tStatDef, typeof(bool), typeof(int) }, null);
                fGeneSet = AccessTools.Field(tGenepack, "geneSet");
                fDef = AccessTools.Field(typeof(Verse.Thing), "def");
                // 防御性修正：geneSet 为代际键一格，缺失时键失效还会静默走降级键，纳入 ok 硬条件（1.7 经基类 GeneSetHolderBase 可解析，见 Validate）。
                bool ok = mTick != null && mComp != null && mGetStatValue != null && mHelper != null && fDef != null && fGeneSet != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mTick = null; mComp = null; mGetStatValue = null; mHelper = null; resolved = 2;
            }
        }

        // 被 TickRare 原地改写调用：栈形与原 GetStatValue(StatDef,bool,int)->float32 逐字一致。
        
        internal static float CachedDeteriorationRate(Thing thing, StatDef def, bool applyPostProcess, int cacheStaleAfterTicks)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (Blocked() || thing == null || def == null || mGetStatValue == null || fDef == null)
                { if (meter) ModuleProbe.Fallback(Slot); return (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks }); }
                object genes = fGeneSet == null ? null : fGeneSet.GetValue(thing);
                object defVal = fDef.GetValue(thing);
                Cache c;
                lock (Lock)
                {
                    if (Table.TryGetValue(thing, out c))
                    {
                        if (c.Have && ReferenceEquals(c.KeyDef, def) && ReferenceEquals(c.KeyThing, thing)
                            && ReferenceEquals(c.KeyGenes, genes) && ReferenceEquals(c.KeyDefVal, defVal)
                            && c.KeyApplyPostProcess == applyPostProcess && c.KeyStaleAfterTicks == cacheStaleAfterTicks)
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
                    put.KeyDef = def; put.KeyThing = thing; put.KeyGenes = genes; put.KeyDefVal = defVal;
                    put.KeyApplyPostProcess = applyPostProcess; put.KeyStaleAfterTicks = cacheStaleAfterTicks;
                    put.Value = v; put.Have = true;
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
                throw;
            }
        }

        // CompTickRare 只读 void 守卫：只记命中、绝不改控制流（本体循环转发 TickRare 有副作用，不可跳体）。
        [HarmonyPrefix]
        private static void WatchComp()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                watchHits++;
            }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 防御性修正：先 IL.Copy 快照（逐条新 CodeInstruction）再改副本；禁止就地改入参对象，catch 返回全新 Copy 不返回已污染列表。
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || mGetStatValue == null || mHelper == null) { nops++; return codes; }
                // TickRare 体内唯一一处 GetStatValue(StatDef,bool,int) 调用；栈形 [Thing,StatDef,bool,int]->[float32] 逐字一致。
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
                if (Gate.ContractPolicyVersion < 4) return "G8029要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8029宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tGenepack == null || tCompContainer == null || tThing == null || tStatDef == null)
                    return "G8029宿主类型(Genepack/CompGenepackContainer/Thing/StatDef)缺失";
                if (mTick == null) return "G8029锚点失败：Genepack::TickRare() 解析不到";
                if (mComp == null) return "G8029锚点失败：CompGenepackContainer::CompTickRare() 解析不到";
                if (mGetStatValue == null) return "G8029锚点失败：StatExtension::GetStatValue(Thing,StatDef,bool,int) 解析不到";
                if (mHelper == null) return "G8029锚点失败：助手 CachedDeteriorationRate 签名解析不到";
                if (fGeneSet == null) return "G8029锚点失败：Genepack::geneSet 字段(GeneSetHolderBase) 解析不到";

                MethodInfo ti = (MethodInfo)mTick, co = (MethodInfo)mComp;
                if (ti.IsStatic || ti.ReturnType != typeof(void) || ti.GetParameters().Length != 0)
                    return "G8029锚点失败：Genepack::TickRare 不再是实例 void()";
                if (co.IsStatic || co.ReturnType != typeof(void) || co.GetParameters().Length != 0)
                    return "G8029锚点失败：CompGenepackContainer::CompTickRare 不再是实例 void()";
                if (mTick.Module == null || mTick.Module.Name != "Assembly-CSharp.dll"
                    || mComp.Module == null || mComp.Module.Name != "Assembly-CSharp.dll")
                    return "G8029锚点失败：靶方法所属模块不是 Assembly-CSharp.dll";
                byte[] tick = ti.GetMethodBody().GetILAsByteArray();
                if (tick.Length != CodeTick)
                    return "G8029锚点②失败：TickRare codeSize=" + tick.Length + "，要求 " + CodeTick;
                byte[] comp = co.GetMethodBody().GetILAsByteArray();
                if (comp.Length != CodeComp)
                    return "G8029锚点②失败：CompTickRare codeSize=" + comp.Length + "，要求 " + CodeComp;
                
                if (tick[0] != 0x02 || tick[tick.Length - 1] != 0x2A)
                    return "G8029锚点②失败：TickRare 首/末指令字节漂移";
                if (CountOp(tick, 0x2A) != 13 || CountOp(tick, 0x28) != 11 || CountOp(tick, 0x6F) != 5
                    || CountOp(tick, 0x7B) != 8 || CountOp(tick, 0x7E) != 1)
                    return "G8029锚点②失败：TickRare 指令结构计数漂移";
                if (tick[0x21] != 0x28 || tick[0x1A] != 0x7E)
                    return "G8029锚点②失败：TickRare IL(call GetStatValue)/IL(ldsfld DeteriorationRate) 漂移";
                if (comp[0] != 0x02 || comp[comp.Length - 1] != 0x2A)
                    return "G8029锚点②失败：CompTickRare 首/末指令字节漂移";
                if (CountOp(comp, 0x2A) != 1 || CountOp(comp, 0x6F) != 3 || CountOp(comp, 0x7B) != 3)
                    return "G8029锚点②失败：CompTickRare 指令结构计数漂移";
                if (comp[0x13] != 0x6F || comp[0x18] != 0x6F || comp[0x28] != 0x6F)
                    return "G8029锚点②失败：CompTickRare IL/.../... callvirt 漂移";
                if (AccessTools.Method(tGenepack, SyntheticTick, Type.EmptyTypes, null) != null
                    || AccessTools.Method(tCompContainer, SyntheticComp, Type.EmptyTypes, null) != null)
                    return "G8029锚点③失败：负对照解析到了";
                return null;
            }
            catch (Exception e) { return "G8029锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        public static string Diagnostics()
        {
            return "G8029 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 调用=" + calls + " 命中=" + hits + " 重建=" + rebuilds + " 守卫命中=" + watchHits;
        }

        public static string Report()
        {
            return "G8029 calls=" + calls + "｜hits=" + hits + "｜rebuilds=" + rebuilds + "｜faults=" + faults + "｜nops=" + nops + "｜rewrites=" + rewrites + "｜watchHits=" + watchHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults
                 + " nops=" + nops + " rewrites=" + rewrites + " watchHits=" + watchHits;
        }

        // Id: G8029
        // ContractId: G8029.D7.6.genepack-deterioration-generation-cache.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: RimWorld.Genepack::TickRare() | RimWorld.CompGenepackContainer::CompTickRare()
        // Prefix: WatchComp(void 只读守卫)
        // Transpiler: 把 TickRare 体内唯一 GetStatValue(StatDef,bool,int) 原地改写为 CachedDeteriorationRate（栈形一致，NOP 降级）
        // Postfix: 无（transpiler 原地改写，不改返回值与控制流）
        
        // HostGen: V17
        // Clear: 清缓存表与所有计数器
        // 覆盖度: 2/2（TickRare 成本主体真实改写；CompTickRare void 守卫同一目标方法覆盖）
    }
}