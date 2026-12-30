// ============================================================================
// G9019 · 分配表页脚串按计数缓存复用
//   模块组：分配表 · 触发方式：按需

//

//   Verse.ProfilerUI.ProfilerAllocTable（TypeDef 1928，tdPublic + tdSealed）


//   相关字段（均为本类型实例字段，token 已逐个实读）：



//
























//
//   复原成 C#（这是对 IL 的复述，不是宿主源码；判据以上面的 IL 为准）：














//
// ---- 被调方摘录（唯一会引入额外状态依赖的两个被调方，逐个实读）-------------


//       逐条指令（同上格式；已解引用的直接写成员名，未展开的操作数用方括号标出、不臆造）：





















//       判读：它只读自己的三个形参（builder / bytes / separator），不读任何宿主字段、
//       不读静态配置、不掷骰；唯一的隐藏输入是当前文化（数值格式化 "n0" / "0.#" 受它影响）。
//       ⇒ 页脚串的全部输入 = aggregated.Count 的零性、三个计数、当前文化。没有别的。
//   [2] StringBuilder::Clear / Append / get_Length / Object::ToString / Int64::ToString
//       均为 BCL 成员；Clear 在函数一进门就清空 Scratch，故 Scratch 的历史内容不是输入。
//
// ---- 行为等价论证 -----------------------------------------------------------
//   · footer 是（聚合行数、溢出字节、溢出对象数、未跟踪字节、文化名）的纯函数：
//     上面逐条 IL 已核过方法体只读这四个字段，Scratch 进函数即被 Clear，被调方只读形参。

//     下游 DrawFooter / AppendCopyContext / get_FooterHeight 读到的字节完全一样。
//   · Scratch 的残留状态也照原样重放：原方法在重建分支结束时 Scratch 的内容恰等于 footer，
//     早退分支则根本不碰 Scratch；本模块按 footer 是否为空区分这两种情形并照样重放
//     （重建分支必有至少一次 Append ⇒ footer 非空；早退分支恒为 ""）。
//   · 无随机数、无存档写入、无跨帧持有：缓存值只挂在控件实例上，随实例被弱表回收。
//
// ---- L5 / L7 自检（逐条核对）--------------------------------------------
//   L5（反射静态极性）：本模块唯一一处 GetValue(null) 是 ProfilerGui::Scratch，

