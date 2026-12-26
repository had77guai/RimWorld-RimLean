using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.SketchGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9232", "纪念碑草图谓词静态化与长度缓存", 3, HostGen.V17),
     HarmonyPatch(typeof(SketchResolver_Monument), "ResolveInt", new Type[] { typeof(SketchResolveParams) })]
    public static class G9232
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号(716)，打点见 PushShape/StaticPredicate/CachedLength（Transpiler 插入/替换的运行时助手）；无 Fallback 分支（Probe.S2SlotsReady 门控）。
        private const int Slot = 715;
        public const string ContractId = "G9232.sketchgen.monument-resolveint-static-predicate.v1";
        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.SketchGen.SketchResolver_Monument::ResolveInt(RimWorld.SketchGen.SketchResolveParams)@0x0600D394。" +
            "Transpiler 只做两处：①谓词创建段（newobj DisplayClass1_1 → stfld shape → ldftn b__2 → newobj Func<int,int,bool>）" +
            "换成「ldnull + ldftn 静态谓词」，shape 与两维长度先压入 ThreadStatic 深度槽；②体内 6 处 Array.GetLength 改走单槽 memo。" +
            "部分覆盖：Enumerable 四点（Where/FirstOrDefault）、Rand.Range/Chance/Bool、两次 Generate、全部 AddThing 与双层循环临时 IntVec3 原样执行，不在本次改写面内，Rand 次数与顺序不变。" +
            "锚点三元组全程序集唯一命中（实测 1）；任一计数不符即 Block 并原样放行（fail-safe）。COLD_BOOT 触发，与六维等价判据一致。";

        private static MethodBase targetMethod;
        private static Type dc11Type;
        private static MethodInfo b2Method;
        private static MethodInfo pushShapeMethod;
        private static MethodInfo cachedLengthMethod;
        private static MethodInfo staticPredicateMethod;
        private static bool resolved;

        // 静态字段不给初值：不生成 .cctor，懒初始化于 PushShape。单线程主线程语境，但以 ThreadStatic 隔离。
        [ThreadStatic] private static bool[][,] tsShapes;
        [ThreadStatic] private static int[] tsLen0;
        [ThreadStatic] private static int[] tsLen1;
        [ThreadStatic] private static int tsDepth;
        [ThreadStatic] private static Array memoArray;
        [ThreadStatic] private static int memoLen0;
        [ThreadStatic] private static int memoLen1;
        private const int SlotDepth = 4;

        private static long calls;
        private static long predicateHits;
        private static long lengthHits;
        private static long guardedFallbacks;
        private static int transpiled;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(SketchResolver_Monument), "ResolveInt", new Type[] { typeof(SketchResolveParams) });
            dc11Type = typeof(SketchResolver_Monument).GetNestedType("<>c__DisplayClass1_1", BindingFlags.NonPublic | BindingFlags.Public);
            if (dc11Type != null)
                b2Method = dc11Type.GetMethod("<ResolveInt>b__2", BindingFlags.NonPublic | BindingFlags.Instance);
            pushShapeMethod = AccessTools.Method(typeof(G9232), "PushShape");
            cachedLengthMethod = AccessTools.Method(typeof(G9232), "CachedLength");
            staticPredicateMethod = AccessTools.Method(typeof(G9232), "StaticPredicate");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9232 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9232 目标方法 ResolveInt(SketchResolveParams) 缺失";
            if (targetMethod.IsStatic) return "G9232 目标方法极性异常：应为实例方法（实测 mdStatic=false）";
            if (!targetMethod.IsVirtual) return "G9232 目标方法极性异常：应为虚方法（protected override）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G9232 目标方法签名异常：应返回 void";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(SketchResolveParams)) return "G9232 目标方法形参异常";
            if (dc11Type == null || b2Method == null) return "G9232 闭包类型 DisplayClass1_1 或 b__2 缺失";
            if (b2Method.IsStatic) return "G9232 b__2 极性异常：应为实例方法（捕获 shape 的闭包方法）";
            if (pushShapeMethod == null || cachedLengthMethod == null || staticPredicateMethod == null) return "G9232 静态谓词三件缺失";
            if (!pushShapeMethod.IsStatic || !cachedLengthMethod.IsStatic || !staticPredicateMethod.IsStatic) return "G9232 静态谓词三件极性异常：必须全为静态方法";
            
            int b2Ldftn, dcNewobj, shapeStore, getLength;
            string walkErr = WalkIlCounts(mi, out b2Ldftn, out dcNewobj, out shapeStore, out getLength);
            if (walkErr != null) return walkErr;
            if (b2Ldftn != 1 || dcNewobj != 1 || shapeStore != 1)
                return "G9232 谓词创建三元组命中数异常 ldftn=" + b2Ldftn + " dcCtor=" + dcNewobj + " shapeStore=" + shapeStore + "，要求三者同为 1";
            if (getLength < 2 || (getLength % 2) != 0)
                return "G9232 GetLength 计数异常 getLength=" + getLength + "，要求成对且 ≥2（实测 6）";
            return null;
        }

        private static void EnsureSlots()
        {
            if (tsShapes == null)
            {
                // 用 CreateInstance 建锯齿数组（元素为 bool[,]）：避免 new bool[n][,] 语法的歧义，该写法在本工程无先例。
                tsShapes = (bool[][,])Array.CreateInstance(typeof(bool[,]), SlotDepth);
                tsLen0 = new int[SlotDepth];
                tsLen1 = new int[SlotDepth];
                tsDepth = 0;
            }
        }

        
        private static void PushShape(bool[,] shape)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                EnsureSlots();
                int slot = tsDepth < SlotDepth ? tsDepth : SlotDepth - 1;
                tsShapes[slot] = shape;
                tsLen0[slot] = shape.GetLength(0);
                tsLen1[slot] = shape.GetLength(1);
                if (tsDepth < SlotDepth) tsDepth++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9232", e); guardedFallbacks++; }
        }

        // b__2 的静态等价体：x>=0 && z>=0 && x<len0 && z<len1 && shape[x,z]。原 b__2 永不抛（除 shape 为 null 时必崩），此处 catch 返回 false 仅在原版必崩场景生效。
        private static bool StaticPredicate(int x, int z)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                predicateHits++;
                if (tsShapes == null || tsDepth <= 0) { if (meter) ModuleProbe.Miss(Slot); return false; }
                int slot = tsDepth - 1;
                bool[,] shape = tsShapes[slot];
                if (shape == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (meter) ModuleProbe.Hit(Slot);
                return x >= 0 && z >= 0 && x < tsLen0[slot] && z < tsLen1[slot] && shape[x, z];
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9232", e); guardedFallbacks++; return false; }
        }

        // 单槽 memo：同一数组的重复 GetLength 命中缓存；数组身份由 ReferenceEquals 校验，跨数组回落直算。维度非 0/1 时回落原生直算以保持原版异常语义。
        private static int CachedLength(Array array, int dimension)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (dimension != 0 && dimension != 1) { if (meter) ModuleProbe.Miss(Slot); return array.GetLength(dimension); }
                if (!object.ReferenceEquals(memoArray, array))
                {
                    memoArray = array;
                    memoLen0 = array.GetLength(0);
                    memoLen1 = array.GetLength(1);
                }
                lengthHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return dimension == 0 ? memoLen0 : memoLen1;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9232", e); guardedFallbacks++; return array.GetLength(dimension); }
        }

        // 安全读取局部变量索引：operand 可能是 int 或 LocalBuilder；其余返回 -1（不抛异常，不做 Convert.ToInt32 强转）。
        private static int SafeLocalIndex(object operand)
        {
            if (operand == null) return -1;
            if (operand is int i) return i;
            var lb = operand as System.Reflection.Emit.LocalBuilder;
            if (lb != null) return lb.LocalIndex;
            Type opType = operand.GetType();
            if (opType.Name == "LocalBuilder")
            {
                System.Reflection.PropertyInfo idxProp = opType.GetProperty("LocalIndex");
                if (idxProp != null && idxProp.GetValue(operand) is int vi) return vi;
            }
            return -1;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照（Core.cs IL.Copy 同款）：pristine 为未改副本供一切守卫失败回落，
            // body 为工作副本供就地改写；入参指令对象全程不触碰（浅拷贝别名污染修复）。
            List<CodeInstruction> pristine = null;
            try
            {
                Resolve();
                pristine = IL.Copy(instructions);
                List<CodeInstruction> body = IL.Copy(pristine);
                calls++;
                if (State == null || State.Blocked || !State.Active) return pristine;
                if (targetMethod == null || b2Method == null || pushShapeMethod == null) return pristine;

                
                int dcAt = -1, shapeStoreAt = -1, ldftnAt = -1, funcCtorAt = -1, localSlot = -1;
                int hits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    ConstructorInfo ctor = body[i].opcode == OpCodes.Newobj ? body[i].operand as ConstructorInfo : null;
                    if (ctor == null || ctor.DeclaringType != dc11Type) continue;
                    int j1 = FindStfldShape(body, i);
                    int j2 = j1 >= 0 ? FindLdftnB2(body, j1) : -1;
                    int j3 = j2 >= 0 ? FindFunc3Ctor(body, j2) : -1;
                    if (j1 < 0 || j2 < 0 || j3 < 0) continue;
                    hits++;
                    dcAt = i; shapeStoreAt = j1; ldftnAt = j2; funcCtorAt = j3;
                    localSlot = SafeLocalIndex(body[i + 1].operand);
                    break;
                }
                if (hits != 1 || localSlot < 0) { guardedFallbacks++; return pristine; }

                FieldInfo shapeField = body[shapeStoreAt].operand as FieldInfo;
                if (shapeField == null) return pristine;

                
                body.Insert(shapeStoreAt + 1, new CodeInstruction(OpCodes.Call, pushShapeMethod));
                body.Insert(shapeStoreAt + 1, new CodeInstruction(OpCodes.Ldfld, shapeField));
                body.Insert(shapeStoreAt + 1, new CodeInstruction(OpCodes.Ldloc, localSlot));
                ldftnAt += 3; funcCtorAt += 3;
                // 锚点健全性复核：插入后 dcCtor 与 Func 构造指令仍应在原相对位置（同时保证 dcAt/funcCtorAt 被真实读取）。
                if (body[dcAt].opcode != OpCodes.Newobj || body[funcCtorAt].opcode != OpCodes.Newobj)
                {
                    guardedFallbacks++;
                    return pristine;
                }

                
                CodeInstruction ldlocInstr = body[ldftnAt - 1];
                ldlocInstr.opcode = OpCodes.Ldnull;
                ldlocInstr.operand = null;
                body[ldftnAt].operand = staticPredicateMethod;

                
                int replaced = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    MethodInfo m = body[i].operand as MethodInfo;
                    if (body[i].opcode == OpCodes.Callvirt && m != null && m.Name == "GetLength" && m.DeclaringType == typeof(Array))
                    {
                        body[i].opcode = OpCodes.Call;
                        body[i].operand = cachedLengthMethod;
                        replaced++;
                    }
                }
                if (replaced < 2 || (replaced % 2) != 0) return pristine;

                transpiled++;
                return body;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9232", e); guardedFallbacks++; return pristine != null ? pristine : instructions; }
        }

        private static int FindStfldShape(List<CodeInstruction> body, int from)
        {
            for (int i = from + 1; i < body.Count && i <= from + 40; i++)
            {
                FieldInfo f = body[i].operand as FieldInfo;
                if (body[i].opcode == OpCodes.Stfld && f != null && f.DeclaringType == dc11Type && f.Name == "shape") return i;
            }
            return -1;
        }

        private static int FindLdftnB2(List<CodeInstruction> body, int from)
        {
            for (int i = from + 1; i < body.Count && i <= from + 10; i++)
            {
                MethodInfo m = body[i].operand as MethodInfo;
                if (body[i].opcode == OpCodes.Ldftn && m == b2Method) return i;
            }
            return -1;
        }

        private static int FindFunc3Ctor(List<CodeInstruction> body, int from)
        {
            for (int i = from + 1; i < body.Count && i <= from + 3; i++)
            {
                ConstructorInfo c = body[i].operand as ConstructorInfo;
                if (body[i].opcode == OpCodes.Newobj && c != null && c.DeclaringType == typeof(Func<int, int, bool>)) return i;
            }
            return -1;
        }

        
        private static string WalkIlCounts(MethodInfo mi, out int b2Ldftn, out int dcNewobj, out int shapeStore, out int getLength)
        {
            b2Ldftn = 0; dcNewobj = 0; shapeStore = 0; getLength = 0;
            try
            {
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                int b2Token = b2Method.MetadataToken;
                ConstructorInfo dcCtor = dc11Type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                int dcToken = dcCtor != null ? dcCtor.MetadataToken : -1;
                FieldInfo shapeFi = dc11Type.GetField("shape", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                int shapeToken = shapeFi != null ? shapeFi.MetadataToken : -1;
                int[] step = BuildStepTable();
                int p = 0;
                while (p < il.Length)
                {
                    int opValue = il[p];
                    bool wide = opValue == 0xFE;
                    if (wide) opValue = 256 + il[p + 1];
                    int size = step[opValue];
                    int operandAt = p + (wide ? 2 : 1);
                    int operandSize = size - (wide ? 2 : 1);
                    if (wide && il[p + 1] == 0x06) 
                    {
                        int tok = ReadI4(il, operandAt);
                        if (tok == b2Token) b2Ldftn++;
                    }
                    if (operandSize == 4)
                    {
                        int tok = ReadI4(il, operandAt);
                        byte op1 = il[p];
                        if (op1 == 0x73 && tok == dcToken) dcNewobj++;
                        else if (op1 == 0x7D && tok == shapeToken) shapeStore++; 
                        else if (op1 == 0x6F || op1 == 0x28)
                        {
                            MemberInfo mem = null;
                            try { mem = mi.Module.ResolveMember(tok); } catch (Exception e) { Probe.ReportException(Slot, "G9232", e); mem = null; }
                            if (mem != null && mem.Name == "GetLength" && mem.DeclaringType == typeof(Array)) getLength++;
                        }
                    }
                    p += size;
                    if (size <= 0) return "G9232 IL 游走失败：步表异常";
                }
                return null;
            }
            catch (Exception ex) { return "G9232 IL 游走异常：" + ex.GetType().Name; }
        }

        private static int ReadI4(byte[] b, int at) { return BitConverter.ToInt32(b, at); }

        private static int[] BuildStepTable()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand = 0;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.InlineString: operand = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = -1; break;
                    default: operand = 4; break;
                }
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = (oc.Size == 2 ? 2 : 1) + operand;
            }
            return t;
        }

        public static string Report()
        {
            return "G9232 调用=" + calls + " 已转译=" + transpiled + " 谓词=" + predicateHits + " 长度查询=" + lengthHits + " 回落=" + guardedFallbacks;
        }
    }
}
