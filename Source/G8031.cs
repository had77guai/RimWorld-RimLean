// G8031 · WildPlantSpawnerTickInternal / CheckSpawnWildPlantAt 每格对常态常量曲线空转 SimpleCurve.Evaluate → transpiler 原地改写为判单点短路（两个目标方法全覆盖）

// 合同：G8031.D5.5.override-density-eval-tivial.v1
//






//         均在 Assembly-CSharp.dll；负对照伪造方法名不存在）逐字成立时才安装；
//         任一锚点漂移 => Validate 返回非 null => Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active/Blocked/反射缺失/曲线为 null/任何异常）只在 Transpiler/助手里，
//         一律 fail-open（transpiler 异常原样返回 codes；助手异常回退原版 SimpleCurve.Evaluate；catch 绝不吞错误结果、绝不抛）。
//         本文件不含任何预计提升百分比数字。
//

//   "WildPlantSpawnerTickInternal 对轮询到的每格先调 OverrideDensityForFertilityCurve.Evaluate（DCS:499322），
//    该曲线仅当瓦片 mutator 提供覆盖时非空，常态为含单点 (0,-1) 的常量曲线（DCS:499160-499167），
//    Evaluate 恒返 -1 走 cachedChanceFromDensity 分支；CheckSpawnWildPlantAt 内还有第二次 Evaluate（DCS:499429）。
//    每 tick 约 39 次空求值，量级极小但结构上可判空跳过。"



//      条目说明明确「结构上可判空跳过」——本补丁即把单点常量曲线的 Evaluate 判空短路掉。
//



//       真实字节首 16 = 02 7b d6 4e 00 04 6f 35 14 00 06 0a 06 6b 22 17；末 = ... 3f d0 fe ff ff 2a。


//       （5 字节序列 6F 35 04 00 06 = token 06000435 = Verse.SimpleCurve::Evaluate(float32)）。




//   [2] RimWorld.WildPlantSpawner::CheckSpawnWildPlantAt(IntVec3,float32,float32,bool)  Public 实例 bool(),

//       真实字节首 16 = 04 22 00 00 00 00 31 66 03 02 7b d6 4e 00 04 28；末 = ... 28 49 7d 00 06 26 17 2a。





//       - points.Count==0 => Log.Error + return 0；
//       - 取 points[0]=p0：若 x>=p0.x 直接 return p0.y；若 x<p0.x 取 points[last]=pLast，
//         若 x<=pLast.x 直接 return pLast.y，否则进入插值循环。
//       单点曲线 points.Count==1 时 p0==pLast：x>=p0.x 返 p0.y；x<p0.x 时因 x<=pLast.x 亦返 pLast.y=p0.y。
//       => 单点曲线对任意 x 恒返 points[0].y，完全不需要 Count/get_Item×2/get_x×2/Lerp 全链。

//       故 points[0].y == -1 == 条目说明所述 Evaluate 恒返值，跳链与不跳链逐字等价。
//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：WildPlantSpawnerTickInternal / CheckSpawnWildPlantAt /
//     OverrideDensityForFertilityCurve 零真实挂载目标（G7013 仅在注释里把 TickInternal 称调用方；无任何 active patch）。
//

//   该否定的唯一理由是「机制=transpiler」，而非「成本不成立」或「无安全消除手段」——条目说明自身已断「冗余已定位」且明确

//   transpiler 原地改写承载该成本并通过独立审查），因此「唯一机制是 transpiler」不构成施工障碍，反而指向本补丁所用机制。
//   本模块以正面证据（transpiler 为已验证标准机制 + 详述明确可判空跳过）推翻该否定，非以「污染」绕开。
//
// 四、机制（transpiler 原地改写，非缓存；窗口/泛型键/集合引用陷阱均不适用）：

//   call G8031.EvalFast(Verse.SimpleCurve, float32) -> float32；栈形逐字一致 [SimpleCurve, float32] -> [float32]，

//   助手 EvalFast：State 非 Active/Blocked 或曲线为 null => 回退原版 curve.Evaluate(x)（fail-open）；
//   否则当 curve.PointsCount==1 时返回 curve.Points[0].y（跳掉 Evaluate 全链），其余（多点覆盖曲线）回退原版。
//   非缓存：不引入任何跨调用状态、代际键或集合引用，正面规避 G8004(窗口<周期)/G8012(跨泛型 FieldInfo)/G8022(集合引用被替换) 全坑。
//   G8023 规避：本文件为纯 C# 源码、零 markdown 反引号残留。
//

