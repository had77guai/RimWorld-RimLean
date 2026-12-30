// ============================================================================
// G9256 · 实体容纳检视串记忆化
//   原批 Batch_10 [058/170] · 簇 VC-RH-COMP_ACTIVITY_INSPECT_STRING · 频率 ON_DEMAND
//   ExactKey: Assembly-CSharp::RimWorld.CompEntityHolder::

//   Tier: S2（中等耦合型） · 模块 ID: G9256
//
















//     ThingComp::CompInspectStringExtra(call) x1 · StatExtension::GetStatValue x1
//     Thing::get_Spawned x1 · RegionAndRoomQuery::IsOutside x1 · ::GetRoom x1
//     StatWorker_ContainmentStrength::AnyDoorForcedOpen x1 · Def::get_LabelCap x1
//     GenText::NullOrEmpty x1 · Translator::Translate x2 · String::Concat x4


//   基类 Verse.ThingComp::CompInspectStringExtra 的方法体恒 return null；

//
// ---- 二、成本本体与改法 ----------------------------------------------------------
//   有效支每次检视都付基类调用、GetStatValue 查询、LabelCap 求值、两次插值处理器的分配与
//   String::Concat 拼接，以及 IsOutside/GetRoom/AnyDoorForcedOpen 的房间查询；同一容纳体

//   键 = (基类串, 约束强度 F0 显示串, Spawned, IsOutside, AnyDoorForcedOpen(GetRoom),
//        当前语言实例, 当前文化名, DevMode)。命中 => Prefix 直接回填记忆串跳过原体；
//   未命中 => 交还原体执行，Postfix 按同一键回填（输出恒由原体产生，不自行重放拼接）。
//   基类串在 Prefix 内经一次性 DynamicMethod 以非虚 call 直达 ThingComp 实现取得：

//
// ---- 三、行为等价性论证 ----------------------------------------------------------
//   · 六维零差异：返回串逐字等价（未命中由原体亲产，命中仅回放同键原体产物）；

//   · 键涵盖输出的全部输入面：基类文本、显示数值（按原生 F0+当前文化格式化比对）、
//     生成/室外/强制开门分支、LabelCap 与两处 Translate 的语言面、文化面与 DevMode；
//   · 求值顺序镜像原生（GetStatValue 在 Spawned 判定前，IsOutside 仅生成时，
//     GetRoom 仅非室外时）；parent 为空时交还原体，异常语义与原版一致；

