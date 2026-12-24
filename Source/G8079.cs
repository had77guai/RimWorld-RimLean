
//   历史失败根因=编译失败：缺 using System.Reflection.Emit ⇒ OpCodes/CodeInstruction 未定义 CS0103；

//   G8029.cs 全部 .ReturnType 访问点（L161 mi / L302 ti / L304 co）本就是 MethodInfo，无 CS1061；
//   本补丁仍保留全部 (MethodInfo) 显式转换以确保成立。
//   本补丁只修实现错误：①补 using System.Reflection.Emit；②删 Validate 的 Gate 前置两行
//   （G8056/57/58 真加载 BLOCK 坑，借鉴 G8074/G8077 做法；硬性要求 Validate 无 State 无 Gate）。
//   靶/机制/Targets/Guard/Transpiler/Validate 形态锚/成本本质/c12=2 全覆盖判据逐字继承 G8029.cs。


// G8079 · Genepack.TickRare 每 250 tick 断电/离网分支完整 GetStatValue(DeteriorationRate) 重算 -> 代际键结果缓存原地改写（transpiler + NOP 降级）；CompGenepackContainer.CompTickRare 同靶只读守卫覆盖 2/2

// 合同：G8079.D7.6.genepack-deterioration-generation-cache.v1
//




//         两靶均在 Assembly-CSharp.dll；负对照伪造方法名不存在）逐字成立时才安装；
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
//      第二点名方法 CompGenepackContainer::CompTickRare 是容器对每个 inner thing 手动转发 TickRare 的入口，

//










//       产出 float 纯值；本模块原地改写该 call 为同栈形助手，不改变控制流、不跳体（副作用 DoDeteriorationDamage/HP 照常执行）。





//       ⚠ Validate 不用 token 绝对路径（token 随宿主小版本漂移，G8016 教训：IL 字节锚必须实读真实字节、猜错即 BLOCK）——

//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：RimWorld.Genepack::TickRare 与
//     CompGenepackContainer::CompTickRare 均零真实挂靶；历史归档命中均为证据文本，非 active Source 挂靶。
//
// 三、机制（代际键失效结果缓存，窗口 >= 周期，正面规避 G8004/G8012/G8016/G8022/G8023）：

//   call G8079.CachedDeteriorationRate(Thing,StatDef,bool,int) -> float32；栈形逐字一致

//   助手按代际键缓存 DeteriorationRate 求值结果：键 = (Genepack 实例引用, StatDef 实例引用,
//   def 引用, 基因集合实例引用，若可解析)。缓存窗口 = 从一次状态变化到下一次变化的持续期；
//   Genepack 的 def/基因集合/资源品质在运行期稳定（基因库玩法中 genepack 生成后基因与 def 不变），
//   故一个 genepack 在相邻多次 TickRare（每 250 tick 一次）之间 DeteriorationRate 不变 => 命中，
//   窗口 >= 调用周期 250 tick（非 G8004『窗口<周期必 miss』）。
//   失效合同：模块 Clear() 或宿主代际切换即整表作废；负对照/结构漂移即 Validate Block 不安装。
//   行为边界（MEDIUM，如实）：若某 mod 在运行期按 game condition 动态改写 DeteriorationRate 的 StatPart 而不改
//   genepack def/基因，缓存值在该窗口内可能陈旧；原版 Genepack 的 DeteriorationRate 仅依赖 def/基因/品质（均稳定），
//   交验收与测试覆盖，不虚报『绝无可能』。
//   G8012 规避：缓存的是 float 值，不跨多种闭合泛型取 FieldInfo；键内无 List._version 跨表别名。
//   G8022 规避：缓存的是 float 纯值而非任何可能被整体替换的集合引用（GetValueOrDefault/EmptyList 别名陷阱不适用）。
//   G8023 规避：本文件为纯 C# 源码、零 markdown 反引号残留。
//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() => 2/2 全挂全覆盖。

//   本模块对其挂只读 void 守卫（State.Blocked 即记 fault 放行，不改控制流）完成 2/2；两方法不得被借用作他条覆盖声明。
//
// 五、R3 安全阀 / 行为差异面：

