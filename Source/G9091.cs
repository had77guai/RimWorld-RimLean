// ============================================================================
// G9091 · RimWorld.ListerBuldingOfDefInProximity+CellRequest::GetHashCode()
//          邻近建筑查询键的哈希：列表遍历的局部缓存重放
//


//
// ── IL 实读（2026-12-14，逐条解码 143 字节 / 60 条指令）────────────────────
//   形态：实例方法（mdStatic=False），无参，返回 System.Int32；maxstack=3；
//         局部变量 3 个 = [int32, Verse.IntVec3, int32]；异常体 0 个。

//   结构（按原指令序归纳）：cell 哈希 → 乘 397 异或 radius 哈希 → forThing 非空则乘 397 异或 → defs 非空且列表非空则逐元素异或（无乘 397，遍历后复核长度）→ def 非空则异或 → 写 __result。






//   defs 元素段（原指令序）：num ^= defs[i].GetHashCode();（无乘 397）



//   被调者清单（逐个 token 解引用）：
//     System.Object::GetHashCode x4、System.Single::GetHashCode x1、
//     System.Collections.Generic.List<T>::get_Item x1、
//     System.Collections.Generic.List<T>::get_Count x1。
//   字段（全部 public readonly 实例字段）：
//     cell:Verse.IntVec3、radius:System.Single、forThing:Verse.Thing、
//     def:Verse.ThingDef、defs:List<RimWorld.MeditationFocusOffsetPerBuilding>。

//     5 个 public readonly 实例字段；它的 this 是托管指针，补丁以 ref __instance 取用，不占 __0 序位。
//   ⚠️注意（2026-12-14）：tdClass=True + tdSealed=True 不能推出引用类型；以 Extends=System.ValueType 实测判定，CellRequest 为 struct。



//
// ── 本模块做什么（严格等价重放，不夸大收益）────────────────────────────────────
//   Prefix 按原指令序整体重放哈希组合，只把「循环上界」与「defs 字段引用」提到循环外：



//   即每轮省掉 1 次 List<T>::get_Count 与 2 次实例字段解引用；元素自身的虚 GetHashCode
//   与 get_Item 一次不少（元素对象可变的哈希不可跨调用缓存，本模块也不缓存）。
//   如实说明：收益随列表长度线性增长，列表为 0 或 1 个元素时收益接近零（此时仍只省常数项）。
//
// ── 为什么等价（逐条对 IL 核对）────────────────────────────────────────────────
//   · 前两段（cell / radius、forThing）为「乘 397 再异或」、后两段（defs 元素、def）直接异或（无乘 397）；
//     五段先后次序逐条照抄（397 常量全方法恰 2 次，与 TargetMul397 锚点一致）。

//     不被 UnityEngine.Object 的伪 null 运算符重载改变语义。

