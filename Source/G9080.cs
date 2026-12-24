// G9080 · ProfilerInstrumentation.FlushMuteReverts 的「日志关闭态」门控前缀：
//          日志关闭时按原序复现 DetachWhere/Clear/Reset/事件派发并跳掉整块 LogString 构造与 Trace 调用，
//          稳态消除每帧一次 Stopwatch::StartNew 的引用对象分配；日志开启时一律 return true 交还原版。
// 条目：S1_P043（Tier_S1_Fast，原批 Batch_06 [121/174]）


// 合同：G9080.ProfilerInstrumentation.FlushMuteReverts.log-gate.v1
//

//   [1] Waylith.Profiling.Instrumentation.ProfilerInstrumentation::FlushMuteReverts()


//   [2] 方法体内真实调用序列（逐指令实读，token 已解引用到真实成员）：










//       AppendLiteral / AppendFormatted<int> / Stopwatch::get_ElapsedMilliseconds / AppendFormatted<int>



//
// 二、机制 = 日志关闭态门控前缀（PREFIX_OR_LOCAL_CACHE，依赖面只在本方法内部）：
//   日志开关关闭时（LogCategory::get_LoggingEnabled()==false），原方法里 LogString 构造 + 全部 Append* +
//   Trace 调用整块是「不产出任何日志」的纯开销，而它前面的 Stopwatch::StartNew 分配出的实例只被该日志块
//   读取（get_ElapsedMilliseconds），故短路路径既不需要它、也不必复用它。
//   Prefix 按原序逐条复现：DetachWhere(谓词) -> pendingMuteReverts.Clear() -> pendingMuteRevertAge.Reset()
//   -> （剥离数非零时）InstrumentedMethodsChanged?.Invoke()，随后 return false 跳掉原方法体。
//   谓词取自宿主自己缓存的 <>9__59_0（首次调用时由原版初始化，取不到即 return true 放行）。
//
// 三、严格等价性论证：
//   (a) 返回 void、无 ref/out 参数，跳过原方法体不影响任何返回值；
//   (b) 短路分支的前置状态变更集合与原版逐条一致、顺序一致（DetachWhere 一次、Clear 一次、Reset 一次、
//       事件派发条件同为「剥离数非零」）；
//   (c) 被跳过的日志块在 LoggingEnabled==false 时不产出日志（这正是该开关的语义），且其副作用面仅为
//       日志缓冲；谓词缓存 <>9__59_0 在短路路径里只读不写，不改变原版后续行为；
//   (d) 主线程调用；不新增任何跨帧状态，不缓存 DetachWhere 结果，HashSet 内容仍由原版 Clear 清空；
//   (e) InstrumentedMethodsChanged 仍按原版时机（剥离数非零且日志块之后）派发——短路路径里日志块无副作用，
//       故派发时机等价。
//   反向门（保守）：LoggingEnabled==true、谓词未就绪、任一反射成员缺失、任何异常 ⇒ 一律 return true，
//   由原版完整执行，行为零差异（宁可零收益，不可错行为）。
//
// 四、安全阀与降级：
//   运行时降级门（State 非 Active / State.Blocked / 日志开启 / 谓词未就绪 / 异常）只在 Prefix 里，一律 fail-open；
//   catch 绝不 return false、绝不抛。Validate 只做静态锚点校验，绝不引用运行时 State
//   （真加载时静态调 Validate，State 必为 null）。
//


//       唯一消费者是日志块的 get_ElapsedMilliseconds，日志块被跳过时创建与复用都不可观测，省掉比复用更彻底，
//       且避免共享实例带来的重入风险。

//       严格 0 B；净收益为「省一次 Stopwatch 对象 + 整块 LogString 构造与 Trace 调用 - 一次装箱」，方向为正，
//       但未达 0 B，如实记入风险。

