// ============================================================================
// G9135 · 商队检视文本的整串记忆


//   频率/分类 : HOT_FRAME / VC-RH-BUILDING_ZONE_INSPECT_STRING

//




//   局部变量 15 个 · 异常处理块 0 个 · 指令 472 条（按操作码表走完 consumed==codeSize，
//   守恒自校准通过，不据未校准的读数下结论）
//   成员引用计数（实测，按解析后的名字计数）：
//     Translator/TranslatorFormattedStringExtensions::Translate ×19 · StringBuilder::Append ×27
//     StringBuilder::AppendLine ×12 · StringBuilder::.ctor ×1 · String::Concat（op_Addition）×6
//     TaggedString::op_Implicit ×27 · TypeSpec（ThingOwner<Pawn>）::get_Item ×7 · Caravan::pawns ×8
//     WorldObject::GetInspectString（base）×1 · NamedArgument::op_Implicit ×6
//   可访问性实读：Caravan.pawns/pather/beds/needs/carryTracker = public 字段；
//     Caravan.get_AllOwnersDowned / AllOwnersHaveMentalBreak / ImmobilizedByMass / Shuttle、
//     Caravan_PathFollower.get_Moving / MovingNow / ArrivalAction、
//     Caravan_BedsTracker.GetUsedBedCount / GetInBedForMedicalReasonsInspectStringLine、

//     CaravanVisitUtility.SettlementVisitedNow、CaravanArrivalTimeEstimator.EstimatedTicksToArrive(Caravan,bool)、
//     Building_PassengerShuttle.get_FuelLevel / get_MaxFuelLevel = public 方法。
//
// ── 成本本体（按当前版本 IL 统计）──────────────────────────────────────────────────────
//   每次调用都新建一个 StringBuilder，先接父类文本，再遍历一次 pawns（每只重复取
//   pawns[i] 六到七次）分六类计数，随后做 19 次 Translate、39 次 StringBuilder 追加。

//   这些全是字典查找 + 格式化 + 分配，同一商队在同一状态下被重复请求时整段可省。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────────
//   Prefix 比对 / Postfix 只读记录（两段都只读宿主、不写任何业务态）：
//     ① Prefix 先把方法体真正读过的每一个可变态「原位重读」一遍，与上次的键逐项精确比对
//        （不是只比 64 位哈希：字符串按逐字序数比较，数值/布尔逐项相等）；
//     ② 全项相同 ⇒ 直接交出上次的整串并返回 false，跳过整个方法体；
//     ③ 任一项不同 ⇒ 返回 true 让原版跑，Postfix 把这一轮的键与结果记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<Caravan, CachedState>：按实例绑定、随 GC 回收，不泄漏。
//   base 段用 System.Reflection.Emit 动态方法做**非虚** call（与 base.GetInspectString() 同语义），
//   避免经反射调用虚方法时回落成本 override 造成无限递归或空键。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────────
//   · 键是把方法体读过的可变态逐个原位重读后**精确比对**：同一读取点用同一成员同一实参，
//     读到的值必然相同 ⇒ 键相同 ⇒ 方法体每个分支的取值都相同 ⇒ 输出串必然相同。
//   · 命中路径仍逐个调用这些成员，故方法体原有的对外副作用（懒初始化、内部缓存）照常发生。
//   · 异常一律 return true 交还原版；若键读取期间发现重入（keyFault），本次不记忆。
//   · 影子校验：每 64 次命中真跑一次原版并逐字比对，不一致即当场作废该条记忆并计数
//     （那次返回的是原版结果，只暴露、不改行为）。

//
// ── 失配退避（只影响性能，不影响正确性）──────────────────────────────────────────
//   EstimatedTicksToArrive 等量在移动中每 tick 都变 ⇒ 连续未命中时按 missStreak 跳过若干次
//   尝试（上限 8），避免「算一遍键 + 再跑一遍原版」的双付。跳过期间一律跑原版；
//   退避结束后若键仍与上次相同，照样命中（键是完备的，隔多久都成立）。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────────

//   base 方法存在且为实例方法、非虚调用委托已建立 / codeSize / 局部变量数 / 异常块数 /
//   max_stack / 首尾字节形态 / 关键成员引用计数 / 依赖字段极性 / Prefix·Postfix 签名。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
//
















//















//















//










































//


















//













//













