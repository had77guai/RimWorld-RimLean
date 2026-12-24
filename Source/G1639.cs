// G1639 · comp 每次求值对 storytellerComps 的 O(n) 线性 IndexOf 改成带引用校验的 O(1) 缓存索引

// 合同：G1639.D11.1.comp-indexof-cached-index.v1
//

// 「FactionInteraction 与 OnOffCycle 每次调 IncidentCountThisInterval 前以
//   storytellerComps.IndexOf(this) 做 O(n) 线性查找（该索引值在 comp 生命周期内恒定却每千 tick 重算）」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，当场实算）══



//
// ⚠⚠ 定位这两处调用点的**唯一可靠路径**（实现时踩过的坑，写在这里供后续维护参考）：
//   ① 两处 `IndexOf` **不在** OnOffCycle / FactionInteraction 自己的方法体里，而在它们
//      `MakeIntervalIncidents` 的**嵌套迭代器状态机**里：
//        RimWorld.StorytellerComp_OnOffCycle+<MakeIntervalIncidents>d__2::MoveNext()



//        RimWorld.StorytellerComp_FactionInteraction+<MakeIntervalIncidents>d__2::MoveNext()



//   ② `Type.GetMethods()` 只返回 MoveNext；按方法名找 `MakeIntervalIncidents` 会拿到那个

//
// ══ 三、等价性证明（不依赖任何时间假设，只依赖一次引用校验）══
// 记 L = Find.Storyteller.storytellerComps。
//   全程序集写点扫描（分母 92,297 个方法/构造，DECODE_ERRORS=0）：


//     ⇒ **L 这个 List 实例在初始化之后不再被任何代码重新赋值。**
//   本模块缓存：Dictionary<StorytellerComp,int> indexOf，由**首次 miss 时的一次线性扫描**按
//   **首次出现**建表（与 List.IndexOf 的「返回第一个匹配」语义一致）。
//   取值时**不复信缓存本身**，而是在返回前做一次引用校验：
//        int idx; if (indexOf.TryGetValue(self, out idx)
//                    && idx >= 0 && idx < L.Count


//   ⇒ 只要 L 在建表后被换序 / 替换 / 截断 / 追加，`L[idx] != self` 立即成立并回退，
//     **即使一个 tick 都没过也不会返回错值**。这是本模块安全性的全部依据，
//     不依赖「索引恒定」这一既有结论（该结论为真，但它只是加速条件不是安全条件）。
//   另外以 `L.Count` 变化做快速失效（省掉一次数组索引）——纯优化，不承担正确性。
//
// ══ 四、机制 ══

// 换成 `call G1639::IndexOfCached(List<StorytellerComp>, StorytellerComp)`。
// 栈形完全一致（栈上就是 L 和 this 两个引用，返回 int），不改签名、不改可见性、
// 不重排控制流、不引入跨调用状态以外的任何东西。

//   任何不符即原样放行。
//
// ══ 五、如实声明「未消除的部分」（部分覆盖的根据）══

//   · StorytellerComp_OnOffCycle / StorytellerComp_FactionInteraction 的两处 IndexOf：已消除；
//   · `IncidentCycleUtility::IncidentCountThisInterval`（**另一个点名成员**，本身 100 条指令）
//     完全未触及；
//   · 该条目还并列的另两处微扫描（ClassicIntro 每 interval `Find.Maps.Find(IsPlayerHome)`
//     带 Lambda 全地图查找；MonolithMigration 每 interval 对 QuestsListForReading 做 Any 全列表扫描）

// ⇒ 三项点名路径只消一项 ⇒ **仍有部分未覆盖。**
//
// ══ 六、失效完备性 ══
// Validate() 在真程序集上逐条重新解码两个 MoveNext 的 187 / 136 条指令，并断言：


