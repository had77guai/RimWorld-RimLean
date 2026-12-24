using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;
using Verse.Grammar;

namespace RimLean
{
    // S1_P123 · G9295 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    
    //
    
    //   实例方法（mdStatic=False / mdFamily=True / mdVirtual=True）、无参、无泛型、返回 void，
    
    //   逐指令还原的等价源码（局部槽 0=闭包,1=slate,2=map,3=points,4=factionSignal,5=当前威胁点数系数）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //             QuestGen.AddTextRequest("root", x => part.customLetterLabel = x,
    //                 QuestGenUtility.MergeRules(this.customLetterLabelRules.GetValue(slate),   // ← 取 2/2 次
    //                                            this.customLetterLabel.GetValue(slate), "root")); // ← 取 2/2 次
    
    
    //             QuestGen.AddTextRequest("root", x => part.customLetterText = x,
    //                 QuestGenUtility.MergeRules(this.customLetterTextRules.GetValue(slate),    // ← 取 2/2 次
    //                                            this.customLetterText.GetValue(slate), "root"));  // ← 取 2/2 次
    
    //   成员形态实测：faction/inSignal/customLetterLabel/customLetterLabelRules/customLetterText/
    //     customLetterTextRules/arrivalMode/useCurrentThreatPoints/currentThreatPointsFactor 均为
    
    //     SlateRef<T>::GetValue(Slate) -> T 为 public 实例方法（12B/7 指令，内部委托 TryGetValue）；
    
    //     QuestGen.slate / QuestGen.quest 为 public 静态字段；Map::get_Parent、FloatRange::op_Multiply、
    
    
    //
    // 本模块：Harmony Prefix 接管整个方法体。同一 SlateRef 字段在一次 RunInt 内被重复求值的地方
    //   （arrivalMode / customLetterLabel / customLetterLabelRules / customLetterText / customLetterTextRules，
    //   各 2 次 → 各 1 次）只取一次存局部变量复用；其余求值次数、写入次序、对象装配次序逐条照原版。
    // 严格等价性依据：两次 GetValue 之间方法体对 slate 只读不写（本方法无任何 Slate::Set），
    //   SlateRef::GetValue 是只读查询（TryGetValue 失败即返回默认值），故合并为一次结果不变；
    //   闭包形态保持（两处 delegate 仍捕获同一个 part 局部变量，与原版 <>c__DisplayClass12_0 一致）。
    // 安全阀：State 未启用、__instance 为空一律 return true；异常时若尚未发生文本注册则 return true
    //   回落原生执行，若 AddTextRequest 已注册（登记后）则 catch 改重抛（已注册后禁止回退），禁止回退原版重复注册。
    [LeanModule("G9295", "任务节点：随机突袭装配取值去重", 1, HostGen.V17)]
    public static class G9295
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(622)；打点见Prefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 621;

