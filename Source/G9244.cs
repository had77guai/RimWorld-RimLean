// ============================================================================
// G9244 · 床位检视文本的整串记忆


//   频率/簇   : ON_DEMAND / VC-RH-BUILDING_ZONE_INSPECT_STRING
//



//   签名 blob 20 00 0E ⇒ HASTHIS · 0 参数 · ELEMENT_TYPE_STRING



//     ThingWithComps::GetInspectString ×1 · StringBuilder::Append ×3 · StringBuilder::ToString ×1
//     def ×3 · building ×3 · bed_humanlike ×1 · bed_DisplayOwnerType ×1 · bed_DisplayOwnersInInspectString ×1
//     Thing::get_Faction ×1 · Faction::get_OfPlayer ×1 · Building_Bed::get_ForOwnerType ×2
//     Building_Bed::get_Medical ×1 · Thing::get_Spawned ×1 · Building_Bed::get_PlayerCanSeeOwners ×1
//     Building_Bed::get_OwnersForReading ×8 · <Owner 列表>::get_Count ×4 · <Owner 列表>::get_Item ×4
//     Entity::get_Label ×1 · Entity::get_LabelShort ×1 · Translator::Translate ×11
//     TaggedString::op_Implicit ×9 · TaggedString::op_Addition ×7 · GenText::AppendInNewLine ×10
//     DefaultInterpolatedStringHandler::.ctor/AppendLiteral/ToStringAndClear 各 ×1
//     RegionAndRoomQuery::GetRoom ×1 · Room::GetStat ×1 · StatDefOf.InfectionChanceFactor ×1
//     GenText::ToStringPercent ×1 · Thing::get_AmbientTemperature ×1
//     GenTemperature::SafeTemperatureRange ×1 · FloatRange::IncludesEpsilon ×1
//     ColoredText::Colorize ×1 · ChildcareUtility::CanSuckle ×1 · Object::ToString ×1 · Log::Error ×1
//   可访问性实读：get_ForOwnerType/get_Medical/get_OwnersForReading/get_Spawned/get_Faction/

//
// ── 成本本体（按实测 IL 记录）──────────────────────────────────────────────────
//   每次调用都新建一个 StringBuilder，先拼父类文本，再做 11 次 Translator::Translate、

//   1 组插值处理器，最后 ToString() 交出整串。这些全是分配 + 字典查找，重复请求同一张床
//   且状态未变时整段可省。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 记忆 / Postfix 只读记录（两段都只读宿主、不写任何业务态）：
//     ① Prefix 先把父类文本取出来（base 段），再用「方法体真正读过的可变态」算一个 64 位指纹；
//     ② 指纹命中 (实例, 指纹) 记忆 ⇒ 直接交出上次的整串并返回 false，跳过整个方法体；
//     ③ 未命中 ⇒ 返回 true 让原版跑，Postfix 把 (指纹 → 整串) 记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<Building_Bed, CachedState>：按实例绑定、随 GC 回收，不泄漏。
//

//   实测 base 链：ThingWithComps::GetInspectString（65B/27 条）里调
//   Thing::GetInspectString（18B/6 条）与 ThingWithComps::InspectStringPartsFromComps（185B/70 条），
//   后者遍历 comps 并逐组件调它自己的 GetInspectString（开放多态集合）。要安全记忆 base 段，
//   键必须覆盖 comps 列表与每个组件各自的检视文本状态，而那正是这段成本的来源本身（鸡生蛋）。
//   故本模块把 base 文本并入整串指纹：命中路径仍调用 base 一次（与原版同量），
//   收益统计只计非 base 段；未命中路径会多付一次 base（原版还要再调一次），
//   这是为换取键完备性付的确定代价，不做「看起来省了其实会返回过期文本」的 base 缓存。

//   且落在已门控的单 Owner 分支），故不进键。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 指纹是把方法体读过的可变态逐个「原位重读」后折进哈希：同一个读取点用同一成员同一实参，
//     读到的值必然相同 ⇒ 指纹相同 ⇒ 方法体每个分支的取值都相同 ⇒ 输出串必然相同。
//   · 无法证明键完备的分支一律不记忆（见下「门」）：宁可少省，不给错串。
//   · 异常一律 return true 交还原版；影子校验每 32 次命中真跑一次原版并逐字比对，
//     不一致即当场作废该条记忆并计数（只暴露、不改行为：影子那次返回的是原版结果）。