//   `List<StorytellerComp>::Add` 在本体内的命中数（用于确认本方法只读不改）；
//   编造成员名命中数精确为 0；解码器 call 目标解析数 > 0。任一不符 ⇒ Gate Block，永不安装。
//
// ══ 七、R4 生效性闸 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：它把「每次调用重算的常量」换成
// 「每次调用一次引用校验的查表」，与 1.7 的 15/1000/30000 tick 各节奏常量**全部解耦**。
// 每被调用一次即生效一次，不存在静默空转。

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G1639", "OnOffCycle/FactionInteraction 每 interval 的 storytellerComps.IndexOf 线性查找改走带引用校验的 O(1) 缓存索引", 2, HostGen.V17)]
        public static class G1639
        {
            public static ModuleState State;
            public const string ContractId = "G1639.D11.1.comp-indexof-cached-index.v1";

            public const string ContractDescription =
                "本模块消除的重复成本中 OnOffCycle 与\n" +
                "FactionInteraction 两处的 `storytellerComps.IndexOf(this)` O(n) 线性查找\n" +
                "逐字写「每次调 IncidentCountThisInterval 前以 storytellerComps.IndexOf(this) 做 O(n)\n" +
                "  线性查找（该索引值在 comp 生命周期内恒定却每千 tick 重算）」。\n" +
                "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B，当场实算；\n" +
                "  仪器 S171\\_s171_il.dll 自证四门全过：methods=92,297 / instrs=2,364,143 /\n" +
                "  UNKNOWN=0 / OOB=0 / END_MISMATCH=0 / BRANCH_TARGET_MISALIGNED=0 / OP_TABLE_ENTRIES=226）\n" +
                "  · 两处调用点**不在** comp 自身方法体里，而在其 MakeIntervalIncidents 的**嵌套迭代器状态机**里\n" +
                "    StorytellerComp_OnOffCycle+<MakeIntervalIncidents>d__2::MoveNext\n" +
                "      codeSize=... / ... 条：IL ldfld storytellerComps / IL ldloc.1 /\n" +
                "                               IL callvirt List<StorytellerComp>::IndexOf(StorytellerComp)\n" +
                "    StorytellerComp_FactionInteraction+<MakeIntervalIncidents>d__2::MoveNext\n" +
                "      codeSize=... / ... 条：IL ldfld storytellerComps / IL ldloc.1 /\n" +
                "                               IL callvirt List<StorytellerComp>::IndexOf(StorytellerComp)\n" +
                "  · 全程序集写点扫描（分母 92,297，DECODE_ERRORS=0）：`RimWorld.Storyteller::storytellerComps`\n" +
                "    的 stfld 写点**恰好 1 处** = InitializeStorytellerComps @IL\n" +
                "    ⇒ 该 List 实例初始化后不再被重新赋值。\n" +
                "等价性依据（**不依赖时间假设**）：缓存按「首次出现」建表（与 List.IndexOf 返回第一个匹配一致），\n" +
                "  且返回前**必做一次引用校验** `ReferenceEquals(L[idx], self)`；\n" +
                "  一旦 L 被换序/替换/截断/追加 ⇒ 校验失败 ⇒ 立即退回 `L.IndexOf(self)`。\n" +
                "  ⇒ 即使一个 tick 都没过也不会返回错值。的「索引恒定」只是加速条件，不是安全条件。\n" +
                "机制：把两个 MoveNext 里的 `callvirt List<StorytellerComp>::IndexOf` 换成\n" +
                "  `call G1639.IndexOfCached(List<StorytellerComp>, StorytellerComp)`（栈形与返回类型完全一致）。\n" +
                "  锚点形状必须是 `ldfld storytellerComps / ldloc.1 / callvirt IndexOf`，不符即原样放行。\n" +
                "**如实声明未消除的部分（部分覆盖的根据）**\n" +
                "  · 本条记录点名 2 个方法：`IncidentCycleUtility::IncidentCountThisInterval`（另一个点名成员，\n" +
                "    本身 100 条指令）**完全未触及**；\n" +
                "  · 同条并列的另两处微扫描（ClassicIntro 每 interval Find.Maps.Find(IsPlayerHome) 带 Lambda\n" +
                "    全地图查找；MonolithMigration 每 interval 对 QuestsListForReading 做 Any 全列表扫描）也未触及；\n" +
                "  · 三项逐字点名路径只消一项 ⇒ **该条目仍有部分未覆盖，不得记「已修复」**。\n" +
                "\n" +
                "  · **—— 部分覆盖 ⇒ 不记已修复。**\n" +
                "    该条点名方法数 = 2：IncidentCycleUtility::IncidentCountThisInterval(...)、\n" +
                "    Storyteller::InitializeStorytellerComps。\n" +
                "    · InitializeStorytellerComps 路径：它只被用作「该字段只写一次」的**证明来源**，本模块不改它；\n" +
                "    · IncidentCountThisInterval 路径：本体未改（它只是 IndexOf 的调用方之一，落点在调用方状态机里）；\n" +
                "    · 的 ClassicIntro / MonolithMigration 两处：未触及。\n" +
                "  · ⚠ 本模块**不覆盖** ：那条点名的 LINQ/闭包/迭代器分配里没有 IndexOf。\n" +
                "挂载点\n" +
                "  · RimWorld.StorytellerComp_OnOffCycle+<MakeIntervalIncidents>d__2::MoveNext（transpiler，真实靶）\n" +
                "  · RimWorld.StorytellerComp_FactionInteraction+<MakeIntervalIncidents>d__2::MoveNext（transpiler，真实靶）\n" +
                "  ⚠ 两者都是编译器生成的嵌套迭代器类型，`Type.GetMethods` 只能拿到 MoveNext；\n" +
                "    而同名方法 `MakeIntervalIncidents` 本身只是 6~9 条指令的迭代器包装器。\n" +
                "安全阀\n" +
                "  · Validate 逐条重新解码 187 / 136 条指令并断言全部锚点计数（见第六节），不符 ⇒ 返回非 null ⇒ Gate Block。\n" +
                "  · 负对照：编造成员名 S171_NOT_A_MEMBER_zzz 的命中数必须精确为 0。\n" +
                "  · 解码器 call 目标解析数必须 > 0。\n" +
                "  · transpiler 内任何异常 ⇒ faults++ 且原样放行。";

            // ── 1.7 IL 实读指纹（当场实算）──
            private const int OnOffInstrs = 187, OnOffCodeSize = 556;
            private const int FactInstrs = 136, FactCodeSize = 388;

            private const string OnOffTypeName = "RimWorld.StorytellerComp_OnOffCycle+<MakeIntervalIncidents>d__2";
            private const string FactTypeName = "RimWorld.StorytellerComp_FactionInteraction+<MakeIntervalIncidents>d__2";
            private const string ListOfCompGeneric = "System.Collections.Generic.List`1";
            private const string CompFieldName = "storytellerComps";
            private const string CompTypeName = "RimWorld.Storyteller";

            private static Type tOnOff, tFact, tComp;
            private static MethodInfo mOnOff, mFact;
            private static FieldInfo fComps;
            private static bool resolved;

            private static readonly Dictionary<StorytellerComp, int> IndexOf = new Dictionary<StorytellerComp, int>();
            private static List<StorytellerComp> cachedList;
            private static int cachedCount = -1;

            private static long lookups, cacheHits, rebuilds, fallbacks, faults;

            public static void Bind(ModuleState state) { State = state; }
            // ★ RimLean 特敏探针：纯Transpiler安装期改写（把两MoveNext内的List.IndexOf改写为call IndexOfCached，织入助手内无Gate每调用守卫，非补丁回调） ⇒ ProbeNoCallPoint，不声明Slot。
            public const bool ProbeNoCallPoint = true;

            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                tOnOff = AccessTools.TypeByName(OnOffTypeName);
                tFact = AccessTools.TypeByName(FactTypeName);
                tComp = AccessTools.TypeByName(CompTypeName);
                if (tOnOff != null) mOnOff = AccessTools.Method(tOnOff, "MoveNext", new Type[0]);
                if (tFact != null) mFact = AccessTools.Method(tFact, "MoveNext", new Type[0]);
                if (tComp != null) fComps = AccessTools.Field(tComp, CompFieldName);
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                var list = new List<MethodBase>();
                if (IsExact(mOnOff, OnOffTypeName)) list.Add(mOnOff);
                if (IsExact(mFact, FactTypeName)) list.Add(mFact);
                return list.ToArray();
            }

            
            // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
            // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
            // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
            // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            private static bool IsExact(MethodInfo m, string typeFull)
            {
                return m != null && m.DeclaringType != null && m.DeclaringType.FullName == typeFull
                       && m.Name == "MoveNext" && m.GetParameters().Length == 0;
            }

            // ══ 替换用的等价实现（返回前必做引用校验，见第三节）══
            public static int IndexOfCached(List<StorytellerComp> list, StorytellerComp self)
            {
                lookups++;
                if (list == null) return -1;                                  // List.IndexOf(null 宿主) 无对应；此处退化
                if (self == null) return list.IndexOf(self);
                if (!ReferenceEquals(list, cachedList) || list.Count != cachedCount) Rebuild(list);
                int idx;
                if (IndexOf.TryGetValue(self, out idx)
                    && idx >= 0 && idx < list.Count
                    && ReferenceEquals(list[idx], self)) { cacheHits++; return idx; }
                fallbacks++;                                                   // 校验不过 ⇒ 原版逐位语义
                return list.IndexOf(self);
            }

            private static void Rebuild(List<StorytellerComp> list)
            {
                IndexOf.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    StorytellerComp c = list[i];
                    if (c != null && !IndexOf.ContainsKey(c)) IndexOf.Add(c, i);   // 首次出现，与 IndexOf 同语义
                }
                cachedList = list; cachedCount = list.Count;
                rebuilds++;
            }

            public static void ResetCache()
            {
                IndexOf.Clear(); cachedList = null; cachedCount = -1;
            }

            public static long Lookups { get { return lookups; } }
            public static long CacheHits { get { return cacheHits; } }
            public static long Rebuilds { get { return rebuilds; } }
            public static long Fallbacks { get { return fallbacks; } }
            public static long Faults { get { return faults; } }

            // ══ transpiler ══
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
            {
                Resolve();
                var src = new List<CodeInstruction>(instructions);
                try
                {
                    int hit = -1;
                    for (int i = 2; i < src.Count; i++)
                    {
                        var mi = src[i].operand as MethodInfo;
                        if (mi == null) continue;
                        if (src[i].opcode != OpCodes.Callvirt || mi.Name != "IndexOf") continue;
                        if (!IsListOfStorytellerComp(mi)) continue;
                        var f = src[i - 2].operand as FieldInfo;
                        if (src[i - 2].opcode != OpCodes.Ldfld || f == null || f.Name != CompFieldName) continue;
                        if (f.DeclaringType == null || f.DeclaringType.FullName != CompTypeName) continue;
                        if (src[i - 1].opcode != OpCodes.Ldloc_1) continue;
                        hit = i; break;
                    }
                    if (hit < 0) return src;                                  // 形态不符 ⇒ 原样放行

                    var outList = new List<CodeInstruction>(src.Count);
                    for (int i = 0; i < src.Count; i++)
                    {
                        if (i == hit) outList.Add(new CodeInstruction(OpCodes.Call,
                            AccessTools.Method(typeof(G1639), "IndexOfCached")));
                        else outList.Add(src[i]);
                    }
                    return outList;
                }
                catch
                {
                    faults++;
                    return src;
                }
            }

            private static bool IsListOfStorytellerComp(MethodInfo mi)
            {
                if (mi.DeclaringType == null) return false;
                var dt = mi.DeclaringType;
                var g = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
                if (g.FullName != ListOfCompGeneric) return false;
                try
                {
                    var args = dt.GetGenericArguments();
                    return args.Length == 1 && args[0].FullName == "RimWorld.StorytellerComp";
                }
                catch { return false; }
            }

            // ══ 锚点判据 ══
            public static string Report()
            {
                return "G1639 查找=" + lookups + "｜缓存命中=" + cacheHits + "｜重建=" + rebuilds + "｜回退原查找=" + fallbacks + "｜故障=" + faults;
            }

            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G1639要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G1639宿主代际=" + Gate.HostGenerationName
                         + "，两个 MoveNext 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
                if (tComp == null) return "G1639原 " + CompTypeName + " 类型缺失";
                if (fComps == null) return "G1639原 " + CompTypeName + "." + CompFieldName + " 字段缺失";
                if (!IsExact(mOnOff, OnOffTypeName)) return "G1639原 " + OnOffTypeName + "::MoveNext 缺失或身份不符（靶 1）";
                if (!IsExact(mFact, FactTypeName)) return "G1639原 " + FactTypeName + "::MoveNext 缺失或身份不符（靶 2）";

                BuildOpTable();
                if (OpTable == null || OpTable.Count < 200)
                    return "G1639解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

                string a = CheckBody(mOnOff, "OnOffCycle", OnOffInstrs, OnOffCodeSize);
                if (a != null) return a;
                string b = CheckBody(mFact, "FactionInteraction", FactInstrs, FactCodeSize);
                if (b != null) return b;
                return null;   // PASS
            }

            private static string CheckBody(MethodInfo m, string tag, int wantInstrs, int wantCodeSize)
            {
                List<CodeInstruction> body; string why;
                if (!TryDecode(m, out body, out why)) return "G1639原 " + tag + " MoveNext IL 解码失败：" + why;
                if (body.Count != wantInstrs)
                    return "G1639原 " + tag + " MoveNext 指令数=" + body.Count + "，要求" + wantInstrs + "（1.7 实测指纹）";
                int cs = CodeSize(m);
                if (cs != wantCodeSize)
                    return "G1639原 " + tag + " MoveNext codeSize=" + cs + "，要求" + wantCodeSize + "（1.7 实测指纹）";

                int nIdx = 0, nCompField = 0, nWrites = 0, nAdds = 0, nCalls = 0, nNull = 0, nFake = 0, hit = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    var mi = body[i].operand as MethodInfo;
                    if (mi != null)
                    {
                        if (body[i].opcode == OpCodes.Call || body[i].opcode == OpCodes.Callvirt)
                        {
                            nCalls++;
                            if (mi.Name == "S171_NOT_A_MEMBER_zzz") nFake++;
                            if (body[i].opcode == OpCodes.Callvirt && mi.Name == "IndexOf" && IsListOfStorytellerComp(mi))
                            { nIdx++; if (hit < 0) hit = i; }
                            if (mi.Name == "Add" && mi.DeclaringType != null && IsListOfStorytellerComp2(mi.DeclaringType)) nAdds++;
                        }
                    }
                    else if (body[i].opcode == OpCodes.Call || body[i].opcode == OpCodes.Callvirt) nNull++;

                    var fi = body[i].operand as FieldInfo;
                    if (fi == null) continue;
                    if (fi.Name == CompFieldName && fi.DeclaringType != null && fi.DeclaringType.FullName == CompTypeName)
                    {
                        if (body[i].opcode == OpCodes.Ldfld) nCompField++;
                        if (body[i].opcode == OpCodes.Stfld) nWrites++;
                    }
                }
                if (nCalls == 0)
                    return "G1639解码器自证失败：" + tag + " MoveNext 的 call 目标解析数为 0（null 操作数 " + nNull
                         + "）—— 不作 IL 判负";
                if (nFake != 0) return "G1639负对照失败：编造成员名命中数=" + nFake + "，要求0 ⇒ 解码器不可信";
                if (nIdx != 1)
                    return "G1639原 " + tag + " MoveNext 的 List<StorytellerComp>::IndexOf 命中数=" + nIdx + "，要求1";
                if (nWrites != 0)
                    return "G1639原 " + tag + " MoveNext 内出现 stfld storytellerComps " + nWrites + " 处 ⇒ 它不是只读消费方";
                if (nAdds != 0)
                    return "G1639原 " + tag + " MoveNext 内出现 List<StorytellerComp>::Add " + nAdds + " 处 ⇒ 它会改列表";
                if (nCompField < 1)
                    return "G1639原 " + tag + " MoveNext 未见 ldfld storytellerComps ⇒ 该体不是本模块认定的调用点";
                if (hit < 2) return "G1639原 " + tag + " MoveNext 的 IndexOf 调用点前不足 2 条指令";
                var pf = body[hit - 2].operand as FieldInfo;
                if (body[hit - 2].opcode != OpCodes.Ldfld || pf == null || pf.Name != CompFieldName
                    || pf.DeclaringType == null || pf.DeclaringType.FullName != CompTypeName)
                    return "G1639原 " + tag + " MoveNext 的 IndexOf 前第 2 条不是 ldfld storytellerComps ⇒ 锚点形状已变";
                if (body[hit - 1].opcode != OpCodes.Ldloc_1)
                    return "G1639原 " + tag + " MoveNext 的 IndexOf 前 1 条不是 ldloc.1（this）⇒ 锚点形状已变";
                return null;
            }

            private static bool IsListOfStorytellerComp2(Type dt)
            {
                var g = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
                if (g.FullName != ListOfCompGeneric) return false;
                try
                {
                    var args = dt.GetGenericArguments();
                    return args.Length == 1 && args[0].FullName == "RimWorld.StorytellerComp";
                }
                catch { return false; }
            }

            private static int CodeSize(MethodBase m)
            {
                try { var b = m.GetMethodBody(); if (b == null) return -1; var x = b.GetILAsByteArray(); return x == null ? -1 : x.Length; }
                catch { return -1; }
            }

            
            private static Dictionary<short, OpCode> OpTable;
            private static void BuildOpTable()
            {
                OpTable = new Dictionary<short, OpCode>();
                foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    var oc = (OpCode)f.GetValue(null);
                    OpTable[(short)(oc.Value & 0xFFFF)] = oc;   
                }
            }

            private static int OperandSize(OperandType k, byte[] il, int pos)
            {
                switch (k)
                {
                    case OperandType.InlineNone: return 0;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: return 1;
                    case OperandType.InlineVar: return 2;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI: return 4;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: return 8;
                    case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                    default: return 0;
                }
            }

            private static bool TryDecode(MethodBase m, out List<CodeInstruction> body, out string why)
            {
                body = new List<CodeInstruction>(); why = "";
                byte[] ilb;
                try { ilb = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray(); }
                catch (Exception e) { why = e.GetType().Name; return false; }
                if (ilb == null) { why = "NOBODY"; return false; }
                var mod = m.Module;
                int pos = 0;
                while (pos < ilb.Length)
                {
                    byte b = ilb[pos++];
                    short v = b;
                    if (b == 0xFE) { if (pos >= ilb.Length) { why = "FE_TRUNC"; return false; } v = (short)(0xFE00 | ilb[pos++]); }
                    OpCode oc;
                    if (!OpTable.TryGetValue(v, out oc)) { why = "UNKNOWN_0x" + v.ToString("X4"); return false; }
                    int sz = OperandSize(oc.OperandType, ilb, pos);
                    int opnd = pos, next = pos + sz;
                    if (next > ilb.Length) { why = "OOB"; return false; }
                    var ci = new CodeInstruction(oc);
                    try
                    {
                        switch (oc.OperandType)
                        {
                            case OperandType.InlineMethod: ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineField: ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineType: ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineString: ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineTok: ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                            case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                            case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                            case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                            case OperandType.InlineVar: ci.operand = BitConverter.ToUInt16(ilb, opnd); break;
                            case OperandType.ShortInlineVar: ci.operand = ilb[opnd]; break;
                            case OperandType.InlineBrTarget: ci.operand = opnd + 4 + BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineBrTarget: ci.operand = opnd + 1 + (sbyte)ilb[opnd]; break;
                            case OperandType.InlineSwitch:
                                {
                                    int n = BitConverter.ToInt32(ilb, opnd);
                                    var tgs = new int[n]; int q = opnd + 4, bse = opnd + 4;
                                    for (int i = 0; i < n; i++) { tgs[i] = bse + BitConverter.ToInt32(ilb, q); q += 4; }
                                    ci.operand = tgs; break;
                                }
                        }
                    }
                    catch { ci.operand = null; }
                    body.Add(ci);
                    pos = next;
                }
                if (pos != ilb.Length) { why = "END_MISMATCH " + pos + "/" + ilb.Length; return false; }
                return true;
            }
        }
    }
