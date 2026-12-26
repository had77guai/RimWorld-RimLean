// ============================================================================
// G9104 · 射击计算提示串合并重复选中物与武器查询

//   簇 VC-RH-TOOLTIP_UTILITY_STRING_BUILD · 频率 HOT_FRAME

//


//     名 target、类型 Verse.Thing；返回 System.String


//     [0] StringBuilder  [1] Thing  [2] Verb  [3] Pawn  [4] Building_TurretGun
//     [5] Pawn  [6] ShotReport  [7] float  [8] DefaultInterpolatedStringHandler
//   关键成员（实测解析）：Find::get_Selector ×4 · Selector::get_SingleSelectedThing ×4 ·

//     Verb::CanHitTarget ×1 · ShotReport::HitReportFor ×1 · ShotReport::GetTextReadout ×1 ·
//     StringBuilder::.ctor ×1 / Append ×2 / AppendLine ×3 · Translator::Translate ×2 ·
//     TranslatorFormattedStringExtensions::Translate ×1 · GenText::ToStringPercent ×1 ·
//     PawnUtility::GetManhunterOnDamageChance ×2 · WildManUtility::AnimalOrWildMan ×1
//
// ── 成本本体 ─────────────────────────────────────────────────────────────────
//   本方法每次被调用都重建一遍提示串，而同一次求值里：
//     · Find::get_Selector 与 Selector::get_SingleSelectedThing 各取 4 次（早退判定 1 次、
//       赋局部 1 次、拼 ShotBy 时 2 次），每次取都要重走一遍静态查找链；
//     · pawn.equipment 读 3 次、equipment.PrimaryEq 与 PrimaryVerb 各读 2 次；
//     · 每帧新分配一个 StringBuilder。
//   这些都是**同一次调用内、同参数的重复求值**，两次读取之间没有任何能改变它们的用户代码。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 接管：选中的物件、装备、武器各取一次存局部，后续复用；StringBuilder 走线程内池
//   （带重入保护，重入时另起新实例，绝不污染外层）；ShotReport 仍只在 CanHitTarget 为真时构造。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 分支骨架逐条按实测 IL 复刻：选中物为空即返回空串、无武器即返回空串、炮塔分支、溃逃概率分支。

//     Drafted 这类只读调用，没有一个能改写被缓存的字段或装备表。

//     TaggedString 的 op_Addition 与 op_Implicit 各一次，ShotReport.GetTextReadout 原样 Append，
//     溃逃行仍用插值串（同一 handler 形态）。

//   · 不写宿主字段、不碰 Rand、不加锁；Gate.CanUse 已含主线程判定。
//   · Prefix 内任何异常 return true 交还原版。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且声明类型 Verse.TooltipUtility / 静态（实测 mdStatic=True，

//   9 个局部变量且类型逐位 / 0 个异常处理块 / 8 处指令字节形态锚 / 28 项成员引用计数 /

// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9104", "射击计算提示串合并重复选中物与武器查询", 1, HostGen.V17)]
    public static class G9104
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=模块清单行号（659）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 658;
        public const string ContractId = "G9104.TooltipUtility.shot-calculation-tip-cache.v1";
        public const string ContractDescription =
            "承载 Verse.TooltipUtility::ShotCalculationTipString(Thing)@0x06003243（实测 codeSize=473 / 154 条指令 / 静态方法 / 1 形参 target）。\n"
            + "改什么：生成「谁在射击、命中如何」这段提示串时，同一次求值里把选中的物件与它的装备/武器反复重取"
            + "（选中物 4 次、装备 3 次、主装备与主武器各 2 次），每帧还新分配一个 StringBuilder。\n"
            + "怎么走：前缀接管，选中物/装备/武器各取一次存局部复用，StringBuilder 用线程内池（重入另起新实例）。\n"
            + "严格等价：分支骨架照 IL 逐条复刻，提示文本、翻译拼接、命中报告调用序、溃逃概率判定与原版逐位一致；"
            + "物件比较用引用比较（等价原版 beq）；不写宿主字段、不碰随机数、不跨线程。\n"
            + "安全阀：方法体长度、局部变量类型、异常处理块数、指令字节形态、成员引用计数、静态极性、"
            + "形参名任一条不符即不挂载；前缀内任何异常一律放行原版。";

        // ── 实测锚点常数（2026-12-14 对 Assembly-CSharp.dll 只读实算）──────────────
        private const int AnchorIlBytes = 473;
        private const int AnchorLocalCount = 9;

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long calls, hits, earlyOuts, fallbacks;

        // 线程内 StringBuilder 池。UI 主线程逐帧调用本方法，复用可免掉每帧一次分配；
        // 重入（若某被调者又回到本方法）时 pooledInUse 为真，另起新实例，绝不污染外层。
        [ThreadStatic] private static StringBuilder pooledBuilder;
        [ThreadStatic] private static bool pooledInUse;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(TooltipUtility), "ShotCalculationTipString", new[] { typeof(Thing) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9104", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 [HarmonyPatch] 目标特性（只写 [HarmonyPrefix] 而无目标会抛 HarmonyException）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9104).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9104 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9104 原 Verse.TooltipUtility::ShotCalculationTipString(Thing) 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.TooltipUtility")
                return "G9104 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9104 锚点不是方法";
            if (!mi.IsStatic)
                return "G9104 锚点应为静态方法（实测 mdStatic=True），形参按名绑定 target，不得用 __instance";
            if (mi.ReturnType != typeof(string)) return "G9104 锚点返回类型异常（应为 string）";
            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 1 || hostParams[0].ParameterType != typeof(Thing))
                return "G9104 锚点形参形态异常（应为 1 个 Verse.Thing）";
            if (hostParams[0].Name != "target")
                return "G9104 锚点形参名=" + hostParams[0].Name + "，要求 target（补丁按名绑定，名字不符会静默挂 0 个）";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9104 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9104 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != AnchorLocalCount)
                return "G9104 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求" + AnchorLocalCount;
            if (locals[0].LocalType != typeof(StringBuilder)) return "G9104 局部变量0应为 StringBuilder";
            if (locals[1].LocalType != typeof(Thing)) return "G9104 局部变量1应为 Thing";
            if (locals[2].LocalType != typeof(Verb)) return "G9104 局部变量2应为 Verb";
            if (locals[3].LocalType != typeof(Pawn)) return "G9104 局部变量3应为 Pawn";
            if (locals[4].LocalType != typeof(Building_TurretGun)) return "G9104 局部变量4应为 Building_TurretGun";
            if (locals[5].LocalType != typeof(Pawn)) return "G9104 局部变量5应为 Pawn";
            if (locals[6].LocalType != typeof(ShotReport)) return "G9104 局部变量6应为 ShotReport";
            if (locals[7].LocalType != typeof(float)) return "G9104 局部变量7应为 float";
            if (locals[8].LocalType != typeof(DefaultInterpolatedStringHandler)) return "G9104 局部变量8应为 DefaultInterpolatedStringHandler";

            IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
            if (ehs != null && ehs.Count != 0)
                return "G9104 锚点异常处理块数=" + ehs.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            Type findType = typeof(Find);
            string refErr =
                CheckRefs(t, findType, "get_Selector", 4, "Find.get_Selector")
                ?? CheckRefs(t, typeof(Selector), "get_SingleSelectedThing", 4, "Selector.SingleSelectedThing")
                ?? CheckRefs(t, typeof(Pawn), "equipment", 3, "Pawn.equipment(ldfld)", 0x7B)
                ?? CheckRefs(t, typeof(Pawn_EquipmentTracker), "get_Primary", 1, "EquipmentTracker.Primary")
                ?? CheckRefs(t, typeof(Pawn_EquipmentTracker), "get_PrimaryEq", 2, "EquipmentTracker.PrimaryEq")
                ?? CheckRefs(t, typeof(CompEquippable), "get_PrimaryVerb", 2, "CompEquippable.PrimaryVerb")
                ?? CheckRefs(t, typeof(Pawn), "get_IsPlayerControlled", 1, "Pawn.IsPlayerControlled")
                ?? CheckRefs(t, typeof(Pawn), "get_Drafted", 1, "Pawn.Drafted")
                ?? CheckRefs(t, typeof(Entity), "get_LabelShort", 1, "Entity.LabelShort")
                ?? CheckRefs(t, typeof(NamedArgument), "op_Implicit", 2, "NamedArgument.op_Implicit")
                ?? CheckRefs(t, typeof(TranslatorFormattedStringExtensions), "Translate", 1, "TFS.Translate")
                ?? CheckRefs(t, typeof(TaggedString), "op_Addition", 1, "TaggedString.op_Addition")
                ?? CheckRefs(t, typeof(TaggedString), "op_Implicit", 2, "TaggedString.op_Implicit")
                ?? CheckRefs(t, typeof(LocalTargetInfo), "op_Implicit", 2, "LocalTargetInfo.op_Implicit")
                ?? CheckRefs(t, typeof(Verb), "CanHitTarget", 1, "Verb.CanHitTarget")
                ?? CheckRefs(t, typeof(ShotReport), "HitReportFor", 1, "ShotReport.HitReportFor")
                ?? CheckRefs(t, typeof(ShotReport), "GetTextReadout", 1, "ShotReport.GetTextReadout")
                ?? CheckRefs(t, typeof(Translator), "Translate", 2, "Translator.Translate")
                ?? CheckRefs(t, typeof(Thing), "get_Faction", 1, "Thing.Faction")
                ?? CheckRefs(t, typeof(Pawn), "get_InAggroMentalState", 1, "Pawn.InAggroMentalState")
                ?? CheckRefs(t, typeof(WildManUtility), "AnimalOrWildMan", 1, "WildManUtility.AnimalOrWildMan")
                ?? CheckRefs(t, typeof(Verb), "get_IsMeleeAttack", 1, "Verb.IsMeleeAttack")
                ?? CheckRefs(t, typeof(PawnUtility), "GetManhunterOnDamageChance", 2, "PawnUtility.GetManhunterOnDamageChance")
                ?? CheckRefs(t, typeof(GenText), "ToStringPercent", 1, "GenText.ToStringPercent")
                ?? CheckRefs(t, typeof(StringBuilder), ".ctor", 1, "StringBuilder..ctor")
                ?? CheckRefs(t, typeof(StringBuilder), "Append", 2, "StringBuilder.Append")
                ?? CheckRefs(t, typeof(StringBuilder), "AppendLine", 3, "StringBuilder.AppendLine")
                ?? CheckRefs(t, typeof(object), "ToString", 1, "Object.ToString");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9104).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9104 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Thing)
                || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9104 Prefix 形参形态异常（要求 Thing target, ref string __result）";
            if (pp[0].Name != hostParams[0].Name)
                return "G9104 Prefix 形参名=" + pp[0].Name + " 与宿主 " + hostParams[0].Name + " 不一致（按名绑定会静默挂 0 个）";
            return null;
        }

        // 实测 mdStatic=True => 静态靶：按形参名 target 绑定，绝不用 __instance / __0。
        // __result 只在真正接管（返回 false）时写入。
        private static bool Prefix(Thing target, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            StringBuilder sb = null;
            try
            {
                sb = RentBuilder();

                // 原版：Find.Selector / SingleSelectedThing 在同一次求值里各取 4 次，这里只取 1 次。
                Thing selected = Find.Selector.SingleSelectedThing;
                if (selected == null) { earlyOuts++; __result = sb.ToString(); if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                Verb verb = null;
                Pawn pawn = selected as Pawn;
                if (pawn != null && !ReferenceEquals(pawn, target))
                {
                    Pawn_EquipmentTracker equipment = pawn.equipment;   // 原版读 3 次
                    if (equipment != null && equipment.Primary != null)
                    {
                        CompEquippable comp = equipment.PrimaryEq;       // 原版读 2 次
                        Verb primaryVerb = comp.PrimaryVerb;              // 原版读 2 次
                        if (primaryVerb is Verb_LaunchProjectile && (!pawn.IsPlayerControlled || pawn.Drafted))
                            verb = primaryVerb;
                    }
                }
                // 原版控制流：上面任一条件不成立（含「玩家操控且未征召」）都落到炮塔分支；
                // 而 verb 非空当且仅当上面赋过值，故用 verb == null 判定与 IL 逐条等价。
                if (verb == null)
                {
                    Building_TurretGun turret = selected as Building_TurretGun;
                    if (turret != null && !ReferenceEquals(turret, target)) verb = turret.AttackVerb;
                }
                if (verb == null) { earlyOuts++; __result = sb.ToString(); if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                NamedArgument argLabel = selected.LabelShort;
                NamedArgument argThing = selected;
                TaggedString shotBy = "ShotBy".Translate(argLabel, argThing);
                sb.Append((string)(shotBy + ": "));

                if (verb.CanHitTarget((LocalTargetInfo)target))
                {
                    // 惰性保持原样：只有真能打中才构造 ShotReport 并取文本。
                    ShotReport report = ShotReport.HitReportFor(verb.caster, verb, (LocalTargetInfo)target);
                    sb.Append(report.GetTextReadout());
                }
                else
                {
                    sb.AppendLine((string)Translator.Translate("CannotHit"));
                }

                Pawn targetPawn = target as Pawn;
                if (targetPawn != null && targetPawn.Faction == null && !targetPawn.InAggroMentalState
                    && WildManUtility.AnimalOrWildMan(targetPawn))
                {
                    float chance = verb.IsMeleeAttack
                        ? PawnUtility.GetManhunterOnDamageChance(targetPawn, selected, 0f)
                        : PawnUtility.GetManhunterOnDamageChance(targetPawn, selected, -1f);
                    if (chance > 0f)
                    {
                        sb.AppendLine();
                        sb.AppendLine($"{ Translator.Translate("ManhunterPerHit") }: { chance.ToStringPercent() }");
                    }
                }

                __result = sb.ToString();
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9104", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
            finally
            {
                ReturnBuilder(sb);
            }
        }

        private static StringBuilder RentBuilder()
        {
            StringBuilder sb = pooledBuilder;
            if (sb == null)
            {
                sb = new StringBuilder();
                pooledBuilder = sb;
                pooledInUse = true;
                return sb;
            }
            if (pooledInUse) return new StringBuilder();   // 重入：另起一个，绝不污染外层
            sb.Clear();
            pooledInUse = true;
            return sb;
        }

        private static void ReturnBuilder(StringBuilder sb)
        {
            if (sb == null) return;
            if (ReferenceEquals(sb, pooledBuilder)) { pooledInUse = false; return; }
            if (pooledBuilder == null) { pooledBuilder = sb; pooledInUse = false; }
        }

        public static void Clear() { calls = hits = earlyOuts = fallbacks = 0; }

        public static string Report()
        {
            return "G9104 进入=" + calls + "｜接管=" + hits
                 + "｜早退=" + earlyOuts + "｜异常回落=" + fallbacks;
        }

        
        private static string CheckShape(byte[] il)
        {
            if (il.Length < AnchorIlBytes) return "G9104 形态漂移：方法体短于锚点长度";
            if (il[0] != 0x73) return "G9104 形态漂移：首条不是 newobj";
            if (il[5] != 0x0A) return "G9104 形态漂移：newobj 之后不是 stloc.0";
            if (il[6] != 0x28 || il[11] != 0x6F) return "G9104 形态漂移：取选中物不是 call+callvirt";
            if (il[16] != 0x39) return "G9104 形态漂移：选中物空判不是 brfalse";
            if (il[0xE1] != 0x02 || il[0xE2] != 0x28) return "G9104 形态漂移：CanHitTarget 前不是 ldarg.0+call";
            if (il[AnchorIlBytes - 1] != 0x2A) return "G9104 形态漂移：末条不是 ret";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            return CheckRefs(host, owner, member, expected, tag, 0);
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag, byte onlyOpcode)
        {
            int n = CountRefs(host, owner, member, onlyOpcode);
            if (n == expected) return null;
            return "G9104 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。
        
        /// 用 Module.ResolveMember 解析 token 再比名字与声明类型，不比裸 token 数值（跨表编号空间不同）。</summary>
        private static int CountRefs(MethodBase host, Type owner, string member, byte onlyOpcode)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            if (onlyOpcode != 0 && ins.OpCode != onlyOpcode) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
            if (m == null || m.Name != member) continue;
            Type dt = m.DeclaringType;
            if (dt == null) continue;
            if (dt == owner || (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner)) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9104", e); return null; }
        }
    }
}
