using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // S1_P125 · G9300 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    
    //
    
    //   实例方法（this 占 arg0）、1 个形参 slate（RimWorld.QuestGen.Slate）、无泛型、返回 void，
    
    
    
    
    //     tmpMinFractions.Add(this.minFraction1.GetValue(slate));   // …2..5 同形
    
    //     tmpZeroIfFractionBelow.Add(this.zeroIfFractionBelow1.GetValue(slate)); // …2..5 同形
    //     Rand.SplitRandomly(num, this.countToSplit.GetValue(slate),
    
    
    
    
    
    
    
    
    
    //   成员形态实测：QuestNode_SplitRandomly 的 storeAsFormat/storeAs1..5、valueToSplit、countToSplit、
    //     zeroIfFractionBelow1..5、minFraction1..5 均为 public 实例字段；tmpValues/tmpZeroIfFractionBelow/
    
    //     DoWork 为 private 实例方法；SlateRef`1<T>::GetValue(Slate) 实读为
    
    
    //
    // 本模块：Harmony Prefix 接管整个方法体，只把六处「同一 storeAs* 字段连取两次 GetValue」压成一次。
    //   原版形态（逐条实测）：guard 取一次 → 非空才进入 → 再取一次同一个值 → 写入 slate。
    //   严格等价性依据：Slate::TryGet<T> 的失败/类型不符分支才写日志，而成功分支无任何副作用；
    //   第二次取值只在第一次非 null 时执行，此时两次取值之间既没有 slate 写入也没有其它调用
    //   （storeAsFormat 的 Set 发生在第二次取值之后），故两次结果恒等、且日志次数不变。
    //   其余一切（Rand.SplitRandomly 一次调用、两个 List 的 Clear/Add 次序、tmpValues 不清空、
    //   逐 i 升序的 Set 次序、box 的枚举类型）逐条照原版。
    // 安全阀：State 未启用、关键引用为空一律 return true；任何异常一律 return true 交还原生执行。
    [LeanModule("G9300", "分割随机：SlateRef 取值去重", 1, HostGen.V17)]
    public static class G9300
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(625)；打点见 Prefix（Entered=入口 / Fallback=guard 判否放行原版 / Hit=命中 / Miss=未命中；异常 catch 路径不计）。
        private const int Slot = 624;

        public const string ContractId = "G9300.QuestGen.QuestNode_SplitRandomly.dowork-getvalue-dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_SplitRandomly::" +
            "DoWork(RimWorld.QuestGen.Slate)@0x0600D7D4。" +
            "消除成本路径：原方法对 storeAsFormat 与 storeAs1..5 六个 SlateRef<string> 字段各连续调用两次 " +
            "GetValue(slate)（先做 null 守卫、再取一次同一个值写回），每次 GetValue 都要经 " +
            "SlateRef::TryGetValue → Slate::TryGet<T>，内含 GenText::NullOrEmpty 判定、" +
            "QuestGenUtility::NormalizeVarPath 字符串规范化与字典查找；本模块用 Harmony Prefix 接管，" +
            "把每个字段的两次取值压成一次局部变量复用，共省 6 次重复取值/每次调用。" +
            "行为严格等价依据：1.7 当前版本 IL 实读（648B / ... 条 / 形参 slate）显示 Slate::TryGet<T> 仅在" +
            "键缺失或类型不符时写日志、成功分支无副作用；第二次取值只在第一次非 null 时到达，" +
            "其间无 slate 写入、无其它调用，两次结果恒等且日志次数不变。" +
            "Rand::SplitRandomly 调用次数/参数/次序、tmpMinFractions 与 tmpZeroIfFractionBelow 的 " +
            "Clear+5×Add、tmpValues 不清空、逐 i 升序的 Set 次序与 box 的枚举类型全部照原版。" +
            "安全阀：State 未启用或关键引用为空一律 return true；任何异常一律 return true 交还原生执行。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        // ── 当前版本实测指纹（2026-12-15 本地实算；宿主换代或改版即 Block，绝不放行）────────
        private const int TargetCodeSize = 648;
        private const int TargetInsnCount = 206;
        private const int TargetGetValueCalls = 24;
        private const int TargetSetCalls = 6;
        private const int TargetSplitRandomlyCalls = 1;
        private const int TargetNamedCalls = 1;
        private const int TargetFormattedCalls = 1;
        private const int TargetListAddCalls = 10;
        private const int TargetListClearCalls = 2;
        private const int TargetBoxCount = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo fieldTmpValues;
        private static FieldInfo fieldTmpZeroIfFractionBelow;
        private static FieldInfo fieldTmpMinFractions;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = typeof(QuestNode_SplitRandomly).GetMethod("DoWork",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, new Type[] { typeof(Slate) }, null);
            fieldTmpValues = typeof(QuestNode_SplitRandomly).GetField("tmpValues",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            fieldTmpZeroIfFractionBelow = typeof(QuestNode_SplitRandomly).GetField("tmpZeroIfFractionBelow",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            fieldTmpMinFractions = typeof(QuestNode_SplitRandomly).GetField("tmpMinFractions",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一目标，不依赖 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo m = targetMethod;
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9300).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m, prefix: new HarmonyMethod(pre));
        }

        // ── 极简 IL 走步器：宽度表由运行时权威 OpCodes 反射生成（禁手搓），走完须恰好落到方法体末尾 ──
        private struct Ins
        {
            public int Offset;
            public short Opcode;
            public int Token;
        }

        private static Dictionary<short, OpCode> opcodeTable;

        private static Dictionary<short, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[oc.Value] = oc;
            }
            opcodeTable = d;
            return d;
        }

        private static int OperandSize(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return 4;
            }
        }

        /// <summary>走完整段 IL；任何解析失败或未恰好落到末尾都返回 false（fail-closed，绝不当成通过）。</summary>
        private static bool TryWalk(MethodInfo m, out List<Ins> insns)
        {
            insns = new List<Ins>();
            try
            {
                MethodBody body = m.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;
                Dictionary<short, OpCode> table = OpcodeTable();
                int pos = 0;
                while (pos < il.Length)
                {
                    int start = pos;
                    short code = il[pos++];
                    if (code == 0xFE)
                    {
                        if (pos >= il.Length) return false;
                        code = (short)(0xFE00 | il[pos++]);
                    }
                    OpCode oc;
                    if (!table.TryGetValue(code, out oc)) return false;
                    int size = OperandSize(oc.OperandType);
                    int token = 0;
                    if (size < 0)
                    {
                        if (pos + 4 > il.Length) return false;
                        int n = BitConverter.ToInt32(il, pos);
                        if (n < 0 || pos + 4 + 4 * n > il.Length) return false;
                        pos += 4 + 4 * n;
                    }
                    else
                    {
                        if (pos + size > il.Length) return false;
                        if (oc.OperandType == OperandType.InlineMethod || oc.OperandType == OperandType.InlineField ||
                            oc.OperandType == OperandType.InlineTok)
                            token = BitConverter.ToInt32(il, pos);
                        pos += size;
                    }
                    Ins ins = new Ins();
                    ins.Offset = start;
                    ins.Opcode = code;
                    ins.Token = token;
                    insns.Add(ins);
                }
                return pos == il.Length;   // 自校准：走完必须恰好等于 codeSize
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9300", e);
                return false;
            }
        }

        private static bool OwnerMatches(Type dt, string owner)
        {
            if (dt == null) return false;
            if (dt.Name == owner) return true;
            if (dt.IsGenericType && dt.GetGenericTypeDefinition().Name == owner) return true;
            return dt.FullName == owner;
        }

        /// <summary>按「解析后的声明类型 + 方法名」计数，绝不比裸 MetadataToken（跨表编号空间永不相等）。</summary>
        private static int CountCalls(MethodInfo m, List<Ins> insns, string owner, string name)
        {
            int n = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                Ins ins = insns[i];
                if (ins.Opcode != 0x28 && ins.Opcode != 0x6F && ins.Opcode != 0x73) continue;   
                MethodBase mb;
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9300", e); continue; }
                if (mb == null || !OwnerMatches(mb.DeclaringType, owner)) continue;
                if (mb.Name != name) continue;
                n++;
            }
            return n;
        }

        
        private static int CountFieldAddress(MethodInfo m, List<Ins> insns, string fieldName)
        {
            int n = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                Ins ins = insns[i];
                if (ins.Opcode != 0x7C) continue;   
                FieldInfo fi;
                try { fi = m.Module.ResolveField(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9300", e); continue; }
                if (fi == null || fi.Name != fieldName) continue;
                n++;
            }
            return n;
        }

        private static int CountOpcode(List<Ins> insns, short opcode)
        {
            int n = 0;
            for (int i = 0; i < insns.Count; i++) if (insns[i].Opcode == opcode) n++;
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9300要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9300宿主代际=" + Gate.HostGenerationName + "不在登记内";

            MethodInfo m = targetMethod;
            if (m == null) return "G9300锚点失败:QuestNode_SplitRandomly.DoWork(Slate)缺失";
            if (m.DeclaringType != typeof(QuestNode_SplitRandomly)) return "G9300锚点失败:DoWork声明类型异常";
            if (m.IsStatic) return "G9300锚点失败:目标为静态方法(1.7实测实例方法,须用__instance)";
            if (m.ReturnType != typeof(void)) return "G9300锚点失败:返回类型非void";
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != 1) return "G9300锚点失败:参数数=" + ps.Length + ",1.7实测 1";
            if (ps[0].ParameterType != typeof(Slate)) return "G9300锚点失败:第0参类型=" + ps[0].ParameterType + "(签名漂移)";
            if (ps[0].Name != "slate") return "G9300锚点失败:第0参名=" + ps[0].Name + ",1.7实测 slate(补丁按名绑定,名不符即静默不挂)";

            if (fieldTmpValues == null || !fieldTmpValues.IsStatic) return "G9300反射成员异常:tmpValues须为静态字段";
            if (fieldTmpZeroIfFractionBelow == null || !fieldTmpZeroIfFractionBelow.IsStatic) return "G9300反射成员异常:tmpZeroIfFractionBelow须为静态字段";
            if (fieldTmpMinFractions == null || !fieldTmpMinFractions.IsStatic) return "G9300反射成员异常:tmpMinFractions须为静态字段";
            if (fieldTmpValues.FieldType != typeof(List<float>)) return "G9300反射成员异常:tmpValues类型=" + fieldTmpValues.FieldType;
            if (fieldTmpZeroIfFractionBelow.FieldType != typeof(List<float>)) return "G9300反射成员异常:tmpZeroIfFractionBelow类型=" + fieldTmpZeroIfFractionBelow.FieldType;
            if (fieldTmpMinFractions.FieldType != typeof(List<float>)) return "G9300反射成员异常:tmpMinFractions类型=" + fieldTmpMinFractions.FieldType;

            MethodInfo pre = typeof(G9300).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9300 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 2
                || pp[0].ParameterType != typeof(QuestNode_SplitRandomly) || pp[1].ParameterType != typeof(Slate))
                return "G9300 Prefix 签名异常:要求 bool Prefix(QuestNode_SplitRandomly, Slate)";
            if (pp[1].Name != "slate") return "G9300 Prefix 形参名异常:第1参须为 slate(按名绑定)";

            List<Ins> insns;
            if (!TryWalk(m, out insns)) return "G9300锚点:DoWork IL 无法完整走完(解码失败或长度不闭合)";
            if (insns.Count != TargetInsnCount)
                return "G9300锚点:DoWork 指令数=" + insns.Count + ",1.7实测 " + TargetInsnCount;
            int cs = m.GetMethodBody().GetILAsByteArray().Length;
            if (cs != TargetCodeSize) return "G9300锚点:DoWork codeSize=" + cs + ",1.7实测 " + TargetCodeSize;

            int n = CountCalls(m, insns, "SlateRef`1", "GetValue");
            if (n != TargetGetValueCalls) return "G9300锚点:SlateRef::GetValue=" + n + ",1.7实测 " + TargetGetValueCalls;
            n = CountCalls(m, insns, "Slate", "Set");
            if (n != TargetSetCalls) return "G9300锚点:Slate::Set=" + n + ",1.7实测 " + TargetSetCalls;
            n = CountCalls(m, insns, "Rand", "SplitRandomly");
            if (n != TargetSplitRandomlyCalls) return "G9300锚点:Rand::SplitRandomly=" + n + ",1.7实测 " + TargetSplitRandomlyCalls;
            n = CountCalls(m, insns, "NamedArgumentUtility", "Named");
            if (n != TargetNamedCalls) return "G9300锚点:NamedArgumentUtility::Named=" + n + ",1.7实测 " + TargetNamedCalls;
            n = CountCalls(m, insns, "GrammarResolverSimpleStringExtensions", "Formatted");
            if (n != TargetFormattedCalls) return "G9300锚点:Formatted=" + n + ",1.7实测 " + TargetFormattedCalls;
            n = CountCalls(m, insns, "List`1", "Add");
            if (n != TargetListAddCalls) return "G9300锚点:List::Add=" + n + ",1.7实测 " + TargetListAddCalls;
            n = CountCalls(m, insns, "List`1", "Clear");
            if (n != TargetListClearCalls) return "G9300锚点:List::Clear=" + n + ",1.7实测 " + TargetListClearCalls;
            n = CountOpcode(insns, 0x8C);
            if (n != TargetBoxCount) return "G9300锚点:box=" + n + ",1.7实测 " + TargetBoxCount;

            // ── 自校准锚点：本模块去重的前提是「六个 storeAs* 各被取址两次、其余 SlateRef 各一次」──
            string[] twiceFields = new string[] { "storeAsFormat", "storeAs1", "storeAs2", "storeAs3", "storeAs4", "storeAs5" };
            for (int i = 0; i < twiceFields.Length; i++)
            {
                int c = CountFieldAddress(m, insns, twiceFields[i]);
                if (c != 2) return "G9300锚点:" + twiceFields[i] + " 取址=" + c + ",1.7实测 2(守卫+使用各一次,去重前提)";
            }
            string[] onceFields = new string[] { "valueToSplit", "countToSplit",
                "minFraction1", "minFraction2", "minFraction3", "minFraction4", "minFraction5",
                "zeroIfFractionBelow1", "zeroIfFractionBelow2", "zeroIfFractionBelow3", "zeroIfFractionBelow4", "zeroIfFractionBelow5" };
            for (int i = 0; i < onceFields.Length; i++)
            {
                int c = CountFieldAddress(m, insns, onceFields[i]);
                if (c != 1) return "G9300锚点:" + onceFields[i] + " 取址=" + c + ",1.7实测 1";
            }

            if (AccessTools.Method(typeof(QuestNode_SplitRandomly), "DoWorkX") != null)
                return "G9300负对照失守:编造方法 DoWorkX 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_SplitRandomly), "storeAs9") != null)
                return "G9300负对照失守:编造字段 storeAs9 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_SplitRandomly), "tmpValuesX") != null)
                return "G9300负对照失守:编造字段 tmpValuesX 竟然存在(判据空转)";
            return null;
        }

        private static bool Prefix(QuestNode_SplitRandomly __instance, Slate slate)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null || slate == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }

            FieldInfo fv = fieldTmpValues;
            FieldInfo fz = fieldTmpZeroIfFractionBelow;
            FieldInfo fm = fieldTmpMinFractions;
            if (fv == null || fz == null || fm == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

            bool committed = false;
            try
            {
                List<float> tmpValues = fv.GetValue(null) as List<float>;
                List<float> tmpZeroIfFractionBelow = fz.GetValue(null) as List<float>;
                List<float> tmpMinFractions = fm.GetValue(null) as List<float>;
                if (tmpValues == null || tmpZeroIfFractionBelow == null || tmpMinFractions == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                float? valueToSplit = __instance.valueToSplit.GetValue(slate);
                float num = valueToSplit.GetValueOrDefault(1f);

                tmpMinFractions.Clear();
                tmpMinFractions.Add(__instance.minFraction1.GetValue(slate));
                tmpMinFractions.Add(__instance.minFraction2.GetValue(slate));
                tmpMinFractions.Add(__instance.minFraction3.GetValue(slate));
                tmpMinFractions.Add(__instance.minFraction4.GetValue(slate));
                tmpMinFractions.Add(__instance.minFraction5.GetValue(slate));

                tmpZeroIfFractionBelow.Clear();
                tmpZeroIfFractionBelow.Add(__instance.zeroIfFractionBelow1.GetValue(slate));
                tmpZeroIfFractionBelow.Add(__instance.zeroIfFractionBelow2.GetValue(slate));
                tmpZeroIfFractionBelow.Add(__instance.zeroIfFractionBelow3.GetValue(slate));
                tmpZeroIfFractionBelow.Add(__instance.zeroIfFractionBelow4.GetValue(slate));
                tmpZeroIfFractionBelow.Add(__instance.zeroIfFractionBelow5.GetValue(slate));

                // 原版：tmpValues 此处不清空（由 SplitRandomly 自己写满），本模块保持。
                // SplitRandomly 是首个不可幂等副作用（消耗 RNG）；其后再抛异常不得回落原版重跑。
                committed = true;
                Rand.SplitRandomly(num, __instance.countToSplit.GetValue(slate),
                    tmpValues, tmpZeroIfFractionBelow, tmpMinFractions);

                for (int i = 0; i < tmpValues.Count; i++)
                {
                    // 去重：原版此处对同一字段取两次值（守卫一次、写回一次），第二次只在第一次非空时到达。
                    string text = __instance.storeAsFormat.GetValue(slate);
                    if (text != null)
                    {
                        string key = GrammarResolverSimpleStringExtensions.Formatted(text,
                            NamedArgumentUtility.Named((object)(MentalStateCategory)i, "INDEX"));
                        slate.Set(key, tmpValues[i], false);
                    }

                    if (i == 0)
                    {
                        string t1 = __instance.storeAs1.GetValue(slate);
                        if (t1 != null) slate.Set(t1, tmpValues[i], false);
                    }
                    else if (i == 1)
                    {
                        string t2 = __instance.storeAs2.GetValue(slate);
                        if (t2 != null) slate.Set(t2, tmpValues[i], false);
                    }
                    else if (i == 2)
                    {
                        string t3 = __instance.storeAs3.GetValue(slate);
                        if (t3 != null) slate.Set(t3, tmpValues[i], false);
                    }
                    else if (i == 3)
                    {
                        string t4 = __instance.storeAs4.GetValue(slate);
                        if (t4 != null) slate.Set(t4, tmpValues[i], false);
                    }
                    else if (i == 4)
                    {
                        string t5 = __instance.storeAs5.GetValue(slate);
                        if (t5 != null) slate.Set(t5, tmpValues[i], false);
                    }
                }

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                // 异常处理：捕获真异常并经 Gate.Desc 记入 Gate 原因，不再静默吞堆栈。
                // 首个副作用（Rand 消耗/slate 写入）之后：不回落原版重跑，按原版语义原样外抛，
                // 避免 Rand 二次消费与半程 slate 被重写；尚无副作用时才 fail-safe 回落原生。
                if (committed) throw;
                fallbacks++;
                Gate.Block(State, "G9300.分割随机接管/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9300 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
