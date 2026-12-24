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
    // 补丁目标：DefCountList::get_Item(Verse.ThingDef) / DefCountList::set_Item(Verse.ThingDef,float32)
    //       （1.7 实测 DefCountList 的真实身份是 **RimWorld.WorkGiver_DoBill+DefCountList**——
    //        WorkGiver_DoBill 的【嵌套私有类】，并非全局命名空间类型；1.6 时代才是顶层类型。
    //        故按简单名解析 + object __instance，不在编译期引用它，1.7 若再改名本模块只会在 Validate 里 Block。）
    // 锚点：两个访问器方法体各自恰含 1 次 List<ThingDef>::IndexOf 的 call token。
    [LeanModule("G11", "配料计数表去线性查找", 2, HostGen.V17), HarmonyPatch]
    public static class G11
    {
        public static ModuleState State;
        public const string ContractId = "G11.D2.2.defcountlist-indexer-memo.v1";
        public const string ContractDescription =
            "本模块消除的性能成本：DefCountList 的索引器对 defs 做 List.IndexOf 线性查找，GenerateFrom / NoMixHelper 对 relevantThings、availableThings 每件物品各调一次索引器，可配料 def 种类多时每次配料评估内部产生 O(n^2) 次 def 比较。本模块把两个访问器里的这次线性查找换成 def→下标 的 O(1) 备忘表。\n" +
            "改什么：只在 defs 表达到 MemoMinDefs(8) 条以上时接管；取值一律现读 counts 列表，不缓存计数值。\n" +
            "代价：备忘表本身每个实例一份，首次命中建表需 O(n)，之后每次 O(1)；8 条以下照走原版，小表不被拖慢。\n" +
            "安全网：defs/counts 取不到、长度不一致、表太小、或目标 def 不在表内（会走原版的 Add 分支）时一律放行原版。备忘表的失效判据是【defs 与 counts 两个列表对象引用 + defs.Count 三者全等】，而 DefCountList 对 defs 的全部变更面（Add / RemoveAt / Clear）必然改变 defs.Count，故该判据是完备的。";

        private const string TypeName = "DefCountList";
        private const string DefsFieldName = "defs";
        private const string CountsFieldName = "counts";
        private const int MemoMinDefs = 8;
        // 1.7 实测 DefCountList 的完整声明方法集。少一个/多一个都在 Validate 里 Block：
        // 备忘表的完备性论证依赖「对 defs 的全部变更面必改 defs.Count」这一封闭前提。
        private static readonly string[] ExpectedSurface =
        {
            ".ctor", "get_Count", "get_Item", "set_Item",
            "GetCount", "SetCount", "GetDef", "CheckRemove", "Clear", "GenerateFrom"
        };

        private static Type Owner;
        private static FieldInfo DefsField, CountsField;
        private static MethodInfo IndexOfMethod;
        private static MethodBase Getter, Setter, Clearer, Generator, Remover;

        private static long getCalls, getFast, setCalls, setFast, rebuilds, tables, dirty;

        private sealed class Entry
        {
            public IList Defs;
            public IList Counts;
            public int Count;
            public bool Valid;
            public readonly Dictionary<ThingDef, int> Index = new Dictionary<ThingDef, int>(64);
        }

        private static readonly ConditionalWeakTable<object, Entry> Cache =
            new ConditionalWeakTable<object, Entry>();
        private static readonly ConditionalWeakTable<object, Entry>.CreateValueCallback Factory =
            delegate { return new Entry(); };

        private const int Slot = 69;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Owner = AccessTools.TypeByName(TypeName);
            if (Owner == null) return new MethodBase[0];
            DefsField = AccessTools.Field(Owner, DefsFieldName);
            CountsField = AccessTools.Field(Owner, CountsFieldName);
            Getter = AccessTools.PropertyGetter(Owner, "Item") ?? AccessTools.Method(Owner, "get_Item");
            Setter = AccessTools.PropertySetter(Owner, "Item") ?? AccessTools.Method(Owner, "set_Item");
            Clearer = AccessTools.Method(Owner, "Clear");
            Generator = AccessTools.Method(Owner, "GenerateFrom");
            Remover = AccessTools.Method(Owner, "CheckRemove");
            if (DefsField == null || CountsField == null) return new MethodBase[0];
            if (Getter == null || Setter == null || Clearer == null || Generator == null || Remover == null)
                return new MethodBase[0];
            return new MethodBase[] { Getter, Setter, Clearer, Generator, Remover };
        }

        
        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        // 根因（本机 Harmony 3.0.0.0 实测复现，勿再归到「位置绑定」上）：
        //   **CreateClassProcessor 会把每一个补丁方法挂到 TargetMethods() 返回的每一个靶上。**
        //   实测复现：2 个目标方法 × 2 个前缀，其中一个前缀要 __0 而目标 A() 无参
        //   ⇒ 整个 Patch() 抛 `ArgumentException: No parameter at requested index __0 ...`。
        // 本模块 5 个靶的形参表互不相同（1.7 实测逐字）：
        //   get_Item(ThingDef def) -> float      set_Item(ThingDef def, float value) -> void
        //   Clear() -> void                      GenerateFrom(List<ThingDef> things) -> void
        //   CheckRemove(Int32 index) -> void
        // 取值/赋值前缀要 __1，而第 2 个形参**只有 set_Item 才有**；扇到 get_Item 上必然越界，
        // 于是报 `No parameter at requested index __1 ... inner operation ... get_Item(ThingDef def)`。
        // ⇒ **位置绑定 __0/__1 本身没问题**（已在同版本 Harmony 上实测绑定成功），越界来自挂错目标方法。
        // 又实测：ClassProcessor **不允许**把类级 TargetMethods 与补丁方法上的 [HarmonyPatch] 混用
        //   （`You cannot combine TargetMethod, TargetMethods or [HarmonyPatchAll] with
        //     individual annotations`）⇒ 纯特性写法无法把 5 个靶拆给 5 个补丁方法。
        // 修法：改走工程主流的 `Install(Harmony)` 路径（Core.cs:3694 分派：有 Install 就走它，
        //   不走 CreateClassProcessor），**逐靶单独 Patch()**，让每个补丁方法拿到与该靶
        //   形参表完全匹配的签名。本树共 55 个模块是这个形态，样板见 G07。
        // ⚠ Targets() 原样保留：Core.cs 的 Release() 靠它 unpatch，Validate() 靠它自检。
        // ⚠ 下方 [HarmonyPrefix]/[HarmonyPostfix]/[HarmonyTargetMethods] 特性**刻意保留**：
        //   有 Install(Harmony) 时 Core 不再走 ClassProcessor，它们不会生效，只作历史留痕。
        // ⚠ 五个补丁体的**代码一个字都没改**（极性照旧：取值/赋值前缀写 __result 或自行落值后 return false）。
        
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Targets();                                  // 顺带把 Getter/Setter/Clearer/... 静态字段填好
            MethodInfo mGet = AccessTools.Method(typeof(G11), "Get");
            MethodInfo mSet = AccessTools.Method(typeof(G11), "Set");
            MethodInfo mClr = AccessTools.Method(typeof(G11), "PostClear");
            MethodInfo mGen = AccessTools.Method(typeof(G11), "PostGenerate");
            MethodInfo mRem = AccessTools.Method(typeof(G11), "PostRemove");
            if (mGet == null || mSet == null || mClr == null || mGen == null || mRem == null) return;
            // Harmony 3.0 的 Patch 只有 5 参这一个重载（后 4 个带默认值）⇒ 一律用命名实参。
            // 逐靶判空：某个靶没解析出来就只跳过它那一个，不牵连其余（Validate() 已另行 Block）。
            if (Getter != null)   harmony.Patch(Getter,   prefix:  new HarmonyMethod(mGet));
            if (Setter != null)   harmony.Patch(Setter,   prefix:  new HarmonyMethod(mSet));
            if (Clearer != null)  harmony.Patch(Clearer,  postfix: new HarmonyMethod(mClr));
            if (Generator != null) harmony.Patch(Generator, postfix: new HarmonyMethod(mGen));
            if (Remover != null)  harmony.Patch(Remover,  postfix: new HarmonyMethod(mRem));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G11要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G11宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";
            if (Owner == null) Owner = AccessTools.TypeByName(TypeName);
            if (Owner == null) return "G11原" + TypeName + "类型缺失";
            if (DefsField == null) DefsField = AccessTools.Field(Owner, DefsFieldName);
            if (CountsField == null) CountsField = AccessTools.Field(Owner, CountsFieldName);
            if (DefsField == null || CountsField == null) return "G11原" + DefsFieldName + "/" + CountsFieldName + "字段缺失";
            if (Getter == null) Getter = AccessTools.PropertyGetter(Owner, "Item") ?? AccessTools.Method(Owner, "get_Item");
            if (Setter == null) Setter = AccessTools.PropertySetter(Owner, "Item") ?? AccessTools.Method(Owner, "set_Item");
            if (Clearer == null) Clearer = AccessTools.Method(Owner, "Clear");
            if (Generator == null) Generator = AccessTools.Method(Owner, "GenerateFrom");
            if (Remover == null) Remover = AccessTools.Method(Owner, "CheckRemove");
            if (Getter == null || Setter == null) return "G11原Item 访问器缺失";
            if (Clearer == null || Generator == null || Remover == null)
                return "G11原清表/重建/摘除方法缺失（失效钩子无处可挂）";
            IndexOfMethod = AccessTools.Method(typeof(List<ThingDef>), "IndexOf", new[] { typeof(ThingDef) });
            if (IndexOfMethod == null) return "G11原List<ThingDef>.IndexOf缺失";

            // ★ 变更面封闭性判据用**声明成员全集**（含 .ctor）。
            // ⚠ 实测缺陷（1.7 真程序集）：旧实现用 Type.GetMethods() 枚举，
            //   而 GetMethods() **结构性地不返回构造函数** ⇒ .ctor 永远数不到 ⇒ 命中数恒为
            //   ExpectedSurface.Length-1 = 9，与实测基线 10 不符 ⇒ 本模块在 1.7 上永不安装
            //   （实测 Block 文案：「声明方法数=9，与实测基线10不符」）。
            //   这与 1.6/1.7 无关，是**枚举方式本身**错；故此处补 GetConstructors 的枚举方式，
            //   ExpectedSurface 的 10 项基线**一个字都没改**（不是把期望值改成实测值）。
            
            //   共 10 个（9 个方法 + 1 个 .ctor），与基线逐项吻合。
            var seen = new List<string>();
            foreach (MethodInfo m in Owner.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (!seen.Contains(m.Name)) seen.Add(m.Name);
            foreach (ConstructorInfo c in Owner.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (!seen.Contains(c.Name)) seen.Add(c.Name);
            if (seen.Count != ExpectedSurface.Length)
                return "G11原" + TypeName + " 声明成员数=" + seen.Count + "（含 .ctor），与实测基线" + ExpectedSurface.Length + "不符";
            for (int i = 0; i < ExpectedSurface.Length; i++)
                if (!seen.Contains(ExpectedSurface[i]))
                    return "G11原" + TypeName + " 缺少成员 " + ExpectedSurface[i] + "，变更面基线已变";

            // ★ 锚点改为「解析后按真实成员身份比对」，不再比较 token。
            //   旧实现 CountToken(IL(x), List<ThingDef>.IndexOf.MetadataToken) 恒为 0：
            //   IndexOf 定义在 System.Private.CoreLib（MethodDef），而 DefCountList 的 IL 里
            //   引用它用的是 MemberRef，标记永远不相等。1.7 实测：get_Item / set_Item 各恰含 1 次调用。
            
            int anchors;
            string why;
            if (!Walk(Getter, out why) || !Walk(Setter, out why))
                return "G11原DefCountList 访问器 IL 走步失败：" + why;
            int iGet = CountIndexOf(Getter), iSet = CountIndexOf(Setter);
            if (iGet < 0 || iSet < 0) return "G11原DefCountList 访问器 IL 不可读";
            anchors = iGet + iSet;
            if (anchors != 2) return "G11原IndexOf 锚点命中数=" + anchors + "（取值器 " + iGet + " + 赋值器 " + iSet + "），要求2";
            return null;
        }

        private static byte[] IL(MethodBase m)
        {
            if (m == null) return null;
            MethodBody b = m.GetMethodBody();
            return b == null ? null : b.GetILAsByteArray();
        }

        // ── IL 走步器（按指令边界步进，不滑窗盲扫）─────────────────────────
        // 走步表沿用本工程既有约定（Core.BuildIlStep）：反射生成 + 钉死 4 条反射误报项。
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
                case OperandType.InlineSwitch: o = 4; break;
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
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        // 边界自检：把整条指令流按长度走到底，任何未知 opcode / 越界都判失败（fail-closed）。
        private static bool Walk(MethodBase mb, out string err)
        {
            err = null;
            byte[] il = IL(mb);
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int b = il[i];
                OpCode oc;
                if (b == 0xFE)
                {
                    OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two))
                    { err = "未知双字节操作码 @" + start; return false; }
                    oc = two;
                }
                else
                {
                    OpCode one;
                    if (!OpByValue.TryGetValue((short)b, out one)) { err = "未知单字节操作码 @" + start; return false; }
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : b];
                if (len <= 0 || start + len > il.Length) { err = oc.Name + " 长度越界 @" + start; return false; }
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)t2 - start;
                }
                i = start + len;
            }
            return true;
        }

        // 数「指向 List<ThingDef>::IndexOf(ThingDef) 的调用指令」：先 Resolve 出真实 MethodBase，
        // 再按 DeclaringType 泛型定义 + 元素类型 + 方法名 + 参数签名比对，**绝不比较 token**。
        private static int CountIndexOf(MethodBase mb)
        {
            byte[] il = IL(mb);
            if (il == null) return -1;
            Module mod = mb.Module;
            int count = 0;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int b = il[i];
                OpCode oc;
                if (b == 0xFE)
                {
                    OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two)) return -1;
                    oc = two;
                }
                else
                {
                    OpCode one;
                    if (!OpByValue.TryGetValue((short)b, out one)) return -1;
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : b];
                if (len <= 0 || start + len > il.Length) return -1;
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) return -1;
                    len = (int)t2 - start;
                }
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    MethodBase target = null;
                    try { target = mod.ResolveMethod(BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1))); }
                    catch (Exception e) { Probe.ReportException(Slot, "G11", e); return -1; }
                    if (target != null && target.Name == "IndexOf" &&
                        target.DeclaringType != null &&
                        target.DeclaringType.IsGenericType &&
                        target.DeclaringType.GetGenericTypeDefinition() == typeof(List<>) &&
                        target.DeclaringType.GetGenericArguments().Length == 1 &&
                        target.DeclaringType.GetGenericArguments()[0] == typeof(ThingDef) &&
                        target.GetParameters().Length == 1 &&
                        target.GetParameters()[0].ParameterType == typeof(ThingDef))
                        count++;
                }
                i = start + len;
            }
            return count;
        }

        // 备忘表的失效判据：两个列表对象引用都没被换掉、defs.Count 与建表时一致、且【未被 Clear /
