// ============================================================================
// G9233 · RimWorld.SpaceGenUtility::GenerateExtraDamage(Map, ref CellRect, IntRange,
//         ref int, Predicate<CellRect>, List<CellRect>)
//   太空地图额外损伤洞：四角取最大改手写定长循环，中心格按矩形值缓存
//   S1_P108（Tier_S1_Fast）· Batch_09 [041/180] · 频率 COLD_BOOT

//   ExactKey: Assembly-CSharp::RimWorld.SpaceGenUtility::
//             GenerateExtraDamage(Verse.Map,ref Verse.CellRect,Verse.IntRange,ref int,

//


//   形参: (0) Verse.Map map (1) ref Verse.CellRect rect (2) Verse.IntRange sizeRange
//         (3) ref int cells (4) System.Predicate<Verse.CellRect> validator
//         (5) System.Collections.Generic.List<Verse.CellRect> spaces
//   返回 void · codeSize 374 · 127 条指令 · fat 方法头 12 字节 · 无异常处理区

//
// ---- 成本本体（当前程序集逐指令实读）-------------------------------------------------







//   ⇒ 四角各算一次 DistanceToEdge 是必要的；可消的是「迭代器 + 委托 + MaxBy 机制」与重复的 CenterCell。
//
// ---- 机制（Transpiler 就地改写：不改控制流、不新增局部变量、不增删指令）-----------
//   ① MaxBy 管线：五条指令逐位就地改写为

//      条数不变、窗口末态栈深不变。⛔ 不删指令：G1583/G1482 实测删指令会让