//
// ============================================================================
using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9135", "商队检视文本整串记忆", 2, HostGen.V17)]
    public static class G9135
    {
        public static ModuleState State;
        // ★ 探针：Slot = 模块清单行号（587）；打点见 Prefix（Entered=入口 / Fallback=未启用回落原版 / Hit=命中跳过原方法 / Miss=尝试未命中走原版；异常 catch 路径不计）。
        private const int Slot = 584;
        public const string ContractId = "G9135.Caravan.inspect-string-memo.v1";
        public const string ContractDescription =
            "承载 RimWorld.Planet.Caravan::GetInspectString@0x0600E1DF（当前版本 codeSize=1405 / 472 条指令 / 实例方法 / 0 形参 / 返回 string）。\n"
            + "改什么：选中商队的检视面板每帧重拼整串文本——每次 19 次翻译查表、39 次缓冲追加、27 次带标签文本隐式转换、"
            + "6 次带标签文本相加、一遍 pawns 分类遍历，外加一个字符串缓冲与最终取串的分配。\n"
            + "怎么走：前缀把方法体真正读过的可变态逐个原位重读、与上次的键逐项精确比对（字符串逐字序数比较，数值/布尔逐项相等）；"
            + "全同就交出上次的整串并跳过整个方法体，不同则让原版跑、由后置补丁只读记录；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：键相同则方法体每条分支取值相同、输出必然相同；命中路径仍逐个调用这些成员，原有副作用照常发生；"
            + "重入或异常一律不记忆并交还原版；每 64 次命中做一次影子校验，不一致即作废该条记忆。\n"
            + "安全阀：方法体长度、局部变量数、异常块数、栈深、首尾字节形态、关键成员引用计数、依赖字段极性、"
            + "base 方法形态与委托任一条不符即不挂载；连续未命中时退避，避免双付。";

        
        private const int AnchorIlBytes = 1405;
        private const int AnchorLocals = 15;
        private const int AnchorMaxStack = 5;
        private const int AnchorEhClauses = 0;
        private const int AnchorPawnsFieldLoads = 8;
        private const int AnchorTranslateCalls = 19;
        private const int AnchorSbAppendCalls = 27;
        private const int AnchorSbAppendLineCalls = 12;
        private const int AnchorBaseCalls = 1;
        private const int BackoffCap = 8;
        private const int ShadowEvery = 64;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static Func<Caravan, string> baseInvoker;
        private static bool resolved;
        private static string resolveFault;

        // 静态初始化器里只建弱表：不读 Find.* / DefDatabase / Current.Game（Lazy 铁律）。
        private static readonly ConditionalWeakTable<Caravan, CachedState> Memo =
            new ConditionalWeakTable<Caravan, CachedState>();

        private static long calls, hits, misses, stores, fallbacks, skipped, shadowChecks, shadowMismatches;
        private static long callCounter, skipUntilCall;
        private static int missStreak;
        private static int memoEpoch;

        // 防递归：base 非虚调用若意外再进入本前缀，置 keyFault 并放弃本次记忆（绝不用空串当键）。
        private static bool inBaseCall;
        private static bool keyFault;

        // 未命中时把本轮的键交给 Postfix（主线程单线程执行，Gate.CanUse 已含线程判定）。
        private static bool hasPending;
        private static bool pendingShadow;
        private static Caravan pendingInstance;
        private static CachedState pendingEntry;

        /// <summary>一次记忆的全部键分量 + 结果。字符串分量按序数（Ordinal）精确比较，不做哈希近似。</summary>
        private sealed class CachedState
        {
            // 显式 public 无参构造：弱表取默认值时走 Activator，隐式构造的可见性随嵌套类，不能赌。
            public CachedState() { }

            public bool Ready;
            public int Epoch;
            public string Result;

            public string BaseText;
            public object Language;
            public bool DevMode;
            public bool BiotechActive;
            public bool OdysseyActive;

            public int PawnCount;
            public int Colonists;
            public int Animals;
            public int Prisoners;
            public int Mechs;
            public int Downed;
            public int Mental;
            public string PawnSingular;
            public string PawnsPlural;

            public bool Moving;
            public bool MovingNow;
            public string ArrivalReport;
            public string VisitedLabel;
            public int TicksToArrive;

            public bool AllOwnersDowned;
            public bool AllOwnersHaveMentalBreak;
            public bool ImmobilizedByMass;
            public string OutOfFoodText;

            public int UsedBedCount;
            public string BedMedicalLine;
            public string CarryLine;

            public bool HasShuttle;
            public float FuelLevel;
            public float MaxFuelLevel;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Caravan), "GetInspectString", Type.EmptyTypes);
                baseMethod = AccessTools.Method(typeof(WorldObject), "GetInspectString", Type.EmptyTypes);
                if (targetMethod == null) { resolveFault = "Caravan::GetInspectString 未解析到"; return; }
                if (baseMethod == null) { resolveFault = "WorldObject::GetInspectString 未解析到"; return; }
                baseInvoker = BuildBaseInvoker(baseMethod);
                if (baseInvoker == null) resolveFault = "base 非虚调用委托未建立";
            }
            catch (Exception e)
            {
                targetMethod = null;
                baseMethod = null;
                baseInvoker = null;
                resolveFault = "解析异常 " + e.GetType().Name;
            }
        }

        /// <summary>用动态方法发一条非虚 call，语义等于宿主里的 base.GetInspectString()。
        /// 经 MethodInfo.Invoke 调虚方法会回落成本 override（无限递归或空键），故不用它。</summary>
        private static Func<Caravan, string> BuildBaseInvoker(MethodInfo baseMethod)
        {
            try
            {
                DynamicMethod dm = new DynamicMethod(
                    "RimLean_G9135_BaseInspectString",
                    typeof(string),
                    new Type[] { typeof(Caravan) },
                    typeof(Caravan).Module,
                    true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, baseMethod);   // 非虚 call：直达 WorldObject 的实现
                il.Emit(OpCodes.Ret);
                return (Func<Caravan, string>)dm.CreateDelegate(typeof(Func<Caravan, string>));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9135", e);
                return null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 本模块经 Install(Harmony) 手动挂载，故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9135).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9135).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9135 仅支持 RimWorld 1.7（HostGen.V17），当前=" + Gate.HostGenerationName;
            Resolve();

            if (targetMethod == null)
                return "G9135 目标方法缺失：" + (resolveFault == null ? "Caravan::GetInspectString 解析失败" : resolveFault);
            if (targetMethod.DeclaringType != typeof(Caravan))
                return "G9135 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9135 锚点应为实例方法（当前版本 mdStatic=False），须用 __instance 绑定，不得按静态方法绑 __0";
            if (targetMethod.ReturnType != typeof(string) || targetMethod.GetParameters().Length != 0)
                return "G9135 锚点签名异常（要求 0 形参、返回 string）";

            if (baseMethod == null || baseInvoker == null)
                return "G9135 base 调用链未建立：" + (resolveFault == null ? "WorldObject::GetInspectString" : resolveFault);
            if (baseMethod.IsStatic || baseMethod.ReturnType != typeof(string))
                return "G9135 base 方法形态异常（应为实例方法且返回 string）";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9135 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9135 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求 " + AnchorIlBytes;
            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses)
                return "G9135 锚点异常处理块数=" + eh + "，要求 " + AnchorEhClauses;
            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals)
                return "G9135 锚点局部变量数=" + locals + "，要求 " + AnchorLocals;
            if (body.MaxStackSize != AnchorMaxStack)
                return "G9135 锚点 max_stack=" + body.MaxStackSize + "，要求 " + AnchorMaxStack;

            string shape = CheckShape(il);
            if (shape != null) return shape;

            int pawnLoads = CountRefs(typeof(Caravan), "pawns");
            if (pawnLoads != AnchorPawnsFieldLoads)
                return "G9135 锚点成员引用数漂移：Caravan.pawns=" + pawnLoads + "，要求 " + AnchorPawnsFieldLoads;
            int translate = CountRefs(null, "Translate");
            if (translate != AnchorTranslateCalls)
                return "G9135 锚点成员引用数漂移：Translate=" + translate + "，要求 " + AnchorTranslateCalls;
            int append = CountRefs(typeof(System.Text.StringBuilder), "Append");
            if (append != AnchorSbAppendCalls)
                return "G9135 锚点成员引用数漂移：StringBuilder.Append=" + append + "，要求 " + AnchorSbAppendCalls;
            int appendLine = CountRefs(typeof(System.Text.StringBuilder), "AppendLine");
            if (appendLine != AnchorSbAppendLineCalls)
                return "G9135 锚点成员引用数漂移：StringBuilder.AppendLine=" + appendLine + "，要求 " + AnchorSbAppendLineCalls;
            int baseCalls = CountRefs(typeof(WorldObject), "GetInspectString");
            if (baseCalls != AnchorBaseCalls)
                return "G9135 锚点成员引用数漂移：base GetInspectString=" + baseCalls + "，要求 " + AnchorBaseCalls;

            // 依赖成员：非空 + 极性正确（静态/实例逐项核，不按名字假定）。
            FieldInfo pawnsField = AccessTools.Field(typeof(Caravan), "pawns");
            if (pawnsField == null || pawnsField.IsStatic)
                return "G9135 反射成员 Caravan.pawns 缺失或极性异常（应为实例字段）";
            FieldInfo patherField = AccessTools.Field(typeof(Caravan), "pather");
            if (patherField == null || patherField.IsStatic)
                return "G9135 反射成员 Caravan.pather 缺失或极性异常（应为实例字段）";
            FieldInfo needsField = AccessTools.Field(typeof(Caravan), "needs");
            if (needsField == null || needsField.IsStatic)
                return "G9135 反射成员 Caravan.needs 缺失或极性异常（应为实例字段）";
            FieldInfo bedsField = AccessTools.Field(typeof(Caravan), "beds");
            if (bedsField == null || bedsField.IsStatic)
                return "G9135 反射成员 Caravan.beds 缺失或极性异常（应为实例字段）";
            FieldInfo carryField = AccessTools.Field(typeof(Caravan), "carryTracker");
            if (carryField == null || carryField.IsStatic)
                return "G9135 反射成员 Caravan.carryTracker 缺失或极性异常（应为实例字段）";
            FieldInfo langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (langField == null || !langField.IsStatic)
                return "G9135 反射成员 LanguageDatabase.activeLanguage 缺失或极性异常（应为静态字段）";

            MethodInfo pre = typeof(G9135).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9135 Prefix 方法签名异常（应返回 bool）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Caravan) || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9135 Prefix 形参形态异常（要求 Caravan __instance, ref string __result）";

            MethodInfo post = typeof(G9135).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9135 Postfix 方法签名异常（应返回 void）";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 2 || qq[0].ParameterType != typeof(Caravan) || qq[1].ParameterType != typeof(string).MakeByRefType())
                return "G9135 Postfix 形参形态异常（要求 Caravan __instance, ref string __result）";
            return null;
        }

        // 字节形态锚：只钉「结构位」，不钉具体 token 数值。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9135 形态漂移：方法体长度不是 " + AnchorIlBytes;
            if (il[0] != 0x73) return "G9135 形态漂移：首条不是 newobj（字符串缓冲构造）";
            if (il[5] != 0x0A || il[6] != 0x06 || il[7] != 0x02)
                return "G9135 形态漂移：开头不是 stloc.0 + ldloc.0 + ldarg.0";
            if (il[8] != 0x28) return "G9135 形态漂移：父类文本不是 call（非虚）";
            MethodBase baseCalled = null;
            try
            {
                IlBody decodedShape;
                if (targetMethod != null && SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decodedShape) && decodedShape != null && decodedShape.Instructions != null)
                {
                    Type[] shapeTypeArgs = null;
                    if (targetMethod.DeclaringType != null && targetMethod.DeclaringType.IsGenericType) shapeTypeArgs = targetMethod.DeclaringType.GetGenericArguments();
                    Type[] shapeMethodArgs = null;
                    MethodInfo shapeGmi = targetMethod as MethodInfo;
                    if (shapeGmi != null && shapeGmi.IsGenericMethod) shapeMethodArgs = shapeGmi.GetGenericArguments();
                    if ((shapeTypeArgs == null || shapeTypeArgs.Length == 0) && (shapeMethodArgs == null || shapeMethodArgs.Length == 0))
                    {
                        shapeTypeArgs = new Type[] { typeof(object) };
                        shapeMethodArgs = new Type[] { typeof(object) };
                    }
                    for (int si = 0; si < decodedShape.Instructions.Length; si++)
                    {
                        IlInstruction sins = decodedShape.Instructions[si];
                        if (sins.OperandOffset != 9 || sins.Class != IlOperandClass.Token) continue;
                        MemberInfo smember; string serror;
                        if (SafeIlReader.TryResolveToken(decodedShape, sins, shapeTypeArgs, shapeMethodArgs, out smember, out serror))
                            baseCalled = smember as MethodBase;
                        break;
                    }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9135", e); baseCalled = null; }
            if (baseCalled == null || baseCalled.Name != baseMethod.Name || baseCalled.DeclaringType != baseMethod.DeclaringType)
                return "G9135 形态漂移：偏移 8 的 call 不再是 WorldObject::GetInspectString";
            if (il[13] != 0x6F || il[18] != 0x26)
                return "G9135 形态漂移：父类文本不是 callvirt Append + pop";
            if (il[il.Length - 6] != 0x6F || il[il.Length - 1] != 0x2A)
                return "G9135 形态漂移：结尾不是 callvirt（取串）+ ret";
            return null;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数；owner 为 null 时只按成员名计数。
        
        private static int CountRefs(Type owner, string member)
    {
        if (targetMethod == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (targetMethod.DeclaringType != null && targetMethod.DeclaringType.IsGenericType) typeArgs = targetMethod.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = targetMethod as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        // 方法规格 token 的具体实例化已编码在签名内；宿主无泛型上下文时用占位实参满足安全解析守卫，按名/声明类型计数与旧 ResolveMember(null) 口径一致。
        if ((typeArgs == null || typeArgs.Length == 0) && (methodArgs == null || methodArgs.Length == 0))
        {
            typeArgs = new Type[] { typeof(object) };
            methodArgs = new Type[] { typeof(object) };
        }
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7E && ins.OpCode != 0x80) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
if (m == null || m.Name != member) continue;
                if (owner == null) { n++; continue; }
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
            catch (Exception e) { Probe.ReportException(Slot, "G9135", e); return null; }
        }

        // 宿主方法是实例方法，用 __instance 绑定（不用 __0）。
        private static bool Prefix(Caravan __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            // 先清挂起标记：上一次原版抛异常时 Postfix 不会跑，标记会留到本轮，绝不能让陈旧的键配上新结果。
            hasPending = false;
            try
            {
                if (__instance == null || baseInvoker == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                callCounter++;
                if (callCounter < skipUntilCall) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }

                CachedState st;
                if (!Memo.TryGetValue(__instance, out st))
                {
                    st = Memo.GetOrCreateValue(__instance);
                    st.Epoch = -1;
                }
                bool same = st.Ready && st.Epoch == memoEpoch;
                st.Ready = false;   // 先失效：本轮任何一步抛异常都不会留下「旧键配新结果」

                string baseText = BaseInspect(__instance);
                if (keyFault) { keyFault = false; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                same &= Eq(ref st.BaseText, baseText);
                same &= EqRef(ref st.Language, LanguageDatabase.activeLanguage);
                same &= Eq(ref st.DevMode, Prefs.DevMode);
                same &= Eq(ref st.BiotechActive, ModsConfig.BiotechActive);
                same &= Eq(ref st.OdysseyActive, ModsConfig.OdysseyActive);

                // ── pawns 分类：与原版循环同一判据、同一取值点（每只同类只算一次，不增索引）──
                var owner = __instance.pawns;
                int count = owner.Count;
                int colonists = 0, animals = 0, prisoners = 0, mechs = 0, downed = 0, mental = 0;
                for (int i = 0; i < count; i++)
                {
                    Pawn p = owner[i];
                    if (p.IsColonist) colonists++;
                    else if (p.RaceProps.Animal) animals++;
                    else if (p.IsPrisoner) prisoners++;
                    else if (p.RaceProps.IsMechanoid) mechs++;
                    if (p.Downed && !p.ageTracker.CurLifeStage.alwaysDowned) downed++;
                    if (p.InMentalState) mental++;   // 原版签名 20 00 02 ⇒ bool，不是 MentalState 对象
                }
                same &= Eq(ref st.PawnCount, count);
                same &= Eq(ref st.Colonists, colonists);
                same &= Eq(ref st.Animals, animals);
                same &= Eq(ref st.Prisoners, prisoners);
                same &= Eq(ref st.Mechs, mechs);
                same &= Eq(ref st.Downed, downed);
                same &= Eq(ref st.Mental, mental);

                var player = Faction.OfPlayer;
                same &= Eq(ref st.PawnSingular, player.def.pawnSingular);
                same &= Eq(ref st.PawnsPlural, player.def.pawnsPlural);

                var pather = __instance.pather;
                bool moving = pather.Moving;
                bool movingNow = pather.MovingNow;
                same &= Eq(ref st.Moving, moving);
                same &= Eq(ref st.MovingNow, movingNow);
                if (moving)
                {
                    var arrival = pather.ArrivalAction;
                    same &= Eq(ref st.ArrivalReport, arrival == null ? null : arrival.ReportString);
                    same &= Eq(ref st.TicksToArrive, CaravanArrivalTimeEstimator.EstimatedTicksToArrive(__instance, true));
                }
                else
                {
                    var visited = CaravanVisitUtility.SettlementVisitedNow(__instance);
                    same &= Eq(ref st.VisitedLabel, visited == null ? null : visited.Label);
                }

                same &= Eq(ref st.AllOwnersDowned, __instance.AllOwnersDowned);
                same &= Eq(ref st.AllOwnersHaveMentalBreak, __instance.AllOwnersHaveMentalBreak);
                same &= Eq(ref st.ImmobilizedByMass, __instance.ImmobilizedByMass);

                string outOfFood;
                __instance.needs.AnyPawnOutOfFood(out outOfFood);
                same &= Eq(ref st.OutOfFoodText, outOfFood);

                if (movingNow)
                {
                    same &= Eq(ref st.CarryLine, __instance.carryTracker.GetInspectStringLine());
                }
                else
                {
                    same &= Eq(ref st.UsedBedCount, __instance.beds.GetUsedBedCount());
                }
                same &= Eq(ref st.BedMedicalLine, __instance.beds.GetInBedForMedicalReasonsInspectStringLine());

                if (ModsConfig.OdysseyActive)
                {
                    var shuttle = __instance.Shuttle;
                    same &= Eq(ref st.HasShuttle, shuttle != null);
                    if (shuttle != null)
                    {
                        same &= Eq(ref st.FuelLevel, shuttle.FuelLevel);
                        same &= Eq(ref st.MaxFuelLevel, shuttle.MaxFuelLevel);
                    }
                }

                if (same)
                {
                    hits++;
                    missStreak = 0;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        // 影子校验：真跑一次原版，Postfix 逐字比对；本次返回的仍是原版结果。
                        pendingInstance = __instance;
                        pendingEntry = st;
                        pendingShadow = true;
                        hasPending = true;
                        st.Ready = true;   // 命中已成立：影子跑完仍要留着这条记忆做逐字比对与后续命中
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    st.Ready = true;
                    __result = st.Result;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingInstance = __instance;
                pendingEntry = st;
                pendingShadow = false;
                hasPending = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (missStreak < BackoffCap) missStreak++;
                skipUntilCall = callCounter + missStreak;
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9135", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 只读记账：不写 __result、不写宿主状态。
        private static void Postfix(Caravan __instance, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!hasPending) return;
            hasPending = false;
            try
            {
                CachedState st = pendingEntry;
                pendingEntry = null;
                if (st == null || __instance == null || !ReferenceEquals(pendingInstance, __instance)) return;
                pendingInstance = null;

                if (pendingShadow)
                {
                    pendingShadow = false;
                    shadowChecks++;
                    if (st.Ready && !string.Equals(st.Result, __result, StringComparison.Ordinal))
                    {
                        // 键相同却串不同 ⇒ 键不完备：当场作废该条记忆（只暴露、不改行为）。
                        st.Ready = false;
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result == null) return;
                st.Result = __result;
                st.Epoch = memoEpoch;
                st.Ready = true;
                stores++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9135", e);
                fallbacks++;
            }
        }

        private static string BaseInspect(Caravan c)
        {
            if (inBaseCall) { keyFault = true; return string.Empty; }
            inBaseCall = true;
            try { return baseInvoker(c) ?? string.Empty; }
            finally { inBaseCall = false; }
        }

        private static bool Eq(ref string slot, string now)
        {
            bool same = string.Equals(slot, now, StringComparison.Ordinal);
            slot = now;
            return same;
        }

        private static bool Eq(ref int slot, int now)
        {
            bool same = slot == now;
            slot = now;
            return same;
        }

        private static bool Eq(ref bool slot, bool now)
        {
            bool same = slot == now;
            slot = now;
            return same;
        }

        private static bool Eq(ref float slot, float now)
        {
            bool same = slot.Equals(now);
            slot = now;
            return same;
        }

        private static bool EqRef(ref object slot, object now)
        {
            bool same = ReferenceEquals(slot, now);
            slot = now;
            return same;
        }

        public static void Clear()
        {
            calls = hits = misses = stores = fallbacks = skipped = 0;
            shadowChecks = shadowMismatches = 0;
            callCounter = 0;
            skipUntilCall = 0;
            missStreak = 0;
            hasPending = false;
            pendingShadow = false;
            pendingInstance = null;
            pendingEntry = null;
            inBaseCall = false;
            keyFault = false;
            memoEpoch++;   // 旧记忆整体作废（键含 epoch）
            if (State != null) { State.Hits = 0; State.Misses = 0; }
        }

        public static string Report()
        {
            if (State != null) { State.Hits = hits; State.Misses = misses; }
            return "G9135 进入=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores
                 + "｜退避跳过=" + skipped + "｜影子校验=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                 + "｜异常回落=" + fallbacks;
        }
    }
}
