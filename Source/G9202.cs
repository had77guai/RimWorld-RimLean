// ============================================================================
// G9202 · 场景起始动物保留判定的迭代器分配消除
//   ExactKey: Assembly-CSharp::RimWorld.ScenPart_StartingAnimal::CanKeepPetTame(PawnKindDef)

//   频率：冷启动（场景生成期，每局一次）
//

//   RimWorld.ScenPart_StartingAnimal::CanKeepPetTame(PawnKindDef)   STATIC=True












//   ⇒ 源码语义：
//       Find.GameInitData.startingAndOptionalPawns.Take(startingPawnCount)
//         .MaxBy(p => p.skills.GetSkill(SkillDefOf.Animals).Level)
//         .skills.GetSkill(SkillDefOf.Animals).Level
//       >= kind.race.GetStatValueAbstract(StatDefOf.MinimumHandlingSkill)
//
// ---- 成本本体 ----
//   每次调用：Take 迭代器 1 个堆对象 + MaxBy 迭代器 1 个堆对象 = 2 次分配；
//   逐元素接口派发 MoveNext 并调用 selector（GetSkill + get_Level）；中选者的 Level 被再算一次。
//   ⚠ selector 的委托有 <>9__9_0 静态缓存字段，**只分配一次**、不是每次调用新建（以 IL 为准）。
//
// ---- 行为等价论证 ----
//   · 单遍「索引上界 + 取最大」等于 Take(n) 后再 MaxBy 的元素集合与顺序；
//     枚举用 List<Pawn>.Enumerator 结构体（不装箱），保留原版 List 枚举的全部语义（含版本号检查）。
//   · 平手时 MaxBy 保留第一个最大者；本模块用严格 `>` 比较，同样保留第一个。
//   · limit<=0、列表为 null 或为空 ⇒ 原版 MaxBy 会抛 InvalidOperationException（或 NRE），
//     本模块一律 return true 交回原版，异常类型与栈完全由原版产生。
//   · 中选者的 Level 仍按原版再算一次（不合并），即使 getter 有副作用也逐次一致。
//   · 比较写成 (float)level >= need：与 IL 的 conv.r4/clt.un/ceq 0 在 NaN 输入下同值（都为 false）。
//   · 无随机数、无存档写入、不返回池化引用、不跨调用保留任何实体；主线程同步执行。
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
    [LeanModule("G9202", "场景起始动物保留判定的迭代器分配消除", 1, HostGen.V17)]
    public static class G9202
    {
        public static ModuleState State;

        public const string ContractId = "G9202.Batch_08_079.scen-starting-animal-keep-pet-tame.v1";
        public const string ContractDescription =
            "改什么：场景生成时判定「起始动物能否保留为宠物」，原版每次调用都用 LINQ 把起始动物列表"
            + " Take(起始数量) 再 MaxBy(取 Animals 技能等级) 走一遍，每次都新建两个迭代器对象并逐元素接口派发；"
            + "本模块用一次定长循环算出同一个最大等级，不再分配任何迭代器。\n"
            + "好处：每次判定省掉两个堆分配与两轮迭代器接口派发；本次未做实测数字。\n"
            + "代价：无（不新增字段、不跨调用缓存、不持有任何对象）。\n"
            + "安全：参数/列表/上限异常、空序列（原版会抛异常）、补丁体自身抛异常时，一律交回原版执行；"
            + "目标签名、字段静态极性或依赖的 LINQ 调用结构任一项不符则本模块自动停用。\n";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static FieldInfo startingPawnsField;
        private static FieldInfo startingPawnCountField;
        private static Dictionary<short, int> opcodeWidths;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long passthru;
        // 性能探针：Slot=879（对应模块清单行号），打点见 Prefix。
        private const int Slot = 879;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ScenPart_StartingAnimal), "CanKeepPetTame",
                    new Type[] { typeof(PawnKindDef) });
                prefixMethod = typeof(G9202).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                startingPawnsField = AccessTools.Field(typeof(GameInitData), "startingAndOptionalPawns");
                startingPawnCountField = AccessTools.Field(typeof(GameInitData), "startingPawnCount");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9202", e);
                targetMethod = null;
                prefixMethod = null;
                startingPawnsField = null;
                startingPawnCountField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9202 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9202 目标方法 ScenPart_StartingAnimal::CanKeepPetTame(PawnKindDef) 未解析到";
            if (targetMethod.DeclaringType != typeof(ScenPart_StartingAnimal))
                return "G9202 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (!targetMethod.IsStatic)
                return "G9202 目标方法应为静态方法（STATIC 极性不符）";
            if (targetMethod.ReturnType != typeof(bool))
                return "G9202 目标方法返回类型不是 bool";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(PawnKindDef))
                return "G9202 目标方法形参不是单个 PawnKindDef（可能重载已变）";

            if (startingPawnsField == null) return "G9202 原 GameInitData::startingAndOptionalPawns 字段未解析到";
            if (startingPawnsField.IsStatic) return "G9202 startingAndOptionalPawns 应为实例字段（STATIC 极性不符）";
            if (startingPawnsField.FieldType != typeof(List<Pawn>))
                return "G9202 startingAndOptionalPawns 字段类型异常：" + startingPawnsField.FieldType;
            if (startingPawnCountField == null) return "G9202 原 GameInitData::startingPawnCount 字段未解析到";
            if (startingPawnCountField.IsStatic) return "G9202 startingPawnCount 应为实例字段（STATIC 极性不符）";
            if (startingPawnCountField.FieldType != typeof(int))
                return "G9202 startingPawnCount 字段类型异常：" + startingPawnCountField.FieldType;

            if (prefixMethod == null || !prefixMethod.IsStatic)
                return "G9202 Prefix 方法签名异常";

            return CheckIl(targetMethod);
        }

        
        // 用运行时权威 OpCodes 表定每条指令的操作数宽度，走完必须恰好等于方法体长度。
        private static string CheckIl(MethodBase method)
        {
            byte[] il;
            try
            {
                System.Reflection.MethodBody body = method.GetMethodBody();
                if (body == null) return "目标方法体取不到";
                il = body.GetILAsByteArray();
            }
            catch (Exception e) { return "目标方法体读取异常：" + e.Message; }
            if (il == null || il.Length == 0) return "目标方法体为空";

            int take = 0, maxBy = 0, stat = 0;
            System.Reflection.Module module = method.Module;
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                short op = il[pos++];
                if (op == 0xFE)
                {
                    if (pos >= il.Length) return "IL 在 IL_" + start.ToString("X4") + " 处截断";
                    op = (short)(0xFE00 | il[pos++]);
                }
                int width = OperandWidth(op);
                if (width == -2) return "未知操作码 0x" + op.ToString("X4") + " @IL_" + start.ToString("X4");
                if (width == -1)
                {
                    if (pos + 4 > il.Length) return "switch 操作数截断";
                    int n = BitConverter.ToInt32(il, pos);
                    pos += 4;
                    if (n < 0 || pos + 4 * n > il.Length) return "switch 目标数越界";
                    pos += 4 * n;
                    continue;
                }
                if ((op == 0x28 || op == 0x6F) && pos + 4 <= il.Length)
                {
                    MethodBase callee = null;
                    try { callee = module.ResolveMethod(BitConverter.ToInt32(il, pos), Type.EmptyTypes, Type.EmptyTypes); }
                    catch (Exception) { callee = null; }
                    if (IsCallee(callee, "MaxBy", typeof(System.Linq.Enumerable))) maxBy++;
                    else if (IsCallee(callee, "Take", typeof(System.Linq.Enumerable))) take++;
                    else if (IsCallee(callee, "GetStatValueAbstract", typeof(RimWorld.StatExtension))) stat++;
                }
                pos += width;
                if (pos > il.Length) return "指令操作数越界 @IL_" + start.ToString("X4");
            }
            if (pos != il.Length) return "指令流未对齐：consumed=" + pos + " 方法体长度=" + il.Length;
            if (take != 1) return "Enumerable.Take 调用数=" + take + "，要求 1";
            if (maxBy != 1) return "Enumerable.MaxBy 调用数=" + maxBy + "，要求 1";
            if (stat != 1) return "GetStatValueAbstract 调用数=" + stat + "，要求 1";
            return null;
        }

        private static bool IsCallee(MethodBase callee, string name, Type owner)
        {
            if (callee == null || callee.DeclaringType != owner) return false;
            return string.Equals(callee.Name, name, StringComparison.Ordinal);
        }

        // 操作数宽度取自运行时权威表 System.Reflection.Emit.OpCodes，不手搓码表。
        private static int OperandWidth(short opcode)
        {
            if (opcodeWidths == null)
            {
                Dictionary<short, int> table = new Dictionary<short, int>(256);
                FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < fields.Length; i++)
                {
                    if (fields[i].FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)fields[i].GetValue(null);
                    int width;
                    switch (op.OperandType)
                    {
                        case OperandType.InlineNone: width = 0; break;
                        case OperandType.ShortInlineBrTarget:
                        case OperandType.ShortInlineI:
                        case OperandType.ShortInlineVar: width = 1; break;
                        case OperandType.InlineVar: width = 2; break;
                        case OperandType.InlineBrTarget:
                        case OperandType.InlineField:
                        case OperandType.InlineI:
                        case OperandType.InlineMethod:
                        case OperandType.InlineSig:
                        case OperandType.InlineString:
                        case OperandType.InlineTok:
                        case OperandType.InlineType:
                        case OperandType.ShortInlineR: width = 4; break;
                        case OperandType.InlineI8:
                        case OperandType.InlineR: width = 8; break;
                        case OperandType.InlineSwitch: width = -1; break;
                        default: width = 0; break;
                    }
                    table[op.Value] = width;
                }
                opcodeWidths = table;
            }
            int found;
            return opcodeWidths.TryGetValue(opcode, out found) ? found : -2;
        }

        // 目标方法是静态方法 ⇒ 首个业务形参用 __0（不是 __instance）。
        private static bool Prefix(PawnKindDef __0, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                GameInitData init = Find.GameInitData;
                if (init == null || __0 == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Pawn> pawns = init.startingAndOptionalPawns;
                int limit = init.startingPawnCount;
                if (pawns == null || limit <= 0) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int total = pawns.Count;
                if (total == 0) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (limit > total) limit = total;

                Pawn best = null;
                int bestLevel = int.MinValue;
                List<Pawn>.Enumerator e = pawns.GetEnumerator();
                try
                {
                    int seen = 0;
                    while (seen < limit && e.MoveNext())
                    {
                        Pawn p = e.Current;
                        int level = p.skills.GetSkill(SkillDefOf.Animals).Level;
                        if (level > bestLevel) { bestLevel = level; best = p; }
                        seen++;
                    }
                }
                finally { e.Dispose(); }
                if (best == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int maxLevel = best.skills.GetSkill(SkillDefOf.Animals).Level;
                float need = __0.race.GetStatValueAbstract(StatDefOf.MinimumHandlingSkill, null);
                __result = (float)maxLevel >= need;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9202", e);
                guardedFallbacks++;
                return true;
            }
        }

        public static void Clear()
        {
            hits = 0;
            guardedFallbacks = 0;
            passthru = 0;
        }

        public static string Report()
        {
            return "G9202 hits=" + hits + " fallbacks=" + guardedFallbacks + " passthru=" + passthru;
        }
    }
}