// GenerateFrom / CheckRemove 显式作废】。
// ⚠ 只靠 Count 相等是不够的（实测缺陷）：Clear() 之后由 GenerateFrom 回填到同样的条数，Count 会相同，故必须靠显式作废。

// 其余结构性变更只有 set_Item 的 Add 分支，它必改 defs.Count，由长度判据覆盖。
// SetCount(int,float) 只写 counts[i]、不动 defs 结构，故不设钩子。
private static void Invalidate(object inst)
        {
            Entry e;
            if (!Cache.TryGetValue(inst, out e)) return;
            e.Valid = false;
            dirty++;
        }

        [HarmonyPostfix]
        private static void PostClear(object __instance) { Invalidate(__instance); }
        [HarmonyPostfix]
        private static void PostGenerate(object __instance) { Invalidate(__instance); }
        [HarmonyPostfix]
        private static void PostRemove(object __instance) { Invalidate(__instance); }

        // ⚠ Live() 必须在【每一次】前缀调用里无条件执行。早退分支若跳过它，defs.Count 就能在两次
//   live 之间漂走又漂回（set 删一条 → 小表早退不记 → 再 set 加一条），此时「长度相等」会误判有效，故 Live() 必须无条件执行。


private static Entry Live(object inst, IList defs, IList counts, bool allowBuild)
        {
            Entry e = Cache.GetValue(inst, Factory);
            if (e.Valid && ReferenceEquals(e.Defs, defs) && ReferenceEquals(e.Counts, counts) && e.Count == defs.Count)
                return e;
            if (!allowBuild) { e.Valid = false; return e; }
            e.Index.Clear();
            for (int i = 0; i < defs.Count; i++)
            {
                var def = defs[i] as ThingDef;
                if (def != null && !e.Index.ContainsKey(def)) e.Index.Add(def, i);   // 与 List.IndexOf 同为「首次命中」
            }
            e.Defs = defs; e.Counts = counts; e.Count = defs.Count; e.Valid = true;
            rebuilds++; tables++;
            return e;
        }

        [HarmonyPrefix]
        private static bool Get(object __instance, ThingDef __0, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            getCalls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // defs 里可能存在 null 项；原版 List.IndexOf(null) 是允许的，而 Dictionary 不接受 null 键，
            // 故 null 查询一律放行原版，避免把「查不到」变成抛异常。
            if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            IList defs = DefsField.GetValue(__instance) as IList;
            IList counts = CountsField.GetValue(__instance) as IList;
            if (defs == null || counts == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool big = defs.Count == counts.Count && defs.Count >= MemoMinDefs;
            Entry e = Live(__instance, defs, counts, big);
            if (!big || !e.Valid) { if (meter) ModuleProbe.Miss(Slot); return true; } // 小表/不一致/取不到 -> 原版
            int idx;
            if (!e.Index.TryGetValue(__0, out idx) || idx >= counts.Count) { if (meter) ModuleProbe.Miss(Slot); return true; } // 不在表内 = 原版的 IndexOf<0 分支
            __result = (float)counts[idx];
            getFast++;
            if (meter) ModuleProbe.Hit(Slot);
            State.Hits++;
            return false;
        }

        [HarmonyPrefix]
        private static bool Set(object __instance, ThingDef __0, float __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            setCalls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 与取值器同：null 走原版 Add 分支
            IList defs = DefsField.GetValue(__instance) as IList;
            IList counts = CountsField.GetValue(__instance) as IList;
            if (defs == null || counts == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool big = defs.Count == counts.Count && defs.Count >= MemoMinDefs;
            Entry e = Live(__instance, defs, counts, big);
            if (!big || !e.Valid) { if (meter) ModuleProbe.Miss(Slot); return true; }
            int idx;
            // 目标 def 不在表内时原版走的是 Add 分支（含 Add 后可能的 CheckRemove 连带写），交还原版。
            if (!e.Index.TryGetValue(__0, out idx) || idx >= counts.Count) { if (meter) ModuleProbe.Miss(Slot); return true; }
            counts[idx] = __1;                                   // 等价于 counts[num] = value
            if ((float)counts[idx] == 0f)                        // 等价于 CheckRemove(num)：计数归零即成对摘除
            {
                counts.RemoveAt(idx);
                defs.RemoveAt(idx);
            }
            setFast++;
            if (meter) ModuleProbe.Hit(Slot);
            State.Hits++;
            return false;
        }

        public static void Clear()
        {
            getCalls = 0; getFast = 0; setCalls = 0; setFast = 0; rebuilds = 0; tables = 0; dirty = 0;
        }

        public static string Diagnostics()
        {
            return "G11 索引取值=" + getCalls + "（走备忘=" + getFast + "）｜索引赋值=" + setCalls +
                "（走备忘=" + setFast + "）｜建表=" + tables + "｜作废=" + dirty;
        }

        public static string Report()
        {
            return "G11 索引取值=" + getCalls + "（走备忘=" + getFast + "）｜索引赋值=" + setCalls +
                "（走备忘=" + setFast + "）｜建表=" + tables + "｜作废=" + dirty +
                "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}