//      手写枚举严格复刻宿主 Corners 迭代器的产出集合与顺序（逐指令实读 <get_Corners>d__19::MoveNext 的 IL）：
//        (minX,minZ)；若 Height>1 再加 (minX,maxZ)，且只有进了该分支、Width>1 时才加 (maxX,maxZ)；最后若 Width>1 加 (maxX,minZ)
//        —— Width 分支嵌在 Height 分支之内，不是两个平行 if（6×1 矩形宿主只产 2 个角，平行 if 会产 3 个）
//      取最大时用严格 >（等值不替换）⇒ 与 Enumerable.MaxBy 的「并列取首个」逐位一致。
//   ② CenterCell：把每处 call get_CenterCell() 换成 call CachedCenterCell(ref CellRect)。
//      缓存键是**整个 CellRect 值**（minX/maxX/minZ/maxZ 全等才命中），故即便 ref rect 在
//      DoRectEdgeLumps 之后被改写，键不同即重算——不依赖「写后必须手工失效」的人工记忆。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 纯读：DistanceToEdge 与 CenterCell 都是只读查询（不写宿主、不消耗 Rand）。
//   2 元素与顺序：EmitCorners 与宿主迭代器同一产出集合与顺序，并由 Validate 逐样例对拍（自校准锚）。
//   3 并列语义：MaxBy 用 Comparer<int>.Default 且只在 key 严格更大时替换 ⇒ 首个最大值胜出；
//      本模块用严格 > 比较、按同一顺序遍历 ⇒ 同一元素胜出。
//   4 空序列：MaxBy 对空序列抛 InvalidOperationException；本模块对 n==0 抛同型异常
//      （该调用点位于 if (!rect.IsEmpty) 内，结构上不可达，仅作形态对齐）。
//   5 副作用面原样：GenerateHole、DoRectEdgeLumps、spaces.Add、两次 RandomInRange、validator 调用一律不动。
//   6 形态闸：只有逐字匹配上述指令序列才改写，否则原样保留 ⇒ 宿主漂移时退化为未改写而不是改错。
//   7 无新增局部变量、无 new Label、无 yield ⇒ 不触碰分支目标与异常块边界。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   只消除 MaxBy 的 LINQ/委托/迭代器机制与同值 CenterCell 的重复求值；
//   闭包对象 <>c__DisplayClass15_0 仍被其余 map 读取点使用，本模块不动它。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9233", "太空损伤洞：四角取最大改手写循环、中心格按矩形值缓存", 1, HostGen.V17)]
    public static class G9233
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号(607)，打点见 MaxCornerByDistanceToEdge/CachedCenterCell（Transpiler 替换体，运行时被调用）（Probe.S2SlotsReady 门控）。
        private const int Slot = 606;

        public const string ContractId = "G9233.VC-RH-SKETCH_ROOM_LAYOUT_RESOLVE.spacegen-maxcorner-center.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.SpaceGenUtility::GenerateExtraDamage(Verse.Map,ref Verse.CellRect,Verse.IntRange,ref int,System.Predicate`1<Verse.CellRect>,System.Collections.Generic.List`1<Verse.CellRect>)@0x060078FF"
            + "（1.7 实测：静态方法 mdStatic=True / 返回 void / codeSize 374 / 127 条指令 / 无异常处理区）。"
            + "消除的成本：① rect.Corners.MaxBy((IntVec3 c) => IntVec3Utility.DistanceToEdge(c, map)) 的 C# 迭代器状态机 + 每次调用新建的 Func 委托 + LINQ MaxBy 机制；② 同一矩形上四次重复的 CellRect::get_CenterCell。"
            + "做法：转译器把 MaxBy 管线就地换成手写定长四角循环（元素集合与顺序复刻宿主迭代器，取最大用严格 > 保持并列取首个），把 get_CenterCell 换成以整个 CellRect 值为键的单槽缓存。"
            + "行为严格等价依据：两者都是只读查询；四角集合与顺序逐样例对拍；并列语义一致；空序列抛同型异常；GenerateHole / DoRectEdgeLumps / spaces.Add / RandomInRange / validator 等副作用一律原样。"
            + "安全阀：宿主形态漂移、指令序列不逐字匹配、锚点自校准失败或转译器异常时一律原样返回指令（等于未打补丁）。"
            + "触发条件：太空地图生成期额外损伤洞铺设。";

        private static MethodInfo targetMethod;
        private static MethodInfo maxCornerHelper;
        private static MethodInfo centerHelper;
        private static int mapArgIndex = -1;
        private static int rectArgIndex = -1;
        private static bool resolved;

        // 单次调用内的缓存（按线程隔离）。全部无初始化器：不触碰运行态。
        [ThreadStatic] private static IntVec3[] cornerBuffer;
        [ThreadStatic] private static CellRect centerKey;
        [ThreadStatic] private static IntVec3 centerValue;
        [ThreadStatic] private static bool centerReady;

        // 诊断读数（不参与行为）
        private static long maxCornerSites;
        private static long centerSites;
        private static long centerHits;
        private static long centerMisses;
        private static long invocations;
        private static long guardedFallbacks;
        private static string lastMatchFailure;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open
            try
            {
                targetMethod = AccessTools.Method(typeof(SpaceGenUtility), "GenerateExtraDamage",
                    new Type[]
                    {
                        typeof(Map), typeof(CellRect).MakeByRefType(), typeof(IntRange), typeof(int).MakeByRefType(),
                        typeof(Predicate<CellRect>), typeof(List<CellRect>)
                    }, null);
                maxCornerHelper = AccessTools.Method(typeof(G9233), "MaxCornerByDistanceToEdge",
                    new Type[] { typeof(CellRect), typeof(Map) }, null);
                centerHelper = AccessTools.Method(typeof(G9233), "CachedCenterCell",
                    new Type[] { typeof(CellRect).MakeByRefType() }, null);
                if (targetMethod != null)
                {
                    ParameterInfo[] ps = targetMethod.GetParameters();
                    for (int i = 0; i < ps.Length; i++)
                    {
                        int ilIndex = i + (targetMethod.IsStatic ? 0 : 1);
                        if (ps[i].ParameterType == typeof(Map) && mapArgIndex < 0) mapArgIndex = ilIndex;
                        if (ps[i].ParameterType == typeof(CellRect).MakeByRefType() && rectArgIndex < 0) rectArgIndex = ilIndex;
                    }
                }
            }
            catch (Exception)
            {
                targetMethod = null;
                maxCornerHelper = null;
                centerHelper = null;
                mapArgIndex = -1;
                rectArgIndex = -1;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态①：显式 Install(Harmony) 手动逐靶挂载（Core 分派优先走它）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo trans = AccessTools.Method(typeof(G9233), "Transpiler", null, null);
            if (trans == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(trans));
        }

        // 框架卸载/重置时清空；键是完整矩形值，故正常运行无需任何失效点。
        public static void Clear()
        {
            centerReady = false;
            centerKey = default(CellRect);
            centerValue = default(IntVec3);
        }

        // ---- 四角枚举的唯一实现：顺序与门控逐字复刻宿主 <get_Corners>d__19::MoveNext ----
        private static int EmitCorners(CellRect rect, IntVec3[] buf)
        {
            if (rect.IsEmpty) return 0; // 宿主迭代器对空矩形一个都不产出
            int n = 0;
            buf[n++] = new IntVec3(rect.minX, 0, rect.minZ);
            if (rect.Height > 1)
            {
                buf[n++] = new IntVec3(rect.minX, 0, rect.maxZ);
                if (rect.Width > 1) buf[n++] = new IntVec3(rect.maxX, 0, rect.maxZ);
            }
            if (rect.Width > 1) buf[n++] = new IntVec3(rect.maxX, 0, rect.minZ);
            return n;
        }

        private static IntVec3 MaxCornerByDistanceToEdge(CellRect rect, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            invocations++;
            IntVec3[] buf = cornerBuffer;
            if (buf == null) { buf = new IntVec3[4]; cornerBuffer = buf; }
            int n = EmitCorners(rect, buf);
            if (n == 0) throw new InvalidOperationException("Sequence contains no elements."); // 与 MaxBy 空序列同型
            IntVec3 best = buf[0];
            int bestKey = IntVec3Utility.DistanceToEdge(best, map);
            for (int i = 1; i < n; i++)
            {
                IntVec3 c = buf[i];
                int k = IntVec3Utility.DistanceToEdge(c, map);
                if (k > bestKey) { bestKey = k; best = c; } // 严格 >：并列取首个，与 MaxBy 一致
            }
            if (meter) ModuleProbe.Hit(Slot);
            return best;
        }

        // 键 = 整个 CellRect 值 ⇒ 矩形被改写后键必不同、自动重算，无需人工失效点。
        private static IntVec3 CachedCenterCell(ref CellRect rect)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return rect.CenterCell; } // 禁用态：直取，不缓存
            if (centerReady
                && centerKey.minX == rect.minX && centerKey.maxX == rect.maxX
                && centerKey.minZ == rect.minZ && centerKey.maxZ == rect.maxZ)
            {
                centerHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return centerValue;
            }
            centerValue = rect.CenterCell;
            centerKey = rect;
            centerReady = true;
            centerMisses++;
            if (meter) ModuleProbe.Miss(Slot);
            return centerValue;
        }

        private static bool IsLdarg(CodeInstruction ci, int index)
        {
            if (index < 0) return false;
            if (ci.opcode == OpCodes.Ldarg_0) return index == 0;
            if (ci.opcode == OpCodes.Ldarg_1) return index == 1;
            if (ci.opcode == OpCodes.Ldarg_2) return index == 2;
            if (ci.opcode == OpCodes.Ldarg_3) return index == 3;
            if (ci.opcode == OpCodes.Ldarg_S || ci.opcode == OpCodes.Ldarg)
            {
                object o = ci.operand;
                if (o is byte) return (byte)o == index;
                if (o is sbyte) return (sbyte)o == index;
                if (o is int) return (int)o == index;
            }
            return false;
        }

        private static bool IsLdloc(CodeInstruction ci, int index)
        {
            if (ci.opcode == OpCodes.Ldloc_0) return index == 0;
            if (ci.opcode == OpCodes.Ldloc_1) return index == 1;
            if (ci.opcode == OpCodes.Ldloc_2) return index == 2;
            if (ci.opcode == OpCodes.Ldloc_3) return index == 3;
            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc)
            {
                object o = ci.operand;
                if (o is LocalBuilder) return ((LocalBuilder)o).LocalIndex == index;
                if (o is byte) return (byte)o == index;
                if (o is sbyte) return (sbyte)o == index;
                if (o is int) return (int)o == index;
            }
            return false;
        }

        private static CodeInstruction MakeLdarg(int index)
        {
            switch (index)
            {
                case 0: return new CodeInstruction(OpCodes.Ldarg_0);
                case 1: return new CodeInstruction(OpCodes.Ldarg_1);
                case 2: return new CodeInstruction(OpCodes.Ldarg_2);
                case 3: return new CodeInstruction(OpCodes.Ldarg_3);
                default: return new CodeInstruction(OpCodes.Ldarg_S, (byte)index);
            }
        }

        // 形态①（窗口 b..b+4，锚在 get_Corners 上）：
        
        // 判据只认「形状 + 被调者名字 + MaxBy 的泛型实参」，不认运行时可变的身份对象
        // （DeclaringType 引用相等、Func 构造器身份、命名空间字面量）——后者曾让 DryRun 恒 0 命中。
        private static bool TryMatchMaxByWindow(List<CodeInstruction> list, int b)
        {
            lastMatchFailure = null;
            if (b + 4 >= list.Count) { lastMatchFailure = "窗口越界"; return false; }
            MethodInfo maxBy = list[b + 4].operand as MethodInfo;
            if (list[b + 4].opcode != OpCodes.Call || maxBy == null || maxBy.Name != "MaxBy")
            { lastMatchFailure = "第 5 条不是 call MaxBy"; return false; }
            if (b < 1 || !IsLdarg(list[b - 1], rectArgIndex)) { lastMatchFailure = "窗口前一条不是 ldarg(rect)"; return false; }
            MethodInfo corners = list[b].operand as MethodInfo;
            if (corners == null || corners.Name != "get_Corners")
            { lastMatchFailure = "被调者不是 get_Corners：" + (corners == null ? "(null)" : corners.Name); return false; }
            if (!IsLdloc(list[b + 1], 0)) { lastMatchFailure = "闭包引用不是 ldloc.0"; return false; }
            if (list[b + 2].opcode != OpCodes.Ldftn) { lastMatchFailure = "第 3 条不是 ldftn"; return false; }
            if (list[b + 3].opcode != OpCodes.Newobj) { lastMatchFailure = "第 4 条不是 newobj"; return false; }
            if (maxBy.IsGenericMethod && !maxBy.ContainsGenericParameters)
            {
                Type[] ma = maxBy.GetGenericArguments();
                if (ma.Length != 2 || ma[0] != typeof(IntVec3) || ma[1] != typeof(int))
                { lastMatchFailure = "MaxBy 泛型实参不是 <IntVec3,int>"; return false; }
            }
            // 窗口内任何一条带分支标签或异常块边界，就地改写就会破坏控制流 ⇒ 放弃改写。
            for (int j = b; j <= b + 4; j++)
            {
                if (list[j].labels.Count > 0 || list[j].blocks.Count > 0)
                { lastMatchFailure = "窗口内有分支标签/异常块边界"; return false; }
            }
            return true;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                maxCornerSites = 0;
                centerSites = 0;
                lastMatchFailure = null;
                if (maxCornerHelper == null || centerHelper == null) return original;
                List<CodeInstruction> work = new List<CodeInstruction>(original.Count);
                int nMax = 0, nCenter = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (ci.opcode == OpCodes.Call && callee != null && callee.Name == "get_Corners"
                        && TryMatchMaxByWindow(original, i))
                    {
                        
                        
                        
                        
                        //   窗口内无分支目标（TryMatchMaxByWindow 已核），末态同为「栈上 1 个 IntVec3」。
                        work.Add(new CodeInstruction(OpCodes.Ldobj, typeof(CellRect)));
                        work.Add(MakeLdarg(mapArgIndex));
                        work.Add(new CodeInstruction(OpCodes.Call, maxCornerHelper));
                        work.Add(new CodeInstruction(OpCodes.Nop));
                        work.Add(new CodeInstruction(OpCodes.Nop));
                        i += 4;
                        nMax++;
                        continue;
                    }
                    if (ci.opcode == OpCodes.Call && callee != null && callee.Name == "get_CenterCell"
                        && callee.DeclaringType == typeof(CellRect) && i > 0 && IsLdarg(original[i - 1], rectArgIndex))
                    {
                        // 1:1 替换，标签与异常块边界原样转移。
                        CodeInstruction repl = new CodeInstruction(OpCodes.Call, centerHelper);
                        repl.labels.AddRange(ci.labels);
                        repl.blocks.AddRange(ci.blocks);
                        work.Add(repl);
                        nCenter++;
                        continue;
                    }
                    work.Add(ci);
                }
                maxCornerSites = nMax;
                centerSites = nCenter;
                return work;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                maxCornerSites = 0;
                centerSites = 0;
                return original; // Fail-safe：任何异常都交还原指令列表
            }
        }

        // 把真转译器跑在已解码的当前指令上，回读它改写/替换了多少处（不改宿主、不挂补丁）。
        private static bool DryRun(List<S062IlScan.Ins> ins, out int nMax, out int nCenter)
        {
            nMax = 0;
            nCenter = 0;
            try
            {
                List<CodeInstruction> list = new List<CodeInstruction>(ins.Count);
                for (int i = 0; i < ins.Count; i++) list.Add(new CodeInstruction(ins[i].Op, ins[i].Operand));
                List<CodeInstruction> after = new List<CodeInstruction>(Transpiler(list));
                nMax = (int)maxCornerSites;
                nCenter = (int)centerSites;
                return after.Count > 0;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return false;
            }
        }

        // 自校准：手写四角枚举必须与宿主 Corners 迭代器的元素与顺序逐一致。
        private static string VerifyCorners()
        {
            CellRect[] samples = new CellRect[]
            {
                new CellRect(0, 0, 1, 1),
                new CellRect(0, 0, 2, 5),
                new CellRect(-4, 3, 6, 1),
                new CellRect(7, -9, 3, 4),
                new CellRect(0, 0, 0, 0)
            };
            IntVec3[] buf = new IntVec3[4];
            for (int s = 0; s < samples.Length; s++)
            {
                int n = EmitCorners(samples[s], buf);
                int seen = 0;
                foreach (IntVec3 c in samples[s].Corners)
                {
                    if (seen >= n || !c.Equals(buf[seen]))
                        return "G9233 自校准失败：四角枚举与宿主 Corners 不一致（样例 " + s + " 第 " + seen + " 个）";
                    seen++;
                }
                if (seen != n)
                    return "G9233 自校准失败：四角数量不一致（宿主 " + seen + " / 本模块 " + n + "，样例 " + s + "）";
            }
            return null;
        }

        // 自校准：被吞指令窗口内不得有分支目标（DryRun 不带标签，故在此按原始 IL 实算）。
        private static string VerifyNoBranchInto(List<S062IlScan.Ins> ins, byte[] il, int maxByCalls)
        {
            if (maxByCalls <= 0) return "G9233 锚点失败：未找到 MaxBy 调用点";
            for (int k = 0; k < ins.Count; k++)
            {
                MethodInfo callee = ins[k].Operand as MethodInfo;
                if (callee == null || callee.Name != "MaxBy") continue;
                int start = k;
                while (start > 0)
                {
                    MethodInfo prev = ins[start].Operand as MethodInfo;
                    if (prev != null && prev.Name == "get_Corners") break;
                    start--;
                }
                int lo = ins[start].Offset;
                int hi = ins[k].Offset;
                for (int i = 0; i < ins.Count; i++)
                {
                    OperandType ot = ins[i].Op.OperandType;
                    int osize;
                    if (ot == OperandType.ShortInlineBrTarget) osize = 1;
                    else if (ot == OperandType.InlineBrTarget) osize = 4;
                    else continue;
                    int at = ins[i].Offset + ins[i].Op.Size;
                    if (il == null || at + osize > il.Length) return "G9233 锚点失败：分支操作数越界";
                    int delta = osize == 1 ? (int)(sbyte)il[at] : BitConverter.ToInt32(il, at);
                    int target = at + osize + delta;
                    if (target > lo && target <= hi)
                        return "G9233 锚点失败：分支目标 " + target + " 落在被改写的 MaxBy 窗口内";
                }
            }
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9233 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9233 目标方法缺失：SpaceGenUtility::GenerateExtraDamage(Map, ref CellRect, IntRange, ref int, Predicate<CellRect>, List<CellRect>)";
            if (t.DeclaringType != typeof(SpaceGenUtility))
                return "G9233 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9233 目标极性错误：实测 GenerateExtraDamage 为静态方法（mdStatic=True）";
            if (t.ReturnType != typeof(void))
                return "G9233 目标返回类型异常：" + t.ReturnType.FullName + "，实测 void";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 6
                || ps[0].ParameterType != typeof(Map)
                || ps[1].ParameterType != typeof(CellRect).MakeByRefType()
                || ps[2].ParameterType != typeof(IntRange)
                || ps[3].ParameterType != typeof(int).MakeByRefType()
                || ps[4].ParameterType != typeof(Predicate<CellRect>)
                || ps[5].ParameterType != typeof(List<CellRect>))
                return "G9233 目标形参异常：要求 (Map, ref CellRect, IntRange, ref int, Predicate<CellRect>, List<CellRect>)";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9233 目标不在 Assembly-CSharp.dll";
            if (mapArgIndex < 0 || rectArgIndex < 0)
                return "G9233 形参定位失败：map/rect 的 IL 实参序号未解析";
            if (maxCornerHelper == null || centerHelper == null)
                return "G9233 辅助方法解析失败（MaxCornerByDistanceToEdge / CachedCenterCell）";

            
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9233 锚点失败：GenerateExtraDamage 方法体不可解码 " + err;
            int maxByCalls = 0, centerCalls = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodInfo callee = ins[i].Operand as MethodInfo;
                if (callee == null || callee.DeclaringType == null) continue;
                if (callee.Name == "MaxBy" && callee.DeclaringType.Name == "Enumerable") maxByCalls++;
                else if (callee.Name == "get_CenterCell" && callee.DeclaringType == typeof(CellRect)) centerCalls++;
            }
            if (maxByCalls == 0)
                return "G9233 锚点失败：方法体内已无 Enumerable::MaxBy 调用点（成本本体消失，模块等于空转）";
            if (centerCalls == 0)
                return "G9233 锚点失败：方法体内已无 CellRect::get_CenterCell 调用点";
            int nMax, nCenter;
            if (!DryRun(ins, out nMax, out nCenter))
                return "G9233 锚点失败：转译器在当前 IL 上抛异常";
            if (nMax != maxByCalls)
                return "G9233 锚点失败：MaxBy 调用点 " + maxByCalls + " 处，只有 " + nMax + " 处符合可改写形态（形态已漂移；首个不成立判据=" + (lastMatchFailure == null ? "无" : lastMatchFailure) + "）";
            if (nCenter != centerCalls)
                return "G9233 锚点失败：CenterCell 调用点 " + centerCalls + " 处，只替换 " + nCenter + " 处";

            byte[] il = null;
            try
            {
                MethodBody body = t.GetMethodBody();
                if (body != null)
                {
                    if (body.ExceptionHandlingClauses.Count > 0)
                        return "G9233 锚点失败：目标方法出现异常处理区（吞指令改写不再安全）";
                    il = body.GetILAsByteArray();
                }
            }
            catch (Exception)
            {
                il = null;
            }
            string brErr = VerifyNoBranchInto(ins, il, maxByCalls);
            if (brErr != null) return brErr;
            string cornerErr = VerifyCorners();
            if (cornerErr != null) return cornerErr;

            // ── Transpiler 签名 ──
            MethodInfo tr = AccessTools.Method(typeof(G9233), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9233 Transpiler 方法签名异常";
            ParameterInfo[] trp = tr.GetParameters();
            if (trp.Length != 1 || trp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9233 Transpiler 形参异常：必须接收指令流";

            // ── 负对照：伪造方法名必须解析不到 ──
            if (AccessTools.Method(typeof(SpaceGenUtility), "GenerateExtraDamage_G9233_FABRICATED",
                    new Type[]
                    {
                        typeof(Map), typeof(CellRect).MakeByRefType(), typeof(IntRange), typeof(int).MakeByRefType(),
                        typeof(Predicate<CellRect>), typeof(List<CellRect>)
                    }, null) != null)
                return "G9233 负对照失败：伪造方法名被解析到";

            return null;
        }

        public static string Report()
        {
            return "G9233 maxCornerSites=" + maxCornerSites + " centerSites=" + centerSites
                + " centerHits=" + centerHits + " centerMisses=" + centerMisses
                + " invocations=" + invocations + " fallbacks=" + guardedFallbacks
                + " targets=" + Targets().Length;
        }
    }
}