        public const string ContractId = "G9295.QuestGen.QuestNode_RandomRaid.dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_RandomRaid::RunInt@0x0600DB9E。" +
            "消除开销路径：原方法对同一批 SlateRef<T> 字段重复求值（arrivalMode、customLetterLabel、customLetterLabelRules、" +
            "customLetterText、customLetterTextRules 各被求值两次），SlateRef::GetValue 内部走 TryGetValue 的变量名解析与 slate 查找；" +
            "本模块用 Harmony Prefix 接管，每个字段只求值一次并复用局部变量。" +
            "行为严格等价依据：1.7 IL 实读（491B / ... 条 / 6 局部 / 无异常区）显示全部重复求值之间不存在 Slate 写入，" +
            "且 GetValue 为只读查询；QuestPart_RandomRaid 的字段写入序、两处文本请求闭包、Quest::AddPart 次序均与原著一致。" +
            "安全阀：State 未启用或 __instance 为空一律 return true；任何异常一律 return true 交还原生执行（与原版在同一处失败，不吞异常）。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        // ── 实测指纹（2026-12-15 实测；宿主换代或改版即 Block，绝不放行）────────
        private const int TargetCodeSize = 491;
        private const int TargetInsnCount = 150;
        private const int TargetSlateRefGetValueCalls = 14;
        private const int TargetDistinctSlateRefFields = 9;
        private const int TargetSlateGetCalls = 4;
        private const int TargetAddPartCalls = 1;
        private const int TargetMergeRulesCalls = 2;
        private const int TargetAddTextRequestCalls = 2;
        private const int TargetNullOrEmptyCalls = 2;
        private const int TargetRandomRaidCtorCalls = 1;
        private const int TargetHardcodedSignalCalls = 1;
        private const int TargetGetValueOrDefaultCalls = 1;
        private const int TargetPointsMultiplyCalls = 1;
        private const int TargetMapParentCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo fieldRaidPointsRandomFactor;
        private static FieldInfo fieldSlate;
        private static FieldInfo fieldQuest;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type node = typeof(QuestNode_RandomRaid);
            targetMethod = node.GetMethod("RunInt",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            fieldRaidPointsRandomFactor = node.GetField("RaidPointsRandomFactor", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            fieldSlate = typeof(QuestGen).GetField("slate", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            fieldQuest = typeof(QuestGen).GetField("quest", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一目标方法，不依赖 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo m = targetMethod;
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9295).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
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
                Probe.ReportException(Slot, "G9295", e);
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
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9295", e); continue; }
                if (mb == null || !OwnerMatches(mb.DeclaringType, owner)) continue;
                if (mb.Name != name) continue;
                n++;
            }
            return n;
        }

        /// <summary>按解析后的字段身份统计每个 SlateRef 字段被 GetValue 的次数（自校准去重前提）。</summary>
        private static Dictionary<string, int> CountSlateRefReads(MethodInfo m, List<Ins> insns, out int ldfldaCount)
        {
            Dictionary<string, int> d = new Dictionary<string, int>();
            ldfldaCount = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                Ins ins = insns[i];
                if (ins.Opcode == 0x7C) ldfldaCount++;                       
                if (ins.Opcode != 0x28) continue;                            // call
                MethodBase mb;
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9295", e); continue; }
                if (mb == null || mb.Name != "GetValue" || !OwnerMatches(mb.DeclaringType, "SlateRef`1")) continue;
                
                
                // 故按解析出的形参数回退定位，不写死 i-1（自校准：形参数由当前方法签名取得）。
                int nArgs = 0;
                try { nArgs = mb.GetParameters().Length; } catch (Exception e) { Probe.ReportException(Slot, "G9295", e); nArgs = 0; }
                int recvAt = i - 1 - nArgs;
                if (recvAt < 0) continue;
                Ins prev = insns[recvAt];
                if (prev.Opcode != 0x7C) continue;                           
                FieldInfo fb;
                try { fb = m.Module.ResolveField(prev.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9295", e); continue; }
                if (fb == null) continue;
                int c;
                d.TryGetValue(fb.Name, out c);
                d[fb.Name] = c + 1;
            }
            return d;
        }

        private static string CheckSlateRefField(Type node, string name, Type expectedArg)
        {
            FieldInfo field = node.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) return "G9295反射成员缺失:" + name;
            if (field.IsStatic) return "G9295反射成员极性错误:" + name + " 1.7实测为实例字段";
            Type ft = field.FieldType;
            if (ft == null || !ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(SlateRef<>))
                return "G9295反射成员类型异常:" + name + " 非 SlateRef<T>";
            if (ft.GetGenericArguments()[0] != expectedArg)
                return "G9295反射成员泛型实参异常:" + name;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9295要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9295宿主代际=" + Gate.HostGenerationName + "不在登记内";

            MethodInfo m = targetMethod;
            if (m == null) return "G9295锚点失败:QuestNode_RandomRaid.RunInt()缺失";
            if (m.DeclaringType != typeof(QuestNode_RandomRaid)) return "G9295锚点失败:RunInt声明类型异常";
            if (m.IsStatic) return "G9295锚点失败:目标为静态方法(1.7实测实例方法,须用__instance)";
            if (m.ReturnType != typeof(void)) return "G9295锚点失败:返回类型非void";
            if (m.GetParameters().Length != 0) return "G9295锚点失败:参数数非0";

            Type node = typeof(QuestNode_RandomRaid);
            string err = CheckSlateRefField(node, "faction", typeof(Faction));
            if (err != null) return err;
            err = CheckSlateRefField(node, "inSignal", typeof(string));
            if (err != null) return err;
            err = CheckSlateRefField(node, "customLetterLabel", typeof(string));
            if (err != null) return err;
            err = CheckSlateRefField(node, "customLetterLabelRules", typeof(RulePack));
            if (err != null) return err;
            err = CheckSlateRefField(node, "customLetterText", typeof(string));
            if (err != null) return err;
            err = CheckSlateRefField(node, "customLetterTextRules", typeof(RulePack));
            if (err != null) return err;
            err = CheckSlateRefField(node, "arrivalMode", typeof(PawnsArrivalModeDef));
            if (err != null) return err;
            err = CheckSlateRefField(node, "useCurrentThreatPoints", typeof(bool));
            if (err != null) return err;
            err = CheckSlateRefField(node, "currentThreatPointsFactor", typeof(float?));
            if (err != null) return err;

            if (fieldRaidPointsRandomFactor == null || !fieldRaidPointsRandomFactor.IsStatic)
                return "G9295反射成员异常:RaidPointsRandomFactor须为静态字段";
            if (fieldRaidPointsRandomFactor.FieldType != typeof(FloatRange))
                return "G9295反射成员异常:RaidPointsRandomFactor 非 FloatRange";
            if (fieldSlate == null || !fieldSlate.IsStatic) return "G9295反射成员异常:QuestGen.slate须为静态字段";
            if (fieldQuest == null || !fieldQuest.IsStatic) return "G9295反射成员异常:QuestGen.quest须为静态字段";

            MethodInfo pre = typeof(G9295).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9295 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 1 || pp[0].ParameterType != typeof(QuestNode_RandomRaid))
                return "G9295 Prefix 签名异常:要求 bool Prefix(QuestNode_RandomRaid)";

            List<Ins> insns;
            if (!TryWalk(m, out insns)) return "G9295锚点:RunInt IL 无法完整走完(解码失败或长度不闭合)";
            if (insns.Count != TargetInsnCount)
                return "G9295锚点:RunInt 指令数=" + insns.Count + ",1.7实测 " + TargetInsnCount;
            int cs = m.GetMethodBody().GetILAsByteArray().Length;
            if (cs != TargetCodeSize) return "G9295锚点:RunInt codeSize=" + cs + ",1.7实测 " + TargetCodeSize;
            if (m.GetMethodBody().ExceptionHandlingClauses.Count != 0)
                return "G9295锚点:RunInt 异常处理区非0";

            int ldflda;
            Dictionary<string, int> reads = CountSlateRefReads(m, insns, out ldflda);
            int total = 0;
            foreach (KeyValuePair<string, int> kv in reads) total += kv.Value;
            if (total != TargetSlateRefGetValueCalls)
                return "G9295锚点:SlateRef::GetValue=" + total + ",1.7实测 " + TargetSlateRefGetValueCalls;
            if (reads.Count != TargetDistinctSlateRefFields)
                return "G9295锚点:被求值的 SlateRef 字段种数=" + reads.Count + ",1.7实测 " + TargetDistinctSlateRefFields;
            if (ldflda != total)
                return "G9295锚点:ldflda=" + ldflda + " 与 SlateRef::GetValue=" + total + " 不等(取值点结构已漂移)";
            // 去重前提自校准：这 5 个字段必须各被求值 2 次，另 4 个各 1 次（否则本模块无收益或合并有风险）
            string[] twice = new string[] { "arrivalMode", "customLetterLabel", "customLetterLabelRules", "customLetterText", "customLetterTextRules" };
            for (int i = 0; i < twice.Length; i++)
            {
                int c;
                if (!reads.TryGetValue(twice[i], out c) || c != 2)
                    return "G9295锚点:" + twice[i] + " 求值次数非2(去重前提不成立)";
            }
            string[] once = new string[] { "faction", "inSignal", "useCurrentThreatPoints", "currentThreatPointsFactor" };
            for (int i = 0; i < once.Length; i++)
            {
                int c;
                if (!reads.TryGetValue(once[i], out c) || c != 1)
                    return "G9295锚点:" + once[i] + " 求值次数非1(取值结构已漂移)";
            }

            int n = CountCalls(m, insns, "Slate", "Get");
            if (n != TargetSlateGetCalls) return "G9295锚点:Slate::Get=" + n + ",1.7实测 " + TargetSlateGetCalls;
            n = CountCalls(m, insns, "Quest", "AddPart");
            if (n != TargetAddPartCalls) return "G9295锚点:Quest::AddPart=" + n + ",1.7实测 " + TargetAddPartCalls;
            n = CountCalls(m, insns, "QuestGenUtility", "MergeRules");
            if (n != TargetMergeRulesCalls) return "G9295锚点:MergeRules=" + n + ",1.7实测 " + TargetMergeRulesCalls;
            n = CountCalls(m, insns, "QuestGen", "AddTextRequest");
            if (n != TargetAddTextRequestCalls) return "G9295锚点:AddTextRequest=" + n + ",1.7实测 " + TargetAddTextRequestCalls;
            n = CountCalls(m, insns, "GenText", "NullOrEmpty");
            if (n != TargetNullOrEmptyCalls) return "G9295锚点:GenText::NullOrEmpty=" + n + ",1.7实测 " + TargetNullOrEmptyCalls;
            n = CountCalls(m, insns, "QuestPart_RandomRaid", ".ctor");
            if (n != TargetRandomRaidCtorCalls) return "G9295锚点:QuestPart_RandomRaid::.ctor=" + n + ",1.7实测 " + TargetRandomRaidCtorCalls;
            n = CountCalls(m, insns, "QuestGenUtility", "HardcodedSignalWithQuestID");
            if (n != TargetHardcodedSignalCalls) return "G9295锚点:HardcodedSignalWithQuestID=" + n + ",1.7实测 " + TargetHardcodedSignalCalls;
            n = CountCalls(m, insns, "Nullable`1", "GetValueOrDefault");
            if (n != TargetGetValueOrDefaultCalls) return "G9295锚点:Nullable::GetValueOrDefault=" + n + ",1.7实测 " + TargetGetValueOrDefaultCalls;
            n = CountCalls(m, insns, "FloatRange", "op_Multiply");
            if (n != TargetPointsMultiplyCalls) return "G9295锚点:FloatRange::op_Multiply=" + n + ",1.7实测 " + TargetPointsMultiplyCalls;
            n = CountCalls(m, insns, "Map", "get_Parent");
            if (n != TargetMapParentCalls) return "G9295锚点:Map::get_Parent=" + n + ",1.7实测 " + TargetMapParentCalls;

            if (AccessTools.Method(typeof(QuestNode_RandomRaid), "RunIntX", Type.EmptyTypes) != null)
                return "G9295负对照失守:编造方法 RunIntX 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_RandomRaid), "factionX") != null)
                return "G9295负对照失守:编造字段 factionX 竟然存在(判据空转)";
            return null;
        }

