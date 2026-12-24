using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // S1_P121 · G9291 · Tier 1 · ON_DEMAND / VC-RH-QUEST_NODE_SLATE_BUILD
    
    //
    
    
    //   逐指令还原的等价源码（顺序即 IL 顺序）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    //   owningFaction ×2、requiredPawns ×2、requiredItems ×2；其余 9 个字段各 ×1，
    
    //   两读之间方法体内没有任何 Slate 写入（唯一一次 Slate::Set 在方法最末），
    //   SlateRef::GetValue 只是按键取值的只读查询 ⇒ 同一调用内两次取值必然同值，合并为一次是严格等价。
    //
    // ── 为什么是 Prefix ──
    
    //   AddRange 的实参直接复用已取到的序列（源单次化），枚举序、元素身份、逐个 Thing 的新建全部照原版。
    //   任何异常一律 return true 交还原生执行。
    [LeanModule("G9291", "任务节点：穿梭机生成取值去重", 1, HostGen.V17)]
    public static class G9291
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(559)；计数点在 Prefix（Entered=入口 / Fallback=守卫条件不满足、回落原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 558;

        public const string ContractId =
            "G9291.VC-RH-QUEST_NODE_SLATE_BUILD.generateshuttle-dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.QuestGen.QuestNode_GenerateShuttle::RunInt@0x0600D6F9"
            + "（1.7 当前版本实测：351 字节 / 120 条指令 / 实例方法 / 无参 / 返回 void）。"
            + "消除的成本：同一次调用内对 owningFaction、requiredPawns、requiredItems 三个 SlateRef 各求值两次"
            + "（先判空、再作为 AddRange 或 SetFaction 的实参重取一次）。"
            + "做法：单块 Prefix 接管，三个值各取一次后同时用于判空与使用；AddRange 的实参复用同一次取到的序列。"
            + "行为严格等价依据：两读之间方法体内无任何 Slate 写入（唯一 Slate::Set 在最末），"
            + "SlateRef::GetValue 为按键只读取值，同调用内两次必然同值；其余字段、Thing 新建、SetFaction、"
            + "compShuttle 各字段赋值、Transporter.massCapacityOverride 赋值与最终 Slate::Set 的次序与内容逐条照原版。"
            + "安全阀：State 未启用 / 非主线程 / 空实例一律 return true；任何异常 return true 回落原生执行。"
            + "触发生效条件：任务节点生成（ON_DEMAND）。";

        // ── 1.7 当前版本实测锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 351;
        private const int TargetInsns = 120;
        private const int TargetLdfldaOps = 15;
        private const int TargetGetValueCalls = 14;
        private const int TargetTryGetValueCalls = 1;
        private const int TargetOwningFactionReads = 2;
        private const int TargetRequiredPawnsReads = 2;
        private const int TargetRequiredItemsReads = 2;
        private const int TargetAddRangeCalls = 2;
        private const int TargetSlateSetCalls = 1;
        private const int TargetMakeThingCalls = 1;
        private const int TargetRoyaltyGateCalls = 1;
        private const int TargetTransporterCalls = 1;

        // ── 反射成员 ──
        private static MethodInfo targetMethod;
        private static FieldInfo fieldStoreAs;
        private static FieldInfo fieldRequiredPawns;
        private static FieldInfo fieldRequiredItems;
        private static FieldInfo fieldRequireColonistCount;
        private static FieldInfo fieldAcceptColonists;
        private static FieldInfo fieldAcceptChildren;
        private static FieldInfo fieldOnlyAcceptColonists;
        private static FieldInfo fieldOnlyAcceptHealthy;
        private static FieldInfo fieldOwningFaction;
        private static FieldInfo fieldPermitShuttle;
        private static FieldInfo fieldOverrideMass;
        private static FieldInfo fieldMinAge;
        private static bool resolved;

        // ── 真实运行时读数 ──
        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径重试反射
            try
            {
                Type node = typeof(QuestNode_GenerateShuttle);
                targetMethod = node.GetMethod("RunInt",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null, Type.EmptyTypes, null);
                fieldStoreAs = node.GetField("storeAs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldRequiredPawns = node.GetField("requiredPawns", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldRequiredItems = node.GetField("requiredItems", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldRequireColonistCount = node.GetField("requireColonistCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldAcceptColonists = node.GetField("acceptColonists", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldAcceptChildren = node.GetField("acceptChildren", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldOnlyAcceptColonists = node.GetField("onlyAcceptColonists", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldOnlyAcceptHealthy = node.GetField("onlyAcceptHealthy", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldOwningFaction = node.GetField("owningFaction", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldPermitShuttle = node.GetField("permitShuttle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldOverrideMass = node.GetField("overrideMass", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fieldMinAge = node.GetField("minAge", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                targetMethod = null;
            }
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
            MethodInfo pre = typeof(G9291).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m, prefix: new HarmonyMethod(pre));
        }

        private static string CheckSlateRefField(FieldInfo field, string name, Type expectedArg)
        {
            if (field == null) return "G9291 反射成员缺失：" + name;
            if (field.IsStatic) return "G9291 反射成员极性错误：" + name + " 当前版本实测为实例字段";
            Type ft = field.FieldType;
            if (ft == null || !ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(SlateRef<>))
                return "G9291 反射成员类型异常：" + name + " 非 SlateRef<T>";
            if (ft.GetGenericArguments()[0] != expectedArg)
                return "G9291 反射成员泛型实参异常：" + name;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9291 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";

            MethodInfo m = targetMethod;
            if (m == null) return "G9291 锚点失败：QuestNode_GenerateShuttle::RunInt() 缺失";
            if (m.DeclaringType != typeof(QuestNode_GenerateShuttle)) return "G9291 锚点失败：RunInt 声明类型异常";
            if (m.IsStatic) return "G9291 锚点失败：目标为静态方法（当前版本实测实例方法，须用 __instance）";
            if (m.ReturnType != typeof(void)) return "G9291 锚点失败：返回类型非 void";
            if (m.GetParameters().Length != 0) return "G9291 锚点失败：参数数非 0";

            string err = CheckSlateRefField(fieldStoreAs, "storeAs", typeof(string));
            if (err != null) return err;
            err = CheckSlateRefField(fieldRequiredPawns, "requiredPawns", typeof(IEnumerable<Pawn>));
            if (err != null) return err;
            err = CheckSlateRefField(fieldRequiredItems, "requiredItems", typeof(IEnumerable<ThingDefCount>));
            if (err != null) return err;
            err = CheckSlateRefField(fieldRequireColonistCount, "requireColonistCount", typeof(int));
            if (err != null) return err;
            err = CheckSlateRefField(fieldAcceptColonists, "acceptColonists", typeof(bool));
            if (err != null) return err;
            err = CheckSlateRefField(fieldAcceptChildren, "acceptChildren", typeof(bool?));
            if (err != null) return err;
            err = CheckSlateRefField(fieldOnlyAcceptColonists, "onlyAcceptColonists", typeof(bool));
            if (err != null) return err;
            err = CheckSlateRefField(fieldOnlyAcceptHealthy, "onlyAcceptHealthy", typeof(bool));
            if (err != null) return err;
            err = CheckSlateRefField(fieldOwningFaction, "owningFaction", typeof(Faction));
            if (err != null) return err;
            err = CheckSlateRefField(fieldPermitShuttle, "permitShuttle", typeof(bool));
            if (err != null) return err;
            err = CheckSlateRefField(fieldOverrideMass, "overrideMass", typeof(float));
            if (err != null) return err;
            err = CheckSlateRefField(fieldMinAge, "minAge", typeof(float?));
            if (err != null) return err;

            MethodInfo pre = typeof(G9291).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9291 Prefix 方法缺失";
            if (!pre.IsStatic) return "G9291 Prefix 必须为静态方法";
            if (pre.ReturnType != typeof(bool)) return "G9291 Prefix 返回类型异常：要求 System.Boolean";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 1 || pp[0].ParameterType != typeof(QuestNode_GenerateShuttle) || pp[0].Name != "__instance")
                return "G9291 Prefix 签名异常：要求 bool Prefix(QuestNode_GenerateShuttle __instance)（实例靶必须用 __instance）";

            
            int cs = S062IlScan.CodeSize(m);
            if (cs != TargetCodeSize) return "G9291 锚点：RunInt codeSize=" + cs + "，当前版本实测 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(m);
            if (ins != TargetInsns) return "G9291 锚点：RunInt 指令数=" + ins + "，当前版本实测 " + TargetInsns;
            int gv = S062IlScan.CountCall(m, "GetValue", "SlateRef");
            if (gv != TargetGetValueCalls) return "G9291 锚点：SlateRef::GetValue=" + gv + "，当前版本实测 " + TargetGetValueCalls;
            int tgv = S062IlScan.CountCall(m, "TryGetValue", "SlateRef");
            if (tgv != TargetTryGetValueCalls) return "G9291 锚点：SlateRef::TryGetValue=" + tgv + "，当前版本实测 " + TargetTryGetValueCalls;
            int addr = S062IlScan.CountOp(m, "ldflda");
            if (addr != gv + tgv) return "G9291 锚点：ldflda=" + addr + " 与 SlateRef 取值点=" + (gv + tgv) + " 不等（取值点结构已漂移）";
            if (addr != TargetLdfldaOps) return "G9291 锚点：ldflda=" + addr + "，当前版本实测 " + TargetLdfldaOps;
            int of = S062IlScan.CountField(m, "owningFaction", "QuestNode_GenerateShuttle");
            if (of != TargetOwningFactionReads) return "G9291 锚点：owningFaction 读取=" + of + "，当前版本实测 " + TargetOwningFactionReads + "（本模块的消除对象即此处重复）";
            int rp = S062IlScan.CountField(m, "requiredPawns", "QuestNode_GenerateShuttle");
            if (rp != TargetRequiredPawnsReads) return "G9291 锚点：requiredPawns 读取=" + rp + "，当前版本实测 " + TargetRequiredPawnsReads;
            int ri = S062IlScan.CountField(m, "requiredItems", "QuestNode_GenerateShuttle");
            if (ri != TargetRequiredItemsReads) return "G9291 锚点：requiredItems 读取=" + ri + "，当前版本实测 " + TargetRequiredItemsReads;
            int ar = S062IlScan.CountCall(m, "AddRange", "List");
            if (ar != TargetAddRangeCalls) return "G9291 锚点：List::AddRange=" + ar + "，当前版本实测 " + TargetAddRangeCalls;
            int ss = S062IlScan.CountCall(m, "Set", "Slate");
            if (ss != TargetSlateSetCalls) return "G9291 锚点：Slate::Set=" + ss + "，当前版本实测 " + TargetSlateSetCalls;
            int mk = S062IlScan.CountCall(m, "MakeThing", "ThingMaker");
            if (mk != TargetMakeThingCalls) return "G9291 锚点：ThingMaker::MakeThing=" + mk + "，当前版本实测 " + TargetMakeThingCalls;
            int rg = S062IlScan.CountCall(m, "CheckRoyaltyOrIdeology", "ModLister");
            if (rg != TargetRoyaltyGateCalls) return "G9291 锚点：ModLister::CheckRoyaltyOrIdeology=" + rg + "，当前版本实测 " + TargetRoyaltyGateCalls;
            int tr = S062IlScan.CountCall(m, "get_Transporter", "CompShuttle");
            if (tr != TargetTransporterCalls) return "G9291 锚点：CompShuttle::get_Transporter=" + tr + "，当前版本实测 " + TargetTransporterCalls;

            // ── 负对照：编造的名字必须查不到，否则判据空转 ──
            if (AccessTools.Method(typeof(QuestNode_GenerateShuttle), "RunIntX", Type.EmptyTypes) != null)
                return "G9291 负对照失守：编造方法 RunIntX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(QuestNode_GenerateShuttle), "owningFactionX") != null)
                return "G9291 负对照失守：编造字段 owningFactionX 竟然存在（判据空转）";
            return null;
        }

        // =================================================================
        // Prefix：整体接管，三个重复取值各只做一次
        //   与原版的差异仅在于：owningFaction / requiredPawns / requiredItems 各取一次后复用。
        //   其余语句（含 Thing 新建、SetFaction、compShuttle 全部字段、Transporter 覆盖、最终 Set）
        //   的次序、实参、副作用逐条照原版。
        // =================================================================
        private static bool Prefix(QuestNode_GenerateShuttle __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!ModLister.CheckRoyaltyOrIdeology("Shuttle"))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                Slate slate = QuestGen.slate;
                Thing thing = ThingMaker.MakeThing(ThingDefOf.Shuttle, null);

                Faction owningFaction = __instance.owningFaction.GetValue(slate);
                if (owningFaction != null) thing.SetFaction(owningFaction, null);

                CompShuttle compShuttle = thing.TryGetComp<CompShuttle>();

                IEnumerable<Pawn> requiredPawns = __instance.requiredPawns.GetValue(slate);
                if (requiredPawns != null) compShuttle.requiredPawns.AddRange(requiredPawns);

                IEnumerable<ThingDefCount> requiredItems = __instance.requiredItems.GetValue(slate);
                if (requiredItems != null) compShuttle.requiredItems.AddRange(requiredItems);

                compShuttle.acceptColonists = __instance.acceptColonists.GetValue(slate);
                bool? acceptChildren = __instance.acceptChildren.GetValue(slate);
                compShuttle.acceptChildren = acceptChildren.GetValueOrDefault(true);
                compShuttle.onlyAcceptColonists = __instance.onlyAcceptColonists.GetValue(slate);
                compShuttle.onlyAcceptHealthy = __instance.onlyAcceptHealthy.GetValue(slate);
                compShuttle.requiredColonistCount = __instance.requireColonistCount.GetValue(slate);
                compShuttle.permitShuttle = __instance.permitShuttle.GetValue(slate);
                float? minAge = __instance.minAge.GetValue(slate);
                compShuttle.minAge = minAge.GetValueOrDefault();

                float overrideMass;
                if (__instance.overrideMass.TryGetValue(slate, out overrideMass) && overrideMass > 0f)
                    compShuttle.Transporter.massCapacityOverride = overrideMass;

                QuestGen.slate.Set(__instance.storeAs.GetValue(slate), thing, false);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9291", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        public static string Report()
        {
            return "G9291 hits=" + hits + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
