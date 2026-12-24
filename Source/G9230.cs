using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // ── G9230 · 房间边缘填充的 EdgeCellsCount 求和去 LINQ 化 ─────────────────────
    // 靶：RimWorld.RoomGenUtility::FillAroundEdges(ThingDef, FloatRange, IntRange,
    //     LayoutRoom, Map, Func<IntVec3,Rot4,CellRect,bool>, List<Thing>, int, int,
    //     ThingDef, bool, RotationDirection, Func<IntVec3,Rot4,Map,Thing>, Faction)
    
    //
    
    //   ① 选择器本体不是 r => r.Width，而是缓存委托指向的
    //      <FillAroundEdges>b__7_0：r => r.ContractedBy(1).EdgeCellsCount（纯算术、无 RNG）。
    //      本模块透传原委托求和，绝不按 Width 手写，边距语义逐字不变。
    
    
    //      COLD_BOOT 低频、单调用方，收益只述机制、不承诺数值。
    //   ④ 选择器委托已由编译器缓存为 <>c 的 <>9__7_0 单例，不存在可消的逐调用委托分配。
    //
    // ★ 为什么不是 Prefix：Enumerable.Sum 调用在方法体内部的直线代码上，Prefix 改不了；
    //   整体复刻 14 参方法又会复制 RNG 与递归调用面。故用 Transpiler 只做单指令原地改写：
    
    //   SumEdgeCounts(List<CellRect>, Func<CellRect,int>)，opcode 与指令对象不变，
    //   跳转标签随对象保留，栈形（入 [rects, selector]、出 [int]）与原 Sum 完全一致。
    // ★ 为什么锚要叠 13 指令全序：Sum<CellRect>、Func<CellRect,int> ctor、LayoutRoom.rects
    //   任一单成分在全程序集都命中多处（实测 15/24/113 方法），单独作锚必误伤。
    //   全序另叠字段类型与选择器签名核验，且「恰 1 处」由方法体现场计数推导（自校准），
    //   不硬编码历史指令计数；锚不唯一或任一成分不符即原样放回，一行不改。
    // ★ 等价边界（镜像 Enumerable.Sum<int> 语义，缺一即不等价）：
    //   rects 为 null 先抛 ArgumentNullException("source")；selector 为 null 抛
    //   ArgumentNullException("selector")；累加 checked、溢出抛 OverflowException。
    //   选择器在求和期间若改动列表属不可达场景（选择器纯算术、本方法主线程 COLD_BOOT）：
    //   原枚举路径会抛集合修改类异常、索引循环可能读到新元素，此差异已在残留风险声明中记录。
    // ★ RNG 与时序：辅助仅做 Count/get_Item 与原选择器调用，不耗 RNG；RandomInRange、
    //   RoundToInt、Max 与递归 int 重载调用的位置和顺序一字未动。
    [LeanModule("G9230", "房间边缘填充计数求和优化", 3, HostGen.V17), HarmonyPatch]
    public static class G9230
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=manifest行号(605)，打点见 SumEdgeCounts（Transpiler 替换体，运行时被调用）；无 Miss 分支（NA miss）（Probe.S2SlotsReady 门控）。
        private const int Slot = 604;
        public const string ContractId = "G9230.VC-RH-SKETCH_ROOM_LAYOUT_RESOLVE.fillaroundedges-sum.v1";
        public const string ContractDescription =
            "RoomGenUtility.FillAroundEdges 内 IL 的 Enumerable.Sum<CellRect>(room.rects, selector) 改为 List 索引循环 checked 求和，selector 仍为原缓存委托本体（ContractedBy(1).EdgeCellsCount），Rand 调用次数与顺序不变（Sum 不耗 RNG、辅助不耗 RNG），后续 RandomInRange/RoundToInt/Max 与递归 int 重载调用原样执行；锚点不唯一或任何异常时原样放回指令。";

        private static MethodInfo targetMethod;
        private static MethodInfo sumHelper;
        private static FieldInfo rectsField;
        private static bool resolved;
        private static int hits;
        private static int rewrites;
        private static int fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(RoomGenUtility), "FillAroundEdges", new Type[] {
                    typeof(ThingDef), typeof(FloatRange), typeof(IntRange), typeof(LayoutRoom), typeof(Map),
                    typeof(Func<IntVec3, Rot4, CellRect, bool>), typeof(List<Thing>), typeof(int), typeof(int),
                    typeof(ThingDef), typeof(bool), typeof(RotationDirection),
                    typeof(Func<IntVec3, Rot4, Map, Thing>), typeof(Faction) });
                rectsField = AccessTools.Field(typeof(LayoutRoom), "rects");
                sumHelper = AccessTools.Method(typeof(G9230), "SumEdgeCounts", new Type[] {
                    typeof(List<CellRect>), typeof(Func<CellRect, int>) });
            }
            catch (Exception)
            { targetMethod = null; rectsField = null; sumHelper = null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9230 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9230 目标方法缺失";
            if (!targetMethod.IsStatic) return "G9230 目标方法不再是静态";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G9230 返回类型不符";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 14) return "G9230 参量已变：" + ps.Length;
            // 14 参类型序列按 ExactKey 逐位核（自校准形态，不按参数名假定）。
            Type[] expected = new Type[] {
                typeof(ThingDef), typeof(FloatRange), typeof(IntRange), typeof(LayoutRoom), typeof(Map),
                typeof(Func<IntVec3, Rot4, CellRect, bool>), typeof(List<Thing>), typeof(int), typeof(int),
                typeof(ThingDef), typeof(bool), typeof(RotationDirection),
                typeof(Func<IntVec3, Rot4, Map, Thing>), typeof(Faction) };
            for (int i = 0; i < expected.Length; i++)
            {
                if (ps[i].ParameterType != expected[i])
                    return "G9230 第" + (i + 1) + "参类型不符";
            }
            if (rectsField == null || rectsField.IsStatic || rectsField.FieldType != typeof(List<CellRect>)
                || rectsField.DeclaringType != typeof(LayoutRoom))
                return "G9230 LayoutRoom.rects 极性或类型不符";
            if (sumHelper == null || !sumHelper.IsStatic || sumHelper.ReturnType != typeof(int))
                return "G9230 SumEdgeCounts 签名异常";
            MethodInfo tr = typeof(G9230).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (tr == null || !typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9230 Transpiler 签名异常";
            int codeSize; string norm, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9230 目标 IL 读取失败：" + err;
            if (codeSize <= 0 || string.IsNullOrEmpty(norm)) return "G9230 IL 指纹空";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9230 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9230 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;
            List<CodeInstruction> list = OriginalInstructions();
            if (list == null) return "G9230 取不到原始指令视图";
            int sumIdx;
            if (!Scan(list, out sumIdx)) return "G9230 锚点不成立（Sum<CellRect> 全序须恰 1 处）";
            return null;
        }

        private static List<CodeInstruction> OriginalInstructions()
        {
            try
            {
                DynamicMethod dm = new DynamicMethod("G9230_IL", typeof(void), Type.EmptyTypes);
                return PatchProcessor.GetOriginalInstructions(targetMethod, dm.GetILGenerator());
            }
            catch (Exception) { return null; }
        }

        private static bool IsSumCellRect(CodeInstruction c)
        {
            if (c.opcode != OpCodes.Call) return false;
            MethodInfo m = c.operand as MethodInfo;
            if (m == null || m.Name != "Sum" || m.DeclaringType != typeof(System.Linq.Enumerable)) return false;
            return m.IsGenericMethod && m.GetGenericArguments().Length == 1
                && m.GetGenericArguments()[0] == typeof(CellRect);
        }

        // 窄判别式：字段名在不同编译器 <>c 类上同名共存，再叠字段类型才不误配。
        private static bool IsSelectorField(CodeInstruction c)
        {
            FieldInfo f = c.operand as FieldInfo;
            return f != null && f.Name == "<>9__7_0" && f.DeclaringType != null
                && f.DeclaringType.Name == "<>c" && f.FieldType == typeof(Func<CellRect, int>);
        }

        private static bool IsDisplayClassField(CodeInstruction c)
        {
            FieldInfo f = c.operand as FieldInfo;
            return f != null && f.Name == "<>9" && f.DeclaringType != null
                && f.DeclaringType.Name == "<>c" && f.FieldType == f.DeclaringType;
        }

        private static bool IsRectsField(CodeInstruction c)
        {
            FieldInfo f = c.operand as FieldInfo;
            return f != null && f.Name == "rects" && f.DeclaringType == typeof(LayoutRoom)
                && f.FieldType == typeof(List<CellRect>);
        }

        // 选择器本体签名：<>c 的实例方法 <FillAroundEdges>b__7_0(CellRect) -> int。
        private static bool IsSelectorBody(CodeInstruction c)
        {
            MethodInfo bf = c.operand as MethodInfo;
            if (bf == null || bf.Name != "<FillAroundEdges>b__7_0") return false;
            if (bf.IsStatic || bf.ReturnType != typeof(int)) return false;
            if (bf.DeclaringType == null || bf.DeclaringType.Name != "<>c") return false;
            ParameterInfo[] bp = bf.GetParameters();
            return bp.Length == 1 && bp[0].ParameterType == typeof(CellRect);
        }

        private static bool Scan(List<CodeInstruction> list, out int sumIdx)
        {
            sumIdx = -1;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (!IsSumCellRect(list[i])) continue;
                // 方法体内 Sum<CellRect> 调用必须恰 1 处，第二个出现即锚失效（现场计数自校准）。
                if (sumIdx >= 0) return false;
                if (i < 11 || i + 1 >= list.Count) return false;
                if (list[i - 11].opcode != OpCodes.Ldarg_3) return false;
                if (list[i - 10].opcode != OpCodes.Ldfld || !IsRectsField(list[i - 10])) return false;
                if (list[i - 9].opcode != OpCodes.Ldsfld || !IsSelectorField(list[i - 9])) return false;
                if (list[i - 8].opcode != OpCodes.Dup) return false;
                if (list[i - 7].opcode != OpCodes.Brtrue_S && list[i - 7].opcode != OpCodes.Brtrue) return false;
                if (list[i - 6].opcode != OpCodes.Pop) return false;
                if (list[i - 5].opcode != OpCodes.Ldsfld || !IsDisplayClassField(list[i - 5])) return false;
                if (list[i - 4].opcode != OpCodes.Ldftn || !IsSelectorBody(list[i - 4])) return false;
                if (list[i - 3].opcode != OpCodes.Newobj) return false;
                ConstructorInfo ctor = list[i - 3].operand as ConstructorInfo;
                if (ctor == null || ctor.DeclaringType != typeof(Func<CellRect, int>)) return false;
                Type[] ga = ctor.DeclaringType.GetGenericArguments();
                if (ga.Length != 2 || ga[0] != typeof(CellRect) || ga[1] != typeof(int)) return false;
                if (list[i - 2].opcode != OpCodes.Dup) return false;
                if (list[i - 1].opcode != OpCodes.Stsfld || !IsSelectorField(list[i - 1])) return false;
                if (list[i + 1].opcode != OpCodes.Conv_R4) return false;
                sumIdx = i;
            }
            return sumIdx >= 0;
        }

        // 镜像 Enumerable.Sum<int> 语义：null 检查顺序、checked 累加、逐元素调用原选择器。
        // rects 入栈形为 List<CellRect>，与原 Sum 期望的 IEnumerable<CellRect> 同值，出栈 int 不变。
        public static int SumEdgeCounts(List<CellRect> rects, Func<CellRect, int> selector)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (rects == null) throw new ArgumentNullException("source");
            if (selector == null) throw new ArgumentNullException("selector");
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return System.Linq.Enumerable.Sum(rects, selector); }
            hits++;
            int sum = 0;
            for (int i = 0; i < rects.Count; i++) sum = checked(sum + selector(rects[i]));
            if (meter) ModuleProbe.Hit(Slot);
            return sum;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = null;
            try
            {
                list = IL.Copy(instructions);
                Resolve();
                if (sumHelper == null) { fallbacks++; return list; }
                int sumIdx;
                if (!Scan(list, out sumIdx)) { fallbacks++; return list; }
                list[sumIdx].operand = sumHelper;
                rewrites++;
                return list;
            }
            catch (Exception e)
            {
                fallbacks++;
                try { Gate.Block(State, "G9230.Transpiler/" + Gate.Desc(e)); } catch (Exception) { }
                if (list == null) return instructions;
                return list;
            }
        }

        public static string Report()
        { return "G9230 hits=" + hits + " rewrites=" + rewrites + " fallbacks=" + fallbacks; }
    }
}
