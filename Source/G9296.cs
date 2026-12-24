using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // S1_P123 · G9296 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    // ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_Root_Gravcore_MechanoidRelay::AddStabilizer(
    
    
    //
    
    //   实例方法（this 占 arg0）、7 个形参（thing, site, quest, slate, mapGeneratedSignal,
    
    //   逐指令还原的等价源码：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //     QuestGen_Misc.Message(quest, Translator.Translate("MessageStabilizerDeactivated"), MessageTypeDefOf.PositiveEvent,
    
    //     QuestGen_Threat.RandomRaid(quest, site, FloatRange.One, Faction.OfMechanoids, filter.outSignalElse,
    //         PawnsArrivalModeDefOf.RandomDrop, RaidStrategyDefOf.ImmediateAttack,
    //         Translator.Translate("GravcoreMechRelayRaidLetterLabel"),
    
    
    //   成员形态实测：QuestNode_Root_Gravcore_MechanoidRelay / QuestPart_SleepingMechs /
    //     QuestPart_Filter_Hacked / SlateRef`1 均 public；QuestPart_SleepingMechs 的 inSignal /
    //     inSignalTookDamage / inSignalLockedOut / defendThing / mapParent / points 为 public 实例字段；
    //     QuestPart_Filter 的 inSignal / outSignalElse 为 public 实例字段；
    //     QuestGen.slate / QuestGen.quest 为 public 静态字段；QuestGen::Working、Slate::CurrentPrefix、
    
    
    //
    // 本模块：Harmony Prefix 接管整个方法体。HardcodedSignalWithQuestID 不是纯函数（其内部会
    //   AddSlateQuestTagToAddWhenFinished + GenerateNewSignal 登记信号），故四条信号串仍逐条产出、
    
    //   NormalizeVarPath）——原版每条信号算一遍，本模块算一次复用。text 本身也只算一次
    //   （原版本就一次，这里保持）。其余装配/写入/调用次序逐条照原版。
    
    //   （Slate::Set 实读只读 prefix、只写 vars 字典；HardcodedSignalWithQuestID 不改 prefix），
    //   NormalizeVarPath 为纯字符串变换；快路径仅在 text 不含 '.'、不以 "Quest" 开头且
    //   QuestGen.Working 时启用，否则退回逐条调用原方法，结果与副作用序列完全一致。
    // 安全阀：State 未启用、关键引用为空一律 return true；异常时经 Gate.Block 记录真异常后 return true 回落原生。
    [LeanModule("G9296", "机械族中继：稳定器信号串共享前缀去重", 1, HostGen.V17)]
    public static class G9296
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(623)；打点见Prefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 622;

        public const string ContractId = "G9296.QuestGen.QuestNode_Root_Gravcore_MechanoidRelay.stabilizer-signal-stem.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_Root_Gravcore_MechanoidRelay::" +
            "AddStabilizer(Thing,Site,Quest,Slate,string,List<Thing>,List<string>)@0x0600D945。" +
            "消除开销路径：原方法为同一个 text 连续四次调用 QuestGenUtility.HardcodedSignalWithQuestID，" +
            "每次都在内部重取 Slate.CurrentPrefix、重拼 '/'、重跑 NormalizeVarPath 与多次 IndexOf/Substring；" +
            "本模块用 Harmony Prefix 接管，把这份共享 stem 算一次复用，四条信号仍逐条产出。" +
            "行为严格等价依据：1.7 IL 实读（365B / ... 条 / 7 形参）显示 HardcodedSignalWithQuestID 内含 " +
            "AddSlateQuestTagToAddWhenFinished 与 GenerateNewSignal 等副作用，故不合并、不池化四条信号串，" +
            "GenerateNewSignal 调用次数与参数逐条不变；Slate::Set 实读只读 prefix、不写 prefix。" +
            "安全阀：State 未启用或关键引用为空一律 return true；任何异常经 Gate.Block 记录真异常后 return true 交还原生执行。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        // ── 实测指纹（2026-12-15 实测；宿主换代或改版即 Block，绝不放行）────────
        private const int TargetCodeSize = 365;
        private const int TargetInsnCount = 119;
        private const int TargetHardcodedSignalCalls = 4;
        private const int TargetGenerateNewSignalCalls = 1;
        private const int TargetListAddCalls = 3;
        private const int TargetAddPartCalls = 2;
        private const int TargetTranslateCalls = 3;
        private const int TargetConcatCalls = 4;
        private const int TargetSlateSetCalls = 1;
        private const int TargetSlateGetCalls = 1;
        private const int TargetFilterCtorCalls = 1;
        private const int TargetMechsCtorCalls = 1;
        private const int TargetMessageCalls = 1;
        private const int TargetRandomRaidCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo fieldSlate;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type node = typeof(QuestNode_Root_Gravcore_MechanoidRelay);
            targetMethod = node.GetMethod("AddStabilizer",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null,
                new Type[] { typeof(Thing), typeof(Site), typeof(Quest), typeof(Slate), typeof(string), typeof(List<Thing>), typeof(List<string>) },
                null);
            fieldSlate = typeof(QuestGen).GetField("slate", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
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
            MethodInfo pre = typeof(G9296).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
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
                Probe.ReportException(Slot, "G9296", e);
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
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9296", e); continue; }
                if (mb == null || !OwnerMatches(mb.DeclaringType, owner)) continue;
                if (mb.Name != name) continue;
                n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9296要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9296宿主代际=" + Gate.HostGenerationName + "不在登记内";

            MethodInfo m = targetMethod;
            if (m == null) return "G9296锚点失败:QuestNode_Root_Gravcore_MechanoidRelay.AddStabilizer(...)缺失";
            if (m.DeclaringType != typeof(QuestNode_Root_Gravcore_MechanoidRelay)) return "G9296锚点失败:AddStabilizer声明类型异常";
            if (m.IsStatic) return "G9296锚点失败:目标为静态方法(1.7实测实例方法,须用__instance)";
            if (m.ReturnType != typeof(void)) return "G9296锚点失败:返回类型非void";
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != 7) return "G9296锚点失败:参数数=" + ps.Length + ",1.7实测 7";
            Type[] expect = new Type[] { typeof(Thing), typeof(Site), typeof(Quest), typeof(Slate), typeof(string), typeof(List<Thing>), typeof(List<string>) };
            string[] expectNames = new string[] { "thing", "site", "quest", "slate", "mapGeneratedSignal", "stabilizers", "signalsDealtWith" };
            for (int i = 0; i < 7; i++)
            {
                if (ps[i].ParameterType != expect[i])
                    return "G9296锚点失败:第" + i + "参类型=" + ps[i].ParameterType + "(签名漂移)";
                if (ps[i].Name != expectNames[i])
                    return "G9296锚点失败:第" + i + "参名=" + ps[i].Name + ",1.7实测 " + expectNames[i] + "(补丁按名绑定,名不符即静默不挂)";
            }

            if (fieldSlate == null || !fieldSlate.IsStatic) return "G9296反射成员异常:QuestGen.slate须为静态字段";

            MethodInfo pre = typeof(G9296).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9296 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 8 || pp[0].ParameterType != typeof(QuestNode_Root_Gravcore_MechanoidRelay))
                return "G9296 Prefix 签名异常:要求 bool Prefix(QuestNode_Root_Gravcore_MechanoidRelay, Thing, Site, Quest, Slate, string, List<Thing>, List<string>)";
            for (int i = 0; i < 7; i++)
            {
                if (pp[i + 1].ParameterType != expect[i] || pp[i + 1].Name != expectNames[i])
                    return "G9296 Prefix 形参异常:第" + i + "参须为 " + expect[i] + " " + expectNames[i];
            }

            List<Ins> insns;
            if (!TryWalk(m, out insns)) return "G9296锚点:AddStabilizer IL 无法完整走完(解码失败或长度不闭合)";
            if (insns.Count != TargetInsnCount)
                return "G9296锚点:AddStabilizer 指令数=" + insns.Count + ",1.7实测 " + TargetInsnCount;
            int cs = m.GetMethodBody().GetILAsByteArray().Length;
            if (cs != TargetCodeSize) return "G9296锚点:AddStabilizer codeSize=" + cs + ",1.7实测 " + TargetCodeSize;

            int n = CountCalls(m, insns, "QuestGenUtility", "HardcodedSignalWithQuestID");
            if (n != TargetHardcodedSignalCalls) return "G9296锚点:HardcodedSignalWithQuestID=" + n + ",1.7实测 " + TargetHardcodedSignalCalls;
            n = CountCalls(m, insns, "QuestGen", "GenerateNewSignal");
            if (n != TargetGenerateNewSignalCalls) return "G9296锚点:GenerateNewSignal=" + n + ",1.7实测 " + TargetGenerateNewSignalCalls;
            n = CountCalls(m, insns, "List`1", "Add");
            if (n != TargetListAddCalls) return "G9296锚点:List::Add=" + n + ",1.7实测 " + TargetListAddCalls;
            n = CountCalls(m, insns, "Quest", "AddPart");
            if (n != TargetAddPartCalls) return "G9296锚点:Quest::AddPart=" + n + ",1.7实测 " + TargetAddPartCalls;
            n = CountCalls(m, insns, "Translator", "Translate");
            if (n != TargetTranslateCalls) return "G9296锚点:Translator::Translate=" + n + ",1.7实测 " + TargetTranslateCalls;
            n = CountCalls(m, insns, "String", "Concat");
            if (n != TargetConcatCalls) return "G9296锚点:String::Concat=" + n + ",1.7实测 " + TargetConcatCalls;
            n = CountCalls(m, insns, "Slate", "Set");
            if (n != TargetSlateSetCalls) return "G9296锚点:Slate::Set=" + n + ",1.7实测 " + TargetSlateSetCalls;
            n = CountCalls(m, insns, "Slate", "Get");
            if (n != TargetSlateGetCalls) return "G9296锚点:Slate::Get=" + n + ",1.7实测 " + TargetSlateGetCalls;
            n = CountCalls(m, insns, "QuestPart_Filter_Hacked", ".ctor");
            if (n != TargetFilterCtorCalls) return "G9296锚点:QuestPart_Filter_Hacked::.ctor=" + n + ",1.7实测 " + TargetFilterCtorCalls;
            n = CountCalls(m, insns, "QuestPart_SleepingMechs", ".ctor");
            if (n != TargetMechsCtorCalls) return "G9296锚点:QuestPart_SleepingMechs::.ctor=" + n + ",1.7实测 " + TargetMechsCtorCalls;
            n = CountCalls(m, insns, "QuestGen_Misc", "Message");
            if (n != TargetMessageCalls) return "G9296锚点:QuestGen_Misc::Message=" + n + ",1.7实测 " + TargetMessageCalls;
            n = CountCalls(m, insns, "QuestGen_Threat", "RandomRaid");
            if (n != TargetRandomRaidCalls) return "G9296锚点:QuestGen_Threat::RandomRaid=" + n + ",1.7实测 " + TargetRandomRaidCalls;

            if (AccessTools.Method(typeof(QuestNode_Root_Gravcore_MechanoidRelay), "AddStabilizerX") != null)
                return "G9296负对照失守:编造方法 AddStabilizerX 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_Root_Gravcore_MechanoidRelay), "thingX") != null)
                return "G9296负对照失守:编造字段 thingX 竟然存在(判据空转)";
            return null;
        }

        
        private static string SignalFor(string stem, string suffix)
        {
            QuestGen.AddSlateQuestTagToAddWhenFinished(stem);
            return QuestGen.GenerateNewSignal(stem + "." + suffix, false);
        }

        private static bool Prefix(QuestNode_Root_Gravcore_MechanoidRelay __instance,
            Thing thing, Site site, Quest quest, Slate slate, string mapGeneratedSignal,
            List<Thing> stabilizers, List<string> signalsDealtWith)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (quest == null || slate == null || stabilizers == null || signalsDealtWith == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

            string text;
            float points;
            string stem = null;
            bool fastStem;
            try
            {
                text = $"stabilizer{stabilizers.Count}";
                points = slate.Get<float>("points", 0f, false);
                // 快路径前提：与原版 HardcodedSignalWithQuestID 的分支选择逐条对齐。
                fastStem = QuestGen.Working && !GenText.NullOrEmpty(text)
                           && text.IndexOf('.') < 0
                           && !text.StartsWith("Quest", StringComparison.Ordinal);
                if (fastStem)
                {
                    stem = text;
                    string prefix = QuestGen.slate.CurrentPrefix;
                    if (!GenText.NullOrEmpty(prefix)) stem = prefix + "/" + stem;
                    stem = QuestGenUtility.NormalizeVarPath(stem);
                }
                slate.Set(text, thing, false);

                string sigDestroyed;
                string sigHacked;
                string sigTookDamage;
                string sigLockedOut;
                if (fastStem)
                {
                    sigDestroyed = SignalFor(stem, "Destroyed");
                    sigHacked = SignalFor(stem, "Hacked");
                    sigTookDamage = SignalFor(stem, "TookDamage");
                    sigLockedOut = SignalFor(stem, "LockedOut");
                }
                else
                {
                    sigDestroyed = QuestGenUtility.HardcodedSignalWithQuestID(text + ".Destroyed");
                    sigHacked = QuestGenUtility.HardcodedSignalWithQuestID(text + ".Hacked");
                    sigTookDamage = QuestGenUtility.HardcodedSignalWithQuestID(text + ".TookDamage");
                    sigLockedOut = QuestGenUtility.HardcodedSignalWithQuestID(text + ".LockedOut");
                }

                signalsDealtWith.Add(sigDestroyed);
                signalsDealtWith.Add(sigHacked);

                QuestPart_Filter_Hacked filter = new QuestPart_Filter_Hacked();
                filter.inSignal = sigDestroyed;
                filter.outSignalElse = QuestGen.GenerateNewSignal("SendRaidStabilizerDestroyed", true);
                quest.AddPart(filter);

                QuestPart_SleepingMechs mechs = new QuestPart_SleepingMechs();
                mechs.inSignal = mapGeneratedSignal;
                mechs.inSignalTookDamage = sigTookDamage;
                mechs.inSignalLockedOut = sigLockedOut;
                mechs.defendThing = thing;
                mechs.mapParent = site;
                mechs.points = points;
                quest.AddPart(mechs);

                QuestGen_Misc.Message(quest, Translator.Translate("MessageStabilizerDeactivated"), MessageTypeDefOf.PositiveEvent,
                    true, null, null, sigHacked);
                QuestGen_Threat.RandomRaid(quest, site, FloatRange.One, Faction.OfMechanoids, filter.outSignalElse,
                    PawnsArrivalModeDefOf.RandomDrop, RaidStrategyDefOf.ImmediateAttack,
                    Translator.Translate("GravcoreMechRelayRaidLetterLabel"),
                    Translator.Translate("GravcoreMechRelayRaidLetterText"), true);

                stabilizers.Add(thing);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                fallbacks++;
                try { Gate.Block(State, "G9296.Prefix/" + Gate.Desc(e)); } catch (Exception) { }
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
            return "G9296 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
