// ============================================================================


// ----------------------------------------------------------------------------

//   RimWorld.LayoutWorkerComplex::SpawnThreats(LayoutStructureSketch, Map, IntVec3, float,



//     structureSketch / map / center / threatPoints / spawnedThings / rooms。


//     ...









//                   GenCollection::Count<ComplexThreatDef>(List, Predicate)（谓词 td => td == t.def）



//   ⇒ 每元素付 1 闭包 + 2 个 Predicate 委托的分配，且 Predicate 计数全程走委托调用。
// ----------------------------------------------------------------------------
// 等价性边界（为什么改完结果逐位相同）：

//      「压上下文 + 取静态缓存委托」，Where 调用、枚举顺序、元素集合一字不动。
//   2) 静态谓词按 IL 逐条复刻 b__1 的判定顺序与条件：全房间计数 → maxPerComplex →
//      本房间计数 → maxPerRoom → CanResolve(threatParams)；计数改用显式 for 循环，
//      比较仍写 td == def（ComplexThreatDef 无 == 重载 ⇒ 与宿主同为引用相等）。
//   3) Rand：本模块不新增、不删除、不重排任何 Rand 调用点；TryRandomElementByWeight 收到的
//      仍是同一个非 IList 的 Where 惰性序列 ⇒ 仍走它逐元素 Rand::Range 的慢路（把 Where 物化成
//      List 会切到 IList 快路、改成单次 Rand::get_Value，随机序列会变 ⇒ 本模块刻意不这么做）。
//   4) 上下文只在 Where 枚举期间有效，调用后立刻清空；未压上下文时谓词放行并计数。
// ----------------------------------------------------------------------------
// 安全阀：锚点/结构匹配数 != 1、成员解析失败、任何异常 ⇒ 原样交还指令流并 Gate.Block。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9212", "威胁挑选谓词改为无闭包静态实现", 2, HostGen.V17)]
    public static class G9212
    {
        public static ModuleState State;

        public const string ContractId = "G9212.S1P104.complex-threat-predicate-alloc.v1";

        public const string ContractDescription =
            "改什么：LayoutWorkerComplex::SpawnThreats 的威胁挑选循环里，传给 Enumerable.Where 的谓词每轮新建"
            + "（捕获闭包 + Func 委托），而该谓词每次被调用又新建一个闭包与两个 Predicate 委托，并对全部房间的"
            + "已用威胁表逐个做委托式计数。\n"
            + "怎么改：Transpiler 只把「ldloc 闭包 / ldftn 谓词 / newobj Func」这三条换成「把 room、threatParams、"
            + "已用威胁表压入线程静态上下文 + 取静态缓存委托」；静态谓词用显式 for 循环完成同样的计数。\n"
            + "严格等价：判定顺序（全房间计数 → maxPerComplex → 本房间计数 → maxPerRoom → CanResolve）与条件逐条相同；"
            + "Where 的枚举顺序与 TryRandomElementByWeight 的非 IList 随机慢路一字不动（不物化成 List，否则随机序列会变）。\n"
            + "代价：不再分配闭包与委托，改为每次挑选前写三个线程静态字段、挑选后清空。\n"
            + "安全阀：锚点或结构匹配数不为 1、成员解析失败、任何异常 ⇒ 原样交还指令流并 Gate.Block；"
            + "谓词读到空上下文或抛异常时放行并计数。";

        private static MethodBase targetMethod;
        private static MethodInfo originalPredicateMethod;
        private static MethodInfo whereMethod;
        private static MethodInfo pickMethod;
        private static MethodInfo pushMethod;
        private static MethodInfo clearMethod;
        private static FieldInfo cachedPredicateField;
        private static Type displayType;
        private static Type locals1Type;
        private static FieldInfo roomField;
        private static FieldInfo locals1Field;
        private static FieldInfo threatParamsField;
        private static FieldInfo usedThreatsByRoomField;
        private static MethodInfo tryGetRoomUsedThreatsMethod;
        private static bool resolved;

        private delegate bool TryGetRoomUsedThreatsFn(LayoutRoom room, out List<ComplexThreatDef> threats);

        private static TryGetRoomUsedThreatsFn tryGetRoomUsedThreats;

        [ThreadStatic] private static LayoutRoom contextRoom;
        [ThreadStatic] private static ComplexResolveParams contextParams;
        [ThreadStatic] private static Dictionary<int, List<ComplexThreatDef>> contextUsedByRoom;
        [ThreadStatic] private static bool contextValid;

        private static readonly Func<ComplexThreat, bool> cachedPredicate = StaticPredicate;

        private static long hits;
        private static long fallbacks;
        private static long blocked;
        private static long rewrites;
        // ★ 探针槽位：Slot=模块清单行号(711)，实际分支位于转译织入的静态谓词 StaticPredicate（不存在未命中形态）。
        private const int Slot = 710;

        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;

        public static void Bind(ModuleState s) { State = s; }

        public static void Clear() { hits = 0; fallbacks = 0; blocked = 0; rewrites = 0; }

        public static string Diagnostics() { return Report(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                MethodBase[] all = typeof(LayoutWorkerComplex).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name != "SpawnThreats") continue;
                    if (all[i].GetParameters().Length != 6) continue;
                    if (targetMethod != null) { targetMethod = null; break; }   // 同名同参数量不唯一 ⇒ 不放行
                    targetMethod = all[i];
                }
                usedThreatsByRoomField = AccessTools.Field(typeof(LayoutWorkerComplex), "usedThreatsByRoom");
                tryGetRoomUsedThreatsMethod = AccessTools.Method(typeof(LayoutWorkerComplex), "TryGetRoomUsedThreats",
                    new Type[] { typeof(LayoutRoom), typeof(List<ComplexThreatDef>).MakeByRefType() });
                pushMethod = typeof(G9212).GetMethod("PushContext", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                clearMethod = typeof(G9212).GetMethod("ClearContext", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                cachedPredicateField = typeof(G9212).GetField("cachedPredicate", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (tryGetRoomUsedThreatsMethod != null)
                {
                    try { tryGetRoomUsedThreats = (TryGetRoomUsedThreatsFn)Delegate.CreateDelegate(typeof(TryGetRoomUsedThreatsFn), tryGetRoomUsedThreatsMethod); }
                    catch (Exception) { tryGetRoomUsedThreats = null; }
                }
                if (targetMethod != null) DeriveFromIl(targetMethod);
            }
            catch (Exception)
            {
                targetMethod = null;
            }
        }

        // 从当前方法体自校准：闭包类型、谓词方法、三个字段全由 IL 实读得出，不硬编码。
        private static void DeriveFromIl(MethodBase host)
        {
            try
            {
                MethodBody body = host.GetMethodBody();
                if (body == null) return;
                byte[] il = body.GetILAsByteArray();
                if (il == null) return;
                EnsureOpcodeTable();
                int i = 0;
                while (i < il.Length)
                {
                    byte b = il[i++];
                    OpCode op;
                    if (b == 0xFE)
                    {
                        if (i >= il.Length) return;
                        op = twoByteOps[il[i++]];
                    }
                    else op = oneByteOps[b];
                    if (op.Size == 0) return;
                    if (op.OperandType == OperandType.InlineMethod && i + 4 <= il.Length)
                    {
                        int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                        MethodBase callee = null;
                        try { callee = host.Module.ResolveMethod(tok, null, null); } catch (Exception) { callee = null; }
                        if (callee != null)
                        {
                            MethodInfo mi = callee as MethodInfo;
                            // 结构判据（不认具体编号）：唯一那个「捕获式闭包类型上的 ComplexThreat -> bool」方法
                            if (op == OpCodes.Ldftn && mi != null && mi.DeclaringType != null && mi.ReturnType == typeof(bool))
                            {
                                ParameterInfo[] mp = mi.GetParameters();
                                if (mp.Length == 1 && mp[0].ParameterType == typeof(ComplexThreat)
                                    && mi.DeclaringType.Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal)
                                    && originalPredicateMethod == null)
                                {
                                    displayType = mi.DeclaringType;
                                    originalPredicateMethod = mi;
                                }
                            }
                            // 泛型实例化方法直接取当前 call 指令的操作数，不靠名字+签名猜
                            if (op == OpCodes.Call && mi != null && callee.DeclaringType == typeof(Enumerable)
                                && mi.Name == "Where" && whereMethod == null)
                                whereMethod = mi;
                            if (op == OpCodes.Call && mi != null && callee.DeclaringType == typeof(GenCollection)
                                && mi.Name == "TryRandomElementByWeight" && pickMethod == null)
                                pickMethod = mi;
                        }
                    }
                    else if (op.OperandType == OperandType.InlineSwitch)
                    {
                        if (i + 4 > il.Length) return;
                        int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                        i += 4 + 4 * cnt;
                        continue;
                    }
                    i += OperandSize(op);
                }
                if (displayType == null) return;
                roomField = AccessTools.Field(displayType, "room");
                locals1Field = AccessTools.Field(displayType, "CS$<>8__locals1");
                if (locals1Field != null)
                {
                    locals1Type = locals1Field.FieldType;
                    threatParamsField = AccessTools.Field(locals1Type, "threatParams");
                }
            }
            catch (Exception) { displayType = null; }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // ── 安装：显式 Install（由 Core 调用）──────────────────────
        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                MethodInfo tr = typeof(G9212).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (harmony == null || targetMethod == null || tr == null) { fallbacks++; return; }
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9212安装失败/" + Gate.Desc(e));
            }
        }

        // ── 上下文（单次调用内有效，调用后立刻清空）────────────────────────────
        public static void PushContext(object displayClass, LayoutRoom room, ComplexResolveParams parms)
        {
            contextRoom = room;
            contextParams = parms;
            contextUsedByRoom = usedThreatsByRoomField != null
                ? usedThreatsByRoomField.GetValue(null) as Dictionary<int, List<ComplexThreatDef>> : null;
            contextValid = displayClass != null && room != null && contextUsedByRoom != null
                && tryGetRoomUsedThreats != null;
        }

        public static void ClearContext()
        {
            contextRoom = null;
            contextUsedByRoom = null;
            contextParams = default(ComplexResolveParams);
            contextValid = false;
        }

        // ── 静态谓词：逐条复刻 b__1，但计数用显式循环、不再构造任何委托 ─────────
        private static bool StaticPredicate(ComplexThreat t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            hits++;
            if (!contextValid || t == null) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                ComplexThreatDef def = t.def;
                int n = 0;
                foreach (KeyValuePair<int, List<ComplexThreatDef>> kv in contextUsedByRoom)
                {
                    List<ComplexThreatDef> list = kv.Value;
                    for (int i = 0; i < list.Count; i++)
                        if (list[i] == def) n++;
                }
                if (n >= t.maxPerComplex) { if (meter) ModuleProbe.Hit(Slot); return false; }
                List<ComplexThreatDef> roomList;
                if (tryGetRoomUsedThreats(contextRoom, out roomList))
                {
                    int n2 = 0;
                    for (int i = 0; i < roomList.Count; i++)
                        if (roomList[i] == def) n2++;
                    if (n2 >= t.maxPerRoom) { if (meter) ModuleProbe.Hit(Slot); return false; }
                }
                bool ok = def.Worker.CanResolve(contextParams);
                if (meter) ModuleProbe.Hit(Slot);
                return ok;
            }
            catch (Exception)
            {
                fallbacks++;
                return true;
            }
        }

        // ── 转译：只替换谓词构造块，其余指令原样保留 ──────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body;
            List<CodeInstruction> snapshot;
            try
            {
                body = Copy(instructions);
                if (body == null) { fallbacks++; return instructions; }
                snapshot = new List<CodeInstruction>(body);
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9212 改写异常/" + Gate.Desc(e));
                return instructions;
            }
            if (State != null && State.Blocked) return body;
            try
            {
                Resolve();
                if (whereMethod == null || pickMethod == null || pushMethod == null || clearMethod == null
                    || cachedPredicateField == null || roomField == null || locals1Field == null
                    || threatParamsField == null || originalPredicateMethod == null)
                {
                    blocked++;
                    Gate.Block(State, "G9212 成员解析失败");
                    return body;
                }

                int anchor = -1;
                int anchors = 0;
                for (int i = 0; i < body.Count; i++)
                    if ((body[i].opcode == OpCodes.Call || body[i].opcode == OpCodes.Callvirt) && Equals(body[i].operand, pickMethod))
                    { anchors++; anchor = i; }
                if (anchors != 1)
                {
                    blocked++;
                    Gate.Block(State, "G9212 挑选点匹配数=" + anchors);
                    return body;
                }

                int w = -1;
                for (int i = anchor - 1; i >= 0; i--)
                    if ((body[i].opcode == OpCodes.Call || body[i].opcode == OpCodes.Callvirt) && Equals(body[i].operand, whereMethod))
                    { w = i; break; }
                if (w < 3)
                {
                    blocked++;
                    Gate.Block(State, "G9212 未找到谓词 Where 调用");
                    return body;
                }

                CodeInstruction ldLoc = body[w - 3];
                CodeInstruction ldftn = body[w - 2];
                CodeInstruction newObjPred = body[w - 1];
                ConstructorInfo ci = newObjPred.operand as ConstructorInfo;
                bool shapeOk = (ldLoc.opcode == OpCodes.Ldloc_S || ldLoc.opcode == OpCodes.Ldloc)
                    && ldftn.opcode == OpCodes.Ldftn && Equals(ldftn.operand, originalPredicateMethod)
                    && newObjPred.opcode == OpCodes.Newobj && ci != null && ci.DeclaringType == typeof(Func<ComplexThreat, bool>)
                    && ldftn.labels.Count == 0 && newObjPred.labels.Count == 0;
                if (!shapeOk)
                {
                    blocked++;
                    Gate.Block(State, "G9212 谓词构造块结构与预期不符");
                    return body;
                }

                List<CodeInstruction> repl = new List<CodeInstruction>();
                CodeInstruction first = new CodeInstruction(ldLoc.opcode, ldLoc.operand);
                first.labels.AddRange(ldLoc.labels);
                if (ldLoc.blocks != null) first.blocks.AddRange(ldLoc.blocks);
                repl.Add(first);
                repl.Add(new CodeInstruction(ldLoc.opcode, ldLoc.operand));
                repl.Add(new CodeInstruction(OpCodes.Ldfld, roomField));
                repl.Add(new CodeInstruction(ldLoc.opcode, ldLoc.operand));
                repl.Add(new CodeInstruction(OpCodes.Ldfld, locals1Field));
                repl.Add(new CodeInstruction(OpCodes.Ldfld, threatParamsField));
                repl.Add(new CodeInstruction(OpCodes.Call, pushMethod));
                repl.Add(new CodeInstruction(OpCodes.Ldsfld, cachedPredicateField));

                body.RemoveRange(w - 3, 3);
                body.InsertRange(w - 3, repl);

                int shiftedAnchor = anchor + (repl.Count - 3);
                body.Insert(shiftedAnchor + 1, new CodeInstruction(OpCodes.Call, clearMethod));

                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9212 改写异常/" + Gate.Desc(e));
                return snapshot;
            }
        }

        private static List<CodeInstruction> Copy(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            List<CodeInstruction> list = new List<CodeInstruction>();
            foreach (CodeInstruction c in instructions) list.Add(c);
            return list;
        }

        public static string Report()
        {
            return "G9212 predicate-calls=" + hits + " rewrites=" + rewrites + " blocked=" + blocked + " fallbacks=" + fallbacks;
        }

        // ── Validate：当前程序集自校准锚点 ───────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9212要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9212只在1.7取证";
            Resolve();
            if (targetMethod == null) return "G9212 目标方法缺失：LayoutWorkerComplex::SpawnThreats/6 参";
            if (targetMethod.IsStatic) return "G9212 极性失败：SpawnThreats 竟为静态方法";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 6) return "G9212 形参数量漂移：" + ps.Length;
            if (ps[0].ParameterType.Name != "LayoutStructureSketch" || ps[1].ParameterType.Name != "Map"
                || ps[2].ParameterType.Name != "IntVec3" || ps[3].ParameterType.Name != "Single"
                || ps[4].ParameterType.Name != "List`1" || ps[5].ParameterType.Name != "List`1")
                return "G9212 形参面漂移：" + ps[0].ParameterType.Name + "," + ps[1].ParameterType.Name + "," + ps[2].ParameterType.Name;

            if (displayType == null) return "G9212 闭包类型 <>c__DisplayClass21_1 未在当前 IL 中出现";
            if (roomField == null) return "G9212 闭包字段 room 缺失";
            if (locals1Field == null) return "G9212 闭包字段 CS$<>8__locals1 缺失";
            if (threatParamsField == null) return "G9212 嵌套闭包字段 threatParams 缺失";
            if (usedThreatsByRoomField == null || usedThreatsByRoomField.IsStatic == false)
                return "G9212 usedThreatsByRoom 非静态字段或缺失";
            if (tryGetRoomUsedThreatsMethod == null) return "G9212 TryGetRoomUsedThreats 缺失";
            if (tryGetRoomUsedThreats == null) return "G9212 TryGetRoomUsedThreats 委托构建失败";
            if (originalPredicateMethod == null) return "G9212 原谓词方法未在当前 IL 中定位";
            if (whereMethod == null || pickMethod == null || pushMethod == null || clearMethod == null)
                return "G9212 成员方法解析失败";

            IlCounts c = new IlCounts();
            if (!Scan(targetMethod, ref c)) return "G9212 目标方法体不可读（IL 解码失败）";
            if (c.PickCalls != 1) return "G9212 挑选调用点=" + c.PickCalls + "，要求1";
            if (c.WhereCalls != 2) return "G9212 Where 调用点=" + c.WhereCalls + "，要求2（初始 AddRange + 循环内）";
            if (c.PredicateCtors != c.WhereCalls)
                return "G9212 谓词构造点=" + c.PredicateCtors + " 与 Where 调用点=" + c.WhereCalls + " 不等，判据前提被破坏";
            if (c.DisplayCtors != 1) return "G1212 循环闭包构造点=" + c.DisplayCtors + "，要求1";
            if (c.LdftnToDisplay != 1) return "G9212 闭包方法引用点=" + c.LdftnToDisplay + "，要求1";
            if (c.RandomElementCalls != 1) return "G9212 rooms.RandomElement 调用点=" + c.RandomElementCalls + "，要求1";
            if (c.BackBranches != 1) return "G9212 回边数=" + c.BackBranches + "，要求1";

            IlCounts p = new IlCounts();
            if (originalPredicateMethod == null || !Scan(originalPredicateMethod, ref p))
                return "G9212 原谓词方法体不可读";
            if (p.CountCalls != 2) return "G9212 原谓词 Count 调用点=" + p.CountCalls + "，要求2（全房间 + 本房间）";
            if (p.TryGetCalls != 1) return "G9212 原谓词 TryGetRoomUsedThreats 调用点=" + p.TryGetCalls + "，要求1";
            if (p.CanResolveCalls != 1) return "G9212 原谓词 CanResolve 调用点=" + p.CanResolveCalls + "，要求1";
            if (p.MaxPerComplexLoads != 1) return "G9212 原谓词 maxPerComplex 读取点=" + p.MaxPerComplexLoads + "，要求1";
            if (p.MaxPerRoomLoads != 1) return "G9212 原谓词 maxPerRoom 读取点=" + p.MaxPerRoomLoads + "，要求1";
            if (p.PredicateDefCtors != 2) return "G9212 原谓词 Predicate<ComplexThreatDef> 构造点=" + p.PredicateDefCtors + "，要求2";

            MethodInfo tr = typeof(G9212).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>)) return "G9212 Transpiler 签名异常";
            return null;
        }

        private sealed class IlCounts
        {
            public int PickCalls, WhereCalls, PredicateCtors, DisplayCtors, LdftnToDisplay, RandomElementCalls, BackBranches;
            public int CountCalls, TryGetCalls, CanResolveCalls, MaxPerComplexLoads, MaxPerRoomLoads, PredicateDefCtors;
        }

        // 自写 IL 解码器：权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes，不手搓）
        
        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value & 0xFFFF;
                if (v < 0x100) one[v] = op;
                else if ((v >> 8) == 0xFE) two[v & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }

        private static bool Scan(MethodBase host, ref IlCounts c)
        {
            MethodBody body;
            try { body = host.GetMethodBody(); } catch (Exception) { return false; }
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return false;
            EnsureOpcodeTable();
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (i >= il.Length) return false;
                    op = twoByteOps[il[i++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) return false;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    if (i + 4 > il.Length) return false;
                    int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    MethodBase callee = null;
                    try { callee = host.Module.ResolveMethod(tok, null, null); } catch (Exception) { callee = null; }
                    if (callee != null)
                    {
                        string tn = callee.DeclaringType != null ? callee.DeclaringType.Name : "";
                        string nm = callee.Name;
                        if (op == OpCodes.Call && Equals(callee, pickMethod)) c.PickCalls++;
                        else if ((op == OpCodes.Call || op == OpCodes.Callvirt) && Equals(callee, whereMethod)) c.WhereCalls++;
                        else if (op == OpCodes.Newobj && callee.DeclaringType == typeof(Func<ComplexThreat, bool>)) c.PredicateCtors++;
                        else if (op == OpCodes.Newobj && displayType != null && callee.DeclaringType == displayType) c.DisplayCtors++;
                        else if (op == OpCodes.Newobj && callee.DeclaringType == typeof(Predicate<ComplexThreatDef>)) c.PredicateDefCtors++;
                        else if (op == OpCodes.Ldftn && displayType != null && callee.DeclaringType == displayType) c.LdftnToDisplay++;
                        else if (op == OpCodes.Call && tn == "GenCollection" && nm == "RandomElement") c.RandomElementCalls++;
                        else if (op == OpCodes.Call && tn == "GenCollection" && nm == "Count") c.CountCalls++;
                        else if (op == OpCodes.Call && tn == "LayoutWorkerComplex" && nm == "TryGetRoomUsedThreats") c.TryGetCalls++;
                        else if ((op == OpCodes.Callvirt || op == OpCodes.Call) && tn == "ComplexThreatWorker" && nm == "CanResolve") c.CanResolveCalls++;
                    }
                }
                else if (op.OperandType == OperandType.InlineField)
                {
                    if (i + 4 > il.Length) return false;
                    int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    FieldInfo fld = null;
                    try { fld = host.Module.ResolveField(tok, null, null); } catch (Exception) { fld = null; }
                    if (op == OpCodes.Ldfld && fld != null && fld.Name == "maxPerComplex") c.MaxPerComplexLoads++;
                    else if (op == OpCodes.Ldfld && fld != null && fld.Name == "maxPerRoom") c.MaxPerRoomLoads++;
                }
                else if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return false;
                    int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    i += 4 + 4 * cnt;
                    continue;
                }
                if (op.OperandType == OperandType.InlineBrTarget || op.OperandType == OperandType.ShortInlineBrTarget)
                {
                    int delta = op.OperandType == OperandType.ShortInlineBrTarget
                        ? (sbyte)il[i] : (il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24));
                    if (delta < 0) c.BackBranches++;
                }
                i += OperandSize(op);
            }
            return true;
        }
    }
}