//
// ── 门（不可证明键完备的分支一律不记忆）──────────────────────────────────────
//   ① Medical == true：该分支会读房间感染率系数（RegionAndRoomQuery::GetRoom →
//      Room::GetStat(InfectionChanceFactor) → GenText::ToStringPercent），房间状态没有廉价完备键；
//   ② Owner 列表恰好 1 人：该分支会读幼托可用性与温度区间（ChildcareUtility::CanSuckle、
//      GenTemperature::SafeTemperatureRange(owner)、FloatRange::IncludesEpsilon(bed 的环境温度)），
//      它们随幼童/地图温度变化而不体现在床位上。
//   两种情形返回 true、不写记忆，行为与不装模块逐字相同。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────

//   base 方法存在且仍是实例方法 / 私有 getter 存在且为实例属性 / codeSize / 异常处理块数 /
//   局部变量数 / 关键成员引用计数 / 方法体首尾字节形态 / Prefix·Postfix 签名。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9244", "床位检视文本的整串记忆", 1, HostGen.V17)]
    public static class G9244
    {
        public static ModuleState State;
        private const int Slot = 792;
        public const string ContractId = "G9244.Building_Bed.inspect-string-memo.v1";
        public const string ContractDescription =
            "承载 RimWorld.Building_Bed::GetInspectString@0x0600ABF6（实测 codeSize=756 / 223 条指令 / 实例方法 / 0 形参 / 返回 string）。\n"
            + "改什么：床位检视面板每次刷新都会重拼整串文本——每次 11 次翻译查表、10 次换行追加、7 次带标签文本相加、"
            + "9 次隐式转换、一组插值处理器，外加一个 StringBuilder 和最终 ToString 的分配。\n"
            + "怎么走：前缀先取父类文本，再用方法体真正读过的可变态算 64 位指纹；指纹命中就交出上次的整串并跳过整个方法体，"
            + "未命中则让原版跑、由后置补丁只读记账；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：指纹是把同一批读取点原位重读后折进来，键相同则方法体每条分支取值相同、输出必然相同；"
            + "无法证明键完备的分支（医学床的房间感染率、单人 Owner 的幼托与温度判定）一律不记忆，行为与不装逐字相同。\n"
            + "安全阀：方法体长度、异常块数、局部变量数、关键成员引用计数、首尾字节形态、私有成员极性、"
            + "base 方法形态任一条不符即不挂载；任何异常一律放行原版；每 32 次命中做一次影子校验，不一致即作废该条记忆。";

        
        private const int AnchorIlBytes = 756;
        private const int AnchorEhClauses = 0;
        private const int AnchorLocals = 9;
        private const int AnchorBaseCalls = 1;
        private const int AnchorOwnersCalls = 8;
        private const int AnchorOwnerCountCalls = 4;
        private const int AnchorOwnerItemCalls = 4;
        private const int AnchorTranslateCalls = 11;
        private const int AnchorSbAppendCalls = 3;
        private const int AnchorSbToStringCalls = 1;
        private const int AnchorBaseIlBytes = 65;
        // 影子校验频率：每 N 次命中真跑一次原版并比对（0 = 关闭）
        private const int ShadowEvery = 32;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static Func<ThingWithComps, string> baseInvoker;
        private static MethodInfo playerCanSeeOwnersGetter;
        private static bool resolved;

        private static long calls, hits, misses, stores, fallbacks;
        private static long gatedMedical, gatedSingleOwner, shadowChecks, shadowMismatches;
        private static int memoEpoch;

        // 防递归：即使 base 委托意外解析成虚调用，也不会再次进入本前缀。
        private static bool inBaseCall;

        // 未命中时把指纹交给 Postfix（主线程单线程执行，Gate.CanUse 已含线程判定）。
        private static bool hasPending;
        private static bool pendingShadow;
        private static Building_Bed pendingInstance;
        private static ulong pendingKey;

        private static readonly ConditionalWeakTable<Building_Bed, CachedState> Memo =
            new ConditionalWeakTable<Building_Bed, CachedState>();

        private sealed class CachedState
        {
            public bool Ready;
            public ulong Key;
            public string Result;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Building_Bed), "GetInspectString", Type.EmptyTypes);
                baseMethod = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", Type.EmptyTypes);
                playerCanSeeOwnersGetter = AccessTools.PropertyGetter(typeof(Building_Bed), "PlayerCanSeeOwners");
                if (baseMethod != null)
                    baseInvoker = (Func<ThingWithComps, string>)baseMethod.CreateDelegate(typeof(Func<ThingWithComps, string>));
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9244", e);
                targetMethod = null;
                baseMethod = null;
                baseInvoker = null;
                playerCanSeeOwnersGetter = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9244).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9244).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9244 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9244 原 Building_Bed::GetInspectString() 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.Building_Bed")
                return "G9244 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9244 锚点不是方法";
            if (mi.IsStatic)
                return "G9244 锚点应为实例方法（实测 mdStatic=False），须用 __instance 绑定，不得按静态方法绑定 __0";
            if (mi.ReturnType != typeof(string)) return "G9244 锚点返回类型异常（应为 string）";
            if (mi.GetParameters().Length != 0) return "G9244 锚点形参形态异常（应为 0 个形参）";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9244 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9244 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses) return "G9244 锚点异常处理块数=" + eh + "，要求" + AnchorEhClauses;

            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals) return "G9244 锚点局部变量数=" + locals + "，要求" + AnchorLocals;

            
            if (baseMethod == null) return "G9244 反射成员 ThingWithComps::GetInspectString 缺失";
            if (baseMethod.IsStatic) return "G9244 base 方法极性异常（应为实例方法）";
            if (baseMethod.ReturnType != typeof(string)) return "G9244 base 方法返回类型异常（应为 string）";
            if (baseInvoker == null) return "G9244 base 方法委托未建立";
            MethodBody baseBody = baseMethod.GetMethodBody();
            byte[] baseIl = baseBody == null ? null : baseBody.GetILAsByteArray();
            if (baseIl == null || baseIl.Length != AnchorBaseIlBytes)
                return "G9244 base 方法体长度=" + (baseIl == null ? -1 : baseIl.Length) + "，要求" + AnchorBaseIlBytes;

            // 私有属性 getter：极性必须仍是实例属性，否则键就少了一项。
            if (playerCanSeeOwnersGetter == null) return "G9244 反射成员 Building_Bed::get_PlayerCanSeeOwners 缺失";
            if (playerCanSeeOwnersGetter.IsStatic) return "G9244 PlayerCanSeeOwners 极性异常（应为实例属性）";
            if (playerCanSeeOwnersGetter.ReturnType != typeof(bool))
                return "G9244 PlayerCanSeeOwners 返回类型异常：" + playerCanSeeOwnersGetter.ReturnType.FullName;

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(ThingWithComps), "GetInspectString", AnchorBaseCalls, "ThingWithComps.GetInspectString")
                ?? CheckRefs(t, typeof(Building_Bed), "get_OwnersForReading", AnchorOwnersCalls, "Building_Bed.get_OwnersForReading")
                ?? CheckRefs(t, typeof(Translator), "Translate", AnchorTranslateCalls, "Translator.Translate")
                ?? CheckRefs(t, typeof(System.Text.StringBuilder), "Append", AnchorSbAppendCalls, "StringBuilder.Append")
                ?? CheckSbToString(t);
            if (refErr != null) return refErr;

            // Owner 列表的 Count / get_Item 必须成对（逐个 Owner 拼接是键的一部分，少一项即漏刷）。
            int countCalls = CountRefs(t, null, "get_Count", null);
            int itemCalls = CountRefs(t, null, "get_Item", null);
            if (countCalls != AnchorOwnerCountCalls || itemCalls != AnchorOwnerItemCalls)
                return "G9244 Owner 列表读取数漂移：Count=" + countCalls + "/" + AnchorOwnerCountCalls
                     + " Item=" + itemCalls + "/" + AnchorOwnerItemCalls;

            MethodInfo pre = typeof(G9244).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9244 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Building_Bed) || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9244 Prefix 形参形态异常（要求 Building_Bed __instance, ref string __result）";

            MethodInfo post = typeof(G9244).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9244 Postfix 方法签名异常";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 3 || qq[0].ParameterType != typeof(Building_Bed) || qq[1].ParameterType != typeof(string).MakeByRefType()
                || qq[2].Name != "__runOriginal" || qq[2].ParameterType != typeof(bool))
                return "G9244 Postfix 形参形态异常（要求 Building_Bed __instance, ref string __result, bool __runOriginal）";
            return null;
        }

        // 实测字节形态锚：只钉「结构位」，不钉具体 token。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9244 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x73) return "G9244 形态漂移：开头不是 newobj（StringBuilder 构造）";
            if (il[5] != 0x0A) return "G9244 形态漂移：构造结果不是 stloc.0";
            if (il[6] != 0x06 || il[7] != 0x02) return "G9244 形态漂移：不是 ldloc.0 + ldarg.0";
            if (il[8] != 0x28) return "G9244 形态漂移：父类文本不是 call（非虚）";
            if (il[13] != 0x6F) return "G9244 形态漂移：父类文本不是 callvirt Append";
            if (il[18] != 0x26) return "G9244 形态漂移：Append 结果未 pop";
            if (il[AnchorIlBytes - 6] != 0x6F) return "G9244 形态漂移：结尾不是 callvirt（ToString）";
            if (il[AnchorIlBytes - 1] != 0x2A) return "G9244 形态漂移：结尾不是 ret";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member, null);
            if (n == expected) return null;
            return "G9244 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        
        // 是 System.Object，不是 StringBuilder）⇒ 按 owner=StringBuilder 数恒为 0。改按「接收者」认定：只数前一条
        
        private static string CheckSbToString(MethodBase host)
        {
            byte[] il = IlBytes(host);
            if (il == null) return "G9244 锚点无效：方法体不可读";
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = host.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (host.IsGenericMethod) _methodArgs = host.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(host, null, out _body) || _body == null || _body.Instructions == null) return "G9244 锚点无效：方法体不可读";
            int n = 0;
            for (int _k = 1; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x6F) continue;
                if (_body.Instructions[_k - 1].OpCode != 0x06) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                if (_member != null && _member.Name == "ToString") n++;
            }
            if (n == AnchorSbToStringCalls) return null;
            return "G9244 锚点成员引用数漂移：sb.ToString(接收者 ldloc.0)=" + n + "，要求" + AnchorSbToStringCalls;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数；owner 与 ownerFullName 都为 null 时只按成员名计数。
        
        private static int CountRefs(MethodBase host, Type owner, string member, string ownerFullName)
        {
            if (host == null) return -1;
            byte[] il = IlBytes(host);
            if (il == null) return -1;
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = host.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (host.IsGenericMethod) _methodArgs = host.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(host, null, out _body) || _body == null || _body.Instructions == null) return -1;
            int n = 0;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F && _ins.OpCode != 0x73 && _ins.OpCode != 0x7B && _ins.OpCode != 0x7C
                    && _ins.OpCode != 0x7D && _ins.OpCode != 0x7E && _ins.OpCode != 0x7F && _ins.OpCode != 0x80) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MemberInfo m = _member;
                if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (owner != null)
                {
                    if (dt == owner) { n++; continue; }
                    if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
                    continue;
                }
                if (ownerFullName == null) { n++; continue; }
                string full = dt.IsGenericType ? dt.GetGenericTypeDefinition().FullName : dt.FullName;
                if (full == ownerFullName) n++;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9244", e); return null; }
        }

        // 实测 mdStatic=False ⇒ 实例方法，用 __instance 绑定（绝不用 __0）。
        private static bool Prefix(Building_Bed __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            hasPending = false;
            pendingShadow = false;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 门①：医学床分支会读房间感染率系数，房间状态无廉价完备键 ⇒ 不记忆。
                if (__instance.Medical) { gatedMedical++; if (meter) ModuleProbe.Miss(Slot); return true; }

                var owners = __instance.OwnersForReading;
                int ownerCount = owners == null ? 0 : owners.Count;
                // 门②：单人 Owner 分支会读幼托可用性与温度区间 ⇒ 不记忆。
                if (ownerCount == 1) { gatedSingleOwner++; if (meter) ModuleProbe.Miss(Slot); return true; }

                string baseText = BaseInspect(__instance);
                ulong key = Fingerprint(__instance, baseText, ownerCount);

                CachedState st;
                if (Memo.TryGetValue(__instance, out st) && st.Ready && st.Key == key)
                {
                    hits++;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        // 影子校验：真跑一次原版，Postfix 逐字比对；本次返回的仍是原版结果。
                        pendingInstance = __instance;
                        pendingKey = key;
                        pendingShadow = true;
                        hasPending = true;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    __result = st.Result;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingInstance = __instance;
                pendingKey = key;
                hasPending = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9244", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 只读记账：不写 __result、不写宿主状态。
        private static void Postfix(Building_Bed __instance, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!hasPending) return;
            hasPending = false;
            try
            {
                if (__instance == null || !ReferenceEquals(pendingInstance, __instance)) return;

                if (pendingShadow)
                {
                    pendingShadow = false;
                    shadowChecks++;
                    CachedState st;
                    if (Memo.TryGetValue(__instance, out st) && st.Ready && st.Key == pendingKey
                        && !string.Equals(st.Result, __result, StringComparison.Ordinal))
                    {
                        // 键相同却串不同 ⇒ 键不完备，当场作废该条记忆（只暴露、不改行为）。
                        st.Ready = false;
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result == null) return;
                CachedState entry = Memo.GetOrCreateValue(__instance);
                entry.Key = pendingKey;
                entry.Result = __result;
                entry.Ready = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9244", e);
                fallbacks++;
            }
        }

        private static string BaseInspect(Building_Bed bed)
        {
            if (inBaseCall) return string.Empty;
            inBaseCall = true;
            try { return baseInvoker((ThingWithComps)bed) ?? string.Empty; }
            finally { inBaseCall = false; }
        }

        private static bool PlayerCanSeeOwners(Building_Bed bed)
        {
            object v = playerCanSeeOwnersGetter.Invoke(bed, null);
            return v is bool && (bool)v;
        }

        /// <summary>64 位指纹：把方法体读过的可变态逐个原位重读后折进来（FNV-1a）。</summary>
        private static ulong Fingerprint(Building_Bed bed, string baseText, int ownerCount)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, memoEpoch);
            h = Mix(h, baseText);
            object lang = LanguageDatabase.activeLanguage;
            h = Mix(h, lang == null ? 0 : RuntimeHelpers.GetHashCode(lang));
            h = Mix(h, (int)bed.ForOwnerType);
            h = Mix(h, bed.Spawned ? 1 : 0);
            h = Mix(h, PlayerCanSeeOwners(bed) ? 1 : 0);
            
            // 故这里用 ReferenceEquals 逐字复现原判据，而不是经实例访问静态成员。
            h = Mix(h, bed.Faction != null && ReferenceEquals(bed.Faction, Faction.OfPlayer) ? 1 : 0);
            h = Mix(h, ownerCount);
            var owners = bed.OwnersForReading;
            for (int i = 0; i < ownerCount; i++)
            {
                var p = owners[i];
                if (p == null) { h = Mix(h, 0); continue; }
                h = Mix(h, p.ThingID);
                h = Mix(h, p.Label);
                h = Mix(h, p.LabelShort);
            }
            return h;
        }

        private static ulong Mix(ulong h, int v)
        {
            h ^= (ulong)(uint)v;
            return h * 1099511628211UL;
        }

        private static ulong Mix(ulong h, string s)
        {
            if (s == null) return Mix(h, -1);
            h = Mix(h, s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                h ^= s[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        public static void Clear()
        {
            calls = hits = misses = stores = fallbacks = 0;
            gatedMedical = gatedSingleOwner = shadowChecks = shadowMismatches = 0;
            hasPending = false;
            pendingShadow = false;
            pendingInstance = null;
            pendingKey = 0UL;
            inBaseCall = false;
            memoEpoch++;   // 旧记忆整体作废（键含 epoch）
        }

        public static string Report()
        {
            return "G9244 进入=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores
                 + "｜医学床跳过=" + gatedMedical + "｜单Owner跳过=" + gatedSingleOwner
                 + "｜影子校验=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                 + "｜异常回落=" + fallbacks;
        }
    }
}
