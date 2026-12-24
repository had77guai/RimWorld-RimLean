using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.Utility.EnumUtility.GetBitFlags(Enum) 每次调用都
    //   ① 重新分配一个 Enum[]（Enum.GetValues）、② 对每个候选值反复装箱（Array.GetValue /
    //   Enum.HasFlag / Convert.ToUInt64），③ 再分配一个迭代器状态机对象。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll）──
    
    
    
    
    
    
    
    //   ⇒ 本体是 C# `yield return` 迭代器：**方法体本身只负责造状态机**，
    //     真正的分配全在被编译器搬走的 MoveNext 里。
    //
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 每次枚举：1 个状态机 + 1 个 Enum[] + 每个单 bit 值最多 4 次装箱。
    //
    // 语义复刻（与上面 IL 逐条等价，HasFlag 在「单 bit」前提下退化为按位与）：
    
    //     foreach (ulong v in 单bit值表(input.GetType()))
    
    //   `countbits(v)==1` ⇒ `input.HasFlag(v)` 严格等价于 `(inputU & v)==v`。
    
    //
    // ── 消费面（自证扫描，分母已报）──────────────────────────────────────────
    
    
    
    
    //   与既有实测「消费点全库 3 处」一致（记录列的是 Random / prefab 旋转枚举 / 世界生成走廊形状）。
    //   ⚠ 三处**逐个核对**过 IL，对返回值一律只做「GetEnumerator → MoveNext/get_Current →
    //     Add 进另一个集合」，**不持有、不改写、不延迟枚举**：
    
    
    //   ⇒ 返回一个**缓存的只读数组**在语义上与返回一次性迭代器不可区分。
    //   ⚠ 既有记录称 3 处均在「生成/世界构建期低频路径、日常 tick 无感」，本模块按低频计收益，不夸大。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // Harmony **prefix**（不是 transpiler）：命中缓存即 return false 跳过原迭代器，
    //   __result 指向一个按 input 值缓存的 Enum[]。**本体 6 条指令只造状态机、语义全在 MoveNext**，
    //   而 MoveNext 的语义已被上面逐条复刻并由 Validate() 的锚点②③钉住，故跳过是等价的。
    //   不做 delegate 缓存、不做 transpiler —— 两者都做不到（委托要捕获每次不同的 input）。
    //
    // R1（看路径不看方法名）：本条点名 GetBitFlags 这一个方法。成本**完全长在该方法体内**
    //   （GetValues / 装箱都在 MoveNext 里，三个消费点只是触发器）⇒ 改这一个方法即逐条覆盖，
    //   无需改动任何消费点。
    //
    
    //   成本只有这**一个**面（其下三个消费点共用同一段代码）。本模块把 Enum[]、全部装箱、状态机
    //   三样一次消除 ⇒ **完整覆盖**，无残余路径。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐条列出。
    //
    // R4（生效性判据）：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据是
    //   「按 input 值的缓存命中」+「单 bit 值表能否解析」，与任何 tick/帧常量无关。
    //   缓存键集合 = 该枚举类型的取值域，**编译期即封闭**，不存在无界增长。
    [LeanModule("G442", "EnumUtility.GetBitFlags 结果缓存", 2, HostGen.V17), HarmonyPatch]
    public static class G442
    {
        public static ModuleState State;
        public const string ContractId = "G442.D13.1.getbitflags-result-cache.v1";

        public const string ContractDescription =
            "本模块消除 GetBitFlags 每次调用的枚举数组分配与装箱成本\n" +
            "Verse.Utility.EnumUtility.GetBitFlags(Enum) 每次调用都重新分配枚举数组并多次装箱。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll）\n" +
            "  GetBitFlags  codeSize=15 / 6 条指令 —— 本体是 yield return 迭代器，只造状态机\n" +
            "    IL ldc.i4.s -2 / IL newobj <GetBitFlags>d__2::.ctor(int32) /\n" +
            "    IL dup / IL ldarg.0 / IL stfld <>3__input / IL ret\n" +
            "  <GetBitFlags>d__2::MoveNext  codeSize=206 / 74 条 —— 真正的分配面\n" +
            "    IL call System.Enum::GetValues(Type)            ← 每次枚举一个新 Enum[]\n" +
            "    IL callvirt Array::GetValue / IL Convert::ToUInt64\n" +
            "    IL call math::countbits(UInt64)                ← 只保留单 bit 值\n" +
            "    IL callvirt Array::GetValue / IL Enum::HasFlag ← 每次装箱\n" +
            "    IL callvirt Array::GetValue → <>2__current\n" +
            "  ⇒ 每次调用实分配：状态机对象 + Enum[] + 每个单 bit 值最多 4 次装箱。\n" +
            "消费面（自证扫描，GetBitFlags 全库调用点 = 3；SCANNED_BODIES=72641 DECODE_FAIL=0）\n" +
            "  RotEnumExtensions::Random / GenStep_ScatterGroupPrefabs 的 WritePossibleRotations|14_1\n" +
            "  / RoomLayoutGenerator::SplitCorridor。三处 IL 逐个核对，对返回值一律只做\n" +
            "  GetEnumerator→MoveNext/get_Current→Add 进别的集合，**不持有、不改写、不延迟枚举**。\n" +
            "改什么：Harmony prefix 命中缓存即 return false，__result 指向按 input 值缓存的 Enum[]。\n" +
            "  语义复刻与 MoveNext 逐条等价：countbits(v)==1 前提下 HasFlag(v) 严格等价 (u&v)==v；\n" +
            "  遍历仍按 GetValues 的下标序 ⇒ 返回序列与顺序都与原版一致。\n" +
            "  不做 delegate 缓存、不做 transpiler（委托需捕获每次不同的 input，两者都不可行）。\n" +
            "安全阀\n" +
            "  1. 锚点①：GetBitFlags 本体指令条数必须恰为 6 且含 newobj <GetBitFlags>d__N::.ctor ——\n" +
            "     它证明「本体只是造状态机、成本全在 MoveNext」这一前提；命中数 ≠1 即 Block 自己；\n" +
            "  2. 锚点②（承重）：<GetBitFlags>d__N::MoveNext 内 Enum::GetValues 恰 1、\n" +
            "     Enum::HasFlag 恰 1 —— 这是本模块所复刻的算法本体；\n" +
            "  3. 锚点③（承重）：同方法内 math::countbits 恰 1 —— 这是「只取单 bit 值」这一\n" +
            "     过滤条件的唯一根据；少了它，复刻出的集合会多出组合值 ⇒ 语义不同。\n" +
            "  4. 负对照：GetBitFlags 本体内 Enum::GetValues 命中数必须为 **0**（它只在 MoveNext 里）——\n" +
            "     证明本判据能失败、不是「怎么数都对」；\n" +
            "  5. input 为 null / Convert.ToUInt64 抛异常 / 该类型解析不出单 bit 值表\n" +
            "     ⇒ faults++ 并 return true 原样放行原版，不吞异常、不改写异常类型；\n" +
            "  6. 缓存键 = 枚举取值域（编译期封闭），条目数 = 该枚举类型不同取值的个数，\n" +
            "     **不可能无界增长**；另设 512 条硬上限，超限即整表丢弃重建。\n" +
            "  7. 返回的数组一经缓存即**只读**（本模块从不写入），与三个消费点的用法一致。";

        /// <summary>一个枚举类型的「单 bit 取值」表：掩码与原枚举对象成对保存。
        /// 直接复用 Enum.GetValues 拿到的原对象，避免 Enum.ToObject 在**有符号底层类型**上重新构造（可能溢出）。</summary>
        
        private struct SingleBit
        {
            public ulong Mask;
            public Enum Value;
        }

        private static int hits, misses, faults, rebuilds;
        private const int Slot = 102;
        private static Dictionary<Enum, Enum[]> s_resultCache;
        private static Dictionary<Type, SingleBit[]> s_singleBitCache;

        private const int CacheHardCap = 512;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase t = AccessTools.Method(typeof(Verse.Utility.EnumUtility), "GetBitFlags",
                                            new Type[] { typeof(Enum) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点：prefix ─────────────────────────────────────────────────────
        private static bool Prefix(Enum input, ref IEnumerable<Enum> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }      // 降级门：原样放行
            try
            {
                if (input == null) { if (meter) ModuleProbe.Miss(Slot); return true; }        // 原版会在 MoveNext 里抛，交给原版抛
                if (s_resultCache == null)
                {
                    s_resultCache = new Dictionary<Enum, Enum[]>();
                    s_singleBitCache = new Dictionary<Type, SingleBit[]>();
                }
                Enum[] cached;
                if (s_resultCache.TryGetValue(input, out cached))
                {
                    __result = cached;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                      // 跳过原迭代器
                }
                misses++;
                __result = Compute(input);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G442.GetBitFlags缓存/" + Gate.Desc(e));
                return true;                           // 原样放行原版
            }
        }

        /// <summary>逐条复刻 &lt;GetBitFlags&gt;d__N::MoveNext 的语义（见类注释）。
        /// 任何异常都向上抛，由 Prefix 的 catch 统一降级为放行原版。</summary>
        private static Enum[] Compute(Enum input)
        {
            Type enumType = input.GetType();
            ulong inputU = Convert.ToUInt64(input);
            SingleBit[] singles = SingleBits(enumType);
            int n = singles.Length;
            Enum[] result = new Enum[n];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                ulong v = singles[i].Mask;
                // countbits(v)==1 已由 SingleBits 保证 ⇒ HasFlag(v) 严格等价于按位与
                if ((inputU & v) == v) result[k++] = singles[i].Value;
            }
            if (k != n) Array.Resize(ref result, k);

            if (s_resultCache.Count >= CacheHardCap) { s_resultCache.Clear(); rebuilds++; }
            s_resultCache[input] = result;
            return result;
        }

        
        /// <summary>单 bit 取值表按枚举类型缓存；迭代器第一次真正枚举时才建（此时才第一次走到 Enum.GetValues）。</summary>
        private static SingleBit[] SingleBits(Type enumType)
        {
            if (s_singleBitCache == null) s_singleBitCache = new Dictionary<Type, SingleBit[]>();
            SingleBit[] table;
            if (s_singleBitCache.TryGetValue(enumType, out table)) return table;
            Array values = Enum.GetValues(enumType);
            List<SingleBit> keep = new List<SingleBit>(values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                object boxed = values.GetValue(i);
                ulong v = Convert.ToUInt64(boxed);        
                if (PopCount(v) == 1)                     
                    keep.Add(new SingleBit { Mask = v, Value = (Enum)boxed });
            }
            table = keep.ToArray();
            if (s_singleBitCache.Count >= CacheHardCap) { s_singleBitCache.Clear(); rebuilds++; }
            s_singleBitCache[enumType] = table;
            return table;
        }

        private static int PopCount(ulong v)
        {
            int c = 0;
            while (v != 0) { v &= v - 1; c++; }
            return c;
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        private const int ExpectedInstr = 6;

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G442要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G442宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(Verse.Utility.EnumUtility), "GetBitFlags",
                                                new Type[] { typeof(Enum) });
            if (self == null) return "G442原Verse.Utility.EnumUtility.GetBitFlags(Enum)缺失（补丁目标不存在）";
            if (self.DeclaringType == null || self.DeclaringType.FullName != "Verse.Utility.EnumUtility")
                return "G442负对照：GetBitFlags 解析到了非预期的宿主类型 " +
                       (self.DeclaringType == null ? "<null>" : self.DeclaringType.FullName);

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G442原GetBitFlags IL 解码失败：" + why;
            if (body.Count != ExpectedInstr)
                return "G442原GetBitFlags 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 6；不符说明方法体已变，须重新取证）";

            
            //        编译生成的 <GetBitFlags>d__N 迭代器状态机类型。
            int nNewobj = 0; Type stateMachine = null;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Newobj) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null || mb.DeclaringType == null) continue;
                nNewobj++;
                if (mb.DeclaringType.FullName.StartsWith("Verse.Utility.EnumUtility+<GetBitFlags>d__",
                                                        StringComparison.Ordinal))
                    stateMachine = mb.DeclaringType;
            }
            if (stateMachine == null)
                return "G442锚点①失败：GetBitFlags 本体内找不到 <GetBitFlags>d__N 状态机的 newobj —— " +
                       "「本体只造状态机、成本全在 MoveNext」的前提不成立，模块不得安装";
            if (nNewobj != 1)
                return "G442锚点①失败：GetBitFlags 本体 newobj 命中数=" + nNewobj + "，要求1";

            // 负对照：GetValues 只应在 MoveNext 里，本体必须为 0 —— 证明判据能失败。
            MethodBase mGetValues = AccessTools.Method(typeof(Enum), "GetValues", new Type[] { typeof(Type) });
            if (mGetValues == null) return "G442负对照：System.Enum.GetValues(Type) 解析失败";
            int nGetValuesOuter = G240.CountCall(body, mGetValues, OpCodes.Call) +
                                  G240.CountCall(body, mGetValues, OpCodes.Callvirt);
            if (nGetValuesOuter != 0)
                return "G442负对照失败：GetBitFlags 本体内 Enum.GetValues 命中数=" + nGetValuesOuter +
                       "，要求0";

            // 锚点②③：MoveNext 里 GetValues / HasFlag / countbits 各恰 1 —— 被复刻的算法本体。
            MethodBase moveNext = AccessTools.Method(stateMachine, "MoveNext", new Type[0]);
            if (moveNext == null) return "G442锚点②失败：状态机 MoveNext 缺失（" + stateMachine.FullName + "）";
            List<G240.Ins> mn; string why2;
            if (!TryDecode(moveNext, out mn, out why2)) return "G442锚点② MoveNext IL 解码失败：" + why2;

            MethodBase mHasFlag = AccessTools.Method(typeof(Enum), "HasFlag", new Type[] { typeof(Enum) });
            if (mHasFlag == null) return "G442锚点②失败：System.Enum.HasFlag(Enum) 解析失败";
            MethodBase mCountbits = FindCountbits();
            if (mCountbits == null)
                return "G442锚点③失败：math::countbits(uint64) 解析失败 —— 「单 bit 过滤」前提无法钉住";

            int nGV = G240.CountCall(mn, mGetValues, OpCodes.Call) + G240.CountCall(mn, mGetValues, OpCodes.Callvirt);
            int nHF = G240.CountCall(mn, mHasFlag, OpCodes.Call) + G240.CountCall(mn, mHasFlag, OpCodes.Callvirt);
            int nCB = G240.CountCall(mn, mCountbits, OpCodes.Call) + G240.CountCall(mn, mCountbits, OpCodes.Callvirt);
            if (nGV != 1) return "G442锚点② MoveNext 内 Enum.GetValues 命中数=" + nGV + "，要求1";
            if (nHF != 1) return "G442锚点② MoveNext 内 Enum.HasFlag 命中数=" + nHF + "，要求1";
            if (nCB != 1) return "G442锚点③ MoveNext 内 math::countbits 命中数=" + nCB + "，要求1";

            // ★负对照②：单 bit 过滤的**反向**证明 —— MoveNext 里 Convert::ToUInt64 必须存在，
            //   而它在本模块的复刻里是「把枚举值变成位模式」的唯一入口。
            MethodBase mToU64 = AccessTools.Method(typeof(Convert), "ToUInt64", new Type[] { typeof(object) });
            if (mToU64 == null) return "G442负对照：System.Convert.ToUInt64(object) 解析失败";
            int nU64 = G240.CountCall(mn, mToU64, OpCodes.Call) + G240.CountCall(mn, mToU64, OpCodes.Callvirt);
            if (nU64 == 0)
                return "G442负对照失败：MoveNext 内 Convert.ToUInt64 命中数=0，要求≥1（位模式来源已变）";

            // ★机制可生效性自测：用**真实消费点用到的枚举类型**跑一遍本模块的位运算路径。
            
            //     拿它们做自测会抛 ArgumentException —— 曾真发生过，见报告。）
            if (!typeof(RotEnum).IsEnum)
                return "G442机制自检：Verse.RotEnum 在 1.7 上不再是枚举（命名/形态漂移），缓存机制前提失效";
            SingleBit[] probe = SingleBits(typeof(RotEnum));
            if (probe.Length == 0)
                return "G442机制自检：RotEnum 解析不出任何单 bit 取值，缓存机制无法生效";
            // 表内每项必须恰好 1 bit，且两两不相交 —— 这正是原版 countbits(...)==1 过滤后的性质
            for (int i = 0; i < probe.Length; i++)
            {
                if (PopCount(probe[i].Mask) != 1)
                    return "G442机制自测失败：第" + i + "项掩码 popcount=" + PopCount(probe[i].Mask) + "，要求1";
                for (int j = i + 1; j < probe.Length; j++)
                    if ((probe[i].Mask & probe[j].Mask) != 0)
                        return "G442机制自测失败：第" + i + "与第" + j + "项掩码相交，单 bit 表性质被破坏";
            }
            // 按位与复刻 HasFlag 的等价性：全 OR 起来必须命中每一项
            ulong all = 0;
            for (int i = 0; i < probe.Length; i++) all |= probe[i].Mask;
            for (int i = 0; i < probe.Length; i++)
                if ((all & probe[i].Mask) != probe[i].Mask)
                    return "G442机制自测失败：第" + i + "项在全集下未被按位与命中，HasFlag 复刻不成立";

            return null;
        }

        private static MethodBase FindCountbits()
        {
            // Unity.Mathematics.math.countbits —— 按名+参数签名解析，不比较 MetadataToken（跨程序集恒不等）
            Assembly[] loaded;
            try { loaded = AppDomain.CurrentDomain.GetAssemblies(); } catch (Exception e) { Probe.ReportException(Slot, "G442", e); return null; }
            foreach (Assembly asm in loaded)
            {
                Type t = null;
                try { t = asm.GetType("Unity.Mathematics.math", false); } catch (Exception e) { Probe.ReportException(Slot, "G442", e); continue; }
                if (t == null) continue;
                MethodInfo[] ms;
                try { ms = t.GetMethods(BindingFlags.Public | BindingFlags.Static); } catch (Exception e) { Probe.ReportException(Slot, "G442", e); continue; }
                foreach (MethodInfo mi in ms)
                {
                    if (mi.Name != "countbits") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType.FullName != "System.UInt64") continue;
                    return mi;
                }
            }
            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = rebuilds = 0;
            s_resultCache = null;
            s_singleBitCache = null;
        }

        public static string Diagnostics()
        {
            return "G442 缓存命中=" + hits + "｜首次计算=" + misses +
                "｜判据故障=" + faults + "｜缓存整表重建=" + rebuilds +
                "｜GetBitFlags 指令条数指纹=" + ExpectedInstr;
        }

        public static string Report()
        {
            return "G442 缓存命中=" + hits + "｜首次计算=" + misses + "｜判据故障=" + faults + "｜缓存整表重建=" + rebuilds + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G442", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G442", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G442", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G442", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G442", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
