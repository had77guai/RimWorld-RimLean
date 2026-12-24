// G9215 · RimWorld.BaseGen.SymbolResolver_SleepingMechanoids::Resolve(ResolveParams)
// 定位四元组：Assembly-CSharp｜RimWorld.BaseGen.SymbolResolver_SleepingMechanoids.Resolve(ResolveParams)
//   ｜G9215.Transpiler｜宿主代际闸由 Gate.HostGeneration 统一把守（本模块不硬编码宿主哈希）
//








//   实测 validator 形参类型是 Predicate<IntVec3>（不是 Func<IntVec3,bool>），匹配按真实类型。
//
// 等价性：外层委托本身已被原版缓存在显示类字段里，真正的每轮分配发生在被调用的 lambda 内部
//   （它每次执行都为 Any 再造一个捕获 c 的闭包）。本模块把整个 validator 换成常驻静态谓词，
//   其循环体与原 lambda 逐字等价：for i in 0..used.Count-1 若 used[i].Contains(c) 返回 false。
//   usedRects 只把「引用」放进线程静态栈槽，**内容每次调用现读**，不做任何展开缓存
//   （GetOrGenerateVar 返回 map 级共享容器，展开缓存可能陈旧；现读则无此风险）。
//   栈槽在 TryFindRandomCellNear 返回后立刻弹出并置空。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.BaseGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9215", "休眠机械体落位去闭包", 1, HostGen.V17), HarmonyPatch]
    public static class G9215
    {
        public static ModuleState State;

        public const string ContractId = "G9215.BaseGen.SleepingMechanoids.v1";

        public const string ContractDescription = "改什么：休眠机械体落位时，给随机找格子传的那个校验委托，每次执行都会为内部的矩形集合查询再造一个捕获当前格子的闭包。本模块把它换成常驻的静态谓词，判定逻辑与遍历顺序一字不动。\n好处：每个候选格子少建一个闭包与一个显示类，减轻托管堆分配与回收压力。收益很小且未实测，不承诺任何百分比或秒数。\n代价：多一个常驻委托与一个线程静态栈槽；栈槽每次用完立即清空，不留集合引用。\n安全网：锚点结构与分支落点必须现场自校准通过，否则原样放回指令、一行不改；任何异常也原样放回。已占用矩形集合只传引用、内容每次现读，不做展开缓存，因此不存在陈旧风险。";

        // 常驻谓词：替换原版缓存的 lambda。
        private static readonly Predicate<IntVec3> CellPredicate = CellNotInUsedRects;

        // 线程静态栈槽：只承载 usedRects 的引用，内容不缓存。Push/Pop 成对，Pop 立刻置空。
        [ThreadStatic] private static List<CellRect>[] rectStack;
        [ThreadStatic] private static int rectDepth;

        private static MethodInfo targetMethod;
        private static FieldInfo cellPredicateField;
        private static MethodInfo pushMethod;
        private static MethodInfo popMethod;
        private static bool resolved;

        private static long predicateCalls;
        private static long rewrites;
        private static long guardedFallbacks;
        // 探针槽位：Slot=712（manifest 行号），真实分支见转译织入的常驻谓词 CellNotInUsedRects（结构性无 fallback）。
        private const int Slot = 712;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(SymbolResolver_SleepingMechanoids), "Resolve", new[] { typeof(ResolveParams) });
            cellPredicateField = AccessTools.Field(typeof(G9215), "CellPredicate");
            pushMethod = AccessTools.Method(typeof(G9215), "PushUsedRects");
            popMethod = AccessTools.Method(typeof(G9215), "PopUsedRects");
        }

        public static void Bind(ModuleState state) { State = state; }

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
            if (Gate.HostGeneration != HostGen.V17)
                return "G9215 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9215 目标方法 SymbolResolver_SleepingMechanoids::Resolve(ResolveParams) 缺失";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.IsStatic || mi.ReturnType != typeof(void))
                return "G9215 目标方法形态不符：应为返回 void 的实例方法";
            if (cellPredicateField == null || !cellPredicateField.IsStatic)
                return "G9215 常驻谓词字段缺失或非静态";
            if (cellPredicateField.FieldType != typeof(Predicate<IntVec3>))
                return "G9215 常驻谓词字段类型与 Predicate<IntVec3> 不符";
            if (CellPredicate == null)
                return "G9215 常驻谓词未初始化";
            if (pushMethod == null || popMethod == null)
                return "G9215 栈槽方法解析失败";
            if (typeof(G9215).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
                return "G9215 Transpiler 方法签名异常";

            // 锚点自校准：期望值全部从方法体本身现场推导，不硬编码历史计数。
            List<CodeInstruction> list = OriginalInstructions();
            if (list == null)
                return "G9215 取不到宿主原始指令视图";
            int newobjIdx, cacheFldIdx, tryIdx;
            if (!Scan(list, out newobjIdx, out cacheFldIdx, out tryIdx))
                return "G9215 锚点不成立：委托构造=" + newobjIdx + " 缓存字段=" + cacheFldIdx + " 取格调用=" + tryIdx + "（各要求恰 1 处且分支落点吻合）";
            MethodInfo lambda = list[newobjIdx - 1].operand as MethodInfo;
            if (lambda == null || lambda.DeclaringType == null)
                return "G9215 validator 方法解析失败";
            ParameterInfo[] ps = lambda.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3) || lambda.ReturnType != typeof(bool))
                return "G9215 validator 签名与 Predicate<IntVec3> 不符";
            FieldInfo cacheField = list[cacheFldIdx].operand as FieldInfo;
            if (cacheField == null || cacheField.IsStatic || cacheField.DeclaringType != lambda.DeclaringType)
                return "G9215 缓存字段形态不符（须为 validator 所在显示类的实例字段）";
            return null;
        }

        private static List<CodeInstruction> OriginalInstructions()
        {
            try
            {
                DynamicMethod dm = new DynamicMethod("G9215_IL", typeof(void), Type.EmptyTypes);
                return PatchProcessor.GetOriginalInstructions(targetMethod, dm.GetILGenerator());
            }
            catch (Exception) { return null; }
        }

        // 在方法体里定位 validator 的构造段、它的缓存字段、以及唯一的 TryFindRandomCellNear 调用。
        private static bool Scan(List<CodeInstruction> list, out int newobjIdx, out int cacheFldIdx, out int tryIdx)
        {
            newobjIdx = -1;
            cacheFldIdx = -1;
            tryIdx = -1;
            if (list == null) return false;
            int n = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode == OpCodes.Newobj
                    && list[i].operand is ConstructorInfo ctor
                    && ctor.DeclaringType == typeof(Predicate<IntVec3>))
                {
                    if (n >= 0) return false;   // 必须唯一
                    n = i;
                }
            }
            if (n < 1 || n + 4 >= list.Count) return false;
            if (list[n - 1].opcode != OpCodes.Ldftn || !(list[n - 1].operand is MethodInfo)) return false;
            if (list[n + 1].opcode != OpCodes.Dup) return false;
            if (!IsStloc(list[n + 2].opcode)) return false;
            if (list[n + 3].opcode != OpCodes.Stfld) return false;
            if (!IsLdloc(list[n + 4].opcode)) return false;

            // 向上找缓存字段：与 validator 同一显示类的实例字段
            int p = -1;
            MethodInfo lambda = (MethodInfo)list[n - 1].operand;
            for (int i = n - 1; i >= 0; i--)
            {
                if (list[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = list[i].operand as FieldInfo;
                if (fi != null && fi.DeclaringType == lambda.DeclaringType) { p = i; break; }
            }
            if (p < 1 || p + 3 >= list.Count) return false;
            if (list[p + 1].opcode != OpCodes.Dup) return false;
            if (list[p + 2].opcode != OpCodes.Brtrue && list[p + 2].opcode != OpCodes.Brtrue_S) return false;
            if (list[p + 3].opcode != OpCodes.Pop) return false;
            // 分支落点必须正好是构造段之后的第一条指令（自校准：由方法体现场推导）
            if (BranchTargetIndex(list, p + 2) != n + 5) return false;

            // 唯一的 TryFindRandomCellNear 调用
            int t = -1, cnt = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode != OpCodes.Call && list[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = list[i].operand as MethodBase;
                if (mb == null || mb.Name != "TryFindRandomCellNear") continue;
                cnt++;
                t = i;
            }
            if (cnt != 1 || t < n) return false;

            // 两个字段访问必须落在同一个局部（即同一个显示类实例）上
            int lp = PrevLdloc(list, p);
            int lu = PrevLdloc(list, StfldIndex(list, "usedRects"));
            if (lp < 0 || lu < 0) return false;
            if (list[lp].opcode != list[lu].opcode || !Equals(list[lp].operand, list[lu].operand)) return false;

            newobjIdx = n;
            cacheFldIdx = p;
            tryIdx = t;
            return true;
        }

        private static int StfldIndex(List<CodeInstruction> list, string fieldName)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode != OpCodes.Stfld) continue;
                FieldInfo f = list[i].operand as FieldInfo;
                if (f != null && f.Name == fieldName) return i;
            }
            return -1;
        }

        private static int PrevLdloc(List<CodeInstruction> list, int from)
        {
            for (int i = from - 1; i >= 0; i--)
                if (IsLdloc(list[i].opcode)) return i;
            return -1;
        }

        private static int BranchTargetIndex(List<CodeInstruction> list, int branchIdx)
        {
            Label label;
            if (!(list[branchIdx].operand is Label)) return -1;
            label = (Label)list[branchIdx].operand;
            for (int i = 0; i < list.Count; i++)
                if (list[i].labels != null && list[i].labels.Contains(label)) return i;
            return -1;
        }

        private static bool IsLdloc(OpCode op)
        {
            return op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3
                || op == OpCodes.Ldloc_S || op == OpCodes.Ldloc;
        }

        private static bool IsStloc(OpCode op)
        {
            return op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1 || op == OpCodes.Stloc_2 || op == OpCodes.Stloc_3
                || op == OpCodes.Stloc_S || op == OpCodes.Stloc;
        }

        private static bool Apply(List<CodeInstruction> list, int newobjIdx, int cacheFldIdx, int tryIdx)
        {
            FieldInfo cacheField = list[cacheFldIdx].operand as FieldInfo;
            if (cacheField == null || cacheField.IsStatic) return false;
            FieldInfo used = null;
            int usedCount = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode != OpCodes.Stfld) continue;
                FieldInfo uf = list[i].operand as FieldInfo;
                if (uf == null || uf.Name != "usedRects") continue;
                used = uf;
                usedCount++;
            }
            if (usedCount != 1 || used == null) return false;
            if (used.IsStatic || used.FieldType != typeof(List<CellRect>)) return false;
            if (used.DeclaringType != cacheField.DeclaringType) return false;
            if (cellPredicateField == null || pushMethod == null || popMethod == null) return false;

            // 原位改：缓存字段读取 -> 常驻谓词；构造段整段 NOP（保留各自的标签）
            list[cacheFldIdx].opcode = OpCodes.Ldsfld;
            list[cacheFldIdx].operand = cellPredicateField;
            for (int i = cacheFldIdx + 1; i <= newobjIdx + 4; i++) Nop(list[i]);

            // 插入（高索引先插，低索引后插，互不干扰）
            list.Insert(tryIdx + 1, new CodeInstruction(OpCodes.Call, popMethod));
            list.Insert(cacheFldIdx, new CodeInstruction(OpCodes.Ldfld, used));
            list.Insert(cacheFldIdx + 1, new CodeInstruction(OpCodes.Call, pushMethod));
            return true;
        }

        private static void Nop(CodeInstruction c)
        {
            c.opcode = OpCodes.Nop;
            c.operand = null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 留未改快照，改写只动工作副本；任何失败一律返回快照，禁回半改写流。
            List<CodeInstruction> snapshot = null;
            List<CodeInstruction> list = null;
            try
            {
                snapshot = IL.Copy(instructions);
                list = IL.Copy(snapshot);
                Resolve();
                int newobjIdx, cacheFldIdx, tryIdx;
                if (!Scan(list, out newobjIdx, out cacheFldIdx, out tryIdx))
                {
                    guardedFallbacks++;
                    return snapshot;
                }
                if (!Apply(list, newobjIdx, cacheFldIdx, tryIdx))
                {
                    guardedFallbacks++;
                    return snapshot;
                }
                rewrites++;
                return list;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                try { Gate.Block(State, "G9215.Transpiler/" + Gate.Desc(e)); } catch (Exception) { }
                if (snapshot != null) return snapshot;
                return instructions;
            }
        }

        private static void PushUsedRects(List<CellRect> rects)
        {
            if (rectStack == null) rectStack = new List<CellRect>[4];
            else if (rectDepth == rectStack.Length) Array.Resize(ref rectStack, rectDepth * 2);
            rectStack[rectDepth++] = rects;
        }

        private static void PopUsedRects()
        {
            if (rectDepth <= 0) return;
            rectDepth--;
            rectStack[rectDepth] = null;
        }

        // 与原版 lambda 逐字等价：!(usedRects.Any(r => r.Contains(c)))。
        // 集合内容每次现读（不展开缓存），故 map 级共享容器在其间被改写也不会读到陈旧值。
        private static bool CellNotInUsedRects(IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            predicateCalls++;
            int depth = rectDepth;
            if (depth <= 0) return true;   // 构造上不可达：PushUsedRects 必在谓词被调用之前执行
            List<CellRect> used = rectStack[depth - 1];
            if (used == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            for (int i = 0; i < used.Count; i++)
                if (used[i].Contains(c)) { if (meter) ModuleProbe.Hit(Slot); return false; }
            if (meter) ModuleProbe.Hit(Slot);
            return true;
        }

        public static void Clear()
        {
            predicateCalls = 0;
            rewrites = 0;
            guardedFallbacks = 0;
            rectStack = null;
            rectDepth = 0;
        }

        public static string Report()
        {
            return "G9215 predicate-calls=" + predicateCalls + " rewrites=" + rewrites + " fallbacks=" + guardedFallbacks;
        }
    }
}
