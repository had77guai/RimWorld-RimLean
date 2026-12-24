using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.MapSerializeUtility.SerializeUshort / SerializeByte / SerializeInt /
    // SerializeUint 为「把调用方的 Func<IntVec3,T> 适配成 Func<int,T>」而**每张网格**建一个闭包对象
    // + 一个委托，然后交给 Verse.DataSerializeUtility.SerializeX(int, Func<int,T>) 逐格取值。
    // 于是**每一格**都要多付一次纯委托间接跳转：
    //     DataSerializeUtility 循环体 → Func<int,T>.Invoke(i)        ← 这一跳是可以消掉的
    //                       → <SerializeX>b__0(i) → map.cellIndices.IndexToCell(i)
    //                       → Func<IntVec3,T>.Invoke(cell)          ← 这一跳由公开签名定死，消不掉
    
    // 62500 格×每图十余张字节/短整网格×存读两端，在本宿主上逐条属实（IL 实录见下）。
    //
    // ── 1.7 真程序集 IL 实录（解码器已自证）────────────
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    //
    
    
    
    
    
    
    
    //
    // ── 机制 ──────────────────────────────────────────────────────────────────────
    
    // `call DataSerializeUtility::SerializeX` 为止）整体换成 3 条
    
    
    // **内联**进来并**直接**调用调用方的 Func<IntVec3,T>：
    
    
    //   保留：每格 1 次 Func<IntVec3,T>.Invoke —— 由公开签名 SerializeUshort(Map, Func<IntVec3,T>)
    //         定死，要消就得改游戏公开 API；故**不宣称**消除它。
    // 字节序、数值截断（& 255）、数组长度（count*2 / count*1 / count*4）与原版逐位相同，
    // 产出的 byte[] 与原版**完全一致** ⇒ 存档字节不变。
    //
    // 为什么只能用 transpiler（按设计优先序选择）：
    //   ① postfix 观测做不到——分配与间接跳转都发生在原方法体内，返回时已经晚了；
    
    //   ③ 避开第三方 Mod 的挂载点：已排查的挂载点清单里
    //      MapSerializeUtility/SerializeUshort 均 0 命中；
    //   ⇒ 落到第④档 transpiler，并按既定约定带「锚点对不上 → 原样放行」的 fail-closed 降级。
    //
    
    //   逐格 Invoke），改这一处即消除全部调用点的该形态成本，**不需要动任何调用点**。
    
    //   本模块**整条覆盖**该点名路径；另覆盖同形的 SerializeByte/SerializeInt/SerializeUint
    
    //   读档侧 LoadUshort/LoadByte/LoadInt/LoadUint 是 Action<int,T> 写入器形态，
    //   **不在**覆盖范围，已写进「覆盖边界」段。
    // R3（安全阀）：见 ContractDescription 的「安全阀」段，全部 fail-closed。
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据是 IL 结构指纹，
    //   与 tick/帧常量无关；每次存或读一张地图的每张网格都会走一次，不存在触发频率不足的问题。
    [LeanModule("G1662", "地图网格序列化：内联逐格取值循环，消掉每格一跳委托间接调用", 2, HostGen.V17)]
    public static class G1662
    {
        public static ModuleState State;

        public const string ContractId = "G1662.D12.3.mapgrid-inline-cellloop.v1";

        public const string ContractDescription =
            "本模块消除的重复计算成本\n" +
            "Verse.MapSerializeUtility.SerializeUshort/SerializeByte/SerializeInt/SerializeUint 为了\n" +
            "把调用方的 Func<IntVec3,T> 适配成逐格下标用的 Func<int,T>，每张网格先 new 一个闭包对象、\n" +
            "再 new 一个委托，然后交给 DataSerializeUtility.SerializeX 逐格取值。于是每一格都要多付\n" +
            "一次纯委托间接跳转，外加一次 Map.cellIndices 的重新取址。\n" +
            "改什么：把这四个方法体内那 17 条指令的前 16 条整体换成一条对本模块 helper 的调用，\n" +
            "helper 把 DataSerializeUtility 的逐格循环内联进来，直接调用调用方的 Func<IntVec3,T>。\n" +
            "产出的 byte[] 与原版逐字节相同（小端、数值截断、数组长度全部照抄原版），存档内容不变。\n" +
            "\n" +
            "  （覆盖度复核：所指「每格一次外层委托调用+\n" +
            "  一次 IndexToCell+一次内层委托调用」三跳，本模块只消掉外层那一跳；内层委托\n" +
            "  （公开签名定死）与读档端均未消 ⇒ 按部分覆盖纪律降级）。\n" +
            "  本模块已消除的部分：SerializeUshort 的外层委托间接调用；另覆盖同形的\n" +
            "  SerializeByte/SerializeInt/SerializeUint 三个重载。\n" +
            "覆盖边界：读档侧 LoadUshort/LoadByte/LoadInt/LoadUint 不在本模块覆盖范围（它们是\n" +
            "  Action<int,T> 写入器形态，结构不同），本模块不声称消除它们的那一跳。\n" +
            "省掉什么：每格 1 次 Func<int,T>.Invoke 间接跳转 + 每格 1 次 cellIndices 取址；\n" +
            "  每张网格 2 次托管分配（闭包 + 委托）降为 0。\n" +
            "代价：格子取值委托的调用次数与顺序不变，读到的值不变；只少了中间的转发一跳。\n" +
            "  本机没有实测数字，开启属于实验。\n" +
            "安全阀（全部 fail-closed，任何一条不过就原样放行原版 IL 并 Block 自己）\n" +
            "  1. 宿主二进制版本必须已认证，且宿主代际必须是 1.7；\n" +
            "  2. 补丁靶的声明类型必须恰为 Verse.MapSerializeUtility；\n" +
            "  3. 四个 DataSerializeUtility.SerializeX 的**构造后全签名**必须都能解析出来，\n" +
            "     解析器本身不许退化成 null；\n" +
            "  4. 每个补丁靶的方法体必须恰 17 条指令，且逐条符合原版形态：首条 newobj 的目标是\n" +
            "     编译器生成的闭包类型且其 DeclaringType 是补丁靶的嵌套类型；第 2 条恰 stloc.0；\n" +
            "     第 16 条恰是 call DataSerializeUtility::SerializeX（且全方法命中数恰为 1）；\n" +
            "     末条恰 ret；方法体不得含异常处理子句；\n" +
            "  5. 负对照：Verse.Map::ExposeComponents 方法体内那四个 SerializeX 的 call 命中数必须为 0\n" +
            "     （证明本判据只认 MapSerializeUtility 自身，不会误伤别的类型）；\n" +
            "  6. 字节序自证：SelfTest 必须真跑一遍本模块的 Pack1/Pack2/Pack4 与一份独立的参考实现\n" +
            "     逐字节对拍且完全相等（防止手抄字节序抄错）；\n" +
            "  7. Gate.CanUse 为假 / 任一解析失败 / 任一异常 ⇒ 原样 return 原 body，\n" +
            "     绝不产出半截网格字节数组。";

        private static long rewrites, fallbacks, faults, standdowns;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：纯Transpiler安装期改写（把四个SerializeX方法体前16条改写为ldarg/call Grid* helper，helper无分支无Gate每调用守卫，无运行时补丁回调） ⇒ ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;

        // ── 指令条数指纹：1.7 实测，四个重载一致 ────────────────────────────────
        /// <summary>1.7 实测 MapSerializeUtility.SerializeX 四个重载方法体均为 17 条指令。</summary>
        private const int VanillaInstrs = 17;
        
        private const int CallIndex = 15;
        
        private const int RetIndex = 16;
        
        private const int ReplaceLen = CallIndex + 1;

        // ── 四个补丁靶 ──────────────────────────────────────────────────────────────
        private static readonly MethodInfo MsuUshort =
            AccessTools.Method(typeof(MapSerializeUtility), "SerializeUshort", new Type[] { typeof(Map), typeof(Func<IntVec3, ushort>) });
        private static readonly MethodInfo MsuByte =
            AccessTools.Method(typeof(MapSerializeUtility), "SerializeByte", new Type[] { typeof(Map), typeof(Func<IntVec3, byte>) });
        private static readonly MethodInfo MsuInt =
            AccessTools.Method(typeof(MapSerializeUtility), "SerializeInt", new Type[] { typeof(Map), typeof(Func<IntVec3, int>) });
        private static readonly MethodInfo MsuUint =
            AccessTools.Method(typeof(MapSerializeUtility), "SerializeUint", new Type[] { typeof(Map), typeof(Func<IntVec3, uint>) });

        // 构造后全签名取；⛔ 不用 MetadataToken 相等（跨程序集 MemberRef 与 MethodDef 恒不等）。
        private static readonly MethodInfo DsuUshort =
            AccessTools.Method(typeof(DataSerializeUtility), "SerializeUshort", new Type[] { typeof(int), typeof(Func<int, ushort>) });
        private static readonly MethodInfo DsuByte =
            AccessTools.Method(typeof(DataSerializeUtility), "SerializeByte", new Type[] { typeof(int), typeof(Func<int, byte>) });
        private static readonly MethodInfo DsuInt =
            AccessTools.Method(typeof(DataSerializeUtility), "SerializeInt", new Type[] { typeof(int), typeof(Func<int, int>) });
        private static readonly MethodInfo DsuUint =
            AccessTools.Method(typeof(DataSerializeUtility), "SerializeUint", new Type[] { typeof(int), typeof(Func<int, uint>) });

        private static readonly MethodInfo HelperUshort = AccessTools.Method(typeof(G1662), nameof(GridUshort));
        private static readonly MethodInfo HelperByte = AccessTools.Method(typeof(G1662), nameof(GridByte));
        private static readonly MethodInfo HelperInt = AccessTools.Method(typeof(G1662), nameof(GridInt));
        private static readonly MethodInfo HelperUint = AccessTools.Method(typeof(G1662), nameof(GridUint));

        public static MethodBase[] Targets()
        {
            var live = new List<MethodBase>();
            foreach (MethodInfo m in new[] { MsuUshort, MsuByte, MsuInt, MsuUint }) if (m != null) live.Add(m);
            return live.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        /// <summary>补丁靶 → （它调用的 DataSerializeUtility 方法，本模块的替换 helper）。</summary>
        private static bool Route(MethodBase target, out MethodInfo callee, out MethodInfo helper)
        {
            callee = null; helper = null;
            if (target == null) return false;
            if (target == MsuUshort) { callee = DsuUshort; helper = HelperUshort; }
            else if (target == MsuByte) { callee = DsuByte; helper = HelperByte; }
            else if (target == MsuInt) { callee = DsuInt; helper = HelperInt; }
            else if (target == MsuUint) { callee = DsuUint; helper = HelperUint; }
            return callee != null && helper != null;
        }

        
        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;
                t[key] = op;           
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    return 4 + 4 * BitConverter.ToInt32(il, at);
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodBase m)
        {
            var list = new List<CodeInstruction>();
            MethodBody body = m.GetMethodBody();
            if (body == null) return list;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return list;
            Module mod = m.Module;
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) break;
                    
                    
                    OpCode two; if (!OpTable.TryGetValue(0xFE00 + il[i + 1], out two)) break;
                    op = two; i += 2;
                }
                else
                {
                    OpCode one; if (!OpTable.TryGetValue((int)il[i], out one)) break;
                    op = one; i += 1;
                }
                int ol = OperandLen(op.OperandType, il, i);
                if (ol < 0 || i + ol > il.Length) break;
                object operand = null;
                OperandType ot = op.OperandType;
                if (ot == OperandType.InlineMethod || ot == OperandType.InlineField ||
                    ot == OperandType.InlineType || ot == OperandType.InlineTok)
                {
                    try { operand = mod.ResolveMember(BitConverter.ToInt32(il, i)); } catch { operand = null; }
                }
                else if (ot == OperandType.InlineString)
                {
                    try { operand = mod.ResolveString(BitConverter.ToInt32(il, i)); } catch { operand = null; }
                }
                else if (ot == OperandType.InlineI) operand = BitConverter.ToInt32(il, i);
                else if (ot == OperandType.InlineI8) operand = BitConverter.ToInt64(il, i);
                else if (ot == OperandType.InlineR) operand = BitConverter.ToDouble(il, i);
                else if (ot == OperandType.ShortInlineR) operand = BitConverter.ToSingle(il, i);
                else if (ot == OperandType.InlineVar || ot == OperandType.ShortInlineVar)
                    operand = (int)(ot == OperandType.InlineVar ? BitConverter.ToUInt16(il, i) : il[i]);
                else if (ot == OperandType.InlineBrTarget) operand = BitConverter.ToInt32(il, i);
                else if (ot == OperandType.ShortInlineBrTarget) operand = (int)il[i];
                else if (ot == OperandType.ShortInlineI) operand = (sbyte)il[i];
                else if (ot == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, i);
                    var sw = new int[n < 0 ? 0 : n];
                    for (int k = 0; k < sw.Length; k++) sw[k] = BitConverter.ToInt32(il, i + 4 + 4 * k);
                    operand = sw;
                }
                i += ol;
                list.Add(new CodeInstruction(op, operand));
            }
            return list;
        }

        /// <summary>数「call DataSerializeUtility::SerializeX」的命中数。</summary>
        private static int CountAnchor(List<CodeInstruction> body, MethodInfo callee)
        {
            int n = 0;
            foreach (CodeInstruction c in body) if (IL.Calls(c, callee)) n++;
            return n;
        }

        /// <summary>逐条形态判据。返回 null 表示通过；否则返回 Block 理由。</summary>
        private static string ShapeProblem(List<CodeInstruction> body, MethodBase target, MethodInfo callee)
        {
            if (body.Count != VanillaInstrs) return "指令数=" + body.Count + "，要求" + VanillaInstrs;
            if (body[0].opcode != OpCodes.Newobj) return "首条不是 newobj 闭包构造";
            var ctor = body[0].operand as ConstructorInfo;
            if (ctor == null) return "首条 newobj 的目标不是构造函数";
            // ⚠ 闭包是**嵌套**在补丁靶里的编译器生成类型。判「是补丁靶的嵌套类型」要用
            //   DeclaringType 相等，**不能**用 IsAssignableFrom —— 嵌套类型并不「可赋值给」外层类型。
            if (ctor.DeclaringType == null) return "闭包类型的声明类型取不到";
            if (ctor.DeclaringType.DeclaringType != target.DeclaringType)
                return "闭包类型不是补丁靶的嵌套类型";
            if (body[1].opcode != OpCodes.Stloc_0) return "第 2 条不是 stloc.0";
            if (!IL.Calls(body[CallIndex], callee)) return "第 " + (CallIndex + 1) + " 条不是预期的 DataSerializeUtility 调用";
            if (body[RetIndex].opcode != OpCodes.Ret) return "末条不是 ret";
            return null;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1662要求合同政策v4";
            // ⚠ 只认 HostGeneration（走 Core 的 KnownGameHashes 登记表，新旧两代 1.7 都放行）。
            //   ⛔ 不用已废弃的旧宿主指纹常量相等比较 —— 那个常量对应 **1.6** 宿主（5cf1b5be…），
            //   拿它判 1.7 模块必然恒假 ⇒ 恒 BLOCK（R01/R16/R19 正是这样被拦的）。
            if (Gate.HostGeneration != HostGen.V17) return "G1662仅在宿主代际 1.7 上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 4) return "G1662原MapSerializeUtility.SerializeX缺失，解析到" + targets.Length + "个";
            foreach (MethodBase t in targets)
            {
                if (t.DeclaringType != typeof(MapSerializeUtility)) return "G1662补丁靶声明类型不是Verse.MapSerializeUtility";
                MethodInfo callee, helper;
                if (!Route(t, out callee, out helper)) return "G1662补丁靶路由缺失:" + t.Name;
                if (callee.DeclaringType != typeof(DataSerializeUtility)) return "G1662锚点方法声明类型不是Verse.DataSerializeUtility";
                MethodBody mb = t.GetMethodBody();
                if (mb == null) return "G1662原方法体不可读:" + t.Name;
                if (mb.ExceptionHandlingClauses.Count != 0) return "G1662原方法体含异常处理子句，形态与实录不符:" + t.Name;
                List<CodeInstruction> body = Decode(t);
                if (CountAnchor(body, callee) != 1) return "G1662锚点匹配数≠1:" + t.Name;
                string p = ShapeProblem(body, t, callee);
                if (p != null) return "G1662形态判据失败:" + t.Name + "/" + p;
            }

            // 负对照：别的方法体里不该出现那四个 call（证明判据只认 MapSerializeUtility 自身）。
            MethodInfo other = AccessTools.Method(typeof(Map), "ExposeComponents", new Type[0]);
            if (other != null)
            {
                List<CodeInstruction> b2 = Decode(other);
                foreach (MethodInfo callee in new[] { DsuUshort, DsuByte, DsuInt, DsuUint })
                    if (callee != null && CountAnchor(b2, callee) != 0)
                        return "G1662负对照失败:Map::ExposeComponents 命中" + callee.Name;
            }

            string st = SelfTest();
            if (st != null) return "G1662字节序自证失败:" + st;
            return null;
        }

        // ── 机制自测：把本模块的字节序与一份独立参考实现逐字节对拍 ──────────────────
        /// <summary>返回 null 表示通过；否则返回失败描述。</summary>
        public static string SelfTest()
        {
            const int n = 4096;
            var u = new ushort[n];
            var uu = new uint[n];
            var b = new byte[n];
            for (int i = 0; i < n; i++)
            {
                u[i] = (ushort)(i * 2654435761u);
                uu[i] = (uint)i * 2654435761u;
                b[i] = (byte)(i * 7 + 1);
            }

            byte[] got2 = new byte[n * 2];
            byte[] got4 = new byte[n * 4];
            byte[] got1 = new byte[n];
            for (int i = 0; i < n; i++) { Pack2(got2, i, u[i]); Pack4(got4, i, uu[i]); Pack1(got1, i, b[i]); }

            byte[] want2 = new byte[n * 2];
            byte[] want4 = new byte[n * 4];
            for (int i = 0; i < n; i++)
            {
                // 独立参考：显式按位算术，不复用 Pack* 的任何一个表达式。
                want2[i * 2 + 0] = (byte)(u[i] % 256);
                want2[i * 2 + 1] = (byte)(u[i] / 256 % 256);
                want4[i * 4 + 0] = (byte)(uu[i] % 256);
                want4[i * 4 + 1] = (byte)(uu[i] / 256 % 256);
                want4[i * 4 + 2] = (byte)(uu[i] / 65536 % 256);
                want4[i * 4 + 3] = (byte)(uu[i] / 16777216 % 256);
            }
            for (int i = 0; i < n; i++) if (got1[i] != b[i]) return "Pack1@byte[" + i + "]";
            for (int i = 0; i < n * 2; i++) if (got2[i] != want2[i]) return "Pack2@ushort[" + (i / 2) + "]字节" + i;
            for (int i = 0; i < n * 4; i++) if (got4[i] != want4[i]) return "Pack4@uint[" + (i / 4) + "]字节" + i;
            return null;
        }

        // ── 替换用 helper（四个重载各一条；值类型走泛型会装箱，故逐条写死）───────────
        internal static void Pack1(byte[] arr, int i, byte v) { arr[i] = v; }
        internal static void Pack2(byte[] arr, int i, ushort v) { arr[i * 2] = (byte)(v & 255); arr[i * 2 + 1] = (byte)((v >> 8) & 255); }
        internal static void Pack4(byte[] arr, int i, uint v)
        {
            arr[i * 4 + 0] = (byte)(v & 255);
            arr[i * 4 + 1] = (byte)((v >> 8) & 255);
            arr[i * 4 + 2] = (byte)((v >> 16) & 255);
            arr[i * 4 + 3] = (byte)((v >> 24) & 255);
        }

        public static byte[] GridUshort(Map map, Func<IntVec3, ushort> reader)
        {
            int n = map.info.NumCells;
            var arr = new byte[n * 2];
            CellIndices ci = map.cellIndices;
            for (int i = 0; i < n; i++) Pack2(arr, i, reader(ci.IndexToCell(i)));
            return arr;
        }

        public static byte[] GridByte(Map map, Func<IntVec3, byte> reader)
        {
            int n = map.info.NumCells;
            var arr = new byte[n];
            CellIndices ci = map.cellIndices;
            for (int i = 0; i < n; i++) Pack1(arr, i, reader(ci.IndexToCell(i)));
            return arr;
        }

        public static byte[] GridInt(Map map, Func<IntVec3, int> reader)
        {
            int n = map.info.NumCells;
            var arr = new byte[n * 4];
            CellIndices ci = map.cellIndices;
            for (int i = 0; i < n; i++) Pack4(arr, i, unchecked((uint)reader(ci.IndexToCell(i))));
            return arr;
        }

        public static byte[] GridUint(Map map, Func<IntVec3, uint> reader)
        {
            int n = map.info.NumCells;
            var arr = new byte[n * 4];
            CellIndices ci = map.cellIndices;
            for (int i = 0; i < n; i++) Pack4(arr, i, reader(ci.IndexToCell(i)));
            return arr;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            try
            {
                if (State != null && State.Blocked) { fallbacks++; return body; }

                // 本 transpiler 会挂在 Targets() 的四个方法上；用锚点法认出「我是给谁改写的」。
                MethodBase target = null;
                MethodInfo callee = null, helper = null;
                int hits = 0;
                foreach (MethodBase t in Targets())
                {
                    MethodInfo c, h;
                    if (!Route(t, out c, out h)) continue;
                    int n = 0;
                    foreach (CodeInstruction ci in body) if (IL.Calls(ci, c)) n++;
                    if (n == 1) { target = t; callee = c; helper = h; hits++; }
                }
                if (hits != 1 || target == null) { standdowns++; return body; }

                string shape = ShapeProblem(body, target, callee);
                if (shape != null)
                {
                    standdowns++;
                    Gate.Block(State, "G1662形态判据失败/" + shape);
                    return body;                                  // ← 原样放行，绝不产出半截网格
                }

                
                
                body.RemoveRange(0, ReplaceLen);
                body.Insert(0, new CodeInstruction(OpCodes.Ldarg_0));
                body.Insert(1, new CodeInstruction(OpCodes.Ldarg_1));
                body.Insert(2, new CodeInstruction(OpCodes.Call, helper));
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1662改写/" + Gate.Desc(e));
                return body;
            }
        }

        public static void Clear()
        {
            rewrites = 0; fallbacks = 0; faults = 0; standdowns = 0;
        }

        public static string Report()
        {
            return "G1662 改写=" + rewrites + "｜放行=" + fallbacks + "｜立正=" + standdowns + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1662 改写=" + rewrites + "｜放行=" + fallbacks + "｜立正=" + standdowns + "｜故障=" + faults;
        }
    }
}
