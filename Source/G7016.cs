using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「ThingGrid.Register 越界即 Log.Warning 并逐格 Destroy 物件」
    //
    // 合同首句（逐字，禁写「预计提升 X%」）：
    
    //
    // ── 1.7 宿主现场（只读 IL 实读；证据见 report.md 取证表）──
    
    
    
    
    
    
    
    
    //     ⇒ 双层循环**只有这两个回边**、**无 Destroyed 早退**（体内 get_Destroyed 调用数 = 0）。
    //
    
    
    
    
    
    
    //
    
    
    
    
    
    //
    // ── ★ 检验基线改正（复核结论中的先决补证项；旧基线写 1 是错的）──
    //   旧基线：「5 格越界时的 Destroy 调用数 = 1」——**错**。
    //   IL 实读改正后的宿主基线（5 格物件、5 格全部越界、一次 Register 调用）：
    //     · Verse.Log::Warning 调用数 = 5      （每越界格一次）
    //     · Verse.Thing::Destroy 调用数 = 5      （每越界格一次；宿主无 Destroyed 早退）
    //     · 其中真正执行的销毁 = 1 次；其余 4 次命中 get_Destroyed 早退，
    //       各额外打出 1 条 Log.Error("Tried to destroy already-destroyed thing ...") ⇒ 共 4 条错误日志。
    //     ⇒ 单个物件的一次越界注册，宿主共产生 5 条 Warning + 4 条 Error = 9 条日志行。
    //   本模块装上后的读数：Warning = 1、Destroy 调用 = 1、already-destroyed 错误 = 0（⇒ 1 条日志行）。
    //
    // ── 消除手段 ──
    //   宿主 Register 的双层循环里，**同一个物件**可能连续命中多个越界格 ⇒ 逐格重复告警 + 逐格重复销毁。
    //   本模块在 Register 的【前缀】开一次「本次注册」的标记，在 RegisterInCell 的【前缀】里：
    //     · 界内的格 ⇒ 一律放行（宿主照常 List::Add）；
    //     · 越界的格 ⇒ 若该物件在**本次注册内**已经告警并销毁过 ⇒ 跳过宿主越界分支
    //       （不再重复 Log.Warning、不再重复调用 Destroy ⇒ 连带消除 already-destroyed 的 Error 风暴）；
    //       否则 ⇒ 放行宿主（保留**首条**告警与**首次**销毁的原文与时序）。
    //   ⇒ 宿主「首个越界格告警 + 首次销毁」的原文、时序、坐标逐字不变；
    //     被消除的只有同一物件在同一次注册内的**重复**告警与**重复**销毁。
    //
    // ── 不得改变项 ──
    //   (1) 物件的终态完全相同（被销毁、且未被加入任何格内表）；
    //   (2) 首个越界格的 Log.Warning 文本与坐标逐字不变（仍由宿主自己发出）；
    //   (3) 界内格的注册行为一字不改（仍走宿主 List::Add）；
    //   (4) 越界分支本来就不碰格内表 ⇒ 跳过它不产生任何格内表差异。
    //
    // ── 残留差异面（behavior_risk = LOW，如实登记）──
    //   (a) 告警条数由「每越界格一条」变为「每物件每次注册一条」——这正是本条目点名的成本面；
    //   (b) 「已销毁物件被再次注册」的退化输入下，首条告警仍由宿主发出（坐标不变），其余重复项不再重复；
    //   (c) coreclr JIT 下前缀的运行期行为无人验证 ⇒ 运行期生效由真加载器实测确认。
    // =====================================================================
    [LeanModule("G7016", "ThingGrid.Register 越界逐格告警/销毁风暴消除（同物件每次注册只告警一次、只销毁一次）", 2, HostGen.V17)]
    public static class G7016
    {
        public static ModuleState State;
        public const string ContractId = "G7016.D1.5.00095.thinggrid-register-oob-alert-storm.v1";

        public const string ContractDescription =
            "本模块消除『ThingGrid.Register 越界逐格 Log.Warning 与逐格 Destroy 物件』成本面。\n" +
            "How：Verse.ThingGrid::Register(Thing) 的前缀开一次『本次注册』标记；\n" +
            "  Verse.ThingGrid::RegisterInCell(Thing,IntVec3) 的前缀做分流\n" +
            "  · 界内的格 ⇒ 一律放行（宿主照常 List::Add）；\n" +
            "  · 越界的格 ⇒ 若该物件在本次注册内已经告警并销毁过 ⇒ 跳过宿主的越界分支\n" +
            "    （不再重复 Log.Warning、不再重复调用 Destroy）；否则放行宿主（保留首条告警与首次销毁）。\n" +
            "Why 等价：宿主 Register 的双层循环（只有回边 IL / IL、体内无 Destroyed 早退）\n" +
            "  会让同一物件在多个越界格上**重复**告警与**重复**销毁；被消除的只有同一物件同一次注册内的重复项。\n" +
            "  首个越界格的告警文本与坐标仍由宿主自己发出（逐字不变、时序不变）；\n" +
            "  越界分支本来就不碰格内表 ⇒ 跳过它不产生任何格内表差异；物件终态完全相同。\n" +
            "连带消除：第 2 次及以后的 Destroy 调用命中 get_Destroyed 早退时，宿主会各打 1 条\n" +
            "  Log.Error(\"Tried to destroy already-destroyed thing ...\") ⇒ 这批错误日志一并消失。\n" +
            "失败回退：任何异常 ⇒ faults++ + Gate.Block + 原样放行（宿主原分支逐字保留）。\n" +
            "不得改变：物件终态（被销毁、未入表）、首条越界告警的文本与坐标、界内格的注册行为、宿主格内表内容。\n" +
            "残留差异（behavior_risk = LOW）：告警条数由『每越界格一条』变为『每物件每次注册一条』（即本条目点名的成本面）；\n" +
            "  退化输入（已销毁物件被再次注册）下首条告警仍照发；JIT 未实机验证。\n" +
            "边界： D1.5 交付产物；未编译、未部署、未登记（编译与验证由上层统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00095（DD45）—— 全量覆盖：\n" +
            "  成本本体 = Verse.ThingGrid::Register(Thing)（codeSize=119 / insns=53）的多格双层循环\n" +
            "  对**每个越界格**各触发 1 次 Verse.Log::Warning + 1 次 Verse.Thing::Destroy\n" +
            "  （宿主 RegisterInCell 的越界分支；Register 体内无 Destroyed 早退）。\n" +
            "  消除：同一物件在同一次 Register 调用内的重复告警与重复销毁 ⇒ 告警 N→1、Destroy 调用 N→1，\n" +
            "  并连带消除第 2 次及以后 Destroy 命中的 already-destroyed 错误日志。";

        public const string BehaviorRisk = "LOW";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsRegister = 119;
        private const int InsRegister = 53;
        private const int CsRegisterInCell = 101;
        private const int InsRegisterInCell = 36;
        private const string SyntheticMember = "RegisterInCell_G7016_SYNTHETIC_zzz";

        // ── 改正后的检验基线（5 格物件、5 格全部越界、一次 Register 调用）──
        public const int BaselineOutOfBoundsCells = 5;
        public const int BaselineHostWarningCount = 5;
        public const int BaselineHostDestroyCallCount = 5;
        public const int BaselineHostEffectiveDestroyCount = 1;
        public const int BaselineHostAlreadyDestroyedErrorCount = 4;
        public const int ModuleWarningCount = 1;
        public const int ModuleDestroyCallCount = 1;
        public const int ModuleAlreadyDestroyedErrorCount = 0;

        private static MethodInfo mRegister, mRegisterInCell, mDestroy;
        private static FieldInfo fGridMap;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long registerCalls, oobCells, allowedOobCells, suppressedCells, faults;

        // 「本次注册」标记：Register 前缀开、Register 后缀关；RegisterInCell 前缀据此判定「是否重复越界格」。
        private static bool inRegisterCall;
        private static Thing warnedThing;

        private const int Slot = 421;
        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（供冲突检测枚举真实补丁目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mRegister = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            mRegisterInCell = AccessTools.Method(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            if (mRegister != null) list.Add(mRegister);
            if (mRegisterInCell != null) list.Add(mRegisterInCell);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGridMap = AccessTools.Field(typeof(ThingGrid), "map");
                mDestroy = AccessTools.Method(typeof(Thing), "Destroy", new Type[] { typeof(DestroyMode) });
                if (fGridMap == null || mDestroy == null)
                {
                    resolveDiagnostic = "成员缺失（ThingGrid.map / Thing.Destroy(DestroyMode)）";
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        // ── 补丁 1：Register 的前缀（开「本次注册」标记）──
        [HarmonyPatch(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) })]
        private static void Prefix_ThingGrid_Register(ThingGrid __instance, Thing t)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                inRegisterCall = true;
                warnedThing = null;
                registerCalls++;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7016.注册前缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 2：Register 的后缀（关「本次注册」标记）──
        [HarmonyPatch(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) })]
        private static void Postfix_ThingGrid_Register(ThingGrid __instance, Thing t)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                inRegisterCall = false;
                warnedThing = null;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7016.注册后缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 2b：Register 的 finalizer（异常路径兜底清零「本次注册」标记）──
        //   宿主 Register 抛异常时 Harmony 后缀不执行, inRegisterCall 会滞留 true, 后续无关的
        //   RegisterInCell 前缀会误判仍在本次注册内而错误跳过宿主越界分支; finalizer 在正常/异常
        //   两条路径都执行, 清零 inRegisterCall 与 warnedThing 后原样回传 __exception (不吞异常)。
        [HarmonyPatch(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) })]
        [HarmonyFinalizer]
        private static Exception Finalizer_ThingGrid_Register(Exception __exception)
        {
            inRegisterCall = false;
            warnedThing = null;
            return __exception;
        }

        // ── 补丁 3：RegisterInCell 的前缀（同一物件本次注册内的重复越界格 ⇒ 跳过）──
        [HarmonyPatch(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) })]
        private static bool Prefix_ThingGrid_RegisterInCell(ThingGrid __instance, Thing t, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!inRegisterCall || t == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = fGridMap == null ? null : fGridMap.GetValue(__instance) as Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (GenGrid.InBounds(c, map)) { if (meter) ModuleProbe.Miss(Slot); return true; }    // 界内 ⇒ 宿主照常加入格内表
                oobCells++;
                if (ReferenceEquals(warnedThing, t))
                {
                    // 同一物件在本次注册内的第 2 个及以后的越界格 ⇒ 不再重复告警、不再重复销毁。
                    suppressedCells++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;   // 跳过宿主的越界分支（该分支本来就不碰格内表）
                }
                warnedThing = t;      // 首个越界格 ⇒ 放行宿主（保留首条告警与首次销毁）
                allowedOobCells++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7016.逐格前缀/" + Gate.Desc(e));
                return true;   // ⛔ 原样放行
            }
        }

        // ── Validate：锚点断言；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7016要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7016仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 2)
                return "G7016 anchor fail: Targets()=" + tg.Length + "，要求2（ThingGrid.Register / ThingGrid.RegisterInCell）";
            if (!EnsureResolved()) return "G7016 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mRegister) != CsRegister)
                return "G7016 anchor fail: Register codeSize=" + S062IlScan.CodeSize(mRegister) + "，要求" + CsRegister + "，Block.";
            if (S062IlScan.CountInstructions(mRegister) != InsRegister)
                return "G7016 anchor fail: Register 指令数=" + S062IlScan.CountInstructions(mRegister) + "，要求" + InsRegister + "，Block.";
            if (S062IlScan.CodeSize(mRegisterInCell) != CsRegisterInCell)
                return "G7016 anchor fail: RegisterInCell codeSize=" + S062IlScan.CodeSize(mRegisterInCell) + "，要求" + CsRegisterInCell + "，Block.";
            if (S062IlScan.CountInstructions(mRegisterInCell) != InsRegisterInCell)
                return "G7016 anchor fail: RegisterInCell 指令数=" + S062IlScan.CountInstructions(mRegisterInCell) + "，要求" + InsRegisterInCell + "，Block.";

            // ★ 逐格展开结构断言（改正后基线的 IL 依据）：
            //   Register 的双层循环只有两个回边、且体内**无** Destroyed 早退 ⇒ 越界格的销毁调用数 = 越界格数。
            if (S062IlScan.CountCall(mRegister, "RegisterInCell", "ThingGrid") != 2)
                return "G7016 anchor fail: Register 体内 RegisterInCell 调用数≠2（1×1 快路径 1 + 多格循环 1），Block.";
            if (S062IlScan.CountOp(mRegister, "ble.s") != 2)
                return "G7016 anchor fail: Register 体内 ble.s≠2（双层循环回边数变了），Block.";
            if (S062IlScan.CountCall(mRegister, "get_Destroyed", "Thing") != 0)
                return "G7016 anchor fail: Register 体内出现 get_Destroyed（宿主已自带 Destroyed 早退 ⇒ 逐格销毁数不再是格数），Block.";
            if (S062IlScan.CountCall(mRegister, "OccupiedRect", "GenAdj") != 1)
                return "G7016 anchor fail: Register 体内 GenAdj::OccupiedRect 调用数≠1，Block.";

            // 越界分支断言：一次 RegisterInCell 越界 = 1 次 Warning + 1 次 Destroy + 不入表。
            if (S062IlScan.CountCall(mRegisterInCell, "InBounds", "GenGrid") != 1)
                return "G7016 anchor fail: RegisterInCell 体内 GenGrid::InBounds 调用数≠1，Block.";
            if (S062IlScan.CountCall(mRegisterInCell, "Warning", "Log") != 1)
                return "G7016 anchor fail: RegisterInCell 体内 Log::Warning 调用数≠1，Block.";
            if (S062IlScan.CountCall(mRegisterInCell, "Destroy", "Thing") != 1)
                return "G7016 anchor fail: RegisterInCell 体内 Thing::Destroy 调用数≠1，Block.";
            if (S062IlScan.CountCall(mRegisterInCell, "Add", "List") != 1)
                return "G7016 anchor fail: RegisterInCell 体内 List::Add 调用数≠1，Block.";
            if (S062IlScan.CountCall(mRegisterInCell, "get_Destroyed", "Thing") != 0)
                return "G7016 anchor fail: RegisterInCell 体内出现 get_Destroyed，Block.";

            // 销毁体断言：已销毁早退存在 ⇒ 第 2 次及以后的 Destroy 会各打 1 条 Log.Error（基线改正的另一半依据）。
            if (S062IlScan.CountCall(mDestroy, "get_Destroyed", "Thing") != 1)
                return "G7016 anchor fail: Thing::Destroy 体内 get_Destroyed≠1，Block.";
            if (S062IlScan.CountCall(mDestroy, "Error", "Log") != 2)
                return "G7016 anchor fail: Thing::Destroy 体内 Log::Error 调用数≠2（非销毁able + 已销毁 各 1），Block.";

            // 负对照：编造成员名必须解析不到。
            if (AccessTools.Method(typeof(ThingGrid), SyntheticMember, new Type[0]) != null)
                return "G7016 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static string Report()
        {
            return "G7016 注册调用=" + registerCalls + "｜越界格=" + oobCells + "｜放行（首个越界格）=" + allowedOobCells + "｜抑制（重复越界格）=" + suppressedCells + "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            registerCalls = oobCells = allowedOobCells = suppressedCells = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G7016 注册调用=" + registerCalls + "｜越界格=" + oobCells +
                   "｜放行（首个越界格）=" + allowedOobCells + "｜抑制（重复越界格）=" + suppressedCells +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        // 【需上层登记】（本模块不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7016", typeof(G7016), nameof(G7016.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7016.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存豁免要求（运行时全量机械闸读数）：
        //     ⚠ 目标键格式 = Gate.TargetKey 的实测格式：DeclaringType.FullName + "::" + Name
        
        //       ⇒ 参数类型写【短名】（Thing / IntVec3 / Boolean），不是全名。
        //     · Verse.ThingGrid::Register(Thing)            —— 与 G7008、G7011 目标相同 ⇒ 2 行
        //     · Verse.ThingGrid::RegisterInCell(Thing,IntVec3) —— 与 G7000 / G7007 / G7015 / G2516 目标相同 ⇒ 4 行
        //     （完整 7 行清单与判定依据见交付报告。）
        //  4) behavior_risk = LOW（见 BehaviorRisk 常量）。

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7016);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_ThingGrid_Register", BF)), postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Register", BF)), finalizer: new HarmonyMethod(self.GetMethod("Finalizer_ThingGrid_Register", BF)));
            MethodBase t1 = AccessTools.Method(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("Prefix_ThingGrid_RegisterInCell", BF)));
        }
    }
}