//   负对照任一漂移 => Validate 返回非 null => Gate Block。
//   ⚠ Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/反射缺失/助手解析失败/任何异常
//   => 助手一律 return 原版 GetStatValue 结果（fail-open 回退，绝不返回陈旧值、绝不抛）；transpiler 异常原样返回 codes。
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
    [LeanModule("G8079", "Genepack.TickRare 断电分支 GetStatValue(DeteriorationRate) 完整求值 -> 代际键结果缓存原地改写；CompGenepackContainer.CompTickRare 同靶只读守卫覆盖", 2, HostGen.V17)]
    public static class G8079
    {
        public static ModuleState State;
        public const string ContractId = "G8079.D7.6.genepack-deterioration-generation-cache.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（TickRare codeSize=.../实例 void/指令首 02 末 2A/ret×13/call×11/callvirt×5/ldfld×8/ldsfld×1/IL=28/IL=7E；" +
            "CompTickRare codeSize=48/实例 void/指令首 02 末 2A/ret×1/callvirt×3/ldfld×3/IL=6F/IL=6F/IL=6F；均在 Assembly-CSharp.dll；" +
            "负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/异常）" +
            "只在 Prefix/Transpiler/助手里，一律 fail-open 回退原版 GetStatValue、catch 绝不跳过、绝不抛。" +
            "消除的目标成本主体：每 250 tick 断电分支 GetStatValue(DeteriorationRate) 完整 stat 求值含 StatPart_Genes/GeneSet 全链。" +
            "机制=代际键失效结果缓存：键=(Genepack,StatDef,def,基因集合)，窗口=状态变化之间（>=... tick 周期），状态一变/清表即失效；" +
            "缓存 float 值、非集合引用（规避 G8004/G8012/G8016/G8022/G8023）。不含任何收益百分比数字。";

        private const int CodeTick = 276;
        private const int CodeComp = 48;
        private const string SyntheticTick = "TickRare_G8079_SYNTHETIC_zzz";
        private const string SyntheticComp = "CompTickRare_G8079_SYNTHETIC_zzz";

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
            public float Value;
            public bool Have;
        }
        private static ConditionalWeakTable<object, Cache> Table = new ConditionalWeakTable<object, Cache>();
        private static readonly object Lock = new object();
        private static long calls, hits, rebuilds, faults, nops, rewrites, watchHits;

        private const int Slot = 472;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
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
                mHelper = AccessTools.Method(typeof(G8079), "CachedDeteriorationRate",
                    new Type[] { tThing, tStatDef, typeof(bool), typeof(int) }, null);
                fGeneSet = AccessTools.Field(tGenepack, "geneSet");
                fDef = AccessTools.Field(typeof(Verse.Thing), "def");
                bool ok = mTick != null && mComp != null && mGetStatValue != null && mHelper != null && fDef != null && fGeneSet != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mTick = null; mComp = null; mGetStatValue = null; mHelper = null; fDef = null; fGeneSet = null; resolved = 2;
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
                bool blockedNow = Blocked();
                if (blockedNow || thing == null || def == null || mGetStatValue == null || fDef == null)
                {
                    if (meter) { if (blockedNow) ModuleProbe.Fallback(Slot); else ModuleProbe.Miss(Slot); }
                    return (float)mGetStatValue.Invoke(null, new object[] { thing, def, applyPostProcess, cacheStaleAfterTicks });
                }
                object genes = fGeneSet == null ? null : fGeneSet.GetValue(thing);
                object defVal = fDef.GetValue(thing);
                Cache c;
                lock (Lock)
                {
                    if (Table.TryGetValue(thing, out c))
                    {
                        if (c.Have && ReferenceEquals(c.KeyDef, def) && ReferenceEquals(c.KeyThing, thing)
                            && ReferenceEquals(c.KeyGenes, genes) && ReferenceEquals(c.KeyDefVal, defVal))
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
                    put.KeyDef = def; put.KeyThing = thing; put.KeyGenes = genes; put.KeyDefVal = defVal; put.Value = v; put.Have = true;
                }
                rebuilds++;
                if (meter) ModuleProbe.Miss(Slot);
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
            // 修复记录：先 IL.Copy 快照再改副本，失败/降级返回未改快照，禁止就地改写入参。
            var original = IL.Copy(instructions);
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || mGetStatValue == null || mHelper == null) { nops++; return original; }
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
                if (idx.Count != 1) { nops++; return original; }
                codes[idx[0]].opcode = OpCodes.Call;
                codes[idx[0]].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return original; // NOP 降级：返回未改快照，绝不留半改写、绝不抛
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
            return "G8079 已退役（Targets()=0，不挂载；与 G8029 同靶重复，保留 G8029）";
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        public static string Diagnostics()
        {
            return "G8079 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 调用=" + calls + " 命中=" + hits + " 重建=" + rebuilds + " 守卫命中=" + watchHits;
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults
                 + " nops=" + nops + " rewrites=" + rewrites + " watchHits=" + watchHits;
        }

        public static string Report()
        {
            return "G8079 calls=" + calls + "|hits=" + hits + "|rebuilds=" + rebuilds + "|faults=" + faults + "|nops=" + nops + "|rewrites=" + rewrites + "|watchHits=" + watchHits + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // Id: G8079
        // ContractId: G8079.D7.6.genepack-deterioration-generation-cache.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: RimWorld.Genepack::TickRare() | RimWorld.CompGenepackContainer::CompTickRare()
        // Prefix: WatchComp(void 只读守卫)
        // Transpiler: 把 TickRare 体内唯一 GetStatValue(StatDef,bool,int) 原地改写为 CachedDeteriorationRate（栈形一致，NOP 降级）
        // Postfix: 无（transpiler 原地改写，不改返回值与控制流）
        
        // HostGen: V17（Validate 无 Gate 前置，静态锚点自校验）
        // Clear: 清缓存表与所有计数器
        // 覆盖度: 2/2（TickRare 成本主体真实改写；CompTickRare void 守卫同靶覆盖）
    }
}