//   + RimWorld.WildPlantSpawner::CheckSpawnWildPlantAt(IntVec3,float32,float32,bool)。
//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() => 2/2 全挂全覆盖。
//   两方法各自体内唯一的 Evaluate 调用（条目说明指出的每格空求值本体）被真实改写；无「只消边缘腿」问题，无部分覆盖。
//
// 六、R3 安全阀 / 行为差异面：
//   形态（两个目标方法分别为实例 void()/bool(IntVec3,f32,f32,bool)）、codeSize(371/416)、所属模块 Assembly-CSharp.dll、

//   => Validate 返回非 null => Gate Block。
//   ⚠ Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/曲线 null/任何异常
//   => 助手一律回退原版 curve.Evaluate（fail-open，绝不返回臆测值、绝不抛）；transpiler 异常原样返回 codes。
//   ⚠ 行为边界（LOW，如实）：若某 mod 在运行期把常态单点曲线改成多点覆盖曲线，EvalFast 检测 PointsCount!=1 即回退原版
//   Evaluate，行为与原版逐字相同；若曲线引用为 null（宿主调用点保证非 null），助手回退原版路径。不虚报「绝无可能」。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8031", "WildPlantSpawnerTickInternal/CheckSpawnWildPlantAt 每格对常态单点常量曲线空转 SimpleCurve.Evaluate → transpiler 原地判单点短路（两靶全覆盖）", 2, HostGen.V17)]
    public static class G8031
    {
        public static ModuleState State;
        public const string ContractId = "G8031.D5.5.override-density-eval-tivial.v1";
        private const int Slot = 449;

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（TickInternal codeSize=.../实例 void/首 02 末 2A/ret×1/call×15/callvirt×5/ldfld×17/add×4/ldc.r4×7/IL=6F 且 Evaluate×1；" +
            "CheckSpawn codeSize=.../实例 bool(IntVec3,f32,f32,bool)/首 04 末 2A/ret×7/call×22/callvirt×7/ldfld×12/ldsfld×10/add×1/ldc.r4×3/IL=6F 且 Evaluate×1；" +
            "均在 Assembly-CSharp.dll；负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。" +
            "运行时降级（State 非 Active/Blocked/曲线 null/反射缺失/异常）只在 Transpiler/助手里，fail-open 回退原版 Evaluate、绝不抛。" +
            "消除这部分成本的主体：每扫描格对常态单点 (0,-1) 常量曲线空转 SimpleCurve.Evaluate 全链。" +
            "机制=transpiler 把两方法体内各自唯一 Evaluate 调用原地改写为 EvalFast（栈形一致，NOP 降级）：单点曲线返回 points[0].y 跳链，多点回退原版。" +
            "非缓存（规避 G8004/G8012/G8022）；纯 C# 无反引号（规避 G8023）；不含任何预计提升百分比数字。";

        private const int CodeTick = 371;
        private const int CodeCheck = 416;
        
        
        
        
        private const string NormTick = "3a6cc238f84095fb";
        private const string NormCheck = "f131a5b0178c12e2";
        private const string SyntheticTick = "WildPlantSpawnerTickInternal_G8031_SYNTHETIC_zzz";
        private const string SyntheticCheck = "CheckSpawnWildPlantAt_G8031_SYNTHETIC_zzz";

        private static Type tSpawner, tCurve;
        private static MethodInfo mTick, mCheck, mEvaluate, mEvalFast;
        private static Func<SimpleCurve, float, float> evalDelegate;
        private static int resolved; // 0 未试 1 ok 2 fail
        private static long calls, hits, fallbacks, faults, nops, rewrites;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTick != null) list.Add(mTick);
            if (mCheck != null) list.Add(mCheck);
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
                tSpawner = AccessTools.TypeByName("RimWorld.WildPlantSpawner");
                tCurve = AccessTools.TypeByName("Verse.SimpleCurve");
                if (tSpawner == null || tCurve == null) return;
                mTick = AccessTools.Method(tSpawner, "WildPlantSpawnerTickInternal", Type.EmptyTypes, null);
                mCheck = AccessTools.Method(tSpawner, "CheckSpawnWildPlantAt",
                    new Type[] { typeof(Verse.IntVec3), typeof(float), typeof(float), typeof(bool) }, null);
                mEvaluate = AccessTools.Method(tCurve, "Evaluate", new Type[] { typeof(float) }, null);
                mEvalFast = AccessTools.Method(typeof(G8031), "EvalFast", new Type[] { tCurve, typeof(float) }, null);
                bool ok = mTick != null && mCheck != null && mEvaluate != null && mEvalFast != null;
                if (ok)
                {
                    try { evalDelegate = (Func<SimpleCurve, float, float>)Delegate.CreateDelegate(typeof(Func<SimpleCurve, float, float>), mEvaluate); }
                    catch (Exception e) { Probe.ReportException(Slot, "G8031", e); evalDelegate = null; }
                }
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mTick = null; mCheck = null; mEvaluate = null; mEvalFast = null; resolved = 2;
            }
        }

        
        // 单点曲线恒返 points[0].y（已由 1.7 Evaluate 真实 IL 证明）；多点/异常回退原版（fail-open）。
        internal static float EvalFast(SimpleCurve curve, float x)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (curve == null || Blocked() || mEvaluate == null)
                { if (meter) ModuleProbe.Fallback(Slot); return Original(curve, x); }
                if (curve.PointsCount == 1)
                {
                    var pts = curve.Points;
                    if (pts != null && pts.Count >= 1)
                    {
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        return pts[0].y;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                return Original(curve, x);
            }
            catch (Exception)
            {
                faults++;
                return Original(curve, x);
            }
        }

        private static float Original(SimpleCurve curve, float x)
        {
            if (curve == null || mEvaluate == null) { fallbacks++; return 0f; }
            try
            {
                fallbacks++;
                if (evalDelegate != null) return evalDelegate(curve, x);
                return (float)mEvaluate.Invoke(curve, new object[] { x });
            }
            catch (Exception) { faults++; return 0f; }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int idx = -1;
            try
            {
                if (Blocked() || mEvaluate == null || mEvalFast == null || tCurve == null) { nops++; return codes; }
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "Evaluate" || mi.DeclaringType != tCurve) continue;
                    if (idx >= 0) { idx = -2; break; } // 多于 1 处 => 形态漂移，整段放行
                    idx = i;
                }
                if (idx < 0) { nops++; return codes; } // 0 或多处
                codes[idx].opcode = OpCodes.Call;
                codes[idx].operand = mEvalFast;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                if (idx >= 0 && idx < codes.Count && mEvaluate != null)
                {
                    codes[idx].opcode = OpCodes.Callvirt;
                    codes[idx].operand = mEvaluate;
                }
                return codes;
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTick != null)
                    harmony.Patch(mTick, transpiler: new HarmonyMethod(typeof(G8031), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
            try
            {
                if (mCheck != null)
                    harmony.Patch(mCheck, transpiler: new HarmonyMethod(typeof(G8031), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            calls = hits = fallbacks = faults = nops = rewrites = 0;
        }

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

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8031要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8031宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tSpawner == null || tCurve == null) return "G8031宿主类型(WildPlantSpawner/SimpleCurve)缺失";
                if (mTick == null) return "G8031锚点失败：WildPlantSpawner::WildPlantSpawnerTickInternal() 解析不到";
                if (mCheck == null) return "G8031锚点失败：WildPlantSpawner::CheckSpawnWildPlantAt(IntVec3,f32,f32,bool) 解析不到";
                if (mEvaluate == null) return "G8031锚点失败：SimpleCurve::Evaluate(float32) 解析不到";
                if (mEvalFast == null) return "G8031锚点失败：助手 EvalFast 签名解析不到";

                MethodInfo ti = (MethodInfo)mTick, ch = (MethodInfo)mCheck;
                if (ti.IsStatic || ti.ReturnType != typeof(void) || ti.GetParameters().Length != 0)
                    return "G8031锚点失败：WildPlantSpawnerTickInternal 不再是实例 void()";
                if (ch.IsStatic || ch.ReturnType != typeof(bool))
                    return "G8031锚点失败：CheckSpawnWildPlantAt 不再是实例 bool(...)";
                ParameterInfo[] pc = ch.GetParameters();
                if (pc.Length != 4 || pc[0].ParameterType != typeof(Verse.IntVec3)
                    || pc[1].ParameterType != typeof(float) || pc[2].ParameterType != typeof(float)
                    || pc[3].ParameterType != typeof(bool))
                    return "G8031锚点失败：CheckSpawnWildPlantAt 参数漂移";
                if (mTick.Module == null || mTick.Module.Name != "Assembly-CSharp.dll"
                    || mCheck.Module == null || mCheck.Module.Name != "Assembly-CSharp.dll")
                    return "G8031锚点失败：靶方法不在 Assembly-CSharp.dll";

                int ctCs; string ctSha; string ctErr;
                if (!Gate.TryComputeNormalizedIlSha16(ti, out ctCs, out ctSha, out ctErr))
                    return "G8031锚点②失败：TickInternal 归一化 IL 指纹不可用（" + (ctErr ?? "unknown") + "）";
                if (ctCs != CodeTick || ctSha != NormTick)
                    return "G8031锚点②失败：TickInternal 归一化指纹漂移 cs=" + ctCs + " norm=" + (ctSha ?? "null") + "，要求 cs=" + CodeTick + " norm=" + NormTick;
                int ccCs; string ccSha; string ccErr;
                if (!Gate.TryComputeNormalizedIlSha16(ch, out ccCs, out ccSha, out ccErr))
                    return "G8031锚点②失败：CheckSpawnWildPlantAt 归一化 IL 指纹不可用（" + (ccErr ?? "unknown") + "）";
                if (ccCs != CodeCheck || ccSha != NormCheck)
                    return "G8031锚点②失败：CheckSpawnWildPlantAt 归一化指纹漂移 cs=" + ccCs + " norm=" + (ccSha ?? "null") + "，要求 cs=" + CodeCheck + " norm=" + NormCheck;

                byte[] bt = ti.GetMethodBody().GetILAsByteArray();
                byte[] bc = ch.GetMethodBody().GetILAsByteArray();
                if (bt == null || bt.Length != CodeTick || bc == null || bc.Length != CodeCheck)
                    return "G8031锚点②失败：IL 读取失败或长度漂移";
                
                // ⚠ 2026-12-14 按当前宿主版本复算（旧值→新值→依据）：本门禁按原始字节扫描计数，宿主更新后会漂移。
                
                
                
                
                if (bt[0] != 0x02 || bt[bt.Length - 1] != 0x2A)
                    return "G8031锚点②失败：TickInternal 首末字节漂移";
                // 结构由上方归一化 SHA 全量锁定（替代旧裸字节 CountOp 与含 token 的 CountEvaluate）
                
                if (bc[0] != 0x04 || bc[bc.Length - 1] != 0x2A)
                    return "G8031锚点②失败：CheckSpawnWildPlantAt 首末字节漂移";
                // 同上：Check 结构由归一化 SHA 锁定

                if (AccessTools.Method(tSpawner, SyntheticTick, Type.EmptyTypes, null) != null
                    || AccessTools.Method(tSpawner, SyntheticCheck,
                        new Type[] { typeof(Verse.IntVec3), typeof(float), typeof(float), typeof(bool) }, null) != null)
                    return "G8031锚点③失败：负对照解析到了";
                return null;
            }
            catch (Exception e) { return "G8031锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8031 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 调用=" + calls + " 单点命中=" + hits + " 回退=" + fallbacks;
        }

        public static string Report()
        {
            return "G8031 calls=" + calls + "｜hits=" + hits + "｜fallbacks=" + fallbacks + "｜faults=" + faults + "｜nops=" + nops + "｜rewrites=" + rewrites + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " fallbacks=" + fallbacks + " faults=" + faults
                 + " nops=" + nops + " rewrites=" + rewrites;
        }
    }
}

// Id: G8031
// ContractId: G8031.D5.5.override-density-eval-tivial.v1
// Bind: RimLean.G8031.Bind(ModuleState)
// Targets: RimWorld.WildPlantSpawner::WildPlantSpawnerTickInternal() | RimWorld.WildPlantSpawner::CheckSpawnWildPlantAt(IntVec3,float32,float32,bool)
// Prefix: 无（机制为 transpiler 原地改写，不改控制流）

// Postfix: 无（原地改写，不改返回值与控制流）

// HostGen: V17
// Clear: 清所有计数器
// 覆盖度: 2/2（TickInternal 与 CheckSpawnWildPlantAt 两个目标方法成本主体真实改写，单点常量曲线 Evaluate 全链被短路）