//     元素类型 RimWorld.MeditationFocusOffsetPerBuilding 是 public 类且未重写 GetHashCode，
//     取引用再调虚方法与原版逐位一致（没有把虚调用改成直接调用）。
//   · 循环上界只读一次，但遍历结束后复核 defs.Count 与原值相等：
//     若元素自身的 GetHashCode 在遍历期间改动了列表，则放弃本次结果、return true 交还原版重算。
//   · 主线程独占（原版同样只在主线程被字典操作调用），计数器不做同步。
//
// ── 已知残差（如实声明）────────────────────────────────────────────────────────
//   · 极端情形「遍历中先缩短再增长回原长度」无法被末尾的长度复核检出；
//     正常玩法不会发生（元素类型的 GetHashCode 是 Object 身份哈希，不改写列表）。
//   · IntVec3 / Single / Thing / ThingDef 的 GetHashCode 若在遍历中改变自身哈希，
//     原版与本模块同样会取到新值（调用点与顺序相同），不构成差异。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────────
//   Gate 关闭 / 未就绪 / 未通过 Validate / 任何异常 => return true 交还原生执行；
//   Validate 锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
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
    [LeanModule("G9091", "邻近建筑查询键哈希的列表遍历局部缓存", 1, HostGen.V17)]
    public static class G9091
    {
        public static ModuleState State;
        // ★ 探针：Slot=清单行号(553)；Entered/Miss/Hit/Fallback 四个计数点见 Prefix（由 Probe.S2SlotsReady 门控）。
        private const int Slot = 552;

        public const string ContractId = "G9091.VC-RH-PROXIMITY_CELLREQUEST_HASH.getHashCode-list-loop-local-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.ListerBuldingOfDefInProximity+CellRequest::GetHashCode@0x06012927"
            + "（1.7 实测 codeSize=143 / 60 条指令 / 实例方法 / 无参 / 返回 System.Int32 / 回边 1 / 异常体 0）。\n"
            + "消除的成本：列表遍历每轮重复的 List<T>::get_Count 与 defs 实例字段解引用（原版每轮 1 次 get_Count + 2 次 ldfld），"
            + "改为循环外取一次列表引用与长度；每轮仍付一次 get_Item 与一次元素虚 GetHashCode，与原版一致。\n"
            + "做法：Prefix 按原指令序整体重放哈希组合（前两段乘 397 后异或、defs 元素与 def 两段直接异或，五段次序与各 null 短路分支逐条照抄），"
            + "仅把循环上界换成局部缓存值，并在遍历后复核长度未变，变了即放弃并交还原版。\n"
            + "行为严格等价依据：组合算法本体一字未改；null 判定用 object 引用比较（避开伪 null 重载）；"
            + "元素保持先取下再虚调用；长度只在循环外读一次且末尾复核，元素哈希不改写列表时与原版逐位一致。\n"
            + "安全阀：Gate 关闭、未就绪、未通过 Validate 或任何异常 => return true 交还原生执行。\n"
            + "触发条件：邻近建筑查询以该键参与字典操作时（WARM_TICK）；收益随列表元素数线性增长。";

        // ── 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 143;
        private const int TargetInstructions = 60;
        private const int TargetCalls = 7;
        private const int TargetNewObjs = 0;
        private const int TargetBackBranches = 1;
        private const int TargetRets = 1;
        private const int TargetMul397 = 2;
        private const int TargetObjectHashCalls = 4;
        private const int TargetSingleHashCalls = 1;
        private const int TargetListGetItem = 1;
        private const int TargetListGetCount = 1;
        private const int TargetLocals = 3;

        private static Type cellRequestType;
        private static MethodInfo targetMethod;
        private static FieldInfo fCell;
        private static FieldInfo fRadius;
        private static FieldInfo fForThing;
        private static FieldInfo fDef;
        private static FieldInfo fDefs;
        private static bool resolved;
        private static bool ready;

        // 静态字段一律不给运行态初值（不读 Find.* / DefDatabase / Current.Game），存档中途启用安全。
        private static long hits, passes, bypassed, fallbacks, countDrifts;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            cellRequestType = typeof(ListerBuldingOfDefInProximity.CellRequest);
            if (cellRequestType == null) return;
            targetMethod = AccessTools.Method(cellRequestType, "GetHashCode", new Type[0]);
            fCell = AccessTools.Field(cellRequestType, "cell");
            fRadius = AccessTools.Field(cellRequestType, "radius");
            fForThing = AccessTools.Field(cellRequestType, "forThing");
            fDef = AccessTools.Field(cellRequestType, "def");
            fDefs = AccessTools.Field(cellRequestType, "defs");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 框架安装序：有 Install(Harmony) 就只调它，不再走类处理器；故这里手动逐靶挂载。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo prefix = typeof(G9091).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        // 整体重放：与原版逐段对应，差异只在循环上界与 defs 引用取自局部。
        [HarmonyPrefix]
        private static bool Prefix(ref ListerBuldingOfDefInProximity.CellRequest __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                int hash;
                unchecked
                {
                    hash = __instance.cell.GetHashCode();
                    hash = hash * 397 ^ __instance.radius.GetHashCode();

                    Thing thing = __instance.forThing;
                    if ((object)thing != null) hash = hash * 397 ^ thing.GetHashCode();

                    List<MeditationFocusOffsetPerBuilding> defs = __instance.defs;
                    if ((object)defs != null)
                    {
                        int count = defs.Count;
                        if (count > 0)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                object element = defs[i];
                                hash ^= element.GetHashCode();
                            }
                            // 严格等价保险：遍历期间列表被元素自身的 GetHashCode 改动过就放弃本次结果。
                            if (defs.Count != count) { countDrifts++; if (meter) ModuleProbe.Miss(Slot); return true; }
                        }
                    }

                    ThingDef def = __instance.def;
                    if ((object)def != null) hash ^= def.GetHashCode();
                }
                __result = hash;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9091", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        
        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;
        private static string opTableErr;

        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort value = (ushort)op.Value;
                if (op.Size == 1) one[value & 0xFF] = op;
                else two[value & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
            // 自校准：不拿「条目数」当通过条件（权威表规模随 .NET 版本变），改用已知 opcode 逐个自证。
            if (one[0x00].Value != OpCodes.Nop.Value || one[0x00].OperandType != OperandType.InlineNone)
                opTableErr = "0x00 应为 nop/InlineNone，现=" + Describe(one[0x00]);
            else if (one[0x28].Value != OpCodes.Call.Value || one[0x28].OperandType != OperandType.InlineMethod)
                opTableErr = "0x28 应为 call/InlineMethod，现=" + Describe(one[0x28]);
            else if (one[0x2A].Value != OpCodes.Ret.Value || one[0x2A].OperandType != OperandType.InlineNone)
                opTableErr = "0x2A 应为 ret/InlineNone，现=" + Describe(one[0x2A]);
            else if (one[0x1F].Value != OpCodes.Ldc_I4_S.Value || one[0x1F].OperandType != OperandType.ShortInlineI)
                opTableErr = "0x1F 应为 ldc.i4.s/ShortInlineI，现=" + Describe(one[0x1F]);
            else if (two[0x01].Value != OpCodes.Ceq.Value)
                opTableErr = "0xFE01 应为 ceq，现=" + Describe(two[0x01]);
            else opTableErr = null;
        }

        private static string Describe(OpCode op)
        {
            return (op.Name ?? "null") + "/" + op.OperandType + "/0x" + ((ushort)op.Value).ToString("X4");
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
        }

        private sealed class IlScan
        {
            public int Instructions;
            public int Calls;
            public int NewObjs;
            public int BackBranches;
            public int Rets;
            public int Mul397;
            public readonly Dictionary<string, int> Named = new Dictionary<string, int>();

            public int NamedCount(string key)
            {
                int c;
                return Named.TryGetValue(key, out c) ? c : 0;
            }
        }

        private static void CountCall(IlScan scan, MethodBase callee)
        {
            if (callee == null) return;
            Type dt = callee.DeclaringType;
            string key;
            if (dt == typeof(object)) key = "Object::" + callee.Name;
            else if (dt == typeof(float)) key = "Single::" + callee.Name;
            else if (dt != null && dt.IsGenericType && dt.GetGenericTypeDefinition() == typeof(List<>)) key = "List::" + callee.Name;
            else key = (dt != null ? dt.FullName : "?") + "::" + callee.Name;
            int seen;
            scan.Named.TryGetValue(key, out seen);
            scan.Named[key] = seen + 1;
        }

        private static string ScanIl(byte[] il, Module module, IlScan scan)
        {
            if (il == null) return "IL 字节为空";
            if (module == null) return "模块为空";
            EnsureOpcodeTable();
            if (opTableErr != null) return "操作码表自校准未通过：" + opTableErr;
            int pos = 0;
            int count = il.Length;
            while (pos < count)
            {
                int start = pos;
                byte first = il[pos];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos + 1 >= count) return "截断的双字节操作码 @" + start;
                    op = twoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = oneByteOps[first];
                    pos += 1;
                }
                if (op.Size == 0)
                    return "未知操作码 @IL_" + start.ToString("X4") + " 字节 0x" + first.ToString("X2");
                scan.Instructions++;
                int operandPos = pos;
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        size = 0;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        size = 1;
                        break;
                    case OperandType.InlineVar:
                        size = 2;
                        break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                        size = 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > count) return "switch 计数越界 @" + start;
                        int n = ReadInt32(il, pos);
                        if (n < 0 || n > (count - pos - 4) / 4) return "switch 目标越界 @" + start;
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @" + start;
                }
                if (pos + size > count)
                    return "操作数越界 @IL_" + start.ToString("X4") + "（字节 0x" + first.ToString("X2")
                        + "，类型 " + op.OperandType + "，需 " + size + " 字节，仅剩 " + (count - pos) + "）";
                pos += size;

                if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
                {
                    if (op.Value == OpCodes.Newobj.Value) scan.NewObjs++;
                    else scan.Calls++;
                    int token = ReadInt32(il, operandPos);
                    try
                    {
                        MethodBase callee = module.ResolveMethod(token);
                        CountCall(scan, callee);
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + Gate.Desc(e);
                    }
                }
                else if (op.Value == OpCodes.Ret.Value)
                {
                    scan.Rets++;
                }
                else if (op.Value == OpCodes.Ldc_I4.Value)
                {
                    if (ReadInt32(il, operandPos) == 397) scan.Mul397++;
                }
                else if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch)
                {
                    int target = -1;
                    if (op.OperandType == OperandType.ShortInlineBrTarget) target = pos + (sbyte)il[operandPos];
                    else if (op.OperandType == OperandType.InlineBrTarget) target = pos + ReadInt32(il, operandPos);
                    if (target >= 0 && target <= start) scan.BackBranches++;
                }
            }
            // 自校准断言：解码消耗的字节数必须与 codeSize 逐字节吻合。
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        // ── Validate：真实校验（代际 / 靶 / 极性 / 字段 / 局部变量 / IL 结构 / 负对照 / 形参闸）──
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9091 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (cellRequestType == null)
                return "G9091 宿主类型缺失：RimWorld.ListerBuldingOfDefInProximity+CellRequest";
            if (!cellRequestType.IsValueType)
                return "G9091 宿主类型必须是值类型：实测 CellRequest 为 struct（Extends=System.ValueType），改成引用类型则 ref __instance 绑定语义不成立";
            if (targetMethod == null)
                return "G9091 目标方法缺失：CellRequest::GetHashCode()";
            if (targetMethod.DeclaringType != cellRequestType)
                return "G9091 目标方法声明类型不符：" + targetMethod.DeclaringType;
            if (targetMethod.IsStatic)
                return "G9091 目标方法必须是实例方法（实例靶只认 __instance，不得绑 __0/__1）";
            if (targetMethod.IsAbstract)
                return "G9091 目标方法不得是抽象方法";
            if (targetMethod.ReturnType != typeof(int))
                return "G9091 目标方法返回类型必须为 System.Int32，现=" + targetMethod.ReturnType;
            if (targetMethod.GetParameters().Length != 0)
                return "G9091 目标方法必须无参，现形参数=" + targetMethod.GetParameters().Length;

            if (fCell == null || fCell.IsStatic || fCell.FieldType != typeof(IntVec3))
                return "G9091 字段 cell 缺失/为静态/类型不符（需实例字段 Verse.IntVec3）";
            if (fRadius == null || fRadius.IsStatic || fRadius.FieldType != typeof(float))
                return "G9091 字段 radius 缺失/为静态/类型不符（需实例字段 System.Single）";
            if (fForThing == null || fForThing.IsStatic || fForThing.FieldType != typeof(Thing))
                return "G9091 字段 forThing 缺失/为静态/类型不符（需实例字段 Verse.Thing）";
            if (fDef == null || fDef.IsStatic || fDef.FieldType != typeof(ThingDef))
                return "G9091 字段 def 缺失/为静态/类型不符（需实例字段 Verse.ThingDef）";
            if (fDefs == null || fDefs.IsStatic)
                return "G9091 字段 defs 缺失或为静态字段";
            if (!fDefs.FieldType.IsGenericType || fDefs.FieldType.GetGenericTypeDefinition() != typeof(List<>))
                return "G9091 字段 defs 必须是 List<T>，现=" + fDefs.FieldType;

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9091 目标方法无 IL 方法体";
            if (body.ExceptionHandlingClauses.Count != 0)
                return "G9091 锚点：异常体数=" + body.ExceptionHandlingClauses.Count + "，期望 0";
            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != TargetLocals)
                return "G9091 锚点：局部变量数=" + (locals == null ? -1 : locals.Count) + "，期望 " + TargetLocals;
            if (locals[0].LocalType != typeof(int) || locals[1].LocalType != typeof(IntVec3) || locals[2].LocalType != typeof(int))
                return "G9091 锚点：局部变量类型=[int32, IntVec3, int32] 不符";

            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9091 目标方法 IL 字节为空";
            if (il.Length != TargetCodeSize)
                return "G9091 锚点：codeSize=" + il.Length + "，期望 " + TargetCodeSize;

            IlScan scan = new IlScan();
            string scanErr = ScanIl(il, targetMethod.Module, scan);
            if (scanErr != null) return "G9091 IL 解码失败：" + scanErr;
            if (scan.Instructions != TargetInstructions)
                return "G9091 锚点：指令数=" + scan.Instructions + "，期望 " + TargetInstructions;
            if (scan.Calls != TargetCalls)
                return "G9091 锚点：call+callvirt=" + scan.Calls + "，期望 " + TargetCalls;
            if (scan.NewObjs != TargetNewObjs)
                return "G9091 锚点：newobj=" + scan.NewObjs + "，期望 " + TargetNewObjs;
            if (scan.BackBranches != TargetBackBranches)
                return "G9091 锚点：回边=" + scan.BackBranches + "，期望 " + TargetBackBranches;
            if (scan.Rets != TargetRets)
                return "G9091 锚点：ret=" + scan.Rets + "，期望 " + TargetRets;
            if (scan.Mul397 != TargetMul397)
                return "G9091 锚点：乘子 397 常量=" + scan.Mul397 + "，期望 " + TargetMul397;

            if (scan.NamedCount("Object::GetHashCode") != TargetObjectHashCalls)
                return "G9091 锚点：Object::GetHashCode=" + scan.NamedCount("Object::GetHashCode") + "，期望 " + TargetObjectHashCalls;
            if (scan.NamedCount("Single::GetHashCode") != TargetSingleHashCalls)
                return "G9091 锚点：Single::GetHashCode=" + scan.NamedCount("Single::GetHashCode") + "，期望 " + TargetSingleHashCalls;
            if (scan.NamedCount("List::get_Item") != TargetListGetItem)
                return "G9091 锚点：List<T>::get_Item=" + scan.NamedCount("List::get_Item") + "，期望 " + TargetListGetItem;
            if (scan.NamedCount("List::get_Count") != TargetListGetCount)
                return "G9091 锚点：List<T>::get_Count=" + scan.NamedCount("List::get_Count") + "，期望 " + TargetListGetCount;

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(cellRequestType, "GetHashCodeX") != null)
                return "G9091 负对照失守：编造方法 GetHashCodeX 竟然存在（判据空转）";
            if (scan.NamedCount("List::Add") != 0)
                return "G9091 负对照失守：未出现的 List<T>::Add 被计成非零";
            if (scan.NamedCount("Object::Equals") != 0)
                return "G9091 负对照失守：未出现的 Object::Equals 被计成非零";

            // Prefix 形参名型机械闸：名字与宿主不一致会让补丁静默挂 0 个。
            MethodInfo prefix = typeof(G9091).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9091 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9091 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 2) return "G9091 Prefix 形参数量=" + pp.Length + "，期望 2";
            if (pp[0].ParameterType != cellRequestType.MakeByRefType() || pp[0].Name != "__instance")
                return "G9091 Prefix 形参0 必须为 ref __instance（值类型实例取 this 指针，类型 " + cellRequestType.Name + "）";
            if (pp[1].ParameterType != typeof(int).MakeByRefType() || pp[1].Name != "__result")
                return "G9091 Prefix 形参1 必须为 ref int __result";

            ready = true;
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            passes = 0;
            bypassed = 0;
            fallbacks = 0;
            countDrifts = 0;
        }

        public static string Report()
        {
            return "G9091 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed
                + "｜故障回落=" + fallbacks + "｜长度漂移放弃=" + countDrifts;
        }
    }
}
