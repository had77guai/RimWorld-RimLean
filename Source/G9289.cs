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
    // S1_P120 · G9289 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    
    //
    
    
    //   逐指令还原的等价源码：
    
    
    
    
    
    
    
    
    //   成员形态实测：pawns / inSignal / allowBleedingWounds 均为 public 实例字段；
    
    
    //     QuestGen.slate / QuestGen.quest 为 public 静态字段；Quest::AddPart、Slate::Get<T>、
    
    //
    // 本模块：Harmony Prefix 接管整个方法体，pawns 只取一次供「判空」与「AddRange」共用；
    //   其余取值与写入次序逐条照原版（含 allowBleedingWounds、inSignal、AddPart）。
    // 严格等价性：两次 pawns.GetValue 之间方法体无任何 slate 写入（无 set 调用），
    //   SlateRef::GetValue 为只读查询 ⇒ 合并为一次等价；AddRange 的枚举序、part 字段赋值序、
    //   AddPart 次序、异常面（slate 为空时同样在首行 NRE）全部不变。
    [LeanModule("G9289", "任务节点：受伤倒地部队构建取值去重", 1, HostGen.V17)]
    public static class G9289
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(619)；计数点在 Prefix（Entered=入口 / Fallback=守卫条件不满足、回落原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 618;

        public const string ContractId = "G9289.QuestGen.QuestNode_DamageUntilDowned.dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_DamageUntilDowned::RunInt@0x0600D84E。" +
            "消除成本路径：原方法对同一 SlateRef<IEnumerable<Pawn>> 求值两次（判空一次、AddRange 再一次），" +
            "SlateRef 取值内含 slate 查找与字符串处理；本模块用 Harmony Prefix 接管，pawns 只取一次供两处共用。" +
            "行为严格等价依据：1.7 当前版本 IL 实读（133B / 46 条 / 3 局部）显示两次取值均为只读查询、其间无 slate 写入；" +
            "AddRange 枚举序、part 字段赋值序、Quest::AddPart 次序不变。" +
            "安全阀：State 未启用一律 return true；任何异常 return true 回落原生执行。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        // ── 当前版本实测指纹（2026-12-15 当场实算；宿主换代或改版即 Block，绝不放行）────────
        private const int TargetCodeSize = 133;
        private const int TargetInsnCount = 46;
        private const int TargetPawnsGetValueCalls = 2;
        private const int TargetAddRangeCalls = 1;
        private const int TargetSignalCalls = 1;
        private const int TargetAddPartCalls = 1;
        private const int TargetGetValueOrDefaultCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo fieldPawns;
        private static FieldInfo fieldInSignal;
        private static FieldInfo fieldAllowBleedingWounds;
        private static FieldInfo fieldSlate;
        private static FieldInfo fieldQuest;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type node = typeof(QuestNode_DamageUntilDowned);
            targetMethod = node.GetMethod("RunInt",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            fieldPawns = node.GetField("pawns", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            fieldInSignal = node.GetField("inSignal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            fieldAllowBleedingWounds = node.GetField("allowBleedingWounds", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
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

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一靶，不依赖 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo m = targetMethod;
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9289).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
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
                Probe.ReportException(Slot, "G9289", e);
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
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9289", e); continue; }
                if (mb == null || !OwnerMatches(mb.DeclaringType, owner)) continue;
                if (mb.Name != name) continue;
                n++;
            }
            return n;
        }

        private static string CheckSlateRefField(FieldInfo field, string name, Type expectedArg)
        {
            if (field == null) return "G9289反射成员缺失:" + name;
            if (field.IsStatic) return "G9289反射成员极性错误:" + name + " 1.7实测为实例字段";
            Type ft = field.FieldType;
            if (ft == null || !ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(SlateRef<>))
                return "G9289反射成员类型异常:" + name + " 非 SlateRef<T>";
            if (ft.GetGenericArguments()[0] != expectedArg)
                return "G9289反射成员泛型实参异常:" + name;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9289要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9289宿主代际=" + Gate.HostGenerationName + "不在登记内";

            MethodInfo m = targetMethod;
            if (m == null) return "G9289锚点失败:QuestNode_DamageUntilDowned.RunInt()缺失";
            if (m.DeclaringType != typeof(QuestNode_DamageUntilDowned)) return "G9289锚点失败:RunInt声明类型异常";
            if (m.IsStatic) return "G9289锚点失败:目标为静态方法(1.7实测实例方法,须用__instance)";
            if (m.ReturnType != typeof(void)) return "G9289锚点失败:返回类型非void";
            if (m.GetParameters().Length != 0) return "G9289锚点失败:参数数非0";

            string err = CheckSlateRefField(fieldPawns, "pawns", typeof(IEnumerable<Pawn>));
            if (err != null) return err;
            err = CheckSlateRefField(fieldInSignal, "inSignal", typeof(string));
            if (err != null) return err;
            err = CheckSlateRefField(fieldAllowBleedingWounds, "allowBleedingWounds", typeof(bool?));
            if (err != null) return err;
            if (fieldSlate == null || !fieldSlate.IsStatic) return "G9289反射成员异常:QuestGen.slate须为静态字段";
            if (fieldQuest == null || !fieldQuest.IsStatic) return "G9289反射成员异常:QuestGen.quest须为静态字段";

            MethodInfo pre = typeof(G9289).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9289 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 1 || pp[0].ParameterType != typeof(QuestNode_DamageUntilDowned))
                return "G9289 Prefix 签名异常:要求 bool Prefix(QuestNode_DamageUntilDowned)";

            List<Ins> insns;
            if (!TryWalk(m, out insns)) return "G9289锚点:RunInt IL 无法完整走完(解码失败或长度不闭合)";
            if (insns.Count != TargetInsnCount)
                return "G9289锚点:RunInt 指令数=" + insns.Count + ",1.7实测 " + TargetInsnCount;
            int cs = m.GetMethodBody().GetILAsByteArray().Length;
            if (cs != TargetCodeSize) return "G9289锚点:RunInt codeSize=" + cs + ",1.7实测 " + TargetCodeSize;

            int reads = CountCalls(m, insns, "SlateRef`1", "GetValue");
            if (reads != 4) return "G9289锚点:SlateRef::GetValue=" + reads + ",1.7实测 4";
            int addr = 0;
            for (int i = 0; i < insns.Count; i++) if (insns[i].Opcode == 0x7C) addr++;   
            if (addr != reads) return "G9289锚点:ldflda=" + addr + " 与 SlateRef::GetValue=" + reads + " 不等(取值点结构已漂移)";

            // 同一 pawns 字段被取两次：两次 GetValue 的取值源必须都是它（自校准：按当前版本解析的字段身份比对，不比裸 token）
            int pawnsReads = 0;
            for (int i = 1; i < insns.Count; i++)
            {
                Ins ins = insns[i];
                if (ins.Opcode != 0x28) continue;
                MethodBase mb;
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9289", e); continue; }
                if (mb == null || mb.Name != "GetValue" || !OwnerMatches(mb.DeclaringType, "SlateRef`1")) continue;
                
                
                // 故按解析出的形参数回退定位，不写死 i-1（自校准：形参数由当前版本方法签名取得）。
                int nArgs = 0;
                try { nArgs = mb.GetParameters().Length; } catch (Exception e) { Probe.ReportException(Slot, "G9289", e); nArgs = 0; }
                int recvAt = i - 1 - nArgs;
                if (recvAt < 0) continue;
                Ins prev = insns[recvAt];
                if (prev.Opcode != 0x7C) continue;
                FieldInfo fb;
                try { fb = m.Module.ResolveField(prev.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9289", e); continue; }
                if (fb != null && fb.Name == "pawns" && BaseOwnerMatches(fb.DeclaringType, "QuestNode_DamageUntilDowned")) pawnsReads++;
            }
            if (pawnsReads != TargetPawnsGetValueCalls)
                return "G9289锚点:pawns 取值点数=" + pawnsReads + ",1.7实测 " + TargetPawnsGetValueCalls + "(去重前提不成立)";

            int ar = CountCalls(m, insns, "List`1", "AddRange");
            if (ar != TargetAddRangeCalls) return "G9289锚点:List::AddRange=" + ar + ",1.7实测 " + TargetAddRangeCalls;
            int sc = CountCalls(m, insns, "QuestGenUtility", "HardcodedSignalWithQuestID");
            if (sc != TargetSignalCalls) return "G9289锚点:HardcodedSignalWithQuestID=" + sc + ",1.7实测 " + TargetSignalCalls;
            int ap = CountCalls(m, insns, "Quest", "AddPart");
            if (ap != TargetAddPartCalls) return "G9289锚点:Quest::AddPart=" + ap + ",1.7实测 " + TargetAddPartCalls;
            int gd = CountCalls(m, insns, "Nullable`1", "GetValueOrDefault");
            if (gd != TargetGetValueOrDefaultCalls) return "G9289锚点:Nullable::GetValueOrDefault=" + gd + ",1.7实测 " + TargetGetValueOrDefaultCalls;

            if (AccessTools.Method(typeof(QuestNode_DamageUntilDowned), "RunIntX", Type.EmptyTypes) != null)
                return "G9289负对照失守:编造方法 RunIntX 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_DamageUntilDowned), "pawnsX") != null)
                return "G9289负对照失守:编造字段 pawnsX 竟然存在(判据空转)";
            return null;
        }

        private static bool BaseOwnerMatches(Type dt, string owner)
        {
            if (dt == null) return false;
            return dt.Name == owner;
        }

        private static bool Prefix(QuestNode_DamageUntilDowned __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Slate slate = QuestGen.slate;
                IEnumerable<Pawn> pawns = __instance.pawns.GetValue(slate);
                if (pawns == null)
                {
                    // 原版守卫：pawns 为空即返回，不做任何其它求值、无副作用。
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                QuestPart_DamageUntilDowned part = new QuestPart_DamageUntilDowned();
                part.inSignal = QuestGenUtility.HardcodedSignalWithQuestID(__instance.inSignal.GetValue(slate))
                                ?? slate.Get<string>("inSignal", null, false);
                part.pawns.AddRange(pawns);
                part.allowBleedingWounds = __instance.allowBleedingWounds.GetValue(slate).GetValueOrDefault(true);
                QuestGen.quest.AddPart(part);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9289", e);
                fallbacks++;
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
            return "G9289 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}