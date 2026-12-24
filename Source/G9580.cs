using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    // 只消除 PowerBeam 每 tick 四次选格里的 LINQ Where 迭代器与两个捕获委托的瞬时垃圾，
    // 不改变选格、伤害、点火、爆炸或 Rand 序列。该条目其余成本仍在，故尚未完全处理。
    //
    // 1.7 真 IL（Assembly-CSharp.dll sha256
    // 11d7c9faf52be22933da840d906b1af7b48f7ea574a886c045b1fb12bd366124，15648256 B）：
    
    // StartRandomFireAndDoFlameDamage() 330B：
    
    
    
    
    
    // 两个 lambda 真体分别为 13B（仅 GenGrid.InBounds(cell, beam.Map)）与 41B
    // （1f - Mathf.Min(DistanceTo(cell, beam.Position)/15f, 1f) + 0.05f）。
    //
    // 等价性：筛选仍按原 radial 顺序逐格调用同一 InBounds 判据；物化成 List 只让
    // RandomElementByWeight 从 IEnumerable 慢路径改走 IList 快路径。两条路径按相同顺序
    // 累加相同 float 权值，Rand.Value 仍只取一次，选格结果与随机流不变。权重委托改为
    // [ThreadStatic] 当前 beam 上下文，公式逐字复刻；上下文只在同步选格期间使用。
    [LeanModule("G9580", "PowerBeam 四次径向选格：Where 迭代器与捕获委托改线程复用列表", 2, HostGen.V17), HarmonyPatch]
    public static class G9580
    {
        public static ModuleState State;

        public const string ContractId = "G9580.D5.6.powerbeam-radial-linq-allocation.v1";
        public const string ContractDescription =
            "改什么：PowerBeam 每个 tick 的四次径向起火选格，每次新建 Where 迭代器和两个捕获 this 的委托。" +
            "本模块用线程复用列表按原顺序执行同一 InBounds 筛选，并以线程上下文中的静态权重委托调用原版加权取样；" +
            "不改变选格、伤害、点火、爆炸、日志或 Rand 序列。覆盖  的径向 LINQ 分配面；" +
            "其中 Flame 伤害、BattleLog、TryStartFireIn 与 DoExplosion 均未消除，故仍属部分覆盖、尚未完全处理。" +
            "安全网：只接受 1.7 的 330B 方法体、固定 IL 锚、唯一 radial 调用与 13B/41B 两个 lambda；" +
            "任一不符即 Validate 拒绝安装；transpiler 锚点不唯一或异常即 NOP 放行；运行时 Gate 关闭或异常回退原版筛选语义。";

        private const int AnchorStartBytes = 330;
        private const int AnchorRadialCall = 0x0C;
        private const int AnchorWhereCall = 0x1D;
        private const int AnchorWeightedCall = 0x2E;
        private const int AnchorFilterLambdaBytes = 13;
        private const int AnchorWeightLambdaBytes = 41;

        private static MethodInfo target;
        private static MethodInfo radial;
        private static MethodInfo where;
        private static MethodInfo weighted;
        private static MethodInfo filterLambda;
        private static MethodInfo weightLambda;
        private static MethodInfo filterHelper;
        private static MethodInfo weightDelegateHelper;

        [ThreadStatic] private static List<IntVec3> cells;
        [ThreadStatic] private static PowerBeam currentBeam;
        // 每个 beam 只建一个绑定委托；CWT 不延长 beam 生命周期，也避免权重求值期间受重入上下文影响。
        private static readonly ConditionalWeakTable<PowerBeam, Func<IntVec3, float>> WeightCache =
            new ConditionalWeakTable<PowerBeam, Func<IntVec3, float>>();

        private static long rewrites, nops, filtered, fallbacks, faults;
        // ★ RimLean 特敏探针：Slot=510（manifest行号），真实分支打点见 FilterInBounds（Probe.S2SlotsReady 门控）。
        private const int Slot = 510;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(PowerBeam), "StartRandomFireAndDoFlameDamage", Type.EmptyTypes);
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(PowerBeam), typeof(GenRadial), typeof(GenCollection),
                               typeof(Enumerable), typeof(FireUtility), typeof(GenExplosion));
        }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9580), "Transpiler",
                new[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr != null) harmony.Patch(t, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9580要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9580仅在宿主代际1.7上验证过";

            target = Target() as MethodInfo;
            filterLambda = AccessTools.Method(typeof(PowerBeam), "<StartRandomFireAndDoFlameDamage>b__7_0");
            weightLambda = AccessTools.Method(typeof(PowerBeam), "<StartRandomFireAndDoFlameDamage>b__7_1");
            filterHelper = AccessTools.Method(typeof(G9580), "FilterInBounds",
                new[] { typeof(IEnumerable<IntVec3>), typeof(PowerBeam) });
            weightDelegateHelper = AccessTools.Method(typeof(G9580), "GetWeightDelegate", Type.EmptyTypes);

            if (target == null) return "G9580原PowerBeam.StartRandomFireAndDoFlameDamage未解析到";
            if (filterLambda == null || weightLambda == null) return "G9580两个选格lambda未解析到";
            if (filterHelper == null || weightDelegateHelper == null) return "G9580内部助手未解析到";

            byte[] il = Il(target);
            if (il == null || il.Length != AnchorStartBytes)
                return "G9580原StartRandomFireAndDoFlameDamage方法体长度=" + (il == null ? -1 : il.Length) +
                       "，要求" + AnchorStartBytes;
            if (il[AnchorRadialCall] != 0x28 || il[AnchorWhereCall] != 0x28 || il[AnchorWeightedCall] != 0x28)
                return "G9580锚点失败：radial/Where/RandomElementByWeight调用形状已变";
            if (il[0x12] != 0xFE || il[0x13] != 0x06 || il[0x18] != 0x73 ||
                il[0x23] != 0xFE || il[0x24] != 0x06 || il[0x29] != 0x73)
                return "G9580锚点失败：两个ldftn/newobj委托构造形状已变";

            // 1.7 真 IL 引用的三个成员直接从方法体 token 现场解析（泛型实参现场取，与真 IL 同源）；
            // 不再用 AccessTools 按闭合参数类型猜泛型重载——泛型定义的声明参数是 IEnumerable<TSource>，
            // 与闭合类型永不相等，参数匹配必然失败而自造「泛型实例未解析到」。
            // token 解析失败时按「2 参 IEnumerable<T>/Func<T,TOut>」锁定开放泛型定义现场闭合兜底；
            // 名字或形态不符一律按 null 处理走 fail-closed。
            radial = TokenMethod(il, AnchorRadialCall + 1, "RadialCellsAround");
            where = TokenMethod(il, AnchorWhereCall + 1, "Where") ??
                    CloseGeneric(typeof(Enumerable), "Where", typeof(IntVec3), typeof(bool));
            weighted = TokenMethod(il, AnchorWeightedCall + 1, "RandomElementByWeight") ??
                       CloseGeneric(typeof(GenCollection), "RandomElementByWeight", typeof(IntVec3), typeof(float));
            if (radial == null || where == null || weighted == null)
                return "G9580原RadialCellsAround/Where/RandomElementByWeight泛型实例未解析到";
            if (radial.GetParameters().Length != 3 || where.GetParameters().Length != 2 ||
                weighted.GetParameters().Length != 2)
                return "G9580锚点失败：radial/Where/RandomElementByWeight签名参数数漂移";

            if (!CallAt(il, AnchorRadialCall, radial)) return "G9580锚点失败：IL不是RadialCellsAround三参重载";
            if (CountToken(il, radial) != 1) return "G9580锚点失败：RadialCellsAround调用不是唯一1处";
            if ((Il(filterLambda) == null ? -1 : Il(filterLambda).Length) != AnchorFilterLambdaBytes)
                return "G9580筛选lambda方法体不是13B";
            if ((Il(weightLambda) == null ? -1 : Il(weightLambda).Length) != AnchorWeightLambdaBytes)
                return "G9580权重lambda方法体不是41B";
            int weightedBytes = Il(weighted) == null ? -1 : Il(weighted).Length;
            if (weightedBytes == -1 && weighted.IsGenericMethod)
            {
                // 闭合实例体不可读时回退泛型定义体：IL 与 codeSize 都定义在 definition 上（真值 547B）。
                weightedBytes = Il(weighted.GetGenericMethodDefinition()) == null ? -1 : Il(weighted.GetGenericMethodDefinition()).Length;
            }
            if (weightedBytes != 547)
                return "G9580原RandomElementByWeight方法体不是547B（实测" + weightedBytes + "B）";
            if (Targets().Length != 1) return "G9580 Targets数量异常";
            return null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body;
            try { body = IL.Copy(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G9580", e); nops++; return instructions; }
            if (State != null && State.Blocked) { nops++; return body; }
            if (radial == null || where == null || weighted == null || filterHelper == null || weightDelegateHelper == null)
            { nops++; return body; }

            int hit = -1;
            try
            {
                for (int i = 0; i + 8 < body.Count; i++)
                {
                    if (!CalleeIs(body[i], radial)) continue;
                    if (body[i + 1].opcode != OpCodes.Ldarg_0) continue;
                    if (body[i + 2].opcode != OpCodes.Ldftn || body[i + 3].opcode != OpCodes.Newobj) continue;
                    if (!CalleeIs(body[i + 4], where)) continue;
                    if (body[i + 5].opcode != OpCodes.Ldarg_0 || body[i + 6].opcode != OpCodes.Ldftn ||
                        body[i + 7].opcode != OpCodes.Newobj || !CalleeIs(body[i + 8], weighted)) continue;
                    if (hit >= 0) { nops++; return body; }
                    hit = i;
                }
                if (hit < 0) { nops++; return body; }

                
                
                
                body[hit + 2] = new CodeInstruction(OpCodes.Call, filterHelper);
                body[hit + 3] = new CodeInstruction(OpCodes.Nop);
                body[hit + 4] = new CodeInstruction(OpCodes.Nop);
                
                // 两个捕获委托换成无分配静态委托；列表已在 FilterInBounds 内填好。
                body[hit + 5] = new CodeInstruction(OpCodes.Call, weightDelegateHelper);
                body[hit + 6] = new CodeInstruction(OpCodes.Nop);
                body[hit + 7] = new CodeInstruction(OpCodes.Nop);
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9580", e);
                faults++;
                nops++;
                return IL.Copy(instructions);
            }
        }

        // 正常路径：线程复用 List，按 radial 原序过滤；Gate 关闭/异常：返回原版语义的 LINQ Where。
        internal static IEnumerable<IntVec3> FilterInBounds(IEnumerable<IntVec3> source, PowerBeam beam)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            currentBeam = beam;
            if (!Gate.CanUse(State))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                fallbacks++;
                return Enumerable.Where(source, c => GenGrid.InBounds(c, beam.Map));
            }
            try
            {
                if (cells == null) cells = new List<IntVec3>(256);
                cells.Clear();
                foreach (IntVec3 c in source)
                    if (GenGrid.InBounds(c, beam.Map)) cells.Add(c);
                if (meter) ModuleProbe.Hit(Slot);
                filtered++;
                return cells;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9580.PowerBeam径向筛选/" + Gate.Desc(e));
                return Enumerable.Where(source, c => GenGrid.InBounds(c, beam.Map));
            }
        }

        internal static Func<IntVec3, float> GetWeightDelegate()
        {
            PowerBeam beam = currentBeam;
            if (beam == null) throw new InvalidOperationException("G9580 PowerBeam weight context missing");
            return WeightCache.GetValue(beam, b => new Func<IntVec3, float>(c => WeightOf(b, c)));
        }

        private static float WeightOf(PowerBeam beam, IntVec3 c)
        {
            // 与原 lambda 41B 逐字同构：1 - Min(Distance/15,1) + 0.05。
            return 1f - UnityEngine.Mathf.Min(IntVec3Utility.DistanceTo(c, beam.Position) / 15f, 1f) + 0.05f;
        }

        // 从 1.7 真宿主 IL 的 4 字节 token 现场解析被引用成员，名字不符按 null 处理（fail-closed）。
        private static MethodInfo TokenMethod(byte[] il, int at, string wantName)
        {
            if (il == null || at < 0 || at + 4 > il.Length) return null;
            int token = il[at] | (il[at + 1] << 8) | (il[at + 2] << 16) | (il[at + 3] << 24);
            MethodInfo m = null;
            try { m = target.Module.ResolveMethod(token) as MethodInfo; } catch (Exception e) { Probe.ReportException(Slot, "G9580", e); }
            if (m == null || m.Name != wantName) return null;
            return m;
        }

        // TokenMethod 失败的兜底：按「2 参、第一参 IEnumerable<T>、第二参 Func<T,TOut>」锁定
        // 开放泛型定义后用元素类型现场闭合；形态漂移返回 null 走 Block。
        private static MethodInfo CloseGeneric(Type owner, string methodName, Type elem, Type outType)
        {
            foreach (MethodInfo m in owner.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != methodName || !m.IsGenericMethodDefinition) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 2 || m.GetGenericArguments().Length != 1) continue;
                Type g = m.GetGenericArguments()[0];
                if (ps[0].ParameterType != typeof(IEnumerable<>).MakeGenericType(g)) continue;
                if (ps[1].ParameterType != typeof(Func<,>).MakeGenericType(g, outType)) continue;
                try { return m.MakeGenericMethod(elem); } catch (Exception e) { Probe.ReportException(Slot, "G9580", e); return null; }
            }
            return null;
        }

        // Harmony 的 CodeInstruction.operand 与本模块解析出的 MethodInfo 可能不是同一实例，
        // IL.Calls 的引用相等判据会因此恒假（表现为模块装上但每次 NOP 零收益）；
        // 改按「名字+声明类型全名+参数数」判定同一成员，与 Validate 的 IL token 解析同源。
        // 序列锚（9 条指令固定形态）+ 唯一命中保持 fail-closed。
        private static bool CalleeIs(CodeInstruction c, MethodBase want)
        {
            if (c == null || want == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodBase got = c.operand as MethodBase;
            if (got == null || got.Name != want.Name) return false;
            if (got.DeclaringType == null || want.DeclaringType == null) return false;
            if (got.DeclaringType.FullName != want.DeclaringType.FullName) return false;
            return got.GetParameters().Length == want.GetParameters().Length;
        }

        private static byte[] Il(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9580", e); return null; }
        }

        private static bool CallAt(byte[] il, int offset, MethodInfo callee)
        {
            if (il == null || callee == null || offset < 0 || offset + 5 > il.Length || il[offset] != 0x28) return false;
            int token = callee.MetadataToken;
            return il[offset + 1] == (byte)token && il[offset + 2] == (byte)(token >> 8) &&
                   il[offset + 3] == (byte)(token >> 16) && il[offset + 4] == (byte)(token >> 24);
        }

        private static int CountToken(byte[] il, MethodInfo callee)
        {
            if (il == null || callee == null) return -1;
            int token = callee.MetadataToken, n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == (byte)token && il[i + 1] == (byte)(token >> 8) &&
                    il[i + 2] == (byte)(token >> 16) && il[i + 3] == (byte)(token >> 24)) n++;
            return n;
        }

        public static string Report()
        {
            return "G9580 改写=" + rewrites + "｜NOP放行=" + nops + "｜筛选=" + filtered + "｜回退=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            rewrites = nops = filtered = fallbacks = faults = 0;
            cells = null;
            currentBeam = null;
        }

        public static string Diagnostics()
        {
            return "G9580 改写=" + rewrites + "｜NOP放行=" + nops + "｜筛选=" + filtered +
                   "｜运行时回退=" + fallbacks + "｜故障=" + faults;
        }
    }

    
    // new ManifestRow("G9580", typeof(G9580), nameof(G9580.Bind), ProbeSideFx.UNKNOWN, "RimLean.G9580.Bind"),
    
}
