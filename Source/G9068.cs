using System;
using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9068 · 社交思维重算：未到期时直接短路（Tier 1 · S1_P037）
    //
    
    
    
    
    //
    // 原体结构（逐指令实读）：
    
    
    
    
    
    
    
    
    
    //
    
    //   - tmpCachedSocialThoughts 是 handler 的**实例字段**（fdPrivate），循环里只有 Clear、
    
    //     （源码有 != 字节码有）。
    
    //     异常路径里的插值串处理器，均不在稳态路径上。
    //   - 真正可消除的只有循环不变量（第一/第二轮每轮重取 get_Count、第二轮 foreach
    
    //     tmpCachedSocialThoughts（fdPrivate）、嵌套类型 CachedSocialThoughts（tdNestedPrivate）
    //     与 TryCreateSocialThought（mdPrivate），带反射的替换会在**未到期高频路径**上
    //     反而更慢，且 get_ShouldRecalculateState 本体只有 25 字节 / 10 指令（实读），
    //     可节省的部分远小于反射开销。
    //
    // 本模块做什么（可证等价的最小接管）：
    //   Prefix 只在「该 pawn 的缓存项已存在且此刻不需要重算」时跳过原体。
    
    //   因此跳过与原体执行逐条等价：不写字段、不改列表、不调用 TryCreateSocialThought。
    //   其余一切情形（未命中需新建、已到期需重算）一律 return true 交还原体。
    //
    // 严格等价性论证（6 维）：
    //   1. 取值：状态判定仍调用原体同一个 get_ShouldRecalculateState（经缓存委托），
    //      调用次数与原体相同（每次调用一次），其可能的副作用（更新查询 tick）照付。
    //   2. 未命中路径：本模块不新建、不 Add，原体照常执行 ⇒ 字典内容与原来一致。
    //   3. Rand：不调用随机数。4. 线程：Gate.CanUse 要求可用态，只读。
    //   5. 写入面：本模块不写任何字段、不改任何集合、不写存档。
    //   6. 池化/逃逸：无分配、无跨帧持有。
    //
    // 收益边界（如实声明，不夸大）：
    //   未到期路径：本模块比原体多一次接口查表（IDictionary 非泛型路径），
    //   但省掉原体的方法入口/出口与后续分支；两者量级相当，本模块**没有实测帧时间数字**，
    //   不宣称提速。
    //   到期路径与未命中路径：本模块只多一次查表与一次委托调用，不做任何改写。
    //
    // 安全阀：State 不可用、table/委托缺失、otherPawn 为空、任何异常 => return true。
    // =====================================================================
    [LeanModule("G9068", "社交思维重算：未到期时直接短路", 1, HostGen.V17)]
    public static class G9068
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（828）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 827;

        public const string ContractId = "G9068.VC-RH-PAWN_TICK_STATE_REDUNDANT_SCAN.socialthought-notdue-shortcircuit.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.SituationalThoughtHandler::CheckRecalculateSocialThoughts(Verse.Pawn)@0x06008AB5" +
            "（1.7 实读：370 字节 / 136 指令 / 实例方法 / 返回 Void / 1 形参 otherPawn / 回边 3）。\n" +
            "改什么：在该 pawn 的社交思维缓存项已存在且此刻不需要重算时跳过原体；原体在该情形下除一次取表与一次状态判定外不作任何事。\n" +
            "不改什么：未命中需新建缓存项、已到期需重算两条路径一律交还原体；不触碰 catch 内的 Log.Error，不改 thoughts/activeThoughts 的顺序与内容。\n" +
            "等价依据：状态判定仍调用原体同一个 get_ShouldRecalculateState 且调用次数相同；本模块不写字段、不改集合、不写存档、不分配。\n" +
            "收益边界：未到期路径多一次接口查表、少一次原体调用，量级相当，本模块不宣称提速（未实测帧时间）。\n" +
            "安全阀：State 不可用、字典或委托缺失、otherPawn 为空、任何异常 => return true 交还原生执行。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转阻断）--
        private const int AnchorIlBytes = 370;
        private const int AnchorCreateThoughtCalls = 1;
        private const string HostParamName = "otherPawn";

        private static MethodInfo targetMethod;
        private static FieldInfo tableField;
        private static Type cachedType;
        private static MethodInfo stateGetter;
        private static Func<object, bool> shouldRecalculate;
        private static string accessorMode;
        private static string accessorError;
        private static bool resolved;
        private static string resolveError;

        private static long hits;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(SituationalThoughtHandler),
                    "CheckRecalculateSocialThoughts", new[] { typeof(Pawn) });
                tableField = typeof(SituationalThoughtHandler).GetField(
                    "cachedSocialThoughts",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                PropertyInfo stateProperty = null;
                if (tableField != null)
                {
                    Type[] args = tableField.FieldType.GetGenericArguments();
                    if (args.Length == 2)
                    {
                        cachedType = args[1];
                        stateProperty = cachedType.GetProperty(
                            "ShouldRecalculateState",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    }
                }
                stateGetter = stateProperty == null ? null : stateProperty.GetGetMethod(true);
                if (stateGetter != null) shouldRecalculate = BuildAccessor(stateGetter, cachedType);
                if (targetMethod == null || tableField == null || shouldRecalculate == null)
                {
                    resolveError = "成员不全(目标=" + (targetMethod != null) +
                                   ",缓存字典=" + (tableField != null) +
                                   ",状态取值器=" + (shouldRecalculate != null) + ")";
                }
            }
            catch (Exception ex)
            {
                resolveError = "解析异常/" + Gate.Desc(ex);
                targetMethod = null;
                tableField = null;
                cachedType = null;
                shouldRecalculate = null;
            }
        }

        // 实测真实签名：CachedSocialThoughts::get_ShouldRecalculateState() = 实例 / 0 形参 / 返回 bool，
        //   声明类型为私有嵌套类。旧写法 Func<object,bool> 与之不兼容（委托首参必须与声明类型一致，
        //   CreateDelegate 不做逆变），故改为运行期按真实声明类型生成强类型访问器。
        private static Func<object, bool> BuildAccessor(MethodInfo getter, Type owner)
        {
            if (getter == null || owner == null) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod(
                    "G9068_ShouldRecalculateState",
                    typeof(bool),
                    new Type[] { typeof(object) },
                    typeof(G9068).Module,
                    true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, owner);
                il.Emit(OpCodes.Callvirt, getter);
                il.Emit(OpCodes.Ret);
                Func<object, bool> fast = dm.CreateDelegate(typeof(Func<object, bool>)) as Func<object, bool>;
                if (fast != null)
                {
                    accessorMode = "DynamicMethod(skipVisibility)";
                    return fast;
                }
                accessorError = "DynamicMethod 委托创建返回空";
            }
            catch (Exception ex)
            {
                accessorError = "DynamicMethod 失败/" + Gate.Desc(ex);
            }
            // 显式降级：不静默失败，形态写进 Report()；Validate 只校验结构化事实
            accessorMode = "MethodInfo.Invoke(慢速降级)";
            return delegate (object target) { return (bool)getter.Invoke(target, null); };
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 框架安装入口：本模块不带 [HarmonyPatch] 类级标注，必须自己给出 Install。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9068).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9068要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9068仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (resolveError != null) return "G9068 解析异常：" + resolveError;
            MethodInfo t = targetMethod;
            if (t == null) return "G9068目标方法缺失（SituationalThoughtHandler::CheckRecalculateSocialThoughts(Verse.Pawn)）";
            if (t.DeclaringType != typeof(SituationalThoughtHandler))
                return "G9068锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9068锚点：目标为静态方法，1.7 实测为实例方法（mdStatic=False），绑定形态会整体错位";
            ParameterInfo[] hp = t.GetParameters();
            if (hp.Length != 1) return "G9068锚点：形参个数=" + hp.Length + "，1.7 实测 1";
            if (hp[0].ParameterType != typeof(Pawn))
                return "G9068锚点：首参类型=" + hp[0].ParameterType + "，1.7 实测 Verse.Pawn";
            if (hp[0].Name != HostParamName)
                return "G9068锚点：首参名=" + hp[0].Name + "，实测为 " + HostParamName +
                       "（补丁框架对普通形参只按名字绑定，名不符即整组静默挂 0 个）";
            if (t.ReturnType != typeof(void))
                return "G9068锚点：返回类型=" + t.ReturnType + "，1.7 实测 Void";

            FieldInfo f = tableField;
            if (f == null) return "G9068锚点：cachedSocialThoughts 字段缺失";
            if (f.IsStatic) return "G9068锚点：cachedSocialThoughts 是静态字段，实测为实例字段";
            if (cachedType == null) return "G9068锚点：cachedSocialThoughts 不是二元泛型字典";

            MethodInfo scm = stateGetter;
            if (scm == null) return "G9068锚点：ShouldRecalculateState 取值器缺失";
            if (scm.IsStatic) return "G9068锚点：ShouldRecalculateState 为静态，实测为实例属性";
            if (scm.GetParameters().Length != 0)
                return "G9068锚点：ShouldRecalculateState 形参个数=" + scm.GetParameters().Length + "，实测 0";
            if (scm.ReturnType != typeof(bool))
                return "G9068锚点：ShouldRecalculateState 返回=" + scm.ReturnType + "，实测 Boolean";
            if (scm.DeclaringType != cachedType)
                return "G9068锚点：ShouldRecalculateState 声明类型漂移：" + (scm.DeclaringType == null ? "(null)" : scm.DeclaringType.FullName);
            if (shouldRecalculate == null) return "G9068锚点：ShouldRecalculateState 访问器未建立";

            byte[] il = IlOf(t);
            if (il == null) return "G9068锚点：取不到 IL 字节数组";
            if (il.Length != AnchorIlBytes)
                return "G9068锚点：方法体长度=" + il.Length + "，1.7 实测 " + AnchorIlBytes +
                       " 字节（宿主换代或改版则本模块不自证）";
            MethodInfo createThought = typeof(SituationalThoughtHandler).GetMethod(
                "TryCreateSocialThought",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (createThought == null) return "G9068锚点：TryCreateSocialThought 缺失";
            int createCalls = CountToken(il, createThought.MetadataToken);
            if (createCalls != AnchorCreateThoughtCalls)
                return "G9068锚点：TryCreateSocialThought 在方法体内出现 " + createCalls + " 次，1.7 实测 " +
                       AnchorCreateThoughtCalls + " 次（第二轮遍历结构已变）";

            MethodInfo pre = typeof(G9068).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9068 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9068 Prefix 返回类型=" + pre.ReturnType + "，Harmony 要求 Boolean";
            bool pawnBound = false;
            bool fieldBound = false;
            ParameterInfo[] pp = pre.GetParameters();
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name == HostParamName && pp[i].ParameterType == typeof(Pawn)) pawnBound = true;
                if (pp[i].Name == "___cachedSocialThoughts" && pp[i].ParameterType == typeof(object)) fieldBound = true;
            }
            if (!pawnBound) return "G9068 Prefix 形参绑定不符：缺少与宿逐字同名同型的 otherPawn(Verse.Pawn) 形参";
            if (!fieldBound) return "G9068 Prefix 缺 ___cachedSocialThoughts(object) 字段注入形参";

            // 负对照：判据必须能 fail，否则是恒真闸
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                     BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (typeof(SituationalThoughtHandler).GetMethod("CheckRecalculateSocialThoughtsX", any) != null)
                return "G9068负对照失守：编造方法竟然存在（判据空转）";
            if (cachedType.GetProperty("ShouldRecalculateStateX", any) != null)
                return "G9068负对照失守：编造属性竟然存在（判据空转）";
            return null;
        }

        private static int CountToken(byte[] il, int token)
        {
            if (il == null || token == 0) return 0;
            byte b0 = (byte)(token & 0xFF);
            byte b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF);
            byte b3 = (byte)((token >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        private static byte[] IlOf(MethodBase owner)
        {
            try
            {
                MethodBody body = owner.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9068", e); return null; }
        }

        // 前置接管：仅当缓存项已存在且此刻不需要重算时跳过原体（原体该情形下只做取表与判定）。
        private static bool Prefix(Pawn otherPawn, object ___cachedSocialThoughts)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            IDictionary table = ___cachedSocialThoughts as IDictionary;
            Func<object, bool> shouldRecalc = shouldRecalculate;
            if (table == null || shouldRecalc == null || otherPawn == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!table.Contains(otherPawn)) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; } // 未命中：原体会新建缓存项并重算
                object cached = table[otherPawn];
                if (cached == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (shouldRecalc(cached)) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }       // 已到期：原体会重算
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                               // 未到期：原体此刻也只会直接返回
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9068", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static void Clear()
        {
            targetMethod = null;
            tableField = null;
            cachedType = null;
            stateGetter = null;
            shouldRecalculate = null;
            accessorMode = null;
            accessorError = null;
            resolved = false;
            resolveError = null;
            hits = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9068 命中=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks +
                   "｜解析=" + (targetMethod != null && shouldRecalculate != null ? "OK" : "未完成") +
                   "｜访问器=" + (accessorMode == null ? "未建立" : accessorMode) +
                   (accessorError == null ? "" : "｜访问器告警=" + accessorError);
        }
    }
}
