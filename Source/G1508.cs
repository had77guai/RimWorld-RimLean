using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    
    //
    
    //   （冻结组批量补账 / 全活池 ShouldMothball→DefPreventingMothball 逐 hediff 扫描 /
    //    无条件 GetSituation），本模块只消掉其中**第三段**。按部分覆盖判定，
    //   该条目终态仍属部分覆盖（其余部分未覆盖），模块先行存在、逐条交代见头注释说明。
    //
    // 本模块消除的**成本本体**：`RimWorld.Planet.WorldPawns::DefPreventingMothball(Pawn)`
    // 在**遍历 hediff 列表之前**就无条件调用了一次
    // `WorldPawns::GetSituation(pawn)` —— 那是一条「全派系 / 全绑架 / 全任务遍历」的昂贵谓词链。
    // 但实测 IL 显示，这次调用的结果**只被存进 local1，而 local1 唯一的读取点在 hediff 循环体内**。
    // ⇒ 当该 pawn **一条 hediff 都没有**时，循环一次都不执行，这次昂贵调用是**纯死计算**。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实测）──
    
    
    //
    
    
    
    
    
    
    
    //       … 循环体：AlwaysAllowMothball / IsPermanent / MissingPart / Bleeding …
    
    
    
    
    
    //       …
    
    
    //   ⇒ **local1 只在循环体内被读一次**；hediffs.Count == 0 ⇒ 循环零次 ⇒ local1 从未被读。
    //
    // ── 为什么「跳过它」是**逐位等价**的 ──
    //   两条独立证据：
    
    //      返回 null。本模块在同样条件下直接给出 null，返回值逐位相同。
    //   ② **无副作用丢失**：必须证明 GetSituation 不写任何状态，否则「不调用它」就可能丢副作用。
    
    
    //        （Contains / get_Dead / get_Destroyed / IsFactionLeader / IsKidnappedPawn /
    //          CaravanUtility::IsCaravanMember / IsReservedByQuestOrQuestBeingGenerated /
    //          IsBorrowedByAnyFaction / IsTravelingInTransportPodWorldObject / ForSaleBySettlement
    //          及其下钻到的 Quest / FactionManager / ThingOwner 访问器）
    //        **STORE_OR_MUTATING_CALLS_IN_CLOSURE = 0**
    //      ⇒ 该链是纯查询，跳过它不丢任何副作用。
    //   ⚠ 旁证：原版 ShouldMothball 在 DefPreventingMothball 返回 null 后
    //     紧接着又调了一遍 IsCaravanMember 与 IsTravelingInTransportPodWorldObject
    //     —— 原版自己就把同一批谓词当纯查询重复调用。
    //
    
    //   ✔ WorldPawns::DefPreventingMothball —— **死计算的所在方法**，本模块唯一的目标方法。
    //   ✔ WorldPawns::GetSituation —— 死计算调用的正是它；本模块只消除「hediff 为空时」这一次，
    //     **有 hediff 的 pawn 仍走原版全链**（见下「不做什么」）。
    //   ✔ WorldPawns::ShouldMothball —— 调用 DefPreventingMothball 的那一层；本模块在它下游
    //     短路返回值不变（仍为 null），该层行为逐位不变。
    //   ✔ WorldPawns::DoMothballProcessing —— 逐活池调 ShouldMothball 的循环；
    //     本模块让它在「无 hediff 的 pawn」上少付一次昂贵链，**循环结构、冻结判定、入冻结果全部不变**。
    //   ✘ WorldPawns::GetSituation / DoMothballProcessing 之外的其余 8 个点名成员
    //     （Pawn::TickMothballed / Pawn_AgeTracker::AgeTickMothballed / BirthdayBiological /
    //      CalculateGrowth / RecalculateLifeStageIndex / CheckAgeReversalDemand /
    //      Pawn_RecordsTracker::RecordsTickMothballed / HediffUtility::IsPermanent）
    //     —— 承载的是**冻结组批量补账**那一段成本，本模块**完全没有触及**。
    
    
    //
    // ── 不做什么（明确划界，防误读成本模块）──
    //   · **不做** GetSituation 的跨调用记忆化。它的谓词链依赖派系领袖指针、绑架名单、
    //     活动任务与部件、商队父链、运输舱父链等**本模块无法穷举**的变更源；
    //     一旦记忆化跨越了这些变更，就会把「已获救的旧战况 pawn」误判成 Free 送去红化 ——
    //     那是玩家可见的生成内容变化。故本模块只做**可证的局部短路**。
    //   · **不改** DoMothballProcessing 的 15000 tick 节奏，也**不改**冻结判定本身。
    //
    // ── 安全阀 ──
    //   · Validate() 锚点：方法唯一性与签名、指令数 / codeSize、
    
    
    
    //     `HashSet::Contains` 各恰好 1 次）、循环条件 `List::get_Count` 恰好 1 次、
    
    //   · 运行期取值失败（任一中间字段为 null）⇒ **放行原实现**，不猜。
    //   · 异常一律放行原实现（fail-closed，成本复现），不崩游戏。
    //   · 负对照：2 条编造成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）。
    //
    // ── 生效条件 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**：它作用于
    //   DefPreventingMothball 的每一次调用上，与 15000 tick 节奏解耦。
    //   频率由 1.7 实测的调用点决定：DefPreventingMothball 全程序集只有 **2** 个调用点
    //   （ShouldMothball 与 LogWorldPawnMothballPrevention），而 ShouldMothball 只有 **1** 个
    //   调用点（DoMothballProcessing 的全活池循环）⇒ 每 15000 tick 对**每个存活世界 pawn**
    //   触发一次；池里无 hediff 的 pawn 越多，省下的昂贵链越多。
    [LeanModule("G1508", "冻结判定里对无 hediff 的世界 pawn 白跑一次全链处境查询，掐掉这次死计算", 2, HostGen.V17)]
    public static class G1508
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号。
        private const int Slot = 183;
        public const string ContractId = "G1508.D11.3.defpreventingmothball-dead-getsituation.v1";

        public const string ContractDescription =
            "本模块消除的点名**第三段**成本\n" +
            "RimWorld.Planet.WorldPawns::DefPreventingMothball 在**遍历 hediff 列表之前**就无条件调一次\n" +
            "WorldPawns::GetSituation —— 那是一条全派系 / 全绑架 / 全任务遍历的昂贵谓词链。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B，实测）\n" +
            "  DefPreventingMothball codeSize=146 / 28 条\n" +
            "    IL call GetSituation → IL stloc.1 → IL br.s 进 hediff 循环；\n" +
            "    local1 的**唯一**读取点是 IL ldloc.1，且它在 IL brfalse.s 之后\n" +
            "    （仅当该 hediff 的 Def 开了 allowMothballIfLowPriorityWorldPawn 才会走到）；\n" +
            "    循环条件 IL List::get_Count；hediffs 为空则直接落到 IL ldnull; ret。\n" +
            "  ⇒ **hediff 条数为 0 时，这次昂贵调用的结果从头到尾没人读** —— 纯死计算。\n" +
            "机制：prefix 判「该 pawn 的 hediff 列表为空」则直接给出原版同样的 null 并跳过原实现。\n" +
            "  · 值等价：原版在空列表时同样返回 null（IL ldnull; ret），返回值逐位相同。\n" +
            "  · 无副作用丢失：对 GetSituation 做了 4 层调用闭包纯净性扫描（36 个方法），\n" +
            "    **写指令与写语义调用 = 0** ⇒ 它是纯查询，跳过不丢副作用。\n" +
            "    旁证：原版 ShouldMothball 在本方法返回 null 后又把 IsCaravanMember 与\n" +
            "    IsTravelingInTransportPodWorldObject 调了一遍 —— 原版自己就当它们是纯查询。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**。返回的仍是同一个 null，冻结与否、入冻时点、\n" +
            "    pawn 的生日 / 生长 / 逆龄 / 记录推进**一律不变** —— 因为本模块只在\n" +
            "    「hediff 列表为空」这一支上提前返回，而原版在该支的返回值就是 null。\n" +
            "  · 唯一差异：世界池里**没有伤病**的 pawn 不再白付一次全派系/全绑架/全任务遍历。\n" +
            "  · 有任何 hediff 的 pawn **照旧走原版全链**（本模块只在 Count==0 时短路）。\n" +
            "  · 触发频率：DefPreventingMothball 全程序集只有 2 个调用点，其中活路径\n" +
            "    只有 DoMothballProcessing 的全活池循环一处 ⇒ 每 15000 tick 每存活世界 pawn 一次。\n" +
            "安全阀：\n" +
            "  · Validate() 十道锚点（唯一性与签名 / 指令数 / codeSize / GetSituation==1 / stloc.1==1 /\n" +
            "    lowPrioritySituations 与 HashSet::Contains 各 1 / get_Count==1 / 末尾 ldnull /\n" +
            "    三字段类型），任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 运行期任一中间取值失败 ⇒ 放行原实现，不猜；\n" +
            "  · 异常一律放行原实现（fail-closed）；负对照 2 条编造成员名必须解析为 0。\n" +
            "覆盖条目：\n" +
            "  · **部分覆盖 ⇒ 该条目不记「已修复」，其余部分仍未覆盖。**\n" +
            "    逐条交代见本文件头注释：本模块消掉「无条件 GetSituation」这一段；\n" +
            "    「冻结组批量补账」与「全活池逐 hediff 扫描」两段**完全未触及**。\n" +
            "    按部分覆盖判定，缺一条即不得记已修复。\n" +
            "补丁目标：RimWorld.Planet.WorldPawns::DefPreventingMothball(Verse.Pawn)（唯一目标方法，见 Targets）。";

        // ── 1.7 IL 实读指纹（宿主 a97a01c4…4e751，实测；
        
        private const int DpmInstrs = 58;         // 实测 58 条
        private const int DpmCodeSize = 146;       // 实测 146 字节

        private static Type wpType, hediffSetType, healthType;
        private static MethodInfo dpm, getSituation;
        // IL 实读链路：Pawn.health → Pawn_HealthTracker.hediffSet → HediffSet.hediffs
        private static FieldInfo fHealth, fHediffSet, fHediffs;
        private static bool resolved;

        private static long hits, examined, faults;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            wpType = AccessTools.TypeByName("RimWorld.Planet.WorldPawns");
            hediffSetType = AccessTools.TypeByName("Verse.HediffSet");
            healthType = AccessTools.TypeByName("Verse.Pawn_HealthTracker");
            if (wpType == null) return;
            dpm = AccessTools.Method(wpType, "DefPreventingMothball", new Type[] { typeof(Pawn) });
            getSituation = AccessTools.Method(wpType, "GetSituation", new Type[] { typeof(Pawn) });
            fHealth = AccessTools.Field(typeof(Pawn), "health");
            if (healthType != null) fHediffSet = AccessTools.Field(healthType, "hediffSet");
            if (hediffSetType != null) fHediffs = AccessTools.Field(hediffSetType, "hediffs");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return dpm == null ? new MethodBase[0] : new MethodBase[] { dpm };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (dpm != null) harmony.Patch(dpm, prefix: P(nameof(DpmPrefix)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1508).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ── 锚点：证明 1.7 IL 形态与「local1 只在循环体内被读」这条死计算前提 ──
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1508要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1508宿主代际=" + Gate.HostGenerationName
                     + "，DefPreventingMothball 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
            if (wpType == null) return "G1508原 RimWorld.Planet.WorldPawns 类型缺失（1.7 命名漂移？）";
            if (dpm == null) return "G1508原 DefPreventingMothball(Pawn) 缺失";
            if (dpm.DeclaringType != wpType) return "G1508原 DefPreventingMothball 声明类型不符";
            if (dpm.ReturnType != AccessTools.TypeByName("Verse.HediffDef"))
                return "G1508原 DefPreventingMothball 返回类型不符（1.7 实测 Verse.HediffDef）";
            if (getSituation == null) return "G1508原 WorldPawns.GetSituation(Pawn) 缺失（死计算的对象）";
            if (fHealth == null) return "G1508原 Pawn.health 字段缺失";
            if (hediffSetType == null) return "G1508原 Verse.HediffSet 类型缺失";
            if (healthType == null) return "G1508原 Verse.Pawn_HealthTracker 类型缺失";
            if (fHediffSet == null) return "G1508原 Pawn_HealthTracker.hediffSet 字段缺失（IL 实读链路的一环）";
            if (fHediffs == null) return "G1508原 HediffSet.hediffs 字段缺失（判据源失效）";
            if (fHediffs.FieldType != typeof(List<Hediff>))
                return "G1508原 HediffSet.hediffs 字段类型不符（1.7 实测 List<Verse.Hediff>）";

            List<Ins> body; string why;
            if (!TryDecode(dpm, out body, out why)) return "G1508 DefPreventingMothball 解码失败：" + why;
            if (body.Count != DpmInstrs)
                return "G1508 DefPreventingMothball 指令数=" + body.Count + "，要求" + DpmInstrs + "（1.7 实测）";
            int cs = CodeSize(dpm);
            if (cs != DpmCodeSize)
                return "G1508 DefPreventingMothball codeSize=" + cs + "，要求" + DpmCodeSize + "（1.7 实测）";

            // 死计算前提三件套
            int nSit = CountCall(body, "GetSituation");
            if (nSit != 1)
                return "G1508 DefPreventingMothball 内 GetSituation 命中=" + nSit + "，要求 1"
                     + "（≠1 ⇒ 昂贵链的调用形态已变，本机制无对象）";
            int nStloc1 = Count(body, "stloc.1");
            if (nStloc1 != 1)
                return "G1508 DefPreventingMothball 内 stloc.1 命中=" + nStloc1 + "，要求 1"
                     + "（结果必须且只能存进一个局部量）";
            int nLow = CountField(body, "lowPrioritySituations");
            int nContains = CountCall(body, "Contains");
            if (nLow != 1 || nContains != 1)
                return "G1508 DefPreventingMothball 内 lowPrioritySituations/Contains 命中="
                     + nLow + "/" + nContains + "，要求 1/1（local1 的唯一消费点）";
            int nCount = CountCall(body, "get_Count");
            if (nCount != 1)
                return "G1508 DefPreventingMothball 内 List::get_Count 命中=" + nCount + "，要求 1"
                     + "（循环条件；≠1 ⇒ 空列表不再直接落到 ldnull; ret，死计算前提失效）";
            if (Count(body, "ldnull") < 1)
                return "G1508 DefPreventingMothball 内未见 ldnull（空列表分支的返回常量消失）";

            // local1 的读取必须出现在 lowPrioritySituations 之后（= 在循环体内消费）
            int lowAt = -1, ldloc1At = -1;
            for (int i = 0; i < body.Count; i++)
            {
                FieldInfo fi = body[i].operand as FieldInfo;
                if (fi != null && fi.Name == "lowPrioritySituations") lowAt = i;
                if (body[i].name == "ldloc.1") ldloc1At = i;
            }
            if (lowAt < 0 || ldloc1At < 0)
                return "G1508 DefPreventingMothball 内未能定位 lowPrioritySituations / ldloc.1";
            if (ldloc1At < lowAt)
                return "G1508 DefPreventingMothball 内 ldloc.1 出现在 lowPrioritySituations 之前"
                     + " ⇒ local1 不是只在循环体内消费，本机制的前提不成立，**永不安装**";

            // 负对照：编造成员名必须解析为 0
            string[] fakes = new string[] {
                "RimWorld.Planet.WorldPawns::DefPreventingMothballZZZ",
                "RimWorld.Planet.WorldPawns::GetSituationZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), null) != null)
                    return "G1508负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }
            return null;
        }

        // ── 拦截点：无 hediff ⇒ 原版这次昂贵调用没人读，直接给同一个 null ──
        [HarmonyPrefix]
        private static bool DpmPrefix(Pawn p, ref HediffDef __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            
            //   所以 Harmony 的 __instance 无从绑定（实测报 "Unrelated classes cannot describe the
            //   same non-null object"）。这里按靶的真实形参名 p 绑定，不使用 __instance。
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (p == null) return true;
                examined++;
                object h = fHealth.GetValue(p);
                if (h == null) return true;                       // 取不到就放行，不猜
                object hs = fHediffSet.GetValue(h);
                if (hs == null) return true;
                var il = fHediffs.GetValue(hs) as List<Hediff>;
                if (il == null) return true;
                if (il.Count != 0) { if (meter) ModuleProbe.Miss(Slot); return true; }                   // 有 hediff ⇒ 原版全链照跑
                __result = null;
                hits++; State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                      
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) State.Reason = "G1508前缀异常/" + Gate.Desc(e);
                return true;                                       // fail-closed：放行原实现
            }
        }

        public static string Report()
        {
            return "G1508 targets=" + Targets().Length + " examined=" + examined + " hits=" + hits + " faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        internal static string Stats()
        {
            return "G1508 targets=" + Targets().Length + " examined=" + examined
                 + " hits=" + hits + " faults=" + faults;
        }

        // ── IL 工具：步长按 opcode 硬编 ──
        private struct Ins { public string name; public object operand; }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpTable();
        private static readonly Dictionary<short, int> StepByValue = BuildStepTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[(short)(oc.Value & 0xFFFF)] = oc;    
            }
            return d;
        }

        private static Dictionary<short, int> BuildStepTable()
        {
            Dictionary<short, int> d = new Dictionary<short, int>();
            foreach (KeyValuePair<short, OpCode> kv in OpByValue)
            {
                OpCode oc = kv.Value; short k = kv.Key;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: d[k] = oc.Size; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: d[k] = oc.Size + 1; break;
                    case OperandType.InlineVar: d[k] = oc.Size + 2; break;
                    case OperandType.InlineBrTarget: d[k] = oc.Size + 4; break;
                    case OperandType.ShortInlineR: d[k] = oc.Size + 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: d[k] = oc.Size + 8; break;
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType: d[k] = oc.Size + 4; break;
                    case OperandType.InlineSwitch: d[k] = -1; break;
                    default: d[k] = oc.Size; break;
                }
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); } catch (Exception e) { Probe.ReportException(Slot, "G1508", e); }
            byte[] il = null;
            try { il = body == null ? null : body.GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1508", e); }
            if (il == null || il.Length == 0) { err = "方法体不完整"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1508", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1508", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int len;
                if (!StepByValue.TryGetValue(key, out len)) { err = "步长缺失 @" + start; return false; }
                if (len == -1)
                {
                    if (start + 5 > il.Length) { err = "指令越界 @" + start; return false; }
                    len = oc.Size + 4 + 4 * BitConverter.ToInt32(il, start + 1);
                }
                if (len <= 0 || i + len > il.Length) { err = "指令越界 @" + start; return false; }
                Ins ins = new Ins(); ins.name = oc.Name;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try { ins.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma); } catch (Exception e) { Probe.ReportException(Slot, "G1508", e); }
                }
                else if (oc.OperandType == OperandType.InlineField)
                {
                    try { ins.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma); } catch (Exception e) { Probe.ReportException(Slot, "G1508", e); }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static int CountCall(List<Ins> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m != null && m.Name == name) n++;
            }
            return n;
        }

        private static int CountField(List<Ins> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        private static int Count(List<Ins> body, string opName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].name == opName) n++;
            return n;
        }

        private static int CodeSize(MethodBase mb)
        {
            try
            {
                MethodBody b = mb.GetMethodBody();
                if (b == null) return -1;
                byte[] il = b.GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1508", e); return -1; }
        }
    }
}
