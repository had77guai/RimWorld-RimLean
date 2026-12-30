// ============================================================================
// G9276 · RimWorld.CompEquippableAbilityReloadable::get_LabelRemaining()

//   宿主     : RimWorld 1.7（HostGen.V17）· Tier 2（ConditionalWeakTable 机制）
//   频率/簇  : ON_DEMAND / VC-RH-GIZMO_TOOLTIP_STRING_BUILD

// ============================================================================



//   即 LOCAL 数组长度 1）；方法体之后紧邻下一方法（RVA 差 67 = 12 头 + 55 体），无异常处理节。





//   即输出串恒为 RemainingCharges 的十进制表示 +「 / 」+ MaxCharges 的十进制表示。

//   AbilityForReading?.RemainingCharges ?? 0；即时取数，无回写）；MaxCharges 为 public 实例
//   int 属性（即 Props.maxCharges，Props 为 props 强转为 CompProperties_EquippableAbilityReloadable）。
//   三个 getter（LabelRemaining / RemainingCharges / MaxCharges）的 MethodDef 标志均

//   不能重写其中任何一个，故键完备性不存在「子类改变取值规则」缺口。
//   每次调用原版都要新建插值处理器、格式化两个 int 并拼接新串；ON_DEMAND 调用面为
//   CompInspectStringExtra() 与 SpecialDisplayStats 迭代器的 MoveNext()，均为即时读串、无回写。
//

//   Prefix 先按原版同序读 RemainingCharges 再读 MaxCharges（两个纯读 getter，零格式化零
//   拼接），查 ConditionalWeakTable<CompEquippableAbilityReloadable, CachedState>：
//   命中（两 int 与缓存键逐一相等）⇒ 把缓存串交给 __result 并 return false，跳过整个原体
//   （零 handler、零格式化、零新串）；未命中 ⇒ return true 放行原版，Postfix 以 Prefix
//   捕获的两 int 为键，把原版刚刚写出的 __result 整串存入缓存。
//   缓存里存的永远是原版真实产出的串（不是本模块自拼的），故逐字符等价不依赖
//   AppendFormatted 与 int.ToString() 在文化细节上是否同路：哪怕宿主将来改字面量，
//   本模块仍只是转发原版上一帧（同键下）的真实输出。
//   影子校验：每 512 次命中放行一次原版（Prefix 照常捕获并 return true），Postfix 把
//   原版新串与缓存串逐字（Ordinal）比对，并复核两 getter 仍等于捕获键；不一致即
//   selfDisabled 自禁用（此后恒回落原生）并计数，宁可零收益也不给错串。
//   任一异常（State 未绑定/未启用、__instance 为 null、getter 抛错如 Props 为 null
//   时 MaxCharges 的空引用——与原版同序同抛）一律 return true 交还原版执行。
//
// 【键完备性】输出串的唯一决定量就是 RemainingCharges 与 MaxCharges 两个 int
//   （整数直显、无格式说明符、无文化分段：处理器与 ToString 同为默认格式化）。
//   任一变化即未命中并重建；两 int 不变时原版输出串必然相同（纯函数：同实例、同两值、
//   无随机、无时间、无翻译查表）。字面量「 / 」是编译期常量，不入键。
//
// 【严格等价（6 维）】

//   渲染顺序：调用方即时读串，顺序与时序不变；RNG：全程零随机调用；
//   主线程：检视/统计面板严格主线程，与原版同线程调用两 getter；

//   不跨档强持有）；序列化：纯内存派生缓存，不入 ExposeData，存档无关。
//   残余成本：命中路径仍须各读一次 RemainingCharges 与 MaxCharges（纯字段读所在 getter，
//   与原版同样各一次），但跳过 handler 构造、两次格式化与拼接分配。
//

