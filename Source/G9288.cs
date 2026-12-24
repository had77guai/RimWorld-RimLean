using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // S1_P119 · G9288 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    
    
    
    //   逐指令还原的等价源码：
    
    
    
    
    
    //     part.pawns.AddRange(this.pawns.GetValue(slate));                               // 第 2 次 GetValue
    
    
    
    
    
    //     QuestPart_AssaultColony 的 inSignal / pawns / mapParent / faction / canTimeoutOrFlee 均为 public 字段；
    //     QuestGen.slate / QuestGen.quest = public 静态字段；Quest::AddPart、Slate::Get<T>、Map::get_Parent、
    //     GenCollection::EnumerableNullOrEmpty、QuestGenUtility::HardcodedSignalWithQuestID 均为 public。
    // 本模块：Prefix 接管，pawns 只取一次供判空与 AddRange 共用；其余取值与写入次序逐条照原版。
    // 严格等价性：两次 pawns.GetValue 之间无 slate 写入（方法体无 set 调用），合并为一次等价；
    //   AddRange 消费的枚举序、part 字段赋值序、AddPart 次序与异常面不变。
    [LeanModule("G9288", "任务节点：突袭殖民地批量构建去重", 1, HostGen.V17)]
    public static class G9288
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(618)；计数点在 Prefix（Entered=入口 / Fallback=守卫条件不满足、回落原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 617;

        public const string ContractId = "G9288.QuestGen.QuestNode_AssaultColony.dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_AssaultColony::RunInt@0x0600D7D8。" +
            "消除成本路径：原方法对同一 SlateRef 求值两次（EnumerableNullOrEmpty 判空一次、AddRange 再一次），" +
            "SlateRef 取值内含正则解析与字符串处理；本模块用 Harmony Prefix 接管，pawns 只取一次供两处共用。" +
            "行为严格等价依据：1.7 当前版本 IL 实读（176B / 61 条 / 3 局部）显示取值均为只读 SlateRef 查询、两次取值之间无 slate 写入；" +
            "AddRange 枚举序、part 字段赋值序、Quest::AddPart 次序不变。" +
            "安全阀：State 未启用或非主线程一律 return true；任何异常 return true 回落原生执行。" +
            "触发生效条件：任务节点生成（ON_DEMAND）。";

        private const int TargetCodeSize = 176;
        private const int TargetInsns = 61;
        private const int TargetSlateRefReads = 5;
        private const int TargetPawnFieldReads = 2;
        private const int TargetSignalCalls = 1;
        private const int TargetAddPartCalls = 1;
        private const int TargetAddRangeCalls = 1;
        private const int TargetNullEmptyCalls = 1;
        private const int TargetMapParentCalls = 1;
        private const int TargetSlateGetCalls = 2;

        private static MethodInfo targetMethod;
        private static FieldInfo fieldPawns;
        private static FieldInfo fieldInSignal;
        private static FieldInfo fieldFaction;
        private static FieldInfo fieldCanTimeoutOrFlee;
        private static FieldInfo fieldSlate;
        private static FieldInfo fieldQuest;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type node = typeof(QuestNode_AssaultColony);
            targetMethod = node.GetMethod("RunInt",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            fieldPawns = node.GetField("pawns", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            fieldInSignal = node.GetField("inSignal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            fieldFaction = node.GetField("faction", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            fieldCanTimeoutOrFlee = node.GetField("canTimeoutOrFlee", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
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
            MethodInfo pre = typeof(G9288).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m, prefix: new HarmonyMethod(pre));
        }

        private static string CheckSlateRefField(FieldInfo field, string name, Type expectedArg)
        {
            if (field == null) return "G9288反射成员缺失:" + name;
            if (field.IsStatic) return "G9288反射成员极性错误:" + name + " 1.7实测为实例字段";
            Type ft = field.FieldType;
            if (ft == null || !ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(SlateRef<>))
                return "G9288反射成员类型异常:" + name + " 非 SlateRef<T>";
            if (ft.GetGenericArguments()[0] != expectedArg)
                return "G9288反射成员泛型实参异常:" + name;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9288要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9288宿主代际=" + Gate.HostGenerationName + "不在登记内";

            MethodInfo m = targetMethod;
            if (m == null) return "G9288锚点失败:QuestNode_AssaultColony.RunInt()缺失";
            if (m.DeclaringType != typeof(QuestNode_AssaultColony)) return "G9288锚点失败:RunInt声明类型异常";
            if (m.IsStatic) return "G9288锚点失败:目标为静态方法(1.7实测实例方法,须用__instance)";
            if (m.ReturnType != typeof(void)) return "G9288锚点失败:返回类型非void";
            if (m.GetParameters().Length != 0) return "G9288锚点失败:参数数非0";

            string err = CheckSlateRefField(fieldPawns, "pawns", typeof(IEnumerable<Pawn>));
            if (err != null) return err;
            err = CheckSlateRefField(fieldInSignal, "inSignal", typeof(string));
            if (err != null) return err;
            err = CheckSlateRefField(fieldFaction, "faction", typeof(Faction));
            if (err != null) return err;
            err = CheckSlateRefField(fieldCanTimeoutOrFlee, "canTimeoutOrFlee", typeof(bool?));
            if (err != null) return err;
            if (fieldSlate == null || !fieldSlate.IsStatic) return "G9288反射成员异常:QuestGen.slate须为静态字段";
            if (fieldQuest == null || !fieldQuest.IsStatic) return "G9288反射成员异常:QuestGen.quest须为静态字段";

            MethodInfo pre = typeof(G9288).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9288 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 1 || pp[0].ParameterType != typeof(QuestNode_AssaultColony))
                return "G9288 Prefix 签名异常:要求 bool Prefix(QuestNode_AssaultColony)";

            int cs = S062IlScan.CodeSize(m);
            if (cs != TargetCodeSize) return "G9288锚点:RunInt codeSize=" + cs + ",1.7实测 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(m);
            if (ins != TargetInsns) return "G9288锚点:RunInt 指令数=" + ins + ",1.7实测 " + TargetInsns;
            int reads = S062IlScan.CountCall(m, "GetValue", "SlateRef");
            if (reads != TargetSlateRefReads) return "G9288锚点:内部 SlateRef::GetValue=" + reads + ",1.7实测 " + TargetSlateRefReads;
            int addr = S062IlScan.CountOp(m, "ldflda");
            if (addr != reads) return "G9288锚点:ldflda=" + addr + " 与 SlateRef::GetValue=" + reads + " 不等(取值点结构已漂移)";
            int pr = S062IlScan.CountField(m, "pawns", "QuestNode_AssaultColony");
            if (pr != TargetPawnFieldReads) return "G9288锚点:pawns 字段读取=" + pr + ",1.7实测 " + TargetPawnFieldReads;
            int sc = S062IlScan.CountCall(m, "HardcodedSignalWithQuestID", "QuestGenUtility");
            if (sc != TargetSignalCalls) return "G9288锚点:HardcodedSignalWithQuestID=" + sc + ",1.7实测 " + TargetSignalCalls;
            int ap = S062IlScan.CountCall(m, "AddPart", "Quest");
            if (ap != TargetAddPartCalls) return "G9288锚点:Quest::AddPart=" + ap + ",1.7实测 " + TargetAddPartCalls;
            int ar = S062IlScan.CountCall(m, "AddRange", "List");
            if (ar != TargetAddRangeCalls) return "G9288锚点:List::AddRange=" + ar + ",1.7实测 " + TargetAddRangeCalls;
            int ne = S062IlScan.CountCall(m, "EnumerableNullOrEmpty", "GenCollection");
            if (ne != TargetNullEmptyCalls) return "G9288锚点:EnumerableNullOrEmpty=" + ne + ",1.7实测 " + TargetNullEmptyCalls;
            int mp = S062IlScan.CountCall(m, "get_Parent", "Map");
            if (mp != TargetMapParentCalls) return "G9288锚点:Map::get_Parent=" + mp + ",1.7实测 " + TargetMapParentCalls;
            int sg = S062IlScan.CountCall(m, "Get", "Slate");
            if (sg != TargetSlateGetCalls) return "G9288锚点:Slate::Get<T>=" + sg + ",1.7实测 " + TargetSlateGetCalls;

            if (AccessTools.Method(typeof(QuestNode_AssaultColony), "RunIntX", Type.EmptyTypes) != null)
                return "G9288负对照失守:编造方法 RunIntX 竟然存在(判据空转)";
            if (AccessTools.Field(typeof(QuestNode_AssaultColony), "pawnsX") != null)
                return "G9288负对照失守:编造字段 pawnsX 竟然存在(判据空转)";
            return null;
        }

        private static bool Prefix(QuestNode_AssaultColony __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Slate slate = QuestGen.slate;
                IEnumerable<Pawn> pawns = __instance.pawns.GetValue(slate);
                if (GenCollection.EnumerableNullOrEmpty(pawns))
                {
                    // 原版判空/空集即返回，不做任何其它求值。
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                QuestPart_AssaultColony part = new QuestPart_AssaultColony();
                part.inSignal = QuestGenUtility.HardcodedSignalWithQuestID(__instance.inSignal.GetValue(slate))
                                ?? slate.Get<string>("inSignal", null, false);
                part.pawns.AddRange(pawns);
                part.mapParent = slate.Get<Map>("map", null, false).Parent;
                part.faction = __instance.faction.GetValue(slate);
                part.canTimeoutOrFlee = __instance.canTimeoutOrFlee.GetValue(slate).GetValueOrDefault(true);
                QuestGen.quest.AddPart(part);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9288", e);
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
            return "G9288 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
