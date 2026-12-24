// G9214 · RimWorld.BaseGen.SymbolResolver_RandomMechanoidGroup::Resolve(ResolveParams)
// 四元组回退列：Assembly-CSharp｜RimWorld.BaseGen.SymbolResolver_RandomMechanoidGroup.Resolve(ResolveParams)
//   ｜G9214.Transpiler｜宿主代际闸由 Gate.HostGeneration 统一把守（本模块不硬编码宿主哈希）
//


//   锚点①（循环内方法组委托，每轮循环新建一个）：


//   锚点②（捕获 map 的闭包，每次 Resolve 新建一个委托）：


//
// 等价性：只替换「谓词对象怎么来」，不替换任何 LINQ 算子、也不替换任何随机数消费点。
//   锚点① 换成同一方法组的常驻委托（目标方法逐字相同）。
//   锚点② 换成常驻静态谓词，它从线程静态栈槽取 map，栈槽里的值就是原先被闭包捕获的那个 map 字段值。
//   栈槽在 TryRandomElement 返回后立刻弹出并置空，不留地图引用。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.BaseGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9214", "机械体集群生成去闭包", 1, HostGen.V17), HarmonyPatch]
    public static class G9214
    {
        public static ModuleState State;

        public const string ContractId = "G9214.BaseGen.RandomMechanoidGroup.v1";

        public const string ContractDescription = "改什么：机械体集群解析器每轮挑机械体种类时，都为同一个过滤方法临时造一个委托；按地图不可通行过滤格子时，又临时造一个闭包。本模块把这两处换成常驻的静态谓词，过滤与随机抽取的调用顺序一字不动。\n好处：每次生成少建若干短命对象，减轻托管堆分配与回收压力。收益很小且未实测，不承诺任何百分比或秒数。\n代价：多两个常驻委托与一个线程静态栈槽；栈槽每次用完立即清空，不留地图引用。\n安全网：锚点必须各恰好命中 1 处，否则原样放回指令、一行不改；任何异常也原样放回。原版的随机数消耗点与消耗顺序完全不变。";

        // 常驻谓词：锚点①复用同一个方法组，锚点②走本类静态方法。
        private static Func<PawnKindDef, bool> MechKindPredicate;
        private static readonly Func<IntVec3, bool> MapPredicate = NotImpassable;

        // 线程静态栈槽：承载原先被闭包捕获的 map。Push/Pop 成对，Pop 立刻置空引用。
        [ThreadStatic] private static Map[] mapStack;
        [ThreadStatic] private static int mapDepth;

        private static MethodInfo targetMethod;
        private static MethodInfo mechKindSuitable;
        private static FieldInfo mechKindPredicateField;
        private static MethodInfo pushMapMethod;
        private static MethodInfo popMapMethod;
        private static bool resolved;

        private static long predicateCalls;
        private static long rewrites;
        private static long guardedFallbacks;
        // ★ 探针槽位：Slot=模块清单行号(712)，实际分支位于转译织入的常驻谓词 NotImpassable（不存在未命中/回退形态）。
        private const int Slot = 711;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(SymbolResolver_RandomMechanoidGroup), "Resolve", new[] { typeof(ResolveParams) });
            mechKindSuitable = AccessTools.Method(typeof(MechClusterGenerator), "MechKindSuitableForCluster", new[] { typeof(PawnKindDef) });
            if (mechKindSuitable != null)
            {
                try { MechKindPredicate = (Func<PawnKindDef, bool>)Delegate.CreateDelegate(typeof(Func<PawnKindDef, bool>), mechKindSuitable); }
                catch (Exception e) { Probe.ReportException(Slot, "G9214", e); MechKindPredicate = null; }   // 宿主方法缺失时不抛 TypeInitialization，交 Validate 硬拦
            }
            mechKindPredicateField = AccessTools.Field(typeof(G9214), "MechKindPredicate");
            pushMapMethod = AccessTools.Method(typeof(G9214), "PushMap");
            popMapMethod = AccessTools.Method(typeof(G9214), "PopMap");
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
                return "G9214 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9214 目标方法 SymbolResolver_RandomMechanoidGroup::Resolve(ResolveParams) 缺失";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.IsStatic || mi.ReturnType != typeof(void))
                return "G9214 目标方法形态不符：应为返回 void 的实例方法";
            if (mechKindSuitable == null)
                return "G9214 MechClusterGenerator.MechKindSuitableForCluster(PawnKindDef) 缺失";
            if (!mechKindSuitable.IsStatic)
                return "G9214 MechKindSuitableForCluster 应为静态方法";
            if (mechKindPredicateField == null || !mechKindPredicateField.IsStatic)
                return "G9214 常驻谓词字段缺失或非静态";
            if (MechKindPredicate == null || MapPredicate == null)
                return "G9214 常驻谓词未初始化";
            if (pushMapMethod == null || popMapMethod == null)
                return "G9214 栈槽方法解析失败";
            if (typeof(G9214).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
                return "G9214 Transpiler 方法签名异常";

            // 锚点自校准：期望值全部从方法体本身现场推导，不硬编码历史计数。
            List<CodeInstruction> list = OriginalInstructions();
            if (list == null)
                return "G9214 取不到宿主原始指令视图";
            int predicateIdx, closureIdx, callIdx;
            if (!Scan(list, out predicateIdx, out closureIdx, out callIdx))
                return "G9214 锚点不成立：谓词段=" + predicateIdx + " 闭包段=" + closureIdx + " 取值调用=" + callIdx + "（各要求恰 1 处）";
            MethodInfo lambda = list[closureIdx].operand as MethodInfo;
            if (lambda == null || lambda.DeclaringType == null)
                return "G9214 闭包方法解析失败";
            ParameterInfo[] ps = lambda.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3) || lambda.ReturnType != typeof(bool))
                return "G9214 闭包签名与 Func<IntVec3,bool> 不符";
            FieldInfo map = AccessTools.Field(lambda.DeclaringType, "map");
            if (map == null)
                return "G9214 闭包 map 字段缺失";
            if (map.IsStatic || map.FieldType != typeof(Map))
                return "G9214 闭包 map 字段形态不符（须为 Map 实例字段）";
            return null;
        }

        private static List<CodeInstruction> OriginalInstructions()
        {
            try
            {
                DynamicMethod dm = new DynamicMethod("G9214_IL", typeof(void), Type.EmptyTypes);
                return PatchProcessor.GetOriginalInstructions(targetMethod, dm.GetILGenerator());
            }
            catch (Exception) { return null; }
        }

        // 在方法体里定位两个锚点与唯一的 TryRandomElement 取值点。
        private static bool Scan(List<CodeInstruction> list, out int predicateIdx, out int closureIdx, out int callIdx)
        {
            predicateIdx = -1;
            closureIdx = -1;
            callIdx = -1;
            if (list == null) return false;
            for (int i = 0; i + 2 < list.Count; i++)
            {
                if (predicateIdx < 0
                    && list[i].opcode == OpCodes.Ldnull
                    && list[i + 1].opcode == OpCodes.Ldftn && Equals(list[i + 1].operand, mechKindSuitable)
                    && list[i + 2].opcode == OpCodes.Newobj
                    && list[i + 2].operand is ConstructorInfo ctor
                    && ctor.DeclaringType == typeof(Func<PawnKindDef, bool>))
                    predicateIdx = i;
                if (closureIdx < 0
                    && list[i + 1].opcode == OpCodes.Ldftn
                    && list[i + 1].operand is MethodInfo lambda
                    && lambda.DeclaringType != null && lambda.DeclaringType.IsNested
                    && list[i + 2].opcode == OpCodes.Newobj
                    && list[i + 2].operand is ConstructorInfo ctor2
                    && ctor2.DeclaringType == typeof(Func<IntVec3, bool>))
                    closureIdx = i + 1;
            }
            if (predicateIdx < 0 || closureIdx < 0) return false;
            // 谓词段必须真的喂给一个 Where：结构自校准，由方法体现场推导，不依赖任何计数常量。
            if (predicateIdx + 3 >= list.Count) return false;
            if (list[predicateIdx + 3].opcode != OpCodes.Call) return false;
            MethodBase afterPredicate = list[predicateIdx + 3].operand as MethodBase;
            if (afterPredicate == null || afterPredicate.Name != "Where") return false;
            
            // 故绝不能要求 Where 唯一——只要求 TryRandomElement 唯一，且它紧跟的那个 Where 位于闭包段之后。
            int lastWhere = -1, tryIdx = -1, tryCount = 0, whereBeforeTry = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode != OpCodes.Call && list[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = list[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name == "Where") lastWhere = i;
                else if (mb.Name == "TryRandomElement") { tryCount++; tryIdx = i; whereBeforeTry = lastWhere; }
            }
            if (tryCount != 1) return false;
            if (whereBeforeTry < 0 || whereBeforeTry < closureIdx) return false;
            callIdx = tryIdx;
            return true;
        }

        private static bool Apply(List<CodeInstruction> list, int predicateIdx, int closureIdx, int callIdx)
        {
            MethodInfo lambda = list[closureIdx].operand as MethodInfo;
            if (lambda == null || lambda.DeclaringType == null) return false;
            FieldInfo map = AccessTools.Field(lambda.DeclaringType, "map");
            if (map == null || map.IsStatic || map.FieldType != typeof(Map)) return false;
            if (mechKindPredicateField == null || pushMapMethod == null || popMapMethod == null) return false;

            
            list[predicateIdx].opcode = OpCodes.Ldsfld;
            list[predicateIdx].operand = mechKindPredicateField;
            Nop(list[predicateIdx + 1]);
            Nop(list[predicateIdx + 2]);

            
            list[closureIdx].opcode = OpCodes.Ldfld;
            list[closureIdx].operand = map;
            list[closureIdx + 1].opcode = OpCodes.Call;
            list[closureIdx + 1].operand = pushMapMethod;

            // 取值点之后立刻弹栈，清空地图引用。
            list.Insert(callIdx + 1, new CodeInstruction(OpCodes.Call, popMapMethod));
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
            // 快照纪律：先留未改快照、再对副本 Apply；失败/异常只返回快照，绝不返回半改写副本。
            List<CodeInstruction> snapshot = null;
            List<CodeInstruction> list = null;
            try
            {
                snapshot = IL.Copy(instructions);
                list = IL.Copy(snapshot);
                Resolve();
                int predicateIdx, closureIdx, callIdx;
                if (!Scan(list, out predicateIdx, out closureIdx, out callIdx))
                {
                    guardedFallbacks++;
                    return snapshot;
                }
                if (!Apply(list, predicateIdx, closureIdx, callIdx))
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
                try { Gate.Block(State, "G9214.Transpiler/" + Gate.Desc(e)); } catch (Exception) { }
                if (snapshot != null) return snapshot;
                return instructions;
            }
        }

        private static Func<IntVec3, bool> PushMap(Map map)
        {
            if (mapStack == null) mapStack = new Map[4];
            else if (mapDepth == mapStack.Length) Array.Resize(ref mapStack, mapDepth * 2);
            mapStack[mapDepth++] = map;
            return MapPredicate;
        }

        private static void PopMap()
        {
            if (mapDepth <= 0) return;
            mapDepth--;
            mapStack[mapDepth] = null;
        }

        // 与原版 <Resolve>b__0 逐字等价：!cell.Impassable(map)。map 取栈槽顶，与闭包捕获值同一个对象。
        private static bool NotImpassable(IntVec3 cell)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            predicateCalls++;
            int depth = mapDepth;
            if (depth <= 0) return true;   // 构造上不可达：PushMap 必在谓词被调用之前执行
            bool verdict = !cell.Impassable(mapStack[depth - 1]);
            if (meter) ModuleProbe.Hit(Slot);
            return verdict;
        }

        public static void Clear()
        {
            predicateCalls = 0;
            rewrites = 0;
            guardedFallbacks = 0;
            mapStack = null;
            mapDepth = 0;
        }

        public static string Report()
        {
            return "G9214 predicate-calls=" + predicateCalls + " rewrites=" + rewrites + " fallbacks=" + guardedFallbacks;
        }
    }
}