//   类上不写 [HarmonyPatch] 目标特性，方法上不写 [HarmonyPrefix]/[HarmonyPostfix]，
//   与 Core 安装序一致（有 Install 先调它），避免属性路径在无目标时抛 HarmonyException。
// ============================================================================

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9276", "剩余次数标签串缓存", 2, HostGen.V17)]
    public static class G9276
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（725）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=双值命中交串 / Miss=放行原版含影子抽检；异常 catch 路不计）。
        private const int Slot = 722;

        public const string ContractId = "G9276.CompEquippableAbilityReloadable.LabelRemainingCache.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompEquippableAbilityReloadable::get_LabelRemaining@0x06009CBC；" +
            "按组件实例以 ConditionalWeakTable 缓存 (RemainingCharges, MaxCharges) 两 int 键下的原版标签串；" +
            "命中时 Prefix 直接交出缓存串并跳过原体，消除插值处理器与两次整数格式化拼接分配，串内容与原版逐字相等；" +
            "未命中放行原版并由 Postfix 以捕获键存入原版真实产出的整串；每 512 次命中影子校验一次，不一致自禁用；" +
            "任意异常一律回落原生执行。触发面 ON_DEMAND：仅检视信息刷新与特殊统计展示时调用。";

        private sealed class CachedState
        {
            public int Remaining;
            public int Max;
            public string Text;
        }

        private sealed class CaptureState
        {
            public int Remaining;
            public int Max;
            public string Expected;
            public bool IsShadow;
        }

        private static readonly ConditionalWeakTable<CompEquippableAbilityReloadable, CachedState> Cache =
            new ConditionalWeakTable<CompEquippableAbilityReloadable, CachedState>();

        
        
        // 两 getter 令牌（运行时由反射解析后计数）在方法体各出现 1 次。
        private const int AnchorIlBytes = 55;
        private const int AnchorMaxStack = 3;
        private const int AnchorLocals = 1;
        private const int AnchorEhClauses = 0;
        private const int AnchorGetterTokenCalls = 1;
        private const int ShadowEveryHits = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo remainingGetter;
        private static MethodInfo maxGetter;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static int targetCount;
        private static string resolveError;
        private static bool resolved;

        private static long installs;
        private static long hits;
        private static long misses;
        private static long stores;
        private static long shadowChecks;
        private static long shadowFailures;
        private static long guardedFallbacks;
        private static bool selfDisabled;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // 不按方法名假定单一重载：逐个核对静态极性、返回值与形参后绑定（当前形态见文件头）。
                MethodInfo[] all = typeof(CompEquippableAbilityReloadable).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo m = all[i];
                    if (m.Name != "get_LabelRemaining") continue;
                    targetCount++;
                    if (!m.IsStatic && m.ReturnType == typeof(string) && m.GetParameters().Length == 0)
                        targetMethod = m;
                }

                PropertyInfo remProp = typeof(CompEquippableAbilityReloadable).GetProperty("RemainingCharges",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                remainingGetter = remProp != null ? remProp.GetGetMethod(true) : null;

                PropertyInfo maxProp = typeof(CompEquippableAbilityReloadable).GetProperty("MaxCharges",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                maxGetter = maxProp != null ? maxProp.GetGetMethod(true) : null;

                prefixMethod = typeof(G9276).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9276).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 运行时安装入口（必需）：本类不带属性驱动的目标声明，必须显式手工挂载本模块的 Prefix/Postfix。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null || postfixMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefixMethod),
                postfix: new HarmonyMethod(postfixMethod));
            installs++;
        }

        private static int CountTokenOccurrences(byte[] il, int token)
        {
            if (il == null || il.Length < 4) return 0;
            byte b0 = (byte)(token & 0xFF);
            byte b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF);
            byte b3 = (byte)((token >> 24) & 0xFF);
            int count = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) count++;
            }
            return count;
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9276 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9276 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9276 目标方法缺失 get_LabelRemaining() 实例 string 形态";
            if (targetCount != 1) return "G9276 目标同名重载数异常：期望 1，实际 " + targetCount;
            if (targetMethod.IsStatic)
                return "G9276 目标方法必须是实例方法（当前 mdStatic=False），静态绑定会整体错位";
            if (targetMethod.ReturnType != typeof(string)) return "G9276 目标方法必须返回 string";
            if (targetMethod.GetParameters().Length != 0) return "G9276 目标方法必须无形参";
            if (targetMethod.DeclaringType == null ||
                targetMethod.DeclaringType.FullName != "RimWorld.CompEquippableAbilityReloadable")
                return "G9276 目标方法声明类型漂移：" +
                       (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);

            if (remainingGetter == null) return "G9276 依赖属性缺失 CompEquippableAbilityReloadable.RemainingCharges";
            if (remainingGetter.IsStatic || remainingGetter.ReturnType != typeof(int))
                return "G9276 RemainingCharges getter 形态漂移：应当是实例 int";
            if (remainingGetter.DeclaringType == null ||
                remainingGetter.DeclaringType.FullName != "RimWorld.CompEquippableAbilityReloadable")
                return "G9276 RemainingCharges getter 声明类型漂移";

            if (maxGetter == null) return "G9276 依赖属性缺失 CompEquippableAbilityReloadable.MaxCharges";
            if (maxGetter.IsStatic || maxGetter.ReturnType != typeof(int))
                return "G9276 MaxCharges getter 形态漂移：应当是实例 int";
            if (maxGetter.DeclaringType == null ||
                maxGetter.DeclaringType.FullName != "RimWorld.CompEquippableAbilityReloadable")
                return "G9276 MaxCharges getter 声明类型漂移";

            if (prefixMethod == null || prefixMethod.ReturnType != typeof(bool))
                return "G9276 Prefix 签名异常：应为非公开静态 bool";
            if (postfixMethod == null || postfixMethod.ReturnType != typeof(void))
                return "G9276 Postfix 签名异常：应为非公开静态 void";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9276 目标方法无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9276 锚点 IL 长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;
            if (body.MaxStackSize != AnchorMaxStack)
                return "G9276 锚点 MaxStack=" + body.MaxStackSize + "，要求" + AnchorMaxStack;
            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals)
                return "G9276 锚点局部变量数=" + locals + "，要求" + AnchorLocals;
            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses)
                return "G9276 锚点异常处理块数=" + eh + "，要求" + AnchorEhClauses;

            // 自校准：期望令牌由运行时反射解析的两个 getter 本身给出，不写死数值令牌。
            int remCalls = CountTokenOccurrences(il, remainingGetter.MetadataToken);
            if (remCalls != AnchorGetterTokenCalls)
                return "G9276 锚点 get_RemainingCharges 调用令牌计数=" + remCalls + "，要求" + AnchorGetterTokenCalls;
            int maxCalls = CountTokenOccurrences(il, maxGetter.MetadataToken);
            if (maxCalls != AnchorGetterTokenCalls)
                return "G9276 锚点 get_MaxCharges 调用令牌计数=" + maxCalls + "，要求" + AnchorGetterTokenCalls;

            return null;
        }

        // 实例方法靶：首参必须用 __instance（不得按静态靶序位绑参）；读数顺序与原版一致（先 Remaining 后 Max）。
        private static bool Prefix(CompEquippableAbilityReloadable __instance, ref string __result, out object __state)
        {
            __state = null;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || selfDisabled) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int remaining = __instance.RemainingCharges;
                int max = __instance.MaxCharges;

                CachedState cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null && cached.Text != null
                    && cached.Remaining == remaining && cached.Max == max)
                {
                    hits++;
                    if (hits % ShadowEveryHits == 0)
                    {
                        // 影子校验样本：放行原版，Postfix 逐字比对，不在本帧给缓存串。
                        __state = new CaptureState
                        {
                            Remaining = remaining,
                            Max = max,
                            Expected = cached.Text,
                            IsShadow = true
                        };
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    __result = cached.Text;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                misses++;
                __state = new CaptureState { Remaining = remaining, Max = max, IsShadow = false };
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9276", e);
                guardedFallbacks++;
                __state = null;
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        private static void Postfix(CompEquippableAbilityReloadable __instance, ref string __result, object __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            CaptureState cap = __state as CaptureState;
            if (cap == null || __instance == null) return;
            try
            {
                if (__result == null) return;

                if (cap.IsShadow)
                {
                    shadowChecks++;
                    bool keyStillSame = __instance.RemainingCharges == cap.Remaining
                                     && __instance.MaxCharges == cap.Max;
                    if (!keyStillSame ||
                        !string.Equals(__result, cap.Expected, StringComparison.Ordinal))
                    {
                        shadowFailures++;
                        selfDisabled = true;
                    }
                    return;
                }

                CachedState cached;
                if (!Cache.TryGetValue(__instance, out cached) || cached == null)
                {
                    cached = new CachedState();
                    Cache.Add(__instance, cached);
                }
                cached.Remaining = cap.Remaining;
                cached.Max = cap.Max;
                cached.Text = __result;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9276", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9276 hits=" + hits + " misses=" + misses + " stores=" + stores
                 + " shadowChecks=" + shadowChecks + " shadowFailures=" + shadowFailures
                 + " fallbacks=" + guardedFallbacks + " installs=" + installs
                 + (selfDisabled ? " selfDisabled=1" : " selfDisabled=0") + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
