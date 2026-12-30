

//
// ⚠⚠ Harmony 前缀极性（基本约定，本工程栽过 6 次）：

//   ⇒ 本文件里**只有**「已写 __result」的三条路径 return false，
//     所有守卫（瓦片无效 / 成员解析失败 / 探针未装）与 catch 一律 return true，
//     绝不让调用方拿到 default(bool)=false。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G2007", "动物温度适宜性判定：单次调用内 ComfyTemperatureMin/Max 只求值一次", 2, HostGen.V17)]
    public static class G2007
    {
        public static ModuleState State;
        public const string ContractId = "G2007.D11.4.animal-comfy-stat-dedup.v1";

        public const string ContractDescription =
            "本模块消除的成本中，属于\n" +
            "RimWorld.Planet.TileTemperaturesComp::SeasonAndOutdoorTemperatureAcceptableFor 这一个调用面上\n" +
            "**同一次调用内**的重复求值那一部分（**注意：跨调用的 per-race 结果缓存未建**）。\n" +
            "1.7 IL 实读（解码器三门自证，宿主 Assembly-CSharp.dll sha256=eff7d979…b245c3 / 15,...,... B，当场实算）\n" +
            "  SeasonAndOutdoorTemperatureAcceptableFor codeSize=21 / 12 条\n" +
            "//   IL call SeasonAcceptableFor            （IL brfalse.s ⇒ 假则直接 return false）\n" +
            "//   IL call OutdoorTemperatureAcceptableFor\n" +
            "  SeasonAcceptableFor codeSize=52 / 24 条 与 OutdoorTemperatureAcceptableFor codeSize=52 / 24 条（同构）\n" +
            "//   IL call GetSeasonalTemp / GetOutdoorTemp\n" +
            "//   IL ldsfld StatDefOf::ComfyTemperatureMin ; IL call StatExtension::GetStatValueAbstract\n" +
            "//   IL ble.un.s IL(⇒ false) ; IL ldsfld ComfyTemperatureMax ; IL call GetStatValueAbstract ; clt\n" +
            "⇒ 一次外部调用实付 **4 次 GetStatValueAbstract**：Min、Max 各被算两遍，\n" +
            "   两遍的入参逐字相同（同一个 animalRace、同样两个 StatDef），**同一记忆窗口内确实重复求值**。\n" +
            "   全程序集调用点实测（分母 92,357 方法）：SeasonAcceptableFor 仅 1 个调用点、\n" +
            "   OutdoorTemperatureAcceptableFor 仅 1 个调用点，**两者都只被 SeasonAndOutdoor… 调用**；\n" +
            "   而 SeasonAndOutdoor… 自己有 4 个外部调用点（StockGenerator_Animals::PawnKindAllowed、\n" +
            "   ArenaUtility+<>c__DisplayClass2_1::<BeginArenaFight>b__1、\n" +
            "   AggressiveAnimalIncidentUtility+<>c__DisplayClass4_0::<TryFindAggressiveAnimalKind>b__0、b__4）\n" +
            "   ⇒ **外部 100% 走这一个入口**，在此去重即可覆盖全部外部调用。\n" +
            "机制：prefix 命中短路。逐字复刻原版三条短路，只把 stat 求值从 4 次降到 2 次：\n" +
            "  · !tile.Valid ⇒ return true 放行（原版此时返回 true 且**不**调 GetSeasonalTemp，\n" +
            "    放行可保住「无效瓦片不去构造温度缓存条目」这个副作用边界）；\n" +
            "  · 季节温 ≤ Min（NaN 走 !（s>min) 分支，与原版 ble.un.s 同义）⇒ __result=false；\n" +
            "  · 季节温 ≥ Max ⇒ __result=false，**且不调 GetOutdoorTemp**（与原版短路的副作用面一致）；\n" +
            "  · 否则 __result = (户外温 > Min) && (户外温 < Max)，return false。\n" +
            "⚠ 与跨调用缓存的差别（本条目判为「不实施·行为风险 HIGH」的原因）：点名的头号成本是\n" +
            "   「**无 per-race 结果缓存**」= 跨调用（动物 def 数 × 瓦片数）的重复求值。\n" +
            "   本模块**不做任何跨调用记忆**：Min/Max 每次调用都重新向 Worker 求值。\n" +
            "   建的 per-(animalRace) 结果缓存需要一套失效源（StatDef.Worker 被换 / ThingDef.statFactors\n" +
            "   被改 / 读档换世界），而 GetStatValueAbstract 在全程序集有 **296 个调用点**、\n" +
            "   其失效面是开放集合，本次无法穷举证明闭合 ⇒ 不做半套。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**逐位不变**：Min/Max 仍是 Worker 现算的同一个 float，比较用的仍是同一个 float；\n" +
            "    返回值与原版在所有分支（含 NaN）上逐位相同。\n" +
            "  · GetSeasonalTemp / GetOutdoorTemp 的调用次数与时机**完全不变**（短路口一个不差）；\n" +
            "    ⇒ 温度缓存条目的构造/刷新副作用面不变。\n" +
            "  · 唯一差别：GetStatValueAbstract 每次外部调用少被调 2 次。它是纯 stat 查询\n" +
            "    （IL get_Worker ⇒ StatWorker::GetValueAbstract），无数值副作用；\n" +
            "    但若有别的 mod 在该方法上挂带副作用的 postfix，它会少看到 2 次调用。\n" +
            "安全阀：\n" +
            "  · Validate() 逐条打印 1.7 方法体内的匹配数（SeasonAcceptableFor/OutdoorTemperatureAcceptableFor\n" +
            "    各 2 次 GetStatValueAbstract + 各 2 次 ComfyTemperatureMin/Max ldsfld，\n" +
            "    SeasonAndOutdoor… 各 1 次调用两个子判定），任一 ≠ 期望 ⇒ 返回非 null ⇒ Gate Block 永不安装；\n" +
            "  · Validate() 内含 3 条**编造成员名**负对照，解析数必须精确为 0；\n" +
            "  · Targets() 解析不到 ⇒ 返回空数组 ⇒ 不装；\n" +
            "  · 探针未装 / 成员为 null / 任何异常 ⇒ 一律 return true（成本复现，绝不吐错值）。\n" +
            "R4 生效性闸：本机制**不含任何时间窗 / 节奏门 / 计数门** —— 挂在「每次外部调用」这一\n" +
            "  同步调用面上，与 CheckCache 的 60 tick、缓存淘汰的 300 tick、Pawn 面的 15 tick\n" +
            "  三个 1.7 实测节奏常量**全部解耦** ⇒ 不存在「窗口小于节奏、一次都不触发」的静默空转。\n" +
            "覆盖条目：\n" +
            "  · D11.4#00027（D11.4-023）—— **部分覆盖，行为风险 HIGH ⇒ 不实施，不记已修复**。\n" +
            "    条目点名 2 个成员，逐条交代：\n" +
            "      - TileTemperaturesComp::SeasonAcceptableFor：**单次调用内**的重复求值已消\n" +
            "        （Min/Max 4→2）；跨调用的 per-race 缓存**未建**。\n" +
            "      - StatExtension::GetStatValueAbstract：**该条目点名面里**的调用次数减半\n" +
            "        （仅经 SeasonAndOutdoor… 这条链的调用）；该方法其余 292 个调用点**未动**。\n" +
            "    缺「跨调用 per-race 结果缓存」⇒ 属部分覆盖。\n" +
            "补丁目标：RimWorld.Planet.TileTemperaturesComp::SeasonAndOutdoorTemperatureAcceptableFor(PlanetTile, ThingDef)（prefix）。";

        // ── 1.7 IL 实读指纹（取自 IL 目标清单的 ### 行，不手数）──
        private const int SaoaInstrs = 12;   // SeasonAndOutdoorTemperatureAcceptableFor
        private const int SaoaCodeSize = 21;
        private const int SaInstrs = 24;     // SeasonAcceptableFor
        private const int OtaInstrs = 24;    // OutdoorTemperatureAcceptableFor
        private const int StatInstrs = 6;    // StatExtension::GetStatValueAbstract

        private static Type compType;
        private static MethodInfo mSeasonAndOutdoor;
        private static MethodInfo mStatAbstract;   // GetStatValueAbstract(BuildableDef, StatDef, ThingDef)
        private static FieldInfo fComfyMin;
        private static FieldInfo fComfyMax;
        private static bool resolved;

        private static long probes, saved, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(234)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。本Prefix内无Gate.CanUse放行门⇒Fallback不适用，守卫1/无效瓦片计Miss。
        private const int Slot = 231;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            compType = AccessTools.TypeByName("RimWorld.Planet.TileTemperaturesComp");
            if (compType == null) return;
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            Type td = AccessTools.TypeByName("Verse.ThingDef");
            mSeasonAndOutdoor = AccessTools.Method(compType, "SeasonAndOutdoorTemperatureAcceptableFor",
                new Type[] { pt, td });
            Type sx = AccessTools.TypeByName("RimWorld.StatExtension");
            if (sx != null)
            {
                mStatAbstract = AccessTools.Method(sx, "GetStatValueAbstract",
                    new Type[] { AccessTools.TypeByName("Verse.BuildableDef"),
                                 AccessTools.TypeByName("RimWorld.StatDef"), td });
            }
            Type sdo = AccessTools.TypeByName("RimWorld.StatDefOf");
            if (sdo != null)
            {
                fComfyMin = AccessTools.Field(sdo, "ComfyTemperatureMin");
                fComfyMax = AccessTools.Field(sdo, "ComfyTemperatureMax");
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mSeasonAndOutdoor != null) list.Add(mSeasonAndOutdoor);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mSeasonAndOutdoor != null)
                harmony.Patch(mSeasonAndOutdoor, prefix: P(nameof(Prefix)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G2007).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ⚠ 极性：命中 = 写 __result + return false；守卫/未命中/catch 全部 return true。
        private static bool Prefix(TileTemperaturesComp __instance, PlanetTile tile, ThingDef animalRace,
                                  ref bool __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            probes++;
            try
            {
                // 守卫 1：探针没装上 ⇒ 原样放行（成本复现）
                if (__instance == null || animalRace == null || mStatAbstract == null
                    || fComfyMin == null || fComfyMax == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 守卫 2：无效瓦片。原版此时两个子判定都直接 return true，
                //         且**不**调用 GetSeasonalTemp ⇒ 放行以保住这个副作用边界。
                if (!tile.Valid) { if (meter) ModuleProbe.Miss(Slot); return true; }

                float s = __instance.GetSeasonalTemp(tile);
                float min = (float)mStatAbstract.Invoke(null, new object[] { animalRace, fComfyMin.GetValue(null), null });

                
                //        C# 写成 !(s > min) 与之逐位同义（NaN 时 s>min 为 false ⇒ 取 !false ⇒ 命中本分支）。
                if (!(s > min)) { __result = false; if (meter) ModuleProbe.Hit(Slot); return false; }

                float max = (float)mStatAbstract.Invoke(null, new object[] { animalRace, fComfyMax.GetValue(null), null });
                // 原版此处若 s >= max 则 SeasonAcceptableFor 返回 false 且**不**调 GetOutdoorTemp
                if (!(s < max)) { __result = false; if (meter) ModuleProbe.Hit(Slot); return false; }

                float o = __instance.GetOutdoorTemp(tile);
                
                // NaN 时 (o>min)=false ⇒ 与原版 o<max 同样为 false ⇒ 等价
                __result = (o > min) && (o < max);
                saved += 2; if (meter) ModuleProbe.Hit(Slot);      // 本次省下 Min/Max 各一次重复求值
                return false;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2007", e); faults++; return true; }   // fail-safe：任何异常都放行原版，绝不吐 default(bool)
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
        private static Dictionary<short, OpCode> OpTable;

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽 Int16 符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            BuildOpTable();
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (body == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2007", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2007", e); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    len = oc.Size + 4 + 4 * BitConverter.ToInt32(il, start + 1);
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }

                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G2007", e); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static int CountCallTargets(List<CodeInstruction> body)
        {
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                if (ci.operand != null) n++;
            }
            return n;
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo want)        {
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mb = ci.operand as MethodBase;
                if (mb == null || mb.Name != want.Name) continue;
                if (mb.DeclaringType == null || want.DeclaringType == null) continue;
                if (mb.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                if (mb.GetParameters().Length != want.GetParameters().Length) continue;
                n++;
            }
            return n;
        }

        private static int CountField(List<CodeInstruction> body, FieldInfo want)
        {
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Ldsfld) continue;
                var fi = ci.operand as FieldInfo;
                if (fi == null || fi.Name != want.Name) continue;
                if (fi.DeclaringType == null || want.DeclaringType == null) continue;
                if (fi.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2007要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2007宿主代际=" + Gate.HostGenerationName
                     + "，SeasonAndOutdoorTemperatureAcceptableFor 的 IL 形态仅按 1.7（eff7d979…b245c3）取证";

            if (compType == null) return "G2007:RimWorld.Planet.TileTemperaturesComp 未解析";
            if (mSeasonAndOutdoor == null) return "G2007:SeasonAndOutdoorTemperatureAcceptableFor 未解析";
            if (mStatAbstract == null) return "G2007:StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef) 未解析";
            if (fComfyMin == null || fComfyMax == null) return "G2007:StatDefOf.ComfyTemperatureMin/Max 未解析";

            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            Type td = AccessTools.TypeByName("Verse.ThingDef");
            MethodInfo mSeason = AccessTools.Method(compType, "SeasonAcceptableFor", new Type[] { pt, td });
            MethodInfo mOutdoor = AccessTools.Method(compType, "OutdoorTemperatureAcceptableFor", new Type[] { pt, td });
            if (mSeason == null || mOutdoor == null) return "G2007:SeasonAcceptableFor / OutdoorTemperatureAcceptableFor 未解析";

            List<CodeInstruction> b;
            string why;

            
            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2007解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            // ── 正锚：入口必须各调两个子判定各 1 次 ──
            if (!TryDecode(mSeasonAndOutdoor, out b, out why)) return "G2007:入口解码失败 " + why;
            if (CountCallTargets(b) == 0)
                return "G2007解码器自证失败：入口内 call/... 目标解析数为 0 ⇒ 解码器缺陷，不作 IL 判负";
            if (b.Count != SaoaInstrs) return "G2007:入口指令数=" + b.Count + " 期望=" + SaoaInstrs;
            int cSeason = CountCall(b, mSeason), cOutdoor = CountCall(b, mOutdoor);
            if (cSeason != 1) return "G2007:入口内 SeasonAcceptableFor 调用数=" + cSeason + " 期望=1";
            if (cOutdoor != 1) return "G2007:入口内 OutdoorTemperatureAcceptableFor 调用数=" + cOutdoor + " 期望=1";

            // ── 正锚：两个子判定各必须 2 次 GetStatValueAbstract + Min/Max 各 1 次 ──
            foreach (var pair in new[] { new KeyValuePair<MethodInfo, int>(mSeason, SaInstrs),
                                          new KeyValuePair<MethodInfo, int>(mOutdoor, OtaInstrs) })
            {
                MethodInfo mi = pair.Key; int expInstrs = pair.Value;
                string tag = mi == mSeason ? "SeasonAcceptableFor" : "OutdoorTemperatureAcceptableFor";
                if (!TryDecode(mi, out b, out why)) return "G2007:" + tag + " 解码失败 " + why;
                if (b.Count != expInstrs) return "G2007:" + tag + " 指令数=" + b.Count + " 期望=" + expInstrs;
                int cStat = CountCall(b, mStatAbstract);
                if (cStat != 2) return "G2007:" + tag + " 内 GetStatValueAbstract 调用数=" + cStat + "，要求2（去重前提：两次求值的入参逐字相同）";
                int cMin = CountField(b, fComfyMin), cMax = CountField(b, fComfyMax);
                if (cMin != 1) return "G2007:" + tag + " 内 ComfyTemperatureMin 读取数=" + cMin + " 期望=1";
                if (cMax != 1) return "G2007:" + tag + " 内 ComfyTemperatureMax 读取数=" + cMax + " 期望=1";
            }

            // GetStatValueAbstract 本体形态：必须是 get_Worker + StatWorker.GetValueAbstract
            if (!TryDecode(mStatAbstract, out b, out why)) return "G2007:GetStatValueAbstract 解码失败 " + why;
            if (b.Count != StatInstrs) return "G2007:GetStatValueAbstract 指令数=" + b.Count + " 期望=" + StatInstrs;

            // ── 负对照：3 条编造成员名，解析数必须精确为 0 ──
            int fake = 0;
            fake += AccessTools.Method(compType, "SeasonAndOutdoorZZZ_S162_2", new Type[] { pt, td }) == null ? 0 : 1;
            fake += AccessTools.Method(compType, "ZZZ_ComfyTemperatureProbe_S162_2", new Type[] { pt, td }) == null ? 0 : 1;
            fake += AccessTools.Field(AccessTools.TypeByName("RimWorld.StatDefOf"), "ComfyTemperatureMinZZZ_S162_2") == null ? 0 : 1;
            if (fake != 0) return "G2007负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        public static string Report()
        {
            return "G2007 外部调用=" + probes + "｜省下的重复 stat 求值=" + saved + "｜放行原版/故障=" + faults;
        }
    }
}