//       footer / aggregated / overflowCount / overflowBytes / untrackedBytes 全部按实例字段校验
//       （IsStatic 必须为 false），不存在把实例字段当静态字段读的路径。
//   L7（惰性初始化）：本模块静态字段初始化器只有 new ConditionalWeakTable / new Dictionary 之类
//       的纯托管对象构造，不读 Find.* / DefDatabase / Current.Game；Resolve() 由 Validate /
//       Targets / Install / 前缀按需调用，不在 .cctor 里碰运行态世界对象 ⇒ 存档中途启用安全。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9019", "分配表页脚串按计数缓存复用", 2, HostGen.V17)]
    public static class G9019
    {
        public static ModuleState State;
        // ★ 探针槽位：模块清单第 698 行；打点位置见本模块补丁（Entered=入口 / Fallback=放行原版 / Hit=生效 / Miss=未生效；异常路径不计）。
        private const int Slot = 695;

        public const string ContractId = "G9019.VC-RH-PROFILER_ALLOC_TABLE.WriteFooter.footer-cache.v1";
        public const string ContractDescription =
            "改什么：分配表每次刷新都用 Clear + 多次 Append + Int64::ToString + 两次插值串处理器重拼页脚串。"
            + "\n本模块按（聚合行数、溢出字节、溢出对象数、未跟踪字节、当前文化名）缓存上一次的页脚串，五项全同即写回 footer 并跳过整段拼串。"
            + "\n行为严格等价：footer 是这五项的纯函数（IL 逐条核对过），命中时写回的是原方法亲自产出的同一个不可变 string，Scratch 的残留内容也按原样重放。"
            + "\n失效：任一计数或文化名变化即重算；控件实例销毁时弱表条目自动回收。"
            + "\n"
            + "\n好处：命中时省掉一次 Clear、四到六次 Append、两次 Int64::ToString 与两次插值串处理器；暂无实测数字。"
            + "\n代价：未命中时多三次 long 装箱与一次弱表查找（见文件末风险节），命中时多一次弱表查找与一次 Append 重放。"
            + "\n安全网：解析不到宿主/字段、锚点不符、或补丁自身抛异常时，一律走原版路径。";

        // ── 反射成员（全部在 Resolve 里按名字解析，不在静态初始化器里碰运行态对象）──
        private static MethodInfo targetMethod;
        private static FieldInfo footerField;
        private static FieldInfo aggregatedField;
        private static FieldInfo overflowCountField;
        private static FieldInfo overflowBytesField;
        private static FieldInfo untrackedBytesField;
        private static FieldInfo scratchField;
        private static Dictionary<short, OpCode> opcodeMap;
        private static bool resolved;

        // ── 运行时读数（Report 用；hits 与 misses 同时回写 ModuleState）──
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        // 键控弱表：条目随控件实例一起被回收，不延长宿主对象的寿命。
        private static readonly ConditionalWeakTable<object, FooterCache> Cache =
            new ConditionalWeakTable<object, FooterCache>();

        private sealed class FooterCache
        {
            public FooterKey Key;
            public string Footer;
            public bool TouchedScratch;
        }

        private struct FooterKey
        {
            public bool Valid;
            public object OverflowBytes;
            public object OverflowCount;
            public object UntrackedBytes;
            public int AggregatedCount;
            public string Culture;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type table = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerAllocTable");
            if (table == null) return;
            targetMethod = AccessTools.Method(table, "WriteFooter", Type.EmptyTypes);
            footerField = AccessTools.Field(table, "footer");
            aggregatedField = AccessTools.Field(table, "aggregated");
            overflowCountField = AccessTools.Field(table, "overflowCount");
            overflowBytesField = AccessTools.Field(table, "overflowBytes");
            untrackedBytesField = AccessTools.Field(table, "untrackedBytes");
            Type gui = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerGui");
            if (gui != null) scratchField = AccessTools.Field(gui, "Scratch");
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
            MethodInfo pre = typeof(G9019).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9019).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (harmony == null || targetMethod == null || pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9019 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9019 目标方法缺失：Verse.ProfilerUI.ProfilerAllocTable::WriteFooter()";
            if (targetMethod.IsStatic)
                return "G9019 目标方法形态异常：当前宿主为实例方法（this 不占 __0，必须用 __instance）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9019 目标方法形态异常：应当无参";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void))
                return "G9019 目标方法形态异常：返回值应当为 void";
            if (footerField == null || footerField.IsStatic || footerField.FieldType != typeof(string))
                return "G9019 字段 footer 形态异常：应当是实例 string 字段";
            if (aggregatedField == null || aggregatedField.IsStatic)
                return "G9019 字段 aggregated 形态异常：应当是实例字段";
            if (overflowCountField == null || overflowCountField.IsStatic || overflowCountField.FieldType != typeof(long))
                return "G9019 字段 overflowCount 形态异常：应当是实例 Int64 字段";
            if (overflowBytesField == null || overflowBytesField.IsStatic || overflowBytesField.FieldType != typeof(long))
                return "G9019 字段 overflowBytes 形态异常：应当是实例 Int64 字段";
            if (untrackedBytesField == null || untrackedBytesField.IsStatic || untrackedBytesField.FieldType != typeof(long))
                return "G9019 字段 untrackedBytes 形态异常：应当是实例 Int64 字段";
            if (scratchField == null || !scratchField.IsStatic)
                return "G9019 字段 ProfilerGui::Scratch 形态异常：应当是静态字段";
            if (!typeof(StringBuilder).IsAssignableFrom(scratchField.FieldType))
                return "G9019 字段 ProfilerGui::Scratch 形态异常：应当是 StringBuilder";

            MethodInfo pre = typeof(G9019).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9019 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "__instance" || pp[1].Name != "__state" || !pp[1].ParameterType.IsByRef)
                return "G9019 Prefix 形参形态异常：应当是 (__instance, ref __state)";
            MethodInfo post = typeof(G9019).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9019 Postfix 方法缺失";
            ParameterInfo[] qp = post.GetParameters();
            if (qp.Length != 3 || qp[0].Name != "__instance" || qp[1].Name != "__state" || qp[2].Name != "__runOriginal" || qp[2].ParameterType != typeof(bool))
                return "G9019 Postfix 形参形态异常：应当是 (__instance, __state, __runOriginal)";

            return CheckIlShape(mi);
        }

        // 形参名是补丁框架按名绑定的，对不上会静默挂 0 个；此处逐字比对宿主形参名与补丁形参名。
        private static bool SameField(FieldInfo a, FieldInfo b)
        {
            return a != null && b != null && a.Name == b.Name && a.DeclaringType == b.DeclaringType;
        }

        private static Dictionary<short, OpCode> OpcodeMap()
        {
            if (opcodeMap != null) return opcodeMap;
            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                map[op.Value] = op;
            }
            opcodeMap = map;
            return map;
        }

        private static int OperandSize(OperandType t, byte[] il, int pos)
        {
            switch (t)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                default: return 4;
            }
        }

        
        private static string CheckIlShape(MethodInfo mi)
        {
            try
            {
                MethodBody body = mi.GetMethodBody();
                if (body == null) return "G9019 目标方法没有方法体";
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return "G9019 目标方法 IL 为空";
                Dictionary<short, OpCode> map = OpcodeMap();
                int pos = 0;
                int footerStores = 0;
                int overflowReads = 0;
                int untrackedReads = 0;
                int clears = 0;
                int appends = 0;
                FieldInfo lastStored = null;
                while (pos < il.Length)
                {
                    short value = il[pos];
                    int size = 1;
                    if (value == 0xFE)
                    {
                        if (pos + 1 >= il.Length) return "G9019 IL 走步异常：双字节前缀后越界";
                        value = (short)(0xFE00 | il[pos + 1]);
                        size = 2;
                    }
                    OpCode op;
                    if (!map.TryGetValue(value, out op))
                        return "G9019 IL 走步异常：未知操作码 0x" + value.ToString("X4");
                    int operandPos = pos + size;
                    int operandSize = OperandSize(op.OperandType, il, operandPos);
                    if (operandPos + operandSize > il.Length)
                        return "G9019 IL 走步异常：操作数越界于偏移 " + operandPos;
                    if (op.OperandType == OperandType.InlineField)
                    {
                        int token = BitConverter.ToInt32(il, operandPos);
                        FieldInfo f = mi.Module.ResolveField(token, mi.DeclaringType.GetGenericArguments(), null);
                        if (op == OpCodes.Stfld) lastStored = f;   // 任何字段写入都更新，不只是 footer
                        if (SameField(f, footerField))
                        {
                            if (op == OpCodes.Stfld) footerStores++;
                        }
                        else if (SameField(f, overflowBytesField) || SameField(f, overflowCountField)) overflowReads++;
                        else if (SameField(f, untrackedBytesField)) untrackedReads++;
                    }
                    else if (op.OperandType == OperandType.InlineMethod)
                    {
                        int token = BitConverter.ToInt32(il, operandPos);
                        MethodBase callee = mi.Module.ResolveMethod(token, mi.DeclaringType.GetGenericArguments(), null);
                        if (callee != null && callee.DeclaringType == typeof(StringBuilder))
                        {
                            if (callee.Name == "Clear") clears++;
                            else if (callee.Name == "Append") appends++;
                        }
                    }
                    pos = operandPos + operandSize;
                }
                if (pos != il.Length) return "G9019 IL 走步异常：结束位置 " + pos + " 与长度 " + il.Length + " 不符";
                if (footerStores < 2) return "G9019 锚点失败：footer 写入处 " + footerStores + "，期望至少 2（早退分支与重建分支各一）";
                if (!SameField(lastStored, footerField)) return "G9019 锚点失败：最后一次字段写入不是 footer";
                if (overflowReads < 2) return "G9019 锚点失败：溢出计数读取 " + overflowReads + "，期望至少 2";
                if (untrackedReads < 2) return "G9019 锚点失败：未跟踪字节读取 " + untrackedReads + "，期望至少 2";
                if (clears < 1) return "G9019 锚点失败：方法体里没有 StringBuilder::Clear";
                if (appends < 2) return "G9019 锚点失败：StringBuilder::Append 调用 " + appends + "，期望至少 2";
                return null;
            }
            catch (Exception e)
            {
                return "G9019 IL 自检异常（锚点不可验证）：" + e.GetType().Name + " " + e.Message;
            }
        }

        private static bool TryMakeKey(object instance, out FooterKey key)
        {
            key = default(FooterKey);
            object aggregated = aggregatedField.GetValue(instance);
            ICollection rows = aggregated as ICollection;
            if (rows == null) return false;
            key.OverflowBytes = overflowBytesField.GetValue(instance);
            key.OverflowCount = overflowCountField.GetValue(instance);
            key.UntrackedBytes = untrackedBytesField.GetValue(instance);
            key.AggregatedCount = rows.Count;
            key.Culture = CultureInfo.CurrentCulture.Name;
            key.Valid = true;
            return true;
        }

        private static bool SameKey(FooterKey a, FooterKey b)
        {
            return a.AggregatedCount == b.AggregatedCount
                && object.Equals(a.OverflowBytes, b.OverflowBytes)
                && object.Equals(a.OverflowCount, b.OverflowCount)
                && object.Equals(a.UntrackedBytes, b.UntrackedBytes)
                && string.Equals(a.Culture, b.Culture, StringComparison.Ordinal);
        }

        // 原方法重建分支结束时 Scratch 的内容恰等于 footer；早退分支根本不碰 Scratch。
        // 这里按同一判据重放，保证共享 scratch 缓冲的残留状态与不装本模块时逐字一致。
        private static void ReplayScratch(string footer)
        {
            if (footer == null || footer.Length == 0) return;
            StringBuilder sb = scratchField.GetValue(null) as StringBuilder;
            if (sb == null) return;
            sb.Clear();
            sb.Append(footer);
        }

        private static bool Prefix(object __instance, ref FooterKey __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                FooterKey key;
                if (!TryMakeKey(__instance, out key)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                FooterCache entry;
                if (Cache.TryGetValue(__instance, out entry) && entry != null
                    && entry.Footer != null && SameKey(entry.Key, key))
                {
                    footerField.SetValue(__instance, entry.Footer);
                    ReplayScratch(entry.TouchedScratch ? entry.Footer : null);
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    State.Hits++;
                    __state = default(FooterKey);
                    return false;
                }
                __state = key;
                misses++; if (meter) ModuleProbe.Miss(Slot);
                State.Misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9019", e);
                guardedFallbacks++;
                __state = default(FooterKey);
                return true;
            }
        }

        private static void Postfix(object __instance, FooterKey __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!__state.Valid || __instance == null) return;
            try
            {
                string footer = footerField.GetValue(__instance) as string;
                if (footer == null) return;
                FooterCache entry = Cache.GetOrCreateValue(__instance);
                entry.Key = __state;
                entry.Footer = footer;
                entry.TouchedScratch = footer.Length > 0;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9019", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9019 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks
                + " target=" + (targetMethod != null ? "resolved" : "missing");
        }
    }
}