//       开关翻转当帧生效；但只以该属性为门，未额外读 IsEnabled(LogLevel)。
//
// 六、manifest 尾注见文件末。本文件不含任何预计提升百分比数字。
using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9080", "词缀回滚刷新批处理的日志门控与计时器分配消除", 1, HostGen.V17)]
    public static class G9080
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（837）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 836;

        public const string ContractId = "G9080.ProfilerInstrumentation.FlushMuteReverts.log-gate.v1";

        public const string ContractDescription =
            "安全阀：只在 1.7 版本的实际形态逐字成立时启用。承载 Waylith.Profiling.Instrumentation.ProfilerInstrumentation::" +
            "FlushMuteReverts@0x0600042F（HOT_FRAME，每帧由 OnProfilerFrameStarted 调用）。Prefix 在日志关闭态按原序复现 " +
            "DetachWhere -> pendingMuteReverts.Clear -> pendingMuteRevertAge.Reset ->（剥离非零时）InstrumentedMethodsChanged 派发，" +
            "并跳掉整块 LogString 构造与 LogCategory.Trace 调用（含每帧一次 Stopwatch::StartNew 引用对象分配）；" +
            "日志开启、谓词未就绪、成员缺失或任何异常一律 return true 交还原版。本文件不含任何预计提升百分比数字。";

        
        private const int ExpectedTargetIlBytes = 188;

        private static Type profilerType;
        private static Type logCategoryType;
        private static Type closureType;
        private static MethodInfo targetMethod;
        private static MethodInfo detachWhere;
        private static MethodInfo loggingEnabledGetter;
        private static MethodInfo pendingClear;
        private static FieldInfo pendingMuteRevertsField;
        private static FieldInfo pendingMuteRevertAgeField;
        private static FieldInfo logField;
        private static FieldInfo instrumentedChangedField;
        private static FieldInfo cachedPredicateField;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        // 惰性创建的实参数组（避免每帧 new object[1]）；不在静态初始化器里碰任何运行态对象。
        private static object[] detachArgs;
        private static object cachedLog;
        private static Func<bool> loggingEnabled;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                profilerType = AccessTools.TypeByName("Waylith.Profiling.Instrumentation.ProfilerInstrumentation");
                logCategoryType = AccessTools.TypeByName("Brutal.Logging.LogCategory");
                if (profilerType == null) return;
                const BindingFlags SF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
                targetMethod = profilerType.GetMethod("FlushMuteReverts", SF, null, Type.EmptyTypes, null);
                // DetachWhere 在 1.7 程序集中实读为 1 参（int DetachWhere(Func`2<MethodKey,bool>)），不得按无参签名解析。
                detachWhere = profilerType.GetMethod("DetachWhere", SF);
                pendingMuteRevertsField = profilerType.GetField("pendingMuteReverts", SF);
                pendingMuteRevertAgeField = profilerType.GetField("pendingMuteRevertAge", SF);
                logField = profilerType.GetField("Log", SF);
                instrumentedChangedField = profilerType.GetField("InstrumentedMethodsChanged", SF);
                // 缓存字段实际声明在嵌套闭包类型 <>c 上（直接在 profilerType 上查恒为 null，已实测）。
                
                //       该类型上 <>9__59_0 的 fdStatic=True（Public），lambda 方法 <>c::<FlushMuteReverts>b__59_0 为实例方法。
                closureType = profilerType.GetNestedType("<>c", BindingFlags.NonPublic | BindingFlags.Public);
                cachedPredicateField = closureType != null ? closureType.GetField("<>9__59_0", SF) : null;
                if (pendingMuteRevertsField != null)
                    pendingClear = pendingMuteRevertsField.FieldType.GetMethod("Clear", Type.EmptyTypes);
                if (logCategoryType != null)
                    loggingEnabledGetter = logCategoryType.GetMethod(
                        "get_LoggingEnabled",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        null, Type.EmptyTypes, null);
            }
            catch (Exception)
            {
                // 解析失败即让 Validate 报缺失，绝不在运行期带病安装。
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 日志关闭态门控：复现前置状态变更并跳掉无产出的日志块；其余情况一律交还原版。
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                object log = logField.GetValue(null);
                if (log == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(log, cachedLog) || loggingEnabled == null)
                {
                    cachedLog = log;
                    loggingEnabled = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), log, loggingEnabledGetter, false);
                }
                if (loggingEnabled == null || loggingEnabled()) { if (meter) ModuleProbe.Miss(Slot); return true; } // 日志开启 ⇒ 原版完整执行，零行为差异

                object predicate = cachedPredicateField.GetValue(null);
                if (predicate == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 首次调用：谓词缓存由原版初始化，本帧放行

                if (detachArgs == null) detachArgs = new object[1];
                detachArgs[0] = predicate;
                object raw = detachWhere.Invoke(null, detachArgs);
                int detached = raw is int ? (int)raw : ((raw is bool && (bool)raw) ? 1 : 0);

                object set = pendingMuteRevertsField.GetValue(null);
                if (set != null && pendingClear != null) pendingClear.Invoke(set, null);
                Stopwatch age = pendingMuteRevertAgeField.GetValue(null) as Stopwatch;
                if (age != null) age.Reset();

                if (detached != 0)
                {
                    Action changed = instrumentedChangedField.GetValue(null) as Action;
                    if (changed != null) changed.Invoke();
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false; // 原方法体已逐条复现，日志块在关闭态无产出
            }
            catch (Exception)
            {
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        // 逐靶挂载：Core 检测到 Install(Harmony) 即走 installer 分支，不再 CreateClassProcessor。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (targetMethod != null)
                    harmony.Patch(targetMethod, prefix: new HarmonyMethod(typeof(G9080), nameof(Prefix)));
            }
            catch (Exception)
            {
                fallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9080要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9080宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (profilerType == null) return "G9080原 ProfilerInstrumentation 类型缺失";
            if (targetMethod == null) return "G9080原 FlushMuteReverts() 解析不到";
            if (!targetMethod.IsStatic) return "G9080锚点失败：FlushMuteReverts 不再是静态方法";
            if (targetMethod.GetParameters().Length != 0) return "G9080锚点失败：FlushMuteReverts 参数不再是 0 个";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G9080锚点失败：FlushMuteReverts 返回值不再是 void";
            if (targetMethod.Module == null || targetMethod.Module.Name != "Waylith.dll")
                return "G9080锚点失败：靶方法不在 Waylith.dll";
            try
            {
                byte[] il = targetMethod.GetMethodBody().GetILAsByteArray();
                if (il.Length != ExpectedTargetIlBytes)
                    return "G9080锚点②失败：FlushMuteReverts codeSize=" + il.Length + "，要求 " + ExpectedTargetIlBytes;
            }
            catch (Exception e)
            {
                return "G9080锚点②失败：读方法体异常 " + e.GetType().Name;
            }
            if (detachWhere == null || !detachWhere.IsStatic) return "G9080锚点失败：DetachWhere 缺失或不再是 static";
            MethodInfo dmi = detachWhere as MethodInfo;
            if (dmi == null || (dmi.ReturnType != typeof(int) && dmi.ReturnType != typeof(bool)))
                return "G9080锚点失败：DetachWhere 返回类型既非 int 也非 bool，剥离数会读错";
            if (pendingMuteRevertsField == null || !pendingMuteRevertsField.IsStatic) return "G9080锚点失败：pendingMuteReverts 缺失或非 static";
            if (pendingClear == null) return "G9080锚点失败：pendingMuteReverts 上解析不到 Clear()";
            if (pendingMuteRevertAgeField == null || !pendingMuteRevertAgeField.IsStatic) return "G9080锚点失败：pendingMuteRevertAge 缺失或非 static";
            if (pendingMuteRevertAgeField.FieldType != typeof(Stopwatch)) return "G9080锚点失败：pendingMuteRevertAge 不再是 Stopwatch";
            if (instrumentedChangedField == null || !instrumentedChangedField.IsStatic) return "G9080锚点失败：InstrumentedMethodsChanged 缺失或非 static";
            if (instrumentedChangedField.FieldType != typeof(Action)) return "G9080锚点失败：InstrumentedMethodsChanged 不再是 System.Action";
            if (logField == null || !logField.IsStatic) return "G9080锚点失败：Log 缺失或非 static";
            if (logCategoryType == null || logField.FieldType != logCategoryType) return "G9080锚点失败：Log 不再是 Brutal.Logging.LogCategory";
            if (loggingEnabledGetter == null || loggingEnabledGetter.IsStatic) return "G9080锚点失败：LogCategory.LoggingEnabled 解析不到或不是实例属性";
            if (loggingEnabledGetter.ReturnType != typeof(bool)) return "G9080锚点失败：LoggingEnabled 不再返回 bool";
            if (closureType == null) return "G9080锚点失败：嵌套闭包类型 <>c 缺失";
            if (cachedPredicateField == null || !cachedPredicateField.IsStatic) return "G9080锚点失败：<>c::<>9__59_0 谓词缓存缺失或非 static";
            if (cachedPredicateField.DeclaringType != closureType) return "G9080锚点失败：<>9__59_0 不再声明在 <>c 上";
            if (typeof(G9080).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9080 Prefix 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9080 hits=" + hits + " fallbacks=" + fallbacks + " targets=" + Targets().Length;
        }
    }
}
// Id: G9080
// ContractId: G9080.ProfilerInstrumentation.FlushMuteReverts.log-gate.v1
// Bind: RimLean.G9080.Bind(ModuleState)
// Targets: RimLean.G9080.Targets()
//   -> Waylith.Profiling.Instrumentation.ProfilerInstrumentation::FlushMuteReverts()

// Prefix: RimLean.G9080.Prefix()
//   （日志关闭态 -> 复现 DetachWhere/Clear/Reset/事件派发（仅剥离非零时）并 return false；日志开启/谓词未就绪/异常 -> return true 放行）
// Install: RimLean.G9080.Install(Harmony)（Core 走 installer 分支手动挂载）
// Validate: RimLean.G9080.Validate()（漂移返回非 null ⇒ Gate Block；只做静态锚点校验，绝不检查 State）
// Report: RimLean.G9080.Report()
// HostGen: V17

//   DetachWhere 剥离语义、HashSet 写入面、事件派发时机均原样保留。