//
// ---- 四、降级护栏 ---------------------------------------------------------------
//   任一成员未解析/宿主漂移 => Validate fail-closed 不装；运行期任何异常 => return true
//   交还原版（此时尚未写缓存，不重不漏）。安装形态走显式 Install(Harmony) 手动 Patch，
//   不依赖类处理器，与 Core 安装序一致。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9256", "实体容纳检视串记忆化", 2, HostGen.V17)]
    public static class G9256
    {
        public static ModuleState State;
        private const int Slot = 609;

        public const string ContractId = "G9256.VC-RH-COMP_ACTIVITY_INSPECT_STRING.comp-entity-holder-inspect-string.v1";

        public const string ContractDescription =
            "改什么：容纳实体每次检视都重算基类串、约束强度查询、标签与两处译文拼接及房间分支查询，状态不变时结果逐字重复生成。"
            + "本模块以 ConditionalWeakTable 按实例记忆结果串，键涵盖基类文本、F0 显示值、生成与房间分支、当前语言、当前文化与调试开关；"
            + "命中直接回放记忆串，未命中交还原体并在 Postfix 回填，输出恒由原体产生。"
            + "行为严格等价：命中串即同键下原体产物，键外输入不存在；求值顺序镜像原生，空父体与异常一律交还原版。"
            + "安全阀：宿主代际、目标与基类签名、静态极性、关键成员存在性、Prefix/Postfix 签名、方法体长度与局部数及语义调用计数核验，任一不过即不装；运行期任何异常一律回落原版。";

        
        private struct CacheKey
        {
            public string BaseText;
            public string StatDisplay;
            public bool Spawned;
            public bool Outside;
            public bool ForcedOpen;
            public object Language;
            public string CultureName;
            public bool Dev;
            public bool Valid;

            public CacheKey(string baseText, string statDisplay, bool spawned, bool outside, bool forcedOpen, object language, string cultureName, bool dev)
            {
                BaseText = baseText;
                StatDisplay = statDisplay;
                Spawned = spawned;
                Outside = outside;
                ForcedOpen = forcedOpen;
                Language = language;
                CultureName = cultureName;
                Dev = dev;
                Valid = true;
            }
        }

        private sealed class CacheEntry
        {
            public CacheKey Key;
            public string Cached;
        }

        
        private const int ExpectedCodeSize = 291;
        private const int ExpectedLocalCount = 5;
        
        private const int NativeGetRoomRegionTypeValue = 15;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static Func<CompEntityHolder, string> baseCaller;
        private static MethodInfo getStatValueMethod;
        private static MethodInfo getSpawnedMethod;
        private static MethodInfo isOutsideMethod;
        private static MethodInfo getRoomMethod;
        private static MethodInfo anyDoorForcedOpenMethod;
        private static MethodInfo getLabelCapMethod;
        private static MethodInfo nullOrEmptyMethod;
        private static MethodInfo translateMethod;
        private static bool resolved;

        // ── 真实运行时读数（Report）────────────────────────────────────────
        private static long hits;
        private static long misses;
        private static long fallbacks;
        private static long stores;

        private static readonly object CacheLock = new object();
        private static readonly ConditionalWeakTable<CompEntityHolder, CacheEntry> Cache = new ConditionalWeakTable<CompEntityHolder, CacheEntry>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompEntityHolder), "CompInspectStringExtra", Type.EmptyTypes);
                baseMethod = AccessTools.Method(typeof(ThingComp), "CompInspectStringExtra", Type.EmptyTypes);
                getStatValueMethod = AccessTools.Method(typeof(StatExtension), "GetStatValue",
                    new Type[] { typeof(Thing), typeof(StatDef), typeof(bool), typeof(int) });
                PropertyInfo spawnedProp = AccessTools.Property(typeof(Thing), "Spawned");
                getSpawnedMethod = spawnedProp != null ? spawnedProp.GetGetMethod(true) : null;
                isOutsideMethod = AccessTools.Method(typeof(RegionAndRoomQuery), "IsOutside", new Type[] { typeof(Thing) });
                getRoomMethod = AccessTools.Method(typeof(RegionAndRoomQuery), "GetRoom", new Type[] { typeof(Thing), typeof(RegionType) });
                anyDoorForcedOpenMethod = AccessTools.Method(typeof(StatWorker_ContainmentStrength), "AnyDoorForcedOpen", new Type[] { typeof(Room) });
                PropertyInfo labelCapProp = AccessTools.Property(typeof(Def), "LabelCap");
                getLabelCapMethod = labelCapProp != null ? labelCapProp.GetGetMethod(true) : null;
                nullOrEmptyMethod = AccessTools.Method(typeof(GenText), "NullOrEmpty", new Type[] { typeof(string) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                if (baseMethod != null)
                {
                    
                    // 虚分发会回到被补丁的重写方法造成自递归，故必须走此路。
                    DynamicMethod dm = new DynamicMethod("G9256CallThingCompInspectStringExtra", typeof(string),
                        new Type[] { typeof(CompEntityHolder) }, typeof(G9256).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, baseMethod);
                    il.Emit(OpCodes.Ret);
                    baseCaller = (Func<CompEntityHolder, string>)dm.CreateDelegate(typeof(Func<CompEntityHolder, string>));
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9256", e);
                targetMethod = null;
                baseMethod = null;
                baseCaller = null;
                getStatValueMethod = null;
                getSpawnedMethod = null;
                isOutsideMethod = null;
                getRoomMethod = null;
                anyDoorForcedOpenMethod = null;
                getLabelCapMethod = null;
                nullOrEmptyMethod = null;
                translateMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：靶是运行期解析出的 MethodInfo，故显式挂补丁，
        // 不依赖 Harmony 类处理器（后者要求补丁类自带 HarmonyPatch 目标）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9256).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(G9256).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || postfix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9256 仅支持 RimWorld 1.7";

            if (targetMethod == null)
                return "G9256 目标方法 CompEntityHolder::CompInspectStringExtra() 未解析到";
            if (targetMethod.DeclaringType == null || targetMethod.DeclaringType.FullName != "RimWorld.CompEntityHolder")
                return "G9256 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9256 目标方法应为实例方法（STATIC 极性不符，当前宿主为非静态实例方法）";
            if (targetMethod.IsGenericMethodDefinition)
                return "G9256 目标方法是泛型方法定义，不能按单一形态绑定";
            if (targetMethod.ReturnType != typeof(string))
                return "G9256 目标方法返回类型不是 string（实测 " + targetMethod.ReturnType.Name + ")" ;
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 0)
                return "G9256 目标方法参数个数=" + ps.Length + "，要求 0（重载形态漂移）";

            if (baseMethod == null)
                return "G9256 基类方法 ThingComp::CompInspectStringExtra() 未解析到";
            if (baseMethod.DeclaringType == null || baseMethod.DeclaringType.FullName != "Verse.ThingComp")
                return "G9256 基类锚点声明类型异常：" + (baseMethod.DeclaringType == null ? "(null)" : baseMethod.DeclaringType.FullName);
            if (baseMethod.IsStatic)
                return "G9256 基类方法应为实例方法（STATIC 极性不符）";
            if (baseMethod.ReturnType != typeof(string))
                return "G9256 基类方法返回类型不是 string（实测 " + baseMethod.ReturnType.Name + ")" ;
            if (baseMethod.GetParameters().Length != 0)
                return "G9256 基类方法参数个数异常，要求 0";
            if (baseCaller == null)
                return "G9256 基类非虚调用器构建失败（DynamicMethod 未能创建）";
            if (ReferenceEquals(baseMethod, targetMethod))
                return "G9256 基类与目标解析到同一方法（重载隔离失守）";

            if (getStatValueMethod == null) return "G9256 成员 StatExtension::GetStatValue(Thing,StatDef,bool,int) 未解析到";
            if (!getStatValueMethod.IsStatic) return "G9256 GetStatValue 应为静态扩展（STATIC 极性不符）";
            if (getSpawnedMethod == null) return "G9256 成员 Thing::get_Spawned 未解析到";
            if (getSpawnedMethod.IsStatic) return "G9256 get_Spawned 应为实例属性（STATIC 极性不符）";
            if (isOutsideMethod == null) return "G9256 成员 RegionAndRoomQuery::IsOutside(Thing) 未解析到";
            if (!isOutsideMethod.IsStatic) return "G9256 IsOutside 应为静态扩展（STATIC 极性不符）";
            if (getRoomMethod == null) return "G9256 成员 RegionAndRoomQuery::GetRoom(Thing,RegionType) 未解析到";
            if (!getRoomMethod.IsStatic) return "G9256 GetRoom 应为静态扩展（STATIC 极性不符）";
            if (anyDoorForcedOpenMethod == null) return "G9256 成员 StatWorker_ContainmentStrength::AnyDoorForcedOpen(Room) 未解析到";
            if (!anyDoorForcedOpenMethod.IsStatic) return "G9256 AnyDoorForcedOpen 应为静态方法（STATIC 极性不符）";
            if (anyDoorForcedOpenMethod.ReturnType != typeof(bool)) return "G9256 AnyDoorForcedOpen 返回类型不是 bool（实测 " + anyDoorForcedOpenMethod.ReturnType.Name + ")" ;
            if (getLabelCapMethod == null) return "G9256 成员 Def::get_LabelCap 未解析到";
            if (nullOrEmptyMethod == null) return "G9256 成员 GenText::NullOrEmpty(string) 未解析到";
            if (translateMethod == null) return "G9256 成员 Translator::Translate(string) 未解析到";

            MethodInfo prefix = typeof(G9256).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || !prefix.IsStatic) return "G9256 Prefix 方法缺失或非静态";
            if (prefix.ReturnType != typeof(bool)) return "G9256 Prefix 返回类型不是 bool";
            ParameterInfo[] pps = prefix.GetParameters();
            if (pps.Length != 3 || pps[0].Name != "__instance" || pps[0].ParameterType != typeof(CompEntityHolder)
                || pps[1].Name != "__result" || pps[1].ParameterType != typeof(string).MakeByRefType()
                || pps[2].Name != "__state" || pps[2].ParameterType != typeof(CacheKey).MakeByRefType())
                return "G9256 Prefix 形参形态异常：应当是 (__instance, ref string __result, ref CacheKey __state)";
            MethodInfo postfix = typeof(G9256).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null || !postfix.IsStatic) return "G9256 Postfix 方法缺失或非静态";
            ParameterInfo[] qps = postfix.GetParameters();
            if (qps.Length != 4 || qps[0].Name != "__instance" || qps[0].ParameterType != typeof(CompEntityHolder)
                || qps[1].Name != "__state" || qps[1].ParameterType != typeof(CacheKey)
                || qps[2].Name != "__result" || qps[2].ParameterType != typeof(string)
                || qps[3].Name != "__runOriginal" || qps[3].ParameterType != typeof(bool))
                return "G9256 Postfix 形参形态异常：应当是 (__instance, CacheKey __state, string __result, bool __runOriginal)";
            MethodInfo install = typeof(G9256).GetMethod("Install", BindingFlags.Static | BindingFlags.Public);
            if (install == null || install.ReturnType != typeof(void))
                return "G9256 Install(Harmony) 安装形态缺失（Core 将回落类处理器并失败）";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9256 目标方法没有 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9256 目标方法 IL 字节为空";
            if (il.Length != ExpectedCodeSize)
                return "G9256 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize + "（当前宿主实算值不符，宿主 IL 已漂移）";
            if (body.LocalVariables.Count != ExpectedLocalCount)
                return "G9256 目标方法局部变量数=" + body.LocalVariables.Count + "，要求 " + ExpectedLocalCount + "（当前宿主局部签名为 5，宿主 IL 已漂移）";

            // 结构指纹：每条都是「该成员在方法体里的语义调用点数」，从方法体本身复算（自校准）。
            string err = CheckRefs(targetMethod, typeof(ThingComp), "CompInspectStringExtra", 1, "ThingComp::CompInspectStringExtra");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(StatExtension), "GetStatValue", 1, "StatExtension::GetStatValue");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(Thing), "get_Spawned", 1, "Thing::get_Spawned");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(RegionAndRoomQuery), "IsOutside", 1, "RegionAndRoomQuery::IsOutside");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(RegionAndRoomQuery), "GetRoom", 1, "RegionAndRoomQuery::GetRoom");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(StatWorker_ContainmentStrength), "AnyDoorForcedOpen", 1, "StatWorker_ContainmentStrength::AnyDoorForcedOpen");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(Def), "get_LabelCap", 1, "Def::get_LabelCap");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(GenText), "NullOrEmpty", 1, "GenText::NullOrEmpty");
            if (err != null) return err;
            err = CheckRefs(targetMethod, typeof(Translator), "Translate", 2, "Translator::Translate");
            if (err != null) return err;

            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9256 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的调用记号数。
        
        /// 用 Module.ResolveMember 解析记号再比名字与声明类型，不比裸记号数值（跨表编号空间不同）。</summary>
        private static int CountRefs(MethodBase host, Type owner, string member)
        {
            if (host == null || owner == null) return -1;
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
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F && _ins.OpCode != 0x73) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MemberInfo m = _member;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9256", e); return null; }
        }

        private static bool SameKey(CacheKey a, CacheKey b)
        {
            return a.Valid && b.Valid
                && string.Equals(a.BaseText, b.BaseText, StringComparison.Ordinal)
                && string.Equals(a.StatDisplay, b.StatDisplay, StringComparison.Ordinal)
                && a.Spawned == b.Spawned && a.Outside == b.Outside && a.ForcedOpen == b.ForcedOpen
                && ReferenceEquals(a.Language, b.Language)
                && string.Equals(a.CultureName, b.CultureName, StringComparison.Ordinal)
                && a.Dev == b.Dev;
        }

        // 命中 => 回填记忆串并跳过原体（__state 置无效，Postfix 不重复回填）；
        // 未命中 => __state 携键交还原体，Postfix 按键回填原体产物；其余情形交还原版。
        [HarmonyPrefix]
        private static bool Prefix(CompEntityHolder __instance, ref string __result, ref CacheKey __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ModuleState state = State;
            if (state == null || !state.Active || state.Blocked || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Func<CompEntityHolder, string> caller = baseCaller;
                if (caller == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing parent = __instance.parent;
                if (parent == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 求值面与顺序镜像原生：基类串 → 约束强度（true,-1 同原生实参）→ 生成判定 →
                // 室外判定 → 房间与强制开门判定；未生成时后三项不求值，与原生短路一致。
                string baseText = caller(__instance);
                float statValue = parent.GetStatValue(StatDefOf.ContainmentStrength, true, -1);
                string statDisplay = statValue.ToString("F0", CultureInfo.CurrentCulture);
                bool spawned = parent.Spawned;
                bool outside = false;
                bool forcedOpen = false;
                if (spawned)
                {
                    outside = parent.IsOutside();
                    if (!outside)
                        forcedOpen = StatWorker_ContainmentStrength.AnyDoorForcedOpen(parent.GetRoom((RegionType)NativeGetRoomRegionTypeValue));
                }
                CacheKey key = new CacheKey(baseText, statDisplay, spawned, outside, forcedOpen,
                    LanguageDatabase.activeLanguage, CultureInfo.CurrentCulture.Name, Prefs.DevMode);

                string cachedHit = null;
                lock (CacheLock)
                {
                    CacheEntry entry;
                    if (Cache.TryGetValue(__instance, out entry) && entry != null && entry.Cached != null && SameKey(entry.Key, key))
                        cachedHit = entry.Cached;
                }
                if (cachedHit != null)
                {
                    __result = cachedHit;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); state.Hits++;
                    __state = default(CacheKey);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                state.Misses++;
                __state = key;
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9256", e);
                fallbacks++;
                __state = default(CacheKey);
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(CompEntityHolder __instance, CacheKey __state, string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!__state.Valid || __instance == null) return;
            try
            {
                if (__result == null) return;
                lock (CacheLock)
                {
                    CacheEntry entry = Cache.GetOrCreateValue(__instance);
                    entry.Key = __state;
                    entry.Cached = __result;
                }
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9256", e);
                fallbacks++;
            }
        }

        public static string Report()
        {
            MethodInfo target = targetMethod;
            string shape = target == null
                ? "target=unresolved"
                : "target=" + target.DeclaringType.Name + "::" + target.Name + " static=" + target.IsStatic + " params=" + target.GetParameters().Length;
            return "G9256 hits=" + hits
                 + " misses=" + misses
                 + " fallbacks=" + fallbacks
                 + " stores=" + stores
                 + " baseCaller=" + (baseCaller != null ? "ready" : "none")
                 + " " + shape;
        }
    }
}
