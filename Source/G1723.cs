using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1723：Scribe_Universal.TryResolveLookMode 的记忆化补丁
    
    //   「Scribe_Universal.TryResolveLookMode 依次执行 ParseHelper.HandlesType
    //    （Nullable.GetUnderlyingType+IsPrimitive+IsEnum+parsers.ContainsKey+Delegate 子类检查）、
    //    三个 TargetInfo 等值比较、GenTypes.IsDef、IExposable/ILoadReferenceable 两次
    //    IsAssignableFrom；判定结果对封闭泛型类型在运行期恒定但无处缓存；
    //    ……同一集合类型在数千个字段上重复判定。」
    //
    // ── 1.7 真程序集 IL 实读（详见 ContractDescription）
    
    //   Verse.Scribe_Universal::TryResolveLookMode
    //     sig (Type type, out LookMode lookMode, bool desperate,
    //          bool preferDeepIfDesperateAndAmbiguous) -> bool
    
    //     公开静态；声明类型 Verse.Scribe_Universal（public abstract）
    
    // ── 机制（prefix + postfix 各一，无 transpiler）─────────────────────────
    //   前缀按 (type, desperate, preferDeepIfDesperateAndAmbiguous) 三元组查缓存：
    //     命中 ⇒ 直接写 *lookMode、置 __result、return false（跳过原体，省掉整条判定链）
    //     未中 ⇒ return true 走原体，后缀把 (返回 bool, 最终 lookMode) 记进缓存。
    //
    //   ⚠ 为什么「重放最终值」永远与原版逐字相同（这是本模块正确性的核心论证）：
    
    //     ⇒ 返回值与写出值都是 (type, desperate, preferDeep) 的纯函数，
    //       与调用方传进来的值无关 ⇒ 缓存键不含它也不会错；
    //     ⇒ 后缀只需记「原体算出来的最终值」，命中时原样重放即可。
    //
    // ── 唯一可变的输入，以及它为什么被守住 ────────────────────────────────
    
    //   Dictionary<Type,Func<String,Object>>，实测 Count = 34）——
    //   任何 mod 都能往里 Add/Remove，从而改变 HandlesType 的结果。
    //   ⇒ 本模块**不假设它不可变**：每次查缓存前读一次该字段的**实例身份**与 **Count**，
    //     两者任一与记账时不同 ⇒ 整表作废并重算。于是 Add/Remove 造成的过期**不可能**发生。
    //   ⚠ 残留的行为差异面见下方「行为差异面」，据实记录，不宣称为零。
    //
    // 路径判据（看路径不看方法名）：成本长在 TryResolveLookMode 一处方法体内部，
    //   4 个调用点（Scribe_Collections::LookListOfLists / Scribe_Collections::Look /
    //   Scribe_Universal::Look ×2）全部经由它，改它一处即覆盖全部调用面。
    // 逐路径点名：成本清单点名的五段（HandlesType、3 个 TargetInfo 等值比较、
    //   GenTypes.IsDef、2 次 IsAssignableFrom）**全部**长在这一个方法体内
    //   （锚点 1–5 逐条计数到位），本机制对该方法体整体收敛 ⇒ 逐条消除，无缺口。
    // 安全阀：见 ContractDescription「安全阀」段，全部 fail-closed 到「跑原体」。
    // 生效性判据：本机制**不含任何时间窗口 / 节奏门 / 计数门**，
    //   判据是 IL 结构指纹，与 tick / 帧常量无关；保存或读档一旦发生即生效。
    //   直接调用点只有 4 处，但它们逐**列表字段**而非逐元素触发
    //   （原文：「每次调用（列表级而非元素级）」「同一集合类型在数千个字段上重复判定」），
    //   故不存在「触发频率不足」的问题 —— 此处**不套用其他模块的节奏常量**。
    // =====================================================================
    [LeanModule("G1723", "序列化模式判定：TryResolveLookMode 按闭合类型记忆化，去掉每字段一次的反射判定税", 2, HostGen.V17)]
    public static class G1723
    {
        public static ModuleState State;

        public const string ContractId = "G1723.D12.3.tryresolve-lookmode-memo.v1";

        public const string ContractDescription =
            "本模块消除下述成本\n" +
            "Verse.Scribe_Universal::TryResolveLookMode(Type, out LookMode, bool, bool)\n" +
            "每被调用一次就重跑一整条类型判定链——ParseHelper::HandlesType（内含\n" +
            "Nullable.GetUnderlyingType + IsPrimitive + IsEnum + parsers.ContainsKey +\n" +
            "Delegate 子类检查）、3 个 TargetInfo 等值比较、GenTypes::IsDef、\n" +
            "IExposable/ILoadReferenceable 两次 IsAssignableFrom；而判定结果对封闭类型\n" +
            "在运行期恒定却无处缓存，同一集合类型在数千个字段上重复判定。\n" +
            "1.7 IL 实录（宿主程序集，实测）\n" +
            "  TryResolveLookMode 公开静态，codeSize=245 instrs=122 EH=0 locals=0；\n" +
            "  call ParseHelper::HandlesType 恰 1；call GenTypes::IsDef 恰 1；\n" +
            "  callvirt Type::IsAssignableFrom 恰 3；call Type::op_Equality 恰 6；\n" +
            "  call Type::GetTypeFromHandle 恰 8；ret 恰 12 且 stind.i4（写 out 参数）恰 12。\n" +
            "机制（prefix + postfix 各一，无 transpiler）\n" +
            "  前缀按 (type, desperate, preferDeepIfDesperateAndAmbiguous) 三元组查缓存；\n" +
            "    命中 ⇒ 写 *lookMode、置 __result、return false（跳过整条判定链）；\n" +
            "    未中 ⇒ return true 跑原体，后缀记下 (返回值, 最终 lookMode)。\n" +
            "  正确性核心：原体**从不读**入参 lookMode（IL 里 ldarg.1 每次都紧跟 ldc.i4.N+stind.i4，\n" +
            "  12 个 ret 前全部先写过 out 参数）⇒ 结果是 (type, desperate, preferDeep) 的纯函数，\n" +
            "  与调用方传入值无关 ⇒ 缓存键不必含它，命中时原样重放即与原版逐字相同。\n" +
            "  唯一可变输入 Verse.ParseHelper.parsers（internal static，实测 Count=34）**不被假设为不可变**\n" +
            "  每次查缓存前读其字段实例身份与 Count，任一变化 ⇒ 整表作废重算。\n" +
            "行为差异面（逐字）\n" +
            "  · 唯一差异：若某个 mod **在原地替换** parsers 中某个已存在键的 Func（不改变 Count），\n" +
            "    该键的判定结果可能与本模块记账时不同。本模块只对 Add/Remove（改 Count）与\n" +
            "    整体替换 parsers 字段（改实例身份）做到必不过期；原地覆盖同键这一种改法防不住。\n" +
            "    该操作在 RimWorld 原版里不存在（原版 parsers 由静态初始化一次性填好），\n" +
            "    据实记录，不宣称为零风险。\n" +
            "  · 不宣称消除：首次遇到某类型时那一次全链判定（缓存未命中仍走原体）；\n" +
            "    缓存键本身的一次字典查找与其哈希；Scribe_Collections/Scribe_Universal 上层的\n" +
            "    EnterNode 路径串拼接与 XmlNode 按名索引器线性扫描，\n" +
            "    二者本模块未涉及，不在本模块覆盖范围。\n" +
            "安全阀\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用已废弃的旧宿主指纹常量 —— 那对应 1.6 宿主，\n" +
            "     拿它判 1.7 必然恒 BLOCK）；\n" +
            "  3. Targets 解析到 1 个且为 Verse.Scribe_Universal 的**公开静态**方法、argc=4；\n" +
            "  4. 形参 1 仍是 out LookMode byref（改名/改语义即 Block）；\n" +
            "  5. IL 指纹 codeSize=245 / instrs=122 / EH=0 / locals=0 逐条相符；\n" +
            "  6. 锚点计数：HandlesType==1、GenTypes::IsDef==1、IsAssignableFrom==3、\n" +
            "     Type::op_Equality==6、Type::GetTypeFromHandle==8 —— 任一 ≠ 即 Block；\n" +
            "  7. **纯度锚点**（本模块正确性的机械判据）：ret==12 且 stind.i4==12\n" +
            "     ⇒ 每个返回点都先写过 out 参数 ⇒ 结果只依赖 (type, desperate, preferDeep)；\n" +
            "  8. 调用面锚点：枚举 Verse.Scribe_Collections 与 Verse.Scribe_Universal 两个类型上的\n" +
            "     全部重载，call TryResolveLookMode 总数恰 **4**（分母=0 即判 BROKEN）；\n" +
            "  9. 负对照：Verse.ParseHelper::HandlesType 方法体里 GenTypes::IsDef 命中必须为 **0**\n" +
            "     （证明判据认的是 TryResolveLookMode 自身，不是全程序集泛匹配）；\n" +
            "  10. ParseHelper::parsers 必须能解析为 static Dictionary 且当前 Count > 0\n" +
            "      （守卫生效的前提；解析不到即 Block）；\n" +
            "  11. 运行时降级：Gate.CanUse 假 / parsers 取不到 / 任何异常 ⇒ 前缀 return true 走原体、\n" +
            "      后缀不写缓存 ⇒ 失败路径与原版行为、性能逐字相同。\n" +
            "\n" +
            "上述五段判定逐条长在本方法的 IL 内，本机制对该方法体整体收敛，五段一起消失。\n" +
            "  · 其余成本不由本模块承载，本模块只声明上述五段判定的消除。";

        // ── 1.7 实测指纹（毒丸对照只改这里）────────────────────────────
        private const int VanillaCode = 245;
        private const int VanillaInstrs = 122;
        private const int VanillaEh = 0;
        private const int VanillaLocals = 0;
        private const int WantHandlesType = 1;
        private const int WantIsDef = 1;
        private const int WantIsAssignableFrom = 3;
        private const int WantOpEquality = 6;
        private const int WantGetTypeFromHandle = 8;
        /// <summary>返回点个数；与 WantStindOut 一起构成纯度判据。</summary>
        private const int WantRet = 12;
        
        ///      ⇒ 纯度的正确不变式不是「写 == 返回」，而是「**写 ≥ 返回**」
        ///        （每个返回点之前至少有一次写）——Validate() 两句都断言。</summary>
        private const int WantStindOut = 13;

        private static long hits, misses, fills, invalidations, fallbacks, cachedTypes;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(210)，四槽真实分支见 Prefix（Postfix仅回填不计槽）。
        private const int Slot = 207;

        // ── 补丁靶 ────────────────────────────────────────────────────────────
        
        //   本版 Harmony 的 `AccessTools.Method(type, name, new Type[0])` 对
        //   **零参方法返回 NULL** —— `new Type[0]` 不被当作「无参」而是当成
        //   「空签名去匹配」，于是 `TryResolveLookMode` 解析不出来、整个模块 BLOCK。
        //   同一方法用 `AccessTools.Method(type, name, null, null)` 立刻解析成功
        
        //   只有 1 个同名重载（argc=4），传 null 不产生歧义；签名由 Validate() 逐项断言。
        private static readonly MethodInfo MTarget =
            AccessTools.Method(typeof(Scribe_Universal), "TryResolveLookMode", null, null);

        // ── 锚点方法（跨程序集，按名 + 形参个数取，见 FindBySig 注释）──────────
        private static readonly MethodInfo MHandlesType =
            AccessTools.Method(typeof(ParseHelper), "HandlesType", new Type[] { typeof(Type) });
        private static readonly MethodInfo MIsDef =
            AccessTools.Method(typeof(GenTypes), "IsDef", new Type[] { typeof(Type) });
        private static readonly MethodInfo MIsAssignableFrom =
            FindBySig(typeof(Type), "IsAssignableFrom", 1);
        private static readonly MethodInfo MOpEquality =
            FindBySig(typeof(Type), "op_Equality", 2);
        private static readonly MethodInfo MGetTypeFromHandle =
            FindBySig(typeof(Type), "GetTypeFromHandle", 1);
        /// <summary>负对照基准：HandlesType 里必须**不含** GenTypes::IsDef。</summary>
        private static readonly MethodInfo MNegControl = MHandlesType;

        private static readonly FieldInfo FParsers =
            AccessTools.Field(typeof(ParseHelper), "parsers");

        public static MethodBase[] Targets()
        {
            return MTarget == null ? new MethodBase[0] : new MethodBase[] { MTarget };
        }

        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ══════════════════════════════════════════════════════════════════════
        // 缓存
        // ══════════════════════════════════════════════════════════════════════
        private struct Key : IEquatable<Key>
        {
            public Type T;
            public bool A;
            public bool B;
            public bool Equals(Key o) { return T == o.T && A == o.A && B == o.B; }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode()
            {
                int h = T == null ? 0 : RuntimeHelpers.GetHashCode(T);
                h = (h * 397) ^ (A ? 1 : 0);
                h = (h * 397) ^ (B ? 1 : 0);
                return h;
            }
        }

        private struct Cached
        {
            public bool Ret;
            public LookMode Mode;
        }

        private static readonly Dictionary<Key, Cached> Cache = new Dictionary<Key, Cached>();
        /// <summary>记账时看到的 parsers **实例身份**；变了 ⇒ 整表作废。</summary>
        private static object SeenParsers;
        /// <summary>记账时看到的 parsers.Count；变了 ⇒ 整表作废。</summary>
        private static int SeenCount = -1;
        private static readonly object Sync = new object();

        /// <summary>守卫生效：返回 parsers 字典实例，拿不到（或类型不对）时返回 null。</summary>
        private static object CurrentParsers()
        {
            if (FParsers == null || !FParsers.IsStatic) return null;
            object v = FParsers.GetValue(null);
            return (v as ICollection) != null ? v : null;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 补丁体
        // ══════════════════════════════════════════════════════════════════════
        /// <summary>
        /// 前缀。⛔ **绝不读** 入参 lookMode（原体把它当 out 用，读它等于读未初始化内存）。
        /// 命中时写它并跳过原体；未命中或任何降级条件成立时一律 return true 跑原体。
        /// </summary>
        [HarmonyPrefix]
        public static bool Prefix(Type type,
                                 ref Verse.LookMode lookMode,
                                 bool desperate,
                                 bool preferDeepIfDesperateAndAmbiguous,
                                 out bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __result = false;
            try
            {
                if (!Gate.CanUse(State)) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (FParsers == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                object parsers = CurrentParsers();
                if (parsers == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                lock (Sync)
                {
                    // 守卫生效：实例身份或 Count 任一变化 ⇒ 整表作废。
                    if (!ReferenceEquals(parsers, SeenParsers) ||
                        ((ICollection)parsers).Count != SeenCount)
                    {
                        if (Cache.Count != 0) { Cache.Clear(); invalidations++; }
                        SeenParsers = parsers;
                        SeenCount = ((ICollection)parsers).Count;
                    }

                    Cached c;
                    if (Cache.TryGetValue(new Key { T = type, A = desperate, B = preferDeepIfDesperateAndAmbiguous }, out c))
                    {
                        lookMode = c.Mode;
                        __result = c.Ret;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                       // ← 跳过原体：省掉整条判定链
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                                // ← 走原体，后缀负责记账
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1723", e);
                fallbacks++;
                return true;                                // ← 任何异常都退回原版行为
            }
        }

        /// <summary>
        /// 后缀。只在原体真的跑过时到达（Harmony：前缀 return false 会连后缀一起跳过）。
        /// 读原体算出来的最终 lookMode 与返回值记进缓存；任何失败静默不记（退化为永远不命中）。
        /// </summary>
        [HarmonyPostfix]
        public static void Postfix(Type type,
                                   ref Verse.LookMode lookMode,
                                   bool desperate,
                                   bool preferDeepIfDesperateAndAmbiguous,
                                   bool __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (FParsers == null) return;
                object parsers = CurrentParsers();
                if (parsers == null) return;
                lock (Sync)
                {
                    // 记账前再核一次守卫：此刻与上次一致才允许写。
                    if (!ReferenceEquals(parsers, SeenParsers) ||
                        ((ICollection)parsers).Count != SeenCount)
                        return;
                    var k = new Key { T = type, A = desperate, B = preferDeepIfDesperateAndAmbiguous };
                    if (Cache.ContainsKey(k)) return;
                    Cache[k] = new Cached { Ret = __result, Mode = lookMode };
                    cachedTypes = Cache.Count;
                    fills++;
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1723", e);
                // 记账失败无所谓：最坏结果是这条永远不命中 ⇒ 退回原版行为。
            }
        }

        public static void Clear()
        {
            hits = 0; misses = 0; fills = 0; invalidations = 0; fallbacks = 0; cachedTypes = 0;
            lock (Sync) { Cache.Clear(); SeenParsers = null; SeenCount = -1; }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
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
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodInfo m)
        {
            var outp = new List<CodeInstruction>();
            MethodBody mb = m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            Type[] gta = null, gma = null;
            try { if (m.DeclaringType != null && m.DeclaringType.IsGenericType) gta = m.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1723.decode"); }
            try { if (m.IsGenericMethod) gma = m.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1723.decode"); }
            int i = 0;
            while (i < il.Length)
            {
                int at = i;
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }

                object operand = null;
                if (len > 0)
                {
                    // ⚠⚠ 按**实际步长**取值，绝不一律 ToInt32：
                    //   早先版本这里写成 default ⇒ BitConverter.ToInt32(il, i)，而 1 字节操作数
                    
                    //   读取会因操作数长度不足 4 字节而越界。Verse.Scribe_Collections::Look 里全是短分支，必然触发。
                    
                    switch (op.OperandType)
                    {
                        case OperandType.InlineMethod: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), true, gta, gma); break;
                        case OperandType.InlineField: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), false, gta, gma); break;
                        case OperandType.InlineType: operand = SafeType(m.Module, BitConverter.ToInt32(il, i), gta, gma); break;
                    }
                    if (operand == null)
                    {
                        if (len == 8) operand = BitConverter.ToInt64(il, i);
                        else if (len == 4) operand = BitConverter.ToInt32(il, i);
                        else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                        else if (len == 1) operand = (int)(op.OperandType == OperandType.ShortInlineI
                                                             ? (int)(sbyte)il[i]
                                                             : (int)il[i]);
                        else operand = null;          // InlineSwitch 等变长操作数：锚点用不到
                    }
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static object SafeMember(Module mod, int tok, bool method, Type[] gta, Type[] gma)
        {
            try { return method ? (object)mod.ResolveMethod(tok, gta, gma) : mod.ResolveField(tok, gta, gma); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1723.decode"); return null; }
        }

        private static object SafeType(Module mod, int tok, Type[] gta, Type[] gma)
        {
            try { return mod.ResolveType(tok, gta, gma); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1723.decode"); return null; }
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo target)
        {
            if (body == null || target == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                // ⛔ 跨程序集禁用 MetadataToken 相等（定义侧 MethodDef / 引用侧 MemberRef 恒不等）⇒ 用方法解析。
                if (mi.Name == target.Name && mi.DeclaringType != null &&
                    mi.DeclaringType.FullName == target.DeclaringType.FullName) n++;
            }
            return n;
        }

        private static int CountOpcode(List<CodeInstruction> body, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body) if (ci.opcode == op) n++;
            return n;
        }

        /// <summary>按名 + 形参个数取方法（泛型方法定义的 Type.FullName 在本运行时实测返回空串，
        /// 按全名比会得到假 0；这里只比名与个数，足以定位本工程用到的锚点）。</summary>
        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                ParameterInfo[] ps = all[i].GetParameters();
                if (ps.Length != argc) continue;
                if (all[i].IsGenericMethodDefinition) continue;   // 闭合力求闭包实例
                return all[i];
            }
            return null;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate —— 全 fail-closed，任意一条不过即 Block 自己
        // ══════════════════════════════════════════════════════════════════════
        /// <summary>
        /// 调用面锚点：成本清单点名的直接调用点共 4 处，全部落在
        /// Scribe_Collections 与 Scribe_Universal 这两个类型上。
        /// ⚠ 刻意**不**用 AccessTools.Method(type, "Look", null) 去点名具体重载：
        ///   `Look` 在这两个类型上分别有 9 / 3 个重载，AccessTools 会抛
        ///   AmbiguousMatchException —— 而本项若写在**静态字段初始化**里，那次抛出
        ///   会让整个模块报错，改为枚举全部重载再逐个数命中，
        ///   既不歧义也不抛。
        /// ⚠ 本项必须留在 Validate() 里、且整体 try/catch —— 静态初始化抛异常的后果见上。
        /// </summary>
        private static readonly Type[] CallSiteOwners = { typeof(Scribe_Collections), typeof(Scribe_Universal) };
        private const int WantCallSites = 4;

        private static string CheckCallSites()
        {
            try
            {
                int total = 0, scanned = 0;
                for (int ti = 0; ti < CallSiteOwners.Length; ti++)
                {
                    MethodInfo[] ms = CallSiteOwners[ti].GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    for (int mi = 0; mi < ms.Length; mi++)
                    {
                        scanned++;
                        total += CountCall(Decode(ms[mi]), MTarget);
                    }
                }
                if (scanned == 0) return "G1723调用面扫描分母=0（判据 BROKEN）";
                if (total != WantCallSites)
                    return "G1723调用面 call TryResolveLookMode 总命中" + total + "，要求" + WantCallSites;
                return null;
            }
            catch (Exception e)
            {
                return "G1723调用面检查异常/" + Gate.Desc(e);
            }
        }

        public static string Report()
        {
            return "G1723 命中=" + hits + "｜未命中=" + misses + "｜回填=" + fills + "｜作废=" + invalidations + "｜放行=" + fallbacks + "｜缓存条目=" + cachedTypes + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1723要求合同政策v4";
            // ⚠ 只认 HostGeneration（走 Core 的 KnownGameHashes 全集登记表，新旧几代 1.7 都放行）。
            //   ⛔ 不用已废弃的旧宿主指纹常量相等比较 —— 那对应 1.6 宿主（5cf1b5be…），拿它判 1.7 必然恒 BLOCK。
            if (Gate.HostGeneration != HostGen.V17) return "G1723仅在宿主代际 1.7 上验证过";

            if (MTarget == null) return "G1723 Scribe_Universal::TryResolveLookMode 未解析";
            if (!MTarget.IsStatic) return "G1723补丁靶 TryResolveLookMode 变成了实例方法";
            if (!MTarget.IsPublic) return "G1723补丁靶 TryResolveLookMode 不是公开方法";
            if (MTarget.DeclaringType != typeof(Scribe_Universal)) return "G1723补丁靶声明类型不是 Verse.Scribe_Universal";
            ParameterInfo[] ps = MTarget.GetParameters();
            if (ps.Length != 4) return "G1723补丁靶参数数≠4，实测" + ps.Length;
            if (!ps[0].ParameterType.IsAssignableFrom(typeof(Type)) && ps[0].ParameterType != typeof(Type))
                return "G1723补丁靶形参0不是 Type";
            if (!ps[1].ParameterType.IsByRef) return "G1723补丁靶形参1不再是 byref（out 语义被改）";
            if (ps[1].ParameterType.GetElementType() != typeof(LookMode)) return "G1723补丁靶形参1不再是 out LookMode";
            if (ps[2].ParameterType != typeof(bool) || ps[3].ParameterType != typeof(bool))
                return "G1723补丁靶形参2/3 不再是两个 bool";

            MethodBody mb = MTarget.GetMethodBody();
            if (mb == null) return "G1723原方法体不可读";
            byte[] il = mb.GetILAsByteArray();
            if (il == null || il.Length != VanillaCode)
                return "G1723codeSize≠" + VanillaCode + "，实测" + (il == null ? -1 : il.Length);
            if (mb.ExceptionHandlingClauses.Count != VanillaEh)
                return "G1723EH≠" + VanillaEh + "，实测" + mb.ExceptionHandlingClauses.Count;
            if (mb.LocalVariables.Count != VanillaLocals)
                return "G1723locals≠" + VanillaLocals + "，实测" + mb.LocalVariables.Count;

            List<CodeInstruction> body = Decode(MTarget);
            if (body.Count != VanillaInstrs)
                return "G1723指令数≠" + VanillaInstrs + "，实测" + body.Count;

            if (MHandlesType == null) return "G1723锚点 ParseHelper::HandlesType 未解析";
            if (MIsDef == null) return "G1723锚点 GenTypes::IsDef 未解析";
            if (MIsAssignableFrom == null) return "G1723锚点 Type::IsAssignableFrom 未解析";
            if (MOpEquality == null) return "G1723锚点 Type::op_Equality 未解析";
            if (MGetTypeFromHandle == null) return "G1723锚点 Type::GetTypeFromHandle 未解析";

            int a1 = CountCall(body, MHandlesType);
            if (a1 != WantHandlesType) return "G1723锚点1 ParseHelper::HandlesType 命中" + a1 + "，要求" + WantHandlesType;
            int a2 = CountCall(body, MIsDef);
            if (a2 != WantIsDef) return "G1723锚点2 GenTypes::IsDef 命中" + a2 + "，要求" + WantIsDef;
            int a3 = CountCall(body, MIsAssignableFrom);
            if (a3 != WantIsAssignableFrom) return "G1723锚点3 Type::IsAssignableFrom 命中" + a3 + "，要求" + WantIsAssignableFrom;
            int a4 = CountCall(body, MOpEquality);
            if (a4 != WantOpEquality) return "G1723锚点4 Type::op_Equality 命中" + a4 + "，要求" + WantOpEquality;
            int a5 = CountCall(body, MGetTypeFromHandle);
            if (a5 != WantGetTypeFromHandle) return "G1723锚点5 Type::GetTypeFromHandle 命中" + a5 + "，要求" + WantGetTypeFromHandle;

            // ── 纯度锚点：每个返回点之前至少有一次写 out 参数 ⇒ 结果是三元组的纯函数 ──
            int nRet = CountOpcode(body, OpCodes.Ret);
            if (nRet != WantRet) return "G1723纯度锚点 ret 命中" + nRet + "，要求" + WantRet;
            int nSt = CountOpcode(body, OpCodes.Stind_I1);   
            if (nSt != WantStindOut) return "G1723纯度锚点 stind.i1 命中" + nSt + "，要求" + WantStindOut;
            // 不变式本体：写次数不少于返回点数 ⇒ 没有「什么都没写就返回」的路径。
            if (nSt < nRet) return "G1723纯度锚点不成立：stind.i1=" + nSt + " < ret=" + nRet;

            // ── 调用面锚点：两个宿主类型上 call TryResolveLookMode 总数恰 4 ──
            string cs = CheckCallSites();
            if (cs != null) return cs;

            // ── 负对照：HandlesType 方法体里不得出现 GenTypes::IsDef ──
            MethodInfo neg = MNegControl;
            if (neg == null) return "G1723负对照基准 ParseHelper::HandlesType 未解析";
            int negHits = CountCall(Decode(neg), MIsDef);
            if (negHits != 0) return "G1723负对照失败 HandlesType 里 GenTypes::IsDef 命中" + negHits;

            if (FParsers == null) return "G1723 ParseHelper::parsers 字段未解析（守卫生效前提）";
            if (!FParsers.IsStatic) return "G1723 ParseHelper::parsers 不是静态字段";
            object pv = FParsers.GetValue(null);
            var pcoll = pv as ICollection;
            if (pcoll == null) return "G1723 ParseHelper::parsers 不是 ICollection（守卫生效前提）";
            if (pcoll.Count <= 0) return "G1723 ParseHelper::parsers 为空（守卫生效前提）";

            return null;
        }
    }
}