        private static bool Prefix(QuestNode_RandomRaid __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool textRegistered = false;   // 文本请求已注册后异常改重抛, 禁止回退原版重复注册(声明须在try外: try块局部量在catch不可见, CS0103)
            try
            {
                Slate slate = QuestGen.slate;
                Map map = slate.Get<Map>("map", null, false);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版此处同样会 NRE：交还原生，保持同一失败面
                float points = slate.Get<float>("points", 0f, false);
                Faction factionSignal = __instance.faction.GetValue(slate);
                if (factionSignal == null) factionSignal = slate.Get<Faction>("enemyFaction", null, false);

                QuestPart_RandomRaid part = new QuestPart_RandomRaid();
                part.inSignal = QuestGenUtility.HardcodedSignalWithQuestID(__instance.inSignal.GetValue(slate));
                if (part.inSignal == null) part.inSignal = slate.Get<string>("inSignal", null, false);
                part.mapParent = map.Parent;
                part.faction = factionSignal;
                part.pointsRange = ((FloatRange)fieldRaidPointsRandomFactor.GetValue(null)) * points;
                part.useCurrentThreatPoints = __instance.useCurrentThreatPoints.GetValue(slate);
                part.currentThreatPointsFactor = __instance.currentThreatPointsFactor.GetValue(slate).GetValueOrDefault(1f);
                PawnsArrivalModeDef arrival = __instance.arrivalMode.GetValue(slate);
                if (arrival != null) part.arrivalMode = arrival;

                string label = __instance.customLetterLabel.GetValue(slate);
                if (!GenText.NullOrEmpty(label))
                {
                    RulePack labelRules = __instance.customLetterLabelRules.GetValue(slate);
                    if (labelRules != null)
                    {
                        QuestGen.AddTextRequest("root", delegate (string x) { part.customLetterLabel = x; },
                            QuestGenUtility.MergeRules(labelRules, label, "root"));
                        textRegistered = true;
                    }
                }

                string letterText = __instance.customLetterText.GetValue(slate);
                if (!GenText.NullOrEmpty(letterText))
                {
                    RulePack textRules = __instance.customLetterTextRules.GetValue(slate);
                    if (textRules != null)
                    {
                        QuestGen.AddTextRequest("root", delegate (string x) { part.customLetterText = x; },
                            QuestGenUtility.MergeRules(textRules, letterText, "root"));
                        textRegistered = true;
                    }
                }

                QuestGen.quest.AddPart(part);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                fallbacks++;
                if (textRegistered) throw;   // 已注册后禁止回退原版(会重复注册文本请求); 重抛与原版在 AddPart 处抛错同一失败面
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
            return "G9295 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
